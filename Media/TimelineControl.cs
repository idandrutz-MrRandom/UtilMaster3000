using System.Drawing.Drawing2D;

namespace UtilMaster3000;

// ======================================================
// TIMELINE  (several lanes, like CapCut)
// The main video lane in the middle, overlay / text / sticker lanes above it and sound lanes below.
//   click the ruler / empty space = go there         click an item = select it
//   drag an item = move it (main lane: reorder)      drag an item's edge = trim it (snaps to neighbours)
//   Shift + wheel = scroll up / down, wheel = scroll along, Ctrl + wheel = zoom
//   right-click = menu for the item
// Draws in the menu's theme (StudioPalette).
// ======================================================

internal sealed class TimelineControl : Control
{
    // Fixed sizes grow and shrink with the editor (the window size and the Text size setting): see MenuSkin.Scale.
    private static int RulerHeight => MenuSkin.Scale(24);
    private static int HeaderWidth => MenuSkin.Scale(34);
    private static int MainHeight => MenuSkin.Scale(52);
    private static int LaneHeight => MenuSkin.Scale(32);
    private static int FxHeight => MenuSkin.Scale(24);
    private static int EdgeGrab => MenuSkin.Scale(7);
    private static int SnapPixels => MenuSkin.Scale(8);

    private enum Drag
    {
        None,
        ZoomSlider,
        Seek,
        TrimStart,
        TrimEnd,
        MoveItem,
        EffectMove,
        EffectStart,
        EffectEnd
    }

    private EditProject project = new();
    private Drag drag;
    private EditItem? dragItem;
    private double dragStartValue;     // trim: the item's In / Start / Out / End when the drag began
    private double dragStartTime;      // move: the item's Start when the drag began
    private double dragGrabOffset;     // move: how far into the item it was grabbed (seconds)
    private bool dragRemembered;       // move: the undo step of this drag was taken
    private int dragStartX, dragStartY, dragX, dragY;
    private int dragSourceLane;
    private double dragEffectFrom, dragEffectTo;   // the effect's span when its drag began

    // Where a dragged item would land (an item of the timeline, or something dragged in from outside).
    private int targetLane = -1;
    private bool targetNew;
    private double targetStart;
    private bool outsideDrag;
    private int outsideX, outsideY;
    private ItemKind outsideKind = ItemKind.Video;

    private bool Moved => Math.Abs(dragX - dragStartX) > 5 || Math.Abs(dragY - dragStartY) > 6;

    /// <summary>A mouse drag is going on (the editor then leaves the details panel alone until it ends).</summary>
    public bool IsDragging => drag != Drag.None;
    /// <summary>While an edge is trimmed: the second of the timeline where that edge is (the preview shows it, like CapCut).</summary>
    public double? DragEdge => dragItem == null ? null
        : drag == Drag.TrimStart ? dragItem.Start
        : drag == Drag.TrimEnd ? Math.Max(dragItem.Start, dragItem.End - 0.05)
        : null;

    public bool EffectDragging => drag is Drag.EffectMove or Drag.EffectStart or Drag.EffectEnd;

    // The dragged clip is moving along its own lane right now (no ghost: the clip itself moves).
    private bool LiveMove => drag == Drag.MoveItem && dragItem != null && !targetNew && targetLane == project.LaneOf(dragItem);
    private bool changedWhileDragging;
    private int scrollY;
    private int lastLaneCount;

    public double Position { get; set; }
    public EditItem? Selected { get; set; }

    /// <summary>Pixels per second of timeline.</summary>
    public double Zoom { get; private set; } = 60;

    /// <summary>The second at the left edge.</summary>
    public double Scroll { get; private set; }

    /// <summary>A picture for a video item's first frame (null while it is still being made).</summary>
    public Func<EditItem, Bitmap?>? Thumbnail { get; set; }

    public event Action<double>? Seeked;
    public event Action? SelectionChanged;
    public event Action? ItemsEdited;

    /// <summary>While an effect bar is dragged: the second whose picture should show now.</summary>
    public event Action<double>? EffectScrubbed;
    public event Action? EffectDragEnded;
    private bool effectScrubbing;
    public event Action<EditItem?, Point>? ContextRequested;

    public TimelineControl()
    {
        DoubleBuffered = true;
        Height = 230;
        AllowDrop = true;
        Font = MenuSkin.Font(8.5f);
        TabStop = true;
    }

    public EditProject Project
    {
        get => project;
        set
        {
            project = value;
            project.Changed += () =>
            {
                if (Selected != null && project.LaneOf(Selected) < 0)
                {
                    Selected = null;
                    SelectionChanged?.Invoke();
                }

                // A new lane (a second text lane, say) must not push the main lane out of view.
                if (project.Lanes.Count != lastLaneCount)
                {
                    lastLaneCount = project.Lanes.Count;
                    EnsureMainVisible();
                }

                Invalidate();
            };
        }
    }

    // Keeps the main lane in view when there are more lanes than the area is tall.
    private void EnsureMainVisible()
    {
        int bottomOfMain = LaneTop(0) + scrollY + MainHeight + 8;
        int max = Math.Max(0, ContentHeight() - Height);
        scrollY = Math.Clamp(Math.Max(0, bottomOfMain - Height), 0, max);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        EnsureMainVisible();
        Invalidate();
    }

    // ---------------------------------------------------------------- places

    private float XOf(double seconds) => HeaderWidth + (float)((seconds - Scroll) * Zoom);

    private double SecondsAt(float x) => Scroll + (x - HeaderWidth) / Zoom;

    private int LaneHeightOf(int lane) => lane == 0 ? MainHeight : LaneHeight;

