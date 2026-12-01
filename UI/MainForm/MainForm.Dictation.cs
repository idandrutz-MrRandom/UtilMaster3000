using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// DICTATION (demo)  (Tools > Dictation, shortcut in Setup > Shortcuts)
// Speak and the words are typed into the window in front (or collected on the clipboard).
// Uses the speech recogniser that comes with Windows: offline, nothing is uploaded.
// ======================================================

public sealed partial class MainForm
{
    private readonly Dictation dictation = new();
    private readonly DictationText dictationText = new();
    private readonly StringBuilder dictated = new();
    private bool dictationWired;
    private string lastHeard = "";

    private static readonly string[] DictationOutputs = { "Type into the window in front", "Copy to the clipboard" };

    private void WireDictation()
    {
        if (dictationWired)
            return;

        dictationWired = true;

        dictation.Heard += phrase =>
        {
            try
            {
                BeginInvoke(new Action(() => DeliverDictation(phrase)));
            }
            catch (InvalidOperationException)
            {
                // Closing.
            }
        };

        dictation.Failed += message =>
        {
            try
            {
                BeginInvoke(new Action(() =>
                {
                    Toast("Dictation stopped: " + message, OffColor);

                    if (currentPage == "Dictation")
                        RefreshPage();
                }));
            }
            catch (InvalidOperationException)
            {
                // Closing.
            }
        };
    }

    private void ToggleDictation()
    {
        WireDictation();

        if (dictation.Listening)
        {
            StopDictation();
            return;
        }

        dictationText.Punctuation = settings.DictationPunctuation;
        dictationText.Reset();
        dictated.Clear();

        if (!dictation.Start(settings.DictationCulture, out string error))
        {
            Toast(error, OffColor);
            return;
        }

        Toast(settings.DictationOutput == 0 ? "Listening... speak, the words are typed" : "Listening... the words go to the clipboard",
            OnColor);

        if (currentPage == "Dictation")
            RefreshPage();
    }

    private void StopDictation()
    {
        dictation.Stop();

        if (settings.DictationOutput == 1 && dictated.Length > 0)
            CopyValue(dictated.ToString(), "Dictation copied");
        else
            Toast("Dictation stopped", OffColor);

        dictated.Clear();

        if (currentPage == "Dictation")
            RefreshPage();
    }

    // A phrase arrived (on the interface thread).
    private void DeliverDictation(string phrase)
    {
        if (!dictation.Listening)
            return;

        string text = dictationText.Prepare(phrase);

        if (text.Length == 0)
            return;

        lastHeard = text.Trim();

        if (settings.DictationOutput == 1)
            dictated.Append(text);
        else
            KeyInjector.TypeText(text);

        if (currentPage == "Dictation")
            RefreshPage();
    }

    // Opening the page finds the installed recognisers (not at start-up: it loads the speech library).
    private async void LoadRecognisers()
    {
        await Dictation.WarmUp();

        if (!IsDisposed && currentPage == "Dictation")
            RefreshPage();
    }

    private List<MenuEntry> BuildDictationPage()
    {
        List<(string Culture, string Name)> recognisers = Dictation.Recognisers();
        string state = $"Dictation: {(dictation.Listening ? "LISTENING" : "OFF")}";

        string none = Dictation.Known ? "none installed" : "checking...";

        string current = recognisers.FirstOrDefault(r => r.Culture.Equals(settings.DictationCulture, StringComparison.OrdinalIgnoreCase)).Name
                         ?? recognisers.FirstOrDefault().Name ?? none;

        List<MenuEntry> list = new()
        {
            new MenuEntry(0, "", state,
                run: () =>
                {
                    ToggleDictation();
                    RefreshPage();
                },
                expandText: state + NL +
                    "Click (or press the shortcut) to start listening to your microphone; click again to stop. " +
                    "What you say is typed into the window that is in front, wherever you are." + NL +
                    $"Shortcut: {KeyLabel("dictate")} (change it in Setup > Shortcuts)." + NL +
                    "This is a demo built on the speech recogniser that comes with Windows (offline). It is not Whisper, so " +
                    "expect mistakes with unusual words."),

            CaptureCycle("", "Language", recognisers.Select(r => r.Culture).DefaultIfEmpty("").ToArray(),
                () => string.IsNullOrEmpty(settings.DictationCulture) ? recognisers.FirstOrDefault().Culture ?? "" : settings.DictationCulture,
                v => settings.DictationCulture = v,
                v => recognisers.FirstOrDefault(r => r.Culture == v).Name ?? none,
                "The language you speak. Only languages with a speech recogniser installed in Windows are listed " +
                "(Windows Settings > Time & language > Speech)."),

            CaptureCycle("", "Output", new[] { 0, 1 },
                () => Math.Clamp(settings.DictationOutput, 0, 1), v => settings.DictationOutput = v, v => DictationOutputs[v],
                "Type = the words appear where your cursor is as you speak. Clipboard = they are collected and copied when you stop."),

            CaptureCycle("", "Spoken punctuation", new[] { true, false },
                () => settings.DictationPunctuation, v => settings.DictationPunctuation = v, v => OnOff(v),
                "Say 'comma', 'period', 'question mark', 'exclamation mark', 'colon', 'semicolon', 'new line' or 'new paragraph' " +
                "to get the mark. Sentences start with a capital letter."),

            Act("", "Choose the microphone (Windows sound settings)", () => OpenTarget("ms-settings:sound")),

            Info(lastHeard.Length > 0 ? "Heard: " + Trunc(lastHeard, 60) : "Recogniser: " + current),

            BackEntry()
        };

        return Renumber(list);
    }
}
