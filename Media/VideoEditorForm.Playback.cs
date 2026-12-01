using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;

namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - PLAYBACK AND PREVIEW
// While playing, the main lane's video is shown by the player and sound items play beside it. While paused,
// the exact picture of the whole project (every layer, filter, text ...) is drawn by ffmpeg a moment after
// the playhead stops, so what you see is what the export gives.
// ======================================================

internal sealed partial class VideoEditorForm
{
    private readonly Dictionary<string, WpfMedia.MediaPlayer> sound = new();
    private readonly Stopwatch playClock = new();
    private double playFrom;

    // ---------------------------------------------------------------- the clock

    private void UpdateTime()
    {
        timeLabel.Text = $"{Clock.Format(view.Position)} / {Clock.Format(project.TotalLength)}";
    }

    public void TogglePlay()
    {
        if (project.IsEmpty)
            return;

        playing = !playing;
        playButton.Text = playing ? "Pause" : "Play";

        if (playing)
        {
            mediaIdle?.Stop();

            if (view.Position >= project.TotalLength - 0.05)
                view.Position = 0;

            previewCancel?.Cancel();

            // With no player open yet the exact picture stays up until the video has opened (OnMediaOpened hides it).
            if (opened)
                shown.Visibility = System.Windows.Visibility.Collapsed;

            // A player that was told to open a file but never finished (a drag or a pause left it half way) would wait for ever: start it again.
            if (loadedPath != null && !opened)
                ReopenMedia();

            playFrom = view.Position;
            playClock.Restart();
            loadedIndex = -2;
            ShowMain(view.Position, true);
            RefreshStage(view.Position, true);
            clockTimer.Start();
        }
        else
        {
            clockTimer.Stop();
            playClock.Stop();
            StopEffectClip();

            if (opened)
                media.Pause();

            SnapToShownFrame();
            StopAudio();
            StopEffectClip();
            SchedulePreview();
            RefreshMixer();
        }
    }

    // Stopping keeps the frame that is on show: the playhead goes to that frame (the clock runs a little ahead of the player, and the exact
    // picture made afterwards was of that later moment, so the picture jumped to the next frame).
    private void SnapToShownFrame()
    {
        if (!opened || loadedPath == null)
            return;

        (int i, _) = project.Locate(view.Position);

        if (i < 0 || project.Main.Items[i].Kind != ItemKind.Video)
            return;

        EditItem item = project.Main.Items[i];
        double fps = item.Info is { Fps: > 1 } info ? info.Fps : 30;
        double frame = Math.Floor(media.Position.TotalSeconds * fps + 0.02) / fps;    // the player reports a point inside the frame on show (measured: the frame it holds is the one that point is in)
        double t = item.Start + (frame - item.In) / Math.Max(0.01, item.Speed);

        view.Position = Math.Clamp(t, item.Start, item.End);
        view.Invalidate();
        UpdateTime();
    }

    /// <summary>Moves the playhead (and the picture) to a timeline second.</summary>
    public void GoTo(double t)
    {
        view.Position = Math.Clamp(t, 0, Math.Max(0, project.TotalLength));
        view.Invalidate();
        UpdateTime();
        RefreshMixer();

        if (playing)
        {
            playFrom = view.Position;
            playClock.Restart();
            loadedIndex = -2;
            ShowMain(view.Position, true);
            RefreshStage(view.Position, true);
        }
        else
        {
            ShowMain(view.Position, false);
            RefreshStage(view.Position, false);
            SchedulePreview();
        }
    }

    // While playing the playhead follows the real clock; the player is kept in step with it.
    private void OnClock()
    {
        if (!playing)
            return;

        MarkPictureStale();   // the playhead and the time move

        double position = playFrom + playClock.Elapsed.TotalSeconds;

        if (position >= project.TotalLength)
        {
            playing = false;
            clockTimer.Stop();
            playClock.Stop();
            StopEffectClip();
            playButton.Text = "Play";

            if (opened)
                media.Pause();

            StopAudio();
            StopEffectClip();
            view.Position = project.TotalLength;
            view.Invalidate();
            UpdateTime();
            SchedulePreview();
            return;
        }

        view.Position = position;

        if (settings.EditorFollowPlayhead)
            view.FollowPlayhead();

        // Never a still picture over a playing video, and never a player that stays "opening": after two seconds it starts again.
        if (opened && shown.Visibility == System.Windows.Visibility.Visible)
            shown.Visibility = System.Windows.Visibility.Collapsed;

        if (loadedPath != null && !opened)
        {
            if (++openWait > 60)
            {
                openWait = 0;
                ReopenMedia();
            }
        }
        else
        {
            openWait = 0;
        }

        (int index, double offset) = project.Locate(position);

        if (index != loadedIndex)
        {
            ShowMain(position, true);
        }
        else if (opened && index >= 0)
        {
            // Keep the player within a third of a second of where the timeline says it should be.
            EditItem item = project.Main.Items[index];

            if (item.Kind == ItemKind.Video)
            {
                // The louder / quieter parts follow the playhead.
                if (item.Segments.Count > 0)
                    media.Volume = PreviewVolume(item, offset);

                double want = EditProject.SourceTime(item, offset);

                if (Math.Abs(media.Position.TotalSeconds - want) > 0.35)
                {
                    media.Position = TimeSpan.FromSeconds(want);
                    media.Play(); // (a player left paused by a drag would otherwise stay on one frame)
                }
            }
        }

        SyncAudio(position);
        RefreshStage(position, true);
        LiveEffects(position);
        view.Invalidate();
        UpdateTime();
        RefreshMixer();
    }


