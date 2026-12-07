using System.Collections.Generic;

namespace UtilMaster3000;

// ======================================================
// APP MENU - WHAT IS REMEMBERED  (settings.AppGrid)
// ======================================================

public sealed class AppGridSettings
{
    public int Columns { get; set; } = 6;
    public int IconSize { get; set; } = 64;
    public bool Labels { get; set; } = true;

    /// <summary>The icons glide under the wheel as one sheet (off: whole pages), this far per notch, percent of a row.</summary>
    public bool Smooth { get; set; } = true;
    public int ScrollStep { get; set; } = 100;

    /// <summary>The menu shortcut, holding the typing shortcut and the tray icon open this instead of the normal menu.</summary>
    public bool ReplacesMenu { get; set; }

    /// <summary>The installed apps are listed with the tools.</summary>
    public bool ShowApps { get; set; } = true;

    /// <summary>Where the favourites bar sits: left, right, bottom or off.</summary>
    public string Dock { get; set; } = "left";

    /// <summary>What is behind the icons: desktop (blurred), theme (colours) or picture (your own file).</summary>
    public string Background { get; set; } = "desktop";

    public string PicturePath { get; set; } = "";

    /// <summary>How much the background is darkened with the theme's colour, percent.</summary>
    public int Dim { get; set; } = 72;

    /// <summary>How much of the screen behind shows through the background, percent (the icons stay solid).</summary>
    public int SeeThrough { get; set; }

    /// <summary>What shows of the screen behind keeps moving (off: it is a still picture taken as the menu opens, which can be blurred).</summary>
    public bool LiveBehind { get; set; } = true;

    /// <summary>How long the menu takes to fade away, milliseconds (0: it is simply gone).</summary>
    public int CloseMs { get; set; } = 220;

    /// <summary>The menu stays built (hidden) after closing, and is built shortly after start when it replaces the main menu.</summary>
    public bool KeepReady { get; set; } = true;

    /// <summary>The Windows taskbar is shaded along with the menu (off: it stays as it is, like with the Start menu).</summary>
    public bool ShadeTaskbar { get; set; } = true;

    public List<string> Favourites { get; set; } = new() { "editor", "utiltube", "shot-area", "clipboard", "sticky", "setup" };
    public List<string> Hidden { get; set; } = new();

    /// <summary>The user's own order of the icons (ids); tools not in it come after, in their usual order.</summary>
    public List<string> Order { get; set; } = new();

    /// <summary>The user's own names and pictures, by tool id.</summary>
    public Dictionary<string, string> Names { get; set; } = new();
    public Dictionary<string, string> Pictures { get; set; } = new();
}
