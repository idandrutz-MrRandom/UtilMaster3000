using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace UtilMaster3000;

// ======================================================
// APP MENU  (Ctrl + Alt + A, Tools > App menu)
// A full-screen menu of the program's tools, like Ubuntu's app screen: a search box on top, a grid of icons in pages, a bar of
// favourites on a side, All / Favourites at the bottom. Right-click an icon for favourite, hide, own picture, own name; drag to
// reorder; the cog at the top right changes the look. Esc or a click on empty space closes it.
//   new AppGridWindow(tools, settings.AppGrid, SaveSettings).Show();
// The tools themselves are given by the program (see MainForm.AppGrid.cs); the grid is the UI kit's IconGrid.
// ======================================================

/// <summary>A tool or an installed app in the app menu: Run is called after the menu has closed. An app has the path its icon comes from.</summary>
internal sealed record AppTool(string Id, string Name, string Glyph, Color Tint, Action Run, string? IconPath = null)
{
    public bool IsApp => IconPath != null;

    /// <summary>A search result that answers what was typed (a sum, a command): listed before matching names.</summary>
    public bool First { get; init; }

    /// <summary>Runs only once the menu is off the screen (screenshots, recording, the colour picker); anything else starts
    /// at the click, while the menu is still fading.</summary>
    public bool Clear { get; init; }

    /// <summary>Other words the search finds it by ("youtube" for UtilTube).</summary>
    public string Words { get; init; } = "";

    /// <summary>How well a search matches: 0 the name starts with it, 1 the name holds it, 2 one of its other words starts with it
    /// (from three letters, so one or two do not bring up everything); -1 not at all.</summary>
    public int Match(string name, string text) =>
        name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0
        : name.Contains(text, StringComparison.OrdinalIgnoreCase) ? 1
        : text.Length >= 3 && (" " + Words).Contains(" " + text, StringComparison.OrdinalIgnoreCase) ? 2
        : -1;
}

internal sealed class AppGridWindow : Form
{
    private IReadOnlyList<AppTool> tools;

    /// <summary>The program's own search for the words typed (the small menu's); its results join the matching tools.</summary>
    public Func<string, IReadOnlyList<AppTool>>? Search { get; set; }

    private IReadOnlyList<AppTool> found = Array.Empty<AppTool>();     // what the last search added
    private readonly AppGridSettings look;
    private readonly Action save;
    private readonly IconGrid grid = new();
    private readonly IconGrid dock = new() { ShowLabels = false, CanReorder = true };
    private readonly TabStrip tabs = new();
    private readonly Panel searchBox = new();
    private readonly TextBox search = new() { BorderStyle = BorderStyle.None, PlaceholderText = "Type to search..." };
    private readonly Label cog = new() { Text = "", TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
    // Kept hidden after closing (AppGridSettings.KeepReady), so the next opening is only a repaint.
    private Bitmap? screenShot;
    private Bitmap? backdrop, baseLayer;        // baseLayer: the part of the background that does not depend on the screen
    private string baseKey = "";
    private readonly FrameTimer fade = new();
    private readonly System.Diagnostics.Stopwatch fadeClock = new();
    private bool leaving, closingForReal, built;
    private readonly bool photograph;
    private readonly Dictionary<string, Image> pictures = new();
    private bool dialogOpen;
    private Action? afterClose;

    public AppGridWindow(IReadOnlyList<AppTool> tools, AppGridSettings look, Action save, Screen? screen = null, bool photograph = true)
    {
        this.tools = tools;
        this.look = look;
        this.save = save;
        screen ??= Screen.FromPoint(Cursor.Position);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        PlaceOn(screen);
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        Text = "UtilMaster3000 app menu";

        this.photograph = photograph;
        screenShot = Shot(screen);

        grid.Backdrop = dock.Backdrop = PaintSlice;
        grid.Activated += Open;
        dock.Activated += Open;
        grid.ContextRequested += (item, at) => ItemMenu(item, at);
        dock.ContextRequested += (item, at) => ItemMenu(item, at);
        grid.EmptyClicked += Close;
        // Dragging an icon onto the favourites bar (or the Favourites tab) keeps it there; dragging one off the bar removes it.
        grid.CarriedOutside += Carry;
        dock.CarriedOutside += Carry;
        grid.DroppedOutside += (item, at) => DropFromGrid(item, at);
        dock.DroppedOutside += (item, at) => DropFromDock(item, at);
        grid.Moved += (id, to) => Reordered(grid, id, to, favourites: tabs.SelectedIndex == FavouritesTab);
        dock.Moved += (id, to) => Reordered(dock, id, to, favourites: true);

        tabs.SetTabs(new[] { "All", "Apps", "Tools", "Favourites" });
        tabs.SelectedChanged += _ => Fill();

        search.TextChanged += (_, _) => Fill();
        searchBox.Controls.Add(search);
        searchBox.Click += (_, _) => search.Focus();

        cog.Click += (_, _) => ShowSettings();

        Controls.AddRange(new Control[] { grid, dock, tabs, searchBox, cog });

        fade.Tick += (_, _) => FadeStep();

        Theme.Configured += Apply;
        built = true;
        Apply();
    }

    /// <summary>True while the menu is up (not hidden and not on its way out).</summary>
    public bool Up => Visible && !leaving;

    // The screen as it is now, only when the background needs a still one.
    private Bitmap? Shot(Screen screen) => photograph && !Live && (look.SeeThrough > 0 || look.Background == "desktop") ? Photograph(screen.Bounds) : null;

    // ---- what is behind, moving ----
    // The menu's own background is then cut out (the key colour is see-through to Windows), and under it lies a window of its own
    // with the background at less than full strength: Windows mixes the live screen into it. The icons stay solid.

    private bool Live => look.LiveBehind && (look.SeeThrough > 0 || look.Background == "desktop");

    // How solid that window under the menu is.
    private double Cover
    {
        get
        {
            if (!Live)
                return 1;

            double through = 1 - Math.Clamp(look.SeeThrough, 0, 95) / 100.0;

            // "Your screen" as the background: the theme's colour laid over it as strongly as it is darkened.
            return look.Background == "desktop" ? Math.Clamp(look.Dim, 5, 95) / 100.0 * through : through;
        }
    }

    private MenuShade? behind;
    private IconGrid? pressedIn;
    private Color key;

    private void ShowBehind()
    {
        if (!Live)
        {
            behind?.Hide();
            return;
        }

        behind ??= new MenuShade(g => PaintPart(g, Bounds), BehindMouse);
        behind.Bounds = Bounds;
        behind.Opacity = Opacity * Cover;

        if (!behind.Visible)
            behind.Show();

        // Right under the menu.
        if (Visible)
            Native.SetWindowPos(behind.Handle, Handle, 0, 0, 0, 0, 0x0013);

        behind.Invalidate();
        behind.Update();
    }

    private void PaintPart(Graphics g, Rectangle onScreen)
    {
        if (backdrop == null)
            g.Clear(Theme.Background);
        else
            g.DrawImage(backdrop, new Rectangle(Point.Empty, onScreen.Size), Under(onScreen), GraphicsUnit.Pixel);
    }

    // The see-through parts of the menu let the mouse through to the window under it, which hands it back.
    private void BehindMouse(string what, MouseEventArgs e, Point screen)
    {
        if (what == "wheel")
        {
            grid.Wheel(e.Delta);
            return;
        }

        IconGrid? under = pressedIn ?? new[] { dock, grid }.FirstOrDefault(c => c.Visible && c.RectangleToScreen(c.ClientRectangle).Contains(screen));

        if (what == "down")
            pressedIn = under;
        else if (what == "up")
            pressedIn = null;

        if (under != null)
            under.Pass(what, e.Button, under.PointToClient(screen));
        else if (what == "move")
        {
            grid.Pass("leave", MouseButtons.None, Point.Empty);
            dock.Pass("leave", MouseButtons.None, Point.Empty);
        }
        else if (what == "up" && e.Button == MouseButtons.Left)
            Close();
    }

    // The colour that is cut out: close to the background (so the soft edges of letters blend into it), but one nothing else has.
    private Color KeyFor(Bitmap picture)
    {
        using Bitmap one = new(1, 1);

        using (Graphics g = Graphics.FromImage(one))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(picture, 0, 0, 1, 1);
        }

        Color average = one.GetPixel(0, 0);
        Color made = Color.FromArgb(Math.Min(250, average.R + 2), average.G, Math.Min(250, average.B + 5));

        return made.ToArgb() == Theme.Background.ToArgb() ? Color.FromArgb(made.R, made.G + 1, made.B) : made;
    }

