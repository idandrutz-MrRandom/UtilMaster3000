using System.Collections.Generic;

namespace UtilMaster3000;

// ======================================================
// DESKTOP BAR - WHAT IS REMEMBERED  (settings.DockBar)
// ======================================================

public sealed class DockBarSettings
{
    public bool Enabled { get; set; }

    /// <summary>top, bottom, left or right.</summary>
    public string Edge { get; set; } = "top";

    /// <summary>Which screen (0 = the main one).</summary>
    public int Monitor { get; set; }

    /// <summary>Only as long as what is on it, centred; otherwise along the whole edge.</summary>
    public bool Fit { get; set; }

    public int Gap { get; set; } = 6;             // from the screen's edge, pixels
    public int Radius { get; set; } = 12;
    public int IconSize { get; set; } = 20;
    public int Opacity { get; set; } = 96;        // percent
    public int TextPercent { get; set; } = 100;    // the words against the icons
    public int Spacing { get; set; } = 8;          // room around each thing
    public int LengthPercent { get; set; } = 100;  // how much of the edge a not-fitted bar takes
    public int LengthPx { get; set; }             // set by dragging an end (0: LengthPercent)
    public int Offset { get; set; }               // along the edge, when Along is "custom"

    /// <summary>Let go away from the edges: the bar stays where it was put (FloatX / FloatY on the screen).</summary>
    public bool Floating { get; set; }
    public int FloatX { get; set; }
    public int FloatY { get; set; }

    /// <summary>Where a shorter bar sits along its edge: start, center or end.</summary>
    public string Along { get; set; } = "center";

    /// <summary>Bigger on a taller screen (the size is meant for 1080 pixels high).</summary>
    public bool AutoScale { get; set; } = true;

    /// <summary>A part dragged to another group of the bar: start, center or end.</summary>
    public Dictionary<string, string> Slots { get; set; } = new();

    // Own colours as #RRGGBB; empty = the theme's.
    public string Back { get; set; } = "";
    public string Ink { get; set; } = "";
    public string Accent { get; set; } = "";

    /// <summary>Slides away until the mouse touches the edge.</summary>
    public bool AutoHide { get; set; }

    /// <summary>Hidden bar: how near the edge the mouse must come (pixels), how long after it leaves the bar goes (ms),
    /// and how much of the hidden bar stays in sight (pixels, 0 = nothing).</summary>
    public int Reveal { get; set; } = 14;
    public int HideDelay { get; set; } = 600;

    /// <summary>How long the mouse must stay near the edge before a hidden bar comes (ms; 0 = at once).</summary>
    public int OpenDelay { get; set; }
    public int Peek { get; set; } = 2;

    /// <summary>What happens with other windows (not when the bar hides itself or floats): "space" = it keeps its own strip of the
    /// screen like the taskbar, so no window's buttons are ever under it; "dodge" = it hides while a window is maximised;
    /// "over" = it stays on top.</summary>
    public string Windows { get; set; } = "space";

    /// <summary>Steps aside while a game or video fills the screen.</summary>
    public bool HideForFullscreen { get; set; } = true;

    /// <summary>How many favourites show, and whether with their names (a bar that lies down).</summary>
    public int FavouritesShown { get; set; } = 12;
    public bool FavouriteNames { get; set; }

    public bool Clock24 { get; set; } = true;
    public bool Seconds { get; set; }
    public bool Date { get; set; } = true;

    /// <summary>What is on the bar, in order; Off holds the ones switched off.</summary>
    public List<string> Order { get; set; } = new();
    public List<string> Off { get; set; } = new() { "caps" };
}
