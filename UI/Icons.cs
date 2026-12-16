using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace UtilMaster3000;

// ======================================================
// ICON CACHE
// Real icons for apps / windows / files, loaded on a
// background STA thread so the list never waits for them.
//
// Path forms:
//   "C:\...\app.exe"            -> that file's own icon
//   "C:\...\report.pdf"         -> the icon for the .pdf type
//   "dir:"                      -> generic folder icon
//   "shell:AppsFolder\<AppID>"  -> a Store / packaged app icon
// ======================================================

internal static class IconCache
{
    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint SHGFI_PIDL = 0x8;

    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;

    // These types carry their own icon, so they are cached per file.
    private static readonly HashSet<string> OwnIcon = new(
        StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".ico", ".url", ".msc", ".cpl", ".scr", ".appref-ms"
    };

    private static readonly ConcurrentDictionary<string, Bitmap?> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly BlockingCollection<(string Path, Action<Bitmap?> Done)>
        Queue = new();

    static IconCache()
    {
        Thread worker = new(Worker)
        {
            IsBackground = true,
            Name = "IconLoader"
        };

        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public static string KeyFor(string path)
    {
        if (path == "dir:" ||
            path.StartsWith("large:", StringComparison.Ordinal) ||
            path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        string ext = Path.GetExtension(path);

        return OwnIcon.Contains(ext)
            ? path
            : "ext:" + ext.ToLowerInvariant();
    }

    /// <summary>True when already loaded (bitmap may be null = no icon).</summary>
    public static bool TryGet(string path, out Bitmap? bitmap) =>
        Cache.TryGetValue(KeyFor(path), out bitmap);

    /// <summary>Loads in the background; <paramref name="done"/> runs on the worker thread.</summary>
    public static void Request(string path, Action<Bitmap?> done) =>
        (path.StartsWith("large:", StringComparison.Ordinal) ? LargeQueue : Queue).Add((path, done));

    private static void Worker() => Serve(Queue);

    private static void Serve(BlockingCollection<(string Path, Action<Bitmap?> Done)> queue)
    {
        foreach (var (path, done) in queue.GetConsumingEnumerable())
        {
            string key = KeyFor(path);

            if (!Cache.TryGetValue(key, out Bitmap? bitmap))
            {
                try
                {
                    bitmap = Load(path);
                }
                catch
                {
                    bitmap = null;
                }

                Cache[key] = bitmap;
            }

            try
            {
                done(bitmap);
            }
            catch
            {
                // The row may be gone already.
            }
        }
    }

    // A big, sharp icon (the app menu): the key is "large:<pixels>:<path>". Asking Windows for one takes up to a few tens of
    // milliseconds, so they have threads of their own (the menu's small icons never wait behind them) and are kept on disk:
    // the next time, even after a restart, they are there at once.
    public static string LargeKey(string path, int pixels) => $"large:{pixels}:{path}";

    private static BlockingCollection<(string Path, Action<Bitmap?> Done)>? largeQueue;

    private static BlockingCollection<(string Path, Action<Bitmap?> Done)> LargeQueue
    {
        get
        {
            if (largeQueue != null)
                return largeQueue;

            BlockingCollection<(string, Action<Bitmap?>)> queue = new();

            for (int i = 0; i < 3; i++)
            {
                Thread worker = new(() => Serve(queue)) { IsBackground = true, Name = "BigIconLoader" };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
            }

            return largeQueue = queue;
        }
    }

    private static string DiskPath(string key) => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "app-icons",
        Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key.ToLowerInvariant()))) + ".png");

    private static Bitmap? LoadLarge(string key)
    {
        string file = DiskPath(key);

        try
        {
            // Kept for two weeks (an app that changes its icon is picked up then).
            if (File.Exists(file) && DateTime.Now - File.GetLastWriteTime(file) < TimeSpan.FromDays(14))
            {
                using Bitmap kept = new(file);
                return new Bitmap(kept);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Unreadable: ask Windows again.
        }

        Bitmap? fresh = FromShell(key);

        if (fresh != null)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
                fresh.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException)
            {
                // Not kept: it is asked for again next time.
            }
        }

        return fresh;
    }

    private static Bitmap? FromShell(string key)
    {
        string[] parts = key.Split(':', 3);

        // icon only (never a document's preview), a bigger one is fine
        return Shell(parts[2], int.Parse(parts[1]), 0x4 | 0x1);
    }

    /// <summary>A file's own preview (a picture, a frame of a video), or its icon where it has none. Call off the UI thread.</summary>
    public static Bitmap? Thumbnail(string path, int pixels) => Shell(path, pixels, 0x1);

    private static Bitmap? Shell(string path, int pixels, int flags)
    {
        Guid factoryId = typeof(IShellItemImageFactory).GUID;

        if (SHCreateItemFromParsingName(path, IntPtr.Zero, factoryId, out IShellItemImageFactory? factory) != 0 || factory == null)
            return null;

        try
        {
            if (factory.GetImage(new NativeSize { Width = pixels, Height = pixels }, flags, out IntPtr handle) != 0 || handle == IntPtr.Zero)
                return null;

            try
            {
                return WithAlpha(handle);
            }
            finally
            {
                DeleteObject(handle);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    // The shell hands back a bitmap with see-through edges; the usual conversion would paint them black.
    private static Bitmap? WithAlpha(IntPtr handle)
    {
        DibSection dib = default;

        if (GetObject(handle, Marshal.SizeOf<DibSection>(), ref dib) == 0 || dib.Bits == IntPtr.Zero || dib.BitsPixel != 32)
            return Image.FromHbitmap(handle);

        using Bitmap view = new(dib.Width, dib.Height, dib.WidthBytes, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, dib.Bits);
        Bitmap copy = new(view);

        if (dib.HeaderHeight > 0)
            copy.RotateFlip(RotateFlipType.RotateNoneFlipY);   // stored bottom row first

        return copy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DibSection
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPixel;
        public IntPtr Bits;
        public int HeaderSize, HeaderWidth, HeaderHeight;
        public ushort HeaderPlanes, HeaderBitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
        public int Mask0, Mask1, Mask2;
        public IntPtr Section;
        public int Offset;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid id,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr handle, int size, ref DibSection data);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    public static Bitmap? Load(string path)
    {
        if (path.StartsWith("large:", StringComparison.Ordinal))
            return LoadLarge(path);

        SHFILEINFO info = new();
        uint size = (uint)Marshal.SizeOf<SHFILEINFO>();

        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out IntPtr pidl, 0, out _) != 0 ||
                pidl == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                SHGetFileInfoPidl(
                    pidl, 0, ref info, size, SHGFI_PIDL | SHGFI_ICON);
            }
            finally
            {
                Marshal.FreeCoTaskMem(pidl);
            }
        }
        else if (path == "dir:")
        {
            SHGetFileInfo(
                "folder", FILE_ATTRIBUTE_DIRECTORY, ref info, size,
                SHGFI_USEFILEATTRIBUTES | SHGFI_ICON);
        }
        else if (OwnIcon.Contains(Path.GetExtension(path)))
        {
            SHGetFileInfo(path, 0, ref info, size, SHGFI_ICON);
        }
        else
        {
            // Type icon only: does not touch the disk.
            SHGetFileInfo(
                "file" + Path.GetExtension(path), FILE_ATTRIBUTE_NORMAL,
                ref info, size, SHGFI_USEFILEATTRIBUTES | SHGFI_ICON);
        }

        return FromHandle(info.hIcon);
    }

    private static Bitmap? FromHandle(IntPtr icon)
    {
        if (icon == IntPtr.Zero)
            return null;

        try
        {
            using Icon managed = Icon.FromHandle(icon);
            using Bitmap converted = managed.ToBitmap();

            return new Bitmap(converted);
        }
        finally
        {
            DestroyIcon(icon);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
    private static extern IntPtr SHGetFileInfo(
        string path, uint attributes, ref SHFILEINFO info,
        uint size, uint flags);

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW")]
    private static extern IntPtr SHGetFileInfoPidl(
        IntPtr pidl, uint attributes, ref SHFILEINFO info,
        uint size, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        string name, IntPtr bindContext, out IntPtr pidl,
        uint attributesIn, out uint attributesOut);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
