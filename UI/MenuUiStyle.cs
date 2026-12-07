using System.Drawing;
using System.Windows.Forms;
using UtilMaster3000.Ui;

namespace UtilMaster3000;

/// <summary>
/// Gives the UI kit (UtilMaster3000.Ui) the menu's look: every colour, font and size a kit control draws with comes from
/// MenuSkin, so the kit follows the menu's theme, the editor's own look, the text size and the window's zoom.
/// Set once at start: Kit.Style = MenuUiStyle.Instance (Program.Main).
/// </summary>
internal sealed class MenuUiStyle : IUiStyle
{
    public static readonly MenuUiStyle Instance = new();

    public Color Back => MenuSkin.Back;
    public Color Text => MenuSkin.Text;
    public Color Strong => MenuSkin.Strong;
    public Color Accent => MenuSkin.Accent;
    public Color Border => MenuSkin.Border;
    public int Thickness => MenuSkin.Thickness;
    public int Radius => MenuSkin.Radius;
    public double Zoom => MenuSkin.Zoom;

    public int Scale(int designPixels) => MenuSkin.Scale(designPixels);

    public Font Font(float size = 9f, FontStyle style = FontStyle.Regular) => MenuSkin.Font(size, style);

    public Font Icons(float size = 10f) => MenuSkin.Icons(size);

    public void Clear(Graphics g, Control control, Color fallback) => MenuSkin.Clear(g, control, fallback);
}
