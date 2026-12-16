using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// A timer for animations that ticks once for every picture the screen shows (the refresh rate set in Windows), where an
/// ordinary timer stops at about 64 a second. Move by time, not by ticks: <see cref="Elapsed"/>, <see cref="Steps"/>, <see cref="Ease"/>.
///   FrameTimer frames = new(); frames.Tick += (_, _) => x += (goal - x) * frames.Ease(0.35f); frames.Start();
/// </summary>
[KitComponent("Motion", "An animation timer that ticks at the screen's refresh rate.")]
public sealed class FrameTimer : IDisposable
{
    // What "one step" is in Steps and Ease: a tick of the ordinary timer (64 a second).
    private const double StepMs = 1000.0 / 64;

    // Always left between two ticks, so the keyboard, the mouse and painting get their turn however long a tick takes.
    private const double BreathMs = 1.0;

    private static readonly object Gate = new();
    private static readonly List<FrameTimer> Running = new();
    private static readonly ManualResetEventSlim Wanted = new();
    private static Thread? clock;

    private SynchronizationContext? home;
    private long last, done;
    private volatile bool queued, enabled;

    /// <summary>The most ticks a second for every FrameTimer; 0 = as many as the screen shows.</summary>
    public static int Limit { get; set; }

    /// <summary>The fastest refresh rate of the screens, as set in Windows.</summary>
    public static int ScreenRate
    {
        get
        {
            int best = 0;
            byte[] mode = new byte[220];            // DEVMODEW: its size at 68, the frequency at 184

            foreach (Screen screen in Screen.AllScreens)
            {
                BitConverter.TryWriteBytes(mode.AsSpan(68), (short)mode.Length);

                if (EnumDisplaySettings(screen.DeviceName, -1, mode))
                    best = Math.Max(best, BitConverter.ToInt32(mode, 184));
            }

            return best > 1 ? best : 60;            // (0 and 1 mean "the hardware's own")
        }
    }

    public event EventHandler? Tick;

    public bool Enabled
    {
        get => enabled;
        set
        {
            if (value)
                Start();
            else
                Stop();
        }
    }

    /// <summary>Milliseconds since the tick before (or since Start).</summary>
    public double Elapsed { get; private set; }

    /// <summary>The same in ordinary-timer ticks, for things that move a fixed amount a tick.</summary>
    public double Steps => Elapsed / StepMs;

    /// <summary>The share of what is left to cover in this frame, for "this much of the rest every tick".</summary>
    public float Ease(float share) => (float)(1 - Math.Pow(1 - share, Steps));

    public void Start()
    {
        if (enabled)
            return;

        // Ticks arrive on the thread that started it.
        home = SynchronizationContext.Current as WindowsFormsSynchronizationContext ?? new WindowsFormsSynchronizationContext();
        last = Stopwatch.GetTimestamp();
        enabled = true;

        lock (Gate)
        {
            Running.Add(this);
            Wanted.Set();

            if (clock == null)
            {
                clock = new Thread(Run) { IsBackground = true, Name = "Animation frames" };
                clock.Start();
            }
        }
    }

    public void Stop()
    {
        enabled = false;

        lock (Gate)
            Running.Remove(this);
    }

    public void Dispose() => Stop();

    // One thread for all of them; it sleeps while nothing moves.
    private static void Run()
    {
        IntPtr waiter = CreateWaitableTimerEx(IntPtr.Zero, null, 2 /* high resolution */, 0x1F0003);
        long frame = 0;
        double period = 0;
        int rate = 60;

        while (true)
        {
            FrameTimer[] now;

            lock (Gate)
            {
                now = Running.ToArray();

                if (now.Length == 0)
                    Wanted.Reset();
            }

            if (now.Length == 0)
            {
                Wanted.Wait();
                period = 0;                 // (the screen's setting may have been changed meanwhile)
                continue;
            }

            if (period == 0)
                rate = ScreenRate;

            int wanted = Limit > 0 ? Math.Min(Limit, rate) : rate;
            period = 1000.0 / wanted;

            // In step with the screen when every picture is wanted; the call does not always wait, so the time is checked too.
            bool everyPicture = wanted == rate && DwmFlush() == 0;
            double left = period - Stopwatch.GetElapsedTime(frame).TotalMilliseconds;

            if (left > (everyPicture ? period * 0.3 : 0.2))
                Wait(waiter, left);

            frame = Stopwatch.GetTimestamp();

            foreach (FrameTimer timer in now)
                timer.Due();
        }
    }

    private static void Wait(IntPtr waiter, double ms)
    {
        long due = -(long)(ms * 10_000);        // (from now, in ten-millionths of a second)

        if (waiter != IntPtr.Zero && SetWaitableTimer(waiter, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
            _ = WaitForSingleObject(waiter, 100);
        else
            Thread.Sleep((int)Math.Ceiling(ms));
    }

    // One tick waiting at a time: a window that cannot keep up gets fewer, and its motion (by time) stays as fast.
    private void Due()
    {
        if (!enabled || queued || Stopwatch.GetElapsedTime(done).TotalMilliseconds < BreathMs)
            return;

        queued = true;

        try
        {
            home!.Post(Fire, null);
        }
        catch (InvalidOperationException)       // (its thread has ended)
        {
            Stop();
        }
    }

    private void Fire(object? _)
    {
        try
        {
            if (!enabled)
                return;

            long now = Stopwatch.GetTimestamp();
            Elapsed = Math.Min(100, Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now;
            Tick?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            done = Stopwatch.GetTimestamp();
            queued = false;
        }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int which, byte[] mode);
    [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW")] private static extern IntPtr CreateWaitableTimerEx(IntPtr attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
}
