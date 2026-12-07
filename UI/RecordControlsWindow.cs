using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// THE BUTTONS BY THE "RECORDING" BANNER
// Microphone, computer sound, settings and stop, on the kit's BarStrip. It never takes the keyboard (the game or program being
// recorded keeps it) and is left out of the recording.
//   controls.Show_(items);  controls.PlaceBy(bannerBounds);  controls.Fade(0.3);
// ======================================================

internal sealed class RecordControlsWindow : Form
{
    private readonly BarStrip strip = new() { Dock = DockStyle.Fill, Movable = false };

    public BarStrip Strip => strip;

    public RecordControlsWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "UtilMaster3000 recording buttons";
        BackColor = MenuSkin.Back;
        Opacity = 0.96;
        strip.IconSize = 18;
        Controls.Add(strip);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008;      // never activates, tool window, on top
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        // Not part of screen recordings or screenshots (Windows 10 2004+).
        _ = SetWindowDisplayAffinity(Handle, 0x11);
    }

    public void SetItems(IReadOnlyList<BarItem> items)
    {
        BackColor = MenuSkin.Back;
        strip.SetItems(items);
        ClientSize = new Size(strip.NaturalLength(), strip.Thickness);
    }

    /// <summary>Under the banner when that is in the upper half of its screen, above it otherwise; centred on it.</summary>
    public void PlaceBy(Rectangle banner)
    {
        Rectangle area = Screen.FromRectangle(banner).WorkingArea;
        bool below = banner.Top + banner.Height / 2 < area.Top + area.Height / 2;
        int x = Math.Clamp(banner.X + (banner.Width - Width) / 2, area.X + 4, Math.Max(area.X + 4, area.Right - Width - 4));
        Point place = new(x, below ? banner.Bottom + 4 : banner.Top - Height - 4);

        if (Location != place)
            Location = place;
    }

    /// <summary>One step towards how solid it is wanted.</summary>
    public void Fade(double wanted)
    {
        if (Math.Abs(Opacity - wanted) < 0.01)
            return;

        Opacity = Math.Abs(wanted - Opacity) < 0.08 ? wanted : Opacity + Math.Sign(wanted - Opacity) * 0.08;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
}
