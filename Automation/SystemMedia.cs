using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace UtilMaster3000;

// ======================================================
// WHAT WINDOWS SAYS IS PLAYING  (the same list the keyboard's media keys act on: Spotify, browsers, players)
//   SystemMedia.Refresh();                     // reads it again in the background (at most once a second)
//   if (SystemMedia.Now is NowMedia m) ...     // title, artist, picture, time, playing or paused
//   SystemMedia.Send(MediaCommand.Toggle);     // goes to that very player
// This is Windows' own media interface, called directly: using the .NET wrappers for it would bundle a large extra library.
// The method numbers and ids below are the ones in C:\Windows\System32\WinMetadata\Windows.Media.winmd.
// ======================================================

/// <summary>One thing that plays, as Windows reports it. Art may be null.</summary>
internal sealed record NowMedia(string Title, string Artist, string App, bool Playing, TimeSpan Position, TimeSpan Length, DateTime ReadAt, Bitmap? Art)
{
    /// <summary>Where it is now: Windows only updates the position now and then.</summary>
    public TimeSpan At => Playing && Length > TimeSpan.Zero
        ? TimeSpan.FromTicks(Math.Min(Length.Ticks, (Position + (DateTime.UtcNow - ReadAt)).Ticks))
        : Position;
}

internal enum MediaCommand { Toggle, Next, Previous }

internal static class SystemMedia
{
    private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";

    private static readonly Guid ManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid StreamId = new("0000000c-0000-0000-c000-000000000046");

    private static readonly object gate = new();            // one reader of the interface at a time
    private static IntPtr manager;
    private static int reading;
    private static long readAt;
    private static string artFor = "";
    private static Bitmap? art;
    private static int artTries;

    /// <summary>The last reading (null: nothing plays, or Windows does not tell).</summary>
    public static NowMedia? Now { get; private set; }

    /// <summary>Raised on a background thread when the title, the picture or playing / paused changed.</summary>
    public static event Action? Changed;

    public static void Refresh(bool atOnce = false)
    {
        if (!atOnce && Environment.TickCount64 - readAt < 900)
            return;

        if (Interlocked.Exchange(ref reading, 1) == 1)
            return;

        readAt = Environment.TickCount64;

        // At low priority, not on the pool: reading and decoding the cover must never take time from a game.
        Quietly.Run(() =>
        {
            try
            {
                Read();
            }
            finally
            {
                Interlocked.Exchange(ref reading, 0);
            }
        });
    }

    /// <summary>Reads now and waits for it (not for the interface thread).</summary>
    public static void Read()
    {
        NowMedia? next;

        lock (gate)
        {
            try
            {
                next = ReadCurrent();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ExternalException or ArgumentException or DllNotFoundException or EntryPointNotFoundException)
            {
                Drop(ref manager);
                next = null;
            }
        }

        NowMedia? was = Now;
        Now = next;

        if (was?.Title != next?.Title || was?.Playing != next?.Playing || !ReferenceEquals(was?.Art, next?.Art))
            Changed?.Invoke();
    }

    public static void Send(MediaCommand command) => Task.Run(() => Act(session =>
    {
        int slot = command switch { MediaCommand.Next => 16, MediaCommand.Previous => 17, _ => 20 };
        Finish(Pointer(session, slot));
    }));

    public static void Seek(TimeSpan to) => Task.Run(() => Act(session =>
    {
        Check(Method<LongToPointer>(session, 24)(session, to.Ticks, out IntPtr running));
        Finish(running);
    }));

    private static void Act(Action<IntPtr> what)
    {
        lock (gate)
        {
            IntPtr session = IntPtr.Zero;

            try
            {
                session = CurrentSession();

                if (session != IntPtr.Zero)
                    what(session);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or ExternalException)
            {
                Drop(ref manager);
            }
            finally
            {
                Drop(ref session);
            }
        }

        Thread.Sleep(150);          // the player needs a moment before it reports the change
        Refresh(atOnce: true);
    }

