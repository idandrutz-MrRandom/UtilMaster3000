using System.IO;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json;

namespace UtilMaster3000;

// ======================================================
// STICKY NOTES
// Small notes that float on top of everything: drag them by their title, resize from any edge,
// type text and drop files (videos, pictures, documents) on them as references. Files stay
// where they are; a reference opens on a click (videos in the built-in player) and can be dragged
// out again into any other program. Notes are saved in stickies.json.
// ======================================================

internal sealed class StickyData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Text { get; set; } = "";
    public List<string> Files { get; set; } = new();
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; }
    public int Width { get; set; } = 270;
    public int Height { get; set; } = 250;

    // 0 follows the menu's theme, 1-5 are paper colours.
    public int Color { get; set; } = 1;
    public bool OnTop { get; set; } = true;
    public bool Collapsed { get; set; }
    public bool Hidden { get; set; }
}

internal static class StickyStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilMaster3000", "stickies.json");

    public static string MediaFolder => Path.Combine(Path.GetDirectoryName(FilePath)!, "sticky-media");

    public static List<StickyData> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<List<StickyData>>(File.ReadAllText(FilePath)) ?? new List<StickyData>();
        }
        catch
        {
            // A damaged file: start with no notes (the file is replaced at the next save).
        }

        return new List<StickyData>();
    }

    public static void Save(List<StickyData> notes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(notes, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, true);
        }
        catch
        {
            // Read-only folder or disk full: the note stays on screen, it just is not kept.
        }
    }
}

// What the notes look like besides their colour: set from Tools > Sticky notes, shared by every note.
internal static class StickyStyle
{
    public static int FontSize = 10;
    public static string Family = "";      // empty = Segoe UI; the menu's own font when "Use the menu's font" is on
}

internal static class StickyPaper
{
    public sealed record Paper(string Name, Color Back, Color Head, Color Text);

    public static readonly string[] Names = { "Menu theme", "Yellow", "Mint", "Sky", "Pink", "Lavender" };

    public static Paper Get(int index)
    {
        switch (Math.Clamp(index, 0, 5))
        {
            case 1: return new Paper("Yellow", Color.FromArgb(255, 244, 163), Color.FromArgb(244, 224, 112), Color.FromArgb(52, 46, 10));
            case 2: return new Paper("Mint", Color.FromArgb(202, 241, 216), Color.FromArgb(160, 222, 184), Color.FromArgb(22, 52, 36));
            case 3: return new Paper("Sky", Color.FromArgb(198, 227, 250), Color.FromArgb(154, 202, 242), Color.FromArgb(18, 40, 64));
            case 4: return new Paper("Pink", Color.FromArgb(250, 207, 223), Color.FromArgb(243, 166, 198), Color.FromArgb(70, 20, 40));
            case 5: return new Paper("Lavender", Color.FromArgb(223, 213, 250), Color.FromArgb(193, 179, 242), Color.FromArgb(40, 28, 70));
            default:
            {
                Color back = StudioPalette.Back;
                Color accent = StudioPalette.Accent;
                Color head = Color.FromArgb(
                    (back.R * 3 + accent.R) / 4, (back.G * 3 + accent.G) / 4, (back.B * 3 + accent.B) / 4);

                return new Paper("Menu theme", back, head, StudioPalette.Text);
            }
        }
    }
}

// The list of files under the text: click opens, the cross removes, drag takes the file out.
internal sealed class StickyShelf : Control
{
    private const int RowHeight = 24;
    private static readonly Dictionary<string, Bitmap> Icons = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<string> files;
    private readonly ToolTip tip = new();
    private StickyPaper.Paper paper = StickyPaper.Get(1);
    private int hover = -1;
    private Point pressAt;
    private int pressed = -1;

    public event Action<string>? OpenRequested;
    public event Action? Changed;

    public StickyShelf(List<string> files)
    {
        this.files = files;
        DoubleBuffered = true;
        Cursor = Cursors.Default;
        Font = new Font("Segoe UI", 9f);
        ResizeRedraw = true;
    }

    public int WantedHeight => Math.Min(Math.Max(files.Count, 1), 4) * RowHeight + 4;

    public void SetPaper(StickyPaper.Paper value)
    {
        paper = value;
        Invalidate();
    }

    public void Reload() => Invalidate();

    private Rectangle RowRect(int i) => new(0, 2 + i * RowHeight, Width, RowHeight);

    private int RowAt(Point p) => p.Y < 2 ? -1 : (p.Y - 2) / RowHeight is var i && i < files.Count && i < 4 ? i : -1;

