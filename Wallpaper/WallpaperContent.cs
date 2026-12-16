using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Size = System.Windows.Size;
using Stretch = System.Windows.Media.Stretch;
using Image = System.Windows.Controls.Image;
using Grid = System.Windows.Controls.Grid;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace UtilMaster3000;

// ======================================================
// WHAT A DESKTOP BACKGROUND SHOWS
// One kind for each sort of thing: a drawn scene, a video, a still picture, an animated GIF, a folder of them.
//   WallpaperContent c = WallpaperContent.Make(what, screenPixels);  c.Update(settings, colours);
//   holder.Show(c, running);                 // fades over what was there
// Run(false) freezes it: nothing is decoded or drawn until Run(true). All on the background's own thread.
// ======================================================

internal abstract class WallpaperContent : IDisposable
{
    private static readonly string[] Videos = { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm" };
    private static readonly string[] Pictures = { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".jfif", ".webp" };

    public static bool IsVideo(string path) => Videos.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>A file this can show (or a folder that is there).</summary>
    public static bool CanShow(string path) =>
        Directory.Exists(path) || IsVideo(path) || Pictures.Contains(Path.GetExtension(path).ToLowerInvariant()) || Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase);

    public abstract FrameworkElement View { get; }

    /// <summary>Calls "ready" when it can be seen (a video has its first picture).</summary>
    public virtual void Begin(Action ready) => ready();

    public virtual void Update(WallpaperSettings settings, SceneColours colours) { }
    public virtual void Run(bool on) { }
    public virtual void Dispose() { }

    public static WallpaperContent Make(string what, Size pixels)
    {
        try
        {
            if (what.StartsWith("scene:", StringComparison.Ordinal))
                return new SceneContent(Scenes.Make(what["scene:".Length..]));

            if (Directory.Exists(what))
                return new FolderContent(what, pixels);

            if (!File.Exists(what))
                return new NothingContent();

            if (IsVideo(what))
                return new VideoContent(what);

            return Path.GetExtension(what).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? new GifContent(what) : new PictureContent(what, pixels);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                                       or FileFormatException or System.Runtime.InteropServices.ExternalException or OutOfMemoryException or UriFormatException)
        {
            WallpaperEngine.Log($"cannot show {what}: {ex.Message}");
            return new NothingContent();
        }
    }

    protected static void Fit(FrameworkElement view, Action<Stretch> set, string fit)
    {
        set(fit switch { "fit" => Stretch.Uniform, "stretch" => Stretch.Fill, "center" => Stretch.None, _ => Stretch.UniformToFill });

        // (centred, so what does not fit is cut off evenly on both sides)
        view.HorizontalAlignment = fit == "stretch" ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        view.VerticalAlignment = fit == "stretch" ? VerticalAlignment.Stretch : VerticalAlignment.Center;
    }
}

/// <summary>Content laid over the one before it, which goes once the new one can be seen.</summary>
internal sealed class WallpaperLayers : IDisposable
{
    public Grid View { get; } = new() { ClipToBounds = true };

    private WallpaperContent? now, leaving;
    private bool seen;

    public WallpaperContent? Now => now;

    public void Show(WallpaperContent next, bool run)
    {
        // (one that never got to be seen: what was under it stays under the new one)
        if (now != null && !seen)
            Drop(ref now);
        else
        {
            Drop(ref leaving);
            leaving = now;
        }

        now = next;
        seen = leaving == null;
        next.View.Opacity = leaving == null ? 1 : 0;
        View.Children.Add(next.View);
        next.Run(run);

        next.Begin(() =>
        {
            if (now != next || leaving == null)
                return;

            DoubleAnimation arrive = new(1, TimeSpan.FromMilliseconds(700));
            arrive.Completed += (_, _) =>
            {
                if (now == next)
                    Drop(ref leaving);
            };
            seen = true;
            next.View.BeginAnimation(UIElement.OpacityProperty, arrive);
        });
    }

    private void Drop(ref WallpaperContent? content)
    {
        if (content == null)
            return;

        View.Children.Remove(content.View);
        content.Dispose();
        content = null;
    }

    public void Dispose()
    {
        Drop(ref leaving);
        Drop(ref now);
    }
}

/// <summary>Where the file is gone or cannot be read.</summary>
internal sealed class NothingContent : WallpaperContent
{
    private readonly System.Windows.Shapes.Rectangle flat = new();

    public override FrameworkElement View => flat;

    public override void Update(WallpaperSettings settings, SceneColours colours) => flat.Fill = new SolidColorBrush(colours.Back);
}

internal sealed class SceneContent : WallpaperContent
{
    private sealed class SceneView : FrameworkElement
    {
        public Scene Scene = null!;
        public SceneColours Colours;
        public double Time = 14;          // (a scene looks its best once it is under way)

