using System.IO;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - MAXIMISE / RESTORE ANIMATION
// The window changes size at once (invisible), then a picture of the old window grows into a picture of the new one on the
// graphics card (see MorphGhost), one step per screen refresh. The real window is never laid out in between, which is what
// made the other ways choppy or showed half-drawn pieces. Off with "no animation" in the menu's settings.
// ======================================================

internal sealed partial class VideoEditorForm
{
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NcRect rect);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private bool morphing;

    // The picture of the window as it was the last time it was left (maximised or not). The next change back to that state
    // already has its picture, so the animation can start at once instead of waiting for the new size to be laid out.
    // It is only used when nothing that shows in the window changed since (pictureStamp), otherwise the slow way runs.
    private Bitmap? lastLeftPicture;
    private bool lastLeftMaximised;
    private int lastLeftStamp;
    private Size lastLeftSize;
    private int pictureStamp;

    // How long the real window took to take its new size last time: the picture moves for about that long, so it does not
    // finish early and then stand still waiting for the window.
    private int lastChangeMs = 250;

    /// <summary>Something that shows in the window changed: the remembered picture is out of date.</summary>
    private void MarkPictureStale() => pictureStamp++;

    private void ForgetLeftPicture()
    {
        lastLeftPicture?.Dispose();
        lastLeftPicture = null;
    }

    /// <summary>Tests: how many steps the last morph drew.</summary>
    public int LastMorphFrames { get; private set; }

    /// <summary>Tests: how long the picture waited before it started to move.</summary>
    public int LastMorphLeadMs { get; private set; }

    // What the window shows (its client area), as a picture. While it is visible a copy of the screen is exact; once it is
    // invisible (opacity 0) it is drawn by the window itself, and the title bar (which that way can come out dark) is drawn on top.
    private Bitmap PhotoOfWindow(bool fromScreen)
    {
        Size size = ClientSize;

        if (fromScreen)
        {
            Bitmap shot = new(size.Width, size.Height, PixelFormat.Format32bppArgb);

            using Graphics g = Graphics.FromImage(shot);
            g.CopyFromScreen(PointToScreen(Point.Empty), Point.Empty, size);

            return shot;
        }

        GetWindowRect(Handle, out NcRect window);
        Point origin = PointToScreen(Point.Empty);

        using Bitmap whole = new(window.Right - window.Left, window.Bottom - window.Top, PixelFormat.Format32bppArgb);

        using (Graphics g = Graphics.FromImage(whole))
        {
            IntPtr dc = g.GetHdc();

            try
            {
                PrintWindow(Handle, dc, 2);
            }
            finally
            {
                g.ReleaseHdc(dc);
            }
        }

        Rectangle crop = new(origin.X - window.Left, origin.Y - window.Top, size.Width, size.Height);
        crop.Intersect(new Rectangle(0, 0, whole.Width, whole.Height));

        Bitmap picture = whole.Clone(crop, PixelFormat.Format32bppArgb);

        using (Bitmap top = new(header.Width, header.Height))
        {
            header.DrawToBitmap(top, new Rectangle(Point.Empty, header.Size));

            using Graphics g = Graphics.FromImage(picture);
            g.DrawImageUnscaled(top, header.Location);
        }

        return picture;
    }

    // What each animation really did on this screen, to see why one is not smooth (kept short).
    private static void LogMorph(string line)
    {
        try
        {
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "morph.log");
            string[] old = File.Exists(file) ? File.ReadAllLines(file) : Array.Empty<string>();

            File.WriteAllLines(file, old.TakeLast(40).Append($"{DateTime.Now:HH:mm:ss}  {line}"));
        }
        catch (IOException)
        {
        }
    }


    /// <summary>Runs the change (maximise, restore) with the animation; without one it is just the change.</summary>
    /// <param name="expected">Where the window will be (its client area, in screen pixels).</param>
    private void MorphTo(Action change, Rectangle expected)
    {
        if (morphing || Theme.AnimationScale >= 30 || !IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized)
        {
            change();
            return;
        }

        morphing = true;
        bool knownUsed = false;
        Bitmap? pendingKeep = null, oldKnown = null;
        bool pendingKeepMaximised = false;
        Stopwatch lead = Stopwatch.StartNew();
        int off = 1, on = 0;
        MorphRun? run = null;

        try
        {
            Rectangle from = RectangleToScreen(ClientRectangle);
            int ms = (int)Math.Clamp(380 / Math.Max(0.2, Theme.AnimationScale), 220, 400);
            ms = Math.Max(ms, Math.Min(460, lastChangeMs));

            bool leavingMaximised = from.Width * (long)from.Height > expected.Width * (long)expected.Height;   // leaving the bigger of the two states
            using (Bitmap before = PhotoOfWindow(fromScreen: true))
            {
                run = MorphRun.Start(before, from, expected, ms);

                // This picture is what the next change back to this state will start from.
                Bitmap keep = (Bitmap)before.Clone();
                Bitmap? known = lastLeftPicture;
                bool useKnown = run != null && known != null && lastLeftMaximised != leavingMaximised &&
                    lastLeftStamp == pictureStamp && lastLeftSize == expected.Size;

                if (useKnown)
                    run!.SetTarget(known!, expected);   // moving from the first moment

                lastLeftPicture = null;
                knownUsed = useKnown;

                // (the old remembered picture is replaced once the change is done, below)
                pendingKeep = keep;
                pendingKeepMaximised = leavingMaximised;
                oldKnown = known;
            }

            if (run == null)
            {
                change();
                return;
            }

            // The picture already moves (on its own thread) while the real window, invisible, takes its new size.
            DwmSetWindowAttribute(Handle, 3, ref off, sizeof(int));   // no Windows animation: this one replaces it
            Opacity = 0;

            Stopwatch changing = Stopwatch.StartNew();
            change();
            lastChangeMs = (int)changing.ElapsedMilliseconds;

            Rectangle to = RectangleToScreen(ClientRectangle);

            if (!knownUsed)
            {
                using Bitmap after = PhotoOfWindow(fromScreen: false);
                run.SetTarget(after, to);
            }

            // Remember the picture of the state just left (with the stamp of now: nothing has changed since the change itself).
            ForgetLeftPicture();
            lastLeftPicture = pendingKeep;
            lastLeftMaximised = pendingKeepMaximised;
            lastLeftSize = from.Size;
            lastLeftStamp = pictureStamp;
            pendingKeep = null;
            oldKnown?.Dispose();
            oldKnown = null;

            LastMorphLeadMs = (int)lead.ElapsedMilliseconds;
            run.Finish();
            LastMorphFrames = run.Frames;
            LogMorph($"{(knownUsed ? "known picture, " : "")}ready after {LastMorphLeadMs} ms, {run.Frames} steps in {lead.ElapsedMilliseconds} ms (planned {ms}), slowest step {run.Slowest} ms, {to.Width}x{to.Height}");
        }
        finally
        {
            morphing = false;
            Opacity = Math.Clamp(settings.EditorLook.WindowOpacity, 30, 100) / 100.0;
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100 | 0x0400);   // all of it again, edge included
            Thread.Sleep(20);
            run?.Release();
            DwmSetWindowAttribute(Handle, 3, ref on, sizeof(int));
            pendingKeep?.Dispose();
            oldKnown?.Dispose();
        }
    }
}
