using System.Diagnostics;
using System.IO;
using System.Windows.Forms.Integration;
using WpfControls = System.Windows.Controls;
using WpfMedia = System.Windows.Media;

namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR  (Tools > Video editor)  - laid out like CapCut
//   top        the title bar: window mode, Export
//   left       tool tabs: Media, Audio, Text, Stickers, Effects, Transitions, Filters
//   middle     the player (the exact picture while paused) with its controls and the picture shape
//   right      details of the selected item: Video, Audio, Speed, Animation, Adjust / Text
//   bottom     the timeline with its lanes
//
//   Space play / pause     S or Ctrl+B split at the playhead     Delete remove (the gap closes)
//   Ctrl+D duplicate       Ctrl+Z / Ctrl+Y undo / redo           Ctrl+E export
//   Left / Right step (Shift = 5 s, Ctrl = a frame)              +  -  zoom the timeline,  \  fit it
//   F11 windowed fullscreen     F fullscreen player              Esc back to a normal window
//
// Split over several files: layout and window (this one), tools, details, playback, export.
// ======================================================

internal static class Clock
{
    public static string Format(double seconds, int decimals = 1)
    {
        seconds = Math.Max(0, seconds);
        int minutes = (int)(seconds / 60);
        double rest = seconds - minutes * 60;
        return $"{minutes}:{rest.ToString("00." + new string('0', Math.Max(0, decimals)), System.Globalization.CultureInfo.InvariantCulture)}";
    }
}

internal enum EditorWindowMode
{
    Windowed,
    WindowedFullscreen,
    Fullscreen
}

internal sealed partial class VideoEditorForm : Form
{
    private static int HeaderHeight => MenuSkin.Scale(36);
    private const int Grip = 6;

    private readonly string ffmpeg;
    private readonly AppSettings settings;
    private readonly Action save;
    private readonly EditProject project = new();
    private readonly TimelineControl view = new();

    // the player
    private readonly WpfControls.MediaElement media = new()
    {
        LoadedBehavior = WpfControls.MediaState.Manual,
        UnloadedBehavior = WpfControls.MediaState.Manual,
        Stretch = WpfMedia.Stretch.Uniform,
        ScrubbingEnabled = true
    };

    private EditorStage stage = null!;
    private readonly WpfControls.Image shown = new() { Stretch = WpfMedia.Stretch.Uniform, Visibility = System.Windows.Visibility.Collapsed };
    private readonly WpfControls.MediaElement effectMedia = new()
    {
        LoadedBehavior = WpfControls.MediaState.Manual,
        UnloadedBehavior = WpfControls.MediaState.Manual,
        Stretch = WpfMedia.Stretch.Uniform,
        Volume = 0,
        Visibility = System.Windows.Visibility.Collapsed
    };
    private readonly System.Windows.Forms.Timer effectTimer = new() { Interval = 300 };
    private readonly ElementHost host = new() { Dock = DockStyle.Fill, TabStop = false, BackColor = Color.Black };
    private readonly System.Windows.Forms.Timer clockTimer = new() { Interval = 33 };
    private readonly System.Windows.Forms.Timer chromeTimer = new() { Interval = 150 };
    private readonly System.Windows.Forms.Timer previewTimer = new() { Interval = 220 };
    private readonly System.Windows.Forms.Timer relayoutTimer = new() { Interval = 50 };
    private readonly System.Windows.Forms.Timer backdropTimer = new() { Interval = 130 };

    // panels
    private readonly SkinPanel header = new();
    private readonly SkinPanel left = new();
    private readonly SkinPanel right = new();
    private readonly SkinPanel bottom = new();
    private readonly SkinPanel centre = new();
    private readonly SkinPanel controls = new();
    private readonly SkinPanel playerFrame = new();
    private readonly SkinPanel progress = new();
    private readonly Label titleLabel = new OneLineLabel();
    private readonly Panel titleRow = new();
    private FlowLayoutPanel headerButtons = null!;
    private bool buttonsBelow;
    private readonly Label timeLabel = new();
    private readonly List<MenuButton> modeButtons = new();
    private MenuButton exportButton = null!;
    private MenuButton playButton = null!;
    private CaptionButton maximiseButton = null!;
    private ThemedDropDown shapeDrop = null!;
    // Windows' own maximised state (snapping, Win+Up and the title bar's button all go through it).
    private bool maximised => WindowState == FormWindowState.Maximized;
    private bool returnMaximised;
    private FormWindowState shownState = FormWindowState.Normal;

    // playback
    private bool playing;

    /// <summary>True while the timeline is playing (the memory guard leaves a playing editor alone).</summary>
    public bool IsPlaying => playing;
    private bool opened;
    private string? loadedPath;
    private int loadedIndex = -1;
    private double pendingSource;
    private int previewGeneration;
    private CancellationTokenSource? previewCancel;

    // window
    private EditorWindowMode mode = EditorWindowMode.Windowed;
    private Rectangle normalBounds;
    private Point lastCursor;
    private int idleTicks;
    private readonly List<PanelSplitter> splitters = new();

    // thumbnails, export
    private readonly Dictionary<string, Bitmap> thumbs = new();
    private readonly HashSet<string> thumbsLoading = new();
    private CancellationTokenSource? exportCancel;
    private string? lastOutput;
    private double progressValue;
    private string? projectPath;

    public EditorWindowMode Mode => mode;
    public EditProject Project => project;

