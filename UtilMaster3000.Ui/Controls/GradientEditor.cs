using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// Colours over a life, as Roblox's ColorSequence: a bar with a marker for each. Drag a marker; click it to choose its
/// colour; click an empty place to add one; right-click to remove (the two ends stay). The host chooses colours.
///   GradientEditor colour = new();  colour.SetKeys(...);  colour.Picking += i => colour.SetColour(i, myPicker(colour.Keys[i].Colour));
/// </summary>
[KitComponent("Controls", "Colours over a life as markers on a gradient bar (a ColorSequence editor).")]
public sealed class GradientEditor : KitControl
{
    private readonly List<(double T, Color Colour)> keys = new() { (0, Color.White), (1, Color.White) };
    private int held = -1;
    private Point downAt;
    private bool moved;

    public GradientEditor() => Cursor = Cursors.Hand;

    public IReadOnlyList<(double T, Color Colour)> Keys => keys;

    /// <summary>A marker was moved, added, removed or recoloured.</summary>
    public event Action? Changed;

    /// <summary>A marker was clicked: choose its colour and hand it to <see cref="SetColour"/>.</summary>
    public event Action<int>? Picking;

    public void SetKeys(IEnumerable<(double T, Color Colour)> now)
    {
        keys.Clear();
        keys.AddRange(now.OrderBy(k => k.T));

        if (keys.Count == 0)
            keys.Add((0, Color.White));

        if (keys[0].T > 0)
            keys.Insert(0, (0, keys[0].Colour));

        if (keys[^1].T < 1)
            keys.Add((1, keys[^1].Colour));

        Invalidate();
    }

    public void SetColour(int index, Color colour)
    {
        if (index < 0 || index >= keys.Count)
            return;

        keys[index] = (keys[index].T, colour);
        Invalidate();
        Changed?.Invoke();
    }

    [KitSample]
    public static Control Sample()
    {
        GradientEditor sample = new() { Size = new Size(320, 48) };
        sample.SetKeys(new[] { (0.0, Color.Gold), (0.5, Color.OrangeRed), (1.0, Color.MediumPurple) });
        return sample;
    }

    private Rectangle Bar => new(S(8), S(6), Math.Max(1, Width - S(16)), Math.Max(S(12), Height - S(24)));

    private int X(double t) => Bar.X + (int)Math.Round(t * Bar.Width);

    private int Under(Point p)
    {
        for (int i = keys.Count - 1; i >= 0; i--)
        {
            if (Math.Abs(X(keys[i].T) - p.X) <= S(7) && p.Y >= Bar.Bottom - S(4))
                return i;
        }

        return -1;
    }

    protected override void PaintContent(Graphics g)
    {
        Rectangle bar = Bar;

        for (int i = 1; i < keys.Count; i++)
        {
            Rectangle part = Rectangle.FromLTRB(X(keys[i - 1].T), bar.Y, X(keys[i].T), bar.Bottom);

            if (part.Width < 1)
                continue;

            // (one wider than the part, or its first column repeats the far colour)
            using LinearGradientBrush fill = new(Rectangle.Inflate(part, 1, 0), keys[i - 1].Colour, keys[i].Colour, 0f);
            g.FillRectangle(fill, part);
        }

        using (Pen rim = new(Color.FromArgb(120, Style.Text), 1f))
            g.DrawRectangle(rim, bar);

        g.SmoothingMode = SmoothingMode.AntiAlias;

        for (int i = 0; i < keys.Count; i++)
        {
            int x = X(keys[i].T);
            Point[] marker = { new(x, bar.Bottom + S(2)), new(x - S(6), bar.Bottom + S(14)), new(x + S(6), bar.Bottom + S(14)) };

            using SolidBrush inside = new(keys[i].Colour);
            g.FillPolygon(inside, marker);
            using Pen edge = new(i == held ? Style.Strong : Style.Text, 1.5f);
            g.DrawPolygon(edge, marker);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int under = Under(e.Location);

        if (e.Button == MouseButtons.Right)
        {
            if (under > 0 && under < keys.Count - 1)
            {
                keys.RemoveAt(under);
                Invalidate();
                Changed?.Invoke();
            }

            return;
        }

        if (e.Button != MouseButtons.Left)
            return;

        if (under < 0 && keys.Count < 20 && e.X >= Bar.X && e.X <= Bar.Right)
        {
            double t = (e.X - Bar.X) / (double)Bar.Width;
            under = Math.Clamp(keys.FindIndex(k => k.T > t), 1, keys.Count - 1);
            // (the colour that is there now)
            (double T, Color Colour) a = keys[under - 1], b = keys[under];
            keys.Insert(under, (t, UiColor.Mix(a.Colour, b.Colour, (float)((t - a.T) / Math.Max(1e-6, b.T - a.T)))));
            Changed?.Invoke();
        }

        held = under;
        downAt = e.Location;
        moved = false;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (held < 0 || e.Button != MouseButtons.Left || !moved && Math.Abs(e.X - downAt.X) < S(3))
            return;

        moved = true;

        if (held == 0 || held == keys.Count - 1)
            return;

        double t = Math.Clamp((e.X - Bar.X) / (double)Bar.Width, keys[held - 1].T, keys[held + 1].T);
        keys[held] = (t, keys[held].Colour);
        Invalidate();
        Changed?.Invoke();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int was = held;
        held = -1;
        Invalidate();

        if (e.Button == MouseButtons.Left && was >= 0 && !moved && Under(e.Location) == was)
            Picking?.Invoke(was);
    }
}
