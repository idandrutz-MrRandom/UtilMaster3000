namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - WHERE THE PANELS ARE
// The tools, the details and the timeline can each sit on any edge of the window (or be hidden); the player fills the
// rest. The arrangement is chosen in the Style window (and by dragging a panel's name, see StartPanelDrag) and
// remembered in settings.EditorLook.Layout.
// ======================================================

internal sealed partial class VideoEditorForm
{
    private EditorLayout layout = null!;
    private readonly Dictionary<string, (Panel Panel, PanelSplitter Bar)> slots = new();

    public EditorLayout Layout => layout;

    // How much a panel may grow: what is left of the window after the player's minimum and the other panels beside it.
    private int RoomFor(string id)
    {
        PanelPlace place = layout[id];
        int used = layout.Panels.Where(p => p.Key != id && p.Value.Shown && p.Value.Sideways == place.Sideways)
            .Sum(p => Scaled(p.Value.Size) + 5);

        return place.Sideways ? ClientSize.Width - used - Scaled(380) : ClientSize.Height - header.Height - used - Scaled(240);
    }

    private void PanelResized(string id)
    {
        Panel panel = slots[id].Panel;
        PanelPlace place = layout[id];
        // Sizes are kept in the design size (what they are at zoom 1), so they mean the same in any window.
        place.Size = (int)Math.Round((place.Sideways ? panel.Width : panel.Height) / MenuSkin.Zoom);

        // The old settings keep the same sizes for the usual arrangement.
        if (id == EditorLayout.Tools) settings.EditorLeftWidth = place.Size;
        else if (id == EditorLayout.Details) settings.EditorRightWidth = place.Size;
        else settings.EditorTimelineHeight = place.Size;

        SaveLayout();

        if (id == EditorLayout.Details)
            ShowDetails();
    }

    private int shownDetailsWidth;

    // Asked on every size change of the window or a panel: one redraw (and one re-wrap of the details) per 50 ms.
    private void LiveRelayout()
    {
        if (!relayoutTimer.Enabled)
            relayoutTimer.Start();
    }

    private void RelayoutNow()
    {
        relayoutTimer.Stop();

        if (IsDisposed)
            return;

        UpdateZoom();  // (not while an edge is being dragged: see userResizing)

        host.Invalidate();
        centre.Invalidate(true);

        // The details' rows that wrap are measured for the width they have now (not while a slider is held).
        if (right.Width != shownDetailsWidth && !sliding && !view.IsDragging)
        {
            shownDetailsWidth = right.Width;
            ShowDetails();
        }
    }

    private void SaveLayout()
    {
        settings.EditorLook.Layout = layout.ToJson();
        save();
    }

    /// <summary>Put the panels where the layout says: edge, order, size, shown or hidden.</summary>
    public void ApplyLayout()
    {
        MarkPictureStale();
        SuspendLayout();

        // Docking is worked out from the last control back to the first, so the outermost panel goes last.
        // z order: the player, then (inner to outer) each panel's bar and the panel, then the progress line and the title bar.
        int index = 1;
        Controls.SetChildIndex(centre, 0);

        foreach (string id in layout.InnerToOuter())
        {
            (Panel panel, PanelSplitter bar) = slots[id];
            PanelPlace place = layout[id];

            panel.Dock = place.AsSide switch { PanelSide.Right => DockStyle.Right, PanelSide.Top => DockStyle.Top, PanelSide.Bottom => DockStyle.Bottom, _ => DockStyle.Left };

            if (place.Sideways)
                panel.Width = Math.Max(Scaled(260), Math.Min(Scaled(place.Size), Math.Max(Scaled(260), ClientSize.Width * 32 / 100)));   // never more than a third of the window
            else
                panel.Height = Math.Max(Scaled(120), Math.Min(Scaled(place.Size), Math.Max(Scaled(140), ClientSize.Height * 42 / 100)));

            bar.Side = place.AsSide;
            bar.Min = place.Sideways ? Scaled(260) : Scaled(120);   // narrower than this the tabs and rows do not fit
            bar.Thickness = 5 + Math.Max(0, settings.EditorLook.PanelGap);
            panel.Visible = bar.Visible = place.Shown;

            Controls.SetChildIndex(bar, index++);
            Controls.SetChildIndex(panel, index++);
        }

        Controls.SetChildIndex(progress, index++);
        Controls.SetChildIndex(header, index);

        if (dragNote is { Visible: true })
            dragNote.BringToFront();

        ResumeLayout(true);
        Invalidate(true);

        // The details are only built again when their width changed (moving the timeline or swapping sides keeps it).
        if (IsHandleCreated && right.Width != shownDetailsWidth)
        {
            shownDetailsWidth = right.Width;
            ShowDetails();
        }
    }

