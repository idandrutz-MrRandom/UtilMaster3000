using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// COLOUR PICKER
// Freezes the screen, shows a magnifier at the cursor and
// picks the pixel under it when you CLICK (no click-through).
//   click = pick      Esc / right-click = cancel
//   arrow keys nudge the cursor one pixel
// ======================================================

internal sealed class ColorPickerForm : Form
{
    private const int Grid = 15;   // pixels shown in the loupe (odd)
    private const int Zoom = 10;   // size of each pixel in the loupe

    private readonly Bitmap shot;
    private Point mouse;
    private Rectangle lastLoupe = Rectangle.Empty;

    public Color PickedColor { get; private set; }

    private ColorPickerForm(Bitmap screenshot, Rectangle bounds)
    {
        shot = screenshot;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        BackColor = Color.Black;

        mouse = PointToClient(Cursor.Position);
    }

    public static Color? Pick(Bitmap screenshot, Rectangle bounds)
    {
        using ColorPickerForm form = new(screenshot, bounds);

        return form.ShowDialog() == DialogResult.OK
            ? form.PickedColor
            : null;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
    }

    private Rectangle LoupeRect(Point at)
    {
        int width = Grid * Zoom;
        int height = Grid * Zoom + 30;

        int x = at.X + 24;
        int y = at.Y + 24;

        if (x + width > ClientSize.Width - 4)
            x = at.X - 24 - width;

        if (y + height > ClientSize.Height - 4)
            y = at.Y - 24 - height;

        return new Rectangle(x, y, width, height);
    }

    private Color PixelUnder(Point at)
    {
        int x = Math.Clamp(at.X, 0, shot.Width - 1);
        int y = Math.Clamp(at.Y, 0, shot.Height - 1);

        return shot.GetPixel(x, y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        mouse = e.Location;

        Rectangle now = LoupeRect(mouse);

        // Repaint only the old and new loupe areas.
        Invalidate(Rectangle.Inflate(lastLoupe, 6, 6));
        Invalidate(Rectangle.Inflate(now, 6, 6));

        lastLoupe = now;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Left)
        {
            PickedColor = PixelUnder(e.Location);
            DialogResult = DialogResult.OK;
        }
        else
        {
            DialogResult = DialogResult.Cancel;
        }

        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        Point p = Cursor.Position;

        switch (e.KeyCode)
        {
            case Keys.Escape:
                DialogResult = DialogResult.Cancel;
                Close();
                break;

            case Keys.Left: Cursor.Position = new Point(p.X - 1, p.Y); break;
            case Keys.Right: Cursor.Position = new Point(p.X + 1, p.Y); break;
            case Keys.Up: Cursor.Position = new Point(p.X, p.Y - 1); break;
            case Keys.Down: Cursor.Position = new Point(p.X, p.Y + 1); break;

            case Keys.Enter:
                PickedColor = PixelUnder(PointToClient(Cursor.Position));
                DialogResult = DialogResult.OK;
                Close();
                break;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;

        g.DrawImageUnscaled(shot, 0, 0);

        Rectangle loupe = LoupeRect(mouse);
        Rectangle magnifier = new(loupe.X, loupe.Y, Grid * Zoom, Grid * Zoom);

        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        g.FillRectangle(Brushes.Black, Rectangle.Inflate(loupe, 2, 2));

        g.DrawImage(
            shot,
            magnifier,
            new Rectangle(mouse.X - Grid / 2, mouse.Y - Grid / 2, Grid, Grid),
            GraphicsUnit.Pixel
        );

        // Mark the pixel that will be picked.
        Rectangle center = new(
            magnifier.X + Grid / 2 * Zoom,
            magnifier.Y + Grid / 2 * Zoom,
            Zoom, Zoom
        );

        g.DrawRectangle(Pens.Black, Rectangle.Inflate(center, 1, 1));
        g.DrawRectangle(Pens.White, center);

        Color color = PixelUnder(mouse);
        string hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        Rectangle bar = new(loupe.X, magnifier.Bottom, loupe.Width, 30);

        using (SolidBrush barBrush = new(Color.FromArgb(26, 27, 38)))
            g.FillRectangle(barBrush, bar);

        using (SolidBrush swatch = new(color))
            g.FillRectangle(swatch, bar.X + 6, bar.Y + 6, 18, 18);

        g.DrawRectangle(Pens.White, bar.X + 6, bar.Y + 6, 18, 18);

        TextRenderer.DrawText(
            g,
            $"{hex}   click to pick",
            Font,
            new Rectangle(bar.X + 30, bar.Y, bar.Width - 34, bar.Height),
            Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left
        );
    }
}

// ======================================================
// REGION SELECTOR
// Freezes the screen dimmed; drag a rectangle to choose.
//   release = confirm   Esc / right-click = cancel
// ======================================================

internal sealed class RegionSelector : Form
{
    private readonly Bitmap shot;
    private readonly string hint;

