using System;
using System.Drawing;
using System.Linq;
using UtilMaster3000.Ui;

namespace UtilMaster3000;

// ======================================================
// SETUP > CURSOR EFFECTS
// Runs the pointer effects while they are on and keeps your own pointers in place; both end with the program.
// ======================================================

public sealed partial class MainForm
{
    private PointerEffects? pointerEffects;
    private string pointersIn = "";
    private bool pointersFollowTheme;

    // At start, and after every change.
    private void ApplyCursorSettings()
    {
        // A drawn pointer without a colour of its own takes the theme's accent, also after a change of theme.
        if (!pointersFollowTheme)
        {
            pointersFollowTheme = true;
            Theme.Configured += ApplyPointers;
        }

        ApplyPointerEffects();
        ApplyPointers();
    }

    private void ApplyPointerEffects()
    {
        CursorSettings fx = settings.CursorFx;

        if (!fx.On || (!fx.Clicks && fx.Halo == "off" && !fx.Trail))
        {
            pointerEffects?.Dispose();
            pointerEffects = null;
            return;
        }

        static Color Own(string hex)
        {
            try
            {
                return hex.Length > 0 ? ColorTranslator.FromHtml(hex) : Color.Empty;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                return Color.Empty;
            }
        }

        PointerLook look = new()
        {
            Click = fx.Clicks ? fx.Style : "",
            Left = Own(fx.Left), Right = Own(fx.Right), Middle = Own(fx.Middle),
            Size = fx.Size, Ms = fx.Ms, Thickness = fx.Thickness, Opacity = fx.Opacity,
            Halo = fx.Halo, HaloColour = Own(fx.HaloColour), HaloSize = fx.HaloSize, HaloOpacity = fx.HaloOpacity,
            Trail = fx.Trail, TrailColour = Own(fx.TrailColour), TrailSize = fx.TrailSize, TrailMs = fx.TrailMs, TrailOpacity = fx.TrailOpacity
        };

        if (pointerEffects == null)
            pointerEffects = new PointerEffects(look, listen: effects => new MouseWatch(effects),
                paused: () => !settings.CursorFx.InGames && MediaCardWindow.SomethingFillsScreen());
        else
            pointerEffects.Look = look;
    }

    private void ApplyPointers()
    {
        CursorSettings fx = settings.CursorFx;

        if (!fx.Pointers)
        {
            pointersIn = "";
            SystemCursors.Restore();
            return;
        }

        // Only when something about them changed: swapping them makes the pointer blink.
        string wanted = string.Join("|", fx.PointerLook, fx.PointerColour.Length > 0 ? fx.PointerColour : Theme.Accent.ToArgb().ToString(),
            fx.PointerSize, fx.PictureClicksAt, string.Join(";", fx.Files.OrderBy(f => f.Key).Select(f => f.Key + "=" + f.Value)));

        if (wanted == pointersIn)
            return;

        pointersIn = wanted;
        SystemCursors.Apply(fx);
    }

    // Closing: Windows gets its pointers back.
    private void EndCursorEffects()
    {
        Theme.Configured -= ApplyPointers;
        pointerEffects?.Dispose();
        pointerEffects = null;
        SystemCursors.Restore();
    }

    private void ToggleCursorEffects()
    {
        CursorSettings fx = settings.CursorFx;
        fx.On = !fx.On;

        // Switched on with nothing chosen: clicks, so that something happens.
        if (fx.On && !fx.Clicks && fx.Halo == "off" && !fx.Trail)
            fx.Clicks = true;

        SaveSettings();
        ApplyPointerEffects();
        RefreshPage();
        Toast(fx.On ? "Cursor effects on" : "Cursor effects off", fx.On ? OnColor : OffColor);
    }

    private MenuEntry CursorFxRow()
    {
        string state = OnOff(settings.CursorFx.On || settings.CursorFx.Pointers);

        return new MenuEntry(0, "", $"Cursor effects: {state}...",
            run: OpenCursorSettings,
            runAlt: ToggleCursorEffects,
            expandText: $"Cursor effects: {state}" + NL +
                        "Ripples where you click, a halo, a trail and your own mouse pointers. Click to set them up; right-click switches the effects on or off.");
    }

    private void OpenCursorSettings()
    {
        bool again = true;

        while (again)
        {
            ShortcutCatalog.Info info = ShortcutCatalog.All.First(i => i.Id == "cursor-fx");

            using CursorStyleWindow window = new(settings.CursorFx, () =>
            {
                SaveSettings();
                ApplyCursorSettings();
            }, ShortcutCatalog.Describe(ShortcutCatalog.Get(settings, info)));

            window.ShowDialog();
            again = window.Again;
        }

        RefreshPage();
    }
}