    // ---------------------------------------------------------------- Alt + drag a panel to another edge

    private Label? dragNote;

    /// <summary>A short line over the window that says what the drag does (null takes it away).</summary>
    private void ShowDragNote(string? text)
    {
        if (IsDisposed)
            return;

        if (text == null)
        {
            if (dragNote != null)
                dragNote.Visible = false;

            return;
        }

        dragNote ??= new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Visible = false };

        if (dragNote.Parent == null)
            Controls.Add(dragNote);

        dragNote.Font = MenuSkin.Font(10f, FontStyle.Bold);
        dragNote.BackColor = MenuSkin.Accent;
        dragNote.ForeColor = MenuSkin.Back;
        dragNote.Text = text;

        Size size = TextRenderer.MeasureText(text, dragNote.Font);
        dragNote.Size = new Size(size.Width + Scaled(40), size.Height + Scaled(18));
        dragNote.Location = new Point((ClientSize.Width - dragNote.Width) / 2, ClientSize.Height - dragNote.Height - Scaled(70));
        dragNote.Visible = true;
        dragNote.BringToFront();
    }

    // Hold Alt and drag a panel (anywhere on it) toward an edge of the window: the window rearranges live as the mouse
    // crosses to another edge (each change cross-fades), and letting go keeps it. Esc puts everything back.
    private sealed class PanelDrag : IMessageFilter
    {
        private const int WM_LBUTTONDOWN = 0x0201, WM_MOUSEMOVE = 0x0200, WM_LBUTTONUP = 0x0202, WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105, VK_MENU = 0x12;

        // The mouse must be this much (of the window's size) nearer another edge before the panel jumps there.
        private const double Hysteresis = 0.05;

        private readonly VideoEditorForm form;
        private string? dragging;
        private string zone = "";
        private EditorLayout? original;

        public PanelDrag(VideoEditorForm form) => this.form = form;

        public bool PreFilterMessage(ref Message m)
        {
            if (form.IsDisposed || !form.Visible)
                return false;

            switch (m.Msg)
            {
                case WM_LBUTTONDOWN when (Control.ModifierKeys & Keys.Alt) != 0 && form.Mode != EditorWindowMode.Fullscreen && Form.ActiveForm == form:
                    return Begin();

                // Alt held: say what it does (it goes when Alt is let go, or the drag ends).
                case WM_SYSKEYDOWN when (int)m.WParam == VK_MENU && dragging == null && form.Mode != EditorWindowMode.Fullscreen && Form.ActiveForm == form:
                    form.ShowDragNote("Alt + drag a panel to relocate it");
                    return false;

                case WM_SYSKEYUP when (int)m.WParam == VK_MENU && dragging == null:
                    form.ShowDragNote(null);
                    return false;

                case WM_MOUSEMOVE when dragging != null:
                    Track();
                    return true;

                case WM_LBUTTONUP when dragging != null:
                    Finish(apply: true);
                    return true;

                case WM_KEYDOWN when dragging != null && (Keys)(int)m.WParam == Keys.Escape:
                    Finish(apply: false);
                    return true;
            }

            return false;
        }

        private bool Begin()
        {
            Point at = Cursor.Position;

            foreach ((string id, (Panel panel, PanelSplitter _)) in form.slots)
            {
                if (panel.Visible && panel.RectangleToScreen(panel.ClientRectangle).Contains(at))
                {
                    dragging = id;
                    original = EditorLayout.Parse(form.layout.ToJson(), form.settings);
                    zone = original[id].Side;
                    form.Cursor = Cursors.SizeAll;
                    form.ShowDragNote("Drag to relocate  -  let go to keep  -  Esc to cancel");
                    return true;
                }
            }

            return false;
        }

        // The window's edge nearest to the mouse. The panel is moved there at once (the window shows the result live).
        private void Track()
        {
            if (dragging == null || original == null)
                return;

            Rectangle area = form.RectangleToScreen(form.ClientRectangle);
            Point at = Cursor.Position;
            double fx = (at.X - area.X) / (double)Math.Max(1, area.Width), fy = (at.Y - area.Y) / (double)Math.Max(1, area.Height);

            double Distance(string side) => side switch { "left" => fx, "right" => 1 - fx, "top" => fy, _ => 1 - fy };

            string next = zone;

            foreach (string side in EditorLayout.Sides)
            {
                if (Distance(side) < Distance(next) - Hysteresis)
                    next = side;
            }

            if (next != zone)
            {
                zone = next;

                // Always built from the layout as it was when the drag began, so dragging back puts everything as it was.
                EditorLayout trial = EditorLayout.Parse(original.ToJson(), form.settings);

                if (next != original[dragging].Side)
                    trial.Move(dragging, next);

                form.ShowLayout(trial, animate: true);
            }

        }

        private void Finish(bool apply)
        {
            string? id = dragging;
            EditorLayout? before = original;

            dragging = null;
            original = null;
            zone = "";
            form.Cursor = Cursors.Default;
            form.ShowDragNote(null);

            if (id == null || before == null)
                return;

            if (apply)
                form.SaveLayout();
            else
                form.ShowLayout(before, animate: true);
        }
    }

    // ---------------------------------------------------------------- Smooth change of arrangement

    private FadeGhost? layoutGhost;
    private System.Windows.Forms.Timer? layoutFade;
    private readonly System.Diagnostics.Stopwatch layoutClock = new();
    private int layoutFadeMs;

    // A moment for the new arrangement to paint under the picture of the old one before the picture starts to fade.
    private const int LayoutHoldMs = 40;

    /// <summary>
    /// Put the panels as the given layout says. With animate, the old arrangement is photographed first and faded out
    /// over the new one (a cross-fade), at the menu's animation speed; "no animation" there makes it instant.
    /// Nothing is saved here.
    /// </summary>
    private void ShowLayout(EditorLayout next, bool animate)
    {
        FadeGhost? old = null;

        if (animate && Theme.AnimationScale < 30 && IsHandleCreated && Visible && WindowState != FormWindowState.Minimized)
            old = FadeGhost.TryFromScreen(Bounds);   // taken with the previous fade (if any) still on top: no jump

        layout = next;
        ApplyLayout();

        if (old == null)
        {
            StopLayoutFade();
            return;
        }

        Update();

        layoutGhost?.Dispose();
        layoutGhost = old;
        layoutFadeMs = (int)Math.Clamp(150 / Math.Max(0.2, Theme.AnimationScale), 140, 360);
        layoutClock.Restart();

        layoutFade ??= NewLayoutFade();
        layoutFade.Start();
    }

    private System.Windows.Forms.Timer NewLayoutFade()
    {
        System.Windows.Forms.Timer timer = new() { Interval = 8 };

        timer.Tick += (_, _) =>
        {
            double t = Math.Clamp((layoutClock.ElapsedMilliseconds - LayoutHoldMs) / (double)layoutFadeMs, 0, 1);
            double eased = t * t * (3 - 2 * t);

            layoutGhost?.SetAlpha((byte)Math.Round(255 * (1 - eased)));

            if (t >= 1)
                StopLayoutFade();
        };

        return timer;
    }

    private void StopLayoutFade()
    {
        layoutFade?.Stop();
        layoutGhost?.Dispose();
        layoutGhost = null;
    }

    private PanelDrag? panelDrag;

    // The drag is on while the editor is open.
    private void StartPanelDrag()
    {
        panelDrag = new PanelDrag(this);
        Application.AddMessageFilter(panelDrag);
    }

    private void StopPanelDrag()
    {
        if (panelDrag != null)
            Application.RemoveMessageFilter(panelDrag);

        panelDrag = null;
        StopLayoutFade();
        layoutFade?.Dispose();
        layoutFade = null;
    }

    /// <summary>The layout was changed from outside (the Style window): take it, remember it, show it.</summary>
    public void UseLayout(EditorLayout changed)
    {
        ShowLayout(changed, animate: true);
        SaveLayout();
        view.FitAll();
    }
}
