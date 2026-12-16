using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Brushes = System.Windows.Media.Brushes;

namespace UtilMaster3000;

// ======================================================
// THE DESKTOP BACKGROUND  (settings.Wallpaper; UI/WallpaperWindow.cs is where it is chosen)
// A living background behind the desktop icons, one window a screen.
//   engine = new WallpaperEngine();  engine.Apply(settings.Wallpaper);      // again after every change
//   engine.HoldStill(3000);                                                // frozen while the desktop is photographed
// It has a thread of its own that never waits for anything: its windows sit inside the desktop's window, and Windows
// makes the threads of such windows share the keyboard and mouse, so a busy one would be felt everywhere.
// It stands still (nothing decoded or drawn) while something fills the screen, the desktop is covered, on battery or locked.
// ======================================================

internal sealed class WallpaperEngine : IDisposable
{
    // One screen's window and what it shows.
    private sealed class ScreenWindow : IDisposable
    {
        public readonly string Device;
        public readonly Box Area;
        public readonly IntPtr Parent;
        public readonly WallpaperLayers Layers = new();
        public string Shows = "";
        public bool Running, Seen;               // playing; where it can be seen at all
        public readonly WallpaperEffects Effects;

        // A plain window of its own in the desktop, and WPF's picture inside it: inside the newer desktop a window is only
        // seen when it is layered, and WPF takes that flag off its own windows.
        private readonly System.Windows.Forms.NativeWindow holder = new();
        private readonly HwndSource source;
        private readonly System.Windows.Controls.Grid root = new() { Background = Brushes.Black };
        public readonly System.Windows.Shapes.Rectangle Shade = new() { Fill = Brushes.Black, Opacity = 0 };

        public IntPtr Handle => holder.Handle;
        public System.Windows.FrameworkElement Root => root;
        public bool Alive => holder.Handle != IntPtr.Zero && !source.IsDisposed && IsWindow(source.Handle) && GetParent(holder.Handle) == Parent;

        public ScreenWindow(DesktopLayer.Spot spot, string device, Box area)
        {
            Device = device;
            Area = area;
            Parent = spot.Parent;

            // (a child's place is counted from its parent's corner, which is the corner of all screens together)
            GetWindowRect(spot.Parent, out Box whole);
            int x = area.Left - whole.Left, y = area.Top - whole.Top, width = area.Right - area.Left, height = area.Bottom - area.Top;

            holder.CreateHandle(new System.Windows.Forms.CreateParams
            {
                Caption = "UtilMaster3000 desktop background",
                Parent = spot.Parent,
                Style = 0x40000000 | 0x04000000 | 0x02000000 | 0x08000000,          // a child, clips, takes no mouse or keys
                ExStyle = spot.Layered ? 0x00080000 : 0,                          // (needs app.manifest's "Windows 8 or later")
                X = x,
                Y = y,
                Width = width,
                Height = height
            });

            if (spot.Layered && !SetLayeredWindowAttributes(holder.Handle, 0, 255, 2))
                Log("the window behind the icons could not be layered");

            source = new HwndSource(new HwndSourceParameters("background picture")
            {
                ParentWindow = holder.Handle,
                WindowStyle = 0x40000000 | 0x10000000 | 0x08000000,
                Width = width,
                Height = height
            });

            // The picture (which effects may bend), the darkening, and what is drawn on top.
            Effects = new WallpaperEffects(Layers.View);
            root.Children.Add(Effects.Bent);
            root.Children.Add(Shade);
            root.Children.Add(Effects.Drawn);
            source.RootVisual = root;

            // Under the icons (or on top of what an older desktop's WorkerW holds).
            SetWindowPos(holder.Handle, spot.Below, x, y, width, height, 0x0010 | 0x0040);
        }

        public void Dispose()
        {
            Layers.Dispose();

            if (!source.IsDisposed)
                source.Dispose();

            holder.DestroyHandle();
        }
    }

    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new();
    private readonly List<ScreenWindow> screens = new();
    private Dispatcher? dispatcher;
    private DispatcherTimer? rules;
    private WallpaperSettings settings = new();
    private SceneColours colours;
    private long heldUntil, changeAt;
    private bool locked, away, frozen;
    private int turn;                  // how far "change every ..." has gone through the list

    // Playing with it: the mouse as last seen, and the frames drawn while something moves.
    private PointerWatch? watch;
    private PointerWatch.Sample pointer;
    private System.Windows.Media.Color effectColour = System.Windows.Media.Colors.White;
    private bool drawing;
    private TimeSpan drawnAt;
    private long movedAt;

    /// <summary>A double-click on the desktop asked for the app menu (raised on the background's thread).</summary>
    public event Action? MenuWanted;

