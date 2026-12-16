using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using WpfControls = System.Windows.Controls;
using WpfInput = System.Windows.Input;
using WpfImaging = System.Windows.Media.Imaging;
using WpfInterop = System.Windows.Interop;
using WpfMedia = System.Windows.Media;

namespace UtilMaster3000;

// ======================================================
// UTILTUBE PLAYER
// Plays saved MP4 files offline in full quality, or streams any other
// video instantly. Uses the built-in Windows media engine (no extra
// software) and streams from disk / network, so memory stays small.
//
// Things YouTube does not give you:
//   * loop a video, the whole playlist, or just a section (A-B)
//   * any speed from 0.1x to 4x, remembered per channel
//   * audio boost up to 3x for quiet saved videos
//   * frame stepping, snapshots, jump to any % with the number keys
//   * always-on-top mini player, sleep timer, resume where you left off
//   Press F1 or use the ... button for the full list of shortcuts.
// ======================================================

internal enum RepeatMode
{
    Off,
    One,
    Playlist
}

internal sealed class VideoPlayerForm : Form
{
    private static double lastVolume = -1;
    private static double lastSpeed = 1.0;

    private static VideoPlayerForm? current;

    // For the desktop bar: what UtilTube's player is doing, and its buttons from outside.
    private static VideoPlayerForm? Playable => current is { IsDisposed: false, imageMode: false } p && p.index >= 0 && p.index < p.playlist.Count ? p : null;

    public static bool CurrentIsPlaying => Playable?.playing == true;

    public static string? CurrentTitle => Playable?.playlist[Playable.index].Title;

    public static string? PlayingId => Playable?.playlist[Playable.index].Id;

    /// <summary>Where the playing video is, and how long it is, in seconds (0, 0 when nothing).</summary>
    public static (double At, double Length) CurrentTime => Playable is VideoPlayerForm p ? (p.Pos, p.duration) : (0, 0);

    /// <summary>The player's own volume (0 - 1) and mute, or null when nothing plays here.</summary>
    public static (double Level, bool Muted)? CurrentVolume => Playable is VideoPlayerForm p ? (p.media.Volume, p.muted) : null;

    public static void ChangeVolume(double by)
    {
        if (Playable is VideoPlayerForm p)
            p.SetVolume(p.media.Volume + by);
    }

    public static void MuteCurrent() => Playable?.ToggleMute();

    public static void SeekBy(double seconds)
    {
        if (Playable is VideoPlayerForm p && p.duration > 1)
            p.ApplySeek(Math.Clamp((p.Pos + seconds) / p.duration, 0, 1));
    }

    /// <summary>Brings the player's window to the front. False when there is none.</summary>
    public static bool BringForward()
    {
        if (current is not { IsDisposed: false } p)
            return false;

        if (p.WindowState == FormWindowState.Minimized)
            p.WindowState = FormWindowState.Normal;

        p.Show();
        p.Activate();

        return true;
    }

    /// <summary>Set by the program: next past the end of what is lined up goes on to a recommended video; previous first
    /// restarts a video that is further in than this many seconds (0: it always goes back one).</summary>
    public static bool SkipToRecommended { get; set; } = true;

    public static int RestartAfterSeconds { get; set; }

    public static string? CurrentChannel => Playable?.playlist[Playable.index].Channel;

    public static bool IsFullscreen => current is { IsDisposed: false, fullscreen: true };

    /// <summary>0 = play / pause, -1 = back, 1 = on to the next video. False when the player is not open.</summary>
    public static bool Command(int what)
    {
        if (Playable is not VideoPlayerForm player)
            return false;

        if (what == 0)
            player.TogglePlay();
        else
            player.SkipVideo(what);

        return true;
    }

    // The player's own buttons, N / P, the media keys, the desktop bar and the media card all skip through here.
    private void SkipVideo(int way)
    {
        if (imageMode)
        {
            Open(index + way);
            return;
        }

        if (way < 0)
        {
            if (index > 0 && !(RestartAfterSeconds > 0 && Pos > RestartAfterSeconds))
            {
                Open(index - 1);
            }
            else if (duration > 1)
            {
                ApplySeek(0);
                Say("From the start");
            }

            return;
        }

        if (index + 1 < playlist.Count)
            Open(index + 1);
        else if (repeat == RepeatMode.Playlist && playlist.Count > 1)
        {
            Fresh();
            Open(0);
        }
        else if (SkipToRecommended && (EndScreenVisible && endChoices.Count > 0 ? endChoices[0] : BuildChoices(1).FirstOrDefault()) is TubeVideo pick)
            PlayChoice(pick);
        else
            Say(SkipToRecommended ? "Nothing to skip to yet" : "That was the last one");
    }

    private readonly List<TubeVideo> playlist;
    private int index;

    private readonly WpfControls.MediaElement media = new()
    {
        LoadedBehavior = WpfControls.MediaState.Manual,
        UnloadedBehavior = WpfControls.MediaState.Manual,
        Stretch = WpfMedia.Stretch.Uniform,
        ScrubbingEnabled = true
    };

    private readonly WpfControls.TextBlock osd = new()
    {
        Foreground = WpfMedia.Brushes.White,
        Background = new WpfMedia.SolidColorBrush(WpfMedia.Color.FromArgb(185, 0, 0, 0)),
        FontSize = 22,
        Padding = new System.Windows.Thickness(14, 6, 14, 6),
        Margin = new System.Windows.Thickness(22),
        HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
        VerticalAlignment = System.Windows.VerticalAlignment.Top,
        Visibility = System.Windows.Visibility.Collapsed,
        IsHitTestVisible = false
    };

    // Subtitles, drawn over the bottom of the picture.
    private readonly WpfControls.TextBlock subtitleText = new()
    {
        Foreground = WpfMedia.Brushes.White,
        Background = new WpfMedia.SolidColorBrush(WpfMedia.Color.FromArgb(170, 0, 0, 0)),
        FontSize = 28,
        FontWeight = System.Windows.FontWeights.SemiBold,
        TextAlignment = System.Windows.TextAlignment.Center,
        TextWrapping = System.Windows.TextWrapping.Wrap,
        Padding = new System.Windows.Thickness(14, 4, 14, 5),
        Margin = new System.Windows.Thickness(0, 0, 0, 36),
        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
        VerticalAlignment = System.Windows.VerticalAlignment.Bottom,
        Visibility = System.Windows.Visibility.Collapsed,
        IsHitTestVisible = false
    };

    // A picture (opened from the clipboard or as a file) instead of a video.
    private readonly WpfControls.Image picture = new()
    {
        Stretch = WpfMedia.Stretch.Uniform,
        Visibility = System.Windows.Visibility.Collapsed,
        RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
        RenderTransform = new WpfMedia.ScaleTransform(1, 1)
    };

    private bool imageMode;
    private double pictureZoom = 1;

    private readonly ElementHost host = new() { Dock = DockStyle.Fill, TabStop = false };
    private readonly WpfControls.Grid surface = new()
    {
        Background = WpfMedia.Brushes.Black,
        Focusable = true
    };

    // "Up next" screen shown when a video ends.
    private readonly WpfControls.Grid endScreen = new()
    {
        Visibility = System.Windows.Visibility.Collapsed,
        Background = new WpfMedia.SolidColorBrush(WpfMedia.Color.FromArgb(238, 0, 0, 0))
    };

    private readonly WpfControls.TextBlock endTitle = new();
    // 6 suggestions: 3 per row, 2 rows.
    private readonly WpfControls.Primitives.UniformGrid endCards = new() { Columns = 3 };
    private readonly WpfControls.TextBlock endSubtitle = new();
    private readonly System.Windows.Forms.Timer endTimer = new() { Interval = 1000 };
    private readonly List<(WpfControls.Image Image, TubeVideo Video)> endThumbs = new();
    private List<TubeVideo> endChoices = new();
    private int endRemaining;
    private bool endCounting;

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    private readonly Panel bar = new();

    // ---- recommendations panel ----
    private readonly ElementHost sideHost = new() { Dock = DockStyle.Right, Width = 236, Visible = false };
    private readonly WpfControls.StackPanel sideList = new() { Margin = new System.Windows.Thickness(4, 6, 4, 14) };
    private readonly List<(WpfControls.Image Image, TubeVideo Video)> sideThumbs = new();
    private bool sideStale = true;

    private void BuildSidebar()
    {
        WpfControls.ScrollViewer scroll = new()
        {
            Content = sideList,
            VerticalScrollBarVisibility = WpfControls.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = WpfControls.ScrollBarVisibility.Disabled,
            Background = Brush(TubeTheme.Background),
            Focusable = false
        };

        // The scroll bar in the player's own style: thin, rounded, accent coloured,
        // no arrows, transparent track (the default one is a light Windows bar).
        scroll.Resources.Add(typeof(WpfControls.Primitives.ScrollBar), ThemedScrollBarStyle());

        sideHost.Child = scroll;
        sideHost.BackColor = TubeTheme.Background;
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static System.Windows.Style ThemedScrollBarStyle()
    {
        string thumb = Hex(TubeTheme.Mix(TubeTheme.Background, TubeTheme.Accent, 0.5f));
        string hover = Hex(TubeTheme.Mix(TubeTheme.Background, TubeTheme.Accent, 0.8f));

        string xaml = $@"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
       TargetType=""{{x:Type ScrollBar}}"">
  <Setter Property=""Width"" Value=""8""/>
  <Setter Property=""MinWidth"" Value=""8""/>
  <Setter Property=""Background"" Value=""Transparent""/>
  <Setter Property=""Template"">
    <Setter.Value>
      <ControlTemplate TargetType=""{{x:Type ScrollBar}}"">
        <Grid Background=""Transparent"">
          <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType=""{{x:Type Thumb}}"">
                    <Border x:Name=""bar"" Background=""{thumb}"" CornerRadius=""3"" Margin=""1,2,1,2""/>
                    <ControlTemplate.Triggers>
                      <Trigger Property=""IsMouseOver"" Value=""True"">
                        <Setter TargetName=""bar"" Property=""Background"" Value=""{hover}""/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

        return (System.Windows.Style)System.Windows.Markup.XamlReader.Parse(xaml);
    }

    // Shown when you want it and the window is wide enough; never in fullscreen.
    private bool SidebarWanted =>
        TubeLibrary.Instance.Settings.PlayerSidebar && !fullscreen && ClientSize.Width >= 1000 && !imageMode;

    private void UpdateSidebar()
    {
        bool show = SidebarWanted;

        if (sideHost.Visible != show)
        {
            sideHost.Visible = show;
            PlaceBar();
        }

        if (show && sideStale)
            RefreshSidebar();
    }

    private void ToggleSidebar()
    {
        TubeSettings s = TubeLibrary.Instance.Settings;
        s.PlayerSidebar = !s.PlayerSidebar;
        TubeLibrary.Instance.SaveNow();

        sideStale = true;
        UpdateSidebar();
        Say(s.PlayerSidebar
            ? (SidebarWanted ? "Recommendations: on" : "Recommendations: on (the window is too narrow here)")
            : "Recommendations: off");
    }

    /// <summary>Fills the side panel with what to watch next (same picks as "Up next").</summary>
    public void RefreshSidebar()
    {
        sideStale = false;
        sideList.Children.Clear();
        sideThumbs.Clear();

        sideList.Children.Add(new WpfControls.TextBlock
        {
            Text = "Recommended",
            Foreground = Brush(TubeTheme.Accent),
            FontSize = 14,
            FontWeight = System.Windows.FontWeights.SemiBold,
            Margin = new System.Windows.Thickness(8, 4, 0, 6)
        });

        List<TubeVideo> picks;

        try
        {
            picks = BuildChoices(14);
        }
        catch
        {
            picks = new List<TubeVideo>();
        }

        if (picks.Count == 0)
        {
            sideList.Children.Add(new WpfControls.TextBlock
            {
                Text = "Nothing to suggest yet.\nSign in under UtilTube Settings, or let your feeds load.",
                Foreground = Brush(TubeTheme.Text),
                TextWrapping = System.Windows.TextWrapping.Wrap,
                FontSize = 12,
                Margin = new System.Windows.Thickness(8, 4, 8, 0)
            });

            return;
        }

        foreach (TubeVideo video in picks)
        {
            WpfControls.Button card = MakeCard(video, false);
            card.Margin = new System.Windows.Thickness(2, 2, 2, 4);

            // The card's picture is filled when it arrives (the end screen keeps its own list).
            if (card.Content is WpfControls.StackPanel stack && stack.Children[0] is WpfControls.Image image)
            {
                endThumbs.RemoveAll(t => t.Image == image);
                sideThumbs.Add((image, video));
                _ = LoadSideThumbAsync(image, video);
            }

            sideList.Children.Add(card);
        }
    }

    private async Task LoadSideThumbAsync(WpfControls.Image image, TubeVideo video)
    {
        try
        {
            await ThumbCache.EnsureAsync(video.Id);

            if (!IsDisposed)
                OnUi(() => FillThumb(image, video));
        }
        catch
        {
            // No picture: the title is enough.
        }
    }
    private BarWindow barWindow = null!;
    private const int BarHeight = 52;

    // Never takes focus, so the keyboard keeps working in the player.
    private sealed class BarWindow : Form
    {
        public BarWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = TubeTheme.Background;
            Opacity = 0.55;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x00000080;   // no activate, tool window
                return p;
            }
        }

