using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// WHAT IS SELECTED ON THE DESKTOP
// Asks Explorer for the icons selected there (read only), for "Ctrl + G makes a group of them".
//   if (DesktopSelection.InFront) foreach ((string name, string path) in DesktopSelection.Read()) ...
// ======================================================

internal static class DesktopSelection
{
    /// <summary>The desktop itself has the keyboard (so the shortcut is not taken from any program).</summary>
    public static bool InFront
    {
        get
        {
            System.Text.StringBuilder name = new(64);
            _ = GetClassName(Native.GetForegroundWindow(), name, name.Capacity);
            return name.ToString() is "Progman" or "WorkerW";
        }
    }

    /// <summary>The selected icons: what each is called and what it opens. Empty when Explorer does not say.</summary>
    public static List<(string Name, string Path)> Read()
    {
        List<(string, string)> found = new();

        try
        {
            Type type = Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic windows = shell.Windows();

            // The desktop among Explorer's windows (SWC_DESKTOP, "give me its automation object").
            object where = 0, root = 0;
            int handle = 0;
            dynamic desktop = windows.FindWindowSW(ref where, ref root, 8, ref handle, 1);

            foreach (dynamic item in desktop.Document.SelectedItems())
            {
                string path = (string)item.Path, name = (string)item.Name;

                if (path.Length > 0)
                    found.Add((name, path));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException or NullReferenceException)
        {
            // Explorer is not there or would not answer: nothing selected.
        }

        return found;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);
}
