using System.Collections.Generic;

namespace UtilMaster3000;

// ======================================================
// CURSOR EFFECTS - WHAT IS REMEMBERED  (settings.CursorFx)
// Click effects, the halo and trail (UtilMaster3000.Ui/Motion/PointerEffects.cs) and your own pointers (Automation/SystemCursors.cs).
// Colours are #RRGGBB; empty = the theme's accent.
// ======================================================

public sealed class CursorSettings
{
    /// <summary>The effects (clicks, halo, trail) are showing; the shortcut switches this.</summary>
    public bool On { get; set; }

    /// <summary>Also over a game or video that fills the screen.</summary>
    public bool InGames { get; set; }

    // ---- clicks ----

    public bool Clicks { get; set; } = true;
    public string Style { get; set; } = "ripple";
    public string Left { get; set; } = "";
    public string Right { get; set; } = "#FF9F43";
    public string Middle { get; set; } = "#4CD487";
    public int Size { get; set; } = 34;
    public int Ms { get; set; } = 420;
    public int Thickness { get; set; } = 3;
    public int Opacity { get; set; } = 90;

    // The "picture" shape: your own files (right and middle empty = the left's), and how they move.
    public string LeftPicture { get; set; } = "";
    public string RightPicture { get; set; } = "";
    public string MiddlePicture { get; set; } = "";
    public string PictureMotion { get; set; } = "grow";

    // ---- halo and trail ----

    /// <summary>off, always or pressed.</summary>
    public string Halo { get; set; } = "off";
    public string HaloColour { get; set; } = "#FFD93D";
    public int HaloSize { get; set; } = 28;
    public int HaloOpacity { get; set; } = 35;

    public bool Trail { get; set; }
    public string TrailColour { get; set; } = "";
    public int TrailSize { get; set; } = 8;
    public int TrailMs { get; set; } = 260;
    public int TrailOpacity { get; set; } = 70;

    // ---- pointers ----

    /// <summary>Windows' pointers are replaced while the program runs (and put back when it closes).</summary>
    public bool Pointers { get; set; }

    /// <summary>The drawn look: arrow, dot, ring, cross, or files (only your own files).</summary>
    public string PointerLook { get; set; } = "arrow";
    public string PointerColour { get; set; } = "";
    public int PointerSize { get; set; } = 48;

    /// <summary>Where a picture file clicks: corner or centre (.cur and .ani files carry their own).</summary>
    public string PictureClicksAt { get; set; } = "corner";

    /// <summary>Your own files by pointer (see SystemCursors.Roles): .cur, .ani or a picture.</summary>
    public Dictionary<string, string> Files { get; set; } = new();
}
