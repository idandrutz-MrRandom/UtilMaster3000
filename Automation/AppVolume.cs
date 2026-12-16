using System.Diagnostics;
using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// THE VOLUME OF ONE PROGRAM  (what the Windows volume mixer shows)
// The desktop bar turns up and down the program whose video or song it names, not the whole computer:
//   if (AppVolume.Get("chrome") is (float level, bool muted)) ...    AppVolume.Change("chrome", +0.05f);    AppVolume.ToggleMute("chrome");
// A program may have several sound streams (browsers do): they are all set alike.
// ======================================================

/// <summary>The volume of the whole computer (the speakers Windows plays on), without Windows' own pop-up.</summary>
internal static class MasterVolume
{
    /// <summary>Level 0 - 1 and mute, or null when there is no sound device.</summary>
    public static (float Level, bool Muted)? Get() => With(v => v.GetMasterVolumeLevelScalar(out float level) == 0 && v.GetMute(out bool muted) == 0 ? (level, muted) : null);

    /// <summary>Raises or lowers it by this many percent (a raise also ends a mute); returns the new level.</summary>
    public static (float Level, bool Muted)? Step(int percent) => With(v =>
    {
        if (v.GetMasterVolumeLevelScalar(out float level) != 0)
            return null;

        float next = Math.Clamp(level + percent / 100f, 0f, 1f);
        Guid nobody = Guid.Empty;
        v.SetMasterVolumeLevelScalar(next, ref nobody);

        if (percent > 0)
            v.SetMute(false, ref nobody);

        v.GetMute(out bool muted);
        return (next, muted);
    });

    /// <summary>Sets it to this level (0 - 1); a level above nothing also ends a mute.</summary>
    public static (float Level, bool Muted)? Set(float level) => With(v =>
    {
        float next = Math.Clamp(level, 0f, 1f);
        Guid nobody = Guid.Empty;
        v.SetMasterVolumeLevelScalar(next, ref nobody);

        if (next > 0)
            v.SetMute(false, ref nobody);

        v.GetMute(out bool muted);
        return (next, muted);
    });

    public static (float Level, bool Muted)? ToggleMute() => With(v =>
    {
        Guid nobody = Guid.Empty;

        if (v.GetMute(out bool muted) != 0 || v.SetMute(!muted, ref nobody) != 0 || v.GetMasterVolumeLevelScalar(out float level) != 0)
            return null;

        return (level, !muted);
    });

    private static (float, bool)? With(Func<IAudioEndpointVolume, (float, bool)?> work)
    {
        IMMDeviceEnumerator? devices = null;
        IMMDevice? speaker = null;
        object? endpoint = null;

        try
        {
            devices = (IMMDeviceEnumerator)CoreAudio.Enumerator();

            if (devices.GetDefaultAudioEndpoint(0, 1, out speaker) != 0)
                return null;

            Guid wanted = typeof(IAudioEndpointVolume).GUID;

            return speaker.Activate(ref wanted, 23, IntPtr.Zero, out endpoint) == 0 ? work((IAudioEndpointVolume)endpoint) : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            foreach (object? com in new object?[] { endpoint, speaker, devices })
            {
                if (com != null)
                    Marshal.ReleaseComObject(com);
            }
        }
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float decibels, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibels);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float decibels, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float decibels);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}

internal static class AppVolume
{
    // Last readings, for the interface thread: asking Windows (audio sessions, process lists) takes long enough there to stall the
    // keyboard and mouse hooks, which is felt as glitching when a song changes.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ((float Level, bool Muted)? Volume, long At)> seen = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> names = new();