    // The lanes are drawn top to bottom: the last overlay / text lanes first, the main lane, then sound.
    private List<int> Order()
    {
        List<int> order = new();

        for (int i = project.Lanes.Count - 1; i >= 1; i--)
        {
            if (project.Lanes[i].Kind != LaneKind.Audio)
                order.Add(i);
        }

        order.Add(0);

        for (int i = 1; i < project.Lanes.Count; i++)
        {
            if (project.Lanes[i].Kind == LaneKind.Audio)
                order.Add(i);
        }

        return order;
    }

    private int LaneTop(int lane)
    {
        int y = RulerHeight + 4 + FxHeight + 4 - scrollY;

        foreach (int i in Order())
        {
            if (i == lane)
                return y;

            y += LaneHeightOf(i) + 4;
        }

        return y;
    }

    private int LaneAtY(int y)
    {
        foreach (int i in Order())
        {
            int top = LaneTop(i);

            if (y >= top && y < top + LaneHeightOf(i) + 4)
                return i;
        }

        return -1;
    }

    private int ContentHeight() => Order().Sum(i => LaneHeightOf(i) + 4) + RulerHeight + FxHeight + 12;

    private int FxTop => RulerHeight + 4 - scrollY;

    private RectangleF RectOf(EditItem item, int lane) =>
        new(XOf(item.Start), LaneTop(lane), (float)(item.Length * Zoom), LaneHeightOf(lane));

    private (EditItem? Item, int Lane) ItemAt(Point p)
    {
        for (int lane = 0; lane < project.Lanes.Count; lane++)
        {
            foreach (EditItem item in project.Lanes[lane].Items)
            {
                if (RectOf(item, lane).Contains(p))
                    return (item, lane);
            }
        }

        return (null, -1);
    }

    public void FitAll()
    {
        double total = Math.Max(project.TotalLength, 1);
        Zoom = Math.Clamp((Width - HeaderWidth - 40) / total, MinZoom, MaxZoom);
        Scroll = 0;
        Invalidate();
    }

    public void SetZoom(double zoom, float anchorX)
    {
        double anchor = SecondsAt(anchorX);
        Zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        Scroll = Math.Max(0, anchor - (anchorX - HeaderWidth) / Zoom);
        Invalidate();
    }

    /// <summary>Scrolls so the playhead is in view.</summary>
    public void FollowPlayhead()
    {
        float x = XOf(Position);

        if (x < HeaderWidth + 20 || x > Width - 20)
        {
            Scroll = Math.Max(0, Position - (Width * 0.3) / Zoom);
            Invalidate();
        }
    }

    // Snap a time to the playhead, zero and the edges of other items.
    private double Snap(double t, EditItem? ignore)
    {
        double best = t;
        double bestDistance = SnapPixels / Zoom;

        void Try(double candidate)
        {
            double d = Math.Abs(candidate - t);

            if (d < bestDistance)
            {
                bestDistance = d;
                best = candidate;
            }
        }

        Try(0);
        Try(Position);

        foreach (EditItem other in project.AllItems)
        {
            if (other == ignore)
                continue;

            Try(other.Start);
            Try(other.End);
        }

        return best;
    }

    // ---------------------------------------------------------------- mouse

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (e.Button == MouseButtons.Right)
        {
            (EditItem? hit, _) = ItemAt(e.Location);

            if (hit != null && Selected != hit)
                Select(hit);

            ContextRequested?.Invoke(hit, e.Location);
            return;
        }

        if (e.Button != MouseButtons.Left)
            return;

        // The zoom control at the right end of the ruler: - and + step it, the bar drags it.
        if (ZoomBox.Contains(e.Location))
        {
            if (e.X < ZoomBox.X + ZoomButton)
                ZoomAroundPlayhead(Zoom * 0.8);
            else if (e.X >= ZoomBox.Right - ZoomButton)
                ZoomAroundPlayhead(Zoom * 1.25);
            else
            {
                drag = Drag.ZoomSlider;
                ZoomFromBar(e.X);
            }

            return;
        }

        if (e.Y < RulerHeight || e.X < HeaderWidth)
        {
            if (e.X >= HeaderWidth)
            {
                drag = Drag.Seek;
                Seek(e.X);
            }
            else
            {
                ToggleLane(e.Location);
            }

            return;
        }

        // The effects lane: grab an effect bar (an end resizes it, the middle moves it).
        if (EffectAt(e.Location, out RectangleF effectBar) is { } effectItem)
        {
            Select(effectItem);
            (double from, double to) = effectItem.EffectSpan();
            dragItem = effectItem;
            dragStartX = dragX = e.X;
            dragStartY = dragY = e.Y;
            dragEffectFrom = from;
            dragEffectTo = to;
            changedWhileDragging = false;
            drag = effectBar.Width > 24 && e.X - effectBar.Left <= 9 ? Drag.EffectStart
                : effectBar.Width > 24 && effectBar.Right - e.X <= 9 ? Drag.EffectEnd : Drag.EffectMove;
            Capture = true;
            Invalidate();
            return;
        }

        (EditItem? item, int lane) = ItemAt(e.Location);

        if (item == null)
        {
            Select(null);
            drag = Drag.Seek;
            Seek(e.X);
            return;
        }

        Select(item);

        RectangleF r = RectOf(item, lane);
        dragItem = item;
        dragStartX = dragX = e.X;
        dragStartY = dragY = e.Y;
        dragStartTime = item.Start;
        dragGrabOffset = SecondsAt(e.X) - item.Start;
        dragRemembered = false;
        changedWhileDragging = false;