    // The live picture: the frame's shape, and every layer that is on screen at the second.
    private void RefreshStage(double position, bool play)
    {
        (int w, int h) = ProjectExport.CanvasSize(project, new ExportOptions(Height: 1080));
        stage.SetCanvas(w, h);
        stage.SyncLayers(project, position, play);
    }
    // ---------------------------------------------------------------- the main lane's picture

    // Shows the main lane's item at a second in the player (loading its file when it is another one).
    private void ShowMain(double t, bool play)
    {
        (int i, double offset) = project.Locate(t);
        bool inside = i >= 0 && t <= project.Main.Items[i].End + 0.001 && !project.Main.Hidden;

        loadedIndex = i;

        EditItem? mainItem = inside ? project.Main.Items[i] : null;
        stage.ApplyMain(mainItem);
        stage.ShowMainPicture(mainItem is { Kind: ItemKind.Image } ? mainItem.Path : null);

        if (!inside || project.Main.Items[i].Kind != ItemKind.Video)
        {
            // A picture, a gap or nothing: the player shows black; the exact picture is drawn over it.
            media.Source = null;
            loadedPath = null;
            opened = false;

            if (play && i >= 0 && inside)
                SchedulePreview(0);

            return;
        }

        EditItem item = project.Main.Items[i];
        double source = EditProject.SourceTime(item, offset);

        // Paused and no file open: the exact picture (made by ffmpeg, see SchedulePreview) is all that is shown. The player and
        // its media pipeline (about 100 MB) are not started until something plays, and are let go again after a pause.
        if (!play && loadedPath == null && !dragOpen)
            return;

        media.SpeedRatio = Math.Clamp(item.Speed, 0.1, 8);
        media.Volume = PreviewVolume(item, offset);

        // A big clip plays from its small copy once that is made (see EditorProxy); otherwise from the file itself.
        string playPath = settings.SmoothPreview ? EditorProxy.PlayablePath(item) : item.Path;

        if (!string.Equals(loadedPath, playPath, StringComparison.OrdinalIgnoreCase))
        {
            loadedPath = playPath;
            opened = false;
            pendingSource = source;
            media.Source = new Uri(playPath);

            // A manual MediaElement only starts opening its file once it is told to do something.
            media.Pause();
            return;
        }

        if (!opened)
        {
            pendingSource = source;
            return;
        }

        media.Position = TimeSpan.FromSeconds(source);

        if (play)
            media.Play();
        else
            media.Pause();
    }

    // The player can not go above 100 %, so a clip with louder parts plays all of its sound scaled down by its loudest part:
    // the louder parts then reach the top and the rest sits lower, which keeps the difference you hear (the export has the real levels).
    private static double PreviewVolume(EditItem item, double offset) =>
        Math.Clamp(item.Volume / 100.0 * item.SegmentGain(offset) / Math.Max(1, item.Volume / 100.0 * item.SegmentPeak()), 0, 1);

    private void OnMediaOpened()
    {
        opened = true;
        media.Position = TimeSpan.FromSeconds(pendingSource);

        if (playing)
            shown.Visibility = System.Windows.Visibility.Collapsed;

        // Playing then pausing makes the player show the frame (muted for that instant, so there is no blip of sound).
        double volume = media.Volume;

        if (!playing)
            media.Volume = 0;

        media.Play();

        if (!playing)
        {
            media.Pause();
            media.Volume = volume;
        }
    }

    private void AdvanceClip()
    {
        // The file ended a moment before the clock did: nothing to do, the clock moves on to the next item.
    }

    // ---------------------------------------------------------------- sound items

