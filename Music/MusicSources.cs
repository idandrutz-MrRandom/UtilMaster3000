using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace UtilMaster3000;

// ======================================================
// UTILMUSIC - WHERE A SONG LIST COMES FROM, AND WHICH VIDEO IS THAT SONG
// A list: a public Spotify playlist or album link (its names, artists and lengths only - no Spotify audio), an exported CSV
// file, or typed lines "Artist - Title". A match: the YouTube result that fits best; anything doubtful is said why.
// ======================================================

/// <summary>A song as a list names it. Seconds 0 = not known.</summary>
internal sealed record WantedSong(string Title, string Artists, int Seconds, string Id = "");     // Id: Spotify's, when it gave one

/// <summary>How a video fits a song: the score, what is doubtful about it (empty = a good match), or not that song at all.</summary>
internal sealed record Fit(VideoInfo Video, double Score, string Doubt, bool Possible);

internal static class MusicSources
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public static bool IsSpotifyList(string text) => Regex.IsMatch(text.Trim(), @"^(https://open\.spotify\.com/\S*(playlist|album)/|spotify:(playlist|album):)[A-Za-z0-9]+");

    /// <summary>The song links in a text: what copying songs in the Spotify app gives, one a line.</summary>
    public static List<string> TrackIds(string text) =>
        Regex.Matches(text, @"(?:open\.spotify\.com/(?:intl-[a-z-]+/)?track/|spotify:track:)([A-Za-z0-9]{22})").Select(m => m.Groups[1].Value).ToList();

    /// <summary>True when a text is something Spotify gave: a list link or song links.</summary>
    public static bool IsFromSpotify(string text) => IsSpotifyList(text) || TrackIds(text).Count > 0;

    /// <summary>The names, artists and lengths of copied songs, four pages at a time, in the order given. Missed = not readable.</summary>
    public static async Task<(List<WantedSong> Songs, int Missed)> TracksAsync(List<string> ids, Action<int> read, CancellationToken ct)
    {
        WantedSong?[] found = new WantedSong?[ids.Count];
        using SemaphoreSlim few = new(4);
        int done = 0;

        await Task.WhenAll(ids.Select(async (id, i) =>
        {
            await few.WaitAsync(ct);

            try
            {
                // Asked too quickly Spotify refuses for a moment: tried again, a little later each time.
                for (int attempt = 0; attempt < 3 && found[i] == null; attempt++)
                {
                    if (attempt > 0)
                        await Task.Delay(1500 * attempt, ct);

                    try
                    {
                        using HttpRequestMessage request = new(HttpMethod.Get, "https://open.spotify.com/embed/track/" + id);
                        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");

                        using HttpResponseMessage response = await Http.SendAsync(request, ct);
                        found[i] = ReadTrack(await response.Content.ReadAsStringAsync(ct)) is WantedSong read_ ? read_ with { Id = id } : null;
                    }
                    catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
                    {
                        // Tried again.
                    }
                }
            }
            finally
            {
                few.Release();
                read(Interlocked.Increment(ref done));
            }
        }));

        List<WantedSong> songs = found.OfType<WantedSong>().ToList();
        return (songs, ids.Count - songs.Count);
    }

    internal static WantedSong? ReadTrack(string html)
    {
        Match block = Regex.Match(html, "<script id=\"__NEXT_DATA__\"[^>]*>(.*?)</script>", RegexOptions.Singleline);

        try
        {
            if (!block.Success)
                return null;

            using JsonDocument doc = JsonDocument.Parse(block.Groups[1].Value);
            JsonElement e = doc.RootElement.GetProperty("props").GetProperty("pageProps").GetProperty("state").GetProperty("data").GetProperty("entity");
            string title = e.GetProperty("name").GetString() ?? "";
            string artists = string.Join(", ", e.GetProperty("artists").EnumerateArray().Select(a => a.GetProperty("name").GetString()));

            return title.Length == 0 ? null : new WantedSong(title, artists, e.TryGetProperty("duration", out JsonElement d) && d.TryGetInt32(out int ms) ? ms / 1000 : 0);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The name and songs of a public Spotify playlist or album (the page shows at most about 100).</summary>
    public static async Task<(string Name, List<WantedSong> Songs)> SpotifyAsync(string link, CancellationToken ct)
    {
        Match id = Regex.Match(link, @"(playlist|album)[/:]([A-Za-z0-9]+)");

        if (!id.Success)
            throw new InvalidOperationException("That is not a Spotify playlist or album link.");

        using HttpRequestMessage request = new(HttpMethod.Get, $"https://open.spotify.com/embed/{id.Groups[1].Value}/{id.Groups[2].Value}");
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");

        using HttpResponseMessage response = await Http.SendAsync(request, ct);
        return ReadEmbed(await response.Content.ReadAsStringAsync(ct));
    }

    internal static (string Name, List<WantedSong> Songs) ReadEmbed(string html)
    {
        Match block = Regex.Match(html, "<script id=\"__NEXT_DATA__\"[^>]*>(.*?)</script>", RegexOptions.Singleline);

        try
        {
            if (block.Success)
            {
                using JsonDocument doc = JsonDocument.Parse(block.Groups[1].Value);
                JsonElement entity = doc.RootElement.GetProperty("props").GetProperty("pageProps").GetProperty("state").GetProperty("data").GetProperty("entity");
                List<WantedSong> songs = new();

                foreach (JsonElement t in entity.GetProperty("trackList").EnumerateArray())
                {
                    string title = t.GetProperty("title").GetString() ?? "";
                    string artists = (t.GetProperty("subtitle").GetString() ?? "").Replace(' ', ' ');
                    int seconds = t.TryGetProperty("duration", out JsonElement d) && d.TryGetInt32(out int ms) ? ms / 1000 : 0;

                    string uri = t.TryGetProperty("uri", out JsonElement u) ? u.GetString() ?? "" : "";

                    if (title.Length > 0)
                        songs.Add(new WantedSong(title, artists, seconds, uri.StartsWith("spotify:track:") ? uri[14..] : ""));
                }

                if (songs.Count > 0)
                    return (entity.GetProperty("name").GetString() ?? "Playlist", songs);
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Spotify changed its page: said below.
        }

        throw new InvalidOperationException("Spotify did not show this list. It must be public; otherwise export it to a CSV file, or paste the song names.");
    }

    /// <summary>Lines "Artist - Title", or an exported CSV with columns for the track name, artist and length.</summary>
    public static List<WantedSong> FromText(string text)
    {
        List<string> lines = text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        List<WantedSong> songs = new();

        if (lines.Count == 0)
            return songs;

        List<string> head = Cells(lines[0]).Select(c => c.Trim().ToLowerInvariant()).ToList();
        int title = head.FindIndex(h => h is "track name" or "title" or "name" or "track");
        // (exports also have an "Artist URI(s)" column, sometimes before the names)
        int artist = head.FindIndex(h => h.StartsWith("artist") && h.Contains("name"));

        if (artist < 0)
            artist = head.FindIndex(h => h.StartsWith("artist") && !h.Contains("uri"));

        if (title >= 0 && artist >= 0)
        {
            int length = head.FindIndex(h => h.Contains("duration") || h == "length");

            foreach (string line in lines.Skip(1))
            {
                List<string> c = Cells(line);

                if (c.Count <= Math.Max(title, artist) || c[title].Trim().Length == 0)
                    continue;

                int seconds = 0;

                if (length >= 0 && length < c.Count && int.TryParse(c[length], out int n))
                    seconds = n > 3600 ? n / 1000 : n;

                songs.Add(new WantedSong(c[title].Trim(), c[artist].Trim().Replace(";", ", "), seconds));
            }

            return songs;
        }

        foreach (string raw in lines)
        {
            string line = Regex.Replace(raw.Trim(), @"^\d+[\.\)]\s+", "");
            int dash = line.IndexOf(" - ", StringComparison.Ordinal);

            songs.Add(dash > 0
                ? new WantedSong(line[(dash + 3)..].Trim(), line[..dash].Trim(), 0)
                : new WantedSong(line, "", 0));
        }

        return songs;
    }

    private static List<string> Cells(string line)
    {
        List<string> cells = new();
        StringBuilder cell = new();
        bool quoted = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (c == ',' && !quoted)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
            {
                cell.Append(c);
            }
        }

        cells.Add(cell.ToString());
        return cells;
    }

    // ---- which video is the song ----

    private static readonly string[] OtherVersions =
        { "live", "cover", "remix", "sped", "slowed", "reverb", "nightcore", "karaoke", "instrumental", "8d", "loop", "hour", "reaction", "acoustic", "mashup", "concert", "tutorial" };

    private static List<string> Words(string text) =>
        Regex.Matches(text.Normalize(NormalizationForm.FormKD).ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(m => m.Value).ToList();

    // "Song (feat. X) - 2011 Remaster" is looked for as "Song".
    private static string Plain(string title) =>
        Regex.Replace(title, @"\s*[\(\[](feat|ft|with|from)[^\)\]]*[\)\]]|\s+-\s+[^-]*(remaster|version|edit|mono|stereo)[^-]*$", "", RegexOptions.IgnoreCase).Trim();

    public static string Query(WantedSong song) => $"{song.Artists.Split(',')[0]} {Plain(song.Title)}".Trim();

    public static Fit Judge(WantedSong song, VideoInfo video, int allowedSeconds)
    {
        List<string> wanted = Words(Plain(song.Title)), shown = Words(video.Title), channel = Words(video.Channel);
        double title = wanted.Count == 0 ? 0 : wanted.Count(w => shown.Contains(w)) / (double)wanted.Count;

        // An artist counts when their whole name is in the video's title or channel ("TaylorSwiftVEVO" too).
        string where = string.Concat(shown) + "|" + string.Concat(channel);
        bool artist = song.Artists.Length == 0 || song.Artists.Split(',', '&').Select(a => string.Concat(Words(a))).Any(a => a.Length > 0 && where.Contains(a));

        int off = song.Seconds > 0 && video.Duration > 0 ? video.Duration - song.Seconds : 0;
        List<string> own = Words(song.Title + " " + song.Artists);
        string? other = OtherVersions.FirstOrDefault(w => shown.Contains(w) && !own.Contains(w));

        bool topic = video.Channel.EndsWith("- Topic", StringComparison.OrdinalIgnoreCase);
        double score = title * 50 + (artist ? 30 : 0) - Math.Min(Math.Abs(off), 120) * 0.5 - (other != null ? 25 : 0) + (topic ? 10 : 0) +
                       (video.Title.Contains("official audio", StringComparison.OrdinalIgnoreCase) ? 8 : 0);

        List<string> doubts = new();

        if (title < 0.99)
            doubts.Add("the title differs");

        if (!artist)
            doubts.Add("the artist is not named");

        if (Math.Abs(off) > allowedSeconds)
            doubts.Add($"{Math.Abs(off)} s {(off > 0 ? "longer" : "shorter")}");

        if (other != null)
            doubts.Add($"looks like a \"{other}\" version");

        // Not that song at all: the title mostly missing, or neither the artist nor the length fits.
        bool possible = title >= 0.5 && (artist || (song.Seconds > 0 && Math.Abs(off) <= allowedSeconds));

        return new Fit(video, score, string.Join(", ", doubts), possible);
    }

    /// <summary>Every result judged, the best first.</summary>
    public static List<Fit> Rank(WantedSong song, IEnumerable<VideoInfo> videos, int allowedSeconds) =>
        videos.Select(v => Judge(song, v, allowedSeconds))
            .OrderByDescending(f => f.Possible).ThenByDescending(f => f.Doubt.Length == 0).ThenByDescending(f => f.Score).ToList();
}
