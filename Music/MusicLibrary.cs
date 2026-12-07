using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace UtilMaster3000;

// ======================================================
// UTILMUSIC - THE SONGS AND THEIR SAVING
// Playlists are kept in music\library.json; a background worker takes one waiting song after another: finds it on YouTube,
// saves its sound and flags what does not quite match. Nothing here is ever deleted automatically.
//   MusicLibrary.Instance.Add("Name", songs);   MusicLibrary.Instance.Changed += ...;
// ======================================================

internal enum SongState { Waiting, Searching, Saving, Ready, Check, NotFound, Failed }

internal sealed class Song
{
    public string Title { get; set; } = "";
    public string Artists { get; set; } = "";
    public int Seconds { get; set; }
    public SongState State { get; set; }
    public string VideoId { get; set; } = "";
    public string MatchTitle { get; set; } = "";
    public string Note { get; set; } = "";          // why it is flagged, or what went wrong
    public string File { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public int Percent { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool Playable => File.Length > 0 && System.IO.File.Exists(File);

    public string SpotifyId { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore] public WantedSong Wanted => new(Title, Artists, Seconds, SpotifyId);

    /// <summary>True when a list names this very song (Spotify's id, or else the same title and artists).</summary>
    public bool Is(WantedSong w) => (w.Id.Length > 0 && w.Id == SpotifyId) ||
        (Title.Equals(w.Title, StringComparison.OrdinalIgnoreCase) && Artists.Equals(w.Artists, StringComparison.OrdinalIgnoreCase));
}

internal sealed class SongList
{
    public string Name { get; set; } = "";
    public string Link { get; set; } = "";
    public List<Song> Songs { get; set; } = new();
}

internal sealed class MusicSettings
{
    public string Folder { get; set; } = "";
    public int AllowedSeconds { get; set; } = 7;      // length difference before a match is flagged
    public bool SaveDoubtful { get; set; } = true;    // save flagged matches too (they stay flagged)
    public bool PlayWhenClosed { get; set; } = true;
    public bool Covers { get; set; } = true;
    public bool Compact { get; set; }
    public bool Shuffle { get; set; }
    public int Repeat { get; set; } = 1;              // 0 off, 1 the list, 2 the song
    public int Volume { get; set; } = 80;
    public bool MediaKeys { get; set; } = true;
    public bool SyncOnOpen { get; set; } = true;      // playlists added by link are checked when the window opens
    public bool AddOnCopy { get; set; } = true;       // songs copied in Spotify are added while the window is open
}

internal sealed class MusicData
{
    public MusicSettings Settings { get; set; } = new();
    public List<SongList> Lists { get; set; } = new();
}

internal sealed class MusicLibrary
{
    public static string DataFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "music");

    private static MusicLibrary? instance;
    public static MusicLibrary Instance => instance ??= new MusicLibrary();

    private readonly object gate = new();
    private readonly MusicData data = new();
    private bool working;
    private CancellationTokenSource stop = new();

    /// <summary>Raised (on any thread) when songs, their state or the lists changed.</summary>
    public event Action? Changed;

    public MusicSettings Settings => data.Settings;
    public bool Paused { get; private set; }

    public string Folder => Settings.Folder.Length > 0 ? Settings.Folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "UtilMaster3000");

    private static string FilePath => Path.Combine(DataFolder, "library.json");

    private MusicLibrary()
    {
        try
        {
            if (File.Exists(FilePath))
                data = JsonSerializer.Deserialize<MusicData>(File.ReadAllText(FilePath)) ?? new MusicData();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged file: set aside, not overwritten.
            try { File.Copy(FilePath, FilePath + ".broken", true); } catch (IOException) { }
        }

        foreach (Song s in data.Lists.SelectMany(l => l.Songs))
        {
            if (s.State is SongState.Searching or SongState.Saving)
                s.State = SongState.Waiting;
        }
    }

    public List<SongList> Lists
    {
        get { lock (gate) return data.Lists.ToList(); }
    }

    public List<Song> Songs(SongList list)
    {
        lock (gate) return list.Songs.ToList();
    }

