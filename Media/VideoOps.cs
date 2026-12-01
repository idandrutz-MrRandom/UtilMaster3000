using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace UtilMaster3000;

// ======================================================
// VIDEO OPERATIONS  (running ffmpeg for the video editor)
// Looks into a file, runs an export plan (see ProjectExport) with progress and cancel, and grabs a picture of
// one moment of a file or of the whole project.
//
//   MediaInfo? info = VideoOps.Inspect(ffmpeg, path);
//   string error = await VideoOps.RunAsync(ffmpeg, plan, output, progress, token);   // "" = done
// ======================================================

internal enum EditFormat
{
    Mp4,
    Gif,
    Mp3
}

internal sealed record MediaInfo(double Duration, int Width, int Height, bool HasVideo, bool HasAudio, double Fps = 0);

internal static class VideoOps
{
    private static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";

    // ---------------------------------------------------------------- what is in the file

    public static MediaInfo? Inspect(string ffmpeg, string path)
    {
        try
        {
            using Process process = Process.Start(new ProcessStartInfo(ffmpeg)
            {
                Arguments = "-hide_banner -i " + Quote(path),
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            })!;

            // ffmpeg with no output file prints the details and "fails": that is what is wanted.
            string text = process.StandardError.ReadToEnd();
            process.WaitForExit(8000);

            bool video = Regex.IsMatch(text, @"Stream #[^\n]*Video:");
            Match duration = Regex.Match(text, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");

            // A picture has no duration worth speaking of.
            double seconds = duration.Success
                ? int.Parse(duration.Groups[1].Value) * 3600 + int.Parse(duration.Groups[2].Value) * 60 +
                  double.Parse(duration.Groups[3].Value, CultureInfo.InvariantCulture)
                : 0;

            if (!duration.Success && !video)
                return null;

            Match size = Regex.Match(text, @"Stream #[^\n]*Video:[^\n]*?(\d{2,5})x(\d{2,5})");
            bool hasAudio = Regex.IsMatch(text, @"Stream #[^\n]*Audio:");

            Match rate = Regex.Match(text, @"Stream #[^\n]*Video:[^\n]*?(\d+(?:\.\d+)?) fps");

            return new MediaInfo(seconds, size.Success ? int.Parse(size.Groups[1].Value) : 0,
                size.Success ? int.Parse(size.Groups[2].Value) : 0, video, hasAudio,
                rate.Success ? double.Parse(rate.Groups[1].Value, CultureInfo.InvariantCulture) : 0);
        }
        catch
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- running a plan

    /// <summary>Runs the plan. Progress is 0 - 1. Returns "" on success or the reason it failed.</summary>
    public static async Task<string> RunAsync(string ffmpeg, ExportPlan plan, string output, IProgress<double>? progress, CancellationToken cancel)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);

            using Process process = new()
            {
                StartInfo = new ProcessStartInfo(ffmpeg)
                {
                    Arguments = plan.Arguments,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            StringBuilder errors = new();
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    return;

                lock (errors)
                {
                    errors.AppendLine(e.Data);

                    if (errors.Length > 6000)
                        errors.Remove(0, errors.Length - 4000);
                }
            };

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null || progress == null || !e.Data.StartsWith("out_time_us=", StringComparison.Ordinal))
                    return;

                if (long.TryParse(e.Data.AsSpan(12), out long micro) && micro >= 0)
                    progress.Report(Math.Clamp(micro / 1_000_000.0 / plan.Seconds, 0, 1));
            };

            process.Start();
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();

            using CancellationTokenRegistration registration = cancel.Register(() =>
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // Already finished.
                }
            });

            await process.WaitForExitAsync(CancellationToken.None);

            if (cancel.IsCancellationRequested)
            {
                TryDelete(output);
                return "Cancelled";
            }

            if (process.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
            {
                TryDelete(output);

                string text;

                lock (errors)
                    text = errors.ToString().Trim();

                // The last line is usually just "Conversion failed!": the reason is in the lines before it.
                string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0 && !l.StartsWith("frame=", StringComparison.Ordinal))
                    .ToArray();

                return lines.Length > 0 ? string.Join("  |  ", lines.TakeLast(3)) : "ffmpeg failed";
            }

            progress?.Report(1);
            return "";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
        finally
        {
            foreach (string file in plan.TempFiles)
                TryDelete(file);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Left behind: harmless.
        }
    }

    // ---------------------------------------------------------------- a picture of one moment

    /// <summary>A frame of a file at that second, no wider than the width given (null when it could not be read).</summary>
    public static async Task<Bitmap?> FrameAsync(string ffmpeg, string path, double second, int width, CancellationToken cancel)
    {
        try
        {
            using Process process = new()
            {
                StartInfo = new ProcessStartInfo(ffmpeg)
                {
                    Arguments = $"-hide_banner -loglevel error -nostdin -ss {Num(Math.Max(0, second))} -i {Quote(path)} -frames:v 1 " +
                                $"-vf scale='min({width},iw)':-2 -f image2pipe -vcodec png -",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();

            using MemoryStream bytes = new();
            Task<string> errors = process.StandardError.ReadToEndAsync();

            using CancellationTokenRegistration registration = cancel.Register(() =>
            {
                try
                {
                    process.Kill();
                }
                catch
                {
                    // Already finished.
                }
            });

            await process.StandardOutput.BaseStream.CopyToAsync(bytes, CancellationToken.None);
            await process.WaitForExitAsync(CancellationToken.None);
            await errors;

            if (cancel.IsCancellationRequested || bytes.Length == 0)
                return null;

            bytes.Position = 0;

            // Copied out of the stream so the picture does not depend on it.
            using Bitmap loaded = new(bytes);
            return new Bitmap(loaded);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The finished picture of the whole project at a second (everything on screen then), or null.</summary>
    public static async Task<Bitmap?> ProjectFrameAsync(string ffmpeg, EditProject project, double second, ExportOptions options,
        Func<EditItem, string?>? stickerImage, CancellationToken cancel)
    {
        string png = Path.Combine(Path.GetTempPath(), "um-frame-" + Guid.NewGuid().ToString("N") + ".png");

        try
        {
            ExportPlan plan = ProjectExport.Build(project, png, options with { Format = EditFormat.Mp4 }, stickerImage, second, frame: true);
            string error = await RunAsync(ffmpeg, plan, png, null, cancel);

            if (error.Length > 0 || !File.Exists(png))
                return null;

            using FileStream stream = File.OpenRead(png);
            using Bitmap loaded = new(stream);
            return new Bitmap(loaded);
        }
        catch
        {
            return null;
        }
        finally
        {
            TryDelete(png);
        }
    }

    // ---------------------------------------------------------------- naming

    /// <summary>"name-edited.mp4" next to the source (or in a chosen folder), never overwriting an earlier export.</summary>
    public static string OutputPath(string input, EditFormat format, string folder)
    {
        string extension = format switch { EditFormat.Gif => ".gif", EditFormat.Mp3 => ".mp3", _ => ".mp4" };
        string directory = !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : Path.GetDirectoryName(Path.GetFullPath(input))!;
        string name = Path.GetFileNameWithoutExtension(input) + "-edited";
        string path = Path.Combine(directory, name + extension);

        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(directory, $"{name}-{n}{extension}");

        return path;
    }
}
