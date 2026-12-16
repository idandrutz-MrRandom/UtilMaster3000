using System.IO;

namespace UtilMaster3000;

// ======================================================
// MENU WINDOW  (the general system for a window in the menu's style)
// Every pop-up window of the program starts from this instead of being built from the ground up:
//
//   internal sealed class MyWindow : MenuWindow
//   {
//       public MyWindow() : base("My window", new Size(440, 300))
//       {
//           Rows.Row("Name", Rows.Text("hello"));                      // label + control
//           ThemedDropDown mode = Rows.Drop("Mode", new[] { "A", "B" }, 0, i => { });
//           Rows.Slider("Size", 1, 10, 5, v => live.Request(), done: Save);   // v while dragging, done on release
//           Rows.Toggle("Extras", "Shadow", true, on => { });  Rows.Field("Title", "x", text => { });
//           (slow work that follows a drag, e.g. a picture: LatestWins in UI/LatestWins.cs)
//           Rows.Head("MORE"); Rows.Hint("A short grey note that wraps.");
//           Place(Rows.Table);                                        // puts the rows in the window
//           Footer(Primary("Ok", Accept), Secondary("Cancel", Cancel));
//       }
//   }
//
// What it gives for free: the menu's colours, font and frame (and the editor's own look when MenuSkin.Look is set),
// scrolling + fitting to a small screen (DialogFit), a live re-skin when the menu's theme changes, rows that scale with
// the text size, a bottom button bar, and a folder picker / file-name cleaner. A window only writes what is its own.
// ======================================================

internal abstract class MenuWindow : Form
{
    /// <summary>The label + control rows of the window (see RowBuilder).</summary>
    protected RowBuilder Rows { get; }

    private FlowLayoutPanel? footer;

    private const int FooterHeight = 52;

    /// <summary>Where a dialog's content goes (it scrolls); for absolutely placed controls use Body.Controls.Add. Null in a tool window.</summary>
    protected Panel Body { get; } = null!;

    /// <param name="title">Window title.</param>
    /// <param name="design">The size the content was laid out for; a smaller screen gets a scroll bar.</param>
    /// <param name="dialog">True: a fixed modal-style dialog. False: a resizable tool window.</param>
    protected MenuWindow(string title, Size design, bool dialog = true)
    {
        Text = title;
        ShowInTaskbar = false;
        KeyPreview = true;

        if (dialog)
        {
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            // The content scrolls inside Body (on a small screen the window shrinks to fit); the button bar stays put below it.
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(design.Width, Math.Max(300, area.Width - 60)), Math.Min(design.Height, Math.Max(240, area.Height - 100)));
            // (no minimum width: when the upright scrollbar appeared, a full-width minimum pushed the right edge out of view)
            Body = new SteadyPanel { Dock = DockStyle.Fill, AutoScroll = true, AutoScrollMinSize = new Size(0, design.Height - FooterHeight) };
            Controls.Add(Body);
        }
        else
        {
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.Manual;
            ClientSize = design;
        }