    public VideoEditorForm(string ffmpeg, AppSettings settings, Action save, string? file)
    {
        WpfLite.Prepare();
        _ = Task.Run(EditorProxy.Tidy);
        this.ffmpeg = ffmpeg;
        this.settings = settings;
        this.save = save;

        // The editor's own look (colours, font ...) sits on top of the menu's; empty means "like the menu".
        // (The window is built with the menu's look; ApplyLook, once it is shown, puts the editor's own on top.)
        settings.EditorLook ??= new EditorLook();
        MenuSkin.Look = null;

        Text = "Video editor";
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = new Size(900, 560);
        BackColor = MenuSkin.Back;
        ForeColor = MenuSkin.Text;
        Font = MenuSkin.Font(9f);
        KeyPreview = true;
        AllowDrop = true;
        DoubleBuffered = true;
        ResizeRedraw = true;

        // The last window position (when it is still on a screen), else a good size on the current one.
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        // (A remembered place is used only while it lies fully on a screen; one that hangs off an edge - or a screen that is gone - opens centred.)
        normalBounds = ParseBounds(settings.EditorBounds) is { } saved && Screen.AllScreens.Any(s => s.WorkingArea.Contains(saved))
            ? saved
            : new Rectangle(area.Left + area.Width / 14, area.Top + area.Height / 14, area.Width * 6 / 7, area.Height * 6 / 7);

        // Never larger than the screen it opens on (a remembered size from a bigger monitor would hang off the edge).
        Rectangle fit = Screen.FromRectangle(normalBounds).WorkingArea;
        normalBounds.Width = Math.Min(normalBounds.Width, fit.Width);
        normalBounds.Height = Math.Min(normalBounds.Height, fit.Height);
        normalBounds.X = Math.Clamp(normalBounds.X, fit.Left, fit.Right - normalBounds.Width);
        normalBounds.Y = Math.Clamp(normalBounds.Y, fit.Top, fit.Bottom - normalBounds.Height);

        StartPosition = FormStartPosition.Manual;
        Bounds = normalBounds;

        BuildLayout();

        view.Project = project;
        view.Thumbnail = ThumbnailFor;
        view.Seeked += t => GoTo(t);
        view.SelectionChanged += OnSelectionChanged;
        // Not on every mouse move of a drag (the panel is rebuilt once, when the mouse is let go).
        view.ItemsEdited += () =>
        {
            if (!view.IsDragging)
                ShowDetails();
        };
        view.EffectScrubbed += ScrubEffect;
        view.EffectDragEnded += () =>
        {
            EndScrub();
            ShowDetails();
        };
        view.ContextRequested += ShowItemMenu;
        view.ExternalDrop += OnTimelineDrop;

        project.Changed += OnProjectChanged;

        media.MediaOpened += (_, _) => OnMediaOpened();
        media.MediaEnded += (_, _) => AdvanceClip();
        media.MediaFailed += (_, e) => SetStatus("Cannot play: " + e.ErrorException?.Message);

        WpfControls.Grid root = new() { Background = WpfMedia.Brushes.Black };
        stage = new EditorStage(media);
        root.Children.Add(stage.View);
        root.Children.Add(shown);
        root.Children.Add(effectMedia);
        effectTimer.Tick += (_, _) => BuildEffectClips();
        effectMedia.MediaOpened += (_, _) => OnEffectOpened();
        host.Child = root;

        relayoutTimer.Tick += (_, _) => RelayoutNow();
        dragTimer.Tick += (_, _) => DragTick();
        clockTimer.Tick += (_, _) => OnClock();
        chromeTimer.Tick += (_, _) => OnChromeTick();
        previewTimer.Tick += (_, _) =>
        {
            previewTimer.Stop();
            _ = RenderPreviewAsync();
        };

        Theme.Configured += OnThemeChanged;
        HandleCreated += (_, _) => DarkScrollBars();

        // The picture behind the panels (a GIF moves: a slow timer shows the next frame).
        StartPanelDrag();
        EditorBackdrop.Changed += OnBackdropChanged;
        backdropTimer.Tick += (_, _) => EditorBackdrop.Tick();
        MenuSkin.Look = settings.EditorLook;

        // The smooth fade when closed, like UtilTube's player (the save question above is asked before it starts).
        // Sound and the floating windows stop at once; Windows scales the window away.
        FormClosed += (_, _) =>
        {
            clockTimer.Stop();
            media.Pause();
            StopAudio();
            styleWindow?.Close();
            guideWindow?.Close();
        };

        Shown += (_, _) =>
        {
            DarkScrollBars();
            UpdateZoom();
            ApplyLook();
            ArrangeHeader();
            SetMode((EditorWindowMode)Math.Clamp(settings.EditorMode, 0, 2), remember: false);
            view.FitAll();
            ShowTool(0);
            ShowDetails();

            if (file != null)
                _ = AddFilesAsync(new[] { file });
        };
    }

