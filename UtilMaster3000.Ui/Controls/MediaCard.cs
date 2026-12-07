using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// A "now playing" card in the Fluent manner: the picture on the left, title and artist beside it, previous / play / next with
/// the play button filled in the accent colour, then the time line and a volume line. Compact makes it one slim row.
///   MediaCard card = new() { Title = "Song", Artist = "Someone", Playing = true };  card.PlayClicked += ...;  card.Size = card.Wanted;
/// </summary>
[KitComponent("Controls", "A Fluent-style 'now playing' card: picture, title, artist, transport buttons, time line and volume.")]
public sealed class MediaCard : KitControl
{
    private enum Spot { None, Art, JumpBack, Previous, Play, Next, JumpForward, Seek, Speaker, Volume }

    private const string PreviousGlyph = "", PlayGlyph = "", PauseGlyph = "", NextGlyph = "",
        LoudGlyph = "", SoftGlyph = "", SilentGlyph = "", NoteGlyph = "";
    private const string BackGlyph = "\uEB9E", ForwardGlyph = "\uEB9D";

    private readonly Dictionary<Spot, Rectangle> places = new();
    private Spot over, held;
    private double heldAt;

    /// <summary>The picture of what plays (owned by whoever set it); a note is drawn without one.</summary>
    public Image? Art { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";

    /// <summary>Where it plays, in small letters ("Spotify").</summary>
    public string Source { get; set; } = "";
    public bool Playing { get; set; }

    /// <summary>Seconds into it, and how long it is (0: no time line).</summary>
    public double Position { get; set; }
    public double Length { get; set; }

    /// <summary>The player's volume, 0 - 1 (null: no volume line).</summary>
    public double? Volume { get; set; }
    public bool Muted { get; set; }

    /// <summary>One slim row: small picture, title and artist, buttons.</summary>
    public bool Compact { get; set; }
    public bool ShowTime { get; set; } = true;
    public bool ShowVolume { get; set; } = true;
    public bool ShowSource { get; set; } = true;

    /// <summary>How wide the card is, design pixels, and how big everything on it is, percent.</summary>
    public int DesignWidth { get; set; } = 340;
    public int Percent { get; set; } = 100;

    /// <summary>Radius of the outline, design pixels.</summary>
    public int Corner { get; set; } = 8;
    public bool ShowArt { get; set; } = true;

    /// <summary>Two more buttons that jump back and on within what plays.</summary>
    public bool ShowJumps { get; set; }

    /// <summary>A jump button was clicked: -1 back, 1 on.</summary>
    public event Action<int>? JumpClicked;

    private int P(int design) => S((int)Math.Round(design * Math.Clamp(Percent, 50, 250) / 100.0));

    private Font Letters(float size, FontStyle style = FontStyle.Regular) => Style.Font(size * Math.Clamp(Percent, 50, 250) / 100f, style);

    // Own colours; the style's when not given.
    public Color? Surface { get; set; }
    public Color? Ink { get; set; }
    public Color? Highlight { get; set; }

    public event Action? PreviousClicked;
    public event Action? PlayClicked;
    public event Action? NextClicked;
    public event Action? ArtClicked;
    public event Action? MuteClicked;

    /// <summary>The time line was clicked or dragged: the wanted place, 0 - 1.</summary>
    public event Action<double>? SeekTo;

    /// <summary>The volume was dragged or turned with the wheel: the wanted level, 0 - 1.</summary>
    public event Action<double>? VolumeTo;

    /// <summary>True while the mouse holds one of the lines.</summary>
    public bool Busy => held != Spot.None;

    private Color Paper => Surface ?? Style.Back;
    private Color Words => Ink ?? Style.Strong;
    private Color Light => Highlight ?? Style.Accent;

    private bool TimeLine => !Compact && ShowTime && Length > 1;
    private bool VolumeLine => !Compact && ShowVolume && Volume != null;

    /// <summary>The size the card needs for what it shows now.</summary>
    public Size Wanted => Compact
        ? new Size(P(DesignWidth), P(68))
        : new Size(P(DesignWidth), P(120) + (TimeLine ? P(26) : 0) + (VolumeLine ? P(30) : 0));

    [KitSample]
    public static Control Sample()
    {
        MediaCard card = new() { Title = "A song with a long title", Artist = "Somebody", Source = "Player", Playing = true, Position = 71, Length = 215, Volume = 0.6 };
        card.Size = card.Wanted;
        return card;
    }

    protected override Color BackgroundColour => Surface ?? Style.Back;

    protected override void ClearBackground(Graphics g) => g.Clear(Paper);

    private void Arrange()
    {
        places.Clear();

        if (Compact)
        {
            int side = Height - P(20), button = P(30), top = (Height - button) / 2, x = Width - P(10);

            Rectangle Take()
            {
                x -= button;
                Rectangle box = new(x, top, button, button);
                x -= P(4);
                return box;
            }

            if (ShowArt)
                places[Spot.Art] = new Rectangle(P(10), P(10), side, side);

            if (ShowJumps)
                places[Spot.JumpForward] = Take();

            places[Spot.Next] = Take();
            places[Spot.Play] = Take();
            places[Spot.Previous] = Take();

            if (ShowJumps)
                places[Spot.JumpBack] = Take();

            return;
        }

        int art = P(92), row = P(70);

        if (ShowArt)
            places[Spot.Art] = new Rectangle(P(14), P(14), art, art);

        int at = TextLeft - P(6);

        Rectangle Next_(int wide, int gap)
        {
            Rectangle box = new(at, row, wide, P(32));
            at += wide + gap;
            return box;
        }

        if (ShowJumps)
            places[Spot.JumpBack] = Next_(P(30), P(2));

        places[Spot.Previous] = Next_(P(32), P(6));
        places[Spot.Play] = Next_(P(42), P(6));
        places[Spot.Next] = Next_(P(32), P(2));

        if (ShowJumps)
            places[Spot.JumpForward] = Next_(P(30), P(2));

        int y = P(116);

        if (TimeLine)
        {
            places[Spot.Seek] = new Rectangle(P(60), y, Width - P(120), P(20));
            y += P(26);
        }

        if (VolumeLine)
        {
            places[Spot.Speaker] = new Rectangle(P(12), y - P(3), P(28), P(26));
            places[Spot.Volume] = new Rectangle(P(60), y, Width - P(120), P(20));
        }
    }

    // Where the words start.
    private int TextLeft => Compact
        ? (ShowArt ? Height - P(20) + P(20) : P(14))
        : (ShowArt ? P(14) + P(92) + P(14) : P(16));

    protected override void PaintContent(Graphics g)
    {
        Arrange();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        Color dim = UiColor.Mix(Paper, Words, 0.62f), faint = UiColor.Mix(Paper, Words, 0.45f);

        Draw.OutlineRounded(g, ClientRectangle, UiColor.Mix(Paper, Words, 0.16f), P(Corner));

        if (ShowArt)
            PaintArt(g, places[Spot.Art]);

        Rectangle first = places[ShowJumps ? Spot.JumpBack : Spot.Previous];
        int left = TextLeft, right = Compact ? first.X - P(8) : Width - P(14);
        const TextFormatFlags Line = TextFormatFlags.Left | TextFormatFlags.VerticalCenter;

        Draw.Text(g, Title, Letters(Compact ? 9.5f : 11f, FontStyle.Bold), new Rectangle(left, P(Compact ? 13 : 16), right - left, P(22)), Words, Line);
        Draw.Text(g, Artist, Letters(Compact ? 8.5f : 9.5f), new Rectangle(left, P(Compact ? 35 : 40), right - left, P(20)), dim, Line);

        PaintButton(g, Spot.Previous, PreviousGlyph, false);
        PaintButton(g, Spot.Play, Playing ? PauseGlyph : PlayGlyph, true);
        PaintButton(g, Spot.Next, NextGlyph, false);

        if (ShowJumps)
        {
            PaintButton(g, Spot.JumpBack, BackGlyph, false);
            PaintButton(g, Spot.JumpForward, ForwardGlyph, false);
        }

        if (Compact)
        {
            if (Length > 1)
                PaintTrack(g, new Rectangle(P(10), Height - P(5), Width - P(20), P(2)), Position / Length, false);

            return;
        }

        Rectangle last = places[ShowJumps ? Spot.JumpForward : Spot.Next];
        int from = last.Right + P(8);

        if (ShowSource && Source.Length > 0 && Width - P(14) - from >= P(36))
        {
            Draw.Text(g, Source, Letters(8f), new Rectangle(from, last.Y, Width - P(14) - from, last.Height), faint,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }

        if (places.TryGetValue(Spot.Seek, out Rectangle seek))
        {
            double at = held == Spot.Seek ? heldAt : Position / Length;
            PaintLine(g, seek, at, Spot.Seek);
            Draw.Text(g, Clock(at * Length), Letters(8f), new Rectangle(P(10), seek.Y, P(46), seek.Height), dim);
            Draw.Text(g, Clock(Length), Letters(8f), new Rectangle(seek.Right + P(4), seek.Y, P(46), seek.Height), dim);
        }

        if (places.TryGetValue(Spot.Volume, out Rectangle line))
        {
            double level = held == Spot.Volume ? heldAt : Volume ?? 0;
            PaintButton(g, Spot.Speaker, Muted || level <= 0 ? SilentGlyph : level < 0.5 ? SoftGlyph : LoudGlyph, false);
            PaintLine(g, line, level, Spot.Volume, Muted);
            Draw.Text(g, Muted ? "off" : $"{level * 100:0}%", Letters(8f), new Rectangle(line.Right + P(4), line.Y, P(46), line.Height), dim);
        }
    }

    private void PaintArt(Graphics g, Rectangle box)
    {
        if (Art == null)
        {
            Draw.FillRounded(g, box, UiColor.Mix(Paper, Light, 0.22f), P(8));
            Glyph(g, NoteGlyph, box, Light, box.Height * 0.42f);
            return;
        }

        // A square cut from the middle of the picture, with rounded corners.
        int side = Math.Min(Art.Width, Art.Height);
        float scale = box.Width / (float)side;

        using TextureBrush brush = new(Art, WrapMode.Clamp);
        brush.TranslateTransform(box.X - (Art.Width - side) / 2f * scale, box.Y - (Art.Height - side) / 2f * scale);
        brush.ScaleTransform(scale, scale);

        SmoothingMode old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using GraphicsPath shape = Draw.Rounded(box, P(8));
        g.FillPath(brush, shape);

        g.SmoothingMode = old;
    }

    private void PaintButton(Graphics g, Spot spot, string glyph, bool filled)
    {
        Rectangle box = places[spot];
        bool lit = over == spot;

        if (filled)
            Draw.FillRounded(g, box, lit ? UiColor.Mix(Light, Words, 0.18f) : Light, P(6));
        else if (lit)
            Draw.FillRounded(g, box, UiColor.Mix(Paper, Words, 0.12f), P(6));

        // On the accent: dark or light letters, whichever reads.
        Color ink = !filled ? Words : Light.GetBrightness() > 0.55f ? Color.FromArgb(20, 20, 24) : Color.White;
        Glyph(g, glyph, box, ink, P(Compact ? 13 : 14));
    }

    private void Glyph(Graphics g, string glyph, Rectangle box, Color colour, float pixels)
    {
        using Font font = new(Style.Icons(10f).FontFamily, Math.Max(6f, pixels), GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, glyph, font, box, colour,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    private void PaintLine(Graphics g, Rectangle area, double part, Spot spot, bool greyed = false)
    {
        Rectangle track = new(area.X, area.Y + area.Height / 2 - P(2), area.Width, P(4));
        PaintTrack(g, track, part, greyed);

        // The round handle, bigger under the mouse.
        int r = P(over == spot || held == spot ? 7 : 5);
        int x = track.X + (int)Math.Round(track.Width * Math.Clamp(part, 0, 1));
        Rectangle knob = new(x - r, track.Y + track.Height / 2 - r, r * 2, r * 2);
        Draw.FillRounded(g, knob, greyed ? UiColor.Mix(Paper, Words, 0.5f) : Light, r);
    }

    private void PaintTrack(Graphics g, Rectangle track, double part, bool greyed)
    {
        Draw.FillRounded(g, track, UiColor.Mix(Paper, Words, 0.18f), track.Height / 2);
        int filled = (int)Math.Round(track.Width * Math.Clamp(part, 0, 1));

        if (filled > 0)
            Draw.FillRounded(g, track with { Width = filled }, greyed ? UiColor.Mix(Paper, Words, 0.45f) : Light, track.Height / 2);
    }

    private static string Clock(double seconds)
    {
        TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    private Spot At(Point p)
    {
        Arrange();

        foreach ((Spot spot, Rectangle box) in places)
        {
            if (Rectangle.Inflate(box, spot is Spot.Seek or Spot.Volume ? P(7) : 0, 0).Contains(p))
                return spot;
        }

        return Spot.None;
    }

    private double Along(Spot line, int x) => places.TryGetValue(line, out Rectangle box) ? Math.Clamp((x - box.X) / (double)Math.Max(1, box.Width), 0, 1) : 0;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (held != Spot.None)
        {
            heldAt = Along(held, e.X);

            if (held == Spot.Volume)
                VolumeTo?.Invoke(heldAt);

            Invalidate();
            return;
        }

        Spot now = At(e.Location);

        if (now == over)
            return;

        over = now;
        Cursor = now == Spot.None ? Cursors.Default : Cursors.Hand;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        over = Spot.None;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button != MouseButtons.Left)
            return;

        Spot spot = At(e.Location);

        if (spot is Spot.Seek or Spot.Volume)
        {
            held = spot;
            heldAt = Along(spot, e.X);

            if (spot == Spot.Volume)
                VolumeTo?.Invoke(heldAt);

            Invalidate();
            return;
        }

        switch (spot)
        {
            case Spot.Previous: PreviousClicked?.Invoke(); break;
            case Spot.Play: PlayClicked?.Invoke(); break;
            case Spot.Next: NextClicked?.Invoke(); break;
            case Spot.Speaker: MuteClicked?.Invoke(); break;
            case Spot.Art: ArtClicked?.Invoke(); break;
            case Spot.JumpBack: JumpClicked?.Invoke(-1); break;
            case Spot.JumpForward: JumpClicked?.Invoke(1); break;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (held == Spot.None)
            return;

        Spot was = held;
        held = Spot.None;

        if (was == Spot.Seek)
        {
            Position = heldAt * Length;
            SeekTo?.Invoke(heldAt);
        }

        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);

        if (!Capture)
            held = Spot.None;
    }

    /// <summary>One notch of the wheel changes the volume by five percent (also used by whoever forwards the wheel).</summary>
    public void Turn(int way)
    {
        if (Volume is double level)
            VolumeTo?.Invoke(Math.Clamp(level + Math.Sign(way) * 0.05, 0, 1));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Turn(e.Delta);
    }
}
