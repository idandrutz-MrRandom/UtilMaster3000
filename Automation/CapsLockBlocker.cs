using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// DISABLE CAPS LOCK  (Setup > Disable Caps Lock)
// Two ways. "Capitals only" (KeepKey): the key reaches programs and games as always, and the capital letters it switched on
// are switched off again right after you let go (Windows has no way to deliver the key without it also switching capitals on,
// so this takes a second, quick press that programs see too). While a game is in front nothing is added at all: capitals are
// switched off when you leave it, or as its chat is opened (Enter or /). "Whole key": the key does nothing anywhere.
// Only installs a keyboard hook while on; keys this program sends itself pass through.
//   CapsLockBlocker blocker = new() { KeepKey = true, InGame = ... };  blocker.SetOn(true);  ...  blocker.SetOn(false);
// ======================================================

internal sealed class CapsLockBlocker : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int VK_CAPITAL = 0x14;
    private const int VK_SHIFT = 0x10;
    private const uint LLKHF_INJECTED = 0x10;

    private readonly HookProc callback;
    private IntPtr hook;
    private readonly System.Windows.Forms.Timer soon = new() { Interval = 15 };
    private bool down, capitalsOn;      // the key is held; capitals are (still) on and have to be switched off

    public CapsLockBlocker()
    {
        callback = HookCallback;
        soon.Tick += (_, _) => Settle();
    }

    /// <summary>The key still works as a button; only the capital letters are undone.</summary>
    public bool KeepKey { get; set; } = true;

    /// <summary>True while a game is in front: nothing is added to its keys.</summary>
    public Func<bool> InGame { get; set; } = () => false;

    // (replaced by tests, so nothing is ever typed by one)
    internal Action<int> Tap { get; set; } = vk => KeyInjector.Tap(vk);
    internal Func<bool> ReadCaps { get; set; } = () => (GetKeyState(VK_CAPITAL) & 1) != 0;

    // With Windows' "press Shift to turn Caps Lock off", the Caps Lock key only ever turns it on.
    internal Func<bool> ShiftTurnsOff { get; set; } = () =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Keyboard Layout", "Attributes", 0) is int flags && (flags & 0x10000) != 0;

    /// <summary>True while Caps Lock is being handled.</summary>
    public bool On => hook != IntPtr.Zero;

    /// <summary>Starts or stops. Turning it on also switches capitals off when they were on.</summary>
    public void SetOn(bool on)
    {
        if (on && hook == IntPtr.Zero)
        {
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, callback, GetModuleHandle(null), 0);

            // Capitals already on: switched off once (this press is ours, so the hook lets it through).
            if (hook != IntPtr.Zero && ReadCaps())
                SwitchOff();
        }
        else if (!on && hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
            soon.Stop();
            down = capitalsOn = false;
        }
    }

    private void SwitchOff() => Tap(ShiftTurnsOff() ? VK_SHIFT : VK_CAPITAL);

    // After the key was let go: switch capitals off, unless a game is in front (then as soon as it is not).
    private void Settle()
    {
        if (!capitalsOn)
        {
            soon.Stop();
            return;
        }

        if (InGame())
        {
            soon.Interval = 250;        // (looked at again now and then until the game is left)
            return;
        }

        soon.Stop();
        capitalsOn = false;
        SwitchOff();
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            try
            {
                KBDLLHOOKSTRUCT key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                bool pressed = (int)wParam is 0x100 or 0x104;

                if (key.vkCode == VK_CAPITAL && (key.flags & LLKHF_INJECTED) == 0)
                {
                    // The old way: the press and the release are swallowed.
                    if (!KeepKey)
                        return (IntPtr)1;

                    if (pressed)
                    {
                        if (!down)          // (a held key repeats: it switched only once)
                        {
                            // Read before Windows acts on this press: it will turn the capitals the other way
                            // (or, with "Shift turns it off", on).
                            down = true;
                            capitalsOn = ShiftTurnsOff() || !ReadCaps();
                            soon.Stop();
                        }
                    }
                    else
                    {
                        down = false;

                        if (capitalsOn)
                        {
                            soon.Interval = 15;
                            soon.Start();
                        }
                    }
                }
                else if (pressed && capitalsOn && !down && key.vkCode is 0x0D or 0xBF && (key.flags & LLKHF_INJECTED) == 0 && InGame())
                {
                    // A game's chat is being opened: no capitals in it.
                    capitalsOn = false;
                    soon.Stop();
                    SwitchOff();
                }
            }
            catch
            {
                // A hook must never throw: let the key through.
            }
        }

        return CallNextHookEx(hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        SetOn(false);
        soon.Dispose();
    }

    // ---- Windows ----

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr extra;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vk);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
