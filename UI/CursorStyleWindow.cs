using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using UtilMaster3000.Ui;

namespace UtilMaster3000;

// ======================================================
// CURSOR EFFECTS SETTINGS  (Setup > Cursor effects)
// Click effects, halo, trail and your own pointers; everything applies as it is changed.
// ======================================================

internal sealed class CursorStyleWindow : MenuWindow
{
    private static readonly string[] Halos = { "off", "always", "pressed" };
    private static readonly string[] Looks = { "arrow", "dot", "ring", "cross", "files" };
    private static readonly string[] Spots = { "corner", "centre" };
    private static readonly string[] Motions = { "grow", "spin", "float", "still" };
    private const string Pictures = "Pictures|*.png;*.gif;*.jpg;*.jpeg;*.bmp;*.ico";

    /// <summary>True when the window closed to be opened again (everything was put back to how it started).</summary>
    public bool Again { get; private set; }

    public CursorStyleWindow(CursorSettings look, Action changed, string shortcut) : base("Cursor effects", new Size(580, 680))
    {
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;

        // Choosing something of the pointers means wanting them.
        CheckBox? mine = null;

        void Pointers()
        {
            if (!look.Pointers && mine != null)
                mine.Checked = true;        // (its handler applies)
            else
                changed();
        }

        Rows.Head("EFFECTS");
        Rows.Toggle("Effects", "Show them (shortcut: " + shortcut + ")", look.On, on => { look.On = on; changed(); });
        Rows.Toggle("Full screen", "Also over full-screen games and videos", look.InGames, on => { look.InGames = on; changed(); });
        Rows.Hint("They are drawn on the screen itself, so screen recordings show them too.", 40);

        Rows.Head("CLICKS");
        Rows.Toggle("Clicks", "Draw something where you click", look.Clicks, on => { look.Clicks = on; changed(); });
        ThemedDropDown shape = Rows.Drop("Shape", new[] { "ripple", "pulse", "burst", "sparks", "target", "your picture" },
            Math.Max(0, Array.IndexOf(PointerEffects.ClickStyles, look.Style)), i => { look.Style = PointerEffects.ClickStyles[i]; changed(); });

        // A picture for a button; choosing one picks the "your picture" shape.
        void PictureRow(string label, Func<string> get, Action<string> set, string none) =>
            FileRow(label, get, none, Pictures, file =>
            {
                set(file);

                if (file.Length > 0)
                {
                    look.Style = "picture";
                    look.Clicks = true;
                    shape.SelectedIndex = Array.IndexOf(PointerEffects.ClickStyles, "picture");
                }

                changed();
            });

        PictureRow("Picture", () => look.LeftPicture, v => look.LeftPicture = v, "-");
        PictureRow("Right's picture", () => look.RightPicture, v => look.RightPicture = v, "same as the left");
        PictureRow("Middle's picture", () => look.MiddlePicture, v => look.MiddlePicture = v, "same as the left");
        Rows.Drop("It moves", new[] { "grows", "spins", "floats up", "stays" }, Math.Max(0, Array.IndexOf(Motions, look.PictureMotion)),
            i => { look.PictureMotion = Motions[i]; changed(); });
        Rows.Hint("A picture of your own (an animated GIF plays too). Size and Lasts below apply to it.", 40);
        ColourRow("Left button", () => look.Left, v => look.Left = v, MenuSkin.Accent, changed, changed);
        ColourRow("Right button", () => look.Right, v => look.Right = v, MenuSkin.Accent, changed, changed);
        ColourRow("Middle button", () => look.Middle, v => look.Middle = v, MenuSkin.Accent, changed, changed);
        Rows.Slider("Size", 10, 120, look.Size, v => look.Size = v, v => v + " px", changed);
        Rows.Slider("Lasts", 120, 1500, look.Ms, v => look.Ms = v, v => v + " ms", changed);
        Rows.Slider("Thickness", 1, 12, look.Thickness, v => look.Thickness = v, v => v + " px", changed);
        Rows.Slider("Visible", 10, 100, look.Opacity, v => look.Opacity = v, v => v + "%", changed);

        Rows.Head("HALO");
        Rows.Drop("Halo", new[] { "off", "always around the pointer", "while a button is held" }, Math.Max(0, Array.IndexOf(Halos, look.Halo)),
            i => { look.Halo = Halos[i]; changed(); });
        ColourRow("Colour", () => look.HaloColour, v => look.HaloColour = v, MenuSkin.Accent, changed, changed);
        Rows.Slider("Size", 10, 100, look.HaloSize, v => look.HaloSize = v, v => v + " px", changed);
        Rows.Slider("Visible", 5, 90, look.HaloOpacity, v => look.HaloOpacity = v, v => v + "%", changed);

        Rows.Head("TRAIL");
        Rows.Toggle("Trail", "A tail behind the pointer", look.Trail, on => { look.Trail = on; changed(); });
        ColourRow("Colour", () => look.TrailColour, v => look.TrailColour = v, MenuSkin.Accent, changed, changed);
        Rows.Slider("Width", 2, 30, look.TrailSize, v => look.TrailSize = v, v => v + " px", changed);
        Rows.Slider("Length", 80, 900, look.TrailMs, v => look.TrailMs = v, v => v + " ms", changed);
        Rows.Slider("Visible", 10, 100, look.TrailOpacity, v => look.TrailOpacity = v, v => v + "%", changed);

        Rows.Head("MOUSE POINTER");
        mine = Rows.Toggle("My pointers", "Replace Windows' pointers while the program runs", look.Pointers, on => { look.Pointers = on; changed(); });
        Rows.Drop("Look", new[] { "arrow in my colour", "dot", "ring", "crosshair", "only my own files" }, Math.Max(0, Array.IndexOf(Looks, look.PointerLook)),
            i => { look.PointerLook = Looks[i]; Pointers(); });
        ColourRow("Colour", () => look.PointerColour, v => look.PointerColour = v, MenuSkin.Accent, () => { }, changed);
        Rows.Slider("Size", 24, 128, look.PointerSize, v => look.PointerSize = v, v => v + " px", changed);
        Dictionary<string, Action> shown = new();

        // The arrow is the everyday pointer: its picture is chosen right here (the others are further down).
        shown["main"] = FileRow("Your picture", () => look.Files.GetValueOrDefault("arrow", ""), "-",
            "Pointers and pictures|*.cur;*.ani;*.ico;*.png;*.bmp;*.gif;*.jpg;*.jpeg", file =>
            {
                if (file.Length == 0)
                {
                    look.Files.Remove("arrow");
                    changed();
                }
                else
                {
                    look.Files["arrow"] = file;
                    Pointers();
                }

                foreach (Action show in shown.Values)
                    show();
            });
        Rows.Drop("It clicks at", new[] { "its top left corner", "its middle" }, Math.Max(0, Array.IndexOf(Spots, look.PictureClicksAt)),
            i => { look.PictureClicksAt = Spots[i]; Pointers(); });
        Rows.Hint("Windows' own settings are not touched: closing the program brings your usual pointers back.", 40);

        Rows.Head("MY OWN POINTER FILES");
        Rows.Hint("A .cur or .ani pointer, or any picture, for each kind. A file wins over the drawn look.", 40);

        Dictionary<string, Label> names = new();

        void ShowNames()
        {
            foreach ((string id, Label label) in names)
                label.Text = look.Files.TryGetValue(id, out string? file) ? Path.GetFileName(file) : "-";

            shown["main"]();
        }

        MenuButton folder = Secondary("Choose a folder...", () =>
        {
            using FolderBrowserDialog dialog = new() { Description = "A folder of pointers (named like Normal, Link, Text, Busy ...)" };

            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            Dictionary<string, string> found = SystemCursors.Match(Directory.EnumerateFiles(dialog.SelectedPath));

            if (found.Count == 0)
            {
                ChoiceWindow.Ask(this, "No pointers found", "No file in that folder is named like a pointer. Choose them one by one below.", "Ok");
                return;
            }

            look.Files = found;
            ShowNames();
            Pointers();
        });
        folder.Glyph = "";
        FlowLayoutPanel whole = new() { WrapContents = false };
        whole.Controls.Add(folder);
        Rows.Row("A whole set", whole, 40);

        foreach ((string id, string name, _, _) in SystemCursors.Roles.OrderBy(r => r.Id != "arrow").ThenBy(r => r.Id != "hand").ThenBy(r => r.Id != "text"))
        {
            Panel line = new();
            Label file = new() { AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            MenuButton pick = Secondary("Choose...", () =>
            {
                using OpenFileDialog dialog = new() { Filter = "Pointers and pictures|*.cur;*.ani;*.ico;*.png;*.bmp;*.gif;*.jpg;*.jpeg", Title = name + " pointer" };

                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return;

                look.Files[id] = dialog.FileName;
                ShowNames();
                Pointers();
            });
            MenuButton none = Secondary("Clear", () =>
            {
                if (look.Files.Remove(id))
                {
                    ShowNames();
                    changed();
                }
            });
            pick.Dock = DockStyle.Right;
            none.Dock = DockStyle.Right;
            line.Controls.Add(file);
            line.Controls.Add(pick);
            line.Controls.Add(none);
            names[id] = file;
            Rows.Row(name, line, 38);
        }

        ShowNames();

        Place(Rows.Table);
        Footer(new[]
        {
            Primary("Done", Close),
            Secondary("Start over", () =>
            {
                CursorSettings fresh = new();

                foreach (System.Reflection.PropertyInfo p in typeof(CursorSettings).GetProperties())
                    p.SetValue(look, p.GetValue(fresh));

                changed();
                Again = true;
                Close();
            })
        }, rightToLeft: true);
        Body.AutoScrollMinSize = Size.Empty;
    }

    // A file's name with Choose and Clear; returns what shows the name again.
    private Action FileRow(string label, Func<string> get, string none, string filter, Action<string> chosen)
    {
        Panel line = new();
        Label name = new() { AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        void Show_() => name.Text = get() is { Length: > 0 } file ? Path.GetFileName(file) : none;

        MenuButton pick = Secondary("Choose...", () =>
        {
            using OpenFileDialog dialog = new() { Filter = filter, Title = label };

            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            chosen(dialog.FileName);
            Show_();
        });
        MenuButton clear = Secondary("Clear", () =>
        {
            chosen("");
            Show_();
        });
        pick.Dock = DockStyle.Right;
        clear.Dock = DockStyle.Right;
        line.Controls.Add(name);
        line.Controls.Add(pick);
        line.Controls.Add(clear);
        Rows.Row(label, line, 38);
        Show_();

        return Show_;
    }
}
