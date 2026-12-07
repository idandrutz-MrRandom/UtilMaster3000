using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace UtilMaster3000;

// ======================================================
// UTILMUSIC - THE WINDOW  (UtilTube's look and top bar)
// Playlists on the left, their songs in the middle with what is flagged, the player along the bottom.
// Double-click a song to play it; right-click for its match.
// ======================================================

internal sealed partial class MusicWindow : Form
{
    private static MusicWindow? current;

    public static void Open()
    {
        if (current is { IsDisposed: false })
        {
            if (current.WindowState == FormWindowState.Minimized)
                current.WindowState = FormWindowState.Normal;

            current.Activate();
            return;
        }

        current = new MusicWindow();
        current.FormClosed += (_, _) => current = null;
        current.Show();                     // Windows scales it up (see WindowMotion)
        current.Refresh();                  // painted at once: the animation shows the window, not an empty frame
        MusicLibrary.Instance.Work();

        // Copied in Spotify before opening: it is added right away.
        current.BeginInvoke(new Action(() =>
        {
            if (current != null && !current.TakeCopied(pasted: false) && MusicLibrary.Instance.Settings.SyncOnOpen &&
                MusicLibrary.Instance.Lists.Any(l => MusicSources.IsSpotifyList(l.Link)))
            {
                current.SyncLinks();
            }
        }));
    }

    private readonly MusicLibrary library = MusicLibrary.Instance;
    private readonly TubeTitleBar titleBar;
    // The sizes are UtilTube's: a 212 side bar, 32 high controls in a 52 high bar, 38 x 36 icon buttons.
    private readonly Panel side = new() { Dock = DockStyle.Left, Width = 212, Padding = new Padding(0, 10, 0, 8) };
    private readonly Label elapsed = new() { TextAlign = ContentAlignment.MiddleRight }, total = new() { TextAlign = ContentAlignment.MiddleLeft };
    private readonly Panel top = new SmoothPanel { Dock = DockStyle.Top, Height = 52 };
    private readonly Panel player = new SmoothPanel { Dock = DockStyle.Bottom, Height = 92 };
    private readonly RowList<SongList> lists = new() { Dock = DockStyle.Fill, RowHeight = 52 };
    private readonly RowList<Song> songs = new() { Dock = DockStyle.Fill };
    private readonly TextBox search = new() { PlaceholderText = "Search these songs..." };
    private readonly SearchField searchHost;     // the same box as UtilTube's
    private readonly SideButton add, settings;
    private readonly Button playAll, shuffle, flagged, pause, sync;
    private readonly Button prev, play, next, shuffleToggle, repeat, mute;
    private readonly SeekBar seek = new(), volume = new();
    private readonly Label status = new() { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleRight };
    private readonly NowPlayingPanel now = new();
    private readonly System.Windows.Forms.Timer tick = new() { Interval = 300 };
    private bool onlyFlagged;
    private int dirty = 1;

