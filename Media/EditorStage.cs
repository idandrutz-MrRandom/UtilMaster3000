using System.IO;
using System.Windows.Media.Imaging;
using WpfControls = System.Windows.Controls;
using WpfMedia = System.Windows.Media;

namespace UtilMaster3000;

// ======================================================
// EDITOR STAGE  (the live picture in the player)
// The frame of the project, drawn with WPF so it moves while playing: the main lane's video, and over it every
// overlay video, picture, sticker and text that is on screen at the playhead, with their size, place, turn and
// opacity. Filters, effects, animations and colour changes show in the exact picture the editor draws when the
// playhead is still (and in the export), not here.
// ======================================================

internal sealed class EditorStage
{
    private sealed class Live
    {
        public required string Signature;
        public required WpfControls.Panel Host;
        public WpfControls.MediaElement? Player;
        public double Pending;
        public bool Opened;
        public bool Playing;
    }

    private readonly WpfControls.Grid stage = new() { Background = WpfMedia.Brushes.Black, ClipToBounds = true };
    private readonly WpfControls.Grid mainBox = new() { HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center };
    private readonly WpfControls.Image mainPicture = new() { Stretch = WpfMedia.Stretch.Uniform, Visibility = System.Windows.Visibility.Collapsed };
    private readonly WpfControls.Canvas layers = new();
    private readonly Dictionary<string, Live> live = new();
    private int width = 1920, height = 1080;
    private string pictureOf = "";

    /// <summary>Put this in the player; it keeps the shape of the project and scales to fit.</summary>
    public WpfControls.Viewbox View { get; } = new() { Stretch = WpfMedia.Stretch.Uniform };

    public EditorStage(WpfControls.MediaElement main)
    {
        mainBox.Children.Add(main);
        mainBox.Children.Add(mainPicture);
        stage.Children.Add(mainBox);
        stage.Children.Add(layers);
        View.Child = stage;
        SetCanvas(1920, 1080);
    }

    /// <summary>The frame size in "virtual pixels" (only its shape matters).</summary>
    public void SetCanvas(int w, int h)
    {
        if (w == width && h == height)
            return;

        width = w;
        height = h;
        stage.Width = w;
        stage.Height = h;
        layers.Width = w;
        layers.Height = h;
    }

    private static WpfMedia.Brush Colour(string hex)
    {
        try
        {
            return new WpfMedia.SolidColorBrush((WpfMedia.Color)WpfMedia.ColorConverter.ConvertFromString(hex.StartsWith('#') ? hex : "#" + hex));
        }
        catch
        {
            return WpfMedia.Brushes.White;
        }
    }

    // ---------------------------------------------------------------- the main lane's item

    /// <summary>The look of the main lane's item: size, place, turn, flips and opacity (null = plain).</summary>
    public void ApplyMain(EditItem? item)
    {
        double scale = item == null ? 1 : Math.Clamp(item.Scale, 1, 400) / 100.0;
        mainBox.Width = width * scale;
        mainBox.Height = height * scale;
        mainBox.Opacity = item == null ? 1 : Math.Clamp(item.Opacity, 0, 100) / 100.0;
        mainBox.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        mainBox.RenderTransform = Transform(item, width, height);
    }

    /// <summary>Shows a picture on the main lane (a picture item has no video to play); null hides it.</summary>
    public void ShowMainPicture(string? path)
    {
        path ??= "";

        if (path == pictureOf)
            return;

        pictureOf = path;

        if (path.Length == 0 || !File.Exists(path))
        {
            mainPicture.Visibility = System.Windows.Visibility.Collapsed;
            mainPicture.Source = null;
            return;
        }

        mainPicture.Source = Load(path);
        mainPicture.Visibility = System.Windows.Visibility.Visible;
    }

