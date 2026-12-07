using System;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// MEDIA KEYS AND UTILTUBE
// The keyboard's play / next / previous keys work UtilTube's player like any other player of Windows: while it has a video
// (and is not paused with something else playing) the key is taken for it. Other keys are only seen, and bring up the card.
// ======================================================

public sealed partial class MainForm
{
    private System.Windows.Forms.Timer? mediaWatch;
    private long systemVolumeUntil;

    private long VolumeUntil() => Environment.TickCount64 + Math.Clamp(settings.MediaCard.VolumeSeconds, 1, 60) * 1000L;

    // While the volume keys are in use the volume line is the computer's, not the player's.
    private MediaState WithSystemVolume(MediaState state) =>
        Environment.TickCount64 >= systemVolumeUntil || MasterVolume.Get() is not (float level, bool muted)
            ? state
            : state with
            {
                Where = "Computer volume", Volume = level, Muted = muted,
                SetVolume = to => { MasterVolume.Set((float)to); systemVolumeUntil = VolumeUntil(); },
                Mute = () => { MasterVolume.ToggleMute(); systemVolumeUntil = VolumeUntil(); }
            };

    private void SetUpMediaKeys()
    {
        ApplyMediaSettings();

        if (printScreen == null)
            return;

        printScreen.TakeMediaKey = TakeForUtilTube;
        printScreen.MediaKey = key =>
        {
            try
            {
                BeginInvoke(new Action(() => OnMediaKey(key)));
            }
            catch (InvalidOperationException)
            {
                // Closing.
            }
        };

        // While UtilTube is open it must be known whether something else plays (even without the desktop bar asking).
        mediaWatch = new System.Windows.Forms.Timer { Interval = 2000 };
        mediaWatch.Tick += (_, _) =>
        {
            if (VideoPlayerForm.CurrentTitle != null)
                SystemMedia.Refresh();
        };
        mediaWatch.Start();
    }

    private void ChangeSystemVolume(int key)
    {
        (float Level, bool Muted)? now = key == 0xAD ? MasterVolume.ToggleMute() : MasterVolume.Step(key == 0xAF ? settings.MediaCard.VolumeStep : -settings.MediaCard.VolumeStep);

        if (now is not (float level, bool muted))
            return;

        // For a few seconds the card and the bar show (and set) the computer's volume, which is what the keys change.
        systemVolumeUntil = VolumeUntil();

        // Only the volume changed, so what was heard a moment ago still holds: asking the players again would make a held key lag.
        if (heardNow != null && Environment.TickCount64 - heardAt < 3000)
        {
            heardNow = WithSystemVolume(heardNow);
            heardAt = Environment.TickCount64;
        }
        else
            heardAt = -1000;

        if (settings.MediaCard.OnVolumeKeys && CurrentMedia() != null)
            OnMediaKey(key);
        else
            Toast(muted ? "Muted" : $"Volume {Math.Round(level * 100)}%", OnColor);

        // (after the card: it is what is being looked at)
        dockBar?.Refill();
    }

    private void ApplyMediaSettings()
    {
        VideoPlayerForm.SkipToRecommended = settings.MediaCard.SkipToRecommended;
        VideoPlayerForm.RestartAfterSeconds = settings.MediaCard.RestartAfter;
    }

    // Called from inside the keyboard hook: only decides, the doing is handed to the window.
    private bool TakeForUtilTube(int key)
    {
        // The volume keys, so Windows' own pop-up has nothing to show: the volume is set here.
        if (key is >= 0xAD and <= 0xAF)
        {
            if (!settings.MediaCard.HideWindowsPopup || !IsHandleCreated)
                return false;

            BeginInvoke(new Action(() => ChangeSystemVolume(key)));
            return true;
        }

        if (TakeForMusic(key))
            return true;

        // The other keys go to the player Windows says is current (it would have), so its pop-up is not needed either.
        if (settings.MediaCard.HideWindowsPopup && IsHandleCreated && SystemMedia.Now != null &&
            !(settings.MediaCard.UtilTubeKeys && VideoPlayerForm.CurrentTitle != null && (VideoPlayerForm.CurrentIsPlaying || SystemMedia.Now is not { Playing: true })))
        {
            BeginInvoke(new Action(() =>
            {
                SystemMedia.Send(key == 0xB0 ? MediaCommand.Next : key == 0xB1 ? MediaCommand.Previous : MediaCommand.Toggle);
                heardAt = -1000;
                OnMediaKey(key);
            }));

            return true;
        }

        if (!settings.MediaCard.UtilTubeKeys || VideoPlayerForm.CurrentTitle == null ||
            (!VideoPlayerForm.CurrentIsPlaying && SystemMedia.Now is { Playing: true }) || !IsHandleCreated)
        {
            return false;
        }

        BeginInvoke(new Action(() =>
        {
            if (key == 0xB0)
                VideoPlayerForm.Command(1);
            else if (key == 0xB1)
                VideoPlayerForm.Command(-1);
            else if (key == 0xB3 || VideoPlayerForm.CurrentIsPlaying)       // (stop only pauses)
                VideoPlayerForm.Command(0);

            heardAt = -1000;
            dockBar?.Refill();
            OnMediaKey(key);
        }));

        return true;
    }
}
