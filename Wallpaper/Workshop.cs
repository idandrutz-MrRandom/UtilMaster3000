using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UtilMaster3000;

// ======================================================
// WALLPAPER ENGINE ITEMS FROM STEAM'S WORKSHOP
// Wallpaper Engine's items are downloaded by Steam (Subscribe on the item's page, which needs Wallpaper Engine on the account);
// this program never downloads them itself. It takes the link, opens the page in Steam, and once Steam has put the item in its
// folder reads the item's project.json and shows the video or picture inside.
//   Workshop.Id("https://steamcommunity.com/sharedfiles/filedetails/?id=123456789") -> "123456789"
//   Workshop.Find(id) -> folder;   Workshop.Read(folder) -> Item (title, file, or why it cannot be shown)
// ======================================================

internal static class Workshop
{
    private const string App = "431960";          // Wallpaper Engine's number on Steam

    internal readonly record struct Item(string Title, string Type, string? File, string? Problem);

    // (tests point this at a made-up Steam)
    internal static Func<IEnumerable<string>> Libraries = SteamLibraries;

    /// <summary>The item's number from a link or a bare number; null when it is neither.</summary>
    public static string? Id(string text)
    {
        text = text.Trim();

        if (Regex.IsMatch(text, @"^\d{6,12}$"))
            return text;

        Match link = Regex.Match(text, @"steamcommunity\.com/\S*[?&]id=(\d{6,12})", RegexOptions.IgnoreCase);
        return link.Success ? link.Groups[1].Value : null;
    }

    /// <summary>Where Steam keeps the item once it has it (null before that).</summary>
    public static string? Find(string id) =>
        Libraries().Select(root => Path.Combine(root, "steamapps", "workshop", "content", App, id)).FirstOrDefault(d => File.Exists(Path.Combine(d, "project.json")));

    /// <summary>The item's page, in Steam itself (there it is subscribed to).</summary>
    public static void OpenInSteam(string id) =>
        Process.Start(new ProcessStartInfo("steam://url/CommunityFilePage/" + id) { UseShellExecute = true });

    /// <summary>What the item is and what to show: its video or picture, or the reason it cannot be shown.</summary>
    public static Item Read(string folder)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "project.json")));
            JsonElement root = doc.RootElement;
            string title = root.TryGetProperty("title", out JsonElement t) ? t.GetString() ?? "" : "";
            string type = (root.TryGetProperty("type", out JsonElement k) ? k.GetString() ?? "" : "").ToLowerInvariant();
            string? file = root.TryGetProperty("file", out JsonElement f) ? f.GetString() : null;
            title = title.Length > 0 ? title : Path.GetFileName(folder);

            if (type is "scene" or "web" or "application")
                return new Item(title, type, null, $"\"{title}\" is a {type} wallpaper. Only video and picture ones can be shown for now.");

            string? path = file == null ? null : Path.GetFullPath(Path.Combine(folder, file));

            // (a file name cannot lead out of the item's folder)
            if (path == null || !path.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase) || !File.Exists(path) || !WallpaperContent.CanShow(path))
                return new Item(title, type, null, $"\"{title}\" has nothing in it that can be shown.");

            return new Item(title, type, path, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new Item(Path.GetFileName(folder), "", null, "Its project file could not be read.");
        }
    }

    // Steam's own folder, and the others it was given (the library list names each).
    private static IEnumerable<string> SteamLibraries()
    {
        string? steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;

        if (string.IsNullOrEmpty(steam))
            yield break;

        steam = steam.Replace('/', '\\');
        yield return steam;

        string list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");

        if (!File.Exists(list))
            yield break;

        foreach (Match m in Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"([^\"]+)\""))
        {
            string library = m.Groups[1].Value.Replace("\\\\", "\\");

            if (!library.Equals(steam, StringComparison.OrdinalIgnoreCase))
                yield return library;
        }
    }
}