        protected override void OnRender(DrawingContext g)
        {
            if (ActualWidth >= 1 && ActualHeight >= 1)
                Scene.Draw(g, ActualWidth, ActualHeight, Time, Colours);
        }
    }

    private readonly SceneView canvas = new();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Render);
    private readonly Stopwatch since = new();
    private double speed = 1;

    public SceneContent(Scene scene)
    {
        canvas.Scene = scene;
        canvas.ClipToBounds = true;
        timer.Interval = TimeSpan.FromMilliseconds(33);
        timer.Tick += (_, _) =>
        {
            canvas.Time += Math.Min(0.25, since.Elapsed.TotalSeconds) * speed;
            since.Restart();
            canvas.InvalidateVisual();
        };
    }

    public override FrameworkElement View => canvas;

    public override void Update(WallpaperSettings settings, SceneColours colours)
    {
        canvas.Colours = colours;
        speed = Math.Clamp(settings.Speed, 10, 400) / 100.0;
        timer.Interval = TimeSpan.FromMilliseconds(1000.0 / canvas.Scene.Fps(Math.Clamp(settings.Fps, 5, 60)) - 3);   // (a timer runs a little late)
        canvas.InvalidateVisual();
    }

    public override void Run(bool on)
    {
        if (on == timer.IsEnabled)
            return;

        if (on)
            since.Restart();

        timer.IsEnabled = on;
    }

    public override void Dispose() => timer.Stop();
}

internal sealed class VideoContent : WallpaperContent
{
    private readonly MediaElement video = new() { LoadedBehavior = System.Windows.Controls.MediaState.Manual, UnloadedBehavior = System.Windows.Controls.MediaState.Manual, ScrubbingEnabled = true };
    private readonly Uri file;
    private Action? ready;
    private bool running, opened;

    public VideoContent(string path)
    {
        file = new Uri(path);

        video.MediaOpened += (_, _) =>
        {
            opened = true;

            if (!running)
                video.Pause();

            ready?.Invoke();
        };
        video.MediaFailed += (_, e) =>
        {
            WallpaperEngine.Log($"cannot play {path}: {e.ErrorException?.Message}");
            ready?.Invoke();
        };
        // Round again.
        video.MediaEnded += (_, _) =>
        {
            video.Position = TimeSpan.FromMilliseconds(1);

            if (running)
                video.Play();
        };
    }

    public override FrameworkElement View => video;

    /// <summary>Tests: how far it has played.</summary>
    public TimeSpan Position => video.Position;

    public override void Begin(Action ready)
    {
        this.ready = ready;
        video.Source = file;
        video.Play();          // (opening starts with this; a frozen one is paused again as soon as it has its picture)
    }

    public override void Update(WallpaperSettings settings, SceneColours colours)
    {
        video.Volume = Math.Clamp(settings.Volume, 0, 100) / 100.0;
        video.IsMuted = settings.Volume <= 0;
        Fit(video, s => video.Stretch = s, settings.Fit);
    }

    public override void Run(bool on)
    {
        running = on;

        if (video.Source == null || !opened)
            return;

        if (on)
            video.Play();
        else
            video.Pause();
    }

    public override void Dispose()
    {
        video.Stop();
        video.Close();
        video.Source = null;
    }
}

internal sealed class PictureContent : WallpaperContent
{
    private readonly Image image = new();
    private readonly ScaleTransform zoom = new(1, 1);
    private readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly Stopwatch moved = new();
    private bool motion, running;

    public PictureContent(string path, Size pixels)
    {
        image.Source = Load(path, pixels);
        image.RenderTransform = zoom;
        image.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

        // A slow breath in and out, a minute each way.
        timer.Tick += (_, _) => zoom.ScaleX = zoom.ScaleY = 1.06 - 0.06 * Math.Cos(moved.Elapsed.TotalSeconds / 40 * Math.PI);
    }

    // At the size it is shown (a camera's picture is many times that and would only take memory), the right way up.
    private static BitmapSource Load(string path, Size pixels)
    {
        using FileStream stream = File.OpenRead(path);
        BitmapFrame about = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        int wide = about.PixelWidth, high = about.PixelHeight;
        ushort turned = 1;

        try
        {
            if (about.Metadata is BitmapMetadata data && data.GetQuery("System.Photo.Orientation") is ushort way)
                turned = way;
        }
        catch (NotSupportedException)
        {
            // This kind of picture does not say.
        }

        stream.Position = 0;
        BitmapImage picture = new();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        picture.StreamSource = stream;
        double needed = Math.Max(pixels.Width / wide, pixels.Height / high) * 1.12;

        if (needed < 1)
            picture.DecodePixelWidth = (int)Math.Ceiling(wide * needed);

        picture.EndInit();
        picture.Freeze();

        double angle = turned switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };

        if (angle == 0)
            return picture;