    internal static Action<IntPtr> ToggleIcons = view => PostMessage(view, 0x111 /* a command */, 0x7402 /* show desktop icons */, 0);

    // (tests stand in for these)
    internal static Func<double> IdleSeconds = () =>
    {
        LastInput last = new() { Size = Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref last) ? unchecked((uint)Environment.TickCount - last.Time) / 1000.0 : 0;
    };
    internal static Func<bool> OnBattery = () => System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;

    public WallpaperEngine()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "Desktop background" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(3000);
    }

    /// <summary>Shows what the settings say now (nothing when off).</summary>
    public void Apply(WallpaperSettings now)
    {
        WallpaperSettings copy = now.Clone();
        SceneColours own = SceneColours.From(copy);
        System.Windows.Media.Color lights = SceneColours.From(new WallpaperSettings { Colour1 = copy.EffectColour }).One;

        Post(() =>
        {
            // (a different choice starts "change every ..." from the beginning)
            if (copy.Shown != settings.Shown || copy.ChangeMinutes != settings.ChangeMinutes)
            {
                turn = 0;
                changeAt = Environment.TickCount64 + copy.ChangeMinutes * 60_000L;
            }

            settings = copy;
            colours = own;
            effectColour = lights;
            frozen &= copy.OnDoubleClick == "freeze";
            Refresh();
        });
    }

    /// <summary>Frozen for this long: the desktop is being photographed and must not change between two pictures.</summary>
    public void HoldStill(int milliseconds) => Post(() =>
    {
        heldUntil = Math.Max(heldUntil, Environment.TickCount64 + milliseconds);
        Pause();
    });

    public void Dispose()
    {
        Post(() =>
        {
            Clear();
            dispatcher?.InvokeShutdown();
        });
        thread.Join(2000);
    }

    private void Post(Action what) => dispatcher?.BeginInvoke(what, DispatcherPriority.Normal);

    private void Run()
    {
        // The desktop's windows are in real pixels on every screen; so are these.
        _ = SetThreadDpiAwarenessContext(-4);

        dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.UnhandledException += (_, e) =>
        {
            // A background that cannot be drawn must not take the program with it.
            Log("error: " + e.Exception);
            e.Handled = true;
        };
        rules = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        rules.Tick += (_, _) => Check();

        SessionSwitchEventHandler session = (_, e) => Post(() =>
        {
            locked = e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect;
            Pause();
        });
        EventHandler display = (_, _) => Post(() =>
        {
            Clear();
            Refresh();
        });

        SystemEvents.SessionSwitch += session;
        SystemEvents.DisplaySettingsChanged += display;
        ready.Set();

        try
        {
            Dispatcher.Run();
        }
        finally
        {
            SystemEvents.SessionSwitch -= session;
            SystemEvents.DisplaySettingsChanged -= display;
        }
    }

    // Brings the windows in line with the settings: made, given something else to show, or taken away.
    private void Refresh()
    {
        if (!settings.On)
        {
            Clear();
            rules?.Stop();
            return;
        }

        rules?.Start();

        // Explorer started again (the windows went with it), or a screen came or went.
        List<(string Device, Box Area)> monitors = Monitors();

        foreach (ScreenWindow screen in screens.ToList())
        {
            if (!screen.Alive || !monitors.Any(m => m.Device == screen.Device && m.Area.Equals(screen.Area)))
            {
                screen.Dispose();
                screens.Remove(screen);
            }
        }

        List<(string Device, Box Area)> missing = monitors.Where(m => screens.All(s => s.Device != m.Device)).ToList();

        if (missing.Count > 0)
        {
            if (DesktopLayer.Find() is not { } spot)
                return;            // (no desktop yet: looked for again in half a second)

            foreach ((string device, Box area) in missing)
            {
                ScreenWindow made = new(spot, device, area);

                if (made.Handle == IntPtr.Zero || !made.Alive)
                {
                    Log("the window behind the icons could not be made");
                    made.Dispose();
                    continue;
                }

                screens.Add(made);
                Log($"background on {device} ({area.Right - area.Left}x{area.Bottom - area.Top}, {(spot.Layered ? "inside the desktop" : "behind the icons")})");
            }
        }

        foreach (ScreenWindow screen in screens)
        {
            Show(screen);
            screen.Effects.Apply(settings, effectColour);
        }

        Watching(screens.Count > 0 && Interactions.Any(settings));
        Pause();
        Animate();
    }

    // ---------------------------------------------------------------- playing with it

    private void Watching(bool wanted)
    {
        if (!wanted)
        {
            watch?.Dispose();
            watch = null;
            return;
        }

        watch ??= new PointerWatch(sample => Post(() => Moved(sample)), () => Post(Doubled));
        watch.Drags = settings.OnDrag != "none";
        watch.Doubles = settings.OnDoubleClick != "none";
    }

    private void Moved(PointerWatch.Sample sample)
    {
        bool let = pointer.Down && !sample.Down;
        pointer = sample;
        movedAt = Environment.TickCount64;

        if (sample.Here && (sample.Pressed || let))
        {
            foreach (ScreenWindow screen in screens.Where(s => s.Seen))
            {
                WallpaperEffects.Hand hand = HandOn(screen);

                if (!hand.Here)
                    continue;

                if (sample.Pressed)
                    screen.Effects.Press(hand.U, hand.V);
                else
                    screen.Effects.Release(hand.U, hand.V);
            }
        }

        Animate();
    }

    private WallpaperEffects.Hand HandOn(ScreenWindow screen)
    {
        Box a = screen.Area;
        double u = (pointer.X - a.Left) / (double)(a.Right - a.Left), v = (pointer.Y - a.Top) / (double)(a.Bottom - a.Top);
        bool here = pointer.Here && u is >= 0 and < 1 && v is >= 0 and < 1;

        return new WallpaperEffects.Hand(u, v, here, here && pointer.Down);
    }

    // Frames are only asked for while something moves; a still pointer costs nothing.
    private void Animate()
    {
        if (drawing || watch == null || !Interactions.Draws(settings))
            return;

        drawing = true;
        drawnAt = TimeSpan.Zero;
        CompositionTarget.Rendering += Draw;
    }

    private void Draw(object? sender, EventArgs e)
    {
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime;

        if (now == drawnAt)
            return;

        double seconds = drawnAt == TimeSpan.Zero ? 1.0 / 60 : (now - drawnAt).TotalSeconds;

        // (what runs by itself needs no more than 60 pictures a second while the mouse rests)
        if (seconds < 1.0 / 65 && Environment.TickCount64 - movedAt > 1500)
            return;

        drawnAt = now;
        bool busy = false;

        foreach (ScreenWindow screen in screens.Where(s => s.Seen))
            busy |= screen.Effects.Frame(HandOn(screen), seconds);

        if (!busy)
            Rest();
    }

    private void Rest()
    {
        if (drawing)
            CompositionTarget.Rendering -= Draw;

        drawing = false;
    }

    // A double-click on an empty spot of the desktop.
    private void Doubled()
    {
        switch (settings.OnDoubleClick)
        {
            case "next":
                turn++;
                changeAt = Environment.TickCount64 + settings.ChangeMinutes * 60_000L;

                foreach (ScreenWindow screen in screens)
                    Show(screen);

                break;

            case "icons" when DesktopLayer.Icons() is var view && view != IntPtr.Zero:
                ToggleIcons(view);
                break;

            case "menu":
                MenuWanted?.Invoke();
                break;

            case "freeze":
                frozen = !frozen;
                Pause();
                break;
        }
    }

    private string Wanted(ScreenWindow screen)
    {
        if (away)
            return settings.AwayShown;

        if (turn > 0)
        {
            // "Change every ...": on through the user's own list, or through the scenes when there is not one.
            List<string> list = settings.Files.Count > 1 ? settings.Files : Scenes.All.Select(s => "scene:" + s.Id).ToList();
            int from = Math.Max(0, list.IndexOf(settings.Shown));
            return list[(from + turn) % list.Count];
        }

        return settings.PerScreen.TryGetValue(screen.Device, out string? own) && own.Length > 0 ? own : settings.Shown;
    }

    private void Show(ScreenWindow screen)
    {
        screen.Shade.Opacity = Math.Clamp(settings.Dim, 0, 90) / 100.0;
        string wanted = Wanted(screen);

        if (wanted == screen.Shows)
        {
            screen.Layers.Now?.Update(settings, colours);
            return;
        }

        screen.Shows = wanted;
        WallpaperContent content = WallpaperContent.Make(wanted, new System.Windows.Size(screen.Area.Right - screen.Area.Left, screen.Area.Bottom - screen.Area.Top));
        content.Update(settings, colours);
        screen.Layers.Show(content, screen.Running);
    }

    // Twice a second: what has changed around it.
    private void Check()
    {
        if (screens.Count == 0 || screens.Any(s => !s.Alive) || screens.Count != Monitors().Count)
            Refresh();

        bool gone = settings.AwayMinutes > 0 && IdleSeconds() >= settings.AwayMinutes * 60;
        bool turned = settings.ChangeMinutes > 0 && !gone && Environment.TickCount64 >= changeAt;

        if (turned)
        {
            turn++;
            changeAt = Environment.TickCount64 + settings.ChangeMinutes * 60_000L;
        }

        if (gone != away || turned)
        {
            away = gone;

            foreach (ScreenWindow screen in screens)
                Show(screen);
        }

        Pause();
    }

    // Freezes what cannot be seen or must not take the computer's strength.
    private void Pause()
    {
        bool all = locked || Environment.TickCount64 < heldUntil || settings.PauseBattery && OnBattery() || settings.PauseFullscreen && FullScreenInFront();
        HashSet<IntPtr> covered = !all && settings.PauseCovered ? Covered() : new();

        foreach (ScreenWindow screen in screens)
        {
            Box area = screen.Area;
            bool seen = !all && !covered.Contains(MonitorFromRect(ref area, 2)), run = seen && !frozen;

            if (screen.Seen && !seen)
                screen.Effects.Clear();

            screen.Seen = seen;

            if (run == screen.Running)
                continue;

            screen.Running = run;
            screen.Layers.Now?.Run(run);
        }

        // (an effect that plays all the time starts again when the desktop is back in sight)
        if (settings.Always != "none" && screens.Any(s => s.Seen))
            Animate();
    }

    // A game or a video over the whole screen.
    private static bool FullScreenInFront()
    {
        IntPtr front = GetForegroundWindow();

        if (front == IntPtr.Zero || front == GetShellWindow() || IsZoomed(front) || Ours(front) || !GetWindowRect(front, out Box window))
            return false;

        System.Text.StringBuilder name = new(64);
        _ = GetClassName(front, name, name.Capacity);

        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd")
            return false;

        ScreenInfo screen = new() { Size = Marshal.SizeOf<ScreenInfo>() };

        return GetMonitorInfo(MonitorFromWindow(front, 2), ref screen) &&
               window.Left <= screen.Whole.Left && window.Top <= screen.Whole.Top && window.Right >= screen.Whole.Right && window.Bottom >= screen.Whole.Bottom;
    }

    // The screens whose desktop a maximised window hides.
    private static HashSet<IntPtr> Covered()
    {
        HashSet<IntPtr> found = new();

        EnumWindows((window, _) =>
        {
            // (not a helper window, an unseen one of a store app, or one of this program's: its app menu shows the desktop through)
            if (IsZoomed(window) && IsWindowVisible(window) && !IsIconic(window) && (GetWindowLong(window, -20) & 0x00000080) == 0 &&
                !(DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) && !Ours(window))
            {
                found.Add(MonitorFromWindow(window, 2));
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static bool Ours(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out uint process);
        return process == (uint)Environment.ProcessId;
    }

    private static List<(string Device, Box Area)> Monitors()
    {
        List<(string, Box)> found = new();

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref Box _, IntPtr _) =>
        {
            ScreenInfo info = new() { Size = Marshal.SizeOf<ScreenInfo>() };

            if (GetMonitorInfo(monitor, ref info))
                found.Add((info.Device, info.Whole));

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private void Clear()
    {
        bool had = screens.Count > 0;
        IntPtr parent = had ? screens[0].Parent : IntPtr.Zero;
        Watching(false);
        Rest();

        foreach (ScreenWindow screen in screens)
            screen.Dispose();

        screens.Clear();

        // Windows' own background is painted again where ours was.
        if (had && IsWindow(parent))
            RedrawWindow(parent, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080);
    }

    /// <summary>Tests: what each screen's window is, shows and does, asked on the background's own thread.</summary>
    internal List<(IntPtr Window, string Shows, bool Running, System.Windows.FrameworkElement Root, WallpaperContent? Content)> Look() =>
        dispatcher!.Invoke(() => screens.Select(s => (s.Handle, s.Shows, s.Running, s.Root, s.Layers.Now)).ToList());

    /// <summary>A line in wallpaper.log (the last 100 are kept).</summary>
    public static void Log(string line)
    {
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "wallpaper.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            List<string> lines = File.Exists(path) ? File.ReadAllLines(path).TakeLast(99).ToList() : new List<string>();
            lines.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}");
            File.WriteAllLines(path, lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A log that cannot be written is no reason to stop.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Box { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ScreenInfo
    {
        public int Size;
        public Box Whole, Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public int Size; public uint Time; }

    private delegate bool Each(IntPtr window, IntPtr data);
    private delegate bool EachScreen(IntPtr monitor, IntPtr dc, ref Box area, IntPtr data);

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput last);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr window, int key, byte alpha, int flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box area);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EachScreen each, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref ScreenInfo info);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref Box area, int flags);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr window, IntPtr area, IntPtr region, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
