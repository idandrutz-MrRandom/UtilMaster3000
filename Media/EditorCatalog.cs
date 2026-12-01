using System.IO;

namespace UtilMaster3000;

// ======================================================
// EDITOR CATALOG
// The looks, effects, transitions, animations, stickers, fonts and picture shapes the video editor offers.
// An id is what is saved in the project; the name is what is shown.
// ======================================================

internal static class EditorCatalog
{
    public sealed record Look(string Id, string Name, string Chain);

    /// <summary>Preset looks (filters). The chain is ffmpeg picture filters.</summary>
    public static readonly Look[] Filters =
    {
        new("vivid", "Vivid", "eq=saturation=1.45:contrast=1.08"),
        new("warm", "Warm", "colorbalance=rs=.14:gs=.02:bs=-.14:rm=.10:bm=-.10"),
        new("cool", "Cool", "colorbalance=rs=-.12:bs=.14:rm=-.08:bm=.10"),
        new("bw", "Black & white", "hue=s=0"),
        new("noir", "Noir", "hue=s=0,eq=contrast=1.4:brightness=-0.05"),
        new("sepia", "Sepia", "colorchannelmixer=.393:.769:.189:0:.349:.686:.168:0:.272:.534:.131"),
        new("vintage", "Vintage", "curves=preset=vintage"),
        new("fade", "Faded", "eq=saturation=0.7:contrast=0.88:brightness=0.05"),
        new("drama", "Drama", "eq=contrast=1.3:saturation=1.15,vignette=PI/5"),
        new("teal", "Teal & orange", "colorbalance=bs=.16:bh=-.10:rs=-.08:rh=.16"),
        new("pastel", "Pastel", "eq=saturation=0.85:brightness=0.08:contrast=0.9"),
        new("cinema", "Cinema", "eq=contrast=1.15:saturation=0.9,colorbalance=bs=.06:rh=.06"),
        new("bright", "Bright", "eq=brightness=0.1:contrast=1.05:saturation=1.1"),
        new("moody", "Moody", "eq=contrast=1.2:brightness=-0.08:saturation=0.85,colorbalance=bs=.08")
    };

    public sealed record EffectInfo(string Id, string Name);

    public static readonly EffectInfo[] Effects =
    {
        new("blur", "Blur"),
        new("sharpen", "Sharpen"),
        new("grain", "Film grain"),
        new("glitch", "Glitch"),
        new("pixel", "Pixelate"),
        new("negative", "Negative"),
        new("mirror", "Mirror"),
        new("glow", "Soft glow"),
        new("edges", "Neon edges"),
        new("vignette", "Vignette"),
        new("shake", "Camera shake")
    };

    public static readonly EffectInfo[] Transitions =
    {
        new("fade", "Fade"),
        new("dissolve", "Dissolve"),
        new("fadeblack", "Dip to black"),
        new("fadewhite", "Dip to white"),
        new("slideleft", "Slide left"),
        new("slideright", "Slide right"),
        new("slideup", "Slide up"),
        new("slidedown", "Slide down"),
        new("wipeleft", "Wipe left"),
        new("wiperight", "Wipe right"),
        new("circleopen", "Circle open"),
        new("circleclose", "Circle close"),
        new("zoomin", "Zoom in"),
        new("pixelize", "Pixelate"),
        new("radial", "Radial"),
        new("smoothleft", "Smooth left"),
        new("diagtl", "Diagonal"),
        new("hlslice", "Slices"),
        new("squeezeh", "Squeeze"),
        new("coverleft", "Cover left"),
        new("revealleft", "Reveal left")
    };

    public static readonly EffectInfo[] AnimationsIn =
    {
        new("fade", "Fade in"),
        new("zoomin", "Zoom in"),
        new("zoomout", "Shrink in"),
        new("slideleft", "Slide in from left"),
        new("slideright", "Slide in from right"),
        new("slideup", "Slide in from bottom"),
        new("slidedown", "Slide in from top"),
        new("pop", "Pop")
    };

    public static readonly EffectInfo[] AnimationsOut =
    {
        new("fade", "Fade out"),
        new("zoomout", "Shrink out"),
        new("zoomin", "Grow out"),
        new("slideleft", "Slide out to left"),
        new("slideright", "Slide out to right"),
        new("slideup", "Slide out to top"),
        new("slidedown", "Slide out to bottom")
    };

    public sealed record Shape(string Name, int W, int H);

