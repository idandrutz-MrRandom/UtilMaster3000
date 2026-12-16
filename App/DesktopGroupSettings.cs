using System.Collections.Generic;

namespace UtilMaster3000;

// ======================================================
// DESKTOP GROUPS - WHAT IS REMEMBERED  (settings.DesktopGroups)
// Folders of apps on the desktop that open the way a phone's do (UI/DesktopGroups.cs).
// ======================================================

public sealed class DesktopGroupSettings
{
    /// <summary>The groups are on the desktop.</summary>
    public bool On { get; set; } = true;

    /// <summary>A tile takes two by two places of the desktop's grid instead of one.</summary>
    public bool Large { get; set; }

    public int Opacity { get; set; } = 70;        // percent: how solid a group's tile is
    public bool Names { get; set; } = true;

    // The tiles' own colours (#RRGGBB; empty = the theme's) and how round they are, percent of their width.
    public string TileColour { get; set; } = "";
    public string EdgeColour { get; set; } = "";
    public int TileRound { get; set; } = 30;

    // The panel a group opens into. The background is see-through, the icons and names are not.
    public int PanelOpacity { get; set; } = 70;
    public string PanelColour { get; set; } = "";
    public string TextColour { get; set; } = "";
    public int PanelCorner { get; set; } = 28;
    public int IconSize { get; set; } = 56;
    public int Columns { get; set; }             // 0: as many as suit what is in it
    public int Dim { get; set; } = 30;           // percent the screen behind is darkened

    public List<DesktopGroup> Groups { get; set; } = new();
}

public sealed class DesktopGroup
{
    public string Name { get; set; } = "Group";

    /// <summary>Names the folder its shortcuts are kept in while they are off the desktop.</summary>
    public string Id { get; set; } = System.Guid.NewGuid().ToString("N");

    /// <summary>Where its tile is on the screen.</summary>
    public int X { get; set; }
    public int Y { get; set; }

    public List<GroupItem> Items { get; set; } = new();
}

public sealed class GroupItem
{
    public string Name { get; set; } = "";

    /// <summary>A program, shortcut, file or folder; a Store app as shell:AppsFolder\id.</summary>
    public string Path { get; set; } = "";

    /// <summary>Where on the desktop it was taken from (it goes back there); empty when it was not moved.</summary>
    public string From { get; set; } = "";

    /// <summary>The place of the desktop's grid it was taken from, to put it back there.</summary>
    public bool Placed { get; set; }
    public int AtX { get; set; }
    public int AtY { get; set; }
}
