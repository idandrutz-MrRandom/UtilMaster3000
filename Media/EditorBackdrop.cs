using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace UtilMaster3000;

// ======================================================
// EDITOR BACKDROP
// The picture, GIF or video the user put behind the editor's panels (Style > Background). It is laid out once for the
// whole window and every control paints the part that is behind it, so the picture runs under all panels like one
// piece of glass. A video is turned into a short looping GIF first (like the menu's background).
//
//   MenuSkin.Clear(e.Graphics, this, MenuSkin.Back);     // in a control's OnPaint: backdrop if there is one, else the colour
//   SkinPanel                                            // a Panel that paints it
// ======================================================

internal static class EditorBackdrop
{
    private static Image? image;
    private static Stream? stream;
    private static bool animated;
    private static string loadedPath = "";
    private static Bitmap? bake;
    private static (int Frame, Size Size, int Fit, int Align, int Strength, int Back) bakeKey;
    private static int frame;

    /// <summary>A picture is behind the panels.</summary>
    public static bool Active => image != null;

    /// <summary>A picture is behind the panels or a panel has its own picture: containers must let it show through.</summary>
    public static bool Glass => image != null || EditorSkin.Any;

    public static bool Animated => animated;

    /// <summary>The picture changed (a new file, a new frame of a GIF).</summary>
    public static event Action? Changed;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "editor-background");

    public const string FileFilter = "Pictures, GIFs and videos|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.mp4;*.webm;*.mov;*.mkv;*.avi;*.m4v|All files|*.*";

    public static bool IsVideo(string path) =>
        new[] { ".mp4", ".webm", ".mov", ".mkv", ".avi", ".m4v" }.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Loads what the look says (or nothing). Call again after the path changed.</summary>
    public static void Use(EditorLook? look)
    {
        string path = look?.BackgroundPath ?? "";

        if (path == loadedPath && (path.Length == 0) == (image == null))
            return;

        Unload();
        loadedPath = path;

        if (path.Length == 0 || !File.Exists(path))
        {
            Changed?.Invoke();
            return;
        }

        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            Image loaded = Image.FromStream(stream);

            if (ImageAnimator.CanAnimate(loaded))
            {
                animated = true;
                image = loaded;
                ImageAnimator.Animate(loaded, OnFrame);
            }
            else
            {
                // Still pictures are kept to a sensible size; they are repainted often.
                double scale = Math.Min(1.0, 1600.0 / Math.Max(loaded.Width, loaded.Height));
                Bitmap small = new(Math.Max(1, (int)(loaded.Width * scale)), Math.Max(1, (int)(loaded.Height * scale)), PixelFormat.Format32bppPArgb);

                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(loaded, 0, 0, small.Width, small.Height);
                }

                loaded.Dispose();
                stream.Dispose();
                stream = null;
                image = small;
            }
        }
        catch
        {
            Unload();
        }

        Changed?.Invoke();
    }

    private static void Unload()
    {
        Image? old = image;
        image = null;

        if (old != null)
        {
            if (animated)
                ImageAnimator.StopAnimate(old, OnFrame);

            old.Dispose();
        }

        stream?.Dispose();
        stream = null;
        animated = false;
        bake?.Dispose();
        bake = null;
        loadedPath = "";
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        Interlocked.Increment(ref frame);
    }

    /// <summary>Called by the editor on a slow timer for a GIF: next picture.</summary>
    public static void Tick()
    {
        if (animated && image != null)
        {
            try
            {
                ImageAnimator.UpdateFrames(image);
            }
            catch
            {
                // A frame that cannot be shown is skipped.
            }

            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Copies a chosen file into the app's folder (a video becomes a looping GIF: 10 s, 480 px, 15 fps) and returns the path.
    /// Blocking: call it from a background thread.
    /// </summary>
    public static string Import(string source, string ffmpeg)
    {
        Directory.CreateDirectory(Folder);
        string ext = Path.GetExtension(source).ToLowerInvariant();
        string target = Path.Combine(Folder, "background-" + DateTime.Now.Ticks + (IsVideo(source) ? ".gif" : ext));

        if (!IsVideo(source))
        {
            File.Copy(source, target, true);
            return target;
        }

        ProcessStartInfo info = new(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };

        foreach (string arg in new[]
                 {
                     "-y", "-i", source, "-t", "10", "-an", "-vf",
                     "fps=15,scale=480:-2:flags=lanczos,split[a][b];[a]palettegen=max_colors=128[p];[b][p]paletteuse=dither=bayer", target
                 })
            info.ArgumentList.Add(arg);

        using Process process = Process.Start(info) ?? throw new InvalidOperationException("ffmpeg did not start.");
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();

        if (!process.WaitForExit(180_000))
        {
            process.Kill();
            throw new TimeoutException("Converting the video took too long.");
        }

        if (process.ExitCode != 0 || !File.Exists(target))
            throw new InvalidOperationException("ffmpeg could not read that video.");

        return target;
    }

    /// <summary>Removes the imported pictures of earlier looks (the one in use is kept).</summary>
    public static void Tidy(string keep)
    {
        try
        {
            if (!Directory.Exists(Folder))
                return;

            foreach (string file in Directory.GetFiles(Folder, "background-*"))
            {
                if (!string.Equals(file, keep, StringComparison.OrdinalIgnoreCase) && !string.Equals(file, loadedPath, StringComparison.OrdinalIgnoreCase))
                    File.Delete(file);
            }
        }
        catch
        {
            // A file in use is left for next time.
        }
    }

    // The whole window's picture, laid out once.
    private static Bitmap? Bake(Size size, EditorLook look)
    {
        if (image == null || size.Width <= 0 || size.Height <= 0)
            return null;

        var key = (animated ? frame : 0, size, look.BackgroundFit, look.BackgroundAlign, look.BackgroundStrength, MenuSkin.Back.ToArgb());

        if (bake != null && bake.Size == size && key.Equals(bakeKey))
            return bake;

        bake?.Dispose();
        bake = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);

        using Graphics g = Graphics.FromImage(bake);
        g.Clear(MenuSkin.Back);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        using ImageAttributes attributes = new();
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Clamp(look.BackgroundStrength, 0, 100) / 100f });

        float iw = image.Width, ih = image.Height, aw = size.Width, ah = size.Height;
        float ax = look.BackgroundAlign % 3 * 0.5f, ay = look.BackgroundAlign / 3 * 0.5f;

        void Draw(RectangleF dest) => g.DrawImage(image, Rectangle.Round(dest), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);

        switch (look.BackgroundFit)
        {
            case 2:
                Draw(new RectangleF(0, 0, aw, ah));
                break;

            case 4:
            {
                float ox = (aw - iw) * ax, oy = (ah - ih) * ay;
                float sx = ox - (float)Math.Ceiling(ox / iw) * iw, sy = oy - (float)Math.Ceiling(oy / ih) * ih;

                for (float y = sy; y < ah; y += ih)
                    for (float x = sx; x < aw; x += iw)
                        Draw(new RectangleF(x, y, iw, ih));

                break;
            }

            default:
            {
                float scale = look.BackgroundFit switch { 0 => Math.Max(aw / iw, ah / ih), 1 => Math.Min(aw / iw, ah / ih), _ => 1f };
                float w = iw * scale, h = ih * scale;
                Draw(new RectangleF((aw - w) * ax, (ah - h) * ay, w, h));
                break;
            }
        }

        bakeKey = key;
        return bake;
    }

    /// <summary>
    /// Paints the part of the window's picture that lies behind <paramref name="area"/> of <paramref name="control"/>.
    /// Returns false when there is no picture (nothing was painted).
    /// </summary>
    public static bool Paint(Graphics g, Control control, Rectangle area)
    {
        EditorLook? look = MenuSkin.Look;
        Form? form = control.FindForm();

        if (look == null || form is not VideoEditorForm || image == null || area.Width <= 0 || area.Height <= 0)
            return false;

        try
        {
            Bitmap? picture = Bake(form.ClientSize, look);

            if (picture == null)
                return false;

            Point origin = form.PointToClient(control.PointToScreen(Point.Empty));
            Rectangle source = new(area.X + origin.X, area.Y + origin.Y, area.Width, area.Height);
            source.Intersect(new Rectangle(Point.Empty, picture.Size));

            if (source.Width <= 0 || source.Height <= 0)
                return false;

            GraphicsState state = g.Save();
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(picture, new Rectangle(source.X - origin.X, source.Y - origin.Y, source.Width, source.Height), source, GraphicsUnit.Pixel);
            g.Restore(state);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

// A panel that shows the editor's backdrop (the picture behind the panels) instead of a flat colour.
internal class SkinPanel : Panel
{
    /// <summary>The picture role of this panel (see EditorSkin): "header", "tools", "details", "timeline", "player".</summary>
    public string Role { get; set; } = "";

    public SkinPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        MenuSkin.Clear(e.Graphics, this, BackColor.A == 255 ? BackColor : MenuSkin.Back, e.ClipRectangle);
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);

        if (EditorBackdrop.Active)
            Invalidate(true);
    }
}
