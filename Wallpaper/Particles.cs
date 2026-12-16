using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;
using Color = System.Windows.Media.Color;

namespace UtilMaster3000;

// ======================================================
// PARTICLES OF YOUR OWN  (App/ParticleEffect.cs says what they are)
//   ParticleSystem fire = new();  fire.Use(effect);
//   fire.Burst(at, effect.Count, unit, strength);   or   fire.Stream(at, seconds, unit, strength);
//   fire.Update(seconds, unit);   fire.Draw(drawingContext, unit, size);
// Each thread makes its own (the pictures belong to it). Colour and "light" are baked into copies of the frames, kept.
// ======================================================

/// <summary>A sprite sheet cut into its frames, and copies of them in the colours asked for.</summary>
internal sealed class Flipbook
{
    private const int Biggest = 256;               // a frame is never held larger: many may be on screen

    private readonly List<(byte[] Pixels, int Width, int Height)> frames = new();
    private readonly Dictionary<(int Frame, int Tint, int Light), BitmapSource> made = new();

    public int Frames => frames.Count;

    /// <summary>The picture's width against its height.</summary>
    public double Shape { get; private set; } = 1;

    /// <summary>Null when the file is gone or is not a picture.</summary>
    public static Flipbook? Load(string path, int columns, int rows)
    {
        if (path.Length == 0)
            return Dot();

        try
        {
            using FileStream stream = File.OpenRead(path);
            BitmapFrame sheet = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            columns = Math.Clamp(columns, 1, 32);
            rows = Math.Clamp(rows, 1, 32);
            int cellWide = sheet.PixelWidth / columns, cellHigh = sheet.PixelHeight / rows;

            if (cellWide < 1 || cellHigh < 1)
                return null;

            BitmapSource straight = new FormatConvertedBitmap(sheet, PixelFormats.Pbgra32, null, 0);
            double shrink = Math.Min(1, Biggest / (double)Math.Max(cellWide, cellHigh));
            Flipbook book = new() { Shape = cellWide / (double)cellHigh };

            for (int row = 0; row < rows && book.frames.Count < 1024; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    BitmapSource cell = new CroppedBitmap(straight, new Int32Rect(column * cellWide, row * cellHigh, cellWide, cellHigh));

                    if (shrink < 1)
                        cell = new FormatConvertedBitmap(new TransformedBitmap(cell, new ScaleTransform(shrink, shrink)), PixelFormats.Pbgra32, null, 0);

                    byte[] pixels = new byte[cell.PixelWidth * cell.PixelHeight * 4];
                    cell.CopyPixels(pixels, cell.PixelWidth * 4, 0);
                    book.frames.Add((pixels, cell.PixelWidth, cell.PixelHeight));
                }
            }

            return book;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                                       or FileFormatException or System.Runtime.InteropServices.COMException or OverflowException)
        {
            WallpaperEngine.Log($"cannot use {path} as a flipbook: {ex.Message}");
            return null;
        }
    }

    // ---------------------------------------------------------------- looking at a sheet

    /// <summary>
    /// How a sheet seems to be cut: the most equal parts, across and down, with nothing drawn on the lines between and
    /// something in each part (1 x 1 where it cannot be told). Black: the picture has a black ground, not a see-through one.
    /// Null when Windows cannot read the picture.
    /// </summary>
    public static (int Columns, int Rows, bool Black)? Guess(string path)
    {
        if (Read(path) is not { } sheet)
            return null;

        (byte[] pixels, int width, int height) = sheet;
        bool through = pixels[3] < 24;
        int ground = pixels[0] + pixels[1] + pixels[2];
        int[] across = new int[width], down = new int[height];

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                bool drawn = through ? pixels[i + 3] >= 24
                    : Math.Abs(pixels[i] - pixels[0]) > 24 || Math.Abs(pixels[i + 1] - pixels[1]) > 24 || Math.Abs(pixels[i + 2] - pixels[2]) > 24;

                if (drawn)
                {
                    across[x]++;
                    down[y]++;
                }
            }
        }

        static int Parts(int[] line, int other)
        {
            int spare = other / 400;            // (a stray speck is not a drawing)

            foreach (int n in new[] { 16, 8, 6, 5, 4, 3, 2 })
            {
                bool cut = line.Length >= n * 8;

                for (int part = 0; cut && part < n; part++)
                {
                    int from = part * line.Length / n, to = (part + 1) * line.Length / n;

                    if (part > 0)
                        cut = line[from - 1] <= spare && line[from] <= spare;

                    cut = cut && line.Skip(from).Take(to - from).Any(count => count > spare);
                }

                if (cut)
                    return n;
            }

            return 1;
        }

        return (Parts(across, height), Parts(down, width), !through && ground < 48);
    }

    /// <summary>The sheet drawn small with the lines it is cut by, to see that the layout fits.</summary>
    public static System.Drawing.Bitmap? Chart(string path, int side, int columns, int rows, System.Drawing.Color line)
    {
        if (Read(path) is not { } sheet)
            return null;

        (byte[] pixels, int width, int height) = sheet;
        using System.Drawing.Bitmap whole = new(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        System.Drawing.Imaging.BitmapData data = whole.LockBits(new System.Drawing.Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, whole.PixelFormat);
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        whole.UnlockBits(data);

        double fit = Math.Min(side / (double)width, side / (double)height);
        System.Drawing.Bitmap small = new(Math.Max(1, (int)(width * fit)), Math.Max(1, (int)(height * fit)));
        using System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(small);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.DrawImage(whole, 0, 0, small.Width, small.Height);

        using System.Drawing.Pen pen = new(line, 1);

        for (int c = 0; c <= columns; c++)
            g.DrawLine(pen, Math.Min(small.Width - 1, c * small.Width / columns), 0, Math.Min(small.Width - 1, c * small.Width / columns), small.Height);

        for (int r = 0; r <= rows; r++)
            g.DrawLine(pen, 0, Math.Min(small.Height - 1, r * small.Height / rows), small.Width, Math.Min(small.Height - 1, r * small.Height / rows));

        return small;
    }

    // Any picture Windows can read (PNG, JPEG, WebP, ...), whatever its name ends with.
    private static (byte[] Pixels, int Width, int Height)? Read(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            FormatConvertedBitmap picture = new(BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad), PixelFormats.Bgra32, null, 0);

            if ((long)picture.PixelWidth * picture.PixelHeight > 8192L * 8192)
                return null;

            byte[] pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return (pixels, picture.PixelWidth, picture.PixelHeight);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                                       or FileFormatException or System.Runtime.InteropServices.COMException or OverflowException)
        {
            WallpaperEngine.Log($"cannot read {path}: {ex.Message}");
            return null;
        }
    }

    // Without a picture of your own: a soft round dot.
    private static Flipbook Dot()
    {
        const int side = 64;
        byte[] pixels = new byte[side * side * 4];

        for (int y = 0; y < side; y++)
        {
            for (int x = 0; x < side; x++)
            {
                double dx = (x + 0.5) / side * 2 - 1, dy = (y + 0.5) / side * 2 - 1;
                double near = Math.Clamp(1 - Math.Sqrt(dx * dx + dy * dy), 0, 1);
                byte light = (byte)(255 * Math.Min(1, near * near * 1.7));
                int at = (y * side + x) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = pixels[at + 3] = light;
            }
        }

        Flipbook book = new();
        book.frames.Add((pixels, side, side));
        return book;
    }

    /// <summary>
    /// A frame multiplied by a colour. The pixels are "premultiplied", so lowering only their see-through value by the
    /// light's share leaves that much of the colour added to what is behind: light, as Roblox's LightEmission.
    /// </summary>
    public BitmapSource Frame(int index, Color tint, double light)
    {
        // (in steps, so copies can be kept and used again)
        int colour = (tint.R >> 3 << 10) | (tint.G >> 3 << 5) | (tint.B >> 3), shine = (int)Math.Round(Math.Clamp(light, 0, 1) * 10);

        if (made.TryGetValue((index, colour, shine), out BitmapSource? ready))
            return ready;

        (byte[] pixels, int width, int height) = frames[index];
        byte[] copy = new byte[pixels.Length];
        int red = (colour >> 10) * 255 / 31, green = (colour >> 5 & 31) * 255 / 31, blue = (colour & 31) * 255 / 31, solid = 10 - shine;

        for (int i = 0; i < pixels.Length; i += 4)
        {
            copy[i] = (byte)(pixels[i] * blue / 255);
            copy[i + 1] = (byte)(pixels[i + 1] * green / 255);
            copy[i + 2] = (byte)(pixels[i + 2] * red / 255);
            copy[i + 3] = (byte)(pixels[i + 3] * solid / 10);
        }

        BitmapSource picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, copy, width * 4);
        picture.Freeze();

        // (kept up to about 64 MB; then started again)
        if (made.Count > 0 && (long)made.Count * pixels.Length > 64L * 1024 * 1024)
            made.Clear();

        return made[(index, colour, shine)] = picture;
    }
}

