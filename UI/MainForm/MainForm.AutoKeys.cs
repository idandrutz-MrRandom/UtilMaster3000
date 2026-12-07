using System.Linq;

namespace UtilMaster3000;

// ======================================================
// WHEN THE AUTOCLICKER AND MACRO KEYS ACT
// By default their keys start something only while their page is open, so a key pressed in a game does not set off clicking by
// surprise (closed, the key goes to the program as usual). While the page is open the menu stays up when you click into
// another program. A key always stops what is already running.
// ======================================================

public sealed partial class MainForm
{
    private static readonly string[] AutoClickPages = { "Auto" };
    private static readonly string[] MacroPages = { "Macros", "MacroEntry", "MacroStep" };

    private bool PageIsOpen(string[] pages) =>
        Visible && !hiding && (pages.Contains(currentPage) || (flyoutPage != null && pages.Contains(flyoutPage)));

    private bool AutoClickKeyActs => autoClicker.Running || !settings.AutoKeysNeedPage || PageIsOpen(AutoClickPages);

    private bool MacroKeysAct => macroRecorder.Recording || macroPlayer.Playing || !settings.AutoKeysNeedPage || PageIsOpen(MacroPages);

    // The menu is not put away on focus loss while it is what lets the keys act.
    private bool StaysOpenForKeys => settings.AutoKeysNeedPage && (PageIsOpen(AutoClickPages) || PageIsOpen(MacroPages));

    private MenuEntry AutoKeysRow() => new(0, "\uE765", $"Keys only with this page open: {OnOff(settings.AutoKeysNeedPage)}", run: () =>
    {
        settings.AutoKeysNeedPage = !settings.AutoKeysNeedPage;
        SaveSettings();
        RefreshPage();
    },
    expandText: "Keys only with this page open" + NL +
                "ON: the autoclicker and macro keys start something only while their page is open, and the menu stays up while you use another program. " +
                "OFF: they work from anywhere. A key always stops what is already running.");
}
