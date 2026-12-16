using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// MEDIA CARD  (click what plays on the desktop bar, or press a media / volume key)
// The kit's MediaCard in a small window of its own: it slides in, never takes the keyboard, stays while the mouse is on it and
// goes by itself. What it shows comes from the program (MainForm.Media.cs):
//   card = new MediaCardWindow(settings.MediaCard, CurrentMedia);   card.Pop();   card.Pop(barBounds, "top", clickedAt);
// ======================================================

/// <summary>What plays and what can be done with it. Actions that are not possible are null.</summary>
internal sealed record MediaState(string Title, string Artist, string Where, bool Playing, double Position, double Length, Image? Art, double? Volume, bool Muted)
{
    public Action Toggle { get; init; } = () => { };
    public Action Previous { get; init; } = () => { };
    public Action Next { get; init; } = () => { };
    public Action<double>? Seek { get; init; }          // seconds into it
    public Action<double>? SetVolume { get; init; }     // 0 - 1
    public Action? Mute { get; init; }
    public Action? Show { get; init; }                  // bring the player forward
    public bool Own { get; init; }                      // UtilTube's own player
}

internal sealed class MediaCardWindow : Form
{
    private readonly MediaCardSettings look;
    private readonly Func<MediaState?> read;
    private readonly MediaCard card = new() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer tick = new() { Interval = 250 };
    private readonly FrameTimer slide = new();
    private readonly System.Diagnostics.Stopwatch sliding = new();
    private double slidAlready;                 // milliseconds of the slide that count as done when it starts
    private MediaState? state;
    private Point rest, from;
    private long leaveAt;
    private bool leaving, menuOpen, forVolume;
    private Image? tintFor;
    private Color tint, vivid;

    /// <summary>The right-click menu: the program adds its rows.</summary>
    public event Action<ContextMenuStrip>? BuildMenu;

