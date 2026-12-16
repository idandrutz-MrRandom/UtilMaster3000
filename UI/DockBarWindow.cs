using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// DESKTOP BAR  (Setup > Desktop bar, Ctrl + Alt + B)
// A bar of the program's quick things that sits on an edge of the screen: top, bottom, left or right. It never takes the
// keyboard (clicking it leaves you typing where you were), can hide until the mouse touches the edge, can keep its strip of
// the screen free like the taskbar, and steps aside while something fills the screen.
//   new DockBarWindow(settings.DockBar, () => items, SaveSettings).Show();
// What is on it comes from the program (MainForm.DockBar.cs); how it looks is the bar style editor (UI/DockBarStyleWindow.cs).
// ======================================================

internal sealed class DockBarWindow : Form
{
    private readonly DockBarSettings look;
    private readonly Func<IEnumerable<BarItem>> build;
    private readonly BarStrip strip = new() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer second = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer watch = new() { Interval = 120 };
    private readonly FrameTimer sliding = new();
    private Rectangle shownAt, hiddenAt;
    private double slide = 1, slideTo = 1;          // 1 = in view, 0 = slid away (auto-hide)
    private long leftSince;
    private long nearSince;            // when the mouse came to the edge of a hidden bar (0 = not near)

    /// <summary>Where the mouse is (the tests give their own).</summary>
    internal Func<Point> MouseAt { get; set; } = () => Cursor.Position;
    private bool reserved;
    private bool aside;                // something fills the screen
    private bool menuOpen;

    /// <summary>The size was changed on the bar itself (Ctrl + wheel, or dragging its edge): remember it.</summary>
    public event Action? Edited;

    /// <summary>A part was dragged on the bar: (part, before which part, group).</summary>
    public event Action<string, string?, BarSlot>? Moved;

    /// <summary>True while the bar should be out of the way (the program's full-screen app menu is up).</summary>
    public Func<bool>? StepAside { get; set; }

    /// <summary>The right-click menu: the program adds its rows.</summary>
    public event Action<ContextMenuStrip, BarItem?>? BuildMenu;

    public DockBarWindow(DockBarSettings look, Func<IEnumerable<BarItem>> build)
    {
        this.look = look;
        this.build = build;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        Text = "UtilMaster3000 bar";
        Controls.Add(strip);

        strip.Menu += ShowMenu;
        strip.Moved += (part, before, slot) => Moved?.Invoke(part, before, slot);
        strip.Zoomed += step =>
        {
            look.IconSize = Math.Clamp(look.IconSize + step * 2, BarStrip.Smallest, 80);
            Apply();
            Edited?.Invoke();
        };
        strip.Sizing += wanted =>
        {
            look.IconSize = Math.Clamp((int)Math.Round(wanted / ScreenFactor()), BarStrip.Smallest, 80);
            strip.IconSize = wanted;
            Place();
        };
        strip.SizeDone += () =>
        {
            Apply();
            Edited?.Invoke();
        };
        strip.Stretching += Stretch;
        strip.Dragging += Drag;
        strip.PullDone += () =>
        {
            if (moving)
                Land(Cursor.Position);

            moving = stretching = false;
            DropPreview();
            Apply();
            Edited?.Invoke();
        };
        second.Tick += (_, _) => Fill();
        watch.Tick += (_, _) => Watch();
        sliding.Tick += (_, _) => SlideOn();
        Theme.Configured += Apply;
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

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Apply();
        second.Start();
        watch.Start();
    }

    private bool Upright => look.Edge is "left" or "right";

    private bool KeepsSpace => look.Windows == "space" && !look.AutoHide && !look.Floating;

