namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - TRIM
// Cut a clip shorter without splitting it:
//   Trim...   (button, right-click menu)   a window with the clip's whole length: pick where it starts and ends,
//                                          with the first and last picture shown; it can also be widened again
//   Q / W     trim the start / the end of the clip to the playhead (the part before / after the playhead is cut off)
// A trimmed clip keeps all of its source: the Trim window (or dragging its edge) brings the cut part back.
// ======================================================

internal sealed partial class VideoEditorForm
{
    // The clip to trim: the selected one, else the clip under the playhead, else the first main video.
    private EditItem? TrimTarget()
    {
        if (view.Selected is { IsMedia: true } selected && project.LaneOf(selected) >= 0)
            return selected;

        EditItem? here = ItemAtPlayhead();

        if (here is { IsMedia: true })
            return here;

        return project.Main.Items.FirstOrDefault(i => i.Kind == ItemKind.Video);
    }

    private void TrimToPlayhead(bool cutStart)
    {
        EditItem? item = TrimTarget();

        if (item == null)
        {
            SetStatus("Select a clip to trim (or put the playhead on it)");
            return;
        }

        double at = view.Position;

        if (at <= item.Start + 0.05 || at >= item.End - 0.05)
        {
            SetStatus("Move the playhead inside the clip, then trim its " + (cutStart ? "start" : "end"));
            return;
        }

        // Timeline seconds into the clip -> seconds of the source.
        double source = item.Reverse ? item.Out - (at - item.Start) * item.Speed : item.In + (at - item.Start) * item.Speed;

        if (item.Reverse)
        {
            // Played backwards the start of the clip is the end of the source.
            if (cutStart) project.TrimEnd(item, source);
            else project.TrimStart(item, source);
        }
        else if (cutStart)
        {
            project.TrimStart(item, source);
        }
        else
        {
            project.TrimEnd(item, source);
        }

        SelectItem(item);

        if (cutStart && project.LaneOf(item) == 0)
            GoTo(item.Start);

        SetStatus(cutStart ? "Start trimmed to the playhead (drag the edge or use Trim... to bring it back)" : "End trimmed to the playhead");
    }

    private void TrimClicked()
    {
        EditItem? item = TrimTarget();

        if (item?.Info == null || item.Info.Duration <= 0.2)
        {
            SetStatus("Select a video or sound clip to trim");
            return;
        }

        if (playing)
            TogglePlay();

        using TrimWindow dialog = new(ffmpeg, item);

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        double from = dialog.From, to = dialog.To;
        project.Edit(item, i =>
        {
            i.In = from;
            i.Out = to;
        });

        SelectItem(item);
        SetStatus($"Trimmed: {Clock.Format(item.Length)} kept");
    }

    // ---------------------------------------------------------------- the Trim window

    private sealed class TrimWindow : MenuWindow
    {
        private readonly string ffmpeg;
        private readonly EditItem item;
        private readonly double total;
        private readonly FlatSlider startSlider = new(), endSlider = new();
        private readonly PictureBox startPicture = new(), endPicture = new();
        private readonly Label startLabel = new(), endLabel = new(), summary = new();
        private readonly LatestWins pictures;
        private bool setting;

        public double From { get; private set; }
        public double To { get; private set; }