    // ---- where it goes ----
    // A window that covers a whole screen is taken for a full-screen program: Windows then pushes the taskbar away and
    // brings it back afterwards, which flickered at the end of the fade. So the menu itself stops at the taskbar, and the
    // shading over the taskbar is a thin window of its own (MenuShade) that fades in step with it. The background is
    // made for the whole screen and each of the two shows its own part, so it looks like one.

    private Rectangle screenArea;       // the whole screen the menu is on
    private Rectangle strip;            // where the taskbar is to be shaded (empty: nowhere)
    private MenuShade? shade;

    private void PlaceOn(Screen screen)
    {
        screenArea = screen.Bounds;
        Rectangle taskbar = TaskbarOn(screen);
        Rectangle clear = Beside(screenArea, taskbar, screen.WorkingArea);

        // (a taskbar that hides itself leaves nothing beside it: one pixel short is then no full screen either)
        Bounds = clear != screenArea ? clear : new Rectangle(screenArea.X, screenArea.Y, screenArea.Width, screenArea.Height - 1);

        Rectangle bar = Rectangle.Intersect(screenArea, taskbar);
        strip = look.ShadeTaskbar && Math.Min(bar.Width, bar.Height) >= 8 ? bar : Rectangle.Empty;
    }

    // The part of the screen-sized background that lies under a place on the screen.
    private Rectangle Under(Rectangle onScreen) => new(onScreen.X - screenArea.X, onScreen.Y - screenArea.Y, onScreen.Width, onScreen.Height);

    private void ShowShade()
    {
        if (strip.IsEmpty)
        {
            shade?.Hide();
            return;
        }

        shade ??= new MenuShade(g => PaintPart(g, strip), (what, _, _) =>
        {
            if (what == "down")
                Close();
        });

        shade.Bounds = strip;
        shade.Opacity = Opacity * Cover;

        if (!shade.Visible)
            shade.Show();

        shade.OnTop();
        shade.Invalidate();
        shade.Update();
    }

    /// <summary>The screen without the taskbar's strip. Without a taskbar to be found: the working area.</summary>
    internal static Rectangle Beside(Rectangle screen, Rectangle taskbar, Rectangle workingArea)
    {
        Rectangle bar = Rectangle.Intersect(screen, taskbar);

        if (bar.IsEmpty)
            return taskbar.IsEmpty ? workingArea : screen;      // (a taskbar elsewhere: nothing to leave free here)

        if (bar.Width >= bar.Height)
            return bar.Top > screen.Top + screen.Height / 2
                ? Rectangle.FromLTRB(screen.Left, screen.Top, screen.Right, bar.Top)
                : Rectangle.FromLTRB(screen.Left, bar.Bottom, screen.Right, screen.Bottom);

        return bar.Left > screen.Left + screen.Width / 2
            ? Rectangle.FromLTRB(screen.Left, screen.Top, bar.Left, screen.Bottom)
            : Rectangle.FromLTRB(bar.Right, screen.Top, screen.Right, screen.Bottom);
    }

    // The taskbar of this screen (empty when there is none to be found).
    private static Rectangle TaskbarOn(Screen screen)
    {
        IntPtr bar = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
        Rectangle found = Rectangle.Empty;

        while (bar != IntPtr.Zero)
        {
            if (GetWindowRect(bar, out Edges r))
            {
                found = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);

                if (found.IntersectsWith(screen.Bounds) && Screen.FromRectangle(found).DeviceName == screen.DeviceName)
                    return found;
            }

            bar = FindWindowEx(IntPtr.Zero, bar, "Shell_SecondaryTrayWnd", null);
        }

