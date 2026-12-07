using System.Drawing;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

// ======================================================
// UI KIT - THE STYLE EVERYTHING DRAWS WITH
// A control of the kit never reads colours, fonts or sizes from the program: it asks Kit.Style. The program gives the kit its
// style once at start (Kit.Style = new MyStyle()); until then a plain dark style is used, so a control also works on its own.
// To make a new control: derive from Control, draw with Kit.Style.*, scale every pixel size with Kit.Style.Scale(...) and
// build fonts with Kit.Style.Font(...). Then it follows the theme, the text size and the window's zoom without extra code.
// ======================================================

/// <summary>Everything a control needs to look like the rest of the program.</summary>
public interface IUiStyle
{
    // Colours
    Color Back { get; }
    Color Text { get; }
    Color Strong { get; }      // the colour of the chosen / emphasised text
    Color Accent { get; }
    Color Border { get; }

    // Shape
    int Thickness { get; }     // line thickness of borders
    int Radius { get; }        // corner radius

    // Size: Zoom is how much bigger than designed the window is shown; Scale turns design pixels into real ones
    double Zoom { get; }
    int Scale(int designPixels);

    /// <summary>A font of the style at the given design size.</summary>
    Font Font(float size = 9f, FontStyle style = FontStyle.Regular);

    /// <summary>The icon (glyph) font at the given size in points.</summary>
    Font Icons(float size = 10f);

    /// <summary>Paints the control's background (the style may show a picture behind panels).</summary>
    void Clear(Graphics g, Control control, Color fallback);
}

/// <summary>The kit's one global: the style in force.</summary>
public static class Kit
{
    /// <summary>The program sets this once at start.</summary>
    public static IUiStyle Style { get; set; } = new PlainStyle();

    /// <summary>Raised when the look changed (theme, colours, text size, zoom): every <see cref="KitControl"/> repaints itself.</summary>
    public static event Action? StyleChanged;

    /// <summary>The program calls this after changing anything the style answers from.</summary>
    public static void NotifyStyleChanged() => StyleChanged?.Invoke();

    /// <summary>A plain dark style, for a control used before the program has set its own.</summary>
    private sealed class PlainStyle : IUiStyle
    {
        public Color Back => Color.FromArgb(24, 24, 30);
        public Color Text => Color.FromArgb(205, 208, 220);
        public Color Strong => Color.White;
        public Color Accent => Color.FromArgb(140, 150, 255);
        public Color Border => Color.FromArgb(70, 72, 90);
        public int Thickness => 2;
        public int Radius => 6;
        public double Zoom => 1.0;

        public int Scale(int designPixels) => (int)Math.Round(designPixels * Zoom);

        public Font Font(float size = 9f, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style);

        public Font Icons(float size = 10f) => new("Segoe MDL2 Assets", size);

        public void Clear(Graphics g, Control control, Color fallback) => g.Clear(fallback);
    }
}

/// <summary>Small colour helpers the controls share.</summary>
public static class UiColor
{
    /// <summary>A mix of two colours: 0 is all of a, 1 is all of b.</summary>
    public static Color Mix(Color a, Color b, float amount) => Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * amount),
        (int)Math.Round(a.G + (b.G - a.G) * amount),
        (int)Math.Round(a.B + (b.B - a.B) * amount));
}