internal sealed class ParticleSystem
{
    private const int Most = 600;

    private struct Particle
    {
        public double X, Y, SpeedX, SpeedY, Age, Life, Turn, Spin, Fps;
        public int Start, Seed;
    }

    private readonly List<Particle> particles = new();
    private readonly Random random = new();
    private ParticleEffect effect = new();
    private Flipbook? book;
    private string loaded = "\0";
    private double owed;

    public int Count => particles.Count;

    /// <summary>Tests: the frame each live particle shows.</summary>
    internal IEnumerable<int> Showing => particles.Select(Frame);

    /// <summary>The effect to be; its picture is read again only when it (or its cutting) changed.</summary>
    public void Use(ParticleEffect now)
    {
        effect = now;
        string which = $"{now.Texture}|{now.Columns}x{now.Rows}|{(File.Exists(now.Texture) ? File.GetLastWriteTimeUtc(now.Texture).Ticks : 0)}";

        if (which == loaded)
            return;

        loaded = which;
        book = Flipbook.Load(now.Texture, now.Columns, now.Rows) ?? Flipbook.Load("", 1, 1);
        particles.Clear();
    }

    public void Clear()
    {
        particles.Clear();
        owed = 0;
    }

    private double Between(double a, double b) => a + (b - a) * random.NextDouble();

