namespace UtilMaster3000;

// ======================================================
// TOOLS > DESKTOP BACKGROUND
// Starts and stops the living background (Wallpaper/WallpaperEngine.cs) as the settings say, and opens its window
// (UI/WallpaperWindow.cs).
// ======================================================

public sealed partial class MainForm
{
    private WallpaperEngine? wallpaper;
    private bool wallpaperWired;

    // The engine is there only while a background is wanted: off, it takes nothing.
    private void ApplyWallpaper()
    {
        WpfLite.Card(settings.Wallpaper.On);

        if (!settings.Wallpaper.On)
        {
            wallpaper?.Dispose();
            wallpaper = null;
            return;
        }

        if (!wallpaperWired)
        {
            wallpaperWired = true;
            DesktopGroups.HoldStill = milliseconds => wallpaper?.HoldStill(milliseconds);
            // (the scenes are in the theme's colours)
            Action recolour = () => wallpaper?.Apply(settings.Wallpaper);
            Theme.Configured += recolour;
            FormClosed += (_, _) =>
            {
                Theme.Configured -= recolour;
                wallpaper?.Dispose();
                wallpaper = null;
            };
        }

        if (wallpaper == null)
        {
            wallpaper = new WallpaperEngine();
            // (a double-click on the desktop may ask for the app menu; it arrives on the background's thread)
            wallpaper.MenuWanted += () =>
            {
                if (IsHandleCreated)
                    BeginInvoke(new Action(ToggleAppGrid));
            };
        }

        wallpaper.Apply(settings.Wallpaper);
    }

    private void OpenWallpaper()
    {
        using (WallpaperWindow window = new(settings.Wallpaper, ApplyWallpaper))
            window.ShowDialog();

        SaveSettings();
        RefreshPage();
    }
}
