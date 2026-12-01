using System.Drawing.Drawing2D;
using System.IO;

namespace UtilMaster3000;

// ======================================================
// EDITOR SKIN
// The user's own pictures for parts of the editor (Style > Pictures), like the menu's "Skin images and icons":
//   a picture behind a panel (title bar, tools, details, timeline, player frame), cropped with the same dialog
//   and an icon for a button (Play, Split, Export ...) instead of the built-in glyph.
// Stored in settings.EditorLook.Images by role: "header", "tools", "details", "timeline", "player" and "icon:Play" ...
// ======================================================

internal static class EditorSkin
{
    public static readonly (string Role, string Name)[] Panels =
    {
        ("header", "Title bar"), ("tools", "Tools panel"), ("details", "Details panel"), ("timeline", "Timeline panel"), ("player", "Player frame")
    };

    // The buttons that can have their own icon (the key is the button's first word, as in MenuSkin.GlyphFor).
    public static readonly string[] IconNames =
    {
        "Play", "Pause", "Undo", "Redo", "Split", "Delete", "Duplicate", "Freeze", "Snapshot", "Zoom", "Fit", "Save...", "Open...",
        "Import...", "Add", "Export", "Compress", "Style", "Trim...", "Fullscreen", "Detach", "Auto", "Reset", "Cancel"
    };

    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private static int cachedFor;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "editor-skin");

    /// <summary>Any picture is set (the panels then let it show through).</summary>
    public static bool Any => MenuSkin.Look?.Images.Count > 0;

    /// <summary>Forget the loaded pictures (after a change in the Style window).</summary>
    public static void Reset()
    {
        lock (Cache)
        {
            foreach (Bitmap? bitmap in Cache.Values)
                bitmap?.Dispose();

            Cache.Clear();
        }
    }

    private static Bitmap? Load(string role, SkinImageAsset asset)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(role + "|" + asset.Path, out Bitmap? bitmap))
                return bitmap;

            try
            {
                bitmap = File.Exists(asset.Path) ? Theme.LoadWithWic(asset.Path, role.StartsWith("icon:") ? 128 : 1600) : null;
            }
            catch
            {
                bitmap = null;
            }

            Cache[role + "|" + asset.Path] = bitmap;
            return bitmap;
        }
    }

    /// <summary>The picture of a role, laid out for a rectangle (false when the role has none).</summary>
    public static bool Draw(Graphics g, string role, Rectangle area)
    {
        if (MenuSkin.Look?.Images.TryGetValue(role, out SkinImageAsset? asset) != true || Load(role, asset!) is not { } bitmap)
            return false;

        Theme.DrawFittedImage(g, bitmap, area, asset!, 1f);
        return true;
    }

    /// <summary>The icon picked for a button's words, if any.</summary>
    public static Bitmap? Icon(string buttonText)
    {
        if (MenuSkin.Look is not { } look || look.Images.Count == 0)
            return null;

        string trimmed = buttonText.Trim(), first = trimmed.Split(' ', 2)[0];

        foreach (string name in new[] { trimmed, first })
        {
            if (look.Images.TryGetValue("icon:" + name, out SkinImageAsset? asset))
                return Load("icon:" + name, asset);
        }

        return null;
    }

    // The picture of the nearest panel above a control that has one, painted at that panel's place (so a child sees it too).
    public static void PaintBehind(Graphics g, Control control, Rectangle area)
    {
        if (!Any)
            return;

        for (Control? c = control; c != null; c = c.Parent)
        {
            if (c is not SkinPanel { Role.Length: > 0 } panel || MenuSkin.Look!.Images.ContainsKey(panel.Role) == false)
                continue;

            Point offset = panel.PointToClient(control.PointToScreen(Point.Empty));
            GraphicsState state = g.Save();
            g.SetClip(area, CombineMode.Intersect);
            g.TranslateTransform(-offset.X, -offset.Y);
            Draw(g, panel.Role, panel.ClientRectangle);
            g.Restore(state);
            return;
        }
    }

    /// <summary>Copies a chosen picture into the app's folder (so deleting the original is harmless) and returns the path.</summary>
    public static string Import(string source, string role)
    {
        Directory.CreateDirectory(Folder);
        string name = string.Concat(role.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
        string target = Path.Combine(Folder, $"{name}-{DateTime.Now.Ticks}{Path.GetExtension(source).ToLowerInvariant()}");
        File.Copy(source, target, true);
        return target;
    }
}