    private void Born(double x, double y, double unit, double size)
    {
        if (particles.Count >= Most || book == null)
            return;

        double angle = (effect.Direction + Between(-effect.Spread / 2, effect.Spread / 2)) * Math.PI / 180;
        double speed = Between(effect.SpeedMin, effect.SpeedMax) * unit * size;

        if (effect.Radius > 0)
        {
            double far = Math.Sqrt(random.NextDouble()) * effect.Radius * unit * size, round = random.NextDouble() * Math.PI * 2;
            x += Math.Cos(round) * far;
            y += Math.Sin(round) * far;
        }

        particles.Add(new Particle
        {
            X = x,
            Y = y,
            SpeedX = Math.Cos(angle) * speed,
            SpeedY = Math.Sin(angle) * speed,
            Life = Math.Max(0.05, Between(effect.LifeMin, effect.LifeMax)),
            Turn = Between(effect.RotationMin, effect.RotationMax),
            Spin = Between(effect.SpinMin, effect.SpinMax),
            Fps = Between(effect.FpsMin, effect.FpsMax),
            Start = effect.StartRandom ? random.Next(book.Frames) : 0,
            Seed = random.Next(100000)
        });
    }

    /// <summary>Many at once, from one place (a click).</summary>
    public void Burst(Point at, int count, double unit, double strength, double size = 1)
    {
        for (int i = 0; i < (int)Math.Round(count * strength); i++)
            Born(at.X, at.Y, unit, size);
    }

    /// <summary>As many as these seconds bring, from one place.</summary>
    public void Stream(Point at, double seconds, double unit, double strength, double size = 1)
    {
        for (owed += effect.Rate * strength * seconds; owed >= 1; owed--)
            Born(at.X, at.Y, unit, size);
    }

