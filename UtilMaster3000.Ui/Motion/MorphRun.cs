using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// A MorphGhost animation that runs on a thread of its own, so it keeps moving while the window it covers is busy
/// (laying itself out for its new size). Start it with a picture of the window as it is, hand it the picture of the new
/// window with SetTarget when that is ready (until then the old picture just grows toward the new place, and then fades
/// into the new picture), wait for Finish, and Release it once the real window is showing again.
/// </summary>
[KitComponent("Motion", "A maximise / restore animation on its own thread, so it keeps moving while the real window lays itself out.")]
public sealed class MorphRun
{
    private readonly Thread thread;
    private readonly ManualResetEventSlim shown = new(), finished = new(), release = new();
    private readonly object gate = new();
    private readonly Rectangle from, expected;
    private readonly int ms;
    private Bitmap? before;
    private Bitmap? pendingAfter;
    private Rectangle pendingTo;
    private volatile bool failed, cancelled;

    public int Frames { get; private set; }
    public long Slowest { get; private set; }

    private MorphRun(Bitmap before, Rectangle from, Rectangle expected, int ms)
    {
        this.before = before;
        this.from = from;
        this.expected = expected;
        this.ms = ms;

        thread = new Thread(Body) { IsBackground = true, Name = "Window morph" };
        thread.SetApartmentState(ApartmentState.STA);
    }

    /// <summary>Null when the overlay could not be made (then the window should just change).</summary>
    public static MorphRun? Start(Bitmap before, Rectangle from, Rectangle expected, int ms)
    {
        MorphRun run = new((Bitmap)before.Clone(), from, expected, ms);
        run.thread.Start();
        run.shown.Wait(2000);

        if (run.failed || !run.shown.IsSet)
        {
            run.cancelled = true;
            run.release.Set();
            return null;
        }

        return run;
    }

    /// <summary>The picture of the new window and where it is.</summary>
    public void SetTarget(Bitmap after, Rectangle to)
    {
        lock (gate)
        {
            pendingAfter?.Dispose();
            pendingAfter = (Bitmap)after.Clone();
            pendingTo = to;
        }
    }

    /// <summary>Waits until the animation has played to its end (the overlay stays up).</summary>
    public void Finish() => finished.Wait(4000);

    /// <summary>Takes the overlay away.</summary>
    public void Release()
    {
        release.Set();
        thread.Join(1000);
    }

    private void Body()
    {
        MorphGhost? ghost = null;

        try
        {
            Size biggest = new(Math.Max(from.Width, expected.Width), Math.Max(from.Height, expected.Height));

            using (before)
                ghost = MorphGhost.TryCreate(before!, from, biggest);

            before = null;

            if (ghost == null)
            {
                failed = true;
                shown.Set();
                return;
            }

            shown.Set();

            Stopwatch clock = Stopwatch.StartNew();
            Rectangle end = expected;
            bool loaded = false;
            long readyAt = 0;
            double held = 0;
            int fade = 100;

            while (!cancelled)
            {
                long now = clock.ElapsedMilliseconds;

                if (!loaded)
                {
                    Bitmap? take;
                    Rectangle to;

                    lock (gate)
                    {
                        take = pendingAfter;
                        to = pendingTo;
                        pendingAfter = null;
                    }

                    if (take != null)
                    {
                        using (take)
                            ghost.SetTarget(take, new Size(Math.Max(from.Width, to.Width), Math.Max(from.Height, to.Height)));

                        end = to;
                        loaded = true;
                        readyAt = now;
                    }
                }

                // Until the new window's picture is ready the old one only starts to move (a little, so its wrong layout is
                // hardly seen); when it is ready the new picture takes over at once and the real movement follows.
                double eased, t;
                double m = loaded ? Math.Clamp((now - readyAt) / (double)fade, 0, 1) : 0;
                double mix = m * m * (3 - 2 * m);

                if (!loaded)
                {
                    double warm = Math.Min(1, now / 160.0);
                    eased = held = 0.12 * (0.5 - 0.5 * Math.Cos(Math.PI * warm));
                    t = 0;
                }
                else
                {
                    t = Math.Min(1, (now - readyAt) / (double)ms);
                    eased = held + (1 - held) * (0.5 - 0.5 * Math.Cos(Math.PI * t));
                }

                Rectangle at = new(
                    (int)Math.Round(from.X + (end.X - from.X) * eased),
                    (int)Math.Round(from.Y + (end.Y - from.Y) * eased),
                    (int)Math.Round(from.Width + (end.Width - from.Width) * eased),
                    (int)Math.Round(from.Height + (end.Height - from.Height) * eased));

                ghost.Frame(at, mix);
                Frames++;
                Slowest = Math.Max(Slowest, clock.ElapsedMilliseconds - now);
                Application.DoEvents();

                if ((t >= 1 && loaded && m >= 1) || now > 3000)
                    break;

                MorphGhost.WaitForScreen();
            }

            finished.Set();
            release.Wait(4000);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or ArgumentException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception)
        {
            failed = true;
        }
        finally
        {
            shown.Set();
            finished.Set();
            before?.Dispose();
            pendingAfter?.Dispose();
            ghost?.Dispose();
        }
    }
}
