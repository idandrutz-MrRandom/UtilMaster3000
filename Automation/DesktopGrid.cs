using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace UtilMaster3000;

// ======================================================
// THE DESKTOP'S ICON GRID  (read only)
// Where Explorer has the desktop's icons and how big one place of its grid is, so a group's tile can sit in a free place
// like any icon.   DesktopGrid? grid = DesktopGrid.Read();   grid.Cell(point), grid.Free(...)
// ======================================================

internal sealed class DesktopGrid
{
    /// <summary>The size of one place (an icon and its name).</summary>
    public Size Cell { get; init; }

    /// <summary>A corner of one place, on the screen: all others are whole places away from it.</summary>
    public Point Origin { get; init; }

    /// <summary>The size of the icons' pictures.</summary>
    public int IconSize { get; init; } = 48;

    /// <summary>Every desktop icon's place, by the path it stands for.</summary>
    public IReadOnlyList<(string Path, Rectangle Place)> Icons { get; init; } = Array.Empty<(string, Rectangle)>();

    /// <summary>The corner of the grid place nearest to this corner.</summary>
    public Point Snap(Point corner) => new(
        Origin.X + (int)Math.Round((corner.X - Origin.X) / (double)Cell.Width) * Cell.Width,
        Origin.Y + (int)Math.Round((corner.Y - Origin.Y) / (double)Cell.Height) * Cell.Height);

    /// <summary>
    /// The free block of "span" by "span" places nearest to the wanted corner, inside the area; no icon and nothing in
    /// "taken" under it. The wanted place itself when the whole area is full.
    /// </summary>
    public Point Free(Point wanted, int span, Rectangle area, IReadOnlyList<Rectangle> taken)
    {
        Size size = new(Cell.Width * span, Cell.Height * span);
        Point start = Snap(wanted);
        Point best = start;
        long nearest = long.MaxValue;

        // Every place of the grid that fits in the area.
        int firstX = Origin.X + (int)Math.Ceiling((area.Left - Origin.X) / (double)Cell.Width) * Cell.Width;
        int firstY = Origin.Y + (int)Math.Ceiling((area.Top - Origin.Y) / (double)Cell.Height) * Cell.Height;

        for (int x = firstX; x + size.Width <= area.Right; x += Cell.Width)
        {
            for (int y = firstY; y + size.Height <= area.Bottom; y += Cell.Height)
            {
                long far = (long)(x - wanted.X) * (x - wanted.X) + (long)(y - wanted.Y) * (y - wanted.Y);

                if (far >= nearest)
                    continue;

                // (a few pixels of give: places that only touch are not on top of each other)
                Rectangle here = Rectangle.Inflate(new Rectangle(x, y, size.Width, size.Height), -Cell.Width / 4, -Cell.Height / 4);

                if (Overlaps(here, taken))
                    continue;

                best = new Point(x, y);
                nearest = far;
            }
        }

        return best;
    }

