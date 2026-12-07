using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace UtilMaster3000;

// ======================================================
// YOUR OWN MOUSE POINTERS
// Swaps Windows' pointers while the program runs, without touching Windows' settings: SystemCursors.Apply(settings.CursorFx)
// puts in the drawn look and your own files, SystemCursors.Restore() gets Windows' back. A small mark file remembers that they
// were swapped, so a run that ended badly is put right at the next start (a restart of Windows does too).
// ======================================================

internal static class SystemCursors
{
    /// <summary>The pointers that can be replaced: what we call them, what Windows calls them, and words a file's name may hold.</summary>
    public static readonly (string Id, string Name, uint Windows, string[] Words)[] Roles =
    {
        ("working", "Working", 32650, new[] { "working", "appstarting", "background" }),
        ("help", "Help", 32651, new[] { "help" }),
        ("hand", "Link (hand)", 32649, new[] { "link", "hand" }),
        ("text", "Text", 32513, new[] { "text", "beam", "ibeam" }),
        ("cross", "Precision", 32515, new[] { "precision", "cross", "crosshair" }),
        ("no", "Not allowed", 32648, new[] { "unavailable", "no", "unavail" }),
        ("move", "Move", 32646, new[] { "move", "sizeall" }),
        ("nwse", "Resize \\", 32642, new[] { "dgn1", "diagonal1", "nwse", "sizenwse" }),
        ("nesw", "Resize /", 32643, new[] { "dgn2", "diagonal2", "nesw", "sizenesw" }),
        ("ns", "Resize up-down", 32645, new[] { "vertical", "vert", "ns", "sizens" }),
        ("we", "Resize left-right", 32644, new[] { "horizontal", "horz", "we", "ew", "sizewe" }),
        ("wait", "Busy", 32514, new[] { "busy", "wait" }),
        ("up", "Up arrow", 32516, new[] { "alternate", "up", "uparrow" }),
        ("arrow", "Arrow", 32512, new[] { "normal", "arrow", "pointer", "default" })
    };

