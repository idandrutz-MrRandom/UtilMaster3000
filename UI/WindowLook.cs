using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// ONE LOOK FOR THE TITLE BARS
// Windows with a system title bar (settings pop-ups, prompts, the player) get it painted by Windows in the colours of
// UtilTube's top bar. Only windows with a frame are touched: the borderless ones (UtilTube, the editor, UtilMusic) draw
// their own, and changing anything about them from outside disturbed how they grow and shrink.
// ======================================================

internal static class WindowLook
{
    /// <param name="background">A window with colours of its own (UtilTube's look): its bar is tinted from these.</param>
    public static void Apply(Form form, Color? background = null, Color? text = null)
    {
        if (!form.IsHandleCreated || form.IsDisposed || form.FormBorderStyle == FormBorderStyle.None)
            return;

        Color back = background ?? Theme.Background;
        Color accent = background != null ? TubeTheme.Accent : Theme.Accent;

        Set(form.Handle, 20 /* dark title bar */, back.GetBrightness() < 0.5f ? 1 : 0);
        Set(form.Handle, 34 /* edge */, Ref(Theme.Mix(back, accent, 0.32f)));
        Set(form.Handle, 35 /* title bar colour */, Ref(Theme.Mix(back, accent, 0.12f)));
        Set(form.Handle, 36 /* title text */, Ref(text ?? Theme.Strong));
    }

    private static int Ref(Color c) => c.R | (c.G << 8) | (c.B << 16);

    private static void Set(IntPtr window, int attribute, int value) => _ = DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
