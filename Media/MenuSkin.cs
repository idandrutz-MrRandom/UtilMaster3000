using System.Drawing.Drawing2D;

namespace UtilMaster3000;

// ======================================================
// MENU SKIN
// The video editor is dressed the way the menu is: the menu's colours (background, highlighted row, border, accent,
// text), its border thickness and corner radius, and its font. Change any of them in Style and the editor follows.
//
//   using Pen pen = new(MenuSkin.Border, MenuSkin.Thickness);   Font f = MenuSkin.Font(9f);
// ======================================================

internal static class MenuSkin
{
    /// <summary>The editor's own look (null or an empty one = it follows the menu). Set by the editor window.</summary>
    public static EditorLook? Look { get; set; }

    // A colour the user picked for the editor, else the menu's.
    private static Color Pick(string key, Color menu) => Look?.Colour(key) ?? menu;

    public static Color Back => Pick("back", Theme.Background);
    public static Color Row => Pick("row", Theme.ActiveRow);
    public static Color Border => Pick("border", Theme.BorderColor);
    public static Color Text => Pick("text", Theme.Text);
    public static Color Strong => Look?.Colour("text") is { } own ? Theme.Mix(own, Color.White, 0.4f) : Theme.Strong;
    public static Color Accent => Pick("accent", Theme.Accent);
    public static int Thickness => Math.Max(1, Look is { Thickness: >= 0 } l ? l.Thickness : Theme.BorderThickness);
    public static int Radius => Look is { Radius: >= 0 } l ? l.Radius : Theme.CornerRadius;

    /// <summary>A control that sits on the window: a little lighter than the window itself.</summary>
    public static Color Raised => Theme.Mix(Back, Text, 0.07f);

    /// <summary>The title bar: one colour for the bar and the window buttons on it.</summary>
    public static Color Bar => Pick("bar", Theme.Mix(Back, Accent, 0.1f));

    /// <summary>
    /// Fills a control's background: the picture the user put behind the editor when there is one, else the colour.
    /// Returns true when the picture was used.
    /// </summary>
    public static bool Clear(Graphics g, Control control, Color fallback, Rectangle? area = null)
    {
        Rectangle a = area ?? control.ClientRectangle;
        bool used = ClearBase(g, control, fallback, a);
        EditorSkin.PaintBehind(g, control, a);
        return used;
    }

    private static bool ClearBase(Graphics g, Control control, Color fallback, Rectangle a)
    {
        if (EditorBackdrop.Paint(g, control, a))
        {
            // The panel colour laid over the picture (like frosted glass) keeps the text readable.
            int darkness = Math.Clamp(Look?.BackgroundShade ?? 0, 0, 90) * 255 / 100;

            if (darkness > 0)
            {
                using SolidBrush shade = new(Color.FromArgb(darkness, Back));
                g.FillRectangle(shade, a);
            }

            return true;
        }

        using SolidBrush brush = new(fallback);
        g.FillRectangle(brush, a);
        return false;
    }

    /// <summary>The menu's own colour for a key (what "follow the menu" shows).</summary>
    public static Color Default(string key) => key switch
    {
        "back" => Theme.Background,
        "row" => Theme.ActiveRow,
        "border" => Theme.BorderColor,
        "text" => Theme.Text,
        "accent" => Theme.Accent,
        "bar" => Theme.Mix(Theme.Background, Theme.Accent, 0.1f),
        "clipvideo" => Theme.Accent,
        "cliptext" => Color.FromArgb(190, 120, 255),
        "clipsticker" => Color.FromArgb(255, 200, 70),
        "clipimage" => Color.FromArgb(70, 200, 190),
        "clipaudio" => Color.FromArgb(80, 200, 120),
        "effect" => Color.FromArgb(255, 90, 160),
        "keep" => Color.FromArgb(90, 220, 130),
        "louder" => Color.FromArgb(255, 170, 60),
        "quieter" => Color.FromArgb(90, 170, 255),
        "playhead" => Theme.Strong,
        _ => Theme.Text
    };

    /// <summary>A fixed size (a row's height ...) grown or shrunk with the editor's text size, so bigger text is not cut off.</summary>
    public static int Scale(int pixels) => TextPercent != 100 ? (int)Math.Round(pixels * TextPercent / 100.0) : pixels;

