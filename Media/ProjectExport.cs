using System.Globalization;
using System.IO;
using System.Text;

namespace UtilMaster3000;

// ======================================================
// PROJECT EXPORT  (turns an editor project into one ffmpeg command)
// Every picture item becomes a layer that is put on the frame at its time: the main lane first (clips joined
// with their transitions), then overlay pictures / videos, stickers and text. Sound items are delayed to their
// place and mixed. The same compiler draws a single frame (for the exact preview while paused): it only reads
// what is needed for that moment.
//
//   ExportPlan plan = ProjectExport.Build(project, output, settings);
//   ExportPlan frame = ProjectExport.Build(project, png, settings, windowStart: 12.5, frame: true);
// ======================================================

/// <summary>How a project is exported. Height is the short side of the picture (0 = like the first clip).</summary>
internal sealed record ExportOptions(EditFormat Format = EditFormat.Mp4, int Height = 0, int Crf = 21, int Fps = 30,
    int MaxMegabytes = 0, bool Normalize = false, double SpeedUp = 1, string Preset = "veryfast", int AudioKbps = 128);

internal sealed class ExportPlan
{
    public string Arguments { get; init; } = "";
    public List<string> TempFiles { get; init; } = new();

    /// <summary>Seconds of picture that will be written (for the progress).</summary>
    public double Seconds { get; init; }
}

internal static class ProjectExport
{
    private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";

    private static string Hex(string colour)
    {
        string c = colour.TrimStart('#');
        return "0x" + (c.Length == 6 ? c : "FFFFFF");
    }

    private static string FilterPath(string path) => path.Replace('\\', '/').Replace(":", "\\:");

    // atempo only accepts 0.5 - 2.0 each, so bigger changes are chained.
    private static IEnumerable<string> Tempo(double speed)
    {
        while (speed > 2.0)
        {
            yield return "atempo=2.0";
            speed /= 2.0;
        }

        while (speed < 0.5)
        {
            yield return "atempo=0.5";
            speed /= 0.5;
        }

        yield return "atempo=" + Num(speed);
    }

    /// <summary>The frame size of an export: (width, height), both even.</summary>
    public static (int Width, int Height) CanvasSize(EditProject project, ExportOptions options)
    {
        EditItem? first = project.Main.Items.FirstOrDefault(i => i.Info is { HasVideo: true }) ??
                          project.AllItems.FirstOrDefault(i => i.Info is { HasVideo: true });

        int sourceW = 1920, sourceH = 1080;

        if (first?.Info != null)
        {
            bool turned = first.Rotation is 90 or 270 or -90 or -270;
            sourceW = turned ? first.Info.Height : first.Info.Width;
            sourceH = turned ? first.Info.Width : first.Info.Height;
        }

        double aspect = project.AspectW > 0 && project.AspectH > 0 ? (double)project.AspectW / project.AspectH : (double)sourceW / Math.Max(1, sourceH);

        int shortSide = options.Height > 0
            ? options.Height
            : project.AspectW > 0 ? Math.Min(Math.Min(sourceW, sourceH), 1080) : Math.Min(sourceW, sourceH);

        int w, h;

        if (aspect >= 1)
        {
            h = shortSide;
            w = (int)Math.Round(shortSide * aspect);
        }
        else
        {
            w = shortSide;
            h = (int)Math.Round(shortSide / aspect);
        }

        return (Math.Max(2, w / 2 * 2), Math.Max(2, h / 2 * 2));
    }

    // ---------------------------------------------------------------- the graph

    private sealed class Graph
    {
        public readonly StringBuilder Text = new();
        private int count;

        public string Next(string prefix) => prefix + count++;

        /// <summary>Runs filters on a stream; returns the label of the result.</summary>
        public string Run(string input, string filters, string prefix = "g")
        {
            string label = Next(prefix);
            Text.Append(input).Append(filters).Append('[').Append(label).Append("];");
            return "[" + label + "]";
        }
    }

    private static string L(string label) => label.StartsWith('[') ? label : "[" + label + "]";