    private void SyncAudio(double position)
    {
        HashSet<string> wanted = new();

        foreach (EditLane lane in project.Lanes.Where(l => l.Kind == LaneKind.Audio && !l.Muted))
        {
            foreach (EditItem item in lane.Items)
            {
                if (position < item.Start || position >= item.End || item.Volume <= 0 || !File.Exists(item.Path))
                    continue;

                wanted.Add(item.Id);

                if (!sound.TryGetValue(item.Id, out WpfMedia.MediaPlayer? player))
                {
                    player = new WpfMedia.MediaPlayer();
                    player.Open(new Uri(item.Path));
                    sound[item.Id] = player;
                    player.Position = TimeSpan.FromSeconds(EditProject.SourceTime(item, position - item.Start));
                    player.Play();
                }

                double want = EditProject.SourceTime(item, position - item.Start);
                player.SpeedRatio = Math.Clamp(item.Speed, 0.1, 8);

                // Volume with the fades.
                double volume = PreviewVolume(item, position - item.Start);
                double into = position - item.Start, left = item.End - position;

                if (item.FadeIn > 0 && into < item.FadeIn)
                    volume *= into / item.FadeIn;

                if (item.FadeOut > 0 && left < item.FadeOut)
                    volume *= left / item.FadeOut;

                player.Volume = Math.Clamp(volume, 0, 1);

                if (Math.Abs(player.Position.TotalSeconds - want) > 0.4)
                    player.Position = TimeSpan.FromSeconds(want);
            }
        }

        // Items the playhead has left stop.
        foreach (string id in sound.Keys.Where(id => !wanted.Contains(id)).ToList())
        {
            sound[id].Close();
            sound.Remove(id);
        }
    }

    private void StopAudio()
    {
        foreach (WpfMedia.MediaPlayer player in sound.Values)
            player.Close();

        sound.Clear();
    }

    // ---------------------------------------------------------------- the exact picture while paused

    private ExportOptions PreviewOptions => new(Height: 540);

    // An open video holds tens of MB in the media pipeline. While the timeline stays paused for a while the player lets go of
    // its file (the exact picture on show is a separate image); the next move of the playhead opens it again.
    private System.Windows.Forms.Timer? mediaIdle;

    private void ArmMediaIdle()
    {
        if (IsDisposed)
            return;

        if (mediaIdle == null)
        {
            mediaIdle = new System.Windows.Forms.Timer { Interval = 20_000 };
            mediaIdle.Tick += (_, _) => ReleaseMedia();
        }

        mediaIdle.Stop();
        mediaIdle.Start();
    }

    private int openWait;

    // Let go of the file and forget it, so the next ShowMain opens it from the start.
    private void ReopenMedia()
    {
        media.Stop();
        media.Close();
        media.Source = null;
        loadedPath = null;
        opened = false;
        loadedIndex = -2;
    }

    private void ReleaseMedia()
    {
        mediaIdle?.Stop();

        if (playing || scrubbing || IsDisposed || loadedPath == null)
            return;

        media.Stop();
        media.Close();
        media.Source = null;
        loadedPath = null;
        opened = false;
        loadedIndex = -2;
        StopAudio();
        MemoryTrimmer.TrimSoon(1500);
    }

    private void SchedulePreview(int delay = 220)
    {
        if (playing || IsDisposed || scrubbing)
            return;

        ArmMediaIdle();

        // With the player open its raw frame is on show straight away and the exact one replaces it when it is ready.
        // With no player open the last exact picture stays up until the new one arrives (no black flash).
        if (loadedPath != null)
            shown.Visibility = System.Windows.Visibility.Collapsed;
        previewTimer.Stop();
        previewTimer.Interval = Math.Max(1, delay);
        previewTimer.Start();
    }

    private async Task RenderPreviewAsync()
    {
        if (IsDisposed || project.IsEmpty)
        {
            shown.Visibility = System.Windows.Visibility.Collapsed;
            return;
        }

        previewCancel?.Cancel();
        previewCancel = new CancellationTokenSource();
        CancellationToken token = previewCancel.Token;
        int generation = ++previewGeneration;
        double at = Math.Min(view.Position, Math.Max(0, project.TotalLength - 0.04));

        // ffmpeg takes the first frame at or after the second: a hair earlier, so a moment exactly on a frame gives that frame and not the next.
        if (project.Locate(at).Offset > 0.003)
            at -= 0.002;

        // Stickers are drawn here, on the interface thread, before ffmpeg is started.
        Bitmap? picture = await VideoOps.ProjectFrameAsync(ffmpeg, project, at, PreviewOptions, item => StickerRenderer.PngFor(item.Emoji), token);

        if (IsDisposed || token.IsCancellationRequested || generation != previewGeneration || playing)
        {
            picture?.Dispose();
            return;
        }

        if (picture == null)
        {
            shown.Visibility = System.Windows.Visibility.Collapsed;
            return;
        }

        shown.Source = ToImage(picture);
        shown.Visibility = System.Windows.Visibility.Visible;
    }

