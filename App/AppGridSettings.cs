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

    /// <summary>Looks the user saved by name (the ready-made ones are in AppGridPreset.BuiltIn).</summary>
    public List<AppGridPreset> Presets { get; set; } = new();
}

/// <summary>
/// One whole look of the app menu. Only how it looks: favourites, order, names and hidden tools are not part of it.
/// </summary>
public sealed class AppGridPreset
{
    public string Name { get; set; } = "";
    public int Columns { get; set; } = 6;
    public int IconSize { get; set; } = 64;
    public bool Labels { get; set; } = true;
    public bool Smooth { get; set; } = true;
    public int ScrollStep { get; set; } = 100;
    public string Dock { get; set; } = "left";
    public string Background { get; set; } = "desktop";
    public string PicturePath { get; set; } = "";
    public int Dim { get; set; } = 72;
    public int SeeThrough { get; set; }
    public bool LiveBehind { get; set; } = true;
    public int CloseMs { get; set; } = 220;
    public bool ShadeTaskbar { get; set; } = true;

    public static AppGridPreset[] BuiltIn() => new[]
    {
        new AppGridPreset { Name = "Standard" },
        new AppGridPreset { Name = "Compact", Columns = 8, IconSize = 48 },
        new AppGridPreset { Name = "Big icons", Columns = 5, IconSize = 96, Dock = "bottom" },
        new AppGridPreset { Name = "Minimal", Labels = false, Dock = "off", Background = "theme", Dim = 90, CloseMs = 120 },
        new AppGridPreset { Name = "Glass", Columns = 7, Dim = 35, SeeThrough = 55, Dock = "bottom" },
        new AppGridPreset { Name = "Launchpad", Columns = 7, IconSize = 80, Dock = "bottom", Dim = 30, LiveBehind = false, Smooth = false },
        new AppGridPreset { Name = "Plain and quick", Background = "theme", Dim = 95, LiveBehind = false, CloseMs = 0, ShadeTaskbar = false }
    };

    /// <summary>The look as it is now, to be saved under this name.</summary>
    public static AppGridPreset Of(AppGridSettings look, string name) => new()
    {
        Name = name, Columns = look.Columns, IconSize = look.IconSize, Labels = look.Labels, Smooth = look.Smooth,
        ScrollStep = look.ScrollStep, Dock = look.Dock, Background = look.Background, PicturePath = look.PicturePath, Dim = look.Dim,
        SeeThrough = look.SeeThrough, LiveBehind = look.LiveBehind, CloseMs = look.CloseMs, ShadeTaskbar = look.ShadeTaskbar
    };

    public void ApplyTo(AppGridSettings look)
    {
        (look.Columns, look.IconSize, look.Labels, look.Smooth, look.ScrollStep) = (Columns, IconSize, Labels, Smooth, ScrollStep);
        (look.Dock, look.Background, look.Dim, look.SeeThrough) = (Dock, Background, Dim, SeeThrough);
        (look.LiveBehind, look.CloseMs, look.ShadeTaskbar) = (LiveBehind, CloseMs, ShadeTaskbar);

        if (PicturePath.Length > 0)     // (a look without a picture of its own leaves the chosen one in place)
            look.PicturePath = PicturePath;
    }

    public bool Matches(AppGridSettings look) =>
        Columns == look.Columns && IconSize == look.IconSize && Labels == look.Labels && Smooth == look.Smooth &&
        ScrollStep == look.ScrollStep && Dock == look.Dock && Background == look.Background && Dim == look.Dim &&
        SeeThrough == look.SeeThrough && LiveBehind == look.LiveBehind && CloseMs == look.CloseMs && ShadeTaskbar == look.ShadeTaskbar &&
        (Background != "picture" || PicturePath == look.PicturePath);
}
