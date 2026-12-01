using System.Diagnostics;
using System.IO;

namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - EXPORT AND AUTO CAPTIONS
// The Export button opens a small window with the choices (preset, format, size, speed of frames, quality, a
// file size limit, even loudness); the work runs in the background with a progress bar under the title bar.
// ======================================================

internal sealed partial class VideoEditorForm
{
    private static readonly string[] ExportFormats = { "MP4 video", "GIF (no sound)", "MP3 (sound only)" };
    private static readonly string[] ExportSizes = { "As in the project", "1080p", "720p", "480p", "360p" };
    private static readonly int[] ExportSizeValues = { 0, 1080, 720, 480, 360 };
    private static readonly string[] ExportFps = { "24", "25", "30", "50", "60" };
    private static readonly int[] ExportFpsValues = { 24, 25, 30, 50, 60 };
    private static readonly string[] ExportQualities = { "Small file", "Balanced", "High" };
    private static readonly int[] ExportCrf = { 26, 21, 17 };
    private static readonly string[] ExportLimits = { "No limit", "8 MB (Discord)", "25 MB", "50 MB" };
    private static readonly int[] ExportLimitValues = { 0, 8, 25, 50 };
    private static readonly string[] ExportPresets = { "Custom", "YouTube 1080p", "Shorts / TikTok 9:16", "Square 1:1", "Discord (8 MB)", "Small GIF" };

    private sealed record ExportChoice(string Name, string Folder, ExportOptions Options, (int W, int H)? Shape);

    private void ExportClicked()
    {
        // While exporting, the same button cancels.
        if (exportCancel != null)
        {
            exportCancel.Cancel();
            return;
        }

        if (project.IsEmpty)
        {
            SetStatus("Nothing to export yet: add a video first");
            return;
        }

        if (playing)
            TogglePlay();

        string first = project.AllItems.FirstOrDefault(i => i.Path.Length > 0)?.Path ?? "video";
        string folder = !string.IsNullOrEmpty(settings.EditorFolder) && Directory.Exists(settings.EditorFolder) ? settings.EditorFolder : Path.GetDirectoryName(Path.GetFullPath(first))!;

        using ExportWindow dialog = new(settings, Path.GetFileNameWithoutExtension(first) + "-edited", folder);

        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Choice == null)
            return;

