using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Grid = System.Windows.Controls.Grid;
using Point = System.Windows.Point;
using Vector = System.Windows.Vector;
using Color = System.Windows.Media.Color;
using Brush = System.Windows.Media.Brush;
using Pen = System.Windows.Media.Pen;

namespace UtilMaster3000;

// ======================================================
// PLAYING WITH THE DESKTOP BACKGROUND
// What the mouse does where the desktop itself shows: an effect while moving, on a click and while dragging, and something
// to happen on a double-click of an empty spot. They work over anything the background shows.
//   PointerWatch watch = new(sample => ..., () => ...);                        // the mouse, from a thread of its own
//   WallpaperEffects effects = new(picture);  root: effects.Bent, effects.Drawn;
//   effects.Apply(settings, colour);  effects.Press(u, v);  bool moving = effects.Frame(hand, seconds);
// ======================================================

internal static class Interactions
{
    public static readonly (string Id, string Name)[] Moves =
    {
        ("none", "nothing"), ("water", "water: ripples follow you"), ("glow", "a soft light follows you"), ("spotlight", "spotlight: the rest goes dark"),
        ("colour", "black and white, colour where you point"), ("lens", "a magnifying glass"), ("swirl", "a swirl"), ("sparks", "a trail of sparks"),
        ("fireflies", "fireflies gather round"), ("depth", "depth: the picture leans with you")
    };

    public static readonly (string Id, string Name)[] Clicks = { ("none", "nothing"), ("splash", "a splash of water"), ("burst", "a burst of sparks"), ("rings", "a ring of light") };
    public static readonly (string Id, string Name)[] Drags = { ("none", "nothing"), ("paint", "paint with light"), ("stream", "a stream of sparks") };

    public static readonly (string Id, string Name)[] Doubles =
    {
        ("none", "nothing"), ("next", "the next background"), ("icons", "hide / show the icons"), ("menu", "open the app menu"), ("freeze", "freeze / unfreeze the background")
    };

    public static readonly (string Id, string Name)[] Alwayses = { ("none", "nothing") };

    /// <summary>Whether anything is drawn for the mouse (or by itself).</summary>
    public static bool Draws(WallpaperSettings s) => s.OnMove != "none" || s.OnClick != "none" || s.OnDrag != "none" || s.OnRelease != "none" || s.Always != "none";

    /// <summary>Whether anything at all is asked of the mouse or the engine.</summary>
    public static bool Any(WallpaperSettings s) => Draws(s) || s.OnDoubleClick != "none";

    /// <summary>The built-in choices with the user's own effects after them.</summary>
    public static (string Id, string Name)[] With((string Id, string Name)[] built, WallpaperSettings s) =>
        built.Concat(s.Effects.Select(e => ("custom:" + e.Id, "★ " + e.Name))).ToArray();

    /// <summary>The effect of the user's own that a choice names, or null.</summary>
    public static ParticleEffect? Own(WallpaperSettings s, string choice) =>
        choice.StartsWith("custom:", StringComparison.Ordinal) ? s.Effects.FirstOrDefault(e => e.Id == choice["custom:".Length..]) : null;
}

/// <summary>
/// The mouse, watched from a thread that owns no window: asking Windows what lies under the pointer can wait on another
/// program, and the threads with windows in the desktop must never wait. It only looks; no hook, so the mouse cannot lag.
/// </summary>
internal sealed class PointerWatch : IDisposable
{
    internal readonly record struct Sample(int X, int Y, bool Here, bool Down, bool Pressed);

    // (tests stand in for these)
    internal static Func<(System.Drawing.Point At, bool Down)> Read = () =>
    {
        GetCursorPos(out System.Drawing.Point at);
        int primary = GetSystemMetrics(23 /* buttons swapped */) != 0 ? 0x02 : 0x01;
        return (at, (GetAsyncKeyState(primary) & 0x8000) != 0);
    };

    internal static Func<System.Drawing.Point, bool> OnDesktop = at =>
    {
        IntPtr top = GetAncestor(WindowFromPoint(at), 2 /* the whole window it belongs to */);
        System.Text.StringBuilder name = new(64);
        _ = GetClassName(top, name, name.Capacity);
        return name.ToString() is "Progman" or "WorkerW";
    };

    // (when Explorer does not say, it counts as an icon: better to do nothing than something unwanted)
    internal static Func<System.Drawing.Point, bool> OnIcon = at => DesktopGrid.Read() is not { } grid || grid.Icons.Any(i => i.Place.Contains(at));

