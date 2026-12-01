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
        new("Video editor: like CapCut",
            "Tools > Video editor. Left: tabs for Media, Audio, Text (with auto captions), Stickers, Effects, Transitions and Filters, all from your own files or built in. " +
            "Click a clip to put it on the timeline, select it, then click a filter / effect / transition. Right: details of what you selected (speed, volume, animation, colour...). " +
            "Space plays, S splits, Delete removes, Ctrl+D duplicates, drag items to move them and drag their edges to trim. Export (top right) has presets for YouTube, Shorts, Discord and GIF. " +
            "F11 = windowed fullscreen, F = fullscreen player, Esc = back. The Guide button (or F1) opens a short manual: the window, editing, every key, the panels and export. Everything in the editor scales in proportion to its window (bigger window, bigger interface).", "Editor"),

        new("Make the editor yours",
            "Tools > Video editor > Style (top bar). Colours: pick your own for the window and the timeline, or leave 'menu' to follow the menu. Text and shape: font, text size, frame, corners, see-through window. " +
            "Background: a picture, GIF or video behind the panels. Pictures: your own picture for a panel or a button's icon. Layout: put the timeline, tools and details on any edge or hide them; " +
            "you can also hold Alt and drag a panel toward an edge: a message says what to do and the window rearranges live while you drag (Esc puts it back) and each change fades in smoothly. Save this look... keeps it in a file.", "Editor"),

        new("Editor presets",
            "Tools > Video editor > Style > Presets: click one of the menu's themes (Dracula, Nord, Ocean...) and the editor wears its colours at once. " +
            "Fine-tune any colour in the Colours tab afterwards, or press Follow the menu to go back to the menu's own colours.", "Editor"),

        new("Trim a clip",
            "Select a clip and press Trim... (or right-click it): pick where it starts and ends while the first and last picture show, and widen it again any time. " +
            "Q cuts the clip's start to the playhead and W cuts its end. Undo (Ctrl+Z) brings a cut back.", "Editor"),

        new("Lighter on memory",
            "The program now gives freed memory back to Windows by itself while you are away. In the video editor the player only opens when you press Play and lets go after 20 seconds of pause; " +
            "big clips play from a small 480p copy made in the background (the picture when paused and the export use the original). While a video plays, its idle memory is given back every 15 seconds. Setup > Video editor has Smooth preview and Light video windows to turn these off.", "Editor"),

        new("Volume mixer",
            "Under the player: the clip's name, a Volume slider (0 - 200 %, the same as Volume in Adjust), Mute / Unmute, and a level meter in dB for the whole mix at the playhead. " +
            "The meter reads the sound from the files, so it also shows the level while paused. Over 100 % only shows in an export; the preview plays at most 100 %.", "Editor"),

        new("Copy a YouTube playlist",
            "UtilTube > Playlists > From YouTube: open one of your playlists (or paste a link) and press Copy to my playlists to get your own copy, which you can add videos to with the + button. " +
            "YouTube playlists themselves can not be added to from outside YouTube.", "UtilTube"),

        new("Louder and quieter parts",
            "Select a clip > Audio > Louder part / Quieter part adds a part at the playhead. Set where it starts and ends and its volume (0 - 400 % of the clip's volume); it shows as an orange (louder) or blue (quieter) bar on the clip. " +
            "Splitting a clip keeps the parts with their halves. The preview plays the loudest part at full and the rest lower; the export has the real levels.", "Editor"),

        new("Compress a video",
            "Tools > Video editor > Compress (next to Export). Pick Normal (smaller file, same length), Medium (smaller and sped up, so shorter) or Extreme (tiny file, 480p, sped up a lot). " +
            "'Faster by' can be changed, and the window shows the new length. With nothing loaded it asks for the video first. " +
            "To keep a part sharp, select the clip > Adjust > Keep quality and pick the level and the stretch (green line): that part stays high quality, at the cost of a bigger file.", "Editor"),

        new("Code mode: tidy C# and Luau",
            "Tools > Code mode. Ctrl + Alt + K turns on live help: pressing Enter adds the missing ';' (C#) or 'then' / 'do' (Luau). " +
            "Ctrl + Alt + F formats the code you selected (everything when nothing is). Pick the language and indent on the page.", "Code"),

        new("Sticky notes",
            "Tools > Sticky notes, or Ctrl + Alt + N anywhere. Type in the note and drop files, videos or pictures on it as references. " +
            "Click a reference to open it, drag it out to use it elsewhere. Double-click the title to fold it. Ctrl + Alt + Shift + N hides / shows all.", "Sticky"),

        new("Dictation (demo)",
            "Tools > Dictation. Ctrl + Alt + D starts listening to your microphone, press it again to stop. What you say is typed into the window in front. " +
            "Say \"comma\", \"period\", \"new line\" for punctuation. Choose the language on the page.", "Dictation"),

        new("Disable Caps Lock",
            "Setup > Disable Caps Lock. While it is on the Caps Lock key does nothing in any program, so you never type IN CAPITALS by accident. " +
            "If Caps Lock is on when you turn it on, it is switched off once. It stays on after a restart; turn it off in the same row to get the key back.", "Setup"),

        new("Change the shortcuts",
            "Setup > Shortcuts lists every shortcut, including the new ones. Click a row and press the keys you want.", "Shortcuts")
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