    // The two doors to Windows (tests replace them, so no real pointer changes).
    internal static Func<IntPtr, uint, bool> Put = SetSystemCursor;
    internal static Action Reload = () => SystemParametersInfo(0x0057 /* SPI_SETCURSORS */, 0, IntPtr.Zero, 0);
    internal static string Mark = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "pointers-changed");

    /// <summary>Puts the pointers in (Windows' own first, so ones no longer wanted come back). Returns how many are replaced.</summary>
    public static int Apply(CursorSettings look)
    {
        Restore();
        int done = 0;
        Color colour = Colour(look.PointerColour);
        int size = Math.Clamp(look.PointerSize, 24, 128);

        foreach ((string id, _, uint windows, _) in Roles)
        {
            IntPtr cursor = look.Files.TryGetValue(id, out string? file) && File.Exists(file)
                ? FromFile(file, size, look.PictureClicksAt == "centre")
                : Drawn(look.PointerLook, id, size, colour);

            if (cursor == IntPtr.Zero)
                continue;

            if (done == 0)
                Remember();

            // (Windows takes the cursor over: it is not ours to free any more)
            if (Put(cursor, windows))
                done++;
        }

        return done;
    }

    /// <summary>Windows' own pointers again.</summary>
    public static void Restore()
    {
        if (!File.Exists(Mark))
            return;

        Reload();

        try
        {
            File.Delete(Mark);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It only means one needless reload next time.
        }
    }

    private static void Remember()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Mark)!);
            File.WriteAllText(Mark, "Windows' mouse pointers are replaced by UtilMaster3000.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the mark Restore still has the program's own clean-up to rely on.
        }
    }

    private static Color Colour(string hex)
    {
        try
        {
            return hex.Length > 0 ? ColorTranslator.FromHtml(hex) : Theme.Accent;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return Theme.Accent;
        }
    }

    /// <summary>Which pointer each file of a folder is for, by its name ("Normal Select.cur", "busy.ani" ...).</summary>
    public static Dictionary<string, string> Match(IEnumerable<string> files)
    {
        Dictionary<string, string> found = new();
        List<string> left = files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cur" or ".ani" or ".png" or ".ico").OrderBy(f => f).ToList();

        foreach ((string id, _, _, string[] words) in Roles)
        {
            string? match = left.FirstOrDefault(f =>
            {
                string name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                string[] parts = name.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);

                // Short words must stand alone ("no" is not in "normal").
                return words.Any(w => w.Length > 3 ? name.Replace(" ", "").Contains(w) : parts.Contains(w));
            });

            if (match == null)
                continue;

            found[id] = match;
            left.Remove(match);
        }

        return found;
    }

    // ---------------------------------------------------------------- making them

    private static IntPtr FromFile(string file, int size, bool centre)
    {
        string type = Path.GetExtension(file).ToLowerInvariant();

        if (type is ".cur" or ".ani")
            return LoadImage(IntPtr.Zero, file, 2 /* a cursor */, size, size, 0x0010 /* from a file */);

        try
        {
            using Image picture = type == ".ico" ? new Icon(file, size, size).ToBitmap() : Image.FromFile(file);
            float scale = size / (float)Math.Max(picture.Width, picture.Height);
            int w = Math.Max(1, (int)Math.Round(picture.Width * scale)), h = Math.Max(1, (int)Math.Round(picture.Height * scale));

            using Bitmap canvas = new(size, size);

            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(picture, 0, 0, w, h);
            }

            return FromBitmap(canvas, centre ? new Point(w / 2, h / 2) : Point.Empty);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or OutOfMemoryException or ExternalException or UnauthorizedAccessException)
        {
            return IntPtr.Zero;     // not a picture after all: Windows' pointer stays
        }
    }

    private static IntPtr Drawn(string look, string role, int size, Color colour)
    {
        using Bitmap? picture = Picture(look, role, size, colour, out Point hot);
        return picture == null ? IntPtr.Zero : FromBitmap(picture, hot);
    }

    /// <summary>The drawn look of a pointer (null: Windows' own stays). Also what the settings window shows.</summary>
    internal static Bitmap? Picture(string look, string role, int size, Color colour, out Point hot)
    {
        hot = Point.Empty;

        if (look is not ("arrow" or "dot" or "ring" or "cross") || role is not ("arrow" or "hand" or "text"))
            return null;

        Bitmap picture = new(size, size);
        using Graphics g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float s = size / 32f;
        Color edge = colour.GetBrightness() > 0.55f ? Color.FromArgb(20, 20, 24) : Color.White;
        using SolidBrush fill = new(colour);
        using Pen outline = new(edge, 1.6f * s) { LineJoin = LineJoin.Round };
        PointF mid = new(size / 2f, size / 2f);

        // A shape with a contrasting rim, so it is seen on anything.
        void Shape(GraphicsPath shape)
        {
            g.FillPath(fill, shape);
            g.DrawPath(outline, shape);
        }

        void Bar(float x, float y, float w, float h)
        {
            using GraphicsPath box = new();
            box.AddRectangle(new RectangleF(x * s, y * s, w * s, h * s));
            g.DrawPath(outline, box);
            g.FillPath(fill, box);
        }

        void Circle(float radius, bool hollow)
        {
            RectangleF box = new(mid.X - radius * s, mid.Y - radius * s, radius * 2 * s, radius * 2 * s);

            if (!hollow)
            {
                g.FillEllipse(fill, box);
                g.DrawEllipse(outline, box);
                return;
            }

            using Pen under = new(edge, 4.4f * s), over = new(colour, 2.4f * s);
            g.DrawEllipse(under, box);
            g.DrawEllipse(over, box);
        }

        if (role == "text")
        {
            Bar(15, 6, 2, 20);
            Bar(11.5f, 5, 9, 2);
            Bar(11.5f, 25, 9, 2);
            hot = new Point((int)mid.X, (int)mid.Y);
            return picture;
        }

        switch (look)
        {
            case "arrow":
            {
                using GraphicsPath arrow = new();
                arrow.AddPolygon(new[] { new PointF(1, 1), new PointF(1, 24), new PointF(7, 18.5f), new PointF(11, 28), new PointF(15.5f, 26), new PointF(11.5f, 17), new PointF(19.5f, 17) }
                    .Select(p => new PointF(p.X * s, p.Y * s)).ToArray());
                Shape(arrow);
                hot = new Point((int)s, (int)s);

                // A link is the arrow with a small ring beside it.
                if (role == "hand")
                {
                    using Pen under = new(edge, 4f * s), over = new(colour, 2f * s);
                    g.DrawEllipse(under, 19 * s, 19 * s, 9 * s, 9 * s);
                    g.DrawEllipse(over, 19 * s, 19 * s, 9 * s, 9 * s);
                }

                return picture;
            }

            case "dot":
                if (role == "hand")
                    Circle(11, true);

                Circle(role == "hand" ? 4 : 6, false);
                break;

            case "ring":
                Circle(role == "hand" ? 13 : 9, true);
                Circle(role == "hand" ? 3 : 1.6f, false);
                break;

            default:        // cross
                Bar(15, 3, 2, 9);
                Bar(15, 20, 2, 9);
                Bar(3, 15, 9, 2);
                Bar(20, 15, 9, 2);
                Circle(role == "hand" ? 4 : 1.4f, role == "hand");
                break;
        }

        hot = new Point((int)mid.X, (int)mid.Y);
        return picture;
    }

    private static IntPtr FromBitmap(Bitmap picture, Point hot)
    {
        IntPtr icon = picture.GetHicon();

        if (!GetIconInfo(icon, out IconInfo info))
        {
            DestroyIcon(icon);
            return IntPtr.Zero;
        }

        info.Icon = false;
        info.HotX = hot.X;
        info.HotY = hot.Y;
        IntPtr cursor = CreateIconIndirect(ref info);

        DeleteObject(info.Mask);
        DeleteObject(info.Colour);
        DestroyIcon(icon);
        return cursor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool Icon;
        public int HotX, HotY;
        public IntPtr Mask, Colour;
    }

    [DllImport("user32.dll")] private static extern bool SetSystemCursor(IntPtr cursor, uint which);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, IntPtr data, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImage(IntPtr module, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
}
