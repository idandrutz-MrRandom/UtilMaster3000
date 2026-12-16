using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace UtilMaster3000.Ui;

/// <summary>The face of an app group: a rounded tile with a 3 x 3 preview of what is in it, and its name below, the way a
/// phone's folders look. Drawn with alpha, for a see-through window.</summary>
[KitComponent("Controls", "A phone-style app group tile (3 x 3 icon preview) and its name, for see-through windows.")]
public static class GroupArt
{
    /// <summary>The tile in "tile": up to nine of "icons" (a null one is a plain dot until its picture arrives).</summary>
    public static void Tile(Graphics g, Rectangle tile, IReadOnlyList<Image?> icons, Color fill, Color edge, int round = 30)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        using (GraphicsPath shape = Draw.Rounded(tile, tile.Width * Math.Clamp(round, 0, 50) / 100))
        {
            using SolidBrush back = new(fill);
            using Pen rim = new(edge, 1.5f);
            g.FillPath(back, shape);
            g.DrawPath(rim, shape);
        }

        float pad = tile.Width * 0.14f, gap = tile.Width * 0.05f, side = (tile.Width - pad * 2 - gap * 2) / 3;

        for (int i = 0; i < Math.Min(9, icons.Count); i++)
        {
            RectangleF at = new(tile.X + pad + i % 3 * (side + gap), tile.Y + pad + i / 3 * (side + gap), side, side);

            if (icons[i] is { } icon)
                g.DrawImage(icon, at);
            else
            {
                using SolidBrush dot = new(Color.FromArgb(90, Color.White));
                g.FillEllipse(dot, at);
            }
        }
    }

    /// <summary>The name, white with a soft shadow so it reads on any wallpaper (two lines at most).</summary>
    public static void Name(Graphics g, Rectangle area, string text, Font font)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        using StringFormat centred = new() { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit };
        using SolidBrush white = new(Color.White);

        // A soft shadow below and to the right, as the desktop's own names have: no outline round the letters.
        foreach ((int x, int y, int strength) in new[] { (1, 1, 150), (0, 1, 90), (2, 2, 60), (0, 2, 45) })
        {
            using SolidBrush shadow = new(Color.FromArgb(strength, Color.Black));
            g.DrawString(text, font, shadow, new Rectangle(area.X + x, area.Y + y, area.Width, area.Height), centred);
        }

        g.DrawString(text, font, white, area, centred);
    }
}