    private MusicWindow()
    {
        Text = "UtilMusic";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(Math.Min(1100, area.Width - 40), Math.Min(720, area.Height - 40));
        MinimumSize = new Size(760, 480);
        Padding = new Padding(TubeTheme.FrameWidth);
        KeyPreview = true;
        DoubleBuffered = true;

        titleBar = new TubeTitleBar(this, "UtilMusic");

        add = new SideButton("\uE710", "Add playlist", () => { if (!TakeCopied(pasted: true)) AddPlaylist(); }) { Dock = DockStyle.Top };
        settings = new SideButton("\uE713", "Settings", ShowSettings) { Dock = DockStyle.Bottom };
        side.Controls.Add(lists);
        side.Controls.Add(add);
        side.Controls.Add(settings);

        playAll = Flat("▶  Play", () => PlayFirst(false));
        shuffle = Flat("Shuffle", () => PlayFirst(true));
        flagged = Flat("Flagged", () => { onlyFlagged = !onlyFlagged; dirty = 1; });
        pause = Flat("Pause saving", () => library.SetPaused(!library.Paused));
        sync = Flat("Sync", () => SyncLinks());
        searchHost = new SearchField(search) { BackColor = TubeTheme.Search };
        top.Controls.AddRange(new Control[] { playAll, shuffle, flagged, pause, sync, searchHost, status });
        top.Resize += (_, _) => LayTop();
        search.TextChanged += (_, _) => dirty = 1;

        prev = Flat("", () => MusicPlayer.Existing?.Skip(-1), icon: true);
        play = Flat("", () => { if (MusicPlayer.Existing is { } p) p.Toggle(); else PlayFirst(MusicLibrary.Instance.Settings.Shuffle); }, icon: true);
        next = Flat("", () => MusicPlayer.Existing?.Skip(1), icon: true);
        shuffleToggle = Flat("", () => { library.Settings.Shuffle = !library.Settings.Shuffle; library.Save(); dirty = 1; }, icon: true);
        repeat = Flat("", () => { library.Settings.Repeat = (library.Settings.Repeat + 1) % 3; library.Save(); dirty = 1; }, icon: true);
        mute = Flat("", () => MusicPlayer.Existing?.ToggleMute(), icon: true);
        player.Controls.AddRange(new Control[] { now, prev, play, next, shuffleToggle, repeat, mute, seek, volume, elapsed, total });
        player.Resize += (_, _) => LayPlayer();
        seek.DragCompleted += v => { if (MusicPlayer.Existing is { } p) p.Seek(v * p.Length); };
        volume.Value = library.Settings.Volume / 100.0;
        volume.UserChanged += v => { if (MusicPlayer.Existing is { } p) p.SetVolume(v); else library.Settings.Volume = (int)(v * 100); };

        lists.Paint_ = DrawList;
        lists.Picked += (_, _) => dirty = 1;
        lists.Menu += ListMenu;
        lists.Opened += Rename;         // double-click a playlist to rename it
        songs.Paint_ = DrawSong;
        songs.Opened += PlaySong;
        songs.Menu += SongMenu;

        Controls.Add(songs);
        Controls.Add(top);
        Controls.Add(side);
        Controls.Add(player);
        Controls.Add(titleBar);

        library.Changed += Dirty;
        TubeTheme.Changed += ThemeChanged;
        tick.Tick += (_, _) => Tick();
        tick.Start();
        Colour();
        LayTop();
        LayPlayer();
        Fill();
    }

    private void Dirty() => System.Threading.Interlocked.Exchange(ref dirty, 1);

    private void ThemeChanged(List<(Color Old, Color New)> _)
    {
        Colour();
        Invalidate(true);
    }

    private static Button Flat(string text, Action run, bool icon = false)
    {
        Button b = new() { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, TabStop = false };
        b.FlatAppearance.BorderSize = 0;
        b.Font = icon ? new Font("Segoe MDL2 Assets", 13f) : TubeTheme.Font(9.5f);
        b.Click += (_, _) => run();
        return b;
    }

    private void Colour()
    {
        BackColor = TubeTheme.Mix(TubeTheme.Background, TubeTheme.Accent, 0.32f);
        side.BackColor = player.BackColor = TubeTheme.Search;
        top.BackColor = songs.BackColor = TubeTheme.Background;
        lists.BackColor = TubeTheme.Search;

        // As in UtilTube: buttons with words on the card colour (the main one in the accent), icon buttons on their bar.
        foreach (Button b in new[] { playAll, shuffle, flagged, pause, sync })
        {
            b.BackColor = b == playAll ? TubeTheme.Accent : TubeTheme.Search;
            b.ForeColor = b == playAll ? TubeTheme.Background : TubeTheme.Strong;
            TubeTheme.StyleHover(b);
        }

        foreach (Button b in new[] { prev, play, next, shuffleToggle, repeat, mute })
        {
            b.BackColor = b == play ? TubeTheme.ActiveRow : player.BackColor;
            b.ForeColor = TubeTheme.Strong;
            TubeTheme.StyleHover(b);
        }

        add.Invalidate();
        settings.Invalidate();
        elapsed.ForeColor = total.ForeColor = TubeTheme.Text;
        elapsed.Font = total.Font = TubeTheme.Font(9f);

        search.BackColor = searchHost.BackColor = TubeTheme.Search;
        search.ForeColor = status.ForeColor = TubeTheme.Strong;
        search.Font = status.Font = TubeTheme.Font(9f);
    }

