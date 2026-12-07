using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// RECORDING SOUND, AND THE BUTTONS BY THE BANNER
// While a video is recorded: microphone and computer sound on / off, settings and stop beside the "recording" banner
// (UI/RecordControlsWindow.cs). The banner and the buttons turn see-through when the mouse has not been on them for a while.
// ======================================================

public sealed partial class MainForm
{
    private RecordControlsWindow? recordControls;
    private System.Windows.Forms.Timer? fadeTimer;
    private BarItem? micButton;
    private string controlsShow = "";
    private long bannerLooked;
    private bool recordSoundOpen;

    // Called with the banner's own tick.
    private void RecordControlsTick()
    {
        if (mp4Recorder == null || !settings.RecordControls)
        {
            recordControls?.Hide();
            return;
        }

        if (recordControls == null)
        {
            recordControls = new RecordControlsWindow();
            controlsShow = "";
            FormClosed += (_, _) => recordControls?.Dispose();
        }

        FillRecordControls();

        // By the banner; with the banner switched off, near the top of the screen.
        Rectangle screen = Screen.PrimaryScreen!.WorkingArea;
        recordControls.PlaceBy(banner is { Visible: true } shown ? shown.Bounds : new Rectangle(screen.X + screen.Width / 2 - 100, screen.Y + 8, 200, 1));

        if (!recordControls.Visible)
        {
            recordControls.Show();
            bannerLooked = Environment.TickCount64;
        }
    }

    // Made again only when what they say changes, so a hint under the mouse stays.
    private void FillRecordControls()
    {
        if (mp4Recorder == null || recordControls == null)
            return;

        bool voice = mp4Recorder.MicOn, computer = mp4Recorder.PcOn;
        string now = $"{voice} {computer} {Theme.Accent.ToArgb()} {Theme.Background.ToArgb()}";

        if (now == controlsShow)
            return;

        controlsShow = now;
        string key = KeyLabel("rec-mic");

        micButton = new BarItem("mic", BarSlot.Center, voice ? "" : "", voice ? "Mic on" : "Mic off")
        {
            On = voice, Widest = "Mic off", Progress = voice ? 0 : null,
            Hint = (voice ? "Your microphone is being recorded. Click to turn it off." : "Click to record your voice.") +
                   (key == "not set" ? "" : $"  ({key})"),
            Click = _ => ToggleRecordingMic()
        };

        List<BarItem> items = new()
        {
            micButton,
            new BarItem("pc", BarSlot.Center, computer ? "" : "", computer ? "Sound on" : "Sound off")
            {
                On = computer, Widest = "Sound off",
                Hint = computer ? "Videos and games are recorded. Click to leave them out (you still hear them)." : "Click to record the computer's sound too.",
                Click = _ => ToggleRecordingPc()
            },
            new BarItem("settings", BarSlot.Center, "")
            {
                Hint = "Microphone and recording sound settings",
                Click = _ => After(30, OpenRecordSound)
            },
            new BarItem("stop", BarSlot.Center, "", "Stop")
            {
                Hint = "Stop and save the recording",
                Click = _ => After(30, StopRecording)
            }
        };

        recordControls.SetItems(items);
    }

    private void ToggleRecordingMic()
    {
        if (mp4Recorder == null)
        {
            Toast("No video is being recorded", OffColor);
            return;
        }

        bool on = !mp4Recorder.MicOn;

        if (!mp4Recorder.SetMic(on))
            Toast("Windows did not give the microphone (Windows settings > Privacy > Microphone)", OffColor);
        else if (!settings.RecordControls)
            Toast(on ? "Microphone on" : "Microphone off", on ? OnColor : OffColor);

        FillRecordControls();
    }

    private void ToggleRecordingPc()
    {
        if (mp4Recorder != null && !mp4Recorder.SetPc(!mp4Recorder.PcOn))
            Toast("The computer's sound could not be recorded", OffColor);

        FillRecordControls();
    }

    private List<(string Id, string Name)> microphones = new();
    private long microphonesRead = -10000;

