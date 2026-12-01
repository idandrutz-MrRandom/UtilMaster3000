using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR MODEL  (a project, like CapCut's)
// A project has lanes (tracks): the main video lane, overlay lanes (pictures / videos on top), text and
// sticker lanes, and sound lanes. Each lane holds items. The main lane has no gaps (cutting or deleting
// closes the space; a transition overlaps two neighbours). Items on other lanes sit wherever they are put.
// Every edit can be undone, and the project can be saved.
//
//   EditProject p = new();  p.AddMain(item);  p.Split(item, 12.5);  p.Active(12.5);
// ======================================================

internal enum ItemKind
{
    Video,
    Image,
    Text,
    Sticker,
    Audio
}

internal enum LaneKind
{
    Main,
    Overlay,
    Text,
    Audio
}

internal sealed class EditItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public ItemKind Kind { get; set; }
    public string Path { get; set; } = "";

    // ---- time
    public double Start { get; set; }              // timeline seconds (the main lane works this out itself)
    public double In { get; set; }                 // seconds of the source file
    public double Out { get; set; }
    public double Duration { get; set; } = 3;      // pictures, text and stickers last this long
    public double Speed { get; set; } = 1;

    // ---- picture
    public int Scale { get; set; } = 100;          // percent of the frame
    public int PosX { get; set; }                  // -100..100, percent of the frame width / height
    public int PosY { get; set; }
    public int Rotation { get; set; }              // degrees, clockwise
    public int Opacity { get; set; } = 100;
    public bool FlipHorizontal { get; set; }
    public bool FlipVertical { get; set; }
    public bool Reverse { get; set; }
    public bool Stabilize { get; set; }

    // ---- colour
    public int Brightness { get; set; }            // -100..100
    public int Contrast { get; set; } = 100;       // 0..200
    public int Saturation { get; set; } = 100;     // 0..200
    public int Sharpness { get; set; }             // 0..100
    public int Vignette { get; set; }              // 0..100
    public int Temperature { get; set; }           // -100 cool .. 100 warm
    public int Blur { get; set; }                  // 0..100
    public string Filter { get; set; } = "";       // a preset look (see EditorCatalog.Filters)
    public int FilterAmount { get; set; } = 100;
    public string Effect { get; set; } = "";       // see EditorCatalog.Effects
    public int EffectAmount { get; set; } = 50;
    public double EffectFrom { get; set; }         // where the effect starts, seconds into the clip
    public double EffectTo { get; set; }           // where it ends (0 = the end of the clip)

    // ---- keep quality (compress leaves this stretch sharp; 0 = off, 1 high, 2 very high, 3 near lossless)
    public int KeepQuality { get; set; }
    public double KeepFrom { get; set; }           // seconds into the clip
    public double KeepTo { get; set; }             // 0 = the end of the clip

    // ---- green screen
    public bool ChromaKey { get; set; }
    public string KeyColor { get; set; } = "#00FF00";
    public int KeySimilarity { get; set; } = 30;

    // ---- sound
    public int Volume { get; set; } = 100;         // 0..200
    public double FadeIn { get; set; }
    public double FadeOut { get; set; }

    // ---- animation and transition
    public string AnimIn { get; set; } = "";       // see EditorCatalog.AnimationsIn
    public string AnimOut { get; set; } = "";
    public string Transition { get; set; } = "";   // between this item and the next one of the main lane
    public double TransitionLength { get; set; } = 0.5;

    // ---- text and stickers
    public string Text { get; set; } = "";
    public string Font { get; set; } = "Segoe UI";
    public int TextSize { get; set; } = 8;         // percent of the frame height
    public string TextColor { get; set; } = "#FFFFFF";
    public bool Bold { get; set; } = true;
    public bool Outline { get; set; } = true;
    public bool Shadow { get; set; }
    public bool Box { get; set; }
    public string BoxColor { get; set; } = "#000000";
    public string Emoji { get; set; } = "";

    /// <summary>What ffmpeg found in the source file (not saved).</summary>
    [JsonIgnore] public MediaInfo? Info { get; set; }

    [JsonIgnore] public bool IsMedia => Kind is ItemKind.Video or ItemKind.Audio;

    /// <summary>Seconds this item lasts on the timeline.</summary>
    [JsonIgnore]
    public double Length => IsMedia ? Math.Max(0.05, (Out - In) / Math.Max(Speed, 0.05)) : Math.Max(0.1, Duration);

    [JsonIgnore] public double End => Start + Length;

    /// <summary>The stretch of the clip the effect works on, in seconds from the clip's start.</summary>
    public (double From, double To) EffectSpan()
    {
        double from = Math.Clamp(EffectFrom, 0, Math.Max(0, Length - 0.1));
        double to = EffectTo > from + 0.05 ? Math.Min(EffectTo, Length) : Length;
        return (from, to);
    }

    /// <summary>The stretch of the clip that keeps its quality when compressing, in seconds from the clip's start.</summary>
    public (double From, double To) KeepSpan()
    {
        double from = Math.Clamp(KeepFrom, 0, Math.Max(0, Length - 0.1));
        double to = KeepTo > from + 0.05 ? Math.Min(KeepTo, Length) : Length;
        return (from, to);
    }

    [JsonIgnore]
    public string Name => Kind switch
    {
        ItemKind.Text => Text.Length > 0 ? Text.Split('\n')[0] : "Text",
        ItemKind.Sticker => Emoji,
        _ => System.IO.Path.GetFileNameWithoutExtension(Path)
    };

    /// <summary>Stretches of the clip that are louder or quieter than the rest (from / to in seconds from the clip's start).</summary>
    public List<VolumeSegment> Segments { get; set; } = new();

    /// <summary>The extra volume at a second of the clip, as a multiplier (1 = none): the parts that cover it multiply.</summary>
    public double SegmentGain(double offset)
    {
        double gain = 1;

        foreach (VolumeSegment s in Segments)
            if (offset >= s.From && offset < s.To)
                gain *= s.Percent / 100.0;

        return gain;
    }

    /// <summary>The loudest the parts make this clip (1 when none is louder).</summary>
    public double SegmentPeak() => Segments.Count == 0 ? 1 : Math.Max(1, Segments.Max(s => s.Percent / 100.0));

    public EditItem Copy()
    {
        EditItem c = (EditItem)MemberwiseClone();
        c.Id = Guid.NewGuid().ToString("N")[..8];
        c.Segments = Segments.Select(s => new VolumeSegment { From = s.From, To = s.To, Percent = s.Percent }).ToList();
        return c;
    }
}

