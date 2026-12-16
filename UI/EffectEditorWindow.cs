using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms.Integration;
using UtilMaster3000.Ui;
using WM = System.Windows.Media;

namespace UtilMaster3000;

// ======================================================
// THE EFFECT EDITOR  (Tools > Desktop background > Your effects)
// One effect of your own, changed live: on the left it plays (click, hold and move in there), on the right everything it is
// made of, as a Roblox ParticleEmitter has it. The desktop takes each change too, so it can be tried there at once.
//   using EffectEditorWindow window = new(effect, () => engine.Apply(settings.Wallpaper), settings.Wallpaper);  window.ShowDialog();
// What changes which rows there are (a ready-made start, the layout, a picture) builds the rows again where they are.
// ======================================================

internal sealed class EffectEditorWindow : MenuWindow
{
    private static readonly string[] Modes = { "loop", "once", "pingpong", "random" };
    private static readonly string[] Areas = { "screen", "top", "bottom" };
    private static readonly int[] Layouts = { 1, 2, 4, 8 };

    private readonly ParticleEffect effect;
    private readonly Action changed;
    private readonly EffectPreview preview;
    private readonly System.Windows.Forms.Timer later = new() { Interval = 120 };      // (the desktop takes a drag's changes a few at a time)

    private readonly SteadyPanel scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };

    private static readonly string[] Uses = { "none", "click", "release", "hold", "move", "always" };
    private readonly WallpaperSettings? look;          // (to say and set where it is used)
    private Image? chart;

    public EffectEditorWindow(ParticleEffect effect, Action changed, WallpaperSettings? look = null) : base("Effect editor", new Size(960, 720), dialog: false)
    {
        this.effect = effect;
        this.changed = changed;
        this.look = look;
        MinimumSize = new Size(780, 480);
        StartPosition = FormStartPosition.CenterScreen;

        later.Tick += (_, _) =>
        {
            later.Stop();
            changed();
        };

        WpfLite.Card(true);        // (light added to what is behind is drawn right only by the graphics card)
        preview = new EffectPreview(effect);
        ElementHost host = new() { Dock = DockStyle.Fill, Child = preview, BackColor = Color.Black, TabStop = false };

        ThemedDropDown show = RowBuilder.MakeDrop(new[] { "shown as: a click", "shown as: held / moving", "shown as: all the time" }, 0);
        show.SelectedIndexChanged += (_, _) => preview.Demo = show.SelectedIndex;
        show.Width = 210;
        CheckBox light = RowBuilder.Check("light backdrop", false);
        light.Width = 130;
        light.CheckedChanged += (_, _) => preview.Light = light.Checked;

        FlowLayoutPanel under = new() { Dock = DockStyle.Bottom, Height = MenuSkin.Scale(36), Padding = new Padding(0, 6, 0, 0), WrapContents = false };
        under.Controls.Add(show);
        under.Controls.Add(light);
        Label hint = new() { Dock = DockStyle.Bottom, Height = MenuSkin.Scale(22), Text = "Click, hold and move in the picture to try it.", ForeColor = Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.7f) };

        Panel left = new() { Dock = DockStyle.Left, Width = 400, Padding = new Padding(14, 14, 4, 4) };
        left.Controls.Add(host);
        left.Controls.Add(hint);
        left.Controls.Add(under);

        Build();
        scroll.Controls.Add(Rows.Table);

        Controls.Add(scroll);
        Controls.Add(left);
        Footer(new[] { Primary("Done", Close) }, rightToLeft: true);
    }

    private void Changed()
    {
        preview.Use(effect);
        later.Stop();
        later.Start();
    }

    // The rows again, in the same window and at the same place (after the event that asked for it is over).
    private void Refresh_() => BeginInvoke(new Action(() =>
    {
        int at = -scroll.AutoScrollPosition.Y;
        Control old = Rows.Table;

        scroll.SuspendLayout();
        Rows.Begin();
        Build();
        scroll.AutoScrollPosition = Point.Empty;       // (a new table is placed from the top)
        scroll.Controls.Remove(old);
        scroll.Controls.Add(Rows.Table);
        scroll.ResumeLayout();
        scroll.AutoScrollPosition = new Point(0, at);
        old.Dispose();
    }));

    // A slider over a number that need not be whole: "per" steps to one.
    private void Number(string label, int min, int max, double value, Action<double> set, Func<double, string> format, int per = 1) =>
        Rows.Slider(label, min, max, (int)Math.Clamp(Math.Round(value * per), min, max), v => { set(v / (double)per); Changed(); }, v => format(v / (double)per));

    private void Build()
    {
        Rows.Field("Name", effect.Name, v => { effect.Name = v.Trim().Length > 0 ? v : effect.Name; Changed(); });

        if (look != null)
        {
            Rows.Drop("On the desktop", new[] { "not used yet", "when you click", "when you let go", "while you hold", "while the mouse moves", "all the time" },
                Math.Max(0, Array.IndexOf(Uses, UsedAs())), i => { Use(Uses[i]); Changed(); });
        }

        ParticleEffect[] presets = ParticleEffect.Presets();
        Rows.Drop("Start from", new[] { "what it is now" }.Concat(presets.Select(p => p.Name)), 0, i =>
        {
            if (i < 1 || i > presets.Length)
                return;

            Take(presets[i - 1]);
            changed();
            Refresh_();
        });

        // ---- the picture
        Rows.Head("FLIPBOOK");
        FlowLayoutPanel pick = new() { WrapContents = false };
        pick.Controls.Add(Secondary("Load a picture...", LoadPicture));
        pick.Controls.Add(Secondary("The soft dot", () => { effect.Texture = ""; effect.Columns = effect.Rows = 1; Changed(); Refresh_(); }));
        Rows.Row("Picture", pick, 40);

        chart?.Dispose();
        chart = effect.Texture.Length > 0 && File.Exists(effect.Texture) ? Flipbook.Chart(effect.Texture, 320, effect.Columns, effect.Rows, MenuSkin.Accent) : null;
        Rows.Hint(effect.Texture.Length == 0 ? "A soft dot the app draws. Load your own sheet of frames, or one picture." :
                  !File.Exists(effect.Texture) ? "(gone) " + Path.GetFileName(effect.Texture) :
                  chart == null ? "Windows cannot read " + Path.GetFileName(effect.Texture) + ", so the soft dot is used." :
                  Path.GetFileName(effect.Texture) + ": the lines show how it is cut.", 24);

        if (chart != null)
        {
            Rows.Wide(new PictureBox { Image = chart, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(52, 56, 74) }, 190);
            Rows.Row("", Secondary("Set up for this picture", () =>
            {
                if (Flipbook.Guess(effect.Texture) is not { } sheet)
                    return;

                (effect.Columns, effect.Rows) = (sheet.Columns, sheet.Rows);
                effect.Suit(sheet.Columns * sheet.Rows, sheet.Black);
                Changed();
                Refresh_();
            }), 40);
        }

        int layout = effect.Columns == effect.Rows ? Array.IndexOf(Layouts, effect.Columns) : -1;
        int chosen = layout < 0 ? 4 : layout;
        Rows.Drop("Layout", new[] { "one picture", "2 × 2", "4 × 4", "8 × 8", "another grid" }, chosen, i =>
        {
            if (i == chosen)
                return;

            if (i < 4)
                (effect.Columns, effect.Rows) = (Layouts[i], Layouts[i]);
            else
                (effect.Columns, effect.Rows) = (5, 5);

            Changed();
            Refresh_();
        });

        if (layout < 0)
        {
            Number("Across", 1, 16, effect.Columns, v => effect.Columns = (int)v, v => v + " frames");
            Number("Down", 1, 16, effect.Rows, v => effect.Rows = (int)v, v => v + " frames");
        }

        Rows.Drop("Plays", new[] { "round and round", "once, over its life", "back and forth", "frames at random" }, Math.Max(0, Array.IndexOf(Modes, effect.Mode)), i => { effect.Mode = Modes[i]; Changed(); });
        Number("Frames/s from", 1, 60, effect.FpsMin, v => effect.FpsMin = v, v => v + "");
        Number("Frames/s to", 1, 60, effect.FpsMax, v => effect.FpsMax = v, v => v + "");
        Rows.Toggle("Start", "on a random frame", effect.StartRandom, v => { effect.StartRandom = v; Changed(); });

        // ---- how many, how they fly
        Rows.Head("HOW MANY, HOW LONG");
        Number("On a click", 1, 200, effect.Count, v => effect.Count = (int)v, v => v + "");
        Number("Each second", 1, 300, effect.Rate, v => effect.Rate = v, v => v + "");
        Number("Life from", 1, 150, effect.LifeMin, v => effect.LifeMin = v, v => v.ToString("0.0") + " s", 10);
        Number("Life to", 1, 150, effect.LifeMax, v => effect.LifeMax = v, v => v.ToString("0.0") + " s", 10);

        Rows.Head("HOW THEY FLY");
        Number("Speed from", 0, 1500, effect.SpeedMin, v => effect.SpeedMin = v, v => v + "");
        Number("Speed to", 0, 1500, effect.SpeedMax, v => effect.SpeedMax = v, v => v + "");
        Number("Direction", -180, 180, effect.Direction, v => effect.Direction = v, v => v == -90 ? "up" : v == 90 ? "down" : v + "°");
        Number("Spread", 0, 360, effect.Spread, v => effect.Spread = v, v => v + "°");
        Number("Born within", 0, 300, effect.Radius, v => effect.Radius = v, v => v == 0 ? "a point" : v + " px");
        Number("Pull down", -1000, 1000, effect.GravityY, v => effect.GravityY = v, v => v + "");
        Number("Wind", -1000, 1000, effect.GravityX, v => effect.GravityX = v, v => v + "");
        Number("Drag", 0, 100, effect.Drag, v => effect.Drag = v, v => v.ToString("0.0"), 10);
        Number("Turned from", -360, 360, effect.RotationMin, v => effect.RotationMin = v, v => v + "°");
        Number("Turned to", -360, 360, effect.RotationMax, v => effect.RotationMax = v, v => v + "°");
        Number("Spin from", -720, 720, effect.SpinMin, v => effect.SpinMin = v, v => v + "°/s");
        Number("Spin to", -720, 720, effect.SpinMax, v => effect.SpinMax = v, v => v + "°/s");
        Rows.Drop("All the time", new[] { "from anywhere", "from the top edge", "from the bottom edge" }, Math.Max(0, Array.IndexOf(Areas, effect.Area)), i => { effect.Area = Areas[i]; Changed(); });

        // ---- over a life
        Rows.Head("OVER ITS LIFE");
        Rows.Hint("Drag the points; click to add one; right-click takes one away.", 24);

        // (a picture of your own is often shown large)
        CurveEditor size = new() { Maximum = Math.Max(effect.Texture.Length > 0 ? 500 : 100, Math.Ceiling(effect.Size.Select(k => k.V).DefaultIfEmpty(0).Max() * 1.4 / 20) * 20) };
        size.SetKeys(effect.Size.Select(k => (k.T, k.V)));
        size.Changed += () => { effect.Size = size.Keys.Select(k => new NumberKey(k.T, k.V)).ToList(); Changed(); };
        Rows.Row("Size", size, 110);

        FlowLayoutPanel taller = new() { WrapContents = false };
        taller.Controls.Add(Secondary("Graph × 2", () => size.Maximum = Math.Min(3200, size.Maximum * 2)));
        taller.Controls.Add(Secondary("Graph ÷ 2", () => size.Maximum = Math.Max(20, size.Maximum / 2)));
        Rows.Row("", taller, 36);

        CurveEditor see = new() { Maximum = 1 };
        see.SetKeys(effect.Transparency.Select(k => (k.T, k.V)));
        see.Changed += () => { effect.Transparency = see.Keys.Select(k => new NumberKey(k.T, k.V)).ToList(); Changed(); };
        Rows.Row("See-through", see, 100);

        GradientEditor colour = new();
        colour.SetKeys(effect.Colour.Select(k => (k.T, ColorOf(k.C))));
        colour.Changed += () => { effect.Colour = colour.Keys.Select(k => new ColourKey(k.T, ColorTranslator.ToHtml(k.Colour))).ToList(); Changed(); };
        colour.Picking += i =>
        {
            Color before = colour.Keys[i].Colour;
            Color? chosen = LiveColorPicker.Pick(this, "Particle colour", before, c => colour.SetColour(i, c));
            colour.SetColour(i, chosen ?? before);
        };
        Rows.Row("Colour", colour, 50);

        Number("Light", 0, 100, effect.LightEmission, v => effect.LightEmission = v, v => v == 0 ? "none" : Math.Round(v * 100) + "%", 100);
        Rows.Hint("Light adds the particle to what is behind, like Roblox's LightEmission: black in a picture disappears.", 36);
    }

    private static Color ColorOf(string hex)
    {
        try
        {
            return ColorTranslator.FromHtml(hex);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return Color.White;
        }
    }

    // A ready-made start: everything but its name, its picture and how that is cut.
    private void Take(ParticleEffect preset)
    {
        ParticleEffect copy = preset.Copy();

        foreach (System.Reflection.PropertyInfo property in typeof(ParticleEffect).GetProperties())
        {
            if (property.Name is not (nameof(ParticleEffect.Id) or nameof(ParticleEffect.Name) or nameof(ParticleEffect.Texture) or nameof(ParticleEffect.Columns) or nameof(ParticleEffect.Rows)))
                property.SetValue(effect, property.GetValue(copy));
        }

        preview.Use(effect);
    }

    private void LoadPicture()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "A flipbook sheet, or one picture",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.tif;*.tiff;*.gif|All files|*.*"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        Picture(dialog.FileName);
        Changed();
        Refresh_();
    }

    /// <summary>
    /// Takes this picture as the effect's flipbook, cut as it seems to be. The first picture an effect gets also sets how
    /// it plays (large, once, in its own colours), so that it shows at once; after that your settings stay.
    /// </summary>
    internal void Picture(string path)
    {
        bool first = effect.Texture.Length == 0;
        effect.Texture = path;

        if (Flipbook.Guess(path) is { } sheet)
        {
            (effect.Columns, effect.Rows) = (sheet.Columns, sheet.Rows);

            if (first)
                effect.Suit(sheet.Columns * sheet.Rows, sheet.Black);
        }

        preview.Use(effect);
    }

    // Where it is used: the first of the mouse's things that shows it.
    private string UsedAs()
    {
        string it = "custom:" + effect.Id;

        return look == null ? "none" : look.OnClick == it ? "click" : look.OnRelease == it ? "release" : look.OnDrag == it ? "hold" :
               look.OnMove == it ? "move" : look.Always == it ? "always" : "none";
    }

    private void Use(string as_)
    {
        if (look == null)
            return;

        string it = "custom:" + effect.Id;
        look.OnClick = as_ == "click" ? it : look.OnClick == it ? "none" : look.OnClick;
        look.OnRelease = as_ == "release" ? it : look.OnRelease == it ? "none" : look.OnRelease;
        look.OnDrag = as_ == "hold" ? it : look.OnDrag == it ? "none" : look.OnDrag;
        look.OnMove = as_ == "move" ? it : look.OnMove == it ? "none" : look.OnMove;
        look.Always = as_ == "always" ? it : look.Always == it ? "none" : look.Always;

        if (as_ != "none")
            look.On = true;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (later.Enabled)
            changed();

        later.Dispose();
        preview.Stop();
        base.OnFormClosed(e);
        chart?.Dispose();
    }
}

