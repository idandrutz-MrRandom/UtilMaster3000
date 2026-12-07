using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace UtilMaster3000;

// ======================================================
// SOUND RECORDER  (one track of a screen recording)
// Records either what the PC is playing (WASAPI loopback of the default output) or a microphone into a WAV file.
// No extra libraries: plain COM calls.
//   AudioTrackRecorder voice = new(file, microphone: true);  voice.Start();  voice.Muted = true;  voice.Stop();
//
// Windows delivers nothing while the PC is silent (and nothing is captured while muted), so the file is kept in step with
// the wall clock by filling the gaps with silence. That way every track stays in sync with the picture next to it.
// ======================================================

internal sealed class AudioTrackRecorder : IDisposable
{
    private readonly bool microphone;
    private readonly string device;
    private readonly double offset;
    private readonly string path;
    private readonly Thread thread;
    private readonly ManualResetEventSlim started = new();
    private volatile bool stopRequested;

    public bool Working { get; private set; }

    /// <summary>Not listening: the device is let go of for that stretch, and the track has silence there.</summary>
    public bool Muted { get; set; }

    /// <summary>How loud the last piece was, 0 - 1.</summary>
    public float Level { get; private set; }

    /// <param name="path">The WAV file.</param>
    /// <param name="microphone">A microphone rather than what the PC plays.</param>
    /// <param name="device">Which microphone (see AudioDevices); empty = Windows' default.</param>
    /// <param name="offset">Seconds of the recording already gone when this track begins (silence is put there).</param>
    public AudioTrackRecorder(string path, bool microphone = false, string device = "", double offset = 0)
    {
        this.path = path;
        this.microphone = microphone;
        this.device = device;
        this.offset = offset;

        thread = new Thread(Run) { IsBackground = true, Name = microphone ? "Microphone" : "System audio" };
        thread.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>Starts capturing; returns false when there is no sound device.</summary>
    public bool Start()
    {
        thread.Start();
        started.Wait(4000);

        return Working;
    }

    /// <summary>Stops and finishes the WAV file.</summary>
    public void Stop()
    {
        stopRequested = true;

        if (thread.IsAlive)
            thread.Join(5000);
    }

    public void Dispose() => Stop();

    private void Run()
    {
        object? deviceObject = null;
        object? clientObject = null;
        IntPtr format = IntPtr.Zero;
        FileStream? file = null;

        try
        {
            IMMDeviceEnumerator enumerator =
                (IMMDeviceEnumerator)CoreAudio.Enumerator();

            IMMDevice? chosen = null;

            // The chosen microphone may be unplugged by now: then Windows' default one.
            if (microphone && this.device.Length > 0 && enumerator.GetDevice(this.device, out IMMDevice named) == 0)
                chosen = named;

            if (chosen == null)
            {
                Marshal.ThrowExceptionForHR(
                    enumerator.GetDefaultAudioEndpoint(microphone ? 1 : 0, 0, out IMMDevice usual));
                chosen = usual;
            }

            deviceObject = chosen;

            Guid clientId = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");

            Marshal.ThrowExceptionForHR(
                chosen.Activate(ref clientId, 23, IntPtr.Zero, out clientObject));

            IAudioClient client = (IAudioClient)clientObject;

            Marshal.ThrowExceptionForHR(client.GetMixFormat(out format));

            ushort channels = (ushort)Marshal.ReadInt16(format, 2);
            int sampleRate = Marshal.ReadInt32(format, 4);
            int bytesPerSecond = Marshal.ReadInt32(format, 8);
            int blockAlign = Marshal.ReadInt16(format, 12);
            int extra = Marshal.ReadInt16(format, 16);
            int bits = Marshal.ReadInt16(format, 14);
            int formatSize = 18 + extra;

            byte[] formatBytes = new byte[formatSize];
            Marshal.Copy(format, formatBytes, 0, formatSize);

            Guid session = Guid.Empty;

            // Loopback: capture what the render device plays (1 s buffer). A microphone is captured as it is.
            Marshal.ThrowExceptionForHR(
                client.Initialize(0, microphone ? 0 : 0x00020000, 10_000_000, 0, format, ref session));

            Guid captureId = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

            Marshal.ThrowExceptionForHR(
                client.GetService(ref captureId, out object captureObject));

            IAudioCaptureClient capture = (IAudioCaptureClient)captureObject;

            file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
            WriteHeader(file, formatBytes, 0);

            Marshal.ThrowExceptionForHR(client.Start());

            Working = true;
            started.Set();

            Stopwatch clock = Stopwatch.StartNew();
            long written = 0;
            byte[] silence = new byte[blockAlign * 4800];

            void Pad(long target)
            {
                target -= target % blockAlign;

                while (written < target)
                {
                    int n = (int)Math.Min(silence.Length, target - written);
                    file.Write(silence, 0, n);
                    written += n;
                }
            }

            bool listening = true;

            while (true)
            {
                bool last = stopRequested;

                if (Muted == listening)
                {
                    listening = !Muted;

                    if (listening)
                        client.Start();
                    else
                    {
                        client.Stop();
                        client.Reset();
                        Level = 0;
                    }
                }

                while (listening && capture.GetNextPacketSize(out uint packet) == 0 && packet > 0)
                {
                    if (capture.GetBuffer(out IntPtr data, out uint frames,
                            out uint flags, out _, out _) != 0)
                    {
                        break;
                    }

                    int bytes = (int)frames * blockAlign;

                    // Fill any quiet stretch before this piece of sound.
                    long expected = (long)((offset + clock.Elapsed.TotalSeconds) * bytesPerSecond);
                    Pad(expected - bytes);

                    if ((flags & 2) != 0)
                    {
                        Pad(written + bytes);
                    }
                    else
                    {
                        byte[] chunk = new byte[bytes];
                        Marshal.Copy(data, chunk, 0, bytes);
                        file.Write(chunk, 0, bytes);
                        written += bytes;
                        Level = Peak(chunk, bits);
                    }

                    capture.ReleaseBuffer(frames);
                }

                if (last)
                    break;

                Thread.Sleep(10);
            }

            // Same length as the time that passed.
            Pad((long)((offset + clock.Elapsed.TotalSeconds) * bytesPerSecond));

            client.Stop();
            WriteHeader(file, formatBytes, written);
        }
        catch (Exception)
        {
            Working = false;
        }
        finally
        {
            started.Set();

            if (format != IntPtr.Zero)
                Marshal.FreeCoTaskMem(format);

            file?.Dispose();

            if (clientObject != null) Marshal.ReleaseComObject(clientObject);
            if (deviceObject != null) Marshal.ReleaseComObject(deviceObject);
        }
    }

    // The loudest sample of a piece (32 bits: floating point, as Windows mixes; 16 bits: whole numbers).
    private static float Peak(byte[] chunk, int bits)
    {
        float peak = 0;

        if (bits == 32)
        {
            foreach (float sample in MemoryMarshal.Cast<byte, float>(chunk))
                peak = Math.Max(peak, Math.Abs(sample));
        }
        else if (bits == 16)
        {
            foreach (short sample in MemoryMarshal.Cast<byte, short>(chunk))
                peak = Math.Max(peak, Math.Abs(sample / 32768f));
        }

        return Math.Min(1, peak);
    }

    // (Re)writes the WAV header with the real data length.
    private static void WriteHeader(FileStream file, byte[] format, long dataBytes)
    {
        file.Seek(0, SeekOrigin.Begin);

        using BinaryWriter w = new(file, System.Text.Encoding.ASCII, leaveOpen: true);

        w.Write("RIFF".ToCharArray());
        w.Write((uint)(4 + 8 + format.Length + 8 + dataBytes));
        w.Write("WAVE".ToCharArray());
        w.Write("fmt ".ToCharArray());
        w.Write((uint)format.Length);
        w.Write(format);
        w.Write("data".ToCharArray());
        w.Write((uint)dataBytes);

        file.Seek(0, SeekOrigin.End);
    }

    // ---- Core Audio COM ----

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(
            ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(
            int shareMode, int streamFlags, long bufferDuration, long periodicity,
            IntPtr format, ref Guid sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(
            int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(
            ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(
            out IntPtr data, out uint frames, out uint flags,
            out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}

// Windows' list of sound devices. It is one object, shared by everything that asks: declaring a class of our own for it in
// two places made the second one fail to use it, so it is asked for without a class and used through interfaces only.
internal static class CoreAudio
{
    public static object Enumerator() => Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), throwOnError: true)!)!;
}

// The microphones Windows knows, by name (only names are read; nothing is listened to).
internal static class AudioDevices
{
    public static List<(string Id, string Name)> Microphones()
    {
        List<(string Id, string Name)> found = new();

        try
        {
            IEnumerator enumerator = (IEnumerator)CoreAudio.Enumerator();

            if (enumerator.EnumAudioEndpoints(1 /* capture */, 1 /* active */, out ICollection list) != 0 || list.GetCount(out int count) != 0)
                return found;

            PropertyKey friendly = new() { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };

            for (int i = 0; i < count; i++)
            {
                if (list.Item(i, out IDevice device) != 0 || device.GetId(out string id) != 0 || device.OpenPropertyStore(0, out IStore store) != 0)
                    continue;

                IntPtr value = Marshal.AllocCoTaskMem(32);

                for (int b = 0; b < 32; b++)
                    Marshal.WriteByte(value, b, 0);

                // A text value (31) has its pointer after eight bytes.
                string name = store.GetValue(ref friendly, value) == 0 && Marshal.ReadInt16(value) == 31
                    ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(value, 8)) ?? "Microphone"
                    : "Microphone";

                _ = PropVariantClear(value);
                Marshal.FreeCoTaskMem(value);
                found.Add((id, name));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // No sound system to ask: no microphones to offer.
        }

        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public int Id;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out ICollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        [PreserveSig] int OpenPropertyStore(int access, out IStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, IntPtr value);
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(IntPtr value);
}