    private void LayTop()
    {
        // One row, one height, the same 8 between each; the first lines up with the song pictures below.
        int x = 12;

        foreach ((Button b, int wide) in new[] { (playAll, 92), (shuffle, 92), (flagged, 108), (pause, 124), (sync, 76) })
        {
            b.SetBounds(x, 10, wide, 32);
            x += wide + 8;
        }

        searchHost.SetBounds(x, 10, Math.Clamp(top.Width - x - 232, 120, 360), 32);
        searchHost.FitBox();
        status.SetBounds(top.Width - 222, 10, 210, 32);
        status.Visible = status.Left > searchHost.Right + 6;
    }

    private void LayPlayer()
    {
        int w = player.Width, middle = w / 2;
        // The buttons and the timeline share the middle; the volume sits level with the buttons.
        Button[] row = { shuffleToggle, prev, play, next, repeat };
        int x = middle - (row.Length * 38 + (row.Length - 1) * 8) / 2;

        foreach (Button b in row)
        {
            b.SetBounds(x, 12, 38, 36);
            x += 46;
        }

        int line = Math.Clamp(w / 3, 200, 520);
        seek.SetBounds(middle - line / 2, 60, line, 20);
        elapsed.SetBounds(seek.Left - 58, 60, 52, 20);
        total.SetBounds(seek.Right + 6, 60, 52, 20);
        now.SetBounds(12, 10, Math.Max(120, middle - line / 2 - 80), 72);
        mute.SetBounds(w - 196, 12, 38, 36);
        volume.SetBounds(w - 150, 20, 134, 20);
    }

    // ---- filling and keeping up ----

    private SongList? Shown => lists.Selected;

    private void Fill()
    {
        List<SongList> all = library.Lists;
        lists.SetItems(all);

        if (lists.Selected == null || !all.Contains(lists.Selected))
            lists.Selected = MusicPlayer.Existing?.List ?? all.FirstOrDefault();

        string text = search.Text.Trim();
        List<Song> mine = Shown == null ? new() : library.Songs(Shown);
        int bad = mine.Count(s => s.State is SongState.Check or SongState.NotFound or SongState.Failed);

        songs.RowHeight = library.Settings.Compact ? 36 : 56;
        songs.SetItems(mine.Where(s => (!onlyFlagged || s.State is SongState.Check or SongState.NotFound or SongState.Failed) &&
            (text.Length == 0 || (s.Title + " " + s.Artists).Contains(text, StringComparison.OrdinalIgnoreCase))).ToList());
        songs.Empty = library.Lists.Count == 0 ? "In Spotify, open a playlist and press Ctrl + A, then Ctrl + C. It appears here by itself.\n\n(A playlist link works too; + Add playlist takes files and typed names.)" : "Nothing to show.";

        flagged.Text = onlyFlagged ? "Show all" : $"Flagged ({bad})";
        pause.Text = library.Paused ? "Resume saving" : "Pause saving";
        int left = mine.Count(s => s.State is SongState.Waiting or SongState.Searching or SongState.Saving);
        status.Text = importNote ?? (!YtDlp.IsInstalled ? "Open UtilTube once to set up yt-dlp"
            : Shown == null ? "" : left > 0 ? $"{mine.Count} songs, {left} to go" : $"{mine.Count} songs, {bad} flagged");
        shuffleToggle.ForeColor = library.Settings.Shuffle ? TubeTheme.Accent : TubeTheme.Strong;
        repeat.Text = library.Settings.Repeat == 2 ? "" : "";
        repeat.ForeColor = library.Settings.Repeat > 0 ? TubeTheme.Accent : TubeTheme.Strong;
    }

    private void Tick()
    {
        if (System.Threading.Interlocked.Exchange(ref dirty, 0) == 1)
            Fill();

        MusicPlayer? p = MusicPlayer.Existing;
        play.Text = p?.Playing == true ? "" : "";
        mute.Text = p?.Muted == true ? "" : "";

        if (!seek.Dragging)
            seek.Value = p != null && p.Length > 0 ? p.Position / p.Length : 0;

        if (!volume.Dragging && p != null)
            volume.Value = p.Volume;

        now.Show_(p);
        elapsed.Text = p == null ? "" : TimeSpan.FromSeconds(p.Position).ToString(@"m\:ss");
        total.Text = p == null ? "" : TimeSpan.FromSeconds(p.Length).ToString(@"m\:ss");
        songs.Invalidate();
    }