    /// <summary>
    /// The editor's size in proportion to its window (1 = the size it was designed for, 1500 x 860): a bigger window shows
    /// everything bigger (text, rows, buttons, panels, the timeline's lanes), a smaller one smaller. Set by the editor window.
    /// </summary>
    public static double Zoom { get; set; } = 1.0;

    /// <summary>Everything that scales with text: the Text size setting times the window's zoom, in percent.</summary>
    public static int TextPercent => (int)Math.Round((Look?.FontScalePercent ?? 100) * Zoom);

    /// <summary>A colour of the timeline or player that has its own setting (clips, playhead, effect bar ...).</summary>
    public static Color Part(string key, Color normal) => Pick(key, normal);

    // Own fonts (a family or size picked for the editor) are cached for good: they are shared, never disposed.
    private static readonly Dictionary<(string, int, FontStyle), Font> OwnFonts = new();

    public static Font Font(float size = 9f, FontStyle style = FontStyle.Regular)
    {
        if (Look is not { OwnFont: true } && TextPercent == 100)
            return Theme.SharedMenuFont(size, style);

        string family = Look is { FontFamily.Length: > 0 } look ? look.FontFamily : Theme.MenuFontFamily;
        float scaled = size * TextPercent / 100f;
        var key = (family, (int)Math.Round(scaled * 10), style);

        lock (OwnFonts)
        {
            if (!OwnFonts.TryGetValue(key, out Font? font))
            {
                try
                {
                    font = new Font(family, scaled, style);
                }
                catch
                {
                    font = Theme.SharedMenuFont(scaled, style);
                }

                OwnFonts[key] = font;
            }

            return font;
        }
    }

    public static Font Icons(float size = 10f) => Theme.SharedIconFont(size);

    public static GraphicsPath Round(Rectangle bounds, int? radius = null) =>
        DoublePanel.RoundedPath(bounds, Math.Min(radius ?? Radius, Math.Min(bounds.Width, bounds.Height) / 2));

    /// <summary>The outline drawn inside a rectangle, like the menu's frame.</summary>
    public static void Frame(Graphics g, Rectangle bounds, Color? colour = null, int? thickness = null, int? radius = null)
    {
        int t = thickness ?? Thickness;

        // The line's centre sits t / 2 inside the edge (a half pixel for t = 1), so it covers whole pixels and stays sharp.
        float half = t / 2f;
        RectangleF inner = new(bounds.X + half, bounds.Y + half, bounds.Width - t, bounds.Height - t);
        float r = Math.Max(0, Math.Min(radius ?? Radius, Math.Min(inner.Width, inner.Height) / 2f) - half);
        float d = r * 2;

        using GraphicsPath path = new();

        if (d < 2)
            path.AddRectangle(inner);
        else
        {
            path.AddArc(inner.Left, inner.Top, d, d, 180, 90);
            path.AddArc(inner.Right - d, inner.Top, d, d, 270, 90);
            path.AddArc(inner.Right - d, inner.Bottom - d, d, d, 0, 90);
            path.AddArc(inner.Left, inner.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
        }

        using Pen pen = new(colour ?? Border, t) { LineJoin = LineJoin.Round };
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PixelOffsetMode saved = g.PixelOffsetMode;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawPath(pen, path);
        g.PixelOffsetMode = saved;
    }

    private static readonly Dictionary<string, string> Glyphs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Undo"] = "", ["Redo"] = "", ["Split"] = "", ["Delete"] = "", ["Duplicate"] = "",
        ["Freeze"] = "", ["Snapshot"] = "", ["Zoom"] = "", ["Fit"] = "", ["Save..."] = "",
        ["Open..."] = "", ["Play"] = "", ["Pause"] = "", ["|<"] = "", [">|"] = "",
        ["Fullscreen"] = "", ["Import..."] = "", ["Add"] = "", ["Export"] = "", ["Detach"] = "",
        ["Auto"] = "", ["Choose"] = "", ["Reset"] = "", ["Cancel"] = "", ["Change..."] = "",
        ["Window"] = "", ["Windowed"] = "",
        ["Compress"] = "", ["Mute"] = "", ["Unmute"] = "", ["Save"] = ""
    };

    /// <summary>The menu-style icon for a button's words (empty when there is none).</summary>
    public static string GlyphFor(string text)
    {
        // Trim uses the scissors of Split.
        if (text.Trim().StartsWith("Trim", StringComparison.Ordinal))
            text = "Split";

        string first = text.Trim().Split(' ', 2)[0];

        if (Glyphs.TryGetValue(text.Trim(), out string? whole))
            return whole;

        return Glyphs.TryGetValue(first, out string? glyph) ? glyph : "";
    }
}

