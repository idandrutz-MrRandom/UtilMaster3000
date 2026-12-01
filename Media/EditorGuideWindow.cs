namespace UtilMaster3000;

// ======================================================
// EDITOR GUIDE WINDOW
// A short manual for the video editor, in the menu's own style: where things are, how to edit, the keys, how to arrange
// the window, how to save and export. It opens from the Guide button in the editor's top bar (or F1) and wears the
// editor's look. Plain text only: nothing is downloaded.
//
//   Each page is a list of (title, text) sections; a key page is a list of (keys, what it does) lines.
// ======================================================

internal sealed class EditorGuideWindow : MenuWindow
{
    private static readonly string[] Pages = { "Start", "Editing", "Keys", "Panels", "Save and export" };

    private static readonly (string Title, string Text)[] Start =
    {
        ("THE WINDOW", "The editor has four parts. On the left are the tools, with tabs for Media, Audio, Text, Stickers, Effects, Trans. (transitions) and Filters. " +
                       "In the middle is the player, with the mixer strip under it. On the right are the details of what is selected. The timeline runs along the bottom."),
        ("ADD SOMETHING", "Media tab: Import... (Ctrl + O) takes your own videos, pictures and sounds. Click a tile to put it at the playhead, or drag it onto the timeline. " +
                          "The Audio, Text and Stickers tabs work the same way. Effects, Trans. and Filters apply a look to the selected clip."),
        ("SEE IT", "Space plays and stops. The picture you see when stopped is the exact finished frame (filters, effects, text and all). While it plays you see " +
                   "the layers live; filters and effects only show once you stop. Stopping keeps the frame that was on show."),
        ("SMOOTH PLAYBACK", "The editor makes a small, light copy of each video in the background so scrubbing and playing stay smooth and the colours match when you stop. " +
                            "Your files are never changed. The first seconds of a new clip may look a little paler until its copy is ready.")
    };

    private static readonly (string Title, string Text)[] Editing =
    {
        ("THE TIMELINE", "Lanes from the top: overlays, text, stickers, the main video, then sound. Click a clip to select it and see its details on the right. " +
                         "Drag a clip left or right to move it, or up and down to another lane. Dragging above the top lane makes a new layer."),
        ("CUT AND TRIM", "S (or Ctrl + B) splits the selected clip at the playhead. Q cuts the start of the clip off up to the playhead, W cuts the end. " +
                         "Drag a clip's edge to trim it (it snaps to the other clips). Trim... in the right-click menu opens a window with the clip's whole length, " +
                         "and a trim can always be widened again. Delete removes the clip and the gap closes."),
        ("RIGHT-CLICK A CLIP", "Trim..., Detach audio (the sound becomes its own clip), Freeze frame, and Play backwards (or forwards)."),
        ("THE DETAILS PANEL", "Video / Basic: size, position, rotation, opacity and flip. Audio: volume, fades and volume parts (louder or quieter stretches). " +
                              "Speed: 0.25x to 4x. Animation: in and out. Adjust: brightness, contrast and colour. Text: the words, font and style. " +
                              "With nothing selected the panel shows the Project tab."),
        ("TRANSITIONS", "Transitions go between two clips on the main lane. Pick one in the Trans. tab; the little diamond on the timeline between the clips is where it sits."),
        ("TEXT AND CAPTIONS", "Text tab: pick a style to add text at the playhead. Auto captions listens to the clip and writes what is said as text clips; " +
                              "it uses the speech recogniser that comes with Windows, so check the words (select a caption to fix it)."),
        ("UNDO", "Ctrl + Z undoes, Ctrl + Y (or Ctrl + Shift + Z) redoes, as many steps as you need.")
    };

    private static readonly (string Keys, string Does)[] KeyList =
    {
        ("Space", "Play / stop"),
        ("Left / Right", "Step 1 s (Shift: 5 s, Ctrl: one frame)"),
        ("Home / End", "Go to the start / the end"),
        ("S or Ctrl + B", "Split the selected clip at the playhead"),
        ("Q / W", "Cut the start / the end of the clip up to the playhead"),
        ("Delete", "Remove the selected clip"),
        ("Ctrl + D", "Duplicate the selected clip"),
        ("Ctrl + Z / Ctrl + Y", "Undo / redo"),
        ("+ / -", "Zoom the timeline in / out"),
        ("\\", "Fit the whole project in the timeline"),
        ("Ctrl + O", "Import files"),
        ("Ctrl + S", "Save the project (.umedit)"),
        ("Ctrl + E", "Export"),
        ("F11", "Windowed fullscreen"),
        ("F", "Fullscreen player (only the picture; move the mouse for the controls)"),
        ("Esc", "Back to the normal window"),
        ("F1", "This guide"),
        ("Alt + drag a panel", "Move the panel to another edge of the window")
    };

    private static readonly (string Title, string Text)[] Panels =
    {
        ("MOVE PANELS", "Hold Alt and drag the timeline, the tools or the details toward an edge of the window. The window rearranges live while you drag, " +
                        "and letting go keeps it. Esc while dragging puts everything back."),
        ("RESIZE", "Drag the thin bar between two panels to make one wider or taller. The sizes are remembered."),
        ("HIDE OR ARRANGE", "Style > Layout puts each panel on the left, right, top or bottom, changes their order, or hides them."),
        ("THE LOOK", "Style (top bar) changes the colours, font, corners, frame, a picture or video behind the panels, and your own pictures for buttons. " +
                     "Anything left alone follows the menu. Save this look... keeps it in a file you can load later."),
        ("WINDOW MODES", "Window, Windowed fullscreen (F11) and Fullscreen player (F) are the buttons in the top bar.")
    };

