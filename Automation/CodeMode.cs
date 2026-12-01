using System.Runtime.InteropServices;
using System.Text;

namespace UtilMaster3000;

// ======================================================
// CODE MODE
// Two helpers that work in any program:
//   * Live: while it is on, the line you type is checked when you press Enter and the missing
//     ";" (C#) or "then" / "do" (Luau) is added first. Only installs a keyboard hook while on.
//   * Format: copies the selection (or everything when nothing is selected), runs the code
//     prettier on it and pastes the result back. The clipboard you had is put back afterwards.
// ======================================================

internal sealed class CodeMode : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const uint LLKHF_INJECTED = 0x10;

    private const int MaxLine = 400;

    private readonly HookProc callback;
    private readonly StringBuilder line = new();
    private readonly HashSet<int> swallowed = new();
    private IntPtr hook;

    public bool Live => hook != IntPtr.Zero;

    public CodeLanguage Language { get; set; }

    /// <summary>What was added to a line (raised inside the hook: hand over to the UI thread).</summary>
    public event Action<string>? Completed;

    public CodeMode()
    {
        callback = HookCallback;
    }

    public void SetLive(bool on)
    {
        line.Clear();
        swallowed.Clear();

        if (on && hook == IntPtr.Zero)
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, callback, GetModuleHandle(null), 0);
        else if (!on && hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0)
            return CallNextHookEx(hook, code, wParam, lParam);

        try
        {
            int message = wParam.ToInt32();
            bool down = message is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool up = message is WM_KEYUP or WM_SYSKEYUP;

            KBDLLHOOKSTRUCT key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

            // Keys this program sent itself.
            if ((key.flags & LLKHF_INJECTED) != 0)
                return CallNextHookEx(hook, code, wParam, lParam);

            int vk = (int)key.vkCode;

            if (up && swallowed.Remove(vk))
                return (IntPtr)1;

            if (!down)
                return CallNextHookEx(hook, code, wParam, lParam);

            if (IsOwnWindowForeground() || KeyInjector.IsDown(KeyInjector.VkControl) ||
                KeyInjector.IsDown(KeyInjector.VkMenu) || KeyInjector.IsDown(KeyInjector.VkLWin))
            {
                line.Clear();
                return CallNextHookEx(hook, code, wParam, lParam);
            }

            switch (vk)
            {
                case KeyInjector.VkReturn:
                {
                    string typed = line.ToString();
                    line.Clear();

                    string add = CodeFormatter.Complete(typed, Language);

                    if (add.Length > 0 && KeyInjector.FinishLine(add))
                    {
                        swallowed.Add(vk);
                        Completed?.Invoke(add);
                        return (IntPtr)1;
                    }

                    break;
                }

                case 0x08: // Backspace
                    if (line.Length > 0)
                        line.Length--;
                    break;

                case 0x10 or 0xA0 or 0xA1 or 0x14: // Shift, Caps Lock
                    break;

                // The caret moved or something was completed for us: the line is no longer known.
                case 0x09 or 0x1B or 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2E:
                    line.Clear();
                    break;

                default:
                {
                    char c = CharFor(key);

                    if (c == '\0')
                        line.Clear();
                    else if (line.Length < MaxLine)
                        line.Append(c);

                    break;
                }
            }
        }
        catch
        {
            // Never block a key because of a mistake here.
            line.Clear();
        }

        return CallNextHookEx(hook, code, wParam, lParam);
    }

    private static char CharFor(KBDLLHOOKSTRUCT key)
    {
        byte[] state = new byte[256];

        state[0x10] = (byte)(KeyInjector.IsDown(KeyInjector.VkShift) ? 0x80 : 0);
        state[0x14] = (byte)(GetKeyState(0x14) & 1);

        IntPtr foreground = GetForegroundWindow();
        uint thread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
        StringBuilder text = new(4);

        int result = ToUnicodeEx(key.vkCode, key.scanCode, state, text, text.Capacity, 4, GetKeyboardLayout(thread));

        return result == 1 && !char.IsControl(text[0]) ? text[0] : '\0';
    }

    private static bool IsOwnWindowForeground()
    {
        IntPtr window = GetForegroundWindow();

        if (window == IntPtr.Zero)
            return false;

        GetWindowThreadProcessId(window, out uint processId);
        return processId == (uint)Environment.ProcessId;
    }

    public void Dispose()
    {
        SetLive(false);
        GC.KeepAlive(callback);
    }

    // ---------------------------------------------------------------- format the selection

    /// <summary>Formats what is selected in the program in front (everything when nothing is). Returns a message.</summary>
    public static async Task<string> FormatSelectionAsync(CodeLanguage language, int indent)
    {
        // The shortcut's own keys must be up, or the copy would become Ctrl + Alt + C.
        for (int i = 0; i < 40 && KeyInjector.ModifierHeld(); i++)
            await Task.Delay(25);

        ClipboardSnapshot saved = ClipboardSnapshot.Take();

        try
        {
            string marker = "​" + Guid.NewGuid().ToString("N");
            bool everything = false;
            string? text = await CopyAsync(marker);

            if (text == null)
            {
                KeyInjector.Chord(KeyInjector.VkControl, 'A');
                await Task.Delay(70);
                text = await CopyAsync(marker);
                everything = true;
            }

            if (string.IsNullOrWhiteSpace(text))
                return "Nothing to format: click into the code first";

            CodeResult result = CodeFormatter.Format(text, language, indent);
            string warning = result.Warnings.Count > 0 ? "  (" + result.Warnings[0] + ")" : "";

            if (result.Text == text)
            {
                if (everything)
                    KeyInjector.Tap(0x27); // Right: drop the selection

                return "Already tidy" + warning;
            }

            Retry(() => Clipboard.SetText(result.Text));
            await Task.Delay(50);
            KeyInjector.Chord(KeyInjector.VkControl, 'V');
            await Task.Delay(300);

            return "Code formatted" + warning;
        }
        finally
        {
            saved.Restore();
        }
    }

    // Ctrl + C, then waits for something other than the marker to arrive on the clipboard.
    private static async Task<string?> CopyAsync(string marker)
    {
        Retry(() => Clipboard.SetText(marker));
        KeyInjector.Chord(KeyInjector.VkControl, 'C');

        for (int i = 0; i < 24; i++)
        {
            await Task.Delay(25);

            string? now = null;

            try
            {
                if (Clipboard.ContainsText())
                    now = Clipboard.GetText();
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Busy: look again.
            }

            if (!string.IsNullOrEmpty(now) && now != marker)
                return now;
        }

        return null;
    }

    private static void Retry(Action action)
    {
        for (int i = 0; i < 8; i++)
        {
            try
            {
                action();
                return;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                Thread.Sleep(20);
            }
        }
    }

    // The clipboard as it was (text, a picture or files) so a format does not lose what you copied.
    private sealed class ClipboardSnapshot
    {
        private string? text;
        private Image? image;
        private string[]? files;

        public static ClipboardSnapshot Take()
        {
            ClipboardSnapshot s = new();

            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    s.files = Clipboard.GetFileDropList().Cast<string>().ToArray();
                }
                else if (Clipboard.ContainsImage())
                {
                    using Image? original = Clipboard.GetImage();
                    s.image = original == null ? null : new Bitmap(original);
                }
                else if (Clipboard.ContainsText())
                {
                    s.text = Clipboard.GetText();
                }
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Could not read it: nothing to put back.
            }

            return s;
        }

        public void Restore()
        {
            if (files != null)
            {
                System.Collections.Specialized.StringCollection list = new();
                list.AddRange(files);
                Retry(() => Clipboard.SetFileDropList(list));
            }
            else if (image != null)
            {
                Retry(() => Clipboard.SetImage(image));
            }
            else if (text != null)
            {
                Retry(() => Clipboard.SetText(text));
            }
        }
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint thread);

    [DllImport("user32.dll")]
    private static extern int ToUnicodeEx(
        uint virtualKey, uint scanCode, byte[] state, [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,
        int size, uint flags, IntPtr layout);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? name);
}
