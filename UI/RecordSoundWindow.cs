using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// MICROPHONE AND RECORDING SOUND  (Capture > Microphone and recording sound, or the cog by the recording banner)
// What a video recording starts with, how it is mixed, and the banner's fading and buttons.
// ======================================================

internal sealed class RecordSoundWindow : MenuWindow
{
    public RecordSoundWindow(AppSettings settings, Action changed) : base("Recording sound", new Size(520, 560))
    {
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;

        Rows.Head("A RECORDING STARTS WITH");
        Rows.Toggle("Computer", "The computer's sound (videos, games)", settings.RecordSound, on => { settings.RecordSound = on; changed(); });
        Rows.Toggle("Microphone", "Your voice", settings.RecordMic, on => { settings.RecordMic = on; changed(); });

        List<(string Id, string Name)> found = AudioDevices.Microphones();
        string[] names = new[] { "Windows' default microphone" }.Concat(found.Select(d => d.Name)).ToArray();
        Rows.Drop("Which one", names, found.FindIndex(d => d.Id == settings.RecordMicDevice) + 1,
            i => { settings.RecordMicDevice = i <= 0 ? "" : found[i - 1].Id; changed(); });
        Rows.Hint("While recording, the buttons by the banner switch each one on or off. Switching the computer's sound off only " +
                  "leaves it out of the video: you still hear it.", 56);

        Rows.Head("IN THE VIDEO");
        Rows.Slider("Computer", 0, 200, settings.RecordPcVolume, v => settings.RecordPcVolume = v, v => v + "%", changed);
        Rows.Slider("Voice", 0, 300, settings.RecordMicVolume, v => settings.RecordMicVolume = v, v => v + "%", changed);
        Rows.Toggle("Clean voice", "Take rumble and hiss out of the microphone", settings.RecordCleanVoice, on => { settings.RecordCleanVoice = on; changed(); });

        Rows.Head("WHILE RECORDING");
        Rows.Toggle("Buttons", "Microphone, sound and stop by the banner", settings.RecordControls, on => { settings.RecordControls = on; changed(); });
        Rows.Slider("Fades after", 0, 15, settings.BannerFadeSeconds, v => settings.BannerFadeSeconds = v,
            v => v == 0 ? "never" : v + " s", changed);
        Rows.Slider("Faded to", 5, 80, settings.BannerFadePercent, v => settings.BannerFadePercent = v, v => v + "%", changed);
        Rows.Hint("The banner fades after that long without the mouse on it, and is not part of the recording.", 40);

        Place(Rows.Table);
        Footer(new[] { Primary("Done", Close) }, rightToLeft: true);
        Body.AutoScrollMinSize = Size.Empty;
    }
}