        return found;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetProp(Handle, "NonRudeHWND", (IntPtr)1);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        RemoveProp(Handle, "NonRudeHWND");
        base.OnHandleDestroyed(e);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Edges rect);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern bool SetProp(IntPtr window, string name, IntPtr value);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr RemoveProp(IntPtr window, string name);

    /// <summary>Brings a menu that was kept ready back up, as new: on the mouse's screen, nothing typed, the first tab.</summary>
    public void Reopen(IReadOnlyList<AppTool> now)
    {
        tools = now;
        Screen screen = Screen.FromPoint(Cursor.Position);
        screenShot?.Dispose();
        screenShot = Shot(screen);
        leaving = false;
        fade.Stop();

        built = false;                      // (one layout below, not one for each change on the way)
        PlaceOn(screen);

        if (search.TextLength > 0)
            search.Clear();

        tabs.SelectedIndex = 0;
        built = true;
        Apply();

        BeginFadeIn();
        ShowBehind();       // (first, so the menu never shows over a bare screen)
        Show();
        Update();
        ShowBehind();
        ShowShade();
        TakeKeyboard();
    }

    // Typing must land in the search box. A window shown again from the background is not simply given the keyboard
    // (the same way the launcher takes it: joined for a moment to whoever has it now).
    private void TakeKeyboard()
    {
        Activate();
        IntPtr front = Native.GetForegroundWindow();

        if (front != Handle)
        {
            uint other = front == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(front, out _);
            uint mine = Native.GetCurrentThreadId();
            bool joined = other != 0 && other != mine && Native.AttachThreadInput(mine, other, true);

            try
            {
                Native.SetForegroundWindow(Handle);
            }
            finally
            {
                if (joined)
                    Native.AttachThreadInput(mine, other, false);
            }
        }

        search.Focus();
    }

    // Visible from the first frame and solid within a tenth of a second.
    private void BeginFadeIn()
    {
        if (Theme.AnimationScale >= 30)
        {
            Opacity = 1;
            return;
        }

        Opacity = 0.45;
        fadeClock.Restart();
        fade.Start();
    }

    // Away at once: what was clicked starts now, the menu fades out over it (fastest at the start), then it is hidden.
    private void Dismiss()
    {
        if (leaving)
            return;

        leaving = true;
        Action? run = afterClose;
        bool clear = clearFirst;
        afterClose = null;
        clearFirst = false;

        // A screen tool is waiting for a clear screen: the menu goes quickly then.
        fadeLasts = clear ? Math.Min(look.CloseMs, 80) : look.CloseMs;

        if (run != null && !clear)
            run();

        afterGone = clear ? run : null;

        if (Theme.AnimationScale >= 30 || look.CloseMs <= 0)
        {
            Gone();
            return;
        }

        fadeFrom = Opacity;
        fadeClock.Restart();
        fade.Start();
    }

    private double fadeFrom = 1;
    private bool clearFirst;
    private int fadeLasts;
    private Action? afterGone;

    private void FadeStep()
    {
        if (IsDisposed)
            return;

        double lasts = leaving ? Math.Clamp(fadeLasts, 1, 1000) : 90;
        double t = Math.Min(1, fadeClock.Elapsed.TotalMilliseconds / lasts);
        double eased = 1 - (1 - t) * (1 - t) * (1 - t);

        Opacity = leaving ? fadeFrom * (1 - eased) : 0.45 + 0.55 * eased;

        if (shade is { Visible: true })
            shade.Opacity = Opacity * Cover;

        if (behind is { Visible: true })
            behind.Opacity = Opacity * Cover;

        if (t < 1)
            return;

        fade.Stop();

        if (leaving)
            Gone();
    }

    private void Gone()
    {
        fade.Stop();
        shade?.Hide();
        Hide();
        behind?.Hide();
        pressedIn = null;
        leaving = false;
        screenShot?.Dispose();
        screenShot = null;

        Action? run = afterGone;
        afterGone = null;
        run?.Invoke();

        if (!look.KeepReady)
        {
            closingForReal = true;
            Close();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);

        // Closing it by hand fades and hides it; the program ending (or "keep ready" off) really closes it.
        if (!closingForReal && e.CloseReason == CloseReason.UserClosing && Visible)
        {
            e.Cancel = true;
            Dismiss();
        }
    }

    // ---------------------------------------------------------------- look

    private void Apply()
    {
        if (!built)
            return;

        // (the taskbar setting may just have changed)
        if (Visible)
        {
            built = false;
            PlaceOn(Screen.FromControl(this));
            built = true;
        }

        if (backdrop != baseLayer)
            backdrop?.Dispose();

        backdrop = MakeBackdrop();
        laidFor = ClientSize;
        key = KeyFor(backdrop);
        BackColor = Live ? key : Theme.Background;
        TransparencyKey = Live ? key : Color.Empty;

        searchBox.BackColor = search.BackColor = Theme.Mix(Theme.Background, Theme.Text, 0.14f);
        search.ForeColor = Theme.Strong;
        search.Font = MenuSkin.Font(11f);
        cog.Font = MenuSkin.Icons(15f);
        cog.ForeColor = Theme.Strong;
        cog.BackColor = searchBox.BackColor;

        grid.Columns = Math.Clamp(look.Columns, 3, 12);
        grid.IconSize = Math.Clamp(look.IconSize, 32, 128);
        grid.ShowLabels = look.Labels;
        grid.Smooth = look.Smooth;
        grid.SoftText = dock.SoftText = Live;
        grid.ScrollStep = look.ScrollStep;
        dock.IconSize = Math.Clamp(look.IconSize * 2 / 3, 28, 72);
        tabs.Font = MenuSkin.Font(9.5f);

        Arrange();
        Fill();
        Invalidate(true);

        // (the settings changed while it is up)
        if (Visible)
        {
            ShowBehind();
            ShowShade();
        }
    }

    private void Arrange()
    {
        Size area = ClientSize;
        int top = MenuSkin.Scale(96), bottom = MenuSkin.Scale(86);
        bool side = look.Dock is "left" or "right";
        bool docked = look.Dock != "off";   // (a control reads as not visible until its window is shown)
        dock.Visible = docked;

        int dockThick = docked ? dock.CellWidth + MenuSkin.Scale(14) : 0;

        if (side)
        {
            dock.Columns = 1;
            dock.MaxRows = 0;

        }
        else if (docked)
        {
            dock.Columns = 24;
            dock.MaxRows = 1;
            dockThick = dock.CellHeight + MenuSkin.Scale(10);

            bottom = MenuSkin.Scale(66) + dockThick;
        }

        PlaceDock();

        int left = look.Dock == "left" ? dockThick + MenuSkin.Scale(14) : MenuSkin.Scale(30);
        int right = look.Dock == "right" ? dockThick + MenuSkin.Scale(14) : MenuSkin.Scale(30);
        grid.SetBounds(left, top, area.Width - left - right, Math.Max(100, area.Height - top - bottom));

        int searchWidth = Math.Min(MenuSkin.Scale(380), area.Width / 2), searchHeight = MenuSkin.Scale(36);
        searchBox.SetBounds((area.Width - searchWidth) / 2, MenuSkin.Scale(36), searchWidth, searchHeight);
        search.SetBounds(MenuSkin.Scale(14), (searchHeight - search.PreferredHeight) / 2, searchWidth - MenuSkin.Scale(28), search.PreferredHeight);
        cog.SetBounds(area.Width - MenuSkin.Scale(64), MenuSkin.Scale(36), MenuSkin.Scale(36), searchHeight);

        Round(searchBox, searchHeight / 2);
        Round(cog, searchHeight / 2);

        int tabsWidth = MenuSkin.Scale(440), tabsHeight = MenuSkin.Scale(34);
        int tabsBottom = docked && !side ? area.Height - dockThick - MenuSkin.Scale(24) : area.Height - MenuSkin.Scale(24);
        tabs.SetBounds((area.Width - tabsWidth) / 2, tabsBottom - tabsHeight, tabsWidth, tabsHeight);
        Round(tabs, MenuSkin.Scale(10));
    }

    // The favourites bar is only as long as what is in it (with room to drop one more), centred on its edge.
    private void PlaceDock()
    {
        if (look.Dock == "off")
            return;

        Size area = ClientSize;
        int pad = MenuSkin.Scale(10), margin = MenuSkin.Scale(14);
        int count = Math.Max(2, dock.Items.Count);

        if (look.Dock is "left" or "right")
        {
            int wide = dock.CellWidth + pad;
            int tall = Math.Min(count * dock.CellHeight + pad * 2, area.Height - MenuSkin.Scale(120));
            dock.SetBounds(look.Dock == "left" ? margin : area.Width - wide - margin, (area.Height - tall) / 2, wide, tall);
        }
        else
        {
            int tall = dock.CellHeight + pad;
            int wide = Math.Min(count * dock.CellWidth + pad * 3, area.Width - MenuSkin.Scale(80));
            dock.SetBounds((area.Width - wide) / 2, area.Height - tall - margin, wide, tall);
        }

        Round(dock, MenuSkin.Scale(18));
    }

    private static void Round(Control control, int radius)
    {
        using GraphicsPath shape = Draw.Rounded(new Rectangle(0, 0, control.Width, control.Height), radius);
        Region? old = control.Region;
        control.Region = new Region(shape);
        old?.Dispose();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);

        if (built && backdrop != null && laidFor != ClientSize)
            Apply();
    }

    private Size laidFor;

    // What is behind everything: the screen as it was (blurred), the theme's colours, or the user's picture; then dimmed.
    private Bitmap MakeBackdrop()
    {
        int w = Math.Max(1, screenArea.Width), h = Math.Max(1, screenArea.Height);

        // Reading, scaling and shading the picture takes a tenth of a second: made once, until something about it changes.
        // (The blurred screen is different every time.)
        string key = look.Background == "desktop" && !Live ? "" : $"{w}x{h} {look.Background} {look.PicturePath} {File.GetLastWriteTimeUtc(look.PicturePath.Length > 0 ? look.PicturePath : ".").Ticks} {look.Dim} {Theme.Background.ToArgb()} {Theme.Accent.ToArgb()}";

        if (key.Length == 0 || key != baseKey || baseLayer == null)
        {
            Bitmap? old = baseLayer;
            baseLayer = MakeBaseLayer(w, h);
            baseKey = key;

            if (old != backdrop)
                old?.Dispose();
        }

        // See-through: the screen as it is (not blurred, not dimmed) laid over the background by that much.
        if (look.SeeThrough <= 0 || screenShot == null || Live)
            return baseLayer;

        Bitmap picture = (Bitmap)baseLayer.Clone();
        using Graphics g = Graphics.FromImage(picture);
        using ImageAttributes through = new();
        through.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Clamp(look.SeeThrough, 0, 95) / 100f });
        g.DrawImage(screenShot, new Rectangle(0, 0, w, h), 0, 0, screenShot.Width, screenShot.Height, GraphicsUnit.Pixel, through);

        return picture;
    }

    private Bitmap MakeBaseLayer(int w, int h)
    {
        Bitmap picture = new(w, h, PixelFormat.Format32bppPArgb);
        using Graphics g = Graphics.FromImage(picture);
        g.Clear(Theme.Background);

        bool drawn = false;

        if (look.Background == "picture" && File.Exists(look.PicturePath))
        {
            try
            {
                using Image own = Image.FromFile(look.PicturePath);
                float cover = Math.Max(w / (float)own.Width, h / (float)own.Height);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.DrawImage(own, (w - own.Width * cover) / 2, (h - own.Height * cover) / 2, own.Width * cover, own.Height * cover);
                drawn = true;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException or UnauthorizedAccessException)
            {
                // Not a picture, or gone: the theme's colours are used.
            }
        }
        else if (look.Background == "desktop" && screenShot != null)
        {
            // Shrunk very small and stretched back: a cheap blur.
            using Bitmap small = new(Math.Max(1, w / 16), Math.Max(1, h / 16));

            using (Graphics s = Graphics.FromImage(small))
            {
                s.InterpolationMode = InterpolationMode.HighQualityBilinear;
                s.DrawImage(screenShot, 0, 0, small.Width, small.Height);
            }

            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using ImageAttributes edges = new();
            edges.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(small, new Rectangle(0, 0, w, h), 0, 0, small.Width, small.Height, GraphicsUnit.Pixel, edges);
            drawn = true;
        }

        if (drawn)
        {
            using SolidBrush dim = new(Color.FromArgb(Math.Clamp(look.Dim, 0, 95) * 255 / 100, Theme.Background));
            g.FillRectangle(dim, 0, 0, w, h);
        }

        // A soft round glow of the accent in the middle.
        using GraphicsPath circle = new();
        circle.AddEllipse(w / 2 - h / 2, h / 2 - h / 2, h, h);
        using PathGradientBrush glow = new(circle) { CenterColor = Color.FromArgb(70, Theme.Accent), SurroundColors = new[] { Color.FromArgb(0, Theme.Accent) } };
        g.FillPath(glow, circle);

        return picture;
    }

    private static Bitmap? Photograph(Rectangle area)
    {
        try
        {
            Bitmap shot = new(area.Width, area.Height, PixelFormat.Format32bppPArgb);
            using Graphics g = Graphics.FromImage(shot);
            g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return shot;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException or ArgumentException)
        {
            return null;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Live)
            e.Graphics.Clear(key);
        else if (backdrop != null)
            e.Graphics.DrawImageUnscaled(backdrop, screenArea.X - Left, screenArea.Y - Top);
    }

    // A child control's part of the backdrop.
    private void PaintSlice(Graphics g, Control child)
    {
        if (backdrop == null)
        {
            g.Clear(Theme.Background);
            return;
        }

        if (Live)
            g.Clear(key);
        else
            g.DrawImage(backdrop, child.ClientRectangle, Under(new Rectangle(Left + child.Left, Top + child.Top, child.Width, child.Height)), GraphicsUnit.Pixel);

        // The favourites bar: the theme's own surface and border, rounded like the tiles.
        if (child == dock)
        {
            Rectangle panel = new(0, 0, child.Width - 1, child.Height - 1);
            Draw.FillRounded(g, panel, Color.FromArgb(dockHot ? 225 : 190, Theme.Mix(Theme.Background, dockHot ? Theme.Accent : Theme.Text, dockHot ? 0.28f : 0.09f)), MenuSkin.Scale(18));
            Draw.OutlineRounded(g, new Rectangle(0, 0, child.Width, child.Height), Color.FromArgb(dockHot ? 255 : 110, Theme.Accent), MenuSkin.Scale(18), dockHot ? 2f : 1.2f);
        }
    }

    // ---------------------------------------------------------------- the icons

    private IconItem ItemFor(AppTool tool)
    {
        IconItem item = new(tool.Id, look.Names.TryGetValue(tool.Id, out string? own) ? own : tool.Name, tool.Glyph, tool.Tint);

        if (look.Pictures.TryGetValue(tool.Id, out string? path))
        {
            if (!pictures.TryGetValue(path, out Image? picture) && File.Exists(path))
            {
                try
                {
                    using Image file = Image.FromFile(path);
                    pictures[path] = picture = new Bitmap(file, 128, Math.Max(1, 128 * file.Height / file.Width));
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException or UnauthorizedAccessException)
                {
                    // Not a picture: the tool keeps its own icon.
                }
            }

            item.Picture = picture;
        }
        else if (tool.IconPath != null)
        {
            item.Picture = AppIcon(tool.IconPath);   // (shared with the icon cache: never disposed here)
        }

        return item;
    }

    private const int AllTab = 0, AppsTab = 1, ToolsTab = 2, FavouritesTab = 3;
    private const int IconPixels = 96;

    private readonly HashSet<string> asked = new();
    private readonly Dictionary<string, string> iconKeys = new();   // tool id -> the icon it waits for

    // The app's real icon, big: at once when it was loaded before, otherwise it arrives from the background.
    private Image? AppIcon(string path)
    {
        string key = IconCache.LargeKey(path, IconPixels);

        if (IconCache.TryGet(key, out Bitmap? ready))
            return ready;

        if (asked.Add(key))
        {
            IconCache.Request(key, bitmap =>
            {
                if (bitmap == null || IsDisposed || !IsHandleCreated)
                    return;

                BeginInvoke(new Action(() => IconArrived(key, bitmap)));
            });
        }

        return null;
    }

    private void IconArrived(string key, Bitmap bitmap)
    {
        foreach (IconGrid shown in new[] { grid, dock })
        {
            bool changed = false;

            foreach (IconItem item in shown.Items)
            {
                if (item.Picture == null && !look.Pictures.ContainsKey(item.Id) &&
                    tools.FirstOrDefault(t => t.Id == item.Id)?.IconPath is string path && IconCache.LargeKey(path, IconPixels) == key)
                {
                    item.Picture = bitmap;
                    changed = true;
                }
            }

            if (changed)
                shown.Invalidate();
        }
    }

    // Every tool in the user's order.
    private IEnumerable<AppTool> Ordered()
    {
        // A tool that is new since the order was saved goes after the other tools, not behind every installed app.
        int apps = look.Order.FindIndex(id => id.StartsWith("app:", StringComparison.Ordinal));

        return tools
            .Select((tool, i) => (tool, i))
            .OrderBy(t => look.Order.IndexOf(t.tool.Id) is int at && at >= 0 ? at
                : !t.tool.IsApp && !t.tool.Id.StartsWith("app:", StringComparison.Ordinal) && apps >= 0 ? apps - 0.5 + t.i / 100000.0
                : 10000 + t.i)
            .Select(t => t.tool);
    }

    private List<AppTool> Favourites() => look.Favourites.Select(id => tools.FirstOrDefault(t => t.Id == id)).OfType<AppTool>().ToList();

    private void Fill()
    {
        string text = search.Text.Trim();

        string NameOf(AppTool t) => look.Names.GetValueOrDefault(t.Id) ?? t.Name;
        IEnumerable<AppTool> all = Ordered().Where(t => (look.ShowApps || !t.IsApp) && !look.Hidden.Contains(t.Id));

        IEnumerable<AppTool> shown = text.Length > 0
            // Searching looks at everything (hidden ones too); names that start with what was typed come first, then names
            // holding it, then the other words; the program's own tools before installed apps.
            ? Ordered().Where(t => (look.ShowApps || !t.IsApp) && t.Match(NameOf(t), text) >= 0)
                .OrderBy(t => t.Match(NameOf(t), text)).ThenBy(t => t.IsApp)
            : tabs.SelectedIndex switch
            {
                AppsTab => all.Where(t => t.IsApp),
                ToolsTab => all.Where(t => !t.IsApp),
                FavouritesTab => Favourites(),
                _ => all
            };

        found = text.Length > 0 && Search != null ? Search(text) : Array.Empty<AppTool>();

        if (found.Count > 0)
        {
            List<AppTool> named = shown.ToList();
            HashSet<string> listed = new(named.Select(NameOf), StringComparer.OrdinalIgnoreCase);
            // ("Tools > Quick note" is the Quick note already listed.)
            shown = found.Where(f => f.First).Concat(named).Concat(found.Where(f => !f.First && !listed.Contains(f.Name.Split(" > ")[^1]))).ToList();
        }

        // Searching reads as a list (long names fit); browsing is the icons.
        grid.List = text.Length > 0;
        grid.CanReorder = text.Length == 0;
        grid.SetItems(shown.Select(ItemFor));
        grid.ToTop();
        grid.Selected = text.Length > 0 && grid.Items.Count > 0 ? 0 : -1;
        dock.SetItems(Favourites().Select(ItemFor));
        PlaceDock();
        dock.Invalidate();
    }

    private void Reordered(IconGrid from, string id, int to, bool favourites)
    {
        List<string> shown = from.Items.Select(i => i.Id).ToList();

        if (favourites)
        {
            look.Favourites = shown.Concat(look.Favourites.Where(f => !shown.Contains(f))).ToList();
        }
        else
        {
            // Only the moved one changes place in the whole order (a tab shows just a part of it).
            List<string> whole = Ordered().Select(t => t.Id).ToList();
            whole.Remove(id);

            int at = to + 1 < shown.Count ? whole.IndexOf(shown[to + 1])
                : to > 0 ? whole.IndexOf(shown[to - 1]) + 1
                : 0;

            whole.Insert(Math.Clamp(at, 0, whole.Count), id);
            look.Order = whole;
        }

        save();
        BeginInvoke(new Action(Fill));
    }

    private void ItemMenu(IconItem item, Point at)
    {
        // A search result is only there while searching: it cannot be kept, hidden or renamed.
        if (item.Id.StartsWith("found:", StringComparison.Ordinal))
            return;

        ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = Theme.Background, ForeColor = Theme.Strong, Font = MenuSkin.Font(9f) };
        string id = item.Id;
        bool favourite = look.Favourites.Contains(id);

        void Add(string text, Action run) => menu.Items.Add(text, null, (_, _) =>
        {
            run();
            save();
            Fill();
        });

        menu.Items.Add("Open", null, (_, _) => Open(item));
        Add(favourite ? "Remove from favourites" : "Add to favourites", () =>
        {
            if (favourite)
                look.Favourites.Remove(id);
            else
                look.Favourites.Add(id);
        });
        Add(look.Hidden.Contains(id) ? "Show in All" : "Hide from All", () =>
        {
            if (!look.Hidden.Remove(id))
                look.Hidden.Add(id);
        });
        menu.Items.Add("Rename...", null, (_, _) => Rename(item));
        menu.Items.Add("Choose a picture...", null, (_, _) => ChoosePicture(id));

        if (look.Names.ContainsKey(id) || look.Pictures.ContainsKey(id))
        {
            Add("Use the usual name and icon", () =>
            {
                look.Names.Remove(id);
                look.Pictures.Remove(id);
            });
        }

        dialogOpen = true;
        menu.Closed += (_, _) => BeginInvoke(new Action(() =>
        {
            dialogOpen = false;
            menu.Dispose();
        }));
        menu.Show(at);
    }

    private void Rename(IconItem item)
    {
        using AppNameWindow window = new(item.Label);

        if (Modal(() => window.ShowDialog(this)) != DialogResult.OK || window.Value.Length == 0)
            return;

        look.Names[item.Id] = window.Value;
        save();
        Fill();
    }

    private void ChoosePicture(string id)
    {
        using OpenFileDialog dialog = new() { Title = "A picture for this icon", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico|All files|*.*" };

        if (Modal(() => dialog.ShowDialog(this)) != DialogResult.OK)
            return;

        look.Pictures[id] = dialog.FileName;
        save();
        Fill();
    }

    private void ShowSettings()
    {
        Point? at = null;
        bool again = true;

        while (again)
        {
            using AppGridSettingsWindow window = new(look, () =>
            {
                save();
                Apply();
            });

            if (at is Point place)
            {
                window.StartPosition = FormStartPosition.Manual;
                window.Location = place;
            }

            Modal(() => window.ShowDialog(this));
            again = window.Again;
            at = window.Location;
        }
    }

    // While a dialog is in front the menu must not close itself for having lost the focus.
    private DialogResult Modal(Func<DialogResult> show)
    {
        dialogOpen = true;

        try
        {
            return show();
        }
        finally
        {
            dialogOpen = false;
        }
    }

    // ---------------------------------------------------------------- carrying icons to the favourites bar

    private CarriedIcon? carried;
    private bool dockHot;

    // A little around the bar counts too: the bar is only as long as its icons, and "just under the last one" means it.
    private bool OverDock(Point screen) =>
        dock.Visible && Rectangle.Inflate(dock.RectangleToScreen(dock.ClientRectangle), MenuSkin.Scale(36), MenuSkin.Scale(48)).Contains(screen);

    private void Carry(IconItem? item, Point screen)
    {
        if (item == null)
        {
            carried?.Dispose();
            carried = null;
            Update();
            grid.Update();
            dock.Update();
        }
        else
        {
            carried ??= CarriedIcon.Show(this, item, MenuSkin.Scale(Math.Clamp(look.IconSize, 32, 128)), PaintSlice);
            carried.Follow(screen);
        }

        bool hot = item != null && (OverDock(screen) || tabs.RectangleToScreen(tabs.ClientRectangle).Contains(screen));

        if (hot != dockHot)
        {
            dockHot = hot;
            dock.Invalidate();
        }
    }

    private void DropFromGrid(IconItem item, Point screen)
    {
        if (item.Id.StartsWith("found:", StringComparison.Ordinal))
            return;

        bool onDock = OverDock(screen);

        if (!onDock && !tabs.RectangleToScreen(tabs.ClientRectangle).Contains(screen))
            return;

        int at = onDock ? dock.InsertIndexAt(screen) : look.Favourites.Count;
        List<string> shown = dock.Items.Select(i => i.Id).ToList();
        string? before = at < shown.Count ? shown[at] : null;

        look.Favourites.Remove(item.Id);
        int place = before != null && look.Favourites.IndexOf(before) is int found && found >= 0 ? found : look.Favourites.Count;
        look.Favourites.Insert(place, item.Id);

        save();
        BeginInvoke(new Action(Fill));
    }

    private void DropFromDock(IconItem item, Point screen)
    {
        // Dropped onto the icons (not just off the edge by accident): no longer a favourite.
        if (!grid.RectangleToScreen(grid.ClientRectangle).Contains(screen))
            return;

        look.Favourites.Remove(item.Id);
        save();
        BeginInvoke(new Action(Fill));
    }

    // ---------------------------------------------------------------- opening and closing

    private void Open(IconItem item)
    {
        AppTool? tool = tools.FirstOrDefault(t => t.Id == item.Id) ?? found.FirstOrDefault(t => t.Id == item.Id);

        if (tool == null)
            return;

        afterClose = tool.Run;
        clearFirst = tool.Clear;
        Close();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ShowBehind();
        ShowShade();
        TakeKeyboard();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);

        BeginFadeIn();
        ShowBehind();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    // The programs that take pictures of the screen: they come to the front to do it, and the menu has to stay for the picture.
    private static readonly string[] ScreenGrabbers = { "SnippingTool", "ScreenClippingHost", "ScreenSketch", "ShareX", "Greenshot", "Lightshot", "GameBar", "obs64" };

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);

        // Print Screen is down right now: this loss of focus is the screenshot being taken.
        bool printing = (GetAsyncKeyState((int)Keys.PrintScreen) & 0x8001) != 0;

        System.Windows.Forms.Timer settle = new() { Interval = 250 };   // let the new front window arrive
        settle.Tick += (_, _) =>
        {
            settle.Dispose();

            if (!IsDisposed && Up && !dialogOpen && ActiveForm != this && !printing && !StaysFor(GetForegroundWindow()))
                Close();
        };
        settle.Start();
    }

    // The menu stays when the window now in front is one of this program's own (its screenshot overlay, a pop-up) or a
    // screenshot program; any other program coming to the front closes it.
    private static bool StaysFor(IntPtr front)
    {
        if (front == IntPtr.Zero)
            return true;

        GetWindowThreadProcessId(front, out uint id);

        if (id == (uint)Environment.ProcessId)
            return true;

        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById((int)id);
            return ScreenGrabbers.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape:
                if (search.Text.Length > 0)
                    search.Clear();
                else
                    Close();

                return true;

            case Keys.Enter:
                grid.ActivateSelected();
                return true;

            case Keys.Down:
                grid.MoveSelection(0, 1);
                return true;

            case Keys.Up:
                grid.MoveSelection(0, -1);
                return true;

            case Keys.Right when search.Text.Length == 0:
                grid.MoveSelection(1, 0);
                return true;

            case Keys.Left when search.Text.Length == 0:
                grid.MoveSelection(-1, 0);
                return true;

            case Keys.PageDown:
                grid.Turn(1);
                return true;

            case Keys.PageUp:
                grid.Turn(-1);
                return true;

            case Keys.Tab:
                tabs.SelectedIndex = (tabs.SelectedIndex + 1) % 4;
                Fill();
                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        grid.Wheel(e.Delta);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);

        if (e.Button == MouseButtons.Left)
            Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Theme.Configured -= Apply;
        carried?.Dispose();
        fade.Dispose();

        if (backdrop != baseLayer)
            backdrop?.Dispose();

        baseLayer?.Dispose();
        screenShot?.Dispose();
        shade?.Dispose();
        behind?.Dispose();

        foreach (Image picture in pictures.Values)
            picture.Dispose();

        base.OnFormClosed(e);
        afterClose?.Invoke();

        // (no memory trim here: handing everything back made the next opening slow)
    }
}