/// <summary>A louder or quieter part of a clip.</summary>
internal sealed class VolumeSegment
{
    public double From { get; set; }
    public double To { get; set; }

    /// <summary>The volume of the part as a percent of the clip's volume (150 = louder, 50 = quieter).</summary>
    public int Percent { get; set; } = 100;
}

internal sealed class EditLane
{
    public LaneKind Kind { get; set; }
    public List<EditItem> Items { get; set; } = new();
    public bool Muted { get; set; }
    public bool Hidden { get; set; }
}

internal sealed class EditProject
{
    private const double Smallest = 0.1;
    private const int MaxUndo = 60;

    private readonly Stack<string> undo = new();
    private readonly Stack<string> redo = new();

    public List<EditLane> Lanes { get; private set; } = Fresh();

    /// <summary>The picture shape: 0:0 = like the first clip.</summary>
    public int AspectW { get; set; }
    public int AspectH { get; set; }

    /// <summary>What shows around a picture that does not fill the frame: a blurred copy of it, or a plain colour.</summary>
    public bool BlurBackground { get; set; } = true;
    public string BackgroundColor { get; set; } = "#000000";

    public event Action? Changed;

    public static List<EditLane> Fresh() => new()
    {
        new EditLane { Kind = LaneKind.Main },
        new EditLane { Kind = LaneKind.Overlay },
        new EditLane { Kind = LaneKind.Text },
        new EditLane { Kind = LaneKind.Audio }
    };

    public EditLane Main => Lanes[0];

