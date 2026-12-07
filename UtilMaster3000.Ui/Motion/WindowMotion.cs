using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// Lets Windows animate a window that draws its own frame: it scales up when opened, down when closed, and grows and shrinks
/// between maximised and not - on the graphics card, starting at the click. (A borderless window without this just snaps.)
/// In the form:
///   protected override CreateParams CreateParams => WindowMotion.Styles(base.CreateParams);
///   protected override Size SizeFromClientSize(Size client) => client;
///   protected override void WndProc(ref Message m) { if (WindowMotion.Handle(this, ref m)) return; base.WndProc(ref m); }
///   protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); WindowMotion.Allow(this, animate); }
/// Show it with a plain Show() and close it with a plain Close(): anything drawn over it would replace Windows' animation.
/// </summary>
[KitComponent("Motion", "Windows' own open, close, maximise and restore animation for a window that draws its own frame.")]
public static class WindowMotion
{
    /// <summary>The styles Windows animates; the frame they would add is taken away again by <see cref="Handle"/>.</summary>
    public static CreateParams Styles(CreateParams cp)
    {
        cp.Style |= 0x00C00000 /* WS_CAPTION */ | 0x00040000 /* WS_THICKFRAME */ | 0x00020000 /* WS_MINIMIZEBOX */ | 0x00010000 /* WS_MAXIMIZEBOX */;
        return cp;
    }

    /// <summary>False: this window appears and changes at once (the program's "no animation").</summary>
    public static void Allow(Form form, bool animate)
    {
        int off = animate ? 0 : 1;
        _ = DwmSetWindowAttribute(form.Handle, 3 /* transitions off */, ref off, sizeof(int));
    }

    /// <summary>Handles the frame's messages; true when the message is done with.</summary>
    public static bool Handle(Form form, ref Message m)
    {
        switch (m.Msg)
        {
            // The whole window is the program's own picture. Maximised, Windows hangs the (undrawn) frame over the screen's
            // edges: the picture is then exactly the work area.
            case 0x83 /* WM_NCCALCSIZE */ when m.WParam != IntPtr.Zero:
                if (IsZoomed(form.Handle))
                {
                    Rectangle area = Screen.FromHandle(form.Handle).WorkingArea;
                    Edges rect = new() { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
                    Marshal.StructureToPtr(rect, m.LParam, false);
                }

                m.Result = IntPtr.Zero;
                return true;

            // Windows must never paint its title bar back over it.
            case 0x85 /* WM_NCPAINT */:
            case 0xAE:
            case 0xAF:
                m.Result = IntPtr.Zero;
                return true;

            case 0x86 /* WM_NCACTIVATE */:
                m.Result = (IntPtr)1;
                return true;

            // Maximised = the work area (the taskbar stays), and no smaller than the form says.
            case 0x24 /* WM_GETMINMAXINFO */:
                Screen screen = Screen.FromHandle(form.Handle);
                MinMax info = Marshal.PtrToStructure<MinMax>(m.LParam);
                info.MaxPosition = new Point(screen.WorkingArea.X - screen.Bounds.X, screen.WorkingArea.Y - screen.Bounds.Y);
                info.MaxSize = new Point(screen.WorkingArea.Width, screen.WorkingArea.Height);

                if (!form.MinimumSize.IsEmpty)
                    info.MinTrackSize = new Point(form.MinimumSize.Width, form.MinimumSize.Height);

                Marshal.StructureToPtr(info, m.LParam, false);
                m.Result = IntPtr.Zero;
                return true;
        }

        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMax
    {
        public Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }

    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
