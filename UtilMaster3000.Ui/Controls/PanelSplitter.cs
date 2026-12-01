using System.Drawing;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

// A thin bar between two panels that scales one of them by dragging (like a window's edge).
//   new PanelSplitter(left, PanelSide.Left, () => maxWidth, () => settings.X = left.Width) { Dock = DockStyle.Left };
public enum PanelSide { Left, Right, Bottom, Top }

[KitComponent("Controls", "A draggable bar between two panels that resizes one of them (live, with a minimum and maximum).")]
public sealed class PanelSplitter : Control
{
    private readonly Control target;
    private PanelSide side;
    private readonly Func<int> max;
    private readonly Action done;
    private int min;
    private bool dragging;
    private bool hover;
    private Point start;
    private int startSize;
    private int pending;

    /// <summary>Example for the gallery: drag the bar to resize the left box.</summary>
    [KitSample]
    public static Control Sample()
    {
        Panel host = new() { Size = new Size(Kit.Style.Scale(420), Kit.Style.Scale(70)), BackColor = Kit.Style.Back };
        Panel left = new() { Dock = DockStyle.Left, Width = Kit.Style.Scale(160), BackColor = UiColor.Mix(Kit.Style.Back, Kit.Style.Accent, 0.12f) };
        PanelSplitter bar = new(left, PanelSide.Left, Kit.Style.Scale(80), () => Kit.Style.Scale(300), () => { });

        host.Controls.Add(bar);
        host.Controls.Add(left);

        return host;
    }

    public PanelSplitter(Control target, PanelSide side, int min, Func<int> max, Action done)
    {
        this.target = target;
        this.side = side;
        this.min = min;
        this.max = max;
        this.done = done;

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        TabStop = false;
        MouseCaptureChanged += CaptureLost;
        Side = side;
    }

    /// <summary>The smallest the panel may be dragged to (follows the window's scale).</summary>
    public int Min
    {
        get => min;
        set => min = value;
    }

    private int thickness = 5;

    /// <summary>Which edge the panel is docked to; changing it moves the bar to the same edge.</summary>
    public PanelSide Side
    {
        get => side;
        set
        {
            side = value;
            Cursor = Horizontal ? Cursors.SizeNS : Cursors.SizeWE;
            Dock = side switch { PanelSide.Left => DockStyle.Left, PanelSide.Right => DockStyle.Right, PanelSide.Top => DockStyle.Top, _ => DockStyle.Bottom };
            Width = Height = thickness;
            Invalidate();
        }
    }

    /// <summary>How thick the bar (the gap between the panels) is.</summary>
    public int Thickness
    {
        get => thickness;
        set
        {
            thickness = Math.Max(3, value);
            Width = Height = thickness;
        }
    }

    // A bar that lies along the top or bottom edge (the panel grows in height).
    private bool Horizontal => side is PanelSide.Bottom or PanelSide.Top;

    private int Size_ => Horizontal ? target.Height : target.Width;

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button != MouseButtons.Left)
            return;

        dragging = true;
        start = PointToScreen(e.Location);
        startSize = Size_;
        pending = startSize;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (!dragging)
            return;

        Point now = PointToScreen(e.Location);
        int grow = side switch
        {
            PanelSide.Left => now.X - start.X,
            PanelSide.Right => start.X - now.X,
            PanelSide.Top => now.Y - start.Y,
            _ => start.Y - now.Y
        };

        pending = Math.Clamp(startSize + grow, min, Math.Max(min, max()));

        // The panel follows the mouse while you drag (the video host is redrawn once it stops, so it does not smear).
        if (pending != Size_)
        {
            Form? form = FindForm();
            form?.SuspendLayout();

            if (Horizontal)
                target.Height = pending;
            else
                target.Width = pending;

            form?.ResumeLayout(true);
            Live?.Invoke();

            // Painted now, step by step: the bar follows the mouse without leaving old pieces of the panel behind.
            target.Update();
            form?.Update();
        }
    }

    /// <summary>Raised while the bar is dragged, after every size change (the panels around may need to adapt).</summary>
    public event Action? Live;

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (!dragging)
            return;

        dragging = false;
        Capture = false;
        pending = 0;
        FindForm()?.Invalidate(true);
        done();
    }

    // Lost the mouse (Alt+Tab ...): take the line away.
    private void CaptureLost(object? sender, EventArgs e)
    {
        if (dragging && !Capture)
        {
            dragging = false;
            FindForm()?.Invalidate(true);
            done();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Kit.Style.Back);

        if (!hover && !dragging)
            return;

        using SolidBrush grip = new(Color.FromArgb(dragging ? 230 : 150, Kit.Style.Accent));
        bool vertical = Horizontal;
        e.Graphics.FillRectangle(grip, vertical ? new Rectangle(Width / 2 - 30, Height / 2 - 1, 60, 2) : new Rectangle(Width / 2 - 1, Height / 2 - 30, 2, 60));
    }
}