    private readonly Action<Sample> changed;
    private readonly Action doubled;
    private readonly Thread thread;
    private volatile bool stop;

    /// <summary>Which questions are worth asking: a drag that starts on an icon moves the icon, not light.</summary>
    public volatile bool Drags, Doubles;

    public PointerWatch(Action<Sample> changed, Action doubled)
    {
        this.changed = changed;
        this.doubled = doubled;
        thread = new Thread(Watch) { IsBackground = true, Name = "Background mouse" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Watch()
    {
        _ = SetThreadDpiAwarenessContext(-4);

        System.Drawing.Point last = new(int.MinValue, 0), clickedAt = default;
        bool wasDown = false, here = false, fromIcon = false;
        long looked = 0, clicked = 0;
        Sample sent = default;

        while (!stop)
        {
            try
            {
                (System.Drawing.Point at, bool down) = Read();
                long now = Environment.TickCount64;
                bool moved = at != last || down != wasDown;

                if (moved || now - looked > 250)
                {
                    here = OnDesktop(at);
                    looked = now;
                }

                bool pressed = down && !wasDown;

                if (pressed)
                {
                    fromIcon = Drags && here && OnIcon(at);

                    if (Doubles && here)
                    {
                        System.Drawing.Size near = System.Windows.Forms.SystemInformation.DoubleClickSize;
                        bool second = now - clicked <= GetDoubleClickTime() && Math.Abs(at.X - clickedAt.X) <= near.Width && Math.Abs(at.Y - clickedAt.Y) <= near.Height;
                        (clicked, clickedAt) = (second ? 0 : now, at);

                        if (second && !OnIcon(at))
                            doubled();
                    }
                }

                Sample sample = new(at.X, at.Y, here, down && !fromIcon, pressed);

                if (sample != sent)
                {
                    sent = sample;
                    changed(sample);
                }

                (last, wasDown) = (at, down);
                Thread.Sleep(moved || here ? 8 : 60);
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Thread.Sleep(500);
            }
        }
    }

    public void Dispose()
    {
        stop = true;
        thread.Join(500);
    }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out System.Drawing.Point at);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(System.Drawing.Point at);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, int which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(nint context);
}

/// <summary>The effects of one screen. All on the background's own thread.</summary>
internal sealed class WallpaperEffects
{
    /// <summary>The mouse as this screen sees it: 0..1 across and down, whether it is on the desktop here, button held.</summary>
    internal readonly record struct Hand(double U, double V, bool Here, bool Down);

    private sealed class Sheet : FrameworkElement
    {
        public Action<DrawingContext>? Draws;

        protected override void OnRender(DrawingContext g) => Draws?.Invoke(g);
    }

    private struct Ripple { public double U, V, Age, Strength; }
    private struct Spark { public Point At; public Vector Speed; public double Life, Lasts, Size, Hue; public bool Fly; }
    private struct Ring { public Point At; public double Age, Hue; }

    private readonly FrameworkElement picture;
    private readonly Grid inner = new() { ClipToBounds = true }, outer = new() { ClipToBounds = true };
    private readonly Sheet sheet = new() { IsHitTestVisible = false };

    private WallpaperSettings settings = new();
    private Color colour = Colors.White;
    private Bend? move, splash;
    private string moveKind = "";

    // The first two are the clicks' own, so moving on does not wipe a splash away.
    private readonly Ripple[] ripples = new Ripple[8];
    private int nextClick, nextMove = 2;
    private readonly List<Spark> sparks = new();
    private readonly List<Ring> rings = new();
    private readonly List<List<(Point At, double Born, double Hue)>> strokes = new();
    private List<(Point At, double Born, double Hue)>? stroke;

    // The user's own effects, one for each thing that may show one.
    private ParticleSystem? moving, clicked, released, holding, always;

    private IEnumerable<ParticleSystem> Own_ => new[] { moving, clicked, released, holding, always }.OfType<ParticleSystem>();

    private readonly Random random = new();
    private readonly Dictionary<(Color, int), Brush> glows = new(), dots = new();
    private readonly Dictionary<(Color, int, int), Pen> pens = new();

    private Point at, dropped;
    private Vector lean;
    private double presence, time, owed, poured;
    private bool was, drew;