    // The menu's row for the microphone: a click takes the next one, a right-click the one before.
    private MenuEntry MicDeviceRow()
    {
        // (pages are rebuilt often; Windows is asked for its list at most every few seconds)
        if (Environment.TickCount64 - microphonesRead > 3000)
        {
            microphones = AudioDevices.Microphones();
            microphonesRead = Environment.TickCount64;
        }

        int at = microphones.FindIndex(d => d.Id == settings.RecordMicDevice) + 1;      // 0: Windows' default (also when unplugged)
        string name = at == 0 ? "Windows' default" : microphones[at - 1].Name;
        string all = microphones.Count == 0 ? "none" : string.Join(", ", microphones.Select(d => d.Name));

        void Step(int by)
        {
            int next = (at + by + microphones.Count + 1) % (microphones.Count + 1);
            settings.RecordMicDevice = next == 0 ? "" : microphones[next - 1].Id;

            if (mp4Recorder != null)
                mp4Recorder.MicDevice = settings.RecordMicDevice;

            SaveSettings();
            RefreshPage();
        }

        return new MenuEntry(0, "\uE720", $"Microphone: {name}",
            run: () => Step(1),
            runAlt: () => Step(-1),
            expandText: $"Microphone: {name}" + NL +
                        "The one recordings use for your voice. Click for the next, right-click for the one before. Found: " + all + "." + NL +
                        "A recording that is already using a microphone keeps it until it ends.");
    }

    private void OpenRecordSound()
    {
        if (recordSoundOpen)
            return;

        recordSoundOpen = true;

        try
        {
            using RecordSoundWindow window = new(settings, () =>
            {
                SaveSettings();

                // A recording that is running takes the new mix when it ends.
                if (mp4Recorder != null)
                {
                    mp4Recorder.PcVolume = settings.RecordPcVolume;
                    mp4Recorder.MicVolume = settings.RecordMicVolume;
                    mp4Recorder.CleanVoice = settings.RecordCleanVoice;
                    mp4Recorder.MicDevice = settings.RecordMicDevice;
                }
            });

            window.ShowDialog();
        }
        finally
        {
            recordSoundOpen = false;
        }

        RefreshPage();
    }

    // Starts the quick timer that fades them (and moves the microphone's level line) while either is on the screen.
    private void FadeBanner()
    {
        bool any = banner is { Visible: true } || recordControls is { Visible: true };

        if (fadeTimer == null)
        {
            if (!any)
                return;

            fadeTimer = new System.Windows.Forms.Timer { Interval = 40 };
            fadeTimer.Tick += (_, _) => FadeStep();
            FormClosed += (_, _) => fadeTimer.Dispose();
        }

        fadeTimer.Enabled = any;
    }

    private void FadeStep()
    {
        Point mouse = Cursor.Position;

        if ((banner is { Visible: true } && banner.Bounds.Contains(mouse)) || (recordControls is { Visible: true } && recordControls.Bounds.Contains(mouse)))
            bannerLooked = Environment.TickCount64;

        bool faded = settings.BannerFadeSeconds > 0 && Environment.TickCount64 - bannerLooked >= settings.BannerFadeSeconds * 1000L &&
                     DateTime.UtcNow >= bannerPreviewUntil;
        double strength = faded ? Math.Clamp(settings.BannerFadePercent, 5, 100) / 100.0 : 1;

        // (never quite solid: the banner lets clicks through only while it is a see-through window)
        if (banner is { Visible: true })
            banner.Fade(Math.Min(0.99, banner.Solid * strength));

        if (recordControls is not { Visible: true })
            return;

        recordControls.Fade(0.96 * strength);

        // The thin line under the microphone follows how loud it is.
        if (mp4Recorder != null && micButton is { Progress: not null })
        {
            double level = Math.Max(Math.Sqrt(mp4Recorder.MicLevel), micButton.Progress.Value - 0.06);

            if (Math.Abs(level - micButton.Progress.Value) > 0.01)
            {
                micButton.Progress = level;
                recordControls.Strip.Invalidate();
            }
        }
    }
}
