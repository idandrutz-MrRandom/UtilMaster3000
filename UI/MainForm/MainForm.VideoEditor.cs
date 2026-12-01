using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// VIDEO EDITOR  (Tools > Video editor)
// A small timeline editor in the menu's style: clips on a timeline, split / trim / move, speed, volume,
// rotate, fades, and an export to MP4, GIF or MP3. Windowed, windowed fullscreen or a fullscreen player.
// The window is in Media/VideoEditorForm.cs, the timeline in Media/EditorModel.cs + TimelineControl.cs
// and the ffmpeg work in Media/VideoOps.cs.
// ======================================================

public sealed partial class MainForm
{
    private VideoEditorForm? videoEditor;

    private static readonly string[] EditorModeNames = { "a window", "windowed fullscreen", "the fullscreen player" };

    private void OpenVideoEditor(string? file = null)
    {
        string? ffmpeg = FfmpegRecorder.FindFfmpeg();

        if (ffmpeg == null)
        {
            Toast("The video editor needs ffmpeg (Capture > Download ffmpeg)", OffColor);
            return;
        }

        HideToTray();

        if (videoEditor is { IsDisposed: false })
        {
            // It may be minimised or hidden (the minimise button, the tray): bring it back, Activate alone shows nothing.
            if (!videoEditor.Visible)
                videoEditor.Show();

            if (videoEditor.WindowState == FormWindowState.Minimized)
                videoEditor.WindowState = FormWindowState.Normal;

            videoEditor.Activate();

            if (file != null)
                _ = videoEditor.AddFilesAsync(new[] { file });

            return;
        }

        videoEditor = new VideoEditorForm(ffmpeg, settings, SaveSettings, file);
        videoEditor.FormClosed += (_, _) => videoEditor = null;

        // As a window it fades in once it is built and painted (see OpenAnimation); the fullscreen modes size themselves to the screen first.
        if (settings.EditorMode == 0)
            OpenAnimation.Show(videoEditor);
        else
            videoEditor.Show();

        videoEditor.Activate();
    }

    private List<MenuEntry> BuildVideoEditorPage()
    {
        bool has = FfmpegRecorder.FindFfmpeg() != null;
        string folder = settings.EditorFolder;
        bool custom = folder.Length > 0 && Directory.Exists(folder);

        List<MenuEntry> list = new()
        {
            new MenuEntry(0, "", "Open the video editor", run: () => OpenVideoEditor(),
                expandText: "Open the video editor" + NL +
                    "A CapCut-style editor: tool tabs on the left (media, audio, text, stickers, effects, transitions, filters), the player in the middle, " +
                    "the details of what you selected on the right and a multi-lane timeline below. Add videos (Import, or drop files on the window), " +
                    "click a clip to put it on the timeline, then change it. Space plays, S splits, Delete removes, Ctrl+D duplicates. " +
                    "Export (top right) has presets for YouTube, Shorts, Discord and GIF." + NL +
                    "F11 = windowed fullscreen, F = fullscreen player, Esc = back to a window."),

            CaptureCycle("", "Opens as", new[] { 0, 1, 2 },
                () => Math.Clamp(settings.EditorMode, 0, 2), v => settings.EditorMode = v, v => EditorModeNames[v],
                "How the editor opens: a normal window, a borderless window that covers the screen (windowed fullscreen), " +
                "or the fullscreen player. You can switch any time with the buttons at the top, F11 or F."),

            new MenuEntry(0, "", $"Save exports in: {(custom ? Trunc(folder, 34) : "next to the first clip")}",
                run: () =>
                {
                    HideToTray();

                    using FolderBrowserDialog dialog = new()
                    {
                        Description = "Where exported videos are saved",
                        SelectedPath = custom ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
                    };

                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        settings.EditorFolder = dialog.SelectedPath;
                        SaveSettings();
                    }

                    ShowPage("Editor");
                    OpenLauncher();
                },
                runAlt: () =>
                {
                    settings.EditorFolder = "";
                    SaveSettings();
                    RefreshPage();
                },
                expandText: "Where finished videos go. Click = choose a folder, right-click = next to the first clip."),

            CaptureCycle("", "Exports as", new[] { 0, 1, 2 },
                () => Math.Clamp(settings.EditorFormat, 0, 2), v => settings.EditorFormat = v,
                v => new[] { "MP4 video", "GIF", "MP3 (sound only)" }[v],
                "What the editor exports to when it opens (you can still change it in the editor)."),

            CaptureCycle("", "Export size", new[] { 0, 1, 2, 3, 4 },
                () => Math.Clamp(settings.EditorSize, 0, 4), v => settings.EditorSize = v,
                v => new[] { "like the first clip", "1080p", "720p", "480p", "360p" }[v],
                "The height of the exported video. Clips of other sizes are fitted into it."),

            CaptureCycle("", "Quality", new[] { 0, 1, 2 },
                () => Math.Clamp(settings.EditorQuality, 0, 2), v => settings.EditorQuality = v,
                v => new[] { "small file", "balanced", "high" }[v],
                "How much detail MP4 exports keep. Smaller files take less space, high looks nearly untouched."),

            CaptureCycle("", "Timeline height", new[] { 240, 300, 360, 440 },
                () => settings.EditorTimelineHeight, v => settings.EditorTimelineHeight = v, v => v + " px",
                "How tall the timeline area is the next time the editor opens."),

            CaptureCycle("", "Playhead follows playback", new[] { true, false },
                () => settings.EditorFollowPlayhead, v => settings.EditorFollowPlayhead = v, v => OnOff(v),
                "The timeline scrolls by itself to keep the playhead in view while playing."),

            CaptureCycle("", "Smooth preview", new[] { true, false },
                () => settings.SmoothPreview, v => settings.SmoothPreview = v, v => OnOff(v),
                "Big clips play from a small 480p copy made in the background: about 50 MB less memory and much lighter on the CPU while playing. The picture when paused and the export always use the original."),

            CaptureCycle("", "Light video windows", new[] { true, false },
                () => settings.LightVideoWindows, v => settings.LightVideoWindows = v, v => OnOff(v),
                "Saves about 30 MB: the editor and the video player draw without the graphics card (the picture is a little more work for the CPU). Takes effect the next time the app starts."),

            CaptureCycle("", "Clip pictures", new[] { true, false },
                () => settings.EditorThumbnails, v => settings.EditorThumbnails = v, v => OnOff(v),
                "Show the first frame of each clip on the timeline (a little work for the CPU; turn off for the lightest editor).")
        };

        if (!has)
            list.Add(Info("Needs ffmpeg: Capture > Download ffmpeg"));

        list.Add(BackEntry());

        return Renumber(list);
    }
}
