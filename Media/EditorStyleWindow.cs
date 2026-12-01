using System.IO;
using System.Text.Json;

namespace UtilMaster3000;

// ======================================================
// EDITOR STYLE WINDOW
// Everything about the editor's look in one window, in the menu's own style: colours (each one can follow the menu or
// be your own), font and shape, a background picture / GIF / video, your own pictures for panels and buttons, and where
// the panels are. Every change shows in the editor at once and is remembered (settings.EditorLook).
// ======================================================

internal sealed class EditorStyleWindow : MenuWindow
{
    private static readonly (string Key, string Name)[] ColourRows =
    {
        ("back", "Window background"), ("bar", "Title bar"), ("row", "Highlighted row"), ("border", "Frame lines"),
        ("text", "Text"), ("accent", "Accent"),
        ("clipvideo", "Video clips"), ("clipimage", "Picture clips"), ("cliptext", "Text clips"), ("clipsticker", "Sticker clips"),
        ("clipaudio", "Sound clips"), ("effect", "Effect bar"), ("keep", "Keep-quality line"), ("louder", "Louder part"), ("quieter", "Quieter part"), ("playhead", "Playhead")
    };

    private static readonly string[] Fits = { "Fill", "Fit", "Stretch", "Original size", "Tile" };
    private static readonly string[] Aligns = { "Top left", "Top", "Top right", "Left", "Centre", "Right", "Bottom left", "Bottom", "Bottom right" };
    private static readonly string[] SideNames = { "Left", "Right", "Top", "Bottom", "Hidden" };

    private readonly VideoEditorForm editor;
    private readonly AppSettings settings;
    private readonly Action save;
    private readonly string ffmpeg;
    private readonly TabStrip tabs = new();
    private readonly Panel body = new() { AutoScroll = true };
    private readonly Label status = new();
    private readonly System.Windows.Forms.Timer apply = new() { Interval = 90 };
    private EditorLook Look => settings.EditorLook;

    public EditorStyleWindow(VideoEditorForm editor, AppSettings settings, Action save, string ffmpeg) : base("Editor style", new Size(540, 600), dialog: false)
    {
        this.editor = editor;
        this.settings = settings;
        this.save = save;
        this.ffmpeg = ffmpeg;

        MinimumSize = new Size(480, 420);
        Rectangle area = Screen.FromControl(editor).WorkingArea;
        ClientSize = new Size(540, Math.Min(680, area.Height - 120));
        Location = new Point(Math.Min(editor.Right - ClientSize.Width - 30, area.Right - Width), area.Top + 60);

        tabs.Dock = DockStyle.Top;
        tabs.Height = 32;
        tabs.SetTabs(new[] { "Presets", "Colours", "Text and shape", "Background", "Pictures", "Layout" });
        tabs.SelectedChanged += _ => ShowTab();

        status.Dock = DockStyle.Bottom;
        status.Height = 22;
        status.Padding = new Padding(14, 2, 0, 0);

        body.Dock = DockStyle.Fill;
        body.Padding = new Padding(8, 4, 8, 8);

        Controls.Add(body);
        Controls.Add(status);

        Footer(new[]
        {
            Secondary("Save this look...", () => SaveLook(null, EventArgs.Empty)),
            Secondary("Load a look...", () => LoadLook(null, EventArgs.Empty)),
            Secondary("Reset everything", () => ResetAll(null, EventArgs.Empty)),
            Secondary("Close", Close)
        });

        Controls.Add(tabs);

        apply.Tick += (_, _) =>
        {
            apply.Stop();
            save();
            editor.ApplyLook();
            Restyle();
        };

        Restyle();
        ShowTab();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        apply.Stop();
        base.OnFormClosed(e);
    }