    /// <summary>Builds the command. windowStart / frame draw one moment instead of the whole project.</summary>
    public static ExportPlan Build(EditProject project, string output, ExportOptions options, Func<EditItem, string?>? stickerImage = null,
        double windowStart = 0, bool frame = false, double windowEnd = 0, bool proxy = false)
    {
        double total = Math.Max(0.1, project.TotalLength);
        double ws = windowStart;
        double we = frame ? Math.Min(total, ws + 0.12) : windowEnd > 0 ? Math.Min(total, windowEnd) : total;
        (int width, int height) = CanvasSize(project, options);
        int fps = Math.Max(1, options.Fps);

        bool wantVideo = options.Format != EditFormat.Mp3;
        bool wantAudio = !frame && !proxy && options.Format != EditFormat.Gif;

        List<string> temp = new();
        StringBuilder inputs = new();
        int inputCount = 0;
        Graph g = new();

        int AddInput(string before, string path)
        {
            inputs.Append(before).Append(" -i ").Append(Quote(path)).Append(' ');
            return inputCount++;
        }

        bool InWindow(EditItem i) => i.End > ws + 1e-6 && i.Start < we - 1e-6;

        // ---- one picture item as a layer (RGBA), drawn in its own time starting at 0
        string Layer(EditItem it, string source, double effStart, double effEnd, double localStart, double localEnd, string bg)
        {
            string cur = L(source);
            double speed = Math.Max(it.Speed, 0.05);
            double animLength = Math.Min(0.6, (it.Length) / 2);
            List<string> pre = new() { "setpts=PTS-STARTPTS" };

            if (it.Reverse && it.Kind == ItemKind.Video)
                pre.Add("reverse");

            if (it.IsMedia && Math.Abs(speed - 1) > 0.001)
                pre.Add("setpts=PTS/" + Num(speed));

            if (it.Stabilize && it.Kind == ItemKind.Video)
                pre.Add("deshake");

            if (it.FlipHorizontal) pre.Add("hflip");
            if (it.FlipVertical) pre.Add("vflip");

            int rotation = ((it.Rotation % 360) + 360) % 360;

            switch (rotation)
            {
                case 0: break;
                case 90: pre.Add("transpose=1"); break;
                case 180: pre.Add("hflip,vflip"); break;
                case 270: pre.Add("transpose=2"); break;
                default:
                    pre.Add("format=rgba");
                    pre.Add($"rotate={rotation}*PI/180:ow='rotw({rotation}*PI/180)':oh='roth({rotation}*PI/180)':c=black@0");
                    break;
            }

            cur = g.Run(cur, string.Join(",", pre));

            // ---- colour: a preset look (with its strength), then the adjustments, then an effect
            EditorCatalog.Look? look = EditorCatalog.Filters.FirstOrDefault(f => f.Id == it.Filter);

            if (look != null)
            {
                if (it.FilterAmount >= 100)
                {
                    cur = g.Run(cur, look.Chain);
                }
                else
                {
                    string a = g.Next("fa"), b = g.Next("fb"), f = g.Next("ff");
                    g.Text.Append($"{cur}split[{a}][{b}];[{a}]{look.Chain}[{f}];[{b}][{f}]blend=all_expr='A*(1-{Num(it.FilterAmount / 100.0)})+B*{Num(it.FilterAmount / 100.0)}'[{a}o];");
                    cur = $"[{a}o]";
                }
            }

            List<string> adjust = new();

            if (it.Brightness != 0 || it.Contrast != 100 || it.Saturation != 100)
                adjust.Add($"eq=brightness={Num(it.Brightness / 200.0)}:contrast={Num(it.Contrast / 100.0)}:saturation={Num(it.Saturation / 100.0)}");

            if (it.Temperature != 0)
            {
                double t = it.Temperature / 100.0 * 0.25;
                adjust.Add($"colorbalance=rs={Num(t)}:rm={Num(t / 2)}:bs={Num(-t)}:bm={Num(-t / 2)}");
            }

            if (it.Sharpness > 0)
                adjust.Add($"unsharp=5:5:{Num(it.Sharpness / 100.0 * 2.5)}");

            if (it.Blur > 0)
                adjust.Add($"gblur=sigma={Num(it.Blur / 100.0 * 20 + 0.5)}");

            if (it.Vignette > 0)
                adjust.Add($"vignette=PI*{Num(0.1 + 0.4 * it.Vignette / 100.0)}");

            // The emoji stickers are one-colour pictures: they take the colour chosen for them.
            if (it.Kind == ItemKind.Sticker && !it.TextColor.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase))
            {
                string c = it.TextColor.TrimStart('#').PadRight(6, 'F');
                double r = Convert.ToInt32(c[..2], 16) / 255.0, gr = Convert.ToInt32(c[2..4], 16) / 255.0, b = Convert.ToInt32(c[4..6], 16) / 255.0;
                adjust.Insert(0, $"format=rgba,colorchannelmixer=rr={Num(r)}:gg={Num(gr)}:bb={Num(b)}");
            }

            if (adjust.Count > 0)
                cur = g.Run(cur, string.Join(",", adjust));

            cur = Effect(g, cur, it, localStart);

            // ---- the picture the layer sits on (main lane only): a blurred copy of itself, or a plain colour
            string backgroundLabel = "";

            if (bg.Length > 0)
            {
                if (project.BlurBackground)
                {
                    string keep = g.Next("k"), back = g.Next("b");
                    g.Text.Append($"{cur}split[{keep}][{back}];");
                    cur = $"[{keep}]";
                    backgroundLabel = g.Run($"[{back}]", $"scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height},gblur=sigma=40,eq=brightness=-0.12,format=yuva420p");
                }
                else
                {
                    string color = g.Next("c");
                    g.Text.Append($"color=c={Hex(project.BackgroundColor)}:s={width}x{height}:r={fps}:d={Num(effEnd - effStart)}[{color}];");
                    backgroundLabel = $"[{color}]";
                }
            }

            // ---- green screen, size, opacity
            if (it.ChromaKey)
                cur = g.Run(cur, $"format=rgba,chromakey=color={Hex(it.KeyColor)}:similarity={Num(it.KeySimilarity / 100.0 * 0.5 + 0.01)}:blend=0.1");

            double scale = Math.Clamp(it.Scale, 1, 400) / 100.0;
            List<string> shape = new()
            {
                $"scale=w='trunc({width}*{Num(scale)}/2)*2':h='trunc({height}*{Num(scale)}/2)*2':force_original_aspect_ratio=decrease",
                // A plain video stays in its own YUV format: the trip through RGBA and back (for the layer's see-through edge) shifted the colours a little,
                // so the paused picture no longer matched the player. Only a layer that needs RGB (opacity) or a picture/text/sticker goes through RGBA.
                it.Kind == ItemKind.Video && it.Opacity >= 100 ? "format=yuva420p" : "format=rgba"
            };

            if (it.Opacity < 100)
                shape.Add($"colorchannelmixer=aa={Num(it.Opacity / 100.0)}");

            shape.Add("fps=" + fps);
            cur = g.Run(cur, string.Join(",", shape));

            // ---- animation in / out on the layer itself (fade, zoom); slides are done by the overlay position
            List<string> anim = new();
            string zoom = ZoomExpression(it, localStart, localEnd, animLength);

            if (zoom.Length > 0)
                anim.Add($"scale=w='trunc(iw*({zoom})/2)*2':h='trunc(ih*({zoom})/2)*2':eval=frame");

            // The fades run in the item's own time (a window that starts inside the item would give a negative start).
            List<string> fades = new();

            if (it.AnimIn == "fade" || it.AnimIn == "pop")
                fades.Add($"fade=t=in:st=0:d={Num(animLength)}:alpha=1");

            if (it.AnimOut == "fade")
                fades.Add($"fade=t=out:st={Num(it.Length - animLength)}:d={Num(animLength)}:alpha=1");

            if (fades.Count > 0)
            {
                anim.Add($"setpts=PTS-({Num(localStart)})/TB");
                anim.AddRange(fades);
                anim.Add($"setpts=PTS+({Num(localStart)})/TB");
            }

            if (anim.Count > 0)
                cur = g.Run(cur, string.Join(",", anim));

            // ---- onto its own background (main lane): the result is a full frame
            string x = PositionExpression(it, true, localStart, localEnd, animLength, width);
            string y = PositionExpression(it, false, localStart, localEnd, animLength, height);

            if (bg.Length > 0)
            {
                string composed = g.Next("m");
                g.Text.Append($"{backgroundLabel}{cur}overlay=x='{x}':y='{y}':eof_action=pass:format=auto,format=yuv420p,setsar=1,fps={fps},settb=AVTB[{composed}];");
                return "[" + composed + "]";
            }

            // An overlay item keeps its layer; the caller puts it on the frame with these expressions.
            return cur;
        }

