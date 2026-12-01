using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>Drawing helpers the controls share, so each one does not write its own rounded rectangle or text call.</summary>
public static class Draw
{
    /// <summary>A rounded rectangle path (radius in real pixels; 0 gives a plain rectangle). Dispose it.</summary>
    public static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        GraphicsPath path = new();
        int d = Math.Min(Math.Max(0, radius) * 2, Math.Min(bounds.Width, bounds.Height));

        if (d <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }

        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();

        return path;
    }

    /// <summary>Fills a rounded rectangle (smooth edges).</summary>
    public static void FillRounded(Graphics g, Rectangle bounds, Color colour, int radius)
    {
        SmoothingMode old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using GraphicsPath path = Rounded(bounds, radius);
        using SolidBrush brush = new(colour);
        g.FillPath(brush, path);

        g.SmoothingMode = old;
    }

    /// <summary>Outlines a rounded rectangle (smooth edges). The line is drawn inside the bounds.</summary>
    public static void OutlineRounded(Graphics g, Rectangle bounds, Color colour, int radius, float width = 1f)
    {
        SmoothingMode old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Rectangle inner = Rectangle.Inflate(bounds, -(int)Math.Ceiling(width / 2f), -(int)Math.Ceiling(width / 2f));

        using GraphicsPath path = Rounded(inner, radius);
        using Pen pen = new(colour, width);
        g.DrawPath(pen, path);

        g.SmoothingMode = old;
    }

    /// <summary>One line of text in a rectangle (centred by default), cut with "..." when it does not fit.</summary>
    public static void Text(Graphics g, string text, Font font, Rectangle bounds, Color colour,
        TextFormatFlags align = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter)
    {
        TextRenderer.DrawText(g, text, font, bounds, colour,
            align | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}
