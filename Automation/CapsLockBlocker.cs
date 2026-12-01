using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// DISABLE CAPS LOCK  (Setup > Disable Caps Lock)
// While it is on, the Caps Lock key does nothing in any program: its key presses are swallowed before Windows sees them, so
// the light never comes on and you never type IN CAPITALS by accident. If Caps Lock is already on when this is turned on it
// is switched off once. Only installs a keyboard hook while on (like Code mode); keys this program sends itself pass through.
//   CapsLockBlocker blocker = new();  blocker.SetOn(true);  ...  blocker.SetOn(false);
// ======================================================

internal sealed class CapsLockBlocker : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int VK_CAPITAL = 0x14;
    private const uint LLKHF_INJECTED = 0x10;

    private readonly HookProc callback;
    private IntPtr hook;

    public CapsLockBlocker()
    {
        callback = HookCallback;
    }

    /// <summary>True while Caps Lock is being blocked.</summary>
    public bool On => hook != IntPtr.Zero;

    /// <summary>Starts or stops blocking. Turning it on also switches Caps Lock off when it was on.</summary>
    public void SetOn(bool on)
    {
        if (on && hook == IntPtr.Zero)
        {
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, callback, GetModuleHandle(null), 0);

            // Caps Lock was already on: press it once (this press is ours, so the hook lets it through).
            if (hook != IntPtr.Zero && (GetKeyState(VK_CAPITAL) & 1) != 0)
                KeyInjector.Tap(VK_CAPITAL);
        }
        else if (!on && hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            try
            {
                KBDLLHOOKSTRUCT key = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

                // Both the press and the release of the real key are swallowed; keys sent by a program pass.
                if (key.vkCode == VK_CAPITAL && (key.flags & LLKHF_INJECTED) == 0)
                    return (IntPtr)1;
            }
            catch
            {
                // A hook must never throw: let the key through.
            }
        }

        return CallNextHookEx(hook, code, wParam, lParam);
    }

    public void Dispose() => SetOn(false);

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