        // ---------------------------------------------------------------- main lane

        string current = "";

        if (wantVideo)
        {
            string baseLabel = g.Next("base");
            g.Text.Append($"color=c={Hex(project.BackgroundColor)}:s={width}x{height}:r={fps}:d={Num(we)}[{baseLabel}];");
            current = "[" + baseLabel + "]";
        }

        if (wantVideo)
        {
            List<EditItem> main = project.Main.Items.Where(i => InWindow(i) && !project.Main.Hidden).ToList();
            List<(EditItem Item, string Label, double Start)> pieces = new();

            foreach (EditItem it in main)
            {
                double effStart = Math.Max(it.Start, ws), effEnd = Math.Min(it.End, we);
                string? source = SourceStream(it, effStart, effEnd, AddInput, fps);

                if (source == null)
                    continue;

                string label = Layer(it, source, effStart, effEnd, it.Start - effStart, it.End - effStart, "main");
                pieces.Add((it, label, effStart));
            }

            if (pieces.Count > 0)
            {
                double firstStart = pieces[0].Start;
                string acc = pieces[0].Label;
                double accLength = Math.Min(pieces[0].Item.End, we) - firstStart;

                for (int i = 1; i < pieces.Count; i++)
                {
                    EditItem prev = pieces[i - 1].Item;
                    EditItem item = pieces[i].Item;
                    double overlap = EditProject.OverlapWithNext(prev, item);
                    string joined = g.Next("j");

                    if (overlap > 0.001)
                    {
                        double offset = Math.Max(0, pieces[i].Item.Start - firstStart);
                        g.Text.Append($"{acc}{pieces[i].Label}xfade=transition={prev.Transition}:duration={Num(overlap)}:offset={Num(offset)}[{joined}];");
                    }
                    else
                    {
                        g.Text.Append($"{acc}{pieces[i].Label}concat=n=2:v=1:a=0,settb=AVTB[{joined}];");
                    }

                    acc = "[" + joined + "]";
                    accLength = Math.Min(item.End, we) - firstStart;
                }

                string shifted = g.Run(acc, $"setpts=PTS-STARTPTS+{Num(firstStart)}/TB", "ms");
                string over = g.Next("o");
                g.Text.Append($"{current}{shifted}overlay=x=0:y=0:eof_action=pass[{over}];");
                current = "[" + over + "]";
            }

            // ---- overlay pictures and videos, stickers, text: lane by lane, bottom to top
            for (int laneIndex = 1; laneIndex < project.Lanes.Count; laneIndex++)
            {
                EditLane lane = project.Lanes[laneIndex];

                if (lane.Kind == LaneKind.Audio || lane.Hidden)
                    continue;

                foreach (EditItem it in lane.Items.Where(InWindow))
                {
                    double effStart = Math.Max(it.Start, ws), effEnd = Math.Min(it.End, we);

                    if (it.Kind == ItemKind.Text)
                    {
                        current = TextOnFrame(g, current, it, temp, width, height);
                        continue;
                    }

                    string? source;

                    if (it.Kind == ItemKind.Sticker)
                    {
                        string? png = stickerImage?.Invoke(it);

                        if (png == null)
                            continue;

                        int index = AddInput($"-loop 1 -framerate {fps} -t {Num(effEnd - effStart + 0.05)}", png);
                        source = $"{index}:v:0";
                    }
                    else
                    {
                        source = SourceStream(it, effStart, effEnd, AddInput, fps);
                    }

                    if (source == null)
                        continue;

                    double animLength = Math.Min(0.6, it.Length / 2);
                    string layer = Layer(it, source, effStart, effEnd, it.Start - effStart, it.End - effStart, "");
                    string shifted = g.Run(layer, $"setpts=PTS-STARTPTS+{Num(effStart)}/TB", "sh");
                    string x = PositionExpression(it, true, it.Start, it.End, animLength, width);
                    string y = PositionExpression(it, false, it.Start, it.End, animLength, height);
                    string over = g.Next("o");

                    g.Text.Append($"{current}{shifted}overlay=x='{x}':y='{y}':enable='between(t,{Num(effStart)},{Num(effEnd)})':eof_action=pass:format=auto[{over}];");
                    current = "[" + over + "]";
                }
            }
        }

