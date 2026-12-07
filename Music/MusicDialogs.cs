using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// UTILMUSIC - ITS POP-UPS: add a playlist, pick the right video for a song, settings.
// ======================================================

internal sealed class MusicAddWindow : MenuWindow
{
    public List<WantedSong> Songs { get; private set; } = new();
    public string ListName { get; private set; } = "";
    public string Link { get; private set; } = "";

    public MusicAddWindow() : base("Add a playlist", new Size(560, 460))
    {
        Rows.Hint("Easiest: in Spotify open the playlist, press Ctrl + A then Ctrl + C, and it is filled in here. Or paste a public playlist link, or lines \"Artist - Title\". Only names are read from Spotify; the sound is matched on YouTube.", 74);
        TextBox text = new() { MaxLength = int.MaxValue, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Height = 190, BorderStyle = BorderStyle.FixedSingle, BackColor = MenuSkin.Back, ForeColor = MenuSkin.Strong };
        Rows.Wide(text, 200);
        TextBox name = Rows.Field("Name", "", _ => { });
        Label note = Rows.Note("");
        CancellationTokenSource cts = new();
        FormClosed += (_, _) => cts.Cancel();

        // What was just copied in Spotify is already filled in.
        string copied = Clipboard.ContainsText() ? Clipboard.GetText() : "";

        if (MusicSources.IsFromSpotify(copied))
        {
            text.Text = copied.Replace("\r", "").Replace("\n", "\r\n").Trim();
            int count = MusicSources.TrackIds(copied).Count;
            note.Text = count > 0 ? $"{count} songs copied from Spotify: press Add." : "A playlist link is copied: press Add.";
        }

        bool reading = false;

        void Done(string title, List<WantedSong> songs, string link)
        {
            if (songs.Count == 0)
            {
                note.Text = "No songs found in that.";
                return;
            }

            Songs = songs;
            ListName = name.Text.Trim().Length > 0 ? name.Text : title;
            Link = link;
            DialogResult = DialogResult.OK;
        }

        async void Add()
        {
            string given = text.Text.Trim();

            if (reading)
                return;

            List<string> ids = MusicSources.IsSpotifyList(given) ? new() : MusicSources.TrackIds(given);

            if (ids.Count > 0)
            {
                reading = true;
                note.Text = $"Reading {ids.Count} songs...";

                try
                {
                    (List<WantedSong> found, int missed) = await MusicSources.TracksAsync(ids, done =>
                    {
                        if (IsHandleCreated && !IsDisposed)
                            BeginInvoke(new Action(() => note.Text = $"Reading songs: {done} of {ids.Count}"));
                    }, cts.Token);

                    if (IsDisposed)
                        return;

                    if (missed > 0 && found.Count > 0)
                        MessageBox.Show(this, $"{missed} of {ids.Count} songs could not be read and are left out.", "UtilMusic");

                    Done("Playlist", found, "");
                }
                catch (OperationCanceledException)
                {
                    // Closed meanwhile.
                }
                finally
                {
                    reading = false;
                }

                return;
            }

            if (!MusicSources.IsSpotifyList(given))
            {
                Done("Playlist", MusicSources.FromText(given), "");
                return;
            }

            note.Text = "Reading the list...";

            try
            {
                (string title, List<WantedSong> songs) = await MusicSources.SpotifyAsync(given, cts.Token);

                // The public page stops at about a hundred.
                if (songs.Count >= 100)
                    MessageBox.Show(this, "Spotify's public page shows only the first 100 songs. For all of them: open the playlist in Spotify, press Ctrl + A then Ctrl + C, and add it again.", "UtilMusic");

                Done(title, songs, given);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Net.Http.HttpRequestException or OperationCanceledException)
            {
                if (!IsDisposed)
                    note.Text = ex.Message;
            }
        }

        Place(Rows.Table);
        Footer(new[]
        {
            Primary("Add", Add),
            Secondary("From a file...", () =>
            {
                using OpenFileDialog pick = new() { Title = "A CSV export or a text file of songs", Filter = "CSV or text|*.csv;*.txt|All files|*.*" };

                if (pick.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        Done(Path.GetFileNameWithoutExtension(pick.FileName), MusicSources.FromText(File.ReadAllText(pick.FileName)), "");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        note.Text = ex.Message;
                    }
                }
            }),
            Secondary("Cancel", Close)
        }, rightToLeft: true);
    }
}

