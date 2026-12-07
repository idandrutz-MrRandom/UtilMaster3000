using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// TYPING CONVERTER  (Setup -> Typing converter: the one place for everything about it)
// What happens to the letters you type, anywhere in Windows:
// Russian (the translator), Weird text (restyled letters), or nothing.
// ======================================================

public sealed partial class MainForm
{
    private static readonly string[] ModeNames = { "Letter conversion En -> Ru", "Weird text", "Off" };

    private ToolStripItem? trayTypingItem;

    // What the converter is called right now: every row, pop-up and menu that mentions it takes the name from here,
    // so choosing Weird text (or Off) changes it everywhere.
    private string TypingName => translator.Mode switch
    {
        TypingMode.Weird => "Weird text",
        TypingMode.Off => "Typing converter",
        _ => "Letter conversion En -> Ru"
    };

    private string TypingState => translator.Mode == TypingMode.Off ? "off" : $"{TypingName}, {OnOff(translator.Enabled)}";

    // Names kept outside the menu's pages (those are rebuilt when shown).
    private void NameTypingEverywhere()
    {
        if (trayTypingItem != null)
        {
            trayTypingItem.Text = $"{TypingName}: on / off";
            trayTypingItem.Enabled = translator.Mode != TypingMode.Off;
        }

        notification.Label = translator.ModeLabel;
    }

    // Setup, Text and Learn lead here.
    private MenuEntry TypingRow() => new(0, "\uE765", $"Typing converter: {TypingState}...", targetPage: "Typing",
        expandText: "Typing converter" + NL + "Everything about what happens to the letters you type: the mode, on / off, its shortcuts, " +
                    "converting the clipboard and how to use it.");

    private void NextTypingMode()
    {
        SetTypingMode((TypingMode)(((int)translator.Mode + 1) % 3));
        Toast($"Typing converter: {(translator.Mode == TypingMode.Off ? "off" : TypingName)}", translator.Mode == TypingMode.Off ? OffColor : OnColor);
    }

    private const string WeirdSentence = "The quick brown fox jumps over the lazy dog";

    // The shortcut / tray / menu all end up here.
    private void ToggleTyping()
    {
        if (translator.Mode == TypingMode.Off)
        {
            Toast("The typing converter is off. Pick a mode in Setup > Typing converter.", OffColor);
            return;
        }

        translator.Toggle();
    }

    private void SetTypingMode(TypingMode mode)
    {
        settings.TypingMode = (int)mode;
        SaveSettings();
        translator.SetMode(mode);
    }

    private void SetWeirdStyle(int style)
    {
        settings.WeirdStyle = style;
        translator.WeirdStyle = style;
        SaveSettings();
    }

    // The mode changed (always on the interface thread).
    private void OnTypingModeChanged(TypingMode mode)
    {
        NameTypingEverywhere();
        UpdateStatus(translator.Enabled);

        if (currentPage is "Setup" or "Typing" or "TypingStyles" or "Shortcuts" or "Text" or "Learn")
            RefreshPage();
    }