    /// <summary>An icon or something in "taken" is (mostly) under this block.</summary>
    public bool Overlaps(Rectangle block, IReadOnlyList<Rectangle> taken)
    {
        foreach ((_, Rectangle place) in Icons)
        {
            if (Rectangle.Inflate(place, -place.Width / 4, -place.Height / 4).IntersectsWith(block))
                return true;
        }

        foreach (Rectangle other in taken)
        {
            if (other.IntersectsWith(block))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Puts icons at places of the grid (nothing happens when the desktop arranges them by itself). Returns the paths that
    /// were found; the others have not shown up on the desktop yet.
    /// </summary>
    public static HashSet<string> Put(IReadOnlyList<(string Path, Point Place)> wanted)
    {
        HashSet<string> done = new(StringComparer.OrdinalIgnoreCase);
        _ = Walk(wanted, done, null);
        return done;
    }

    /// <summary>
    /// The desktop itself in "area" (wallpaper and icons, exactly as Explorer draws them, whatever lies over it). It is asked
    /// to draw itself, so nothing on the screen changes. Null when it will not.
    /// </summary>
    public static Bitmap? Picture(Rectangle area)
    {
        IntPtr host = Host();

        if (host == IntPtr.Zero || !GetWindowRect(host, out Box box) || box.Right - box.Left < 16)
            return null;

        using Bitmap whole = new(box.Right - box.Left, box.Bottom - box.Top, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        bool drawn;

        using (Graphics g = Graphics.FromImage(whole))
        {
            IntPtr dc = g.GetHdc();
            drawn = PrintWindow(host, dc, 2 /* the whole of it */);
            g.ReleaseHdc(dc);
        }

        Rectangle part = Rectangle.Intersect(new Rectangle(area.X - box.Left, area.Y - box.Top, area.Width, area.Height), new Rectangle(Point.Empty, whole.Size));

        return drawn && part.Size == area.Size ? whole.Clone(part, whole.PixelFormat) : null;
    }

    // The window that has the wallpaper and the icons: Progman, or one of its helpers when the wallpaper moves by itself.
    private static IntPtr Host()
    {
        IntPtr host = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);

        if (host != IntPtr.Zero && FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            return host;

        for (IntPtr worker = IntPtr.Zero; (worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero;)
        {
            if (FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                return worker;
        }

        return host;
    }

    /// <summary>No icon of the desktop stays selected (a selected one is drawn with a box round it and its whole name).</summary>
    public static bool Deselect()
    {
        bool done = false;
        _ = Walk(null, null, view => done = view.SelectItem(IntPtr.Zero, 0x4 /* all the others, and there is no this one */) == 0);
        return done;
    }

    /// <summary>The desktop as it is now; null when Explorer does not say.</summary>
    public static DesktopGrid? Read() => Walk(null, null, null);

    private static DesktopGrid? Walk(IReadOnlyList<(string Path, Point Place)>? wanted, HashSet<string>? done, Action<IShellView>? use)
    {
        try
        {
            Type type = Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic windows = shell.Windows();
            object where = 0, root = 0;
            int handle = 0;
            object desktop = windows.FindWindowSW(ref where, ref root, 8, ref handle, 1);

            Guid browserService = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), browserId = typeof(IShellBrowser).GUID;

            if (((IServiceProvider)desktop).QueryService(ref browserService, ref browserId, out object browserObject) != 0 ||
                ((IShellBrowser)browserObject).QueryActiveShellView(out IShellView view) != 0)
            {
                return null;
            }

            if (use != null)
            {
                use(view);
                return null;
            }

            IFolderView icons = (IFolderView)view;
            Guid folderId = typeof(IShellFolder).GUID;

            if (view.GetWindow(out IntPtr viewWindow) != 0 || icons.GetFolder(ref folderId, out object folderObject) != 0 ||
                icons.GetSpacing(out Dot spacing) != 0 || icons.ItemCount(2 /* all shown */, out int count) != 0 || spacing.X < 16 || spacing.Y < 16)
            {
                return null;
            }

            IShellFolder folder = (IShellFolder)folderObject;
            IntPtr list = FindWindowEx(viewWindow, IntPtr.Zero, "SysListView32", null);
            Dot corner = new();
            ClientToScreen(list == IntPtr.Zero ? viewWindow : list, ref corner);

            int icon = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\Shell\Bags\1\Desktop", "IconSize", 48) is int set ? set : 48;
            List<(string, Rectangle)> found = new();
            Point? origin = null;
            IntPtr text = Marshal.AllocCoTaskMem(600);
            System.Text.StringBuilder path = new(520);

            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (icons.Item(i, out IntPtr id) != 0)
                        continue;

                    try
                    {
                        if (icons.GetItemPosition(id, out Dot at) != 0)
                            continue;

                        path.Clear();

                        if (folder.GetDisplayNameOf(id, 0x8000 /* the path */, text) == 0)
                            _ = StrRetToBuf(text, id, path, path.Capacity);

                        if (wanted != null)
                        {
                            foreach ((string target, Point to) in wanted)
                            {
                                if (!target.Equals(path.ToString(), StringComparison.OrdinalIgnoreCase))
                                    continue;

                                // Back to the picture's position within that place.
                                Dot picture = new() { X = to.X - corner.X + (spacing.X - icon) / 2, Y = to.Y - corner.Y + 2 };

                                if (icons.SelectAndPositionItems(1, new[] { id }, new[] { picture }, 0x80 /* place it */) == 0)
                                    done!.Add(target);
                            }
                        }

                        // The position is the picture's: its place starts a little left of and above it.
                        Point place = new(corner.X + at.X - (spacing.X - icon) / 2, corner.Y + at.Y - 2);
                        origin ??= place;
                        found.Add((path.ToString(), new Rectangle(place, new Size(spacing.X, spacing.Y))));
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(id);
                    }
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }

            return new DesktopGrid
            {
                Cell = new Size(spacing.X, spacing.Y),
                Origin = origin ?? new Point(corner.X, corner.Y),
                IconSize = icon,
                Icons = found
            };
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or UnauthorizedAccessException or NullReferenceException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dot { public int X, Y; }

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        // (only the thirteenth method is wanted: the ones before it are placeholders that keep the order)
        void GetWindow(); void ContextSensitiveHelp(); void InsertMenusSB(); void SetMenuSB(); void RemoveMenusSB(); void SetStatusTextSB();
        void EnableModelessSB(); void TranslateAcceleratorSB(); void BrowseObject(); void GetViewStateStream(); void GetControlWindow(); void SendControlMsg();
        [PreserveSig] int QueryActiveShellView(out IShellView view);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        [PreserveSig] int GetWindow(out IntPtr window);
        // (placeholders keep the order up to the one that selects)
        void ContextSensitiveHelp(); void TranslateAccelerator(); void EnableModeless(); void UIActivate(); void Refresh();
        void CreateViewWindow(); void DestroyViewWindow(); void GetCurrentInfo(); void AddPropertySheetPages(); void SaveViewState();
        [PreserveSig] int SelectItem(IntPtr id, uint flags);
    }

    [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        void GetCurrentViewMode(); void SetCurrentViewMode();
        [PreserveSig] int GetFolder(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object folder);
        [PreserveSig] int Item(int index, out IntPtr id);
        [PreserveSig] int ItemCount(uint flags, out int count);
        void Items(); void GetSelectionMarkedItem(); void GetFocusedItem();
        [PreserveSig] int GetItemPosition(IntPtr id, out Dot at);
        [PreserveSig] int GetSpacing(out Dot spacing);
        void GetDefaultSpacing(); void GetAutoArrange(); void SelectItem();
        [PreserveSig] int SelectAndPositionItems(uint count, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] ids, [In, MarshalAs(UnmanagedType.LPArray)] Dot[] at, uint flags);
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void ParseDisplayName(); void EnumObjects(); void BindToObject(); void BindToStorage(); void CompareIDs(); void CreateViewObject();
        void GetAttributesOf(); void GetUIObjectOf();
        [PreserveSig] int GetDisplayNameOf(IntPtr id, uint flags, IntPtr name);
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "StrRetToBufW")] private static extern int StrRetToBuf(IntPtr value, IntPtr id, System.Text.StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string? title);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Dot point);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);

    [StructLayout(LayoutKind.Sequential)]
    private struct Box { public int Left, Top, Right, Bottom; }
}