    // A maximised window in front on the bar's screen: its minimise / maximise / close buttons are at the top right.
    private bool MaximisedInFront()
    {
        IntPtr front = GetForegroundWindow();

        return front != IntPtr.Zero && front != Handle && IsZoomed(front) && Screen.FromHandle(front).DeviceName == Home.DeviceName;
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

    /// <summary>The look or the place changed: take it all again.</summary>
    public void Apply()
    {
        if (IsDisposed)
            return;

        strip.Vertical = Upright;
        strip.IconSize = (int)Math.Round(look.IconSize * ScreenFactor());
        strip.TextPercent = look.TextPercent;
        strip.Spacing = look.Spacing;
        strip.Grip = look.Edge switch { "bottom" => DockStyle.Top, "left" => DockStyle.Right, "right" => DockStyle.Left, _ => DockStyle.Bottom };
        strip.CornerRadius = look.Radius;
        strip.Surface = Own(look.Back);
        strip.Ink = Own(look.Ink);
        strip.Highlight = Own(look.Accent);
        BackColor = strip.Surface ?? MenuSkin.Back;
        Opacity = Math.Clamp(look.Opacity, 30, 100) / 100.0;
        // (kept while it is still wanted: giving the strip back and taking it again made every window jump)
        if (!KeepsSpace)
            Reserve(false);

        slide = 1;
        Fill();
        Place();
    }

    // The bar's size is meant for a screen 1080 pixels high; a taller one shows it bigger.
    private double ScreenFactor() => look.AutoScale ? Math.Clamp(Home.Bounds.Height / 1080.0, 0.85, 2.0) : 1.0;

    /// <summary>Takes the items again now (after the program changed what is on the bar).</summary>
    public void Refill()
    {
        if (aside)
            return;

        Fill();
        Place();
    }

    private void Fill()
    {
        // (out of sight over a full-screen game: nothing is built, so the song, volume and app lists are not read meanwhile)
        if (menuOpen || strip.Busy || aside)
            return;

        int before = look.Fit ? strip.NaturalLength() : 0;
        strip.SetItems(build());

        if (look.Fit && Math.Abs(strip.NaturalLength() - before) > 2)
            Place();
    }

    private Screen Home => look.Monitor > 0 && look.Monitor < Screen.AllScreens.Length ? Screen.AllScreens[look.Monitor] : Screen.PrimaryScreen ?? Screen.AllScreens[0];

    private void Place()
    {
        Screen screen = Home;
        bool reserve = KeepsSpace;
        Rectangle area = screen.WorkingArea;
        int thick = strip.Thickness, gap = Math.Clamp(look.Gap, 0, 60);

        if (reserve)
            area = Reserve(true, thick + gap * 2, screen);

        int along = Upright ? area.Height - gap * 2 : area.Width - gap * 2;
        int length = look.Fit ? Math.Min(along, strip.NaturalLength())
            : look.LengthPx > 0 ? Math.Clamp(look.LengthPx, Shortest, Math.Max(Shortest, along))
            : along * Math.Clamp(look.LengthPercent, 20, 100) / 100;
        int free = Math.Max(0, (Upright ? area.Height : area.Width) - length);
        int offset = look.Along switch { "start" => Math.Min(gap, free), "end" => Math.Max(0, free - gap), "custom" => Math.Clamp(look.Offset, 0, free), _ => free / 2 };
        int start = (Upright ? area.Y : area.X) + offset;

        // With reserved space the area is the bar's own strip; otherwise it is measured in from the screen's edge.
        shownAt = look.Edge switch
        {
            "bottom" => new Rectangle(start, area.Bottom - thick - gap, length, thick),
            "left" => new Rectangle(area.X + gap, start, thick, length),
            "right" => new Rectangle(area.Right - thick - gap, start, thick, length),
            _ => new Rectangle(start, area.Y + gap, length, thick)
        };

        // Put somewhere by hand: exactly there (kept on the screen), with nothing to slide away to.
        if (look.Floating)
        {
            Size size = Upright ? new Size(thick, length) : new Size(length, thick);
            shownAt = new Rectangle(
                area.X + Math.Clamp(look.FloatX, 0, Math.Max(0, area.Width - size.Width)),
                area.Y + Math.Clamp(look.FloatY, 0, Math.Max(0, area.Height - size.Height)), size.Width, size.Height);
            hiddenAt = shownAt;
            Move_();
            return;
        }

        // Slid away: only a sliver stays on the screen.
        hiddenAt = shownAt;

        int peek = Math.Clamp(look.Peek, 0, 10);

        switch (look.Edge)
        {
            case "bottom": hiddenAt.Y = screen.WorkingArea.Bottom - peek; break;
            case "left": hiddenAt.X = screen.WorkingArea.X - thick + peek; break;
            case "right": hiddenAt.X = screen.WorkingArea.Right - peek; break;
            default: hiddenAt.Y = screen.WorkingArea.Y - thick + peek; break;
        }

        Move_();
    }

    private void Move_()
    {
        double eased = slide * slide * (3 - 2 * slide);
        Rectangle next = new(
            (int)Math.Round(hiddenAt.X + (shownAt.X - hiddenAt.X) * eased),
            (int)Math.Round(hiddenAt.Y + (shownAt.Y - hiddenAt.Y) * eased),
            shownAt.Width, shownAt.Height);

        if (next == Bounds)
            return;

        bool resized = next.Size != Size;
        Bounds = next;

        if (!resized && Region != null)
            return;

        using System.Drawing.Drawing2D.GraphicsPath shape = Draw.Rounded(new Rectangle(0, 0, Width, Height), MenuSkin.Scale(Math.Clamp(look.Radius, 0, 40)));
        Region? old = Region;
        Region = look.Radius > 0 ? new Region(shape) : null;
        old?.Dispose();
    }

    // ---------------------------------------------------------------- pulled with the mouse

    private bool moving, stretching;
    private Rectangle pulledFrom;
    private int Shortest => MenuSkin.Scale(160);

    private void Begin()
    {
        if (moving || stretching)
            return;

        pulledFrom = shownAt;
        Reserve(false);   // the kept space is given back while the bar is in the hand
    }

    private void Show_(Rectangle at)
    {
        shownAt = hiddenAt = at;
        slide = 1;
        Move_();
        strip.Update();
    }

    // An end is dragged: the other end stays where it is.
    private void Stretch(int end, Point went)
    {
        Begin();
        stretching = true;

        Rectangle screen = Home.WorkingArea, from = pulledFrom;
        bool up = Upright;
        int first = up ? from.Y : from.X, last = up ? from.Bottom : from.Right;
        int low = up ? screen.Y : screen.X, high = up ? screen.Bottom : screen.Right;
        int delta = up ? went.Y : went.X;

        if (end < 0)
            first = Math.Clamp(first + delta, low, Math.Max(low, last - Shortest));
        else
            last = Math.Clamp(last + delta, Math.Min(high, first + Shortest), high);

        look.Fit = false;
        look.LengthPx = last - first;

        if (look.Floating)
        {
            if (up)
                look.FloatY = first - screen.Y;
            else
                look.FloatX = first - screen.X;
        }
        else
        {
            look.Along = "custom";
            look.Offset = first - low;
        }

        Show_(up ? new Rectangle(from.X, first, from.Width, last - first) : new Rectangle(first, from.Y, last - first, from.Height));
    }

    private void Drag(Point went)
    {
        Begin();
        moving = true;
        Rectangle to = pulledFrom;
        to.Offset(went);
        Show_(to);
        Preview(Cursor.Position);
    }

    // While the bar is in the hand: a see-through shape where it will snap to if let go now.
    private FadeGhost? preview;
    private Rectangle previewed;

    private void Preview(Point mouse)
    {
        Screen screen = Screen.FromPoint(mouse);
        (string edge, string along) = SnapAt(mouse, screen.WorkingArea);
        Rectangle at = edge.Length == 0 ? Rectangle.Empty : SnapRect(screen.WorkingArea, edge, along);

        if (at == previewed)
            return;

        previewed = at;
        preview?.Dispose();
        preview = null;

        if (at.IsEmpty)
            return;

        using Bitmap shape = new(at.Width, at.Height);

        using (Graphics g = Graphics.FromImage(shape))
        {
            g.Clear(strip.Highlight ?? MenuSkin.Accent);
            using Pen edgeLine = new(MenuSkin.Strong, 3);
            g.DrawRectangle(edgeLine, 1, 1, at.Width - 3, at.Height - 3);
        }

        preview = FadeGhost.TryFromBitmap(shape, at.Location, 110);
        Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0013);   // the bar in the hand stays above its preview (not activated)
    }

