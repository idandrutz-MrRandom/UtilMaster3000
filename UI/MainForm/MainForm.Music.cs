using System;
using System.Drawing;

namespace UtilMaster3000;

// ======================================================
// UTILMUSIC IN THE REST OF THE PROGRAM
// The window is Music/MusicWindow.cs. Here: what the desktop bar and the media card show of it, and the media keys.
// ======================================================

public sealed partial class MainForm
{
    private static MediaState? MusicNow(bool onlyPlaying)
    {
        if (MusicPlayer.Existing is not { Current: Song song } player || (onlyPlaying && !player.Playing))
            return null;

        Image? cover = song.VideoId.Length > 0 && ThumbCache.TryGet(song.VideoId) is Bitmap picture ? picture : null;

        return new MediaState(song.Title, song.Artists.Length > 0 ? song.Artists : "UtilMusic", "UtilMusic", player.Playing,
            player.Position, player.Length, cover, player.Volume, player.Muted)
        {
            Toggle = player.Toggle,
            Previous = () => player.Skip(-1),
            Next = () => player.Skip(1),
            Seek = player.Seek,
            SetVolume = player.SetVolume,
            Mute = player.ToggleMute,
            Show = MusicWindow.Open,
            Own = true
        };
    }

    // A media key for UtilMusic: while it plays, or paused with nothing else going on.
    private bool TakeForMusic(int key)
    {
        if (MusicPlayer.Existing is not { } player || !MusicLibrary.Instance.Settings.MediaKeys || VideoPlayerForm.CurrentIsPlaying || !IsHandleCreated ||
            (!player.Playing && (VideoPlayerForm.CurrentTitle != null || SystemMedia.Now is { Playing: true })))
        {
            return false;
        }

        BeginInvoke(new Action(() =>
        {
            if (key == 0xB0)
                player.Skip(1);
            else if (key == 0xB1)
                player.Skip(-1);
            else if (key == 0xB3 || player.Playing)
                player.Toggle();

            heardAt = -1000;
            dockBar?.Refill();
            OnMediaKey(key);
        }));

        return true;
    }
}