    public static readonly Shape[] Shapes =
    {
        new("Original", 0, 0),
        new("16:9  YouTube", 16, 9),
        new("9:16  TikTok / Shorts", 9, 16),
        new("1:1  Square", 1, 1),
        new("4:3", 4, 3),
        new("3:4", 3, 4),
        new("21:9  Cinema", 21, 9)
    };

    public static readonly string[] Stickers =
    {
        "😀", "😂", "🥰", "😎", "🤩", "😭", "😡", "🥳", "🤔", "😴", "🤯", "😱",
        "👍", "👎", "👏", "🙌", "🙏", "💪", "👀", "👋", "✌️", "🤝", "👉", "👈",
        "❤️", "🔥", "⭐", "✨", "💯", "💥", "🎉", "🎁", "🎵", "🎬", "📸", "💡",
        "⚡", "🌈", "☀️", "🌙", "☁️", "❄️", "🌸", "🍀", "🐶", "🐱", "🦄", "🐼",
        "🍕", "🍔", "🍟", "🍩", "🍺", "☕", "🚗", "✈️", "🚀", "🏆", "💰", "👑",
        "✅", "❌", "❓", "❗", "⚠️", "➡️", "⬅️", "⬆️", "⬇️", "🔔", "🔒", "🎮"
    };

    public sealed record TextStyle(string Name, string Font, int Size, string Color, bool Bold, bool Outline, bool Shadow, bool Box, string BoxColor);

    public static readonly TextStyle[] TextStyles =
    {
        new("Plain", "Segoe UI", 8, "#FFFFFF", true, true, false, false, "#000000"),
        new("Title", "Impact", 12, "#FFFFFF", false, true, true, false, "#000000"),
        new("Subtitle", "Segoe UI", 6, "#FFFFFF", false, false, false, true, "#000000"),
        new("Yellow", "Arial", 8, "#FFE600", true, true, false, false, "#000000"),
        new("Neon", "Segoe UI", 9, "#39FF14", true, true, true, false, "#000000"),
        new("Boxed", "Segoe UI", 7, "#000000", true, false, false, true, "#FFFFFF"),
        new("Comic", "Comic Sans MS", 9, "#FFFFFF", true, true, false, false, "#000000"),
        new("Elegant", "Georgia", 8, "#FFF4D6", false, false, true, false, "#000000")
    };

    public static readonly string[] Fonts =
    {
        "Segoe UI", "Arial", "Impact", "Verdana", "Tahoma", "Georgia", "Times New Roman", "Comic Sans MS", "Consolas",
        "Courier New", "Trebuchet MS", "Calibri"
    };

    private static readonly Dictionary<string, (string Regular, string Bold)> FontFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Segoe UI"] = ("segoeui.ttf", "segoeuib.ttf"),
        ["Arial"] = ("arial.ttf", "arialbd.ttf"),
        ["Impact"] = ("impact.ttf", "impact.ttf"),
        ["Verdana"] = ("verdana.ttf", "verdanab.ttf"),
        ["Tahoma"] = ("tahoma.ttf", "tahomabd.ttf"),
        ["Georgia"] = ("georgia.ttf", "georgiab.ttf"),
        ["Times New Roman"] = ("times.ttf", "timesbd.ttf"),
        ["Comic Sans MS"] = ("comic.ttf", "comicbd.ttf"),
        ["Consolas"] = ("consola.ttf", "consolab.ttf"),
        ["Courier New"] = ("cour.ttf", "courbd.ttf"),
        ["Trebuchet MS"] = ("trebuc.ttf", "trebucbd.ttf"),
        ["Calibri"] = ("calibri.ttf", "calibrib.ttf")
    };

    /// <summary>The font file for a name (bold when it has one); falls back to any font that exists.</summary>
    public static string FontFile(string name, bool bold)
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

        if (FontFiles.TryGetValue(name, out (string Regular, string Bold) pair))
        {
            string wanted = Path.Combine(folder, bold ? pair.Bold : pair.Regular);

            if (File.Exists(wanted))
                return wanted;
        }

        foreach ((string regular, string boldFile) in FontFiles.Values)
        {
            string fallback = Path.Combine(folder, bold ? boldFile : regular);

            if (File.Exists(fallback))
                return fallback;
        }

        return "";
    }

    public static string NameOf(EffectInfo[] list, string id) =>
        list.FirstOrDefault(e => e.Id == id)?.Name ?? "None";
}