    private void DropPreview()
    {
        preview?.Dispose();
        preview = null;
        previewed = Rectangle.Empty;
    }

    // ---------------------------------------------------------------- the twelve places it snaps to

    /// <summary>
    /// Where a bar let go with the mouse here snaps: an edge (top, bottom, left, right) and a place along it (start, center,
    /// end) - twelve places; ("", "") in the middle of the screen, where it stays floating.
    /// </summary>
    internal static (string Edge, string Along) SnapAt(Point mouse, Rectangle area)
    {
        int reach = Math.Max(140, Math.Min(area.Width, area.Height) / 5);

        (string Edge, int Far)[] edges =
        {
            ("top", mouse.Y - area.Top), ("bottom", area.Bottom - mouse.Y), ("left", mouse.X - area.Left), ("right", area.Right - mouse.X)
        };

        (string edge, int far) = edges.MinBy(e => e.Far);

        if (far > reach)
            return ("", "");

        double part = edge is "left" or "right"
            ? (mouse.Y - area.Top) / (double)Math.Max(1, area.Height)
            : (mouse.X - area.Left) / (double)Math.Max(1, area.Width);

        return (edge, part < 1 / 3.0 ? "start" : part < 2 / 3.0 ? "center" : "end");
    }

    // A bar that fills (most of) its edge has no start, middle or end: snapped, it becomes as long as what is on it.
    private bool TooLongToPlace(int edgeLength) => !look.Fit &&
        (look.LengthPx > 0 ? look.LengthPx >= edgeLength * 7 / 10 : look.LengthPercent >= 70);