    // The window wears the editor's look too (the base class sets colours and font; this adds the status line).
    protected override void Restyle()
    {
        base.Restyle();
        status.ForeColor = Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.7f);
    }

    // A change was made: show it in the editor soon (several quick changes make one update).
    private void Changed()
    {
        apply.Stop();
        apply.Start();
    }

    private void Say(string text) => status.Text = text;

    // ---------------------------------------------------------------- building blocks

    // The rows come from the shared RowBuilder (UI/MenuWindow.cs); this window only adds "a change was made".
    private RowBuilder rows = null!;

    private static MenuButton Button(string text, EventHandler click, bool primary = false)
    {
        MenuButton b = new() { Text = text, Height = 28, AutoSize = true, Margin = new Padding(0, 0, 6, 0), Primary = primary };
        b.Click += click;
        return b;
    }

    private void Begin()
    {
        body.SuspendLayout();

        foreach (Control old in body.Controls.Cast<Control>().ToList())
        {
            body.Controls.Remove(old);
            old.Dispose();
        }

        rows = new RowBuilder(body, 150, new Padding(4, 0, 8, 0));
    }

    private void End()
    {
        body.Controls.Add(rows.Table);
        body.ResumeLayout(true);
        body.AutoScrollPosition = Point.Empty;
    }

    private void Row(string label, Control control, int height = 34) => rows.Row(label, control, height);

    private void Wide(Control control, int height) => rows.Wide(control, height);

    private void Head(string text) => rows.Head(text);

    private void Hint(string text, int height = 52) => rows.Hint(text, height);

    private FlatSlider Slider(string label, int min, int max, int value, Action<int> set, Func<int, string>? format = null) =>
        rows.Slider(label, min, max, value, v =>
        {
            set(v);
            Changed();
        }, format);

    private ThemedDropDown Drop(string label, IEnumerable<string> items, int selected, Action<int> chosen) =>
        rows.Drop(label, items, selected, i =>
        {
            chosen(i);
            Changed();
        });

    // ---------------------------------------------------------------- tabs

    private void ShowTab()
    {
        switch (tabs.SelectedIndex)
        {
            case 0: PresetsTab(); break;
            case 1: ColoursTab(); break;
            case 2: ShapeTab(); break;
            case 3: BackgroundTab(); break;
            case 4: PicturesTab(); break;
            default: LayoutTab(); break;
        }
    }

    // The menu's themes as tiles: one click gives the editor that theme's colours (it can still be fine-tuned in Colours).
    private void PresetsTab()
    {
        Begin();
        Head("THEMES (THE SAME ONES AS THE MENU)");
        Hint("Click a theme to dress the editor in it. Fine-tune any colour in Colours afterwards, or press 'Follow the menu' to stop using your own colours.", 56);

        FlowLayoutPanel tiles = new() { WrapContents = true, AutoSize = true, Margin = new Padding(0) };
        string[] names = Theme.PresetNames.Where(n => n != Theme.CustomName).ToArray();

        PresetTile Add(string name, bool menu)
        {
            PresetTile tile = new(name, menu) { Margin = new Padding(0, 0, 6, 6), Selected = menu ? Look.Colours.Count == 0 : Look.IsTheme(name) };

            tile.Click += (_, _) =>
            {
                if (menu)
                    Look.Colours.Clear();
                else
                    Look.UseTheme(name);

                Changed();
                Say(menu ? "Following the menu's colours" : name + " applied");
                PresetsTab();
            };

            tiles.Controls.Add(tile);
            return tile;
        }

        Add("Menu's own", true);

        foreach (string name in names)
            Add(name, false);

        Wide(tiles, ((names.Length + 1 + 3) / 4) * 58 + 8);
        End();
    }

    private sealed class PresetTile : Control
    {
        private readonly string name;
        private readonly bool menu;
        private bool hover;

        public bool Selected { get; set; }

        public PresetTile(string name, bool menu)
        {
            this.name = name;
            this.menu = menu;
            Size = new Size(112, 52);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            // "Follow the menu" shows the menu's current colours.
            (Color back, Color accent, Color text) = menu ? (Theme.Background, Theme.Accent, Theme.Text) : Theme.Preview(name);
            Graphics g = e.Graphics;
            g.Clear(Parent?.BackColor ?? MenuSkin.Back);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            Rectangle r = new(1, 1, Width - 3, Height - 3);
            using System.Drawing.Drawing2D.GraphicsPath path = MenuSkin.Round(r, 6);
            using SolidBrush fill = new(back);
            g.FillPath(fill, path);

            using SolidBrush stripe = new(accent);
            g.FillRectangle(stripe, 10, Height - 14, Width - 20, 4);

            using Pen border = new(Selected ? MenuSkin.Strong : hover ? accent : Color.FromArgb(70, 128, 128, 128), Selected ? 2.5f : 1.2f);
            g.DrawPath(border, path);

            TextRenderer.DrawText(g, name, Font, new Rectangle(4, 6, Width - 8, 20), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    private void ColoursTab()
    {
        Begin();
        Hint("Pick your own colour for any part, or leave it on 'menu' to follow the menu theme (change that in the menu Style).", 60);

        foreach ((string key, string name) in ColourRows)
        {
            if (key == "clipvideo")
                Head("TIMELINE");
            else if (key == "back")
                Head("WINDOW");

            string k = key, n = name;
            bool own = Look.Colour(k) != null;
            Color shown = own ? Look.Colour(k)!.Value : MenuSkin.Default(k);

            FlowLayoutPanel line = new() { WrapContents = false };
            Panel swatch = new() { Width = 40, Height = 22, BackColor = shown, Cursor = Cursors.Hand, Margin = new Padding(0, 3, 8, 0) };
            swatch.Paint += (_, e) => MenuSkin.Frame(e.Graphics, swatch.ClientRectangle, Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.55f), 1, 3);
            Label state = new() { Text = own ? "#" + $"{shown.R:X2}{shown.G:X2}{shown.B:X2}" : "menu", Width = 70, TextAlign = ContentAlignment.MiddleLeft, Height = 28, ForeColor = own ? MenuSkin.Strong : Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.6f) };

            void Choose()
            {
                Color? picked = LiveColorPicker.Pick(this, n, Look.Colour(k) ?? MenuSkin.Default(k), c =>
                {
                    Look.SetColour(k, c);
                    editor.ApplyLook();
                });

                if (picked is { } c)
                    Look.SetColour(k, c);
                else
                    Look.SetColour(k, own ? Look.Colour(k) : null);

                Changed();
                ColoursTab();
            }

            swatch.Click += (_, _) => Choose();
            MenuButton pick = Button("Pick...", (_, _) => Choose());
            MenuButton reset = Button("Menu's", (_, _) =>
            {
                Look.SetColour(k, null);
                Changed();
                ColoursTab();
            });

            reset.Enabled = own;
            line.Controls.AddRange(new Control[] { swatch, state, pick, reset });
            Row(n, line, 34);
        }

        End();
    }

    private void ShapeTab()
    {
        Begin();
        Head("FONT");

        List<string> families = FontFamily.Families.Select(f => f.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        families.Insert(0, "The menu's font");
        int at = Look.FontFamily.Length == 0 ? 0 : Math.Max(0, families.FindIndex(f => f.Equals(Look.FontFamily, StringComparison.OrdinalIgnoreCase)));
        Drop("Font", families, at, i => Look.FontFamily = i <= 0 ? "" : families[i]);
        Slider("Text size", 70, 160, Look.FontScalePercent, v => Look.FontScalePercent = v, v => v + "%");

        Head("SHAPE");
        Slider("Frame thickness", -1, 8, Look.Thickness, v => Look.Thickness = v, v => v < 0 ? "menu's" : v + " px");
        Slider("Corner radius", -1, 24, Look.Radius, v => Look.Radius = v, v => v < 0 ? "menu's" : v + " px");
        Slider("Gap between panels", 0, 30, Look.PanelGap, v => { Look.PanelGap = v; editor.ApplyLayout(); }, v => v + " px");
        Slider("Window visible", 30, 100, Look.WindowOpacity, v => Look.WindowOpacity = v, v => v + "%");

        Hint("The editor follows the menu for anything left on 'menu's'. Frame and corners change the panels, buttons and clips.", 60);
        End();
    }

    private void BackgroundTab()
    {
        Begin();
        Head("PICTURE, GIF OR VIDEO BEHIND THE PANELS");

        string current = Look.BackgroundPath.Length > 0 ? Path.GetFileName(Look.BackgroundPath) : "none";
        Wide(new Label { Text = "Now: " + current, TextAlign = ContentAlignment.MiddleLeft, ForeColor = MenuSkin.Strong }, 28);

        FlowLayoutPanel line = new() { WrapContents = false };
        line.Controls.Add(Button("Choose...", (_, _) => ChooseBackground(), true));
        MenuButton remove = Button("Remove", (_, _) =>
        {
            Look.BackgroundPath = "";
            Changed();
            BackgroundTab();
        });

        remove.Enabled = Look.BackgroundPath.Length > 0;
        line.Controls.Add(remove);
        Wide(line, 38);

        Drop("Fit", Fits, Look.BackgroundFit, i => Look.BackgroundFit = i);
        Drop("Position", Aligns, Look.BackgroundAlign, i => Look.BackgroundAlign = i);
        Slider("Strength", 5, 100, Look.BackgroundStrength, v => Look.BackgroundStrength = v, v => v + "%");
        Slider("Panel cover", 0, 90, Look.BackgroundShade, v => Look.BackgroundShade = v, v => v + "%");
        Hint("A video becomes a short looping picture (10 seconds, small) so the editor stays light. Raise the panel cover or lower the strength if text is hard to read.", 90);
        End();
    }

    private void ChooseBackground()
    {
        using OpenFileDialog dialog = new() { Title = "Choose a picture, GIF or video", Filter = EditorBackdrop.FileFilter };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        string file = dialog.FileName;
        Say(EditorBackdrop.IsVideo(file) ? "Turning the video into a looping picture..." : "Loading...");

        Task.Run(() =>
        {
            try
            {
                return (Path: EditorBackdrop.Import(file, ffmpeg), Error: "");
            }
            catch (Exception ex)
            {
                return (Path: "", Error: ex.Message);
            }
        }).ContinueWith(t =>
        {
            if (IsDisposed)
                return;

            BeginInvoke(new Action(() =>
            {
                if (t.Result.Error.Length > 0)
                {
                    Say("Could not use that file: " + t.Result.Error);
                    return;
                }

                string old = Look.BackgroundPath;
                Look.BackgroundPath = t.Result.Path;
                Say("");
                Changed();
                BackgroundTab();
                EditorBackdrop.Tidy(t.Result.Path);
                _ = old;
            }));
        });
    }

    // ---- pictures for panels and buttons

    private void PicturesTab()
    {
        Begin();
        Head("PICTURES BEHIND PANELS");

        foreach ((string role, string name) in EditorSkin.Panels)
            PictureRow(role, name, new Size(480, 200));

        Head("BUTTON ICONS (YOUR OWN PICTURE INSTEAD OF THE BUILT-IN ICON)");

        foreach (string icon in EditorSkin.IconNames)
            PictureRow("icon:" + icon, icon.TrimEnd('.'), new Size(96, 96));

        Hint("Pictures are copied into the app's folder, so deleting the original is fine. Use a PNG with a see-through background for icons.", 60);
        End();
    }

    private void PictureRow(string role, string name, Size preview)
    {
        bool has = Look.Images.TryGetValue(role, out SkinImageAsset? asset) && File.Exists(asset.Path);
        FlowLayoutPanel line = new() { WrapContents = false };
        line.Controls.Add(Button(has ? "Replace..." : "Choose...", (_, _) => ChoosePicture(role, name, preview)));

        if (has)
        {
            line.Controls.Add(Button("Crop", (_, _) => CropPicture(role, name, preview)));
            line.Controls.Add(Button("Remove", (_, _) =>
            {
                Look.Images.Remove(role);
                EditorSkin.Reset();
                Changed();
                PicturesTab();
            }));
        }

        Row(name + (has ? "  (set)" : ""), line, 36);
    }

    private void ChoosePicture(string role, string name, Size preview)
    {
        using OpenFileDialog dialog = new() { Title = "Choose a picture for: " + name, Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*" };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        string? copy = null;

        try
        {
            copy = EditorSkin.Import(dialog.FileName, role);
            using Bitmap picture = Theme.LoadWithWic(copy);
            using ImageAssetCropDialog crop = new("Position: " + name, picture, preview, new SkinImageAsset { Path = copy });

            if (crop.ShowDialog(this) != DialogResult.OK)
            {
                File.Delete(copy);
                return;
            }

            Look.Images[role] = crop.Result;
            EditorSkin.Reset();
            Changed();
            PicturesTab();
        }
        catch (Exception ex)
        {
            if (copy != null && File.Exists(copy))
                File.Delete(copy);

            Say("Could not use that picture: " + ex.Message);
        }
    }

    private void CropPicture(string role, string name, Size preview)
    {
        if (!Look.Images.TryGetValue(role, out SkinImageAsset? asset) || !File.Exists(asset.Path))
            return;

        try
        {
            using Bitmap picture = Theme.LoadWithWic(asset.Path);
            using ImageAssetCropDialog crop = new("Position: " + name, picture, preview, asset);

            if (crop.ShowDialog(this) != DialogResult.OK)
                return;

            Look.Images[role] = crop.Result;
            EditorSkin.Reset();
            Changed();
        }
        catch (Exception ex)
        {
            Say("Could not open that picture: " + ex.Message);
        }
    }

    // ---- where the panels are

    private void LayoutTab()
    {
        Begin();
        Head("WHERE THE PANELS ARE");
        Hint("Put each panel on the edge you like, or hide it. Out and In change which one sits against the window edge. The player always fills the rest. Drag the bars between panels to resize them. You can also hold Alt and drag any panel toward an edge of the window.", 100);

        EditorLayout layout = editor.Layout;

        for (int i = 0; i < EditorLayout.Ids.Length; i++)
        {
            string id = EditorLayout.Ids[i];
            PanelPlace place = layout[id];
            int selected = !place.Shown ? 4 : Math.Max(0, Array.IndexOf(EditorLayout.Sides, place.Side));

            ThemedDropDown drop = new() { Height = 26, Font = MenuSkin.Font(9f), MenuLook = true, Width = 130 };
            drop.Items.AddRange(SideNames);
            drop.SelectedIndex = selected;
            drop.SelectedIndexChanged += (_, _) =>
            {
                EditorLayout l = editor.Layout;

                if (drop.SelectedIndex == 4)
                    l[id].Shown = false;
                else
                    l.Move(id, EditorLayout.Sides[drop.SelectedIndex]);

                editor.UseLayout(l);
                LayoutTab();
            };

            FlowLayoutPanel line = new() { WrapContents = false };
            drop.Margin = new Padding(0, 3, 8, 0);
            line.Controls.Add(drop);
            line.Controls.Add(Button("Out", (_, _) => Shift(id, -1)));
            line.Controls.Add(Button("In", (_, _) => Shift(id, 1)));
            Row(EditorLayout.Names[i], line, 38);
        }

        Wide(Button("Back to the usual layout", (_, _) =>
        {
            editor.UseLayout(EditorLayout.Default(settings));
            LayoutTab();
        }), 40);

        End();
    }

    private void Shift(string id, int step)
    {
        EditorLayout l = editor.Layout;
        l.Shift(id, step);
        editor.UseLayout(l);
        LayoutTab();
    }

    // ---------------------------------------------------------------- save, load, reset

    private void SaveLook(object? sender, EventArgs e)
    {
        using SaveFileDialog dialog = new() { Title = "Save this look", Filter = "Editor look|*.umlook", FileName = "my-editor-look.umlook" };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(Look, new JsonSerializerOptions { WriteIndented = true }));
            Say("Saved: " + Path.GetFileName(dialog.FileName) + " (pictures stay in this computer's app folder)");
        }
        catch (Exception ex)
        {
            Say("Could not save: " + ex.Message);
        }
    }

    private void LoadLook(object? sender, EventArgs e)
    {
        using OpenFileDialog dialog = new() { Title = "Load a look", Filter = "Editor look|*.umlook|All files|*.*" };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            EditorLook loaded = JsonSerializer.Deserialize<EditorLook>(File.ReadAllText(dialog.FileName)) ?? throw new InvalidDataException("empty");
            CopyLook(loaded);
            Say("Loaded " + Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            Say("Could not load that file: " + ex.Message);
        }
    }

    private void ResetAll(object? sender, EventArgs e)
    {
        if (MessageBox.Show(this, "Put the editor's colours, font, shape, background, pictures and panel layout back to the usual?", "Reset the editor's look", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        CopyLook(new EditorLook());
        editor.UseLayout(EditorLayout.Default(settings));
        Say("Back to the usual look");
    }

    // The values go into the live object (the editor holds it).
    private void CopyLook(EditorLook from)
    {
        EditorLook to = Look;
        to.Colours = new Dictionary<string, string>(from.Colours);
        to.FontFamily = from.FontFamily;
        to.FontScalePercent = from.FontScalePercent;
        to.Thickness = from.Thickness;
        to.Radius = from.Radius;
        to.WindowOpacity = from.WindowOpacity;
        to.PanelGap = from.PanelGap;
        to.BackgroundPath = from.BackgroundPath;
        to.BackgroundFit = from.BackgroundFit;
        to.BackgroundAlign = from.BackgroundAlign;
        to.BackgroundStrength = from.BackgroundStrength;
        to.BackgroundShade = from.BackgroundShade;
        to.Images = new Dictionary<string, SkinImageAsset>(from.Images);
        to.Layout = from.Layout;
        EditorSkin.Reset();
        editor.UseLayout(EditorLayout.Parse(to.Layout, settings));
        Changed();
        ShowTab();
    }
}