    private static BitmapImage ToImage(Bitmap picture)
    {
        using MemoryStream stream = new();
        picture.Save(stream, System.Drawing.Imaging.ImageFormat.Bmp);
        picture.Dispose();
        stream.Position = 0;

        BitmapImage image = new();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    // ---------------------------------------------------------------- effects while playing
    // Drawing every frame through ffmpeg while the video plays would starve the player. Instead each stretch with an effect is
    // rendered once, in the background, as a small clip (the exact finished picture, 360p) and that clip is played over the player.

    private sealed class EffectClip
    {
        public double From, To;
        public string Path = "";
        public bool Ready;
    }

    private readonly List<EffectClip> effectClips = new();
    private string effectClipKey = "";
    private CancellationTokenSource? effectClipCancel;
    private EffectClip? effectPlaying;

    // Is an effect working on a clip at this second of the timeline?
    private bool EffectActiveAt(double second) =>
        project.AllItems.Any(i => i.Kind is ItemKind.Video or ItemKind.Image && i.Effect.Length > 0 &&
            second >= i.Start + i.EffectSpan().From && second < i.Start + i.EffectSpan().To);

    // Anything changed: the clips are out of date until they are made again (a moment after the last change).
    private void EffectClipsStale()
    {
        // A change that alters nothing in the picture (a click on the same effect, a selection) keeps the clips as they are.
        if (project.Signature() == effectClipKey)
            return;

        foreach (EffectClip clip in effectClips)
            clip.Ready = false;

        StopEffectClip();
        effectTimer.Stop();
        effectTimer.Start();
    }

    private async void BuildEffectClips()
    {
        effectTimer.Stop();

        try
        {
            string key = project.Signature();

            if (key == effectClipKey || IsDisposed)
                return;

            effectClipKey = key;
            effectClipCancel?.Cancel();
            effectClipCancel = new CancellationTokenSource();
            CancellationToken token = effectClipCancel.Token;
            DropEffectClips();

            // The stretches with an effect, joined where they touch.
            List<(double From, double To)> spans = project.AllItems
                .Where(i => i.Kind is ItemKind.Video or ItemKind.Image && i.Effect.Length > 0)
                .Select(i => (From: i.Start + i.EffectSpan().From, To: i.Start + i.EffectSpan().To))
                .OrderBy(s => s.From).ToList();

            List<(double From, double To)> joined = new();

            foreach ((double from, double to) in spans)
            {
                if (joined.Count > 0 && from <= joined[^1].To + 0.05)
                    joined[^1] = (joined[^1].From, Math.Max(joined[^1].To, to));
                else
                    joined.Add((from, to));
            }

            foreach ((double from, double to) in joined)
            {
                EffectClip clip = new() { From = from, To = to, Path = Path.Combine(Path.GetTempPath(), "um-fx-" + Guid.NewGuid().ToString("N") + ".mp4") };
                effectClips.Add(clip);

                ExportPlan plan = ProjectExport.Build(project, clip.Path, new ExportOptions(Height: 360), item => StickerRenderer.PngFor(item.Emoji),
                    from, frame: false, windowEnd: to, proxy: true);
                string error = await VideoOps.RunAsync(ffmpeg, plan, clip.Path, null, token);

                if (token.IsCancellationRequested || IsDisposed)
                    return;

                clip.Ready = error.Length == 0 && File.Exists(clip.Path);
            }
        }
        catch
        {
            // The effect then simply shows when paused.
        }
    }

    private void DropEffectClips()
    {
        StopEffectClip();

        foreach (EffectClip clip in effectClips)
        {
            try { File.Delete(clip.Path); } catch { }
        }

        effectClips.Clear();
    }

    private void StopEffectClip()
    {
        if (effectPlaying == null)
            return;

        effectPlaying = null;
        effectOpened = false;
        effectMedia.Pause();
        effectMedia.Visibility = System.Windows.Visibility.Collapsed;
        effectMedia.Source = null;
    }

    // While playing: inside an effect the made clip plays over the player, in step with the timeline.
    private void LiveEffects(double position)
    {
        EffectClip? clip = effectClips.FirstOrDefault(c => c.Ready && position >= c.From && position < c.To);

        if (clip == null)
        {
            StopEffectClip();

            if (EffectActiveAt(position))
                SetStatus("Preparing the effect preview...");

            return;
        }

        double want = position - clip.From;

        if (effectPlaying != clip)
        {
            // The made clip is shown only once it has opened (it would sit on its first frame before that).
            effectPlaying = clip;
            effectOpened = false;
            effectMedia.Source = new Uri(clip.Path);
            effectMedia.Play();
        }
        else if (effectOpened && Math.Abs(effectMedia.Position.TotalSeconds - want) > 0.5)
        {
            effectMedia.Position = TimeSpan.FromSeconds(want);
        }
    }

    private bool effectOpened;

    private void OnEffectOpened()
    {
        if (effectPlaying == null || !playing)
            return;

        effectOpened = true;
        effectMedia.Position = TimeSpan.FromSeconds(Math.Max(0, view.Position - effectPlaying.From));
        effectMedia.Visibility = System.Windows.Visibility.Visible;
    }

    // ---------------------------------------------------------------- dragging an effect bar: the picture follows live

    private bool scrubbing;
    private double scrubAt;

    private void ScrubEffect(double at)
    {
        if (playing)
            TogglePlay();

        scrubAt = at;
        view.Position = at;
        view.Invalidate();
        UpdateTime();
        RequestLiveFrame();
    }

    // Any drag (a slider, a clip's edge, a move): the exact picture is redrawn from the newest state, one after another,
    // so the preview follows the mouse instead of waiting for it to stop. While playing, the live stage already follows.
    private void LiveFrame()
    {
        if (playing || IsDisposed)
            return;

        scrubAt = view.Position;

        // The player opens for the drag: its raw picture follows the mouse at once (size, place, turn and trim are exact in it),
        // and the exact one (colours, effects) replaces it when ffmpeg has drawn it.
        if (!dragOpen)
        {
            dragOpen = true;
            ShowMain(view.Position, false);
        }

        if (opened)
            shown.Visibility = System.Windows.Visibility.Collapsed;

        // Only colours, filters and effects need ffmpeg's drawing; the rest is already exact in the player (one process less per move).
        if (NeedsExactFrame(view.Position))
        {
            RequestLiveFrame();
        }
        else
        {
            scrubbing = true;
            previewTimer.Stop();
        }
    }

    private bool NeedsExactFrame(double second) =>
        project.AllItems.Any(i => i.Kind is ItemKind.Video or ItemKind.Image && second >= i.Start && second < i.End &&
            (i.Brightness != 0 || i.Contrast != 100 || i.Saturation != 100 || i.Vignette > 0 || i.Temperature != 0 || i.Blur > 0 ||
             i.Filter.Length > 0 || i.Effect.Length > 0));

    private bool dragOpen;

    private LatestWins? liveFrames;

    private void RequestLiveFrame()
    {
        scrubbing = true;
        previewTimer.Stop();
        (liveFrames ??= new LatestWins(RenderLiveFrame)).Request();
    }

    private void EndScrub()
    {
        scrubbing = false;
        dragOpen = false;
        liveFrames?.Stop();
        FinishDrag();
        SchedulePreview(0);
    }

    // One picture after another (see LatestWins): each is drawn from the newest state of the project.
    private async Task RenderLiveFrame(CancellationToken token)
    {
        double at = Math.Min(scrubAt, Math.Max(0, project.TotalLength - 0.04));
        Bitmap? picture = await VideoOps.ProjectFrameAsync(ffmpeg, project, at, new ExportOptions(Height: 270),
            item => StickerRenderer.PngFor(item.Emoji), token);

        if (picture == null || IsDisposed || !scrubbing || playing || token.IsCancellationRequested)
        {
            picture?.Dispose();
            return;
        }

        shown.Source = ToImage(picture);
        shown.Visibility = System.Windows.Visibility.Visible;
    }

    // ---------------------------------------------------------------- thumbnails

    private Bitmap? ThumbnailFor(EditItem item)
    {
        if (!settings.EditorThumbnails || item.Kind != ItemKind.Video)
            return null;

        string key = item.Path + "|" + Math.Round(item.In, 1).ToString("0.0");

        if (thumbs.TryGetValue(key, out Bitmap? ready))
            return ready;

        if (thumbsLoading.Add(key))
        {
            string path = item.Path;
            double at = item.In;

            _ = Task.Run(async () =>
            {
                Bitmap? frame = await VideoOps.FrameAsync(ffmpeg, path, at, 160, CancellationToken.None);

                if (frame == null || IsDisposed)
                    return;

                BeginInvoke(new Action(() =>
                {
                    thumbs[key] = frame;
                    view.Invalidate();
                    RefreshMediaTiles();
                }));
            });
        }

        return null;
    }
}
