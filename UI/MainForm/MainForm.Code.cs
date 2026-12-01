using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// CODE MODE  (Tools > Code mode, shortcuts in Setup > Shortcuts)
// A code prettier for C# and Luau that works in any program:
//  * on / off (a shortcut, like the En -> Ru one): while on, pressing Enter adds the missing ";"
//    (C#) or "then" / "do" (Luau) to the line you just typed
//  * format: tidies the selected code (or everything) in the window in front
//  * format the clipboard text
// ======================================================

public sealed partial class MainForm
{
    private readonly CodeMode codeMode = new();
    private bool formattingCode;

    private CodeLanguage CodeLang => (CodeLanguage)Math.Clamp(settings.CodeLanguage, 0, CodeFormatter.LanguageNames.Length - 1);

    private int CodeIndent => CodeLang == CodeLanguage.Luau
        ? Math.Clamp(settings.CodeIndentLuau, 0, 2)
        : Math.Clamp(settings.CodeIndentCSharp, 0, 2);

    private void ToggleCodeMode()
    {
        codeMode.Language = CodeLang;
        codeMode.SetLive(!codeMode.Live);

        Toast(codeMode.Live
            ? $"Code mode ON ({CodeFormatter.LanguageNames[(int)CodeLang]}): ';' is added when you press Enter"
            : "Code mode OFF", codeMode.Live ? OnColor : OffColor);

        if (currentPage is "Code" or "Tools" or "Text")
            RefreshPage();
    }

    // Formats the selection (or everything) of the window the user is in.
    private async void FormatCodeInFront()
    {
        if (formattingCode)
            return;

        formattingCode = true;

        // What the format copies and pastes must not fill the clipboard history.
        bool wasPaused = clipboardPaused;
        clipboardPaused = true;

        try
        {
            if (Visible)
            {
                HideToTray();
                await Task.Delay(350);
            }

            string message = await CodeMode.FormatSelectionAsync(CodeLang, CodeIndent);

            if (!IsDisposed)
                Toast(message, OnColor);
        }
        catch (Exception ex)
        {
            Toast("Could not format: " + ex.Message, OffColor);
        }
        finally
        {
            await Task.Delay(600);
            clipboardPaused = wasPaused;
            formattingCode = false;
        }
    }

    private void FormatClipboardCode()
    {
        string text;

        try
        {
            if (!Clipboard.ContainsText())
            {
                Toast("The clipboard has no text", OffColor);
                return;
            }

            text = Clipboard.GetText();
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Toast("The clipboard is busy, try again", OffColor);
            return;
        }

        CodeResult result = CodeFormatter.Format(text, CodeLang, CodeIndent);

        if (result.Text == text)
        {
            Toast("Already tidy", OnColor);
            return;
        }

        CopyValue(result.Text, result.Warnings.Count == 0 ? "Formatted code copied" : "Formatted code copied (" + result.Warnings[0] + ")");
    }

    private List<MenuEntry> BuildCodePage()
    {
        string language = CodeFormatter.LanguageNames[(int)CodeLang];
        string state = $"Code mode: {OnOff(codeMode.Live)}";

        List<MenuEntry> list = new()
        {
            new MenuEntry(0, "", state,
                run: ToggleCodeMode,
                expandText: state + NL +
                    "While it is on, the line you type gets what it is missing when you press Enter: a ';' at the end of a C# statement, " +
                    "'then' after a Luau if, 'do' after a Luau for / while. Plain text (chat messages) is left alone." + NL +
                    $"Shortcut: {KeyLabel("code-toggle")} (change it in Setup > Shortcuts)."),

            CaptureCycle("", "Language", new[] { 0, 1 },
                () => (int)CodeLang, v =>
                {
                    settings.CodeLanguage = v;
                    codeMode.Language = (CodeLanguage)v;
                },
                v => CodeFormatter.LanguageNames[v],
                "The language of the code. Code mode and Format both follow it."),

            CaptureCycle("", $"Indent ({language})", new[] { 0, 1, 2 },
                () => CodeIndent, v =>
                {
                    if (CodeLang == CodeLanguage.Luau)
                        settings.CodeIndentLuau = v;
                    else
                        settings.CodeIndentCSharp = v;
                },
                v => CodeFormatter.IndentNames[v],
                "How a new level is indented. Each language remembers its own choice (Luau: tabs, C#: 4 spaces)."),

            new MenuEntry(0, "", "Format what is selected now",
                run: FormatCodeInFront,
                expandText: "Format what is selected now" + NL +
                    "Tidies the selected code in the window you were in (everything when nothing is selected): indentation, spacing, " +
                    "braces on their own line (C#), missing ';' (C#) or 'then' / 'do' (Luau), '!=' '&&' '||' to Luau's '~=' 'and' 'or'." + NL +
                    $"Shortcut: {KeyLabel("code-format")}. Your clipboard is put back afterwards."),

            new MenuEntry(0, "", "Format the clipboard text", run: FormatClipboardCode,
                expandText: "Takes the text on the clipboard, tidies it as " + language + " code and puts it back on the clipboard."),

            Info($"On / off {KeyLabel("code-toggle")}    Format {KeyLabel("code-format")}"),

            BackEntry()
        };

        return Renumber(list);
    }
}
