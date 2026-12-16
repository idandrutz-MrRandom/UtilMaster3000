using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;
using Color = System.Windows.Media.Color;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;

namespace UtilMaster3000;

// ======================================================
// DRAWN BACKGROUNDS
// Living backgrounds made by the program itself: no files, any size, in the theme's colours or your own.
//   Scene scene = Scenes.Make("aurora");  scene.Draw(drawingContext, width, height, seconds, colours);
// ======================================================

internal readonly record struct SceneColours(Color One, Color Two, Color Back)
{
    /// <summary>The user's two colours, or the theme's.</summary>
    public static SceneColours From(WallpaperSettings s) => new(
        Own(s.Colour1, Theme.Accent),
        Own(s.Colour2, Theme.Mix(Theme.Accent, System.Drawing.Color.FromArgb(120, 60, 220), 0.6f)),
        Of(Theme.Mix(Theme.Background, System.Drawing.Color.Black, 0.35f)));

    private static Color Of(System.Drawing.Color c) => Color.FromRgb(c.R, c.G, c.B);

    private static Color Own(string hex, System.Drawing.Color otherwise)
    {
        try
        {
            return Of(hex.Length > 0 ? System.Drawing.ColorTranslator.FromHtml(hex) : otherwise);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return Of(otherwise);
        }
    }
}

internal abstract class Scene
{
    public abstract void Draw(DrawingContext g, double width, double height, double time, SceneColours colours);

    /// <summary>Pictures a second this one needs, when "wanted" is what was asked for.</summary>
    public virtual int Fps(int wanted) => wanted;

    protected static Color Fade(Color c, int alpha) => Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), c.R, c.G, c.B);

    protected static Color Blend(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    protected static SolidColorBrush Solid(Color c)
    {
        SolidColorBrush brush = new(c);
        brush.Freeze();
        return brush;
    }
}

internal static class Scenes
{
    public static readonly (string Id, string Name)[] All =
    {
        ("aurora", "Aurora"), ("stars", "Night sky"), ("waves", "Waves"), ("rain", "Code rain"), ("clock", "Clock")
    };

    public static Scene Make(string id) => id switch
    {
        "stars" => new StarsScene(),
        "waves" => new WavesScene(),
        "rain" => new RainScene(),
        "clock" => new ClockScene(),
        _ => new AuroraScene()
    };