        // ---- the sound: every item delayed to its place, then mixed
        List<string> audioLabels = new();

        if (wantAudio)
        {
            foreach (EditLane lane in project.Lanes.Where(l => !l.Muted))
            {
                foreach (EditItem it in lane.Items)
                {
                    bool hasSound = it.Kind == ItemKind.Audio || (it.Kind == ItemKind.Video && it.Info is { HasAudio: true });

                    if (!hasSound || it.Volume <= 0)
                        continue;

                    int index = AddInput($"-ss {Num(it.In)} -t {Num(Math.Max(0.05, it.Out - it.In))}", it.Path);
                    List<string> a = new() { "asetpts=PTS-STARTPTS" };

                    if (it.Reverse)
                        a.Add("areverse");

                    if (Math.Abs(it.Speed - 1) > 0.001)
                        a.AddRange(Tempo(it.Speed));

                    if (it.Volume != 100)
                        a.Add("volume=" + Num(it.Volume / 100.0));

                    // Louder / quieter parts: the gain only inside their stretch (the clip's own time, after speed).
                    foreach (VolumeSegment part in it.Segments.Where(s => s.To > s.From && s.Percent != 100))
                        a.Add($"volume=volume='if(between(t,{Num(part.From)},{Num(part.To)}),{Num(part.Percent / 100.0)},1)':eval=frame");

                    double fadeIn = it.FadeIn, fadeOut = it.FadeOut;

                    // A transition on the main lane softens the sound of both neighbours the same length.
                    if (lane.Kind == LaneKind.Main)
                    {
                        int at = project.Main.Items.IndexOf(it);

                        if (at > 0)
                            fadeIn = Math.Max(fadeIn, EditProject.OverlapWithNext(project.Main.Items[at - 1], it));

                        if (at < project.Main.Items.Count - 1)
                            fadeOut = Math.Max(fadeOut, EditProject.OverlapWithNext(it, project.Main.Items[at + 1]));
                    }

                    if (fadeIn > 0) a.Add($"afade=t=in:st=0:d={Num(fadeIn)}");
                    if (fadeOut > 0) a.Add($"afade=t=out:st={Num(Math.Max(0, it.Length - fadeOut))}:d={Num(fadeOut)}");

                    a.Add("aresample=48000");
                    a.Add("aformat=sample_fmts=fltp:channel_layouts=stereo");

                    int ms = (int)Math.Round(it.Start * 1000);

                    if (ms > 0)
                        a.Add($"adelay={ms}|{ms}");

                    string label = g.Next("au");
                    g.Text.Append($"[{index}:a:0]{string.Join(",", a)}[{label}];");
                    audioLabels.Add("[" + label + "]");
                }
            }
        }

