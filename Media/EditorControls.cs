using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Media.Imaging;
using WpfControls = System.Windows.Controls;
using WpfMedia = System.Windows.Media;

namespace UtilMaster3000;

// ======================================================
// SMALL CONTROLS OF THE VIDEO EDITOR
//   (TabStrip and PanelSplitter live in the UI kit, UtilMaster3000.Ui)
//   TileGrid  - a scrolling grid of tiles (filters, effects, transitions, stickers ...)
//   StickerRenderer - draws an emoji into a PNG the export can use (nothing is bundled or downloaded)
// All draw in the menu's theme (StudioPalette).
// ======================================================


internal sealed class TileGrid : Control
{
    public sealed record Tile(string Name, Color? Swatch = null, Func<Bitmap?>? Picture = null, object? Tag = null, ItemKind? DragKind = null);

    private readonly List<Tile> tiles = new();
    private int selected = -1;
    private int hover = -1;
    private int scroll;
    private int TileWidth = 96;
    private int TileHeight = 64;

    public event Action<int, Tile>? TileClicked;

    public TileGrid()
    {
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        TabStop = true;
        Font = MenuSkin.Font(8.5f);
    }

    public IReadOnlyList<Tile> Tiles => tiles;

    public void SetTiles(IEnumerable<Tile> items, int tileWidth = 96, int tileHeight = 64)
    {
        tiles.Clear();
        tiles.AddRange(items);
        TileWidth = MenuSkin.Scale(tileWidth);
        TileHeight = MenuSkin.Scale(tileHeight);
        scroll = 0;
        Invalidate();
    }

    /// <summary>Marks the tile whose tag equals this value (null = none).</summary>
    public void Mark(object? tag)
    {
        selected = tag == null ? -1 : tiles.FindIndex(t => Equals(t.Tag, tag));
        Invalidate();
    }

    private int Columns => Math.Max(1, (Width - 12) / (TileWidth + 6));

    private Rectangle RectOf(int i) =>
        new(12 + i % Columns * (TileWidth + 6), 6 + i / Columns * (TileHeight + 22) - scroll, TileWidth, TileHeight);

    private int At(Point p)
    {
        for (int i = 0; i < tiles.Count; i++)
        {
            Rectangle r = RectOf(i);

            if (new Rectangle(r.X, r.Y, r.Width, r.Height + 18).Contains(p))
                return i;
        }

        return -1;
    }

    /// <summary>The tile under a point, or -1.</summary>
    public int TileIndexAt(Point p) => At(p);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int now = At(e.Location);

        if (now != hover)
        {
            hover = now;
            Invalidate();
        }

        // Pulled away from the tile with the button down: it is being dragged, not clicked.
        if (e.Button == MouseButtons.Left && pressed >= 0 && pressed < tiles.Count &&
            (Math.Abs(e.X - pressAt.X) > 6 || Math.Abs(e.Y - pressAt.Y) > 6))
        {
            BeginDragFrom(pressed);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = -1;
        Invalidate();
    }

    // A tile is clicked when the button goes up on it; dragging it (a clip, sticker or text style) onto the timeline puts it there.
    private int pressed = -1;
    private Point pressAt;