    private void PlayFirst(bool random)
    {
        if (Shown == null)
            return;

        List<Song> ready = songs.Items.Where(s => s.Playable).ToList();

        if (ready.Count == 0)
            return;

        if (random != library.Settings.Shuffle)
        {
            library.Settings.Shuffle = random;
            dirty = 1;
        }

        MusicPlayer.Instance.Play(Shown, ready[random ? new Random().Next(ready.Count) : 0]);
    }

    private void PlaySong(Song song)
    {
        if (Shown != null && song.Playable)
            MusicPlayer.Instance.Play(Shown, song);
        else if (song.State is SongState.NotFound or SongState.Check or SongState.Failed)
            PickMatch(song);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Space && !search.Focused)
        {
            MusicPlayer.Existing?.Toggle();
            return true;
        }

        // Ctrl + V anywhere in the window adds what was copied in Spotify.
        if (keyData == (Keys.Control | Keys.V) && !search.Focused && TakeCopied(pasted: true))
            return true;

        if (keyData == Keys.F2 && Shown != null)
        {
            Rename(Shown);
            return true;
        }

        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- drawing the rows ----

    private void DrawList(Graphics g, SongList list, Rectangle r, bool lit, bool chosen)
    {
        // Drawn like UtilTube's side bar entries: inset 8, rounded, an accent mark on the chosen one.
        Rectangle row = new(r.X + 8, r.Y + 2, side.Width - 16, r.Height - 4);
        SideButton.Back(g, row, chosen, lit);

        using Font name = TubeTheme.Font(10.5f), small = TubeTheme.Font(8.5f);
        Text_(g, list.Name, name, new Rectangle(row.X + 12, row.Y + 5, row.Width - 16, 21), chosen ? TubeTheme.Strong : TubeTheme.Text);
        Text_(g, lit ? "double-click to rename" : $"{list.Songs.Count} songs", small, new Rectangle(row.X + 12, row.Y + 26, row.Width - 16, 17), TubeTheme.Number);
    }