    private Point? anchor;
    private Rectangle selection = Rectangle.Empty;

    public Rectangle Result { get; private set; }

    private RegionSelector(Bitmap screenshot, Rectangle bounds, string hint)
    {
        shot = screenshot;
        this.hint = hint;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        BackColor = Color.Black;
    }

    /// <summary>Returns the chosen area in screenshot coordinates, or null.</summary>
    public static Rectangle? Select(
        Bitmap screenshot, Rectangle bounds, string hint)
    {
        IntPtr front = Native.GetForegroundWindow();
        using RegionSelector form = new(screenshot, bounds, hint);

        bool chosen = form.ShowDialog() == DialogResult.OK;
        GiveBack(front);

        return chosen ? form.Result : null;
    }

    // Over a game: the game keeps the mouse locked (often to the middle of its window) and keeps the keyboard, so nothing could be
    // dragged and Esc went to the game. The lock is let go and the focus taken for the choosing, then given back.
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Cursor.Clip = Rectangle.Empty;

        // (Windows lets only the program in front hand the focus on: its input is joined for that moment)
        IntPtr front = Native.GetForegroundWindow();
        uint theirs = front == IntPtr.Zero || front == Handle ? 0 : Native.GetWindowThreadProcessId(front, out _);
        uint mine = Native.GetCurrentThreadId();
        bool joined = theirs != 0 && theirs != mine && Native.AttachThreadInput(mine, theirs, true);

        try
        {
            Native.SetForegroundWindow(Handle);
            Activate();
        }
        finally
        {
            if (joined)
                Native.AttachThreadInput(mine, theirs, false);
        }
    }

    private static void GiveBack(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindowVisible(window))
            return;

        if (IsIconic(window))           // (a full-screen game steps down to the taskbar when it loses focus)
            ShowWindow(window, 9 /* SW_RESTORE */);