        string lastAudio = "";

        if (audioLabels.Count == 1)
        {
            lastAudio = audioLabels[0];
        }
        else if (audioLabels.Count > 1)
        {
            g.Text.Append(string.Concat(audioLabels)).Append($"amix=inputs={audioLabels.Count}:duration=longest:normalize=0[mix];");
            lastAudio = "[mix]";
        }

        if (lastAudio.Length > 0 && options.Normalize)
        {
            g.Text.Append($"{lastAudio}loudnorm=I=-16:TP=-1.5:LRA=11[norm];");
            lastAudio = "[norm]";
        }

        // The whole result played faster (compress): picture, then sound, so they stay together.
        double faster = frame || proxy ? 1 : Math.Clamp(options.SpeedUp, 1, 8);

        if (faster > 1.001 && lastAudio.Length > 0)
        {
            string sped = g.Next("fast");
            g.Text.Append($"{lastAudio}{string.Join(",", Tempo(faster))}[{sped}];");
            lastAudio = "[" + sped + "]";
        }

        // ---- the picture ends here
        string video = current;

        if (wantVideo)
        {
            if (frame)
            {
                // The picture shown while paused: filters on the way drop the video's colour tags, and a picture without them is turned
                // into RGB with the wrong (BT.601) matrix, so the colours jumped when the player stopped. HD video is BT.709, like the player reads it.
                int sourceHeight = project.AllItems.Select(i => i.Info).FirstOrDefault(i => i is { HasVideo: true })?.Height ?? 1080;
                string matrix = sourceHeight >= 720 ? "bt709" : "bt601";
                video = g.Run(current, $"trim=start={Num(ws)}:end={Num(we)},setpts=PTS-STARTPTS,scale=in_color_matrix={matrix},format=rgb24", "fin");
            }
            else if (proxy)
                video = g.Run(current, $"trim=start={Num(ws)}:end={Num(we)},setpts=PTS-STARTPTS,format=yuv420p", "fin");
            else if (faster > 1.001)
                video = g.Run(current, $"setpts=PTS/{Num(faster)},fps={options.Fps},format=yuv420p", "fin");
            else
                video = g.Run(current, "format=yuv420p", "fin");
        }

        string graph = g.Text.ToString().TrimEnd(';');

        if (options.Format == EditFormat.Gif && wantVideo)
        {
            graph += $";{video}fps=12,scale='min(640,iw)':-2:flags=lanczos,split[ga][gb];[ga]palettegen[gp];[gb][gp]paletteuse[gif]";
            video = "[gif]";
        }

