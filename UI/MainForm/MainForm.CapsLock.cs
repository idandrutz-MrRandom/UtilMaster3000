using System;
using System.Diagnostics;
using System.Linq;

namespace UtilMaster3000;

// ======================================================
// SETUP > DISABLE CAPS LOCK
// Stops Caps Lock from typing capitals while the program runs; by default the key still works as a button in programs and
// games (see Automation/CapsLockBlocker.cs). Remembered in settings and applied at start.
// ======================================================

public sealed partial class MainForm
{
    private readonly CapsLockBlocker capsLock = new();

    // At start, and after a change.
    private void ApplyCapsLockSetting()
    {
        capsLock.KeepKey = settings.CapsKeepKey;
        capsLock.InGame = GameInFront;
        capsLock.SetOn(settings.DisableCapsLock);
    }

    // A game: something filling the screen, or one of the programs listed for it.
    private bool GameInFront()
    {
        if (MediaCardWindow.SomethingFillsScreen())
            return true;

        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint id);

        try
        {
            using Process process = Process.GetProcessById((int)id);
            return settings.CapsGames.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private MenuEntry CapsLockRow()
    {
        string state = OnOff(settings.DisableCapsLock);

        return new MenuEntry(0, "", $"Disable Caps Lock: {state}",
            run: ToggleCapsLock,
            expandText: $"Disable Caps Lock: {state}" + NL +
                        (settings.CapsKeepKey
                            ? "While this is on you never type IN CAPITALS by accident, and the key still works as a button in programs and games. "
                            : "While this is on the Caps Lock key does nothing in any program. ") +
                        "It stays on across restarts and ends when you turn it off here or close the program.");
    }

    private MenuEntry CapsModeRow()
    {
        string way = settings.CapsKeepKey ? "no capitals, still a button" : "the key does nothing";

        return new MenuEntry(0, "", $"Disabled Caps Lock means: {way}",
            run: () =>
            {
                settings.CapsKeepKey = !settings.CapsKeepKey;
                SaveSettings();
                ApplyCapsLockSetting();
                RefreshPage();
            },
            expandText: $"Disabled Caps Lock means: {way}" + NL +
                        "\"No capitals, still a button\": programs and games get the key; the capitals it turns on are turned off again as you let go " +
                        "(programs see that as one more quick press). \"The key does nothing\": no program gets it at all.");
    }

    private MenuEntry CapsGamesRow()
    {
        // The program you were in before the menu: one click lists it as a game, another takes it off.
        string other = FrontProgram();
        string games = settings.CapsGames.Count == 0 ? "none" : string.Join(", ", settings.CapsGames.Select(g => g == "RobloxPlayerBeta" ? "Roblox" : g));

        return new MenuEntry(0, "", $"Caps Lock is left alone in: {games}",
            run: () =>
            {
                if (other.Length == 0)
                    return;

                if (settings.CapsGames.RemoveAll(g => g.Equals(other, StringComparison.OrdinalIgnoreCase)) == 0)
                    settings.CapsGames.Add(other);

                SaveSettings();
                RefreshPage();
            },
            expandText: $"Caps Lock is left alone in: {games}" + NL +
                        "In these programs (and anything filling the screen) the key is pressed only once, exactly as you press it; capitals are turned off " +
                        "when you leave, or as you open a chat with Enter or /. " +
                        (other.Length > 0 ? $"Click to add or remove \"{other}\", the program you were just in." : "Open the menu from a program to add it here."));
    }

    private string FrontProgram()
    {
        if (lastExternalWindow == IntPtr.Zero)
            return "";

        Native.GetWindowThreadProcessId(lastExternalWindow, out uint id);

        try
        {
            using Process process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return "";
        }
    }

    private void ToggleCapsLock()
    {
        settings.DisableCapsLock = !settings.DisableCapsLock;
        ApplyCapsLockSetting();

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
        Toast(settings.DisableCapsLock ? (settings.CapsKeepKey ? "Caps Lock types no capitals" : "Caps Lock is disabled") : "Caps Lock works again",
            settings.DisableCapsLock ? OnColor : OffColor);
    }
}