    private Rectangle SnapRect(Rectangle area, string edge, string along)
    {
        bool up = edge is "left" or "right";
        int gap = Math.Clamp(look.Gap, 0, 60);
        int thick = MenuSkin.Scale(strip.IconSize + (up ? 30 : 18));
        int whole = up ? area.Height : area.Width, room = whole - gap * 2;
        int length = look.Fit || TooLongToPlace(whole) ? strip.NaturalLength(up)
            : look.LengthPx > 0 ? look.LengthPx
            : room * Math.Clamp(look.LengthPercent, 20, 100) / 100;
        length = Math.Clamp(length, Math.Min(Shortest, room), room);

        int free = whole - length;
        int offset = along switch { "start" => Math.Min(gap, free), "end" => Math.Max(0, free - gap), _ => free / 2 };
        int first = (up ? area.Y : area.X) + offset;

        return edge switch
        {
            "bottom" => new Rectangle(first, area.Bottom - thick - gap, length, thick),
            "left" => new Rectangle(area.X + gap, first, thick, length),
            "right" => new Rectangle(area.Right - thick - gap, first, thick, length),
            _ => new Rectangle(first, area.Y + gap, length, thick)
        };
    }

    /// <summary>Puts the bar in one of the twelve places.</summary>
    internal void SnapTo(string edge, string along)
    {
        Rectangle area = Home.WorkingArea;

        if (TooLongToPlace(edge is "left" or "right" ? area.Height : area.Width))
        {
            look.Fit = true;
            look.LengthPx = 0;
        }

        look.Floating = false;
        look.Edge = edge;
        look.Along = along;
    }

    // Let go: near an edge of a screen it snaps to one of its three places there; in the middle it stays floating.
    private void Land(Point mouse)
    {
        Screen screen = Screen.FromPoint(mouse);
        Rectangle area = screen.WorkingArea;
        (string edge, string along) = SnapAt(mouse, area);
        int index = Array.FindIndex(Screen.AllScreens, s => s.DeviceName == screen.DeviceName);
        look.Monitor = screen.Primary ? 0 : Math.Max(0, index);

        if (edge.Length > 0)
        {
            SnapTo(edge, along);
            return;
        }

        look.Floating = true;
        look.FloatX = Bounds.X - area.X;
        look.FloatY = Bounds.Y - area.Y;
    }

    // ---------------------------------------------------------------- auto-hide and full screen

