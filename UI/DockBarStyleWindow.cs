namespace UtilMaster3000;

// ======================================================
// DESKTOP BAR STYLE EDITOR  (right-click the bar > Bar style, or Style > Desktop bar style)
// Where the bar is, how big, how see-through, its colours, how it behaves, and what is on it and in which order.
// Every change shows on the bar at once.
// ======================================================

internal sealed class DockBarStyleWindow : MenuWindow
{
    private static readonly string[] Edges = { "top", "bottom", "left", "right" };

    private readonly DockBarSettings look;
    private readonly Action changed;      // apply and remember
    private readonly Action live;         // apply only, while something is dragged
    private readonly Panel parts = new() { AutoSize = true, Dock = DockStyle.Top };

    public DockBarStyleWindow(DockBarSettings look, Action live, Action changed) : base("Desktop bar style", new Size(560, 660))
    {
        this.look = look;
        this.changed = changed;
        this.live = live;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;

        Rows.Head("PLACE");
        Rows.Drop("Dock to", new[] { "the top", "the bottom", "the left side", "the right side", "nowhere (floating)" }, look.Floating ? 4 : Math.Max(0, Array.IndexOf(Edges, look.Edge)),
            i =>
            {
                look.Floating = i == 4;

                if (i < 4)
                    look.Edge = Edges[i];

                changed();
            });
        Rows.Hint("Or drag the bar itself by its dots (or an empty part): near an edge it snaps to its start, middle or end. Drag its ends to change its length.", 40);
        Rows.Slider("Length", 20, 100, look.LengthPercent, v => { look.LengthPercent = v; look.LengthPx = 0; look.Fit = false; live(); }, v => v + "% of the edge", changed);
        Rows.Drop("Position", new[] { "at the start", "in the middle", "at the end", "where you dragged it" }, look.Along switch { "start" => 0, "end" => 2, "custom" => 3, _ => 1 },
            i => { look.Along = i == 0 ? "start" : i == 2 ? "end" : i == 3 ? "custom" : "center"; changed(); });
        Rows.Drop("Fit", new[] { "along the whole edge", "only as long as what is on it" }, look.Fit ? 1 : 0, i => { look.Fit = i == 1; changed(); });

        if (Screen.AllScreens.Length > 1)
        {
            Rows.Drop("Screen", Screen.AllScreens.Select((s, i) => i == 0 ? "screen 1 (main)" : $"screen {i + 1}"), Math.Clamp(look.Monitor, 0, Screen.AllScreens.Length - 1),
                i => { look.Monitor = i; changed(); });
        }

        Rows.Slider("Gap to edge", 0, 40, look.Gap, v => { look.Gap = v; live(); }, v => v + " px", changed);

        Rows.Head("LOOK");
        Rows.Hint("On the bar itself: drag things to move them, drag its inner edge or hold Ctrl and turn the wheel to size it, right-click for more.", 40);
        Rows.Slider("Size", 12, 80, look.IconSize, v => { look.IconSize = v; live(); }, v => v + " px", changed);
        Rows.Slider("Corners", 0, 30, look.Radius, v => { look.Radius = v; live(); }, v => v == 0 ? "square" : v + " px", changed);
        Rows.Slider("Visible", 30, 100, look.Opacity, v => { look.Opacity = v; live(); }, v => v + "%", changed);
        Rows.Slider("Text size", 60, 180, look.TextPercent, v => { look.TextPercent = v; live(); }, v => v + "%", changed);
        Rows.Toggle("Scale", "Bigger on a taller screen", look.AutoScale, on => { look.AutoScale = on; changed(); });
        Rows.Slider("Spacing", 2, 24, look.Spacing, v => { look.Spacing = v; live(); }, v => v + " px", changed);
        ColourRow("Background", () => look.Back, v => look.Back = v, MenuSkin.Back, live, changed);
        ColourRow("Icons and text", () => look.Ink, v => look.Ink = v, MenuSkin.Strong, live, changed);
        ColourRow("Accent", () => look.Accent, v => look.Accent = v, MenuSkin.Accent, live, changed);

        Rows.Head("BEHAVIOUR");
        Rows.Toggle("Auto-hide", "Show when the mouse is at the edge", look.AutoHide, on => { look.AutoHide = on; changed(); });
        Rows.Slider("Comes at", 1, 120, look.Reveal, v => { look.Reveal = v; live(); }, v => v + " px near", changed);
        Rows.Slider("Opens after", 0, 3000, look.OpenDelay, v => { look.OpenDelay = v; live(); }, v => v == 0 ? "at once" : (v / 1000.0).ToString("0.0") + " s near", changed);
        Rows.Slider("Goes after", 0, 3000, look.HideDelay, v => { look.HideDelay = v; live(); }, v => v == 0 ? "at once" : (v / 1000.0).ToString("0.0") + " s", changed);
        Rows.Slider("Peeks out", 0, 10, look.Peek, v => { look.Peek = v; live(); }, v => v == 0 ? "nothing" : v + " px", changed);
        string[] modes = { "space", "dodge", "over" };
        Rows.Drop("Windows", new[] { "never under the bar (own space)", "hide when one is maximised", "bar stays on top" },
            Math.Max(0, Array.IndexOf(modes, look.Windows)), i => { look.Windows = modes[i]; changed(); });
        Rows.Toggle("Full screen", "Hide over full-screen apps", look.HideForFullscreen, on => { look.HideForFullscreen = on; changed(); });
        Rows.Toggle("Clock", "24 hour clock", look.Clock24, on => { look.Clock24 = on; changed(); });
        Rows.Toggle("", "Show seconds", look.Seconds, on => { look.Seconds = on; changed(); });
        Rows.Toggle("", "Show the date", look.Date, on => { look.Date = on; changed(); });

        Rows.Head("FAVOURITES");
        Rows.Slider("How many", 1, 30, look.FavouritesShown, v => { look.FavouritesShown = v; live(); }, v => v.ToString(), changed);
        Rows.Toggle("Names", "Show their names", look.FavouriteNames, on => { look.FavouriteNames = on; changed(); });

        Rows.Row("Places", Secondary("Put everything back where it started", () => { look.Order.Clear(); look.Slots.Clear(); changed(); BeginInvoke(new Action(ListParts)); }), 40);

        Rows.Head("ON THE BAR  (tick to show, arrows to move)");
        Place(Rows.Table);
        Place(parts);
        parts.BringToFront();
        ListParts();

        Footer(new[] { Primary("Done", Close) }, rightToLeft: true);
        Body.AutoScrollMinSize = Size.Empty;   // only up and down: the rows take the window's width
    }

