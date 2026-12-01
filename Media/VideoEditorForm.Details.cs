namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - THE DETAILS PANEL (right)
// What the selected item can be changed by, in tabs like CapCut's: Video, Audio, Speed, Animation, Adjust
// (Text, Basic for text and stickers). Nothing selected: the project (picture shape and background).
// Sliders change the item while you drag and count as one step for undo.
// ======================================================

internal sealed partial class VideoEditorForm
{
    private readonly TabStrip detailsTabs = new();
    private readonly SkinPanel detailsBody = new() { AutoScroll = true };
    private string detailsTab = "";
    private string[] detailsTabNames = Array.Empty<string>();
    private bool editing;
    private bool sliding;

    private static readonly (string Name, string Hex)[] Colours =
    {
        ("White", "#FFFFFF"), ("Yellow", "#FFE600"), ("Black", "#000000"), ("Red", "#E53935"), ("Green", "#2ECC40"),
        ("Blue", "#2979FF"), ("Pink", "#FF4FA3"), ("Orange", "#FF9800"), ("Cyan", "#00E5FF"), ("Purple", "#9C27B0")
    };

    private void BuildDetailsPanel()
    {
        right.Dock = DockStyle.Right;
        right.Width = 340;

        detailsTabs.Dock = DockStyle.Top;
        detailsTabs.SelectedChanged += index =>
        {
            if (index >= 0 && index < detailsTabNames.Length)
            {
                detailsTab = detailsTabNames[index];
                ShowDetails();
            }
        };

        detailsBody.Dock = DockStyle.Fill;
        detailsBody.Padding = new Padding(12, 6, 4, 6);
        detailsBody.MouseWheel += (_, e) => detailsBody.AutoScrollPosition = new Point(0, -detailsBody.AutoScrollPosition.Y - e.Delta);

        right.Controls.Add(detailsBody);
        right.Controls.Add(detailsTabs);
    }

    private static string[] TabsFor(EditItem? item) => item?.Kind switch
    {
        ItemKind.Video => new[] { "Video", "Audio", "Speed", "Animation", "Adjust" },
        ItemKind.Image => new[] { "Video", "Animation", "Adjust" },
        ItemKind.Text => new[] { "Text", "Basic", "Animation" },
        ItemKind.Sticker => new[] { "Basic", "Animation" },
        ItemKind.Audio => new[] { "Audio", "Speed" },
        _ => new[] { "Project" }
    };

    private bool detailsHeld;   // a zoom change builds the details once, at its end (not after every step of it)