    /// <summary>Like <see cref="Get(string)"/> but never waits: the last reading now, a fresh one on the way (at most every 400 ms).</summary>
    public static (float Level, bool Muted)? GetSoon(string process)
    {
        seen.TryGetValue(process, out var last);

        if (Environment.TickCount64 - last.At < 400)
            return last.Volume;

        seen[process] = (last.Volume, Environment.TickCount64);

        Quietly.Run(() =>
        {
            (float Level, bool Muted)? now = null;

            try
            {
                now = Get(process);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
            {
                // Left as it was.
            }

            seen[process] = (now, Environment.TickCount64);
        });

        return last.Volume;
    }

    /// <summary>Like <see cref="ProcessOf(string)"/> but remembered: the answer for a program does not change while it plays.</summary>
    public static string? ProcessOfSoon(string app)
    {
        if (names.TryGetValue(app, out string? known))
            return known;

        // (a name that needs Windows' audio list to be told is looked up away from the interface thread; until then: none)
        if (app.Length == 16 || app.Contains('!'))
        {
            names[app] = null;
            Quietly.Run(() => names[app] = ProcessOf(app));
            return null;
        }

        return names[app] = ProcessOf(app);
    }

    /// <summary>Level (0 - 1) and mute of the program's sound, or null when it has none right now.</summary>
    public static (float Level, bool Muted)? Get(string process)
    {
        (float Level, bool Muted)? found = null;

        Each(process, volume =>
        {
            if (found != null || volume.GetMasterVolume(out float level) != 0 || volume.GetMute(out bool muted) != 0)
                return;

            found = (level, muted);
        });

        return found;
    }

    public static void Change(string process, float by)
    {
        if (Get(process) is (float level, _))
            Set(process, level + by);
    }

    /// <summary>Sets the level (0 - 1) of all the program's sound; a level above nothing also ends a mute.</summary>
    public static void Set(string process, float level)
    {
        float next = Math.Clamp(level, 0f, 1f);
        Guid nobody = Guid.Empty;

        Each(process, volume =>
        {
            volume.SetMasterVolume(next, ref nobody);

            if (next > 0)
                volume.SetMute(false, ref nobody);
        });
    }

    private static readonly (string Part, string Process, string Name)[] Known =
    {
        ("spotify", "spotify", "Spotify"), ("msedge", "msedge", "Edge"), ("chrome", "chrome", "Chrome"), ("brave", "brave", "Brave"),
        ("opera", "opera", "Opera"), ("vivaldi", "vivaldi", "Vivaldi"), ("zen", "zen", "Zen"), ("firefox", "firefox", "Firefox"),
        ("vlc", "vlc", "VLC")
    };

    /// <summary>The process behind the name Windows gives a player ("Spotify.exe", "Chrome", a number for Firefox-like browsers).</summary>
    public static string? ProcessOf(string app)
    {
        foreach ((string part, string process, _) in Known)
        {
            if (app.Contains(part, StringComparison.OrdinalIgnoreCase))
                return process;
        }

        // Firefox and browsers made from it go by a code: whichever of them has sound.
        if (app.Length == 16 && app.All(Uri.IsHexDigit))
            return new[] { "zen", "firefox" }.FirstOrDefault(p => Get(p) != null);

        if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return app[..^4].ToLowerInvariant();

        // A Store app: "Publisher.Name_code!Program".
        int mark = app.LastIndexOf('!');

        return mark >= 0 && Get(app[(mark + 1)..]) != null ? app[(mark + 1)..] : null;
    }

    /// <summary>What to call it.</summary>
    public static string NameOf(string? process, string app)
    {
        foreach ((_, string known, string name) in Known)
        {
            if (known == process)
                return name;
        }

        string plain = process ?? app.Split('!')[0].Split('_')[0].Split('.').LastOrDefault(p => p.Length > 0 && !p.Equals("exe", StringComparison.OrdinalIgnoreCase)) ?? "Player";

        return plain.Length == 16 && plain.All(Uri.IsHexDigit) ? "Browser" : char.ToUpperInvariant(plain[0]) + plain[1..];
    }

    public static void ToggleMute(string process)
    {
        if (Get(process) is not (_, bool muted))
            return;

        Guid nobody = Guid.Empty;
        Each(process, volume => volume.SetMute(!muted, ref nobody));
    }

    // Runs the action on every sound stream of every process of that name.
    private static void Each(string process, Action<ISimpleAudioVolume> action)
    {
        HashSet<uint> ids = new();

        foreach (Process p in Process.GetProcessesByName(process))
        {
            using (p)
                ids.Add((uint)p.Id);
        }

        if (ids.Count == 0)
            return;

        IMMDeviceEnumerator? devices = null;
        IMMDevice? speaker = null;
        object? manager = null;
        IAudioSessionEnumerator? sessions = null;

        try
        {
            devices = (IMMDeviceEnumerator)CoreAudio.Enumerator();

            if (devices.GetDefaultAudioEndpoint(0 /* playing */, 1 /* multimedia */, out speaker) != 0)
                return;

            Guid wanted = typeof(IAudioSessionManager2).GUID;

            if (speaker.Activate(ref wanted, 23 /* all contexts */, IntPtr.Zero, out manager) != 0 ||
                ((IAudioSessionManager2)manager).GetSessionEnumerator(out sessions) != 0 ||
                sessions.GetCount(out int count) != 0)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out object session) != 0)
                    continue;

                try
                {
                    if (((IAudioSessionControl2)session).GetProcessId(out uint owner) == 0 && ids.Contains(owner))
                        action((ISimpleAudioVolume)session);
                }
                finally
                {
                    Marshal.ReleaseComObject(session);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // No sound device, or Windows refused: nothing to change.
        }
        finally
        {
            foreach (object? com in new object?[] { sessions, manager, speaker, devices })
            {
                if (com != null)
                    Marshal.ReleaseComObject(com);
            }
        }
    }

    // ---- Core Audio ----

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr session, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr session, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr sink);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr sink);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint process);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