        StringBuilder args = new("-hide_banner -y -nostdin -progress pipe:1 -nostats ");
        args.Append(inputs);
        args.Append("-filter_complex ").Append(Quote(graph)).Append(' ');

        if (frame)
        {
            args.Append("-map ").Append(Quote(video)).Append(" -frames:v 1 ");
        }
        else if (options.Format == EditFormat.Mp3)
        {
            args.Append(lastAudio.Length > 0 ? $"-map \"{lastAudio}\" -c:a libmp3lame -q:a 2 " : "-an ");
        }
        else if (options.Format == EditFormat.Gif)
        {
            args.Append("-map ").Append(Quote(video)).Append(" -loop 0 ");
        }
        else
        {
            args.Append("-map ").Append(Quote(video)).Append(proxy ? " -c:v libx264 -preset ultrafast -tune zerolatency " : $" -c:v libx264 -preset {options.Preset} ");

            if (options.MaxMegabytes > 0)
            {
                // A little under the limit: the bitrate that fits the length, minus the sound.
                double kbps = Math.Max(150, options.MaxMegabytes * 8.0 * 1024 * 1024 * 0.92 / Math.Max(1, total / faster) / 1000 - options.AudioKbps);
                args.Append($"-b:v {(int)kbps}k -maxrate {(int)(kbps * 1.15)}k -bufsize {(int)(kbps * 2)}k ");
            }
            else
            {
                args.Append("-crf ").Append(proxy ? 28 : options.Crf).Append(" ");
            }

            string zones = proxy ? "" : KeepZones(project, options, faster, options.MaxMegabytes > 0);

            if (zones.Length > 0)
                args.Append($"-x264-params \"zones={zones}\" ");

            args.Append("-pix_fmt yuv420p ");

            if (lastAudio.Length > 0)
                args.Append($"-map \"{lastAudio}\" -c:a aac -b:a {options.AudioKbps}k ");
            else
                args.Append("-an ");

            args.Append("-movflags +faststart ");
        }

        args.Append(Quote(output));

