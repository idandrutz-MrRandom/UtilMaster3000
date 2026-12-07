using System.Drawing;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// The kit's hover hints: a tooltip in the style's colours and font that also shows over windows which never take the keyboard
/// (a desktop bar).  ToolTip tips = Hints.Create();  tips.SetToolTip(control, "What this does");
/// </summary>
public static class Hints
{
    public static ToolTip Create()
    {
        ToolTip tips = new() { InitialDelay = 350, ReshowDelay = 60, AutoPopDelay = 12000, ShowAlways = true, OwnerDraw = true };
        const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
        int Pad() => Kit.Style.Scale(8);

        tips.Popup += (_, e) =>
        {
            string text = e.AssociatedControl == null ? "" : tips.GetToolTip(e.AssociatedControl) ?? "";
            Size size = TextRenderer.MeasureText(text, Kit.Style.Font(9f), new Size(Kit.Style.Scale(360), 0), Flags);
            e.ToolTipSize = new Size(size.Width + Pad() * 2, size.Height + Pad() * 2);
        };

        tips.Draw += (_, e) =>
        {
            using SolidBrush back = new(UiColor.Mix(Kit.Style.Back, Kit.Style.Text, 0.07f));
            using Pen edge = new(Kit.Style.Accent);
            e.Graphics.FillRectangle(back, e.Bounds);
            e.Graphics.DrawRectangle(edge, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, Kit.Style.Font(9f), Rectangle.Inflate(e.Bounds, -Pad(), -Pad()), Kit.Style.Strong, Flags);
        };

        return tips;
    }
}
