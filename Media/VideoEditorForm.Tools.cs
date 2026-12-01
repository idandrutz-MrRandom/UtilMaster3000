using System.IO;

namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR - THE TOOL TABS (left) AND THE EDITING ACTIONS
// Media, Audio, Text, Stickers, Effects, Transitions, Filters. Everything shown here comes from your own
// files or from the built-in list of looks; nothing is bundled or downloaded.
// ======================================================

internal sealed partial class VideoEditorForm
{
    private sealed record PoolEntry(string Path, ItemKind Kind, MediaInfo? Info);

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".wma"
    };

    private static readonly string EditorMediaFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "editor-media");

    private readonly List<PoolEntry> pool = new();
    private readonly Dictionary<string, Bitmap> poolThumbs = new();
    private readonly TabStrip toolTabs = new();
    private readonly SkinPanel toolBody = new();
    private readonly List<SkinPanel> toolPages = new();
    private readonly TileGrid mediaGrid = new();
    private readonly TileGrid audioGrid = new();
    private readonly TileGrid textGrid = new();
    private readonly TileGrid stickerGrid = new();
    private readonly TileGrid effectGrid = new();
    private readonly TileGrid transitionGrid = new();
    private readonly TileGrid filterGrid = new();
    private bool stickersLoaded;

    private static readonly Dictionary<string, Color> LookColours = new()
    {
        ["vivid"] = Color.FromArgb(230, 70, 120), ["warm"] = Color.FromArgb(235, 150, 70), ["cool"] = Color.FromArgb(70, 140, 235),
        ["bw"] = Color.FromArgb(120, 120, 120), ["noir"] = Color.FromArgb(40, 40, 46), ["sepia"] = Color.FromArgb(150, 110, 70),
        ["vintage"] = Color.FromArgb(170, 140, 100), ["fade"] = Color.FromArgb(160, 165, 175), ["drama"] = Color.FromArgb(90, 40, 60),
        ["teal"] = Color.FromArgb(50, 140, 150), ["pastel"] = Color.FromArgb(200, 170, 200), ["cinema"] = Color.FromArgb(60, 90, 110),
        ["bright"] = Color.FromArgb(235, 220, 140), ["moody"] = Color.FromArgb(60, 60, 90)
    };

    // ---------------------------------------------------------------- building the left side

    private void BuildTools()
    {
        left.Dock = DockStyle.Left;
        left.Width = 410;

        toolTabs.Dock = DockStyle.Top;
        toolTabs.SetTabs(new[] { "Media", "Audio", "Text", "Stickers", "Effects", "Trans.", "Filters" });
        toolTabs.SelectedChanged += ShowTool;

        toolBody.Dock = DockStyle.Fill;

        FlowLayoutPanel Buttons(params (string Text, EventHandler Click)[] items)
        {
            // Wraps onto more lines (and grows) when the panel is narrow, so no button is cut off.
            FlowLayoutPanel row = new() { Dock = DockStyle.Top, Height = 36, Padding = new Padding(12, 6, 0, 0), WrapContents = true };

            foreach ((string text, EventHandler click) in items)
                row.Controls.Add(Flat(text, click));

            row.Resize += (_, _) =>
            {
                int wanted = Math.Max(36, row.GetPreferredSize(new Size(row.Width, 0)).Height + 2);

                if (row.Height != wanted)
                    row.Height = wanted;
            };

            return row;
        }

        Label Hint(string text)
        {
            Label hint = new()
            {
                Text = text,
                Dock = DockStyle.Top,
                Height = 38,
                Padding = new Padding(10, 4, 8, 0),
                ForeColor = Color.FromArgb(170, MenuSkin.Text)
            };

            // As tall as the wrapped text needs, whatever the panel's width or the text size.
            hint.Resize += (_, _) =>
            {
                int room = Math.Max(60, hint.Width - hint.Padding.Horizontal);
                int wanted = TextRenderer.MeasureText(hint.Text, hint.Font, new Size(room, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + hint.Padding.Vertical + 6;

                if (hint.Height != wanted)
                    hint.Height = wanted;
            };

            return hint;
        }

        SkinPanel Page(params Control[] topToBottom)
        {
            SkinPanel page = new() { Dock = DockStyle.Fill, Visible = false };

            // The last control with Fill goes in first; the Top ones are added bottom-to-top.
            foreach (Control c in topToBottom.Reverse())
                page.Controls.Add(c);

            toolBody.Controls.Add(page);
            toolPages.Add(page);
            return page;
        }

        foreach (TileGrid grid in new[] { mediaGrid, audioGrid, textGrid, stickerGrid, effectGrid, transitionGrid, filterGrid })
            grid.Dock = DockStyle.Fill;

        mediaGrid.TileClicked += (_, tile) =>
        {
            if (tile.Tag is PoolEntry entry)
                AddPoolEntry(entry);
        };

        audioGrid.TileClicked += (_, tile) =>
        {
            if (tile.Tag is PoolEntry entry)
                AddPoolEntry(entry);
        };

        textGrid.TileClicked += (_, tile) =>
        {
            if (tile.Tag is EditorCatalog.TextStyle style)
                AddText(style);
        };

        stickerGrid.TileClicked += (_, tile) =>
        {
            if (tile.Tag is string emoji)
                AddSticker(emoji);
        };

        effectGrid.TileClicked += (_, tile) => ApplyEffect(tile.Tag as string ?? "");
        transitionGrid.TileClicked += (_, tile) => ApplyTransition(tile.Tag as string ?? "");
        filterGrid.TileClicked += (_, tile) => ApplyFilter(tile.Tag as string ?? "");

        mediaGrid.MouseUp += (_, e) =>
        {
            // Right-click a clip: other ways to put it on the timeline.
            if (e.Button != MouseButtons.Right)
                return;

            int i = mediaGrid.TileIndexAt(e.Location);

            if (i < 0 || mediaGrid.Tiles[i].Tag is not PoolEntry entry)
                return;

            ContextMenuStrip menu = new();
            menu.Items.Add("Add to the main track", null, (_, _) => AddPoolEntry(entry));
            menu.Items.Add("Add as an overlay at the playhead", null, (_, _) => AddPoolEntry(entry, overlay: true));
            menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(mediaGrid, e.Location);
        };

        Page(Buttons(("Import...", (_, _) => ImportDialog())), Hint("Click a clip to put it on the timeline; right-click for more. You can also drop files on the window."), mediaGrid);
        Page(Buttons(("Add audio...", (_, _) => ImportDialog(audioOnly: true)), ("Detach audio", (_, _) => DetachAudio())), Hint("Music, voice or effects from your own files. Click one to put it at the playhead."), audioGrid);
        Page(Buttons(("Add text", (_, _) => AddText(EditorCatalog.TextStyles[0])), ("Auto captions", (_, _) => _ = AutoCaptionsAsync())), Hint("Pick a style to add text at the playhead. Auto captions listens to the clip and writes what is said."), textGrid);
        Page(Buttons(("Add image...", (_, _) => AddImageSticker())), Hint("Emoji stickers, or your own pictures (a logo, a PNG with a see-through background)."), stickerGrid);
        Page(Hint("Select a clip, then click an effect. The same tile again, or None, removes it."), effectGrid);
        Page(Hint("Select a clip, then click a transition (it plays between that clip and the next one)."), transitionGrid);
        Page(Hint("Select a clip, then click a filter. Its strength is in Adjust on the right."), filterGrid);

        left.Controls.Add(toolBody);
        left.Controls.Add(toolTabs);
    }

    private void ShowTool(int index)
    {
        MarkPictureStale();

        for (int i = 0; i < toolPages.Count; i++)
            toolPages[i].Visible = i == index;

        toolTabs.SelectedIndex = index;

        switch (index)
        {
            case 0:
                RefreshMediaTiles();
                break;

            case 1:
                RefreshMediaTiles();
                break;

            case 2:
                textGrid.SetTiles(EditorCatalog.TextStyles.Select(s => new TileGrid.Tile(s.Name,
                    Theme.Mix(MenuSkin.Back, Color.FromArgb(190, 120, 255), 0.25f), Tag: s, DragKind: ItemKind.Text)), 104, 54);
                break;

            case 3:
                if (!stickersLoaded)
                {
                    stickersLoaded = true;
                    stickerGrid.SetTiles(EditorCatalog.Stickers.Select(e => new TileGrid.Tile(e, null, () => StickerRenderer.Picture(e), e, ItemKind.Sticker)), 56, 56);
                }

                break;

            case 4:
                effectGrid.SetTiles(new[] { new TileGrid.Tile("None", null, null, "") }.Concat(EditorCatalog.Effects.Select(e =>
                    new TileGrid.Tile(e.Name, Theme.Mix(MenuSkin.Back, MenuSkin.Accent, 0.28f), null, e.Id))), 100, 54);
                effectGrid.Mark(project.AllItems.FirstOrDefault(i => i == view.Selected)?.Effect);
                break;

            case 5:
                transitionGrid.SetTiles(new[] { new TileGrid.Tile("None", null, null, "") }.Concat(EditorCatalog.Transitions.Select(e =>
                    new TileGrid.Tile(e.Name, Theme.Mix(MenuSkin.Back, Color.FromArgb(80, 200, 190), 0.3f), null, e.Id))), 100, 54);
                transitionGrid.Mark(view.Selected?.Transition);
                break;

            case 6:
                filterGrid.SetTiles(new[] { new TileGrid.Tile("None", null, null, "") }.Concat(EditorCatalog.Filters.Select(f =>
                    new TileGrid.Tile(f.Name, LookColours.TryGetValue(f.Id, out Color c) ? c : MenuSkin.Accent, null, f.Id))), 100, 54);
                filterGrid.Mark(view.Selected?.Filter);
                break;
        }
    }

    private void RefreshMediaTiles()
    {
        if (IsDisposed)
            return;

        mediaGrid.SetTiles(pool.Where(p => p.Kind != ItemKind.Audio).Select(p =>
            new TileGrid.Tile(Path.GetFileNameWithoutExtension(p.Path), Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.12f),
                () => poolThumbs.TryGetValue(p.Path, out Bitmap? b) ? b : null, p, p.Kind)), 104, 64);
        audioGrid.SetTiles(pool.Where(p => p.Kind == ItemKind.Audio).Select(p =>
            new TileGrid.Tile("♪ " + Path.GetFileNameWithoutExtension(p.Path), Theme.Mix(MenuSkin.Back, Color.FromArgb(80, 200, 120), 0.35f), null, p, ItemKind.Audio)), 104, 54);
    }

    // ---------------------------------------------------------------- importing

    private static string MediaFilter() =>
        "Videos, pictures and sound|" + string.Join(";", LocalMedia.VideoExtensions.Concat(LocalMedia.ImageExtensions).Concat(AudioExtensions).Select(e => "*" + e)) +
        "|All files|*.*";

    private void ImportDialog(bool audioOnly = false)
    {
        using OpenFileDialog dialog = new()
        {
            Title = audioOnly ? "Add sound" : "Add videos, pictures or sound",
            Multiselect = true,
            Filter = audioOnly ? "Sound|" + string.Join(";", AudioExtensions.Select(e => "*" + e)) + "|All files|*.*" : MediaFilter()
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
            _ = AddFilesAsync(dialog.FileNames);
    }

    private static ItemKind KindOf(string path)
    {
        string ext = Path.GetExtension(path);

        if (AudioExtensions.Contains(ext))
            return ItemKind.Audio;

        return LocalMedia.IsImageFile(path) ? ItemKind.Image : ItemKind.Video;
    }

    /// <summary>Puts files in the media list and on the timeline (videos and pictures at the end, sound at the playhead).</summary>
    public async Task AddFilesAsync(IEnumerable<string> files, int lane = -1, bool newLayer = false, double time = 0)
    {
        foreach (string file in files.ToList())
        {
            SetStatus("Reading " + Path.GetFileName(file) + "...");
            ItemKind kind = KindOf(file);
            MediaInfo? info = await Task.Run(() => VideoOps.Inspect(ffmpeg, file));

            if (IsDisposed)
                return;

            if (info == null || (kind == ItemKind.Video && !info.HasVideo) || (kind == ItemKind.Audio && !info.HasAudio))
            {
                SetStatus("ffmpeg cannot read " + Path.GetFileName(file));
                continue;
            }

            // A "video" that is really a single picture (a GIF-less png, a jpg).
            if (kind == ItemKind.Video && info.Duration <= 0.05)
                kind = ItemKind.Image;

            PoolEntry entry = pool.FirstOrDefault(p => string.Equals(p.Path, file, StringComparison.OrdinalIgnoreCase)) ?? new PoolEntry(file, kind, info);

            if (!pool.Contains(entry))
            {
                pool.Add(entry);
                _ = LoadPoolThumbnailAsync(entry);
            }

            if (lane >= 0 || newLayer)
                PlaceEntry(entry, lane, newLayer, time);
            else
                AddPoolEntry(entry);
        }

        SetStatus("");
        RefreshMediaTiles();
        view.FitAll();
        GoTo(view.Position);
    }

    private async Task LoadPoolThumbnailAsync(PoolEntry entry)
    {
        if (entry.Kind == ItemKind.Audio)
            return;

        Bitmap? frame = await VideoOps.FrameAsync(ffmpeg, entry.Path, 0.5, 200, CancellationToken.None);

        if (frame == null || IsDisposed)
            return;

        poolThumbs[entry.Path] = frame;
        RefreshMediaTiles();
    }

    private EditItem NewItem(PoolEntry entry)
    {
        double length = Math.Max(entry.Info?.Duration ?? 0, 0);

        return entry.Kind switch
        {
            ItemKind.Image => new EditItem { Kind = ItemKind.Image, Path = entry.Path, Info = entry.Info, Duration = 3 },
            ItemKind.Audio => new EditItem { Kind = ItemKind.Audio, Path = entry.Path, Info = entry.Info, In = 0, Out = length },
            _ => new EditItem { Kind = ItemKind.Video, Path = entry.Path, Info = entry.Info, In = 0, Out = length }
        };
    }

    private void AddPoolEntry(PoolEntry entry, bool overlay = false)
    {
        EditItem item = NewItem(entry);

        if (entry.Kind == ItemKind.Audio || overlay)
        {
            if (overlay && entry.Kind != ItemKind.Audio)
                item.Scale = 50;

            project.Place(item, view.Position);
        }
        else
        {
            project.AddMain(item);
        }

        SelectItem(item);
    }

    // Something was dropped on a lane of the timeline: a clip from the media list, a sticker, a text style or files.
    private void OnTimelineDrop(object payload, int lane, bool newLayer, double time)
    {
        switch (payload)
        {
            case PoolEntry entry:
                PlaceEntry(entry, lane, newLayer, time);
                break;

            case EditorCatalog.TextStyle style:
            {
                EditItem text = new()
                {
                    Kind = ItemKind.Text, Text = "Your text", Duration = 3, PosY = 32, Font = style.Font, TextSize = style.Size, TextColor = style.Color,
                    Bold = style.Bold, Outline = style.Outline, Shadow = style.Shadow, Box = style.Box, BoxColor = style.BoxColor
                };

                project.PlaceAt(text, lane, time, newLayer);
                SelectItem(text);
                detailsTab = "Text";
                ShowDetails();
                break;
            }

            case string emoji:
            {
                EditItem sticker = new() { Kind = ItemKind.Sticker, Emoji = emoji, Duration = 3, Scale = 25, TextColor = "#FFD60A" };
                project.PlaceAt(sticker, lane, time, newLayer);
                SelectItem(sticker);
                break;
            }

            case string[] files:
                _ = AddFilesAsync(files, lane, newLayer, time);
                break;
        }
    }

    // A clip / picture / sound onto a chosen lane at a time (on the main lane it goes in between the clips).
    private void PlaceEntry(PoolEntry entry, int lane, bool newLayer, double time)
    {
        EditItem item = NewItem(entry);

        // A picture or video laid over the main lane starts at half size, so it can be seen as a layer.
        if (entry.Kind != ItemKind.Audio && (newLayer || lane > 0))
            item.Scale = 50;

        project.PlaceAt(item, lane, time, newLayer);
        SelectItem(item);
    }

    private void SelectItem(EditItem? item)
    {
        view.Selected = item;
        view.Invalidate();
        OnSelectionChanged();
    }

    // ---------------------------------------------------------------- text, stickers, pictures

    private void AddText(EditorCatalog.TextStyle style)
    {
        EditItem item = new()
        {
            Kind = ItemKind.Text,
            Text = "Your text",
            Duration = 3,
            PosY = 32,
            Font = style.Font,
            TextSize = style.Size,
            TextColor = style.Color,
            Bold = style.Bold,
            Outline = style.Outline,
            Shadow = style.Shadow,
            Box = style.Box,
            BoxColor = style.BoxColor
        };

        project.Place(item, view.Position);
        SelectItem(item);
        detailsTab = "Text";
        ShowDetails();
    }

    private void AddSticker(string emoji)
    {
        EditItem item = new() { Kind = ItemKind.Sticker, Emoji = emoji, Duration = 3, Scale = 25, TextColor = "#FFD60A" };
        project.Place(item, view.Position);
        SelectItem(item);
    }

    private void AddImageSticker()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "Choose a picture",
            Multiselect = true,
            Filter = "Pictures|" + string.Join(";", LocalMedia.ImageExtensions.Select(e => "*" + e)) + "|All files|*.*"
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        foreach (string file in dialog.FileNames)
        {
            MediaInfo? info = VideoOps.Inspect(ffmpeg, file);

            if (info == null)
                continue;

            EditItem item = new() { Kind = ItemKind.Image, Path = file, Info = info, Duration = 3, Scale = 30 };
            project.Place(item, view.Position);
            SelectItem(item);
        }
    }

    // ---------------------------------------------------------------- applying looks

    private bool NeedVisual(out EditItem item)
    {
        item = view.Selected!;

        if (view.Selected is { Kind: ItemKind.Video or ItemKind.Image })
            return true;

        SetStatus("Select a clip on the timeline first");
        return false;
    }

    // The exact picture is the frame at the playhead while paused: bring the playhead onto the clip that was just changed.
    private void ShowLook(EditItem item)
    {
        if (playing)
            TogglePlay();

        (double from, double to) = item.Effect.Length > 0 ? item.EffectSpan() : (0, item.Length);
        double lo = item.Start + from, hi = item.Start + to;

        if (view.Position < lo || view.Position >= hi)
            GoTo(lo + Math.Min(1.0, (hi - lo) / 2));
        else
            SchedulePreview(0);
    }

    private void ApplyFilter(string id)
    {
        if (!NeedVisual(out EditItem item))
            return;

        project.Edit(item, i =>
        {
            i.Filter = i.Filter == id ? "" : id;
            i.FilterAmount = 100;
        });

        filterGrid.Mark(item.Filter);
        ShowLook(item);
    }

    private void ApplyEffect(string id)
    {
        if (!NeedVisual(out EditItem item))
            return;

        // A new effect starts where the playhead is (3 seconds long); the bar on the clip shows it and can be dragged.
        double at = view.Position - item.Start;

        project.Edit(item, i =>
        {
            i.Effect = i.Effect == id ? "" : id;
            i.EffectFrom = at > 0 && at < i.Length - 0.2 ? at : 0;
            i.EffectTo = Math.Min(i.Length, i.EffectFrom + 3);
        });

        effectGrid.Mark(item.Effect);
        ShowLook(item);
    }

    private void ApplyTransition(string id)
    {
        EditItem? item = view.Selected;
        int index = item == null ? -1 : project.Main.Items.IndexOf(item);

        if (item == null || index < 0)
        {
            SetStatus("Select a clip on the main track first");
            return;
        }

        if (id.Length > 0 && index >= project.Main.Items.Count - 1)
        {
            SetStatus("A transition plays between two clips: select a clip that has another one after it");
            return;
        }

        project.Edit(item, i =>
        {
            i.Transition = i.Transition == id ? "" : id;
            i.TransitionLength = i.TransitionLength < 0.1 ? 0.5 : i.TransitionLength;
        });

        transitionGrid.Mark(item.Transition);
    }

    // ---------------------------------------------------------------- the timeline's actions

    private EditItem? ItemAtPlayhead()
    {
        if (view.Selected is { } s && view.Position > s.Start + 0.001 && view.Position < s.End - 0.001)
            return s;

        (int i, _) = project.Locate(view.Position);
        return i >= 0 ? project.Main.Items[i] : null;
    }

    private void SplitHere()
    {
        EditItem? item = ItemAtPlayhead();

        if (item == null)
        {
            SetStatus("Nothing to split here");
            return;
        }

        EditItem? second = project.Split(item, view.Position);

        if (second != null)
            SelectItem(second);
        else
            SetStatus("Move the playhead into the item (not at its very edge) to split it");
    }

    private void DeleteSelected()
    {
        if (view.Selected != null)
            project.Remove(view.Selected);
    }

    private void DuplicateSelected()
    {
        if (view.Selected == null)
            return;

        EditItem? copy = project.Duplicate(view.Selected);

        if (copy != null)
            SelectItem(copy);
    }

    // Takes the sound of a video clip out onto the sound lane (the clip itself goes quiet).
    private void DetachAudio()
    {
        if (view.Selected is not { Kind: ItemKind.Video } clip || clip.Info is not { HasAudio: true })
        {
            SetStatus("Select a video clip that has sound");
            return;
        }

        EditItem audio = new()
        {
            Kind = ItemKind.Audio, Path = clip.Path, Info = clip.Info, In = clip.In, Out = clip.Out, Speed = clip.Speed,
            Volume = clip.Volume, FadeIn = clip.FadeIn, FadeOut = clip.FadeOut, Reverse = clip.Reverse
        };

        project.Edit(clip, c => c.Volume = 0);
        project.Place(audio, clip.Start);
        SelectItem(audio);
    }

    // A still picture of the playhead's moment, held for two seconds inside the main lane.
    private async Task FreezeFrameAsync()
    {
        EditItem? clip = ItemAtPlayhead();

        if (clip is not { Kind: ItemKind.Video } || project.LaneOf(clip) != 0)
        {
            SetStatus("Put the playhead on a clip of the main track to freeze it");
            return;
        }

        double at = EditProject.SourceTime(clip, view.Position - clip.Start);
        Directory.CreateDirectory(EditorMediaFolder);
        string path = Path.Combine(EditorMediaFolder, $"freeze-{Guid.NewGuid():N}.png");

        using (Bitmap? frame = await VideoOps.FrameAsync(ffmpeg, clip.Path, at, 8192, CancellationToken.None))
        {
            if (frame == null || IsDisposed)
            {
                SetStatus("Could not take the picture");
                return;
            }

            frame.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }

        MediaInfo? info = await Task.Run(() => VideoOps.Inspect(ffmpeg, path));
        EditItem still = new() { Kind = ItemKind.Image, Path = path, Info = info, Duration = 2 };
        EditItem? second = project.Split(clip, view.Position);

        // At the very start or end of a clip there is nothing to cut: the picture goes before / after it.
        int at2 = second != null ? project.Main.Items.IndexOf(second) : view.Position <= clip.Start + 0.05 ? project.Main.Items.IndexOf(clip) : project.Main.Items.IndexOf(clip) + 1;

        project.AddMain(still, at2);
        SelectItem(still);
    }

    // Saves the picture of the whole project at the playhead as a PNG.
    private async Task SnapshotAsync()
    {
        if (project.IsEmpty)
        {
            SetStatus("Nothing to take a picture of yet");
            return;
        }

        string folder = !string.IsNullOrEmpty(settings.EditorFolder) && Directory.Exists(settings.EditorFolder)
            ? settings.EditorFolder
            : Path.GetDirectoryName(project.AllItems.First(i => i.Path.Length > 0).Path)!;

        string path = Path.Combine(folder, $"frame-{DateTime.Now:HHmmss}.png");
        using Bitmap? picture = await VideoOps.ProjectFrameAsync(ffmpeg, project, view.Position, new ExportOptions(), item => StickerRenderer.PngFor(item.Emoji), CancellationToken.None);

        if (IsDisposed)
            return;

        if (picture == null)
        {
            SetStatus("Could not take the picture");
            return;
        }

        picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        lastOutput = path;
        SetStatus("Picture saved: " + Path.GetFileName(path));
    }

    private void ShapeChosen()
    {
        if (shapeBusy)
            return;

        EditorCatalog.Shape shape = EditorCatalog.Shapes[Math.Max(0, shapeDrop.SelectedIndex)];
        project.SetCanvas(shape.W, shape.H);
    }

    private bool shapeBusy;

    private void ShowItemMenu(EditItem? item, Point at)
    {
        ContextMenuStrip menu = new();

        if (item != null)
        {
            menu.Items.Add("Split at the playhead", null, (_, _) => SplitHere());

            if (item.IsMedia)
            {
                menu.Items.Add("Trim...", null, (_, _) => TrimClicked());
                menu.Items.Add("Trim the start to the playhead   Q", null, (_, _) => TrimToPlayhead(cutStart: true));
                menu.Items.Add("Trim the end to the playhead   W", null, (_, _) => TrimToPlayhead(cutStart: false));
            }

            menu.Items.Add("Duplicate", null, (_, _) => DuplicateSelected());
            menu.Items.Add("Delete", null, (_, _) => DeleteSelected());

            if (item.Kind == ItemKind.Video)
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Detach audio", null, (_, _) => DetachAudio());
                menu.Items.Add("Freeze frame", null, (_, _) => _ = FreezeFrameAsync());
                menu.Items.Add(item.Reverse ? "Play forwards" : "Play backwards", null, (_, _) => project.Edit(item, i => i.Reverse = !i.Reverse));
            }
        }
        else
        {
            menu.Items.Add("Add a video or picture...", null, (_, _) => ImportDialog());
            menu.Items.Add("Add text here", null, (_, _) => AddText(EditorCatalog.TextStyles[0]));
        }

        // Disposed after the click has been handled (Closed comes first, and a disposed menu broke the Delete click).
        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(view, at);
    }

    // ---------------------------------------------------------------- reacting to changes

    private void OnSelectionChanged()
    {
        ShowDetails();
        RefreshMixer();

        // The looks tabs show what the selected item has.
        if (toolTabs.SelectedIndex is 4 or 5 or 6)
            ShowTool(toolTabs.SelectedIndex);
    }

    // During a drag (a clip, an edge, a slider) every mouse move only repaints the timeline and asks for the picture; the picture
    // itself is updated at most every 40 ms and the slow bookkeeping (project signature, small copies, mixer) waits for the release.
    private readonly System.Windows.Forms.Timer dragTimer = new() { Interval = 40 };

    private void OnProjectChanged()
    {
        UpdateTime();
        view.Invalidate();

        if (view.IsDragging || sliding)
        {
            if (playing)
                loadedIndex = -2;
            else if (!dragTimer.Enabled)
                dragTimer.Start();

            return;
        }

        AfterChange();
        ShowDetailsAndPicture();
    }

    private void DragTick()
    {
        dragTimer.Stop();

        if (IsDisposed || playing)
            return;

        // Trimming an edge shows the picture at that edge.
        if (view.DragEdge is { } edge && Math.Abs(edge - view.Position) > 1e-6)
        {
            view.Position = edge;
            UpdateTime();
        }

        ShowMain(view.Position, false);
        RefreshStage(view.Position, false);

        // Dragging a clip's edge or body, or a slider: the picture follows (effect bars have their own scrub).
        if (!view.EffectDragging)
            LiveFrame();
    }

    // The drag is over: the slow part of a change, once.
    private void FinishDrag()
    {
        dragTimer.Stop();
        AfterChange();
        ShowMain(view.Position, false);
        RefreshStage(view.Position, false);
    }

    private void AfterChange()
    {
        EffectClipsStale();
        RefreshMixer();

        // Small copies for playing (made once in the background).
        if (settings.SmoothPreview)
            foreach (EditItem clip in project.AllItems)
                EditorProxy.Ensure(ffmpeg, clip);

        shapeBusy = true;
        shapeDrop.SelectedIndex = Math.Max(0, Array.FindIndex(EditorCatalog.Shapes, s => s.W == project.AspectW && s.H == project.AspectH));
        shapeBusy = false;
    }

    private void ShowDetailsAndPicture()
    {
        if (!editing && !scrubbing && !view.IsDragging)
            ShowDetails();

        if (!playing)
        {
            ShowMain(view.Position, false);
            RefreshStage(view.Position, false);
            SchedulePreview();
        }
        else
        {
            loadedIndex = -2;
        }
    }

    // ---------------------------------------------------------------- projects

    // What the project looked like when it was last saved or opened (null = never): the base of "has unsaved changes".
    private string? savedSignature;

    private bool HasUnsavedChanges => !project.IsEmpty && project.Signature() != savedSignature;

    // Before the window closes: offer to save what changed.
    // (asked first, then the fade-out of CloseAnimation runs; the fade closes the window a second time, which must not ask again)
    private bool closeApproved;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!closeApproved && !e.Cancel && e.CloseReason is CloseReason.UserClosing or CloseReason.None && HasUnsavedChanges)
        {
            int pick = ChoiceWindow.Ask(this, "Save the project?", "The project has changes that are not saved. Save it before closing?", "Save", "Don't save", "Cancel");

            if (pick == 0 ? !SaveProject() : pick != 1)
            {
                e.Cancel = true;
                return;
            }
        }

        closeApproved = true;
        base.OnFormClosing(e);
    }

    private bool SaveProject()
    {
        if (project.IsEmpty)
        {
            SetStatus("Nothing to save yet");
            return true;
        }

        using SaveFileDialog dialog = new()
        {
            Title = "Save the project",
            Filter = "Edit project|*.umedit",
            FileName = projectPath != null ? Path.GetFileName(projectPath) : "edit.umedit",
            InitialDirectory = projectPath != null ? Path.GetDirectoryName(projectPath) : null
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return false;

        project.Save(dialog.FileName);
        projectPath = dialog.FileName;
        savedSignature = project.Signature();
        SetStatus("Saved " + Path.GetFileName(dialog.FileName));
        return true;
    }

    private async void LoadProject()
    {
        using OpenFileDialog dialog = new() { Title = "Open a saved project", Filter = "Edit project|*.umedit" };

        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        List<string> missing = project.Load(dialog.FileName);
        projectPath = dialog.FileName;

        foreach (EditItem item in project.AllItems.Where(i => i.Path.Length > 0).ToList())
        {
            item.Info ??= await Task.Run(() => VideoOps.Inspect(ffmpeg, item.Path));

            if (!pool.Any(p => string.Equals(p.Path, item.Path, StringComparison.OrdinalIgnoreCase)))
            {
                PoolEntry entry = new(item.Path, item.Kind == ItemKind.Text ? ItemKind.Video : item.Kind, item.Info);
                pool.Add(entry);
                _ = LoadPoolThumbnailAsync(entry);
            }
        }

        savedSignature = project.Signature();
        SetStatus(missing.Count > 0 ? "Missing files skipped: " + string.Join(", ", missing) : "Opened " + Path.GetFileName(dialog.FileName));
        RefreshMediaTiles();
        view.FitAll();
        GoTo(0);
    }
}
