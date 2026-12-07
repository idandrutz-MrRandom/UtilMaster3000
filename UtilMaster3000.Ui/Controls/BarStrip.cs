using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>Where an item sits on a <see cref="BarStrip"/>: at its start (left / top), its middle or its end.</summary>
public enum BarSlot { Start, Center, End }

/// <summary>One button or readout on a <see cref="BarStrip"/>.</summary>
public sealed class BarItem
{
    public BarItem(string id, BarSlot slot, string glyph = "", string text = "")
    {
        Id = id;
        Slot = slot;
        Glyph = glyph;
        Text = text;
    }

    public string Id { get; }
    public BarSlot Slot { get; set; }

    /// <summary>What is moved together when the item is dragged (several buttons of one thing share it). The id when not set.</summary>
    public string Part { get => part ?? Id; set => part = value; }
    private string? part;

    /// <summary>How far something has played (0 - 1): a thin line under the item.</summary>
    public double? Progress { get; set; }

    /// <summary>Makes the progress line a small timeline: click or drag along it, and this gets the place (0 - 1) on letting go.
    /// It takes no extra room. With <see cref="Duration"/> the time is shown while dragging.</summary>
    public Action<double>? Scrub { get; set; }

    /// <summary>How long the thing is, seconds.</summary>
    public double Duration { get; set; }
    public string Glyph { get; set; }
    public string Text { get; set; }

    /// <summary>A second, fainter line under the text (an artist under a title); the picture is then shown bigger.</summary>
    public string? SubText { get; set; }

    /// <summary>The text on an upright bar, where there is little width (null: the text is left out there).</summary>
    public string? Short { get; set; }

    /// <summary>The longest this item's text gets: the item keeps that width, so a changing number does not move its neighbours.</summary>
    public string? Widest { get; set; }

    /// <summary>A picture instead of the glyph (owned by whoever set it).</summary>
    public Image? Picture { get; set; }

    /// <summary>The last to be shortened or left out when the bar is too short for everything.</summary>
    public bool Keep { get; set; }

    /// <summary>Shown as switched on (an accent behind it).</summary>
    public bool On { get; set; }

    /// <summary>Shown when the mouse rests on it.</summary>
    public string Hint { get; set; } = "";

    public Action<Point>? Click { get; set; }

    /// <summary>The mouse wheel over it (+1 up, -1 down).</summary>
    public Action<int>? Wheel { get; set; }
}

/// <summary>
/// A bar of buttons and readouts, lying down or upright, like a taskbar or a desktop panel: items at its start, middle and end,
/// icons and text, hover, hints, a wheel action per item. Its colours are the style's unless given.
///   BarStrip bar = new() { IconSize = 20 };  bar.SetItems(items);
/// </summary>
[KitComponent("Controls", "A bar of buttons and readouts (horizontal or upright) with start / middle / end groups, hints and wheel actions.")]
public sealed class BarStrip : KitControl
{
    private readonly List<BarItem> items = new();
    private readonly List<Rectangle> places = new();
    private readonly ToolTip tips = Hints.Create();
    private int spacing = 8;
    private int hover = -1;
    private bool vertical;
    private int iconSize = 20;

    private int textPercent = 100;
    // What is being pulled with the mouse: the thickness (inner edge), one of the two ends, or the whole bar.
    private enum Pull { None, Thickness, Start, Finish, Whole }
    private Pull pull;
    private bool pulled;                        // it actually moved
    private bool carrying;
    private int pressed = -1, sizeAtPress;
    private Point pressAt, pointer;

    public bool Vertical { get => vertical; set { vertical = value; Arrange(); } }

    /// <summary>The words' size against the icons', percent.</summary>
    public int TextPercent { get => textPercent; set { textPercent = Math.Clamp(value, 60, 180); Arrange(); } }

    /// <summary>The side that faces into the screen: dragging there makes the bar thicker or thinner (None: it can not).</summary>
    public DockStyle Grip { get; set; }

    /// <summary>True while an item is carried or the bar is being sized: leave the items alone.</summary>
    public bool Busy => pull != Pull.None || carrying || scrubbing >= 0;