/// <summary>The effect playing, in the editor: by itself, and under the mouse.</summary>
internal sealed class EffectPreview : System.Windows.FrameworkElement
{
    private readonly ParticleSystem particles = new();
    private ParticleEffect effect = new();
    private System.Windows.Point pointer;
    private bool held, stopped;
    private double quiet = 10, wait;
    private TimeSpan last;

    /// <summary>What it shows by itself: 0 a click now and then, 1 a stream, 2 all the time.</summary>
    public int Demo { get; set; }

    public bool Light { get; set; }

    /// <summary>Tests: how many are flying.</summary>
    internal int Count => particles.Count;

    public EffectPreview(ParticleEffect effect)
    {
        ClipToBounds = true;
        Use(effect);
        WM.CompositionTarget.Rendering += Frame;
    }

    public void Use(ParticleEffect now)
    {
        effect = now;
        particles.Use(now);
    }

    public void Stop()
    {
        if (!stopped)
            WM.CompositionTarget.Rendering -= Frame;

        stopped = true;
    }

    // (at its real size on this screen)
    private static double Unit => Math.Max(0.4, (Screen.PrimaryScreen?.Bounds.Height ?? 1080) / 1080.0);

    private void Frame(object? sender, EventArgs e)
    {
        TimeSpan now = ((WM.RenderingEventArgs)e).RenderingTime;
        double seconds = (now - last).TotalSeconds;

        if (seconds < 1.0 / 65)
            return;

        last = now;
        Step(Math.Min(seconds, 0.05));
        InvalidateVisual();
    }

