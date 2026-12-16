using System;
using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// THE PLACE BEHIND THE DESKTOP ICONS
// Where a window must go to be seen as the background: above Windows' own picture, below the icons.
//   if (DesktopLayer.Find() is { } spot)  // child of spot.Parent, placed under spot.Below; Layered says how it must be made
// Newer Windows keeps the icons (SHELLDLL_DefView) and the picture (WorkerW) together inside "Progman".
// Older ones are asked (message 0x052C) to put the picture in a WorkerW window of its own behind the icons.
// ======================================================

internal static class DesktopLayer
{
    internal readonly record struct Spot(IntPtr Parent, IntPtr Below, bool Layered);

    public static Spot? Find()
    {
        IntPtr desktop = FindWindow("Progman", null);

        if (desktop == IntPtr.Zero)
            return null;

        IntPtr icons = FindWindowEx(desktop, IntPtr.Zero, "SHELLDLL_DefView", null);

        if (icons != IntPtr.Zero && (GetWindowLong(desktop, -20) & 0x00200000 /* draws through its children only */) != 0)
            return new Spot(desktop, icons, true);

        _ = SendMessageTimeout(desktop, 0x052C, 0xD, 0x1, 0, 1000, out _);
        IntPtr behind = IntPtr.Zero;

        // The WorkerW that follows the window the icons are in.
        EnumWindows((window, _) =>
        {
            if (FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                behind = FindWindowEx(IntPtr.Zero, window, "WorkerW", null);

            return behind == IntPtr.Zero;
        }, IntPtr.Zero);

        if (behind != IntPtr.Zero)
            return new Spot(behind, IntPtr.Zero, false);

        return icons != IntPtr.Zero ? new Spot(desktop, icons, true) : null;
    }

    /// <summary>The window of the desktop's icons, wherever this Windows keeps it.</summary>
    public static IntPtr Icons()
    {
        IntPtr view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);

        if (view == IntPtr.Zero)
        {
            EnumWindows((window, _) =>
            {
                view = FindWindowEx(window, IntPtr.Zero, "SHELLDLL_DefView", null);
                return view == IntPtr.Zero;
            }, IntPtr.Zero);
        }

        return view;
    }

    private delegate bool Each(IntPtr window, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string name, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string? title);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, IntPtr data);
}
