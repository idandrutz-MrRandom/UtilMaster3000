using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>How the pointer effects look. Sizes are screen pixels; an empty colour means the style's accent.</summary>
public sealed record PointerLook
{
    /// <summary>One of <see cref="PointerEffects.ClickStyles"/>, or "" for none.</summary>
    public string Click { get; init; } = "ripple";
    public Color Left { get; init; }
    public Color Right { get; init; }
    public Color Middle { get; init; }
    public int Size { get; init; } = 34;          // how far it reaches from the click
    public int Ms { get; init; } = 420;
    public int Thickness { get; init; } = 3;
    public int Opacity { get; init; } = 90;       // percent

    /// <summary>For the "picture" click: one per button (a button without one takes the left's). Only the effects draw them
    /// once handed over; an animated GIF plays through once.</summary>
    public Image? LeftPicture { get; init; }
    public Image? RightPicture { get; init; }
    public Image? MiddlePicture { get; init; }

    /// <summary>How a picture moves: "grow", "spin", "float" (rises) or "still"; all fade out.</summary>
    public string PictureMotion { get; init; } = "grow";

    /// <summary>A soft disc around the pointer: "off", "always" or "pressed" (while a button is down).</summary>
    public string Halo { get; init; } = "off";
    public Color HaloColour { get; init; }
    public int HaloSize { get; init; } = 28;
    public int HaloOpacity { get; init; } = 35;

    public bool Trail { get; init; }
    public Color TrailColour { get; init; }
    public int TrailSize { get; init; } = 8;
    public int TrailMs { get; init; } = 260;
    public int TrailOpacity { get; init; } = 70;
}

/// <summary>
/// Click ripples, a halo and a trail around the mouse pointer, in small click-through windows on a thread of their own, so a busy
/// program never stalls them. Whoever hears the mouse tells it: Down, Up and Move may be called from any thread.
///   fx = new PointerEffects(new PointerLook(), listen: f => new MyMouseHook(f));   fx.Look = changed;   fx.Dispose();
/// </summary>
[KitComponent("Motion", "Click ripples, a halo and a trail around the mouse pointer, in click-through windows on their own thread.")]
public sealed class PointerEffects : IDisposable
{
    public static readonly string[] ClickStyles = { "ripple", "pulse", "burst", "sparks", "target", "picture" };

    private const int MostAtOnce = 14;      // an autoclicker must not pile up windows

    private sealed class Splash
    {
        public Point At;
        public Color Colour;
        public long Began;
        public int Seed;
        public Image? Picture;
        public Surface Window = null!;
    }

    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new();
    private readonly Func<bool>? paused;
    private readonly List<Splash> splashes = new();
    private readonly Stack<Surface> spare = new();
    private readonly List<(Point At, long When)> path = new();
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

    private Control? post;                  // lives on the effects' thread: messages to it run there
    private System.Windows.Forms.Timer? frames;
    private Surface? halo, trail;
    private volatile PointerLook look;
    private PointerLook? haloDrawn;
    private Point mouse;
    private int held, following;
    private long pausedChecked = -10000;
    private bool pausedNow, disposed;