    private void DrawSong(Graphics g, Song s, Rectangle r, bool lit, bool chosen)
    {
        bool playing = MusicPlayer.Existing?.Current == s;

        if (playing || lit || chosen)
        {
            using SolidBrush back = new(playing ? TubeTheme.ActiveRow : TubeTheme.Mix(TubeTheme.Background, TubeTheme.Strong, 0.07f));
            g.FillRectangle(back, r);
        }

        int x = r.X + 12;

        if (library.Settings.Covers && !library.Settings.Compact)
        {
            Rectangle cover = new(x, r.Y + 6, 74, r.Height - 12);

            if (s.VideoId.Length > 0 && ThumbCache.TryGet(s.VideoId) is Bitmap picture)
                g.DrawImage(picture, cover);
            else
            {
                using SolidBrush blank = new(TubeTheme.Search);
                g.FillRectangle(blank, cover);
            }

            x = cover.Right + 12;
        }

        (string mark, Color colour) = s.State switch
        {
            SongState.Ready => ("", TubeTheme.Text),
            SongState.Check => ("⚠  Check: " + s.Note, Color.FromArgb(232, 178, 60)),
            SongState.NotFound => ("✖  Not found", TubeTheme.Off),
            SongState.Failed => ("✖  " + s.Note, TubeTheme.Off),
            SongState.Searching => ("Searching...", TubeTheme.Accent),
            SongState.Saving => ($"Saving {s.Percent}%", TubeTheme.Accent),
            _ => ("Waiting", TubeTheme.Number)
        };

        int right = r.Right - 70;
        int middle = right - Math.Clamp((right - x) / 3, 160, 340);     // the flag stands at the right, beside the length
        Color ink = s.Playable ? TubeTheme.Strong : TubeTheme.Number;

        using Font bold = TubeTheme.Font(10.5f, playing ? FontStyle.Bold : FontStyle.Regular), small = TubeTheme.Font(9f);

        if (library.Settings.Compact)
        {
            Text_(g, s.Artists.Length > 0 ? $"{s.Title}  —  {s.Artists}" : s.Title, bold, new Rectangle(x, r.Y, middle - x - 8, r.Height), ink);
        }
        else
        {
            Text_(g, s.Title, bold, new Rectangle(x, r.Y + 8, middle - x - 8, 21), ink);
            Text_(g, s.Artists, small, new Rectangle(x, r.Y + 30, middle - x - 8, 19), TubeTheme.Text);
        }

        TextRenderer.DrawText(g, mark, small, new Rectangle(middle, r.Y, right - middle, r.Height), colour,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        Text_(g, s.Seconds > 0 ? TimeSpan.FromSeconds(s.Seconds).ToString(@"m\:ss") : "", small, new Rectangle(right + 8, r.Y, 56, r.Height), TubeTheme.Text);
    }

    private static void Text_(Graphics g, string text, Font font, Rectangle r, Color colour) =>
        TextRenderer.DrawText(g, text, font, r, colour, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

    // ---- menus and dialogs ----

    private ContextMenuStrip NewMenu() => new() { ShowImageMargin = false, BackColor = MenuSkin.Back, ForeColor = MenuSkin.Strong, Font = MenuSkin.Font(9f) };

    private void ListMenu(SongList list, Point at)
    {
        ContextMenuStrip menu = NewMenu();
        if (MusicSources.IsSpotifyList(list.Link))
            menu.Items.Add("Sync now", null, (_, _) => BeginInvoke(new Action(() => SyncLinks(list))));

        menu.Items.Add("Rename...", null, (_, _) => BeginInvoke(new Action(() => Rename(list))));
        menu.Items.Add("Remove this playlist (saved songs stay on disk)", null, (_, _) => BeginInvoke(new Action(() => library.Remove(list))));
        menu.Items.Add("Open the music folder", null, (_, _) => OpenFolder());
        menu.Show(at);
    }

    private void OpenFolder()
    {
        Directory.CreateDirectory(library.Folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(library.Folder) { UseShellExecute = true });
    }

    private void SongMenu(Song song, Point at)
    {
        SongList? list = Shown;
        ContextMenuStrip menu = NewMenu();
        void Row(string text, Action run) => menu.Items.Add(text, null, (_, _) => BeginInvoke(run));

        if (song.Playable)
            Row("Play", () => PlaySong(song));

        if (song.State == SongState.Check)
            Row("This is the right one (remove the flag)", () => library.Accept(song));

        Row("Pick a different match...", () => PickMatch(song));
        Row("Use a file of mine...", () => UseFile(song));
        Row("Search again", () => library.Again(song));

        if (song.VideoId.Length > 0)
            Row("See the matched video on YouTube", () => System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("https://www.youtube.com/watch?v=" + song.VideoId) { UseShellExecute = true }));

        if (list != null)
            Row("Take it off this playlist", () => library.Remove(list, song));

        menu.Show(at);
    }

    private void UseFile(Song song)
    {
        using OpenFileDialog pick = new() { Title = "The file for " + song.Title, Filter = "Sound files|*.mp3;*.m4a;*.wav;*.wma;*.aac;*.flac;*.mp4|All files|*.*" };

        if (pick.ShowDialog(this) == DialogResult.OK)
            library.UseFile(song, pick.FileName);
    }

    private void PickMatch(Song song)
    {
        using MusicMatchWindow window = new(song);

        if (window.ShowDialog(this) == DialogResult.OK && window.Chosen != null)
            library.Choose(song, window.Chosen);
        else if (window.DialogResult == DialogResult.Retry)
            UseFile(song);
    }

    public void AddPlaylist()
    {
        using MusicAddWindow window = new();

        if (window.ShowDialog(this) == DialogResult.OK && window.Songs.Count > 0)
        {
            lists.Selected = library.Add(window.ListName, window.Songs, window.Link);
            dirty = 1;
        }
    }

    private void ShowSettings()
    {
        using MusicSettingsWindow window = new(library.Settings, () => { library.Save(); dirty = 1; });
        window.ShowDialog(this);
    }

    // ---- window ----

    protected override CreateParams CreateParams => WindowMotion.Styles(base.CreateParams);

    protected override Size SizeFromClientSize(Size clientSize) => clientSize;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Padding = WindowState == FormWindowState.Maximized ? Padding.Empty : new Padding(TubeTheme.FrameWidth);
        titleBar?.Invalidate();
    }

