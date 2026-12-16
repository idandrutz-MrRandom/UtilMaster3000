using System.Collections.Generic;
using System;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Win32;

namespace UtilMaster3000;

internal enum NotificationPosition
{
    BottomCenter,
    TopCenter,
    BottomLeft,
    BottomRight,
    TopLeft,
    TopRight
}

internal enum SkinImageFit
{
    Stretch,
    Cover,
    Tile
}

internal sealed class SkinImageAsset
{
    public string Path { get; set; } = "";
    public SkinImageFit Fit { get; set; } = SkinImageFit.Cover;
    public float Zoom { get; set; } = 1f;
    public float CropX { get; set; } = 0.5f;
    public float CropY { get; set; } = 0.5f;
}

// ======================================================
// PERSISTED SETTINGS  (%AppData%\UtilMaster3000\settings.json)
// ======================================================

internal sealed class AppSettings
{
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;

    public uint HotkeyModifiers { get; set; } = MOD_CONTROL | MOD_ALT;
    public int HotkeyKey { get; set; } = (int)Keys.R;

    public double NotificationOpacity { get; set; } = 0.78;
    public NotificationPosition NotificationPosition { get; set; } =
        NotificationPosition.BottomCenter;
    public bool ShowNotification { get; set; } = true;

    // Notification customization
    public bool ShowMessages { get; set; } = true;            // the small "Copied..." style toasts
    public int NotificationHoldMs { get; set; } = 900;        // how long a toast stays
    public int NotificationScale { get; set; } = 100;         // size, percent

    // The "what is running" banner
    public bool ShowRunningBanner { get; set; } = true;
    public NotificationPosition BannerPosition { get; set; } = NotificationPosition.TopCenter;
    public int BannerScale { get; set; } = 100;
    public int BannerOpacityPercent { get; set; } = 94;

    public bool HideOnFocusLoss { get; set; }

    // The desktop bar: where it is, its look and what is on it.
    public DockBarSettings DockBar { get; set; } = new();

    // The card with what is playing (media keys, and the desktop bar).
    public MediaCardSettings MediaCard { get; set; } = new();

    // Folders of apps on the desktop.
    public DesktopGroupSettings DesktopGroups { get; set; } = new();

    // The living background behind the desktop icons.
    public WallpaperSettings Wallpaper { get; set; } = new();


    // Click effects, halo, trail and your own mouse pointers.
    public CursorSettings CursorFx { get; set; } = new();

    // The app menu (a full-screen grid of the tools): its look, favourites and order.
    public AppGridSettings AppGrid { get; set; } = new();

    // Setup > Disable Caps Lock: the Caps Lock key does nothing while the program runs.
    public bool DisableCapsLock { get; set; }

    // Disabled means: no capitals but the key still reaches programs (true), or the key does nothing (false); and the
    // programs (process names) where the key is left alone until you leave them.
    public bool CapsKeepKey { get; set; } = true;
    public System.Collections.Generic.List<string> CapsGames { get; set; } = new() { "RobloxPlayerBeta" };

    /// <summary>Menus slide out beside the launcher when you rest the mouse on them.</summary>
    // How long the pointer must rest on a row before a slide-out menu opens (ms).
    public int FlyoutDelayMs { get; set; } = 1000;

    // Which side the slide-out menu comes out on: 0 = automatic (right, or left when
    // there is no room), 1 = right, 2 = left.
    public int FlyoutSide { get; set; }

    // Where it sits up and down: 0 = level with the row you point at, 1 = top of the launcher.
    public int FlyoutPlace { get; set; }

    // How long it must rest on a row with long text before the row unfolds (ms; -1 = never).
    public int UnfoldDelayMs { get; set; } = 1000;

    public bool HoverSubmenus { get; set; } = true;

    // Download by link
    public string GrabFolder { get; set; } = "";
    public bool GrabAudioOnly { get; set; }
    public int GrabQuality { get; set; }              // 0 = best
    public bool GrabCopy { get; set; } = true;

    // Global shortcut that opens the launcher (default Ctrl + Alt + U).
    public uint LauncherHotkeyModifiers { get; set; } = MOD_CONTROL | MOD_ALT;
    public int LauncherHotkeyKey { get; set; } = (int)Keys.U;

    // Holding the translator shortcut this long (ms) opens the menu
    // instead of toggling the translator. 0 = disabled.
    public int HoldToOpenMs { get; set; } = 450;

    // 0 = clipboard, 1 = file, 2 = both.
    public int ScreenshotMode { get; set; }