    private static BitmapImage? Load(string path)
    {
        try
        {
            BitmapImage image = new();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static WpfMedia.Transform Transform(EditItem? item, double w, double h)
    {
        WpfMedia.TransformGroup group = new();

        if (item == null)
            return group;

        group.Children.Add(new WpfMedia.ScaleTransform(item.FlipHorizontal ? -1 : 1, item.FlipVertical ? -1 : 1));
        group.Children.Add(new WpfMedia.RotateTransform(item.Rotation));
        group.Children.Add(new WpfMedia.TranslateTransform(item.PosX / 100.0 * w, item.PosY / 100.0 * h));
        return group;
    }

    // ---------------------------------------------------------------- the layers

    /// <summary>Puts everything above the main lane that is on screen at the position on the stage.</summary>
    public void SyncLayers(EditProject project, double position, bool playing)
    {
        HashSet<string> wanted = new();

        for (int laneIndex = 1; laneIndex < project.Lanes.Count; laneIndex++)
        {
            EditLane lane = project.Lanes[laneIndex];

            if (lane.Kind == LaneKind.Audio || lane.Hidden)
                continue;

            foreach (EditItem item in lane.Items)
            {
                if (position < item.Start || position >= item.End)
                    continue;

                wanted.Add(item.Id);
                string signature = $"{item.Kind}|{item.Path}|{item.Emoji}|{item.Text}|{item.Font}|{item.TextSize}|{item.TextColor}|{item.Bold}|{item.Outline}|{item.Shadow}|{item.Box}|{item.BoxColor}";

                if (live.TryGetValue(item.Id, out Live? existing) && existing.Signature != signature)
                {
                    Remove(item.Id);
                    existing = null;
                }

                if (existing == null)
                {
                    existing = Make(item, signature);

                    if (existing == null)
                        continue;

                    live[item.Id] = existing;
                    layers.Children.Add(existing.Host);
                }

                Arrange(existing, item);
                Sync(existing, item, position, playing);

                // The lanes are drawn bottom to top: a higher lane covers a lower one.
                WpfControls.Panel.SetZIndex(existing.Host, laneIndex);
            }
        }

        foreach (string id in live.Keys.Where(id => !wanted.Contains(id)).ToList())
            Remove(id);
    }

    public void Clear()
    {
        foreach (string id in live.Keys.ToList())
            Remove(id);
    }

    private void Remove(string id)
    {
        if (!live.Remove(id, out Live? l))
            return;

        if (l.Player != null)
        {
            l.Player.Source = null;
            l.Player.Close();
        }

        layers.Children.Remove(l.Host);
    }

    private Live? Make(EditItem item, string signature)
    {
        WpfControls.Grid host = new();

        switch (item.Kind)
        {
            case ItemKind.Video:
            {
                if (!File.Exists(item.Path))
                    return null;

                WpfControls.MediaElement player = new()
                {
                    LoadedBehavior = WpfControls.MediaState.Manual,
                    UnloadedBehavior = WpfControls.MediaState.Manual,
                    Stretch = WpfMedia.Stretch.Uniform,
                    ScrubbingEnabled = true,
                    Volume = 0
                };

                Live l = new() { Signature = signature, Host = host, Player = player };
                player.MediaOpened += (_, _) =>
                {
                    l.Opened = true;
                    player.Position = TimeSpan.FromSeconds(l.Pending);

                    if (l.Playing)
                        player.Play();
                    else
                    {
                        player.Play();
                        player.Pause();
                    }
                };

                host.Children.Add(player);
                player.Source = new Uri(item.Path);
                player.Pause();
                return l;
            }

            case ItemKind.Image:
            {
                BitmapImage? image = File.Exists(item.Path) ? Load(item.Path) : null;

                if (image == null)
                    return null;

                host.Children.Add(new WpfControls.Image { Source = image, Stretch = WpfMedia.Stretch.Uniform });
                return new Live { Signature = signature, Host = host };
            }

            case ItemKind.Sticker:
            {
                string? png = StickerRenderer.PngFor(item.Emoji);
                BitmapImage? image = png == null ? null : Load(png);

                if (image == null)
                    return null;

                // The emoji is a one-colour picture: a coloured rectangle seen through it.
                host.Children.Add(new System.Windows.Shapes.Rectangle
                {
                    Fill = Colour(item.TextColor),
                    OpacityMask = new WpfMedia.ImageBrush(image) { Stretch = WpfMedia.Stretch.Uniform },
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                    VerticalAlignment = System.Windows.VerticalAlignment.Stretch
                });

                return new Live { Signature = signature, Host = host };
            }

            case ItemKind.Text:
            {
                WpfControls.TextBlock text = new()
                {
                    Text = item.Text,
                    FontFamily = new WpfMedia.FontFamily(item.Font),
                    FontWeight = item.Bold ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal,
                    Foreground = Colour(item.TextColor),
                    TextAlignment = System.Windows.TextAlignment.Center
                };

                if (item.Outline || item.Shadow)
                {
                    text.Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = WpfMedia.Colors.Black,
                        ShadowDepth = item.Shadow ? 3 : 0,
                        BlurRadius = item.Outline ? 4 : 6,
                        Opacity = 0.95
                    };
                }

                WpfControls.Border box = new()
                {
                    Child = text,
                    Padding = new System.Windows.Thickness(12, 4, 12, 4),
                    Background = item.Box ? Colour(item.BoxColor) : WpfMedia.Brushes.Transparent
                };

                if (item.Box)
                    box.Background.Opacity = 0.65;

                host.Children.Add(box);
                return new Live { Signature = signature, Host = host };
            }
        }

        return null;
    }

    // Size, place, turn and opacity of a layer on the frame.
    private void Arrange(Live l, EditItem item)
    {
        double scale = Math.Clamp(item.Scale, 1, 400) / 100.0;
        l.Host.Opacity = Math.Clamp(item.Opacity, 0, 100) / 100.0;
        l.Host.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);

        if (item.Kind == ItemKind.Text)
        {
            WpfControls.Border box = (WpfControls.Border)l.Host.Children[0];
            ((WpfControls.TextBlock)box.Child).FontSize = Math.Max(8, Math.Min(width, height) * Math.Clamp(item.TextSize, 1, 40) / 100.0 * scale);

            box.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            System.Windows.Size size = box.DesiredSize;
            l.Host.Width = size.Width;
            l.Host.Height = size.Height;
            WpfControls.Canvas.SetLeft(l.Host, (width - size.Width) / 2 + item.PosX / 100.0 * width);
            WpfControls.Canvas.SetTop(l.Host, (height - size.Height) / 2 + item.PosY / 100.0 * height);
            l.Host.RenderTransform = WpfMedia.Transform.Identity;
            return;
        }

        double bw = width * scale, bh = height * scale;

        // A sticker is square; pictures and videos are fitted into the box.
        if (item.Kind == ItemKind.Sticker)
            bw = bh = Math.Min(bw, bh);

        l.Host.Width = bw;
        l.Host.Height = bh;
        WpfControls.Canvas.SetLeft(l.Host, (width - bw) / 2 + item.PosX / 100.0 * width);
        WpfControls.Canvas.SetTop(l.Host, (height - bh) / 2 + item.PosY / 100.0 * height);

        WpfMedia.TransformGroup group = new();
        group.Children.Add(new WpfMedia.ScaleTransform(item.FlipHorizontal ? -1 : 1, item.FlipVertical ? -1 : 1));
        group.Children.Add(new WpfMedia.RotateTransform(item.Rotation));
        l.Host.RenderTransform = group;
    }

    // Keeps an overlay video at the right second of its file.
    private static void Sync(Live l, EditItem item, double position, bool playing)
    {
        if (l.Player == null)
            return;

        double want = EditProject.SourceTime(item, Math.Max(0, position - item.Start));
        l.Player.SpeedRatio = Math.Clamp(item.Speed, 0.1, 8);
        l.Pending = want;
        l.Playing = playing;

        if (!l.Opened)
            return;

        if (Math.Abs(l.Player.Position.TotalSeconds - want) > (playing ? 0.35 : 0.04))
            l.Player.Position = TimeSpan.FromSeconds(want);

        if (playing)
            l.Player.Play();
        else
            l.Player.Pause();
    }
}