// A part of the menu's background in a window of its own (over the Windows taskbar; under the menu when what is behind keeps
// moving). It never takes the keyboard; the mouse on it is told on as "move", "down", "up" or "wheel" with its place on the screen.
internal sealed class MenuShade : Form
{
    private readonly Action<Graphics> paint;
    private readonly Action<string, MouseEventArgs, Point> mouse;

    /// <summary>Files dropped on it (the drop's handle).</summary>
    public Action<IntPtr>? Dropped { get; set; }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0233 && Dropped != null)
        {
            Dropped(m.WParam);
            return;
        }

        base.WndProc(ref m);
    }

    public MenuShade(Action<Graphics> paint, Action<string, MouseEventArgs, Point> mouse)
    {
        this.paint = paint;
        this.mouse = mouse;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        Text = "UtilMaster3000 app menu shade";
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008;     // no keyboard, not in Alt+Tab, on top
            return cp;
        }
    }

    /// <summary>Above the taskbar, which is itself a window that stays on top.</summary>
    public void OnTop() => Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x0013);

    protected override void OnPaintBackground(PaintEventArgs e) => paint(e.Graphics);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        mouse("down", e, PointToScreen(e.Location));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse("move", e, PointToScreen(e.Location));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        mouse("up", e, PointToScreen(e.Location));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        mouse("wheel", e, PointToScreen(e.Location));
    }
}