    // Print Screen = screenshot, Shift + Print Screen = record.
    public bool PrintScreenKeys { get; set; } = true;

    // Rebound shortcuts (screenshots, recording, clipboard). Missing = default.
    public Dictionary<string, ShortcutBinding> Shortcuts { get; set; } = new();

    // Windows + V opens the launcher's clipboard instead of Windows' own.
    public bool ClipboardWinV { get; set; } = true;

    // Video files found by the launcher open in the built-in player.
    public bool VideosInPlayer { get; set; } = true;

    // 0 = standard, 1 = high, 2 = max.
    public int RecordingQuality { get; set; } = 1;
    public int RecordingFps { get; set; } = 30;
    public bool RecordFullScreen { get; set; }

    // ---- Capture > Quality and output ----

    // Screenshots: 0 = PNG (lossless), 1 = JPG, 2 = BMP.
    public int ScreenshotFormat { get; set; }
    public int ScreenshotJpgQuality { get; set; } = 92;
    public int ScreenshotScalePercent { get; set; } = 100;
    public bool ScreenshotCursor { get; set; }

    // The menu stays on screen (and so in the picture) when a screenshot is taken while it is open.
    public bool ScreenshotKeepMenu { get; set; }
    public int ScreenshotDelaySeconds { get; set; }
    public string ScreenshotFolder { get; set; } = "";

    // Video recordings. The quality itself is RecordingQuality (above) and the frame rate RecordingFps.
    public int RecordingScalePercent { get; set; } = 100;
    public int RecordingPreset { get; set; } = 1;          // x264 speed: 0 fastest ... 3 smallest files
    public int RecordingEncoder { get; set; }              // 0 CPU, 1 NVIDIA, 2 AMD, 3 Intel
    public bool RecordingCursor { get; set; } = true;
    public int RecordingAudioKbps { get; set; } = 192;
    public int RecordingCountdownSeconds { get; set; }
    public string RecordingFolder { get; set; } = "";

    // GIF recordings.
    public int GifFps { get; set; } = 10;
    public int GifMaxWidth { get; set; } = 720;
    public int GifMaxSeconds { get; set; } = 30;

    // Screen recordings (MP4) also capture the sound the PC is playing.
    public bool RecordSound { get; set; } = true;

    // Recording sound: the microphone (on from the start or not, which one), how loud each is in the video, cleaning the voice,
    // and the buttons beside the "recording" banner.
    public bool RecordMic { get; set; }
    public string RecordMicDevice { get; set; } = "";
    public int RecordPcVolume { get; set; } = 100;
    public int RecordMicVolume { get; set; } = 100;
    public bool RecordCleanVoice { get; set; } = true;
    public bool RecordControls { get; set; } = true;

    // The "what is running" banner turns see-through after this many seconds without the mouse on it (0: never), to this percent.
    public int BannerFadeSeconds { get; set; } = 2;
    public int BannerFadePercent { get; set; } = 25;
    // What the typing converter does: 0 = Russian, 1 = Weird text, 2 = Off.
    public int TypingMode { get; set; }

    // Which look Weird text uses (index into TextStyler.StyleNames).
    public int WeirdStyle { get; set; }

    public bool CalcDegrees { get; set; }

    // Autoclicker
    public bool AcHotkeyOn { get; set; } = true;
    public int AcIntervalMs { get; set; } = 100;
    public int AcJitterPercent { get; set; }
    public int AcButton { get; set; }
    public bool AcDouble { get; set; }
    public bool AcFixedPoint { get; set; }
    public int AcX { get; set; }
    public int AcY { get; set; }
    public int AcRepeat { get; set; }
    public int AcStartDelayMs { get; set; }

    // Macros
    public bool MacroHotkeysOn { get; set; } = true;

    // The autoclicker and macro keys start something only while their page of the menu is open.
    public bool AutoKeysNeedPage { get; set; } = true;
    public int MacroRepeat { get; set; } = 1;
    public int MacroSpeedPercent { get; set; } = 100;
    public bool MacroRecordMoves { get; set; } = true;
    public string LastMacro { get; set; } = "";

    // A finished recording is also put on the clipboard (and its history).
    public bool RecordToClipboard { get; set; } = true;

    // While a screen recording runs, the menu shortcut opens the menu as usual and only the recording shortcuts
    // stop it. True: the menu shortcut stops the recording instead (how it used to be).
    public bool MenuKeyStopsRecording { get; set; }

