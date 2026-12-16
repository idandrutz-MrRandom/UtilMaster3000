using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// TOOLS > DESKTOP GROUPS
// The page that makes and looks after the groups on the desktop (UI/DesktopGroups.cs).
// ======================================================

public sealed partial class MainForm
{
    private DesktopGroups? desktopGroups;

    private DesktopGroups Groups
    {
        get
        {
            if (desktopGroups != null)
                return desktopGroups;

            desktopGroups = new DesktopGroups(settings.DesktopGroups, SaveSettings, path => OpenTarget(path));
            desktopGroups.LookWanted += () => After(60, OpenGroupLook);
            desktopGroups.Changed += () =>
            {
                if (currentPage == "Groups" && Visible)
                    RefreshPage();
            };
            FormClosed += (_, _) => desktopGroups.Dispose();

            return desktopGroups;
        }
    }

    private void OpenGroupLook()
    {
        bool again = true;

        while (again)
        {
            using DesktopGroupStyleWindow window = new(settings.DesktopGroups, () =>
            {
                SaveSettings();
                Groups.Restyle();
            }, () =>
            {
                if (settings.DesktopGroups.Groups.Count == 0)
                    Toast("Make a group first", OffColor);
                else
                    Groups.Open(settings.DesktopGroups.Groups[0]);
            });

            window.ShowDialog();
            again = window.Again;
        }

        SaveSettings();
        RefreshPage();
    }

    // At start: the groups that were left there.
    private void ShowDesktopGroups()
    {
        if (settings.DesktopGroups is { On: true, Groups.Count: > 0 })
            Groups.Apply();
    }

    // Ctrl + G on the desktop: the selected icons become a group, named as it is made.
    private void GroupSelectedIcons()
    {
        List<(string Name, string Path)> chosen = DesktopSelection.Read();

        if (chosen.Count == 0)
        {
            Toast("Select some icons on the desktop first, then press " + KeyLabel("group-make"), OffColor);
            return;
        }

        DesktopGroups.Preload(chosen.Select(c => c.Path));       // (while the name is typed)
        Groups.NewFrom(chosen.Select(c => new GroupItem { Name = c.Name, Path = c.Path }).ToList(), Cursor.Position);
    }

    private List<MenuEntry> BuildGroupsPage()
    {
        DesktopGroupSettings look = settings.DesktopGroups;

        void Changed()
        {
            SaveSettings();
            Groups.Apply();
            RefreshPage();
        }

        List<MenuEntry> list = new()
        {
            Act("", "New group...", () =>
            {
                HideToTray();
                After(200, () => Groups.AddApps(Groups.New("Group")));
            })
        };

        foreach (DesktopGroup group in look.Groups)
        {
            DesktopGroup captured = group;

            list.Add(new MenuEntry(0, "", $"{group.Name}  ({group.Items.Count})",
                run: () =>
                {
                    HideToTray();
                    After(150, () => Groups.Open(captured));
                },
                runAlt: () => Groups.Rename(captured),
                expandText: $"{group.Name}: " + (group.Items.Count == 0 ? "empty" : string.Join(", ", group.Items.Select(i => i.Name))) + NL +
                            "Click opens it, right-click renames it. On the desktop: drag its tile to move it, right-click it for more."));
        }

        list.Add(Act("", $"Show the groups on the desktop: {OnOff(look.On)}", () =>
        {
            look.On = !look.On;
            Changed();
        }));
        list.Add(Act("\uE790", "Group look...", () =>
        {
            HideToTray();
            After(150, OpenGroupLook);
        }));
        list.Add(Info($"On the desktop: select icons and press {KeyLabel("group-make")}"));
        list.Add(Info($"Point at a group and press {KeyLabel("group-split")} to ungroup"));
        list.Add(Info("Or drop apps and files onto a group"));
        list.Add(BackEntry());

        return Renumber(list);
    }
}