    public MediaCardWindow(MediaCardSettings look, Func<MediaState?> read)
    {
        this.look = look;
        this.read = read;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        Text = "UtilMaster3000 media";
        Controls.Add(card);

        card.PlayClicked += () => Do(state?.Toggle);
        card.PreviousClicked += () => Do(state?.Previous);
        card.NextClicked += () => Do(state?.Next);
        card.MuteClicked += () => Do(state?.Mute);
        card.ArtClicked += () => state?.Show?.Invoke();
        card.JumpClicked += way =>
        {
            if (state?.Seek is Action<double> seek)
                Do(() => seek(Math.Clamp(state.Position + way * look.JumpSeconds, 0, Math.Max(0, state.Length))));
        };
        card.SeekTo += part => state?.Seek?.Invoke(part * state.Length);
        card.VolumeTo += level =>
        {
            state?.SetVolume?.Invoke(level);
            card.Volume = level;
            card.Muted = false;
            card.Invalidate();
            Stay();
        };
        card.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
                ShowMenu(e.Location);
        };
        tick.Tick += (_, _) => Look_();
        slide.Tick += (_, _) => Slide();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080;   // never takes the keyboard, not in Alt+Tab
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Round();
    }

    // Windows 11's own corners and shadow: square, slightly round or round.
    private void Round()
    {
        if (!IsHandleCreated)
            return;

        int corners = look.Corners switch { 0 => 1, 1 => 3, _ => 2 };
        _ = DwmSetWindowAttribute(Handle, 33 /* corner preference */, ref corners, sizeof(int));
    }

    /// <summary>Comes up at its place on the screen the mouse is on (or stays longer when it is up).</summary>
    public void Pop() => Pop(Rectangle.Empty, "", Point.Empty);

    /// <summary>Comes up for a volume key: drawn at once, and gone soon after the last press.</summary>
    public void PopForVolume()
    {
        // A card a media key just brought up keeps its own, longer time.
        long keep = Visible && !leaving && !forVolume ? leaveAt : 0;

        Pop();

        if (!Visible)
            return;

        forVolume = keep == 0;
        leaveAt = Math.Max(keep, Environment.TickCount64 + Math.Clamp(look.VolumeStays, 1, 30) * 1000L);
        card.Update();      // (held keys come faster than Windows gets round to painting)
    }

    /// <summary>Comes up beside the desktop bar, level with the place that was clicked.</summary>
    public void Pop(Rectangle bar, string edge, Point at)
    {
        if (IsDisposed || !Take())
            return;

        forVolume = false;

        Rectangle area = Screen.FromPoint(bar.IsEmpty ? Cursor.Position : at).WorkingArea;
        int gap = MenuSkin.Scale(bar.IsEmpty ? Math.Clamp(look.Margin, 0, 300) : 8), way = look.SlideMs > 0 ? MenuSkin.Scale(18) : 0;
        Point offset;

        if (bar.IsEmpty)
        {
            bool top = look.Place.StartsWith("top");
            int x = look.Place.EndsWith("left") ? area.X + gap : look.Place.EndsWith("right") ? area.Right - Width - gap : area.X + (area.Width - Width) / 2;
            rest = new Point(x, top ? area.Y + gap : area.Bottom - Height - gap);
            offset = new Point(0, top ? -way : way);
        }
        else
        {
            rest = edge switch
            {
                "bottom" => new Point(at.X - Width / 2, bar.Top - Height - gap),
                "left" => new Point(bar.Right + gap, at.Y - Height / 2),
                "right" => new Point(bar.Left - Width - gap, at.Y - Height / 2),
                _ => new Point(at.X - Width / 2, bar.Bottom + gap)
            };
            offset = edge switch { "bottom" => new Point(0, way), "left" => new Point(-way, 0), "right" => new Point(way, 0), _ => new Point(0, -way) };
        }

        rest.X = Math.Clamp(rest.X, area.X + 4, Math.Max(area.X + 4, area.Right - Width - 4));
        rest.Y = Math.Clamp(rest.Y, area.Y + 4, Math.Max(area.Y + 4, area.Bottom - Height - 4));
        Stay();

        if (Visible && !leaving)
        {
            Location = rest;
            return;
        }

        // Called back while sliding away: it turns round where it is.
        double there = Visible && leaving && look.SlideMs > 0 ? Math.Clamp(Opacity / Full, 0, 1) : 0;

        from = new Point(rest.X + offset.X, rest.Y + offset.Y);
        leaving = false;
        slidAlready = look.SlideMs * (1 - Math.Cbrt(1 - there));
        sliding.Restart();
        Opacity = look.SlideMs > 0 ? Full * there : Full;
        Location = new Point((int)Math.Round(from.X + (rest.X - from.X) * there), (int)Math.Round(from.Y + (rest.Y - from.Y) * there));

        if (!Visible)
            Show();

        Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0013);   // on top, not activated
        slide.Start();
        tick.Start();
    }

    /// <summary>The settings changed while it is up.</summary>
    public void Again()
    {
        if (!Visible)
            return;

        tintFor = null;
        Take();
        Stay();
    }

    private void Stay() => leaveAt = Environment.TickCount64 + Math.Clamp(forVolume ? look.VolumeStays : look.Seconds, 1, 30) * 1000L;

    private void Do(Action? what)
    {
        what?.Invoke();
        Stay();
        Take();
    }

    // Reads what plays into the card; false when nothing does.
    private bool Take()
    {
        state = read();

        if (state == null)
            return false;

        if (!card.Busy)
        {
            card.Title = state.Title;
            card.Artist = state.Artist;
            card.Source = state.Where;
            card.Playing = state.Playing;
            card.Position = state.Position;
            card.Length = state.Length;
            card.Volume = state.Volume;
            card.Muted = state.Muted;
        }

        card.Art = state.Art;
        card.Compact = look.Compact;
        card.DesignWidth = Math.Clamp(look.Width, 260, 600);
        card.Percent = look.Scale;
        card.Corner = look.Corners switch { 0 => 0, 1 => 4, _ => 8 };
        card.ShowArt = look.Art;
        card.ShowJumps = look.Jumps && state.Seek != null && state.Length > 1;
        card.ShowTime = look.Time;
        card.ShowVolume = look.Volume;
        card.ShowSource = look.Source;
        Colours(state.Art);
        Round();

        Size wanted = card.Wanted;

        if (wanted != ClientSize)
        {
            // Grows away from the screen's edge it is near.
            bool low = Visible && rest.Y > Screen.FromPoint(rest).WorkingArea.Height / 2;

            if (low)
                rest.Y -= wanted.Height - Height;

            ClientSize = wanted;

            if (Visible)
                Location = rest;
        }

        Opacity = slide.Enabled ? Opacity : Full;
        card.Invalidate();
        return true;
    }

    private double Full => Math.Clamp(look.Opacity, 40, 100) / 100.0;

    // Own colours first, then the picture's (when wanted), else the theme's.
    private void Colours(Image? art)
    {
        Color? surface = null, light = null;

        if (look.PictureColours && art is Bitmap picture)
        {
            if (!ReferenceEquals(tintFor, picture))
            {
                tintFor = picture;
                (tint, vivid) = ColoursOf(picture);
            }

            surface = UiColor.Mix(MenuSkin.Back, tint, 0.16f);
            light = vivid;
        }

        card.Surface = Own(look.Back) ?? surface;
        card.Ink = Own(look.Ink);
        card.Highlight = Own(look.Accent) ?? light;
        BackColor = card.Surface ?? MenuSkin.Back;
    }

    private static Color? Own(string hex)
    {
        try
        {
            return hex.Length > 0 ? ColorTranslator.FromHtml(hex) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return null;
        }
    }

    // The picture's average colour, and its liveliest one (made light or dark enough to stand out from the menu's background).
    internal static (Color Average, Color Vivid) ColoursOf(Bitmap picture)
    {
        using Bitmap small = new(picture, 12, 12);
        int r = 0, g = 0, b = 0;
        Color best = MenuSkin.Accent;
        float most = 0.12f;

        for (int y = 0; y < 12; y++)
        {
            for (int x = 0; x < 12; x++)
            {
                Color c = small.GetPixel(x, y);
                r += c.R;
                g += c.G;
                b += c.B;
                float lively = c.GetSaturation() * (1 - Math.Abs(c.GetBrightness() - 0.55f) * 1.6f);

                if (lively > most)
                {
                    most = lively;
                    best = c;
                }
            }
        }

        bool dark = MenuSkin.Back.GetBrightness() < 0.5f;

        for (int i = 0; i < 6 && Math.Abs(best.GetBrightness() - MenuSkin.Back.GetBrightness()) < 0.32f; i++)
            best = UiColor.Mix(best, dark ? Color.White : Color.Black, 0.18f);

        return (Color.FromArgb(r / 144, g / 144, b / 144), best);
    }

    private void Slide()
    {
        double lasts = Math.Max(1, look.SlideMs * (leaving ? 0.7 : 1.0));
        double part = Math.Clamp((slidAlready + sliding.Elapsed.TotalMilliseconds) / lasts, 0, 1);
        double eased = 1 - Math.Pow(1 - part, 3);
        double shown = leaving ? 1 - eased : eased;

        Location = new Point((int)Math.Round(from.X + (rest.X - from.X) * shown), (int)Math.Round(from.Y + (rest.Y - from.Y) * shown));
        Opacity = Full * shown;

        if (part < 1)
            return;

        slide.Stop();

        if (leaving)
        {
            tick.Stop();
            Hide();
        }
    }

    private void Look_()
    {
        if (menuOpen || card.Busy || Bounds.Contains(Cursor.Position))
        {
            forVolume = false;      // being used: it is an ordinary card now

            // (kept up while it is being used; when the mouse leaves it waits a moment, not the whole time again)
            leaveAt = Math.Max(leaveAt, Environment.TickCount64 + 1200);

            if (leaving)
                Pop();
        }

        if (leaving)
            return;

        if (Environment.TickCount64 >= leaveAt || !Take())
            Leave();
        else
        {
            // (looks again no later than when its time is up, so a short stay is kept to)
            tick.Interval = (int)Math.Clamp(leaveAt - Environment.TickCount64, 15, 250);
        }
    }

    /// <summary>Slides away.</summary>
    public void Leave()
    {
        if (!Visible || leaving)
            return;

        leaving = true;
        slidAlready = 0;
        sliding.Restart();
        slide.Start();
    }

    private void ShowMenu(Point at)
    {
        ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = MenuSkin.Back, ForeColor = MenuSkin.Strong, Font = MenuSkin.Font(9f) };
        BuildMenu?.Invoke(menu);

        if (menu.Items.Count == 0)
        {
            menu.Dispose();
            return;
        }

        menuOpen = true;
        menu.Closed += (_, _) =>
        {
            menuOpen = false;
            BeginInvoke(new Action(menu.Dispose));
        };
        SetForegroundWindow(Handle);
        menu.Show(card, at);
    }

    /// <summary>True while a game or video (not a maximised window, not the desktop) fills the screen in front.</summary>
    internal static bool SomethingFillsScreen()
    {
        IntPtr front = GetForegroundWindow();

        if (front == IntPtr.Zero || front == GetShellWindow() || IsZoomed(front) || !GetWindowRect(front, out Edges r))
            return false;

        System.Text.StringBuilder name = new(64);
        GetClassName(front, name, name.Capacity);

        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" || Control.FromHandle(front) is Form)
            return false;

        Rectangle screen = Screen.FromHandle(front).Bounds;

        return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tick.Dispose();
            slide.Dispose();
        }

        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Edges rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);
}