    public IEnumerable<EditItem> AllItems => Lanes.SelectMany(l => l.Items);

    public double TotalLength => Lanes.SelectMany(l => l.Items).Select(i => i.End).DefaultIfEmpty(0).Max();

    public bool IsEmpty => !AllItems.Any();

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    public int LaneOf(EditItem item) => Lanes.FindIndex(l => l.Items.Contains(item));

    // ---------------------------------------------------------------- the main lane

    /// <summary>Puts the main lane's items one after another (a transition overlaps the next item).</summary>
    public void Reflow()
    {
        double at = 0;
        EditItem? previous = null;

        foreach (EditItem item in Main.Items)
        {
            if (previous != null)
                at -= OverlapWithNext(previous, item);

            item.Start = Math.Max(0, at);
            at = item.Start + item.Length;
            previous = item;
        }
    }

    /// <summary>How much two neighbours overlap for the transition after the first (never more than half of either).</summary>
    public static double OverlapWithNext(EditItem item, EditItem next)
    {
        if (item.Transition.Length == 0)
            return 0;

        return Math.Min(item.TransitionLength, Math.Min(item.Length, next.Length) / 2);
    }

    /// <summary>The main lane's item at a timeline second, and how far into it. The end belongs to the last item.</summary>
    public (int Index, double Offset) Locate(double t)
    {
        if (Main.Items.Count == 0)
            return (-1, 0);

        t = Math.Max(0, t);

        for (int i = 0; i < Main.Items.Count; i++)
        {
            EditItem item = Main.Items[i];

            if (t < item.End || i == Main.Items.Count - 1)
                return (i, Math.Clamp(t - item.Start, 0, item.Length));
        }

        return (Main.Items.Count - 1, Main.Items[^1].Length);
    }

    /// <summary>Everything on the timeline at a second (the topmost lanes last).</summary>
    public List<EditItem> Active(double t) =>
        AllItems.Where(i => t >= i.Start - 0.0001 && t < i.End).ToList();

    /// <summary>The second of the source file shown at a place inside an item.</summary>
    public static double SourceTime(EditItem item, double offset) => item.In + offset * item.Speed;

    // ---------------------------------------------------------------- undo

    private sealed class Snapshot
    {
        public List<EditLane> Lanes { get; set; } = new();
        public int AspectW { get; set; }
        public int AspectH { get; set; }
        public bool BlurBackground { get; set; }
        public string BackgroundColor { get; set; } = "#000000";
    }

    public string Signature() => Capture();

    private string Capture() => JsonSerializer.Serialize(new Snapshot
    {
        Lanes = Lanes, AspectW = AspectW, AspectH = AspectH, BlurBackground = BlurBackground, BackgroundColor = BackgroundColor
    });

    /// <summary>Call before every change (not for playback).</summary>
    public void Remember()
    {
        undo.Push(Capture());

        if (undo.Count > MaxUndo)
        {
            string[] keep = undo.Reverse().Skip(1).ToArray();
            undo.Clear();

            foreach (string s in keep)
                undo.Push(s);
        }

        redo.Clear();
    }

    private void Restore(string json)
    {
        Snapshot s = JsonSerializer.Deserialize<Snapshot>(json) ?? new Snapshot();

        // The probe results are not saved: take them from the items already known.
        Dictionary<string, MediaInfo?> known = AllItems.Where(i => i.Path.Length > 0).GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.First().Info);

        foreach (EditItem item in s.Lanes.SelectMany(l => l.Items))
            item.Info = item.Path.Length > 0 && known.TryGetValue(item.Path, out MediaInfo? info) ? info : null;

