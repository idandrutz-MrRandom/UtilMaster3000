using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UtilMaster3000.Ui;

namespace UtilMaster3000;

// ======================================================
// DESKTOP GROUPS  (Tools > Desktop groups)
// Folders of apps on the desktop, as a phone has them: a tile with a small preview, one click opens a rounded panel with
// everything in it. The tiles belong to the desktop (behind every window, still there after "show desktop") and are moved
// by dragging. Files can be dropped on a tile or on the open panel, also into an administrator copy of the app.
//   groups = new DesktopGroups(settings.DesktopGroups, SaveSettings, path => OpenTarget(path));   groups.Apply();
// ======================================================

internal sealed class DesktopGroups : IDisposable
{
    private readonly DesktopGroupSettings look;
    private readonly Action save;
    private readonly Action<string> open;
    private readonly List<GroupTile> tiles = new();
    private GroupPanel? panel;
    private System.Windows.Forms.Timer? watch;

    // (tests point these at scratch folders and a made-up grid)
    internal static Func<DesktopGrid?> ReadGrid = DesktopGrid.Read;
    internal static Func<Rectangle, Bitmap?> DesktopShot = DesktopGrid.Picture;
    internal static Func<bool> Deselect = DesktopGrid.Deselect;
    internal static Func<IReadOnlyList<(string, Point)>, HashSet<string>> PutIcons = DesktopGrid.Put;
    internal static Func<List<(string Name, string Path)>> Selected = DesktopSelection.Read;
    internal static Action<int> HoldStill = _ => { };     // a moving background is frozen while the desktop is photographed
    internal static int FlightMs = 280;
    internal static string Kept = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "UtilMaster3000", "Desktop groups");
    internal static string[] Desktops =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
    };

    public DesktopGroups(DesktopGroupSettings look, Action save, Action<string> open)
    {
        this.look = look;
        this.save = save;
        this.open = open;
    }

    /// <summary>Told when a group was made, renamed or removed from the desktop (a menu page may show them).</summary>
    public event Action? Changed;

    private static Color Own(string hex, Color otherwise)
    {
        try
        {
            return hex.Length > 0 ? ColorTranslator.FromHtml(hex) : otherwise;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return otherwise;
        }
    }

    /// <summary>The look was changed: the tiles and an opened group take it.</summary>
    public void Restyle()
    {
        Apply();
        panel?.Fill();
    }

    /// <summary>Asked for from a group's own menu: the program opens the look window.</summary>
    public event Action? LookWanted;

    /// <summary>Puts the tiles on the desktop as the settings say now.</summary>
    public void Apply()
    {
        int wanted = look.On ? look.Groups.Count : 0;

        while (tiles.Count > wanted)
        {
            tiles[^1].Close();
            tiles[^1].Dispose();
            tiles.RemoveAt(tiles.Count - 1);
        }

        while (tiles.Count < wanted)
            tiles.Add(new GroupTile(this));

        bool moved = false;

        DesktopGrid? grid = wanted > 0 ? ReadGrid() : null;

        // Shortcuts put in a group before they were taken off the desktop go now.
        foreach (DesktopGroup group in look.Groups)
            moved |= look.On && TuckAway(group, grid);

        for (int i = 0; i < tiles.Count; i++)
            moved |= Settle(look.Groups[i], grid, i);

        for (int i = 0; i < tiles.Count; i++)
            tiles[i].Show_(look.Groups[i], grid);

        if (moved)
            save();

        // An icon that Windows puts under a tile (a new download, a re-arrange) moves the tile aside.
        if (wanted > 0 && watch == null)
        {
            watch = new System.Windows.Forms.Timer { Interval = 3000 };
            watch.Tick += (_, _) => MakeRoom();
            watch.Start();
        }
        else if (wanted == 0)
        {
            watch?.Dispose();
            watch = null;
        }

        if (wanted > 0 && drags == null)
        {
            drags = new System.Windows.Forms.Timer { Interval = 40 };
            drags.Tick += (_, _) => WatchDrag();
            drags.Start();
        }
        else if (wanted == 0)
        {
            drags?.Dispose();
            drags = null;
        }
    }

    // ---------------------------------------------------------------- icons dragged from the desktop onto a tile
    // Windows' own drop on a tile does not reach an administrator copy of the app on every computer, so the drag is also seen
    // for what it is: pressed on a desktop icon, let go over a tile. (Both may happen: a thing is never added twice.)

    private System.Windows.Forms.Timer? drags;
    private GroupTile? lit;
    private Point pressedAt;
    private bool pressed, fromDesktop;

    private void WatchDrag()
    {
        bool down = Held(SystemInformation.MouseButtonsSwapped ? Keys.RButton : Keys.LButton);

        if (down && !pressed)
        {
            pressed = true;
            pressedAt = Cursor.Position;
            fromDesktop = OnIcons(pressedAt);
            return;
        }

        if (!pressed || !fromDesktop || Held(Keys.Escape))
        {
            pressed = down;
            fromDesktop = false;
            Light(null);
            return;
        }

        Point now = Cursor.Position;
        Size slack = SystemInformation.DragSize;
        GroupTile? tile = Math.Abs(now.X - pressedAt.X) > slack.Width || Math.Abs(now.Y - pressedAt.Y) > slack.Height ? TileUnder(now) : null;

        Light(down ? tile : null);
        pressed = down;

        if (!down && tile != null && tiles.IndexOf(tile) is int number && number >= 0 && number < look.Groups.Count)
            DroppedIcons(look.Groups[number], pressedAt);
    }

    private void DroppedIcons(DesktopGroup group, Point started)
    {
        // (a moment for Windows' own drop, which may have taken them in already)
        After(200, () =>
        {
            string? grabbed = ReadGrid()?.Icons.Where(i => i.Place.Contains(started)).Select(i => i.Path).FirstOrDefault();

            // (none: it was a selection box drawn from an empty spot, or the icons are in the group by now)
            if (grabbed == null || !look.Groups.Contains(group))
                return;

            List<string> paths = Selected().Select(s => s.Path).ToList();

            if (!paths.Contains(grabbed, StringComparer.OrdinalIgnoreCase))
                paths = new() { grabbed };

            Add(group, paths.Where(OnDesktop).Select(ForPath).ToList());
        });
    }

    private GroupTile? TileUnder(Point screen)
    {
        IntPtr window = WindowFromPoint(screen);
        return tiles.FirstOrDefault(t => t.IsHandleCreated && t.Handle == window);
    }

    private void Light(GroupTile? tile)
    {
        if (tile == lit)
            return;

        lit?.Light(false);
        tile?.Light(true);
        lit = tile;
    }

    // Whether this place of the screen is the desktop's own list of icons.
    private static bool OnIcons(Point screen)
    {
        IntPtr window = WindowFromPoint(screen);
        return ClassOf(window) == "SysListView32" && ClassOf(GetParent(window)) == "SHELLDLL_DefView" && ClassOf(GetParent(GetParent(window))) is "Progman" or "WorkerW";
    }

    private static string ClassOf(IntPtr window)
    {
        System.Text.StringBuilder name = new(64);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    private static bool Held(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;

    private int Span => look.Large ? 2 : 1;

    private Size TileSize(DesktopGrid? grid)
    {
        if (grid != null)
            return new Size(grid.Cell.Width * Span, grid.Cell.Height * Span);

        return new Size(MenuSkin.Scale(76) * Span, MenuSkin.Scale(100) * Span);
    }

    // Puts a group on a free place of the grid, as near as can be to where it is; the groups before it keep theirs.
    private bool Settle(DesktopGroup group, DesktopGrid? grid, int index)
    {
        if (grid == null)
            return false;

        Size size = TileSize(grid);
        List<Rectangle> others = look.Groups.Take(index).Select(g => new Rectangle(new Point(g.X, g.Y), size)).ToList();
        Rectangle area = Screen.FromPoint(new Point(group.X + size.Width / 2, group.Y + size.Height / 2)).WorkingArea;
        Point at = grid.Free(new Point(group.X, group.Y), Span, area, others);

        if (at.X == group.X && at.Y == group.Y)
            return false;

        (group.X, group.Y) = (at.X, at.Y);
        return true;
    }

    private void MakeRoom()
    {
        if (tiles.Count == 0 || tiles.Any(t => t.Held) || ReadGrid() is not { } grid)
            return;

        bool moved = false;

        for (int i = 0; i < tiles.Count; i++)
        {
            if (Settle(look.Groups[i], grid, i))
            {
                moved = true;
                tiles[i].Show_(look.Groups[i], grid);
            }
        }

        if (moved)
            save();
    }

    // ---- shortcuts leave the desktop while they are in a group, and come back from it ----

    // Anything lying on a desktop: a shortcut, a file or a folder (not what only Windows shows there, like the Recycle Bin).
    private static bool OnDesktop(string path) =>
        path.Length > 0 && !path.StartsWith("::", StringComparison.Ordinal) &&
        !Path.GetFileName(path).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) &&
        Desktops.Any(d => d.Length > 0 && string.Equals(Path.GetDirectoryName(path), d.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

    private static bool There(string path) => File.Exists(path) || Directory.Exists(path);

    // (a folder moves whole)
    private static void Move(string from, string to)
    {
        if (Directory.Exists(from))
            Directory.Move(from, to);
        else
            File.Move(from, to);
    }

    // Moved, never copied or deleted: they wait in the groups folder under Documents and come back when taken out.
    private static bool TuckAway(DesktopGroup group, DesktopGrid? grid)
    {
        bool moved = false;

        foreach (GroupItem item in group.Items)
        {
            if (item.From.Length > 0 || !OnDesktop(item.Path) || !There(item.Path))
                continue;

            try
            {
                string folder = Path.Combine(Kept, group.Id);
                Directory.CreateDirectory(folder);
                string to = Free(Path.Combine(folder, Path.GetFileName(item.Path)));
                // Where it was, to put it back there one day.
                foreach ((string path, Rectangle place) in grid?.Icons ?? Array.Empty<(string, Rectangle)>())
                {
                    if (path.Equals(item.Path, StringComparison.OrdinalIgnoreCase))
                        (item.Placed, item.AtX, item.AtY) = (true, place.X, place.Y);
                }

                bool folderItem = Directory.Exists(item.Path);
                Move(item.Path, to);
                Tell(folderItem ? 0x00000010 /* folder gone */ : 0x00000004 /* gone */, item.Path);
                item.From = item.Path;
                item.Path = to;
                moved = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // It stays on the desktop (one for all users needs administrator rights); the group still opens it.
            }
        }

        return moved;
    }

    private static void PutBack(GroupItem item)
    {
        if (item.From.Length == 0 || !There(item.Path))
            return;

        try
        {
            string to = Free(item.From);
            Move(item.Path, to);
            Tell(Directory.Exists(to) ? 0x00000008 /* folder there */ : 0x00000002 /* there */, to);
            (item.Path, item.From) = (to, "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It stays in the groups folder under Documents.
        }
    }

    // One that never was on the desktop (added from the app list, or a file from elsewhere) gets a shortcut made for it,
    // waiting in the groups folder like the others, so that it can come out too.
    private static void MakeShortcut(DesktopGroup group, GroupItem item)
    {
        const string store = "shell:AppsFolder\\";

        if (item.From.Length > 0 || item.Path.Length == 0 || OnDesktop(item.Path) && There(item.Path))
            return;

        try
        {
            string folder = Path.Combine(Kept, group.Id);
            string made = Free(Path.Combine(folder, string.Join("_", item.Name.Split(Path.GetInvalidFileNameChars())) + ".lnk"));
            string type = Path.GetExtension(item.Path).ToLowerInvariant();

            Directory.CreateDirectory(folder);

            if (item.Path.StartsWith(store, StringComparison.OrdinalIgnoreCase))
                made = ShortcutMaker.Create(new AppEntry(item.Name, item.Path[store.Length..], true), folder);
            else if (type is ".lnk" or ".url" && File.Exists(item.Path))
            {
                made = Free(Path.Combine(folder, Path.GetFileName(item.Path)));
                File.Copy(item.Path, made);
            }
            else if (There(item.Path))
                ShortcutMaker.MakeLink(made, item.Path, "", type == ".exe" ? item.Path + ",0" : "");
            else
                return;

            (item.From, item.Path, item.Placed) = (Path.Combine(Desktops[0], Path.GetFileName(made)), made, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or COMException)
        {
            // No shortcut then; it only leaves the group.
        }
    }

    // Explorer is told at once, so the desktop changes together instead of one icon after another when it notices.
    private static void Tell(int what, string path) => SHChangeNotify(what, 0x0005 | 0x1000 /* a path, now */, path, IntPtr.Zero);

    // A thing's icon at the size of the desktop's, once it is known (a plain square until then).
    private static Image Picture(string path) =>
        IconCache.TryGet(IconCache.LargeKey(path, 96), out Bitmap? ready) && ready != null ? ready : Plain;

    private static readonly Bitmap Plain = MakePlain();

    private static Bitmap MakePlain()
    {
        Bitmap square = new(48, 48);
        using Graphics g = Graphics.FromImage(square);
        g.Clear(Color.FromArgb(120, 200, 200, 200));
        return square;
    }

    // Asks for the icons and goes on when they are all there, or after a moment.
    private static void WithPictures(IReadOnlyList<string> paths, Action go)
    {
        foreach (string path in paths)
        {
            if (!IconCache.TryGet(IconCache.LargeKey(path, 96), out _))
                IconCache.Request(IconCache.LargeKey(path, 96), _ => { });
        }

        int waited = 0;
        System.Windows.Forms.Timer wait = new() { Interval = 20 };
        wait.Tick += (_, _) =>
        {
            if ((waited += 20) < 600 && !paths.All(p => IconCache.TryGet(IconCache.LargeKey(p, 96), out _)))
                return;

            wait.Dispose();
            go();
        };
        wait.Start();
    }

    // Where the picture of an icon is within its place of the grid.
    private static Rectangle PictureIn(Point place, DesktopGrid? grid)
    {
        int icon = grid?.IconSize ?? 48, wide = grid?.Cell.Width ?? 76;
        return new Rectangle(place.X + (wide - icon) / 2, place.Y + 2, icon, icon);
    }

    // The little spot of the tile's preview where the n-th thing is drawn.
    private Rectangle SpotIn(DesktopGroup group, int n, DesktopGrid? grid)
    {
        Size size = TileSize(grid);
        int side = Math.Min(size.Width - 4, (grid?.IconSize ?? 48) + 10), at = Math.Min(n, 8), small = Math.Max(4, side / 5);

        return new Rectangle(group.X + (size.Width - side) / 2 + side / 7 + at % 3 * (small + side / 20), group.Y + 2 + side / 7 + at / 3 * (small + side / 20), small, small);
    }

    /// <summary>The group is taken apart: everything in it comes back to the desktop, where it was.</summary>
    public void Ungroup(DesktopGroup group) => Ungroup(group, null);

    private void Ungroup(DesktopGroup group, Point? near)
    {
        panel?.Close();

        DesktopGrid? grid = ReadGrid();

        if (!look.Groups.Contains(group))
            return;

        // Everything in it goes to the desktop: what was never there gets a shortcut.
        foreach (GroupItem item in group.Items)
            MakeShortcut(group, item);

        List<GroupItem> back = group.Items.Where(i => i.From.Length > 0).ToList();
        List<Rectangle> starts = back.Select((_, i) => SpotIn(group, i, grid)).ToList();
        Point tile = new(group.X, group.Y);

        HoldStill(8000);

        // (a moment for the menu to be off the screen before it is photographed)
        After(150, () =>
        {
            Rectangle area = Screen.FromPoint(tile).WorkingArea;
            IconFlight.Stage? stage = grid != null && back.Count > 0 ? IconFlight.Stage.Open(area) : null;

            look.Groups.Remove(group);
            Apply();        // (under the still picture: it is shown going as its icons fly out)
            save();
            Land(back, starts, grid, near, tile, stage);
            Changed?.Invoke();
        });
    }

    private static void After(int milliseconds, Action run)
    {
        System.Windows.Forms.Timer wait = new() { Interval = milliseconds };
        wait.Tick += (_, _) =>
        {
            wait.Dispose();
            run();
        };
        wait.Start();
    }

    /// <summary>
    /// Brings shortcuts back to the desktop, where each was (or a free place by "near"). The stage holds the screen while
    /// Explorer shows and places them underneath; copies cut from what really appeared then fly out of the tile to exactly
    /// those places.
    /// </summary>
    private void Land(IReadOnlyList<GroupItem> back, IReadOnlyList<Rectangle> starts, DesktopGrid? grid, Point? near, Point from, IconFlight.Stage? stage)
    {
        List<Point?> goals = new();
        List<Image> pictures = back.Select(i => Picture(i.Path)).ToList();     // (their files are about to move)
        Rectangle area = Screen.FromPoint(from).WorkingArea;

        if (grid != null)
        {
            Size span = TileSize(grid);
            List<Rectangle> taken = look.Groups.Select(g => new Rectangle(new Point(g.X, g.Y), span)).ToList();

            foreach (GroupItem item in back)
            {
                Point wanted = near ?? (item.Placed ? new Point(item.AtX, item.AtY) : from);
                Point place = grid.Free(wanted, 1, Screen.FromPoint(wanted).WorkingArea, taken);
                taken.Add(new Rectangle(place, grid.Cell));
                goals.Add(place);
            }
        }

        if (stage != null)
            HoldStill(8000);

        // The desktop without them (and without the tile, which has just gone): what the copies are cut against.
        After(stage == null ? 1 : 60, () =>
        {
            Bitmap? without = null;

            if (stage != null)
            {
                Deselect();
                without = DesktopShot(area);
            }

            List<(string, Point)> places = new();

            for (int i = 0; i < back.Count; i++)
            {
                PutBack(back[i]);

                // (one that could not be moved stays safe in the groups folder)
                if (back[i].From.Length == 0 && i < goals.Count && goals[i] is Point goal)
                    places.Add((back[i].Path, goal));
            }

            save();
            List<(string, Point)> left = places.ToList();
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            System.Windows.Forms.Timer wait = new() { Interval = 40 };
            wait.Tick += (_, _) =>
            {
                if (left.Count > 0)
                {
                    HashSet<string> done = PutIcons(left);
                    left.RemoveAll(p => done.Contains(p.Item1));

                    // (a desktop that arranges by itself takes no places: it is enough that the icon is there)
                    if (left.Count > 0 && clock.ElapsedMilliseconds > 700 && ReadGrid() is { } now)
                        left.RemoveAll(p => now.Icons.Any(i => i.Path.Equals(p.Item1, StringComparison.OrdinalIgnoreCase)));
                }

                if (left.Count > 0 && clock.ElapsedMilliseconds < 5000)
                    return;

                wait.Dispose();

                if (stage == null || grid == null)
                    return;

                // (a moment for Explorer to have painted them)
                After(120, () =>
                {
                    Deselect();
                    Bitmap? with = DesktopShot(area);
                    DesktopGrid? final = ReadGrid();
                    List<(Bitmap, Rectangle, Rectangle)> flights = new();

                    for (int i = 0; i < back.Count && i < goals.Count; i++)
                    {
                        // Where it really is now (Explorer may have chosen otherwise).
                        Rectangle place = final?.Icons.Where(x => x.Path.Equals(back[i].Path, StringComparison.OrdinalIgnoreCase))
                            .Select(x => (Rectangle?)x.Place).FirstOrDefault() ?? new Rectangle(goals[i]!.Value, grid.Cell);
                        (Bitmap copy, Rectangle to) = CopyOf(pictures[i], place, grid, area, with, without);
                        flights.Add((copy, Into(starts[i], to.Size), to));
                    }

                    with?.Dispose();

                    // (the desktop without them, so the tile goes as its icons come out of it)
                    Bitmap shown = without ?? new Bitmap(stage.First ?? new Bitmap(area.Width, area.Height));
                    AddTiles(shown, area);        // (the desktop alone does not have them: they would blink away)
                    stage.Show(shown);
                    stage.Fly(flights, FlightMs, false, true, () => After(90, stage.Dispose));
                });
            };
            wait.Start();
        });
    }

    /// <summary>Takes apart the group under this place of the screen; false when there is none.</summary>
    public bool UngroupAt(Point screen)
    {
        for (int i = 0; i < tiles.Count; i++)
        {
            if (tiles[i].Visible && tiles[i].Bounds.Contains(screen))
            {
                Ungroup(look.Groups[i]);
                return true;
            }
        }

        return false;
    }

    // A name that is not taken yet: "Game.lnk", then "Game (2).lnk".
    private static string Free(string path)
    {
        bool whole = Directory.Exists(path);
        string folder = Path.GetDirectoryName(path)!, name = whole ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path), type = whole ? "" : Path.GetExtension(path);

        for (int n = 2; There(path); n++)
            path = Path.Combine(folder, $"{name} ({n}){type}");

        return path;
    }

    private void Keep()
    {
        save();
        Apply();
        Changed?.Invoke();
    }

    /// <summary>A new, empty group on a free place of the main screen.</summary>
    public DesktopGroup New(string name)
    {
        // The top right corner; settling finds the nearest free place from there.
        Rectangle area = Screen.PrimaryScreen!.WorkingArea;
        Point place = new(area.Right - TileSize(null).Width, area.Top);

        DesktopGroup group = new() { Name = name, X = place.X, Y = place.Y };
        look.Groups.Add(group);
        look.On = true;
        Keep();

        return group;
    }

    /// <summary>A group of these, put near a place on the screen, after asking what to call it (Cancel: nothing happens).</summary>
    public void NewFrom(IReadOnlyList<GroupItem> items, Point near)
    {
        using AppNameWindow window = new("Group", "New group", "Name");
        window.StartPosition = FormStartPosition.CenterScreen;
        window.Shown += (_, _) => TakeKeyboard(window.Handle);      // (asked for from the desktop, so type at once)

        if (window.ShowDialog() != DialogResult.OK || window.Value.Length == 0)
            return;

        // The group takes the place of the first of the icons it was made from, as on a phone.
        DesktopGrid? grid = ReadGrid();
        List<Rectangle> places = grid?.Icons.Where(i => items.Any(x => x.Path.Equals(i.Path, StringComparison.OrdinalIgnoreCase))).Select(i => i.Place).ToList() ?? new();
        Point at = places.Count > 0 ? places.OrderBy(p => p.X).ThenBy(p => p.Y).First().Location
            : new Point(near.X - TileSize(grid).Width / 2, near.Y - TileSize(grid).Height / 2);

        // Made with its things in it, so their places are free when it looks for its own.
        DesktopGroup group = new() { Name = window.Value, X = at.X, Y = at.Y };
        group.Items.AddRange(items);
        look.On = true;

        List<(int N, string Path, Rectangle Place)> shown = new();

        for (int i = 0; i < items.Count; i++)
        {
            foreach ((string path, Rectangle place) in grid?.Icons ?? Array.Empty<(string, Rectangle)>())
            {
                if (path.Equals(items[i].Path, StringComparison.OrdinalIgnoreCase) && OnDesktop(path))
                    shown.Add((i, path, place));
            }
        }

        WithPictures(shown.Select(s => s.Path).ToList(), () =>
        {
            HoldStill(6000);
            // The screen is held as it is while the icons are taken away under it; their copies are then cut from the
            // difference, so each is the icon itself, name and arrow and all.
            Rectangle area = Screen.FromPoint(at).WorkingArea;
            // (not selected any more: the boxes round selected icons are not part of them)
            if (shown.Count > 0)
                Deselect();

            After(60, () =>
            {
                Bitmap? with = shown.Count > 0 ? DesktopShot(area) : null;
                IconFlight.Stage? stage = shown.Count > 0 ? IconFlight.Stage.Open(area) : null;
                TuckAway(group, grid);

                WhenGone(shown.Select(s => s.Path).ToList(), () => After(60, () =>
                {
                    Bitmap? without = shown.Count > 0 ? DesktopShot(area) : null;
                    List<(Bitmap, Rectangle, Rectangle)> flights = new();

                    foreach (var one in shown)
                    {
                        (Bitmap copy, Rectangle from) = CopyOf(Picture(one.Path), one.Place, grid, area, with, without);
                        flights.Add((copy, from, Into(SpotIn(group, one.N, grid), from.Size)));
                    }

                    with?.Dispose();
                    without?.Dispose();
                    look.Groups.Add(group);
                    Keep();
                    stage?.Fly(flights, FlightMs, true, false, () => stage.Dispose());
                }));
            });
        });
    }

    private void AddTiles(Bitmap onto, Rectangle area)
    {
        using Graphics g = Graphics.FromImage(onto);

        foreach (GroupTile tile in tiles.Where(t => t.Visible))
        {
            using Bitmap face = tile.Face();
            g.DrawImage(face, tile.Left - area.X, tile.Top - area.Y, face.Width, face.Height);
        }
    }

    // The icon at a place of the desktop as a picture: cut from the screen with and without it, else drawn from its icon.
    private static (Bitmap Copy, Rectangle At) CopyOf(Image otherwise, Rectangle place, DesktopGrid? grid, Rectangle area, Bitmap? with, Bitmap? without)
    {
        // (a little wider than the grid's place: a long name and its shadow reach past it)
        Rectangle around = Rectangle.Intersect(Rectangle.Inflate(place, 3, 2), area);

        if (with != null && without != null && IconFlight.Cut(with, without, new Rectangle(around.X - area.X, around.Y - area.Y, around.Width, around.Height)) is { } cut)
            return (cut, around);

        return (new Bitmap(otherwise), PictureIn(place.Location, grid));
    }

    // A rectangle of this shape fitted into a little spot.
    private static Rectangle Into(Rectangle spot, Size shape)
    {
        float scale = Math.Min(spot.Width * 1.5f / shape.Width, spot.Height * 1.5f / shape.Height);
        int w = Math.Max(1, (int)(shape.Width * scale)), h = Math.Max(1, (int)(shape.Height * scale));

        return new Rectangle(spot.X + (spot.Width - w) / 2, spot.Y + (spot.Height - h) / 2, w, h);
    }

    // Runs the next step as soon as the desktop no longer has these (or after a moment in any case).
    private static void WhenGone(IReadOnlyList<string> paths, Action next)
    {
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        System.Windows.Forms.Timer wait = new() { Interval = 25 };
        wait.Tick += (_, _) =>
        {
            if (clock.ElapsedMilliseconds < 700 && ReadGrid() is { } now &&
                now.Icons.Any(i => paths.Contains(i.Path, StringComparer.OrdinalIgnoreCase)))
            {
                return;
            }

            wait.Dispose();
            // (Explorer has let go of them; a frame for it to paint that)
            Later(next);
        };
        wait.Start();
    }

    /// <summary>Asks for the icons ahead of time, so nothing waits for them when they are needed.</summary>
    public static void Preload(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            if (!IconCache.TryGet(IconCache.LargeKey(path, 96), out _))
                IconCache.Request(IconCache.LargeKey(path, 96), _ => { });
        }
    }

    // The window in front may be another program's: join it for a moment, which is allowed to hand the keyboard over.
    private static void TakeKeyboard(IntPtr window)
    {
        uint other = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _), mine = Native.GetCurrentThreadId();
        bool joined = other != 0 && other != mine && Native.AttachThreadInput(mine, other, true);

        try
        {
            Native.SetForegroundWindow(window);
        }
        finally
        {
            if (joined)
                Native.AttachThreadInput(mine, other, false);
        }
    }

    public void Rename(DesktopGroup group)
    {
        using AppNameWindow window = new(group.Name, "Rename the group", "Name");

        if (window.ShowDialog() != DialogResult.OK || window.Value.Length == 0)
            return;

        group.Name = window.Value;
        Keep();
        panel?.Fill();
    }

    /// <summary>Adds programs, files or folders (one already in the group is not added twice).</summary>
    public void Add(DesktopGroup group, IEnumerable<GroupItem> items)
    {
        foreach (GroupItem item in items)
        {
            if (item.Path.Length > 0 && !group.Items.Any(i => i.Path.Equals(item.Path, StringComparison.OrdinalIgnoreCase) ||
                                                              i.From.Equals(item.Path, StringComparison.OrdinalIgnoreCase)))
                group.Items.Add(item);
        }

        TuckAway(group, ReadGrid());
        Keep();
        panel?.Fill();
    }

    public static GroupItem ForPath(string path) => new()
    {
        Name = Path.GetFileNameWithoutExtension(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path,
        Path = path
    };

    public void Remove(DesktopGroup group, GroupItem item) => TakeOut(group, item, null);

    // Dragged out of the open folder. Only that icon and its own tile are touched: the carried picture stays where it was
    // let go and settles into its place as the real icon arrives under it.
    private void Dragged(DesktopGroup group, GroupItem item, Point drop, IconFlight? carried, DesktopGrid? grid)
    {
        DesktopGroup? other = GroupAt(drop);

        if (other != null && other != group)
        {
            other.Items.Add(item);
            carried?.Dispose();
            Redraw(other, grid);
        }
        else
        {
            Size cell = grid?.Cell ?? new Size(76, 100);
            Home(group, item, new Point(drop.X - cell.Width / 2, drop.Y - cell.Height / 3), carried, grid);
        }

        if (group.Items.Count == 1)
            Dissolve(group, grid);
        else
            Redraw(group, grid);

        save();
        Changed?.Invoke();
    }

    private void Redraw(DesktopGroup group, DesktopGrid? grid)
    {
        int number = look.Groups.IndexOf(group);

        if (number >= 0 && number < tiles.Count)
            tiles[number].Show_(group, grid);
    }

    // As on a phone, one thing alone is no folder: it takes the folder's place.
    private void Dissolve(DesktopGroup group, DesktopGrid? grid)
    {
        int number = look.Groups.IndexOf(group);

        if (number < 0)
            return;

        GroupItem last = group.Items[0];
        Rectangle spot = SpotIn(group, 0, grid);
        IconFlight carried = IconFlight.Carry(Picture(last.Path), grid?.IconSize ?? 48);
        carried.To(new Point(spot.X + spot.Width / 2, spot.Y + spot.Height / 2));
        look.Groups.RemoveAt(number);

        if (number < tiles.Count)
        {
            tiles[number].Close();
            tiles[number].Dispose();
            tiles.RemoveAt(number);
        }

        Home(group, last, new Point(group.X, group.Y), carried, grid);

        if (look.Groups.Count == 0)
            Apply();        // (nothing left to watch)
    }

    // Puts one thing back on the desktop, at the free place nearest to "near", under the picture being carried there.
    private void Home(DesktopGroup group, GroupItem item, Point near, IconFlight? carried, DesktopGrid? grid)
    {
        MakeShortcut(group, item);
        Point? goal = null;

        if (item.From.Length > 0)
        {
            if (grid != null)
            {
                Size span = TileSize(grid);
                goal = grid.Free(near, 1, Screen.FromPoint(near).WorkingArea, look.Groups.Select(g => new Rectangle(new Point(g.X, g.Y), span)).ToList());
            }

            PutBack(item);
        }

        // (one that could not be moved stays safe in the groups folder)
        if (item.From.Length > 0)
        {
            carried?.Dispose();
            return;
        }

        if (goal is Point place)
            carried?.Glide(PictureIn(place, grid), 140);

        string path = item.Path;
        bool placed = goal == null;
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        System.Windows.Forms.Timer wait = new() { Interval = 10 };

        void Look()
        {
            // (asked at once and often, so Explorer's own first choice of place is hardly seen)
            placed = placed || PutIcons(new[] { (path, goal!.Value) }).Contains(path) || clock.ElapsedMilliseconds > 700;

            if (!placed || carried is { Moving: true } && clock.ElapsedMilliseconds < 1500)
                return;

            wait.Dispose();

            if (carried != null)
                After(90, carried.Dispose);        // (a moment for Explorer to have painted it)
        }

        wait.Tick += (_, _) => Look();
        wait.Start();
        Look();
    }

    /// <summary>One thing leaves a group: to where it was, or to a place it was dragged to (another group takes it in).</summary>
    public void TakeOut(DesktopGroup group, GroupItem item, Point? to, IconFlight? carried = null)
    {
        DesktopGrid? grid = ReadGrid();
        int number = group.Items.IndexOf(item);

        if (number < 0)
            return;

        Rectangle spot = SpotIn(group, number, grid);
        group.Items.RemoveAt(number);

        if (to is Point drop)
        {
            Dragged(group, item, drop, carried, grid);
            return;
        }

        // "Remove" puts back only what had been on the desktop: it glides out of the tile to where it was.
        if (item.From.Length > 0)
        {
            IconFlight glide = IconFlight.Carry(Picture(item.Path), grid?.IconSize ?? 48);
            glide.To(new Point(spot.X + spot.Width / 2, spot.Y + spot.Height / 2));
            Home(group, item, item.Placed ? new Point(item.AtX, item.AtY) : new Point(group.X, group.Y), glide, grid);
        }

        if (group.Items.Count == 1)
        {
            panel?.Close();
            Dissolve(group, grid);
        }
        else
        {
            Redraw(group, grid);
            panel?.Fill();
        }

        save();
        Changed?.Invoke();
    }

    private DesktopGroup? GroupAt(Point screen)
    {
        for (int i = 0; i < tiles.Count && i < look.Groups.Count; i++)
        {
            if (tiles[i].Visible && tiles[i].Bounds.Contains(screen))
                return look.Groups[i];
        }

        return null;
    }

    public void AddApps(DesktopGroup group)
    {
        using AddAppsWindow window = new(AppIndex.All);

        if (window.ShowDialog() == DialogResult.OK)
        {
            Add(group, window.Chosen.Select(a => new GroupItem { Name = a.Name, Path = a.IsStoreApp ? "shell:AppsFolder\\" + a.Target : a.Target }));
        }
    }

    public void AddFiles(DesktopGroup group)
    {
        using OpenFileDialog dialog = new() { Title = "Add to " + group.Name, Multiselect = true, DereferenceLinks = false, Filter = "Everything|*.*" };

        if (dialog.ShowDialog() == DialogResult.OK)
            Add(group, dialog.FileNames.Select(ForPath));
    }

    public void AddFolder(DesktopGroup group)
    {
        using FolderBrowserDialog dialog = new() { Description = "A folder to put in " + group.Name };

        if (dialog.ShowDialog() == DialogResult.OK)
            Add(group, new[] { ForPath(dialog.SelectedPath) });
    }

    /// <summary>The group's folder, growing out of its tile to the middle of that screen.</summary>
    public void Open(DesktopGroup group)
    {
        panel?.Close();

        int number = look.Groups.IndexOf(group);
        Rectangle from = number >= 0 && number < tiles.Count ? tiles[number].Bounds : new Rectangle(Cursor.Position, new Size(40, 40));
        GroupPanel opened = new(this, group, Screen.FromPoint(from.Location), from);
        panel = opened;
        opened.Closed += () =>
        {
            if (panel == opened)
                panel = null;
        };
        opened.Show();
    }

    public void Dispose()
    {
        panel?.Close();
        watch?.Dispose();
        watch = null;
        drags?.Dispose();
        drags = null;
        lit = null;

        foreach (GroupTile tile in tiles)
            tile.Dispose();

        tiles.Clear();
    }

    private void ShowMenu(DesktopGroup group, Point at)
    {
        ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = MenuSkin.Back, ForeColor = MenuSkin.Strong, Font = MenuSkin.Font(9f) };

        // (the dialog opens after the menu is gone)
        void Row(string text, Action run) => menu.Items.Add(text, null, (_, _) => Later(run));

        Row("Open", () => Open(group));
        menu.Items.Add(new ToolStripSeparator());
        Row("Add apps...", () => AddApps(group));
        Row("Add files...", () => AddFiles(group));
        Row("Add a folder...", () => AddFolder(group));
        menu.Items.Add(new ToolStripSeparator());
        Row("Rename...", () => Rename(group));
        Row("Group look...", () => LookWanted?.Invoke());
        Row("New group", () => AddApps(New("Group")));
        Row("Ungroup (icons back on the desktop)", () => Ungroup(group));

        menu.Closed += (_, _) => Later(menu.Dispose);
        menu.Show(at);
    }

    // After what is running now has finished (a menu closing, a click being handled).
    private static void Later(Action run)
    {
        System.Windows.Forms.Timer wait = new() { Interval = 30 };
        wait.Tick += (_, _) =>
        {
            wait.Dispose();
            run();
        };
        wait.Start();
    }

    // The big icon of one thing in a group; asked for when not there yet, and "arrived" runs on the window's thread.
    private static Image? Icon(string path, Control window, Action arrived)
    {
        string key = IconCache.LargeKey(path, 96);

        if (IconCache.TryGet(key, out Bitmap? ready))
            return ready;

        IconCache.Request(key, bitmap =>
        {
            if (bitmap == null || window.IsDisposed || !window.IsHandleCreated)
                return;

            try
            {
                window.BeginInvoke(arrived);
            }
            catch (InvalidOperationException)
            {
                // Closed meanwhile.
            }
        });

        return null;
    }

    // ---------------------------------------------------------------- the tile on the desktop

    private sealed class GroupTile : Form
    {
        private readonly DesktopGroups owner;
        private DesktopGroup group = new();
        private Point pressedAt, startedAt;
        private bool pressed, dragged, hot;
        private int iconSide = 48;     // the size of the desktop's icons

        /// <summary>The mouse has hold of it.</summary>
        public bool Held => pressed;

        public GroupTile(DesktopGroups owner)
        {
            this.owner = owner;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "UtilMaster3000 group";
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x00080000 | 0x00000080 | 0x08000000 | 0x00000010;      // layered, not in Alt+Tab, never activated, takes files
                return p;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            // Owned by the desktop: it stays with it ("show desktop" included) and below ordinary windows.
            IntPtr desktop = FindWindow("Progman", null);

            if (desktop != IntPtr.Zero)
                _ = SetWindowLongPtr(Handle, -8, desktop);

            // Explorer runs without administrator rights; let its drops through to an administrator copy too.
            foreach (uint message in new uint[] { 0x0233 /* drop files */, 0x004A, 0x0049 })
                ChangeWindowMessageFilterEx(Handle, message, 1, IntPtr.Zero);

            DragAcceptFiles(Handle, true);
        }

        public void Show_(DesktopGroup now, DesktopGrid? grid)
        {
            group = now;
            iconSide = grid?.IconSize ?? 48;
            Size size = owner.TileSize(grid);

            // A screen that is gone must not take its groups with it.
            Rectangle wanted = new(group.X, group.Y, size.Width, size.Height);
            Rectangle area = Screen.FromRectangle(wanted).WorkingArea;
            wanted.X = Math.Clamp(wanted.X, area.X, Math.Max(area.X, area.Right - size.Width));
            wanted.Y = Math.Clamp(wanted.Y, area.Y, Math.Max(area.Y, area.Bottom - size.Height));
            Bounds = wanted;

            if (!Visible)
                Show();

            Redraw();
        }

        /// <summary>Lit up while something is carried over it.</summary>
        public void Light(bool on)
        {
            hot = on;
            Redraw();
        }

        private void Redraw()
        {
            if (IsDisposed || !IsHandleCreated)
                return;

            using Bitmap picture = Face();
            Put(picture);
        }

        internal Bitmap Face()
        {
            Bitmap picture = new(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppPArgb);
            using Graphics g = Graphics.FromImage(picture);

            // (almost nothing, so the whole window takes the mouse and not only what is painted)
            g.Clear(Color.FromArgb(1, 0, 0, 0));

            // The size of an icon among icons; the large one fills its four places, leaving room for the name.
            int side = owner.look.Large ? Math.Min(Width - 20, Height - 46) : Math.Min(Width - 4, iconSide + 10);
            Rectangle tile = new((Width - side) / 2, 2, side, side);
            int alpha = Math.Clamp(owner.look.Opacity, 0, 100) * 255 / 100;
            Color own = Own(owner.look.TileColour, Theme.Mix(MenuSkin.Back, MenuSkin.Strong, 0.16f));
            Color fill = Color.FromArgb(alpha, hot ? Theme.Mix(own, MenuSkin.Strong, 0.14f) : own);
            Color edge = Own(owner.look.EdgeColour, MenuSkin.Accent);

            GroupArt.Tile(g, tile, group.Items.Take(9).Select(i => Icon(i.Path, this, Redraw)).ToList(), fill, Color.FromArgb(hot ? 220 : alpha == 0 ? 0 : 70, edge), owner.look.TileRound);

            if (owner.look.Names)
            {
                // The desktop's own lettering.
                Font font = SystemFonts.IconTitleFont ?? MenuSkin.Font(9f);
                GroupArt.Name(g, new Rectangle(0, tile.Bottom + 3, Width, Height - tile.Bottom - 3), group.Name, font);
            }

            return picture;
        }

        private void Put(Bitmap picture)
        {
            IntPtr screen = GetDC(IntPtr.Zero), memory = CreateCompatibleDC(screen), bits = picture.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memory, bits);
            Pair where = new() { X = Left, Y = Top }, size = new() { X = picture.Width, Y = picture.Height }, from = new();
            Blend blend = new() { SourceAlpha = 255, Format = 1 };

            UpdateLayeredWindow(Handle, screen, ref where, ref size, memory, ref from, 0, ref blend, 2);

            SelectObject(memory, old);
            DeleteObject(bits);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button != MouseButtons.Left)
                return;

            pressed = true;
            dragged = false;
            pressedAt = Cursor.Position;
            startedAt = Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (!hot)
            {
                hot = true;
                Cursor = Cursors.Hand;
                Redraw();
            }

            if (!pressed)
                return;

            Size moved = new(Cursor.Position.X - pressedAt.X, Cursor.Position.Y - pressedAt.Y);

            if (dragged || Math.Abs(moved.Width) + Math.Abs(moved.Height) > MenuSkin.Scale(7))
            {
                dragged = true;
                Location = startedAt + moved;
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hot = false;
            Redraw();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button == MouseButtons.Right)
            {
                SetForegroundWindow(Handle);        // so the menu closes when you click elsewhere
                owner.ShowMenu(group, Cursor.Position);
                return;
            }

            if (!pressed)
                return;

            pressed = false;

            if (!dragged)
            {
                owner.Open(group);
                return;
            }

            // Let go: into the nearest free place of the grid, like an icon.
            group.X = Left;
            group.Y = Top;
            DesktopGrid? grid = ReadGrid();
            owner.Settle(group, grid, owner.look.Groups.IndexOf(group));
            Show_(group, grid);
            owner.save();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0046)        // about to change place in the stack: always at the bottom
            {
                WindowPos pos = Marshal.PtrToStructure<WindowPos>(m.LParam);
                pos.After = 1;
                pos.Flags &= ~0x0004u;
                Marshal.StructureToPtr(pos, m.LParam, false);
            }
            else if (m.Msg == 0x0233)
            {
                owner.Add(group, Dropped(m.WParam).Select(ForPath));
                return;
            }

            base.WndProc(ref m);
        }
    }

    private static bool AnotherProgramInFront()
    {
        IntPtr front = Native.GetForegroundWindow();

        if (front == IntPtr.Zero)
            return false;

        Native.GetWindowThreadProcessId(front, out uint process);
        return process != (uint)Environment.ProcessId;
    }

    private static List<string> Dropped(IntPtr drop)
    {
        List<string> paths = new();
        uint count = DragQueryFile(drop, uint.MaxValue, null, 0);

        for (uint i = 0; i < count; i++)
        {
            System.Text.StringBuilder path = new(1024);

            if (DragQueryFile(drop, i, path, path.Capacity) > 0)
                paths.Add(path.ToString());
        }

        DragFinish(drop);
        return paths;
    }

    // ---------------------------------------------------------------- the opened group

    // The kit's FolderPanel over a darkened screen, and what its gestures do to the group.
    private sealed class GroupPanel
    {
        private readonly DesktopGroups owner;
        private readonly DesktopGroup group;
        private readonly FolderPanel view;
        private readonly MenuShade shade;
        private readonly FrameTimer fade = new();
        private bool busy, leaving;

        public event Action? Closed;

        public GroupPanel(DesktopGroups owner, DesktopGroup group, Screen screen, Rectangle from)
        {
            this.owner = owner;
            this.group = group;

            view = new FolderPanel(Look(), screen, from) { Title = group.Name, NameFont = SystemFonts.IconTitleFont, TitleFont = new Font(SystemFonts.IconTitleFont.FontFamily, 13f, FontStyle.Bold) };
            shade = new MenuShade(g => g.Clear(Color.Black), (what, _, _) =>
            {
                if (what == "down")
                    Leave();
            }) { Bounds = screen.WorkingArea, Opacity = 0, TopMost = true };

            view.Launched += number =>
            {
                if (number >= group.Items.Count)
                    return;

                string path = group.Items[number].Path;
                Leave();
                After(220, () => owner.open(path));        // (starting an app can hold this thread up: the folder is away first)
            };
            view.Moved += (was, now) =>
            {
                if (was >= group.Items.Count)
                    return;

                GroupItem moved = group.Items[was];
                group.Items.RemoveAt(was);
                group.Items.Insert(Math.Clamp(now, 0, group.Items.Count), moved);
                owner.Keep();
            };
            view.Renamed += name =>
            {
                group.Name = name;
                owner.Keep();
            };
            view.DraggedOut += (number, at, carried) =>
            {
                if (number >= group.Items.Count)
                    return;

                GroupItem gone = group.Items[number];
                Leave();
                Later(() => owner.TakeOut(group, gone, at, carried));
            };
            view.FilesDropped += paths => owner.Add(group, paths.Select(ForPath));
            view.MenuWanted += Menu;
            view.Deactivate += (_, _) => Later(() =>
            {
                // (our own menus and dialogs keep it; another program coming to the front closes it)
                if (!view.IsDisposed && !busy && AnotherProgramInFront())
                    Leave();
            });
            view.FormClosed += (_, _) =>
            {
                fade.Dispose();
                shade.Dispose();
                Closed?.Invoke();
            };
            fade.Tick += (_, _) =>
            {
                double full = Math.Clamp(owner.look.Dim, 0, 90) / 100.0;
                shade.Opacity = Math.Clamp(shade.Opacity + (leaving ? -0.06 : 0.04) * fade.Steps, 0, full);

                if (!leaving && shade.Opacity >= full - 0.001)
                    fade.Stop();
            };

            Fill();
        }

        private FolderLook Look() => new(Own(owner.look.PanelColour, MenuSkin.Back), Own(owner.look.TextColour, MenuSkin.Strong), MenuSkin.Accent,
            owner.look.PanelOpacity, owner.look.PanelCorner, owner.look.IconSize, owner.look.Columns);

        public void Fill()
        {
            if (view.IsDisposed)
                return;

            view.Title = group.Name;
            view.Look = Look();
            view.SetEntries(group.Items.Select(i => new FolderEntry(i.Name, () => DesktopGroups.Icon(i.Path, view, view.Redraw))));
        }

        public void Show()
        {
            shade.Show();
            view.Show();
            // Right under the folder.
            Native.SetWindowPos(shade.Handle, view.Handle, 0, 0, 0, 0, 0x0013);
            view.Activate();
            SetForegroundWindow(view.Handle);       // (clicked from a tile that never takes the keyboard)
            view.Redraw();
            fade.Start();
        }

        /// <summary>Shrinks back into the tile.</summary>
        public void Leave()
        {
            if (leaving || view.IsDisposed)
                return;

            leaving = true;
            fade.Start();
            view.Dismiss();
        }

        /// <summary>Gone at once.</summary>
        public void Close()
        {
            if (!view.IsDisposed)
                view.Close();
        }

        private void Menu(int number, Point at)
        {
            ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = MenuSkin.Back, ForeColor = MenuSkin.Strong, Font = MenuSkin.Font(9f) };

            void Row(string text, Action run) => menu.Items.Add(text, null, (_, _) => Later(() => Busy(run)));

            if (number >= 0 && number < group.Items.Count)
            {
                GroupItem chosen = group.Items[number];
                Row("Open", () =>
                {
                    Leave();
                    owner.open(chosen.Path);
                });
                Row("Rename...", () =>
                {
                    using AppNameWindow window = new(chosen.Name);

                    if (window.ShowDialog(view) == DialogResult.OK && window.Value.Length > 0)
                    {
                        chosen.Name = window.Value;
                        owner.Keep();
                        Fill();
                    }
                });
                Row("Remove from the group", () => owner.Remove(group, chosen));
            }
            else
            {
                Row("Add apps...", () => owner.AddApps(group));
                Row("Add files...", () => owner.AddFiles(group));
                Row("Add a folder...", () => owner.AddFolder(group));
                Row("Rename the group", view.Edit);
                Row("Group look...", () =>
                {
                    Leave();
                    owner.LookWanted?.Invoke();
                });
                Row("Ungroup", () => owner.Ungroup(group));
            }

            busy = true;
            menu.Closed += (_, _) => Later(() =>
            {
                busy = false;
                menu.Dispose();
            });
            menu.Show(at);
        }

        // While a dialog is in front the folder must not close itself for having lost the focus.
        private void Busy(Action run)
        {
            if (view.IsDisposed)
                return;

            busy = true;
            view.TopMost = false;

            try
            {
                run();
            }
            finally
            {
                busy = false;

                if (!view.IsDisposed)
                {
                    view.TopMost = true;
                    view.Activate();
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Pair { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blend { public byte Op, Flags, SourceAlpha, Format; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Window, After;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(int what, uint flags, string path, IntPtr second);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string name, string? title);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr info);
    [DllImport("shell32.dll")] private static extern void DragAcceptFiles(IntPtr window, bool accept);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFile(IntPtr drop, uint index, System.Text.StringBuilder? file, int size);
    [DllImport("shell32.dll")] private static extern void DragFinish(IntPtr drop);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screenDc, ref Pair where, ref Pair size, IntPtr sourceDc, ref Pair source, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}

// The installed apps with tick boxes, to put several into a group at once.
internal sealed class AddAppsWindow : MenuWindow
{
    private readonly HashSet<AppEntry> ticked = new();

    public IEnumerable<AppEntry> Chosen => ticked.OrderBy(a => a.Name);

    public AddAppsWindow(IReadOnlyList<AppEntry> apps) : base("Add apps", new Size(420, 520))
    {
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;

        TextBox find = RowBuilder.Text("");
        find.PlaceholderText = "Type to find an app...";
        CheckedListBox list = new() { CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle, BackColor = MenuSkin.Raised, ForeColor = MenuSkin.Strong };
        List<AppEntry> shown = new();
        bool filling = false;

        void Fill()
        {
            filling = true;
            shown = apps.Where(a => a.Name.Contains(find.Text.Trim(), StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Name).ToList();
            list.BeginUpdate();
            list.Items.Clear();

            foreach (AppEntry app in shown)
                list.Items.Add(app.Name, ticked.Contains(app));

            list.EndUpdate();
            filling = false;
        }

        list.ItemCheck += (_, e) =>
        {
            if (filling)
                return;

            if (e.NewValue == CheckState.Checked)
                ticked.Add(shown[e.Index]);
            else
                ticked.Remove(shown[e.Index]);
        };
        find.TextChanged += (_, _) => Fill();

        Rows.Wide(find, 34);
        Rows.Wide(list, 400);
        Fill();

        if (apps.Count == 0)
            Rows.Hint("The list of apps is still being read; close this and try again in a moment.", 40);

        Place(Rows.Table);
        Footer(Primary("Add", () => DialogResult = DialogResult.OK));
    }
}
