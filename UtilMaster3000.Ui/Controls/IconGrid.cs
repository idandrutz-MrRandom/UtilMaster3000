using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>One thing in an <see cref="IconGrid"/>: a name and an icon (a glyph on a coloured tile, or a picture of your own).</summary>
public sealed class IconItem
{
    public IconItem(string id, string label, string glyph, Color tint)
    {
        Id = id;
        Label = label;
        Glyph = glyph;
        Tint = tint;
    }

    public string Id { get; }
    public string Label { get; set; }
    public string Glyph { get; }
    public Color Tint { get; }

    /// <summary>A picture shown instead of the tile (owned by whoever set it).</summary>
    public Image? Picture { get; set; }
}

/// <summary>
/// A grid of app-like icons in pages, like a launcher's app screen: click opens, right-click asks for a menu, dragging moves an
/// icon (the others make room while you drag), the wheel turns pages (dots on the right), arrows and Enter work from the keyboard.
///   IconGrid grid = new() { Columns = 6, IconSize = 64 };  grid.SetItems(items);  grid.Activated += item => ...;
/// </summary>
[KitComponent("Controls", "A grid of app-like icons in pages or one gliding sheet: click to open, right-click, drag to reorder, keyboard selection.")]
public sealed class IconGrid : KitControl
{
    private readonly List<IconItem> items = new();
    private int page;
    private int hover = -1;
    private int selected = -1;
    private int pressed = -1;
    private Point pressAt;
    private bool dragging;
    private readonly ToolTip tips = Hints.Create();
    private int hinted = -1;
    private bool outside;                       // the carried icon is beyond this grid
    private Point dragAt;
    private List<IconItem> beforeDrag = new();
    private int columns = 6;
    private int iconSize = 64;
    private bool showLabels = true;
    private int maxRows;

    // ---- smooth scrolling: one long sheet of rows that glides, instead of pages ----
    private bool smooth;
    private double offset, target;              // how far down the sheet is shown, and where it is gliding to (pixels)
    private readonly FrameTimer glide = new();
    private bool thumbHeld;
    private Point mouseAt = new(-1, -1);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, Bitmap> fitted = new();

    /// <summary>One continuous sheet that glides under the wheel instead of pages (not for a single row).</summary>
    public bool Smooth
    {
        get => smooth;
        set
        {
            if (smooth == value)
                return;

            smooth = value;
            offset = target = 0;
            page = 0;
            Relayout();
        }
    }

    /// <summary>How far one notch of the wheel goes, percent of a row.</summary>
    public int ScrollStep { get; set; } = 100;

    private bool Gliding => smooth && MaxRows != 1;

    private int SheetHeight => (items.Count + Across - 1) / Across * CellHeight;
    private int Furthest => Math.Max(0, SheetHeight - Height);

    /// <summary>Back to the first icons at once (after the list was changed to another).</summary>
    public void ToTop()
    {
        offset = target = 0;
        page = 0;
        glide.Stop();
        Invalidate();
    }

    /// <summary>On or back by whole screens (pages).</summary>
    public void Turn(int screens)
    {
        if (Gliding)
            GlideTo(target + screens * Math.Max(CellHeight, Height - CellHeight));
        else
            Page += screens;
    }

    /// <summary>The wheel turned (a notch is 120; touchpads send smaller amounts).</summary>
    public void Wheel(int delta)
    {
        if (Gliding)
            GlideTo(target - delta / 120.0 * CellHeight * Math.Clamp(ScrollStep, 25, 400) / 100.0);
        else
            Page -= Math.Sign(delta);
    }

    private void GlideTo(double where)
    {
        target = Math.Clamp(where, 0, Furthest);

        if (Math.Abs(target - offset) > 0.5)
            glide.Start();
    }

    // Each frame covers a part of what is left, by the time that really passed: quick at first, soft at the end.
    private void Step()
    {
        double passed = Math.Clamp(glide.Elapsed, 0.5, 60);

        // Carrying an icon near the top or bottom edge scrolls the sheet along.
        bool carrying = dragging && !outside;
        int edge = S(60), pull = !carrying ? 0 : dragAt.Y < edge ? -1 : dragAt.Y > Height - edge ? 1 : 0;

        if (pull != 0)
            target = Math.Clamp(target + pull * passed * 0.9, 0, Furthest);

        offset += (target - offset) * (1 - Math.Exp(-passed / 75.0));

        if (Math.Abs(target - offset) < 0.6)
        {
            offset = target;

            if (!carrying)
                glide.Stop();
        }

        if (!dragging && !thumbHeld && ClientRectangle.Contains(mouseAt))
            hover = IndexAt(mouseAt);

        Invalidate();
        Update();
    }