        Lanes = s.Lanes.Count > 0 ? s.Lanes : Fresh();
        AspectW = s.AspectW;
        AspectH = s.AspectH;
        BlurBackground = s.BlurBackground;
        BackgroundColor = s.BackgroundColor;
        Reflow();
        Changed?.Invoke();
    }

    public void Undo()
    {
        if (undo.Count == 0)
            return;

        redo.Push(Capture());
        Restore(undo.Pop());
    }

    public void Redo()
    {
        if (redo.Count == 0)
            return;

        undo.Push(Capture());
        Restore(redo.Pop());
    }

    private void Done()
    {
        Reflow();
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- edits

    public void AddMain(EditItem item, int? at = null)
    {
        Remember();
        Main.Items.Insert(Math.Clamp(at ?? Main.Items.Count, 0, Main.Items.Count), item);
        Done();
    }

    /// <summary>Puts an item on the first lane of its kind that is free at that time, or on a new lane.</summary>
    public EditItem Place(EditItem item, double start)
    {
        Remember();
        PlaceCore(item, start, -1, false);
        Done();
        return item;
    }

    /// <summary>The lane an item of this kind naturally goes on when nothing else is said.</summary>
    public static LaneKind DefaultLane(ItemKind kind) => kind switch
    {
        ItemKind.Audio => LaneKind.Audio,
        ItemKind.Text or ItemKind.Sticker => LaneKind.Text,
        _ => LaneKind.Overlay
    };

    /// <summary>Can a lane of this kind hold an item of that kind?</summary>
    public static bool Accepts(LaneKind lane, ItemKind item) => lane switch
    {
        LaneKind.Main => item is ItemKind.Video or ItemKind.Image,
        LaneKind.Overlay => item is ItemKind.Video or ItemKind.Image,
        LaneKind.Text => item is ItemKind.Text or ItemKind.Sticker or ItemKind.Image,
        LaneKind.Audio => item is ItemKind.Audio,
        _ => false
    };

    // Puts the item on the wanted lane when it fits there at that time, else on the first lane that has room, else on a new lane.
    private void PlaceCore(EditItem item, double start, int preferred, bool forceNew)
    {
        item.Start = Math.Max(0, start);
        LaneKind kind = preferred > 0 && preferred < Lanes.Count && Accepts(Lanes[preferred].Kind, item.Kind) ? Lanes[preferred].Kind : DefaultLane(item.Kind);
        EditLane? lane = null;

        if (!forceNew)
        {
            if (preferred > 0 && preferred < Lanes.Count && Lanes[preferred].Kind == kind && Free(Lanes[preferred], item, item.Start))
                lane = Lanes[preferred];

            lane ??= Lanes.Skip(1).FirstOrDefault(l => l.Kind == kind && Free(l, item, item.Start));
        }

        if (lane == null)
        {
            lane = new EditLane { Kind = kind };

            // Overlays go above the text lanes (and above older overlays), sound goes last.
            int index = kind == LaneKind.Overlay ? Lanes.FindIndex(l => l.Kind is LaneKind.Text) : Lanes.Count;
            Lanes.Insert(index < 1 ? Lanes.Count : index, lane);
        }

        lane.Items.Add(item);
    }

    // Empty extra lanes disappear, but there is always at least one overlay, one text and one sound lane to drop things on.
    private void TrimEmptyLanes()
    {
        for (int i = Lanes.Count - 1; i >= 1; i--)
        {
            if (Lanes[i].Items.Count == 0 && Lanes.Count(l => l.Kind == Lanes[i].Kind) > 1)
                Lanes.RemoveAt(i);
        }

        if (!Lanes.Any(l => l.Kind == LaneKind.Overlay))
            Lanes.Insert(1, new EditLane { Kind = LaneKind.Overlay });

        if (!Lanes.Any(l => l.Kind == LaneKind.Text))
            Lanes.Insert(Math.Max(1, Lanes.FindLastIndex(l => l.Kind == LaneKind.Overlay) + 1), new EditLane { Kind = LaneKind.Text });

        if (!Lanes.Any(l => l.Kind == LaneKind.Audio))
            Lanes.Add(new EditLane { Kind = LaneKind.Audio });
    }

    /// <summary>
    /// Puts an item (new, or from the media list) at a lane and time. Lane 0 is the main lane (it goes in by time);
    /// newLane starts a fresh layer. Returns false when that lane cannot hold it.
    /// </summary>
    public bool PlaceAt(EditItem item, int lane, double start, bool newLane)
    {
        LaneKind target = newLane || lane < 0 || lane >= Lanes.Count ? DefaultLane(item.Kind) : Lanes[lane].Kind;

        if (!Accepts(target, item.Kind))
        {
            lane = -1;
            newLane = false;
        }

        Remember();

        if (!newLane && lane == 0 && Accepts(LaneKind.Main, item.Kind))
            InsertMainByTime(item, start);
        else
            PlaceCore(item, start, newLane ? -1 : lane, newLane);

        Done();
        return true;
    }

    private void InsertMainByTime(EditItem item, double start)
    {
        double centre = start + item.Length / 2;
        int index = Main.Items.Count(o => o != item && o.Start + o.Length / 2 < centre);
        Main.Items.Insert(Math.Clamp(index, 0, Main.Items.Count), item);
    }

    /// <summary>
    /// Moves an item that is already on the timeline to another lane (or another time): onto the main lane (it goes in by
    /// time), onto an overlay / text / sound lane, or onto a brand new layer. Returns false when that lane cannot hold it.
    /// </summary>
    public bool Relocate(EditItem item, int toLane, double start, bool newLane, bool remember = true)
    {
        int from = LaneOf(item);

        if (from < 0)
            return false;

        LaneKind target = newLane ? DefaultLane(item.Kind) : toLane >= 0 && toLane < Lanes.Count ? Lanes[toLane].Kind : LaneKind.Main;

        if (!Accepts(target, item.Kind))
            return false;

        if (remember)
            Remember();
        Lanes[from].Items.Remove(item);

        if (!newLane && toLane == 0)
        {
            InsertMainByTime(item, start);
        }
        else
        {
            // A transition belongs to the main lane.
            item.Transition = "";
            PlaceCore(item, start, newLane ? -1 : toLane, newLane);
        }

        TrimEmptyLanes();
        Done();
        return true;
    }

    /// <summary>
    /// Moves an item along its own lane while it is being dragged (nothing is remembered for undo: the drag does that once).
    /// The main lane puts it in by time (the others shift); another lane moves it when the place is free. False = it stayed.
    /// </summary>
    public bool MoveAlong(EditItem item, double start)
    {
        int lane = LaneOf(item);

        if (lane < 0)
            return false;

        start = Math.Max(0, start);

        if (lane == 0)
        {
            int before = Main.Items.IndexOf(item);
            Main.Items.Remove(item);
            InsertMainByTime(item, start);

            if (Main.Items.IndexOf(item) == before)
                return false;
        }
        else
        {
            if (Math.Abs(item.Start - start) < 0.0005 || !Free(Lanes[lane], item, start))
                return false;

            item.Start = start;
        }

        Done();
        return true;
    }

    private static bool Free(EditLane lane, EditItem item, double start)
    {
        double end = start + item.Length;
        return lane.Items.All(o => o == item || o.End <= start + 0.001 || o.Start >= end - 0.001);
    }

    /// <summary>Cuts the item under the second in two (any lane). Returns the second half, or null.</summary>
    public EditItem? Split(EditItem item, double t)
    {
        double offset = t - item.Start;

        if (offset < Smallest || item.Length - offset < Smallest)
            return null;

        int lane = LaneOf(item);

        if (lane < 0)
            return null;

        Remember();
        EditItem second = item.Copy();

        if (item.IsMedia)
        {
            double cut = SourceTime(item, offset);
            second.In = cut;
            item.Out = cut;
        }
        else
        {
            second.Duration = item.Length - offset;
            item.Duration = offset;
        }

        // Louder / quieter parts stay on the same sound: the first half keeps what is before the cut, the second what is after.
        second.Segments = item.Segments
            .Where(s => s.To > offset)
            .Select(s => new VolumeSegment { From = Math.Max(0, s.From - offset), To = s.To - offset, Percent = s.Percent })
            .ToList();
        item.Segments = item.Segments
            .Where(s => s.From < offset)
            .Select(s => new VolumeSegment { From = s.From, To = Math.Min(s.To, offset), Percent = s.Percent })
            .ToList();

        second.Start = lane == 0 ? 0 : t;
        second.FadeIn = 0;
        item.FadeOut = 0;
        second.AnimIn = "";
        item.AnimOut = "";

        // The transition after the item now belongs to its second half.
        item.Transition = lane == 0 ? "" : item.Transition;

        Lanes[lane].Items.Insert(Lanes[lane].Items.IndexOf(item) + 1, second);
        Done();
        return second;
    }

    public void Remove(EditItem item)
    {
        int lane = LaneOf(item);

        if (lane < 0)
            return;

        Remember();
        Lanes[lane].Items.Remove(item);

        TrimEmptyLanes();

        Done();
    }

    public EditItem? Duplicate(EditItem item)
    {
        int lane = LaneOf(item);

        if (lane < 0)
            return null;

        EditItem copy = item.Copy();

        if (lane == 0)
        {
            Remember();
            Main.Items.Insert(Main.Items.IndexOf(item) + 1, copy);
            Done();
            return copy;
        }

        return Place(copy, item.End);
    }

    /// <summary>Moves a main lane item to another place in the order.</summary>
    public void MoveMain(int from, int to)
    {
        if (from < 0 || from >= Main.Items.Count || to < 0 || to >= Main.Items.Count || from == to)
            return;

        Remember();
        EditItem item = Main.Items[from];
        Main.Items.RemoveAt(from);
        Main.Items.Insert(to, item);
        Done();
    }

    /// <summary>Moves an item on a free lane to a new time (and lane when that one has room).</summary>
    public bool MoveFree(EditItem item, double start, int toLane, bool remember = true)
    {
        int from = LaneOf(item);

        if (from <= 0)
            return false;

        toLane = Math.Clamp(toLane, 1, Lanes.Count - 1);
        start = Math.Max(0, start);

        EditLane target = Lanes[toLane];

        if (target.Kind != Lanes[from].Kind || !Free(target, item, start))
        {
            target = Lanes[from];

            if (!Free(target, item, start))
                return false;
        }

        if (remember)
            Remember();

        Lanes[from].Items.Remove(item);
        item.Start = start;
        target.Items.Add(item);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Moves the start of an item (source seconds for media), keeping its end.</summary>
    public void TrimStart(EditItem item, double newStart, bool remember = true)
    {
        int lane = LaneOf(item);

        if (lane < 0)
            return;

        if (remember)
            Remember();

        if (item.IsMedia)
        {
            double limit = item.Out - Smallest * item.Speed;
            double clamped = Math.Clamp(newStart, 0, limit);
            double shift = (clamped - item.In) / item.Speed;
            item.In = clamped;

            if (lane > 0)
                item.Start += shift;
        }
        else
        {
            double end = item.End;
            double start = Math.Clamp(newStart, 0, end - Smallest);
            item.Duration = end - start;
            item.Start = start;
        }

        Done();
    }

    /// <summary>Moves the end of an item (source seconds for media), keeping its start.</summary>
    public void TrimEnd(EditItem item, double newEnd, bool remember = true)
    {
        if (remember)
            Remember();

        if (item.IsMedia)
        {
            double limit = item.Info?.Duration ?? double.MaxValue;
            item.Out = Math.Clamp(newEnd, item.In + Smallest * item.Speed, limit);
        }
        else
        {
            item.Duration = Math.Max(Smallest, newEnd - item.Start);
        }

        Done();
    }

    /// <summary>Changes something about an item (undoable).</summary>
    public void Edit(EditItem item, Action<EditItem> change, bool remember = true)
    {
        if (LaneOf(item) < 0)
            return;

        if (remember)
            Remember();

        change(item);
        Done();
    }

    public void SetCanvas(int w, int h)
    {
        Remember();
        AspectW = w;
        AspectH = h;
        Changed?.Invoke();
    }

    public void Clear()
    {
        Remember();
        Lanes = Fresh();
        Done();
    }

    // ---------------------------------------------------------------- saving

    private sealed class SavedProject
    {
        public int Version { get; set; } = 2;
        public List<EditLane> Lanes { get; set; } = new();
        public int AspectW { get; set; }
        public int AspectH { get; set; }
        public bool BlurBackground { get; set; } = true;
        public string BackgroundColor { get; set; } = "#000000";
    }

    public void Save(string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(new SavedProject
        {
            Lanes = Lanes, AspectW = AspectW, AspectH = AspectH, BlurBackground = BlurBackground, BackgroundColor = BackgroundColor
        }, new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>Loads a saved project; items whose file is gone are skipped (their names are returned).</summary>
    public List<string> Load(string path)
    {
        string json = File.ReadAllText(path);
        List<EditLane> lanes;
        SavedProject saved = new();

        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            JsonElement root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Array || root.TryGetProperty("Clips", out _))
            {
                // The first versions saved a plain list of clips (and later "Clips" with a song): they become the main lane.
                JsonElement clips = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("Clips");
                lanes = Fresh();

                foreach (JsonElement c in clips.EnumerateArray())
                {
                    lanes[0].Items.Add(new EditItem
                    {
                        Kind = ItemKind.Video,
                        Path = c.TryGetProperty("Path", out JsonElement p) ? p.GetString() ?? "" : "",
                        In = c.TryGetProperty("In", out JsonElement i) ? i.GetDouble() : 0,
                        Out = c.TryGetProperty("Out", out JsonElement o) ? o.GetDouble() : 0,
                        Speed = c.TryGetProperty("Speed", out JsonElement s) ? s.GetDouble() : 1,
                        Volume = c.TryGetProperty("Volume", out JsonElement v) ? v.GetInt32() : 100,
                        Rotation = c.TryGetProperty("Rotate", out JsonElement r) ? r.GetInt32() : 0,
                        FlipHorizontal = c.TryGetProperty("FlipHorizontal", out JsonElement fh) && fh.GetBoolean(),
                        FlipVertical = c.TryGetProperty("FlipVertical", out JsonElement fv) && fv.GetBoolean(),
                        FadeIn = c.TryGetProperty("FadeIn", out JsonElement fi) ? fi.GetDouble() : 0,
                        FadeOut = c.TryGetProperty("FadeOut", out JsonElement fo) ? fo.GetDouble() : 0,
                        Brightness = c.TryGetProperty("Brightness", out JsonElement b) ? b.GetInt32() : 0,
                        Contrast = c.TryGetProperty("Contrast", out JsonElement ct) ? ct.GetInt32() : 100,
                        Saturation = c.TryGetProperty("Saturation", out JsonElement sa) ? sa.GetInt32() : 100,
                        Reverse = c.TryGetProperty("Reverse", out JsonElement rv) && rv.GetBoolean()
                    });
                }

                if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("MusicPath", out JsonElement music) &&
                    music.GetString() is { Length: > 0 } song)
                {
                    lanes[3].Items.Add(new EditItem
                    {
                        Kind = ItemKind.Audio, Path = song, In = 0, Out = 3600,
                        Volume = root.TryGetProperty("MusicVolume", out JsonElement mv) ? mv.GetInt32() : 60
                    });
                }
            }
            else
            {
                saved = JsonSerializer.Deserialize<SavedProject>(json) ?? new SavedProject();
                lanes = saved.Lanes.Count > 0 ? saved.Lanes : Fresh();
            }
        }

        List<string> missing = lanes.SelectMany(l => l.Items)
            .Where(i => i.Path.Length > 0 && !File.Exists(i.Path)).Select(i => System.IO.Path.GetFileName(i.Path)).ToList();

        foreach (EditLane lane in lanes)
            lane.Items.RemoveAll(i => i.Path.Length > 0 && !File.Exists(i.Path));

        while (lanes.Count < 4)
            lanes.Add(new EditLane { Kind = LaneKind.Audio });

        Remember();
        Lanes = lanes;
        AspectW = saved.AspectW;
        AspectH = saved.AspectH;
        BlurBackground = saved.BlurBackground;
        BackgroundColor = saved.BackgroundColor;
        Done();
        return missing;
    }
}
