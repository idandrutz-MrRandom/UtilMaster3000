using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// WHAT IS PLAYING  (on the desktop bar, and the media card: UI/MediaCardWindow.cs)
// One answer for everything: UtilTube's own player, else what Windows says is playing (Spotify, browsers, players), else what
// a window's title gives away. CurrentMedia() is that answer, with what can be done to it.
// ======================================================

public sealed partial class MainForm
{
    private MediaCardWindow? mediaCard;
    private MediaState? heardNow;
    private long heardAt = -1000;
    private bool mediaWatched;

    private MediaState? CurrentMedia()
    {
        if (!mediaWatched)
        {
            mediaWatched = true;
            SystemMedia.Changed += () =>
            {
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        heardAt = -1000;

                        // (a bar that is out of sight, over a full-screen game, has nothing to redraw: it catches up when it shows)
                        if (dockBar is { IsDisposed: false, Visible: true })
                            dockBar.Refill();
                    }));
                }
                catch (InvalidOperationException)
                {
                    // Closing.
                }
            };
        }

        // (the bar asks several times while it is put together: one reading serves them all)
        if (Environment.TickCount64 - heardAt < 150)
            return heardNow;

        SystemMedia.Refresh();
        heardNow = (VideoPlayerForm.CurrentIsPlaying ? null : MusicNow(onlyPlaying: true)) ?? OwnPlayer() ??
                   (SystemMedia.Now is { Playing: true } ? null : MusicNow(onlyPlaying: false)) ?? FromWindows() ?? FromTitles();

        if (heardNow != null)
            heardNow = WithSystemVolume(heardNow);
        heardAt = Environment.TickCount64;

        return heardNow;
    }

    // UtilTube's player; paused, it gives way to something else that is really playing.
    private MediaState? OwnPlayer()
    {
        if (VideoPlayerForm.CurrentTitle is not string title || (!VideoPlayerForm.CurrentIsPlaying && SystemMedia.Now is { Playing: true }))
            return null;

        (double at, double length) = VideoPlayerForm.CurrentTime;
        (double level, bool muted) = VideoPlayerForm.CurrentVolume ?? (0, false);
        Image? picture = VideoPlayerForm.PlayingId is string id && ThumbCache.TryGet(id) is Bitmap known ? known : null;

        string channel = VideoPlayerForm.CurrentChannel is { Length: > 0 } by ? by : "UtilTube";

        return new MediaState(title, channel, "UtilTube", VideoPlayerForm.CurrentIsPlaying, at, length, picture, level, muted)
        {
            Toggle = () => VideoPlayerForm.Command(0),
            Previous = () => VideoPlayerForm.Command(-1),
            Next = () => VideoPlayerForm.Command(1),
            Seek = to => VideoPlayerForm.SeekBy(to - VideoPlayerForm.CurrentTime.Item1),
            SetVolume = to => VideoPlayerForm.ChangeVolume(to - (VideoPlayerForm.CurrentVolume?.Level ?? to)),
            Mute = VideoPlayerForm.MuteCurrent,
            Show = () => VideoPlayerForm.BringForward(),
            Own = true
        };
    }

    private static MediaState? FromWindows()
    {
        if (SystemMedia.Now is not NowMedia now)
            return null;

        // (the interface thread only reads what was found before: the hooks for keys and mouse wait on it)
        string? process = AppVolume.ProcessOfSoon(now.App);
        string where = AppVolume.NameOf(process, now.App);
        (float Level, bool Muted)? volume = process == null ? null : AppVolume.GetSoon(process);

        return new MediaState(now.Title, now.Artist.Length > 0 ? now.Artist : where, where, now.Playing,
            now.At.TotalSeconds, now.Length.TotalSeconds, now.Art, volume?.Level, volume?.Muted ?? false)
        {
            Toggle = () => SystemMedia.Send(MediaCommand.Toggle),
            Previous = () => SystemMedia.Send(MediaCommand.Previous),
            Next = () => SystemMedia.Send(MediaCommand.Next),
            Seek = to => SystemMedia.Seek(TimeSpan.FromSeconds(to)),
            SetVolume = process == null ? null : to => AppVolume.Set(process, (float)to),
            Mute = process == null ? null : () => AppVolume.ToggleMute(process),
            Show = process == null ? null : () => BringProgram(process)
        };
    }

    private MediaState? FromTitles()
    {
        if (PlayingElsewhere() is not Playing other)
            return null;

        (float Level, bool Muted)? volume = AppVolume.GetSoon(other.Process);
        int dash = other.Process == "spotify" ? other.Title.IndexOf(" - ", StringComparison.Ordinal) : -1;
        string title = dash > 0 ? other.Title[(dash + 3)..] : other.Title;
        string artist = dash > 0 ? other.Title[..dash] : other.Where;

        return new MediaState(title, artist, other.Where, true, 0, 0, null, volume?.Level, volume?.Muted ?? false)
        {
            Toggle = () => Native.TapKey(0xB3),
            Previous = () => Native.TapKey(0xB1),
            Next = () => Native.TapKey(0xB0),
            SetVolume = to => AppVolume.Set(other.Process, (float)to),
            Mute = () => AppVolume.ToggleMute(other.Process),
            Show = () => BringProgram(other.Process)
        };
    }

    private static void BringProgram(string process)
    {
        foreach (WindowInfo window in WindowList.GetOpenWindows())
        {
            Native.GetWindowThreadProcessId(window.Handle, out uint id);

            try
            {
                using Process p = Process.GetProcessById((int)id);

                if (p.ProcessName.Equals(process, StringComparison.OrdinalIgnoreCase))
                {
                    WindowList.Activate(window.Handle);
                    return;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // Gone meanwhile.
            }
        }
    }

    private void Media(int what)
    {
        heardAt = -1000;

        if (CurrentMedia() is MediaState now)
            (what < 0 ? now.Previous : what > 0 ? now.Next : now.Toggle)();
        else
            Native.TapKey((byte)(what < 0 ? 0xB1 : what > 0 ? 0xB0 : 0xB3));

        heardAt = -1000;
    }

    // ---------------------------------------------------------------- on the desktop bar

    // Like a taskbar widget: the picture, the title over the artist, a progress line; beside it that player's volume.
    private void AddPlaying(List<BarItem> list, string part)
    {
        if (CurrentMedia() is not MediaState now)
            return;

        MediaCardSettings look = settings.MediaCard;
        bool own = now.Own;
        string wheel = look.BarWheel == "auto" ? (own ? "jump" : "volume") : look.BarWheel;
        int letters = Math.Clamp(look.BarLetters, 8, 80);

        Action<int>? turn = wheel switch
        {
            "jump" when now.Seek != null => way => ChangeMedia(() => now.Seek(Math.Clamp(now.Position + way * 5, 0, now.Length))),
            "volume" when now.SetVolume != null && now.Volume is double level => way => ChangeMedia(() => now.SetVolume(Math.Clamp(level + way * 0.05, 0, 1))),
            "skip" => way => ChangeMedia(way < 0 ? now.Next : now.Previous),
            _ => null
        };
        string wheelDoes = turn == null ? "" : wheel switch { "jump" => " Wheel: back / forward 5 s.", "volume" => " Wheel: its volume.", _ => " Wheel: next / previous." };
        string clickDoes = look.BarClick switch { "player" => "show the player", "toggle" => "play / pause", _ => "the media card" };

        BarItem item = new(part, BarSlot.Center, "\uE8D6", Trunc(now.Title, letters))
        {
            Keep = true,
            SubText = look.BarArtist ? Trunc(now.Artist, letters) : null,
            Picture = look.BarArt ? now.Art : null,
            Progress = look.BarProgress && now.Length > 1 ? now.Position / now.Length : null,
            Hint = $"{(now.Playing ? "Playing" : "Paused")}: {now.Title}  ({now.Where})\nClick: {clickDoes}.{wheelDoes}",
            Click = look.BarClick switch
            {
                "player" => _ => now.Show?.Invoke(),
                "toggle" => _ => ChangeMedia(now.Toggle),
                _ => at => ShowMediaCard(at)
            },
            Wheel = turn
        };

        // The progress line doubles as a small timeline.
        if (look.BarScrub && item.Progress != null && now.Seek is Action<double> seek)
        {
            item.Duration = now.Length;
            item.Scrub = part => ChangeMedia(() => seek(part * now.Length));
        }

        list.Add(item);

        if (!look.BarVolume || now.Volume is not double loud || now.SetVolume is not Action<double> set)
            return;

        int percent = (int)Math.Round(loud * 100);
        bool silent = now.Muted || percent == 0;

        list.Add(new BarItem(part + "-volume", BarSlot.Center, silent ? "" : percent < 50 ? "" : "", silent ? "off" : percent + "%")
        {
            Keep = true,
            Widest = "100%", Short = silent ? "off" : percent + "%",
            Hint = $"Volume of {now.Where}: turn the wheel to change it, click to {(now.Muted ? "unmute" : "mute")}",
            Click = _ => ChangeMedia(now.Mute),
            Wheel = way => ChangeMedia(() => set(Math.Clamp(loud + way * 0.05, 0, 1)))
        });
    }

    private void ChangeMedia(Action? what)
    {
        what?.Invoke();
        heardAt = -1000;
        dockBar?.Refill();
    }

    // ---------------------------------------------------------------- the card

    private MediaCardWindow Card()
    {
        if (mediaCard is not { IsDisposed: false })
        {
            mediaCard = new MediaCardWindow(settings.MediaCard, CurrentMedia);
            mediaCard.BuildMenu += menu =>
            {
                menu.Items.Add("Media card settings...", null, (_, _) => After(30, OpenMediaCardSettings));
                menu.Items.Add(settings.MediaCard.Compact ? "Full card" : "Compact card", null, (_, _) => After(30, () =>
                {
                    settings.MediaCard.Compact = !settings.MediaCard.Compact;
                    SaveSettings();
                    mediaCard?.Again();
                }));
                menu.Items.Add("Close", null, (_, _) => mediaCard?.Leave());
            };
        }

        return mediaCard;
    }

    // Beside the bar, level with where it was clicked.
    private void ShowMediaCard(Point at)
    {
        heardAt = -1000;

        if (dockBar is not { IsDisposed: false } bar)
        {
            Card().Pop();
            return;
        }

        DockBarSettings look = settings.DockBar;
        Rectangle screen = Screen.FromPoint(at).WorkingArea;
        string edge = !look.Floating ? look.Edge
            : bar.Height > bar.Width ? (bar.Left > screen.X + screen.Width / 2 ? "right" : "left")
            : bar.Top > screen.Y + screen.Height / 2 ? "bottom" : "top";

        Card().Pop(bar.Bounds, edge, at);
    }

    // A media or volume key was pressed (seen, not taken: it still does what it always does).
    private void OnMediaKey(int key)
    {
        MediaCardSettings look = settings.MediaCard;
        bool volume = key is >= 0xAD and <= 0xAF;

        if (volume ? !look.OnVolumeKeys : !look.OnMediaKeys)
            return;

        if (!look.OverFullScreen && (MediaCardWindow.SomethingFillsScreen() || (VideoPlayerForm.IsFullscreen && VideoPlayerForm.CurrentIsPlaying)))
            return;

        // The volume is set already, so the card shows it at once.
        if (volume && look.HideWindowsPopup)
        {
            Card().PopForVolume();
            return;
        }

        SystemMedia.Refresh(atOnce: true);

        // (the player needs a moment to act on the key before its state is worth showing)
        After(220, () =>
        {
            heardAt = -1000;

            if (volume)
                Card().PopForVolume();
            else
                Card().Pop();
        });
    }

    private MenuEntry MediaCardRow() => Act("", "Media card...", OpenMediaCardSettings);

    private void OpenMediaCardSettings()
    {
        bool again = true;

        while (again)
        {
            using MediaCardStyleWindow window = new(settings.MediaCard, () =>
            {
                SaveSettings();
                ApplyMediaSettings();
                heardAt = -1000;
                dockBar?.Refill();
                mediaCard?.Again();
            }, () =>
            {
                heardAt = -1000;

                if (CurrentMedia() == null)
                    Toast("Play something first: the card shows what is playing", OffColor);
                else
                    Card().Pop();
            });

            window.ShowDialog();
            again = window.Again;
        }
    }

    // ---------------------------------------------------------------- when Windows has nothing: window titles

    /// <summary>A video or song of another program: its name, where it plays, and that program's process name.</summary>
    private sealed record Playing(string Title, string Where, string Process);

    private Playing? lastPlaying;
    private long playingChecked;

    private static readonly (string Process, string Name)[] Browsers =
    {
        ("chrome", "Chrome"), ("msedge", "Edge"), ("firefox", "Firefox"), ("zen", "Zen"), ("brave", "Brave"), ("opera", "Opera"), ("vivaldi", "Vivaldi")
    };

    // What the window titles of the usual players say is on (looked at every 2 seconds): Spotify, VLC, and YouTube, Twitch or
    // Netflix in a browser (the tab in front of each browser window).
    // (the looking goes through every window and process: done away from the interface thread, which the key and mouse hooks wait on)
    private Playing? PlayingElsewhere()
    {
        if (Environment.TickCount64 - playingChecked < 2000)
            return lastPlaying;

        playingChecked = Environment.TickCount64;
        Quietly.Run(() => lastPlaying = LookForPlaying());

        return lastPlaying;
    }

    private static Playing? LookForPlaying()
    {
        Playing? found = null;

        foreach (WindowInfo window in WindowList.GetOpenWindows())
        {
            Native.GetWindowThreadProcessId(window.Handle, out uint id);
            string process;

            try
            {
                using Process p = Process.GetProcessById((int)id);
                process = p.ProcessName.ToLowerInvariant();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                continue;
            }

            string title = window.Title;

            if (process == "spotify" && !title.StartsWith("Spotify", StringComparison.OrdinalIgnoreCase))
                found = new Playing(title, "Spotify", process);
            else if (process == "vlc" && title.EndsWith(" - VLC media player", StringComparison.Ordinal))
                found = new Playing(title[..^19], "VLC", process);
            else if (Browsers.FirstOrDefault(b => b.Process == process) is { Name: not null } browser)
            {
                foreach (string site in new[] { " - YouTube", " - Twitch", " | Netflix", " - Netflix" })
                {
                    int at = title.IndexOf(site, StringComparison.OrdinalIgnoreCase);

                    if (at > 0)
                    {
                        // "(3) A video - YouTube - Google Chrome": the count of notices goes.
                        string name = System.Text.RegularExpressions.Regex.Replace(title[..at], @"^\(\d+\)\s*", "");
                        found = new Playing(name, $"{site.Trim(' ', '-', '|')} in {browser.Name}", process);
                        break;
                    }
                }
            }

            if (found != null)
                break;
        }

        return found;
    }
}