    /// <summary>As many as these seconds bring, from anywhere in the effect's area of the screen.</summary>
    public void Fill(double width, double height, double seconds, double unit, double strength, double size = 1)
    {
        for (owed += effect.Rate * strength * seconds; owed >= 1; owed--)
        {
            double y = effect.Area switch { "top" => -20 * unit, "bottom" => height + 20 * unit, _ => random.NextDouble() * height };
            Born(random.NextDouble() * width, y, unit, size);
        }
    }

    public void Update(double seconds, double unit)
    {
        double drag = Math.Exp(-effect.Drag * seconds);

        for (int i = particles.Count - 1; i >= 0; i--)
        {
            Particle p = particles[i];
            p.Age += seconds;

            if (p.Age >= p.Life)
            {
                particles.RemoveAt(i);
                continue;
            }

            p.SpeedX = p.SpeedX * drag + effect.GravityX * unit * seconds;
            p.SpeedY = p.SpeedY * drag + effect.GravityY * unit * seconds;
            p.X += p.SpeedX * seconds;
            p.Y += p.SpeedY * seconds;
            p.Turn += p.Spin * seconds;
            particles[i] = p;
        }
    }

    private int Frame(Particle p)
    {
        int n = book?.Frames ?? 1;

        if (n <= 1)
            return 0;

        int step = (int)(p.Age * p.Fps);

        switch (effect.Mode)
        {
            case "once":
                return Math.Min(n - 1, (int)(p.Age / p.Life * n));

            case "pingpong":
                int there = (p.Start + step) % (2 * n - 2);
                return there < n ? there : 2 * n - 2 - there;

            case "random":
                return (int)((uint)HashCode.Combine(p.Seed, step) % (uint)n);

            default:
                return (p.Start + step) % n;
        }
    }

    /// <summary>A value over a life: straight from key to key.</summary>
    public static double At(List<NumberKey> keys, double t)
    {
        if (keys.Count == 0)
            return 0;

        for (int i = 1; i < keys.Count; i++)
        {
            if (t <= keys[i].T)
            {
                NumberKey a = keys[i - 1], b = keys[i];
                return a.V + (b.V - a.V) * Math.Clamp((t - a.T) / Math.Max(1e-6, b.T - a.T), 0, 1);
            }
        }

        return keys[^1].V;
    }

    public static Color ColourAt(List<ColourKey> keys, double t)
    {
        static Color Of(string hex)
        {
            try
            {
                System.Drawing.Color c = System.Drawing.ColorTranslator.FromHtml(hex);
                return Color.FromRgb(c.R, c.G, c.B);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                return Colors.White;
            }
        }

        if (keys.Count == 0)
            return Colors.White;

        for (int i = 1; i < keys.Count; i++)
        {
            if (t <= keys[i].T)
            {
                double share = Math.Clamp((t - keys[i - 1].T) / Math.Max(1e-6, keys[i].T - keys[i - 1].T), 0, 1);
                Color a = Of(keys[i - 1].C), b = Of(keys[i].C);
                return Color.FromRgb((byte)(a.R + (b.R - a.R) * share), (byte)(a.G + (b.G - a.G) * share), (byte)(a.B + (b.B - a.B) * share));
            }
        }

        return Of(keys[^1].C);
    }

    public void Draw(DrawingContext g, double unit, double size = 1)
    {
        if (book == null)
            return;

        foreach (Particle p in particles)
        {
            double t = p.Age / p.Life;
            double high = At(effect.Size, t) * unit * size, solid = 1 - Math.Clamp(At(effect.Transparency, t), 0, 1);

            if (high < 0.3 || solid < 0.01)
                continue;

            double wide = high * book.Shape;
            BitmapSource picture = book.Frame(Frame(p), ColourAt(effect.Colour, t), effect.LightEmission);

            g.PushOpacity(solid);
            bool turned = p.Turn != 0;

            if (turned)
                g.PushTransform(new RotateTransform(p.Turn, p.X, p.Y));

            g.DrawImage(picture, new Rect(p.X - wide / 2, p.Y - high / 2, wide, high));

            if (turned)
                g.Pop();

            g.Pop();
        }
    }
}
