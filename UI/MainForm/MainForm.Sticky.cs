using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// STICKY NOTES  (Tools > Sticky notes, shortcuts in Setup > Shortcuts)
// Floating notes with text and file references. The windows are in UI/StickyNotes.cs;
// this part opens them again at start, makes new ones, and has the page that lists them.
// ======================================================

public sealed partial class MainForm
{
    private List<StickyData>? stickyData;
    private readonly Dictionary<string, StickyNoteForm> stickyForms = new();
    private bool stickiesShown = true;

    private List<StickyData> Stickies => stickyData ??= StickyStore.Load();

    // At start: every note that was open when the app closed comes back where it was.
    private void RestoreStickyNotes()
    {
        foreach (StickyData data in Stickies.Where(s => !s.Hidden).ToList())
            ShowSticky(data, focus: false);
    }

    // The notes' font and size from the settings (the menu's own font when that is chosen).
    private void SyncStickyStyle(bool restyle)
    {
        StickyStyle.FontSize = settings.StickyFontSize;
        StickyStyle.Family = settings.StickyMenuFont ? settings.MenuFontFamily : "";

        if (!restyle)
            return;

        foreach (StickyNoteForm form in stickyForms.Values.Where(f => !f.IsDisposed))
            form.ApplyStyle();
    }

    private StickyNoteForm ShowSticky(StickyData data, bool focus)
    {
        SyncStickyStyle(false);

        if (!stickyForms.TryGetValue(data.Id, out StickyNoteForm? form) || form.IsDisposed)
        {
            form = new StickyNoteForm(data, settings.StickyOpacityPercent);
            form.OpenRequested += OpenStickyFile;
            form.Changed += SaveStickies;
            form.DeleteRequested += DeleteSticky;
            form.NewRequested += _ => NewStickyNote();
            stickyForms[data.Id] = form;
        }

        data.Hidden = false;

        if (!form.Visible)
            form.Show();

        if (focus)
            form.FocusText();

        return form;
    }

    private void SaveStickies()
    {
        if (stickyData != null)
            StickyStore.Save(stickyData);
    }

    private void NewStickyNote()
    {
        // A note typed into right after the shortcut: the launcher is not in the way.
        if (Visible)
            HideToTray();

        StickyData data = new() { Color = settings.StickyDefaultColor };
        Stickies.Add(data);
        stickiesShown = true;
        ShowSticky(data, focus: true);
        SaveStickies();

        if (currentPage == "Sticky")
            RefreshPage();
    }

    // Shortcut: hide every note, or bring them all back.
    private void ToggleStickyNotes()
    {
        if (Stickies.Count == 0)
        {
            NewStickyNote();
            return;
        }

        bool anyVisible = stickyForms.Values.Any(f => !f.IsDisposed && f.Visible);

        if (anyVisible)
        {
            foreach (StickyNoteForm form in stickyForms.Values.Where(f => !f.IsDisposed))
                form.Hide();

            stickiesShown = false;
            Toast("Sticky notes hidden", OffColor);
            return;
        }

        foreach (StickyData data in Stickies)
            ShowSticky(data, focus: false);

        stickiesShown = true;
        Toast("Sticky notes shown", OnColor);
    }

