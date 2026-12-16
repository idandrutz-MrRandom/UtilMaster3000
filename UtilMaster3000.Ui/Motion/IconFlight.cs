using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000.Ui;

/// <summary>
/// Moves things across the screen as exact copies of themselves. A <see cref="Stage"/> holds a still picture over part of the
/// screen while what is under it changes; <see cref="Cut"/> takes out precisely what appeared or went (so a copy of
/// an icon has its very pixels, name and all), and flies the cuts on a thread of its own, one drawing per screen refresh.
///   using var stage = IconFlight.Stage.Open(area);  ...change things, photograph them...
///   var copy = IconFlight.Cut(with, without, iconPlace);  stage.Fly(list, 280, fadeOut: true, keepStill: false, done);
/// Carry shows one picture under the mouse.
/// </summary>
[KitComponent("Motion", "Exact copies of things on screen, moved on their own thread behind a still picture (icons into and out of a folder).")]
public sealed class IconFlight : IDisposable
{
    private readonly Sprite window = new();
    private readonly Image picture;
    private readonly int side;

    private readonly FrameTimer frames = new();
    private readonly System.Diagnostics.Stopwatch gliding = new();
    private Rectangle now, began, goal;
    private int lasts;

    private IconFlight(Image picture, int side)
    {
        this.picture = picture;
        this.side = side;
        frames.Tick += (_, _) => Step();
    }

    /// <summary>One picture that follows: call To with places on the screen, Dispose when let go.</summary>
    public static IconFlight Carry(Image picture, int side) => new(picture, side);

    /// <summary>The carried picture, centred on this place.</summary>
    public void To(Point at) => Show(new Rectangle(at.X - side / 2, at.Y - side / 2, side, side));

    /// <summary>Still on its way somewhere.</summary>
    public bool Moving => frames.Enabled;

    /// <summary>Goes on by itself from where it is to this place and size.</summary>
    public void Glide(Rectangle to, int milliseconds)
    {
        (began, goal, lasts) = (now, to, Math.Max(1, milliseconds));
        gliding.Restart();
        frames.Start();
    }

    private void Step()
    {
        double t = Math.Min(1, gliding.Elapsed.TotalMilliseconds / lasts), eased = 1 - Math.Pow(1 - t, 3);
        int Between(int a, int b) => a + (int)Math.Round((b - a) * eased);
        Show(new Rectangle(Between(began.X, goal.X), Between(began.Y, goal.Y), Between(began.Width, goal.Width), Between(began.Height, goal.Height)));

        if (t >= 1)
            frames.Stop();
    }

    private void Show(Rectangle at)
    {
        now = at;
        window.Draw(picture, at, 235);
    }

    public void Dispose()
    {
        frames.Dispose();
        window.Dispose();
    }

