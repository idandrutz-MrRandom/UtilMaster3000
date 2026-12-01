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
                        "Windows asks \"Yes / No\" every time the app starts (also at login if Start with Windows is on). " +
                        "Turning it off applies the next time the app starts." + NL + now);
    }

    private void ToggleRunAsAdmin()
    {
        if (settings.RunAsAdmin)
        {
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
