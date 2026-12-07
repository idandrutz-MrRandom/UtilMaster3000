using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// DESKTOP BAR - WHAT IS ON IT  (the window is UI/DockBarWindow.cs, its look UI/DockBarStyleWindow.cs)
// Every thing the bar can hold has an id and a line in BarParts below; add one there and it is on the bar and in its style
// editor. Items are made again every second, so a readout only has to say what is true now.
// ======================================================

public sealed partial class MainForm
{
    private DockBarWindow? dockBar;

    // Id and name of everything the bar can hold, in the usual order.
    internal static readonly (string Id, string Name)[] BarParts =
    {
        ("apps", "App menu button"), ("launcher", "UtilMaster menu button"), ("favourites", "Your favourites from the app menu"), ("tube", "UtilTube: open, search, play a link"),
        ("media", "Previous / play-pause / next"), ("title", "What is playing: picture, name, volume (click: media card)"), ("timer", "Timer"),
        ("screenshot", "Screenshot an area"), ("record", "Record the screen"), ("sticky", "New sticky note"),
        ("clipboard", "Clipboard history"), ("picker", "Colour picker"), ("typing", "Typing converter on / off"),
        ("caps", "Disable Caps Lock"), ("awake", "Keep the PC awake"), ("volume", "Volume (wheel) and mute"),
        ("system", "Processor and memory use"), ("clock", "Clock and calendar"), ("pin", "Pin: stay, or hide until the mouse comes near")
    };

    internal static IEnumerable<string> BarOrder(DockBarSettings look)
    {
        List<string> known = BarParts.Select(p => p.Id).ToList();
        List<string> order = look.Order.Where(known.Contains).Distinct().ToList();

        // A part added in a newer version goes where it usually is.
        for (int i = 0; i < known.Count; i++)
        {
            if (!order.Contains(known[i]))
                order.Insert(Math.Min(i, order.Count), known[i]);
        }

        return order;
    }

    private void ApplyDockBarSetting()
    {
        if (settings.DockBar.Enabled && dockBar is not { IsDisposed: false })
        {
            dockBar = new DockBarWindow(settings.DockBar, DockItems) { StepAside = () => appGrid is { IsDisposed: false, Up: true } };
            dockBar.BuildMenu += DockMenu;
            dockBar.Edited += SaveSettings;
            dockBar.Moved += MoveBarPart;
            dockBar.Show();
        }
        else if (!settings.DockBar.Enabled && dockBar is { IsDisposed: false })
        {
            dockBar.Close();
            dockBar = null;
        }
        else
        {
            dockBar?.Apply();
        }
    }

    private void ToggleDockBar()
    {
        settings.DockBar.Enabled = !settings.DockBar.Enabled;
        SaveSettings();
        ApplyDockBarSetting();

        if (currentPage is "Setup" or "Style" or "Tools")
            RefreshPage();

        Toast(settings.DockBar.Enabled ? "Desktop bar on (right-click it for its style)" : "Desktop bar off", settings.DockBar.Enabled ? OnColor : OffColor);
    }

    private DockBarStyleWindow? barStyle;

    private void OpenBarStyle()
    {
        if (!settings.DockBar.Enabled)
            ToggleDockBar();

        if (barStyle is { IsDisposed: false })
        {
            barStyle.Activate();
            return;
        }

        barStyle = new DockBarStyleWindow(settings.DockBar, ApplyDockBarSetting, () =>
        {
            SaveSettings();
            ApplyDockBarSetting();
        });
        barStyle.FormClosed += (_, _) => barStyle = null;
        barStyle.Show();
        barStyle.Activate();
    }

    private MenuEntry DockBarRow() => new(0, "", $"Desktop bar: {OnOff(settings.DockBar.Enabled)}",
        run: ToggleDockBar,
        expandText: $"Desktop bar: {OnOff(settings.DockBar.Enabled)}" + NL +
                    "A bar on the top, bottom or a side of the screen with the app menu, your favourites, play / pause for music and videos, " +
                    $"volume, quick tools, a timer, processor and memory use and the clock. Shortcut: {KeyLabel("bar-toggle")}.");

    private MenuEntry BarStyleRow() => Act("", "Desktop bar style...", OpenBarStyle);

    // ---------------------------------------------------------------- the items

    private IEnumerable<BarItem> DockItems()
    {
        DockBarSettings look = settings.DockBar;
        List<BarItem> list = new();

        foreach (string part in BarOrder(look).Where(id => !look.Off.Contains(id)))
        {
            int from = list.Count;
            AddBarPart(list, part);

            // Where it was dragged to, and one name for everything that moves together.
            for (int i = from; i < list.Count; i++)
            {
                list[i].Part = part;

                if (look.Slots.TryGetValue(part, out string? saved) && Enum.TryParse(saved, out BarSlot slot))
                    list[i].Slot = slot;
            }
        }

        return list;
    }