    // No system frame: the edges and corners of the window still resize it.
    protected override void WndProc(ref Message m)
    {
        if (WindowMotion.Handle(this, ref m))
            return;

        base.WndProc(ref m);

        // Something was copied (a moment is given for the other program to finish writing it).
        if (m.Msg == 0x031D /* WM_CLIPBOARDUPDATE */)
        {
            BeginInvoke(new Action(() => TakeCopied(pasted: false)));
            return;
        }

        if (m.Msg != 0x0084 /* WM_NCHITTEST */ || WindowState != FormWindowState.Normal || (int)m.Result != 1)
            return;

        long lp = (long)m.LParam;
        Point p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
        int grip = Math.Max(Padding.Left, 6);
        bool left = p.X < grip, right = p.X >= Width - grip, up = p.Y < grip, down = p.Y >= Height - grip;
        int hit = up && left ? 13 : up && right ? 14 : down && left ? 16 : down && right ? 17 : left ? 10 : right ? 11 : up ? 12 : down ? 15 : 1;
        m.Result = (IntPtr)hit;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        importing.Cancel();
        library.Changed -= Dirty;
        TubeTheme.Changed -= ThemeChanged;
        tick.Dispose();
        library.Save();

        if (!library.Settings.PlayWhenClosed)
            MusicPlayer.Existing?.Stop();

        base.OnFormClosed(e);
        MemoryTrimmer.TrimSoon();
    }

    // An entry of the side bar: a glyph and a word, exactly like UtilTube's.
    private sealed class SideButton : Control
    {
        private readonly string glyph, label;
        private bool over;

        public SideButton(string glyph, string label, Action run)
        {
            this.glyph = glyph;
            this.label = label;
            Height = 42;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Click += (_, _) => run();
        }

        public static void Back(Graphics g, Rectangle r, bool chosen, bool lit)
        {
            if (!chosen && !lit)
                return;

            g.SmoothingMode = SmoothingMode.AntiAlias;

            using GraphicsPath path = UtilMaster3000.Ui.Draw.Rounded(r, 8);
            using SolidBrush back = new(chosen ? TubeTheme.ActiveRow : TubeTheme.Mix(TubeTheme.Background, TubeTheme.Accent, 0.07f));
            g.FillPath(back, path);
            g.SmoothingMode = SmoothingMode.Default;

            if (chosen)
            {
                using SolidBrush accent = new(TubeTheme.Accent);
                g.FillRectangle(accent, r.X, r.Y + 8, 3, r.Height - 16);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(TubeTheme.Search);
            Rectangle row = new(8, 2, Width - 16, Height - 4);
            Back(e.Graphics, row, false, over);

            using Font icon = new("Segoe MDL2 Assets", 14f), words = TubeTheme.Font(10.5f);
            TextRenderer.DrawText(e.Graphics, glyph, icon, new Rectangle(row.X + 6, row.Y, 40, row.Height), TubeTheme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            Text_(e.Graphics, label, words, new Rectangle(row.X + 50, row.Y, row.Width - 54, row.Height), TubeTheme.Strong);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            over = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            over = false;
            Invalidate();
        }
    }

    // A panel that does not flicker while it is resized.
    private sealed class SmoothPanel : Panel
    {
        public SmoothPanel() => DoubleBuffered = true;
    }

    // The song now playing: cover, title, artist.
    private sealed class NowPlayingPanel : Control
    {
        private string shown = "";
        private MusicPlayer? player;

        public NowPlayingPanel() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

        public void Show_(MusicPlayer? p)
        {
            player = p;
            Song? s = p?.Current;
            string key = s == null ? "" : s.Title + s.Artists + (s.VideoId.Length > 0 && ThumbCache.TryGet(s.VideoId) != null);

            if (key == shown)
                return;

            shown = key;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(TubeTheme.Search);

            if (player?.Current is not Song s)
                return;

            int x = 0;

            if (s.VideoId.Length > 0 && ThumbCache.TryGet(s.VideoId) is Bitmap picture)
            {
                e.Graphics.DrawImage(picture, new Rectangle(0, 6, 106, 60));
                x = 116;
            }

            using Font bold = TubeTheme.Font(9.5f, FontStyle.Bold), small = TubeTheme.Font(8.5f);
            Text_(e.Graphics, s.Title, bold, new Rectangle(x, 14, Width - x, 22), TubeTheme.Strong);
            Text_(e.Graphics, s.Artists, small, new Rectangle(x, 38, Width - x, 20), TubeTheme.Text);
        }
    }
}

// A list of rows drawn by whoever uses it, that glides under the wheel.
internal sealed class RowList<T> : Control where T : class
{
    private List<T> items = new();
    private double offset, target;
    private int hover = -1;
    private readonly System.Windows.Forms.Timer glide = new() { Interval = 10 };