    private void ShowDetails()
    {
        if (IsDisposed || detailsHeld)
            return;

        MarkPictureStale();

        EditItem? item = view.Selected != null && project.LaneOf(view.Selected) >= 0 ? view.Selected : null;
        string[] tabs = TabsFor(item);

        if (!tabs.Contains(detailsTab))
            detailsTab = tabs[0];

        detailsTabNames = tabs;
        detailsTabs.SetTabs(tabs, Array.IndexOf(tabs, detailsTab));

        detailsBody.SuspendLayout();

        foreach (Control old in detailsBody.Controls.Cast<Control>().ToList())
        {
            detailsBody.Controls.Remove(old);
            old.Dispose();
        }

        TableLayoutPanel table = new() { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, Padding = new Padding(0, 0, 8, 0) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, (int)(86 * Math.Max(1f, MenuSkin.TextPercent / 100f))));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        void Add(Control control, string? label = null, int height = 28)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, MenuSkin.Scale(height)));
            control.Dock = DockStyle.Fill;

            if (label != null)
            {
                table.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, table.RowCount);
                control.Margin = new Padding(0, 2, 0, 2);
                table.Controls.Add(control, 1, table.RowCount++);
            }
            else
            {
                control.Margin = new Padding(0, 2, 0, 2);
                table.Controls.Add(control, 0, table.RowCount);
                table.SetColumnSpan(control, 2);
                table.RowCount++;
            }
        }

        void Head(string text)
        {
            Add(new Label { Text = text, TextAlign = ContentAlignment.BottomLeft, Font = MenuSkin.Font(8.5f, FontStyle.Bold), ForeColor = MenuSkin.Accent }, null, 26);
        }

        // A grey note whose row is as tall as its wrapped text needs (a fixed height cut the last lines off in a narrow panel).
        void Note(string text)
        {
            int room = Math.Max(120, right.Width - 12 - 4 - 8 - 22);
            int needed = TextRenderer.MeasureText(text, detailsBody.Font, new Size(room, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + 10;
            float scale = Math.Max(0.1f, MenuSkin.Scale(100) / 100f);
            Add(new Label { Text = text, AutoSize = false, ForeColor = Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.7f) }, null, (int)Math.Ceiling(needed / scale));
        }

        // Buttons side by side, wrapping onto more lines (and a taller row) when the panel is narrow.
        void ButtonRow(params (string Text, Action Click)[] buttons)
        {
            FlowLayoutPanel row = new() { WrapContents = true };
            int room = Math.Max(120, right.Width - 12 - 4 - 8 - 22);
            int lineWidth = 0, lines = 1;

            foreach ((string text, Action click) in buttons)
            {
                MenuButton b = Flat(text, (_, _) => click());
                row.Controls.Add(b);
                int width = b.GetPreferredSize(Size.Empty).Width + b.Margin.Horizontal;

                if (lineWidth > 0 && lineWidth + width > room)
                {
                    lines++;
                    lineWidth = 0;
                }

                lineWidth += width;
            }

            Add(row, null, lines * 30 + 4);
        }

        FlatSlider Slider(string label, int min, int max, int value, Action<EditItem, int> apply, Func<int, string>? format = null, int step = 1)
        {
            FlatSlider s = new()
            {
                Minimum = min, Maximum = max, Value = value, Step = step, Format = format ?? (v => v.ToString()),
                BackColor = EditorBackdrop.Glass ? Color.Transparent : MenuSkin.Back, ForeColor = MenuSkin.Text, AccentColor = MenuSkin.Accent
            };

            s.ValueChanged += (_, _) => Live(item!, i => apply(i, s.Value));
            s.Committed += (_, _) => EndLive();
            Add(s, label, 30);
            return s;
        }

        void Toggles(params (string Text, bool On, Action<EditItem, bool> Set)[] options)
        {
            FlowLayoutPanel row = new() { WrapContents = true };

            // Buttons wrap onto more lines when the panel is narrow: the row is as tall as the lines it needs.
            int room = Math.Max(120, right.Width - 12 - 4 - 8 - 22);
            int lineWidth = 0, lines = 1;

            foreach ((string text, bool on, Action<EditItem, bool> set) in options)
            {
                MenuButton b = Flat(text, (_, _) => project.Edit(item!, i => set(i, !on)));
                b.AutoGlyph = false;
                b.Glyph = "";
                b.Tag = on ? "active" : null;
                ColourButton(b);
                row.Controls.Add(b);

                int width = b.GetPreferredSize(Size.Empty).Width + b.Margin.Horizontal;

                if (lineWidth > 0 && lineWidth + width > room)
                {
                    lines++;
                    lineWidth = 0;
                }

                lineWidth += width;
            }

            Add(row, null, lines * 30 + 4);
        }

        void DropRow(string label, IEnumerable<string> names, int selected, Action<int> chosen)
        {
            ThemedDropDown drop = Drop(names, selected);
            drop.SelectedIndexChanged += (_, _) => chosen(drop.SelectedIndex);
            Add(drop, label, 28);
        }

        void ColourRow(string label, string current, Action<EditItem, string> set)
        {
            List<string> names = Colours.Select(c => c.Name).ToList();
            int index = Array.FindIndex(Colours, c => c.Hex.Equals(current, StringComparison.OrdinalIgnoreCase));
            names.Add(index < 0 ? "Custom" : "Custom...");
            ThemedDropDown drop = Drop(names, index < 0 ? names.Count - 1 : index);

            drop.SelectedIndexChanged += (_, _) =>
            {
                if (drop.SelectedIndex < Colours.Length)
                {
                    string hex = Colours[drop.SelectedIndex].Hex;
                    project.Edit(item!, i => set(i, hex));
                    return;
                }

                using ColorDialog dialog = new() { FullOpen = true };

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    string hex = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
                    project.Edit(item!, i => set(i, hex));
                }
            };

            Add(drop, label, 28);
        }

        switch (detailsTab)
        {
            case "Project":
                Head("PICTURE");
                DropRow("Shape", EditorCatalog.Shapes.Select(s => s.Name),
                    Math.Max(0, Array.FindIndex(EditorCatalog.Shapes, s => s.W == project.AspectW && s.H == project.AspectH)),
                    index => project.SetCanvas(EditorCatalog.Shapes[index].W, EditorCatalog.Shapes[index].H));
                DropRow("Behind", new[] { "Blurred picture", "Plain colour" }, project.BlurBackground ? 0 : 1, index =>
                {
                    project.Remember();
                    project.BlurBackground = index == 0;
                    SchedulePreview();
                });

                Add(new Label
                {
                    Text = "Select something on the timeline to change it here: speed, volume, colour, animation, text.\n\n" +
                           "The picture shows the exact result while the playhead is still; the export gives the same.",
                    ForeColor = Color.FromArgb(170, MenuSkin.Text)
                }, null, 120);
                break;

            case "Video":
            case "Basic":
                Head("POSITION AND SIZE");
                Slider("Scale", 10, 400, item!.Scale, (i, v) => i.Scale = v, v => v + "%", 5);
                Slider("Position X", -100, 100, item.PosX, (i, v) => i.PosX = v);
                Slider("Position Y", -100, 100, item.PosY, (i, v) => i.PosY = v);

                if (item.Kind != ItemKind.Text)
                    Slider("Rotation", -180, 180, item.Rotation, (i, v) => i.Rotation = v, v => v + "°", 5);

                Slider("Opacity", 0, 100, item.Opacity, (i, v) => i.Opacity = v, v => v + "%");

                if (item.Kind == ItemKind.Sticker)
                    ColourRow("Colour", item.TextColor, (i, hex) => i.TextColor = hex);

                if (item.Kind != ItemKind.Text)
                {
                    Toggles(("Flip left / right", item.FlipHorizontal, (i, on) => i.FlipHorizontal = on),
                        ("Flip up / down", item.FlipVertical, (i, on) => i.FlipVertical = on));
                }

                if (item.Kind == ItemKind.Video)
                    Toggles(("Play backwards", item.Reverse, (i, on) => i.Reverse = on), ("Steady the shake", item.Stabilize, (i, on) => i.Stabilize = on));

                if (item.Kind is ItemKind.Video or ItemKind.Image)
                {
                    Head("GREEN SCREEN");
                    Toggles(("Remove a colour (chroma key)", item.ChromaKey, (i, on) => i.ChromaKey = on));

                    if (item.ChromaKey)
                    {
                        ColourRow("Colour", item.KeyColor, (i, hex) => i.KeyColor = hex);
                        Slider("Strength", 1, 100, item.KeySimilarity, (i, v) => i.KeySimilarity = v);
                    }
                }

                break;

            case "Audio":
                Head("SOUND");

                if (item!.Kind == ItemKind.Video && item.Info is { HasAudio: false })
                    Add(new Label { Text = "This clip has no sound.", ForeColor = Color.FromArgb(170, MenuSkin.Text) }, null, 30);

                Slider("Volume", 0, 200, item.Volume, (i, v) => i.Volume = v, v => v + "%", 5);
                Slider("Fade in", 0, 50, (int)Math.Round(item.FadeIn * 10), (i, v) => i.FadeIn = v / 10.0, v => (v / 10.0).ToString("0.0") + " s");
                Slider("Fade out", 0, 50, (int)Math.Round(item.FadeOut * 10), (i, v) => i.FadeOut = v / 10.0, v => (v / 10.0).ToString("0.0") + " s");

                if (HasSound(item))
                {
                    Head("LOUDER / QUIETER PARTS");
                    Note("Add a part at the playhead, then set where it starts and ends and how loud it is (shown as a bar on the clip). The preview plays the loudest part at full and the rest lower; the export has the real levels.");
                    ButtonRow(("Louder part", () => AddVolumePart(item, 150)), ("Quieter part", () => AddVolumePart(item, 40)));

                    int partTenths = Math.Max(1, (int)Math.Floor(item.Length * 10));

                    for (int k = 0; k < item.Segments.Count; k++)
                    {
                        int slot = k;
                        VolumeSegment part = item.Segments[k];

                        FlowLayoutPanel head = new() { WrapContents = false };
                        head.Controls.Add(new Label { Text = $"Part {k + 1}  ({(part.Percent >= 100 ? "louder" : "quieter")})", AutoSize = true, Margin = new Padding(0, 6, 14, 0), ForeColor = MenuSkin.Accent });
                        head.Controls.Add(Flat("Remove", (_, _) => project.Edit(item, i => { if (slot < i.Segments.Count) i.Segments.RemoveAt(slot); })));
                        Add(head, null, 32);

                        Slider("From", 0, partTenths, (int)Math.Round(Math.Min(part.From, item.Length) * 10),
                            (i, v) => { if (slot < i.Segments.Count) { i.Segments[slot].From = v / 10.0; i.Segments[slot].To = Math.Max(i.Segments[slot].To, v / 10.0 + 0.1); } }, v => (v / 10.0).ToString("0.0") + " s");
                        Slider("To", 1, partTenths, (int)Math.Round(Math.Min(part.To, item.Length) * 10),
                            (i, v) => { if (slot < i.Segments.Count) i.Segments[slot].To = Math.Max(v / 10.0, i.Segments[slot].From + 0.1); }, v => (v / 10.0).ToString("0.0") + " s");
                        Slider("Volume", 0, 400, part.Percent, (i, v) => { if (slot < i.Segments.Count) i.Segments[slot].Percent = v; }, v => v + "%", 5);
                    }
                }

                break;

            case "Speed":
                Head("SPEED");
                Slider("Speed", 25, 400, (int)Math.Round(item!.Speed * 100), (i, v) => i.Speed = v / 100.0, v => (v / 100.0).ToString("0.##") + "x", 5);
                Toggles(("Play backwards", item.Reverse, (i, on) => i.Reverse = on));
                break;

            case "Animation":
                Head("ANIMATION");
                DropRow("Comes in", new[] { "None" }.Concat(EditorCatalog.AnimationsIn.Select(a => a.Name)),
                    Array.FindIndex(EditorCatalog.AnimationsIn, a => a.Id == item!.AnimIn) + 1,
                    index => project.Edit(item!, i => i.AnimIn = index <= 0 ? "" : EditorCatalog.AnimationsIn[index - 1].Id));
                DropRow("Goes out", new[] { "None" }.Concat(EditorCatalog.AnimationsOut.Select(a => a.Name)),
                    Array.FindIndex(EditorCatalog.AnimationsOut, a => a.Id == item!.AnimOut) + 1,
                    index => project.Edit(item!, i => i.AnimOut = index <= 0 ? "" : EditorCatalog.AnimationsOut[index - 1].Id));

                int at = project.Main.Items.IndexOf(item!);

                if (at >= 0 && at < project.Main.Items.Count - 1)
                {
                    Head("TRANSITION TO THE NEXT CLIP");
                    DropRow("Style", new[] { "None" }.Concat(EditorCatalog.Transitions.Select(a => a.Name)),
                        Array.FindIndex(EditorCatalog.Transitions, a => a.Id == item.Transition) + 1,
                        index => project.Edit(item, i => i.Transition = index <= 0 ? "" : EditorCatalog.Transitions[index - 1].Id));

                    if (item.Transition.Length > 0)
                        Slider("Length", 1, 30, (int)Math.Round(item.TransitionLength * 10), (i, v) => i.TransitionLength = v / 10.0, v => (v / 10.0).ToString("0.0") + " s");
                }

                break;

            case "Adjust":
                Head("FILTER");
                DropRow("Look", new[] { "None" }.Concat(EditorCatalog.Filters.Select(f => f.Name)),
                    Array.FindIndex(EditorCatalog.Filters, f => f.Id == item!.Filter) + 1,
                    index => project.Edit(item!, i => i.Filter = index <= 0 ? "" : EditorCatalog.Filters[index - 1].Id));

                if (item!.Filter.Length > 0)
                    Slider("Strength", 0, 100, item.FilterAmount, (i, v) => i.FilterAmount = v, v => v + "%");

                Head("EFFECT");
                DropRow("Effect", new[] { "None" }.Concat(EditorCatalog.Effects.Select(f => f.Name)),
                    Array.FindIndex(EditorCatalog.Effects, f => f.Id == item.Effect) + 1,
                    index => project.Edit(item, i => i.Effect = index <= 0 ? "" : EditorCatalog.Effects[index - 1].Id));

                if (item.Effect.Length > 0)
                {
                    Slider("Amount", 0, 100, item.EffectAmount, (i, v) => i.EffectAmount = v, v => v + "%");

                    (double from, double to) = item.EffectSpan();
                    int tenths = Math.Max(1, (int)Math.Floor(item.Length * 10));
                    Slider("Starts", 0, tenths, (int)Math.Round(from * 10), (i, v) => { i.EffectFrom = v / 10.0; i.EffectTo = Math.Max(i.EffectTo, v / 10.0 + 0.1); }, v => (v / 10.0).ToString("0.0") + " s");
                    Slider("Ends", 1, tenths, (int)Math.Round(to * 10), (i, v) => i.EffectTo = Math.Max(v / 10.0, i.EffectFrom + 0.1), v => (v / 10.0).ToString("0.0") + " s");
                }

                if (item.Kind == ItemKind.Video)
                {
                    Head("KEEP QUALITY (COMPRESS)");
                    DropRow("Keep sharp", new[] { "Off", "High", "Very high", "Near lossless" }, item.KeepQuality,
                        index => project.Edit(item, i => i.KeepQuality = index));

                    if (item.KeepQuality > 0)
                    {
                        (double kFrom, double kTo) = item.KeepSpan();
                        int kTenths = Math.Max(1, (int)Math.Floor(item.Length * 10));
                        Slider("From", 0, kTenths, (int)Math.Round(kFrom * 10), (i, v) => { i.KeepFrom = v / 10.0; i.KeepTo = Math.Max(i.KeepTo, v / 10.0 + 0.1); }, v => (v / 10.0).ToString("0.0") + " s");
                        Slider("To", 1, kTenths, (int)Math.Round(kTo * 10), (i, v) => i.KeepTo = Math.Max(v / 10.0, i.KeepFrom + 0.1), v => (v / 10.0).ToString("0.0") + " s");
                        Note("Compress keeps this stretch sharp (green line on the clip). It makes the file bigger.");
                    }
                }

                Head("COLOUR");
                Slider("Brightness", -100, 100, item.Brightness, (i, v) => i.Brightness = v);
                Slider("Contrast", 0, 200, item.Contrast, (i, v) => i.Contrast = v);
                Slider("Saturation", 0, 200, item.Saturation, (i, v) => i.Saturation = v);
                Slider("Temperature", -100, 100, item.Temperature, (i, v) => i.Temperature = v);
                Head("DETAIL");
                Slider("Sharpness", 0, 100, item.Sharpness, (i, v) => i.Sharpness = v);
                Slider("Vignette", 0, 100, item.Vignette, (i, v) => i.Vignette = v);
                Slider("Blur", 0, 100, item.Blur, (i, v) => i.Blur = v);

                FlowLayoutPanel reset = new() { Height = 36 };
                reset.Controls.Add(Flat("Reset all", (_, _) => project.Edit(item, i =>
                {
                    i.Filter = ""; i.Effect = ""; i.Brightness = 0; i.Contrast = 100; i.Saturation = 100; i.Temperature = 0;
                    i.Sharpness = 0; i.Vignette = 0; i.Blur = 0; i.FilterAmount = 100; i.EffectAmount = 50;
                }), height: 26));
                Add(reset, null, 38);
                break;

            case "Text":
                Head("TEXT");
                TextBox box = new()
                {
                    Multiline = true,
                    AcceptsReturn = true,
                    BorderStyle = BorderStyle.FixedSingle,
                    Text = item!.Text.Replace("\n", Environment.NewLine),
                    BackColor = Theme.Mix(MenuSkin.Back, Color.Black, 0.2f),
                    ForeColor = MenuSkin.Strong,
                    Font = MenuSkin.Font(10f),
                    ScrollBars = ScrollBars.Vertical
                };

                // The words are applied when you click away (so a long caption is one step for undo).
                box.Leave += (_, _) =>
                {
                    string now = box.Text.Replace("\r\n", "\n");

                    if (now != item.Text)
                        project.Edit(item, i => i.Text = now);
                };

                Add(box, null, 90);

                DropRow("Font", EditorCatalog.Fonts, Math.Max(0, Array.IndexOf(EditorCatalog.Fonts, item.Font)),
                    index => project.Edit(item, i => i.Font = EditorCatalog.Fonts[index]));
                Slider("Size", 2, 30, item.TextSize, (i, v) => i.TextSize = v, v => v + "%");
                ColourRow("Colour", item.TextColor, (i, hex) => i.TextColor = hex);
                Toggles(("Bold", item.Bold, (i, on) => i.Bold = on), ("Outline", item.Outline, (i, on) => i.Outline = on),
                    ("Shadow", item.Shadow, (i, on) => i.Shadow = on), ("Box", item.Box, (i, on) => i.Box = on));

                if (item.Box)
                    ColourRow("Box colour", item.BoxColor, (i, hex) => i.BoxColor = hex);

                break;
        }

        detailsBody.Controls.Add(table);
        detailsBody.ResumeLayout(true);

        // The wheel scrolls the panel wherever the pointer is on it (a panel only gets the wheel when it has focus).
        void Wheel(Control c)
        {
            if (c is not (TextBox or FlatSlider or ThemedDropDown))
                c.MouseWheel += (_, e) => detailsBody.AutoScrollPosition = new Point(0, -detailsBody.AutoScrollPosition.Y - e.Delta);

            foreach (Control k in c.Controls)
                Wheel(k);
        }

        Wheel(table);
    }

    // A slider changes the item while it moves: one undo step for the whole drag.
    private void Live(EditItem item, Action<EditItem> change)
    {
        if (!sliding)
        {
            project.Remember();
            sliding = true;
            editing = true;
        }

        project.Edit(item, change, remember: false);
        LiveFrame();
    }

    private void EndLive()
    {
        sliding = false;
        editing = false;
        UpdateTime();

        EndScrub(); // the picture, the signature and the small copies are brought up to date once
    }
}