    private Rectangle Track => new(Width - S(14), S(6), S(6), Math.Max(1, Height - S(12)));

    private Rectangle Thumb
    {
        get
        {
            if (!Gliding || Furthest == 0)
                return Rectangle.Empty;

            Rectangle track = Track;
            int tall = Math.Max(S(40), (int)(track.Height * (double)Height / SheetHeight));

            return new Rectangle(track.X, track.Y + (int)((track.Height - tall) * Math.Clamp(offset / Furthest, 0, 1)), track.Width, tall);
        }
    }

    private void HoldThumb(int y)
    {
        Rectangle track = Track;
        int tall = Thumb.Height;
        offset = target = Math.Clamp((y - track.Y - tall / 2.0) / Math.Max(1, track.Height - tall), 0, 1) * Furthest;
        Invalidate();
    }

    // Where an item is drawn right now (pages: only those of the page are anywhere).
    private Rectangle CellOf(int index)
    {
        if (!Gliding)
            return index / PerPage == page ? CellAt(index % PerPage) : Rectangle.Empty;

        int x = (Width - Across * CellWidth) / 2 + index % Across * CellWidth;
        int top = SheetHeight < Height ? (list ? 0 : (Height - SheetHeight) / 2) : -(int)Math.Round(offset);     // a list starts at the top

        return new Rectangle(x, top + index / Across * CellHeight, CellWidth, CellHeight);
    }

    // The items that are (partly) in view.
    private IEnumerable<int> InView()
    {
        int from = Gliding ? (int)(offset / Math.Max(1, CellHeight)) * Across : page * PerPage;
        int count = Gliding ? (Height / Math.Max(1, CellHeight) + 2) * Across : PerPage;

        for (int i = Math.Max(0, from); i < Math.Min(items.Count, from + count); i++)
            yield return i;
    }

