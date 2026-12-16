using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>One thing in a <see cref="FolderPanel"/>: its name and icon (null until the icon is there).</summary>
public sealed record FolderEntry(string Name, Func<Image?> Icon);

/// <summary>How a <see cref="FolderPanel"/> looks.</summary>
public sealed record FolderLook(Color Paper, Color Ink, Color Accent, int Opacity, int Corner, int IconSize, int Columns);

/// <summary>
/// An opened app folder, the way a phone shows one: it grows out of its tile and shrinks back into it; a tap launches; icons
/// are dragged into order while the others make room, or dragged out of the folder altogether; many of them make pages; the
/// title is renamed where it stands. The whole window is drawn with true transparency, so letters have clean edges over any
/// wallpaper.   new FolderPanel(look, screen, tileBounds) { Title = "Games" }.SetEntries(list);  panel.Show();
/// </summary>
[KitComponent("Controls", "A phone-style opened app folder: grows from its tile, pages, drag to reorder or out, inline rename, true transparency.")]
public sealed class FolderPanel : Form
{
    private readonly List<FolderEntry> entries = new();
    private readonly List<PointF> places = new();          // where each icon is drawn now (it glides to its place)
    private readonly Screen screen;
    private readonly Rectangle from;
    private FolderLook look;
    private readonly FrameTimer frames = new();
    private readonly System.Windows.Forms.Timer caret = new() { Interval = 250 };     // (only while the name is typed)
    private readonly System.Diagnostics.Stopwatch clock = new();
    private double opened;                                 // 0 in the tile, 1 fully open
    private bool opening = true, closing, outside, editing, replaceAll;
    private int page, hover = -1, selected = -1, pressed = -1, slot = -1;
    private double slide;                                  // pages still to glide, -1 .. 1
    private Point pressedAt, pointer;
    private bool dragging;
    private string title = "", typed = "";
    private IconFlight? carried;
    private Rectangle bounds;

    public FolderPanel(FolderLook look, Screen screen, Rectangle from)
    {
        this.look = look;
        this.screen = screen;
        this.from = from;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        Text = "UtilMaster3000 folder";
        frames.Tick += (_, _) => Step();
        caret.Tick += (_, _) => Draw_();
    }

    /// <summary>Fonts of its own for the title and the names under the icons (null: the style's).</summary>
    public Font? TitleFont { get; set; }
    public Font? NameFont { get; set; }

    /// <summary>The folder's name.</summary>
    public string Title
    {
        get => title;
        set
        {
            title = value;
            Draw_();
        }
    }

    /// <summary>The look was changed while it is open.</summary>
    public FolderLook Look
    {
        get => look;
        set
        {
            look = value;
            Arrange();
        }
    }

    public event Action<int>? Launched;

    /// <summary>An icon was dragged to another place: from, to.</summary>
    public event Action<int, int>? Moved;

    /// <summary>An icon was let go outside the folder, at this place of the screen. The carried picture is the listener's to move and dispose.</summary>
    public event Action<int, Point, IconFlight?>? DraggedOut;

    /// <summary>A new name was typed.</summary>
    public event Action<string>? Renamed;

    /// <summary>Right-click: on an icon (its number) or on the folder itself (-1), at this place of the screen.</summary>
    public event Action<int, Point>? MenuWanted;

    public event Action<string[]>? FilesDropped;

    public IReadOnlyList<FolderEntry> Entries => entries;
    public int Page => page;
    public int Pages => Math.Max(1, (entries.Count + PerPage - 1) / PerPage);

    public void SetEntries(IEnumerable<FolderEntry> now)
    {
        entries.Clear();
        entries.AddRange(now);
        pressed = hover = slot = -1;
        selected = Math.Min(selected, entries.Count - 1);
        dragging = outside = false;
        places.Clear();
        Arrange();

        for (int i = 0; i < entries.Count; i++)
            places.Add(PlaceOf(i % PerPage));

        Draw_();
    }

    /// <summary>An icon arrived: draw again.</summary>
    public void Redraw() => Draw_();

    // ---------------------------------------------------------------- measures