    public WallpaperEffects(FrameworkElement picture)
    {
        this.picture = picture;
        inner.Children.Add(picture);
        outer.Children.Add(inner);
        sheet.Draws = Draw;
    }

    /// <summary>The picture, under what may bend it.</summary>
    public UIElement Bent => outer;

    /// <summary>What is drawn over the picture.</summary>
    public UIElement Drawn => sheet;

    /// <summary>Tests: how many sparks, rings, ripples and strokes are alive.</summary>
    internal (int Sparks, int Rings, int Ripples, int Strokes) Alive => (sparks.Count, rings.Count, ripples.Count(r => r.Strength > 0), strokes.Count);

    /// <summary>Tests: particles of the user's own effects in the air.</summary>
    internal int Particles => Own_.Sum(p => p.Count);

    public void Apply(WallpaperSettings now, Color themeColour)
    {
        bool other = now.OnMove != settings.OnMove || now.OnClick != settings.OnClick || now.OnDrag != settings.OnDrag ||
                     now.OnRelease != settings.OnRelease || now.Always != settings.Always;
        settings = now;
        colour = themeColour;

        ParticleSystem? Take(ParticleSystem? have, string choice)
        {
            if (Interactions.Own(now, choice) is not { } effect)
                return null;

            have ??= new ParticleSystem();
            have.Use(effect);
            return have;
        }

        moving = Take(moving, now.OnMove);
        clicked = Take(clicked, now.OnClick);
        released = Take(released, now.OnRelease);
        holding = Take(holding, now.OnDrag);
        always = Take(always, now.Always);

        if (other)
            Clear();
    }

    public void Clear()
    {
        Array.Clear(ripples);
        sparks.Clear();
        rings.Clear();
        strokes.Clear();
        stroke = null;
        presence = owed = poured = 0;
        was = false;
        lean = default;
        inner.Effect = null;
        outer.Effect = null;
        picture.RenderTransform = Transform.Identity;

        foreach (ParticleSystem own in Own_)
            own.Clear();

        sheet.InvalidateVisual();
    }

    private double Power => Math.Clamp(settings.EffectStrength, 10, 300) / 100.0;
    private double Size_ => Math.Clamp(settings.EffectSize, 10, 300) / 100.0;

    // (sizes are meant for a screen 1080 high)
    private double Unit => Math.Max(0.4, sheet.ActualHeight / 1080);

    /// <summary>The button went down here.</summary>
    public void Press(double u, double v) => Burst(settings.OnClick, clicked, u, v);

    /// <summary>It was let go here.</summary>
    public void Release(double u, double v) => Burst(settings.OnRelease, released, u, v);

    private void Burst(string choice, ParticleSystem? own, double u, double v)
    {
        double w = sheet.ActualWidth, h = sheet.ActualHeight;

        if (w < 1)
            return;

        Point p = new(u * w, v * h);
        own?.Burst(p, Interactions.Own(settings, choice)?.Count ?? 0, Unit, Power, Size_);

        switch (choice)
        {
            case "splash":
                Drop(nextClick, u, v, 1);
                nextClick = (nextClick + 1) % 2;
                break;

            case "burst":
                for (int i = 0; i < (int)(44 * Power) && sparks.Count < 320; i++)
                {
                    double angle = random.NextDouble() * Math.PI * 2, fast = (90 + random.NextDouble() * 380) * Unit * Size_;
                    Add(p, new Vector(Math.Cos(angle), Math.Sin(angle)) * fast, 0.6 + random.NextDouble() * 0.7, 1.6 + random.NextDouble() * 2.4);
                }

                break;

            case "rings":
                rings.Add(new Ring { At = p, Hue = time * 90 });
                break;
        }
    }