    private static readonly (string Title, string Text)[] Saving =
    {
        ("SAVE YOUR WORK", "Ctrl + S saves the project as a .umedit file, and Ctrl + O or the Project tab opens one. Closing with changes asks whether to save first."),
        ("EXPORT", "Export (top bar, or Ctrl + E) makes the finished video from the whole timeline: pick MP4, GIF or MP3, the quality and a size limit if you need one."),
        ("COMPRESS", "Compress makes the file smaller. Normal, Medium and Extreme trade quality for size; stretches marked to keep their quality stay sharp."),
        ("GOOD TO KNOW", "Filters, effects and animations are drawn by the export and in the paused picture, not while playing. " +
                         "Transitions only work on the main lane. The preview copies are temporary files and are cleaned up for you.")
    };

    private readonly TabStrip tabs = new();
    private readonly Panel body = new() { AutoScroll = true };
    private int builtWidth;
    private readonly System.Windows.Forms.Timer rewrap = new() { Interval = 120 };

    public EditorGuideWindow(Form editor) : base("Video editor guide", new Size(560, 620), dialog: false)
    {
        MinimumSize = new Size(420, 380);
        Rectangle area = Screen.FromControl(editor).WorkingArea;
        ClientSize = new Size(560, Math.Min(660, area.Height - 120));
        Location = new Point(Math.Max(area.Left, Math.Min(editor.Left + 60, area.Right - Width)), area.Top + 50);

        tabs.Dock = DockStyle.Top;
        tabs.Height = 32;
        tabs.SetTabs(Pages);
        tabs.SelectedChanged += _ => ShowPage();

        body.Dock = DockStyle.Fill;
        body.Padding = new Padding(8, 4, 8, 8);

        Controls.Add(body);
        Footer(new[] { Secondary("Close", Close) });
        Controls.Add(tabs);

        // The text wraps to the window, so a resize builds the page again (once it has settled).
        rewrap.Tick += (_, _) =>
        {
            rewrap.Stop();

            if (body.ClientSize.Width != builtWidth)
                ShowPage();
        };

        body.SizeChanged += (_, _) =>
        {
            rewrap.Stop();
            rewrap.Start();
        };

        ShowPage();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        rewrap.Stop();
        rewrap.Dispose();
        base.OnFormClosed(e);
    }

    protected override void Restyle()
    {
        base.Restyle();

        if (body != null && tabs != null)
            ShowPage();
    }

    // ---------------------------------------------------------------- pages

    private void ShowPage()
    {
        body.SuspendLayout();

        foreach (Control old in body.Controls.Cast<Control>().ToList())
        {
            body.Controls.Remove(old);
            old.Dispose();
        }

        builtWidth = body.ClientSize.Width;
        RowBuilder rows = new(body, 150, new Padding(4, 0, 8, 0));
        int width = Math.Max(240, builtWidth - rows.Table.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);

        switch (tabs.SelectedIndex)
        {
            case 0: Sections(rows, Start, width); break;
            case 1: Sections(rows, Editing, width); break;
            case 2: KeyPage(rows, width); break;
            case 3: Sections(rows, Panels, width); break;
            default: Sections(rows, Saving, width); break;
        }

        body.Controls.Add(rows.Table);
        body.ResumeLayout(true);
        body.AutoScrollPosition = Point.Empty;
    }

    private void Sections(RowBuilder rows, (string Title, string Text)[] list, int width)
    {
        foreach ((string title, string text) in list)
        {
            rows.Head(title);
            Paragraph(rows, text, width);
        }
    }

    private void KeyPage(RowBuilder rows, int width)
    {
        rows.Head("KEYS AND SHORTCUTS");
        Font font = MenuSkin.Font(9f);
        int room = Math.Max(120, width - 150 - MenuSkin.Scale(8));

        foreach ((string keys, string does) in KeyList)
        {
            int height = Math.Max(MenuSkin.Scale(28), Measure(does, font, room) + MenuSkin.Scale(10));

            rows.Row(keys, new Label { Text = does, ForeColor = MenuSkin.Text, TextAlign = ContentAlignment.MiddleLeft }, 28);

            // Row() makes the left label itself: the keys go in bold, strong colour; the row is as tall as the text needs.
            if (rows.Table.GetControlFromPosition(0, rows.Table.RowCount - 1) is Label left)
            {
                left.Font = MenuSkin.Font(9f, FontStyle.Bold);
                left.ForeColor = MenuSkin.Strong;
            }

            rows.Table.RowStyles[rows.Table.RowCount - 1].Height = height;
        }
    }

    private static void Paragraph(RowBuilder rows, string text, int width)
    {
        Font font = MenuSkin.Font(9f);
        Label label = new() { Text = text, ForeColor = MenuSkin.Text, Font = font };
        rows.Wide(label, Measure(text, font, width) + MenuSkin.Scale(12));
    }

    // The height the text needs at the given width.
    private static int Measure(string text, Font font, int width) =>
        TextRenderer.MeasureText(text, font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
}