        Rows = new RowBuilder(this);
        Restyle();
        Theme.Configured += OnThemeChanged;
    }

    /// <summary>Colours and font again; override to restyle your own controls too (call base first).</summary>
    protected virtual void Restyle()
    {
        BackColor = MenuSkin.Back;
        ForeColor = MenuSkin.Text;
        Font = MenuSkin.Font(9f);
        Invalidate(true);

        if (Body != null)
            DarkScroll.Apply(Body);
    }

    private void OnThemeChanged()
    {
        if (!IsDisposed && IsHandleCreated)
            BeginInvoke(new Action(Restyle));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Theme.Configured -= OnThemeChanged;
        base.OnFormClosed(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && CloseOnEscape)
        {
            if (Modal)
                DialogResult = DialogResult.Cancel;
            else
                Close();

            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected virtual bool CloseOnEscape => true;

    // ---------------------------------------------------------------- buttons

    /// <summary>The main button of the window (outlined in the accent colour).</summary>
    protected static MenuButton Primary(string text, Action click) => Make(text, click, true);

    protected static MenuButton Secondary(string text, Action click) => Make(text, click, false);

    private static MenuButton Make(string text, Action click, bool primary)
    {
        MenuButton b = new() { Text = text, Height = 30, AutoSize = true, Margin = new Padding(6, 0, 0, 0), Primary = primary };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>The usual end of a dialog: a Cancel button and the main button on the right.</summary>
    protected void Footer(MenuButton main, MenuButton? cancel = null)
    {
        cancel ??= Secondary("Cancel", () => DialogResult = DialogResult.Cancel);
        Footer(new[] { main, cancel }, rightToLeft: true);
    }

    /// <summary>A bar of buttons along the bottom. RightToLeft puts the first one at the right edge.</summary>
    protected void Footer(IEnumerable<MenuButton> buttons, bool rightToLeft = false)
    {
        footer?.Dispose();
        footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = MenuSkin.Scale(52),
            FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Padding = new Padding(16, 10, 16, 0)
        };

        foreach (MenuButton b in buttons)
            footer.Controls.Add(b);

        Controls.Add(footer);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowLook.Apply(this);
    }

    /// <summary>A row to pick a colour of one's own ("#RRGGBB", empty = the theme's): live while picking, then remembered.</summary>
    protected void ColourRow(string label, Func<string> get, Action<string> set, Color theme, Action live, Action changed)
    {
        FlowLayoutPanel line = new() { WrapContents = false };
        MenuButton pick = Secondary("Pick...", () =>
        {
            string before = get();
            Color start = before.Length > 0 ? ColorTranslator.FromHtml(before) : theme;
            Color? chosen = LiveColorPicker.Pick(this, label, start, c => { set(ColorTranslator.ToHtml(c)); live(); });
            set(chosen is Color c ? ColorTranslator.ToHtml(c) : before);
            changed();
        });
        MenuButton reset = Secondary("Theme's", () => { set(""); changed(); });
        line.Controls.Add(pick);
        line.Controls.Add(reset);
        Rows.Row(label, line, 40);
    }

    /// <summary>Puts a control (usually Rows.Table) at the top of the window, above the footer.</summary>
    protected void Place(Control content)
    {
        content.Dock = DockStyle.Top;
        (Body ?? (Control)this).Controls.Add(content);
        content.BringToFront();
    }

    // ---------------------------------------------------------------- small helpers

    /// <summary>A file name without the characters Windows does not allow.</summary>
    public static string CleanName(string text, string fallback)
    {
        string clean = string.Concat(text.Trim().Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        return clean.Length == 0 ? fallback : clean;
    }

    /// <summary>A long path shortened from the left so its end (the part that matters) shows.</summary>
    public static string Shorten(string path, int max = 38) => path.Length > max ? "..." + path[^(max - 3)..] : path;
}

// ======================================================
// A SCROLLING PANEL THAT STAYS WHERE YOU LEFT IT. Windows Forms scrolls to whatever takes the focus, so coming back to a
// window (from the desktop, from a list that closed) jumped to the top, as if it had been loaded again. Only the Tab key
// scrolls to what it moves to.
// ======================================================

internal sealed class SteadyPanel : Panel
{
    protected override Point ScrollToControl(Control activeControl) =>
        GetKeyState(0x09 /* Tab */) < 0 ? base.ScrollToControl(activeControl) : DisplayRectangle.Location;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkScroll.Apply(this);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetKeyState(int key);
}

// The bars of a scrolling panel in the menu's colours (dark when the theme is dark) instead of Windows' white ones.
//   DarkScroll.Apply(panel);   (again when the theme changes)
internal static class DarkScroll
{
    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr handle, string appName, string? idList);

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern int SetPreferredAppMode(int mode);

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#136")]
    private static extern void FlushMenuThemes();

    private static int mode = -1;

    public static void Apply(Control control)
    {
        if (!control.IsHandleCreated)
            return;

        bool dark = MenuSkin.Back.GetBrightness() < 0.5f;

        // (Windows draws the dark bars only for a program that has said it allows them: 2 = dark, 0 = as the system)
        if (mode != (dark ? 2 : 0))
        {
            mode = dark ? 2 : 0;

            try
            {
                SetPreferredAppMode(mode);
                FlushMenuThemes();
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
            {
            }
        }

        SetWindowTheme(control.Handle, dark ? "DarkMode_Explorer" : "Explorer", null);
    }
}

// ======================================================
// A QUESTION WITH BUTTONS in the menu's style:  int pick = ChoiceWindow.Ask(this, "Save?", "Save your work first?", "Save", "Don't save", "Cancel");
// Returns the index of the button pressed (the first one is the main button), or -1 when the window is closed with Esc.
// ======================================================

internal sealed class ChoiceWindow : MenuWindow
{
    public int Chosen { get; private set; } = -1;

    private ChoiceWindow(string title, string text, string[] buttons) : base(title, new Size(480, 190))
    {
        Rows.Hint(text, 80);
        Place(Rows.Table);

        List<MenuButton> list = new();

        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            Action click = () =>
            {
                Chosen = index;
                DialogResult = DialogResult.OK;
            };

            list.Add(i == 0 ? Primary(buttons[i], click) : Secondary(buttons[i], click));
        }

        Footer(list, rightToLeft: true);
    }

    public static int Ask(IWin32Window? owner, string title, string text, params string[] buttons)
    {
        using ChoiceWindow window = new(title, text, buttons);
        window.ShowDialog(owner);
        return window.Chosen;
    }
}

// ======================================================
// ROW BUILDER  (label + control rows in the menu's style)
// One builder per window (MenuWindow.Rows) or per tab (call Begin() to start again, End(parent) to show it).
// ======================================================

internal sealed class RowBuilder
{
    private readonly Control owner;
    private readonly int labelWidth;
    private readonly Padding padding;

    public TableLayoutPanel Table { get; private set; } = null!;

    public RowBuilder(Control owner, int labelWidth = 110, Padding? padding = null)
    {
        this.owner = owner;
        this.labelWidth = labelWidth;
        this.padding = padding ?? new Padding(16, 14, 16, 0);
        Begin();
    }

    /// <summary>Starts a fresh table (the old one, if it was shown, is the caller's to remove).</summary>
    public TableLayoutPanel Begin()
    {
        Table = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, Padding = padding };
        Table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelWidth + MenuSkin.TextPercent - 100));
        Table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return Table;
    }

    private static Color Quiet => Theme.Mix(MenuSkin.Back, MenuSkin.Text, 0.7f);

    /// <summary>A label on the left and the control on the right.</summary>
    public T Row<T>(string label, T control, int height = 34) where T : Control
    {
        Table.RowStyles.Add(new RowStyle(SizeType.Absolute, MenuSkin.Scale(height)));
        Table.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, Table.RowCount);
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(0, 3, 0, 3);
        Table.Controls.Add(control, 1, Table.RowCount++);
        return control;
    }

    /// <summary>A control over the full width.</summary>
    public T Wide<T>(T control, int height) where T : Control
    {
        Table.RowStyles.Add(new RowStyle(SizeType.Absolute, MenuSkin.Scale(height)));
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(0, 2, 0, 2);
        Table.Controls.Add(control, 0, Table.RowCount);
        Table.SetColumnSpan(control, 2);
        Table.RowCount++;
        return control;
    }

    /// <summary>A small accent-coloured section title.</summary>
    public void Head(string text) =>
        Wide(new Label { Text = text, TextAlign = ContentAlignment.BottomLeft, Font = MenuSkin.Font(8.5f, FontStyle.Bold), ForeColor = MenuSkin.Accent }, 28);

    /// <summary>A grey note that wraps (give it enough height for its lines).</summary>
    public Label Hint(string text, int height = 52) =>
        Wide(new Label { Text = text, ForeColor = Quiet }, height);

    /// <summary>A line of text in the strong colour (a result, a summary).</summary>
    public Label Note(string text, int height = 28) =>
        Wide(new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft, ForeColor = MenuSkin.Strong }, height);

    // ---------------------------------------------------------------- controls (they make the control; Row puts it in)

    public static ThemedDropDown MakeDrop(IEnumerable<string> items, int selected, int height = 26)
    {
        ThemedDropDown d = new() { Height = height, Font = MenuSkin.Font(9f), MenuLook = true };
        d.Items.AddRange(items);
        d.SelectedIndex = Math.Max(0, selected);
        return d;
    }

    /// <summary>A drop-down in a row; chosen runs with the new index.</summary>
    public ThemedDropDown Drop(string label, IEnumerable<string> items, int selected, Action<int> chosen)
    {
        ThemedDropDown d = MakeDrop(items, selected);
        d.SelectedIndexChanged += (_, _) => chosen(d.SelectedIndex);
        return Row(label, d, 36);
    }

    /// <summary>A slider in a row; set runs while it moves (live), done once when it is let go (save, final picture).</summary>
    public FlatSlider Slider(string label, int min, int max, int value, Action<int> set, Func<int, string>? format = null, Action? done = null)
    {
        FlatSlider s = new() { Minimum = min, Maximum = max, Value = value, Format = format ?? (v => v.ToString()), BackColor = MenuSkin.Back, ForeColor = MenuSkin.Text, AccentColor = MenuSkin.Accent };
        s.ValueChanged += (_, _) => set(s.Value);

        if (done != null)
            s.Committed += (_, _) => done();

        return Row(label, s, 32);
    }

    /// <summary>A tick box in a row; set runs with the new state.</summary>
    public CheckBox Toggle(string label, string text, bool on, Action<bool> set)
    {
        CheckBox c = Check(text, on);
        c.CheckedChanged += (_, _) => set(c.Checked);
        return Row(label, c);
    }

    /// <summary>A text box in a row; set runs on every key.</summary>
    public TextBox Field(string label, string text, Action<string> set)
    {
        TextBox t = Text(text);
        t.TextChanged += (_, _) => set(t.Text);
        return Row(label, t);
    }

    /// <summary>A one-line text box in the menu's colours.</summary>
    public static TextBox Text(string text) => new()
    {
        Text = text,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = MenuSkin.Raised,
        ForeColor = MenuSkin.Strong
    };

    public static CheckBox Check(string text, bool on) => new() { Text = text, Checked = on, AutoSize = false };

    /// <summary>A path with a Change... button that opens the folder chooser; Path holds the choice.</summary>
    public FolderPick Folder(string label, string path, string description) => Row(label, new FolderPick(path, description));
}

/// <summary>A folder shown shortened, with a Change... button (a part of RowBuilder).</summary>
internal sealed class FolderPick : Panel
{
    private readonly Label shown = new() { AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly string description;

    public string Path { get; private set; }

    public FolderPick(string path, string description)
    {
        Path = path;
        this.description = description;
        shown.Text = MenuWindow.Shorten(path);

        MenuButton change = new() { Text = "Change...", Height = 30, AutoSize = true, Dock = DockStyle.Right };
        change.Click += (_, _) => Choose();

        Controls.Add(shown);
        Controls.Add(change);
    }

    private void Choose()
    {
        using FolderBrowserDialog dialog = new() { Description = description, SelectedPath = Path };

        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            return;

        Path = dialog.SelectedPath;
        shown.Text = MenuWindow.Shorten(Path);
    }
}