    // ---- the small timeline: the progress line of an item, taken hold of ----
    private int scrubbing = -1, overLine = -1;
    private double scrubAt;
    private readonly System.Windows.Forms.Timer scrubWatch = new() { Interval = 15 };

    private Rectangle Line(Rectangle cell) => new(cell.X + S(6), cell.Bottom - S(5), Math.Max(1, cell.Width - S(12)), S(2));

    // The item whose timeline is at this point (a little above and below the thin line counts).
    private int LineAt(Point p)
    {
        for (int i = 0; !Vertical && i < items.Count && i < places.Count; i++)
        {
            if (items[i].Scrub != null && items[i].Progress != null && places[i].Width > 0)
            {
                Rectangle line = Line(places[i]);

                if (p.X >= line.X - S(4) && p.X <= line.Right + S(4) && p.Y >= line.Y - S(5) && p.Y <= places[i].Bottom + S(3))
                    return i;
            }
        }

        return -1;
    }

    // Followed by a timer: a bar that never takes the keyboard is not told about the mouse once it is beyond the bar.
    private void StartScrub(int index)
    {
        scrubbing = index;

        if (scrubWatch.Tag == null)
        {
            scrubWatch.Tag = "wired";
            scrubWatch.Tick += (_, _) =>
            {
                ScrubTo(PointToClient(Cursor.Position).X);

                if (!Held(Keys.LButton) && !Held(Keys.RButton))
                    EndScrub();
            };
        }

        ScrubTo(PointToClient(Cursor.Position).X);
        scrubWatch.Start();
    }

    private void ScrubTo(int x)
    {
        if (scrubbing < 0 || scrubbing >= places.Count)
            return;

        Rectangle line = Line(places[scrubbing]);
        double at = Math.Clamp((x - line.X) / (double)line.Width, 0, 1);

        if (at == scrubAt)
            return;

        scrubAt = at;
        Invalidate();
    }

    private void EndScrub()
    {
        scrubWatch.Stop();

        if (scrubbing < 0 || scrubbing >= items.Count)
        {
            scrubbing = -1;
            return;
        }

        BarItem item = items[scrubbing];
        scrubbing = -1;
        item.Progress = scrubAt;
        Invalidate();
        item.Scrub?.Invoke(scrubAt);
    }

