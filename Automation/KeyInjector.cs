using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// KEY INJECTOR
// Types text and presses keys in whatever window is in front (SendInput).
// Used by Code mode (format a selection, add ";" on Enter) and by dictation.
//
//   KeyInjector.TypeText("hello\nworld");
//   KeyInjector.Chord(KeyInjector.VkControl, 'C');      // Ctrl + C
// ======================================================

internal static class KeyInjector
{
    public const int VkReturn = 0x0D;
    public const int VkTab = 0x09;
    public const int VkShift = 0x10;
    public const int VkControl = 0x11;
    public const int VkMenu = 0x12;
    public const int VkEnd = 0x23;
    public const int VkLWin = 0x5B;

    private const uint InputKeyboard = 1;
    private const uint KeyUp = 0x0002;
    private const uint Unicode = 0x0004;

    private static INPUT Key(int vk, bool up) => new()
    {
        type = InputKeyboard,
        U = new INPUTUNION { ki = new KEYBDINPUT { wVk = (ushort)vk, dwFlags = up ? KeyUp : 0 } }
    };

    private static INPUT Char(char c, bool up) => new()
    {
        type = InputKeyboard,
        U = new INPUTUNION { ki = new KEYBDINPUT { wScan = c, dwFlags = Unicode | (up ? KeyUp : 0) } }
    };

    private static bool Send(List<INPUT> inputs)
    {
        if (inputs.Count == 0)
            return true;

        INPUT[] array = inputs.ToArray();
        return SendInput((uint)array.Length, array, Marshal.SizeOf<INPUT>()) == array.Length;
    }

    public static bool Tap(int vk) => Send(new List<INPUT> { Key(vk, false), Key(vk, true) });

    /// <summary>A modifier held while one key is tapped (Ctrl + C, Ctrl + V ...).</summary>
    public static bool Chord(int modifier, int vk) => Send(new List<INPUT>
    {
        Key(modifier, false), Key(vk, false), Key(vk, true), Key(modifier, true)
    });

    /// <summary>Types text as if it was typed; line breaks press Enter, tabs press Tab.</summary>
    public static bool TypeText(string text)
    {
        List<INPUT> inputs = new(text.Length * 2);

        foreach (char c in text)
        {
            if (c == '\r')
                continue;

            if (c == '\n')
            {
                inputs.Add(Key(VkReturn, false));
                inputs.Add(Key(VkReturn, true));
            }
            else if (c == '\t')
            {
                inputs.Add(Key(VkTab, false));
                inputs.Add(Key(VkTab, true));
            }
            else
            {
                inputs.Add(Char(c, false));
                inputs.Add(Char(c, true));
            }
        }

        return Send(inputs);
    }

    /// <summary>Types text, then Enter (what Code mode does after adding the missing ";").</summary>
    public static bool FinishLine(string add)
    {
        List<INPUT> inputs = new() { Key(VkEnd, false), Key(VkEnd, true) };

        foreach (char c in add)
        {
            inputs.Add(Char(c, false));
            inputs.Add(Char(c, true));
        }

        inputs.Add(Key(VkReturn, false));
        inputs.Add(Key(VkReturn, true));

        return Send(inputs);
    }

    /// <summary>True while Ctrl, Alt, Shift or Windows is held down.</summary>
    public static bool ModifierHeld() =>
        IsDown(VkControl) || IsDown(VkMenu) || IsDown(VkShift) || IsDown(VkLWin) || IsDown(0x5C);

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