        Native.SetForegroundWindow(window);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);

    private static Rectangle Normalize(Point a, Point b) =>
        Rectangle.FromLTRB(
            Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
            Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Left)
        {
            anchor = e.Location;
            selection = Rectangle.Empty;
        }
        else
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (anchor == null)
            return;

        Rectangle old = selection;
        selection = Normalize(anchor.Value, e.Location);

        Invalidate(Rectangle.Inflate(old, 50, 50));
        Invalidate(Rectangle.Inflate(selection, 50, 50));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (e.Button != MouseButtons.Left || anchor == null)
            return;

        anchor = null;

        if (selection.Width >= 4 && selection.Height >= 4)
        {
            Result = selection;
            DialogResult = DialogResult.OK;
            Close();
        }
        else
        {
            // A plain click: start over.
            selection = Rectangle.Empty;
            Invalidate();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;

        g.DrawImageUnscaled(shot, 0, 0);

        using (SolidBrush dim = new(Color.FromArgb(140, 0, 0, 0)))
            g.FillRectangle(dim, ClientRectangle);

        if (selection.Width > 0 && selection.Height > 0)
        {
            // Show the chosen area at full brightness.
            g.SetClip(selection);
            g.DrawImageUnscaled(shot, 0, 0);
            g.ResetClip();

            using Pen border = new(Color.White, 2f);
            g.DrawRectangle(border, selection);

            string size = $"{selection.Width} × {selection.Height}";

            int labelY = selection.Top > 28 ? selection.Top - 26 : selection.Bottom + 6;

            Rectangle label = new(selection.Left, labelY, 120, 20);

            using SolidBrush back = new(Color.FromArgb(220, 26, 27, 38));
            g.FillRectangle(back, label);

            TextRenderer.DrawText(
                g, size, Font, label, Color.White,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
        else
        {
            TextRenderer.DrawText(
                g, hint, Font,
                new Rectangle(0, 40, ClientSize.Width, 30),
                Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}

// ======================================================
// GIF RECORDER  (built in, no extra software needed)
// Records a screen region to an animated GIF, writing each
// frame as it is captured so memory stays small.
// ======================================================

internal sealed class GifRecorder
{
    private readonly int maxWidth;

    private readonly Rectangle region;
    private readonly int outWidth;
    private readonly int outHeight;
    private readonly ImageCodecInfo codec;

    private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    private readonly Stopwatch clock = Stopwatch.StartNew();

    private Bitmap? first;
    private long lastFrameMs;

    public string Path { get; }
    public int Frames { get; private set; }
    public int MaxSeconds { get; set; } = 30;

    /// <summary>Raised when the time limit is reached.</summary>
    public event Action? AutoStopped;

    public GifRecorder(Rectangle region, string path, int fps = 10, int maxWidth = 720)
    {
        this.region = region;
        Path = path;

        this.maxWidth = Math.Clamp(maxWidth, 240, 1920);
        timer.Interval = Math.Max(20, 1000 / Math.Clamp(fps, 2, 30));

        double scale = Math.Min(1.0, this.maxWidth / (double)region.Width);

        outWidth = Math.Max(2, (int)(region.Width * scale));
        outHeight = Math.Max(2, (int)(region.Height * scale));

        codec = ImageCodecInfo.GetImageEncoders()
            .First(c => c.FormatID == ImageFormat.Gif.Guid);
    }

    public void Start()
    {
        timer.Tick += (_, _) =>
        {
            try
            {
                CaptureFrame();
            }
            catch
            {
                AutoStopped?.Invoke();
                return;
            }

            if (clock.Elapsed.TotalSeconds >= MaxSeconds)
                AutoStopped?.Invoke();
        };

        CaptureFrame();
        timer.Start();
    }

    private static PropertyItem MakeItem(int id, short type, byte[] value)
    {
        // PropertyItem has no public constructor.
        PropertyItem item = (PropertyItem)RuntimeHelpers
            .GetUninitializedObject(typeof(PropertyItem));

        item.Id = id;
        item.Type = type;
        item.Len = value.Length;
        item.Value = value;

        return item;
    }

    /// <summary>Captures and appends one frame (called by the timer).</summary>
    public void CaptureFrame()
    {
        long now = clock.ElapsedMilliseconds;

        // Real time since the previous frame, in 1/100 s, so playback
        // speed matches even when encoding is slower than the timer.
        int delay = Frames == 0
            ? 10
            : Math.Clamp((int)((now - lastFrameMs) / 10), 2, 200);

        lastFrameMs = now;

        using Bitmap raw = new(
            region.Width, region.Height, PixelFormat.Format24bppRgb);

        using (Graphics g = Graphics.FromImage(raw))
        {
            g.CopyFromScreen(region.Location, Point.Empty, region.Size);
        }

        using Bitmap frame = new(
            outWidth, outHeight, PixelFormat.Format24bppRgb);

        using (Graphics g = Graphics.FromImage(frame))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(raw, 0, 0, outWidth, outHeight);
        }

        frame.SetPropertyItem(
            MakeItem(0x5100, 4, BitConverter.GetBytes(delay)));

        if (first == null)
        {
            first = (Bitmap)frame.Clone();

            // Loop forever.
            first.SetPropertyItem(MakeItem(0x5101, 3, new byte[] { 0, 0 }));

            using EncoderParameters start = new(1);

            start.Param[0] = new EncoderParameter(
                Encoder.SaveFlag, (long)EncoderValue.MultiFrame);

            first.Save(Path, codec, start);
        }
        else
        {
            using EncoderParameters add = new(1);

            add.Param[0] = new EncoderParameter(
                Encoder.SaveFlag, (long)EncoderValue.FrameDimensionTime);

            first.SaveAdd(frame, add);
        }

        Frames++;
    }

    public string Stop()
    {
        timer.Stop();
        timer.Dispose();

        if (first != null)
        {
            using EncoderParameters flush = new(1);

            flush.Param[0] = new EncoderParameter(
                Encoder.SaveFlag, (long)EncoderValue.Flush);

            first.SaveAdd(flush);
            first.Dispose();
            first = null;
        }

        return Path;
    }
}

// ======================================================
// MP4 RECORDER  (uses ffmpeg when it is installed)
// ======================================================

internal sealed class FfmpegRecorder
{
    private static string? cachedPath;
    private static bool searched;

    private readonly Process process;
    private AudioTrackRecorder? pc, mic;

    public string Path { get; }

    private FfmpegRecorder(Process process, string path)
    {
        this.process = process;
        Path = path;
    }

    /// <summary>Look again next time (after ffmpeg was downloaded).</summary>
    public static void ForgetSearch()
    {
        searched = false;
        cachedPath = null;
    }

    public static string? FindFfmpeg()
    {
        if (searched)
            return cachedPath;

        searched = true;

        try
        {
            // The copy the app downloaded itself comes first.
            if (File.Exists(FfmpegInstaller.OwnCopyPath))
            {
                cachedPath = FfmpegInstaller.OwnCopyPath;
                return cachedPath;
            }

            string[] extra =
            {
                System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "WinGet", "Links"),
                System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "ffmpeg", "bin"),
                @"C:\ffmpeg\bin"
            };

            string[] fromPath = (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(System.IO.Path.PathSeparator,
                    StringSplitOptions.RemoveEmptyEntries);

            foreach (string folder in fromPath.Concat(extra))
            {
                string candidate = System.IO.Path.Combine(
                    folder.Trim('"'), "ffmpeg.exe");

                if (File.Exists(candidate))
                {
                    cachedPath = candidate;
                    break;
                }
            }
        }
        catch
        {
            cachedPath = null;
        }

        return cachedPath;
    }

    /// <summary>The choices for one video recording.</summary>
    public sealed record Options(
        int Fps = 30, int Crf = 18, string Preset = "veryfast", int ScalePercent = 100,
        bool Cursor = true, int Encoder = 0, int AudioKbps = 192, bool Sound = true,
        bool Mic = false, string MicDevice = "", int PcVolume = 100, int MicVolume = 100, bool CleanVoice = true);

    private int audioKbps = 192;

    // Encoder names for each choice (0 = the CPU).
    public static readonly string[] EncoderNames = { "libx264", "h264_nvenc", "h264_amf", "h264_qsv" };

    /// <summary>True when this PC can really encode with that encoder (a tiny test encode).</summary>
    public static bool EncoderWorks(string ffmpeg, int encoder)
    {
        if (encoder <= 0)
            return true;

        try
        {
            ProcessStartInfo info = new(ffmpeg,
                $"-hide_banner -v error -f lavfi -i nullsrc=s=256x144:d=0.2 -c:v {EncoderNames[Math.Clamp(encoder, 0, 3)]} -f null -")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using Process test = Process.Start(info)!;
            test.ErrorDataReceived += (_, _) => { };
            test.BeginErrorReadLine();

            if (!test.WaitForExit(10_000))
            {
                test.Kill();
                return false;
            }

            return test.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static FfmpegRecorder Start(
        string ffmpeg, Rectangle region, string path, int fps, int crf,
        bool sound = true) =>
        Start(ffmpeg, region, path, new Options(fps, crf, Sound: sound));

    /// <summary>
    /// Starts an H.264 recording.
    ///  * crf: quality (lower = better; 23 standard, 18 high, 14 max)
    ///  * fragmented MP4 with a keyframe every 2 s, so even if the PC
    ///    crashes or the disk fills up, everything but the last couple
    ///    of seconds is still a playable file. Length is unlimited.
    /// </summary>
    public static FfmpegRecorder Start(string ffmpeg, Rectangle region, string path, Options o)
    {
        // H.264 wants even dimensions.
        int width = region.Width & ~1;
        int height = region.Height & ~1;

        int fps = Math.Clamp(o.Fps, 5, 120);
        int crf = Math.Clamp(o.Crf, 0, 51);

        // A smaller picture (a percentage of the area), kept to even numbers.
        int percent = Math.Clamp(o.ScalePercent, 10, 100);
        string scale = percent < 100
            ? $"-vf \"scale=trunc(iw*{percent}/200)*2:trunc(ih*{percent}/200)*2:flags=lanczos\" "
            : "";

        string encode = Math.Clamp(o.Encoder, 0, 3) switch
        {
            1 => $"-c:v h264_nvenc -preset p4 -rc vbr -cq {crf} -b:v 0 -pix_fmt yuv420p ",
            2 => $"-c:v h264_amf -quality balanced -rc cqp -qp_i {crf} -qp_p {crf} -pix_fmt yuv420p ",
            3 => $"-c:v h264_qsv -global_quality {crf} -pix_fmt nv12 ",
            _ => $"-c:v libx264 -preset {(o.Preset is "ultrafast" or "veryfast" or "faster" or "medium" ? o.Preset : "veryfast")} -crf {crf} -pix_fmt yuv420p "
        };

        string args =
            $"-y -hide_banner -f gdigrab -framerate {fps} -draw_mouse {(o.Cursor ? 1 : 0)} " +
            $"-offset_x {region.X} -offset_y {region.Y} " +
            $"-video_size {width}x{height} -i desktop " +
            scale + encode +
            $"-g {fps * 2} -movflags +frag_keyframe+empty_moov+default_base_moof " +
            $"\"{path}\"";

        ProcessStartInfo info = new(ffmpeg, args)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        Process process = Process.Start(info)
            ?? throw new InvalidOperationException("ffmpeg did not start");

        ChildJob.Add(process);

        // Keep the tail of ffmpeg's log: it explains any failure.
        FfmpegRecorder recorder = new(process, path)
        {
            audioKbps = Math.Clamp(o.AudioKbps, 64, 512),
            MicDevice = o.MicDevice, PcVolume = o.PcVolume, MicVolume = o.MicVolume, CleanVoice = o.CleanVoice
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                recorder.LastLog = e.Data;
        };

        process.BeginErrorReadLine();

        recorder.StartSound(o.Sound, o.Mic);

        return recorder;
    }

    // Each sound goes to a WAV of its own next to the video; they are mixed into it when the recording stops. Either can be
    // switched on or off while recording (a track that starts late has silence before it).
    private readonly System.Diagnostics.Stopwatch soundClock = new();

    public int PcVolume { get; set; } = 100;
    public int MicVolume { get; set; } = 100;
    public bool CleanVoice { get; set; } = true;
    public string MicDevice { get; set; } = "";

    public bool PcOn => pc is { Muted: false };
    public bool MicOn => mic is { Muted: false };

    /// <summary>How loud the microphone is right now, 0 - 1.</summary>
    public float MicLevel => MicOn ? mic!.Level : 0;

    private void StartSound(bool computer, bool voice)
    {
        // Begin with the picture: wait for the first video data.
        for (int i = 0; i < 60 && !File.Exists(Path) && !process.HasExited; i++)
            System.Threading.Thread.Sleep(50);

        soundClock.Start();

        if (computer)
            SetPc(true);

        if (voice)
            SetMic(true);
    }

    /// <summary>The computer's sound in the recording or not (the speakers are not touched). False: it could not be taken.</summary>
    public bool SetPc(bool on) => Switch(ref pc, on, microphone: false);

    /// <summary>The microphone in the recording or not. False: Windows did not give it.</summary>
    public bool SetMic(bool on) => Switch(ref mic, on, microphone: true);

    private bool Switch(ref AudioTrackRecorder? track, bool on, bool microphone)
    {
        if (track != null)
        {
            track.Muted = !on;
            return true;
        }

        if (!on)
            return true;

        AudioTrackRecorder made = new(TrackFile(microphone), microphone, MicDevice, soundClock.Elapsed.TotalSeconds);

        if (!made.Start())
        {
            made.Dispose();
            TryDelete(TrackFile(microphone));
            return false;
        }

        track = made;
        return true;
    }

    private string TrackFile(bool microphone) => System.IO.Path.ChangeExtension(Path, microphone ? ".voice.wav" : ".sound.wav");

    private static void TryDelete(string? file)
    {
        try
        {
            if (file != null && File.Exists(file))
                File.Delete(file);
        }
        catch
        {
            // Leftover temp file; harmless.
        }
    }

    // How ffmpeg mixes the tracks: each at its volume (the voice cleaned of rumble and hiss when wanted), then added without
    // making either quieter, with a limiter so the sum does not crackle.
    internal static string MixFilter(IReadOnlyList<bool> microphones, int pcVolume, int micVolume, bool cleanVoice)
    {
        var filter = new System.Text.StringBuilder();

        for (int i = 0; i < microphones.Count; i++)
        {
            int volume = Math.Clamp(microphones[i] ? micVolume : pcVolume, 0, 400);
            string clean = microphones[i] && cleanVoice ? "highpass=f=80,afftdn=nf=-25," : "";
            filter.Append(System.Globalization.CultureInfo.InvariantCulture, $"[{i + 1}:a]{clean}volume={volume / 100.0:0.00}[a{i}];");
        }

        for (int i = 0; i < microphones.Count; i++)
            filter.Append($"[a{i}]");

        if (microphones.Count > 1)
            filter.Append($"amix=inputs={microphones.Count}:duration=longest:normalize=0,");

        return filter.Append("alimiter=limit=0.97:level=false[a]").ToString();
    }

    // Joins picture and sound (the picture is copied, not re-encoded).
    private void MergeSound()
    {
        List<bool> tracks = new[] { false, true }.Where(m => File.Exists(TrackFile(m))).ToList();

        if (tracks.Count == 0 || !File.Exists(Path))
            return;

        string? ffmpeg = FindFfmpeg();

        if (ffmpeg == null)
            return;

        string merged = System.IO.Path.ChangeExtension(Path, ".merged.mp4");

        try
        {
            ProcessStartInfo info = new(ffmpeg,
                $"-y -hide_banner -i \"{Path}\" " + string.Concat(tracks.Select(m => $"-i \"{TrackFile(m)}\" ")) +
                $"-filter_complex \"{MixFilter(tracks, PcVolume, MicVolume, CleanVoice)}\" " +
                $"-map 0:v:0 -map \"[a]\" -c:v copy -c:a aac -ac 2 -ar 48000 -b:a {audioKbps}k -shortest " +
                $"-movflags +faststart \"{merged}\"")
            {
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using Process mux = Process.Start(info)!;
            ChildJob.Add(mux);
            mux.ErrorDataReceived += (_, _) => { };
            mux.BeginErrorReadLine();

            if (!mux.WaitForExit(180_000))
            {
                mux.Kill();
                return;
            }

            if (mux.ExitCode == 0 && File.Exists(merged) && new FileInfo(merged).Length > 0)
                File.Move(merged, Path, overwrite: true);
        }
        catch
        {
            // Keep the silent video rather than lose it.
        }
        finally
        {
            TryDelete(merged);
        }
    }

    public string LastLog { get; private set; } = "";

    public bool HasExited => process.HasExited;

    public string Stop()
    {
        try
        {
            if (!process.HasExited)
            {
                // "q" makes ffmpeg finish the file properly.
                process.StandardInput.WriteLine("q");
                process.StandardInput.Flush();

                // The sound ends together with the picture.
                pc?.Stop();
                mic?.Stop();

                if (!process.WaitForExit(6000))
                    process.Kill();
            }
        }
        catch
        {
            // Already gone.
        }
        finally
        {
            process.Dispose();
        }

        if (pc != null || mic != null)
        {
            pc?.Stop();
            mic?.Stop();
            MergeSound();
            TryDelete(TrackFile(false));
            TryDelete(TrackFile(true));
        }

        return Path;
    }
}