    private static IntPtr CurrentSession()
    {
        if (manager == IntPtr.Zero)
        {
            IntPtr name = Text(ManagerClass), factory = IntPtr.Zero;

            try
            {
                Guid id = ManagerStatics;
                Check(RoGetActivationFactory(name, ref id, out factory));
                manager = Await(Pointer(factory, 6));
            }
            finally
            {
                WindowsDeleteString(name);
                Drop(ref factory);
            }
        }

        if (manager == IntPtr.Zero)
            return IntPtr.Zero;

        IntPtr current = Pointer(manager, 6);

        return current != IntPtr.Zero ? current : FromList();
    }

    // Windows does not always name a "current" player although it lists some: the one that plays, else the first.
    private static IntPtr FromList()
    {
        IntPtr list = Pointer(manager, 7), chosen = IntPtr.Zero;

        try
        {
            int count = Int(list, 7);

            for (int i = 0; i < count; i++)
            {
                Check(Method<ItemAt>(list, 6)(list, (uint)i, out IntPtr session));
                IntPtr info = Pointer(session, 9);
                bool playing = info != IntPtr.Zero && Int(info, 7) == 4;
                Drop(ref info);

                if (playing || chosen == IntPtr.Zero)
                {
                    Drop(ref chosen);
                    chosen = session;
                }
                else
                {
                    Drop(ref session);
                }

                if (playing)
                    break;
            }

            return chosen;
        }
        finally
        {
            Drop(ref list);
        }
    }

    private static NowMedia? ReadCurrent()
    {
        IntPtr session = CurrentSession();

        if (session == IntPtr.Zero)
            return null;

        IntPtr properties = IntPtr.Zero, info = IntPtr.Zero, timeline = IntPtr.Zero, thumbnail = IntPtr.Zero;

        try
        {
            string app = String(session, 6);
            properties = Await(Pointer(session, 7));

            if (properties == IntPtr.Zero)
                return null;

            string title = String(properties, 6), artist = String(properties, 9);

            if (title.Length == 0)
                return null;

            info = Pointer(session, 9);
            bool playing = info != IntPtr.Zero && Int(info, 7) == 4;

            TimeSpan position = default, length = default;
            DateTime stamp = DateTime.UtcNow;
            timeline = Pointer(session, 8);

            if (timeline != IntPtr.Zero)
            {
                long start = Long(timeline, 6), end = Long(timeline, 7), at = Long(timeline, 10), updated = Long(timeline, 11);
                length = TimeSpan.FromTicks(Math.Max(0, end - start));
                position = TimeSpan.FromTicks(Math.Clamp(at - start, 0, length.Ticks));

                // The time the player last said where it was (many only say so on play, pause and jumps).
                if (updated > 0 && updated < DateTime.UtcNow.ToFileTimeUtc())
                    stamp = DateTime.FromFileTimeUtc(updated);
            }

            string key = app + "|" + title + "|" + artist;

            if (key != artFor)
            {
                artFor = key;
                art = null;
                artTries = 0;
            }

            // The picture often arrives a moment after the title.
            if (art == null && artTries < 5)
            {
                artTries++;
                thumbnail = Pointer(properties, 15);

                if (thumbnail != IntPtr.Zero)
                    art = Picture(thumbnail);
            }

            return new NowMedia(title, artist, app, playing, position, length, stamp, art);
        }
        finally
        {
            Drop(ref thumbnail);
            Drop(ref timeline);
            Drop(ref info);
            Drop(ref properties);
            Drop(ref session);
        }
    }