    /// <param name="look">How it looks.</param>
    /// <param name="listen">Run once on the effects' thread (a mouse hook belongs there); what it returns is disposed with this.</param>
    /// <param name="paused">While true nothing is drawn (a full-screen game, say).</param>
    public PointerEffects(PointerLook look, Func<PointerEffects, IDisposable?>? listen = null, Func<bool>? paused = null)
    {
        this.look = look;
        this.paused = paused;
        thread = new Thread(() => Run(listen)) { IsBackground = true, Name = "pointer effects" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(3000);
    }

    /// <summary>How it looks; changing it applies at once.</summary>
    public PointerLook Look
    {
        get => look;
        set
        {
            look = value;
            Post(() =>
            {
                haloDrawn = null;
                Halo();
            });
        }
    }

    /// <summary>How many click effects are on the screen now.</summary>
    public int Showing => splashes.Count;

    private void Run(Func<PointerEffects, IDisposable?>? listen)
    {
        _ = SetThreadDpiAwarenessContext(-4);     // the mouse is reported in real pixels, on every screen

        post = new Control();
        _ = post.Handle;
        frames = new System.Windows.Forms.Timer { Interval = 15 };
        frames.Tick += (_, _) => Frame();

        IDisposable? listener = null;

        try
        {
            listener = listen?.Invoke(this);
            ready.Set();
            Application.Run();
        }
        finally
        {
            ready.Set();
            listener?.Dispose();
            frames.Dispose();

            foreach (Splash s in splashes)
                s.Window.Dispose();

            foreach (Surface s in spare)
                s.Dispose();

            splashes.Clear();
            spare.Clear();
            halo?.Dispose();
            trail?.Dispose();
            post.Dispose();
        }
    }

    // Posted, never run in place: a mouse hook must get its answer before anything is drawn.
    private void Post(Action what)
    {
        if (disposed || post is not { IsHandleCreated: true } target)
            return;

        try
        {
            target.BeginInvoke(what);
        }
        catch (InvalidOperationException)
        {
            // Closing.
        }
    }

    /// <summary>A button went down: 0 left, 1 right, 2 middle.</summary>
    public void Down(Point at, int button) => Post(() =>
    {
        mouse = at;
        held |= 1 << button;
        pausedChecked = -10000;
        Halo();

        if (look.Click.Length == 0 || Paused())
            return;

        while (splashes.Count >= MostAtOnce)
            Finish(0);

        Color picked = button == 1 ? look.Right : button == 2 ? look.Middle : look.Left;
        Splash splash = new() { At = at, Colour = Or(picked), Began = clock.ElapsedMilliseconds, Seed = Environment.TickCount, Window = spare.Count > 0 ? spare.Pop() : new Surface() };

        if (look.Click == "picture")
            splash.Picture = (button == 1 ? look.RightPicture : button == 2 ? look.MiddlePicture : null) ?? look.LeftPicture;

        splashes.Add(splash);
        Draw_(splash, 0);
        frames!.Start();
    });

    public void Up(int button) => Post(() =>
    {
        held &= ~(1 << button);
        Halo();
    });

    /// <summary>The pointer moved. Cheap: moves that come faster than they can be drawn are joined.</summary>
    public void Move(Point at)
    {
        mouse = at;

        if (look.Halo == "off" && !look.Trail)
            return;

        if (Interlocked.Exchange(ref following, 1) == 0)
            Post(Follow);
    }

    private void Follow()
    {
        following = 0;
        Point at = mouse;
        bool off = Paused();

        if (halo is { Shown: true })
        {
            if (off)
                halo.Hide();
            else
                halo.MoveTo(at.X - halo.Width / 2, at.Y - halo.Height / 2);
        }
        else
            Halo();

        if (!look.Trail || off)
            return;

        if (path.Count == 0 || Math.Abs(path[^1].At.X - at.X) + Math.Abs(path[^1].At.Y - at.Y) >= 2)
            path.Add((at, clock.ElapsedMilliseconds));

        frames!.Start();
    }

    private bool Paused()
    {
        if (paused != null && clock.ElapsedMilliseconds - pausedChecked > 500)
        {
            pausedChecked = clock.ElapsedMilliseconds;
            pausedNow = paused();
        }

        return paused != null && pausedNow;
    }

    private static Color Or(Color own) => own.IsEmpty || own.A == 0 ? Kit.Style.Accent : own;

    private static Color Faded(Color colour, double strength) => Color.FromArgb((int)Math.Clamp(Math.Round(255 * strength), 0, 255), colour);

    // ---------------------------------------------------------------- the halo

    private void Halo()
    {
        PointerLook now = look;
        bool wanted = (now.Halo == "always" || (now.Halo == "pressed" && held != 0)) && !Paused();

        if (!wanted)
        {
            halo?.Hide();
            return;
        }

        halo ??= new Surface();
        int radius = Math.Clamp(now.HaloSize, 6, 200), side = radius * 2 + 4;

        if (!ReferenceEquals(haloDrawn, now) || !halo.Shown)
        {
            haloDrawn = now;
            Color colour = Or(now.HaloColour);
            double strength = Math.Clamp(now.HaloOpacity, 5, 100) / 100.0;

            using (Graphics g = halo.Begin(side, side))
            {
                using SolidBrush fill = new(Faded(colour, strength));
                using Pen rim = new(Faded(colour, Math.Min(1, strength * 1.8)), 1.5f);
                g.FillEllipse(fill, 2, 2, radius * 2, radius * 2);
                g.DrawEllipse(rim, 2, 2, radius * 2, radius * 2);
            }

            halo.Present(mouse.X - side / 2, mouse.Y - side / 2);
        }
        else
            halo.MoveTo(mouse.X - side / 2, mouse.Y - side / 2);
    }

    // ---------------------------------------------------------------- frames

    private void Frame()
    {
        long now = clock.ElapsedMilliseconds;
        int lasts = Math.Clamp(look.Ms, 80, 3000);

        for (int i = splashes.Count - 1; i >= 0; i--)
        {
            double t = (now - splashes[i].Began) / (double)lasts;

            if (t >= 1)
                Finish(i);
            else
                Draw_(splashes[i], t);
        }

        Trail(now);

        if (splashes.Count == 0 && path.Count == 0)
            frames!.Stop();
    }

    private void Finish(int index)
    {
        Surface window = splashes[index].Window;
        window.Hide();
        spare.Push(window);
        splashes.RemoveAt(index);
    }

    private void Draw_(Splash splash, double t)
    {
        PointerLook now = look;
        int size = Math.Clamp(now.Size, 8, 200), thick = Math.Clamp(now.Thickness, 1, 20);
        double opacity = Math.Clamp(now.Opacity, 10, 100) / 100.0;
        int reach = (int)(size * (splash.Picture != null ? 2.1 : now.Click == "sparks" ? 1.5 : 1.0)) + thick + 4, side = reach * 2;

        using (Graphics g = splash.Window.Begin(side, side))
        {
            if (splash.Picture != null)
                PaintPicture(g, splash.Picture, now.PictureMotion, reach, size, opacity, t);
            else        // (the picture shape without a picture is a ripple)
                Paint(g, now.Click, splash.Colour, reach, size, thick, opacity, t, splash.Seed);
        }

        splash.Window.Present(splash.At.X - reach, splash.At.Y - reach);
    }

    /// <summary>One moment (t from 0 to 1) of a picture click: at most twice "size" wide, around (centre, centre).</summary>
    public static void PaintPicture(Graphics g, Image picture, string motion, float centre, float size, double opacity, double t)
    {
        // An animated GIF shows the frame of this moment.
        if (picture.FrameDimensionsList.Length > 0 && picture.FrameDimensionsList[0] == FrameDimension.Time.Guid)
        {
            int frames = picture.GetFrameCount(FrameDimension.Time);

            if (frames > 1)
                picture.SelectActiveFrame(FrameDimension.Time, Math.Min(frames - 1, (int)(t * frames)));
        }

        float eased = (float)(1 - Math.Pow(1 - t, 3));
        float grown = motion == "grow" ? 0.45f + 0.55f * eased : motion == "spin" ? 0.7f + 0.3f * eased : 1f;
        float scale = size * 2 * grown / Math.Max(picture.Width, picture.Height);
        float w = picture.Width * scale, h = picture.Height * scale;
        float fade = (float)(opacity * Math.Min(1, 2.5 * (1 - t)));

        System.Drawing.Drawing2D.GraphicsState before = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.TranslateTransform(centre, centre - (motion == "float" ? size * eased : 0));

        if (motion == "spin")
            g.RotateTransform(180 * eased);

        using ImageAttributes through = new();
        through.SetColorMatrix(new ColorMatrix { Matrix33 = fade });
        g.DrawImage(picture, new[] { new PointF(-w / 2, -h / 2), new PointF(w / 2, -h / 2), new PointF(-w / 2, h / 2) },
            new RectangleF(0, 0, picture.Width, picture.Height), GraphicsUnit.Pixel, through);
        g.Restore(before);
    }

    /// <summary>One moment (t from 0 to 1) of a click effect around (centre, centre).</summary>
    public static void Paint(Graphics g, string style, Color colour, float centre, float size, float thick, double opacity, double t, int seed)
    {
        float eased = (float)(1 - Math.Pow(1 - t, 3));
        double fade = opacity * (1 - t * t);

        void Ring(float radius, float width, double strength)
        {
            using Pen pen = new(Faded(colour, strength), Math.Max(0.5f, width));
            g.DrawEllipse(pen, centre - radius, centre - radius, radius * 2, radius * 2);
        }

        void Disc(float x, float y, float radius, double strength)
        {
            using SolidBrush brush = new(Faded(colour, strength));
            g.FillEllipse(brush, x - radius, y - radius, radius * 2, radius * 2);
        }

        switch (style)
        {
            case "pulse":
                Disc(centre, centre, size * (0.25f + 0.75f * eased), fade * 0.55);
                Ring(size * (0.25f + 0.75f * eased), 1.5f, fade);
                break;

            case "burst":
            {
                using Pen pen = new(Faded(colour, fade), thick) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                float inner = size * (0.2f + 0.6f * eased), length = size * 0.4f * (float)(1 - t);

                for (int i = 0; i < 8; i++)
                {
                    float x = (float)Math.Cos(i * Math.PI / 4), y = (float)Math.Sin(i * Math.PI / 4);
                    g.DrawLine(pen, centre + x * inner, centre + y * inner, centre + x * (inner + length), centre + y * (inner + length));
                }

                break;
            }

            case "sparks":
            {
                Random random = new(seed);

                for (int i = 0; i < 12; i++)
                {
                    double angle = (i + random.NextDouble()) * Math.PI / 6;
                    float far = size * (0.6f + 0.5f * (float)random.NextDouble()) * eased;
                    float fall = size * 0.5f * (float)(t * t);
                    float dot = thick * (0.6f + (float)random.NextDouble()) * (float)(1 - t * 0.7);
                    Disc(centre + (float)Math.Cos(angle) * far, centre + (float)Math.Sin(angle) * far + fall, Math.Max(0.5f, dot), fade);
                }

                break;
            }

            case "target":
                Ring(size * (1 - 0.82f * eased), thick, opacity * Math.Min(1, 3 * (1 - t)));
                Disc(centre, centre, thick, opacity * eased * Math.Min(1, 3 * (1 - t)));
                break;

            default:        // ripple
                Ring(size * (0.18f + 0.82f * eased), thick * (float)(1 - 0.5 * t), fade);
                Disc(centre, centre, size * 0.18f * (float)(1 - t), fade * 0.5);
                break;
        }
    }

    private void Trail(long now)
    {
        PointerLook with = look;
        int lasts = Math.Clamp(with.TrailMs, 60, 2000);
        path.RemoveAll(p => now - p.When > lasts);

        if (!with.Trail || path.Count < 2)
        {
            trail?.Hide();

            if (!with.Trail)
                path.Clear();

            return;
        }

        int width = Math.Clamp(with.TrailSize, 2, 60), pad = width + 2;
        int left = path.Min(p => p.At.X) - pad, top = path.Min(p => p.At.Y) - pad;
        int wide = Math.Min(4000, path.Max(p => p.At.X) + pad - left), high = Math.Min(2400, path.Max(p => p.At.Y) + pad - top);
        Color colour = Or(with.TrailColour);
        double strength = Math.Clamp(with.TrailOpacity, 10, 100) / 100.0;

        trail ??= new Surface();

        using (Graphics g = trail.Begin(wide, high))
        {
            for (int i = 1; i < path.Count; i++)
            {
                double young = 1 - Math.Clamp((now - path[i].When) / (double)lasts, 0, 1);
                using Pen pen = new(Faded(colour, strength * young), Math.Max(0.5f, (float)(width * young))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, path[i - 1].At.X - left, path[i - 1].At.Y - top, path[i].At.X - left, path[i].At.Y - top);
            }
        }

        trail.Present(left, top);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        Post(Application.ExitThread);
        disposed = true;

        if (Thread.CurrentThread != thread)
            thread.Join(1000);

        ready.Dispose();
    }

    // ---------------------------------------------------------------- a click-through picture on the screen

    private sealed class Surface : NativeWindow, IDisposable
    {
        private IntPtr dc, dib, oldBitmap;
        private Bitmap? canvas;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public bool Shown { get; private set; }

        public Surface()
        {
            CreateHandle(new CreateParams
            {
                Style = unchecked((int)0x80000000),     // WS_POPUP
                // layered, click-through, on top, not in Alt+Tab, never activated
                ExStyle = 0x00080000 | 0x00000020 | 0x00000008 | 0x00000080 | 0x08000000
            });
        }

        /// <summary>An empty canvas of at least this size to draw on; Present puts it on the screen.</summary>
        public Graphics Begin(int width, int height)
        {
            if (canvas == null || width > canvas.Width || height > canvas.Height)
            {
                int w = Math.Max(width, canvas?.Width ?? 0), h = Math.Max(height, canvas?.Height ?? 0);
                Free();

                BitmapInfo info = new() { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
                dc = CreateCompatibleDC(IntPtr.Zero);
                dib = CreateDIBSection(dc, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
                oldBitmap = SelectObject(dc, dib);
                canvas = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
            }

            Width = width;
            Height = height;

            Graphics g = Graphics.FromImage(canvas);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            return g;
        }

        public void Present(int x, int y)
        {
            Pair where = new() { X = x, Y = y }, size = new() { X = Width, Y = Height }, source = new();
            Blend blend = new() { SourceAlpha = 255, Format = 1 };

            UpdateLayeredWindow(Handle, IntPtr.Zero, ref where, ref size, dc, ref source, 0, ref blend, 2);

            if (!Shown)
            {
                Shown = true;
                SetWindowPos(Handle, -1 /* on top */, x, y, 0, 0, 0x0001 | 0x0010 | 0x0040);
            }
        }

        public void MoveTo(int x, int y) => SetWindowPos(Handle, -1, x, y, 0, 0, 0x0001 | 0x0010);

        public void Hide()
        {
            if (!Shown)
                return;

            Shown = false;
            ShowWindow(Handle, 0);
        }

        private void Free()
        {
            canvas?.Dispose();
            canvas = null;

            if (dc == IntPtr.Zero)
                return;

            SelectObject(dc, oldBitmap);
            DeleteObject(dib);
            DeleteDC(dc);
            dc = dib = IntPtr.Zero;
        }

        public void Dispose()
        {
            Free();
            DestroyHandle();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Pair { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blend { public byte Op, Flags, SourceAlpha, Format; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screenDc, ref Pair where, ref Pair size, IntPtr sourceDc, ref Pair source, int key, ref Blend blend, int flags);

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, nint after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(nint context);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
