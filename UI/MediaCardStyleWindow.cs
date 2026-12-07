namespace UtilMaster3000;

// ======================================================
// MEDIA CARD SETTINGS  (Setup > Media card, or right-click the card)
// Everything about the card, about how what plays shows on the desktop bar, and about UtilTube with the media keys.
// ======================================================

internal sealed class MediaCardStyleWindow : MenuWindow
{
    private static readonly string[] Places = { "bottom-center", "bottom-left", "bottom-right", "top-center", "top-left", "top-right" };
    private static readonly string[] Clicks = { "card", "player", "toggle" };
    private static readonly string[] Wheels = { "auto", "jump", "volume", "skip", "nothing" };

    /// <summary>True when the window closed to be opened again (everything was put back to how it started).</summary>
    public bool Again { get; private set; }

    public MediaCardStyleWindow(MediaCardSettings look, Action changed, Action show) : base("Media card", new Size(580, 680))
    {
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;

        Rows.Head("COMES UP");
        Rows.Hint("Click what is playing on the desktop bar to open the card there, or let the keyboard bring it up.", 40);
        Rows.Toggle("Windows pop-up", "Hide Windows' own volume and media pop-up", look.HideWindowsPopup, on => { look.HideWindowsPopup = on; changed(); });
        Rows.Slider("Volume step", 1, 10, look.VolumeStep, v => look.VolumeStep = v, v => v + "% a key press", changed);
        Rows.Slider("Volume shows", 1, 30, look.VolumeSeconds, v => look.VolumeSeconds = v, v => v + " s after a key", changed);
        Rows.Toggle("Media keys", "On play / pause, next and previous", look.OnMediaKeys, on => { look.OnMediaKeys = on; changed(); });
        Rows.Toggle("Volume keys", "On volume keys while something plays", look.OnVolumeKeys, on => { look.OnVolumeKeys = on; changed(); });
        Rows.Toggle("Full screen", "Also over full-screen games and videos", look.OverFullScreen, on => { look.OverFullScreen = on; changed(); });
        Rows.Drop("Where", new[] { "bottom, middle", "bottom left", "bottom right", "top, middle", "top left", "top right" },
            Math.Max(0, Array.IndexOf(Places, look.Place)), i => { look.Place = Places[i]; changed(); });
        Rows.Slider("From the edge", 0, 200, look.Margin, v => look.Margin = v, v => v + " px", changed);
        Rows.Slider("Stays", 1, 30, look.Seconds, v => look.Seconds = v, v => v + " s", changed);
        Rows.Slider("After volume", 1, 30, look.VolumeStays, v => look.VolumeStays = v, v => v + " s after the last key", changed);
        Rows.Slider("Slides in", 0, 600, look.SlideMs, v => look.SlideMs = v, v => v == 0 ? "no" : v + " ms", changed);

        Rows.Head("THE CARD");
        Rows.Toggle("Compact", "One slim row", look.Compact, on => { look.Compact = on; changed(); });
        Rows.Slider("Size", 60, 180, look.Scale, v => { look.Scale = v; changed(); }, v => v + "%", changed);
        Rows.Slider("Width", 260, 600, look.Width, v => { look.Width = v; changed(); }, v => v + " px", changed);
        Rows.Drop("Corners", new[] { "square", "slightly round", "round" }, Math.Clamp(look.Corners, 0, 2), i => { look.Corners = i; changed(); });
        Rows.Slider("Visible", 40, 100, look.Opacity, v => look.Opacity = v, v => v + "%", changed);
        Rows.Toggle("Picture", "Show it", look.Art, on => { look.Art = on; changed(); });
        Rows.Toggle("Time", "The time line (drag it to jump)", look.Time, on => { look.Time = on; changed(); });
        Rows.Toggle("Volume", "That player's volume line", look.Volume, on => { look.Volume = on; changed(); });
        Rows.Toggle("Source", "The name of the player", look.Source, on => { look.Source = on; changed(); });
        Rows.Toggle("Jump buttons", "Back and on within the video", look.Jumps, on => { look.Jumps = on; changed(); });
        Rows.Slider("A jump", 5, 90, look.JumpSeconds, v => look.JumpSeconds = v, v => v + " s", changed);

        Rows.Head("COLOURS");
        Rows.Toggle("Picture", "Take them from the picture", look.PictureColours, on => { look.PictureColours = on; changed(); });
        ColourRow("Background", () => look.Back, v => look.Back = v, MenuSkin.Back, changed, changed);
        ColourRow("Icons and text", () => look.Ink, v => look.Ink = v, MenuSkin.Strong, changed, changed);
        ColourRow("Accent", () => look.Accent, v => look.Accent = v, MenuSkin.Accent, changed, changed);

        Rows.Head("ON THE DESKTOP BAR");
        Rows.Toggle("Picture", "Show it", look.BarArt, on => { look.BarArt = on; changed(); });
        Rows.Toggle("Artist", "A second line under the title", look.BarArtist, on => { look.BarArtist = on; changed(); });
        Rows.Toggle("Progress", "A line showing how far it is", look.BarProgress, on => { look.BarProgress = on; changed(); });
        Rows.Toggle("Timeline", "Click or drag that line to jump", look.BarScrub, on => { look.BarScrub = on; changed(); });
        Rows.Toggle("Volume", "That player's volume beside it", look.BarVolume, on => { look.BarVolume = on; changed(); });
        Rows.Slider("Title length", 8, 80, look.BarLetters, v => { look.BarLetters = v; changed(); }, v => v + " letters", changed);
        Rows.Drop("A click", new[] { "opens the card", "shows the player", "plays / pauses" }, Math.Max(0, Array.IndexOf(Clicks, look.BarClick)),
            i => { look.BarClick = Clicks[i]; changed(); });
        Rows.Drop("The wheel", new[] { "UtilTube: jumps, others: volume", "jumps 5 seconds", "changes the volume", "next / previous", "does nothing" },
            Math.Max(0, Array.IndexOf(Wheels, look.BarWheel)), i => { look.BarWheel = Wheels[i]; changed(); });

        Rows.Head("UTILTUBE");
        Rows.Toggle("Media keys", "The keyboard's keys work its player", look.UtilTubeKeys, on => { look.UtilTubeKeys = on; changed(); });
        Rows.Toggle("Next", "After the last one, play a recommended video", look.SkipToRecommended, on => { look.SkipToRecommended = on; changed(); });
        Rows.Slider("Previous", 0, 30, look.RestartAfter, v => look.RestartAfter = v, v => v == 0 ? "always goes back" : $"restarts after {v} s", changed);

        Place(Rows.Table);
        Footer(new[]
        {
            Primary("Done", Close), Secondary("Show it", show),
            Secondary("Start over", () =>
            {
                MediaCardSettings fresh = new();

                foreach (System.Reflection.PropertyInfo p in typeof(MediaCardSettings).GetProperties())
                    p.SetValue(look, p.GetValue(fresh));

                changed();
                Again = true;
                Close();
            })
        }, rightToLeft: true);
        Body.AutoScrollMinSize = Size.Empty;
    }
}
