using System;
using System.Collections.Generic;
using System.Drawing;

namespace UtilMaster3000;

// ======================================================
// APP MENU  (Ctrl + Alt + A, Tools > App menu)
// The full-screen grid of the program's tools (UI/AppGridWindow.cs). This file says which tools there are and what each does.
// A new tool = one line in AppTools() with its own id (the id is what favourites, order and custom icons are remembered by).
// ======================================================

public sealed partial class MainForm
{
    private AppGridWindow? appGrid;

    // The menu shortcut, holding the typing shortcut, the tray icon and a second start: the app menu when it is set to
    // replace the normal menu, otherwise the normal menu.
    private void OpenMainMenu()
    {
        if (!settings.AppGrid.ReplacesMenu)
            OpenLauncher();
        else if (appGrid is { IsDisposed: false, Up: true })
            appGrid.Activate();
        else
            ToggleAppGrid();
    }

    // Setup > Open the app menu instead of this menu.
    private MenuEntry AppMenuRow()
    {
        string label = $"Open the app menu instead of this menu: {OnOff(settings.AppGrid.ReplacesMenu)}";

        return new MenuEntry(0, "\uE71D", label,
            run: () =>
            {
                settings.AppGrid.ReplacesMenu = !settings.AppGrid.ReplacesMenu;
                SaveSettings();
                RefreshPage();
                Toast(settings.AppGrid.ReplacesMenu ? "The menu shortcut now opens the app menu" : "The menu shortcut opens the normal menu", OnColor);
            },
            expandText: label + NL +
                "While on, the menu shortcut, holding the typing shortcut and the tray icon open the full-screen app menu instead of this one. " +
                "This menu is still there: pick \"UtilMaster menu\" in the app menu. Turn it off here or with the app menu's cog.");
    }

    private void ToggleAppGrid()
    {
        if (appGrid is { IsDisposed: false, Up: true })
        {
            appGrid.Close();
            return;
        }

        // The launcher goes at once (not faded), so it is not in a picture of the screen behind the app menu.
        bool wasOpen = Visible && !hiding;

        if (wasOpen)
            HideToTray(animate: false);

        if (wasOpen)
            After(30, ShowAppGrid);
        else
            ShowAppGrid();
    }

    private void ShowAppGrid()
    {
        TrackForeground();              // the window you were in: "pin on top" and pasting go to it
        if (appGrid is { IsDisposed: false })
        {
            appGrid.Reopen(AppTools());
            return;
        }

        appGrid = NewAppGrid();
        appGrid.Show();
        appGrid.Update();
    }

    private AppGridWindow NewAppGrid()
    {
        AppGridWindow window = new(AppTools(), settings.AppGrid, SaveSettings) { Search = AppMenuSearch };
        window.FormClosed += (_, _) =>
        {
            if (appGrid == window)
                appGrid = null;
        };

        return window;
    }

    // Shortly after start, when the app menu is the main menu: built out of sight, so even the first opening is quick.
    private void PrepareAppGrid()
    {
        if (settings.AppGrid is { ReplacesMenu: true, KeepReady: true } && appGrid == null)
        {
            appGrid = NewAppGrid();
            _ = appGrid.Handle;
        }
    }

    private static readonly Dictionary<string, string> ToolWords = new()
    {
        ["editor"] = "video editor clip cut trim export edit montage mp4 gif",
        ["utiltube"] = "youtube video music watch download player playlist",
        ["music"] = "music songs spotify playlist player audio",
        ["shot-area"] = "screenshot snip picture capture", ["shot-full"] = "screenshot picture capture",
        ["rec-area"] = "record recording video screen capture", ["picker"] = "color colour pipette",
        ["clipboard"] = "copy paste history", ["sticky"] = "note memo", ["sticky-show"] = "sticky note", ["groups"] = "folder app group desktop", ["background"] = "wallpaper live animated video desktop engine",
        ["dictate"] = "speech voice microphone", ["auto"] = "autoclick clicker", ["macros"] = "macro record repeat",
        ["grab"] = "download youtube link spotify mp3", ["typing"] = "russian translit convert keyboard", ["caps"] = "caps lock",
        ["cursor"] = "mouse pointer click ripple halo trail", ["bar"] = "dock taskbar panel", ["bar-style"] = "dock taskbar panel", ["style"] = "theme colours colors look",
        ["setup"] = "settings options", ["shortcuts"] = "hotkeys keys", ["vault"] = "password", ["calc"] = "math",
        ["find"] = "search file", ["system"] = "shutdown restart sleep", ["pinned"] = "always on top"
    };

