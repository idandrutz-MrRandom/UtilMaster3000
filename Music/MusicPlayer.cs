using System;
using System.Collections.Generic;
using System.Linq;
using Wpf = System.Windows.Media;

namespace UtilMaster3000;

// ======================================================
// UTILMUSIC - THE PLAYER  (one for the program: it goes on when the window is closed)
//   MusicPlayer.Instance.Play(list, song);   .Toggle();   .Skip(1);   .Current
// ======================================================

internal sealed class MusicPlayer
{
    private static MusicPlayer? instance;
    public static MusicPlayer Instance => instance ??= new MusicPlayer();

    /// <summary>The player, only if something was ever played (asking must not start Windows' media machinery).</summary>
    public static MusicPlayer? Existing => instance?.Current != null ? instance : null;

    private readonly Wpf.MediaPlayer media = new();
    private readonly Random random = new();
    private readonly List<Song> history = new();
    private bool muted;

    public SongList? List { get; private set; }
    public Song? Current { get; private set; }
    public bool Playing { get; private set; }
    public bool Muted => muted;
    public event Action? Changed;

    private MusicSettings Settings => MusicLibrary.Instance.Settings;

    private MusicPlayer()
    {
        media.Volume = Settings.Volume / 100.0;
        media.MediaEnded += (_, _) =>
        {
            if (Settings.Repeat == 2)
            {
                media.Position = TimeSpan.Zero;
                media.Play();
            }
            else
            {
                Skip(1, atEnd: true);
            }
        };
        media.MediaFailed += (_, _) => Skip(1, atEnd: true);
    }

    public double Position => media.Position.TotalSeconds;
    public double Length => media.NaturalDuration.HasTimeSpan ? media.NaturalDuration.TimeSpan.TotalSeconds : Current?.Seconds ?? 0;
    public double Volume => media.Volume;

    public void Play(SongList list, Song song)
    {
        if (!song.Playable)
            return;

        if (Current != null && Current != song)
            history.Add(Current);

        List = list;
        Current = song;
        media.Open(new Uri(song.File));
        media.IsMuted = muted;
        media.Play();
        Playing = true;
        Changed?.Invoke();
    }

    public void Toggle()
    {
        if (Current == null)
            return;

        if (Playing)
            media.Pause();
        else
            media.Play();

        Playing = !Playing;
        Changed?.Invoke();
    }

    public void Stop()
    {
        media.Stop();
        media.Close();
        Current = null;
        Playing = false;
        Changed?.Invoke();
    }

    // Shuffle plays every song once before any comes again, and never the same one twice in a row.
    private readonly HashSet<Song> heard = new();
    private SongList? deckOf;

    private int FromTheDeck(List<Song> songs, int at)
    {
        if (deckOf != List)
        {
            heard.Clear();
            deckOf = List;
        }

        if (at >= 0)
            heard.Add(songs[at]);

        List<int> left = Enumerable.Range(0, songs.Count).Where(i => i != at && !heard.Contains(songs[i])).ToList();

        if (left.Count == 0)
        {
            heard.Clear();

            if (at >= 0)
                heard.Add(songs[at]);

            left = Enumerable.Range(0, songs.Count).Where(i => i != at).ToList();
        }

        return left[Shuffler.Below(left.Count)];
    }

    public void Skip(int way, bool atEnd = false)
    {
        if (List == null || Current == null)
            return;

        // Back: first to the start of this song, then to the one before (as it was heard).
        if (way < 0)
        {
            if (Position > 3 || history.Count == 0 && List.Songs.IndexOf(Current) <= 0)
            {
                Seek(0);
                return;
            }

            if (Settings.Shuffle && history.Count > 0)
            {
                Song back = history[^1];
                history.RemoveAt(history.Count - 1);
                Current = null;
                Play(List, back);
                return;
            }
        }

        List<Song> songs = MusicLibrary.Instance.Songs(List).Where(s => s.Playable || s == Current).ToList();
        int at = songs.IndexOf(Current);

        if (songs.Count == 0)
            return;

        int next;

        if (Settings.Shuffle && way > 0 && songs.Count > 1)
        {
            next = FromTheDeck(songs, at);
        }
        else
        {
            next = at + Math.Sign(way);

            if (next >= songs.Count || next < 0)
            {
                if (atEnd && Settings.Repeat == 0)
                {
                    media.Pause();
                    media.Position = TimeSpan.Zero;
                    Playing = false;
                    Changed?.Invoke();
                    return;
                }

                next = (next + songs.Count) % songs.Count;
            }
        }

        Play(List, songs[next]);
    }

    public void Seek(double seconds)
    {
        media.Position = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Math.Max(0, Length)));
        Changed?.Invoke();
    }

    public void SetVolume(double value)
    {
        media.Volume = Math.Clamp(value, 0, 1);
        media.IsMuted = muted = false;
        Settings.Volume = (int)Math.Round(media.Volume * 100);
    }

    public void ToggleMute()
    {
        media.IsMuted = muted = !muted;
        Changed?.Invoke();
    }
}
