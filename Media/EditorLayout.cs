using System.Text.Json;

namespace UtilMaster3000;

// ======================================================
// EDITOR LAYOUT
// Where the editor's three side panels are: the tools (media, text, effects ...), the details of the selected clip and
// the timeline. Each one sits on an edge of the window (left, right, top or bottom), can be hidden, has its own size,
// and a rank that says how far out it sits (0 = the outermost, against the window's edge). The player fills what is left.
//
//   EditorLayout layout = EditorLayout.Parse(settings.EditorLook.Layout, settings);   settings.EditorLook.Layout = layout.ToJson();
// ======================================================

internal sealed class PanelPlace
{
    public string Side { get; set; } = "left";     // left, right, top, bottom
    public int Rank { get; set; }
    public bool Shown { get; set; } = true;
    public int Size { get; set; } = 300;           // width (left / right) or height (top / bottom)

    public PanelSide AsSide => Side switch { "right" => PanelSide.Right, "top" => PanelSide.Top, "bottom" => PanelSide.Bottom, _ => PanelSide.Left };

    public bool Sideways => Side is "left" or "right";

    public PanelPlace Copy() => new() { Side = Side, Rank = Rank, Shown = Shown, Size = Size };
}

internal sealed class EditorLayout
{
    public const string Tools = "tools";
    public const string Details = "details";
    public const string Timeline = "timeline";

    public static readonly string[] Ids = { Timeline, Tools, Details };
    public static readonly string[] Names = { "Timeline", "Tools (media, text, effects)", "Details of the selection" };
    public static readonly string[] Sides = { "left", "right", "top", "bottom" };

    public Dictionary<string, PanelPlace> Panels { get; set; } = new();

    /// <summary>The usual CapCut-like arrangement: tools left, details right, timeline along the bottom.</summary>
    public static EditorLayout Default(AppSettings settings) => new()
    {
        Panels =
        {
            [Timeline] = new PanelPlace { Side = "bottom", Rank = 0, Size = Math.Clamp(settings.EditorTimelineHeight, 140, 700) },
            [Tools] = new PanelPlace { Side = "left", Rank = 1, Size = Math.Clamp(settings.EditorLeftWidth, 240, 800) },
            [Details] = new PanelPlace { Side = "right", Rank = 2, Size = Math.Clamp(settings.EditorRightWidth, 240, 700) }
        }
    };

    public static EditorLayout Parse(string json, AppSettings settings)
    {
        EditorLayout layout = Default(settings);

        if (json.Length == 0)
            return layout;

        try
        {
            EditorLayout? saved = JsonSerializer.Deserialize<EditorLayout>(json);

            foreach (string id in Ids)
            {
                if (saved?.Panels.TryGetValue(id, out PanelPlace? place) == true && Sides.Contains(place.Side))
                {
                    place.Size = Math.Clamp(place.Size, 120, 1200);
                    layout.Panels[id] = place;
                }
            }
        }
        catch
        {
            // A damaged layout: the usual one.
        }

        return layout;
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    public PanelPlace this[string id] => Panels[id];

    /// <summary>The panels from the innermost to the outermost (the order they are docked in is the reverse).</summary>
    public IEnumerable<string> InnerToOuter() => Ids.OrderByDescending(id => Panels[id].Rank);

    /// <summary>Put a panel on another edge, as the outermost one there.</summary>
    public void Move(string id, string side)
    {
        PanelPlace place = Panels[id];
        place.Side = side;
        place.Shown = true;
        place.Rank = Panels.Values.Min(p => p.Rank) - 1;
        place.Size = side is "left" or "right" ? Math.Max(place.Size, 260) : Math.Min(Math.Max(place.Size, 180), 420);
        Renumber();
    }

    /// <summary>Swap a panel with the next one further out (or in).</summary>
    public void Shift(string id, int step)
    {
        string[] order = Ids.OrderBy(i => Panels[i].Rank).ToArray();
        int at = Array.IndexOf(order, id), to = at + step;

        if (to < 0 || to >= order.Length)
            return;

        (Panels[order[at]].Rank, Panels[order[to]].Rank) = (Panels[order[to]].Rank, Panels[order[at]].Rank);
        Renumber();
    }

    private void Renumber()
    {
        int n = 0;

        foreach (string id in Ids.OrderBy(i => Panels[i].Rank))
            Panels[id].Rank = n++;
    }
}