    private static Rectangle? ParseBounds(string text)
    {
        string[] p = text.Split(',');

        return p.Length == 4 && p.All(s => int.TryParse(s, out _))
            ? new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]))
            : null;
    }

    // ---------------------------------------------------------------- small building blocks

    private static ThemedDropDown Drop(IEnumerable<string> items, int selected)
    {
        ThemedDropDown drop = new() { Height = 24, Font = MenuSkin.Font(9f), MenuLook = true };
        drop.Items.AddRange(items);
        drop.SelectedIndex = Math.Max(0, selected);
        return drop;
    }

    private MenuButton Flat(string text, EventHandler click, bool primary = false, int height = 24)
    {
        MenuButton b = new()
        {
            Text = text,
            Height = height,
            AutoSize = true,
            Margin = new Padding(0, 0, 6, 0),
            Primary = primary,
            Tag = primary ? "primary" : null
        };

        b.Click += click;
        return b;
    }

    private static void ColourButton(MenuButton b)
    {
        b.Active = b.Tag as string == "active";

        if (b.Tag as string == "primary")
            b.Primary = true;

        b.Invalidate();
    }

    private void SetStatus(string text)
    {
        titleLabel.Text = text.Length == 0 ? "Video editor" : "Video editor   -   " + text;
    }

    // ---------------------------------------------------------------- layout

    private void BuildLayout()
    {
        // ---- header: title, Export, window mode, window buttons
        header.Dock = DockStyle.Top;
        header.Height = HeaderHeight;
        header.Paint += (_, e) =>
        {
            // The buttons in the header take this colour behind their rounded corners.
            Color tint = MenuSkin.Bar;

            if (EditorBackdrop.Glass)
            {
                // Over a picture the bar is a see-through tint of its colour.
                using SolidBrush glass = new(Color.FromArgb(130, tint));
                e.Graphics.FillRectangle(glass, header.ClientRectangle);
                return;
            }

            header.BackColor = tint;
            e.Graphics.Clear(tint);
        };

        titleLabel.Text = "Video editor";
        titleLabel.Dock = DockStyle.Fill;
        titleLabel.TextAlign = ContentAlignment.MiddleLeft;
        titleLabel.Padding = new Padding(12, 0, 0, 0);
        titleLabel.Font = MenuSkin.Font(9f, FontStyle.Bold);
        titleLabel.BackColor = Color.Transparent;
        titleLabel.MouseDown += (_, e) => HeaderMouse(e);

        FlowLayoutPanel buttons = new() { Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(0, 5, 10, 0), WrapContents = false, BackColor = Color.Transparent };

        foreach ((string label, EditorWindowMode m) in new[]
                 {
                     ("Window", EditorWindowMode.Windowed),
                     ("Windowed fullscreen  F11", EditorWindowMode.WindowedFullscreen),
                     ("Fullscreen player  F", EditorWindowMode.Fullscreen)
                 })
        {
            EditorWindowMode target = m;
            MenuButton b = Flat(label, (_, _) => SetMode(target));
            b.Tag = target;
            modeButtons.Add(b);
            buttons.Controls.Add(b);
        }

        MenuButton styleButton = Flat("Style", (_, _) => OpenStyle());
        styleButton.Margin = new Padding(14, 0, 0, 0);
        styleButton.Glyph = "";
        styleButton.AutoGlyph = false;
        buttons.Controls.Add(styleButton);

        MenuButton guideButton = Flat("Guide  F1", (_, _) => OpenGuide());
        guideButton.Margin = new Padding(6, 0, 0, 0);
        buttons.Controls.Add(guideButton);

        MenuButton compressButton = Flat("Compress", (_, _) => CompressClicked());
        compressButton.Margin = new Padding(6, 0, 0, 0);
        buttons.Controls.Add(compressButton);

        exportButton = Flat("Export", (_, _) => ExportClicked(), primary: true);
        exportButton.Margin = new Padding(6, 0, 0, 0);
        buttons.Controls.Add(exportButton);

        FlowLayoutPanel captions = new() { Dock = DockStyle.Right, Width = 3 * CaptionButton.ButtonWidth, WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Color.Transparent };
        captions.Controls.Add(new CaptionButton(CaptionKind.Minimise) { Height = HeaderHeight - 1, Margin = Padding.Empty });
        captions.Controls.Add(maximiseButton = new CaptionButton(CaptionKind.Maximise) { Height = HeaderHeight - 1, Margin = Padding.Empty });
        captions.Controls.Add(new CaptionButton(CaptionKind.Close) { Height = HeaderHeight - 1, Margin = Padding.Empty });
        captions.Controls[0].Click += (_, _) => WindowState = FormWindowState.Minimized;
        captions.Controls[1].Click += (_, _) => ToggleMaximise();
        captions.Controls[2].Click += (_, _) => Close();

        // The title bar proper (title + window buttons) is always there to grab; the mode / Style / Export buttons share it when there
        // is room and drop onto a row of their own under it when the window is narrow (see ArrangeHeader).
        titleRow.Dock = DockStyle.Top;
        titleRow.Height = HeaderHeight;
        titleRow.BackColor = Color.Transparent;
        titleRow.Controls.Add(titleLabel);
        titleRow.Controls.Add(buttons);
        titleRow.Controls.Add(captions);
        titleRow.MouseDown += (_, e) => HeaderMouse(e);
        headerButtons = buttons;
        headerButtons.MouseDown += (_, e) => HeaderMouse(e);

        header.Controls.Add(titleRow);
        header.MouseDown += (_, e) => HeaderMouse(e);
        header.Resize += (_, _) => ArrangeHeader();

        progress.Dock = DockStyle.Top;
        progress.Height = 3;
        progress.Paint += (_, e) =>
        {
            if (!EditorBackdrop.Glass)
                e.Graphics.Clear(MenuSkin.Back);

            using SolidBrush fill = new(MenuSkin.Accent);
            e.Graphics.FillRectangle(fill, 0, 0, (int)(progress.Width * progressValue), progress.Height);
        };

        BuildTools();
        BuildDetailsPanel();

        // ---- centre: the player and its controls
        centre.Dock = DockStyle.Fill;
        centre.Padding = new Padding(6, 6, 6, 0);

        controls.Dock = DockStyle.Bottom;
        controls.Height = 38;

        FlowLayoutPanel transport = new() { Dock = DockStyle.Left, AutoSize = true, Padding = new Padding(8, 7, 0, 0), WrapContents = false };
        transport.Controls.Add(Flat("|<", (_, _) => GoTo(0)));
        playButton = Flat("Play", (_, _) => TogglePlay(), primary: true);
        transport.Controls.Add(playButton);
        transport.Controls.Add(Flat(">|", (_, _) => GoTo(project.TotalLength)));

        timeLabel.Dock = DockStyle.Left;
        timeLabel.Width = 150;
        timeLabel.TextAlign = ContentAlignment.MiddleLeft;
        timeLabel.Padding = new Padding(6, 0, 0, 0);
        timeLabel.Text = "0:00.0 / 0:00.0";

        shapeDrop = Drop(EditorCatalog.Shapes.Select(s => s.Name), 0);
        shapeDrop.Width = 190;
        shapeDrop.SelectedIndexChanged += (_, _) => ShapeChosen();

        FlowLayoutPanel rightTools = new() { Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(0, 7, 8, 0), WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        rightTools.Controls.Add(Flat("Fullscreen", (_, _) => SetMode(EditorWindowMode.Fullscreen)));
        shapeDrop.Margin = new Padding(0, 0, 8, 0);
        rightTools.Controls.Add(shapeDrop);

        controls.Controls.Add(timeLabel);
        controls.Controls.Add(rightTools);
        controls.Controls.Add(transport);

        playerFrame.Dock = DockStyle.Fill;
        BuildMixer();
        playerFrame.Controls.Add(host);
        playerFrame.Controls.Add(mixer);
        playerFrame.Controls.Add(controls);
        centre.Controls.Add(playerFrame);

        // ---- bottom: the timeline and its tools
        bottom.Dock = DockStyle.Bottom;
        bottom.Height = Math.Clamp(settings.EditorTimelineHeight, 140, 700);

        // The buttons wrap onto a second line (and the row grows) when the timeline is narrow, so none is cut off.
        FlowLayoutPanel tools = new() { Dock = DockStyle.Top, Height = 34, Padding = new Padding(10, 5, 0, 0), WrapContents = true };
        tools.Resize += (_, _) =>
        {
            int wanted = Math.Max(34, tools.GetPreferredSize(new Size(tools.Width, 0)).Height + 2);

            if (tools.Height != wanted)
                tools.Height = wanted;
        };
        tools.Controls.Add(Flat("Undo", (_, _) => project.Undo()));
        tools.Controls.Add(Flat("Redo", (_, _) => project.Redo()));
        tools.Controls.Add(Flat("Split  S", (_, _) => SplitHere()));
        tools.Controls.Add(Flat("Trim...", (_, _) => TrimClicked()));
        tools.Controls.Add(Flat("Delete", (_, _) => DeleteSelected()));
        tools.Controls.Add(Flat("Duplicate", (_, _) => DuplicateSelected()));
        tools.Controls.Add(Flat("Freeze", (_, _) => _ = FreezeFrameAsync()));
        tools.Controls.Add(Flat("Snapshot", (_, _) => _ = SnapshotAsync()));
        tools.Controls.Add(Flat("Zoom -", (_, _) => view.SetZoom(view.Zoom * 0.8, view.Width / 2f)));
        tools.Controls.Add(Flat("Zoom +", (_, _) => view.SetZoom(view.Zoom * 1.25, view.Width / 2f)));
        tools.Controls.Add(Flat("Fit  \\", (_, _) => view.FitAll()));
        tools.Controls.Add(Flat("Save...", (_, _) => SaveProject()));
        tools.Controls.Add(Flat("Open...", (_, _) => LoadProject()));

        view.Dock = DockStyle.Fill;
        bottom.Controls.Add(view);
        bottom.Controls.Add(tools);

        // Docking is worked out from the last control added back to the first: the one that fills goes in first.
        // Drag bars between the panels scale each of them; the size is remembered.
        header.Role = "header";
        left.Role = "tools";
        right.Role = "details";
        bottom.Role = "timeline";
        playerFrame.Role = "player";

        // Where each panel sits comes from the saved layout (see EditorLayout / ApplyLayout).
        layout = EditorLayout.Parse(settings.EditorLook.Layout, settings);
        slots[EditorLayout.Tools] = (left, new PanelSplitter(left, PanelSide.Left, 200, () => RoomFor(EditorLayout.Tools), () => PanelResized(EditorLayout.Tools)));
        slots[EditorLayout.Details] = (right, new PanelSplitter(right, PanelSide.Right, 200, () => RoomFor(EditorLayout.Details), () => PanelResized(EditorLayout.Details)));
        slots[EditorLayout.Timeline] = (bottom, new PanelSplitter(bottom, PanelSide.Bottom, 120, () => RoomFor(EditorLayout.Timeline), () => PanelResized(EditorLayout.Timeline)));
        splitters.AddRange(slots.Values.Select(s => s.Bar));

        Controls.Add(centre);

        foreach ((Panel panel, PanelSplitter bar) in slots.Values)
        {
            bar.Live += LiveRelayout;
            Controls.Add(bar);
            Controls.Add(panel);
        }

        Controls.Add(progress);
        Controls.Add(header);
        ApplyLayout();

        Paint += (_, e) =>
        {
            if (mode == EditorWindowMode.Windowed && !maximised)
            {
                using Pen edge = new(Theme.Mix(MenuSkin.Back, MenuSkin.Accent, 0.4f));
                e.Graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
            }
        };

        ApplyFrames();
        UpdateEdge();
        PaintModeButtons();
    }

    // ---------------------------------------------------------------- the menu's frame around the panels

    private bool framesHooked;

    // Each panel gets the outline the menu window has (its border colour and thickness) and room for it inside.
    private void ApplyFrames()
    {
        int t = MenuSkin.Thickness;

        foreach (Panel panel in new[] { left, right, bottom, playerFrame })
        {
            panel.Padding = new Padding(t);

            if (!framesHooked)
            {
                Panel p = panel;
                p.Paint += (_, e) => MenuSkin.Frame(e.Graphics, p.ClientRectangle, Theme.Mix(MenuSkin.Border, MenuSkin.Accent, 0.35f), radius: 0); // square: the tabs, picture and timeline inside are square too
                p.Resize += (_, _) => p.Invalidate();
            }
            else
            {
                panel.Invalidate();
            }
        }

        framesHooked = true;
        centre.Padding = Padding.Empty;
    }

    // Not enough room for the title to show beside the buttons (a small window): the buttons move to a second row, so the title bar
    // always has a free stretch to drag the window by.
    private void ArrangeHeader()
    {
        if (headerButtons == null)
            return;

        int needed = headerButtons.GetPreferredSize(Size.Empty).Width + 3 * Scaled(CaptionButton.ButtonWidth) + Scaled(220);
        bool below = header.Width < needed;

        if (below == buttonsBelow)
            return;

        buttonsBelow = below;
        header.SuspendLayout();

        if (below)
        {
            titleRow.Controls.Remove(headerButtons);
            headerButtons.AutoSize = false;
            headerButtons.Dock = DockStyle.Fill;
            headerButtons.Padding = new Padding(10, 5, 10, 0);
            header.Controls.Add(headerButtons);
            header.Controls.SetChildIndex(headerButtons, 0);
            header.Height = 2 * HeaderHeight;
        }
        else
        {
            header.Controls.Remove(headerButtons);
            headerButtons.Dock = DockStyle.Right;
            headerButtons.AutoSize = true;
            headerButtons.Padding = new Padding(0, 5, 10, 0);
            titleRow.Controls.Add(headerButtons);
            titleRow.Controls.SetChildIndex(headerButtons, 1);
            header.Height = HeaderHeight;
        }

        header.ResumeLayout(true);
    }

    // ---------------------------------------------------------------- window modes

    // The middle title bar button: fill the screen's work area (the taskbar stays) and back.
    private void ToggleMaximise()
    {
        if (mode != EditorWindowMode.Windowed)
        {
            SetMode(EditorWindowMode.Windowed);
            return;
        }

        // Windows grows or shrinks the window itself (see CreateParams below).
        WindowState = maximised ? FormWindowState.Normal : FormWindowState.Maximized;
        SyncWindowState();
    }

    protected override Size SizeFromClientSize(Size clientSize) => clientSize;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowMotion.Allow(this, Theme.AnimationScale < 30);
    }

    // The window was maximised, restored or snapped (by the button, the keyboard, a drag to an edge): the buttons and the edge follow.
    private void SyncWindowState()
    {
        if (WindowState == FormWindowState.Minimized || WindowState == shownState)
            return;

        shownState = WindowState;

        // The window has its new size at once (Windows animates a picture of it): lay everything out and paint it now, not
        // after the usual short wait, so the player and the panels are right when the animation ends.
        // Nothing is painted while the many controls move (that showed half-laid-out black pieces), then everything once.
        SendMessage(Handle, 0x000B, IntPtr.Zero, IntPtr.Zero);   // WM_SETREDRAW off

        try
        {
            RelayoutNow();
            maximiseButton.Kind = maximised ? CaptionKind.Restore : CaptionKind.Maximise;
            UpdateEdge();
            PerformLayout();
        }
        finally
        {
            SendMessage(Handle, 0x000B, (IntPtr)1, IntPtr.Zero);   // on
        }

        RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100);   // invalidate, erase, all children, update now
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr window, IntPtr area, IntPtr region, uint flags);

    // The window has no system border, so its edge strip is the form's own padding: the children never cover it,
    // which is what lets WM_NCHITTEST (below) resize the window from the edges.
    // Dragging the window's edge leaves stale pieces of the old size (the WPF player does not repaint in step): redraw once it stops.
    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        userResizing = false;
        relayoutTimer.Stop();
        UpdateZoom();  // a window made much bigger or smaller scales everything with it
        Invalidate(true);
        ShowDetails(); // rows that wrap (the toggle buttons) are measured for the new width
    }

    // While the window's edge or a panel's bar is dragged everything follows live (a short timer keeps it light).
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        SyncWindowState();

        if (IsHandleCreated && Visible)
            LiveRelayout();
    }

    private void UpdateEdge()
    {
        Padding = mode == EditorWindowMode.Windowed && !maximised ? new Padding(Grip - 1) : Padding.Empty;
    }

    private void HeaderMouse(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || mode != EditorWindowMode.Windowed)
            return;

        if (e.Clicks == 2)
        {
            ToggleMaximise();
            return;
        }

        // Windows moves the window itself: dragging to a screen edge snaps it, dragging from maximised restores it.
        ReleaseCapture();
        SendMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, (IntPtr)2 /* HTCAPTION */, IntPtr.Zero);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

    public void SetMode(EditorWindowMode next, bool remember = true)
    {
        // Pressing the mode you are already in goes back to the window.
        if (next == mode && next != EditorWindowMode.Windowed)
            next = EditorWindowMode.Windowed;

        ApplyMode(next, remember);
    }

    private void ApplyMode(EditorWindowMode next, bool remember)
    {
        // Leaving the window for a fullscreen mode remembers its place (and whether it was maximised) for the way back.
        if (mode == EditorWindowMode.Windowed && next != EditorWindowMode.Windowed)
        {
            returnMaximised = maximised;
            normalBounds = maximised ? RestoreBounds : Bounds;

            if (maximised)
                WindowState = FormWindowState.Normal;
        }

        // Building the window (Shown, nothing remembered) in the window mode it already has: it is where it is, and it may be
        // being built off-screen behind its opening fade, so it must not be moved.
        bool alreadyThere = !remember && mode == EditorWindowMode.Windowed && next == EditorWindowMode.Windowed;

        mode = next;
        Rectangle screen = Screen.FromControl(this).Bounds;

        SuspendLayout();

        switch (next)
        {
            case EditorWindowMode.Windowed:
                TopMost = false;

                if (!alreadyThere)
                    Bounds = normalBounds;

                if (returnMaximised)
                {
                    WindowState = FormWindowState.Maximized;
                    returnMaximised = false;
                }

                break;

            case EditorWindowMode.WindowedFullscreen:
                TopMost = false;
                Bounds = screen;
                break;

            case EditorWindowMode.Fullscreen:
                TopMost = true;
                Bounds = screen;
                break;
        }

        // The fullscreen player shows the picture only; the controls come back when the mouse moves.
        bool player = next == EditorWindowMode.Fullscreen;
        header.Visible = !player;
        progress.Visible = !player;
        controls.Visible = !player;

        foreach ((string id, (Panel panel, PanelSplitter bar)) in slots)
            panel.Visible = bar.Visible = !player && layout[id].Shown;

        centre.Padding = Padding.Empty;
        playerFrame.Padding = player ? Padding.Empty : new Padding(MenuSkin.Thickness);
        BackColor = player ? Color.Black : MenuSkin.Back;

        chromeTimer.Enabled = player;
        idleTicks = 0;
        lastCursor = Cursor.Position;

        UpdateEdge();
        ResumeLayout(true);
        UpdateZoom();
        PaintModeButtons();
        Invalidate();

        if (remember)
        {
            settings.EditorMode = (int)next;
            save();
        }

        if (player)
            Cursor.Hide();
        else
            Cursor.Show();

        SchedulePreview();
    }

    private void PaintModeButtons()
    {
        for (int i = 0; i < modeButtons.Count; i++)
        {
            modeButtons[i].Active = i == (int)mode;
            modeButtons[i].Invalidate();
        }
    }

    // In the fullscreen player the controls show while the mouse moves and hide after a moment.
    private void OnChromeTick()
    {
        if (mode != EditorWindowMode.Fullscreen)
            return;

        if (Cursor.Position != lastCursor)
        {
            lastCursor = Cursor.Position;
            idleTicks = 0;

            if (!controls.Visible)
            {
                controls.Visible = true;
                Cursor.Show();
            }
        }
        else if (++idleTicks > 16 && controls.Visible)
        {
            controls.Visible = false;
            Cursor.Hide();
        }
    }

    // A real top-level window with no visible frame: Windows still sizes it, snaps it to screen edges (drag or Win + arrows),
    // maximises it, lists it on the taskbar with its menu, and minimises it from the taskbar button.
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            // (No WS_SYSMENU: with it Windows paints its own title bar over the editor's header.)
            // WS_CAPTION is what makes Windows animate maximise / restore / minimise (a window without it jumps); its frame is
            // taken away again in WndProc (WM_NCCALCSIZE gives the whole window to the client), so nothing of it shows.
            cp.Style |= 0x00040000 /* WS_THICKFRAME */ | 0x00010000 /* WS_MAXIMIZEBOX */ | 0x00020000 /* WS_MINIMIZEBOX */ | 0x00C00000 /* WS_CAPTION */;
            return cp;
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NcRect
    {
        public int Left, Top, Right, Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84, WM_GETMINMAXINFO = 0x24;

        // The frame Windows would draw is taken away: the whole window is the editor's own picture.
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            // A maximised window with a sizing frame is placed with its frame hanging over the screen on every side. The frame is
            // not drawn, so the picture would hang over too (cut at the edges and under the taskbar): the client is exactly the work area.
            if (IsZoomed(Handle))
            {
                Rectangle area = Screen.FromHandle(Handle).WorkingArea;
                NcRect rect = new() { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
                System.Runtime.InteropServices.Marshal.StructureToPtr(rect, m.LParam, false);   // the first rectangle of the parameters
            }

            m.Result = IntPtr.Zero;
            return;
        }

        // ... and never painted back (activating the window or changing its text makes Windows draw a title bar otherwise).
        if (m.Msg is 0x85 /* WM_NCPAINT */ or 0xAE /* WM_NCUAHDRAWCAPTION */ or 0xAF /* WM_NCUAHDRAWFRAME */)
        {
            m.Result = IntPtr.Zero;
            return;
        }

        if (m.Msg == 0x86 /* WM_NCACTIVATE */)
        {
            m.Result = (IntPtr)1;
            return;
        }

        // Maximised = the screen's work area (the taskbar stays visible), not the screen with the frame hanging over it.
        if (m.Msg == WM_GETMINMAXINFO && mode == EditorWindowMode.Windowed)
        {
            base.WndProc(ref m);
            Screen screen = Screen.FromHandle(Handle);
            MinMaxInfo info = System.Runtime.InteropServices.Marshal.PtrToStructure<MinMaxInfo>(m.LParam);
            info.MaxPosition = new Point(screen.WorkingArea.X - screen.Bounds.X, screen.WorkingArea.Y - screen.Bounds.Y);
            info.MaxSize = new Point(screen.WorkingArea.Width, screen.WorkingArea.Height);
            System.Runtime.InteropServices.Marshal.StructureToPtr(info, m.LParam, false);
            return;
        }

        // Resize from the edges of the window (the strip is the form's own padding, see UpdateEdge).
        if (m.Msg == WM_NCHITTEST && mode == EditorWindowMode.Windowed && !maximised)
        {
            Point p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            bool l = p.X < Grip, r = p.X >= Width - Grip, t = p.Y < Grip, b = p.Y >= Height - Grip;

            int hit = (l, r, t, b) switch
            {
                (true, _, true, _) => 13,
                (_, true, true, _) => 14,
                (true, _, _, true) => 16,
                (_, true, _, true) => 17,
                (true, _, _, _) => 10,
                (_, true, _, _) => 11,
                (_, _, true, _) => 12,
                (_, _, _, true) => 15,
                _ => 0
            };

            if (hit != 0)
            {
                m.Result = (IntPtr)hit;
                return;
            }
        }

        base.WndProc(ref m);
    }

    // ---------------------------------------------------------------- keys, drop, theme, closing

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Typing in a text box must not trigger the editing keys; only Ctrl combinations, F11 and Esc pass.
        if (FocusedControl() is TextBox && (keyData & Keys.Control) == 0 && keyData != Keys.F11 && keyData != Keys.Escape)
            return base.ProcessCmdKey(ref msg, keyData);

        double amount = (keyData & Keys.Shift) != 0 ? 5 : (keyData & Keys.Control) != 0 ? 0.04 : 1;

        switch (keyData)
        {
            case Keys.F11:
                SetMode(EditorWindowMode.WindowedFullscreen);
                return true;

            case Keys.F1:
                OpenGuide();
                return true;

            case Keys.F:
                SetMode(EditorWindowMode.Fullscreen);
                return true;

            case Keys.Escape:
                if (mode != EditorWindowMode.Windowed)
                    SetMode(EditorWindowMode.Windowed);

                return true;

            case Keys.Space:
                TogglePlay();
                return true;

            case Keys.S:
            case Keys.Control | Keys.B:
                SplitHere();
                return true;

            case Keys.Q:
                TrimToPlayhead(cutStart: true);
                return true;

            case Keys.W:
                TrimToPlayhead(cutStart: false);
                return true;

            case Keys.Delete:
                DeleteSelected();
                return true;

            case Keys.Home:
                GoTo(0);
                return true;

            case Keys.End:
                GoTo(project.TotalLength);
                return true;

            case Keys.Control | Keys.Z:
                project.Undo();
                return true;

            case Keys.Control | Keys.Y:
            case Keys.Control | Keys.Shift | Keys.Z:
                project.Redo();
                return true;

            case Keys.Control | Keys.D:
                DuplicateSelected();
                return true;

            case Keys.Control | Keys.O:
                ImportDialog();
                return true;

            case Keys.Control | Keys.S:
                SaveProject();
                return true;

            case Keys.Control | Keys.E:
                ExportClicked();
                return true;

            case Keys.Oemplus:
            case Keys.Add:
                view.SetZoom(view.Zoom * 1.25, view.Width / 2f);
                return true;

            case Keys.OemMinus:
            case Keys.Subtract:
                view.SetZoom(view.Zoom * 0.8, view.Width / 2f);
                return true;

            case Keys.OemBackslash:
            case Keys.OemPipe:
                view.FitAll();
                return true;
        }

        switch (keyData & Keys.KeyCode)
        {
            case Keys.Left:
                GoTo(view.Position - amount);
                return true;

            case Keys.Right:
                GoTo(view.Position + amount);
                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private Control? FocusedControl()
    {
        Control? c = ActiveControl;

        while (c is ContainerControl container && container.ActiveControl != null)
            c = container.ActiveControl;

        return c;
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            e.Effect = DragDropEffects.Copy;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
            _ = AddFilesAsync(files.Where(File.Exists));
    }

    private void OnThemeChanged()
    {
        if (!IsDisposed && IsHandleCreated)
            BeginInvoke(new Action(Restyle));
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr handle, string appName, string? idList);

    // Dark scroll bars on the side panels when the theme is dark.
    private void DarkScrollBars()
    {
        string theme = MenuSkin.Back.GetBrightness() < 0.5f ? "DarkMode_Explorer" : "Explorer";

        foreach (Control c in new Control[] { right, detailsBody, left })
        {
            if (c.IsHandleCreated)
                SetWindowTheme(c.Handle, theme, null);
        }
    }

    // The menu's theme changed: every colour is taken again.
    private void Restyle()
    {
        BackColor = mode == EditorWindowMode.Fullscreen ? Color.Black : MenuSkin.Back;
        ForeColor = MenuSkin.Text;

        void Walk(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is MenuButton b)
                    ColourButton(b);
                else if (c is TextBox box)
                {
                    box.BackColor = Theme.Mix(MenuSkin.Back, Color.Black, 0.2f);
                    box.ForeColor = MenuSkin.Strong;
                }
                else if (c is FlatSlider slider)
                {
                    slider.BackColor = EditorBackdrop.Glass ? Color.Transparent : MenuSkin.Back;
                    slider.ForeColor = MenuSkin.Text;
                    slider.AccentColor = MenuSkin.Accent;
                }
                else if (c is not (ElementHost or TimelineControl or ThemedDropDown or TabStrip or TileGrid or CaptionButton or LevelMeter))
                {
                    // Over a picture the containers and labels let it show through.
                    bool glass = EditorBackdrop.Glass && c != header && c is Panel or Label && c.Tag as string != "solid";
                    // Whatever sits on the title bar shows the bar's colour (the window buttons would otherwise differ from it).
                    bool onBar = false;

                    for (Control? up = c.Parent; up != null && !onBar; up = up.Parent)
                        onBar = up == header;

                    // A see-through parent made the buttons' rounded corners show stray lines, so on the bar it is the bar's colour (see-through only over a picture).
                    c.BackColor = c == header || (onBar && !EditorBackdrop.Glass) ? MenuSkin.Bar : glass || onBar ? Color.Transparent : MenuSkin.Back;
                    c.ForeColor = MenuSkin.Text;
                }

                Walk(c);
            }
        }

        Walk(this);
        ApplyFrames();
        PaintModeButtons();
        DarkScrollBars();
        Invalidate(true);
    }

    /// <summary>The editor's own look changed (from the Style window): take every colour, font and size again.</summary>
    public void ApplyLook()
    {
        if (IsDisposed)
            return;


        EditorLook look = settings.EditorLook;
        EditorBackdrop.Use(look);
        backdropTimer.Enabled = EditorBackdrop.Animated;
        Opacity = Math.Clamp(look.WindowOpacity, 30, 100) / 100.0;
        // The controls first (they read the old size, even those that only inherit the window's font), then the window.
        // (The text size and the window's zoom together: see MenuSkin.TextPercent.)
        RefreshFonts(this, appliedFontScale / 100f, MenuSkin.TextPercent / 100f);
        Font = MenuSkin.Font(9f);
        appliedFontScale = MenuSkin.TextPercent;
        Restyle();
        view.Invalidate();
        ShowTool(toolTabs.SelectedIndex);
        ShowDetails();
        Kit.NotifyStyleChanged();   // the kit's controls take the new look
        Invalidate(true);
    }

    private int appliedFontScale = 100;

    // A new picture or the next frame of a GIF: everything that shows it is painted again.
    private void OnBackdropChanged()
    {
        if (!IsDisposed && IsHandleCreated)
            BeginInvoke(new Action(() => Invalidate(true)));
    }

    // Controls keep the font they were made with: give every one the current font again, with its size and style
    // (the size it was made with is the shown size divided by the scale that was in force).
    private void RefreshFonts(Control root, float oldScale, float newScale)
    {
        // Read every size first: a control that only inherits its font would otherwise read its parent's new one.
        List<(Control Control, float Size, FontStyle Style)> all = new();
        float ratio = newScale / Math.Max(0.3f, oldScale);
        HashSet<Control> keepSize = new(slots.Values.Select(s => (Control)s.Panel)) { centre, playerFrame, host };

        // Nothing is laid out while hundreds of sizes and fonts change (each change laid its whole chain out again, which
        // took most of a quarter second on maximising): every container once, at the end, the innermost first.
        List<Control> held = new();

        void Hold(Control parent)
        {
            if (parent.Controls.Count == 0)
                return;

            parent.SuspendLayout();
            held.Add(parent);

            foreach (Control child in parent.Controls)
                Hold(child);
        }

        Hold(root);

        void Collect(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is not (ElementHost or CaptionButton))
                    all.Add((c, (float)Math.Round(c.Font.SizeInPoints / Math.Max(0.3f, oldScale), 1), c.Font.Style));

                // Fixed sizes grow and shrink with the text and the window, so every part stays in proportion (and bigger
                // text is not cut off): rows, buttons, boxes, and the space around them.
                if (Math.Abs(ratio - 1f) > 0.005f && !keepSize.Contains(c) && c is not (PanelSplitter or TimelineControl or ElementHost or CaptionButton or TileGrid))
                {
                    int Grow(int v) => (int)Math.Round(v * ratio);

                    if (c.Dock is DockStyle.Top or DockStyle.Bottom && c.Height > 8 && !c.AutoSize)
                        c.Height = Grow(c.Height);
                    else if (c.Dock is DockStyle.Left or DockStyle.Right && !c.AutoSize && c is not (SkinPanel or FlowLayoutPanel))
                        c.Width = Grow(c.Width);
                    else if (c.Dock == DockStyle.None && !c.AutoSize && c is not (Label or FlowLayoutPanel or TableLayoutPanel or SkinPanel))
                    {
                        c.Height = Grow(c.Height);

                        if (c is not (MenuButton or ThemedDropDown) || c.Width < 400)
                            c.Width = Grow(c.Width);
                    }

                    if (c.Padding != Padding.Empty && c is not (SkinPanel or Form))
                        c.Padding = new Padding(Grow(c.Padding.Left), Grow(c.Padding.Top), Grow(c.Padding.Right), Grow(c.Padding.Bottom));

                    if (c.Margin != Padding.Empty && c.Margin != new Padding(3))
                        c.Margin = new Padding(Grow(c.Margin.Left), Grow(c.Margin.Top), Grow(c.Margin.Right), Grow(c.Margin.Bottom));
                }

                Collect(c);
            }
        }

        Collect(root);

        foreach ((Control c, float size, FontStyle style) in all)
        {
            Font next = MenuSkin.Font(size, style);

            if (!next.Equals(c.Font))
                c.Font = next;
        }

        for (int i = held.Count - 1; i >= 0; i--)
        {
            if (!held[i].IsDisposed)
                held[i].ResumeLayout(true);
        }

    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        StopPanelDrag();
        zoomRepaint?.Dispose();
        backdropTimer.Stop();
        styleWindow?.Close();
        guideWindow?.Close();
        EditorSkin.Reset();
        EditorBackdrop.Changed -= OnBackdropChanged;
        EditorBackdrop.Use(null);
        MenuSkin.Look = null;
        MenuSkin.Zoom = 1.0;
        Theme.Configured -= OnThemeChanged;
        clockTimer.Stop();
        chromeTimer.Stop();
        previewTimer.Stop();
        mediaIdle?.Stop();
        mediaIdle?.Dispose();
        effectTimer.Stop();
        effectClipCancel?.Cancel();
        DropEffectClips();
        MemoryTrimmer.TrimSoon(2500);
        previewCancel?.Cancel();
        exportCancel?.Cancel();
        StopAudio();
        stage.Clear();

        if (mode == EditorWindowMode.Fullscreen)
            Cursor.Show();

        Rectangle remembered = mode == EditorWindowMode.Windowed ? (WindowState == FormWindowState.Normal ? Bounds : RestoreBounds) : normalBounds;
        settings.EditorBounds = $"{remembered.X},{remembered.Y},{remembered.Width},{remembered.Height}";
        save();

        media.Source = null;

        foreach (Bitmap b in thumbs.Values)
            b.Dispose();

        base.OnFormClosed(e);
    }
}

