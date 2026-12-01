using System.IO;

namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - VOLUME MIXER
// A strip under the player:
//   name        the clip it controls: the selected one, else the sound under the playhead
//   Mute        mutes it / brings the volume back
//   slider      its volume, 0 - 200 % (the same as Volume in Adjust; over 100 % only shows in an export)
//   meter       how loud the whole mix is at the playhead, in dB (read from the files, so it also moves while paused)
// ======================================================

internal sealed partial class VideoEditorForm
{
    private readonly SkinPanel mixer = new();
    private readonly OneLineLabel mixerName = new();
    private readonly MenuButton mixerMute = new();
    private readonly FlatSlider mixerVolume = new();
    private readonly LevelMeter mixerMeter = new();
    private readonly Label mixerDb = new();
    private readonly Dictionary<string, int> mixerBefore = new();
    private bool mixerBusy;

    private void BuildMixer()
    {
        mixer.Dock = DockStyle.Bottom;
        mixer.Height = 34;
        mixer.Padding = new Padding(8, 5, 10, 3);

        mixerDb.Dock = DockStyle.Right;
        mixerDb.Width = 64;
        mixerDb.TextAlign = ContentAlignment.MiddleRight;
        mixerDb.Text = "-inf dB";

        mixerMeter.Dock = DockStyle.Fill;
        mixerMeter.Margin = new Padding(0);

        mixerVolume.Dock = DockStyle.Left;
        mixerVolume.Width = 170;
        mixerVolume.Minimum = 0;
        mixerVolume.Maximum = 200;
        mixerVolume.Step = 5;
        mixerVolume.Format = v => v + "%";
        mixerVolume.ValueChanged += (_, _) =>
        {
            if (!mixerBusy && MixerTarget() is { } target)
                Live(target, i => i.Volume = mixerVolume.Value);
        };

        mixerVolume.Committed += (_, _) =>
        {
            EndLive();
            ShowDetails();
        };

        mixerMute.Text = "Mute";
        mixerMute.Dock = DockStyle.Left;
        mixerMute.Width = 70;
        mixerMute.Margin = new Padding(0);
        mixerMute.Click += (_, _) => MixerMute();

        mixerName.Dock = DockStyle.Left;
        mixerName.Width = 190;
        mixerName.Padding = new Padding(0, 0, 8, 0);
        mixerName.Font = MenuSkin.Font(8.5f);

        // Two rows so it fits a narrow player: name, slider and Mute on top, the meter and its dB underneath.
        // (The last control added is docked first, outermost.)
        SkinPanel top = new() { Dock = DockStyle.Top, Height = 26 };
        SkinPanel low = new() { Dock = DockStyle.Fill };

        mixerVolume.Dock = DockStyle.Fill;
        mixerMute.Dock = DockStyle.Right;
        mixerName.Width = 150;
        top.Controls.Add(mixerVolume);
        top.Controls.Add(mixerMute);
        top.Controls.Add(mixerName);

        low.Controls.Add(mixerMeter);
        low.Controls.Add(mixerDb);

        mixer.Height = 62;
        mixer.Controls.Add(low);
        mixer.Controls.Add(top);
    }

    private static bool HasSound(EditItem item) =>
        item.Kind == ItemKind.Audio || (item.Kind == ItemKind.Video && item.Info?.HasAudio != false);

    // The clip the strip controls.
    private EditItem? MixerTarget()
    {
        if (view.Selected is { } selected && project.LaneOf(selected) >= 0 && HasSound(selected))
            return selected;

        double now = view.Position;

        foreach (EditLane lane in project.Lanes)
            foreach (EditItem item in lane.Items)
                if (HasSound(item) && now >= item.Start && now < item.End)
                    return item;

        return null;
    }

    // Keeps the strip in step with the selection, the volume and the playhead.
    private void RefreshMixer()
    {
        if (IsDisposed)
            return;

        EditItem? target = MixerTarget();
        mixerBusy = true;
        mixerVolume.Enabled = mixerMute.Enabled = target != null;

        if (target == null)
        {
            mixerName.Text = "Volume   (no sound here)";
            mixerMute.Text = "Mute";
        }
        else
        {
            mixerName.Text = "Volume   " + target.Name;
            mixerMute.Text = target.Volume <= 0 ? "Unmute" : "Mute";

            if (mixerVolume.Value != target.Volume)
                mixerVolume.Value = target.Volume;
        }

        mixerBusy = false;
        mixerName.Invalidate();
        mixerVolume.Invalidate();
        RefreshMeter();
    }

    // A louder or quieter part of a clip: two seconds from the playhead (or the clip's last two seconds).
    private void AddVolumePart(EditItem item, int percent)
    {
        double length = item.Length;
        double from = Math.Clamp(view.Position - item.Start, 0, Math.Max(0, length - 0.2));

        if (length - from < 0.5)
            from = Math.Max(0, length - 2);

        double to = Math.Min(length, from + 2);
        project.Edit(item, i => i.Segments.Add(new VolumeSegment { From = Math.Round(from, 1), To = Math.Round(to, 1), Percent = percent }));
    }

    private void MixerMute()
    {
        if (MixerTarget() is not { } target)
            return;

        if (target.Volume > 0)
        {
            mixerBefore[target.Id] = target.Volume;
            project.Edit(target, i => i.Volume = 0);
        }
        else
        {
            int back = mixerBefore.TryGetValue(target.Id, out int before) && before > 0 ? before : 100;
            project.Edit(target, i => i.Volume = back);
        }

        ShowDetails();
    }

    // The meter: everything audible at the playhead, each at its own volume and fades.
    private void RefreshMeter()
    {
        double position = view.Position;
        float sum = 0;

        foreach (EditLane lane in project.Lanes)
        {
            if (lane.Muted)
                continue;

            foreach (EditItem item in lane.Items)
            {
                if (!HasSound(item) || item.Volume <= 0 || position < item.Start || position >= item.End || !File.Exists(item.Path))
                    continue;

                float peak = AudioLevels.Peak(item.Path, EditProject.SourceTime(item, position - item.Start));

                if (peak < 0)
                {
                    AudioLevels.Measure(ffmpeg, item.Path, () => { if (!IsDisposed) RefreshMeter(); });
                    continue;
                }

                double gain = item.Volume / 100.0 * item.SegmentGain(position - item.Start), into = position - item.Start, left = item.End - position;

                if (item.FadeIn > 0 && into < item.FadeIn)
                    gain *= into / item.FadeIn;

                if (item.FadeOut > 0 && left < item.FadeOut)
                    gain *= left / item.FadeOut;

                sum += peak * (float)gain;
            }
        }

        mixerMeter.SetLevel(sum, playing);
        mixerDb.Text = mixerMeter.Db <= -80 ? "-inf dB" : $"{mixerMeter.Db:0.0} dB";
    }
}