        // F, Space, arrows... work even right after clicking a button here.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
            (Owner is VideoPlayerForm player && player.ForwardKey(keyData)) ||
            base.ProcessCmdKey(ref msg, keyData);
    }

    private sealed class ScreenFadeOverlay : Form
    {
        public ScreenFadeOverlay(Rectangle bounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            BackColor = Color.Black;
            Opacity = 0;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x00000080;
                return p;
            }
        }

        public async Task FadeToAsync(double target, int durationMs)
        {
            double start = Opacity;
            Stopwatch clock = Stopwatch.StartNew();

            while (clock.ElapsedMilliseconds < durationMs)
            {
                double progress = Math.Clamp(clock.Elapsed.TotalMilliseconds / durationMs, 0, 1);
                progress = progress * progress * (3 - 2 * progress);
                Opacity = start + (target - start) * progress;
                await Task.Delay(15);
            }

            Opacity = target;
        }
    }

    internal bool ForwardKey(Keys keyData)
    {
        Message none = default;
        return ProcessCmdKey(ref none, keyData);
    }

    private bool BarShown
    {
        get => barWindow.Visible;
        set
        {
            if (barWindow.Visible == value)
                return;

            if (value)
            {
                // Not before the player itself is on screen (the Shown handler does that).
                if (!Visible || barWindow.IsDisposed)
                    return;

                PlaceBar();
                barWindow.Show(this);
            }
            else
            {
                barWindow.Hide();
            }
        }
    }

    // Over the bottom edge of the picture, as wide as the window.
    private void PlaceBar()
    {
        if (barWindow == null || IsDisposed)
            return;

        Rectangle c = host.RectangleToScreen(host.ClientRectangle);
        barWindow.SetBounds(c.Left, c.Bottom - BarHeight, c.Width, BarHeight);

        double wanted = Math.Clamp(TubeLibrary.Instance.Settings.PlayerBarOpacity, 20, 100) / 100.0;

        if (Math.Abs(barWindow.Opacity - wanted) > 0.01)
            barWindow.Opacity = wanted;
    }
    private readonly Button prev = new();
    private readonly Button play = new();
    private readonly Button next = new();
    private readonly Button speedButton = new();
    private readonly Button repeatButton = new();
    private readonly Button muteButton = new();
    private readonly Button moreButton = new();
    private readonly Button addButton = new();
    private readonly Button fullButton = new();
    private readonly Label time = new();
    private readonly SeekBar seek = new();
    private readonly SeekBar volumeBar = new();

    private readonly System.Windows.Forms.Timer tick = new() { Interval = 100 };
    private readonly System.Windows.Forms.Timer osdTimer = new() { Interval = 1500 };

    private CancellationTokenSource? resolveCts;

    // The media engine only plays plain "http": YouTube's https streams go
    // through this local loopback proxy (see StreamProxy.cs).
    private StreamProxy? proxy;

    // Anything that touches the video / controls after an "await" must run
    // on the window's own thread; this makes that explicit and safe.
    private void OnUi(Action action)
    {
        if (IsDisposed)
            return;

        try
        {
            if (InvokeRequired)
                Invoke(action);
            else
                action();
        }
        catch (ObjectDisposedException)
        {
            // Window closed meanwhile.
        }
    }

    private double duration;
    private double pendingResume;
    private bool playing;
    private bool muted;
    private bool recorded;

    // ---- converted playback (ffmpeg bridge) ----
    // Formats Windows cannot play (mkv, webm, avi, HEVC...) and streams that
    // YouTube hands out in separate parts are converted on the fly. That
    // stream has no seek index, so a seek restarts it at the new time and
    // the position is "start offset + time since the restart".
    private bool bridged;
    private int streamRetries;

    // Stall watchdog: if a streamed picture stops moving, reconnect.
    private double watchPosition = -1;
    private long lastWatchLog;
    private long watchSince;
    private int stallRestarts;
    private BridgeSpec? beforeUpgrade;
    private long upgradedAt;
    private long restartedAt;
    private double bridgeOffset;
    private double bridgeDuration;
    private BridgeSpec? bridgeBase;
    private Func<bool>? fallback;
    private long lastSave;

    private double speed = 1.0;
    private RepeatMode repeat = RepeatMode.Off;

    // Started from a playlist: the next video is the playlist's next one
    // (not a recommendation), and the whole list can loop.
    private bool playlistMode;

    // A-B loop (seconds); b < 0 while only A is set.
    private double abA = -1;
    private double abB = -1;

    // Audio boost: 1.0 = normal. Boosted copies are made with ffmpeg.
    private double boost = 1.0;
    private bool boosting;

    private DateTime? sleepAt;

    // After you seek, show the thumb at the target until the video really
    // gets there (a streamed seek takes a moment). Otherwise the thumb
    // would snap back to the old position and then jump forward again.
    // The media engine can report "ended" more than once for the same
    // play-through; only the first one may advance to another video.
    private bool endedHandled;

    private double seekTarget = -1;
    private long seekHoldUntil;
    private long lastSeekApplied;
    private double lastSeekValue = -1;

    // fullscreen
    private bool fullscreen;
    private FormBorderStyle savedBorder;
    private Rectangle savedBounds;
    private FormWindowState savedState;
    private bool fullscreenTransition;
    private Point lastMouse;
    private long lastMove;

    private static readonly double[] SpeedPresets =
        { 0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0 };

    private static readonly double[] BoostLevels = { 1.0, 1.5, 2.0, 3.0 };

    /// <summary>Opens the player (one window at a time) at the given item.</summary>
    public static VideoPlayerForm Play(List<TubeVideo> playlist, int index) => Play(playlist, index, asPlaylist: false);

    private static VideoPlayerForm Play(List<TubeVideo> playlist, int index, bool asPlaylist)
    {
        if (current != null)
            CloseAnimation.CloseNow(current);

        current = new VideoPlayerForm(playlist, index, asPlaylist);
        current.FormClosed += (_, _) => current = null;
        OpenAnimation.Show(current);

        return current;
    }

    /// <summary>
    /// Plays a playlist in the order given: each video is followed by the next one
    /// in the list, and with loop on the list starts again after the last.
    /// </summary>
    public static VideoPlayerForm PlayList(List<TubeVideo> playlist, bool loop, int start = 0, bool shuffled = false)
    {
        // Starting in the middle (say song 2) plays on to the end; with loop on the
        // cycle then restarts from the first.
        VideoPlayerForm player = Play(playlist, Math.Clamp(start, 0, Math.Max(0, playlist.Count - 1)), asPlaylist: true);

        player.reshuffle = shuffled;
        player.repeat = loop ? RepeatMode.Playlist : RepeatMode.Off;
        player.UpdateButtons();

        return player;
    }

    /// <summary>Plays video files. One file also lines up the others in its folder.</summary>
    public static VideoPlayerForm? OpenFiles(IEnumerable<string> paths)
    {
        List<string> files = paths
            .Where(p => File.Exists(p) && (LocalMedia.IsVideoFile(p) || LocalMedia.IsImageFile(p)))
            .ToList();

        if (files.Count == 0)
            return null;

        int start = 0;

        if (files.Count == 1 && LocalMedia.IsVideoFile(files[0]))
        {
            // Everything else in the folder follows (Up next).
            List<string> siblings = LocalMedia.Siblings(files[0]);
            int at = siblings.FindIndex(f =>
                string.Equals(f, Path.GetFullPath(files[0]), StringComparison.OrdinalIgnoreCase));

            if (at >= 0)
            {
                files = siblings;
                start = at;
            }
        }

        List<TubeVideo> list = files.Select(LocalMedia.ToVideo).ToList();

        return Play(list, start);
    }

    private void OpenFileDialog()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "Open video",
            Filter = LocalMedia.DialogFilter,
            Multiselect = true
        };

        SetPlaying(false);

        if (dialog.ShowDialog(this) == DialogResult.OK)
            OpenFiles(dialog.FileNames);
        else
            SetPlaying(true);
    }

    // ---- state the tests (and other code) can read ----
    public bool Opened { get; private set; }
    public double DurationSeconds => duration;
    public string? Failure { get; private set; }
    public double Speed => speed;
    public RepeatMode Repeat => repeat;
    public double LoopA => abA;
    public double LoopB => abB;
    public double Boost => boost;
    public bool Converting => bridged;
    public double PositionSeconds => Pos;
    public double VolumeLevel => media.Volume;
    public string LastOsd { get; private set; } = "";

    /// <summary>Diagnostics hook (tests): player events in order.</summary>
    public static Action<string>? DebugLog { get; set; }

    private static void Dbg(string message)
    {
        if (!message.StartsWith("endTick"))
            StreamLog.Write("player", message);

        DebugLog?.Invoke(message);
    }

    /// <summary>Tests: always convert streams instead of playing them directly.</summary>
    public static bool ForceBridge { get; set; }
    public static bool NoUpgrade { get; set; }

    private VideoPlayerForm(List<TubeVideo> playlist, int index, bool asPlaylist)
    {
        WpfLite.Prepare();
        this.playlist = playlist;
        playlistMode = asPlaylist;      // (known before the first video opens)

        Text = "UtilTube";
        BackColor = Color.Black;
        ForeColor = TubeTheme.Strong;
        ClientSize = new Size(960, 592);
        MinimumSize = new Size(520, 340);
        StartPosition = FormStartPosition.CenterScreen;

        // "Full windowed": fills the screen but keeps the title bar and
        // taskbar, so nobody has to press the maximize square. (F switches
        // to true fullscreen; Z decides how the picture fills the window.)
        WindowState = FormWindowState.Maximized;

        KeyPreview = true;

        AllowDrop = true;

        DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
                e.Effect = DragDropEffects.Copy;
        };

        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] dropped)
                OpenFiles(dropped);
        };
        DoubleBuffered = true;

        if (lastVolume < 0)
            lastVolume = Math.Clamp(TubeLibrary.Instance.Settings.DefaultVolume, 0, 100) / 100.0;

        // The video surface: a black grid so letterboxing stays black.
        surface.Children.Add(media);
        surface.Children.Add(picture);
        BuildEndScreen();
        surface.Children.Add(endScreen);
        surface.Children.Add(osd);
        surface.Children.Add(subtitleText);
        host.Child = surface;

        surface.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != WpfInput.Key.Left && e.Key != WpfInput.Key.Right)
                return;

            Keys key = e.Key == WpfInput.Key.Left ? Keys.Left : Keys.Right;
            WpfInput.ModifierKeys modifiers = WpfInput.Keyboard.Modifiers;
            if ((modifiers & WpfInput.ModifierKeys.Shift) != 0)
                key |= Keys.Shift;
            if ((modifiers & WpfInput.ModifierKeys.Control) != 0)
                key |= Keys.Control;

            if (ForwardKey(key))
                e.Handled = true;
        };

        // Click = play / pause, double click = fullscreen, wheel = volume.
        surface.MouseLeftButtonDown += (_, e) =>
        {
            surface.Focus();

            if (e.ClickCount == 2)
                ToggleFullscreen();
            else
                TogglePlay();
        };

        surface.MouseWheel += (_, e) =>
        {
            if (imageMode)
                SetPictureZoom(pictureZoom * (e.Delta > 0 ? 1.15 : 1 / 1.15));
            else
                SetVolume(media.Volume + (e.Delta > 0 ? 0.05 : -0.05));
        };

        surface.MouseRightButtonUp += (_, _) => ShowMenu(Cursor.Position);

        media.Volume = lastVolume;
        media.MediaOpened += (_, _) => OnOpened();
        media.MediaEnded += (_, _) => OnEnded();
        media.MediaFailed += (_, e) => OnFailed(e.ErrorException);

        BuildBar();

        Controls.Add(host);

        // Recommendations beside the picture.
        BuildSidebar();
        Controls.Add(sideHost);

        // The controls live in their own see-through window floating over the
        // bottom of the picture (the video keeps the whole window).
        bar.Dock = DockStyle.Fill;
        barWindow = new BarWindow();
        barWindow.Controls.Add(bar);

        LocationChanged += (_, _) =>
        {
            if (!fullscreenTransition)
                PlaceBar();
        };
        SizeChanged += (_, _) =>
        {
            if (!fullscreenTransition)
            {
                UpdateSidebar();
                PlaceBar();
            }
        };
        Shown += (_, _) =>
        {
            PlaceBar();

            // The mouse-move logic may already have shown it.
            if (!barWindow.Visible && !barWindow.IsDisposed)
                barWindow.Show(this);
        };
        FormClosed += (_, _) => barWindow.Close();
        CloseAnimation.Attach(this, () =>
        {
            if (!barWindow.IsDisposed)
                barWindow.Hide();
        });

        host.Resize += (_, _) => ApplyFit();

        tick.Tick += (_, _) => OnTick();
        tick.Start();

        smoothTimer.Tick += (_, _) => SmoothSeek();
        smoothTimer.Start();

        osdTimer.Tick += (_, _) =>
        {
            osdTimer.Stop();
            osd.Visibility = System.Windows.Visibility.Collapsed;
        };

        speed = lastSpeed;

        Open(index);
    }

    // --------------------------------------------------
    // ON-SCREEN MESSAGE
    // --------------------------------------------------

    private void Say(string text)
    {
        LastOsd = text;
        osd.Text = text;
        osd.Visibility = System.Windows.Visibility.Visible;

        osdTimer.Stop();
        osdTimer.Start();
    }

    // --------------------------------------------------
    // CONTROLS
    // --------------------------------------------------

    private void IconButton(Button button, string glyph, string tip, int size = 11)
    {
        button.Text = glyph;
        button.Font = new Font("Segoe MDL2 Assets", size);
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = TubeTheme.ActiveRow;
        button.FlatAppearance.MouseDownBackColor = TubeTheme.ActiveRow;
        button.BackColor = TubeTheme.Background;
        button.ForeColor = TubeTheme.Strong;
        button.Size = new Size(32, 28);
        button.Padding = Padding.Empty;
        button.TabStop = false;
        button.Cursor = Cursors.Hand;
        bar.Controls.Add(button);

        new ToolTip().SetToolTip(button, tip);
    }

    private void BuildBar()
    {
        // Two slim rows: the seek line on top, the buttons below it.
        bar.Height = 52;
        bar.BackColor = TubeTheme.Background;

        IconButton(prev, "\uE892", "Previous  (P)");
        IconButton(play, "\uE769", "Play / pause  (Space)", 12);
        IconButton(next, "\uE893", "Next  (N)");
        IconButton(muteButton, "\uE767", "Mute  (M)");
        IconButton(repeatButton, "\uE8EE", "Repeat  (R)");
        IconButton(moreButton, "\uE712", "More  (F1: shortcuts)");
        IconButton(addButton, "\uE710", "Add to playlist  (Q)");
        IconButton(fullButton, "\uE740", "Fullscreen  (F)");

        speedButton.Text = "1x";
        speedButton.Font = TubeTheme.Font(9f, FontStyle.Bold);
        speedButton.FlatStyle = FlatStyle.Flat;
        speedButton.FlatAppearance.BorderSize = 0;
        speedButton.FlatAppearance.MouseOverBackColor = TubeTheme.ActiveRow;
        speedButton.FlatAppearance.MouseDownBackColor = TubeTheme.ActiveRow;
        speedButton.BackColor = TubeTheme.Background;
        speedButton.ForeColor = TubeTheme.Strong;
        speedButton.Size = new Size(48, 28);
        speedButton.Padding = Padding.Empty;
        speedButton.TabStop = false;
        speedButton.Cursor = Cursors.Hand;
        bar.Controls.Add(speedButton);

        new ToolTip().SetToolTip(speedButton, "Speed: click for presets, scroll to fine-tune  ([ ] < >)");

        time.AutoSize = false;
        time.Size = new Size(104, 28);
        time.TextAlign = ContentAlignment.MiddleLeft;
        time.Font = TubeTheme.Font(9f);
        time.ForeColor = TubeTheme.Text;
        time.Text = "0:00 / 0:00";
        bar.Controls.Add(time);

        seek.Height = 16;
        bar.Controls.Add(seek);

        volumeBar.Height = 28;
        volumeBar.Value = lastVolume;
        bar.Controls.Add(volumeBar);

        prev.Click += (_, _) => SkipVideo(-1);
        next.Click += (_, _) => SkipVideo(1);
        play.Click += (_, _) => TogglePlay();
        fullButton.Click += (_, _) => ToggleFullscreen();
        muteButton.Click += (_, _) => ToggleMute();
        repeatButton.Click += (_, _) => CycleRepeat();
        moreButton.Click += (_, _) => ShowMenu(moreButton.PointToScreen(new Point(0, 0)));
        addButton.Click += (_, _) => ShowAddToPlaylist(addButton.PointToScreen(new Point(0, 0)));
        speedButton.Click += (_, _) => ShowSpeedMenu(speedButton.PointToScreen(new Point(0, 0)));

        speedButton.MouseWheel += (_, e) => SetSpeed(speed + (e.Delta > 0 ? 0.05 : -0.05));

        // While dragging, the thumb follows the mouse at once but the video
        // is only asked to seek a few times a second (and finally on release).
        seek.UserChanged += value =>
        {
            if (duration <= 0)
                return;

            seekTarget = Math.Clamp(value * duration, 0, duration - 0.3);
            seekHoldUntil = Environment.TickCount64 + 8000;

            if (!bridged && Environment.TickCount64 - lastSeekApplied >= 150)
                ApplySeek(value);
        };

        seek.DragCompleted += value =>
        {
            if (duration > 0 && Math.Abs(value - lastSeekValue) > 0.0005)
                ApplySeek(value);
        };

        volumeBar.UserChanged += value => SetVolume(value);

        bar.Resize += (_, _) => LayoutBar();
        LayoutBar();
    }

    private const int TimeLabelWidth = 118;   // fixed, so the centred group never shifts

    private void LayoutBar()
    {
        // A picture is not a video: only what a picture can do stays on the bar.
        foreach (Control part in new Control[] { seek, play, muteButton, volumeBar, time, repeatButton, speedButton, addButton })
            part.Visible = !imageMode;

        // top row: seek line across the full width
        seek.SetBounds(6, 2, Math.Max(60, bar.Width - 12), 16);

        // bottom row: the playback group in the middle (easy to reach) ...
        int y = imageMode ? 12 : 20;
        int groupWidth = 32 + 32 + 36 + 32 + 78 + TimeLabelWidth;
        int x = Math.Max(6, (bar.Width - groupWidth) / 2);

        prev.Location = new Point(x, y); x += 32;
        play.Location = new Point(x, y); x += 32;
        next.Location = new Point(x, y); x += 36;

        if (imageMode)
        {
            prev.Location = new Point(bar.Width / 2 - 34, y);
            next.Location = new Point(bar.Width / 2 + 2, y);
        }

        muteButton.Location = new Point(x, y); x += 32;
        volumeBar.SetBounds(x, y, 70, 28); x += 78;
        time.AutoSize = false;
        time.SetBounds(x, y, TimeLabelWidth, time.Height);

        // ... and right group
        int right = bar.Width - 6;

        fullButton.Location = new Point(right - 32, y); right -= 32;
        moreButton.Location = new Point(right - 32, y); right -= 32;
        addButton.Location = new Point(right - 32, y); right -= 32;
        repeatButton.Location = new Point(right - 32, y); right -= 32;
        speedButton.Location = new Point(right - 48, y);
    }

    // --------------------------------------------------
    // OPENING A VIDEO
    // --------------------------------------------------

    private TubeVideo Current => playlist[index];

    private void Open(int i)
    {
        if (i < 0 || i >= playlist.Count)
            return;

        Stopwatch step = Stopwatch.StartNew();
        SaveProgress();
        Slow(step, "saving the place in the last video");

        // The one being left was converted while it played: going back to it needs nothing.
        if (playlistMode && !playingKept && proxy?.KeptCopy is string played && index >= 0 && index < playlist.Count)
            ready.Keep(Current.Id, played);
        resolveCts?.Cancel();
        Slow(step, "stopping the last lookup");
        HideEndScreen();
        Slow(step, "hiding the end screen");

        Dbg($"Open({i}) {playlist[i].Title}  (was index {index})");

        index = i;
        TubeVideo video = Current;

        // Keeps the video you are watching safe from auto-delete.
        TubeLibrary.NowPlayingId = video.Id;

        Text = video.Title;
        Opened = false;
        Failure = null;
        duration = 0;
        bridged = false;
        streamRetries = 0;
        playingKept = false;
        openAt = -1;
        swaps = 0;
        swapDeclined = false;
        swapTried.Clear();
        stallRestarts = 0;
        prematureEnds = 0;
        lastPlayPosition = 0;
        ClearSubtitles();
        watchPosition = -1;
        beforeUpgrade = null;
        bridgeBase = null;
        bridgeOffset = 0;
        fallback = null;
        recorded = false;
        endedHandled = false;
        seekTarget = -1;
        lastSeekValue = -1;
        boost = 1.0;
        abA = abB = -1;
        seek.MarkA = seek.MarkB = -1;
        seek.SetLoaded(-1, -1);

        // Streaming (not a file on disk): saving other videos steps aside while it loads.
        if (!(video.File != null && File.Exists(video.File)) && !LocalMedia.IsLocalId(video.Id))
            StreamProxy.NoteStarting();

        // Resume where you stopped (only saved videos keep a position). In a playlist every video starts at its beginning:
        // a song skipped halfway once came up halfway the next time round.
        TubeVideo? saved = TubeLibrary.Instance.Get(video.Id);
        pendingResume = !playlistMode && saved != null && saved.Position > 5 ? saved.Position : 0;

        // The speed you last used for this channel (YouTube forgets it).
        TubeSettings settings = TubeLibrary.Instance.Settings;

        if (settings.RememberChannelSpeed)
        {
            double? remembered = TubeLibrary.Instance.ChannelSpeed(video.Channel);

            if (remembered != null)
                speed = remembered.Value;
        }

        ApplySpeed();

        imageMode = false;
        LayoutBar();
        picture.Visibility = System.Windows.Visibility.Collapsed;
        picture.Source = null;

        if (video.File != null && File.Exists(video.File))
        {
            if (LocalMedia.IsImageFile(video.File))
            {
                ShowPicture(video);
                return;
            }

            StartFile(video, i);
            return;
        }

        // Got ready ahead of time (or kept from playing before): an ordinary file, nothing to look up, fetch or convert.
        if (ready.Find(video.Id) is string file)
        {
            Dbg("from the ready file");
            proxy?.ResetLoaded();
            playingKept = true;
            StartSource(new Uri(file));
            return;
        }

        // Not saved: stream it right away (360p, instant start).
        Slow(step, "setting the player up");
        _ = StreamAsync(video, i);
        Slow(step, "starting the stream");
    }

    // ---------- the neighbours of a playlist, ready before they are wanted ----------

    private readonly ReadySongs ready = new();

    private void GetNeighboursReady()
    {
        if (!playlistMode || playlist.Count < 2)
            return;

        List<TubeVideo> near = new();

        foreach (int step in new[] { 1, -1, 2, -2 })
        {
            int i = index + step;

            if (repeat == RepeatMode.Playlist)
                i = (i % playlist.Count + playlist.Count) % playlist.Count;

            if (i < 0 || i >= playlist.Count || i == index)
                continue;

            TubeVideo next = playlist[i];

            // (saved ones are files already; a very long one is not worth holding on disk)
            if (next.File == null && !LocalMedia.IsLocalId(next.Id) && next.Duration is > 0 and <= 900 && near.All(v => v.Id != next.Id))
                near.Add(next);
        }

        HashSet<string> stay = near.Select(v => v.Id).Append(Current.Id).ToHashSet();

        // Over a game only the two you can step to, and slowly.
        if (MediaCardWindow.SomethingFillsScreen())
            near = near.Take(2).ToList();

        ready.Around(stay, near, LoadAheadAsync);
    }

    private async Task<string?> LoadAheadAsync(TubeVideo video, CancellationToken ct)
    {
        StreamPlan plan = await YtDlp.PlanAsync(video.Id, null, YtDlp.StartHeight, ct);

        // (one that needs converting the picture is left for when it is played: that is heavy work)
        if (IsDisposed || !plan.CopyVideo || plan.Inputs.Count == 0)
            return null;

        proxy ??= new StreamProxy();

        return await proxy.PreloadAsync(
            new BridgeSpec(plan.Inputs.Select(x => new BridgeInput(x.Url, x.Headers)).ToList(), 0, true),
            MediaCardWindow.SomethingFillsScreen() ? 1_000_000 : 0, ct);      // (over a game: about 8 Mbit/s)
    }

    // The window stands still while a step between videos takes long: the log says which one it was.
    private static void Slow(Stopwatch step, string what)
    {
        if (step.ElapsedMilliseconds > 250)
            Dbg($"slow: {what} took {step.ElapsedMilliseconds} ms");

        step.Restart();
    }

    private double Pos =>
        bridged ? bridgeOffset + media.Position.TotalSeconds : media.Position.TotalSeconds;

    private void SetPos(double seconds)
    {
        if (bridged && proxy?.KeptCopy is string kept && File.Exists(kept))
            PlayKept(kept, seconds);
        else if (bridged)
            RestartBridge(seconds);
        else if (openAt >= 0)
            openAt = seconds;           // (the kept file is still opening)
        else
            media.Position = TimeSpan.FromSeconds(seconds);
    }

    private bool playingKept;       // a streamed video now played from its kept, fully converted file
    private double openAt = -1;     // where to go once it has opened

    // From the stream to the finished file at the same video: from here on, jumping is instant and picture and sound stay together.
    private void PlayKept(string file, double seconds)
    {
        Dbg($"from the kept file at {seconds:0.0}s");

        bool wasPlaying = playing;
        restartGeneration++;            // (no restart is waited for any more)
        bridged = false;
        bridgeOffset = 0;
        playingKept = true;
        openAt = Math.Max(0, seconds);
        lastPlayPosition = openAt;
        proxy!.ResetLoaded();
        media.Source = new Uri(file);
        ApplySpeed();

        if (wasPlaying)
            media.Play();
        else
            media.Pause();
    }

    private static bool PlaysNatively(string file) =>
        Path.GetExtension(file).ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".wmv" or ".3gp";

    // A video file: direct when Windows can play it, converted otherwise.
    private void StartFile(TubeVideo video, int target)
    {
        string file = video.File!;

        if (PlaysNatively(file))
        {
            // If the codec turns out to be unsupported, convert it instead.
            fallback = () =>
            {
                BridgeFile(video, target);
                return true;
            };

            StartSource(new Uri(file));
            return;
        }

        BridgeFile(video, target);
    }

    private void ShowPicture(TubeVideo video)
    {
        imageMode = true;
        playing = false;

        try
        {
            media.Stop();
            media.Source = null;

            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(video.File!);
            bitmap.EndInit();
            bitmap.Freeze();

            picture.Source = bitmap;
            FitWindowTo(bitmap.PixelWidth, bitmap.PixelHeight);
            SetPictureZoom(1);
            picture.Visibility = System.Windows.Visibility.Visible;

            Text = video.Title;
            Say("Wheel = zoom,  Ctrl+C = copy");
        }
        catch (Exception)
        {
            Text = "Cannot show this picture";
        }

        LayoutBar();
        UpdateButtons();
    }

    private void SetPictureZoom(double zoom)
    {
        pictureZoom = Math.Clamp(zoom, 1, 12);
        picture.RenderTransform = new WpfMedia.ScaleTransform(pictureZoom, pictureZoom);
    }

    private void CopyPicture()
    {
        try
        {
            string? file = Current.File;

            if (file == null)
                return;

            using System.Drawing.Image loaded = System.Drawing.Image.FromFile(file);
            using System.Drawing.Bitmap copy = new(loaded);

            Clipboard.SetImage(copy);
            Say("Copied");
        }
        catch (Exception)
        {
            Say("Could not copy");
        }
    }

    private void BridgeFile(TubeVideo video, int target)
    {
        string file = video.File!;
        double start = pendingResume;

        pendingResume = 0;
        fallback = null;

        Text = "Preparing...  " + video.Title;

        Task.Run(() => LocalMedia.Probe(file)).ContinueWith(t =>
        {
            if (IsDisposed || index != target)
                return;

            MediaProbe? probe = t.IsCompletedSuccessfully ? t.Result : null;

            double length = probe is { Duration: > 0 } ? probe.Duration : video.Duration;

            if (length > 0 && start > length - 10)
                start = 0;

            OnUi(() =>
            {
                if (IsDisposed || index != target)
                    return;

                Text = video.Title;

                BeginBridge(
                    new BridgeSpec(
                        new List<BridgeInput> { new(file, null) },
                        0,
                        LocalMedia.VideoCanBeCopied(probe)),
                    length,
                    start);
            });
        });
    }

    private void BeginBridge(BridgeSpec spec, double knownDuration, double start)
    {
        proxy ??= new StreamProxy();

        bridged = true;
        bridgeBase = spec;
        bridgeDuration = knownDuration;
        bridgeOffset = start;

        restartOpened = false;
        proxy.ResetLoaded();
        StartSource(new Uri(proxy.RegisterBridge(spec with { StartSeconds = start })));

        // A video that never opens is retried with fresh addresses, not left loading.
        int generation = ++restartGeneration;
        _ = VerifyRestartAsync(generation, start, 0, 16000);
    }

    // Every restart (a seek, or "Reconnecting...") checks itself: if no
    // picture appears it fetches fresh stream addresses and tries again.
    private int restartGeneration;
    private double lastPlayPosition;
    private int prematureEnds;
    private volatile bool restartOpened;

    private void RestartBridge(double seconds) => RestartBridge(seconds, 0);

    private void RestartBridge(double seconds, int attempt)
    {
        if (bridgeBase == null || proxy == null)
            return;

        bool wasPlaying = playing;

        Dbg($"RestartBridge({seconds:0.0}, try {attempt + 1}) from: " + string.Join(" < ",
            new System.Diagnostics.StackTrace().GetFrames().Skip(1).Take(4).Select(f => f.GetMethod()?.Name)));

        restartedAt = Environment.TickCount64;
        bridgeOffset = Math.Max(0, seconds);
        restartOpened = false;
        proxy.ResetLoaded();
        media.Source = new Uri(proxy.RegisterBridge(bridgeBase with { StartSeconds = bridgeOffset }));
        ApplySpeed();

        if (wasPlaying)
            media.Play();
        else
            media.Pause();

        int generation = ++restartGeneration;
        _ = VerifyRestartAsync(generation, seconds, attempt);
    }

    // Runs on the UI thread whatever thread asks (the check below awaits).
    private T OnUiThread<T>(Func<T> read, T fallback)
    {
        try
        {
            if (IsDisposed)
                return fallback;

            return InvokeRequired ? (T)Invoke(read)! : read();
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private async Task VerifyRestartAsync(int generation, double seconds, int attempt, int baseMs = 9000)
    {
        // Seeking inside a fresh stream takes a few seconds; later tries wait longer.
        int timeoutMs = baseMs + attempt * 3000;
        Stopwatch waited = Stopwatch.StartNew();

        try
        {
            while (waited.ElapsedMilliseconds < timeoutMs)
            {
                await Task.Delay(200);

                // 0 = something newer took over (another seek, a new video, closed), 1 = still waiting, 2 = playing
                int state = OnUiThread(() =>
                {
                    if (generation != restartGeneration)
                        return 0;

                    // Picture is moving again (or we are paused and the media opened).
                    return restartOpened && (media.Position.TotalSeconds > 0.3 || !playing) ? 2 : 1;
                }, 0);

                if (state == 0)
                {
                    Dbg($"verify #{generation}: superseded or closed after {waited.ElapsedMilliseconds} ms");
                    return;
                }

                if (state == 2)
                {
                    Dbg($"verify #{generation}: picture moving after {waited.ElapsedMilliseconds} ms");

                    if (attempt > 0)
                        OnUiThread(() => { Say("Back"); return 0; }, 0);

                    return;
                }
            }

            if (OnUiThread(() => generation != restartGeneration || bridgeBase == null, true))
                return;

            string id = OnUiThread(() => Current.Id, "");

            if (attempt >= 3)
            {
                Dbg("restart: gave up after 4 tries");

                // (YouTube refusing every request for it ends up here: another upload of the same title may well play)
                int target = OnUiThread(() => index, -1);

                if (target >= 0 && await TrySameTitleAsync(OnUiThread(() => Current, new TubeVideo()), target))
                    return;

                OnUiThread(() => { Say("Couldn't reconnect. Press F5 to try again, or reopen the video."); return 0; }, 0);
                return;
            }

            Dbg($"restart: no picture after {timeoutMs} ms, trying again with fresh addresses");
            OnUiThread(() => { Say($"Reconnecting (try {attempt + 2} of 4)..."); return 0; }, 0);

            // Fresh stream addresses: the old ones may have gone stale or been refused.
            StreamPlan? plan = null;

            try
            {
                YtDlp.Forget(id);
                plan = await YtDlp.PlanAsync(id, null, YtDlp.StartHeight, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Dbg("restart: new addresses failed: " + ex.Message);
            }

            OnUiThread(() =>
            {
                if (generation != restartGeneration)
                    return 0;

                if (plan != null && !plan.Progressive && plan.Inputs.Count > 0)
                {
                    bridgeBase = new BridgeSpec(
                        plan.Inputs.Select(x => new BridgeInput(x.Url, x.Headers)).ToList(),
                        0,
                        plan.CopyVideo);
                }

                // From the 2nd retry on, start a little earlier: an earlier start is easier to find.
                RestartBridge(attempt >= 1 ? Math.Max(0, seconds - 8) : seconds, attempt + 1);
                return 0;
            }, 0);
        }
        catch (Exception ex)
        {
            Dbg("restart check failed: " + ex.Message);
        }
    }

    private void StartSource(Uri uri)
    {
        media.Source = uri;
        ApplySpeed();
        media.Play();

        playing = true;
        UpdateButtons();
    }

    // Once the video plays steadily, look up the better picture and switch
    // to it at the same spot.
    private async Task UpgradeQualityAsync(TubeVideo video, int target, StreamPlan current)
    {
        int wanted = YtDlp.UpgradeHeight;

        if (NoUpgrade || wanted <= 0 || current.Height >= wanted || current.Progressive)
            return;

        try
        {
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(500);

                if (IsDisposed || index != target || !bridged)
                    return;

                if (Opened && playing && media.Position.TotalSeconds >= 6)
                    break;
            }

            StreamPlan better = await YtDlp.PlanAsync(video.Id, null, wanted, CancellationToken.None);

            if (IsDisposed || index != target || !bridged || bridgeBase == null ||
                better.Progressive || !better.CopyVideo || better.Height <= current.Height || better.Inputs.Count == 0)
            {
                return;
            }

            // Brand-new addresses are refused for ~2.5 s; the first pieces are
            // being fetched meanwhile. Switch only once they are ready.
            await Task.Delay(3500);

            if (IsDisposed || index != target || !bridged || bridgeBase == null)
                return;

            double at = Pos;

            if (duration > 0 && at > duration - 30)
                return;

            // The better stream is started in the background, a few seconds
            // ahead of the picture, and fills its buffer while the current
            // one keeps playing. The switch then costs almost nothing.
            double switchAt = at + 8;

            BridgeSpec upgraded = new(
                better.Inputs.Select(x => new BridgeInput(x.Url, x.Headers)).ToList(),
                switchAt,
                better.CopyVideo);

            proxy ??= new StreamProxy();
            string uri = proxy.PrepareBridge(upgraded);

            Dbg($"upgrade: preparing {better.Height}p to take over at {switchAt:0.0}s");

            if (!await proxy.WaitReadyAsync(uri, 25000))
            {
                Dbg("upgrade: the better stream did not start, staying put");
                return;
            }

            // Let the current picture reach the switch point.
            for (int i = 0; i < 250; i++)
            {
                if (IsDisposed || index != target || !bridged || bridgeBase == null)
                    return;

                if (playing && Pos >= switchAt - 0.15)
                    break;

                await Task.Delay(40);
            }

            double now = Pos;

            if (now < switchAt - 1 || now > switchAt + 5)
                return;

            beforeUpgrade = bridgeBase;
            upgradedAt = restartedAt = Environment.TickCount64;

            bridgeBase = upgraded;
            bridgeOffset = switchAt;

            Dbg($"upgrade: {current.Height}p -> {better.Height}p at {now:0.0}s (copyVideo={better.CopyVideo})");

            media.Source = new Uri(uri);
            ApplySpeed();

            if (playing)
                media.Play();
            else
                media.Pause();

        }
        catch
        {
            // Stay at the current quality.
        }
    }

    private int skippedInARow;

    private void PrefetchNextSongs()
    {
        if (!playlistMode)
            return;

        for (int k = 1; k <= 2; k++)
        {
            int i = index + k;

            if (i >= playlist.Count)
            {
                if (repeat != RepeatMode.Playlist)
                    break;

                i %= playlist.Count;
            }

            TubeVideo next = playlist[i];

            if (next.File != null || LocalMedia.IsLocalId(next.Id))
                continue;

            YtDlp.Prefetch(next.Id, YtDlp.StartHeight);
        }
    }

    // A shuffled list that starts over is shuffled again (not the same order for ever).
    private bool reshuffle;

    private void Fresh()
    {
        if (reshuffle && playlist.Count > 1)
            Shuffler.Again(playlist, playlist[^1]);
    }

    private static bool IsUnavailableError(string message) =>
        System.Text.RegularExpressions.Regex.IsMatch(message,
            @"unavailable|not available|private video|has been removed|terminated|deleted|no longer|blocked|copyright|members[- ]only|who has blocked",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Moves a playlist on past a video that cannot be played. False if there is nothing to move on to.</summary>
    private bool SkipUnavailable(TubeVideo video)
    {
        skippedInARow++;

        // Every video unavailable (with loop on): stop instead of spinning.
        if (skippedInARow > playlist.Count)
            return false;

        int next = index + 1 < playlist.Count ? index + 1 : repeat == RepeatMode.Playlist ? 0 : -1;

        Dbg($"skipping unavailable \"{video.Title}\" ({index + 1} of {playlist.Count})");

        OnUi(() =>
        {
            if (IsDisposed)
                return;

            if (next >= 0)
            {
                Say($"Skipped (unavailable): {Trunc(video.Title, 40)}");
                Open(next);
            }
            else
            {
                Text = video.Title;
                Say("Unavailable: " + Trunc(video.Title, 40));
                SetPlaying(false);
                ShowEndScreen(allowCountdown: false);
            }
        });

        return true;
    }

    private static string Trunc(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "...";

    private async Task StreamAsync(TubeVideo video, int target)
    {
        CancellationTokenSource cts = resolveCts = new CancellationTokenSource();
        CancellationToken token = cts.Token;

        Text = "Loading...  " + video.Title;
        playing = false;
        UpdateButtons();

        try
        {
            Stopwatch planClock = Stopwatch.StartNew();
            StreamPlan plan = await YtDlp.PlanAsync(
                video.Id, null, YtDlp.StartHeight, token);

            Dbg($"stream plan ready in {planClock.Elapsed.TotalSeconds:0.0}s at {plan.Height}p");

            if (token.IsCancellationRequested || IsDisposed || index != target)
                return;

            OnUi(() =>
            {
                proxy ??= new StreamProxy();

                Text = video.Title;

                double length = plan.Duration > 0 ? plan.Duration : video.Duration;

                BridgeSpec spec = new(
                    plan.Inputs.Select(x => new BridgeInput(x.Url, x.Headers)).ToList(),
                    0,
                    plan.CopyVideo);

                if (plan.Progressive && !ForceBridge)
                {
                    // One file with sound: play it directly (instant start,
                    // real seeking). If Windows refuses it, convert instead.
                    fallback = () =>
                    {
                        BeginBridge(spec, length, 0);
                        return true;
                    };

                    StartSource(new Uri(proxy.Register(plan.Inputs[0].Url, plan.Inputs[0].Headers)));
                }
                else
                {
                    BeginBridge(spec, length, 0);
                    _ = UpgradeQualityAsync(video, target, plan);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Moved on to another video.
        }
        catch (Exception ex)
        {
            if (IsDisposed || index != target)
                return;

            // Another upload of the same video (a song most of all) is tried before giving up or moving on.
            if (await TrySameTitleAsync(video, target))
                return;

            // In a playlist a dead entry (deleted, private, blocked) is skipped, not a stop sign.
            if (playlistMode && IsUnavailableError(ex.Message) && SkipUnavailable(video))
                return;

            Failure = ex.Message;

            OnUi(() =>
            {
                Text = video.Title;

                DialogResult save = MessageBox.Show(
                    this,
                    "This video could not be streamed:\n\n" + ex.Message +
                    "\n\nSave it for offline viewing instead?",
                    "UtilTube",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);

                if (save == DialogResult.Yes)
                    TubeLibrary.Instance.Enqueue(video, priority: true);
            });
        }
    }

    // Sizes the window so the picture fills it exactly: the video's own
    // shape, as large as fits the screen (never bigger than 1.5x its pixels).
    private void FitWindowTo(int pixelWidth, int pixelHeight)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0 || fullscreen ||
            WindowState != FormWindowState.Normal)
        {
            return;
        }

        Rectangle area = Screen.FromControl(this).WorkingArea;

        int frameW = Width - ClientSize.Width;
        int frameH = Height - ClientSize.Height;

        double maxW = area.Width * 0.97 - frameW;
        double maxH = area.Height * 0.97 - frameH;

        double scale = Math.Min(Math.Min(maxW / pixelWidth, maxH / pixelHeight), 1.5);

        int w = Math.Max(MinimumSize.Width - frameW, (int)Math.Round(pixelWidth * scale));
        int h = Math.Max(MinimumSize.Height - frameH, (int)Math.Round(pixelHeight * scale));

        ClientSize = new Size(w, h);

        Location = new Point(
            area.Left + (area.Width - Width) / 2,
            area.Top + (area.Height - Height) / 2);
    }

    private static readonly string[] FitNames = { "Auto", "Fill (no black bars)", "Fit (whole picture)" };

    // Decides how the video fills the window. Fill crops the edges so no
    // black bars remain; Fit shows everything; Auto fills when the shapes
    // are close (a small crop) and fits when they are far apart.
    private void ApplyFit()
    {
        int mode = TubeLibrary.Instance.Settings.VideoFit;
        int nw = media.NaturalVideoWidth;
        int nh = media.NaturalVideoHeight;

        bool fill;

        if (mode == 1)
        {
            fill = true;
        }
        else if (mode == 2 || nw <= 0 || nh <= 0 || host.Height <= 0)
        {
            fill = false;
        }
        else
        {
            double videoShape = nw / (double)nh;
            double windowShape = host.Width / (double)host.Height;
            double mismatch = Math.Max(videoShape / windowShape, windowShape / videoShape) - 1;

            fill = mismatch <= 0.08;
        }

        media.Stretch = fill ? WpfMedia.Stretch.UniformToFill : WpfMedia.Stretch.Uniform;
    }

    // ---------- subtitles ----------

    private record struct Cue(double Start, double End, string Text);

    private List<SubtitleTrack>? subTracks;
    private List<Cue> subCues = new();
    private string subLabel = "";
    private string? subLoadingId;
    private Task? subLoadingTask;
    private string? subtitleAutoLoadId;
    private CancellationTokenSource? subtitleDownloadCts;
    private int lastCue = -1;

    private void ClearSubtitles()
    {
        CancelSubtitleDownload();
        subTracks = null;
        subCues = new List<Cue>();
        subLabel = "";
        subtitleAutoLoadId = null;
        lastCue = -1;
        subtitleText.Visibility = System.Windows.Visibility.Collapsed;
    }

    private void CancelSubtitleDownload()
    {
        CancellationTokenSource? cts = subtitleDownloadCts;
        subtitleDownloadCts = null;
        cts?.Cancel();
    }

    private bool SubtitlesAvailable => !LocalMedia.IsLocalId(Current.Id) && !imageMode;

    private SubtitlePopup? subtitlePopup;

    // The subtitle picker: opens at once, looks the tracks up by itself and shows what it is doing.
    private async void ShowSubtitlePicker(Point where)
    {
        if (!SubtitlesAvailable)
        {
            Say(imageMode ? "Pictures have no subtitles" : "Subtitles are for YouTube videos");
            return;
        }

        subtitlePopup?.Close();

        string videoId = Current.Id;
        SubtitlePopup popup = new(subCues.Count > 0 ? subLabel : null, TubeLibrary.Instance.Settings.SubtitleScale);
        subtitlePopup = popup;

        popup.Chosen += async track =>
        {
            popup.Close();
            await ChooseSubtitleAsync(track, videoId);
        };

        popup.TurnedOff += () =>
        {
            popup.Close();
            SubtitlesOff();
        };

        popup.ScaleChanged += percent =>
        {
            TubeLibrary.Instance.Settings.SubtitleScale = percent;
            TubeLibrary.Instance.SaveNow();
            lastCue = -1;
        };

        popup.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(subtitlePopup, popup))
                subtitlePopup = null;
        };

        popup.ShowAbove(this, where);

        if (subTracks == null)
        {
            popup.SetLoading("Looking for subtitles");
            await LoadSubtitleTracksAsync();
        }

        if (popup.IsDisposed || Current.Id != videoId)
            return;

        if (subTracks == null)
            popup.SetMessage("Could not look up subtitles. Check your connection and try again.");
        else if (subTracks.Count == 0)
            popup.SetMessage("This video has no subtitles.");
        else
            popup.SetTracks(subTracks, subCues.Count > 0 ? subLabel : null);
    }

    private Task LoadSubtitleTracksAsync()
    {
        if (!SubtitlesAvailable || subTracks != null)
            return Task.CompletedTask;

        string id = Current.Id;
        if (subLoadingId == id && subLoadingTask != null)
            return subLoadingTask;

        TaskCompletionSource<bool> completion = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
        subLoadingId = id;
        subLoadingTask = completion.Task;
        _ = LoadSubtitleTracksCoreAsync(id, completion);
        return completion.Task;
    }

    private async Task LoadSubtitleTracksCoreAsync(
        string id, TaskCompletionSource<bool> completion)
    {
        try
        {
            Say("Looking for subtitles...");

            List<SubtitleTrack> tracks = await YtDlp.SubtitlesAsync(id, CancellationToken.None);

            if (IsDisposed || Current.Id != id)
                return;

            subTracks = tracks;
            Say(tracks.Count == 0 ? "No subtitles for this video" : tracks.Count + " subtitle track(s) found");
        }
        catch (Exception ex)
        {
            Dbg("subtitles failed: " + ex.Message);
            Say("Couldn't look up subtitles");
        }
        finally
        {
            if (subLoadingId == id)
            {
                subLoadingId = null;
                subLoadingTask = null;
            }

            completion.TrySetResult(true);
        }
    }

    // Best track for what you chose before, else English, else the first.
    private SubtitleTrack? PickTrack()
    {
        if (subTracks == null || subTracks.Count == 0)
            return null;

        string wanted = TubeLibrary.Instance.Settings.SubtitleLanguage;

        return subTracks.FirstOrDefault(t => wanted.Length > 0 && t.Language == wanted && !t.Auto)
               ?? subTracks.FirstOrDefault(t => wanted.Length > 0 && t.Language == wanted)
               ?? subTracks.FirstOrDefault(t => t.Language.StartsWith("en") && !t.Auto)
               ?? subTracks.FirstOrDefault(t => !t.Auto)
               ?? subTracks[0];
    }

    private async Task ToggleSubtitlesAsync()
    {
        if (!SubtitlesAvailable)
            return;

        if (subCues.Count > 0)
        {
            SubtitlesOff();
            return;
        }

        string id = Current.Id;
        await LoadSubtitleTracksAsync();

        if (IsDisposed || Current.Id != id)
            return;

        SubtitleTrack? track = PickTrack();

        if (track != null)
        {
            string wanted = TubeLibrary.Instance.Settings.SubtitleLanguage;
            bool rememberLanguage = wanted.Length == 0 || track.Language == wanted;
            await ChooseSubtitleAsync(track, id, rememberLanguage);
        }
    }

    private async Task RestorePreferredSubtitlesAsync(string videoId)
    {
        if (subtitleAutoLoadId == videoId ||
            string.IsNullOrWhiteSpace(TubeLibrary.Instance.Settings.SubtitleLanguage))
        {
            return;
        }

        subtitleAutoLoadId = videoId;
        await LoadSubtitleTracksAsync();

        if (IsDisposed || Current.Id != videoId || subCues.Count > 0)
            return;

        SubtitleTrack? track = PickTrack();
        if (track != null)
            await ChooseSubtitleAsync(track, videoId, rememberLanguage: false);
    }

    private void SubtitlesOff()
    {
        CancelSubtitleDownload();
        subCues = new List<Cue>();
        subLabel = "";
        lastCue = -1;
        subtitleText.Visibility = System.Windows.Visibility.Collapsed;

        TubeLibrary.Instance.Settings.SubtitleLanguage = "";
        TubeLibrary.Instance.SaveNow();
        Say("Subtitles off");
    }

    private async Task ChooseSubtitleAsync(
        SubtitleTrack track, string videoId, bool rememberLanguage = true)
    {
        if (IsDisposed || Current.Id != videoId)
            return;

        CancelSubtitleDownload();
        CancellationTokenSource cts = new();
        subtitleDownloadCts = cts;
        Say("Loading subtitles...");

        try
        {
            (string text, string ext) = await YtDlp.DownloadSubtitleAsync(
                videoId, track, cts.Token);
            List<Cue> cues = ext.Equals("json3", StringComparison.OrdinalIgnoreCase)
                ? ParseJson3(text)
                : ParseVtt(text);

            if (cts.IsCancellationRequested || IsDisposed || Current.Id != videoId)
                return;

            if (cues.Count == 0)
            {
                Say("That subtitle track is empty");
                return;
            }

            subCues = cues;
            subLabel = track.Name;
            lastCue = -1;

            if (rememberLanguage)
            {
                TubeLibrary.Instance.Settings.SubtitleLanguage = track.Language;
                TubeLibrary.Instance.SaveNow();
            }
            Say("Subtitles: " + track.Name);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Dbg("subtitle download failed: " + ex.Message);
            Say("Couldn't load those subtitles");
        }
        finally
        {
            if (ReferenceEquals(subtitleDownloadCts, cts))
                subtitleDownloadCts = null;
            cts.Dispose();
        }
    }

    private static List<Cue> ParseJson3(string json)
    {
        List<Cue> cues = new();

        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json);

        if (!doc.RootElement.TryGetProperty("events", out System.Text.Json.JsonElement events))
            return cues;

        foreach (System.Text.Json.JsonElement e in events.EnumerateArray())
        {
            if (!e.TryGetProperty("segs", out System.Text.Json.JsonElement segs) ||
                !e.TryGetProperty("tStartMs", out System.Text.Json.JsonElement start))
            {
                continue;
            }

            string text = string.Concat(segs.EnumerateArray()
                .Select(s => s.TryGetProperty("utf8", out System.Text.Json.JsonElement u) ? u.GetString() : ""))
                .Replace('\n', ' ').Trim();

            if (text.Length == 0)
                continue;

            double from = start.GetDouble() / 1000.0;
            double length = e.TryGetProperty("dDurationMs", out System.Text.Json.JsonElement d) ? d.GetDouble() / 1000.0 : 3;

            cues.Add(new Cue(from, from + Math.Max(0.5, length), text));
        }

        return Tidy(cues);
    }

    private static readonly System.Text.RegularExpressions.Regex VttTime = new(
        @"(?<from>(?:\d+:)?\d{2}(?::\d{2})?\.\d{1,3})\s*-->\s*(?<to>(?:\d+:)?\d{2}(?::\d{2})?\.\d{1,3})");

    private static double ParseVttTimestamp(string value)
    {
        string[] parts = value.Split(':');
        double seconds = double.Parse(
            parts[^1], System.Globalization.CultureInfo.InvariantCulture);

        if (parts.Length == 2)
        {
            return double.Parse(
                       parts[0], System.Globalization.CultureInfo.InvariantCulture) * 60 +
                   seconds;
        }

        return double.Parse(
                   parts[0], System.Globalization.CultureInfo.InvariantCulture) * 3600 +
               double.Parse(
                   parts[1], System.Globalization.CultureInfo.InvariantCulture) * 60 +
               seconds;
    }

    private static List<Cue> ParseVtt(string vtt)
    {
        List<Cue> cues = new();
        string[] lines = vtt.Replace("\r", "").Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            System.Text.RegularExpressions.Match m = VttTime.Match(lines[i]);

            if (!m.Success)
                continue;

            List<string> body = new();

            for (i++; i < lines.Length && lines[i].Trim().Length > 0; i++)
                body.Add(System.Text.RegularExpressions.Regex.Replace(lines[i], "<[^>]+>", "").Trim());

            string text = string.Join(" ", body.Where(b => b.Length > 0));

            if (text.Length > 0)
            {
                cues.Add(new Cue(
                    ParseVttTimestamp(m.Groups["from"].Value),
                    ParseVttTimestamp(m.Groups["to"].Value),
                    System.Net.WebUtility.HtmlDecode(text)));
            }
        }

        return Tidy(cues);
    }

    // Sorted, and cut so two cues never overlap on screen.
    private static List<Cue> Tidy(List<Cue> cues)
    {
        cues = cues.OrderBy(c => c.Start).ToList();

        for (int i = 0; i + 1 < cues.Count; i++)
        {
            if (cues[i].End > cues[i + 1].Start)
                cues[i] = cues[i] with { End = cues[i + 1].Start };
        }

        return cues.Where(c => c.End > c.Start).ToList();
    }

    private void UpdateSubtitle(double position)
    {
        if (subCues.Count == 0)
        {
            if (subtitleText.Visibility != System.Windows.Visibility.Collapsed)
                subtitleText.Visibility = System.Windows.Visibility.Collapsed;

            lastCue = -1;
            return;
        }

        int lo = 0, hi = subCues.Count - 1, found = -1;

        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;

            if (subCues[mid].Start > position)
                hi = mid - 1;
            else if (subCues[mid].End <= position)
                lo = mid + 1;
            else
            {
                found = mid;
                break;
            }
        }

        // Size follows the window; the text only changes when the cue does.
        double size = Math.Clamp(host.Height / 22.0, 18, 56) * Math.Clamp(TubeLibrary.Instance.Settings.SubtitleScale, 50, 250) / 100.0;

        if (Math.Abs(subtitleText.FontSize - size) > 1)
            subtitleText.FontSize = size;

        subtitleText.MaxWidth = Math.Max(200, host.Width * 0.86);

        if (found != lastCue)
        {
            lastCue = found;

            if (found < 0)
            {
                subtitleText.Visibility = System.Windows.Visibility.Collapsed;
            }
            else
            {
                subtitleText.Text = subCues[found].Text;
                subtitleText.Visibility = System.Windows.Visibility.Visible;
            }
        }
    }

    private void CycleFit()
    {
        TubeSettings settings = TubeLibrary.Instance.Settings;
        settings.VideoFit = (settings.VideoFit + 1) % FitNames.Length;
        TubeLibrary.Instance.SaveNow();

        ApplyFit();
        Say("Video: " + FitNames[settings.VideoFit]);
    }

    private void OnOpened()
    {
        Opened = true;
        restartOpened = true;
        skippedInARow = 0;

        // Playing a playlist: get the next songs ready now, so there is no silence between them.
        PrefetchNextSongs();
        GetNeighboursReady();

        // A new video: new suggestions.
        sideStale = true;
        UpdateSidebar();

        FitWindowTo(media.NaturalVideoWidth, media.NaturalVideoHeight);
        ApplyFit();

        duration = bridged && bridgeDuration > 0
            ? bridgeDuration
            : media.NaturalDuration.HasTimeSpan
                ? media.NaturalDuration.TimeSpan.TotalSeconds
                : 0;

        if (openAt >= 0)
        {
            media.Position = TimeSpan.FromSeconds(openAt);
            openAt = -1;
        }

        // Continue where you left off (unless it was nearly finished).
        if (pendingResume > 0 && pendingResume < duration - 10)
        {
            SetPos(pendingResume);
            Say("Resuming at " + Format(pendingResume));
        }

        pendingResume = 0;

        // Count it in the watch history once it really started.
        if (!recorded)
        {
            recorded = true;

            // Local files are not YouTube history.
            if (!LocalMedia.IsLocalId(Current.Id))
                TubeLibrary.Instance.RecordWatch(Current);
        }

        if (!imageMode && !LocalMedia.IsLocalId(Current.Id) &&
            !string.IsNullOrWhiteSpace(TubeLibrary.Instance.Settings.SubtitleLanguage))
        {
            _ = RestorePreferredSubtitlesAsync(Current.Id);
        }
    }

    private void OnEnded()
    {
        Dbg($"MediaEnded on {Current.Title} position={Pos:0.0}/{duration:0.0} (last seen {lastPlayPosition:0.0})");

        // A streamed video that "ends" far from its real end means the data
        // stopped coming: carry on from where it was instead of stopping.
        if (bridged && bridgeBase != null && duration > 30 && lastPlayPosition > 0 &&
            lastPlayPosition < duration - 8 && prematureEnds < 6)
        {
            prematureEnds++;
            Dbg($"  ended early at {lastPlayPosition:0.0}s of {duration:0.0}s: reconnecting (try {prematureEnds})");
            Say("Reconnecting...");

            playing = true;
            RestartBridge(Math.Max(0, lastPlayPosition - 1));
            return;
        }

        if (endedHandled)
        {
            Dbg("  (duplicate end ignored)");
            return;
        }

        endedHandled = true;

        Stopwatch step = Stopwatch.StartNew();
        TubeVideo? inLibrary = TubeLibrary.Instance.Get(Current.Id);

        if (inLibrary != null)
            TubeLibrary.Instance.SetWatched(inLibrary, true);

        Slow(step, "marking the last video watched");

        if (repeat == RepeatMode.One)
        {
            endedHandled = false;
            SetPos(0);
            media.Play();
            return;
        }

        // A playlist: straight on to its next video.
        if (playlistMode && index + 1 < playlist.Count)
        {
            endedHandled = false;
            Open(index + 1);
            return;
        }

        // The end of a playlist (no loop): stop here, offering Up next without starting it.
        if (playlistMode && repeat != RepeatMode.Playlist && index + 1 >= playlist.Count)
        {
            SetPlaying(false);
            ShowEndScreen(allowCountdown: false);
            return;
        }

        // Repeating the whole list: wrap around after the last video.
        if (repeat == RepeatMode.Playlist && index + 1 >= playlist.Count && playlist.Count > 0)
        {
            Fresh();
            Open(0);
            return;
        }

        SetPlaying(false);

        // Continue automatically, or let you choose what to watch next.
        ShowEndScreen(allowCountdown: true);
    }

    private async Task ResumeAfterFailureAsync(double resumeAt, int tryNumber)
    {
        try
        {
            string id = Current.Id;
            int target = index;

            // A moment for Windows to let go of the failed stream.
            await Task.Delay(300 * tryNumber);

            StreamPlan plan = await YtDlp.PlanAsync(id, null, YtDlp.StartHeight, CancellationToken.None);

            OnUi(() =>
            {
                if (IsDisposed || index != target)
                    return;

                if (!plan.Progressive && plan.Inputs.Count > 0)
                {
                    bridgeBase = new BridgeSpec(
                        plan.Inputs.Select(x => new BridgeInput(x.Url, x.Headers)).ToList(),
                        0,
                        plan.CopyVideo);
                }

                try
                {
                    media.Close();
                }
                catch
                {
                    // Nothing to reset.
                }

                RestartBridge(resumeAt);
            });
        }
        catch (Exception ex)
        {
            Dbg("resume after failure: " + ex.Message);
        }
    }

    // ---------- a video that will not load: the same title from another upload ----------

    private readonly HashSet<string> swapTried = new();
    private int swaps;
    private bool swapDeclined;

    private async Task SwapOrAskAsync(Exception? error)
    {
        int target = index;

        if (await TrySameTitleAsync(Current, target))
            return;

        swapDeclined = true;
        OnUi(() =>
        {
            if (!IsDisposed && index == target)
                OnFailed(error);
        });
    }

    private static string Plain(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.ToLowerInvariant(), @"[^\p{L}\p{N}]+", " ").Trim();

    // Looks the title up and plays the best other upload: same words, about the same length. Three tries per video at most.
    private async Task<bool> TrySameTitleAsync(TubeVideo bad, int target)
    {
        if (swaps >= 3 || bad.File != null || LocalMedia.IsLocalId(bad.Id) || bad.Title.Length == 0 || IsDisposed)
            return false;

        swaps++;
        swapTried.Add(bad.Id);
        OnUi(() =>
        {
            if (!IsDisposed && index == target)
                Say("Could not load it, looking for the same video...");
        });

        string[] words = Plain(bad.Title).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string query = bad.Channel.Length > 0 && !Plain(bad.Title).Contains(Plain(bad.Channel)) ? bad.Title + " " + bad.Channel : bad.Title;
        VideoInfo? pick = null;

        try
        {
            List<VideoInfo> found = await YtDlp.SearchAsync(query, 10, false, CancellationToken.None);

            foreach (VideoInfo candidate in found)
            {
                if (swapTried.Contains(candidate.Id))
                    continue;

                HashSet<string> theirs = Plain(candidate.Title).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                double shared = words.Length == 0 ? 0 : words.Count(theirs.Contains) / (double)words.Length;
                bool length = bad.Duration <= 0 || candidate.Duration <= 0 || Math.Abs(candidate.Duration - bad.Duration) <= Math.Max(25, bad.Duration * 0.3);

                if (shared >= 0.6 && length)
                {
                    pick = candidate;
                    break;
                }
            }
        }
        catch (Exception ex)        // (whatever goes wrong here, the old message must still come)
        {
            Dbg("same-title search failed: " + ex.Message);
        }

        if (pick == null || IsDisposed)
            return false;

        Dbg($"swapping \"{bad.Title}\" ({bad.Id}) for \"{pick.Title}\" ({pick.Id})");

        OnUi(() =>
        {
            if (IsDisposed || index != target)
                return;

            TubeVideo other = new() { Id = pick.Id, Title = pick.Title, Channel = pick.Channel, Duration = pick.Duration };
            playlist[target] = other;
            TubeLibrary.NowPlayingId = other.Id;
            Text = "Loading...  " + other.Title;
            streamRetries = 0;
            Opened = false;
            bridged = false;
            Say("Playing another upload: " + Trunc(other.Title, 40));
            _ = StreamAsync(other, target);
        });

        return true;
    }

    private void OnFailed(Exception? error)
    {
        // Windows would not play a ready file: streamed the ordinary way after all.
        if (playingKept && bridgeBase == null)
        {
            Dbg("ready file failed (" + error?.Message + "), streaming");
            playingKept = false;
            ready.Forget(Current.Id);
            _ = StreamAsync(Current, index);
            return;
        }

        // Windows would not play the kept file: back to the converted stream, at the same place.
        if (playingKept && bridgeBase != null)
        {
            Dbg("kept file failed (" + error?.Message + "), converting again");
            double at = openAt >= 0 ? openAt : lastPlayPosition;
            playingKept = false;
            openAt = -1;
            bridged = true;
            RestartBridge(Math.Max(0, at));
            return;
        }

        // Direct playback was refused: convert it instead (once).
        if (fallback != null)
        {
            Func<bool> next = fallback;
            fallback = null;

            Dbg("direct playback failed (" + error?.Message + "), converting");
            Say("Converting for playback...");

            if (next())
                return;
        }

        // A streamed video that fails (stale addresses, Windows' "catastrophic
        // failure" while opening...): reset the player and carry on, quietly.
        if (Current.File == null && !LocalMedia.IsLocalId(Current.Id) && streamRetries < 4)
        {
            streamRetries++;
            Dbg($"stream failed ({error?.Message}), trying again ({streamRetries} of 4)");
            Say("Reconnecting...");

            YtDlp.Forget(Current.Id);
            resolveCts?.Cancel();

            // It had been playing: resume at the same place with fresh addresses.
            if (Opened && lastPlayPosition > 1 && bridged && bridgeBase != null)
            {
                double resumeAt = Math.Max(0, lastPlayPosition - 1);
                int tryNumber = streamRetries;
                _ = ResumeAfterFailureAsync(resumeAt, tryNumber);
                return;
            }

            // It never started: reset the player and start the lookup again.
            bridged = false;
            bridgeBase = null;
            Opened = false;

            try
            {
                media.Close();
            }
            catch
            {
                // Nothing to reset.
            }

            int delay = 400 * streamRetries;
            int target = index;

            _ = Task.Delay(delay).ContinueWith(_ => OnUi(() =>
            {
                if (!IsDisposed && index == target)
                    _ = StreamAsync(Current, index);
            }));

            return;
        }

        // It will not play: another upload of the same title is looked for before the question is asked.
        if (!swapDeclined && Current.File == null && !LocalMedia.IsLocalId(Current.Id))
        {
            _ = SwapOrAskAsync(error);
            return;
        }

        Failure = error?.Message ?? "unknown error";

        string tail = Current.File != null
            ? "\n\nOpen it with your default video player instead?"
            : "";

        bool streamed = Current.File == null && !LocalMedia.IsLocalId(Current.Id);

        DialogResult answer = MessageBox.Show(
            this,
            "This video could not be played in the built-in player:\n\n" + Failure +
            (Failure.Contains("0xC00D", StringComparison.OrdinalIgnoreCase)
                ? "\n\nWindows could not decode this format."
                : "") + tail + (streamed ? "\n\nTry again?" : ""),
            "UtilTube",
            Current.File != null || streamed ? MessageBoxButtons.YesNo : MessageBoxButtons.OK,
            MessageBoxIcon.Warning);

        // Streams often come back a moment later: offer another go.
        if (answer == DialogResult.Yes && streamed)
        {
            streamRetries = 0;
            Open(index);
            return;
        }

        if (answer == DialogResult.Yes && Current.File != null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Current.File) { UseShellExecute = true });
            }
            catch
            {
                // Nothing more to try.
            }
        }
    }

    // --------------------------------------------------
    // PLAYBACK CONTROLS
    // --------------------------------------------------

    private void SetPlaying(bool value)
    {
        if (value)
            media.Play();
        else
            media.Pause();

        playing = value;
        UpdateButtons();
    }

    private void TogglePlay()
    {
        if (imageMode)
            return;

        SetPlaying(!playing);
        Say(playing ? "Play" : "Pause");
    }

    private void UpdateButtons()
    {
        play.Text = playing ? "" : "";
        prev.Enabled = !imageMode || index > 0;
        next.Enabled = index + 1 < playlist.Count || (!imageMode && (SkipToRecommended || (repeat == RepeatMode.Playlist && playlist.Count > 1)));
        muteButton.Text = muted || media.Volume <= 0.001 ? "" : "";

        repeatButton.Text = repeat == RepeatMode.One ? "" : "";
        repeatButton.ForeColor = repeat == RepeatMode.Off ? TubeTheme.Text : TubeTheme.Accent;

        speedButton.Text = FormatSpeed(speed);
        speedButton.ForeColor = Math.Abs(speed - 1.0) < 0.001 ? TubeTheme.Strong : TubeTheme.Accent;
    }

    private void ApplySeek(double fraction)
    {
        lastSeekApplied = Environment.TickCount64;
        lastSeekValue = fraction;

        SetPos(Math.Clamp(fraction * duration, 0, duration - 0.3));
    }

    public void SeekTo(double seconds)
    {
        if (duration <= 0)
            return;

        seekTarget = Math.Clamp(seconds, 0, duration - 0.3);
        seekHoldUntil = Environment.TickCount64 + 8000;

        SetPos(seekTarget);
    }

    private void Skip(double seconds)
    {
        SeekTo(Pos + seconds);
        Say((seconds > 0 ? "+" : "") + seconds.ToString("0") + " s");
    }

    private void SetVolume(double value)
    {
        value = Math.Clamp(value, 0, 1);

        lastVolume = value;
        media.Volume = value;
        media.IsMuted = false;
        muted = false;
        volumeBar.Value = value;

        // Remembered at once, for this and every later video.
        TubeLibrary.Instance.Settings.DefaultVolume = (int)Math.Round(value * 100);
        TubeLibrary.Instance.SettingsChanged();

        Say($"Volume {value * 100:0}%");
        UpdateButtons();
    }

    private void ToggleMute()
    {
        muted = !muted;
        media.IsMuted = muted;
        Say(muted ? "Muted" : $"Volume {media.Volume * 100:0}%");
        UpdateButtons();
    }

    // ---- speed ----

    public void SetSpeed(double value)
    {
        speed = Math.Round(Math.Clamp(value, 0.1, 4.0), 2);
        lastSpeed = speed;

        ApplySpeed();
        Say("Speed " + FormatSpeed(speed));

        TubeSettings settings = TubeLibrary.Instance.Settings;

        if (settings.RememberChannelSpeed)
            TubeLibrary.Instance.SetChannelSpeed(Current.Channel, speed);
    }

    private void ApplySpeed()
    {
        media.SpeedRatio = speed;
        UpdateButtons();
    }

    private static string FormatSpeed(double value) =>
        value.ToString("0.##") + "x";

    private void AskCustomSpeed()
    {
        string? answer = TextPrompt.Ask(
            this, "Playback speed",
            "Speed from 0.1 to 4  (for example 1.37):",
            speed.ToString("0.##"));

        if (answer != null &&
            double.TryParse(answer.Replace(',', '.'),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out double value))
        {
            SetSpeed(value);
        }
    }

    // ---- repeat / A-B loop ----

    public void CycleRepeat()
    {
        repeat = repeat switch
        {
            RepeatMode.Off => RepeatMode.One,
            RepeatMode.One => RepeatMode.Playlist,
            _ => RepeatMode.Off
        };

        UpdateButtons();

        Say(repeat switch
        {
            RepeatMode.One => "Repeat: this video",
            RepeatMode.Playlist => "Repeat: whole list",
            _ => "Repeat: off"
        });
    }

    /// <summary>First call sets A, second sets B and starts looping, third clears.</summary>
    public void StepAbLoop()
    {
        double now = Pos;

        if (abA < 0)
        {
            abA = now;
            Say("Loop start (A) set. Press A again for the end.");
        }
        else if (abB < 0)
        {
            if (now <= abA + 0.3)
            {
                Say("Pick an end point after A.");
                return;
            }

            abB = now;
            Say($"Looping {Format(abA)} - {Format(abB)}");
        }
        else
        {
            abA = abB = -1;
            Say("Loop cleared");
        }

        UpdateMarks();
    }

    private void UpdateMarks()
    {
        double a = duration > 0 && abA >= 0 ? abA / duration : -1;
        double b = duration > 0 && abB >= 0 ? abB / duration : -1;

        if (a != seek.MarkA || b != seek.MarkB)
        {
            seek.MarkA = a;
            seek.MarkB = b;
            seek.Invalidate();
        }
    }

    // ---- frame step ----

    private void StepFrame(int direction)
    {
        SetPlaying(false);
        SeekTo(Pos + direction / 30.0);
        Say(direction > 0 ? "Next frame" : "Previous frame");
    }

    // ---- sleep timer ----

    private void SetSleep(int minutes)
    {
        if (minutes <= 0)
        {
            sleepAt = null;
            Say("Sleep timer off");
            return;
        }

        sleepAt = DateTime.Now.AddMinutes(minutes);
        Say($"Sleep timer: pause in {minutes} min");
    }

    // ---- snapshot ----

    public string? Snapshot()
    {
        try
        {
            int w = (int)media.ActualWidth;
            int h = (int)media.ActualHeight;

            if (w < 2 || h < 2)
                return null;

            WpfImaging.RenderTargetBitmap bitmap =
                new(w, h, 96, 96, WpfMedia.PixelFormats.Pbgra32);

            bitmap.Render(media);

            WpfImaging.PngBitmapEncoder encoder = new();
            encoder.Frames.Add(WpfImaging.BitmapFrame.Create(bitmap));

            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                "UtilMaster3000");

            Directory.CreateDirectory(folder);

            string safe = string.Concat(Current.Title.Select(c =>
                Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

            string path = Path.Combine(
                folder,
                $"{(safe.Length > 40 ? safe[..40] : safe)} {Format(Pos).Replace(':', '-')}.png");

            using FileStream stream = File.Create(path);
            encoder.Save(stream);

            Say("Snapshot saved");
            return path;
        }
        catch (Exception ex)
        {
            Say("Snapshot failed: " + ex.Message);
            return null;
        }
    }

    // ---- audio boost (saved videos only) ----

    public async Task BoostAsync(double level)
    {
        TubeVideo video = Current;

        if (video.File == null || !File.Exists(video.File))
        {
            Say("Boost needs a saved video (press D in the library first)");
            return;
        }

        if (bridged || playingKept)
        {
            Say("Boost is not available while the video is being converted");
            return;
        }

        if (Math.Abs(level - boost) < 0.01 || boosting)
            return;

        // Back to normal: just play the original file.
        if (Math.Abs(level - 1.0) < 0.01)
        {
            SwapSource(video.File, 1.0);
            return;
        }

        string? ffmpeg = FfmpegRecorder.FindFfmpeg();

        if (ffmpeg == null)
        {
            Say("Boost needs ffmpeg (download it from UtilTube settings or the Capture page)");
            return;
        }

        string target = Path.Combine(
            Path.GetDirectoryName(video.File)!,
            $"{video.Id}.boost{(int)(level * 100)}.mp4");

        if (!File.Exists(target))
        {
            boosting = true;
            Say($"Boosting audio x{level:0.#} ... (this takes a moment)");

            try
            {
                ProcessStartInfo info = new(ffmpeg)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                };

                // Video is copied untouched; only the audio is re-encoded.
                // The limiter stops loud parts from distorting.
                foreach (string arg in new[]
                {
                    "-y", "-i", video.File, "-c:v", "copy",
                    "-af", $"volume={level.ToString(System.Globalization.CultureInfo.InvariantCulture)},alimiter=limit=0.97",
                    "-c:a", "aac", "-b:a", "192k", target + ".part.mp4"
                })
                {
                    info.ArgumentList.Add(arg);
                }

                using Process process = Process.Start(info)!;
                ChildJob.Add(process);

                process.ErrorDataReceived += (_, _) => { };
                process.BeginErrorReadLine();

                await process.WaitForExitAsync();

                if (process.ExitCode != 0)
                    throw new InvalidOperationException("ffmpeg could not process this video.");

                File.Move(target + ".part.mp4", target, true);
            }
            catch (Exception ex)
            {
                boosting = false;
                OnUi(() => Say("Boost failed: " + ex.Message));

                try
                {
                    File.Delete(target + ".part.mp4");
                }
                catch
                {
                    // Ignore.
                }

                return;
            }

            boosting = false;
        }

        if (IsDisposed)
            return;

        OnUi(() => SwapSource(target, level));
    }

    // Plays another file of the same video from the same position.
    private void SwapSource(string file, double level)
    {
        double position = Pos;
        bool wasPlaying = playing;

        boost = level;
        pendingResume = position;

        media.Source = new Uri(file);
        ApplySpeed();

        if (wasPlaying)
            media.Play();
        else
            media.Pause();

        Say(level > 1.0 ? $"Audio boost x{level:0.#}" : "Audio boost off");
    }

    private void CycleBoost()
    {
        int next = (Array.IndexOf(BoostLevels, boost) + 1) % BoostLevels.Length;
        _ = BoostAsync(BoostLevels[next]);
    }

    // --------------------------------------------------
    // UP NEXT  (autocontinue + choose the next video)
    // --------------------------------------------------

    public bool EndScreenVisible => endScreen.Visibility == System.Windows.Visibility.Visible;
    public bool EndCounting => endCounting;
    public int EndRemaining => endRemaining;
    public IReadOnlyList<TubeVideo> EndChoices => endChoices;
    public string CurrentId => Current.Id;

    private static WpfMedia.SolidColorBrush Brush(Color c) =>
        new(WpfMedia.Color.FromRgb(c.R, c.G, c.B));

    private void BuildEndScreen()
    {
        WpfControls.StackPanel panel = new()
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        endTitle.FontSize = 22;
        endTitle.FontWeight = System.Windows.FontWeights.SemiBold;
        endTitle.Foreground = WpfMedia.Brushes.White;
        endTitle.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        endTitle.Margin = new System.Windows.Thickness(0, 0, 0, 4);

        endSubtitle.FontSize = 13;
        endSubtitle.Foreground = Brush(TubeTheme.Text);
        endSubtitle.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        endSubtitle.Margin = new System.Windows.Thickness(0, 0, 0, 16);

        endCards.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;

        WpfControls.StackPanel buttons = new()
        {
            Orientation = WpfControls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new System.Windows.Thickness(0, 18, 0, 0)
        };

        buttons.Children.Add(EndButton("Play now", true, () =>
        {
            if (endChoices.Count > 0)
                PlayChoice(endChoices[0]);
        }));

        buttons.Children.Add(EndButton("Replay", false, ReplayCurrent));

        buttons.Children.Add(EndButton("Stay here", false, CancelEndScreen));

        panel.Children.Add(endTitle);
        panel.Children.Add(endSubtitle);
        panel.Children.Add(endCards);
        panel.Children.Add(buttons);

        // In a small window everything shrinks to fit instead of being cut off.
        WpfControls.Viewbox fit = new()
        {
            Child = panel,
            Stretch = WpfMedia.Stretch.Uniform,
            StretchDirection = WpfControls.StretchDirection.DownOnly,
            Margin = new System.Windows.Thickness(24)
        };

        endScreen.Children.Add(fit);

        endTimer.Tick += (_, _) => OnEndTick();
    }

    private WpfControls.Button EndButton(string text, bool primary, Action click)
    {
        WpfControls.Button button = new()
        {
            Content = text,
            FontSize = 14,
            Padding = new System.Windows.Thickness(20, 8, 20, 8),
            Margin = new System.Windows.Thickness(6, 0, 6, 0),
            BorderThickness = new System.Windows.Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Foreground = primary ? Brush(TubeTheme.Background) : WpfMedia.Brushes.White,
            Background = primary ? Brush(TubeTheme.Accent) : Brush(TubeTheme.Search),
            Focusable = false
        };

        button.Click += (_, _) => click();
        return button;
    }

    // True when the first suggestions come from your YouTube recommendations.
    private bool endFromRecommendations;

    // What could play next: your recommendations first (only videos you have
    // not watched), then your subscriptions, then your own lists.
    private List<TubeVideo> BuildChoices(int max)
    {
        List<TubeVideo> result = new();
        TubeLibrary lib = TubeLibrary.Instance;

        // Everything you already watched: recommendations should be new.
        HashSet<string> watched = lib.History().Select(h => h.Id).ToHashSet();

        foreach (TubeVideo v in lib.Snapshot().Where(v => v.Watched))
            watched.Add(v.Id);

        HashSet<string> seen = new() { Current.Id };

        // A local video: what plays next is the rest of its folder.
        if (LocalMedia.IsLocalId(Current.Id))
        {
            endFromRecommendations = false;

            for (int i = 1; i < playlist.Count && result.Count < max; i++)
            {
                TubeVideo v = playlist[(index + i) % playlist.Count];

                if (seen.Add(v.Id))
                    result.Add(v);
            }

            return result;
        }

        void Add(TubeVideo v)
        {
            if (result.Count < max && seen.Add(v.Id))
                result.Add(v);
        }

        TubeVideo Resolve(VideoInfo info) => lib.Get(info.Id) ?? TubeVideo.From(info);

        // 1. recommended for you, not watched yet
        foreach (VideoInfo info in lib.HomeFeed.Where(i => !watched.Contains(i.Id)))
            Add(Resolve(info));

        endFromRecommendations = result.Count > 0;

        // 2. new videos from channels you follow
        foreach (VideoInfo info in lib.SubsFeed.Where(i => !watched.Contains(i.Id)))
            Add(Resolve(info));

        // 3. still not enough (signed out / small feed): what is lined up,
        //    saved videos you have not watched, and your Watch later list
        for (int i = index + 1; i < playlist.Count; i++)
            Add(playlist[i]);

        foreach (TubeVideo v in lib.Snapshot()
                     .Where(v => v.State == VideoState.Done && !v.Watched && v.File != null)
                     .OrderByDescending(v => v.Downloaded))
        {
            Add(v);
        }

        foreach (VideoInfo info in lib.WatchLater())
            Add(Resolve(info));

        return result;
    }

    /// <summary>
    /// Shows the "Up next" screen. With autoplay on it counts down and then
    /// continues by itself; any card can be clicked to pick another video.
    /// </summary>
    public void ShowEndScreen(bool allowCountdown)
    {
        endChoices = BuildChoices(6);

        Dbg($"ShowEndScreen(allowCountdown={allowCountdown}) autoplay={TubeLibrary.Instance.Settings.Autoplay} choices=[{string.Join(",", endChoices.Select(c => c.Title))}]");

        endCards.Children.Clear();
        endThumbs.Clear();

        if (endChoices.Count == 0)
        {
            // Nothing to suggest: just offer replay.
            endTitle.Text = "That was the last one";
        }

        for (int i = 0; i < endChoices.Count; i++)
            endCards.Children.Add(MakeCard(endChoices[i], i == 0));

        TubeSettings settings = TubeLibrary.Instance.Settings;

        bool auto = allowCountdown && settings.Autoplay && endChoices.Count > 0;

        endScreen.Visibility = System.Windows.Visibility.Visible;

        if (auto && settings.AutoplayDelay <= 0)
        {
            PlayChoice(endChoices[0]);
            return;
        }

        if (auto)
        {
            endRemaining = settings.AutoplayDelay;
            endCounting = true;
        }
        else
        {
            endCounting = false;
        }

        UpdateEndTitle();
        endTimer.Start();
    }

    private WpfControls.Button MakeCard(TubeVideo video, bool first)
    {
        WpfControls.Image image = new()
        {
            Width = 176,
            Height = 99,
            Stretch = WpfMedia.Stretch.UniformToFill
        };

        endThumbs.Add((image, video));
        FillThumb(image, video);

        WpfControls.TextBlock title = new()
        {
            Text = video.Title,
            Foreground = WpfMedia.Brushes.White,
            FontSize = 12,
            FontWeight = System.Windows.FontWeights.SemiBold,
            TextWrapping = System.Windows.TextWrapping.Wrap,
            TextTrimming = System.Windows.TextTrimming.CharacterEllipsis,
            MaxHeight = 34,
            Width = 176,
            Margin = new System.Windows.Thickness(0, 6, 0, 0)
        };

        WpfControls.TextBlock channel = new()
        {
            Text = video.Channel,
            Foreground = Brush(TubeTheme.Text),
            FontSize = 11,
            Width = 176,
            TextTrimming = System.Windows.TextTrimming.CharacterEllipsis
        };

        WpfControls.StackPanel stack = new();
        stack.Children.Add(image);
        stack.Children.Add(title);
        stack.Children.Add(channel);

        WpfControls.Button card = new()
        {
            Content = stack,
            Padding = new System.Windows.Thickness(6),
            Margin = new System.Windows.Thickness(6),
            Background = WpfMedia.Brushes.Transparent,
            BorderBrush = first ? Brush(TubeTheme.Accent) : WpfMedia.Brushes.Transparent,
            BorderThickness = new System.Windows.Thickness(2),
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = false,
            Tag = video,
            Style = ThemedCardStyle()
        };

        card.Click += (_, _) => PlayChoice(video);
        return card;
    }

    private static System.Windows.Style? cardStyle;

    // Cards: no bright Windows hover; a soft tint of the accent instead, so text stays readable.
    private static System.Windows.Style ThemedCardStyle()
    {
        if (cardStyle != null)
            return cardStyle;

        string hover = Hex(TubeTheme.Mix(TubeTheme.Background, TubeTheme.Accent, 0.14f));
        string press = Hex(TubeTheme.Mix(TubeTheme.Background, TubeTheme.Accent, 0.24f));

        string xaml = $@"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
       TargetType=""{{x:Type Button}}"">
  <Setter Property=""Template"">
    <Setter.Value>
      <ControlTemplate TargetType=""{{x:Type Button}}"">
        <Border x:Name=""box"" Background=""{{TemplateBinding Background}}""
                BorderBrush=""{{TemplateBinding BorderBrush}}""
                BorderThickness=""{{TemplateBinding BorderThickness}}""
                CornerRadius=""4"" Padding=""{{TemplateBinding Padding}}"">
          <ContentPresenter/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property=""IsMouseOver"" Value=""True"">
            <Setter TargetName=""box"" Property=""Background"" Value=""{hover}""/>
          </Trigger>
          <Trigger Property=""IsPressed"" Value=""True"">
            <Setter TargetName=""box"" Property=""Background"" Value=""{press}""/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

        cardStyle = (System.Windows.Style)System.Windows.Markup.XamlReader.Parse(xaml);
        return cardStyle;
    }

    private void FillThumb(WpfControls.Image image, TubeVideo video)
    {
        Bitmap? bitmap = ThumbCache.TryGet(video.Id);

        if (bitmap == null)
            return;

        IntPtr handle = bitmap.GetHbitmap();

        try
        {
            image.Source = WpfInterop.Imaging.CreateBitmapSourceFromHBitmap(
                handle, IntPtr.Zero, System.Windows.Int32Rect.Empty,
                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            DeleteObject(handle);
        }
    }

    private void UpdateEndTitle()
    {
        endTitle.Text = endCounting && endChoices.Count > 0
            ? $"Up next in {endRemaining}"
            : endChoices.Count > 0 ? "Choose what to watch next" : "That was the last one";

        endSubtitle.Text = endChoices.Count == 0
            ? ""
            : (endFromRecommendations ? "Recommended for you" : "Suggestions")
              + "  -  click one to play it now"
              + (endCounting ? "  -  or wait to play the first" : "");
    }

    private void OnEndTick()
    {
        Dbg($"endTick counting={endCounting} remaining={endRemaining} visible={EndScreenVisible}");

        // Thumbnails that were not ready yet appear as soon as they load.
        foreach ((WpfControls.Image image, TubeVideo video) in endThumbs)
        {
            if (image.Source == null)
                FillThumb(image, video);
        }

        if (!endCounting)
            return;

        endRemaining--;

        if (endRemaining <= 0)
        {
            endTimer.Stop();
            endCounting = false;

            if (endChoices.Count > 0)
                PlayChoice(endChoices[0]);

            return;
        }

        UpdateEndTitle();
    }

    /// <summary>Plays a video right after this one (or the next in the list).</summary>
    public void PlayChoice(TubeVideo video)
    {
        Dbg($"PlayChoice {video.Title} (from {Environment.StackTrace.Split('\n')[2].Trim()})");

        int at = playlist.IndexOf(video);

        if (at < 0)
        {
            playlist.Insert(index + 1, video);
            at = index + 1;
        }

        Open(at);
    }

    public void ChooseNext(int choice)
    {
        if (choice >= 0 && choice < endChoices.Count)
            PlayChoice(endChoices[choice]);
    }

    private void HideEndScreen()
    {
        if (EndScreenVisible)
            Dbg("HideEndScreen from " + Environment.StackTrace.Split('\n')[2].Trim());

        endTimer.Stop();
        endCounting = false;
        endScreen.Visibility = System.Windows.Visibility.Collapsed;
    }

    // Stops the countdown but keeps the choices on screen.
    private void CancelEndScreen()
    {
        if (endCounting)
        {
            endCounting = false;
            UpdateEndTitle();
        }
        else
        {
            HideEndScreen();
        }
    }

    private void ReplayCurrent()
    {
        HideEndScreen();
        endedHandled = false;
        SetPos(0);
        SetPlaying(true);
    }

    // --------------------------------------------------
    // TICK
    // --------------------------------------------------

    private void WatchForStall(double position)
    {
        if (!bridged || bridgeBase == null || !playing || seekTarget >= 0)
        {
            watchPosition = -1;
            return;
        }

        long now = Environment.TickCount64;

        // A new stream is still starting up (seeking inside it takes a few seconds).
        if (now - restartedAt < 12000)
        {
            watchPosition = position;
            watchSince = now;
            return;
        }

        if (position <= watchPosition + 0.05 && now - watchSince > 3000 && now - lastWatchLog > 5000)
        {
            lastWatchLog = now;
            Dbg($"watch: no movement for {(now - watchSince) / 1000.0:0.0}s at {position:0.0}s (restarts so far {stallRestarts}, duration {duration:0})");
        }

        if (watchPosition < 0 || position > watchPosition + 0.05 || position < watchPosition - 0.5)
        {
            watchPosition = position;
            watchSince = now;
            return;
        }

        bool justUpgraded = beforeUpgrade != null && now - upgradedAt < 25000;

        if (now - watchSince < (justUpgraded ? 4500 : 7000) || position >= duration - 3 || stallRestarts >= 4)
            return;

        stallRestarts++;
        watchSince = now;
        StreamProxy.NoteStall();

        // Just after a quality upgrade: the better stream is the suspect.
        if (beforeUpgrade != null && now - upgradedAt < 25000)
        {
            bridgeBase = beforeUpgrade;
            beforeUpgrade = null;
            Dbg($"stalled after upgrade at {position:0.0}s, going back");
            Say("Back to the smoother quality");
        }
        else
        {
            Dbg($"stalled at {position:0.0}s, reconnecting");
            Say("Reconnecting...");
        }

        RestartBridge(position);
        watchPosition = -1;
    }

    private void OnTick()
    {
        // Show the controls again when the mouse moves in fullscreen.
        Point mouse = Cursor.Position;

        if (mouse != lastMouse)
        {
            lastMouse = mouse;
            lastMove = Environment.TickCount64;

            if (!BarShown)
                BarShown = true;
        }
        else if ((fullscreen || playing && Opened) && BarShown &&
                 Environment.TickCount64 - lastMove > 2500 &&
                 !bar.RectangleToScreen(bar.ClientRectangle).Contains(mouse))
        {
            // The controls get out of the way while a video plays.
            BarShown = false;
        }

        if (sleepAt != null && DateTime.Now >= sleepAt)
        {
            sleepAt = null;
            SetPlaying(false);
            Say("Sleep timer: paused");
        }

        if (!Opened || duration <= 0)
            return;

        double position = Pos;

        if (playing && !EndScreenVisible && position > 0)
            lastPlayPosition = position;

        WatchForStall(position);
        UpdateSubtitle(position);

        // Moved away from the end (seek, replay): the next end counts again.
        if (endedHandled && position < duration - 2.0)
            endedHandled = false;

        // Loop a section.
        if (abA >= 0 && abB > abA && position >= abB)
        {
            SetPos(abA);
            position = abA;
        }

        // Show the seek target until the video has really arrived there.
        double shown = position;

        if (seekTarget >= 0)
        {
            bool arrived = Math.Abs(position - seekTarget) < 2.5;
            bool expired = Environment.TickCount64 > seekHoldUntil;

            if (arrived || expired)
                seekTarget = -1;
            else
                shown = seekTarget;
        }

        if (!seek.Dragging)
        {
            shownBase = shown;
            shownStamp = Environment.TickCount64;
            seekDuration = duration;
        }

        UpdateMarks();
        UpdateLoaded(position);

        time.Text = $"{Format(shown)} / {Format(duration)}";

        // Remember the position every few seconds.
        if (playing && Environment.TickCount64 - lastSave > 5000)
            SaveProgress();
    }

    // ---- the loaded part of the time bar ----
    private long lastBufferLog;

    private void UpdateLoaded(double position)
    {
        if (duration <= 0)
        {
            seek.SetLoaded(-1, -1);
            return;
        }

        double from = 0;
        double to;

        if (bridged)
        {
            var loaded = proxy?.Loaded;

            if (loaded == null)
            {
                // Between two streams (a seek or reconnect): nothing is known yet.
                seek.SetLoaded(-1, -1);
                return;
            }

            from = bridgeOffset;
            to = loaded.Value.Complete ? duration : bridgeOffset + loaded.Value.Seconds;
        }
        else
        {
            // A saved file is all there; an online stream reports how much it has downloaded.
            to = Current.File != null ? duration : media.DownloadProgress * duration;
        }

        to = Math.Min(duration, to);
        seek.SetLoaded(from / duration, to / duration);

        if (bridged && playing && Environment.TickCount64 - lastBufferLog > 5000)
        {
            lastBufferLog = Environment.TickCount64;
            StreamLog.Write("player", $"buffer: playing {position:0.0}s, loaded up to {to:0.0}s ({to - position:0.0}s ahead)");
        }
    }

    // ---- smooth time bar: ~60 updates a second between the player's coarse readings ----
    private readonly System.Windows.Forms.Timer smoothTimer = new() { Interval = 16 };
    private double shownBase;
    private long shownStamp;
    private double seekDuration;
    private double drawn = -1;

    private void SmoothSeek()
    {
        if (seek.Dragging || seekDuration <= 0 || !Opened)
            return;

        double extra = 0;

        if (playing && seekTarget < 0)
            extra = Math.Min(0.35, (Environment.TickCount64 - shownStamp) / 1000.0 * speed);

        double candidate = shownBase + extra;

        // Never creep backwards by a hair; a real jump (a seek) goes straight there.
        if (drawn < 0 || Math.Abs(candidate - drawn) > 1.0 || candidate > drawn)
            drawn = candidate;

        seek.Value = drawn / seekDuration;
    }

    private void SaveProgress()
    {
        lastSave = Environment.TickCount64;

        if (!Opened || duration <= 0)
            return;

        double position = Pos;

        // Nearly finished counts as watched.
        if (position > duration - 10)
            return;

        TubeVideo? tracked = TubeLibrary.Instance.Get(Current.Id);

        if (position > 5 && tracked != null)
            TubeLibrary.Instance.SetPosition(tracked, position);
    }

    private static string Format(double seconds)
    {
        TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, seconds));

        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }

    // --------------------------------------------------
    // MENUS
    // --------------------------------------------------

    private void ShowSpeedMenu(Point where)
    {
        ContextMenuStrip menu = TubeMenu.Create();

        menu.Items.Add(TubeMenu.Header("Playback speed"));

        foreach (double preset in SpeedPresets)
        {
            double value = preset;

            menu.Items.Add(TubeMenu.Row(FormatSpeed(value) + (value == 1.0 ? "   normal" : ""), null,
                () => SetSpeed(value), Math.Abs(speed - value) < 0.001));
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(TubeMenu.Row("Custom...", null, AskCustomSpeed));

        menu.Items.Add(TubeMenu.Row("Remember speed per channel", null, () =>
        {
            TubeLibrary.Instance.Settings.RememberChannelSpeed = !TubeLibrary.Instance.Settings.RememberChannelSpeed;
            TubeLibrary.Instance.SettingsChanged();
        }, TubeLibrary.Instance.Settings.RememberChannelSpeed));

        menu.Show(where);
    }

    // The "Add to playlist" choices (the + button, the Q key and the menu).
    private void ShowAddToPlaylist(Point where)
    {
        if (LocalMedia.IsLocalId(Current.Id))
        {
            Say("Playlists are for YouTube videos");
            return;
        }

        TubeListsMenu.Show(where, Current, Say, this);
    }

    private void ShowMenu(Point where)
    {
        ContextMenuStrip menu = TubeMenu.Create();
        TubeVideo video = Current;
        TubeSettings settings = TubeLibrary.Instance.Settings;
        bool saved = video.File != null && File.Exists(video.File);
        bool local = LocalMedia.IsLocalId(video.Id);

        // ---- playback ----
        menu.Items.Add(TubeMenu.Header("Playback"));

        ToolStripMenuItem speedMenu = new($"Speed:  {FormatSpeed(speed)}");

        foreach (double preset in SpeedPresets)
        {
            double value = preset;
            speedMenu.DropDownItems.Add(TubeMenu.Row(FormatSpeed(value), null, () => SetSpeed(value), Math.Abs(speed - value) < 0.001));
        }

        speedMenu.DropDownItems.Add(new ToolStripSeparator());
        speedMenu.DropDownItems.Add(TubeMenu.Row("Custom...", null, AskCustomSpeed));
        menu.Items.Add(speedMenu);

        string repeatName = repeat switch { RepeatMode.One => "this video", RepeatMode.Playlist => "whole list", _ => "off" };
        ToolStripMenuItem repeatMenu = new("Repeat:  " + repeatName) { ShortcutKeyDisplayString = "R" };

        foreach ((RepeatMode mode, string label) in new[]
        {
            (RepeatMode.Off, "Off"),
            (RepeatMode.One, "This video"),
            (RepeatMode.Playlist, "Whole list")
        })
        {
            RepeatMode captured = mode;

            repeatMenu.DropDownItems.Add(TubeMenu.Row(label, null, () =>
            {
                repeat = captured;
                UpdateButtons();
                Say("Repeat: " + label.ToLower());
            }, repeat == captured));
        }

        menu.Items.Add(repeatMenu);

        string abText = abA < 0 ? "Loop a section: set the start"
            : abB < 0 ? "Loop a section: set the end"
            : "Loop a section: clear";

        menu.Items.Add(TubeMenu.Row(abText, "A", StepAbLoop));
        menu.Items.Add(TubeMenu.Row("Skip ahead 85 s", "I", () => Skip(85)));
        menu.Items.Add(TubeMenu.Row("Step one frame", ". ,", () => StepFrame(1)));

        ToolStripMenuItem sleepMenu = new("Sleep timer");

        foreach ((int minutes, string label) in new[] { (0, "Off"), (15, "15 minutes"), (30, "30 minutes"), (60, "1 hour") })
        {
            int captured = minutes;
            sleepMenu.DropDownItems.Add(TubeMenu.Row(label, null, () => SetSleep(captured)));
        }

        menu.Items.Add(sleepMenu);

        ToolStripMenuItem boostMenu = new(saved
            ? $"Audio boost:  {(boost > 1 ? "x" + boost.ToString("0.#") : "off")}"
            : "Audio boost  (needs a saved video)")
        {
            Enabled = saved,
            ShortcutKeyDisplayString = "V"
        };

        foreach (double level in BoostLevels)
        {
            double value = level;

            boostMenu.DropDownItems.Add(TubeMenu.Row(value == 1.0 ? "Off (normal)" : $"x{value:0.#} louder", null,
                () => _ = BoostAsync(value), Math.Abs(boost - value) < 0.01));
        }

        menu.Items.Add(boostMenu);

        menu.Items.Add(TubeMenu.Row("Play the next video by itself", null, () =>
        {
            settings.Autoplay = !settings.Autoplay;
            TubeLibrary.Instance.SettingsChanged();
        }, settings.Autoplay));

        menu.Items.Add(TubeMenu.Row("Choose the next video...", "U", () =>
        {
            SetPlaying(false);
            ShowEndScreen(allowCountdown: false);
        }));

        // ---- picture ----
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(TubeMenu.Header("Picture"));

        menu.Items.Add(TubeMenu.Row(subCues.Count > 0 ? "Subtitles:  " + subLabel : "Subtitles...", "C",
            () => ShowSubtitlePicker(where), subCues.Count > 0, !imageMode));

        menu.Items.Add(TubeMenu.Row("Video fills the window:  " + FitNames[settings.VideoFit], "Z", CycleFit));
        menu.Items.Add(TubeMenu.Row("Recommendations beside the video", "G", ToggleSidebar, settings.PlayerSidebar));
        menu.Items.Add(TubeMenu.Row("Take a snapshot", "S", () => Snapshot()));
        menu.Items.Add(TubeMenu.Row("Always on top", "T", ToggleTopMost, TopMost));

        // ---- this video ----
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(TubeMenu.Header("This video"));

        if (!local)
        {
            ToolStripMenuItem add = new("Add to playlist") { ShortcutKeyDisplayString = "Q" };
            TubeListsMenu.Fill(add.DropDownItems, video, Say, this);
            menu.Items.Add(add);
        }

        if (!saved && !local)
        {
            menu.Items.Add(TubeMenu.Row("Save for offline viewing", null, () =>
            {
                TubeLibrary.Instance.Enqueue(video, priority: true);
                Say("Saving for offline viewing...");
            }));
        }

        menu.Items.Add(TubeMenu.Row("Open a video file...", "Ctrl+O", OpenFileDialog));

        if (!local)
        {
            menu.Items.Add(TubeMenu.Row("Open on YouTube", null, () =>
                Process.Start(new ProcessStartInfo(video.Url) { UseShellExecute = true })));

            menu.Items.Add(TubeMenu.Row("Copy the link", null, () =>
            {
                try
                {
                    Clipboard.SetText(video.Url);
                    Say("Link copied");
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    // Clipboard busy.
                }
            }));
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(TubeMenu.Row("Keyboard shortcuts", "F1", ShowHelp));

        menu.Show(where);
    }

    private void ShowHelp()
    {
        MessageBox.Show(
            this,
            "Play / pause          Space or K, or click the video\n" +
            "Seek                  Left / Right  -5 / +5 s       J / L  -10 / +10 s\n" +
            "                      Shift+arrows  30 s            Ctrl+arrows  60 s\n" +
            "Jump to a position    0 - 9  (0 = start, 5 = halfway ...)\n" +
            "Skip ahead 85 s       I\n" +
            "Volume                Up / Down, or the mouse wheel over the video\n" +
            "Mute                  M\n" +
            "Speed                 [  ]  fine (0.05)    <  >  coarse (0.25)    Backspace = 1x\n" +
            "Repeat                R   (off, this video, whole list)\n" +
            "Loop a section        A   (press for start, again for end, again to clear)\n" +
            "Audio boost           V   (saved videos only)\n" +
            "Frame step            .  next    ,  previous\n" +
            "Snapshot              S\n" +
            "Add to a playlist     Q   (or the + button)\n" +
            "Subtitles             C   (More menu: pick a language, text size)\n" +
            "Open a video file      Ctrl+O   (or drop files on the window)\n" +
            "Fullscreen            F or double-click\n" +
            "Always on top         T\n" +
            "Next / previous       N  /  P\n" +
            "Choose the next video U   (when a video ends: Enter = play, 1-6 = pick, Esc = stay)\n" +
            "Close                 Esc",
            "UtilTube shortcuts",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void ToggleTopMost()
    {
        TopMost = !TopMost;
        Say(TopMost ? "Always on top" : "Normal window");
    }

    // --------------------------------------------------
    // FULLSCREEN + KEYS
    // --------------------------------------------------

    private async void ToggleFullscreen()
    {
        if (fullscreenTransition)
            return;

        bool resumePlayback = playing && Opened && !imageMode;
        bool showBarAfterTransition = fullscreen || BarShown;
        ScreenFadeOverlay fade = new(Screen.FromControl(this).Bounds);
        fullscreenTransition = true;
        bool layoutSuspended = false;

        try
        {
            fade.Show(this);
            fade.BringToFront();
            await fade.FadeToAsync(1, 180);

            barWindow.Hide();
            SuspendLayout();
            layoutSuspended = true;

            if (!fullscreen)
            {
                savedBorder = FormBorderStyle;
                savedState = WindowState;
                savedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;

                Rectangle screen = Screen.FromControl(this).Bounds;

                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = screen;

                fullscreen = true;
                lastMove = Environment.TickCount64;
            }
            else
            {
                fullscreen = false;

                // Back to how it was: usually the maximized "full windowed" mode.
                FormBorderStyle = savedBorder;
                Bounds = savedBounds;
                WindowState = savedState;
            }

            ResumeLayout(true);
            layoutSuspended = false;

            UpdateSidebar();
            PlaceBar();
            BarShown = showBarAfterTransition;

            Activate();
            host.Focus();
            surface.Focus();

            if (resumePlayback && playing && !imageMode)
                media.Play();

            await Task.Delay(80);
            await fade.FadeToAsync(0, 200);
        }
        finally
        {
            if (layoutSuspended)
                ResumeLayout(true);

            fullscreenTransition = false;
            if (!fade.IsDisposed)
                fade.Close();
            fade.Dispose();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        bool shift = (keyData & Keys.Shift) != 0;
        bool ctrl = (keyData & Keys.Control) != 0;

        // The "Up next" screen: Enter = play, 1-5 = pick one, Esc = stay.
        if (EndScreenVisible)
        {
            if (keyData == Keys.Enter && endChoices.Count > 0)
            {
                PlayChoice(endChoices[0]);
                return true;
            }

            if (!shift && !ctrl && key >= Keys.D1 && key <= Keys.D6)
            {
                ChooseNext(key - Keys.D1);
                return true;
            }

            if (keyData == Keys.Space)
            {
                ReplayCurrent();
                return true;
            }

            if (keyData == Keys.Escape)
            {
                CancelEndScreen();
                return true;
            }
        }

        // 0 - 9: jump to that tenth of the video.
        if (!shift && !ctrl && key >= Keys.D0 && key <= Keys.D9)
        {
            SeekTo(duration * (key - Keys.D0) / 10.0);
            Say($"{(key - Keys.D0) * 10}%");
            return true;
        }

        switch (keyData)
        {
            case Keys.Space:
            case Keys.K:
                TogglePlay();
                return true;

            case Keys.Control | Keys.O: OpenFileDialog(); return true;

            case Keys.F5:
                if (bridged)
                {
                    Say("Reloading...");
                    YtDlp.Forget(Current.Id);
                    RestartBridge(Pos);
                }

                return true;

            case Keys.G: ToggleSidebar(); return true;
            case Keys.Z: CycleFit(); return true;
            case Keys.C: _ = ToggleSubtitlesAsync(); return true;
            case Keys.Q: ShowAddToPlaylist(addButton.PointToScreen(new Point(0, 0))); return true;

            case Keys.Control | Keys.C:
                if (imageMode)
                {
                    CopyPicture();
                    return true;
                }

                break;

            case Keys.Left: Skip(-5); return true;
            case Keys.Right: Skip(5); return true;
            case Keys.J: Skip(-10); return true;
            case Keys.L: Skip(10); return true;
            case Keys.Shift | Keys.Left: Skip(-30); return true;
            case Keys.Shift | Keys.Right: Skip(30); return true;
            case Keys.Control | Keys.Left: Skip(-60); return true;
            case Keys.Control | Keys.Right: Skip(60); return true;
            case Keys.I: Skip(85); return true;
            case Keys.U: SetPlaying(false); ShowEndScreen(allowCountdown: false); return true;

            case Keys.Up: SetVolume(media.Volume + 0.05); return true;
            case Keys.Down: SetVolume(media.Volume - 0.05); return true;
            case Keys.M: ToggleMute(); return true;

            case Keys.OemOpenBrackets: SetSpeed(speed - 0.05); return true;
            case Keys.OemCloseBrackets: SetSpeed(speed + 0.05); return true;
            case Keys.Shift | Keys.Oemcomma: SetSpeed(speed - 0.25); return true;
            case Keys.Shift | Keys.OemPeriod: SetSpeed(speed + 0.25); return true;
            case Keys.Back: SetSpeed(1.0); return true;

            case Keys.R: CycleRepeat(); return true;
            case Keys.A: StepAbLoop(); return true;
            case Keys.V: CycleBoost(); return true;

            case Keys.OemPeriod: StepFrame(1); return true;
            case Keys.Oemcomma: StepFrame(-1); return true;

            case Keys.S: Snapshot(); return true;

            case Keys.F:
            case Keys.F11:
                ToggleFullscreen();
                return true;

            case Keys.T: ToggleTopMost(); return true;
            case Keys.N: SkipVideo(1); return true;
            case Keys.P: SkipVideo(-1); return true;
            case Keys.F1: ShowHelp(); return true;

            case Keys.Escape:
                if (fullscreen)
                    ToggleFullscreen();
                else
                    Close();

                return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTubeTitleBar();

        // The title bar follows UtilTube's look (not the menu's), also when it is changed while the player is open.
        TubeTheme.Changed += OnTubeLookChanged;
    }

    private void ApplyTubeTitleBar()
    {
        if (IsHandleCreated)
            WindowStyle.ApplyTitleBar(this, TubeTheme.Background, TubeTheme.Strong);
    }

    private void OnTubeLookChanged(List<(Color Old, Color New)> map)
    {
        if (IsDisposed)
            return;

        if (InvokeRequired)
        {
            BeginInvoke(new Action(ApplyTubeTitleBar));
            return;
        }

        ApplyTubeTitleBar();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        TubeTheme.Changed -= OnTubeLookChanged;

        tick.Stop();
        tick.Dispose();
        osdTimer.Stop();
        osdTimer.Dispose();
        endTimer.Stop();
        endTimer.Dispose();

        resolveCts?.Cancel();
        CancelSubtitleDownload();

        SaveProgress();
        TubeLibrary.NowPlayingId = null;

        // Remember the volume for next time.
        if (lastVolume >= 0)
        {
            TubeLibrary.Instance.Settings.DefaultVolume = (int)Math.Round(lastVolume * 100);
            TubeLibrary.Instance.SettingsChanged();
        }

        // Release the decoder and its buffers right away.
        media.Close();
        media.Source = null;
        host.Dispose();

        ready.Dispose();        // (after the player let go of its file, before the server goes)
        proxy?.Dispose();
        proxy = null;

        base.OnFormClosed(e);

        MemoryTrimmer.TrimSoon();
    }
}

// ======================================================
// SEEK / VOLUME BAR  (with A-B loop markers)
// ======================================================

internal sealed class SeekBar : Control
{
    private double value;

    public bool Dragging { get; private set; }

    /// <summary>A-B loop markers as fractions (0..1), or -1 when not set.</summary>
    public double MarkA { get; set; } = -1;
    public double MarkB { get; set; } = -1;

    private double loadedFrom = -1;
    private double loadedTo = -1;

    /// <summary>The part of the video that is already loaded, as fractions (0..1); -1 for none.</summary>
    public void SetLoaded(double from, double to)
    {
        from = from < 0 ? -1 : Math.Clamp(from, 0, 1);
        to = to < 0 ? -1 : Math.Clamp(to, 0, 1);

        if (Math.Abs(from - loadedFrom) < 0.0015 && Math.Abs(to - loadedTo) < 0.0015)
            return;

        loadedFrom = from;
        loadedTo = to;
        Invalidate();
    }

    /// <summary>Raised when the user drags or clicks (value 0..1).</summary>
    public event Action<double>? UserChanged;

    /// <summary>Raised once when the mouse button is released.</summary>
    public event Action<double>? DragCompleted;

    public double Value
    {
        get => value;
        set
        {
            double clamped = Math.Clamp(value, 0, 1);

            if (Math.Abs(clamped - this.value) < 0.00001)
                return;

            this.value = clamped;
            Invalidate();
        }
    }

    public SeekBar()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);

        Cursor = Cursors.Hand;
        TabStop = false;
    }

    private void SetFrom(int x)
    {
        int usable = Math.Max(1, Width - 16);
        Value = (x - 8) / (double)usable;
        UserChanged?.Invoke(Value);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button != MouseButtons.Left)
            return;

        Dragging = true;
        Capture = true;
        SetFrom(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (Dragging)
            SetFrom(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        bool wasDragging = Dragging;

        Dragging = false;
        Capture = false;

        if (wasDragging && e.Button == MouseButtons.Left)
            DragCompleted?.Invoke(Value);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;

        g.Clear(TubeTheme.Background);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        int left = 8;
        int right = Width - 8;
        int mid = Height / 2;
        int span = right - left;

        float thin = Height < 24 ? 3f : 4f;

        using Pen track = new(TubeTheme.Number, thin)
        {
            StartCap = System.Drawing.Drawing2D.LineCap.Round,
            EndCap = System.Drawing.Drawing2D.LineCap.Round
        };

        g.DrawLine(track, left, mid, right, mid);

        // the part that is already loaded (what can play without waiting)
        if (loadedFrom >= 0 && loadedTo > loadedFrom)
        {
            float la = (float)(left + span * loadedFrom);
            float lb = (float)(left + span * loadedTo);

            using Pen loaded = new(Color.FromArgb(150, TubeTheme.Strong), thin)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round
            };

            g.DrawLine(loaded, la, mid, Math.Max(la, lb), mid);

            // a small tick where loading has got to, so the front edge is easy to see
            if (loadedTo < 0.999)
            {
                using Pen edge = new(Color.FromArgb(200, TubeTheme.Strong), 1.5f);
                g.DrawLine(edge, lb, mid - 5, lb, mid + 5);
            }
        }

        // the looped section
        if (MarkA >= 0)
        {
            int a = left + (int)(span * MarkA);
            int b = MarkB >= 0 ? left + (int)(span * MarkB) : a;

            using Pen section = new(TubeTheme.On, thin + 2f);

            if (b > a)
                g.DrawLine(section, a, mid, b, mid);

            using SolidBrush marker = new(TubeTheme.On);
            g.FillRectangle(marker, a - 1, mid - 6, 3, 12);

            if (MarkB >= 0)
                g.FillRectangle(marker, b - 1, mid - 6, 3, 12);
        }

        float x = (float)(left + span * value);

        using Pen fill = new(TubeTheme.Accent, thin)
        {
            StartCap = System.Drawing.Drawing2D.LineCap.Round,
            EndCap = System.Drawing.Drawing2D.LineCap.Round
        };

        if (x > left)
            g.DrawLine(fill, left, mid, x, mid);

        using SolidBrush thumb = new(TubeTheme.Strong);
        int radius = Height < 24 ? 5 : 6;
        g.FillEllipse(thumb, x - radius, mid - radius, radius * 2, radius * 2);
    }
}
