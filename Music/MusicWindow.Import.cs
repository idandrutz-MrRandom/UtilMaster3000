using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// UTILMUSIC - ADDING WITHOUT ANY STEPS
// While the window is open, copying songs (Ctrl + A, Ctrl + C in Spotify) or a playlist link adds them at once: no dialog,
// no button. The same copy is not added twice. A single copied song is left alone unless pasted (Ctrl + V).
// ======================================================

internal sealed partial class MusicWindow
{
    private readonly CancellationTokenSource importing = new();
    private bool busyImporting;
    private string? importNote;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowMotion.Allow(this, Theme.AnimationScale < 30);
        Native.AddClipboardFormatListener(Handle);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        Native.RemoveClipboardFormatListener(Handle);
        base.OnHandleDestroyed(e);
    }

    private static string Copied()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return "";          // another program holds the clipboard this instant
        }
    }

    // Takes what is on the clipboard if it is Spotify's; false when it is not (or was added before).
    private bool TakeCopied(bool pasted)
    {
        string text = Copied();

        if (busyImporting || !MusicSources.IsFromSpotify(text) || (!pasted && !library.Settings.AddOnCopy))
            return false;

        bool link = MusicSources.IsSpotifyList(text);
        List<string> ids = link ? new() : MusicSources.TrackIds(text);

        if (!link && ids.Count < 2 && !pasted)
            return false;

        // A link added before: that playlist is shown and brought up to date.
        string mark = link ? text.Split('?')[0] : "";
        SongList? have = link ? library.Lists.FirstOrDefault(l => l.Link == mark) : null;

        if (have != null)
        {
            lists.Selected = have;
            dirty = 1;
            SyncLinks(only: have);
            return true;
        }

        Import(text, ids, mark);
        return true;
    }

    private async void Import(string text, List<string> ids, string mark)
    {
        busyImporting = true;
        Note(ids.Count > 0 ? $"Reading {ids.Count} songs..." : "Reading the playlist...");

        try
        {
            string name = "Playlist " + (library.Lists.Count + 1);
            List<WantedSong> songsFound;
            int missed = 0;

            if (ids.Count > 0)
            {
                // Only songs not seen before have to be read.
                Dictionary<string, WantedSong> known = library.Known();
                List<string> unknown = ids.Where(id => !known.ContainsKey(id)).Distinct().ToList();
                (List<WantedSong> read, missed) = await MusicSources.TracksAsync(unknown, done => Note($"Reading songs: {done} of {unknown.Count}"), importing.Token);

                foreach (WantedSong w in read)
                    known[w.Id] = w;

                songsFound = ids.Where(known.ContainsKey).Select(id => known[id]).ToList();
            }
            else
            {
                (name, songsFound) = await MusicSources.SpotifyAsync(text, importing.Token);
            }

            if (IsDisposed || songsFound.Count == 0)
            {
                Note(songsFound.Count == 0 ? "No songs could be read" : null);
                return;
            }

            // A newer copy of a playlist that is here already updates it.
            (SongList? target, bool whole) = ids.Count > 0 ? library.Matching(songsFound) : (null, false);

            if (target != null)
            {
                (int added, int removed) = library.Update(target, songsFound, whole && missed == 0);
                lists.Selected = target;
                Note(added == 0 && removed == 0 ? "Already up to date" : $"{target.Name}: {added} new, {removed} taken off");
                return;
            }

            lists.Selected = library.Add(name, songsFound, mark);
            Note(missed > 0 ? $"{missed} songs could not be read" : ids.Count == 0 && songsFound.Count >= 100
                ? "First 100 only: Ctrl+A, Ctrl+C in Spotify for all" : null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Net.Http.HttpRequestException or OperationCanceledException)
        {
            Note(ex is OperationCanceledException ? null : ex.Message);
        }
        finally
        {
            busyImporting = false;
            dirty = 1;
        }
    }

    // Playlists that were added by link are read again: new songs are added and saved by themselves.
    private async void SyncLinks(SongList? only = null)
    {
        List<SongList> linked = library.Lists.Where(l => (only == null || l == only) && MusicSources.IsSpotifyList(l.Link)).ToList();

        if (busyImporting || linked.Count == 0)
        {
            if (only == null && linked.Count == 0)
                Note("No playlists added by link yet");

            return;
        }

        busyImporting = true;
        int added = 0, removed = 0, failed = 0;
        Note("Syncing...");

        try
        {
            foreach (SongList list in linked)
            {
                try
                {
                    (_, List<WantedSong> found) = await MusicSources.SpotifyAsync(list.Link, importing.Token);

                    // At 100 the page may have cut the list short: nothing is taken off then.
                    (int a, int r) = library.Update(list, found, removeMissing: found.Count < 100);
                    added += a;
                    removed += r;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.Net.Http.HttpRequestException)
                {
                    failed++;
                }
            }

            Note(failed > 0 ? $"{failed} could not be synced" : added + removed > 0 ? $"Synced: {added} new, {removed} taken off" : null);
        }
        catch (OperationCanceledException)
        {
            Note(null);
        }
        finally
        {
            busyImporting = false;
            dirty = 1;
        }
    }

    // A line in the top bar instead of a pop-up; it goes with the next change unless it is news.
    private void Note(string? text)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => Note(text)));
            return;
        }

        importNote = text;
        dirty = 1;
    }

    private void Rename(SongList list)
    {
        if (TubePrompt.Ask(this, "Rename playlist", "Name", list.Name) is string name && name.Trim().Length > 0)
        {
            list.Name = name.Trim();
            library.Save();
            dirty = 1;
        }
    }
}
