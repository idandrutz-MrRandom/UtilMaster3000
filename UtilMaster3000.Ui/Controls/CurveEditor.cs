using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// A value over a life, as Roblox's NumberSequence: points on a graph, straight lines between them. Drag a point; click an
/// empty place to add one; right-click a point to remove it (the two ends stay, and only move up and down).
///   CurveEditor size = new() { Maximum = 200 };  size.SetKeys(new[] { (0.0, 20.0), (1.0, 5.0) });  size.Changed += () => Use(size.Keys);
/// </summary>
[KitComponent("Controls", "A value over a life as draggable points on a graph (a NumberSequence editor).")]
public sealed class CurveEditor : KitControl
{
    private readonly List<(double T, double V)> keys = new() { (0, 1), (1, 0) };
    private double maximum = 1;
    private int held = -1;

    public CurveEditor() => Cursor = Cursors.Cross;

    /// <summary>The value at the top of the graph.</summary>
    public double Maximum
    {
        get => maximum;
        set
        {
            maximum = Math.Max(0.0001, value);
            Invalidate();
        }
    }

    /// <summary>The points, by time (0 to 1).</summary>
    public IReadOnlyList<(double T, double V)> Keys => keys;

    /// <summary>A point was moved, added or removed.</summary>
    public event Action? Changed;

    public void SetKeys(IEnumerable<(double T, double V)> now)
    {
        keys.Clear();
        keys.AddRange(now.OrderBy(k => k.T));

        if (keys.Count == 0)
            keys.Add((0, 0));

        if (keys[0].T > 0)
            keys.Insert(0, (0, keys[0].V));

        if (keys[^1].T < 1)
            keys.Add((1, keys[^1].V));

        held = -1;
        Invalidate();
    }

    [KitSample]
    public static Control Sample()
    {
        CurveEditor sample = new() { Maximum = 100, Size = new Size(320, 110) };
        sample.SetKeys(new[] { (0.0, 20.0), (0.4, 90.0), (1.0, 0.0) });
        return sample;
    }

    private Rectangle Graph => new(S(8), S(8), Math.Max(1, Width - S(16)), Math.Max(1, Height - S(16)));

    private PointF Spot((double T, double V) key)
    {
        Rectangle g = Graph;
        return new PointF((float)(g.X + key.T * g.Width), (float)(g.Bottom - Math.Clamp(key.V / maximum, 0, 1) * g.Height));
    }

    private (double T, double V) At(Point p)
    {
        Rectangle g = Graph;
        return (Math.Clamp((p.X - g.X) / (double)g.Width, 0, 1), Math.Clamp((g.Bottom - p.Y) / (double)g.Height, 0, 1) * maximum);
    }

    private int Under(Point p)
    {
        for (int i = 0; i < keys.Count; i++)
        {
            PointF s = Spot(keys[i]);

            if (Math.Abs(s.X - p.X) <= S(8) && Math.Abs(s.Y - p.Y) <= S(8))
                return i;
        }

        return -1;
    }

    protected override void PaintContent(Graphics g)
    {
        Rectangle graph = Graph;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (Pen faint = new(Color.FromArgb(40, Style.Text), 1f))
        {
            for (int i = 0; i <= 4; i++)
            {
                g.DrawLine(faint, graph.X, graph.Y + graph.Height * i / 4, graph.Right, graph.Y + graph.Height * i / 4);
                g.DrawLine(faint, graph.X + graph.Width * i / 4, graph.Y, graph.X + graph.Width * i / 4, graph.Bottom);
            }
        }

        PointF[] line = keys.Select(Spot).ToArray();

        if (line.Length > 1)
        {
            using SolidBrush under = new(Color.FromArgb(45, Style.Accent));
            g.FillPolygon(under, line.Append(new PointF(graph.Right, graph.Bottom)).Append(new PointF(graph.X, graph.Bottom)).ToArray());
            using Pen path = new(Style.Accent, S(2));
            g.DrawLines(path, line);
        }

        for (int i = 0; i < line.Length; i++)
        {
            using SolidBrush dot = new(i == held ? Style.Strong : Style.Accent);
            g.FillEllipse(dot, line[i].X - S(4), line[i].Y - S(4), S(8), S(8));
        }

        // The number under the finger, or the height of the graph.
        string words = held >= 0 ? $"{keys[held].V:0.##} at {keys[held].T * 100:0}%" : $"{maximum:0.##}";
        Draw.Text(g, words, F(8f), new Rectangle(graph.X + S(4), graph.Y, graph.Width - S(8), S(16)), Color.FromArgb(150, Style.Text), TextFormatFlags.Right);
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

        if (under < 0 && keys.Count < 20)
        {
            (double T, double V) made = At(e.Location);
            under = Math.Clamp(keys.FindIndex(k => k.T > made.T), 1, keys.Count - 1);
            keys.Insert(under, made);
            Changed?.Invoke();
        }

        held = under;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (held < 0 || e.Button != MouseButtons.Left)
            return;

        (double t, double v) = At(e.Location);
        // (the ends stay at the ends; the others stay between their neighbours)
        t = held == 0 ? 0 : held == keys.Count - 1 ? 1 : Math.Clamp(t, keys[held - 1].T, keys[held + 1].T);
        keys[held] = (t, v);
        Invalidate();
        Changed?.Invoke();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        held = -1;
        Invalidate();
    }
}
