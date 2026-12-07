using System;
using System.Diagnostics;

namespace UtilMaster3000;

// ======================================================
// SETUP > RUN AS ADMINISTRATOR
// Off by default. Windows hides keys pressed in "administrator" windows (Task Manager...) from normal
// programs, so shortcuts like Print Screen do nothing there. With this on, the app starts with
// administrator rights (Windows asks "Yes / No" each time it starts) and the shortcuts work there too.
// ======================================================

public sealed partial class MainForm
{
    private MenuEntry AdminRow()
    {
        string state = OnOff(settings.RunAsAdmin);
        string now = Elevation.IsElevated ? "This copy is running as administrator now." : "This copy is running normally now.";

        return new MenuEntry(0, "", $"Run as administrator: {state}",
            run: ToggleRunAsAdmin,
            expandText: $"Run as administrator: {state}" + NL +
                        "Windows hides keys pressed in administrator windows (Task Manager and the like) from normal programs, " +
                        "so shortcuts such as Print Screen do nothing while one of them is in front. Turn this on and the app " +
                        "starts with administrator rights, so they work there too." + NL +
                        (settings.AdminWithoutAsking
                            ? "Windows asked once; later starts do not ask (the row below). "
                            : "Windows asks \"Yes / No\" every time the app starts (also at login if Start with Windows is on). ") +
                        "Turning it off applies the next time the app starts." + NL + now);
    }

    private MenuEntry AdminSilentRow()
    {
        string state = OnOff(settings.AdminWithoutAsking);

        return new MenuEntry(0, "\uE72E", $"Administrator, don't ask again: {state}",
            run: ToggleAdminWithoutAsking,
            expandText: $"Administrator, don't ask again: {state}" + NL +
                        "Say Yes to Windows once and the app starts as administrator from then on without asking. It keeps a copy of itself " +
                        "in Program Files and a Windows scheduled task that starts it; a newer version asks once more." + NL +
                        "This lowers your protection: other programs can start it as administrator too, and what it runs from your own " +
                        "folders (downloaded tools, your modules) then has those rights without a question. Turning it off removes the task.");
    }

    private void ToggleAdminWithoutAsking()
    {
        if (settings.AdminWithoutAsking)
        {
            if (!AdminTask.Remove(ask: !Elevation.IsElevated) && AdminTask.Exists())
            {
                Toast("Not changed: the permission was not given", OffColor);
                return;
            }

            settings.AdminWithoutAsking = false;
            SaveSettings();
            RefreshPage();
            Toast("Windows will ask again from the next start", OnColor);
            return;
        }

        bool wasAdmin = settings.RunAsAdmin;
        settings.AdminWithoutAsking = settings.RunAsAdmin = true;

        if (Elevation.IsElevated)
        {
            if (!AdminTask.Install(AppContext.BaseDirectory, Environment.ProcessPath ?? ""))
            {
                settings.AdminWithoutAsking = false;
                settings.RunAsAdmin = wasAdmin;
                Toast("Windows did not accept the scheduled task", OffColor);
            }
            else
                Toast("Done: it will not ask again", OnColor);

            SaveSettings();
            RefreshPage();
            return;
        }

        // The administrator copy makes the task as it starts (it reads these settings).
        SaveSettings();
        Toast("Windows will ask for permission, this once...", OnColor);

        if (!Elevation.Relaunch(new[] { "--wait-for", Environment.ProcessId.ToString() }))
        {
            settings.AdminWithoutAsking = false;
            settings.RunAsAdmin = wasAdmin;
            SaveSettings();
            RefreshPage();
            Toast("Not changed: the permission was not given", OffColor);
            return;
        }

        ExitApplication();
    }

    private void ToggleRunAsAdmin()
    {
        if (settings.RunAsAdmin)
        {
            if (settings.AdminWithoutAsking && AdminTask.Remove(ask: !Elevation.IsElevated))
                settings.AdminWithoutAsking = false;

            settings.RunAsAdmin = false;
            SaveSettings();
            RefreshPage();

            Toast(Elevation.IsElevated
                ? "Administrator mode off: it ends the next time the app starts"
                : "Administrator mode off", OnColor);
            return;
        }

        // Already elevated (started "as administrator" by hand): nothing to restart.
        if (Elevation.IsElevated)
        {
            settings.RunAsAdmin = true;
            SaveSettings();
            RefreshPage();
            Toast("Administrator mode on", OnColor);
            return;
        }

        Toast("Windows will ask for permission...", OnColor);

        // The administrator copy waits for this one to end, so they never fight over the shortcuts.
        if (!Elevation.Relaunch(new[] { "--wait-for", Environment.ProcessId.ToString() }))
        {
            Toast("Not changed: the permission was not given", OffColor);
            return;
        }

        settings.RunAsAdmin = true;
        SaveSettings();
        ExitApplication();
    }
}
