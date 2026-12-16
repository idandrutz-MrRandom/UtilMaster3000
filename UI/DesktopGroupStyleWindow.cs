using System;
using System.Drawing;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// DESKTOP GROUPS: THE LOOK  (Tools > Desktop groups > Group look, or right-click a group)
// The tiles on the desktop and the panel a group opens into; everything applies as it is changed.
// ======================================================

internal sealed class DesktopGroupStyleWindow : MenuWindow
{
    /// <summary>True when the window closed to be opened again (everything was put back to how it started).</summary>
    public bool Again { get; private set; }

    public DesktopGroupStyleWindow(DesktopGroupSettings look, Action changed, Action show) : base("Group look", new Size(540, 640))
    {
        TopMost = true;
        StartPosition = FormStartPosition.Manual;

        // At the side, so an opened group in the middle can be seen while it is changed.
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(area.Right - Width - 24, area.Top + Math.Max(0, (area.Height - Height) / 2));

        Rows.Head("THE OPENED GROUP");
        Rows.Slider("Solid", 10, 100, look.PanelOpacity, v => { look.PanelOpacity = v; changed(); }, v => v + "%");
        ColourRow("Background", () => look.PanelColour, v => look.PanelColour = v, MenuSkin.Back, changed, changed);
        ColourRow("Names", () => look.TextColour, v => look.TextColour = v, MenuSkin.Strong, changed, changed);
        Rows.Slider("Corners", 0, 60, look.PanelCorner, v => look.PanelCorner = v, v => v == 0 ? "square" : v + " px", changed);
        Rows.Slider("Icon size", 32, 96, look.IconSize, v => look.IconSize = v, v => v + " px", changed);
        Rows.Drop("Icons across", new[] { "as many as suit it", "3", "4", "5", "6" }, look.Columns == 0 ? 0 : Math.Clamp(look.Columns - 2, 1, 4),
            i => { look.Columns = i == 0 ? 0 : i + 2; changed(); });
        Rows.Slider("Darken behind", 0, 90, look.Dim, v => look.Dim = v, v => v == 0 ? "not at all" : v + "%", changed);

        Rows.Head("THE TILES ON THE DESKTOP");
        Rows.Slider("Solid", 0, 100, look.Opacity, v => { look.Opacity = v; changed(); }, v => v == 0 ? "icons only" : v + "%");
        ColourRow("Background", () => look.TileColour, v => look.TileColour = v, MenuSkin.Strong, changed, changed);
        ColourRow("Outline", () => look.EdgeColour, v => look.EdgeColour = v, MenuSkin.Accent, changed, changed);
        Rows.Slider("Roundness", 0, 50, look.TileRound, v => { look.TileRound = v; changed(); }, v => v == 0 ? "square" : v + "%");
        Rows.Toggle("Names", "Show them under the tiles", look.Names, on => { look.Names = on; changed(); });
        Rows.Toggle("Size", "Large (four places of the desktop)", look.Large, on => { look.Large = on; changed(); });

        Place(Rows.Table);
        Footer(new[]
        {
            Primary("Done", Close), Secondary("Show a group", show),
            Secondary("Start over", () =>
            {
                DesktopGroupSettings fresh = new();

                // The look only: the groups themselves stay.
                foreach (System.Reflection.PropertyInfo p in typeof(DesktopGroupSettings).GetProperties())
                {
                    if (p.Name is not (nameof(DesktopGroupSettings.Groups) or nameof(DesktopGroupSettings.On)))
                        p.SetValue(look, p.GetValue(fresh));
                }

                changed();
                Again = true;
                Close();
            })
        }, rightToLeft: true);
        Body.AutoScrollMinSize = Size.Empty;
    }
}
