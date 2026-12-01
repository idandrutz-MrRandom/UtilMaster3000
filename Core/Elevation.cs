using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;

namespace UtilMaster3000;

// ======================================================
// ADMINISTRATOR MODE  (Setup -> Run as administrator, off by default)
// Windows stops a normal program from seeing keys pressed in a window that runs with administrator
// rights (Task Manager, installers, other tools started "as administrator"), so shortcuts such as
// Print Screen do nothing there. Running UtilMaster3000 itself as administrator is the only cure; it
// costs one Windows "Yes / No" question each time the app starts.
// ======================================================

internal static class Elevation
{
    public static bool IsElevated
    {
        get
        {
            try
            {
                using WindowsIdentity identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Starts this program again with administrator rights (Windows asks first). False when the
    /// question was answered "No" or the program could not be started.
    /// </summary>
    /// <param name="args">What the new copy is started with.</param>
    public static bool Relaunch(IEnumerable<string> args)
    {
        string? path = Environment.ProcessPath;

        if (string.IsNullOrEmpty(path))
            return false;

        try
        {
            ProcessStartInfo info = new(path)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            };

            foreach (string arg in args)
                info.ArgumentList.Add(arg);

            Process.Start(info)?.Dispose();
            return true;
        }
        catch (Win32Exception)
        {
            // 1223: the user answered "No" to the question.
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Starts a program, file or folder at normal rights even from an administrator copy of this app
    /// (a child would otherwise inherit the administrator rights): Explorer, which runs normally, opens it.
    /// </summary>
    public static void StartNormally(string target)
    {
        Process.Start(new ProcessStartInfo("explorer.exe")
        {
            UseShellExecute = false,
            ArgumentList = { target }
        })?.Dispose();
    }

    /// <summary>Waits for another copy of this program to end (it is being replaced).</summary>
    public static void WaitForExit(int processId, int milliseconds)
    {
        try
        {
            using Process other = Process.GetProcessById(processId);
            other.WaitForExit(milliseconds);
        }
        catch (Exception)
        {
            // Already gone.
        }
    }

    // ---- the "one copy at a time" lock, openable by a normal copy even when the first one is elevated ----

    private static SecurityIdentifier? Me
    {
        get
        {
            try
            {
                using WindowsIdentity identity = WindowsIdentity.GetCurrent();
                return identity.User;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// The single-instance lock. It is created so that the same Windows user can open it whether or not
    /// this copy runs as administrator; null (and first = false) when an elevated copy owns it and
    /// this one may not even look at it, which also means "already running".
    /// </summary>
    public static Mutex? CreateInstanceLock(string name, out bool first)
    {
        try
        {
            MutexSecurity security = new();

            if (Me is { } sid)
                security.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));

            return MutexAcl.Create(true, name, out first, security);
        }
        catch (UnauthorizedAccessException)
        {
            first = false;
            return null;
        }
    }

    /// <summary>The "show the launcher" signal, openable by a normal copy even when this one is elevated.</summary>
    public static EventWaitHandle CreateShowSignal(string name)
    {
        try
        {
            EventWaitHandleSecurity security = new();

            if (Me is { } sid)
            {
                security.AddAccessRule(new EventWaitHandleAccessRule(
                    sid, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            }

            return EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name, out _, security);
        }
        catch (UnauthorizedAccessException)
        {
            return new EventWaitHandle(false, EventResetMode.AutoReset, name);
        }
    }

    /// <summary>True when a copy of the program is already running (this one may not be allowed to see its lock).</summary>
    public static bool AnotherCopyRuns(string name)
    {
        try
        {
            if (Mutex.TryOpenExisting(name, out Mutex? existing))
            {
                existing.Dispose();
                return true;
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