    private List<MenuEntry> BuildTypingPage()
    {
        TypingMode mode = translator.Mode;

        void Step(int direction) =>
            SetTypingMode((TypingMode)(((int)mode + direction + 3) % 3));

        string modeText = $"Mode: {ModeNames[(int)mode]}";

        List<MenuEntry> list = new()
        {
            new MenuEntry(0, "\uE765", modeText,
                run: () => Step(1), runAlt: () => Step(-1),
                expandText: modeText + NL +
                    "Letter conversion En -> Ru: English letters become Russian letters as you type (privet -> привет)." + NL +
                    "Weird text: your letters are restyled, like random case, other fonts or symbols." + NL +
                    "Off: the converter is disabled completely and no keyboard hook runs." + NL +
                    "Click = next, right-click = previous.")
        };

        if (mode == TypingMode.Off)
        {
            list.Add(Info("The converter is off. Pick a mode to use it."));
        }
        else
        {
            string now = $"Right now: {OnOff(translator.Enabled)}  (click to switch)";

            list.Add(new MenuEntry(0, "\uE7E8", now,
                run: () =>
                {
                    ToggleTyping();
                    RefreshPage();
                },
                expandText: now + NL + $"The shortcut is {FormatHotkey(toggleKey)} (tap it)."));
        }

        if (mode == TypingMode.Weird)
        {
            int style = Math.Clamp(settings.WeirdStyle, 0, TextStyler.StyleCount - 1);
            string sample = TextStyler.Sample(style);

            list.Add(new MenuEntry(0, "\uE8D2", $"Style: {TextStyler.StyleNames[style]}...",
                targetPage: "TypingStyles",
                expandText: $"Style: {TextStyler.StyleNames[style]}" + NL +
                    TextStyler.Apply(WeirdSentence, style, 4242) + NL +
                    "Click to pick another style."));

            list.Add(Info(sample));
        }

        list.Add(Info("SHORTCUTS"));
        list.Add(Act("\uE765", $"Switch it on / off:  {FormatHotkey(toggleKey)}", () => BeginHotkeyBinding(toggleKey)));
        list.Add(Act("\uE765", $"Next mode:  {KeyLabel("typing-mode")}", () => BeginShortcutBinding("typing-mode")));
        list.Add(new MenuEntry(0, "\uE765", $"Hold the on / off key to open the menu: {HoldLabel()}", command: "hold"));
        list.Add(new MenuEntry(0, "\uEA8F", "The pop-up when it switches...", targetPage: "Notifications"));

        list.Add(Info("CONVERT WHAT YOU COPIED"));
        list.Add(TextAction("\uE8AB", "Clipboard: English letters -> Russian", Transliterator.Convert));
        list.Add(TextAction("\uE8AB", "Clipboard: Russian -> English letters", Transliterator.ToLatin));

        int look = Math.Clamp(settings.WeirdStyle, 0, TextStyler.StyleCount - 1);
        list.Add(TextAction("\uE8D2", $"Clipboard: weird text ({TextStyler.StyleNames[look]})", text => TextStyler.Apply(text, look, 4242)));

        list.Add(Info("HELP"));
        list.Add(Act("\uE946", "How to use it", () => Say("Typing converter",
            "Letter conversion En -> Ru turns the English (Latin) letters you type into Russian (Cyrillic) letters, in any application " +
            "(privet -> привет, shchuka -> щука). Weird text restyles your letters instead.\n\n" +
            $"Tap {FormatHotkey(toggleKey)} to switch it on or off; hold it ({HoldLabel()}) to open the menu without switching.")));
        list.Add(Act("\uE8D2", "Alphabet (which letters become which)", () => Say("Alphabet", Transliterator.DescribeAlphabet())));

        list.Add(BackEntry());

        return Renumber(list);
    }

    private List<MenuEntry> BuildTypingStylesPage()
    {
        int current = Math.Clamp(settings.WeirdStyle, 0, TextStyler.StyleCount - 1);
        List<MenuEntry> list = new();

        for (int i = 0; i < TextStyler.StyleCount; i++)
        {
            int style = i;
            bool active = style == current && translator.Mode == TypingMode.Weird;

            string label = $"{(active ? "● " : "")}{TextStyler.StyleNames[style]}   {TextStyler.Sample(style, "Hello")}";

            list.Add(new MenuEntry(0, "\uE8D2", label,
                run: () =>
                {
                    SetWeirdStyle(style);

                    if (translator.Mode != TypingMode.Weird)
                        SetTypingMode(TypingMode.Weird);
                    else
                        RefreshPage();

                    Toast($"Weird text: {TextStyler.StyleNames[style]}", OnColor);
                },
                expandText: TextStyler.StyleNames[style] + NL +
                    TextStyler.Apply(WeirdSentence, style, 4242) + NL +
                    "Click to use this style."));
        }

        list.Add(BackEntry());

        return Renumber(list);
    }
}