internal enum CaptionKind
{
    Minimise,
    Maximise,
    Restore,
    Close
}

// A label that never wraps: when the bar is tight the text ends in "..." instead of breaking onto a second, clipped line.
internal sealed class OneLineLabel : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle area = new(Padding.Left, 0, Math.Max(0, Width - Padding.Horizontal), Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, area, ForeColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}

// A window button (minimise, maximise / restore, close) drawn the way Windows draws them:
// a 46 px wide, full-height button with a thin line icon, and a red close button on hover.
internal sealed class CaptionButton : Control
{
    public const int ButtonWidth = 46;

    private CaptionKind kind;
    private bool hot;

    public CaptionKind Kind
    {
        get => kind;
        set
        {
            kind = value;
            Invalidate();
        }
    }

    public CaptionButton(CaptionKind kind)
    {
        this.kind = kind;
        Width = ButtonWidth;
        Cursor = Cursors.Default;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        hot = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hot = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Color back = MenuSkin.Bar;
        bool close = kind == CaptionKind.Close;

        g.Clear(hot ? (close ? Color.FromArgb(232, 17, 35) : Theme.Mix(back, MenuSkin.Text, 0.16f)) : back);

        Color ink = hot && close ? Color.White : MenuSkin.Strong;
        using Pen pen = new(ink, 1f);

        // Icons are 10 x 10 pixels, centred, drawn on whole pixels so the lines stay sharp.
        int x = (Width - 10) / 2, y = (Height - 10) / 2;

        switch (kind)
        {
            case CaptionKind.Minimise:
                g.DrawLine(pen, x, y + 5, x + 10, y + 5);
                break;

            case CaptionKind.Maximise:
                g.DrawRectangle(pen, x, y, 9, 9);
                break;

            case CaptionKind.Restore:
                g.DrawRectangle(pen, x, y + 2, 7, 7);
                g.DrawLines(pen, new[] { new Point(x + 2, y + 2), new Point(x + 2, y), new Point(x + 9, y), new Point(x + 9, y + 7), new Point(x + 7, y + 7) });
                break;

            default:
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.DrawLine(pen, x, y, x + 10, y + 10);
                g.DrawLine(pen, x + 10, y, x, y + 10);
                break;
        }
    }
}
