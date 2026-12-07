using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace UtilMaster3000;

// ======================================================
// ADMINISTRATOR WITHOUT ASKING  (Setup -> Run as administrator: don't ask again)
// Windows asks "Yes / No" each time a program wants administrator rights. A scheduled task marked "highest privileges" does
// not ask, so after one Yes the program is started through such a task:
//   AdminTask.Install(AppContext.BaseDirectory, Environment.ProcessPath!);   // once, while administrator
//   if (AdminTask.Run(atLogin)) return;                                      // later starts, from a normal copy
// The task starts a copy kept in Program Files, which only an administrator can change: a task that started the exe from
// Downloads would let any program swap that file and get administrator rights unasked. A newer build asks once more and
// replaces the copy.
// ======================================================

internal static class AdminTask
{
    public const string Name = "UtilMaster3000 (run as administrator)";

    // (tests point these somewhere harmless)
    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "UtilMaster3000");
    internal static string Note = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "admin-start.txt");
    internal static Func<string, bool, int> Schtasks = RunSchtasks;

    private static string Installed => Path.Combine(Folder, "UtilMaster3000.exe");

    /// <summary>This start was asked for by Windows at login (told on by the copy that started the task).</summary>
    public static bool AtLogin { get; private set; }

    private static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    // What tells two builds apart: the program's code (a dll beside the exe in a build folder, else the single exe itself).
    private static string Code(string folder, string exe)
    {
        string dll = Path.Combine(folder, "UtilMaster3000.dll");
        return File.Exists(dll) ? dll : exe;
    }

    /// <summary>The build here is newer than the one the task starts (or there is none yet).</summary>
    public static bool Newer(string folder, string exe)
    {
        if (!File.Exists(Installed))
            return true;

        if (Same(folder, Folder))
            return false;

        return File.GetLastWriteTimeUtc(Code(folder, exe)) > File.GetLastWriteTimeUtc(Code(Folder, Installed)).AddSeconds(2);
    }

    public static bool Exists() => File.Exists(Installed) && Schtasks($"/query /tn \"{Name}\"", false) == 0;

    /// <summary>Keeps a copy of this build in the protected folder and makes the task. Only an administrator can.</summary>
    public static bool Install(string folder, string exe)
    {
        try
        {
            if (!Same(folder, Folder))
                Copy(folder, exe);

            // (written into the protected folder, so nothing can change it before Windows reads it)
            string xml = Path.Combine(Folder, "task.xml");
            File.WriteAllText(xml, Xml(Installed, UserSid()), Encoding.Unicode);
            bool made = Schtasks($"/create /f /tn \"{Name}\" /xml \"{xml}\"", false) == 0;
            File.Delete(xml);

            return made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return false;
        }
    }

    private static void Copy(string folder, string exe)
    {
        // Only our own folder is ever emptied.
        if (File.Exists(Installed))
            Directory.Delete(Folder, recursive: true);

        Directory.CreateDirectory(Folder);

        // A single-file release is one exe (and may sit among other files, in Downloads); a build folder is taken whole.
        if (!File.Exists(Path.Combine(folder, "UtilMaster3000.dll")))
        {
            File.Copy(exe, Installed, true);
            return;
        }

        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(Folder, Path.GetRelativePath(folder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to, true);
        }
    }

    /// <summary>Starts the protected copy as administrator, without a question. False: ask the usual way.</summary>
    public static bool Run(bool atLogin)
    {
        try
        {
            if (!File.Exists(Installed))
                return false;

            Directory.CreateDirectory(Path.GetDirectoryName(Note)!);
            File.WriteAllText(Note, atLogin ? "startup" : "");

            return Schtasks($"/run /tn \"{Name}\"", false) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return false;
        }
    }

    /// <summary>In the copy the task started: why it was started (a task cannot be handed arguments).</summary>
    public static void ReadNote()
    {
        try
        {
            if (!File.Exists(Note))
                return;

            // Only a fresh note, and only the one word it may say.
            AtLogin = DateTime.UtcNow - File.GetLastWriteTimeUtc(Note) < TimeSpan.FromSeconds(60) && File.ReadAllText(Note) == "startup";
            File.Delete(Note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It starts as if opened by hand.
        }
    }

    /// <summary>Takes the task away (asking Windows when this copy is not administrator) and the kept copy where it can.</summary>
    public static bool Remove(bool ask)
    {
        bool gone = Schtasks($"/delete /f /tn \"{Name}\"", ask) == 0;

        try
        {
            if (gone && File.Exists(Installed) && !Same(AppContext.BaseDirectory, Folder))
                Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The files stay; without the task nothing starts them as administrator.
        }

        return gone;
    }

    private static string UserSid()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User!.Value;
    }

    // No triggers (it only runs when asked), no time limit, also on battery, normal priority (a task's own default is low).
    internal static string Xml(string exe, string sid) => $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <Principals>
    <Principal id=""Author"">
      <UserId>{sid}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>5</Priority>
    <AllowStartOnDemand>true</AllowStartOnDemand>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(exe)}</Command>
      <Arguments>--from-task</Arguments>
      <WorkingDirectory>{SecurityElement.Escape(Path.GetDirectoryName(exe))}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

    private static int RunSchtasks(string arguments, bool ask)
    {
        ProcessStartInfo info = new(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
        {
            UseShellExecute = ask,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        if (ask)
            info.Verb = "runas";

        try
        {
            using Process? run = Process.Start(info);

            if (run == null || !run.WaitForExit(30_000))
                return -1;

            return run.ExitCode;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return -1;      // (also: the question was answered "No")
        }
    }
}
