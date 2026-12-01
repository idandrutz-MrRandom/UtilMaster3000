using System.Diagnostics;
using System.IO;
using System.Speech.Recognition;

namespace UtilMaster3000;

// ======================================================
// AUTO CAPTIONS
// Listens to the sound of a clip with the speech recogniser that comes with Windows (offline, nothing is
// uploaded) and returns what was said with the time it was said, ready to become text on the timeline.
// Accuracy is that of the Windows recogniser of the language you pick.
//
//   List<AutoCaptions.Caption> lines = await AutoCaptions.TranscribeAsync(ffmpeg, path, from, length, "en-US", token);
// ======================================================

internal static class AutoCaptions
{
    public sealed record Caption(double Start, double End, string Text);

    private const int MaxCharacters = 38;

    public static async Task<List<Caption>> TranscribeAsync(string ffmpeg, string path, double from, double length, string culture, CancellationToken cancel)
    {
        string wav = Path.Combine(Path.GetTempPath(), "um-captions-" + Guid.NewGuid().ToString("N") + ".wav");

        try
        {
            // The sound as the recogniser likes it: 16 kHz, one channel.
            using (Process convert = Process.Start(new ProcessStartInfo(ffmpeg)
            {
                Arguments = $"-hide_banner -loglevel error -y -nostdin -ss {from.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} " +
                            $"-t {length.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} -i \"{path}\" -vn -ac 1 -ar 16000 -f wav \"{wav}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            })!)
            {
                await convert.WaitForExitAsync(cancel);
            }

            if (!File.Exists(wav) || new FileInfo(wav).Length < 2000)
                return new List<Caption>();

            RecognizerInfo? info = SpeechRecognitionEngine.InstalledRecognizers()
                .FirstOrDefault(r => r.Culture.Name.Equals(culture, StringComparison.OrdinalIgnoreCase))
                ?? SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault();

            if (info == null)
                throw new InvalidOperationException("No speech recogniser is installed (Windows Settings > Time & language > Speech)");

            List<Caption> lines = new();
            TaskCompletionSource done = new();

            using SpeechRecognitionEngine engine = new(info);
            engine.LoadGrammar(new DictationGrammar());
            engine.SetInputToWaveFile(wav);

            engine.SpeechRecognized += (_, e) =>
            {
                if (e.Result.Confidence < 0.12f || e.Result.Text.Trim().Length == 0)
                    return;

                double start = e.Result.Audio?.AudioPosition.TotalSeconds ?? lines.LastOrDefault()?.End ?? 0;
                double span = e.Result.Audio?.Duration.TotalSeconds ?? Math.Max(1, e.Result.Text.Length / 14.0);

                lock (lines)
                    lines.AddRange(Split(e.Result.Text.Trim(), start, Math.Max(0.5, span)));
            };

            engine.RecognizeCompleted += (_, _) => done.TrySetResult();
            engine.RecognizeAsync(RecognizeMode.Multiple);

            using (cancel.Register(() =>
            {
                engine.RecognizeAsyncCancel();
                done.TrySetCanceled();
            }))
            {
                await done.Task;
            }

            lock (lines)
                return lines.OrderBy(l => l.Start).ToList();
        }
        finally
        {
            try
            {
                File.Delete(wav);
            }
            catch
            {
                // Left behind: harmless.
            }
        }
    }

    // A long sentence becomes several short lines, the time shared by their length.
    private static IEnumerable<Caption> Split(string text, double start, double span)
    {
        List<string> parts = new();
        string current = "";

        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Length > 0 && current.Length + 1 + word.Length > MaxCharacters)
            {
                parts.Add(current);
                current = word;
            }
            else
            {
                current = current.Length == 0 ? word : current + " " + word;
            }
        }

        if (current.Length > 0)
            parts.Add(current);

        int total = Math.Max(1, parts.Sum(p => p.Length));
        double at = start;

        foreach (string part in parts)
        {
            double share = span * part.Length / total;
            yield return new Caption(at, at + share, part);
            at += share;
        }
    }
}
