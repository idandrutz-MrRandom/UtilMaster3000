using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UtilMaster3000;

// ======================================================
// DESKTOP BACKGROUND  (Tools > Desktop background)
// What shows behind the icons and how: the drawn scenes and your own pictures, videos and folders as tiles (click one to
// put it up, right-click to take it off the list), then how it fits, what happens while you are away and when it rests.
//   using WallpaperWindow window = new(settings.Wallpaper, () => engine.Apply(settings.Wallpaper));  window.ShowDialog();
// ======================================================

internal sealed class WallpaperWindow : MenuWindow
{
    private static readonly string[] Fits = { "fill", "fit", "stretch", "center" };
    private static readonly int[] Slides = { 10, 30, 60, 300, 1800, 3600 };
    private static readonly int[] Changes = { 0, 10, 30, 60, 1440 };
    private static readonly int[] Aways = { 0, 1, 2, 5, 10, 30 };
    private static readonly int[] Rates = { 15, 30, 60 };

    private readonly WallpaperSettings look;
    private readonly Action changed;
    private readonly IconGrid grid = new() { Columns = 3, IconSize = 128, Smooth = true, CanReorder = false };
    private readonly Dictionary<string, Image> pictures = new(StringComparer.OrdinalIgnoreCase);
    private readonly CheckBox on;
    private readonly ThemedDropDown away;
    private readonly List<Action> refills = new();
    private string screen = "";          // "" = every screen

