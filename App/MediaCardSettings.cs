namespace UtilMaster3000;

// ======================================================
// MEDIA CARD - WHAT IS REMEMBERED  (settings.MediaCard)
// The card, how what plays shows on the desktop bar, and how UtilTube takes the media keys and skips.
// ======================================================

public sealed class MediaCardSettings
{
    // ---- when it comes up ----

    /// <summary>Windows' own volume and media pop-up stays away: the volume keys are handled here (Windows' own volume, by VolumeStep
    /// percent a press) and the play / next / previous keys go to the player that Windows says is current.</summary>
    public bool HideWindowsPopup { get; set; } = true;
    public int VolumeStep { get; set; } = 2;

    /// <summary>How long after a volume key the card and the bar keep showing the computer's volume (then the player's), seconds.</summary>
    public int VolumeSeconds { get; set; } = 5;

    /// <summary>The card comes up when a play / next / previous key is pressed.</summary>
    public bool OnMediaKeys { get; set; } = true;

    /// <summary>... and when a volume key is pressed while something plays.</summary>
    public bool OnVolumeKeys { get; set; } = true;

    /// <summary>Also over a game or video that fills the screen.</summary>
    public bool OverFullScreen { get; set; }

    /// <summary>How long it stays once the mouse is not on it, seconds.</summary>
    public int Seconds { get; set; } = 4;

    /// <summary>The same when a volume key brought it up, counted from the last press, seconds.</summary>
    public int VolumeStays { get; set; } = 1;

    /// <summary>Where the keys bring it up: bottom-center, bottom-left, bottom-right, top-center, top-left or top-right.</summary>
    public string Place { get; set; } = "bottom-center";

    /// <summary>How far from the screen's edge there, pixels.</summary>
    public int Margin { get; set; } = 16;

    /// <summary>How long sliding in takes, milliseconds (0: it is simply there).</summary>
    public int SlideMs { get; set; } = 170;

    // ---- its look ----

    public bool Compact { get; set; }
    public int Width { get; set; } = 340;          // design pixels
    public int Scale { get; set; } = 100;          // percent: everything on it
    public int Corners { get; set; } = 2;          // 0 square, 1 slightly round, 2 round
    public bool Art { get; set; } = true;
    public bool Time { get; set; } = true;
    public bool Volume { get; set; } = true;
    public bool Source { get; set; } = true;

    /// <summary>Two more buttons that jump back and on by JumpSeconds.</summary>
    public bool Jumps { get; set; }
    public int JumpSeconds { get; set; } = 10;

    /// <summary>The card takes a tint and its accent from the picture.</summary>
    public bool PictureColours { get; set; } = true;

    // Own colours as #RRGGBB; empty = the theme's (or the picture's).
    public string Back { get; set; } = "";
    public string Ink { get; set; } = "";
    public string Accent { get; set; } = "";

    public int Opacity { get; set; } = 97;        // percent

    // ---- what plays, on the desktop bar ----

    public bool BarArt { get; set; } = true;
    public bool BarArtist { get; set; } = true;
    public bool BarProgress { get; set; } = true;
    public bool BarScrub { get; set; } = true;    // the line can be clicked and dragged
    public bool BarVolume { get; set; } = true;
    public int BarLetters { get; set; } = 34;     // of the title before it is cut

    /// <summary>A click on it: card, player or toggle.</summary>
    public string BarClick { get; set; } = "card";

    /// <summary>The wheel over it: auto (UtilTube: jump, others: volume), jump, volume, skip or nothing.</summary>
    public string BarWheel { get; set; } = "auto";

    // ---- UtilTube ----

    /// <summary>The keyboard's media keys work UtilTube's player (unless it is paused and something else plays).</summary>
    public bool UtilTubeKeys { get; set; } = true;

    /// <summary>Next past the last lined-up video goes on to a recommended one.</summary>
    public bool SkipToRecommended { get; set; } = true;

    /// <summary>Previous first restarts a video further in than this, seconds (0: always the one before).</summary>
    public int RestartAfter { get; set; }
}