    // One line per thing the bar can hold: a tick and two arrows.
    private void ListParts()
    {
        parts.SuspendLayout();

        foreach (Control old in parts.Controls.Cast<Control>().ToList())
            old.Dispose();

        RowBuilder rows = new(this, 24);
        List<string> order = MainForm.BarOrder(look).ToList();

        for (int i = 0; i < order.Count; i++)
        {
            string id = order[i];
            int at = i;

            FlowLayoutPanel line = new() { WrapContents = false };
            CheckBox show = RowBuilder.Check(MainForm.BarParts.First(p => p.Id == id).Name, !look.Off.Contains(id));
            show.Size = new Size(MenuSkin.Scale(320), MenuSkin.Scale(26));
            show.CheckedChanged += (_, _) =>
            {
                look.Off.Remove(id);

                if (!show.Checked)
                    look.Off.Add(id);

                changed();
            };

            line.Controls.Add(show);
            line.Controls.Add(Arrow("▲", at, -1, order));
            line.Controls.Add(Arrow("▼", at, 1, order));
            rows.Wide(line, 34);
        }

        rows.Table.Dock = DockStyle.Top;
        parts.Controls.Add(rows.Table);
        parts.ResumeLayout(true);
    }

    private Control Arrow(string text, int at, int way, List<string> order)
    {
        MenuButton b = Secondary(text, () =>
        {
            int to = at + way;

            if (to < 0 || to >= order.Count)
                return;

            (order[at], order[to]) = (order[to], order[at]);
            look.Order = order;
            changed();
            BeginInvoke(new Action(ListParts));
        });

        b.AutoSize = false;
        b.Size = new Size(MenuSkin.Scale(34), MenuSkin.Scale(26));

        return b;
    }
}