    private static string Clock(double seconds)
    {
        TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    /// <summary>A part was dragged: put it before the given part (null: last) in this group.</summary>
    public event Action<string, string?, BarSlot>? Moved;

    /// <summary>Ctrl + wheel over the bar: one step bigger (+1) or smaller (-1).</summary>
    public event Action<int>? Zoomed;

    /// <summary>The inner edge is dragged: the icon size it asks for (live); SizeDone when let go.</summary>
    public event Action<int>? Sizing;
    public event Action? SizeDone;

    /// <summary>The ends can be dragged to make the bar longer or shorter, and the bar itself can be moved by its handle
    /// (the dots at its start) or by any empty part.</summary>
    public bool Movable { get; set; } = true;

    /// <summary>An end is dragged: -1 the start (left / top), +1 the other; how far the mouse went since the press.</summary>
    public event Action<int, Point>? Stretching;

    /// <summary>The bar is dragged: how far the mouse went since the press.</summary>
    public event Action<Point>? Dragging;

    /// <summary>An end or the bar was let go after moving.</summary>
    public event Action? PullDone;

    private int HandleRoom => Movable ? S(18) : 0;

    public int IconSize { get => iconSize; set { iconSize = Math.Clamp(value, Smallest, Biggest); Arrange(); } }

    /// <summary>The range an icon size is kept in (design pixels).</summary>
    public const int Smallest = 12, Biggest = 96;

    // While the edge is dragged the mouse is followed by looking at it: a bar that never takes the keyboard is not told
    // about the mouse once it leaves the bar, which is exactly where a drag to make it thicker goes.
    private readonly System.Windows.Forms.Timer follow = new() { Interval = 15 };

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private static bool Held(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

    public int CornerRadius { get; set; } = 12;

    public Color? Surface { get; set; }
    public Color? Ink { get; set; }
    public Color? Highlight { get; set; }

    private Color Back_ => Surface ?? Style.Back;
    private Color Ink_ => Ink ?? Style.Strong;
    private Color Light => Highlight ?? Style.Accent;

    /// <summary>A right-click (the item, or null on an empty part; the point is on the screen).</summary>
    public event Action<BarItem?, Point>? Menu;

    /// <summary>How thick the bar is: its height lying down, its width upright.</summary>
    public int Thickness => S(IconSize + (Vertical ? 30 : 18));

    private int Pad => S(spacing);

    /// <summary>Room around each item along the bar, design pixels.</summary>
    public int Spacing { get => spacing; set { spacing = Math.Clamp(value, 2, 24); Arrange(); } }
    private Font Words => Style.Font(Math.Max(6.5f, IconSize * 0.45f * textPercent / 100f));
    private Font Small => Style.Font(Math.Max(6f, IconSize * 0.36f * textPercent / 100f));

    // The picture of a two-line item fills more of the bar's height.
    private int IconHeight(BarItem item) => item.SubText != null && item.Picture != null && !Vertical ? Thickness - S(10) : S(IconSize);

    // A wide picture (a video's) keeps its shape.
    private int IconWidth(BarItem item) => item.Picture is Image p && !Vertical && p.Width > p.Height
        ? (int)(IconHeight(item) * Math.Min(1.8f, p.Width / (float)p.Height))
        : IconHeight(item);

    private bool HasIcon(BarItem item) => item.Picture != null || item.Glyph.Length > 0;

    // How long an item is along the bar.
    private int Length(BarItem item)
    {
        if (Vertical)
        {
            int tall = HasIcon(item) ? S(IconSize + 12) : S(6);
            string? words = item.Short;

            if (words != null)
                tall += words.Split('\n').Length * Small.Height;

            return Math.Max(S(24), tall);
        }

        int wide = Pad * 2;

        if (HasIcon(item))
            wide += IconWidth(item);

        int Measure(string text, Font font) => TextRenderer.MeasureText(text, font, new Size(int.MaxValue, 40), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;

        if (item.Text.Length > 0)
        {
            int words = Math.Max(Measure(item.Text, Words), item.Widest == null ? 0 : Measure(item.Widest, Words));

            if (item.SubText != null)
                words = Math.Max(words, Measure(item.SubText, Small));

            wide += words + S(2) + (HasIcon(item) ? S(6) : 0);
        }

        return wide;
    }

    /// <summary>The length the bar needs to hold everything (for a bar that is only as long as its items).</summary>
    public int NaturalLength()
    {
        int groups = items.Select(i => i.Slot).Distinct().Count();

        return items.Sum(Length) + S(12) + HandleRoom + Math.Max(0, groups - 1) * S(28);
    }

    /// <summary>The length the bar would need standing the other way (for placing it before it is turned).</summary>
    public int NaturalLength(bool upright)
    {
        bool was = vertical;
        vertical = upright;
        int length = NaturalLength();
        vertical = was;

        return length;
    }

    public IReadOnlyList<BarItem> Items => items;

    public void SetItems(IEnumerable<BarItem> list)
    {
        items.Clear();
        items.AddRange(list);
        Arrange();
    }

    private void Arrange()
    {
        places.Clear();
        int whole = Vertical ? Height : Width;
        int thick = Vertical ? Width : Height;
        int[] lengths = items.Select(Length).ToArray();
        Fit(lengths, whole - S(12) - HandleRoom - Math.Max(0, items.Select(i => i.Slot).Distinct().Count() - 1) * S(10));

        int Sum(BarSlot slot) => items.Select((item, i) => item.Slot == slot ? lengths[i] : 0).Sum();

        int first = S(6) + HandleRoom;
        int start = first, end = whole - S(6) - Sum(BarSlot.End);
        // The middle group is centred on the bar, but never runs into the other two.
        int middle = Math.Max(first + Sum(BarSlot.Start) + S(10), Math.Min((whole - Sum(BarSlot.Center)) / 2, end - Sum(BarSlot.Center) - S(10)));

        for (int i = 0; i < items.Count; i++)
        {
            int at;

            switch (items[i].Slot)
            {
                case BarSlot.Start: at = start; start += lengths[i]; break;
                case BarSlot.Center: at = middle; middle += lengths[i]; break;
                default: at = end; end += lengths[i]; break;
            }

            places.Add(Vertical ? new Rectangle(0, at, thick, lengths[i]) : new Rectangle(at, 0, lengths[i], thick));
        }

        Invalidate();
    }

    // A bar made bigger than its things fit in: first the words give way (the longest first, ending in "..." or left out with
    // only the icon), then whole things from the middle and then the end, so nothing is ever drawn over its neighbour.
    private void Fit(int[] lengths, int room)
    {
        int Over() => lengths.Sum() - room;

        // Kept items go last: others shrink and leave first, and a kept one holds on to some readable text until then.
        Shorten(false, 0);
        Shorten(true, S(130));
        LeaveOut(false);
        Shorten(true, 0);
        LeaveOut(true);

        void Shorten(bool kept, int words)
        {
            if (Vertical)
                return;

            foreach (int i in Enumerable.Range(0, items.Count).Where(i => items[i].Keep == kept && items[i].Text.Length > 0 && HasIcon(items[i])).OrderByDescending(i => lengths[i]))
            {
                if (Over() <= 0)
                    return;

                int least = Math.Min(lengths[i], Pad * 2 + IconWidth(items[i]) + words);

                if (lengths[i] > 0)
                    lengths[i] = Math.Max(least, lengths[i] - Over());
            }
        }

        void LeaveOut(bool kept)
        {
            foreach (BarSlot slot in new[] { BarSlot.Center, BarSlot.End, BarSlot.Start })
            {
                // Readouts and the longest things first.
                foreach (int i in Enumerable.Range(0, items.Count).Where(i => items[i].Slot == slot && items[i].Keep == kept).OrderByDescending(i => !HasIcon(items[i])).ThenByDescending(i => lengths[i]).ThenByDescending(i => i))
                {
                    if (Over() <= 0)
                        return;

                    lengths[i] = 0;
                }
            }
        }
    }

    private int IndexAt(Point p) => places.FindIndex(r => r.Contains(p));

    protected override Color BackgroundColour => Surface ?? Kit.Style.Back;

    protected override void ClearBackground(Graphics g) => g.Clear(Back_);

    protected override void PaintContent(Graphics g)
    {
        PaintItems(g);
        DrawGrip(g);
        DrawHandles(g);
        DrawLanding(g);
    }

    private void PaintItems(Graphics g)
    {
        Draw.OutlineRounded(g, ClientRectangle, Color.FromArgb(120, Light), S(CornerRadius), 1.2f);

        for (int i = 0; i < items.Count && i < places.Count; i++)
        {
            BarItem item = items[i];
            Rectangle cell = places[i];
            if (cell.Width <= 0 || cell.Height <= 0)
                continue;   // (no room for it at this size)

            Rectangle pill = Rectangle.Inflate(cell, -S(2), -S(4));
            bool clickable = item.Click != null || item.Wheel != null;

            if (item.On)
                Draw.FillRounded(g, pill, Color.FromArgb(90, Light), S(8));

            if (i == hover && clickable)
                Draw.FillRounded(g, pill, Color.FromArgb(46, Ink_), S(8));

            int size = S(IconSize), iconWidth = IconWidth(item);
            Rectangle icon = Vertical
                ? new Rectangle(cell.X + (cell.Width - size) / 2, cell.Y + S(6), size, size)
                : new Rectangle(cell.X + Pad, cell.Y + (cell.Height - IconHeight(item)) / 2, iconWidth, IconHeight(item));

            if (item.Progress is double done)
            {
                if (i == scrubbing)
                    done = scrubAt;

                Rectangle track = Line(cell);
                int filled = Math.Max(1, (int)(track.Width * Math.Clamp(done, 0, 1)));
                Draw.FillRounded(g, track, Color.FromArgb(60, Ink_), S(1));
                Draw.FillRounded(g, track with { Width = filled }, Light, S(1));

                // Under the mouse the timeline shows where to take hold.
                if (item.Scrub != null && !Vertical && (i == overLine || i == scrubbing))
                {
                    int r = S(4);
                    Draw.FillRounded(g, new Rectangle(track.X + filled - r, track.Y + track.Height / 2 - r, r * 2, r * 2), Light, r);
                }
            }

            if (item.Picture != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(item.Picture, icon);
            }
            else if (item.Glyph.Length > 0)
            {
                using Font glyph = new(Style.Icons(10f).FontFamily, size * 0.82f, GraphicsUnit.Pixel);
                TextRenderer.DrawText(g, item.Glyph, glyph, Rectangle.Inflate(icon, S(3), S(3)), Ink_,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }

            if (Vertical)
            {
                if (item.Short == null)
                    continue;

                int top = HasIcon(item) ? icon.Bottom + S(2) : cell.Y + S(3);

                foreach (string line in item.Short.Split('\n'))
                {
                    Draw.Text(g, line, Small, new Rectangle(cell.X + 2, top, cell.Width - 4, Small.Height), Ink_);
                    top += Small.Height;
                }
            }
            else if (item.Text.Length > 0)
            {
                int left = HasIcon(item) ? icon.Right + S(6) : cell.X + Pad;
                int room = cell.Right - left - Pad / 2;

                // While the timeline is held, the place it will jump to stands in the second line (nothing moves).
                string? under = i == scrubbing && item.Duration > 0 ? $"{Clock(scrubAt * item.Duration)} / {Clock(item.Duration)}" : item.SubText;

                if (under == null)
                {
                    Draw.Text(g, item.Text, Words, new Rectangle(left, cell.Y, room, cell.Height), Ink_,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                }
                else
                {
                    int top = cell.Y + (cell.Height - Words.Height - Small.Height) / 2;
                    Draw.Text(g, item.Text, Words, new Rectangle(left, top, room, Words.Height), Ink_,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    Draw.Text(g, under, Small, new Rectangle(left, top + Words.Height, room, Small.Height), UiColor.Mix(Back_, Ink_, 0.62f),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }

    private bool OnGrip(Point p) => Grip switch
    {
        DockStyle.Bottom => p.Y >= Height - S(9),
        DockStyle.Top => p.Y <= S(9),
        DockStyle.Right => p.X >= Width - S(9),
        DockStyle.Left => p.X <= S(9),
        _ => false
    };

    // What a press here would pull (None: it is on an item, or nothing can be pulled there).
    private Pull PullAt(Point p)
    {
        int along = Vertical ? p.Y : p.X, whole = Vertical ? Height : Width;

        if (Movable && along <= S(8))
            return Pull.Start;

        if (Movable && along >= whole - S(8))
            return Pull.Finish;

        if (OnGrip(p))
            return Pull.Thickness;

        return Movable && (along <= S(6) + HandleRoom || IndexAt(p) < 0) ? Pull.Whole : Pull.None;
    }

    private Cursor CursorFor(Pull what) => what switch
    {
        Pull.Thickness => Vertical ? Cursors.SizeWE : Cursors.SizeNS,
        Pull.Start or Pull.Finish => Vertical ? Cursors.SizeNS : Cursors.SizeWE,
        Pull.Whole => Cursors.SizeAll,
        _ => Cursors.Default
    };

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button != MouseButtons.Left)
            return;

        // The timeline comes before the bar's own edges (only under that item).
        if (LineAt(e.Location) is int line && line >= 0)
        {
            pull = Pull.None;
            pressed = -1;
            StartScrub(line);
            return;
        }

        pressAt = Cursor.Position;
        pull = PullAt(e.Location);
        pulled = false;
        sizeAtPress = IconSize;
        pressed = pull == Pull.None ? IndexAt(e.Location) : -1;

        if (pull == Pull.None)
            return;

        if (follow.Tag == null)
        {
            follow.Tag = "wired";
            follow.Tick += (_, _) =>
            {
                PullTowards(Cursor.Position);

                if (!Held(Keys.LButton) && !Held(Keys.RButton))   // (swapped mouse buttons count too)
                    LetGo();
            };
        }

        follow.Start();
    }

    // The mouse has the edge, an end or the whole bar and is at this point of the screen.
    private void PullTowards(Point screen)
    {
        if (pull == Pull.None)
            return;

        Point went = new(screen.X - pressAt.X, screen.Y - pressAt.Y);

        if (!pulled && Math.Abs(went.X) + Math.Abs(went.Y) < S(4))
            return;

        pulled = true;

        switch (pull)
        {
            case Pull.Thickness:
                int grown = Grip switch { DockStyle.Bottom => went.Y, DockStyle.Top => -went.Y, DockStyle.Right => went.X, _ => -went.X };
                int wanted = Math.Clamp(sizeAtPress + (int)Math.Round(grown / (double)Math.Max(1, S(100)) * 100), Smallest, Biggest);

                if (wanted != IconSize)
                    Sizing?.Invoke(wanted);

                break;

            case Pull.Start:
                Stretching?.Invoke(-1, went);
                break;

            case Pull.Finish:
                Stretching?.Invoke(1, went);
                break;

            case Pull.Whole:
                Dragging?.Invoke(went);
                break;
        }
    }

    private void LetGo()
    {
        follow.Stop();

        if (pull == Pull.None)
            return;

        Pull was = pull;
        pull = Pull.None;
        pressed = -1;
        Invalidate();

        if (!pulled)
            return;

        if (was == Pull.Thickness)
            SizeDone?.Invoke();
        else
            PullDone?.Invoke();
    }

    // Where a part let go at this point would land: before which part, in which group.
    private (string? Before, BarSlot Slot, int Line) Landing(Point p, string moving)
    {
        int along = Vertical ? p.Y : p.X, whole = Vertical ? Height : Width;
        int at = IndexAt(p);

        if (at >= 0 && items[at].Part != moving)
        {
            BarSlot slot = items[at].Slot;
            Rectangle r = places[at];
            bool first = along < (Vertical ? r.Y + r.Height / 2 : r.X + r.Width / 2);

            if (first)
                return (items[at].Part, slot, Vertical ? r.Y : r.X);

            string? after = items.Skip(at + 1).FirstOrDefault(i => i.Slot == slot && i.Part != items[at].Part && i.Part != moving)?.Part;

            return (after, slot, Vertical ? r.Bottom : r.Right);
        }

        return (null, along < whole / 3 ? BarSlot.Start : along < whole * 2 / 3 ? BarSlot.Center : BarSlot.End, along);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point screen = PointToScreen(e.Location);

        if (scrubbing >= 0)
        {
            ScrubTo(e.X);
            return;
        }

        int onLine = LineAt(e.Location);

        if (onLine != overLine)
        {
            overLine = onLine;
            hover = -2;                 // (the hint and pointer are worked out again)
            Invalidate();
        }

        if (onLine >= 0)
        {
            Cursor = Cursors.Hand;

            if (hover != onLine)
            {
                hover = onLine;
                tips.SetToolTip(this, "Click or drag the line to jump anywhere in it");
                Invalidate();
            }

            return;
        }

        if (pull != Pull.None)
        {
            // (not e.Location: while the bar itself moves, a position inside it is out of date by the time it arrives)
            PullTowards(Cursor.Position);
            return;
        }

        if (pressed >= 0 && pressed < items.Count && (e.Button & MouseButtons.Left) != 0 && Moved != null)
        {
            if (!carrying && Math.Abs(screen.X - pressAt.X) + Math.Abs(screen.Y - pressAt.Y) > S(8))
                carrying = true;

            if (carrying)
            {
                pointer = e.Location;
                Cursor = Cursors.SizeAll;
                Invalidate();
                return;
            }
        }

        Pull under = PullAt(e.Location);
        int now = under == Pull.None ? IndexAt(e.Location) : -1;
        Cursor = under != Pull.None ? CursorFor(under) : now >= 0 && items[now].Click != null ? Cursors.Hand : Cursors.Default;

        if (now == hover)
            return;

        hover = now;
        tips.SetToolTip(this, now >= 0 ? items[now].Hint : under switch
        {
            Pull.Thickness => "Drag to make the bar bigger or smaller",
            Pull.Start or Pull.Finish => "Drag to make the bar longer or shorter",
            Pull.Whole => "Drag to move the bar: let go near an edge to dock it there",
            _ => ""
        });
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = -1;
        overLine = -1;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int at = IndexAt(e.Location);

        if (e.Button == MouseButtons.Right)
        {
            Menu?.Invoke(at >= 0 ? items[at] : null, PointToScreen(e.Location));
            return;
        }

        if (e.Button != MouseButtons.Left)
            return;

        if (scrubbing >= 0)
        {
            ScrubTo(e.X);
            EndScrub();
            return;
        }

        int was = pressed;
        pressed = -1;

        if (pull != Pull.None)
        {
            LetGo();
        }
        else if (carrying && was >= 0 && was < items.Count)
        {
            carrying = false;
            string part = items[was].Part;
            (string? before, BarSlot slot, int _) = Landing(e.Location, part);
            Invalidate();
            Moved?.Invoke(part, before, slot);
        }
        else
        {
            carrying = false;

            if (at >= 0 && at == was)
                items[at].Click?.Invoke(PointToScreen(e.Location));
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        // (asked from the keyboard itself: a window without the keyboard is not told that Ctrl is down)
        if (Held(Keys.ControlKey))
        {
            Zoomed?.Invoke(Math.Sign(e.Delta));
            return;
        }

        int at = IndexAt(e.Location);

        if (at >= 0)
            items[at].Wheel?.Invoke(Math.Sign(e.Delta));
    }

    // The handle that sizes the bar: a short line in the middle of its inner edge.
    private void DrawGrip(Graphics g)
    {
        if (Grip == DockStyle.None)
            return;

        Rectangle mark = Grip switch
        {
            DockStyle.Bottom => new Rectangle(Width / 2 - S(22), Height - S(5), S(44), S(3)),
            DockStyle.Top => new Rectangle(Width / 2 - S(22), S(2), S(44), S(3)),
            DockStyle.Right => new Rectangle(Width - S(5), Height / 2 - S(22), S(3), S(44)),
            _ => new Rectangle(S(2), Height / 2 - S(22), S(3), S(44))
        };

        Draw.FillRounded(g, mark, Color.FromArgb(150, Light), S(1));
    }

    // The dots that move the bar, and short lines at the two ends that stretch it.
    private void DrawHandles(Graphics g)
    {
        if (!Movable)
            return;

        using SolidBrush dot = new(Color.FromArgb(150, Ink_));

        for (int row = 0; row < 3; row++)
        {
            for (int col = 0; col < 2; col++)
            {
                int a = S(11) + col * S(5), b = (Vertical ? Width : Height) / 2 - S(6) + row * S(5);
                g.FillRectangle(dot, Vertical ? new Rectangle(b, a, S(2), S(2)) : new Rectangle(a, b, S(2), S(2)));
            }
        }

        int half = (Vertical ? Width : Height) / 4;
        Rectangle One(int at) => Vertical ? new Rectangle(Width / 2 - half, at, half * 2, S(3)) : new Rectangle(at, Height / 2 - half, S(3), half * 2);

        Draw.FillRounded(g, One(S(2)), Color.FromArgb(110, Light), S(1));
        Draw.FillRounded(g, One((Vertical ? Height : Width) - S(5)), Color.FromArgb(110, Light), S(1));
    }

    // While a part is carried: a line where it would land.
    private void DrawLanding(Graphics g)
    {
        if (!carrying || pressed < 0 || pressed >= items.Count)
            return;

        int line = Landing(pointer, items[pressed].Part).Line;
        Rectangle mark = Vertical ? new Rectangle(S(5), line - S(1), Width - S(10), S(3)) : new Rectangle(line - S(1), S(5), S(3), Height - S(10));
        Draw.FillRounded(g, mark, Light, S(1));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Arrange();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            follow.Dispose();
            scrubWatch.Dispose();
            tips.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Example for the gallery.</summary>
    [KitSample]
    public static Control Sample()
    {
        BarStrip bar = new() { Size = new Size(Kit.Style.Scale(520), Kit.Style.Scale(38)) };

        bar.SetItems(new[]
        {
            new BarItem("apps", BarSlot.Start, "", "Apps"),
            new BarItem("play", BarSlot.Center, ""),
            new BarItem("clock", BarSlot.End, "", "14:05")
        });

        return bar;
    }
}
