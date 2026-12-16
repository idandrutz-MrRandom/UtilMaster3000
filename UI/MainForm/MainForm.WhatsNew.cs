using System;
using System.Collections.Generic;

namespace UtilMaster3000;

// ======================================================
// WHAT'S NEW  (opens once after every update; About > What's new any time)
// A short tutorial for what the update added: one row per feature, click a row to read how to use it
// and click again to go to it. Add the next version's entries to WhatsNewItems when a version is prepared.
// ======================================================

public sealed partial class MainForm
{
    private sealed record Lesson(string Title, string HowTo, string Page);

    // The tutorial of the current version (shown once after the update that brought it).
    private static readonly Lesson[] WhatsNewItems =
    {
        new("Make your own effects",
            "Tools > Desktop background > Your effects > New: load a flipbook sheet like in Roblox, shape it with the sliders and graphs while it plays, " +
            "and give it to a click, holding, moving, letting go or all the time.", "Tools"),

        new("Play with the desktop",
            "Tools > Desktop background > Play with it: make the mouse stir water, carry a magnifying glass, paint with light and more, on any background. " +
            "A double-click on an empty spot can bring the next one, hide the icons or open the app menu.", "Tools"),

        new("Much less background downloading",
            "UtilTube no longer lets the list of videos to save grow and grow, and saves nothing by itself while the library is over its size limit. " +
            "UtilTube > Settings also caps the speed while you are in another program.", "Tools"),

        new("Desktop background",
            "Tools > Desktop background puts something alive behind your icons: a drawn scene, or your own video, pictures, GIF or a folder of them. " +
            "It can change while you are away, and it stands still while a game or a maximised window covers the desktop.", "Tools"),

        new("Wallpaper Engine items",
            "Tools > Desktop background > Steam Workshop link: paste a Wallpaper Engine item's link, press Subscribe in Steam, and its video or picture shows behind your icons. Needs Steam with Wallpaper Engine on your account.", "Tools"),

        new("Smoother menus",
            "The menus' animations are now drawn at your screen's refresh rate (up to about 64 pictures a second before). Style > Layout > Menu frame rate can hold them to less.", "StyleLayout"),

        new("Drag into and out of desktop groups",
            "Drag desktop icons onto a group's tile to put them in. Open a group and drag one out to put it on the desktop, apps added from the list included.", "Groups"),

        new("One download limit for everything",
            "UtilTube > Settings > Download speed limit now holds all downloads together: one gets all of it, five share it. Up to 5 videos can be saved at once.", "Tools"),

        new("App menu presets",
            "In the app menu click the cog: Preset switches the whole look at once (Standard, Compact, Big icons, Minimal, Glass, Launchpad, Plain and quick), " +
            "and you can save your own look under a name and delete it again. Your favourites, order, names and hidden tools stay as they are.", "Tools"),

        new("Songs ready before you need them",
            "In a UtilTube playlist the two songs ahead and the two behind are got ready while you listen, so going on or back starts at once; the rest are let go.", "Tools"),

        new("App menu",
            "Ctrl + Alt + A (or Tools > App menu) opens a full-screen menu like a launcher's app screen, with the program's tools and your installed apps (tabs All, Apps, Tools, Favourites). Click an icon to open it, or just type to search; the wheel glides through the icons, and typing util lists all the program's tools; the cog sets how see-through the background is (what is behind keeps moving) and how it fades away; it stays ready so it appears at once. Typing searches like the small menu: sums, files, windows, settings. " +
            "Right-click an icon to put it in the favourites bar, hide it, rename it or give it your own picture; drag icons to reorder them. " +
            "The cog at the top right changes icon size, columns, where the favourites bar sits and what is behind the icons.", "Tools"),

        new("Favourites and the main menu",
            "In the app menu drag an icon onto the favourites bar to keep it there, and drag it off to remove it. Setup > Open the app menu instead of this menu makes the menu shortcut and tray icon open the app menu.", "Setup"),

        new("Typing converter, in one place",
            "Setup > Typing converter holds the mode (En -> Ru letters, weird text or off), on / off, its shortcuts, clipboard conversion and help. The tray, status line and pop-ups name the mode you picked.", "Typing"),

        new("Desktop bar",
            "Setup > Desktop bar or Ctrl + Alt + B: a bar on any edge of the screen with the app menu, your favourites, what is playing with its own volume, a timer, quick tools and the clock. " +
            "Right-click it for the style editor: where it sits, its size and colours, auto-hide, and what is on it.", "Setup"),

        new("Media card",
            "Click what is playing on the desktop bar, or press a media or volume key: a card with the picture, title, controls, time line and that player's volume. " +
            "UtilTube skips with your keyboard's next and previous keys; drag the line under its title on the desktop bar to jump in the video. On volume keys it follows each press and goes a second after the last one. Setup > Media card changes everything about it.", "Setup"),

        new("Downloads that did not finish",
            "UtilTube no longer loses saved videos by cutting their id off the file name, and cancelled downloads clean up after themselves.", "Tools"),

        new("Autoclicker and macro keys",
            "Their keys now start things only while the Autoclicker or Macros page is open; the menu stays up while you click into another program. Escape closes it. A row on those pages switches this off.", "Tools"),

        new("UtilMusic",
            "Tools > UtilMusic: with it open, press Ctrl + A then Ctrl + C in Spotify and the playlist appears by itself. Songs are matched on YouTube and saved; flagged ones say why. Right-click a song to fix its match.", "Tools"),

        new("Recording keeps going",
            "Opening the menu while recording no longer stops it: use the recording shortcut, the tray icon or the Capture page.", "Capture"),

        new("Caps Lock without capitals",
            "Setup > Disable Caps Lock now stops only the capitals; the key still works as a button. The row below it has the old way, and the games it is left alone in.", "Setup"),

        new("Cursor effects",
            "Setup > Cursor effects: tick \"Show them\" for ripples where you click, add a halo or a trail, and pick your own mouse pointers (a drawn look or your own picture). A picture of yours can also be the click effect. Right-click the row to switch the effects on or off.", "Setup"),

        new("Record your voice",
            "While recording, the buttons by the banner turn the microphone and the computer's sound on or off. The Microphone row on the Capture page picks which mic; Microphone and recording sound below it has the volumes and how the banner fades.", "Capture"),

        new("Screenshots keep the frame",
            "The screen freezes the moment you press a screenshot shortcut, and the area you drag is cut from that very picture: a video frame stays the one you saw.", "Capture"),

        new("Administrator without asking",
            "Setup > Administrator, don't ask again: one Yes to Windows and the app starts as administrator from then on without asking. It lowers your protection a little, so read the row before turning it on.", "Setup"),

        new("Find your captures",
            "Capture > Show the newest screenshot or recording opens its folder with the file marked. In the clipboard history a click pastes, a double-click opens, a right-click shows the file where it is.", "Capture"),

        new("Desktop groups",
            "An open group works like a phone's folder: drag icons to order them, or out onto the desktop. Ctrl + Shift + G over a group ungroups it. Select icons on the desktop and press Ctrl + G, or use Tools > Desktop groups > New group: tick some apps and a folder appears on the desktop. Click it to open it, drag it to move it, drop files on it, right-click for more.", "Tools"),

        new("Change the shortcuts",
            "Setup > Shortcuts lists every shortcut, including the new one for the app menu. Click a row and press the keys you want.", "Shortcuts")
    };

    // After an update: show the tutorial once. (A first install has the set-up guide instead.)
    private bool ShouldShowWhatsNew()
    {
        string now = Updater.Pretty(Updater.Current);

        if (settings.SeenVersion == now)
            return false;

        settings.SeenVersion = now;
        SaveSettings();

        // Nothing was seen before: a fresh install, or a settings file from before this feature existed.
        return settings.ModeChosen || settings.GuideShown;
    }

    private List<MenuEntry> BuildWhatsNewPage()
    {
        List<MenuEntry> list = new() { Info($"What's new in {Updater.Pretty(Updater.Current)}  (rest on a row to read how, click it to open)") };

        foreach (Lesson lesson in WhatsNewItems)
        {
            Lesson l = lesson;

            list.Add(new MenuEntry(0, "", l.Title,
                targetPage: l.Page,
                expandText: l.Title + NL + l.HowTo));
        }

        list.Add(BackEntry());

        return Renumber(list);
    }
}