        TransformedBitmap upright = new(picture, new RotateTransform(angle));
        upright.Freeze();
        return upright;
    }

    public override FrameworkElement View => image;

    public override void Update(WallpaperSettings settings, SceneColours colours)
    {
        Fit(image, s => image.Stretch = s, settings.Fit);
        motion = settings.Motion;

        if (!motion)
            zoom.ScaleX = zoom.ScaleY = 1;

        Move();
    }

    public override void Run(bool on)
    {
        running = on;
        Move();
    }

    private void Move()
    {
        timer.IsEnabled = motion && running;

        if (timer.IsEnabled)
            moved.Start();
        else
            moved.Stop();
    }

    public override void Dispose() => timer.Stop();
}

internal sealed class GifContent : WallpaperContent
{
    private readonly Image image = new();
    private readonly MemoryStream held;
    private readonly System.Drawing.Image gif;
    private readonly System.Drawing.Bitmap canvas;
    private readonly WriteableBitmap shown;
    private readonly int[] delays;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Render);
    private int frame;

    public GifContent(string path)
    {
        held = new MemoryStream(File.ReadAllBytes(path));
        gif = System.Drawing.Image.FromStream(held);
        canvas = new System.Drawing.Bitmap(gif.Width, gif.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        shown = new WriteableBitmap(gif.Width, gif.Height, 96, 96, PixelFormats.Pbgra32, null);

        int count = gif.FrameDimensionsList.Contains(System.Drawing.Imaging.FrameDimension.Time.Guid) ? gif.GetFrameCount(System.Drawing.Imaging.FrameDimension.Time) : 1;
        byte[]? times = gif.PropertyIdList.Contains(0x5100) ? gif.GetPropertyItem(0x5100)?.Value : null;      // hundredths of a second each

        delays = Enumerable.Range(0, count)
            .Select(i => times != null && times.Length >= i * 4 + 4 ? BitConverter.ToInt32(times, i * 4) * 10 : 100)
            .Select(ms => ms < 20 ? 100 : ms)
            .ToArray();

        image.Source = shown;
        Draw();
        timer.Tick += (_, _) =>
        {
            frame = (frame + 1) % delays.Length;
            Draw();
        };
    }

    private void Draw()
    {
        if (delays.Length > 1)
            gif.SelectActiveFrame(System.Drawing.Imaging.FrameDimension.Time, frame);

        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(canvas))
            g.DrawImage(gif, 0, 0, canvas.Width, canvas.Height);

        System.Drawing.Imaging.BitmapData data = canvas.LockBits(new System.Drawing.Rectangle(0, 0, canvas.Width, canvas.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, canvas.PixelFormat);
        shown.WritePixels(new Int32Rect(0, 0, canvas.Width, canvas.Height), data.Scan0, data.Stride * data.Height, data.Stride);
        canvas.UnlockBits(data);
        timer.Interval = TimeSpan.FromMilliseconds(delays[frame]);
    }

    public override FrameworkElement View => image;

    public override void Update(WallpaperSettings settings, SceneColours colours) => Fit(image, s => image.Stretch = s, settings.Fit);

    public override void Run(bool on) => timer.IsEnabled = on && delays.Length > 1;

    public override void Dispose()
    {
        timer.Stop();
        gif.Dispose();
        canvas.Dispose();
        held.Dispose();
    }
}

internal sealed class FolderContent : WallpaperContent
{
    private readonly WallpaperLayers layers = new();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(60) };
    private readonly string folder;
    private readonly Size pixels;
    private WallpaperSettings settings = new();
    private SceneColours colours;
    private bool running;
    private int at = -1;

    public FolderContent(string folder, Size pixels)
    {
        this.folder = folder;
        this.pixels = pixels;
        timer.Tick += (_, _) => Next();
    }

    public override FrameworkElement View => layers.View;

    public override void Begin(Action ready)
    {
        Next();
        ready();
    }

    // The next of what is in the folder now (it may have changed since the last time).
    private void Next()
    {
        List<string> files;

        try
        {
            files = Directory.EnumerateFiles(folder).Where(f => CanShow(f)).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).Take(2000).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (files.Count == 0 || at >= 0 && files.Count == 1)
            return;

        at = (at + 1) % files.Count;

        WallpaperContent next = Make(files[at], pixels);
        next.Update(settings, colours);
        layers.Show(next, running);
    }

    public override void Update(WallpaperSettings settings, SceneColours colours)
    {
        this.settings = settings;
        this.colours = colours;
        TimeSpan each = TimeSpan.FromSeconds(Math.Max(5, settings.SlideSeconds));

        if (timer.Interval != each)
            timer.Interval = each;

        layers.Now?.Update(settings, colours);
    }

    public override void Run(bool on)
    {
        running = on;
        timer.IsEnabled = on;
        layers.Now?.Run(on);
    }

    public override void Dispose()
    {
        timer.Stop();
        layers.Dispose();
    }
}