    private int S(int design) => Kit.Style.Scale(design);
    private int Icon => S(Math.Clamp(look.IconSize, 32, 128));
    private Size Cell => new(Icon + S(46), Icon + S(44));
    private int Across => look.Columns > 0 ? Math.Clamp(look.Columns, 3, 6) : Math.Clamp((int)Math.Ceiling(Math.Sqrt(entries.Count)), 3, 4);
    private int Down => Math.Clamp((entries.Count + Across - 1) / Across, 1, 4);
    private int PerPage => Across * 4;
    private int Pad => S(18);
    private int Head => S(54);

    /// <summary>Where it stands when open.</summary>
    public Rectangle OpenBounds => bounds;

    private void Arrange()
    {
        int wide = Math.Max(S(300), Across * Cell.Width + Pad * 2);
        int high = Head + Down * Cell.Height + Pad + (Pages > 1 ? S(18) : 0);
        Rectangle area = screen.WorkingArea;
        bounds = new Rectangle(area.X + (area.Width - wide) / 2, area.Y + (area.Height - high) / 2, wide, high);
        page = Math.Clamp(page, 0, Pages - 1);
    }

    // The top left of a place on a page, within the window.
    private PointF PlaceOf(int on)
    {
        int left = (bounds.Width - Across * Cell.Width) / 2;
        return new PointF(left + on % Across * Cell.Width, Head + on / Across * Cell.Height);
    }

    private int At(Point p)
    {
        for (int i = page * PerPage; i < Math.Min(entries.Count, (page + 1) * PerPage); i++)
        {
            PointF at = PlaceOf(i % PerPage);

            if (new RectangleF(at.X, at.Y, Cell.Width, Cell.Height).Contains(p))
                return i;
        }

        return -1;
    }

    private Rectangle TitleBox => new(Pad, S(10), bounds.Width - Pad * 2, S(34));

    // ---------------------------------------------------------------- window

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x00080000 | 0x00000080;      // layered, not in Alt+Tab
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        // Files may be dropped from programs of lower rights too.
        foreach (uint message in new uint[] { 0x0233, 0x004A, 0x0049 })
            ChangeWindowMessageFilterEx(Handle, message, 1, IntPtr.Zero);