    private void Watch()
    {
        bool full = (StepAside?.Invoke() ?? false) || (look.HideForFullscreen && FullScreenInFront());

        if (full != aside)
        {
            aside = full;
            Visible = !full;

            if (!full)
                Refill();       // (it was not kept up to date while out of sight)
        }

        if (aside)
        {
            sliding.Stop();
            return;
        }

        bool maximised = MaximisedInFront();
        bool hides = !look.Floating && (look.AutoHide || look.Windows == "dodge" && maximised);

        if (!hides)
        {
            sliding.Stop();

            if (slide < 1)
            {
                slide = 1;
                Move_();
            }

            watch.Interval = 400;
            return;
        }

        Point mouse = MouseAt();
        // Going for a maximised window's close button must not call the bar over it.
        bool atButtons = maximised && look.Edge == "top" && slide <= 0.01 && mouse.X >= Home.WorkingArea.Right - MenuSkin.Scale(170);
        bool forced = menuOpen || strip.Busy;
        bool near = forced || !atButtons && Wants(mouse, shownAt, Home.WorkingArea, look.Edge, look.Reveal, slide > 0.01);
        bool wanted = near;

        // A hidden bar waits for the mouse to stay near the edge for a while (it is not called by passing the mouse over it).
        if (near && !forced && slide <= 0.01 && look.OpenDelay > 0)
        {
            if (nearSince == 0)
                nearSince = Environment.TickCount64;

            wanted = Environment.TickCount64 - nearSince >= Math.Clamp(look.OpenDelay, 0, 10000);
        }
        else
            nearSince = 0;

        if (wanted)
            leftSince = 0;
        else if (leftSince == 0)
            leftSince = Environment.TickCount64;

        slideTo = wanted || slide >= 1 && Environment.TickCount64 - leftSince < Math.Clamp(look.HideDelay, 0, 10000) ? 1 : 0;

        if (slide != slideTo)
            sliding.Start();

        watch.Interval = sliding.Enabled || nearSince != 0 ? 30 : 120;        // (quicker to notice a change of mind)
    }

    // The slide itself, at the screen's refresh rate.
    private void SlideOn()
    {
        double step = sliding.Elapsed / 80.0;
        slide = slideTo > slide ? Math.Min(slideTo, slide + step) : Math.Max(slideTo, slide - step);
        Move_();

        if (slide == slideTo)
            sliding.Stop();
    }