// The icon under the mouse while it is dragged out of a grid. It is part of the menu's own window: a second window would
// take the focus, and the menu closes when it loses that.
internal sealed class CarriedIcon : Control
{
    private readonly IconItem item;
    private readonly Action<Graphics, Control> behind;

    private CarriedIcon(IconItem item, int size, Action<Graphics, Control> behind)
    {
        this.item = item;
        this.behind = behind;
        Size = new Size(size, size);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

        using GraphicsPath shape = Draw.Rounded(new Rectangle(0, 0, size, size), size / 4);
        Region = new Region(shape);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr window, IntPtr area, IntPtr region, uint flags);

    public static CarriedIcon Show(Form owner, IconItem item, int size, Action<Graphics, Control> behind)
    {
        CarriedIcon icon = new(item, size, behind) { Location = new Point(-size, -size) };
        owner.Controls.Add(icon);
        icon.BringToFront();

        return icon;
    }

    public void Follow(Point screen)
    {
        if (Parent == null)
            return;

        Point at = Parent.PointToClient(screen);
        Point next = new(at.X - Width / 2, at.Y - Height / 2);

        if (next == Location)
            return;

        Location = next;

        // Painted now, what was uncovered first: mouse moves arrive faster than waiting paints get their turn, which left a
        // trail of old copies behind the icon.
        RedrawWindow(Parent.Handle, IntPtr.Zero, IntPtr.Zero, 0x0080 | 0x0100);   // all children, paint now
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        behind(e.Graphics, this);   // see-through parts of an app's icon show the menu behind

        if (item.Picture != null)
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(item.Picture, ClientRectangle);
            return;
        }