    /// <summary>A copy of the screen's part "area" (null when there is no screen to photograph).</summary>
    public static Bitmap? Photograph(Rectangle area)
    {
        try
        {
            Bitmap shot = new(area.Width, area.Height, PixelFormat.Format32bppPArgb);
            using Graphics g = Graphics.FromImage(shot);
            g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return shot;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ExternalException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// What "with" has in "part" that "without" does not: those pixels, solid, the rest see-through. Null when the two are
    /// alike there. (An icon and its name, cut from a desktop with and without it.)
    /// </summary>
    public static Bitmap? Cut(Bitmap with, Bitmap without, Rectangle part)
    {
        part.Intersect(new Rectangle(0, 0, Math.Min(with.Width, without.Width), Math.Min(with.Height, without.Height)));

        if (part.Width < 1 || part.Height < 1 || ReferenceEquals(with, without))
            return null;

        BitmapData a = with.LockBits(part, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData b = without.LockBits(part, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int[] one = new int[part.Width * part.Height], two = new int[part.Width * part.Height];

        for (int y = 0; y < part.Height; y++)
        {
            Marshal.Copy(a.Scan0 + y * a.Stride, one, y * part.Width, part.Width);
            Marshal.Copy(b.Scan0 + y * b.Stride, two, y * part.Width, part.Width);
        }

        with.UnlockBits(a);
        without.UnlockBits(b);
        int differing = 0;

        for (int i = 0; i < one.Length; i++)
        {
            int p = one[i], q = two[i];
            int far = Math.Max(Math.Abs((p >> 16 & 255) - (q >> 16 & 255)), Math.Max(Math.Abs((p >> 8 & 255) - (q >> 8 & 255)), Math.Abs((p & 255) - (q & 255))));

            if (far > 3)
            {
                one[i] = p | unchecked((int)0xFF000000);
                differing++;
            }
            else
                one[i] = 0;
        }

        if (differing < 20)
            return null;

        Bitmap cut = new(part.Width, part.Height, PixelFormat.Format32bppPArgb);
        BitmapData c = cut.LockBits(new Rectangle(Point.Empty, part.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);

        for (int y = 0; y < part.Height; y++)
            Marshal.Copy(one, y * part.Width, c.Scan0 + y * c.Stride, part.Width);

        cut.UnlockBits(c);
        return cut;
    }

    /// <summary>A still picture over part of the screen, and the flights above it. Dispose takes it all away, gently.</summary>
    public sealed class Stage : IDisposable
    {
        private readonly Rectangle area;
        private readonly SynchronizationContext? caller;
        private readonly ManualResetEventSlim ready = new();
        private Control? post;
        private Sprite? cover;
        private Bitmap? still;
        private readonly List<Sprite> sprites = new();
        private System.Windows.Forms.Timer? giveUp;
        private bool closing;
        private int frames;

        /// <summary>The screen as it was when the stage opened (this stage's to dispose); null without a screen.</summary>
        public Bitmap? First { get; private set; }

        /// <summary>How many pictures of a movement have been drawn.</summary>
        public int Frames => frames;

        private Stage(Rectangle area)
        {
            this.area = area;
            caller = SynchronizationContext.Current;
        }

        public static Stage Open(Rectangle area)
        {
            Stage stage = new(area) { First = Photograph(area) };
            Thread thread = new(stage.Run) { IsBackground = true, Name = "icon stage" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            stage.ready.Wait(2000);

            if (stage.First != null)
                stage.Show((Bitmap)stage.First.Clone());

            return stage;
        }

        private void Run()
        {
            post = new Control();
            _ = post.Handle;
            // Never left on the screen: whatever happens, it goes after a while.
            giveUp = new System.Windows.Forms.Timer { Interval = 9000 };
            giveUp.Tick += (_, _) => Leave();
            giveUp.Start();
            ready.Set();
            Application.Run();

            foreach (Sprite sprite in sprites)
                sprite.Dispose();

            cover?.Dispose();
            still?.Dispose();
            giveUp.Dispose();
            post.Dispose();
        }

        private void Ask(Action what, bool andWait)
        {
            if (post is not { IsHandleCreated: true } target || target.IsDisposed)
                return;

            try
            {
                if (andWait)
                    target.Invoke(what);
                else
                    target.BeginInvoke(what);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
                // Gone already.
            }
        }

        /// <summary>Another still picture in place of the first (it becomes this stage's).</summary>
        public void Show(Bitmap picture) => Ask(() =>
        {
            still?.Dispose();
            still = picture;
            cover ??= new Sprite();
            cover.Draw(still, area, 255);
            _ = DwmFlush();
        }, true);

        /// <summary>
        /// The pictures glide from their places to their other ones. keepStill: the still picture stays under them (otherwise
        /// it goes as they set off). done runs on the caller's thread when they have arrived; they stay until Dispose.
        /// The pictures become this stage's.
        /// </summary>
        public void Fly(IReadOnlyList<(Bitmap Picture, Rectangle From, Rectangle To)> flights, int milliseconds, bool fadeOut, bool keepStill, Action? done = null) => Ask(() =>
        {
            foreach ((Bitmap image, Rectangle from, _) in flights)
            {
                Sprite sprite = new();
                sprite.Draw(image, from, 255);
                sprites.Add(sprite);
            }

            _ = DwmFlush();

            if (!keepStill)
                cover?.Hide();

            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            double t = 0;

            while (t < 1)
            {
                t = Math.Min(1, clock.Elapsed.TotalMilliseconds / Math.Max(1, milliseconds));
                // (gentle away and gentle in)
                float eased = (float)(t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2);
                int alpha = fadeOut && t > 0.65 ? (int)(255 * (1 - (t - 0.65) / 0.35)) : 255;

                for (int i = 0; i < flights.Count; i++)
                {
                    (Bitmap image, Rectangle from, Rectangle to) = flights[i];
                    int Between(int a, int b) => a + (int)Math.Round((b - a) * eased);

                    sprites[i].Draw(image, new Rectangle(Between(from.X, to.X), Between(from.Y, to.Y),
                        Math.Max(1, Between(from.Width, to.Width)), Math.Max(1, Between(from.Height, to.Height))), alpha);
                }

                Interlocked.Increment(ref frames);

                // Waits for the screen's next refresh: one drawing for each, evenly.
                if (DwmFlush() != 0)
                    Thread.Sleep(8);
            }

            foreach ((Bitmap image, _, _) in flights)
                image.Dispose();

            if (done != null)
            {
                if (caller != null)
                    caller.Post(_ => done(), null);
                else
                    done();
            }
        }, false);

        // What is under it is the same by now: the picture and the copies fade into it.
        private void Leave()
        {
            if (closing)
                return;

            closing = true;
            cover?.Hide();

            foreach (Sprite sprite in sprites)
                sprite.Hide();

            Application.ExitThread();
        }

        public void Dispose()
        {
            Ask(Leave, false);
            First?.Dispose();
            First = null;
        }
    }

    private sealed class Sprite : NativeWindow, IDisposable
    {
        private bool shown;

        public Sprite()
        {
            CreateHandle(new CreateParams
            {
                Style = unchecked((int)0x80000000),     // WS_POPUP
                // layered, click-through, on top, not in Alt+Tab, never activated
                ExStyle = 0x00080000 | 0x00000020 | 0x00000008 | 0x00000080 | 0x08000000
            });
        }

        public void Draw(Image image, Rectangle at, int alpha)
        {
            using Bitmap canvas = new(at.Width, at.Height, PixelFormat.Format32bppPArgb);

            using (Graphics g = Graphics.FromImage(canvas))
            {
                bool exact = image.Width == at.Width && image.Height == at.Height;
                g.InterpolationMode = exact ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(image, new Rectangle(0, 0, at.Width, at.Height));
            }

            IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bits = canvas.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memory, bits);
            Pair where = new() { X = at.X, Y = at.Y }, size = new() { X = at.Width, Y = at.Height }, source = new();
            Blend blend = new() { SourceAlpha = (byte)Math.Clamp(alpha, 0, 255), Format = 1 };

            UpdateLayeredWindow(Handle, screen, ref where, ref size, memory, ref source, 0, ref blend, 2);

            SelectObject(memory, old);
            DeleteObject(bits);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);

            if (!shown)
            {
                shown = true;
                ShowWindow(Handle, 8 /* shown, not activated */);
            }
        }

        public void Hide()
        {
            shown = false;

            if (Handle != IntPtr.Zero)
                ShowWindow(Handle, 0);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
                DestroyHandle();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Pair { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blend { public byte Op, Flags, SourceAlpha, Format; }

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screenDc, ref Pair where, ref Pair size, IntPtr sourceDc, ref Pair source, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
