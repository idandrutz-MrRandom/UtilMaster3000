using System.Drawing;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// The base of every control in the kit. Derive from this, override <see cref="PaintContent"/>, and the control follows the program's
/// look for free: it paints its background the way the style does, repaints itself when the style changes (theme, text size,
/// zoom) and cleans up after itself. Use <see cref="Style"/>, <see cref="S"/> and <see cref="F"/> for colours, sizes and fonts.
/// See UtilMaster3000.Ui/CLAUDE.md for the full recipe.
/// </summary>
public abstract class KitControl : Control
{
    protected KitControl()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        TabStop = false;
    }

    /// <summary>The style in force (colours, shape, scale, fonts).</summary>
    protected static IUiStyle Style => Kit.Style;

    /// <summary>Design pixels to real pixels (follows the zoom and the text size).</summary>
    protected static int S(int designPixels) => Kit.Style.Scale(designPixels);

    /// <summary>A font of the style (follows the font, the text size and the zoom).</summary>
    protected static Font F(float size = 9f, FontStyle style = FontStyle.Regular) => Kit.Style.Font(size, style);

    /// <summary>The colour painted behind the control (before <see cref="PaintContent"/>). The style may paint a picture instead.</summary>
    protected virtual Color BackgroundColour => Kit.Style.Back;

    /// <summary>Draw the control. The background is already painted. Keep it fast: it runs on every repaint.</summary>
    protected abstract void PaintContent(Graphics g);

    /// <summary>The style changed: rebuild anything cached from it (brushes, measured sizes). The control is repainted afterwards.</summary>
    protected virtual void OnStyleChanged()
    {
    }

    /// <summary>Paints what is behind the content. Override when the control sits on a picture of its own.</summary>
    protected virtual void ClearBackground(Graphics g) => Kit.Style.Clear(g, this, BackgroundColour);

    protected sealed override void OnPaint(PaintEventArgs e)
    {
        ClearBackground(e.Graphics);
        PaintContent(e.Graphics);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Kit.StyleChanged += HandleStyleChanged;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        Kit.StyleChanged -= HandleStyleChanged;
        base.OnHandleDestroyed(e);
    }

    private void HandleStyleChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        if (InvokeRequired)
        {
            BeginInvoke(new Action(HandleStyleChanged));
            return;
        }

        OnStyleChanged();
        Invalidate();
    }
}