        DragAcceptFiles(Handle, true);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        opening = true;
        clock.Restart();
        frames.Start();
        Draw_();
    }

    /// <summary>Shrinks back into its tile and closes.</summary>
    public void Dismiss()
    {
        if (closing)
            return;

        closing = true;
        opening = false;
        editing = false;
        caret.Stop();
        clock.Restart();
        frames.Start();
    }

    private void Step()
    {
        bool busy = false;

        if (opening || closing)
        {
            double t = Math.Min(1, clock.ElapsedMilliseconds / (closing ? 160.0 : 210.0));
            double eased = 1 - Math.Pow(1 - t, 3);
            opened = closing ? 1 - eased : eased;

            if (t >= 1)
            {
                opening = false;

                if (closing)
                {
                    frames.Stop();
                    Close();
                    return;
                }
            }
            else
                busy = true;
        }

        if (Math.Abs(slide) > 0.01)
        {
            slide *= Math.Pow(0.78, frames.Steps);
            busy = true;
        }
        else
            slide = 0;

        // Icons glide to where they belong (the others make room for the one that is carried).
        for (int i = 0; i < places.Count; i++)
        {
            PointF goal = PlaceOf(Shown(i) % PerPage);
            PointF now = places[i];
            float share = frames.Ease(0.35f), x = now.X + (goal.X - now.X) * share, y = now.Y + (goal.Y - now.Y) * share;

            if (Math.Abs(goal.X - x) + Math.Abs(goal.Y - y) < 0.6f)
                (x, y) = (goal.X, goal.Y);
            else
                busy = true;

            places[i] = new PointF(x, y);
        }

        Draw_();

        if (!busy)
            frames.Stop();
    }

    // The place an icon takes while one of them is being carried to another.
    private int Shown(int index)
    {
        if (!dragging || pressed < 0 || index == pressed)
            return index;

        int at = index > pressed ? index - 1 : index;       // the carried one's place closes up

        return !outside && slot >= 0 && at >= slot ? at + 1 : at;
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>The folder fully open, as a picture with transparency.</summary>
    public Bitmap Face()
    {
        Bitmap picture = new(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height), PixelFormat.Format32bppPArgb);
        using Graphics g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        // (grey smoothing: coloured sub-pixel edges have nothing to blend with on a see-through window)
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        int alpha = Math.Clamp(look.Opacity, 10, 100) * 255 / 100;
        Rectangle body = new(0, 0, bounds.Width - 1, bounds.Height - 1);

        using (GraphicsPath shape = Draw.Rounded(body, S(Math.Clamp(look.Corner, 0, 60))))
        {
            using SolidBrush paper = new(Color.FromArgb(alpha, look.Paper));
            g.FillPath(paper, shape);
            using Pen rim = new(Color.FromArgb(40, look.Ink), 1f);
            g.DrawPath(rim, shape);
        }

        using StringFormat centred = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        Font head = TitleFont ?? Kit.Style.Font(13f, FontStyle.Bold), small = NameFont ?? Kit.Style.Font(9f);

        // The title, or what is being typed in its place with a cursor.
        string words = editing ? typed : title;
        Rectangle box = TitleBox;

        if (editing)
        {
            SizeF size = g.MeasureString(words.Length > 0 ? words : " ", head);
            RectangleF around = new(box.X + (box.Width - size.Width) / 2 - S(6), box.Y, size.Width + S(12), box.Height - S(4));

            using SolidBrush field = new(Color.FromArgb(replaceAll ? 90 : 45, replaceAll ? look.Accent : look.Ink));
            g.FillRectangle(field, around);

            if (!replaceAll && Environment.TickCount64 / 500 % 2 == 0)
            {
                using Pen caret = new(look.Ink, 1.5f);
                float x = box.X + (box.Width + size.Width) / 2 - S(3);
                g.DrawLine(caret, x, box.Y + S(5), x, box.Y + box.Height - S(10));
            }
        }

        Words(g, words, head, new Rectangle(box.X, box.Y + S(4), box.Width, box.Height - S(4)), centred);

        for (int p = Math.Max(0, page - 1); p <= Math.Min(Pages - 1, page + 1); p++)
        {
            float shift = (float)((p - page + slide) * bounds.Width);

            if (Math.Abs(shift) >= bounds.Width)
                continue;

            for (int i = p * PerPage; i < Math.Min(entries.Count, (p + 1) * PerPage); i++)
            {
                if (dragging && i == pressed)
                    continue;

                PointF at = i < places.Count ? places[i] : PlaceOf(i % PerPage);
                DrawEntry(g, i, at.X + shift, at.Y, 1f, !dragging && (i == hover || i == selected), small, centred);
            }
        }

        if (dragging && !outside && pressed >= 0)
            DrawEntry(g, pressed, pointer.X - Cell.Width / 2f, pointer.Y - Icon / 2f - S(8), 1.14f, false, small, centred);

        for (int p = 0; Pages > 1 && p < Pages; p++)
        {
            Rectangle dot = new(bounds.Width / 2 - Pages * S(9) + p * S(18) + S(5), bounds.Height - S(20), S(8), S(8));
            using SolidBrush fill = new(Color.FromArgb(p == page ? 235 : 90, look.Ink));
            g.FillEllipse(fill, dot);
        }

        return picture;
    }

    // Letters with a soft shadow on the side away from the light, as the desktop's own: never an outline all round.
    private void Words(Graphics g, string text, Font font, Rectangle area, StringFormat format)
    {
        bool light = look.Ink.GetBrightness() > 0.5f;
        using SolidBrush shadow = new(Color.FromArgb(110, light ? Color.Black : Color.White));
        using SolidBrush ink = new(look.Ink);

        // (letters on whole pixels, grid-fitted: the picture-quality settings above would blur them)
        PixelOffsetMode before = g.PixelOffsetMode;
        g.PixelOffsetMode = PixelOffsetMode.Default;
        g.DrawString(text, font, shadow, new Rectangle(area.X, area.Y + 1, area.Width, area.Height), format);
        g.DrawString(text, font, ink, area, format);
        g.PixelOffsetMode = before;
    }

    private void DrawEntry(Graphics g, int index, float x, float y, float grown, bool lit, Font font, StringFormat centred)
    {
        if (lit)
        {
            using GraphicsPath back = Draw.Rounded(new Rectangle((int)x + S(4), (int)y + S(1), Cell.Width - S(8), Cell.Height - S(4)), S(14));
            using SolidBrush soft = new(Color.FromArgb(38, look.Ink));
            g.FillPath(soft, back);
        }

        float side = Icon * grown;
        RectangleF spot = new(x + (Cell.Width - side) / 2, y + S(7) - (side - Icon) / 2, side, side);

        if (entries[index].Icon() is { } icon)
            g.DrawImage(icon, spot);
        else
        {
            using SolidBrush dot = new(Color.FromArgb(70, look.Ink));
            g.FillEllipse(dot, spot);
        }

        if (grown <= 1)
            Words(g, entries[index].Name, font, new Rectangle((int)x + S(2), (int)(y + S(12) + Icon), Cell.Width - S(4), S(20)), centred);
    }

    // On the screen: the whole folder, or (opening and closing) shrunk towards its tile.
    private void Draw_()
    {
        if (IsDisposed || !IsHandleCreated || !Visible || bounds.Width == 0)
            return;

        using Bitmap face = Face();
        float t = (float)opened;

        if (t >= 0.999f)
        {
            Put(face, bounds.Location, 255);
            return;
        }

        int Between(int a, int b) => a + (int)Math.Round((b - a) * t);
        Rectangle now = new(Between(from.X, bounds.X), Between(from.Y, bounds.Y), Math.Max(1, Between(from.Width, bounds.Width)), Math.Max(1, Between(from.Height, bounds.Height)));

        using Bitmap small = new(now.Width, now.Height, PixelFormat.Format32bppPArgb);

        using (Graphics g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(face, 0, 0, now.Width, now.Height);
        }

        Put(small, now.Location, (int)(255 * Math.Clamp(t * 1.6f, 0, 1)));
    }

    private void Put(Bitmap picture, Point at, int alpha)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screenDc), bits = picture.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memory, bits);
        Pair where = new() { X = at.X, Y = at.Y }, size = new() { X = picture.Width, Y = picture.Height }, source = new();
        Blend blend = new() { SourceAlpha = (byte)Math.Clamp(alpha, 0, 255), Format = 1 };

        UpdateLayeredWindow(Handle, screenDc, ref where, ref size, memory, ref source, 0, ref blend, 2);

        SelectObject(memory, old);
        DeleteObject(bits);
        DeleteDC(memory);
        ReleaseDC(IntPtr.Zero, screenDc);
    }

    // ---------------------------------------------------------------- mouse and keys

    private void Move_(int to)
    {
        int next = Math.Clamp(to, 0, Pages - 1);

        if (next == page)
            return;

        slide = next > page ? 1 : -1;
        page = next;
        hover = -1;

        for (int i = 0; i < places.Count; i++)
            places[i] = PlaceOf(Shown(i) % PerPage);

        frames.Start();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (closing || e.Button != MouseButtons.Left)
            return;

        pressed = At(e.Location);
        pressedAt = e.Location;

        if (editing && !TitleBox.Contains(e.Location))
            Finish(true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        pointer = e.Location;

        if (pressed >= 0 && (e.Button & MouseButtons.Left) != 0)
        {
            if (!dragging && Math.Abs(e.X - pressedAt.X) + Math.Abs(e.Y - pressedAt.Y) > S(8))
            {
                dragging = true;
                slot = pressed;
            }

            if (!dragging)
                return;

            bool away = !new Rectangle(0, 0, bounds.Width, bounds.Height).Contains(e.Location);

            if (away)
            {
                // Out of the folder: the icon goes on under the mouse and the folder steps back.
                outside = true;
                carried ??= entries[pressed].Icon() is { } icon ? IconFlight.Carry(icon, Icon) : null;
                carried?.To(PointToScreen(e.Location));
            }
            else
            {
                outside = false;
                carried?.Dispose();
                carried = null;

                int over = At(e.Location);

                if (over >= 0)
                    slot = over;

                // Held at an edge, it goes on to the next page.
                if (Pages > 1 && Math.Abs(slide) < 0.02 && (e.X < Pad || e.X > bounds.Width - Pad))
                    Move_(page + (e.X < Pad ? -1 : 1));
            }

            frames.Start();
            return;
        }

        int now = At(e.Location);
        Cursor = now >= 0 || TitleBox.Contains(e.Location) ? Cursors.Hand : Cursors.Default;

        if (now != hover)
        {
            hover = now;
            selected = -1;
            Draw_();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (closing)
            return;

        int at = At(e.Location);

        if (e.Button == MouseButtons.Right)
        {
            MenuWanted?.Invoke(at, PointToScreen(e.Location));
            return;
        }

        if (e.Button != MouseButtons.Left)
            return;

        int was = pressed;
        pressed = -1;

        if (dragging)
        {
            dragging = false;
            IconFlight? held = outside ? carried : null;

            if (held == null)
                carried?.Dispose();

            carried = null;

            if (outside)
            {
                outside = false;
                DraggedOut?.Invoke(was, PointToScreen(e.Location), held);
            }
            else if (slot >= 0 && slot != was && was >= 0)
            {
                (FolderEntry moved, PointF where) = (entries[was], places[was]);
                entries.RemoveAt(was);
                places.RemoveAt(was);
                entries.Insert(Math.Min(slot, entries.Count), moved);
                places.Insert(Math.Min(slot, places.Count), new PointF(pointer.X - Cell.Width / 2f, pointer.Y - Icon / 2f));
                Moved?.Invoke(was, slot);
            }
            else if (was >= 0)
                places[was] = new PointF(pointer.X - Cell.Width / 2f, pointer.Y - Icon / 2f);

            slot = -1;
            frames.Start();
            return;
        }

        if (at >= 0 && at == was)
            Launched?.Invoke(at);
        else if (at < 0 && was < 0 && TitleBox.Contains(e.Location))
            Edit();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = -1;
        Draw_();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Move_(page - Math.Sign(e.Delta));
    }

    /// <summary>Renaming starts where the title is: all of it selected, Enter keeps, Esc does not.</summary>
    public void Edit()
    {
        editing = replaceAll = true;
        typed = title;
        caret.Start();
        Draw_();
    }

    private void Finish(bool keep)
    {
        editing = false;
        caret.Stop();

        if (keep && typed.Trim().Length > 0 && typed.Trim() != title)
        {
            title = typed.Trim();
            Renamed?.Invoke(title);
        }

        Draw_();
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);

        if (!editing || char.IsControl(e.KeyChar))
            return;

        typed = (replaceAll ? "" : typed) + e.KeyChar;
        replaceAll = false;
        e.Handled = true;
        Draw_();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (editing)
        {
            switch (keyData)
            {
                case Keys.Enter: Finish(true); return true;
                case Keys.Escape: Finish(false); return true;
                case Keys.Back:
                    typed = replaceAll || typed.Length == 0 ? "" : typed[..^1];
                    replaceAll = false;
                    Draw_();
                    return true;
                case Keys.Left or Keys.Right or Keys.Home or Keys.End:
                    replaceAll = false;
                    Draw_();
                    return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        switch (keyData)
        {
            case Keys.Escape: Dismiss(); return true;
            case Keys.F2: Edit(); return true;
            case Keys.Enter:
                if (selected >= 0)
                    Launched?.Invoke(selected);

                return true;
            case Keys.Right: Choose(selected + 1); return true;
            case Keys.Left: Choose(selected - 1); return true;
            case Keys.Down: Choose(selected + Across); return true;
            case Keys.Up: Choose(selected - Across); return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Choose(int index)
    {
        if (entries.Count == 0)
            return;

        selected = Math.Clamp(index, 0, entries.Count - 1);
        Move_(selected / PerPage);
        Draw_();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0233)        // files dropped
        {
            List<string> paths = new();
            uint count = DragQueryFile(m.WParam, uint.MaxValue, null, 0);

            for (uint i = 0; i < count; i++)
            {
                System.Text.StringBuilder path = new(1024);

                if (DragQueryFile(m.WParam, i, path, path.Capacity) > 0)
                    paths.Add(path.ToString());
            }

            DragFinish(m.WParam);
            FilesDropped?.Invoke(paths.ToArray());
            return;
        }

        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            frames.Dispose();
            caret.Dispose();
            carried?.Dispose();
        }

        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Pair { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blend { public byte Op, Flags, SourceAlpha, Format; }

    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screenDc, ref Pair where, ref Pair size, IntPtr sourceDc, ref Pair source, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr info);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("shell32.dll")] private static extern void DragAcceptFiles(IntPtr window, bool accept);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFile(IntPtr drop, uint index, System.Text.StringBuilder? file, int size);
    [DllImport("shell32.dll")] private static extern void DragFinish(IntPtr drop);
}