    // The thumbnail, cut to a square of at most 200 pixels.
    private static Bitmap? Picture(IntPtr reference)
    {
        IntPtr random = IntPtr.Zero;

        try
        {
            random = Await(Pointer(reference, 6));

            if (random == IntPtr.Zero)
                return null;

            Guid id = StreamId;
            Check(CreateStreamOverRandomAccessStream(random, ref id, out IStream stream));

            using MemoryStream bytes = new();
            byte[] block = new byte[32768];
            IntPtr got = Marshal.AllocHGlobal(sizeof(int));

            try
            {
                while (bytes.Length < 8_000_000)
                {
                    stream.Read(block, block.Length, got);
                    int count = Marshal.ReadInt32(got);

                    if (count <= 0)
                        break;

                    bytes.Write(block, 0, count);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(got);
                Marshal.ReleaseComObject(stream);
            }

            if (bytes.Length == 0)
                return null;

            bytes.Position = 0;
            using Image full = Image.FromStream(bytes);
            int side = Math.Min(full.Width, full.Height), size = Math.Min(200, side);
            Bitmap small = new(size, size);

            using Graphics g = Graphics.FromImage(small);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(full, new Rectangle(0, 0, size, size), new Rectangle((full.Width - side) / 2, (full.Height - side) / 2, side, side), GraphicsUnit.Pixel);

            return small;
        }
        catch (Exception ex) when (ex is COMException or ExternalException or ArgumentException or IOException)
        {
            return null;
        }
        finally
        {
            Drop(ref random);
        }
    }

    // ---- calling the interface ----

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ToPointer(IntPtr self, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ToInt(IntPtr self, out int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ToLong(IntPtr self, out long value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int LongToPointer(IntPtr self, long argument, out IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ItemAt(IntPtr self, uint index, out IntPtr value);

    private static T Method<T>(IntPtr self, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size));

    private static IntPtr Pointer(IntPtr self, int slot)
    {
        Check(Method<ToPointer>(self, slot)(self, out IntPtr value));
        return value;
    }

    private static int Int(IntPtr self, int slot)
    {
        Check(Method<ToInt>(self, slot)(self, out int value));
        return value;
    }

    private static long Long(IntPtr self, int slot)
    {
        Check(Method<ToLong>(self, slot)(self, out long value));
        return value;
    }

    private static string String(IntPtr self, int slot)
    {
        IntPtr text = Pointer(self, slot);

        try
        {
            IntPtr raw = WindowsGetStringRawBuffer(text, out uint length);
            return Marshal.PtrToStringUni(raw, (int)length) ?? "";
        }
        finally
        {
            WindowsDeleteString(text);
        }
    }

    // Waits for an IAsyncOperation and takes its result (and releases the operation).
    private static IntPtr Await(IntPtr operation)
    {
        try
        {
            Wait(operation);
            return Pointer(operation, 8);
        }
        finally
        {
            Drop(ref operation);
        }
    }

    // The same for one whose answer is of no interest.
    private static void Finish(IntPtr operation)
    {
        try
        {
            Wait(operation);
        }
        finally
        {
            Drop(ref operation);
        }
    }

    private static void Wait(IntPtr operation)
    {
        if (operation == IntPtr.Zero)
            throw new COMException("No operation");

        Guid id = AsyncInfo;
        Check(Marshal.QueryInterface(operation, ref id, out IntPtr info));

        try
        {
            long until = Environment.TickCount64 + 1500;

            while (true)
            {
                int status = Int(info, 7);

                if (status == 1)
                    return;

                if (status != 0 || Environment.TickCount64 > until)
                    throw new COMException("The player did not answer");

                Thread.Sleep(3);
            }
        }
        finally
        {
            Drop(ref info);
        }
    }

    private static IntPtr Text(string value)
    {
        Check(WindowsCreateString(value, value.Length, out IntPtr text));
        return text;
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    private static void Drop(ref IntPtr pointer)
    {
        if (pointer != IntPtr.Zero)
            Marshal.Release(pointer);

        pointer = IntPtr.Zero;
    }

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr className, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr text);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr text);

    [DllImport("combase.dll")]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr text, out uint length);

    [DllImport("shcore.dll")]
    private static extern int CreateStreamOverRandomAccessStream(IntPtr randomAccessStream, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IStream stream);
}