    /// <summary>What is being dragged out of a tile, and what kind of timeline item it is (read by the timeline while dragging).</summary>
    public static object? DragPayload { get; set; }
    public static ItemKind DragKind { get; set; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (e.Button == MouseButtons.Left)
        {
            pressed = At(e.Location);
            pressAt = e.Location;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        int i = At(e.Location);

        if (e.Button == MouseButtons.Left && pressed >= 0 && i == pressed)
        {
            selected = i;
            Invalidate();
            TileClicked?.Invoke(i, tiles[i]);
        }

        pressed = -1;
    }

    private void BeginDragFrom(int index)
    {
        Tile tile = tiles[index];
        pressed = -1;

        if (tile.DragKind is not { } kind || tile.Tag == null)
            return;

        DragPayload = tile.Tag;
        DragKind = kind;

        try
        {
            DoDragDrop(new DataObject(DataFormats.Text, "um-tile"), DragDropEffects.Copy);
        }
        finally
        {
            DragPayload = null;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int rows = (tiles.Count + Columns - 1) / Columns;
        int max = Math.Max(0, rows * (TileHeight + 22) + 12 - Height);
        scroll = Math.Clamp(scroll + (e.Delta > 0 ? -50 : 50), 0, max);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        MenuSkin.Clear(g, this, MenuSkin.Back);

        for (int i = 0; i < tiles.Count; i++)
        {
            Rectangle r = RectOf(i);

            if (r.Bottom < 0 || r.Top > Height)
                continue;

            Tile tile = tiles[i];
            bool on = i == selected;

            using GraphicsPath path = MenuSkin.Round(r, Math.Min(MenuSkin.Radius, 10));
            Color fill = tile.Swatch ?? MenuSkin.Raised;

            // A tile is a little menu row: its own colour, lifted to the highlighted-row colour under the pointer.
            using (SolidBrush brush = new(i == hover ? Theme.Mix(fill, MenuSkin.Row, 0.45f) : fill))
                g.FillPath(brush, path);

            Bitmap? picture = tile.Picture?.Invoke();

            if (picture != null)
            {
                GraphicsState state = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                float scale = Math.Min((r.Width - 6) / (float)picture.Width, (r.Height - 6) / (float)picture.Height);
                float w = picture.Width * scale, h = picture.Height * scale;
                g.DrawImage(picture, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
                g.Restore(state);
            }

            MenuSkin.Frame(g, r, on ? MenuSkin.Accent : i == hover ? Theme.Mix(MenuSkin.Border, MenuSkin.Accent, 0.5f) : MenuSkin.Border,
                on ? Math.Max(2, MenuSkin.Thickness / 2 + 1) : Math.Max(1, MenuSkin.Thickness / 2), Math.Min(MenuSkin.Radius, 10));

            TextRenderer.DrawText(g, tile.Name, Font, new Rectangle(r.X - 2, r.Bottom + 1, r.Width + 4, 18),
                on ? MenuSkin.Strong : MenuSkin.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }
}

// An emoji drawn into a PNG (the picture a sticker uses). WPF draws it, so it needs the interface thread.
internal static class StickerRenderer
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "um-stickers");

    /// <summary>The PNG for an emoji (made once, then reused); null when it could not be drawn.</summary>
    public static string? PngFor(string emoji)
    {
        if (emoji.Length == 0)
            return null;

        try
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(emoji)) + ".png");

            if (File.Exists(path))
                return path;

            const int size = 256;

            WpfControls.Grid grid = new() { Width = size, Height = size, Background = WpfMedia.Brushes.Transparent };
            grid.Children.Add(new WpfControls.TextBlock
            {
                Text = emoji,
                FontFamily = new WpfMedia.FontFamily("Segoe UI Emoji"),
                FontSize = 190,
                Foreground = WpfMedia.Brushes.White,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            });

            grid.Measure(new System.Windows.Size(size, size));
            grid.Arrange(new System.Windows.Rect(0, 0, size, size));
            grid.UpdateLayout();

            RenderTargetBitmap bitmap = new(size, size, 96, 96, WpfMedia.PixelFormats.Pbgra32);
            bitmap.Render(grid);

            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            using FileStream stream = File.Create(path);
            encoder.Save(stream);
            return path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>A small picture for the sticker list.</summary>
    public static Bitmap? Picture(string emoji)
    {
        string? path = PngFor(emoji);

        if (path == null)
            return null;

        try
        {
            using FileStream stream = File.OpenRead(path);
            using Bitmap loaded = new(stream);
            return new Bitmap(loaded);
        }
        catch
        {
            return null;
        }
    }
}