    internal void Step(double seconds)
    {
        double w = ActualWidth, h = ActualHeight, unit = Unit;

        if (w < 1)
            return;

        quiet += seconds;

        if (held)
            particles.Stream(pointer, seconds, unit, 1);
        else if (quiet < 0.12)
            particles.Stream(pointer, seconds, unit, 1);       // (moving over it)
        else if (quiet > 1.5)
        {
            // Left alone it plays by itself.
            System.Windows.Point middle = new(w / 2, h * 0.6);

            if (Demo == 1)
                particles.Stream(middle, seconds, unit, 1);
            else if (Demo == 2)
                particles.Fill(w, h, seconds, unit, 1);
            else if ((wait -= seconds) <= 0)
            {
                particles.Burst(middle, effect.Count, unit, 1);
                wait = 1.2;
            }
        }

        particles.Update(seconds, unit);
    }

    protected override void OnRender(WM.DrawingContext g)
    {
        g.DrawRectangle(new WM.SolidColorBrush(Light ? WM.Color.FromRgb(206, 210, 222) : WM.Color.FromRgb(14, 15, 22)), null, new System.Windows.Rect(0, 0, ActualWidth, ActualHeight));
        particles.Draw(g, Unit);
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        pointer = e.GetPosition(this);
        held = true;
        quiet = 0;
        CaptureMouse();
        particles.Burst(pointer, effect.Count, Unit, 1);
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        pointer = e.GetPosition(this);
        quiet = 0;
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        held = false;
        ReleaseMouseCapture();
    }
}