internal sealed class MusicMatchWindow : MenuWindow
{
    public VideoInfo? Chosen { get; private set; }

    public MusicMatchWindow(Song song) : base("Which one is it?", new Size(640, 520))
    {
        Rows.Hint($"{song.Title}  —  {song.Artists}" + (song.Seconds > 0 ? $"  ({TimeSpan.FromSeconds(song.Seconds):m\\:ss})" : ""), 28);
        Label note = Rows.Note("Searching YouTube...");
        CancellationTokenSource cts = new();
        FormClosed += (_, _) => cts.Cancel();
        Place(Rows.Table);
        Footer(new[] { Secondary("Cancel", Close), Secondary("Use a file of mine...", () => DialogResult = DialogResult.Retry) }, rightToLeft: true);

        Shown += async (_, _) =>
        {
            try
            {
                List<Fit> fits = MusicSources.Rank(song.Wanted, await YtDlp.SearchAsync(MusicSources.Query(song.Wanted), 8, false, cts.Token), MusicLibrary.Instance.Settings.AllowedSeconds);

                if (IsDisposed)
                    return;

                note.Text = fits.Count == 0 ? "Nothing found." : "The best first. Anything doubtful says why.";

                foreach (Fit fit in fits)
                {
                    VideoInfo v = fit.Video;
                    string text = $"{v.Title}\n{v.Channel}  ·  {TimeSpan.FromSeconds(Math.Max(0, v.Duration)):m\\:ss}" + (fit.Doubt.Length > 0 ? $"  ·  {fit.Doubt}" : "  ·  matches");
                    MenuButton pick = Secondary(text, () => { Chosen = v; DialogResult = DialogResult.OK; });
                    pick.Height = 48;
                    Rows.Wide(pick, 52);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
            {
                if (!IsDisposed)
                    note.Text = ex.Message;
            }
        };
    }
}

internal sealed class MusicSettingsWindow : MenuWindow
{
    public MusicSettingsWindow(MusicSettings look, Action changed) : base("UtilMusic settings", new Size(520, 420))
    {
        FolderPick folder = Rows.Folder("Save songs in", MusicLibrary.Instance.Folder, "Where the songs are saved");
        FormClosing += (_, _) => { look.Folder = folder.Path; changed(); };
        Rows.Slider("Flag when off by", 3, 40, look.AllowedSeconds, v => look.AllowedSeconds = v, v => v + " seconds", changed);
        Rows.Toggle("Doubtful", "Save flagged matches too (they stay flagged)", look.SaveDoubtful, on => { look.SaveDoubtful = on; changed(); });
        Rows.Toggle("Closing", "Keep playing when the window is closed", look.PlayWhenClosed, on => { look.PlayWhenClosed = on; changed(); });
        Rows.Toggle("Sync", "Check linked playlists when the window opens", look.SyncOnOpen, on => { look.SyncOnOpen = on; changed(); });
        Rows.Toggle("Copy to add", "Add what you copy in Spotify, by itself", look.AddOnCopy, on => { look.AddOnCopy = on; changed(); });
        Rows.Toggle("Media keys", "The keyboard's keys work this player", look.MediaKeys, on => { look.MediaKeys = on; changed(); });
        Rows.Toggle("Covers", "Show a picture beside each song", look.Covers, on => { look.Covers = on; changed(); });
        Rows.Toggle("Compact", "One line a song", look.Compact, on => { look.Compact = on; changed(); });
        Rows.Hint("Colours and font follow UtilTube's look.", 28);
        Place(Rows.Table);
        Footer(new[] { Primary("Done", Close) }, rightToLeft: true);
    }
}