    private void DeleteSticky(StickyNoteForm form)
    {
        StickyData data = form.Data;

        if ((data.Text.Trim().Length > 0 || data.Files.Count > 0) &&
            MessageBox.Show("Delete this note? Its text and file list are removed (the files themselves are not).",
                "Delete note", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        stickyForms.Remove(data.Id);
        Stickies.Remove(data);
        form.Close();
        form.Dispose();
        SaveStickies();

        if (currentPage == "Sticky")
            RefreshPage();
    }

    // A video in a note plays in the built-in player, anything else opens as usual.
    private void OpenStickyFile(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            Toast("That file is gone: " + Path.GetFileName(path), OffColor);
            return;
        }

        if (settings.VideosInPlayer && LocalMedia.IsVideoFile(path))
            VideoPlayerForm.OpenFiles(new[] { path });
        else
            OpenTarget(path);
    }

    private static string StickyTitle(StickyData data)
    {
        string first = data.Text.Split('\n', 2)[0].Trim();
        return first.Length > 0 ? Trunc(first, 34) : "(empty note)";
    }

    private List<MenuEntry> BuildStickyPage()
    {
        List<MenuEntry> list = new()
        {
            new MenuEntry(0, "", "New sticky note",
                run: NewStickyNote,
                expandText: "New sticky note" + NL +
                    "A small note that floats on top of everything. Type in it, drop files or videos on it as references, " +
                    "drag it by its title, resize it from its edges." + NL +
                    $"Shortcut: {KeyLabel("sticky-new")}."),

            new MenuEntry(0, "", stickiesShown ? "Hide all notes" : "Show all notes",
                run: () =>
                {
                    ToggleStickyNotes();
                    RefreshPage();
                },
                expandText: $"Shortcut: {KeyLabel("sticky-show")}."),

            CaptureCycle("", "See-through", new[] { 100, 90, 80, 70, 60 },
                () => settings.StickyOpacityPercent, v =>
                {
                    settings.StickyOpacityPercent = v;

                    foreach (StickyNoteForm form in stickyForms.Values.Where(f => !f.IsDisposed))
                        form.SetOpacityPercent(v);
                },
                v => v == 100 ? "solid" : v + "%",
                "How see-through the notes are (so you can read what is behind them)."),

            CaptureCycle("", "New notes start as", Enumerable.Range(0, StickyPaper.Names.Length).ToArray(),
                () => Math.Clamp(settings.StickyDefaultColor, 0, StickyPaper.Names.Length - 1),
                v => settings.StickyDefaultColor = v,
                v => StickyPaper.Names[v],
                "The colour a new note gets. \"Menu theme\" follows your menu's colours (and changes with them). " +
                "Each note can still be recoloured with the palette button on its title."),

            CaptureCycle("", "Text size", new[] { 9, 10, 11, 12, 14, 16, 18, 20 },
                () => settings.StickyFontSize,
                v =>
                {
                    settings.StickyFontSize = v;
                    SyncStickyStyle(true);
                },
                v => v + " pt",
                "The size of the text in every note."),

            CaptureCycle("", "Font", new[] { true, false },
                () => settings.StickyMenuFont,
                v =>
                {
                    settings.StickyMenuFont = v;
                    SyncStickyStyle(true);
                },
                v => v ? "the menu's font" : "Segoe UI",
                "The menu's own font (Style > Font), or the plain Windows font.")
        };

        foreach (StickyData data in Stickies)
        {
            StickyData note = data;
            bool open = stickyForms.TryGetValue(note.Id, out StickyNoteForm? form) && !form.IsDisposed && form.Visible;
            string files = note.Files.Count > 0 ? $"  ({note.Files.Count} file{(note.Files.Count == 1 ? "" : "s")})" : "";

            list.Add(new MenuEntry(0, "", (open ? "" : "· ") + StickyTitle(note) + files,
                run: () =>
                {
                    HideToTray();
                    ShowSticky(note, focus: true);
                },
                runAlt: () =>
                {
                    if (stickyForms.TryGetValue(note.Id, out StickyNoteForm? f) && !f.IsDisposed)
                    {
                        DeleteSticky(f);
                        return;
                    }

                    ShowSticky(note, focus: false);
                    DeleteSticky(stickyForms[note.Id]);
                },
                expandText: StickyTitle(note) + NL + Trunc(note.Text.Trim(), 240) + NL +
                    "Click = bring it to the front, right-click = delete it."));
        }

        if (Stickies.Count == 0)
            list.Add(Info("No notes yet. " + KeyLabel("sticky-new") + " makes one anywhere."));

        list.Add(BackEntry());

        return Renumber(list);
    }
}