        Draw.FillRounded(e.Graphics, ClientRectangle, item.Tint, Width / 4);
        using Font glyph = new(MenuSkin.Icons(10f).FontFamily, Height * 0.46f, GraphicsUnit.Pixel);
        TextRenderer.DrawText(e.Graphics, item.Glyph, glyph, ClientRectangle, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

// The cog of the app menu: how it looks.
internal sealed class AppGridSettingsWindow : MenuWindow
{
    private static readonly int[] Sizes = { 48, 64, 80, 96 };
    private static readonly string[] Docks = { "left", "right", "bottom", "off" };
    private static readonly string[] Backs = { "desktop", "theme", "picture" };

    /// <summary>A preset was picked, saved or deleted: the window is opened again with every row showing it.</summary>
    public bool Again { get; private set; }

    public AppGridSettingsWindow(AppGridSettings look, Action changed) : base("App menu look", new Size(580, 800))     // (wide enough for its longest row)
    {
        TopMost = true;

        List<AppGridPreset> presets = AppGridPreset.BuiltIn().Concat(look.Presets).ToList();
        int now = presets.FindLastIndex(p => p.Matches(look));
        List<string> names = presets.Select(p => p.Name).ToList();

        if (now < 0)
            names.Add("Your own mix");

        void Reopen()
        {
            Again = true;
            DialogResult = DialogResult.OK;
        }

        Rows.Drop("Preset", names, now < 0 ? names.Count - 1 : now, i =>
        {
            if (i >= presets.Count)
                return;

            presets[i].ApplyTo(look);
            changed();
            BeginInvoke(new Action(Reopen));    // (not from inside the list's own event)
        });

        Rows.Row("", Secondary("Save this look as a preset...", () =>
        {
            using AppNameWindow ask = new(now >= AppGridPreset.BuiltIn().Length ? presets[now].Name : "My look", "Save preset");

            if (ask.ShowDialog(this) != DialogResult.OK || ask.Value.Length == 0)
                return;

            // (a ready-made look keeps its name: yours is told apart from it)
            string name = AppGridPreset.BuiltIn().Any(p => p.Name.Equals(ask.Value, StringComparison.OrdinalIgnoreCase)) ? ask.Value + " (mine)" : ask.Value;
            look.Presets.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            look.Presets.Add(AppGridPreset.Of(look, name));
            changed();
            Reopen();
        }), 40);

        if (now >= AppGridPreset.BuiltIn().Length)
        {
            string mine = presets[now].Name;
            Rows.Row("", Secondary($"Delete the preset \"{mine}\"", () =>
            {
                look.Presets.RemoveAll(p => p.Name == mine);
                changed();
                Reopen();
            }), 40);
        }

        Rows.Drop("Icons across", new[] { "4", "5", "6", "7", "8" }, Math.Clamp(look.Columns - 4, 0, 4), i => { look.Columns = i + 4; changed(); });
        Rows.Drop("Icon size", new[] { "small", "medium", "large", "very large" }, Math.Max(0, Array.IndexOf(Sizes, look.IconSize)), i => { look.IconSize = Sizes[i]; changed(); });
        Rows.Toggle("Names", "Show names under the icons", look.Labels, on => { look.Labels = on; changed(); });
        Rows.Toggle("Scrolling", "Glide smoothly (off: whole pages)", look.Smooth, on => { look.Smooth = on; changed(); });
        Rows.Slider("A wheel notch", 25, 300, look.ScrollStep, v => { look.ScrollStep = v; changed(); }, v => v + "% of a row", changed);
        Rows.Toggle("Apps", "Show the installed apps", look.ShowApps, on => { look.ShowApps = on; changed(); });
        Rows.Toggle("Main menu", "Open this instead of the normal menu", look.ReplacesMenu, on => { look.ReplacesMenu = on; changed(); });
        Rows.Drop("Favourites bar", new[] { "left", "right", "bottom", "off" }, Math.Max(0, Array.IndexOf(Docks, look.Dock)), i => { look.Dock = Docks[i]; changed(); });
        Rows.Drop("Background", new[] { "your screen", "the theme's colours", "your own picture" }, Math.Max(0, Array.IndexOf(Backs, look.Background)),
            i => { look.Background = Backs[i]; changed(); });
        Rows.Slider("Darken", 0, 95, look.Dim, v => look.Dim = v, v => v + "%", changed);
        Rows.Slider("See-through", 0, 95, look.SeeThrough, v => look.SeeThrough = v, v => v == 0 ? "not at all" : v + "%", changed);
        Rows.Toggle("Behind", "Keeps moving (off: a still, blurred picture)", look.LiveBehind, on => { look.LiveBehind = on; changed(); });
        Rows.Slider("Closing", 0, 600, look.CloseMs, v => look.CloseMs = v, v => v == 0 ? "at once" : v + " ms", changed);
        Rows.Toggle("Keep ready", "Opens at once (holds on to about 20 MB)", look.KeepReady, on => { look.KeepReady = on; changed(); });
        Rows.Toggle("Taskbar", "Shade the Windows taskbar along with the menu", look.ShadeTaskbar, on => { look.ShadeTaskbar = on; changed(); });

        MenuButton picture = Secondary("Browse for a picture...", () =>
        {
            using OpenFileDialog dialog = new() { Title = "Background picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*" };

            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            look.PicturePath = dialog.FileName;
            look.Background = "picture";
            changed();
        });
        Rows.Row("Picture", picture, 40);

        Rows.Row("Icons", Secondary("Show hidden tools again", () => { look.Hidden.Clear(); changed(); }), 40);
        Rows.Row("", Secondary("Reset order, names and favourites", () =>
        {
            AppGridSettings fresh = new();
            look.Order.Clear();
            look.Names.Clear();
            look.Pictures.Clear();
            look.Hidden.Clear();
            look.Favourites = fresh.Favourites;
            changed();
        }), 40);
        Rows.Hint("Right-click an icon for favourites, hiding, a name or a picture of your own. Drag icons to move them.", 44);

        Place(Rows.Table);
        Footer(new[] { Primary("Done", () => DialogResult = DialogResult.OK) }, rightToLeft: true);
    }
}

internal sealed class AppNameWindow : MenuWindow
{
    private readonly TextBox name;

    public string Value => name.Text.Trim();

    public AppNameWindow(string now, string title = "Rename", string label = "Name") : base(title, new Size(380, 150))
    {
        TopMost = true;
        name = Rows.Row(label, RowBuilder.Text(now));
        Place(Rows.Table);

        name.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter)
                return;

            e.SuppressKeyPress = true;
            DialogResult = DialogResult.OK;
        };

        Footer(Primary("Ok", () => DialogResult = DialogResult.OK));
    }
}