    /// <summary>One picture on: true while something is still moving (no more are needed until the mouse moves otherwise).</summary>
    public bool Frame(Hand hand, double dt)
    {
        double w = sheet.ActualWidth, h = sheet.ActualHeight;

        if (w < 1 || h < 1)
            return false;

        dt = Math.Clamp(dt, 0, 0.05);
        time += dt;
        bool here = hand.Here;
        presence = Math.Clamp(presence + (here ? dt * 5 : -dt * 2.5), 0, 1);

        Point aim = here ? new Point(hand.U * w, hand.V * h) : at;

        if (here && !was)
            at = dropped = aim;          // (arriving: no leap from where it left)

        was = here;
        Point before = at;
        at += (aim - at) * (1 - Math.Exp(-dt * 24));
        double travel = (at - before).Length;

        switch (settings.OnMove)
        {
            case "water" when here && (at - dropped).Length > 36 * Unit * Size_:
                Drop(nextMove, at.X / w, at.Y / h, 0.34);
                nextMove = nextMove >= 7 ? 2 : nextMove + 1;
                dropped = at;
                break;

            case "sparks" when here:
                for (owed += travel * Power / (8 * Unit); owed >= 1; owed--)
                {
                    Point along = before + (at - before) * random.NextDouble();
                    Add(along, new Vector(random.NextDouble() - 0.5, random.NextDouble() - 0.7) * 90 * Unit, 0.5 + random.NextDouble() * 0.6, 1.4 + random.NextDouble() * 2);
                }

                break;

            case "fireflies":
                Fireflies(here, dt, w, h);
                break;
        }

        if (here && hand.Down && settings.OnDrag == "paint")
        {
            if (stroke == null)
                strokes.Add(stroke = new());

            if (stroke.Count == 0 || (stroke[^1].At - at).Length > 2)
                stroke.Add((at, time, time * 90));
        }
        else
            stroke = null;

        if (here && hand.Down && settings.OnDrag == "stream")
        {
            for (poured += dt * 180 * Power; poured >= 1; poured--)
                Add(at, new Vector((random.NextDouble() - 0.5) * 260, -40 - random.NextDouble() * 260) * Unit * Size_, 0.7 + random.NextDouble() * 0.6, 1.4 + random.NextDouble() * 2.2);
        }

        // Your own effects: along the way while moving, from the pointer while held, and by themselves.
        if (moving != null && here && travel > 0.5)
        {
            for (int i = 1; i <= 3; i++)
                moving.Stream(before + (at - before) * (i / 3.0), dt / 3, Unit, Power, Size_);
        }

        if (holding != null && here && hand.Down)
            holding.Stream(at, dt, Unit, Power, Size_);

        always?.Fill(w, h, dt, Unit, Power, Size_);

        foreach (ParticleSystem own in Own_)
            own.Update(dt, Unit);

        Age(dt);
        bool leaning = Lean(here, dt, w, h);
        Bending(w, h);

        bool draws = sparks.Count > 0 || rings.Count > 0 || strokes.Count > 0 || presence > 0 && settings.OnMove is "glow" or "spotlight" ||
                     Particles > 0 || !Shaders.Supported && ripples.Any(r => r.Strength > 0);

        if (draws || drew)
            sheet.InvalidateVisual();

        drew = draws;

        return leaning || presence is > 0 and < 1 || !here && presence > 0 || (at - aim).Length > 0.5 || always != null ||
               sparks.Count > 0 || rings.Count > 0 || strokes.Count > 0 || Particles > 0 || ripples.Any(r => r.Strength > 0);
    }

    private void Drop(int slot, double u, double v, double strength) => ripples[slot] = new Ripple { U = u, V = v, Strength = strength };

    private void Add(Point where, Vector speed, double lasts, double size, bool fly = false)
    {
        if (sparks.Count < 320)
            sparks.Add(new Spark { At = where, Speed = speed, Life = lasts, Lasts = lasts, Size = size, Hue = random.Next(360), Fly = fly });
    }

    // Lazy lights that wander and drift toward the pointer; they leave when it does.
    private void Fireflies(bool here, double dt, double w, double h)
    {
        int wanted = here ? (int)(30 * Power) : 0;
        int flying = sparks.Count(s => s.Fly);

        if (flying < wanted && random.NextDouble() < dt * 40)
            Add(new Point(at.X + (random.NextDouble() - 0.5) * w * 0.4, at.Y + (random.NextDouble() - 0.5) * h * 0.4), default, 3 + random.NextDouble() * 4, 1.6 + random.NextDouble() * 1.8, fly: true);

        for (int i = 0; i < sparks.Count; i++)
        {
            Spark s = sparks[i];

            if (!s.Fly)
                continue;

            Vector toward = at - s.At;
            double far = Math.Max(1, toward.Length);
            Vector wander = new(Math.Sin(time * 2.3 + s.Hue), Math.Cos(time * 1.9 + s.Hue * 2));
            // (drawn in from far off, held a little way out when close)
            s.Speed += (toward / far * (far > 70 * Unit * Size_ ? 190 : -120) + wander * 260) * Unit * dt;
            s.Speed *= Math.Exp(-dt * 1.2);

            if (!here)
                s.Life = Math.Min(s.Life, 0.6);

            sparks[i] = s;
        }
    }

