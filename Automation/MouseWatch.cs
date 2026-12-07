using System;
using System.Drawing;
using System.Runtime.InteropServices;
using UtilMaster3000.Ui;

namespace UtilMaster3000;

// ======================================================
// MOUSE WATCH  (tells the pointer effects where the mouse is and when it clicks)
// A low-level hook that only looks: every event goes on unchanged. It must live on a thread that pumps messages and does little
// else, so it is made on the effects' own thread:
//   new PointerEffects(look, listen: fx => new MouseWatch(fx));
// ======================================================

internal sealed class MouseWatch : IDisposable
{
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    private readonly PointerEffects effects;
    private readonly HookProc proc;
    private IntPtr hook;

    public bool On => hook != IntPtr.Zero;

    public MouseWatch(PointerEffects effects)
    {
        this.effects = effects;
        proc = Seen;
        hook = SetWindowsHookEx(14 /* WH_MOUSE_LL */, proc, GetModuleHandle(null), 0);
    }

    private IntPtr Seen(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            Point at = new(Marshal.ReadInt32(lParam), Marshal.ReadInt32(lParam, 4));

            switch ((int)wParam)
            {
                case 0x0200: effects.Move(at); break;
                case 0x0201: effects.Down(at, 0); break;
                case 0x0202: effects.Up(0); break;
                case 0x0204: effects.Down(at, 1); break;
                case 0x0205: effects.Up(1); break;
                case 0x0207: effects.Down(at, 2); break;
                case 0x0208: effects.Up(2); break;
            }
        }

        return CallNextHookEx(hook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero)
            UnhookWindowsHookEx(hook);

        hook = IntPtr.Zero;
    }

    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