// A button drawn like the menu's rows and frame: an outline in the menu's border colour, the highlighted-row colour
// on hover, the accent for the active or main one, the menu's corner radius and font.
internal sealed class MenuButton : Control
{
    private bool hover;
    private bool pressed;

    public bool Primary { get; set; }
    public bool Active { get; set; }
    public string Glyph { get; set; } = "";

    /// <summary>Choose the icon from the words (Undo, Play ...). Off for buttons that must look alike (the toggles).</summary>
    public bool AutoGlyph { get; set; } = true;

    public MenuButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);

        // (OnMouseUp raises the click itself: the standard click as well would make it two for every one)
        SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);

        Cursor = Cursors.Hand;
        Height = 24;
        Font = MenuSkin.Font(8.5f);
        TabStop = false;

        // The icon follows the words (Play / Pause, Cancel ...).
        TextChanged += (_, _) =>
        {
            if (AutoGlyph)
                Glyph = MenuSkin.GlyphFor(Text);
        };
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        Size text = TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        int icon = Glyph.Length > 0 || EditorSkin.Icon(Text) != null ? 18 : 0;
        return new Size(text.Width + icon + 20, Height);
    }

    public void PerformClick() => OnClick(EventArgs.Empty);

    // What shows behind the rounded corners: the nearest parent with a real colour (a transparent panel would paint black).
    private Color Backdrop()
    {
        for (Control? c = Parent; c != null; c = c.Parent)
            if (c.BackColor.A == 255)
                return c.BackColor;

        return MenuSkin.Back;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Left)
        {
            pressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        bool click = pressed && ClientRectangle.Contains(e.Location) && e.Button == MouseButtons.Left;
        pressed = false;
        Invalidate();

        if (click)
            OnClick(EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        MenuSkin.Clear(g, this, Backdrop());

        bool lit = Primary || Active;
        Color fill = pressed ? Theme.Mix(MenuSkin.Row, MenuSkin.Accent, 0.25f) : hover ? MenuSkin.Row : lit ? Theme.Mix(MenuSkin.Back, MenuSkin.Accent, 0.18f) : MenuSkin.Raised;
        Color line = lit ? MenuSkin.Accent : hover ? Theme.Mix(MenuSkin.Border, MenuSkin.Accent, 0.5f) : MenuSkin.Border;
        int thickness = lit ? Math.Max(2, MenuSkin.Thickness / 2 + 1) : Math.Max(1, MenuSkin.Thickness / 2);

        Rectangle bounds = new(0, 0, Width, Height);
        using (GraphicsPath path = MenuSkin.Round(bounds))
        using (SolidBrush brush = new(fill))
            g.FillPath(brush, path);

        MenuSkin.Frame(g, bounds, line, thickness);

        Color ink = Enabled ? (lit || hover ? MenuSkin.Strong : MenuSkin.Text) : Color.FromArgb(110, MenuSkin.Text);
        int offset = pressed ? 1 : 0;
        int left = 8;

        // Your own picture for this button replaces the built-in icon.
        Bitmap? own = EditorSkin.Icon(Text);

        if (own != null)
        {
            int size = Math.Min(16, Height - 6);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(own, new Rectangle(left, offset + (Height - size) / 2, size, size));
            left += 18;
        }
        else if (Glyph.Length > 0)
        {
            TextRenderer.DrawText(g, Glyph, MenuSkin.Icons(9f), new Rectangle(left, offset, 16, Height),
                lit ? MenuSkin.Accent : ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
            left += 18;
        }

        TextRenderer.DrawText(g, Text, Font, new Rectangle(left, offset, Width - left - 8, Height), ink,
            TextFormatFlags.VerticalCenter | (left > 8 || Text.Length > 4 ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }
}

// The editor's pop-up windows are laid out at a fixed size. On a small screen (or with big text) they would be cut off,
// so they get a scroll bar instead: the window shrinks to fit the screen and the rest is reached by scrolling.
internal static class DialogFit
{
    public static void Apply(Form form, Size design)
    {
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;

        form.AutoScroll = true;
        form.AutoScrollMinSize = design;
        form.ClientSize = new Size(Math.Min(design.Width, Math.Max(300, area.Width - 60)), Math.Min(design.Height, Math.Max(240, area.Height - 100)));
    }
}