    // A click on the bar acts a moment later, so the bar's own click is over (screen tools also wait for it).
    private Action<Point> Do(Action action) => _ => After(60, action);

    private void OpenBarPage(string page)
    {
        ShowPage(page);
        OpenLauncher();
    }

    private void AddBarPart(List<BarItem> list, string part)
    {
        BarItem Button(BarSlot slot, string glyph, string hint, Action action, bool on = false)
        {
            BarItem item = new(part, slot, glyph) { Hint = hint, Click = Do(action), On = on };
            list.Add(item);
            return item;
        }

        switch (part)
        {
            case "apps":
                Button(BarSlot.Start, "", $"App menu: all your tools and apps ({KeyLabel("appgrid")})", ToggleAppGrid);
                break;

            case "launcher":
                Button(BarSlot.Start, "", "The UtilMaster menu", () => OpenBarPage("home"));
                break;

            case "favourites":
                AddBarFavourites(list);
                break;

            case "media":
                MediaState? heard = CurrentMedia();
                list.Add(new BarItem("media-prev", BarSlot.Center, "\uE892") { Keep = true, Hint = "Previous video or song", Click = _ => Media(-1) });
                list.Add(new BarItem("media-play", BarSlot.Center, heard?.Playing == true ? "\uE769" : "\uE768") { Keep = true, Hint = heard == null ? "Play / pause" : $"{(heard.Playing ? "Pause" : "Play")}: {heard.Title}  ({heard.Where})", Click = _ => Media(0) });
                list.Add(new BarItem("media-next", BarSlot.Center, "\uE893") { Keep = true, Hint = "Next video or song", Click = _ => Media(1) });
                break;

            case "tube":
                list.Add(new BarItem(part, BarSlot.Start, "\uE8B2") { Hint = "UtilTube: open it, search, or play a copied link", Click = ShowTubeMenu });
                break;

            case "title":
                AddPlaying(list, part);
                break;

            case "timer":
                string left = TimerLeft();
                list.Add(new BarItem(part, BarSlot.End, "", left)
                {
                    Short = left.Length > 0 ? left : null, On = timerEnds != null,
                    Hint = timerEnds != null ? "Timer running (click to change or stop it)" : "Timer: remind me in 1 - 60 minutes", Click = ShowTimerMenu
                });
                break;

            case "screenshot":
                Button(BarSlot.End, "", "Screenshot: drag over an area", ScreenshotRegion);
                break;

            case "record":
                Button(BarSlot.End, "", IsRecording ? "Stop recording" : "Record a video of an area", () => OnShortcut("rec-area"), IsRecording);
                break;

            case "sticky":
                Button(BarSlot.End, "", "New sticky note on the desktop", NewStickyNote);
                break;

            case "clipboard":
                Button(BarSlot.End, "", "Clipboard history: what you copied", () =>
                {
                    FlushClipboardRecord();
                    OpenBarPage("Clipboard");
                });
                break;

            case "picker":
                Button(BarSlot.End, "", "Colour picker: take a colour from the screen", PickColorOverlay);
                break;

            case "typing":
                if (translator.Mode != TypingMode.Off)
                    Button(BarSlot.End, "", $"{TypingName}: {OnOff(translator.Enabled)} (click to switch)", ToggleTyping, translator.Enabled);

                break;

            case "caps":
                Button(BarSlot.End, "", $"Disable Caps Lock: {OnOff(settings.DisableCapsLock)} (click to switch)", ToggleCapsLock, settings.DisableCapsLock);
                break;

            case "awake":
                Button(BarSlot.End, "", $"Keep the PC awake (no sleep): {OnOff(keepAwake)}", () =>
                {
                    keepAwake = !keepAwake;
                    SystemTools.SetKeepAwake(keepAwake);
                    Toast(keepAwake ? "PC will stay awake" : "Sleep allowed again", keepAwake ? OnColor : OffColor);
                }, keepAwake);
                break;

            case "volume":
                list.Add(new BarItem(part, BarSlot.End, "")
                {
                    Hint = "Volume: turn the wheel; click to mute",
                    Click = _ => Native.TapKey(0xAD),
                    Wheel = way => Native.TapKey((byte)(way > 0 ? 0xAF : 0xAE))
                });
                break;

            case "system":
                (int cpu, int ram) = SystemLoad();
                list.Add(new BarItem(part, BarSlot.End, "", $"CPU {cpu}%  RAM {ram}%")
                {
                    Widest = "CPU 100%  RAM 100%", Short = $"{cpu}%\n{ram}%", Hint = "Processor and memory in use (click: Task Manager)",
                    Click = _ => Launch(() => Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }), false)
                });
                break;