    public void Save()
    {
        try
        {
            string json;

            lock (gate)
                json = JsonSerializer.Serialize(data);

            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(FilePath + ".tmp", json);
            File.Move(FilePath + ".tmp", FilePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tried again at the next change.
        }
    }

    private void Touched()
    {
        Save();
        Changed?.Invoke();
    }

    public SongList Add(string name, IEnumerable<WantedSong> songs, string link = "")
    {
        SongList list = new() { Name = name.Trim().Length > 0 ? name.Trim() : "Playlist", Link = link.Split('?')[0] };

        lock (gate)
        {
            foreach (WantedSong w in songs)
                list.Songs.Add(NewSong(w));

            data.Lists.Add(list);
        }

        Touched();
        Work();
        return list;
    }

    // A song already saved for another list is simply used again.
    private Song NewSong(WantedSong w)
    {
        Song? have = data.Lists.SelectMany(l => l.Songs).FirstOrDefault(s => s.Playable && s.State == SongState.Ready && s.Is(w));

        return new Song
        {
            Title = w.Title, Artists = w.Artists, Seconds = w.Seconds, SpotifyId = w.Id,
            State = have != null ? SongState.Ready : SongState.Waiting,
            File = have?.File ?? "", VideoId = have?.VideoId ?? "", MatchTitle = have?.MatchTitle ?? ""
        };
    }

    /// <summary>Songs already known by their Spotify id (their pages need not be read again).</summary>
    public Dictionary<string, WantedSong> Known()
    {
        lock (gate)
            return data.Lists.SelectMany(l => l.Songs).Where(s => s.SpotifyId.Length > 0).GroupBy(s => s.SpotifyId).ToDictionary(g => g.Key, g => g.First().Wanted);
    }

    /// <summary>The playlist these songs are a newer copy of: at least half of it (and two songs) is among them.
    /// Whole says that nearly all of it is, so what is missing really was taken out.</summary>
    public (SongList? List, bool Whole) Matching(IReadOnlyList<WantedSong> wanted)
    {
        lock (gate)
        {
            (SongList? List, int Shared) best = (null, 0);

            foreach (SongList l in data.Lists)
            {
                int shared = l.Songs.Count(s => wanted.Any(s.Is));

                if (shared >= 2 && shared * 2 >= l.Songs.Count && shared > best.Shared)
                    best = (l, shared);
            }

            return (best.List, best.List != null && best.Shared * 5 >= best.List.Songs.Count * 4);
        }
    }

    /// <summary>Brings a playlist up to date: new songs are added (and saved), known ones keep their match and flags. With
    /// removeMissing, songs no longer named are taken off the list (their files stay) and the order follows.</summary>
    public (int Added, int Removed) Update(SongList list, IReadOnlyList<WantedSong> wanted, bool removeMissing)
    {
        int added = 0, removed = 0;

        lock (gate)
        {
            List<Song> left = list.Songs.ToList(), next = new();

            foreach (WantedSong w in wanted)
            {
                Song? same = left.FirstOrDefault(s => s.Is(w));

                if (same != null)
                {
                    left.Remove(same);

                    if (same.SpotifyId.Length == 0)
                        same.SpotifyId = w.Id;

                    next.Add(same);
                }
                else if (!next.Any(s => s.Is(w)))
                {
                    next.Add(NewSong(w));
                    added++;
                }
            }

            // Songs typed in or from a file have no Spotify id: a Spotify copy never removes those.
            List<Song> keep = removeMissing ? left.Where(s => s.SpotifyId.Length == 0).ToList() : left;
            removed = left.Count - keep.Count;
            list.Songs = removeMissing ? next.Concat(keep).ToList() : list.Songs.Concat(next.Where(s => !list.Songs.Contains(s))).ToList();
        }

        if (added > 0 || removed > 0)
        {
            Touched();
            Work();
        }
        else
        {
            Save();
        }

        return (added, removed);
    }

    public void Remove(SongList list)
    {
        lock (gate) data.Lists.Remove(list);
        Touched();
    }

    public void Remove(SongList list, Song song)
    {
        lock (gate) list.Songs.Remove(song);
        Touched();
    }

    /// <summary>The match is fine: the flag goes.</summary>
    public void Accept(Song song)
    {
        song.State = song.Playable ? SongState.Ready : SongState.Waiting;
        song.Note = "";
        Touched();
        Work();
    }

    public void Again(Song song)
    {
        song.State = SongState.Waiting;
        song.VideoId = song.File = song.Note = "";
        Touched();
        Work();
    }

    /// <summary>The user picked the video (or a file of their own) for the song.</summary>
    public void Choose(Song song, VideoInfo video)
    {
        song.VideoId = video.Id;
        song.MatchTitle = video.Title;
        song.File = song.Note = "";
        song.State = SongState.Waiting;
        Touched();
        Work();
    }

    public void UseFile(Song song, string file)
    {
        song.File = file;
        song.VideoId = song.Note = "";
        song.MatchTitle = Path.GetFileName(file);
        song.State = SongState.Ready;
        Touched();
    }

    public void SetPaused(bool paused)
    {
        Paused = paused;

        if (paused)
        {
            stop.Cancel();
            stop = new CancellationTokenSource();
        }
        else
        {
            Work();
        }

        Changed?.Invoke();
    }

    // ---- the worker ----

    public void Work()
    {
        lock (gate)
        {
            if (working || Paused || !YtDlp.IsInstalled)
                return;

            working = true;
        }

        Task.Run(async () =>
        {
            try
            {
                while (!Paused)
                {
                    Song? next;

                    lock (gate)
                        next = data.Lists.SelectMany(l => l.Songs).FirstOrDefault(s => s.State == SongState.Waiting);

                    if (next == null)
                        break;

                    await One(next, stop.Token);
                    Touched();
                }
            }
            finally
            {
                lock (gate)
                    working = false;
            }
        });
    }

    private async Task One(Song song, CancellationToken ct)
    {
        try
        {
            string doubt = "";

            if (song.VideoId.Length == 0)
            {
                song.State = SongState.Searching;
                Changed?.Invoke();

                List<Fit> fits = MusicSources.Rank(song.Wanted, await YtDlp.SearchAsync(MusicSources.Query(song.Wanted), 8, false, ct), Settings.AllowedSeconds);

                if (fits.Count == 0 || !fits[0].Possible)
                {
                    song.State = SongState.NotFound;
                    song.Note = "Nothing on YouTube looks like this song";
                    return;
                }

                song.VideoId = fits[0].Video.Id;
                song.MatchTitle = fits[0].Video.Title;
                doubt = fits[0].Doubt;

                if (doubt.Length > 0 && !Settings.SaveDoubtful)
                {
                    song.State = SongState.Check;
                    song.Note = doubt;
                    return;
                }
            }

            song.State = SongState.Saving;
            song.Percent = 0;
            Changed?.Invoke();

            song.File = await DownloadAsync(song, ct);
            song.State = doubt.Length > 0 ? SongState.Check : SongState.Ready;
            song.Note = doubt;
        }
        catch (OperationCanceledException)
        {
            song.State = SongState.Waiting;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            song.State = SongState.Failed;
            song.Note = ex.Message;
        }
    }

    private async Task<string> DownloadAsync(Song song, CancellationToken ct)
    {
        string folder = Folder;
        Directory.CreateDirectory(folder);

        string? Found() => Directory.GetFiles(folder).FirstOrDefault(f => f.Contains("[" + song.VideoId + "]") && (f.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)));

        if (Found() is string already)
            return already;

        List<string> args = new()
        {
            "--no-playlist", "--no-warnings", "--no-mtime", "--newline", "--retries", "5",
            "-f", "bestaudio[ext=m4a]/bestaudio[acodec^=mp4a]/best[ext=mp4]",
            "--progress-template", "download:UM|%(progress._percent_str)s"
        };

        args.AddRange(YtDlp.OutputName(folder));

        int limit = NetworkLimiter.DownloadLimitKb(0);

        if (limit > 0)
            args.AddRange(new[] { "-r", limit + "K" });

        args.Add("https://www.youtube.com/watch?v=" + song.VideoId);

        ProcResult r = await YtDlp.RunAsync(args, ct, line =>
        {
            int bar = line.IndexOf("UM|", StringComparison.Ordinal);

            if (bar >= 0 && double.TryParse(line[(bar + 3)..].Trim().TrimEnd('%'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double p) &&
                (int)p / 5 != song.Percent / 5)
            {
                song.Percent = (int)p;
                Changed?.Invoke();
            }
        }, captureStdout: false);

        return Found() ?? throw new InvalidOperationException(r.Stderr.Split('\n').LastOrDefault(l => l.Contains("ERROR"))?.Trim() ?? "The download failed.");
    }
}