    public IconGrid()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = false;
        glide.Tick += (_, _) => Step();
    }

    /// <summary>Icons across.</summary>
    public int Columns { get => columns; set { columns = Math.Max(1, value); Relayout(); } }

    /// <summary>Size of an icon in design pixels.</summary>
    public int IconSize { get => iconSize; set { iconSize = Math.Clamp(value, 24, 160); Relayout(); } }

    public bool ShowLabels { get => showLabels; set { showLabels = value; Relayout(); } }

    private bool list;

    /// <summary>One wide row each (icon, then the whole name) instead of a grid of icons: for search results.</summary>
    public bool List
    {
        get => list;
        set
        {
            if (list == value)
                return;

            list = value;
            offset = target = 0;
            page = 0;
            Relayout();
        }
    }

    /// <summary>At most this many rows per page (0 = as many as fit).</summary>
    public int MaxRows { get => maxRows; set { maxRows = Math.Max(0, value); Relayout(); } }

    /// <summary>False: icons can not be dragged to another place.</summary>
    public bool CanReorder { get; set; } = true;

    /// <summary>The colour of the names (null: the style's).</summary>
    public Color? Ink { get; set; }

    /// <summary>For a see-through (colour-keyed) window: names are smoothed in grey, without coloured edges.</summary>
    public bool SoftText { get; set; }

    /// <summary>Draws what is behind the grid (a picture of the screen, say). Null: the style's background.</summary>
    public Action<Graphics, Control>? Backdrop { get; set; }

    public event Action<IconItem>? Activated;

    /// <summary>Right-click on an icon (the point is on the screen).</summary>
    public event Action<IconItem, Point>? ContextRequested;

    /// <summary>A click on empty space.</summary>
    public event Action? EmptyClicked;

    /// <summary>An icon was dragged to a new place (its id, the place among the items shown now).</summary>
    public event Action<string, int>? Moved;

    /// <summary>While an icon is dragged beyond this grid (the point is on the screen); null item: it came back or was let go.</summary>
    public event Action<IconItem?, Point>? CarriedOutside;

    /// <summary>An icon was let go beyond this grid (the point is on the screen). The grid keeps its order.</summary>
    public event Action<IconItem, Point>? DroppedOutside;

    /// <summary>The place among the items shown now where something dropped at this screen point would go.</summary>
    public int InsertIndexAt(Point screen)
    {
        int at = IndexAt(PointToClient(screen));
        return at >= 0 ? at : items.Count;
    }

    public IReadOnlyList<IconItem> Items => items;

    public int CellWidth => list ? Math.Max(S(200), Math.Min(Width - S(40), S(760))) : S(IconSize + (ShowLabels ? 76 : 18));
    public int CellHeight => list ? S(48) : S(IconSize + (ShowLabels ? 54 : 18));

    private int Rows
    {
        get
        {
            int fit = Math.Max(1, Height / Math.Max(1, CellHeight));
            return MaxRows > 0 ? Math.Min(MaxRows, fit) : fit;
        }
    }

    private int Across => list ? 1 : Math.Max(1, Math.Min(Columns, Width / Math.Max(1, CellWidth)));
    private int PerPage => Across * Rows;
    public int PageCount => Math.Max(1, (items.Count + PerPage - 1) / PerPage);

    public int Page
    {
        get => page;
        set
        {
            int next = Math.Clamp(value, 0, PageCount - 1);

            if (next == page)
                return;

            page = next;
            hover = -1;
            Invalidate();
        }
    }

    public void SetItems(IEnumerable<IconItem> list)
    {
        items.Clear();
        items.AddRange(list);
        selected = Math.Min(selected, items.Count - 1);
        pressed = hover = -1;
        dragging = false;
        Relayout();
    }

    /// <summary>The keyboard's choice (-1: none).</summary>
    public int Selected
    {
        get => selected;
        set
        {
            selected = items.Count == 0 ? -1 : Math.Clamp(value, -1, items.Count - 1);

            if (selected >= 0 && Gliding)
            {
                int top = selected / Across * CellHeight;

                if (top < target)
                    GlideTo(top);
                else if (top + CellHeight > target + Height)
                    GlideTo(top + CellHeight - Height);
            }
            else if (selected >= 0)
            {
                page = selected / PerPage;
            }

            Invalidate();
        }
    }

    public void MoveSelection(int across, int down)
    {
        if (items.Count == 0)
            return;

        Selected = selected < 0 ? InView().FirstOrDefault(i => CellOf(i).Top >= 0) : Math.Clamp(selected + across + down * Across, 0, items.Count - 1);
    }

    public void ActivateSelected()
    {
        if (items.Count > 0)
            Activated?.Invoke(items[Math.Max(0, selected)]);
    }

    private void Relayout()
    {
        page = Math.Clamp(page, 0, PageCount - 1);
        target = Math.Clamp(target, 0, Furthest);
        offset = Math.Clamp(offset, 0, Furthest);
        Invalidate();
    }

    // The block of cells is centred in the control.
    private Rectangle CellAt(int slot)
    {
        int shownRows = PageCount > 1 ? Rows : Math.Max(1, (items.Count + Across - 1) / Across);
        int wide = MaxRows == 1 ? Math.Clamp(items.Count, 1, Across) : Across;   // a single row (a bar) is centred on what it holds
        int x = (Width - wide * CellWidth) / 2 + slot % Across * CellWidth;
        int y = (list ? 0 : Math.Max(0, (Height - Math.Min(Rows, shownRows) * CellHeight) / 2)) + slot / Across * CellHeight;

        return new Rectangle(x, y, CellWidth, CellHeight);
    }

    private int IndexAt(Point p)
    {
        foreach (int i in InView())
        {
            if (CellOf(i).Contains(p))
                return i;
        }

        return -1;
    }

    private int DotAt(Point p)
    {
        for (int i = 0; !Gliding && PageCount > 1 && i < PageCount; i++)
        {
            if (Rectangle.Inflate(Dot(i), S(6), S(6)).Contains(p))
                return i;
        }

        return -1;
    }

    private Rectangle Dot(int i) => new(Width - S(20), Height / 2 - PageCount * S(11) + i * S(22), S(10), S(10));

    protected override void ClearBackground(Graphics g)
    {
        if (Backdrop != null)
            Backdrop(g, this);
        else
            base.ClearBackground(g);
    }

    protected override void PaintContent(Graphics g)
    {
        foreach (int index in InView())
        {
            Rectangle cell = CellOf(index);

            // The carried icon leaves a gap (also while it is beyond the grid); only the cells being repainted are drawn.
            if (!(dragging && index == pressed) && g.IsVisible(cell))
                DrawItem(g, items[index], cell, !dragging && (index == hover || index == selected));
        }

        // The icon being carried follows the mouse, on top.
        if (dragging && !outside && pressed >= 0)
            DrawItem(g, items[pressed], new Rectangle(dragAt.X - CellWidth / 2, dragAt.Y - CellHeight / 3, CellWidth, CellHeight), true);

        if (Thumb is { IsEmpty: false } thumb)
        {
            Draw.FillRounded(g, Track, Color.FromArgb(36, Style.Strong), S(3));
            Draw.FillRounded(g, thumb, Color.FromArgb(thumbHeld ? 230 : 140, Style.Strong), S(3));
        }

        for (int i = 0; !Gliding && PageCount > 1 && i < PageCount; i++)
        {
            if (i == page)
                Draw.FillRounded(g, Dot(i), Style.Strong, S(5));
            else
                Draw.OutlineRounded(g, Dot(i), Color.FromArgb(170, Style.Strong), S(5), 1.5f);
        }
    }

    private void DrawItem(Graphics g, IconItem item, Rectangle cell, bool lit)
    {
        if (lit)
            Draw.FillRounded(g, Rectangle.Inflate(cell, -S(4), -S(3)), Color.FromArgb(46, Style.Strong), S(12));

        int size = list ? S(32) : S(IconSize);
        Rectangle tile = list
            ? new Rectangle(cell.X + S(14), cell.Y + (cell.Height - size) / 2, size, size)
            : new Rectangle(cell.X + (cell.Width - size) / 2, cell.Y + (ShowLabels ? S(10) : (cell.Height - size) / 2), size, size);

        if (item.Picture != null)
        {
            Bitmap ready = Fitted(item.Picture, size);
            g.DrawImage(ready, new Rectangle(tile.X + (size - ready.Width) / 2, tile.Y + (size - ready.Height) / 2, ready.Width, ready.Height));
        }
        else
        {
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (GraphicsPath path = Draw.Rounded(tile, size / 4))
            using (LinearGradientBrush fill = new(Rectangle.Inflate(tile, 1, 1), UiColor.Mix(item.Tint, Color.White, 0.18f), UiColor.Mix(item.Tint, Color.Black, 0.28f), 90f))
                g.FillPath(fill, path);

            g.SmoothingMode = old;

            using Font glyph = new(Style.Icons(10f).FontFamily, size * 0.46f, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, item.Glyph, glyph, tile, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        if (list)
        {
            Rectangle row = new(tile.Right + S(14), cell.Y, cell.Right - tile.Right - S(24), cell.Height);

            if (SoftText)
                Soft(g, item.Label, Style.Font(10f), row, StringAlignment.Near);
            else
                Draw.Text(g, item.Label, Style.Font(10f), row, Ink ?? Style.Strong, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
        else if (ShowLabels)
        {
            Rectangle below = new(cell.X + S(4), tile.Bottom + S(8), cell.Width - S(8), S(22));

            if (SoftText)
                Soft(g, item.Label, Style.Font(9f), below, StringAlignment.Center);
            else
                Draw.Text(g, item.Label, Style.Font(9f), below, Ink ?? Style.Strong);
        }
    }

    private void Soft(Graphics g, string text, Font font, Rectangle area, StringAlignment along)
    {
        System.Drawing.Text.TextRenderingHint before = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        using StringFormat format = new() { Alignment = along, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using SolidBrush ink = new(Ink ?? Style.Strong);
        g.DrawString(text, font, ink, area, format);
        g.TextRenderingHint = before;
    }

    private Bitmap Fitted(Image picture, int size)
    {
        float fit = Math.Min(size / (float)picture.Width, size / (float)picture.Height);
        int w = Math.Max(1, (int)(picture.Width * fit)), h = Math.Max(1, (int)(picture.Height * fit));

        if (fitted.TryGetValue(picture, out Bitmap? ready) && ready.Width == w && ready.Height == h)
            return ready;

        ready = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);

        using (Graphics g = Graphics.FromImage(ready))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(picture, 0, 0, w, h);
        }

        fitted.AddOrUpdate(picture, ready);
        return ready;
    }

    /// <summary>The mouse, handed on by whoever got it instead (a window's see-through parts let it fall to what is behind):
    /// "move", "down", "up" or "leave", at a place of the grid's own.</summary>
    public void Pass(string what, MouseButtons button, Point at)
    {
        MouseEventArgs e = new(button, 1, at.X, at.Y, 0);

        switch (what)
        {
            case "move": OnMouseMove(e); break;
            case "down": OnMouseDown(e); break;
            case "up": OnMouseUp(e); break;
            default: OnMouseLeave(EventArgs.Empty); break;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (e.Button != MouseButtons.Left)
            return;

        if (Thumb is { IsEmpty: false } && Rectangle.Inflate(Track, S(6), 0).Contains(e.Location))
        {
            thumbHeld = true;
            glide.Stop();
            HoldThumb(e.Y);
            return;
        }

        pressed = IndexAt(e.Location);
        pressAt = e.Location;
        beforeDrag = items.ToList();
        outside = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouseAt = e.Location;

        if (thumbHeld)
        {
            HoldThumb(e.Y);
            return;
        }

        if (pressed >= 0 && (CanReorder || DroppedOutside != null) && (e.Button & MouseButtons.Left) != 0)
        {
            if (!dragging && Math.Abs(e.X - pressAt.X) + Math.Abs(e.Y - pressAt.Y) > S(8))
                dragging = true;

            if (dragging)
            {
                dragAt = e.Location;

                if (Gliding)
                    glide.Start();

                // Beyond the grid: the others go back to their places and whoever listens shows the icon there.
                if (DroppedOutside != null && !ClientRectangle.Contains(e.Location))
                {
                    if (!outside)
                    {
                        IconItem taken = items[pressed];
                        items.Clear();
                        items.AddRange(beforeDrag);
                        pressed = items.IndexOf(taken);
                        outside = true;
                        hover = -1;
                    }

                    CarriedOutside?.Invoke(items[pressed], PointToScreen(e.Location));
                    Invalidate();
                    return;
                }

                if (outside)
                {
                    outside = false;
                    CarriedOutside?.Invoke(null, Point.Empty);
                }

                int over = IndexAt(e.Location);

                // The others make room as the icon passes over them.
                if (CanReorder && over >= 0 && over != pressed)
                {
                    IconItem carried = items[pressed];
                    items.RemoveAt(pressed);
                    items.Insert(over, carried);
                    pressed = over;
                }

                Invalidate();
                return;
            }
        }

        int now = IndexAt(e.Location);
        Cursor = now >= 0 || DotAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
        Hint(now);

        if (now != hover)
        {
            hover = now;
            selected = -1;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (thumbHeld)
        {
            thumbHeld = false;
            Invalidate();
            return;
        }

        int at = IndexAt(e.Location);

        if (e.Button == MouseButtons.Right)
        {
            if (at >= 0)
                ContextRequested?.Invoke(items[at], PointToScreen(e.Location));

            return;
        }

        if (e.Button != MouseButtons.Left)
            return;

        if (dragging && pressed >= 0)
        {
            IconItem carried = items[pressed];
            int to = pressed;
            bool away = outside;
            dragging = outside = false;
            pressed = -1;
            Invalidate();

            if (away)
            {
                CarriedOutside?.Invoke(null, Point.Empty);
                DroppedOutside?.Invoke(carried, PointToScreen(e.Location));
            }
            else if (CanReorder)
            {
                Moved?.Invoke(carried.Id, to);
            }

            return;
        }

        int was = pressed;
        pressed = -1;

        if (at >= 0 && at == was)
            Activated?.Invoke(items[at]);
        else if (DotAt(e.Location) is int dot && dot >= 0)
            Page = dot;
        else if (at < 0 && was < 0)
            EmptyClicked?.Invoke();
    }

    // The name of an icon as a hint, where the grid does not show it (no labels, or too long for its place).
    private void Hint(int index)
    {
        if (index == hinted)
            return;

        hinted = index;
        string text = "";

        if (index >= 0 && (!ShowLabels || TextRenderer.MeasureText(items[index].Label, Style.Font(9f)).Width > CellWidth - S(list ? 80 : 8)))
            text = items[index].Label;

        tips.SetToolTip(this, text);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tips.Dispose();
            glide.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        mouseAt = new(-1, -1);
        Hint(-1);
        hover = -1;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);

        if (e is HandledMouseEventArgs seen)
            seen.Handled = true;        // (or the window behind turns it a second time)

        Wheel(e.Delta);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
    }

    /// <summary>Example for the gallery.</summary>
    [KitSample]
    public static Control Sample()
    {
        IconGrid grid = new() { Columns = 4, IconSize = 48, Size = new Size(Kit.Style.Scale(520), Kit.Style.Scale(120)) };

        grid.SetItems(new[]
        {
            new IconItem("video", "Video editor", "", Color.FromArgb(214, 90, 110)),
            new IconItem("camera", "Screenshot", "", Color.FromArgb(80, 150, 220)),
            new IconItem("note", "Sticky note", "", Color.FromArgb(220, 170, 60)),
            new IconItem("settings", "Setup", "", Color.FromArgb(120, 125, 150))
        });

        return grid;
    }
}
