using System.Speech.Recognition;
using System.Text;
using System.Text.RegularExpressions;

namespace UtilMaster3000;

// ======================================================
// DICTATION  (a demo of "speak and it types")
// Listens to the PC's default microphone with the speech recogniser that comes with Windows
// (offline, nothing is uploaded) and hands over the words as text. It is not Whisper: accuracy
// depends on the Windows recogniser of the chosen language.
//
//   Dictation d = new();
//   d.Heard += text => ...;                // a phrase was recognised (worker thread)
//   d.Start("en-US", out string error);    // false + error when there is no microphone / recogniser
// ======================================================

internal sealed class Dictation : IDisposable
{
    private SpeechRecognitionEngine? engine;

    public bool Listening { get; private set; }

    /// <summary>0 - 100, how loud the microphone is right now.</summary>
    public int Level { get; private set; }

    /// <summary>A phrase was understood (raised on a worker thread).</summary>
    public event Action<string>? Heard;

    /// <summary>The recogniser stopped by itself (the microphone was unplugged ...).</summary>
    public event Action<string>? Failed;

    /// <summary>The installed recognisers: culture name (en-US) and its display name.</summary>
    private static volatile List<(string Culture, string Name)>? installed;

    /// <summary>True once the installed recognisers have been looked up (see <see cref="WarmUp"/>).</summary>
    public static bool Known => installed != null;

    /// <summary>The installed recognisers so far: empty until <see cref="WarmUp"/> has finished. Never blocks.</summary>
    public static List<(string Culture, string Name)> Recognisers() => installed ?? new List<(string, string)>();

    /// <summary>
    /// Looks the recognisers up on a worker thread. It loads the speech library and reads the registry,
    /// so it is only done when the Dictation page is opened, never at start-up.
    /// </summary>
    public static Task WarmUp()
    {
        if (installed != null)
            return Task.CompletedTask;

        return Task.Run(() =>
        {
            try
            {
                installed = SpeechRecognitionEngine.InstalledRecognizers()
                    .Select(r => (r.Culture.Name, r.Culture.EnglishName))
                    .ToList();
            }
            catch
            {
                installed = new List<(string, string)>();
            }
        });
    }

    /// <param name="wavFile">Listen to a recording instead of the microphone (used by the tests).</param>
    public bool Start(string culture, out string error, string? wavFile = null)
    {
        error = "";

        if (Listening)
            return true;

        try
        {
            RecognizerInfo? info = SpeechRecognitionEngine.InstalledRecognizers()
                .FirstOrDefault(r => r.Culture.Name.Equals(culture, StringComparison.OrdinalIgnoreCase))
                ?? SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault();

            if (info == null)
            {
                error = "No speech recogniser is installed (Windows Settings > Time & language > Speech)";
                return false;
            }

            engine = new SpeechRecognitionEngine(info);
            engine.LoadGrammar(new DictationGrammar());
            if (wavFile != null)
                engine.SetInputToWaveFile(wavFile);
            else
                engine.SetInputToDefaultAudioDevice();

            engine.SpeechRecognized += (_, e) =>
            {
                // Very low confidence is mostly background noise being mistaken for words
                // (the Windows dictation grammar is always modest: normal speech scores 0.2 - 0.6).
                if (e.Result.Confidence >= 0.15f && e.Result.Text.Length > 0)
                    Heard?.Invoke(e.Result.Text);
            };

            engine.AudioLevelUpdated += (_, e) => Level = e.AudioLevel;

            engine.RecognizeCompleted += (_, e) =>
            {
                if (Listening && e.Error != null)
                {
                    Listening = false;
                    Failed?.Invoke(e.Error.Message);
                }
            };

            engine.RecognizeAsync(RecognizeMode.Multiple);
            Listening = true;
            return true;
        }
        catch (InvalidOperationException)
        {
            error = "No microphone found (check Windows Settings > System > Sound > Input)";
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        Stop();
        return false;
    }

    public void Stop()
    {
        Listening = false;
        Level = 0;

        try
        {
            engine?.RecognizeAsyncCancel();
            engine?.Dispose();
        }
        catch
        {
            // Already stopped.
        }

        engine = null;
    }

    public void Dispose() => Stop();
}

// Turns what was said into what gets typed: spoken punctuation, spacing and capital letters.
internal sealed class DictationText
{
    private static readonly (Regex Spoken, string Mark, bool NewLine)[] Marks =
    {
        (new Regex(@"\bnew paragraph\b", RegexOptions.IgnoreCase), "\n\n", true),
        (new Regex(@"\bnew line\b", RegexOptions.IgnoreCase), "\n", true),
        (new Regex(@"\bquestion mark\b", RegexOptions.IgnoreCase), "?", false),
        (new Regex(@"\bexclamation (mark|point)\b", RegexOptions.IgnoreCase), "!", false),
        (new Regex(@"\b(full stop|period)\b", RegexOptions.IgnoreCase), ".", false),
        (new Regex(@"\bsemicolon\b", RegexOptions.IgnoreCase), ";", false),
        (new Regex(@"\bcolon\b", RegexOptions.IgnoreCase), ":", false),
        (new Regex(@"\bcomma\b", RegexOptions.IgnoreCase), ",", false)
    };

    private bool sentenceStart = true;
    private bool anythingTyped;
    private bool afterBreak = true;

    public bool Punctuation { get; set; } = true;

    public void Reset()
    {
        sentenceStart = true;
        anythingTyped = false;
        afterBreak = true;
    }

    /// <summary>The text to type for one recognised phrase ("" when nothing).</summary>
    public string Prepare(string phrase)
    {
        string text = phrase.Trim();

        if (text.Length == 0)
            return "";

        if (Punctuation)
        {
            foreach ((Regex spoken, string mark, bool _) in Marks)
                text = spoken.Replace(text, "\u0001" + mark + "\u0001");

            // "hello \u0001,\u0001 world" -> "hello, world"
            text = Regex.Replace(text, @"\s*\u0001([,.;:?!])\u0001\s*", "$1 ");
            text = Regex.Replace(text, @"\s*\u0001(\n+)\u0001\s*", "$1");
            text = text.Replace("\u0001", "");
        }

        StringBuilder sb = new();
        bool capital = sentenceStart;

        foreach (char c in text)
        {
            if (capital && char.IsLetter(c))
            {
                sb.Append(char.ToUpper(c));
                capital = false;
            }
            else
            {
                sb.Append(c);

                if (!char.IsWhiteSpace(c) && c is not ('.' or '?' or '!' or '\n'))
                    capital = false;

                if (c is '.' or '?' or '!' or '\n')
                    capital = true;
            }
        }

        string result = sb.ToString().TrimEnd(' ');

        if (result.Length == 0)
            return "";

        // A new phrase starts after a space, except at the start or after a line break.
        string lead = anythingTyped && !afterBreak && !char.IsPunctuation(result[0]) && !char.IsWhiteSpace(result[0]) ? " " : "";

        char last = result[^1];
        sentenceStart = last is '.' or '?' or '!' or '\n';
        afterBreak = last == '\n';
        anythingTyped = true;

        return lead + result;
    }
}
