using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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

    private readonly Dictionary<string, (DateTime Written, Image Picture)> clickPictures = new();

    // A click picture, read once per version of its file. The file is not kept open.
    private Image? ClickPicture(string file)
    {
        if (file.Length == 0 || !File.Exists(file))
            return null;

        DateTime written = File.GetLastWriteTimeUtc(file);

        if (clickPictures.TryGetValue(file, out (DateTime Written, Image Picture) kept) && kept.Written == written)
            return kept.Picture;

        try
        {
            // (a GIF must stay on its own stream to keep its frames)
            Image picture = Image.FromStream(new MemoryStream(File.ReadAllBytes(file)));

            if (Path.GetExtension(file).ToLowerInvariant() != ".gif")
            {
                float fit = Math.Min(1, 400f / Math.Max(picture.Width, picture.Height));
                Bitmap small = new(picture, Math.Max(1, (int)(picture.Width * fit)), Math.Max(1, (int)(picture.Height * fit)));
                picture.Dispose();
                picture = small;
            }

            clickPictures[file] = (written, picture);
            return picture;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException or UnauthorizedAccessException or ExternalException)
        {
            return null;        // not a picture: a ripple shows instead
        }
    }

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
            LeftPicture = ClickPicture(fx.LeftPicture), RightPicture = ClickPicture(fx.RightPicture), MiddlePicture = ClickPicture(fx.MiddlePicture),
            PictureMotion = fx.PictureMotion,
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