    // The set-up guide opens by itself once, on the very first start.
    public bool GuideShown { get; set; }

    // How much of the menu is on the home page: 0 = Simple, 1 = Advanced, 2 = Master (everything).
    // Asked once on the very first start; installs that were already in use stay on Master.
    public int UiMode { get; set; } = 2;

    // Start the app with administrator rights (one Windows question per start), so shortcuts also work
    // while a window that runs as administrator (Task Manager...) is focused.
    public bool RunAsAdmin { get; set; }

    // ... and started through a scheduled task, so Windows asks only the first time (see Core/AdminTask.cs).
    public bool AdminWithoutAsking { get; set; }

    // True once the user picked a mode (so the question is not asked again).
    public bool ModeChosen { get; set; }

    // ---- Code mode: 0 = C#, 1 = Luau. Indent: 0 = tabs, 1 = 2 spaces, 2 = 4 spaces (each language has its own). ----
    public int CodeLanguage { get; set; }
    public int CodeIndentCSharp { get; set; } = 2;
    public int CodeIndentLuau { get; set; }

    // ---- Sticky notes (the notes themselves are in stickies.json) ----
    // The version whose "What's new" tutorial was shown last.
    public string SeenVersion { get; set; } = "";

    public int StickyOpacityPercent { get; set; } = 96;
    public int StickyDefaultColor { get; set; }          // 0 = the menu's theme
    public int StickyFontSize { get; set; } = 10;
    public bool StickyMenuFont { get; set; } = true;

    // ---- Dictation: which installed recogniser, spoken punctuation, and what happens to the text ----
    public string DictationCulture { get; set; } = "";
    public bool DictationPunctuation { get; set; } = true;
    public int DictationOutput { get; set; }            // 0 = type it, 1 = clipboard

    // ---- Video editor ----
    public string EditorFolder { get; set; } = "";
    public int EditorFormat { get; set; }                 // what the editor starts with: 0 MP4, 1 GIF, 2 MP3
    public int EditorQuality { get; set; } = 1;           // 0 small, 1 balanced, 2 high
    public int EditorMode { get; set; }                   // the window it opens as: 0 window, 1 windowed fullscreen, 2 fullscreen player
    public string EditorBounds { get; set; } = "";        // x,y,w,h of the window
    public int EditorSize { get; set; }                   // export size: 0 like the first clip, 1 1080p, 2 720p, 3 480p, 4 360p
    public int EditorTimelineHeight { get; set; } = 300;
    public int EditorLeftWidth { get; set; } = 410;
    public int EditorRightWidth { get; set; } = 340;
    public bool EditorFollowPlayhead { get; set; } = true;

    // The editor and the video player draw in software (no graphics-card surfaces): about 30 MB less memory.
    public bool LightVideoWindows { get; set; } = true;

    // The editor plays a small 480p copy of big clips (made in the background): much less memory and CPU while playing.
    public bool SmoothPreview { get; set; } = true;
    public bool EditorThumbnails { get; set; } = true;
    public int EditorFrame { get; set; }
    public bool EditorFill { get; set; }
    public int EditorMaxSize { get; set; }
    public bool EditorNormalize { get; set; }
    public int EditorFps { get; set; } = 30;
    public EditorLook EditorLook { get; set; } = new();   // the editor's own colours, font, background, pictures, panel layout
    public int EditorCompressMode { get; set; } = 1;      // the last compress mode: 0 normal, 1 medium, 2 extreme

    // Ask GitHub for a newer version at most once a day, a little after the app starts.
    // (Only the project's public release list is read; nothing about you is sent.)
    public bool AutoCheckUpdates { get; set; } = true;

    // When it was last asked (UTC ticks, 0 = never) and a version the user chose to ignore.
    public long LastUpdateCheck { get; set; }
    public string SkippedUpdate { get; set; } = "";

    // The order of the home menu (by row name). Empty = the default order.
    public List<string> MenuOrder { get; set; } = new();

    public int VaultAutoLockMinutes { get; set; } = 5;

