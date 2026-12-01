using System;

namespace UtilMaster3000;

// ======================================================
// SETUP > DISABLE CAPS LOCK
// A row in Setup that turns the Caps Lock key off for the whole computer while the program runs (see Automation/CapsLockBlocker.cs).
// Remembered in settings.DisableCapsLock and applied at start.
// ======================================================

public sealed partial class MainForm
{
    private readonly CapsLockBlocker capsLock = new();

    // At start: block again when it was left on.
    private void ApplyCapsLockSetting() => capsLock.SetOn(settings.DisableCapsLock);

    private MenuEntry CapsLockRow()
    {
        string state = OnOff(settings.DisableCapsLock);

        return new MenuEntry(0, "", $"Disable Caps Lock: {state}",
            run: ToggleCapsLock,
            expandText: $"Disable Caps Lock: {state}" + NL +
                        "While this is on the Caps Lock key does nothing in any program, so you never type IN CAPITALS by accident. " +
                        "If Caps Lock is on when you turn this on, it is switched off once. " +
                        "It stays on across restarts and ends when you turn it off here or close the program.");
    }

    private void ToggleCapsLock()
    {
        settings.DisableCapsLock = !settings.DisableCapsLock;
        capsLock.SetOn(settings.DisableCapsLock);

        // The hook could not be installed: say so instead of showing "ON" for something that is not working.
        if (settings.DisableCapsLock && !capsLock.On)
        {
            settings.DisableCapsLock = false;
            SaveSettings();
            RefreshPage();
            Toast("Could not turn off Caps Lock (Windows refused the keyboard hook)", OffColor);
            return;
        }

        SaveSettings();
        RefreshPage();
        Toast(settings.DisableCapsLock ? "Caps Lock is disabled" : "Caps Lock works again", settings.DisableCapsLock ? OnColor : OffColor);
    }
}