    /// <summary>
    /// Whether a hidden bar should be (or stay) in view for this mouse position: near its edge of the screen, along the bar;
    /// or, while it shows, anywhere on it and in the gap between it and the edge.
    /// </summary>
    internal static bool Wants(Point mouse, Rectangle bar, Rectangle screen, string edge, int reveal, bool showing)
    {
        const int Slack = 40;   // a bar that is shorter than its edge still answers a little past its ends
        reveal = Math.Clamp(reveal, 1, 200);

        bool near = edge switch
        {
            "bottom" => mouse.Y >= screen.Bottom - reveal && mouse.Y < screen.Bottom + 4 && mouse.X >= bar.Left - Slack && mouse.X <= bar.Right + Slack,
            "left" => mouse.X <= screen.Left + reveal && mouse.X >= screen.Left - 4 && mouse.Y >= bar.Top - Slack && mouse.Y <= bar.Bottom + Slack,
            "right" => mouse.X >= screen.Right - reveal && mouse.X < screen.Right + 4 && mouse.Y >= bar.Top - Slack && mouse.Y <= bar.Bottom + Slack,
            _ => mouse.Y <= screen.Top + reveal && mouse.Y >= screen.Top - 4 && mouse.X >= bar.Left - Slack && mouse.X <= bar.Right + Slack
        };

        if (near || !showing)
            return near;

        Rectangle whole = edge switch
        {
            "bottom" => Rectangle.FromLTRB(bar.Left, bar.Top, bar.Right, screen.Bottom),
            "left" => Rectangle.FromLTRB(screen.Left, bar.Top, bar.Right, bar.Bottom),
            "right" => Rectangle.FromLTRB(bar.Left, bar.Top, screen.Right, bar.Bottom),
            _ => Rectangle.FromLTRB(bar.Left, screen.Top, bar.Right, bar.Bottom)
        };

        return Rectangle.Inflate(whole, 10, 10).Contains(mouse);
    }

    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Native4 rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);

    [StructLayout(LayoutKind.Sequential)]
    private struct Native4 { public int Left, Top, Right, Bottom; }

    private bool FullScreenInFront()
    {
        IntPtr front = GetForegroundWindow();

        // (a maximised window is not "full screen", even when it covers it because the taskbar hides itself)
        if (front == IntPtr.Zero || front == Handle || front == GetShellWindow() || IsZoomed(front) || !GetWindowRect(front, out Native4 r))
            return false;

        System.Text.StringBuilder name = new(64);
        GetClassName(front, name, name.Capacity);

        // The desktop itself fills the screen too, and so does this program's app menu.
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" || Control.FromHandle(front) is Form)
            return false;

        Rectangle screen = Home.Bounds;

        return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
    }

    // ---------------------------------------------------------------- keeping a strip of the screen free (an "app bar")

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public IntPtr Window;
        public uint Callback;
        public uint Edge;
        public Native4 Rect;
        public IntPtr Param;
    }

    [DllImport("shell32.dll")] private static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);

    private AppBarData Bar() => new() { Size = Marshal.SizeOf<AppBarData>(), Window = Handle, Callback = 0x0400 + 77 };

    private Rectangle Reserve(bool on, int thick = 0, Screen? screen = null)
    {
        AppBarData data = Bar();

        if (!on)
        {
            if (reserved)
                SHAppBarMessage(1 /* ABM_REMOVE */, ref data);

            reserved = false;
            reservedFor = null;
            return Rectangle.Empty;
        }

        if (!reserved)
        {
            SHAppBarMessage(0 /* ABM_NEW */, ref data);
            reserved = true;
        }

        Rectangle all = screen!.Bounds;
        data.Edge = look.Edge switch { "left" => 0u, "top" => 1u, "right" => 2u, _ => 3u };
        data.Rect = new Native4 { Left = all.Left, Top = all.Top, Right = all.Right, Bottom = all.Bottom };

        // Told to Windows only when it changed: every call makes the shell recount the work area and tell every window, which a
        // running game feels as a hitch (and the bar refills each time a song changes).
        if (reservedFor is { } kept && kept.Edge == look.Edge && kept.Thick == thick && kept.Screen == all)
            return reservedRect;

        SHAppBarMessage(2 /* ABM_QUERYPOS */, ref data);

        switch (look.Edge)
        {
            case "left": data.Rect.Right = data.Rect.Left + thick; break;
            case "right": data.Rect.Left = data.Rect.Right - thick; break;
            case "bottom": data.Rect.Top = data.Rect.Bottom - thick; break;
            default: data.Rect.Bottom = data.Rect.Top + thick; break;
        }

        SHAppBarMessage(3 /* ABM_SETPOS */, ref data);

        reservedRect = Rectangle.FromLTRB(data.Rect.Left, data.Rect.Top, data.Rect.Right, data.Rect.Bottom);
        reservedFor = (look.Edge, thick, all);

        return reservedRect;
    }

    private (string Edge, int Thick, Rectangle Screen)? reservedFor;
    private Rectangle reservedRect;

    // ---------------------------------------------------------------- the menu

    private void ShowMenu(BarItem? item, Point at)
    {
        ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = MenuSkin.Back, ForeColor = MenuSkin.Strong, Font = MenuSkin.Font(9f) };
        BuildMenu?.Invoke(menu, item);
        menuOpen = true;
        SetForegroundWindow(Handle);   // only for the menu: a click elsewhere then closes it
        menu.Closed += (_, _) => BeginInvoke(new Action(() =>
        {
            menuOpen = false;
            menu.Dispose();
        }));
        menu.Show(at);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Theme.Configured -= Apply;
        DropPreview();
        Reserve(false);
        second.Dispose();
        watch.Dispose();
        sliding.Dispose();
        base.OnFormClosed(e);
    }
}