    private bool OverCross(int i, Point p) => i >= 0 && p.X >= Width - 24;

    private static Bitmap IconFor(string path)
    {
        string key = Path.GetExtension(path);

        if (key.Length == 0 || key.Equals(".exe", StringComparison.OrdinalIgnoreCase) || key.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            key = path;

        if (Icons.TryGetValue(key, out Bitmap? cached))
            return cached;

        Bitmap bitmap = new(16, 16);

        try
        {
            using Icon? icon = Directory.Exists(path) ? SystemIcons.Application : Icon.ExtractAssociatedIcon(path);

            if (icon != null)
            {
                using Graphics g = Graphics.FromImage(bitmap);
                g.DrawIcon(icon, new Rectangle(0, 0, 16, 16));
            }
        }
        catch
        {
            // No icon for it: an empty square.
        }

        Icons[key] = bitmap;
        return bitmap;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(paper.Back);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using SolidBrush text = new(paper.Text);
        using SolidBrush faint = new(Color.FromArgb(120, paper.Text));
        using Pen line = new(Color.FromArgb(50, paper.Text));
        g.DrawLine(line, 0, 0, Width, 0);

        if (files.Count == 0)
        {
            g.DrawString("Drop files or videos here", Font, faint, new Rectangle(2, 2, Width, RowHeight),
                new StringFormat { LineAlignment = StringAlignment.Center });
            return;
        }

        StringFormat format = new() { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        for (int i = 0; i < files.Count && i < 4; i++)
        {
            Rectangle row = RowRect(i);
            bool missing = !File.Exists(files[i]) && !Directory.Exists(files[i]);

            if (i == hover)
            {
                using SolidBrush back = new(Color.FromArgb(34, paper.Text));
                g.FillRectangle(back, row);
            }

            g.DrawImage(IconFor(files[i]), 2, row.Y + 4, 16, 16);

            using Font font = new(Font, missing ? FontStyle.Strikeout : FontStyle.Regular);
            g.DrawString(Path.GetFileName(files[i]) is { Length: > 0 } name ? name : files[i], font, missing ? faint : text,
                new Rectangle(24, row.Y, Width - 52, row.Height), format);

            if (i == hover)
                g.DrawString("×", Font, text, new Rectangle(Width - 24, row.Y, 22, row.Height),
                    new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        }

        if (files.Count > 4)
        {
            g.DrawString($"+{files.Count - 4} more", Font, faint,
                new Rectangle(Width - 80, Height - 14, 78, 14), new StringFormat { Alignment = StringAlignment.Far });
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        int now = RowAt(e.Location);

        if (now != hover)
        {
            hover = now;
            Cursor = now >= 0 ? Cursors.Hand : Cursors.Default;
            tip.SetToolTip(this, now >= 0 ? files[now] : "");
            Invalidate();
        }

        // Dragging a row out hands the file to whatever it is dropped on.
        if (e.Button == MouseButtons.Left && pressed >= 0 && pressed < files.Count &&
            (Math.Abs(e.X - pressAt.X) > 6 || Math.Abs(e.Y - pressAt.Y) > 6))
        {
            string path = files[pressed];
            pressed = -1;

            if (File.Exists(path) || Directory.Exists(path))
                DoDragDrop(new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        pressed = RowAt(e.Location);
        pressAt = e.Location;

        if (e.Button == MouseButtons.Right && pressed >= 0)
            ShowMenu(pressed, e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        int i = RowAt(e.Location);

        if (e.Button == MouseButtons.Left && i >= 0 && i == pressed)
        {
            if (OverCross(i, e.Location))
                Remove(i);
            else
                OpenRequested?.Invoke(files[i]);
        }

        pressed = -1;
    }

    private void Remove(int i)
    {
        files.RemoveAt(i);
        hover = -1;
        Changed?.Invoke();
        Invalidate();
    }

    private void ShowMenu(int i, Point at)
    {
        string path = files[i];
        ContextMenuStrip menu = new();

        menu.Items.Add("Open", null, (_, _) => OpenRequested?.Invoke(path));
        menu.Items.Add("Show in folder", null, (_, _) =>
        {
            try
            {
                Process.Start("explorer.exe", "/select,\"" + path + "\"")?.Dispose();
            }
            catch
            {
                // Explorer could not start.
            }
        });
        menu.Items.Add("Copy path", null, (_, _) => Clipboard.SetText(path));
        menu.Items.Add("Remove from note", null, (_, _) => Remove(i));
        menu.Closed += (_, _) => SynchronizationContext.Current?.Post(_ => menu.Dispose(), null);
        menu.Show(this, at);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            tip.Dispose();

        base.Dispose(disposing);
    }
}

internal sealed class StickyNoteForm : Form
{
    private const int Header = 26;
    private const int Grip = 7;

    private readonly StickyData data;
    private readonly TextBox box = new();
    private readonly StickyShelf shelf;
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 600 };
    private readonly Font icons = new("Segoe MDL2 Assets", 9f);
    private readonly Font titleFont = new("Segoe UI Semibold", 9f);

    private StickyPaper.Paper paper;
    private int expandedHeight;
    private int hoverButton = -1;

    /// <summary>A file reference was clicked: the owner decides how to open it (videos in the player).</summary>
    public event Action<string>? OpenRequested;

    public event Action? Changed;
    public event Action<StickyNoteForm>? DeleteRequested;
    public event Action<StickyNoteForm>? NewRequested;

    public StickyData Data => data;

    public StickyNoteForm(StickyData data, int opacityPercent)
    {
        this.data = data;
        paper = StickyPaper.Get(data.Color);
        expandedHeight = data.Height;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = data.OnTop;
        DoubleBuffered = true;
        AllowDrop = true;
        MinimumSize = new Size(170, Header + 6);
        Padding = new Padding(8, Header + 2, 8, 8);
        Opacity = Math.Clamp(opacityPercent, 40, 100) / 100.0;
        Size = new Size(Math.Max(data.Width, MinimumSize.Width), data.Collapsed ? Header + 6 : Math.Max(data.Height, 90));

        shelf = new StickyShelf(data.Files) { Dock = DockStyle.Bottom, Height = 28 };
        shelf.OpenRequested += path => OpenRequested?.Invoke(path);
        shelf.Changed += () =>
        {
            LayoutShelf();
            Touch();
        };

        box.Multiline = true;
        box.BorderStyle = BorderStyle.None;
        box.ScrollBars = ScrollBars.Vertical;
        box.AcceptsTab = true;
        box.Dock = DockStyle.Fill;
        box.Font = new Font(string.IsNullOrEmpty(StickyStyle.Family) ? "Segoe UI" : StickyStyle.Family, Math.Clamp(StickyStyle.FontSize, 8, 24));
        box.Text = data.Text;
        box.AllowDrop = true;
        box.TextChanged += (_, _) =>
        {
            data.Text = box.Text;
            Touch();
            Invalidate(new Rectangle(0, 0, Width, Header));
        };
        box.DragEnter += OnDragEnterFiles;
        box.DragDrop += OnDropFiles;
        box.KeyDown += OnBoxKeyDown;

        shelf.AllowDrop = true;
        shelf.DragEnter += OnDragEnterFiles;
        shelf.DragDrop += OnDropFiles;

        Controls.Add(box);
        Controls.Add(shelf);

        saveTimer.Tick += (_, _) =>
        {
            saveTimer.Stop();
            Changed?.Invoke();
        };

        ApplyPaper();
        LayoutShelf();
        ApplyCollapsed();
        PlaceOnScreen();

        // A change of the menu's theme or font shows on the notes at once.
        Theme.Configured += OnThemeChanged;
    }

    private void OnThemeChanged()
    {
        if (!IsDisposed && IsHandleCreated)
            BeginInvoke(new Action(ApplyStyle));
    }

    /// <summary>Colours and font again (the theme or the sticky note settings changed).</summary>
    public void ApplyStyle()
    {
        Font old = box.Font;
        string family = string.IsNullOrEmpty(StickyStyle.Family) ? "Segoe UI" : StickyStyle.Family;
        box.Font = new Font(family, Math.Clamp(StickyStyle.FontSize, 8, 24));
        old.Dispose();
        ApplyPaper();
    }

    // ---------------------------------------------------------------- layout and colours

    private void PlaceOnScreen()
    {
        Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;

        // A new note appears beside the pointer; an old one where it was left (if that screen still exists).
        bool known = data.X != int.MinValue &&
                     Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(data.X, data.Y, 60, 40)));

        Point at = known
            ? new Point(data.X, data.Y)
            : new Point(Math.Clamp(Cursor.Position.X + 20, work.Left, Math.Max(work.Left, work.Right - Width)),
                        Math.Clamp(Cursor.Position.Y + 20, work.Top, Math.Max(work.Top, work.Bottom - Height)));

        Location = at;
        data.X = at.X;
        data.Y = at.Y;
    }

    private void ApplyPaper()
    {
        paper = StickyPaper.Get(data.Color);
        BackColor = paper.Back;
        box.BackColor = paper.Back;
        box.ForeColor = paper.Text;
        shelf.SetPaper(paper);
        Invalidate();
    }

    private void LayoutShelf()
    {
        shelf.Height = shelf.WantedHeight;
        shelf.Reload();
    }

    private void ApplyCollapsed()
    {
        box.Visible = !data.Collapsed;
        shelf.Visible = !data.Collapsed;

        if (data.Collapsed)
        {
            expandedHeight = Math.Max(Height, expandedHeight);
            Height = Header + 6;
        }
        else
        {
            Height = Math.Max(expandedHeight, 90);
        }

        Invalidate();
    }

    private void Touch()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    public void SetOpacityPercent(int percent) => Opacity = Math.Clamp(percent, 40, 100) / 100.0;

    public void FocusText()
    {
        Activate();
        box.Focus();
        box.SelectionStart = box.TextLength;
    }

    // ---------------------------------------------------------------- the title bar

    private Rectangle ButtonRect(int i) => new(Width - 8 - (4 - i) * 23, 2, 22, Header - 4);

    private static readonly string[] ButtonTips = { "Keep on top", "Colour", "Fold", "Hide (it stays in Tools > Sticky notes)" };

    private int ButtonAt(Point p)
    {
        for (int i = 0; i < 4; i++)
        {
            if (ButtonRect(i).Contains(p))
                return i;
        }

        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using (SolidBrush head = new(paper.Head))
            g.FillRectangle(head, 0, 0, Width, Header);

        string first = data.Text.Split('\n', 2)[0].Trim();
        string title = first.Length > 0 ? first : "Note";

        using SolidBrush ink = new(paper.Text);
        using SolidBrush faint = new(Color.FromArgb(150, paper.Text));
        g.DrawString(title, titleFont, ink, new Rectangle(8, 0, Width - 8 - 4 * 23 - 8, Header),
            new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });

        string[] glyphs = { "", "", data.Collapsed ? "" : "", "" };

        for (int i = 0; i < 4; i++)
        {
            Rectangle r = ButtonRect(i);

            if (i == hoverButton)
            {
                using SolidBrush back = new(Color.FromArgb(40, paper.Text));
                g.FillRectangle(back, r);
            }

            bool dim = i == 0 && !data.OnTop;
            g.DrawString(glyphs[i], icons, dim ? faint : ink, r,
                new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        }

        using Pen border = new(Color.FromArgb(90, paper.Text));
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        int now = e.Y < Header ? ButtonAt(e.Location) : -1;

        if (now != hoverButton)
        {
            hoverButton = now;
            Invalidate(new Rectangle(0, 0, Width, Header));
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hoverButton = -1;
        Invalidate(new Rectangle(0, 0, Width, Header));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Y >= Header)
            return;

        int button = ButtonAt(e.Location);

        if (e.Button == MouseButtons.Right)
        {
            ShowMenu(e.Location);
            return;
        }

        if (button < 0)
        {
            if (e.Clicks == 2)
                ToggleCollapsed();
            else
                WindowDrag.Begin(this);

            return;
        }

        switch (button)
        {
            case 0:
                data.OnTop = !data.OnTop;
                TopMost = data.OnTop;
                break;

            case 1:
                data.Color = (data.Color + 1) % StickyPaper.Names.Length;
                ApplyPaper();
                break;

            case 2:
                ToggleCollapsed();
                break;

            case 3:
                data.Hidden = true;
                Touch();
                Hide();
                Changed?.Invoke();
                break;
        }

        Touch();
        Invalidate(new Rectangle(0, 0, Width, Header));
    }

    private void ToggleCollapsed()
    {
        if (!data.Collapsed)
            expandedHeight = Height;

        data.Collapsed = !data.Collapsed;
        ApplyCollapsed();
        Touch();
    }

    private void ShowMenu(Point at)
    {
        ContextMenuStrip menu = new();

        menu.Items.Add("New note", null, (_, _) => NewRequested?.Invoke(this));
        menu.Items.Add(data.OnTop ? "Stop keeping on top" : "Keep on top", null, (_, _) =>
        {
            data.OnTop = !data.OnTop;
            TopMost = data.OnTop;
            Touch();
            Invalidate();
        });

        ToolStripMenuItem colours = new("Colour");

        for (int i = 0; i < StickyPaper.Names.Length; i++)
        {
            int index = i;

            colours.DropDownItems.Add(new ToolStripMenuItem(StickyPaper.Names[i], null, (_, _) =>
            {
                data.Color = index;
                ApplyPaper();
                Touch();
            })
            { Checked = data.Color == i });
        }

        menu.Items.Add(colours);
        menu.Items.Add("Add a file...", null, (_, _) => AddFilesFromDialog());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Delete this note", null, (_, _) => DeleteRequested?.Invoke(this));
        menu.Closed += (_, _) => SynchronizationContext.Current?.Post(_ => menu.Dispose(), null);
        menu.Show(this, at);
    }

    // ---------------------------------------------------------------- files

    private void AddFilesFromDialog()
    {
        using OpenFileDialog dialog = new() { Multiselect = true, Title = "Add files to the note", Filter = LocalMedia.DialogFilter };

        if (dialog.ShowDialog() == DialogResult.OK)
            AddFiles(dialog.FileNames);
    }

    public void AddFiles(IEnumerable<string> paths)
    {
        bool added = false;

        foreach (string path in paths)
        {
            if (data.Files.Contains(path, StringComparer.OrdinalIgnoreCase))
                continue;

            data.Files.Add(path);
            added = true;
        }

        if (!added)
            return;

        LayoutShelf();
        Touch();
    }

    private static bool HasDroppedFiles(IDataObject? data) =>
        data != null && (data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.Bitmap));

    private void OnDragEnterFiles(object? sender, DragEventArgs e)
    {
        if (HasDroppedFiles(e.Data))
            e.Effect = DragDropEffects.Copy;
        else if (e.Data != null && e.Data.GetDataPresent(DataFormats.UnicodeText))
            e.Effect = DragDropEffects.Copy;
    }

    protected override void OnDragEnter(DragEventArgs e) => OnDragEnterFiles(this, e);

    protected override void OnDragDrop(DragEventArgs e) => OnDropFiles(this, e);

    private void OnDropFiles(object? sender, DragEventArgs e)
    {
        if (e.Data == null)
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            AddFiles(paths);
            return;
        }

        if (e.Data.GetData(DataFormats.Bitmap) is Bitmap picture)
        {
            AddPicture(picture);
            return;
        }

        // Text dropped on the note (not on the text box itself) goes at the end.
        if (sender != box && e.Data.GetData(DataFormats.UnicodeText) is string text)
        {
            box.AppendText((box.TextLength > 0 ? Environment.NewLine : "") + text);
        }
    }

    // A picture that is not a file (copied from a web page, a screenshot) is saved next to the notes.
    private void AddPicture(Image picture)
    {
        Directory.CreateDirectory(StickyStore.MediaFolder);
        string path = Path.Combine(StickyStore.MediaFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4] + ".png");
        picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        AddFiles(new[] { path });
    }

    // Ctrl + V with files or a picture on the clipboard attaches them instead of pasting text.
    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (!(e.Control && e.KeyCode == Keys.V))
            return;

        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                AddFiles(Clipboard.GetFileDropList().Cast<string>());
                e.SuppressKeyPress = true;
            }
            else if (Clipboard.ContainsImage() && !Clipboard.ContainsText())
            {
                using Image? picture = Clipboard.GetImage();

                if (picture != null)
                    AddPicture(picture);

                e.SuppressKeyPress = true;
            }
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // The clipboard was busy: paste as usual.
        }
    }

    // ---------------------------------------------------------------- moving and resizing

    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x84;

        if (m.Msg == WM_NCHITTEST && !data.Collapsed)
        {
            Point p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            bool left = p.X < Grip, right = p.X >= Width - Grip, top = p.Y < 3, bottom = p.Y >= Height - Grip;

            int hit = (left, right, top, bottom) switch
            {
                (true, _, true, _) => 13,
                (_, true, true, _) => 14,
                (true, _, _, true) => 16,
                (_, true, _, true) => 17,
                (true, _, _, _) => 10,
                (_, true, _, _) => 11,
                (_, _, true, _) => 12,
                (_, _, _, true) => 15,
                _ => 0
            };

            if (hit != 0)
            {
                m.Result = (IntPtr)hit;
                return;
            }
        }

        base.WndProc(ref m);
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        Remember();
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);

        if (Visible)
            Remember();
    }

    private void Remember()
    {
        data.X = Left;
        data.Y = Top;
        data.Width = Width;

        if (!data.Collapsed)
        {
            data.Height = Height;
            expandedHeight = Height;
        }

        Touch();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Invalidate();
    }

    // Closing the form by Alt + F4 only hides it; the note is removed by "Delete".
    protected override bool ShowWithoutActivation => false;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x80; // WS_EX_TOOLWINDOW: no taskbar button, not in Alt + Tab
            return p;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Theme.Configured -= OnThemeChanged;
            saveTimer.Dispose();
            icons.Dispose();
            titleFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