    private void Age(double dt)
    {
        for (int i = sparks.Count - 1; i >= 0; i--)
        {
            Spark s = sparks[i];
            s.Life -= dt;

            if (s.Life <= 0)
            {
                sparks.RemoveAt(i);
                continue;
            }

            s.At += s.Speed * dt;

            if (!s.Fly)
                s.Speed = s.Speed * Math.Exp(-dt * 2.2) + new Vector(0, 130 * Unit * dt);

            sparks[i] = s;
        }

        for (int i = rings.Count - 1; i >= 0; i--)
        {
            Ring r = rings[i];
            r.Age += dt;

            if (r.Age > 0.9)
                rings.RemoveAt(i);
            else
                rings[i] = r;
        }

        for (int i = 0; i < ripples.Length; i++)
        {
            if (ripples[i].Strength > 0 && (ripples[i].Age += dt) > 1.8)
                ripples[i] = default;
        }

        foreach (var line in strokes)
            line.RemoveAll(p => time - p.Born > 2.2);

        strokes.RemoveAll(l => l.Count == 0 && l != stroke);
    }

    // "Depth": the picture, a little larger than the screen, moves against the pointer.
    private bool Lean(bool here, double dt, double w, double h)
    {
        if (settings.OnMove != "depth")
            return false;

        Vector wanted = here ? new Vector(0.5 - at.X / w, 0.5 - at.Y / h) : default;
        lean += (wanted - lean) * (1 - Math.Exp(-dt * 6));
        double reach = 0.04 * Math.Min(2, Power), scale = 1 + reach * 1.1;

        TransformGroup moved = new();
        moved.Children.Add(new ScaleTransform(scale, scale, w / 2, h / 2));
        moved.Children.Add(new TranslateTransform(lean.X * w * reach, lean.Y * h * reach));
        picture.RenderTransform = moved;

        return (wanted - lean).Length > 0.002;
    }

    private void Bending(double w, double h)
    {
        if (!Shaders.Supported)
            return;

        if (settings.OnMove != moveKind)
        {
            moveKind = settings.OnMove;
            string? source = moveKind switch { "lens" => Shaders.Lens, "swirl" => Shaders.Swirl, "colour" => Shaders.Colour, _ => null };
            move = source == null ? null : Shaders.Make(source);
            inner.Effect = null;
        }

        if (move != null)
        {
            double radius = (moveKind switch { "lens" => 0.15, "swirl" => 0.26, _ => 0.24 }) * Size_;
            move.Set(0, at.X / w, at.Y / h, radius, presence * (moveKind == "swirl" ? Power : Math.Min(1, Power)));
            move.Set(8, w / h, 0, 0, 0);
            inner.Effect = presence > 0.001 ? move : null;
        }

        if (!ripples.Any(r => r.Strength > 0))
        {
            outer.Effect = null;
            return;
        }

        if ((splash ??= Shaders.Make(Shaders.Ripples)) == null)
            return;

        for (int i = 0; i < ripples.Length; i++)
            splash.Set(i, ripples[i].U, ripples[i].V, ripples[i].Age, ripples[i].Strength);

        splash.Set(8, w / h, Power, Size_, 0);
        outer.Effect = splash;
    }

    // ---------------------------------------------------------------- what is drawn over the picture

    private Color Own(double hue)
    {
        if (!settings.EffectRainbow)
            return colour;

        double h = (hue + time * 40) % 360 / 60;
        byte up = (byte)(255 * (h % 1)), down = (byte)(255 - up);
        // (in twenty-four steps, so the brushes can be kept)
        up = (byte)(up / 64 * 64);
        down = (byte)(down / 64 * 64);

        return ((int)h) switch
        {
            0 => Color.FromRgb(255, up, 60), 1 => Color.FromRgb(down, 255, 60), 2 => Color.FromRgb(60, 255, up),
            3 => Color.FromRgb(60, down, 255), 4 => Color.FromRgb(up, 60, 255), _ => Color.FromRgb(255, 60, down)
        };
    }

