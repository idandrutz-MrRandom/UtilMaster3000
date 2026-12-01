using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace UtilMaster3000;

// The loudness of each file along its length, worked out once with ffmpeg and kept: the mixer's meter reads it
// at the playhead (times the clip's volume and fades), so it shows the sound without having to play it.
internal static class AudioLevels
{
    /// <summary>Seconds each stored value covers.</summary>
    public const double Step = 0.05;

    private static readonly Dictionary<string, float[]> Done = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Busy = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The loudest sample (0..1) of the file in the 50 ms around that second, or -1 when it is not measured yet.</summary>
    public static float Peak(string path, double second)
    {
        if (!Done.TryGetValue(path, out float[]? levels))
            return -1;

        int i = (int)Math.Floor(Math.Max(0, second) / Step);
        return i < levels.Length ? levels[i] : 0;
    }

    public static bool Known(string path) => Done.ContainsKey(path);

    /// <summary>Measures a file in the background (once). Calls done on the UI thread when it is ready.</summary>
    public static async void Measure(string ffmpeg, string path, Action done)
    {
        if (Done.ContainsKey(path) || !Busy.Add(path) || !File.Exists(path))
            return;

        SynchronizationContext? ui = SynchronizationContext.Current;

        float[] levels = await Task.Run(() => Read(ffmpeg, path));
        Busy.Remove(path);
        Done[path] = levels;
        ui?.Post(_ => done(), null);
    }

    private static float[] Read(string ffmpeg, string path)
    {
        List<float> result = new();

        try
        {
            using Process process = new()
            {
                StartInfo = new ProcessStartInfo(ffmpeg)
                {
                    // Mono, 8 kHz is plenty to see how loud it is.
                    Arguments = $"-hide_banner -loglevel quiet -nostdin -i \"{path}\" -vn -ac 1 -ar 8000 -f s16le -",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();

            const int block = (int)(8000 * Step) * 2;
            byte[] buffer = new byte[block];
            Stream stream = process.StandardOutput.BaseStream;

            while (true)
            {
                int got = 0;

                while (got < block)
                {
                    int n = stream.Read(buffer, got, block - got);

                    if (n <= 0)
                        break;

                    got += n;
                }

                if (got < 2)
                    break;

                int peak = 0;

                for (int i = 0; i + 1 < got; i += 2)
                    peak = Math.Max(peak, Math.Abs((short)(buffer[i] | buffer[i + 1] << 8)));

                result.Add(peak / 32768f);

                if (got < block)
                    break;
            }

            process.WaitForExit(2000);
        }
        catch
        {
            // No sound or no ffmpeg: the meter stays empty.
        }

        return result.ToArray();
    }

    public static float ToDb(float level) => level <= 0.00001f ? -90f : 20f * MathF.Log10(level);
}

// A level meter in the menu's style: a bar from -48 dB to +6 dB with marks, the accent colour for normal levels,
// amber near the top and red above 0 dB, and a thin line that holds the highest recent level.
internal sealed class LevelMeter : Control
{
    private const float Floor = -48f, Ceiling = 6f;

    private float hold;

    /// <summary>Level in dB (-90 = silence).</summary>
    public float Db { get; private set; } = -90f;

    public LevelMeter()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 22;
        Font = MenuSkin.Font(7f);
    }

    /// <summary>Shows a level (0..1+). Falls back smoothly while playing and holds the top line a little.</summary>
    public void SetLevel(float value, bool smooth)
    {
        float db = AudioLevels.ToDb(value);
        float shown = smooth ? Math.Max(db, Db - 3f) : db;
        hold = db >= hold || !smooth ? db : Math.Max(hold - 0.6f, db);

        if (Math.Abs(shown - Db) < 0.05f && Math.Abs(hold - Db) < 0.05f)
            return;

        Db = shown;
        Invalidate();
    }

    private float X(float db, int width) => (Math.Clamp(db, Floor, Ceiling) - Floor) / (Ceiling - Floor) * width;

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        MenuSkin.Clear(g, this, BackColor.A == 255 ? BackColor : MenuSkin.Back);

        Rectangle bar = new(1, 2, Width - 3, Math.Max(6, Height - 14));

        using (GraphicsPath path = MenuSkin.Round(bar, 3))
        using (SolidBrush well = new(Color.FromArgb(120, Theme.Mix(MenuSkin.Back, Color.Black, 0.5f))))
            g.FillPath(well, path);

        // Colour bands by level.
        float fill = X(Db, bar.Width);
        float amber = X(-9f, bar.Width), red = X(0f, bar.Width);
        GraphicsState state = g.Save();
        g.SetClip(new RectangleF(bar.X, bar.Y, fill, bar.Height));

        using (SolidBrush a = new(MenuSkin.Accent))
            g.FillRectangle(a, bar.X, bar.Y, Math.Min(fill, amber), bar.Height);

        if (fill > amber)
            using (SolidBrush y = new(Color.FromArgb(240, 190, 60)))
                g.FillRectangle(y, bar.X + amber, bar.Y, Math.Min(fill, red) - amber, bar.Height);

        if (fill > red)
            using (SolidBrush r = new(Color.FromArgb(235, 70, 70)))
                g.FillRectangle(r, bar.X + red, bar.Y, fill - red, bar.Height);

        g.Restore(state);

        // The held peak.
        if (hold > Floor)
        {
            using Pen top = new(hold > 0 ? Color.FromArgb(235, 70, 70) : MenuSkin.Strong, 2f);
            int x = bar.X + (int)X(hold, bar.Width);
            g.DrawLine(top, x, bar.Y, x, bar.Bottom - 1);
        }

        // Marks every 6 / 12 dB.
        using Pen mark = new(Color.FromArgb(110, MenuSkin.Text));

        foreach (int db in new[] { -48, -36, -24, -12, -6, 0 })
        {
            int x = bar.X + (int)X(db, bar.Width);
            g.DrawLine(mark, x, bar.Bottom, x, bar.Bottom + 3);

            string text = db.ToString();
            Size size = TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPadding);
            int left = Math.Clamp(x - size.Width / 2, 0, Math.Max(0, Width - size.Width));
            TextRenderer.DrawText(g, text, Font, new Point(left, bar.Bottom + 3), Color.FromArgb(160, MenuSkin.Text), TextFormatFlags.NoPadding);
        }
    }
}
