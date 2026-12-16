using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace UtilMaster3000;

// ======================================================
// THE APP MENU HAS EVERYTHING THE SMALL MENU HAS
// Nothing is listed twice by hand: the small menu's own rows become the app menu's tiles (Tools, Windows, Capture and the
// home page), and typing in the app menu runs the small menu's own search (calculator, units, "> command", web addresses,
// downloads, every function and setting, open windows, files, the web). A new feature of the small menu is in both.
// ======================================================

public sealed partial class MainForm
{
    // A row of the small menu, chosen in the app menu: done as there; if it opens a page or waits for keys, the small menu shows.
    private void RunFromAppMenu(MenuEntry entry)
    {
        if (!Visible || hiding)
            ShowPage("home");

        string before = currentPage;
        ActivateEntry(entry);

        if (!IsDisposed && (currentPage != before || waitingForHotkey))
            OpenLauncher();
    }

    private AppTool RowTool(MenuEntry entry, string id, Color tint, bool first = false)
    {
        // Screen pictures and recordings need the app menu gone first.
        bool clear = Regex.IsMatch(entry.Label, @"(^|> )(Screenshot|Record|Pick colour|Delayed screenshot)", RegexOptions.IgnoreCase);
        string? picture = entry.iconPath is { Length: > 0 } path && !path.StartsWith("dir:", StringComparison.Ordinal) ? path : null;

        return new AppTool(id, entry.Label.Replace("...", ""), entry.Icon, tint, () => After(clear ? 60 : 30, () => RunFromAppMenu(entry)), picture)
        {
            Clear = clear, First = first, Words = "util utilmaster tool"
        };
    }

    // The small menu's rows that have no tile of their own yet.
    private IEnumerable<AppTool> SmallMenuTools(IReadOnlyCollection<AppTool> have)
    {
        Color teal = Color.FromArgb(52, 160, 164), blue = Color.FromArgb(72, 132, 220), red = Color.FromArgb(214, 82, 96), slate = Color.FromArgb(104, 114, 138);
        HashSet<string> taken = new(have.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);

        // The id stays when a row's label says something else (ON / OFF, a time left, a shortcut).
        static string Id(MenuEntry e) => "row:" + Regex.Replace(e.Label.Replace("...", ""), @"(\s*\(.*\)|: (ON|OFF|LISTENING)\b.*)$", "");

        IEnumerable<(MenuEntry Entry, Color Tint)> rows =
            BuildToolsPage().Where(e => e.run != null && !Regex.IsMatch(e.Label, "^(App menu|UtilTube|UtilMusic|Pick colour|Desktop background)")).Select(e => (e, teal))
                .Concat(BuildCapturePage().Where(e => e.run != null && Regex.IsMatch(e.Label, @"^(Screenshot: window|Record full screen|Record area → GIF|Open (screenshots|recordings) folder|Show the newest)")).Select(e => (e, red)))
                .Concat((pages.TryGetValue("Windows", out List<MenuEntry>? windows) ? windows : new List<MenuEntry>()).Where(e => e.run != null && e.command != "back").Select(e => (e, blue)))
                .Concat(fullMainEntries.Where(e => e.targetPage is "Guide" or "Learn" or "About" or "Tools").Select(e => (e, slate)));

        foreach ((MenuEntry entry, Color tint) in rows)
        {
            string name = entry.Label.Replace("...", "");

            if (name.Length > 0 && entry.Label != "Back" && taken.Add(name))
                yield return RowTool(entry, Id(entry), tint);
        }
    }

    // What the small menu's search finds for the words typed, as app menu entries.
    private List<AppTool> AppMenuSearch(string query)
    {
        Color accent = Color.FromArgb(134, 108, 214), slate = Color.FromArgb(104, 114, 138);
        List<MenuEntry> rows = HomeSearch(query);

        // The small menu shows a few functions; there is room for more here.
        if (query.Length >= 2 && !query.StartsWith('>'))
            rows.AddRange(FunctionMatches(query, 30));

        // Answers to what was typed come before the tools and apps whose names match.
        bool Answer(MenuEntry e) => query.StartsWith('>') || e.Label.StartsWith("= ") || e.Label.StartsWith("UtilTube: search") ||
            e.Label.StartsWith("Save this video") || e.Label.StartsWith("Download this link") || e.Label == "Open " + query ||
            (UnitConverter.TryConvert(query, out string converted) && e.Label == converted);

        List<AppTool> found = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (MenuEntry row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Label) || (row.run == null && row.targetPage == null && row.command == null) ||
                row.Label.StartsWith("UtilMaster3000", StringComparison.Ordinal) || !seen.Add(row.Label.Replace("...", "")))
            {
                continue;
            }

            bool first = Answer(row);
            found.Add(RowTool(row, "found:" + found.Count, first ? accent : slate, first));
        }

        return found;
    }
}