    // ---- appearance ----
    public string ThemeName { get; set; } = "Tokyo Night";
    public string CustomBackground { get; set; } = "";
    public string CustomAccent { get; set; } = "";
    public string CustomText { get; set; } = "";
    // Legacy "TopBar" setting names are retained for settings.json compatibility.
    public string CustomTopBar { get; set; } = "";
    public string CustomRowHighlight { get; set; } = "";
    public string CustomBorder { get; set; } = "";
    public bool TopBarBackgroundEnabled { get; set; }
    public int TopBarOpacityPercent { get; set; } = 85;
    public int ThemeBrightnessPercent { get; set; } = 100;
    public int MenuFontScalePercent { get; set; } = 100;
    public string MenuFontFamily { get; set; } = "";
    public string MenuFontPath { get; set; } = "";
    public int MenuWidth { get; set; } = 380;
    public int MenuRowHeight { get; set; } = 32;
    public int BorderThickness { get; set; } = 2;
    public int CornerRadius { get; set; }
    // How fast the menu slides / fades / highlights. 100 = normal, 0 = no animation.
    public int AnimationSpeedPercent { get; set; } = 100;
    // Pictures a second for the menu's animations; 0 = as many as the screen shows.
    public int MenuFps { get; set; }
    public Dictionary<string, SkinImageAsset> ThemeImages { get; set; } = new();
    public SkinImageAsset SharedButtonIcon { get; set; } = new();
    public Dictionary<string, SkinImageAsset> CustomButtonIcons { get; set; } = new();

    // Copy of the chosen image / GIF / converted video, inside AppData.
    public string BackgroundPath { get; set; } = "";
    public int BackgroundFit { get; set; }
    public int BackgroundAlign { get; set; } = 4;
    public int BackgroundStrength { get; set; } = 40;

    // Launcher window opacity in percent.
    public int LauncherOpacity { get; set; } = 100;

    // Index into MainForm.SearchEngines.
    public int SearchEngine { get; set; }

    // Most recently launched apps, newest first.
    public System.Collections.Generic.List<string> RecentApps { get; set; } = new();

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "UtilMaster3000",
        "settings.json"
    );

    // The app used to be called LatinToRussian: carry its settings over.
    private static string LegacyFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LatinToRussian",
        "settings.json"
    );

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath) && File.Exists(LegacyFilePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.Copy(LegacyFilePath, FilePath);
            }

            if (File.Exists(FilePath))
            {
                AppSettings settings = JsonSerializer.Deserialize<AppSettings>(
                    File.ReadAllText(FilePath)
                ) ?? new AppSettings();

                settings.ThemeImages ??= new Dictionary<string, SkinImageAsset>();
                settings.CustomButtonIcons ??= new Dictionary<string, SkinImageAsset>();
                settings.SharedButtonIcon ??= new SkinImageAsset();

                if (settings.ThemeImages.TryGetValue("topbar", out SkinImageAsset? topBarImage))
                {
                    if (!settings.ThemeImages.ContainsKey("search"))
                        settings.ThemeImages["search"] = topBarImage;

                    settings.ThemeImages.Remove("topbar");
                }

                return settings;
            }
        }
        catch
        {
            // Corrupt or unreadable file: fall back to defaults, but keep the
            // file (as settings.json.bad) so the settings are not just lost.
            try
            {
                if (File.Exists(FilePath))
                    File.Copy(FilePath, FilePath + ".bad", overwrite: true);
            }
            catch
            {
                // Nothing more can be done.
            }
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            File.WriteAllText(
                FilePath,
                JsonSerializer.Serialize(
                    this,
                    new JsonSerializerOptions { WriteIndented = true }
                )
            );
        }
        catch
        {
            // Settings are a convenience; never crash over them.
        }
    }
}

// ======================================================
// START WITH WINDOWS
// ======================================================

internal static class StartupManager
{
    private const string RunKey =
        @"Software\Microsoft\Windows\CurrentVersion\Run";

    private const string ValueName = "UtilMaster3000";
    private const string LegacyValueName = "LatinToRussian";

    /// <summary>
    /// If the old "LatinToRussian" startup entry exists, replace it
    /// with one that points at this (renamed) executable.
    /// </summary>
    public static void MigrateLegacy()
    {
        try
        {
            using RegistryKey? key =
                Registry.CurrentUser.OpenSubKey(RunKey, writable: true);

            if (key?.GetValue(LegacyValueName) == null)
                return;

            key.DeleteValue(LegacyValueName, false);
            SetEnabled(true);
        }
        catch
        {
            // Best effort only.
        }
    }

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key =
                Registry.CurrentUser.CreateSubKey(RunKey);

            if (enabled)
            {
                string? path = Environment.ProcessPath;

                if (string.IsNullOrEmpty(path))
                    return false;

                key.SetValue(ValueName, $"\"{path}\" --startup");
            }
            else
            {
                key.DeleteValue(ValueName, false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}
