using System.Globalization;
using System.Text.Json.Serialization;

namespace UtilMaster3000;

// ======================================================
// EDITOR LOOK
// Everything the video editor lets you change about how it looks, kept in the settings next to the menu's own.
// Anything left empty follows the menu (so changing the menu's theme still changes the editor).
//
//   settings.EditorLook.SetColour("accent", Color.HotPink);      MenuSkin.Look = settings.EditorLook;
//
// Colour keys: back, bar, row, border, text, accent (the window) and clipvideo, clipimage, cliptext, clipsticker, clipaudio,
// effect, keep, playhead (the timeline).
// ======================================================

internal sealed class EditorLook
{
    // "#RRGGBB" by key; a key that is missing follows the menu.
    public Dictionary<string, string> Colours { get; set; } = new();

    public string FontFamily { get; set; } = "";       // empty = the menu's font
    public int FontScalePercent { get; set; } = 100;
    public int Thickness { get; set; } = -1;           // the frame around the panels, -1 = the menu's
    public int Radius { get; set; } = -1;              // corner radius, -1 = the menu's
    public int WindowOpacity { get; set; } = 100;      // how solid the editor window is, percent
    public int PanelGap { get; set; }                  // empty space between the panels, px

    // ---- background (a picture, GIF or video behind the panels)
    public string BackgroundPath { get; set; } = "";
    public int BackgroundFit { get; set; }              // 0 fill, 1 fit, 2 stretch, 3 original, 4 tile
    public int BackgroundAlign { get; set; } = 4;       // 0..8 like a phone keypad: 4 = centre
    public int BackgroundStrength { get; set; } = 40;   // how strongly it shows through, percent
    public int BackgroundShade { get; set; } = 45;      // how much of the panel colour is laid over it on the panels so text stays readable, percent

    // ---- your own pictures for parts of the editor (key = role, see EditorSkin)
    public Dictionary<string, SkinImageAsset> Images { get; set; } = new();

    // ---- where the panels are (see EditorLayout)
    public string Layout { get; set; } = "";

    [JsonIgnore] public bool OwnFont => FontFamily.Length > 0 || FontScalePercent != 100;

    public Color? Colour(string key) =>
        Colours.TryGetValue(key, out string? hex) && TryParse(hex, out Color c) ? c : null;

    public void SetColour(string key, Color? colour)
    {
        if (colour is { } c)
            Colours[key] = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        else
            Colours.Remove(key);
    }

    public static bool TryParse(string? hex, out Color colour)
    {
        colour = default;
        string h = (hex ?? "").Trim().TrimStart('#');

        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v))
            return false;

        colour = Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
        return true;
    }

    /// <summary>The window colours of one of the menu's themes (Theme.PresetNames), made the same way the menu makes them.
    /// The timeline's colours go back to the usual; shape, background, pictures and layout stay as they are.</summary>
    public void UseTheme(string name)
    {
        (Color back, Color accent, Color text) = Theme.Preview(name);

        foreach (string key in new[] { "clipvideo", "clipimage", "cliptext", "clipsticker", "clipaudio", "effect", "keep", "louder", "quieter", "playhead" })
            Colours.Remove(key);

        SetColour("back", back);
        SetColour("bar", Theme.Mix(back, accent, 0.12f));
        SetColour("row", Theme.Mix(back, accent, 0.16f));
        SetColour("border", accent);
        SetColour("text", text);
        SetColour("accent", accent);
    }

    /// <summary>True when the window colours are exactly that theme's (for marking its tile).</summary>
    public bool IsTheme(string name)
    {
        (Color back, Color accent, Color text) = Theme.Preview(name);
        return Colour("back") == back && Colour("accent") == accent && Colour("text") == text;
    }

    /// <summary>Back to following the menu for everything (keeps the layout and pictures unless asked).</summary>
    public void ResetColours()
    {
        Colours.Clear();
        FontFamily = "";
        FontScalePercent = 100;
        Thickness = -1;
        Radius = -1;
        WindowOpacity = 100;
        PanelGap = 0;
    }
}