        _ = ExportAsync(dialog.Choice);
    }

    // ---------------------------------------------------------------- compress

    // The three compress modes (all of them can be fine-tuned in the window): Normal only lowers the quality,
    // Medium also plays faster (shorter), Extreme squeezes the picture a lot and plays faster still.
    private sealed record CompressMode(string Name, string About, int Crf, int SpeedIndex, int Height, int Fps, int AudioKbps);

    private static readonly CompressMode[] CompressModes =
    {
        new("Normal", "Just compresses the quality. Same length, same size of picture, a much smaller file.", 28, 0, 0, 30, 96),
        new("Medium", "Compresses the quality and speeds the video up, so it is shorter too (720p).", 30, 2, 720, 30, 96),
        new("Extreme", "Compresses the quality a lot and speeds it up a lot: the smallest file (480p, 24 fps, mono-like sound).", 36, 3, 480, 24, 64)
    };

    private static readonly string[] CompressSpeeds = { "1x (same length)", "1.25x", "1.5x", "2x", "2.5x", "3x", "4x" };
    private static readonly double[] CompressSpeedValues = { 1, 1.25, 1.5, 2, 2.5, 3, 4 };

    private async void CompressClicked()
    {
        if (exportCancel != null)
        {
            SetStatus("Wait for the export to finish (or press Cancel) first");
            return;
        }

        // Nothing loaded yet: pick the video to compress.
        if (project.IsEmpty)
        {
            using OpenFileDialog pick = new() { Title = "Pick the video to compress", Filter = MediaFilter() };

            if (pick.ShowDialog(this) != DialogResult.OK)
                return;

            await AddFilesAsync(new[] { pick.FileName });

            if (IsDisposed || project.IsEmpty)
                return;
        }

        if (playing)
            TogglePlay();

        string first = project.AllItems.FirstOrDefault(i => i.Path.Length > 0)?.Path ?? "video";
        string folder = !string.IsNullOrEmpty(settings.EditorFolder) && Directory.Exists(settings.EditorFolder) ? settings.EditorFolder : Path.GetDirectoryName(Path.GetFullPath(first))!;

        using CompressWindow dialog = new(settings, Path.GetFileNameWithoutExtension(first) + "-compressed", folder, project.TotalLength, project.AllItems.Any(i => i.Kind == ItemKind.Video && i.KeepQuality > 0));

        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Choice == null)
            return;

        await ExportAsync(dialog.Choice);
    }

    private async Task ExportAsync(ExportChoice choice)
    {
        if (choice.Shape is { } shape)
            project.SetCanvas(shape.W, shape.H);

        string extension = choice.Options.Format switch { EditFormat.Gif => ".gif", EditFormat.Mp3 => ".mp3", _ => ".mp4" };
        string output = Path.Combine(choice.Folder, choice.Name + extension);

        for (int n = 2; File.Exists(output); n++)
            output = Path.Combine(choice.Folder, $"{choice.Name}-{n}{extension}");

        // Looked up here, on the interface thread (stickers are drawn by WPF).
        ExportPlan plan = ProjectExport.Build(project, output, choice.Options, item => StickerRenderer.PngFor(item.Emoji));

        exportCancel = new CancellationTokenSource();
        exportButton.Text = "Cancel";
        progressValue = 0;
        progress.Invalidate();

        Progress<double> report = new(v =>
        {
            progressValue = v;
            progress.Invalidate();
            SetStatus($"Exporting {(int)(v * 100)}%");
        });

        string error = await VideoOps.RunAsync(ffmpeg, plan, output, report, exportCancel.Token);

        exportCancel.Dispose();
        exportCancel = null;

        if (IsDisposed)
            return;

        exportButton.Text = "Export";
        progress.Invalidate();

        if (error.Length == 0)
        {
            lastOutput = output;
            progressValue = 1;
            SetStatus("Exported: " + Path.GetFileName(output));

            try
            {
                Process.Start("explorer.exe", "/select,\"" + output + "\"")?.Dispose();
            }
            catch
            {
                // Explorer could not start.
            }
        }
        else
        {
            progressValue = 0;
            SetStatus(error == "Cancelled" ? "Export cancelled" : "Export failed: " + error);
        }

        progress.Invalidate();
    }

    // ---------------------------------------------------------------- auto captions

    private async Task AutoCaptionsAsync()
    {
        List<EditItem> clips = view.Selected is { Kind: ItemKind.Video } s ? new List<EditItem> { s } : project.Main.Items.Where(i => i.Kind == ItemKind.Video).ToList();
        clips = clips.Where(c => c.Info is { HasAudio: true } && c.Volume > 0).ToList();

        if (clips.Count == 0)
        {
            SetStatus("Select a video clip that has sound (or put one on the main track)");
            return;
        }

        string culture = settings.DictationCulture;
        int added = 0;

        try
        {
            foreach (EditItem clip in clips)
            {
                SetStatus("Listening to " + clip.Name + "...");
                List<AutoCaptions.Caption> lines = await AutoCaptions.TranscribeAsync(ffmpeg, clip.Path, clip.In, clip.Out - clip.In, culture, CancellationToken.None);

                if (IsDisposed)
                    return;

                EditorCatalog.TextStyle style = EditorCatalog.TextStyles[2];

                foreach (AutoCaptions.Caption line in lines)
                {
                    double start = clip.Start + line.Start / clip.Speed;
                    double end = Math.Min(clip.End, clip.Start + line.End / clip.Speed);

                    if (end - start < 0.2)
                        continue;

                    project.Place(new EditItem
                    {
                        Kind = ItemKind.Text, Text = line.Text, Duration = end - start, PosY = 38, Font = style.Font, TextSize = style.Size,
                        TextColor = style.Color, Bold = style.Bold, Outline = style.Outline, Shadow = style.Shadow, Box = style.Box, BoxColor = style.BoxColor
                    }, start);

                    added++;
                }
            }
        }
        catch (Exception ex)
        {
            SetStatus("Auto captions: " + ex.Message);
            return;
        }

        SetStatus(added > 0 ? $"{added} captions added (select one to fix its words)" : "No speech was found");
    }

    // ---------------------------------------------------------------- the export window (built on MenuWindow)

    private sealed class ExportWindow : MenuWindow
    {
        private readonly AppSettings settings;
        private readonly TextBox name;
        private readonly FolderPick folder;
        private readonly ThemedDropDown preset, format, size, fps, quality, limit;
        private readonly CheckBox loudness;
        private (int W, int H)? shape;

        public ExportChoice? Choice { get; private set; }

        public ExportWindow(AppSettings settings, string defaultName, string defaultFolder) : base("Export", new Size(440, 440))
        {
            this.settings = settings;

            name = Rows.Row("Name", RowBuilder.Text(defaultName));
            folder = Rows.Folder("Folder", defaultFolder, "Where the finished video goes");
            preset = Rows.Row("Preset", RowBuilder.MakeDrop(ExportPresets, 0, 24));
            format = Rows.Row("Save as", RowBuilder.MakeDrop(ExportFormats, settings.EditorFormat, 24));
            size = Rows.Row("Size", RowBuilder.MakeDrop(ExportSizes, settings.EditorSize, 24));
            fps = Rows.Row("Frame rate", RowBuilder.MakeDrop(ExportFps, Math.Max(0, Array.IndexOf(ExportFpsValues, settings.EditorFps)), 24));
            quality = Rows.Row("Quality", RowBuilder.MakeDrop(ExportQualities, settings.EditorQuality, 24));
            limit = Rows.Row("File size", RowBuilder.MakeDrop(ExportLimits, settings.EditorMaxSize, 24));
            loudness = Rows.Row("", RowBuilder.Check("Even out the loudness", settings.EditorNormalize), 30);

            Place(Rows.Table);
            Footer(Primary("Export", Accept));
            preset.SelectedIndexChanged += (_, _) => ApplyPreset();
        }

        // A preset sets the choices in one go (the shape of the picture too, for the vertical and square ones).
        private void ApplyPreset()
        {
            // (format, size, quality-limit index, shape, loudness)
            (int f, int s, int mx, (int, int)? sh, bool n)? p = preset.SelectedIndex switch
            {
                1 => (0, 1, 0, (16, 9), false),
                2 => (0, 1, 0, (9, 16), true),
                3 => (0, 1, 0, (1, 1), false),
                4 => (0, 2, 1, null, false),
                5 => (1, 3, 0, null, false),
                _ => null
            };

            if (p is not { } c)
            {
                shape = null;
                return;
            }

            format.SelectedIndex = c.f;
            size.SelectedIndex = c.s;
            limit.SelectedIndex = c.mx;
            loudness.Checked = c.n;
            shape = c.sh;
        }

        private void Accept()
        {
            ExportOptions options = new(
                (EditFormat)Math.Max(format.SelectedIndex, 0),
                ExportSizeValues[Math.Max(size.SelectedIndex, 0)],
                ExportCrf[Math.Max(quality.SelectedIndex, 0)],
                ExportFpsValues[Math.Max(fps.SelectedIndex, 0)],
                ExportLimitValues[Math.Max(limit.SelectedIndex, 0)],
                loudness.Checked);

            settings.EditorFormat = Math.Max(format.SelectedIndex, 0);
            settings.EditorSize = Math.Max(size.SelectedIndex, 0);
            settings.EditorQuality = Math.Max(quality.SelectedIndex, 0);
            settings.EditorMaxSize = Math.Max(limit.SelectedIndex, 0);
            settings.EditorNormalize = loudness.Checked;
            settings.EditorFps = ExportFpsValues[Math.Max(fps.SelectedIndex, 0)];

            Choice = new ExportChoice(CleanName(name.Text, "video"), folder.Path, options, shape);
            DialogResult = DialogResult.OK;
        }
    }

    // ---------------------------------------------------------------- the compress window (built on MenuWindow)

    private sealed class CompressWindow : MenuWindow
    {
        private readonly AppSettings settings;
        private readonly double length;
        private readonly bool keeps;
        private readonly TextBox name;
        private readonly FolderPick folder;
        private readonly Label about, result;
        private readonly ThemedDropDown mode, speed;

        public ExportChoice? Choice { get; private set; }

        public CompressWindow(AppSettings settings, string defaultName, string defaultFolder, double length, bool keeps)
            : base("Compress", new Size(440, keeps ? 360 : 340))
        {
            this.settings = settings;
            this.length = length;
            this.keeps = keeps;

            name = Rows.Row("Name", RowBuilder.Text(defaultName));
            folder = Rows.Folder("Folder", defaultFolder, "Where the compressed video goes");
            mode = Rows.Row("Mode", RowBuilder.MakeDrop(CompressModes.Select(m => m.Name), settings.EditorCompressMode, 24));
            about = Rows.Row("", new Label { ForeColor = Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.7f) }, keeps ? 72 : 56);
            speed = Rows.Row("Faster by", RowBuilder.MakeDrop(CompressSpeeds, CompressModes[Math.Clamp(settings.EditorCompressMode, 0, CompressModes.Length - 1)].SpeedIndex, 24));
            result = Rows.Row("", new Label { ForeColor = MenuSkin.Strong }, 28);

            Place(Rows.Table);
            Footer(Primary("Compress", Accept));

            mode.SelectedIndexChanged += (_, _) =>
            {
                speed.SelectedIndex = CurrentMode.SpeedIndex;
                Describe();
            };
            speed.SelectedIndexChanged += (_, _) => Describe();
            Describe();
        }

        private CompressMode CurrentMode => CompressModes[Math.Clamp(mode.SelectedIndex, 0, CompressModes.Length - 1)];

        private double Speed => CompressSpeedValues[Math.Clamp(speed.SelectedIndex, 0, CompressSpeedValues.Length - 1)];

        private static string Clock(double seconds)
        {
            TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }

        private void Describe()
        {
            about.Text = CurrentMode.About + (keeps ? " Parts marked 'Keep sharp' stay sharp (bigger file); the picture size stays as in the project." : "");
            result.Text = $"Length: {Clock(length)}  ->  {Clock(length / Speed)}";
        }

        private void Accept()
        {
            CompressMode m = CurrentMode;
            settings.EditorCompressMode = Math.Max(0, mode.SelectedIndex);

            // A slower encoder preset squeezes more out of the same quality (it costs time, not picture).
            ExportOptions options = new(EditFormat.Mp4, keeps ? 0 : m.Height, m.Crf, m.Fps, 0, false, Speed, "medium", m.AudioKbps);

            Choice = new ExportChoice(CleanName(name.Text, "video-compressed"), folder.Path, options, null);
            DialogResult = DialogResult.OK;
        }
    }
}