    private Brush Glow(Color c, double strength)
    {
        int level = (int)Math.Clamp(strength * 12, 0, 12);

        if (!glows.TryGetValue((c, level), out Brush? brush))
        {
            RadialGradientBrush soft = new(Color.FromArgb((byte)(level * 17), c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
            soft.Freeze();
            glows[(c, level)] = brush = soft;
        }

        return brush;
    }

    private Brush Dot(Color c, double strength)
    {
        int level = (int)Math.Clamp(strength * 12, 0, 12);

        if (!dots.TryGetValue((c, level), out Brush? brush))
        {
            // (towards white in the middle, so it looks alight)
            SolidColorBrush solid = new(Color.FromArgb((byte)(level * 21), (byte)((c.R + 255) / 2), (byte)((c.G + 255) / 2), (byte)((c.B + 255) / 2)));
            solid.Freeze();
            dots[(c, level)] = brush = solid;
        }

        return brush;
    }

    private Pen Line(Color c, double strength, double width)
    {
        int level = (int)Math.Clamp(strength * 12, 0, 12), wide = (int)Math.Max(1, Math.Round(width));

        if (!pens.TryGetValue((c, level, wide), out Pen? pen))
        {
            SolidColorBrush ink = new(Color.FromArgb((byte)(level * 21), c.R, c.G, c.B));
            ink.Freeze();
            pen = new Pen(ink, wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            pens[(c, level, wide)] = pen;
        }

        return pen;
    }

    private void Draw(DrawingContext g)
    {
        double w = sheet.ActualWidth, h = sheet.ActualHeight, unit = Unit, size = Size_, power = Math.Min(1.6, Power);

        if (w < 1)
            return;

        if (settings.OnMove == "spotlight" && presence > 0)
        {
            double reach = h * 0.34 * size;
            RadialGradientBrush dark = new() { MappingMode = BrushMappingMode.Absolute, Center = at, GradientOrigin = at, RadiusX = reach, RadiusY = reach };
            Color black = Color.FromArgb((byte)Math.Clamp(215 * power * presence, 0, 245), 0, 0, 0);
            dark.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.45));
            dark.GradientStops.Add(new GradientStop(black, 1));
            g.DrawRectangle(dark, null, new Rect(0, 0, w, h));
        }

        if (settings.OnMove == "glow" && presence > 0)
            g.DrawEllipse(Glow(Own(0), 0.62 * power * presence), null, at, h * 0.2 * size, h * 0.2 * size);

        foreach (var line in strokes)
        {
            for (int i = 1; i < line.Count; i++)
            {
                double fresh = 1 - (time - line[i].Born) / 2.2;
                Color c = Own(line[i].Hue);
                g.DrawLine(Line(c, 0.28 * fresh * power, 18 * unit * size * fresh), line[i - 1].At, line[i].At);
                g.DrawLine(Line(c, fresh * power, 5 * unit * size * fresh), line[i - 1].At, line[i].At);
            }
        }

        foreach (Ring ring in rings)
        {
            double done = ring.Age / 0.9, radius = (8 + (1 - Math.Pow(1 - done, 2)) * 300 * size) * unit;
            g.DrawEllipse(null, Line(Own(ring.Hue), (1 - done) * power, 12 * (1 - done) * unit + 1), ring.At, radius, radius);
            g.DrawEllipse(null, Line(Own(ring.Hue), (1 - done) * 0.4 * power, 34 * (1 - done) * unit + 1), ring.At, radius, radius);
        }

        // Without the card's help a splash is drawn as plain rings.
        if (!Shaders.Supported)
        {
            foreach (Ripple r in ripples)
            {
                if (r.Strength > 0)
                    g.DrawEllipse(null, Line(Colors.White, (1 - r.Age / 1.8) * r.Strength * 0.6, 3 * unit), new Point(r.U * w, r.V * h), r.Age * 0.4 * size * h, r.Age * 0.4 * size * h);
            }
        }

        foreach (Spark s in sparks)
        {
            double fresh = Math.Min(1, s.Life / (s.Fly ? 0.8 : s.Lasts));

            // (a firefly fades in and blinks)
            if (s.Fly)
                fresh *= Math.Min(1, (s.Lasts - s.Life) * 2) * (0.65 + 0.35 * Math.Sin(time * 4 + s.Hue));

            Color c = Own(s.Hue);
            double r = (s.Size * size) * unit;
            g.DrawEllipse(Glow(c, 0.75 * fresh), null, s.At, r * 5, r * 5);
            g.DrawEllipse(Dot(c, fresh), null, s.At, r, r);
        }

        foreach (ParticleSystem own in Own_)
            own.Draw(g, unit, size);
    }
}