    private List<AppTool> AppTools()
    {
        Color red = Color.FromArgb(214, 82, 96), orange = Color.FromArgb(224, 128, 62), gold = Color.FromArgb(214, 166, 52),
            green = Color.FromArgb(76, 164, 106), teal = Color.FromArgb(52, 160, 164), blue = Color.FromArgb(72, 132, 220),
            violet = Color.FromArgb(134, 108, 214), pink = Color.FromArgb(198, 96, 168), slate = Color.FromArgb(104, 114, 138);

        // Screen tools wait a moment so the app menu is gone from the screen; pages open in the launcher.
        AppTool Screen(string id, string name, string glyph, Color tint, Action run) => new(id, name, glyph, tint, () => After(60, run)) { Clear = true };
        AppTool Now(string id, string name, string glyph, Color tint, Action run) => new(id, name, glyph, tint, () => After(30, run));
        AppTool Page(string id, string name, string glyph, Color tint, string page) => new(id, name, glyph, tint, () => After(30, () =>
        {
            ShowPage(page);
            OpenLauncher();
        }));

        List<AppTool> list = new()
        {
            Now("launcher", "UtilMaster menu", "", violet, () => { ShowPage("home"); OpenLauncher(); }),
            Now("editor", "Video editor", "", red, () => OpenVideoEditor()),
            Now("utiltube", "UtilTube", "", red, () => OpenTube(null)),
            Now("music", "UtilMusic", "\uE8D6", green, MusicWindow.Open),
            Screen("shot-area", "Screenshot area", "", blue, ScreenshotRegion),
            Screen("shot-full", "Full screenshot", "", blue, ScreenshotFullScreen),
            Screen("rec-area", IsRecording ? "Stop recording" : "Record screen", "", red, () => OnShortcut("rec-area")),
            Screen("picker", "Colour picker", "", pink, PickColorOverlay),
            Page("capture", "Capture", "", blue, "Capture"),
            Page("clipboard", "Clipboard", "", teal, "Clipboard"),
            Page("groups", "Desktop groups", "\uE8B7", violet, "Groups"),
            Now("background", "Desktop background", "\uE8B9", violet, OpenWallpaper),
            Now("sticky", "New sticky note", "", gold, NewStickyNote),
            Now("sticky-show", "Show / hide notes", "", gold, ToggleStickyNotes),
            Page("calc", "Calculator", "", green, "Calc"),
            Page("text", "Text tools", "", teal, "Text"),
            Page("code", "Code mode", "", slate, "Code"),
            Now("dictate", "Dictation", "", violet, ToggleDictation),
            Page("auto", "Autoclicker", "", orange, "Auto"),
            Page("macros", "Macros", "", orange, "Macros"),
            Page("grab", "Download by link", "", green, "Grab"),
            Page("find", "Find files", "", teal, "Find"),
            Page("apps", "Apps", "", violet, "Apps"),
            Page("shortcut", "Create shortcut", "", slate, "MakeShortcut"),
            Page("pinned", "Pinned windows", "", gold, "Pinned"),
            Page("windows", "Windows", "", blue, "Windows"),
            Page("system", "System", "", slate, "System"),
            Page("vault", "Vault", "", green, "Vault"),
            Page("modules", "My modules", "", pink, "Modules"),
            Page("style", "Style", "", pink, "Style"),
            Page("shortcuts", "Shortcuts", "", slate, "Shortcuts"),
            Page("typing", "Typing converter", "\uE765", teal, "Typing"),
            Now("bar", "Desktop bar", "", blue, ToggleDockBar),
            Now("cursor", "Cursor effects", "", violet, OpenCursorSettings),
            Now("bar-style", "Bar style", "", violet, OpenBarStyle),
            Page("setup", "Setup", "", slate, "Setup"),
            Page("functions", "Search everything", "", violet, "Functions")
        };

        // Everything else the small menu offers (Quick note, timers, the Windows tools ...).
        list.AddRange(SmallMenuTools(list));

        // What else the search finds each of these by; all of them also answer to "util" and "tool".
        for (int i = 0; i < list.Count; i++)
            list[i] = list[i] with { Words = "util utilmaster tool " + ToolWords.GetValueOrDefault(list[i].Id, "") };

        // Every installed app (Start menu and Store apps, as on the Apps page), A to Z after the tools.
        foreach (AppEntry app in AppIndex.All)
        {
            AppEntry entry = app;

            list.Add(new AppTool("app:" + entry.Name, entry.Name, "", slate, () => After(30, () => LaunchApp(entry)),
                entry.IsStoreApp ? "shell:AppsFolder\\" + entry.Target : entry.Target));
        }

        return list;
    }
}