        public TrimWindow(string ffmpeg, EditItem item) : base("Trim: " + item.Name, new Size(560, item.Kind == ItemKind.Video ? 440 : 280))
        {
            this.ffmpeg = ffmpeg;
            this.item = item;
            pictures = new LatestWins(ShowPictures);
            total = item.Info!.Duration;
            From = Math.Clamp(item.In, 0, total);
            To = Math.Clamp(item.Out, From + 0.1, total);


            int top = 14;

            if (item.Kind == ItemKind.Video)
            {
                foreach ((PictureBox box, int x) in new[] { (startPicture, 16), (endPicture, 288) })
                {
                    box.SetBounds(x, top, 256, 144);
                    box.SizeMode = PictureBoxSizeMode.Zoom;
                    box.BackColor = Color.Black;
                    Body.Controls.Add(box);
                }

                top += 152;
            }

            foreach ((Label label, string caption, int x) in new[] { (startLabel, "Starts", 16), (endLabel, "Ends", 288) })
            {
                label.SetBounds(x, top, 256, 22);
                label.Font = MenuSkin.Font(9f, FontStyle.Bold);
                label.ForeColor = MenuSkin.Accent;
                label.Tag = caption;
                Body.Controls.Add(label);
            }

            top += 30;

            Configure(startSlider, top, 16, 524);
            top += 40;
            Configure(endSlider, top, 16, 524);
            top += 44;

            summary.SetBounds(16, top, 528, 44);
            summary.ForeColor = MenuSkin.Strong;
            Body.Controls.Add(summary);

            Footer(new[] { Primary("Trim", Accept), Secondary("Cancel", () => DialogResult = DialogResult.Cancel), Secondary("Whole clip", () => Move(0, total)) }, rightToLeft: true);

            startSlider.ValueChanged += (_, _) => Changed(true);
            endSlider.ValueChanged += (_, _) => Changed(false);
            Move(From, To);
        }

        private void Configure(FlatSlider s, int y, int x, int width)
        {
            s.SetBounds(x, y, width, 30);
            s.Minimum = 0;
            s.Maximum = Math.Max(1, (int)Math.Floor(total * 10));
            s.BackColor = MenuSkin.Back;
            s.ForeColor = MenuSkin.Text;
            s.AccentColor = MenuSkin.Accent;
            s.Format = v => Clock.Format(v / 10.0);
            Body.Controls.Add(s);
        }

        // Set both ends (a null end keeps the other one).
        private void Move(double from, double? to)
        {
            setting = true;
            From = Math.Clamp(from, 0, total - 0.1);
            To = Math.Clamp(to ?? To, From + 0.1, total);
            startSlider.Value = (int)Math.Round(From * 10);
            endSlider.Value = (int)Math.Round(To * 10);
            setting = false;
            Refresh_();
        }

        private void Changed(bool start)
        {
            if (setting)
                return;

            if (start)
            {
                From = Math.Min(startSlider.Value / 10.0, To - 0.1);
                From = Math.Max(0, From);
            }
            else
            {
                To = Math.Max(endSlider.Value / 10.0, From + 0.1);
                To = Math.Min(total, To);
            }

            Refresh_();
        }

        private void Refresh_()
        {
            startLabel.Text = "Starts at " + Clock.Format(From);
            endLabel.Text = "Ends at " + Clock.Format(To);
            double kept = To - From;
            double plays = kept / Math.Max(0.05, item.Speed);
            summary.Text = $"Keeps {Clock.Format(kept)} of {Clock.Format(total)}" +
                           (Math.Abs(item.Speed - 1) > 0.001 ? $", which plays for {Clock.Format(plays)} at {item.Speed:0.##}x" : "") +
                           $".  Cut off: {Clock.Format(From)} at the start, {Clock.Format(total - To)} at the end.";

            if (!IsHandleCreated)
                return;

            if (item.Kind == ItemKind.Video)
                pictures.Request(); // the two pictures follow the sliders while they move
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            if (item.Kind == ItemKind.Video)
                pictures.Request();
        }

        // The first and the last picture of what is kept.
        private async Task ShowPictures(CancellationToken token)
        {
            double from = From, to = To;

            try
            {
                Bitmap? a = await VideoOps.FrameAsync(ffmpeg, item.Path, from, 256, token);
                Bitmap? b = await VideoOps.FrameAsync(ffmpeg, item.Path, Math.Max(from, to - 0.1), 256, token);

                if (IsDisposed || token.IsCancellationRequested)
                {
                    a?.Dispose();
                    b?.Dispose();
                    return;
                }

                startPicture.Image?.Dispose();
                endPicture.Image?.Dispose();
                startPicture.Image = a;
                endPicture.Image = b;
            }
            catch
            {
                // A picture that cannot be made stays as it was.
            }
        }

        private void Accept()
        {
            DialogResult = DialogResult.OK;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            pictures.Stop();
            startPicture.Image?.Dispose();
            endPicture.Image?.Dispose();
            base.OnFormClosed(e);
        }
    }
}