        if (e.X - r.Left <= EdgeGrab && r.Width > 3 * EdgeGrab)
        {
            drag = Drag.TrimStart;
            dragStartValue = item.IsMedia ? item.In : item.Start;
        }
        else if (r.Right - e.X <= EdgeGrab && r.Width > 3 * EdgeGrab)
        {
            drag = Drag.TrimEnd;
            dragStartValue = item.IsMedia ? item.Out : item.End;
        }
        else
        {
            drag = Drag.MoveItem;
            dragSourceLane = lane;
        }

        Capture = true;
        Invalidate();
    }

    private void Select(EditItem? item)
    {
        if (Selected == item)
            return;

        Selected = item;
        SelectionChanged?.Invoke();
        Invalidate();
    }

    // The little mute / hide marks in the lane header column.
    private void ToggleLane(Point p)
    {
        int lane = LaneAtY(p.Y);

        if (lane < 0)
            return;

        EditLane l = project.Lanes[lane];

        if (l.Kind == LaneKind.Audio)
            l.Muted = !l.Muted;
        else
            l.Hidden = !l.Hidden;

        Invalidate();
        ItemsEdited?.Invoke();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        switch (drag)
        {
            case Drag.ZoomSlider:
                ZoomFromBar(e.X);
                return;

            case Drag.Seek:
                Seek(e.X);
                return;

            case Drag.TrimStart:
            case Drag.TrimEnd:
            {
                EditItem item = dragItem!;
                double delta = (e.X - dragStartX) / Zoom * (item.IsMedia ? item.Speed : 1);

                if (!changedWhileDragging)
                {
                    project.Remember();
                    changedWhileDragging = true;
                }

                if (drag == Drag.TrimStart)
                {
                    double wanted = dragStartValue + delta;

                    // Pictures and text snap their start to neighbours; media snaps through the timeline time.
                    if (!item.IsMedia)
                        wanted = Snap(wanted, item);

                    project.TrimStart(item, wanted, remember: false);
                }
                else
                {
                    double wanted = dragStartValue + delta;

                    if (!item.IsMedia)
                        wanted = Snap(wanted, item);

                    project.TrimEnd(item, wanted, remember: false);
                }

                ItemsEdited?.Invoke();
                return;
            }

            case Drag.EffectMove:
            case Drag.EffectStart:
            case Drag.EffectEnd:
            {
                EditItem item = dragItem!;
                double delta = (e.X - dragStartX) / Zoom;
                double length = item.Length;
                double from = dragEffectFrom, to = dragEffectTo;

                if (drag == Drag.EffectMove)
                {
                    double span = to - from;
                    from = Math.Clamp(from + delta, 0, length - span);
                    to = from + span;
                }
                else if (drag == Drag.EffectStart)
                {
                    from = Math.Clamp(from + delta, 0, to - 0.1);
                }
                else
                {
                    to = Math.Clamp(to + delta, from + 0.1, length);
                }

                if (!changedWhileDragging)
                {
                    project.Remember();
                    changedWhileDragging = true;
                }

                effectScrubbing = true;
                project.Edit(item, i => { i.EffectFrom = from; i.EffectTo = to; }, remember: false);
                ItemsEdited?.Invoke();

                // The picture follows the edge being dragged, live.
                double at = drag == Drag.EffectStart ? item.Start + from : drag == Drag.EffectEnd ? item.Start + to - 0.05
                    : Math.Clamp(Position, item.Start + from, item.Start + to - 0.05);
                EffectScrubbed?.Invoke(at);
                return;
            }

            case Drag.MoveItem:
                dragX = e.X;
                dragY = e.Y;

                if (Moved)
                {
                    ResolveTarget(e.X, e.Y, dragItem!);

                    // The clip follows the mouse along its own lane while you drag (the others make room, the preview updates).
                    // Going to another lane still shows a ghost and lands when you let go.
                    if (!dragRemembered)
                    {
                        project.Remember();
                        dragRemembered = true;
                    }

                    if (LiveMove)
                        project.MoveAlong(dragItem!, targetStart);
                }

                Invalidate();
                return;
        }

        // Which cursor: an effect bar or its ends, a trim edge, an item, the ruler.
        if (EffectAt(e.Location, out RectangleF hoverBar) != null)
        {
            Cursor = hoverBar.Width > 24 && (e.X - hoverBar.Left <= 9 || hoverBar.Right - e.X <= 9) ? Cursors.SizeWE : Cursors.Hand;
            return;
        }

        (EditItem? hover, int hoverLane) = e.Y >= RulerHeight && e.X >= HeaderWidth ? ItemAt(e.Location) : (null, -1);

        if (hover != null)
        {
            RectangleF r = RectOf(hover, hoverLane);
            bool edge = r.Width > 3 * EdgeGrab && (e.X - r.Left <= EdgeGrab || r.Right - e.X <= EdgeGrab);
            Cursor = edge ? Cursors.SizeWE : Cursors.Hand;
        }
        else
        {
            Cursor = Cursors.Default;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        // Dropped: the item goes to the lane under the pointer (main lane, overlay, text, sound) or onto a new layer.
        if (drag == Drag.MoveItem && dragItem != null && Moved)
        {
            ResolveTarget(e.X, e.Y, dragItem);

            if (LiveMove)
                ItemsEdited?.Invoke();
            else if (project.Relocate(dragItem, targetNew ? -1 : targetLane, targetStart, targetNew, remember: !dragRemembered))
                ItemsEdited?.Invoke();
        }

        // Trims and moves also redraw the picture while dragging: tell the editor the drag is over so it draws the final one.
        bool scrubbed = effectScrubbing || changedWhileDragging || dragRemembered;
        effectScrubbing = false;
        changedWhileDragging = false;
        dragRemembered = false;
        drag = Drag.None;
        dragItem = null;
        Capture = false;
        Invalidate();

        if (scrubbed)
            EffectDragEnded?.Invoke();
    }

    // Works out where the dragged item would land: the lane under the pointer, a new layer above all lanes, and the time.
    private void ResolveTarget(int x, int y, EditItem item)
    {
        List<int> order = Order();
        int lane = LaneAtY(y);
        int top = order.Count > 0 ? LaneTop(order[0]) : RulerHeight;

        targetNew = false;

        // Above the topmost lane = a new layer (CapCut does the same).
        if (y < top && EditProject.Accepts(LaneKind.Overlay, item.Kind))
        {
            targetNew = true;
            lane = -1;
        }
        else if (lane < 0 || !EditProject.Accepts(project.Lanes[lane].Kind, item.Kind))
        {
            // Not a lane it can go on (or below everything): it stays on its own lane.
            lane = dragSourceLane;
        }

        targetLane = lane;

        double start = SecondsAt(x) - dragGrabOffset;

        if (lane != 0)
        {
            // Snap the start or the end to a neighbour, whichever is closer.
            double byStart = Snap(start, item);
            double byEnd = Snap(start + item.Length, item) - item.Length;
            start = Math.Abs(byStart - start) <= Math.Abs(byEnd - start) ? byStart : byEnd;
        }

        targetStart = Math.Max(0, start);
    }

    // ---------------------------------------------------------------- things dragged in from outside

    /// <summary>Raised when something from the media list, the stickers or the text styles (or files) is dropped on a lane.</summary>
    public event Action<object, int, bool, double>? ExternalDrop;   // what, lane, a new layer?, the time

    private static bool IsOurs(DragEventArgs e) => e.Data != null && (TileGrid.DragPayload != null && e.Data.GetDataPresent(DataFormats.Text) || e.Data.GetDataPresent(DataFormats.FileDrop));

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        e.Effect = IsOurs(e) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);

        if (!IsOurs(e))
        {
            e.Effect = DragDropEffects.None;
            return;
        }

        e.Effect = DragDropEffects.Copy;
        Point p = PointToClient(new Point(e.X, e.Y));
        outsideDrag = true;
        outsideX = p.X;
        outsideY = p.Y;
        outsideKind = TileGrid.DragPayload != null ? TileGrid.DragKind : ItemKind.Video;
        Invalidate();
    }

    protected override void OnDragLeave(EventArgs e)
    {
        base.OnDragLeave(e);
        outsideDrag = false;
        Invalidate();
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        outsideDrag = false;
        Invalidate();

        if (!IsOurs(e))
            return;

        Point p = PointToClient(new Point(e.X, e.Y));
        object? payload = TileGrid.DragPayload != null && e.Data!.GetDataPresent(DataFormats.Text)
            ? TileGrid.DragPayload
            : e.Data!.GetData(DataFormats.FileDrop);

        ItemKind kind = TileGrid.DragPayload != null && e.Data.GetDataPresent(DataFormats.Text) ? TileGrid.DragKind : ItemKind.Video;
        TileGrid.DragPayload = null;

        if (payload == null)
            return;

        PointTarget(p.X, p.Y, kind, -1, out int lane, out bool isNew);
        ExternalDrop?.Invoke(payload, lane, isNew, Math.Max(0, SecondsAt(p.X)));
    }

    // The lane under a point for an item of a kind: a lane that takes it, "a new layer" above everything, or fallback.
    private void PointTarget(int x, int y, ItemKind kind, int fallback, out int lane, out bool isNew)
    {
        List<int> order = Order();
        lane = LaneAtY(y);
        int top = order.Count > 0 ? LaneTop(order[0]) : RulerHeight;
        isNew = false;

        if (y < top && EditProject.Accepts(LaneKind.Overlay, kind))
        {
            isNew = true;
            lane = -1;
        }
        else if (lane < 0 || !EditProject.Accepts(project.Lanes[lane].Kind, kind))
        {
            lane = fallback;
        }
    }

    // The drop target while something is dragged: the lane it would land on lit up (or a "new layer" bar above all lanes),
    // a mark on the main lane where it would go in, and a ghost of the item.
    private void DrawDropTarget(Graphics g, EditItem? item, double length, int x, int y, bool own)
    {
        ItemKind kind = item?.Kind ?? outsideKind;
        PointTarget(x, y, kind, own ? dragSourceLane : -1, out int lane, out bool isNew);

        double start = own ? targetStart : Math.Max(0, SecondsAt(x));
        Color accent = MenuSkin.Accent;
        List<int> order = Order();
        int top = order.Count > 0 ? LaneTop(order[0]) : RulerHeight;

        if (isNew)
        {
            using Pen bar = new(accent, 3f);
            g.DrawLine(bar, HeaderWidth, top - 3, Width, top - 3);

            using SolidBrush label = new(accent);
            g.DrawString("New layer", Font, label, HeaderWidth + 8, Math.Max(RulerHeight, top - 20));
        }
        else if (lane >= 0)
        {
            int laneTop = LaneTop(lane);
            using Pen outline = new(Color.FromArgb(200, accent), 2f);
            g.DrawRectangle(outline, HeaderWidth, laneTop - 1, Width - HeaderWidth - 1, LaneHeightOf(lane) + 1);

            if (lane == 0)
            {
                // Where it would go in among the main lane's clips.
                double centre = start + length / 2;
                double at = 0;

                foreach (EditItem other in project.Main.Items)
                {
                    if (other == item)
                        continue;

                    if (other.Start + other.Length / 2 < centre)
                        at = other.End;
                    else
                        break;
                }

                using Pen drop = new(accent, 3f);
                g.DrawLine(drop, XOf(at), laneTop - 2, XOf(at), laneTop + MainHeight + 2);
            }
        }

        // The ghost follows the pointer.
        float h = lane >= 0 ? LaneHeightOf(lane) : LaneHeight;
        RectangleF ghost = new(XOf(own ? targetStart : start), y - h / 2, (float)Math.Max(24, length * Zoom), h);

        if (item != null)
        {
            DrawItem(g, item, 0, ghost, true, 0.7f, false);
        }
        else
        {
            using GraphicsPath path = DoublePanel.RoundedPath(Rectangle.Round(ghost), 5);
            using SolidBrush fill = new(Color.FromArgb(120, accent));
            g.FillPath(fill, path);
        }
    }

    private void Seek(float x)
    {
        Position = Math.Clamp(SecondsAt(x), 0, Math.Max(project.TotalLength, 0.01));
        Invalidate();
        Seeked?.Invoke(Position);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);

        // Ctrl + wheel anywhere, or the wheel over the ruler, zooms around the mouse.
        if ((ModifierKeys & Keys.Control) != 0 || e.Y < RulerHeight)
        {
            SetZoom(Zoom * (e.Delta > 0 ? 1.25 : 0.8), e.X);
        }
        else if ((ModifierKeys & Keys.Shift) != 0)
        {
            int max = Math.Max(0, ContentHeight() - Height);
            scrollY = Math.Clamp(scrollY + (e.Delta > 0 ? -30 : 30), 0, max);
            Invalidate();
        }
        else
        {
            Scroll = Math.Max(0, Scroll + (e.Delta > 0 ? -1 : 1) * 60 / Zoom);
            Invalidate();
        }
    }

    // ---------------------------------------------------------------- drawing

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        Color back = MenuSkin.Back;
        Color text = MenuSkin.Text;

        if (MenuSkin.Clear(g, this, Theme.Mix(back, Color.Black, 0.2f)))
        {
            using SolidBrush deeper = new(Color.FromArgb(60, Color.Black));
            g.FillRectangle(deeper, ClientRectangle);
        }

        // The lanes first (clipped under the ruler), then the ruler, header column and playhead on top.
        g.SetClip(new Rectangle(0, RulerHeight, Width, Math.Max(0, Height - RulerHeight)));

        DrawEffectLane(g, text);

        foreach (int lane in Order())
        {
            int top = LaneTop(lane);

            if (top > Height || top + LaneHeightOf(lane) < RulerHeight)
                continue;

            using SolidBrush row = new(Color.FromArgb(lane == 0 ? 34 : 18, text));
            using Pen rowLine = new(Color.FromArgb(70, MenuSkin.Border));
            g.FillRectangle(row, HeaderWidth, top, Width - HeaderWidth, LaneHeightOf(lane));
            g.DrawLine(rowLine, HeaderWidth, top + LaneHeightOf(lane), Width, top + LaneHeightOf(lane));

            EditLane l = project.Lanes[lane];

            foreach (EditItem item in l.Items)
            {
                if (drag == Drag.MoveItem && item == dragItem && Moved && !LiveMove)
                    continue;

                DrawItem(g, item, lane, RectOf(item, lane), item == Selected, 1f, l.Hidden || l.Muted);
            }

            // A clip that is held but cannot move on its lane (the only clip, or the neighbours do not make room yet) still follows
            // the pointer as a ghost, so the drag is never silent.
            if (drag == Drag.MoveItem && dragItem != null && Moved && LiveMove && project.LaneOf(dragItem) == lane)
            {
                RectangleF real = RectOf(dragItem, lane);
                float ghostX = XOf(Math.Max(0, SecondsAt(dragX) - dragGrabOffset));

                if (Math.Abs(ghostX - real.X) > 2)
                    DrawItem(g, dragItem, lane, new RectangleF(ghostX, real.Y, real.Width, real.Height), true, 0.6f, false);
            }

            if (lane == 0)
                DrawTransitions(g);
        }

        if (project.IsEmpty)
        {
            using SolidBrush hint = new(Color.FromArgb(150, text));
            g.DrawString("Add a video from the Media tab, or drop files here", Font, hint, HeaderWidth + 16, LaneTop(0) + 20);
        }
        // Something is being dragged (an item of the timeline, or a clip / sticker / file from outside): show the lane it
        // would land on (or a new layer above everything), and a ghost of it.
        if (drag == Drag.MoveItem && dragItem != null && Moved && !LiveMove)
            DrawDropTarget(g, dragItem, dragItem.Length, dragX, dragY, true);
        else if (outsideDrag)
            DrawDropTarget(g, null, 3, outsideX, outsideY, false);

        g.ResetClip();
        DrawRuler(g, back, text);
        DrawHeaders(g, back, text);

        float px = XOf(Position);

        if (px >= HeaderWidth)
        {
            Color playhead = MenuSkin.Part("playhead", MenuSkin.Strong);

            using (Pen head = new(playhead, 2f))
                g.DrawLine(head, px, 0, px, Height);

            using SolidBrush cap = new(playhead);
            g.FillPolygon(cap, new[] { new PointF(px - 6, 0), new PointF(px + 6, 0), new PointF(px, 10) });
        }
    }

    private void DrawHeaders(Graphics g, Color back, Color text)
    {
        using SolidBrush column = new(Theme.Mix(back, Color.Black, 0.3f));
        g.FillRectangle(column, 0, RulerHeight, HeaderWidth, Height - RulerHeight);

        g.SetClip(new Rectangle(0, RulerHeight, HeaderWidth, Math.Max(0, Height - RulerHeight)));

        using Font icons = new("Segoe MDL2 Assets", 9f);
        using SolidBrush ink = new(Color.FromArgb(190, text));
        using SolidBrush faint = new(Color.FromArgb(90, text));

        using (Font fxFont = new(MenuSkin.Font(7.5f, FontStyle.Bold), FontStyle.Bold))
            g.DrawString("FX", fxFont, ink, new RectangleF(0, FxTop, HeaderWidth, FxHeight),
                new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });

        foreach (int lane in Order())
        {
            EditLane l = project.Lanes[lane];
            int top = LaneTop(lane);

            // Video / image lanes: an eye; sound lanes: a speaker; text lanes: a letter. Dimmed when switched off.
            string glyph = l.Kind switch { LaneKind.Audio => l.Muted ? "" : "", LaneKind.Text => "", _ => l.Hidden ? "" : "" };
            bool off = l.Muted || l.Hidden;

            g.DrawString(glyph, icons, off ? faint : ink, new RectangleF(0, top, HeaderWidth, LaneHeightOf(lane)),
                new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        }

        g.ResetClip();
    }

    private void DrawRuler(Graphics g, Color back, Color text)
    {
        using SolidBrush bar = new(Theme.Mix(back, Color.Black, 0.32f));
        g.FillRectangle(bar, 0, 0, Width, RulerHeight);

        // A label about every 90 pixels, on a "round" number of seconds.
        double[] steps = { 0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800 };
        double step = steps.FirstOrDefault(s => s * Zoom >= 90);

        if (step == 0)
            step = 3600;

        using Pen tick = new(Color.FromArgb(120, text));
        using SolidBrush ink = new(Color.FromArgb(190, text));
        using Font small = new(Font.FontFamily, 8f);

        g.SetClip(new Rectangle(HeaderWidth, 0, Math.Max(0, Width - HeaderWidth), RulerHeight));

        for (double t = Math.Floor(Scroll / step) * step; XOf(t) < Width; t += step)
        {
            float x = XOf(t);
            g.DrawLine(tick, x, RulerHeight - 9, x, RulerHeight);
            g.DrawString(Clock.Format(t, step < 1 ? 2 : 1), small, ink, x + 3, 3);

            for (int k = 1; k < 4; k++)
                g.DrawLine(tick, x + (float)(step * Zoom) * k / 4, RulerHeight - 4, x + (float)(step * Zoom) * k / 4, RulerHeight);
        }

        g.ResetClip();
        DrawZoomBox(g, back, text);
    }

    // ---------------------------------------------------------------- the zoom control (right end of the ruler)

    private const int ZoomButton = 20;
    private const double MinZoom = 4, MaxZoom = 600;

    private Rectangle ZoomBox => new(Math.Max(HeaderWidth, Width - 168), 2, Math.Min(162, Math.Max(0, Width - HeaderWidth - 4)), RulerHeight - 4);

    // The bar between - and + : the zoom on a log scale (every step looks the same size).
    private Rectangle ZoomBar => new(ZoomBox.X + ZoomButton + 4, ZoomBox.Y, Math.Max(10, ZoomBox.Width - 2 * ZoomButton - 8), ZoomBox.Height);

    private void ZoomFromBar(float x)
    {
        Rectangle bar = ZoomBar;
        double fraction = Math.Clamp((x - bar.X) / Math.Max(1.0, bar.Width), 0, 1);
        ZoomAroundPlayhead(MinZoom * Math.Pow(MaxZoom / MinZoom, fraction));
    }

    // Zoom keeping the playhead where it is on screen (or the middle when the playhead is out of view).
    private void ZoomAroundPlayhead(double zoom)
    {
        float x = XOf(Position);
        SetZoom(zoom, x >= HeaderWidth && x <= Width ? x : HeaderWidth + (Width - HeaderWidth) / 2f);
    }

    private void DrawZoomBox(Graphics g, Color back, Color text)
    {
        Rectangle box = ZoomBox;

        if (box.Width < 60)
            return;

        using (GraphicsPath path = MenuSkin.Round(box, 5))
        using (SolidBrush fill = new(Theme.Mix(back, text, 0.1f)))
            g.FillPath(fill, path);

        using Pen line = new(MenuSkin.Strong, 1.6f);
        int cy = box.Y + box.Height / 2;
        g.DrawLine(line, box.X + 6, cy, box.X + ZoomButton - 6, cy);
        g.DrawLine(line, box.Right - ZoomButton + 6, cy, box.Right - 6, cy);
        g.DrawLine(line, box.Right - ZoomButton / 2f, cy - 4, box.Right - ZoomButton / 2f, cy + 4);

        Rectangle bar = ZoomBar;
        double fraction = Math.Clamp(Math.Log(Zoom / MinZoom) / Math.Log(MaxZoom / MinZoom), 0, 1);
        float knob = bar.X + (float)(fraction * bar.Width);

        using Pen rail = new(Color.FromArgb(90, text), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using Pen filled = new(MenuSkin.Accent, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(rail, bar.X, cy, bar.Right, cy);
        g.DrawLine(filled, bar.X, cy, knob, cy);

        using SolidBrush thumb = new(MenuSkin.Accent);
        g.FillEllipse(thumb, knob - 5, cy - 5, 10, 10);
    }

    private void DrawTransitions(Graphics g)
    {
        for (int i = 0; i < project.Main.Items.Count - 1; i++)
        {
            EditItem item = project.Main.Items[i];

            if (item.Transition.Length == 0)
                continue;

            EditItem next = project.Main.Items[i + 1];
            float x = XOf(next.Start);
            float y = LaneTop(0) + MainHeight / 2f;
            double overlap = EditProject.OverlapWithNext(item, next);

            using SolidBrush band = new(Color.FromArgb(110, MenuSkin.Strong));
            g.FillRectangle(band, x, LaneTop(0), (float)(overlap * Zoom), MainHeight);

            PointF[] diamond = { new(x, y - 8), new(x + 8, y), new(x, y + 8), new(x - 8, y) };
            using SolidBrush fill = new(MenuSkin.Accent);
            using Pen edge = new(MenuSkin.Back, 1.5f);
            g.FillPolygon(fill, diamond);
            g.DrawPolygon(edge, diamond);
        }
    }

    // The effect bar sits in the effects lane at the top, over the stretch of time the effect works on.
    private bool TryEffectBar(EditItem item, out RectangleF bar)
    {
        bar = default;

        if (item.Kind is not (ItemKind.Video or ItemKind.Image) || item.Effect.Length == 0)
            return false;

        (double from, double to) = item.EffectSpan();
        float left = XOf(item.Start + from), right = XOf(item.Start + to);
        bar = new RectangleF(left, FxTop + 2, Math.Max(4, right - left), FxHeight - 4);
        return true;
    }

    // The effect bar under a point (the selected clip's first), with its item.
    private EditItem? EffectAt(Point p, out RectangleF bar)
    {
        bar = default;

        if (p.X < HeaderWidth || p.Y < FxTop || p.Y >= FxTop + FxHeight)
            return null;

        foreach (EditItem item in project.AllItems.OrderByDescending(i => i == Selected))
        {
            if (TryEffectBar(item, out RectangleF b) && b.Contains(p))
            {
                bar = b;
                return item;
            }
        }

        return null;
    }

    private void DrawEffectLane(Graphics g, Color text)
    {
        using SolidBrush row = new(Color.FromArgb(26, 255, 90, 160));
        using Pen rowLine = new(Color.FromArgb(70, MenuSkin.Border));
        g.FillRectangle(row, HeaderWidth, FxTop, Width - HeaderWidth, FxHeight);
        g.DrawLine(rowLine, HeaderWidth, FxTop + FxHeight, Width, FxTop + FxHeight);

        bool any = false;
        Color pink = MenuSkin.Part("effect", Color.FromArgb(255, 90, 160));
        Font small = MenuSkin.Font(8f, FontStyle.Bold);   // shared: never disposed

        foreach (EditItem item in project.AllItems.OrderBy(i => i == Selected))
        {
            if (!TryEffectBar(item, out RectangleF bar))
                continue;

            any = true;
            RectangleF shown = RectangleF.Intersect(bar, new RectangleF(HeaderWidth, bar.Y, Width, bar.Height));

            if (shown.Width <= 1)
                continue;

            bool selected = item == Selected;
            using GraphicsPath barPath = MenuSkin.Round(Rectangle.Round(shown), 4);
            using SolidBrush barFill = new(selected ? pink : Theme.Mix(MenuSkin.Back, pink, 0.7f));
            using Pen barEdge = new(selected ? Color.White : Color.FromArgb(160, Color.White), selected ? 1.8f : 1f);
            g.FillPath(barFill, barPath);
            g.DrawPath(barEdge, barPath);

            // Grips at both ends: drag them to make the effect longer or shorter; drag the middle to move it.
            if (shown.Width > 24)
            {
                using Pen grip = new(Color.White, 2f);
                float mid = shown.Y + shown.Height / 2;

                if (bar.Left >= HeaderWidth)
                    g.DrawLine(grip, bar.Left + 4, mid - 4, bar.Left + 4, mid + 4);

                if (bar.Right <= Width)
                    g.DrawLine(grip, bar.Right - 4, mid - 4, bar.Right - 4, mid + 4);
            }

            if (shown.Width > 40)
            {
                EditorCatalog.EffectInfo? info = EditorCatalog.Effects.FirstOrDefault(x => x.Id == item.Effect);
                using SolidBrush barInk = new(Color.White);
                g.DrawString(info?.Name ?? item.Effect, small, barInk, new RectangleF(shown.X + 9, shown.Y, shown.Width - 14, shown.Height),
                    new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center });
            }
        }

        if (!any)
        {
            using SolidBrush hint = new(Color.FromArgb(110, text));
            g.DrawString("Effects: pick a clip, then an effect (Effects tab)", small, hint, HeaderWidth + 8, FxTop + 5);
        }
    }

    private void DrawItem(Graphics g, EditItem item, int lane, RectangleF r, bool selected, float alpha, bool dim)
    {
        if (r.Right < HeaderWidth || r.Left > Width)
            return;

        Color back = MenuSkin.Back;
        Color accent = MenuSkin.Accent;
        Color text = MenuSkin.Text;

        // Each kind has its own tint, all mixed from the theme.
        Color tint = item.Kind switch
        {
            ItemKind.Text => Theme.Mix(back, MenuSkin.Part("cliptext", Color.FromArgb(190, 120, 255)), 0.45f),
            ItemKind.Sticker => Theme.Mix(back, MenuSkin.Part("clipsticker", Color.FromArgb(255, 200, 70)), 0.45f),
            ItemKind.Image => Theme.Mix(back, MenuSkin.Part("clipimage", Color.FromArgb(70, 200, 190)), 0.4f),
            ItemKind.Audio => Theme.Mix(back, MenuSkin.Part("clipaudio", Color.FromArgb(80, 200, 120)), 0.4f),
            _ => Theme.Mix(back, MenuSkin.Part("clipvideo", accent), selected ? 0.55f : 0.32f)
        };

        int a = (int)(255 * alpha * (dim ? 0.45 : 1));
        RectangleF body = new(Math.Max(r.X + 1, HeaderWidth), r.Y, Math.Max(2, r.Right - Math.Max(r.X + 1, HeaderWidth) - 1), r.Height);
        using GraphicsPath path = MenuSkin.Round(Rectangle.Round(body), Math.Min(MenuSkin.Radius, 8));

        using (SolidBrush fill = new(Color.FromArgb(a, tint)))
            g.FillPath(fill, path);

        float labelLeft = body.X + 6;
        Bitmap? thumb = item.Kind == ItemKind.Video ? Thumbnail?.Invoke(item) : null;

        if (thumb != null && body.Width > 40 && r.Height >= 40)
        {
            float h = body.Height - 8;
            float w = Math.Min(h * thumb.Width / thumb.Height, body.Width - 8);
            GraphicsState state = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            g.DrawImage(thumb, new RectangleF(body.X + 4, body.Y + 4, w, h));
            g.Restore(state);
            labelLeft = body.X + w + 10;
        }

        using (Pen edge = new(Color.FromArgb(a, selected ? MenuSkin.Strong : Theme.Mix(back, tint, 0.8f)), selected ? Math.Max(2, MenuSkin.Thickness) : 1f))
            g.DrawPath(edge, path);

        if (item.Kind == ItemKind.Audio && body.Width > 20)
        {
            // A made-up wave: it only says "this is sound".
            using Pen wave = new(Color.FromArgb((int)(a * 0.55), MenuSkin.Strong), 1.5f);
            int seed = item.Path.GetHashCode();
            float mid = body.Y + body.Height / 2;

            for (float x = body.X + 4; x < body.Right - 4; x += 4)
            {
                float amp = (0.25f + 0.75f * Math.Abs((float)Math.Sin(x * 0.21 + seed % 13) * (float)Math.Cos(x * 0.07 + seed % 7))) * (body.Height / 2 - 5);
                g.DrawLine(wave, x, mid - amp, x, mid + amp);
            }
        }

        if (body.Width > 56)
        {
            using SolidBrush ink = new(Color.FromArgb(a, MenuSkin.Strong));
            string detail = item.Name;

            if (r.Height >= 40)
            {
                detail += "\n" + Clock.Format(item.Length);

                if (Math.Abs(item.Speed - 1) > 0.001)
                    detail += $"  {item.Speed:0.##}x";
            }

            g.DrawString(detail, Font, ink, new RectangleF(labelLeft, body.Y + 4, Math.Max(10, body.Right - labelLeft - 6), body.Height - 6),
                new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
        }

        // The stretch of the clip an effect works on is tinted (the bar itself is in the effects lane).
        if (item.Kind is ItemKind.Video or ItemKind.Image && item.Effect.Length > 0)
        {
            (double from, double to) = item.EffectSpan();
            float x0 = Math.Max(body.X, r.X + (float)(from * Zoom)), x1 = Math.Min(body.Right, r.X + (float)(to * Zoom));

            if (x1 > x0)
            {
                GraphicsState tintState = g.Save();
                g.SetClip(path, CombineMode.Intersect);
                using (SolidBrush tint2 = new(Color.FromArgb((int)(a * 0.3), MenuSkin.Part("effect", Color.FromArgb(255, 90, 160)))))
                    g.FillRectangle(tint2, x0, body.Y, x1 - x0, body.Height);
                g.Restore(tintState);
            }
        }

        // A green line along the foot of the stretch that keeps its quality when compressing.
        if (item.Kind == ItemKind.Video && item.KeepQuality > 0)
        {
            (double from, double to) = item.KeepSpan();
            float x0 = Math.Max(body.X, r.X + (float)(from * Zoom)), x1 = Math.Min(body.Right, r.X + (float)(to * Zoom));

            if (x1 > x0)
            {
                using SolidBrush keep = new(Color.FromArgb(a, MenuSkin.Part("keep", Color.FromArgb(90, 220, 130))));
                g.FillRectangle(keep, x0, body.Bottom - 5, x1 - x0, 4);
            }
        }

        // Louder parts (above) and quieter parts (below) of the sound: a bar under the clip's name, taller the further from normal.
        foreach (VolumeSegment part in item.Segments)
        {
            float x0 = Math.Max(body.X, r.X + (float)(part.From * Zoom)), x1 = Math.Min(body.Right, r.X + (float)(part.To * Zoom));

            if (x1 <= x0 || part.Percent == 100)
                continue;

            bool louder = part.Percent > 100;
            Color colour = louder ? MenuSkin.Part("louder", Color.FromArgb(255, 170, 60)) : MenuSkin.Part("quieter", Color.FromArgb(90, 170, 255));
            float height = Math.Clamp(Math.Abs(part.Percent - 100) / 100f * 6f + 3f, 3f, 9f);
            using SolidBrush brush = new(Color.FromArgb(a, colour));
            g.FillRectangle(brush, x0, body.Bottom - 12 - height, x1 - x0, height);
        }

        // The filter mark.
        if (item.Kind is ItemKind.Video or ItemKind.Image && item.Filter.Length > 0)
        {
            using SolidBrush mark = new(Color.FromArgb(a, accent));
            g.FillEllipse(mark, body.Right - 12, body.Y + 4, 8, 8);
        }
    }
}
