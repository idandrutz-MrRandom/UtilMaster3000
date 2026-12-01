using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// A click-through overlay that grows (or shrinks) from one picture and place to another while the first cross-fades into
/// the second: the window's maximise / restore animation. Every frame is two scaled copies in graphics memory (no layout of
/// the real window), so it keeps up with the screen. Create it, call Frame for each step, dispose it.
/// </summary>
[KitComponent("Motion", "The overlay a MorphRun draws on: one picture grows into another (maximise / restore), scaled on the graphics card.")]
public sealed class MorphGhost : Form
{
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int W, H; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screenDc, ref POINT dst, ref SIZE size, IntPtr sourceDc,
        ref POINT source, int colourKey, ref BLENDFUNCTION blend, int flags);

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);

    [DllImport("msimg32.dll")]
    private static extern bool AlphaBlend(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, BLENDFUNCTION blend);

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    private sealed class Picture
    {
        public IntPtr Dc, Bitmap, Old;
        public int Width, Height;
    }

    private Picture? first, last;
    private IntPtr frameDc, frameBitmap, frameOld;

    private MorphGhost()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x00080000 | 0x00000020 | 0x08000000 | 0x00000080;   // layered, click-through, no activate, not in Alt+Tab
            return cp;
        }
    }

    public static MorphGhost? TryCreate(Bitmap from, Rectangle start, Size biggest)
    {
        MorphGhost? ghost = null;

        try
        {
            ghost = new MorphGhost();
            IntPtr screen = GetDC(IntPtr.Zero);

            try
            {
                ghost.first = LoadPicture(screen, from);
                ghost.frameDc = CreateCompatibleDC(screen);
                ghost.frameBitmap = CreateCompatibleBitmap(screen, Math.Max(start.Width, biggest.Width), Math.Max(start.Height, biggest.Height));
                ghost.frameOld = SelectObject(ghost.frameDc, ghost.frameBitmap);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }

            _ = ghost.Handle;
            ghost.Frame(start, 0);
            ghost.Show();

            return ghost;
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ghost?.Dispose();
            return null;
        }
    }

    private static Picture LoadPicture(IntPtr screen, Bitmap bitmap)
    {
        Picture p = new() { Width = bitmap.Width, Height = bitmap.Height };

        p.Dc = CreateCompatibleDC(screen);
        p.Bitmap = bitmap.GetHbitmap(Color.Black);
        p.Old = SelectObject(p.Dc, p.Bitmap);

        return p;
    }

    private static void Free(Picture? p)
    {
        if (p == null)
            return;

        SelectObject(p.Dc, p.Old);
        DeleteObject(p.Bitmap);
        DeleteDC(p.Dc);
    }

    /// <summary>The picture the first one grows into, and the biggest size the overlay will be (keeps the overlay up meanwhile).</summary>
    public void SetTarget(Bitmap to, Size biggest)
    {
        IntPtr screen = GetDC(IntPtr.Zero);

        try
        {
            Free(last);
            last = LoadPicture(screen, to);

            IntPtr bigger = CreateCompatibleBitmap(screen, Math.Max(biggest.Width, first!.Width), Math.Max(biggest.Height, first.Height));
            SelectObject(frameDc, bigger);
            DeleteObject(frameBitmap);
            frameBitmap = bigger;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Draws the overlay at the given place; mix is how much of the second picture shows (0 to 1).</summary>
    public void Frame(Rectangle at, double mix)
    {
        if (first == null || !IsHandleCreated)
            return;

        int w = Math.Max(1, at.Width), h = Math.Max(1, at.Height);

        SetStretchBltMode(frameDc, 3);   // COLORONCOLOR: the fast one
        StretchBlt(frameDc, 0, 0, w, h, first.Dc, 0, 0, first.Width, first.Height, 0x00CC0020);

        if (last != null && mix > 0.004)
        {
            BLENDFUNCTION over = new() { BlendOp = 0, SourceConstantAlpha = (byte)Math.Round(255 * Math.Clamp(mix, 0, 1)), AlphaFormat = 0 };
            AlphaBlend(frameDc, 0, 0, w, h, last.Dc, 0, 0, last.Width, last.Height, over);
        }

        POINT where = new() { X = at.X, Y = at.Y }, source = new();
        SIZE size = new() { W = w, H = h };
        BLENDFUNCTION solid = new() { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 0 };
        IntPtr screen = GetDC(IntPtr.Zero);

        try
        {
            UpdateLayeredWindow(Handle, screen, ref where, ref size, frameDc, ref source, 0, ref solid, 2);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Waits for the screen's next refresh (the pace of the animation).</summary>
    public static void WaitForScreen() => DwmFlush();

    protected override void Dispose(bool disposing)
    {
        Free(first);
        Free(last);
        first = last = null;

        if (frameDc != IntPtr.Zero)
        {
            SelectObject(frameDc, frameOld);
            DeleteObject(frameBitmap);
            DeleteDC(frameDc);
            frameDc = IntPtr.Zero;
        }

        base.Dispose(disposing);
    }
}