    public WallpaperWindow(WallpaperSettings look, Action changed) : base("Desktop background", new Size(680, 900))
    {
        this.look = look;
        this.changed = changed;

        on = Rows.Toggle("Background", "Show a living background behind the icons", look.On, v => { look.On = v; changed(); });

        Screen[] screens = Screen.AllScreens;

        if (screens.Length > 1)
        {
            List<string> names = new() { "Every screen" };
            names.AddRange(screens.Select((s, i) => $"Screen {i + 1}{(s.Primary ? " (main)" : "")}"));
            Rows.Drop("Choosing for", names, 0, i =>
            {
                screen = i == 0 ? "" : screens[i - 1].DeviceName;
                Mark();
            });
        }

        Rows.Wide(grid, 360);
        grid.Activated += item => Pick(item.Id);
        grid.ContextRequested += (item, _) =>
        {
            if (!item.Id.StartsWith("scene:", StringComparison.Ordinal))
                Forget(item.Id);
        };

        FlowLayoutPanel add = new() { WrapContents = false };
        add.Controls.Add(Secondary("Add pictures or videos...", AddFiles));
        add.Controls.Add(Secondary("Add a folder...", AddFolder));
        add.Controls.Add(Secondary("Steam Workshop link...", FromSteam));
        Rows.Wide(add, 40);
        Rows.Wide(status, 22);
        Rows.Hint("Right-click one of yours to take it off the list (the file itself stays). A folder is shown as a slideshow. MP4 videos always play; other kinds need Windows to know them.", 40);

        Rows.Head("PLAY WITH IT");
        Choice("Mouse moving", Interactions.Moves, () => look.OnMove, v => look.OnMove = v);
        Choice("Click", Interactions.Clicks, () => look.OnClick, v => look.OnClick = v);
        Choice("Let go", Interactions.Clicks, () => look.OnRelease, v => look.OnRelease = v);
        Choice("Hold and drag", Interactions.Drags, () => look.OnDrag, v => look.OnDrag = v);
        Choice("All the time", Interactions.Alwayses, () => look.Always, v => look.Always = v);
        Choice("Double-click", Interactions.Doubles, () => look.OnDoubleClick, v => look.OnDoubleClick = v, effects: false);
        Rows.Slider("Strength", 25, 200, look.EffectStrength, v => { look.EffectStrength = v; changed(); }, v => v + "%");
        Rows.Slider("Size", 25, 200, look.EffectSize, v => { look.EffectSize = v; changed(); }, v => v + "%");
        ColourRow("Lights", () => look.EffectColour, v => look.EffectColour = v, Theme.Accent, changed, changed);
        Rows.Toggle("", "Rainbow lights", look.EffectRainbow, v => { look.EffectRainbow = v; changed(); });
        Rows.Hint("These act where the desktop itself shows, on whatever it is showing, your own pictures and videos too. " +
                  "Double-click means an empty spot. Clicks and icons work as always.", 40);

        Own();

        Rows.Head("HOW IT LOOKS");
        Rows.Drop("Fit", new[] { "Fill the screen", "Fit inside", "Stretch", "In the middle" }, Math.Max(0, Array.IndexOf(Fits, look.Fit)), i => { look.Fit = Fits[i]; changed(); });
        Rows.Slider("Darken", 0, 80, look.Dim, v => { look.Dim = v; changed(); }, v => v == 0 ? "no" : v + "%");
        Rows.Slider("Video sound", 0, 100, look.Volume, v => { look.Volume = v; changed(); }, v => v == 0 ? "silent" : v + "%");
        Rows.Toggle("Movement", "A slow zoom on still pictures", look.Motion, v => { look.Motion = v; changed(); });
        Rows.Drop("In a folder", new[] { "10 seconds each", "30 seconds each", "1 minute each", "5 minutes each", "half an hour each", "an hour each" },
            Nearest(Slides, look.SlideSeconds), i => { look.SlideSeconds = Slides[i]; changed(); });
        Rows.Drop("Change", new[] { "stays", "the next every 10 minutes", "the next every half hour", "the next every hour", "the next every day" },
            Nearest(Changes, look.ChangeMinutes), i => { look.ChangeMinutes = Changes[i]; changed(); });

        Rows.Head("DRAWN SCENES");
        Rows.Drop("Smoothness", new[] { "15 pictures a second", "30 pictures a second", "60 pictures a second" }, Nearest(Rates, look.Fps), i => { look.Fps = Rates[i]; changed(); });
        Rows.Slider("Speed", 25, 200, look.Speed, v => { look.Speed = v; changed(); }, v => v + "%");
        SceneColours theme = SceneColours.From(new WallpaperSettings());
        ColourRow("Colour 1", () => look.Colour1, v => look.Colour1 = v, Color.FromArgb(theme.One.R, theme.One.G, theme.One.B), changed, Recoloured);
        ColourRow("Colour 2", () => look.Colour2, v => look.Colour2 = v, Color.FromArgb(theme.Two.R, theme.Two.G, theme.Two.B), changed, Recoloured);

        Rows.Head("WHEN YOU ARE AWAY");
        Rows.Drop("After", new[] { "never", "1 minute", "2 minutes", "5 minutes", "10 minutes", "30 minutes" }, Nearest(Aways, look.AwayMinutes), i => { look.AwayMinutes = Aways[i]; changed(); });
        away = Rows.Drop("Show", Choices().Select(Title), Math.Max(0, Choices().IndexOf(look.AwayShown)), i =>
        {
            List<string> all = Choices();

            if (i >= 0 && i < all.Count)
            {
                look.AwayShown = all[i];
                changed();
            }
        });
        Rows.Hint("Without the keyboard or mouse for that long it changes over, and back as soon as you move.", 24);

        Rows.Head("IT STANDS STILL (AND TAKES NOTHING) WHILE");
        Rows.Toggle("Full screen", "something fills the screen (a game, a film)", look.PauseFullscreen, v => { look.PauseFullscreen = v; changed(); });
        Rows.Toggle("Covered", "a maximised window hides the desktop", look.PauseCovered, v => { look.PauseCovered = v; changed(); });
        Rows.Toggle("Battery", "the computer runs on its battery", look.PauseBattery, v => { look.PauseBattery = v; changed(); });
        Rows.Hint("And while the computer is locked.", 24);

        steamWait.Tick += (_, _) => Waiting();
        Place(Rows.Table);
        Footer(new[] { Primary("Done", () => DialogResult = DialogResult.OK) }, rightToLeft: true);

        Fill();
    }