            case "pin":
                bool hides = settings.DockBar.AutoHide;
                Button(BarSlot.End, hides ? "" : "", hides
                    ? "Hidden until the mouse comes near the edge (click to keep the bar in view)"
                    : "Click to hide the bar until the mouse comes near the edge", ToggleBarAutoHide, hides);
                break;

            case "clock":
                DateTime now = DateTime.Now;
                DockBarSettings look = settings.DockBar;
                string time = now.ToString((look.Clock24 ? "HH:mm" : "h:mm") + (look.Seconds ? ":ss" : "") + (look.Clock24 ? "" : " tt"));
                list.Add(new BarItem(part, BarSlot.End, "", look.Date ? $"{time}   {now:ddd d MMM}" : time)
                {
                    Short = look.Date ? $"{now.ToString(look.Clock24 ? "HH:mm" : "h:mm")}\n{now:d MMM}" : now.ToString(look.Clock24 ? "HH:mm" : "h:mm"),
                    Widest = look.Date ? $"{(look.Clock24 ? "00:00" : "00:00 PM")}{(look.Seconds ? ":00" : "")}   Wed 30 May" : (look.Clock24 ? "00:00" : "00:00 PM") + (look.Seconds ? ":00" : ""),
                    Hint = now.ToString("D"), Click = ShowCalendar
                });
                break;
        }
    }

    private List<AppTool>? barTools;
    private long barToolsMade;

    private void ShowTubeMenu(Point at)
    {
        ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = MenuSkin.Back, ForeColor = MenuSkin.Strong, Font = MenuSkin.Font(9f) };

        void Row(string text, Action run) => menu.Items.Add(text, null, (_, _) => After(40, run));

        Row("Open UtilTube", () => OpenTube(null));
        Row("Search UtilTube...", () =>
        {
            using AppNameWindow ask = new("", "Search UtilTube", "Find") { StartPosition = FormStartPosition.CenterScreen };

            if (ask.ShowDialog() == DialogResult.OK && ask.Value.Length > 0)
                OpenTube(ask.Value);
        });

        string copied = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";

        if (copied.Contains("youtu", StringComparison.OrdinalIgnoreCase) && copied.Length < 300)
            Row("Open the copied YouTube link", () => OpenTube(copied));

        if (VideoPlayerForm.CurrentTitle != null)
        {
            menu.Items.Add(new ToolStripSeparator());
            Row("Show the player", () => VideoPlayerForm.BringForward());
            Row("Next video", () => VideoPlayerForm.Command(1));
            Row("Previous video", () => VideoPlayerForm.Command(-1));
            Row("Back 10 seconds", () => VideoPlayerForm.SeekBy(-10));
            Row("Forward 10 seconds", () => VideoPlayerForm.SeekBy(10));
        }

        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));

        if (dockBar != null)
            Native.SetForegroundWindow(dockBar.Handle);

        menu.Show(at);
    }

    // A part dragged on the bar (or moved by its menu): its new place in the order and its group.
    private void MoveBarPart(string part, string? before, BarSlot slot)
    {
        DockBarSettings look = settings.DockBar;
        List<string> order = BarOrder(look).ToList();
        order.Remove(part);
        int at = before != null ? order.IndexOf(before) : -1;

        if (at < 0)
        {
            // Last of its group: after the last part that sits there now.
            List<string> there = dockBar == null ? new() : DockItems().Where(i => i.Slot == slot && i.Part != part).Select(i => i.Part).ToList();
            at = there.Count > 0 ? order.IndexOf(there[^1]) + 1 : order.Count;
        }

        order.Insert(Math.Clamp(at, 0, order.Count), part);
        look.Order = order;
        look.Slots[part] = slot.ToString();
        SaveSettings();
        dockBar?.Refill();
    }

    private void AddBarFavourites(List<BarItem> list)
    {
        // (made again only now and then: it lists every installed app)
        if (barTools == null || Environment.TickCount64 - barToolsMade > 15000)
        {
            barTools = AppTools();
            barToolsMade = Environment.TickCount64;
        }

        List<AppTool> tools = barTools;

        foreach (string id in settings.AppGrid.Favourites.Take(Math.Clamp(settings.DockBar.FavouritesShown, 1, 30)))
        {
            AppTool? tool = tools.FirstOrDefault(t => t.Id == id);

            // Not twice: a favourite the bar already has a button of its own for is left to that button.
            string? own = id switch { "shot-area" => "screenshot", "clipboard" => "clipboard", "sticky" => "sticky", "rec-area" => "record", "picker" => "picker", "utiltube" => "tube", _ => null };

            if (tool == null || own != null && !settings.DockBar.Off.Contains(own))
                continue;

            BarItem item = new("fav:" + id, BarSlot.Start, tool.Glyph)
            {
                Hint = settings.AppGrid.Names.GetValueOrDefault(id) ?? tool.Name,
                Click = _ => tool.Run()
            };

            if (settings.DockBar.FavouriteNames)
                item.Text = Trunc(item.Hint, 18);

            if (tool.IconPath != null)
            {
                string key = IconCache.LargeKey(tool.IconPath, 96);

                if (IconCache.TryGet(key, out Bitmap? icon))
                    item.Picture = icon;
                else
                    IconCache.Request(key, _ => { });   // there on the next second
            }

            list.Add(item);
        }
    }

    private void ToggleBarAutoHide()
    {
        settings.DockBar.AutoHide = !settings.DockBar.AutoHide;
        SaveSettings();
        ApplyDockBarSetting();
        Toast(settings.DockBar.AutoHide ? $"The bar hides: bring the mouse to the {settings.DockBar.Edge} edge to see it" : "The bar stays in view", OnColor);
    }

    private void ResizeBar(int step)
    {
        settings.DockBar.IconSize = Math.Clamp(settings.DockBar.IconSize + step * 4, BarStrip.Smallest, 80);
        SaveSettings();
        ApplyDockBarSetting();
    }

    private void DockMenu(ContextMenuStrip menu, BarItem? item)
    {
        DockBarSettings look = settings.DockBar;

        void Row(string text, Action run, bool tick = false) => menu.Items.Add((tick ? "• " : "   ") + text, null, (_, _) => After(30, run));

        Row("Bar style...", OpenBarStyle);
        Row("Media card...", OpenMediaCardSettings);
        menu.Items.Add(new ToolStripSeparator());

        // The twelve places: three along each edge.
        foreach (string edge in new[] { "top", "bottom", "left", "right" })
        {
            string to = edge;
            bool upright = edge is "left" or "right";
            ToolStripMenuItem sub = new((look.Edge == edge && !look.Floating ? "\u2022 " : "   ") + "Snap to the " + edge) { ForeColor = MenuSkin.Strong };

            foreach ((string along, string name) in new[] { ("start", upright ? "top" : "left"), ("center", "middle"), ("end", upright ? "bottom" : "right") })
            {
                string place = along;
                sub.DropDownItems.Add((look.Edge == edge && look.Along == along && !look.Floating ? "\u2022 " : "   ") + $"{edge}, {name}", null, (_, _) => After(30, () =>
                {
                    dockBar?.SnapTo(to, place);
                    SaveSettings();
                    ApplyDockBarSetting();
                }));
            }

            sub.DropDown.BackColor = MenuSkin.Back;
            sub.DropDown.ForeColor = MenuSkin.Strong;
            menu.Items.Add(sub);
        }

        menu.Items.Add(new ToolStripSeparator());
        Row("Back to full length", () =>
        {
            look.LengthPx = 0;
            look.LengthPercent = 100;
            look.Along = "center";
            look.Fit = false;
            SaveSettings();
            ApplyDockBarSetting();
        }, !look.Fit && look.LengthPx == 0 && look.LengthPercent == 100);
        Row("Hide until the mouse comes near", ToggleBarAutoHide, look.AutoHide);

        if (item != null)
        {
            string part = item.Part;

            foreach ((string name, BarSlot slot) in new[] { ("start", BarSlot.Start), ("middle", BarSlot.Center), ("end", BarSlot.End) })
            {
                BarSlot to = slot;
                Row("Move to the " + name, () => MoveBarPart(part, null, to), item.Slot == slot);
            }

            Row($"Take \"{BarParts.FirstOrDefault(p => p.Id == part).Name}\" off the bar", () =>
            {
                look.Off.Add(part);
                SaveSettings();
                ApplyDockBarSetting();
            });
        }

        if (look.Off.Count > 0)
        {
            ToolStripMenuItem add = new("   Add to the bar") { ForeColor = MenuSkin.Strong };

            foreach ((string id, string name) in BarParts.Where(p => look.Off.Contains(p.Id)))
            {
                string wanted = id;
                add.DropDownItems.Add(name, null, (_, _) => After(30, () =>
                {
                    look.Off.Remove(wanted);
                    SaveSettings();
                    ApplyDockBarSetting();
                }));
            }

            add.DropDown.BackColor = MenuSkin.Back;
            add.DropDown.ForeColor = MenuSkin.Strong;
            menu.Items.Add(add);
        }

        Row("Bigger  (Ctrl + wheel)", () => ResizeBar(1));
        Row("Smaller", () => ResizeBar(-1));

        foreach ((string name, int size) in new[] { ("Small", 16), ("Normal", 20), ("Large", 30), ("Huge", 44) })
        {
            int wanted = size;
            Row("Size: " + name, () =>
            {
                look.IconSize = wanted;
                SaveSettings();
                ApplyDockBarSetting();
            }, look.IconSize == wanted);
        }
        menu.Items.Add(new ToolStripSeparator());
        Row("Close the bar", ToggleDockBar);
    }

    // ---------------------------------------------------------------- timer

    private DateTime? timerEnds;
    private System.Windows.Forms.Timer? timerAlarm;

    private string TimerLeft()
    {
        if (timerEnds == null)
            return "";

        TimeSpan left = timerEnds.Value - DateTime.Now;

        return left.TotalSeconds <= 0 ? "0:00" : left.TotalHours >= 1 ? left.ToString(@"h\:mm\:ss") : left.ToString(@"m\:ss");
    }

    private void SetTimer(int minutes)
    {
        timerAlarm?.Dispose();
        timerAlarm = null;
        timerEnds = null;

        if (minutes <= 0)
            return;

        timerEnds = DateTime.Now.AddMinutes(minutes);
        timerAlarm = new System.Windows.Forms.Timer { Interval = minutes * 60_000 };
        timerAlarm.Tick += (_, _) =>
        {
            SetTimer(0);
            System.Media.SystemSounds.Exclamation.Play();
            Toast($"Timer: {minutes} minutes are up", OnColor);
        };
        timerAlarm.Start();
    }

    private void ShowTimerMenu(Point at)
    {
        ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = MenuSkin.Back, ForeColor = MenuSkin.Strong, Font = MenuSkin.Font(9f) };

        foreach (int minutes in new[] { 1, 5, 10, 15, 25, 45, 60 })
        {
            int m = minutes;
            menu.Items.Add($"{m} minute{(m == 1 ? "" : "s")}{(m == 25 ? "  (focus)" : "")}", null, (_, _) => SetTimer(m));
        }

        if (timerEnds != null)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Stop the timer", null, (_, _) => SetTimer(0));
        }

        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));

        if (dockBar != null)
            Native.SetForegroundWindow(dockBar.Handle);   // so a click elsewhere closes the menu

        menu.Show(at);
    }

    // ---------------------------------------------------------------- calendar

    private Form? calendar;

    private void ShowCalendar(Point at)
    {
        if (calendar is { IsDisposed: false })
        {
            calendar.Close();
            return;
        }

        MonthCalendar month = new() { MaxSelectionCount = 1, Location = new Point(8, 8) };
        Form window = new()
        {
            FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, TopMost = true,
            StartPosition = FormStartPosition.Manual, BackColor = Theme.Accent
        };

        window.Controls.Add(month);
        window.Deactivate += (_, _) => window.Close();
        window.Shown += (_, _) =>
        {
            window.ClientSize = new Size(month.Width + 16, month.Height + 16);
            Rectangle area = Screen.FromPoint(at).WorkingArea;
            window.Location = new Point(Math.Clamp(at.X - window.Width / 2, area.Left + 4, area.Right - window.Width - 4),
                at.Y < area.Top + area.Height / 2 ? Math.Min(at.Y + 24, area.Bottom - window.Height) : Math.Max(at.Y - window.Height - 24, area.Top));
            window.Activate();
        };

        calendar = window;
        window.Show();
    }

    // ---------------------------------------------------------------- processor and memory

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    private long lastIdle, lastBusy;

    private (int Cpu, int Ram) SystemLoad()
    {
        int cpu = 0;

        if (GetSystemTimes(out long idle, out long kernel, out long user))
        {
            long total = kernel + user;   // (kernel time includes idle time)
            long idleStep = idle - lastIdle, totalStep = total - lastBusy;

            if (totalStep > 0 && lastBusy > 0)
                cpu = (int)Math.Clamp(100 - idleStep * 100 / totalStep, 0, 100);

            lastIdle = idle;
            lastBusy = total;
        }

        MemoryStatus status = new() { Length = (uint)Marshal.SizeOf<MemoryStatus>() };

        return (cpu, GlobalMemoryStatusEx(ref status) ? (int)status.Load : 0);
    }
}
