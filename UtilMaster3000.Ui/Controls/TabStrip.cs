using System.Drawing;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>A row of text tabs with an accent underline. Tabs are as wide as their words and fill the strip; when it is too narrow the words shrink, then end in "...".</summary>
[KitComponent("Controls", "A row of text tabs with an accent underline (one chosen); the words shrink when the strip is narrow.")]
public sealed class TabStrip : KitControl
{
    private string[] tabs = Array.Empty<string>();
    private int selected;
    private int hover = -1;

    public event Action<int>? SelectedChanged;

    public TabStrip()
    {
        Height = 30;
        Font = F(8.5f);
        Cursor = Cursors.Hand;
    }

    /// <summary>Example for the gallery.</summary>
    [KitSample]
    public static Control Sample()
    {
        TabStrip strip = new() { Width = Kit.Style.Scale(420) };
        strip.SetTabs(new[] { "Media", "Audio", "Text", "Stickers", "Effects" }, 1);
        return strip;
    }

    protected override void OnStyleChanged() => Font = F(8.5f);

    public int SelectedIndex
    {
        get => selected;
        set
        {
            if (value == selected)
                return;

            selected = value;
            Invalidate();
        }
    }

    public void SetTabs(string[] names, int select = 0)
    {
        tabs = names;
        selected = Math.Clamp(select, 0, Math.Max(0, names.Length - 1));
        Invalidate();
    }

    private Font? squeezed;

    // When the strip is narrower than its words the words get smaller (down to three quarters) before they are cut with "...".
    private Font FittedFont()
    {
        if (tabs.Length == 0)
            return Font;

        double need = tabs.Sum(t => TextRenderer.MeasureText(t, Font, new Size(int.MaxValue, Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + 22.0);
        double fit = Width / Math.Max(1.0, need);

        if (fit >= 1)
            return Font;

        float size = (float)Math.Round(Font.SizeInPoints * Math.Max(0.75, fit), 1);

        if (squeezed == null || Math.Abs(squeezed.SizeInPoints - size) > 0.05f || squeezed.FontFamily.Name != Font.FontFamily.Name)
        {
            squeezed?.Dispose();
            squeezed = new Font(Font.FontFamily, size, Font.Style);
        }

        return squeezed;
    }

    // Each tab is as wide as its words (and some air), and together they fill the strip exactly.
    private Rectangle TabRect(int i)
    {
        if (tabs.Length == 0)
            return Rectangle.Empty;

        Font words = FittedFont();
        double[] wanted = tabs.Select(t => TextRenderer.MeasureText(t, words, new Size(int.MaxValue, Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + 22.0).ToArray();
        double scale = Width / Math.Max(1.0, wanted.Sum());
        double x = wanted.Take(i).Sum() * scale;
        double right = wanted.Take(i + 1).Sum() * scale;
        return new Rectangle((int)Math.Round(x), 0, (int)Math.Round(right) - (int)Math.Round(x), Height);
    }

    private int IndexAt(int x)
    {
        for (int i = 0; i < tabs.Length; i++)
        {
            Rectangle r = TabRect(i);

            if (x >= r.Left && x < r.Right)
                return i;
        }

        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int now = IndexAt(e.X);

        if (now != hover)
        {
            hover = now;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button != MouseButtons.Left)
            return;

        int index = IndexAt(e.X);

        if (index < 0 || index == selected)
            return;

        selected = index;
        Invalidate();
        SelectedChanged?.Invoke(index);
    }

    protected override void PaintContent(Graphics g)
    {
        // The chosen tab is a highlighted row with an accent bar; all of them sit on a line in the menu's border colour.
        for (int i = 0; i < tabs.Length; i++)
        {
            Rectangle cell = TabRect(i);
            bool on = i == selected;

            if (on || i == hover)
            {
                // A tint of the accent on the window's own colour: the highlighted-row colour is too heavy over a whole tab.
                using SolidBrush fill = new(UiColor.Mix(Kit.Style.Back, Kit.Style.Accent, on ? 0.2f : 0.09f));
                g.FillRectangle(fill, cell.X, 0, cell.Width, Height - 1);
            }

            if (i > 0)
            {
                using Pen divider = new(Color.FromArgb(90, Kit.Style.Border));
                g.DrawLine(divider, cell.X, 7, cell.X, Height - 8);
            }

            Color ink = on ? Kit.Style.Strong : Color.FromArgb(i == hover ? 235 : 175, Kit.Style.Text);

            // Squeezed tabs keep their words inside their own cell (cut with ... instead of running over the next tab).
            TextRenderer.DrawText(g, tabs[i], FittedFont(), new Rectangle(cell.X + 2, 0, Math.Max(1, cell.Width - 4), Height - 3), ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            if (on)
            {
                using Pen bar = new(Kit.Style.Accent, 3f);
                g.DrawLine(bar, cell.Left, Height - 2, cell.Right, Height - 2);
            }
        }

        using Pen line = new(Kit.Style.Border, Math.Max(1, Kit.Style.Thickness / 2));
        g.DrawLine(line, 0, Height - 1, Width, Height - 1);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }
}