    public int RowHeight { get; set; } = 54;
    public string Empty { get; set; } = "";
    public Action<Graphics, T, Rectangle, bool, bool>? Paint_ { get; set; }
    public IReadOnlyList<T> Items => items;
    public T? Selected { get; set; }
    public event Action<T, Point>? Menu;
    public event Action<T, Point>? Picked;
    public event Action<T>? Opened;

    public RowList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        glide.Tick += (_, _) =>
        {
            offset += (target - offset) * 0.18;

            if (Math.Abs(target - offset) < 0.6)
            {
                offset = target;
                glide.Stop();
            }

            Invalidate();
        };
    }

    private int Furthest => Math.Max(0, items.Count * RowHeight - Height);

    public void SetItems(List<T> list)
    {
        items = list;
        target = Math.Min(target, Furthest);
        offset = Math.Min(offset, Furthest);
        Invalidate();
    }

    private int At(int y) => (int)((y + offset) / RowHeight) is int i && i >= 0 && i < items.Count ? i : -1;

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;

        if (items.Count == 0)
        {
            using Font font = TubeTheme.Font(10f);
            TextRenderer.DrawText(e.Graphics, Empty, font, Rectangle.Inflate(ClientRectangle, -24, -24), TubeTheme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        for (int i = (int)(offset / RowHeight); i < items.Count && i * RowHeight - offset < Height; i++)
            Paint_?.Invoke(e.Graphics, items[i], new Rectangle(0, i * RowHeight - (int)offset, Width - 10, RowHeight), i == hover, ReferenceEquals(items[i], Selected));

        if (Furthest > 0)
        {
            int tall = Math.Max(30, Height * Height / (items.Count * RowHeight));
            using SolidBrush thumb = new(TubeTheme.Mix(BackColor, TubeTheme.Strong, 0.35f));
            e.Graphics.FillRectangle(thumb, Width - 7, (int)((Height - tall) * (offset / Furthest)), 5, tall);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        target = Math.Clamp(target - e.Delta / 120.0 * Math.Max(RowHeight * 1.6, 60), 0, Furthest);
        glide.Start();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Focus();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        // Dragging the thumb's strip scrolls straight there.
        if (e.Button == MouseButtons.Left && e.X >= Width - 14 && Furthest > 0)
        {
            offset = target = Math.Clamp(e.Y / (double)Math.Max(1, Height), 0, 1) * Furthest;
            Invalidate();
            return;
        }

        int now = At(e.Y);

        if (now == hover)
            return;

        hover = now;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = -1;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (At(e.Y) is not (>= 0 and int i) || e.X >= Width - 14)
            return;

        Selected = items[i];
        Invalidate();

        if (e.Button == MouseButtons.Right)
            Menu?.Invoke(items[i], PointToScreen(e.Location));
        else
            Picked?.Invoke(items[i], e.Location);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);

        if (e.Button == MouseButtons.Left && At(e.Y) is >= 0 and int i)
            Opened?.Invoke(items[i]);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            glide.Dispose();

        base.Dispose(disposing);
    }
}