        return new ExportPlan { Arguments = args.ToString(), TempFiles = temp, Seconds = Math.Max(0.1, (we - ws) / faster) };
    }

    // ---------------------------------------------------------------- keep quality

    // The crf of the "keep quality" levels (lower = sharper, bigger file).
    public static readonly int[] KeepCrf = { 0, 18, 14, 8 };

    // x264 "zones": frame ranges of the finished video with their own quality, so the marked stretches stay sharp
    // while the rest is compressed. Overlaps take the sharpest level. In size-limit mode a bitrate boost is used instead.
    private static string KeepZones(EditProject project, ExportOptions options, double faster, bool sizeLimited)
    {
        if (options.Format != EditFormat.Mp4)
            return "";

        List<(double From, double To, int Level)> spans = new();

        foreach (EditItem it in project.AllItems)
        {
            if (it.Kind != ItemKind.Video || it.KeepQuality is < 1 or > 3)
                continue;

            (double from, double to) = it.KeepSpan();
            spans.Add(((it.Start + from) / faster, (it.Start + to) / faster, it.KeepQuality));
        }

        if (spans.Count == 0)
            return "";

        double[] cuts = spans.SelectMany(s => new[] { s.From, s.To }).Distinct().OrderBy(v => v).ToArray();
        List<string> zones = new();
        int fps = Math.Max(1, options.Fps);

        for (int i = 0; i + 1 < cuts.Length; i++)
        {
            double mid = (cuts[i] + cuts[i + 1]) / 2;
            int level = spans.Where(s => mid >= s.From && mid < s.To).Select(s => s.Level).DefaultIfEmpty(0).Max();
            int first = (int)Math.Round(cuts[i] * fps), last = (int)Math.Round(cuts[i + 1] * fps) - 1;

            if (level == 0 || last < first)
                continue;

            int crf = Math.Min(KeepCrf[level], options.Crf);
            zones.Add(sizeLimited ? $"{first},{last},b={level + 1}" : $"{first},{last},crf={crf}");
        }

        return string.Join("/", zones);
    }

    // ---------------------------------------------------------------- pieces

    // The input stream of a picture or video item for the part inside the window (null when there is none).
    private static string? SourceStream(EditItem it, double effStart, double effEnd, Func<string, string, int> addInput, int fps)
    {
        if (it.Path.Length == 0 || !File.Exists(it.Path))
            return null;

        double length = effEnd - effStart;

        if (length <= 0)
            return null;

        if (it.Kind == ItemKind.Image)
            return addInput($"-loop 1 -framerate {fps} -t {Num(length + 0.05)}", it.Path) + ":v:0";

        double srcStart = it.In + Math.Max(0, effStart - it.Start) * it.Speed;
        double srcLength = length * it.Speed;
        int index = addInput($"-ss {Num(srcStart)} -t {Num(srcLength + 0.05)}", it.Path);
        return index + ":v:0";
    }

    // The effect on the stretch of the clip chosen for it: the plain picture, with the effected copy laid over it for that time.
    // localStart is where the clip begins in the layer's own time.
    private static string Effect(Graph g, string cur, EditItem it, double localStart)
    {
        if (it.Effect.Length == 0)
            return cur;

        (double from, double to) = it.EffectSpan();

        if (from <= 0.001 && to >= it.Length - 0.001)
            return EffectOn(g, cur, it);

        string plain = g.Next("x"), copy = g.Next("x"), done = g.Next("x");
        g.Text.Append($"{cur}split[{plain}][{copy}];");
        string effected = EffectOn(g, "[" + copy + "]", it);
        g.Text.Append($"[{plain}]{effected}overlay=eof_action=pass:format=auto:enable='between(t,{Num(localStart + from)},{Num(localStart + to)})'[{done}];");
        return "[" + done + "]";
    }

    private static string EffectOn(Graph g, string cur, EditItem it)
    {

        double a = Math.Clamp(it.EffectAmount, 0, 100);

        switch (it.Effect)
        {
            case "blur": return g.Run(cur, $"gblur=sigma={Num(a / 100 * 30 + 1)}");
            case "sharpen": return g.Run(cur, $"unsharp=5:5:{Num(a / 50 * 2)}");
            case "grain": return g.Run(cur, $"noise=alls={Num(a * 0.6)}:allf=t");
            case "glitch": return g.Run(cur, $"format=rgba,rgbashift=rh={Num(a / 5)}:bh={Num(-a / 5)}:gv={Num(a / 12)}");
            case "pixel":
            {
                double n = 4 + a / 100 * 28;
                return g.Run(cur, $"scale=w='trunc(iw/{Num(n)}/2)*2':h='trunc(ih/{Num(n)}/2)*2':flags=neighbor,scale=w='iw*{Num(n)}':h='ih*{Num(n)}':flags=neighbor");
            }
            case "negative": return g.Run(cur, "negate");
            case "edges": return g.Run(cur, "edgedetect=mode=colormix:high=0");
            case "vignette": return g.Run(cur, $"vignette=PI*{Num(0.1 + 0.4 * a / 100)}");
            case "shake":
                return g.Run(cur, $"crop=w='iw*0.92':h='ih*0.92':x='(iw-ow)/2+sin(t*38)*iw*0.04*{Num(a / 100)}':y='(ih-oh)/2+cos(t*31)*ih*0.04*{Num(a / 100)}',scale=w='iw/0.92':h='ih/0.92'");
            case "mirror":
            {
                string s1 = g.Next("e"), s2 = g.Next("e"), s3 = g.Next("e"), s4 = g.Next("e"), done = g.Next("e");
                g.Text.Append($"{cur}split[{s1}][{s2}];[{s1}]crop=iw/2:ih:0:0[{s3}];[{s2}]crop=iw/2:ih:0:0,hflip[{s4}];[{s3}][{s4}]hstack[{done}];");
                return "[" + done + "]";
            }
            case "glow":
            {
                string s1 = g.Next("e"), s2 = g.Next("e"), s3 = g.Next("e"), done = g.Next("e");
                g.Text.Append($"{cur}split[{s1}][{s2}];[{s1}]gblur=sigma=18[{s3}];[{s2}][{s3}]blend=all_mode=screen:all_opacity={Num(a / 100)}[{done}];");
                return "[" + done + "]";
            }
        }

        return cur;
    }

    // The zoom factor (an ffmpeg expression in t) for the zoom and pop animations, or "".
    private static string ZoomExpression(EditItem it, double s, double e, double d)
    {
        List<string> parts = new();
        string p = $"clip((t-{Num(s)})/{Num(d)},0,1)";
        string q = $"clip((t-{Num(e - d)})/{Num(d)},0,1)";

        switch (it.AnimIn)
        {
            case "zoomin": parts.Add($"(0.6+0.4*{p})"); break;
            case "zoomout": parts.Add($"(1.4-0.4*{p})"); break;
            case "pop": parts.Add($"(if(lt({p},0.6),1.15*{p}/0.6,1.15-0.15*({p}-0.6)/0.4))"); break;
        }

        switch (it.AnimOut)
        {
            case "zoomout": parts.Add($"(1-0.5*{q})"); break;
            case "zoomin": parts.Add($"(1+0.5*{q})"); break;
        }

        // A zoom never reaches zero: the layer would have no size.
        return parts.Count == 0 ? "" : $"max(0.05,{string.Join("*", parts)})";
    }

    // The overlay x or y: centred, moved by the item's position, and by a slide animation.
    private static string PositionExpression(EditItem it, bool horizontal, double s, double e, double d, int size)
    {
        string main = horizontal ? "W" : "H";
        string own = horizontal ? "w" : "h";
        double offset = (horizontal ? it.PosX : it.PosY) / 100.0;
        StringBuilder x = new($"({main}-{own})/2+{Num(offset)}*{main}");
        string p = $"clip((t-{Num(s)})/{Num(d)},0,1)";
        string q = $"clip((t-{Num(e - d)})/{Num(d)},0,1)";

        string slideIn = horizontal
            ? it.AnimIn switch { "slideleft" => $"-{main}*(1-{p})", "slideright" => $"{main}*(1-{p})", _ => "" }
            : it.AnimIn switch { "slideup" => $"{main}*(1-{p})", "slidedown" => $"-{main}*(1-{p})", _ => "" };

        string slideOut = horizontal
            ? it.AnimOut switch { "slideleft" => $"-{main}*{q}", "slideright" => $"{main}*{q}", _ => "" }
            : it.AnimOut switch { "slideup" => $"-{main}*{q}", "slidedown" => $"{main}*{q}", _ => "" };

        if (slideIn.Length > 0)
            x.Append("+(").Append(slideIn).Append(")");

        if (slideOut.Length > 0)
            x.Append("+(").Append(slideOut).Append(")");

        return x.ToString();
    }

    // Text is drawn straight onto the frame.
    private static string TextOnFrame(Graph g, string current, EditItem it, List<string> temp, int width, int height)
    {
        if (it.Text.Trim().Length == 0)
            return current;

        string textFile = Path.Combine(Path.GetTempPath(), "um-title-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(textFile, it.Text.Replace("\r\n", "\n"), new UTF8Encoding(false));
        temp.Add(textFile);

        double d = Math.Min(0.6, it.Length / 2);
        int size = Math.Max(10, (int)(Math.Min(width, height) * Math.Clamp(it.TextSize, 1, 40) / 100.0 * Math.Clamp(it.Scale, 10, 400) / 100.0));
        string font = EditorCatalog.FontFile(it.Font, it.Bold);

        string p = $"clip((t-{Num(it.Start)})/{Num(d)},0,1)";
        string q = $"clip(({Num(it.End)}-t)/{Num(d)},0,1)";
        string alpha = Num(it.Opacity / 100.0);

        if (it.AnimIn is "fade" or "pop" or "zoomin" or "zoomout")
            alpha += "*" + p;

        if (it.AnimOut is "fade" or "zoomout" or "zoomin")
            alpha += "*" + q;

        string x = PositionExpression(it, true, it.Start, it.End, d, width).Replace("(W-w)", "(w-text_w)").Replace("W", "w").Replace("*w+", "*w+");
        string y = PositionExpression(it, false, it.Start, it.End, d, height).Replace("(H-h)", "(h-text_h)").Replace("H", "h");

        StringBuilder f = new("drawtext=");

        if (font.Length > 0)
            f.Append($"fontfile='{FilterPath(font)}':");

        f.Append($"textfile='{FilterPath(textFile)}':expansion=none:fontsize={size}:fontcolor={Hex(it.TextColor)}:");
        f.Append($"alpha='{alpha}':x='{x}':y='{y}':enable='between(t,{Num(it.Start)},{Num(it.End)})'");

        if (it.Outline)
            f.Append($":borderw={Math.Max(2, size / 14)}:bordercolor=black@0.85");

        if (it.Shadow)
            f.Append($":shadowx={Math.Max(2, size / 18)}:shadowy={Math.Max(2, size / 18)}:shadowcolor=black@0.7");

        if (it.Box)
            f.Append($":box=1:boxcolor={Hex(it.BoxColor)}@0.65:boxborderw={Math.Max(6, size / 4)}");

        return g.Run(current, f.ToString(), "tx");
    }
}