    // ---------------------------------------------------------------- Wallpaper Engine items from Steam's Workshop

    private readonly Label status = new() { ForeColor = Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.7f) };
    private readonly System.Windows.Forms.Timer steamWait = new() { Interval = 3000 };
    private string? waitingFor;
    private DateTime waitUntil;

    private void Tell(string words) => ChoiceWindow.Ask(this, "Desktop background", words, "OK");

    private void FromSteam()
    {
        using AppNameWindow ask = new("", "Steam Workshop link", "Link");

        if (ask.ShowDialog(this) != DialogResult.OK || ask.Value.Length == 0)
            return;

        if (Workshop.Id(ask.Value) is not { } id)
        {
            Tell("That is not a Wallpaper Engine Workshop link. It looks like steamcommunity.com/sharedfiles/filedetails/?id=123456789.");
            return;
        }

        if (Workshop.Find(id) is { } have)
        {
            Take(have, final: true);
            return;
        }

        // Steam downloads it, on Subscribe (which needs Wallpaper Engine on the account); this waits for it to arrive.
        try
        {
            Workshop.OpenInSteam(id);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Tell("Steam could not be opened. Is it installed?");
            return;
        }

        waitingFor = id;
        waitUntil = DateTime.Now.AddMinutes(15);
        status.Text = "Waiting for Steam: press Subscribe on the page that opened.";
        steamWait.Start();
    }

    private void Waiting()
    {
        if (waitingFor == null || Workshop.Find(waitingFor) is not { } folder)
        {
            if (waitingFor != null && DateTime.Now > waitUntil)
                Stopped("Gave up waiting for Steam. Press the button again once it has downloaded.");

            return;
        }

        Take(folder, final: false);
    }

    private void Stopped(string words)
    {
        steamWait.Stop();
        waitingFor = null;
        status.Text = words;
    }

    // Reads the item's project.json and puts what it shows on the list. Not final: a half-downloaded one is waited for.
    private void Take(string folder, bool final)
    {
        Workshop.Item item = Workshop.Read(folder);

        if (item.File == null)
        {
            if (item.Type is "scene" or "web" or "application" || final)
            {
                Stopped("");
                Tell(item.Problem ?? "It cannot be shown.");
            }

            return;
        }

        Stopped($"Added \"{item.Title}\".");
        look.Titles[item.File] = item.Title;
        Add(new[] { item.File });
    }

    // A folder that is a Wallpaper Engine item stands for the video or picture in it.
    private string? Resolve(string path)
    {
        if (!Directory.Exists(path) || !File.Exists(Path.Combine(path, "project.json")))
            return path;

        Workshop.Item item = Workshop.Read(path);

        if (item.File == null)
        {
            Tell(item.Problem ?? "It cannot be shown.");
            return null;
        }

        look.Titles[item.File] = item.Title;
        return item.File;
    }

    // What one thing the mouse does should do. "effects": your own are offered too.
    private void Choice(string label, (string Id, string Name)[] built, Func<string> get, Action<string> set, bool effects = true)
    {
        (string Id, string Name)[] Ways() => effects ? Interactions.With(built, look) : built;

        ThemedDropDown drop = Rows.Drop(label, Ways().Select(w => w.Name), Math.Max(0, Array.FindIndex(Ways(), w => w.Id == get())), i =>
        {
            (string Id, string Name)[] ways = Ways();

            if (i < 0 || i >= ways.Length)
                return;

            set(ways[i].Id);

            // (choosing one means wanting to try it)
            if (ways[i].Id != "none")
                Wanted();

            changed();
        });

        // (again when an effect of your own came, went or was renamed)
        refills.Add(() =>
        {
            (string Id, string Name)[] ways = Ways();
            drop.Items.Clear();
            drop.Items.AddRange(ways.Select(w => w.Name));
            drop.SelectedIndex = Math.Max(0, Array.FindIndex(ways, w => w.Id == get()));
            drop.Invalidate();
        });
    }

    private void Wanted()
    {
        look.On = true;
        on.Checked = true;
    }

    // ---------------------------------------------------------------- your own effects

    private void Own()
    {
        Rows.Head("YOUR EFFECTS");

        // One button per effect: a click opens its editor, a right-click deletes it. The last one makes a new one.
        FlowLayoutPanel chips = new() { AutoScroll = true, WrapContents = true, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 2, 0, 2) };
        chips.HandleCreated += (_, _) => DarkScroll.Apply(chips);
        Rows.Wide(chips, 96);
        Rows.Hint("Click an effect to edit it, right-click to delete it. Particles set up like a Roblox emitter, from your own flipbook sheets. Give one to the mouse in the lists above (marked ★).", 52);

        void Chips()
        {
            chips.SuspendLayout();

            foreach (Control old in chips.Controls.Cast<Control>().ToList())
            {
                chips.Controls.Remove(old);
                old.Dispose();
            }

            foreach (ParticleEffect effect in look.Effects.ToList())
            {
                MenuButton chip = Secondary(effect.Name, () => Edit(effect));
                chip.MouseUp += (_, e) =>
                {
                    if (e.Button == MouseButtons.Right)
                        Delete(effect);
                };
                chips.Controls.Add(chip);
            }

            chips.Controls.Add(Secondary("+ New effect", NewEffect));
            chips.ResumeLayout();
        }

        Chips();
        refills.Add(Chips);
    }

    private void NewEffect()
    {
        ParticleEffect made = ParticleEffect.Presets()[0];
        made.Name = "My effect " + (look.Effects.Count + 1);
        look.Effects.Add(made);

        // (on a click, so that there is something to see at once; the editor says so and can change it)
        look.OnClick = "custom:" + made.Id;
        Wanted();

        changed();
        Refilled();
        Edit(made);
    }

    private void Edit(ParticleEffect effect)
    {
        using (EffectEditorWindow editor = new(effect, changed, look))
            editor.ShowDialog(this);

        Refilled();
    }

    private void Delete(ParticleEffect effect)
    {
        if (ChoiceWindow.Ask(this, "Delete effect", $"Delete \"{effect.Name}\"? Its picture file stays where it is.", "Delete", "Keep") != 0)
            return;

        Remove(effect);
    }

    internal void Remove(ParticleEffect effect)
    {
        look.Effects.Remove(effect);
        string was = "custom:" + effect.Id;
        look.OnMove = look.OnMove == was ? "none" : look.OnMove;
        look.OnClick = look.OnClick == was ? "none" : look.OnClick;
        look.OnRelease = look.OnRelease == was ? "none" : look.OnRelease;
        look.OnDrag = look.OnDrag == was ? "none" : look.OnDrag;
        look.Always = look.Always == was ? "none" : look.Always;
        changed();
        Refilled();
    }

    private void Refilled()
    {
        foreach (Action refill in refills)
            refill();
    }

    private List<string> Choices() => Scenes.All.Select(s => "scene:" + s.Id).Concat(look.Files).ToList();

    private string Title(string what)
    {
        if (what.StartsWith("scene:", StringComparison.Ordinal))
            return Scenes.All.FirstOrDefault(s => "scene:" + s.Id == what).Name ?? what;

        string name = look.Titles.TryGetValue(what, out string? given) ? given : Path.GetFileName(what.TrimEnd((char)92));
        name = name.Length == 0 ? what : name;

        return File.Exists(what) || Directory.Exists(what) ? name : "(gone) " + name;
    }

    private static int Nearest(int[] values, int value) => Array.IndexOf(values, values.OrderBy(v => Math.Abs(v - value)).First());

    private void Pick(string what)
    {
        if (screen.Length == 0)
        {
            look.Shown = what;
            look.PerScreen.Clear();
        }
        else
            look.PerScreen[screen] = what;

        // (picking one means wanting to see it)
        look.On = true;
        on.Checked = true;
        changed();
        Mark();
    }

    // The tile of what shows (on the screen being chosen for).
    private void Mark()
    {
        string shown = screen.Length > 0 && look.PerScreen.TryGetValue(screen, out string? own) ? own : look.Shown;
        grid.Selected = Choices().IndexOf(shown);
    }

    private void Fill()
    {
        SceneColours colours = SceneColours.From(look);
        List<IconItem> items = new();

        foreach (string what in Choices())
        {
            IconItem item = new(what, Title(what), "", MenuSkin.Accent);

            if (what.StartsWith("scene:", StringComparison.Ordinal))
                pictures[what] = Scenes.Thumbnail(what["scene:".Length..], 384, 216, colours);

            item.Picture = pictures.GetValueOrDefault(what);
            items.Add(item);
        }

        grid.SetItems(items);
        Mark();
        Previews(items.Where(i => i.Picture == null && (File.Exists(i.Id) || Directory.Exists(i.Id))).ToList());
    }

    // Windows' own previews of the user's files, one after another off the window's thread (a video's takes a moment).
    private void Previews(List<IconItem> waiting)
    {
        if (waiting.Count == 0)
            return;

        Thread worker = new(() =>
        {
            foreach (IconItem item in waiting)
            {
                Bitmap? picture = IconCache.Thumbnail(item.Id, 256);

                if (picture == null || IsDisposed || !IsHandleCreated)
                    continue;

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        pictures[item.Id] = item.Picture = picture;
                        grid.Invalidate();
                    }));
                }
                catch (InvalidOperationException)
                {
                    return;        // (the window has been closed)
                }
            }
        }) { IsBackground = true, Name = "Background previews" };
        worker.SetApartmentState(ApartmentState.STA);

        if (IsHandleCreated)
            worker.Start();
        else
            Shown += (_, _) => worker.Start();
    }

    private void Recoloured()
    {
        changed();
        Fill();
    }

    private void AddFiles()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "Pictures and videos for the background",
            Multiselect = true,
            Filter = "Pictures and videos|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff;*.jfif;*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.webm|All files|*.*"
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
            Add(dialog.FileNames);
    }

    private void AddFolder()
    {
        using FolderBrowserDialog dialog = new() { Description = "A folder of pictures and videos to show one after another" };

        if (dialog.ShowDialog(this) == DialogResult.OK)
            Add(new[] { dialog.SelectedPath });
    }

    /// <summary>Puts these on the list and shows the first of them.</summary>
    internal void Add(IEnumerable<string> paths)
    {
        List<string> usable = paths.Select(Resolve).OfType<string>().Where(WallpaperContent.CanShow).ToList();

        if (usable.Count == 0)
            return;

        foreach (string path in usable.Where(p => !look.Files.Contains(p, StringComparer.OrdinalIgnoreCase)))
            look.Files.Add(path);

        Pick(usable[0]);
        Refill();
    }

    internal void Forget(string path)
    {
        look.Files.RemoveAll(f => f.Equals(path, StringComparison.OrdinalIgnoreCase));

        if (look.Shown == path)
            look.Shown = "scene:aurora";

        if (look.AwayShown == path)
            look.AwayShown = "scene:clock";

        foreach (string device in look.PerScreen.Where(p => p.Value == path).Select(p => p.Key).ToList())
            look.PerScreen.Remove(device);

        changed();
        Refill();
    }

    // The tiles and the "when away" list again.
    private void Refill()
    {
        List<string> all = Choices();
        away.Items.Clear();
        away.Items.AddRange(all.Select(Title));
        away.SelectedIndex = Math.Max(0, all.IndexOf(look.AwayShown));
        Fill();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);

        steamWait.Dispose();
        foreach (Image picture in pictures.Values)
            picture.Dispose();

        pictures.Clear();
    }
}