    /// <summary>A still of a scene, for the picker.</summary>
    public static System.Drawing.Bitmap Thumbnail(string id, int width, int height, SceneColours colours)
    {
        DrawingVisual visual = new();

        using (DrawingContext g = visual.RenderOpen())
        {
            g.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
            Make(id).Draw(g, width, height, 14, colours);
            g.Pop();
        }

        RenderTargetBitmap shot = new(width, height, 96, 96, PixelFormats.Pbgra32);
        shot.Render(visual);

        System.Drawing.Bitmap picture = new(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        System.Drawing.Imaging.BitmapData data = picture.LockBits(new System.Drawing.Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, picture.PixelFormat);
        shot.CopyPixels(new System.Windows.Int32Rect(0, 0, width, height), data.Scan0, data.Stride * height, data.Stride);
        picture.UnlockBits(data);
        return picture;
    }

    // ---------------------------------------------------------------- soft lights drifting over a dark sky

    private sealed class AuroraScene : Scene
    {
        private SceneColours made;
        private Brush? back, one, two;

        public override void Draw(DrawingContext g, double width, double height, double time, SceneColours colours)
        {
            if (back == null || made != colours)
            {
                made = colours;
                back = Solid(colours.Back);
                one = Glow(colours.One);
                two = Glow(colours.Two);
            }

            g.DrawRectangle(back, null, new Rect(0, 0, width, height));

            for (int i = 0; i < 5; i++)
            {
                double a = time * (0.05 + 0.014 * i) + i * 1.7;
                Point middle = new(width * (0.5 + 0.4 * Math.Sin(a * 1.3 + i)), height * (0.5 + 0.34 * Math.Cos(a * 0.9 + i * 2)));

                g.DrawEllipse(i % 2 == 0 ? one : two, null, middle, width * (0.3 + 0.07 * Math.Sin(a * 2)), height * (0.34 + 0.06 * Math.Cos(a * 1.6)));
            }
        }

        private static Brush Glow(Color c)
        {
            RadialGradientBrush glow = new(Fade(c, 125), Fade(c, 0));
            glow.Freeze();
            return glow;
        }
    }

    // ---------------------------------------------------------------- stars that drift and twinkle, now and then one falls

    private sealed class StarsScene : Scene
    {
        private readonly (double X, double Y, double Size, double Speed, double Phase, bool Tinted)[] stars = Scatter();
        private readonly Brush?[] white = new Brush?[8], tinted = new Brush?[8];
        private SceneColours made;
        private Brush? back;

        private static (double, double, double, double, double, bool)[] Scatter()
        {
            Random random = new(7);
            var all = new (double, double, double, double, double, bool)[260];

            for (int i = 0; i < all.Length; i++)
            {
                double near = Math.Pow(random.NextDouble(), 2.5);
                all[i] = (random.NextDouble(), random.NextDouble(), 0.7 + near * 2.2, 0.0015 + near * 0.008, random.NextDouble() * 6.28, random.Next(5) == 0);
            }

            return all;
        }

        public override void Draw(DrawingContext g, double width, double height, double time, SceneColours colours)
        {
            if (back == null || made != colours)
            {
                made = colours;
                LinearGradientBrush sky = new(colours.Back, Blend(colours.Back, colours.Two, 0.28), 90);
                sky.Freeze();
                back = sky;

                for (int i = 0; i < 8; i++)
                {
                    white[i] = Solid(Fade(Colors.White, 40 + i * 30));
                    tinted[i] = Solid(Fade(colours.One, 60 + i * 27));
                }
            }

            g.DrawRectangle(back, null, new Rect(0, 0, width, height));
            double unit = Math.Max(0.45, height / 1080);

            foreach (var star in stars)
            {
                int level = (int)Math.Clamp(4.6 + 3 * Math.Sin(time * 0.9 + star.Phase * 3), 0, 7);
                Point at = new((star.X + time * star.Speed) % 1 * width, star.Y * height);

                g.DrawEllipse(star.Tinted ? tinted[level] : white[level], null, at, star.Size * unit, star.Size * unit);
            }

            // One falls every nine seconds, from a different place each time.
            double turn = time % 9;

            if (turn < 1.1)
            {
                int which = (int)(time / 9);
                double x = width * (0.15 + 0.7 * ((which * 0.618) % 1)), y = height * (0.08 + 0.3 * ((which * 0.377) % 1));
                double reach = turn / 1.1 * width * 0.22;
                int alpha = (int)(230 * Math.Sin(turn / 1.1 * Math.PI));

                for (int i = 0; i < 14; i++)
                    g.DrawEllipse(white[Math.Clamp(alpha / 32 - i / 2, 0, 7)], null, new Point(x + reach - i * 7 * unit, y + (reach - i * 7 * unit) * 0.45), 2 * unit, 2 * unit);
            }
        }
    }

    // ---------------------------------------------------------------- layers of water

    private sealed class WavesScene : Scene
    {
        private SceneColours made;
        private Brush? back;
        private readonly Brush?[] layers = new Brush?[4];

        public override void Draw(DrawingContext g, double width, double height, double time, SceneColours colours)
        {
            if (back == null || made != colours)
            {
                made = colours;
                LinearGradientBrush sky = new(colours.Back, Blend(colours.Back, colours.One, 0.22), 90);
                sky.Freeze();
                back = sky;

                for (int i = 0; i < 4; i++)
                    layers[i] = Solid(Fade(Blend(colours.Two, colours.One, i / 3.0), 55 + i * 18));
            }

            g.DrawRectangle(back, null, new Rect(0, 0, width, height));
            double step = Math.Max(4, width / 120);

            for (int i = 0; i < 4; i++)
            {
                double rest = height * (0.62 + i * 0.085), tall = height * (0.045 - i * 0.006);
                StreamGeometry water = new();

                using (StreamGeometryContext path = water.Open())
                {
                    path.BeginFigure(new Point(0, height), true, true);

                    for (double x = 0; x <= width + step; x += step)
                    {
                        double along = x / width * 6.2832;
                        double y = rest + tall * Math.Sin(along * (1.2 + i * 0.35) + time * (0.35 + i * 0.12) + i * 2) +
                                   tall * 0.45 * Math.Sin(along * (2.7 - i * 0.2) - time * (0.55 - i * 0.07) + i);
                        path.LineTo(new Point(x, y), false, false);
                    }

                    path.LineTo(new Point(width + step, height), false, false);
                }

                water.Freeze();
                g.DrawGeometry(layers[i], null, water);
            }
        }
    }

    // ---------------------------------------------------------------- columns of falling characters

    private sealed class RainScene : Scene
    {
        private const string Letters = "0123456789ABCDEF<>{}[]()=+-*/;:#$%&";
        private readonly Dictionary<(int Letter, int Level), FormattedText> texts = new();
        private readonly Brush[] levels = new Brush[7];
        private SceneColours made;
        private Brush? back;
        private double cell;

        public override void Draw(DrawingContext g, double width, double height, double time, SceneColours colours)
        {
            double size = Math.Max(7, Math.Round(height / 54));

            if (back == null || made != colours || cell != size)
            {
                made = colours;
                cell = size;
                texts.Clear();
                back = Solid(Blend(colours.Back, Colors.Black, 0.4));

                for (int i = 0; i < 6; i++)
                    levels[i] = Solid(Fade(colours.One, 225 - i * 36));

                levels[6] = Solid(Blend(colours.One, Colors.White, 0.75));      // (the one in front)
            }

            g.DrawRectangle(back, null, new Rect(0, 0, width, height));
            int columns = (int)(width / cell) + 1, rows = (int)(height / cell) + 1;

            for (int c = 0; c < columns; c++)
            {
                // Each column its own length, speed and start, the same on every run.
                double seed = (c * 0.6180339887) % 1;
                int tail = 8 + (int)(seed * 16);
                double speed = 5 + ((c * 0.7548776662) % 1) * 9;
                int head = (int)((time * speed + seed * 97) % (rows + tail + 10));

                for (int k = 0; k < tail; k++)
                {
                    int row = head - k;

                    if (row < 0 || row >= rows)
                        continue;

                    int letter = Math.Abs((c * 31 + row * 17 + (int)(time * 2 + (c + row) % 7)) % Letters.Length);
                    int level = k == 0 ? 6 : Math.Min(5, k * 6 / tail);

                    g.DrawText(Text(letter, level), new Point(c * cell, row * cell));
                }
            }
        }

        private FormattedText Text(int letter, int level)
        {
            if (!texts.TryGetValue((letter, level), out FormattedText? text))
                texts[(letter, level)] = text = new FormattedText(Letters[letter].ToString(), CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                    new Typeface("Consolas"), cell * 0.95, levels[level], 1.0);

            return text;
        }
    }

    // ---------------------------------------------------------------- the time and the day, large

    private sealed class ClockScene : Scene
    {
        private SceneColours made;
        private Brush? back, strong, quiet;

        public override int Fps(int wanted) => 2;

        public override void Draw(DrawingContext g, double width, double height, double time, SceneColours colours)
        {
            if (back == null || made != colours)
            {
                made = colours;
                LinearGradientBrush soft = new(Blend(colours.Back, colours.Two, 0.3), Blend(colours.Back, colours.One, 0.22), 35);
                soft.Freeze();
                back = soft;
                strong = Solid(Fade(Colors.White, 235));
                quiet = Solid(Fade(Colors.White, 150));
            }

            g.DrawRectangle(back, null, new Rect(0, 0, width, height));
            DateTime now = DateTime.Now;

            FormattedText clock = Line(now.ToString("HH:mm"), height * 0.22, strong!, System.Windows.FontWeights.Light);
            FormattedText day = Line(now.ToString("dddd, d MMMM"), height * 0.035, quiet!, System.Windows.FontWeights.Normal);

            g.DrawText(clock, new Point((width - clock.Width) / 2, height * 0.42 - clock.Height / 2));
            g.DrawText(day, new Point((width - day.Width) / 2, height * 0.42 + clock.Height / 2));
        }

        private static FormattedText Line(string words, double size, Brush brush, System.Windows.FontWeight weight) =>
            new(words, CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), System.Windows.FontStyles.Normal, weight, System.Windows.FontStretches.Normal), Math.Max(4, size), brush, 1.0);
    }
}
