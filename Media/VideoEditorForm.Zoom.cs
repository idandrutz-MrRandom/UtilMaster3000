namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - EVERYTHING SCALES WITH THE WINDOW
// The editor is designed for a window of 1600 x 900. A bigger window (maximised on a big screen) shows everything bigger in
// proportion - text, rows, buttons, tiles, the timeline's lanes, the panels' widths and heights - and a smaller one smaller,
// so it never looks like a small interface lost in a big window. The Text size in Style multiplies on top of this.
// The size is looked at when a window change is over (not while an edge is being dragged), in steps of 5 %.
// All of it goes through MenuSkin.Scale / MenuSkin.Font; panel sizes are kept in design units (see PanelResized).
// ======================================================

internal sealed partial class VideoEditorForm
{
    private const double DesignWidth = 1600, DesignHeight = 900, ZoomMin = 0.85, ZoomMax = 1.8;

    private bool zooming, userResizing;

    private static int Scaled(int designPixels) => (int)Math.Round(designPixels * MenuSkin.Zoom);

    private double WantedZoom() =>
        Math.Round(Math.Clamp(Math.Min(ClientSize.Width / DesignWidth, ClientSize.Height / DesignHeight), ZoomMin, ZoomMax) * 20) / 20;

    /// <summary>Looks at the window's size and, when it asks for another zoom, scales everything to it.</summary>
    private void UpdateZoom()
    {
        if (zooming || userResizing || IsDisposed || !IsHandleCreated || WindowState == FormWindowState.Minimized)
            return;

        double wanted = WantedZoom();

        if (Math.Abs(wanted - MenuSkin.Zoom) < 0.001)
            return;

        zooming = true;

        try
        {
            MenuSkin.Zoom = wanted;
            detailsHeld = true;

            try
            {
                ApplyLayout();   // the panels' widths and heights
            }
            finally
            {
                detailsHeld = false;
            }

            ApplyLook();     // fonts and every fixed size, the tools and the details (built once, here)
            shownDetailsWidth = right.Width;
            ScaleHeader();
            view.FitAll();

            // Painted again once the new sizes have settled (not now: it would paint half-laid-out controls and leave black pieces).
            zoomRepaint ??= NewZoomRepaint();
            zoomRepaint.Stop();
            zoomRepaint.Start();
        }
        finally
        {
            zooming = false;
        }
    }

    private System.Windows.Forms.Timer? zoomRepaint;

    private System.Windows.Forms.Timer NewZoomRepaint()
    {
        System.Windows.Forms.Timer timer = new() { Interval = 80 };

        timer.Tick += (_, _) =>
        {
            timer.Stop();

            if (IsDisposed)
                return;

            Invalidate(true);
            Update();
        };

        return timer;
    }

    // The title bar's height and its window buttons.
    private void ScaleHeader()
    {
        titleRow.Height = HeaderHeight;
        header.Height = buttonsBelow ? 2 * HeaderHeight : HeaderHeight;   // (rounding in the font pass can leave it a pixel off)
        int button = Scaled(CaptionButton.ButtonWidth);

        foreach (Control c in titleRow.Controls)
        {
            if (c is FlowLayoutPanel flow && flow.Controls.OfType<CaptionButton>().Any())
            {
                flow.Width = 3 * button;

                foreach (CaptionButton b in flow.Controls.OfType<CaptionButton>())
                {
                    b.Height = HeaderHeight - 1;
                    b.Width = button;
                }
            }
        }

        ArrangeHeader();
    }

    protected override void OnResizeBegin(EventArgs e)
    {
        base.OnResizeBegin(e);
        userResizing = true;
    }
}
