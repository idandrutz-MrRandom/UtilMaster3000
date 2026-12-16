using System.Collections.Generic;

namespace UtilMaster3000;

// ======================================================
// DESKTOP BACKGROUND - WHAT IS REMEMBERED  (settings.Wallpaper)
// The living background behind the desktop icons (Wallpaper/WallpaperEngine.cs). What shows is written as
// "scene:aurora" for one that is drawn, or the path of the user's own picture, video or folder.
// ======================================================

public sealed class WallpaperSettings
{
    public bool On { get; set; }

    /// <summary>The user's own pictures, videos and folders, in the order they were added.</summary>
    public List<string> Files { get; set; } = new();

    public string Shown { get; set; } = "scene:aurora";

    /// <summary>Names for files that are not called anything useful (a Workshop item's "video.mp4").</summary>
    public Dictionary<string, string> Titles { get; set; } = new();

    /// <summary>A screen with something of its own (the screen's device name, what shows there).</summary>
    public Dictionary<string, string> PerScreen { get; set; } = new();

    public string Fit { get; set; } = "fill";        // fill, fit, stretch, center
    public int Dim { get; set; }                     // percent darkened, so icons stand out
    public int Volume { get; set; }                  // a video's sound, 0 = silent
    public int SlideSeconds { get; set; } = 60;      // how long each thing of a folder stays
    public int ChangeMinutes { get; set; }           // 0 = it stays; else the next of the list
    public bool Motion { get; set; }                 // a slow zoom on still pictures

    // Drawn scenes. Colours are #RRGGBB, empty = the theme's.
    public int Fps { get; set; } = 30;
    public int Speed { get; set; } = 100;
    public string Colour1 { get; set; } = "";
    public string Colour2 { get; set; } = "";

    public int AwayMinutes { get; set; }             // 0 = off
    public string AwayShown { get; set; } = "scene:clock";

    // Playing with it (Wallpaper/Interactions.cs): what the mouse does where the desktop itself shows. "none" = nothing.
    public string OnMove { get; set; } = "none";          // water, glow, spotlight, colour, lens, swirl, sparks, fireflies, depth
    public string OnClick { get; set; } = "none";         // splash, burst, rings
    public string OnDrag { get; set; } = "none";          // paint, stream
    public string OnDoubleClick { get; set; } = "none";   // next, icons, menu, freeze (on an empty spot)
    public string OnRelease { get; set; } = "none";       // as a click, when the button is let go
    public string Always { get; set; } = "none";          // an effect of your own, all the time
    public List<ParticleEffect> Effects { get; set; } = new();   // your own; chosen above as "custom:<id>"
    public int EffectStrength { get; set; } = 100;
    public int EffectSize { get; set; } = 100;
    public string EffectColour { get; set; } = "";        // #RRGGBB, empty = the theme's
    public bool EffectRainbow { get; set; }

    // When it stands still.
    public bool PauseFullscreen { get; set; } = true;
    public bool PauseCovered { get; set; } = true;
    public bool PauseBattery { get; set; } = true;

    /// <summary>A copy of its own (effects and all) for the thread that draws.</summary>
    public WallpaperSettings Clone() => System.Text.Json.JsonSerializer.Deserialize<WallpaperSettings>(System.Text.Json.JsonSerializer.Serialize(this))!;
}
