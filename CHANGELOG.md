# Update log

Newest first. Each version is a "## version - date" heading followed by "- " lines;
this file is built into the program and shown in About > Updates > Update log.

## 1.0.3 - 2026-11-26
- Changed: the video editor's maximise / restore animation starts the moment you click when you change back to the state you were just in (its picture is remembered, as long as nothing in the window changed since), and it lasts about as long as the window needs to change, so it does not finish early and wait; the first change after you edit something still takes the slower way
- New: Setup > Disable Caps Lock: the Caps Lock key does nothing in any program while the program runs (the light never comes on and you never type IN CAPITALS by accident); if Caps Lock is on when you turn it on it is switched off once; remembered across restarts
- Changed: less memory from the helper programs: yt-dlp (a Python program that holds 60 - 80 MB each while it works) has its idle memory handed back to Windows every 30 seconds (and ffmpeg too while you are away), and UtilTube prepares one video ahead at a time instead of two, so one yt-dlp fewer runs at once
- Fixed: UtilTube flashed the bare background picture for a moment when you switched pages (for example Playlists to Downloads), and the sidebar highlight lagged behind the click; a page now changes with nothing painted in between and the sidebar answers at once
- Changed: UtilTube thumbnails are no longer read and decoded from disk on the window's thread while it paints (a page with hundreds of videos used to make the window wait for all of them); they load in the background and appear as they arrive, so switching pages and scrolling stay smooth
- Fixed: dragging the video editor's tools or details panel narrow no longer garbles the tabs (the words get smaller, then end in "..."), the panels can not be made narrower than their tabs and rows need, and the window repaints step by step while the bar moves
- Changed: the program's reusable interface parts (tab strip, panel bar, window animations) now live in a separate UI kit project, UtilMaster3000.Ui, that draws with the menu's look; nothing looks different, it is the base for new windows and controls: a KitControl base class (repaints itself when the look changes), drawing helpers, a catalog of components found by attributes, a gallery window and a guide written for whoever adds to it (docs/UI-LIBRARY.md)
- New: the video editor now scales with its window: maximised on a big screen everything (text, buttons, tiles, the timeline's lanes, the panels) is bigger in proportion, in a small window smaller (5 % steps, from 85 % to 180 %); the Text size in Style still multiplies on top
- Fixed: the video editor glitched when it opened or was maximised (a black block of the wrong size, old pieces of the window showing). It now opens built and painted first and fades in, and maximise and restore (the middle button, double-click on the bar) now grow a picture of the window into the new one at the screen's refresh rate, with no half-drawn pieces; the open and close fades of the editor, UtilTube and the player also last a little longer and no longer end in a visible jump
- New: video editor Guide button (or F1): a short manual in the menu's style with pages for the window, editing, all the keys, arranging the panels, and saving / exporting
- Changed: video editor panels rearrange live: hold Alt and drag a panel, a short message at the bottom says what to do (while Alt is held and during the drag), and the window follows the mouse to the nearest edge as you go (Esc puts everything back); every change, also from Style > Layout, cross-fades instead of jumping, at the menu's animation speed
- New: Tools > Sticky notes: floating notes (Ctrl + Alt + N) you can drag, resize and fold; type text and drop files, videos or pictures on them as references (click to open, drag out to use elsewhere)
- New: Tools > Video editor is now laid out like CapCut: tool tabs (media, audio, text, stickers, effects, transitions, filters), a player that shows the exact finished picture, a details panel (video, audio, speed, animation, adjust, text) and a multi-lane timeline (overlays, text, stickers, main video, sound) where you can drag clips between lanes to layer them
- New: video editor features: 14 filters with strength, 11 effects, 21 transitions, in / out animations, colour adjustments, green screen, picture-in-picture, rotation and opacity, stickers and your own pictures, text styles with fonts, auto captions from the clip's speech, picture shapes (16:9, 9:16, 1:1 ...), freeze frame, detach audio, speed up to 4x and backwards, snapshots
- New: video editor timeline zoom control at the right end of the ruler (- , a slider and +; the wheel over the ruler or Ctrl + wheel also zooms)
- Better: dragging in the editor is live: a clip follows the mouse along its lane while you drag (the others make room and the preview updates, one undo undoes it), and the bars between the panels resize them as you drag
- Better: much less memory: the program gives freed memory back by itself while you are away (not during a recording or a playing video); the video editor no longer opens its player until you press Play (about 90 MB less while editing) and lets go of it after 20 seconds of pause; big clips play from a small 480p copy made in the background (Setup > Video editor > Smooth preview); the video windows draw without the graphics card (Light video windows); UtilTube frees the thumbnails it drops; Store apps are looked up once every three days instead of at every start
- New: video editor volume mixer under the player: the selected clip's (else the sound under the playhead) Volume slider 0 - 200 %, Mute / Unmute, and a level meter in dB for the whole mix at the playhead
- New: video editor louder / quieter parts: in Audio a part of a clip can be made louder or quieter (start, end, 0 - 400 %), shown as an orange / blue bar on the clip; kept when splitting, in the meter and in the export
- Better: one shared window system (MenuWindow / RowBuilder) now builds the Export, Compress, Trim and Style windows, so their rows, buttons, scrolling and menu look come from one place (and the Export / Compress / Trim buttons stay in view when the window is small); memory.log also notes memory and helper programs every two minutes while in use
- Better: the line at the bottom of the menu ("Letter conversion En -> Ru: OFF") is hidden while the conversion is off, and shows only when it is running (or while you set a shortcut)
- Better: dragging the editor's window edge or a panel's bar now redraws and re-wraps the panels live, and the Trim window's two pictures follow its sliders while you drag
- New (for developers): LatestWins (UI/LatestWins.cs) runs slow work while dragging from the newest values, and MenuWindow rows gained Toggle, Field and a slider release callback
- Fixed: the video editor is now a normal Windows window: drag it by its title bar (Windows moves it), snap it to screen edges and corners, Win + arrow keys, maximise / restore from the button or a double click (the taskbar stays visible), resize from every edge and corner, minimise from the taskbar button
- Fixed: playing after dragging a clip's edge could show one still frame and never play; a player that has not finished opening is now started again, a paused player is told to play when it falls behind, and the exact picture can no longer cover a playing video
- Fixed: the editor's picture changed colour (more saturated) when the video stopped, because the paused picture was turned into RGB with the wrong colour matrix; it now matches what the player showed
- Fixed: a playing video looked lighter and paler than the same video paused (the editor's player reads every video as full-range, so normal HD video came out washed out; measured on a real clip). The small copy the editor plays (Smooth preview) is now written in the way the player reads it, so playing matches the paused picture (copies made before are made again once, in the background). Every video now gets this copy, small ones too (it is never bigger than the video). The paused picture also no longer sends a plain video through RGBA and back (that shifted the colours a little); measured on a real clip in the editor, the paused and playing pictures now differ by under one level per colour. Checked with colour bars and a grey ramp: the player shows the copy's colours exactly
- Fixed: stopping the editor's video moved the picture on to the next frame; it now stays on the frame that was on show (measured on a counting test video: the player and the stopped picture hold the same frame)
- New: the video editor fades out smoothly when closed, like the UtilTube player (it follows the menu's animation speed; the "Save the project?" question comes first)
- Fixed: the video editor opened at the right-middle of the screen when its remembered place hung over the screen edge; such a place is now ignored and the window opens centred, and a minimised window no longer saves a place
- Fixed: Compress, Mute / Unmute and the Save button of the close question had no icon
- Fixed: in a small editor window the title bar was full of buttons and could not be dragged; the mode / Style / Compress / Export buttons now drop onto a row of their own under the title bar when there is not room beside the title
- New: closing the video editor with unsaved changes asks whether to save the project first (Save / Don't save / Cancel); for developers, ChoiceWindow.Ask (UI/MenuWindow.cs) is a ready-made question window in the menu's style
- Better: dragging in the editor is lighter: the picture updates at most every 40 ms, ffmpeg only draws it while colours / filters / effects are in play (smaller 270p pictures), and the slow bookkeeping runs once when you let go
- Fixed: dragging a clip on the timeline gave no sign of life until you let go (a clip that cannot move, like the only one, now follows the pointer as a ghost), and trimming / dragging effect bars no longer rebuilds the details panel on every mouse move, so the timeline keeps up with the mouse
- Better: trimming a clip's edge shows the picture at that edge, and size / position / turn / trim show in the editor's player instantly while you drag (colours and effects follow as soon as they are drawn)
- Better: in the video editor the picture now follows the mouse live while you drag a clip's edge or body, and while you move any Adjust / Basic / Text slider (scale, position, opacity...), instead of updating a moment after you let go
- Better: while a video plays (the player or the editor) the app hands the video decoder's idle memory back to Windows every 15 seconds, so Task Manager shows far less (Setup > Video editor > Light video windows turns it off)
- New: video editor Style > Presets: the menu's 15 themes as tiles (plus Follow the menu); one click gives the editor that theme's colours, which can still be fine-tuned in Colours
- New: UtilTube Playlists > From YouTube: Copy to my playlists makes your own copy of the open YouTube playlist (videos can only be added to playlists made here); the Add to playlist menu says so when you are signed in
- Better: video editor windows (Export, Compress, Trim) shrink to the screen and scroll instead of being cut off; the timeline's button row wraps onto a second line in a narrow window; hints in the tool tabs and details panel fit their text
- Fixed: video editor right-click menu: Delete (and the other entries) did nothing because the menu was thrown away before the click was handled
- Fixed: stray lines around the title-bar buttons' corners, blurry button outlines, and the title wrapping onto a clipped second line in a narrow window
- New: video editor Trim: Trim... (button and right-click) shows the clip's whole length with its first and last picture and lets you pick where it starts and ends (and widen it again); Q / W cut the start / end of the clip to the playhead
- New: video editor Style button: the editor can have its own look (like the menu's Style): its own colours for the window and the timeline (clips, effect bar, playhead ...), font and text size, frame thickness, corner radius, see-through window, a picture / GIF / video behind the panels, your own pictures for panels and button icons, and panels you can put on any edge (Alt + drag a panel, or choose in Style > Layout) or hide; anything left alone follows the menu; looks can be saved to a file
- New: video editor Compress button with three modes: Normal (only lowers the quality), Medium (lower quality and sped up, so shorter, 720p) and Extreme (much lower quality, sped up more, 480p / 24 fps); the speed can be changed in the window and it shows the new length
- New: video editor "Keep quality": in Adjust, a clip can keep its quality (High / Very high / Near lossless) for a stretch you choose, even after Compress or a small export (green line on the clip). It makes the file bigger, and the picture size then stays as in the project
- New: video editor export with presets (YouTube, Shorts / TikTok, Square, Discord 8 MB, GIF), size, frame rate, quality, file size limit and even loudness; saved projects (older projects still open)
- New: three window modes for the editor (window, windowed fullscreen, fullscreen player) and proper window buttons
- New: scale the editor like a window: drag its edges, and drag the bars between the media panel, the player, the details panel and the timeline (sizes are remembered)
- New: effects have their own lane (FX) on the timeline: each effect starts at the playhead, you drag its bar to move it and its ends to resize it, the picture follows live while you drag, and it plays while the video plays
- New: the video editor is dressed like the menu: its font, colours, border colour and thickness, corner radius and highlighted-row colour (change them in Style and the editor follows), with outlined buttons that have icons
- Better: UtilTube Home and Subscriptions load more videos at once (80 / 60) and, when you scroll to within a screen or two of the end, fetch the next chunk by themselves (up to 400, videos already shown are skipped)
- New: after every update a short "What's new" tutorial opens once (also in About > What's new)
- New: Tools > Code mode for C# and Luau: Ctrl + Alt + K adds the missing ; (C#) or then / do (Luau) when you press Enter, Ctrl + Alt + F formats the selected code (indentation, spacing, braces, missing ; then do end warnings)
- New: Tools > Dictation (demo): Ctrl + Alt + D types what you say into the window in front, using the speech recogniser that comes with Windows
- New: the new windows follow the menu theme and font live, and have their own settings (note colour / text size / font / see-through, editor format / quality / folder, code language / indent, dictation language / output)
- New: all the new shortcuts can be changed in Setup > Shortcuts
- Better: the launcher looks up speech recognisers once instead of every time a page is rebuilt

## 1.0.2 - 2026-11-26
- New: About > Updates checks this project's GitHub releases for a newer version, shows what changed, and can download, verify and install it
- New: this update log, built into the program (works offline)
- New: automatic check once a day (can be turned off)
- New: Tools > Create shortcut: search an app and its shortcut is put on your Desktop
- New: UtilTube > Settings > Look: choose how the background picture is scaled (fill, fit, stretch, original, tile), where it sits and how strong it is
- Fixed: scrolling UtilTube settings left old rows and pieces of the background picture behind
- Fixed: the video player's title bar used the menu's colours instead of UtilTube's own look (it now follows UtilTube's look, also when you change it while the player is open)
- New: UtilMaster3000 and UtilTube have their own icons (multi-tool and video screen). The tray and window icons change colour with the menu's theme
- New: UtilTube and the video player fade in when opened and fade out when closed (follows the menu's animation speed)
- New: Capture > Quality and output: screenshot format (PNG/JPG/BMP), JPG quality, size, mouse pointer, delay and folder; video quality (now 5 levels), frame rate 10-60, video size, encoder (CPU or NVIDIA/AMD/Intel graphics card, tested first), CPU speed, pointer, sound quality, countdown and folder; GIF frame rate, width and length
- New: Capture > Menu stays visible in screenshots (the menu is no longer hidden first, so you can capture the app itself) and Screenshot: this menu
- New: menu modes (Simple, Advanced, Master): asked on the very first start, a setting in Setup > Menu mode (click to cycle). Simple and Advanced show fewer rows on the home page; the rest are under More... (nothing is removed). Existing installs stay on Master
- New: Setup > Run as administrator (off by default): shortcuts such as Print Screen now also work while Task Manager or another administrator window is in front (Windows hides keys from normal programs there). Asks Windows' Yes/No each time the app starts; programs opened from the menu still start at normal rights
- New: UtilTube playlists you make yourself: a + button in the player (or Q, or right-click a video > Add to playlist) puts a video in one of your playlists; make, rename and delete them on the Playlists page
- New: the Playlists page has a cleaner header: My playlists (chips) and From YouTube (link, your account, loaded before) tabs, with Play, Shuffle, Loop and Save all
- New: Playlists > From YouTube shows the playlists on your account by itself, as cards like on YouTube: cover picture, number of videos, name, who can see it, when it was updated. Click one to open it; the counts and privacy fill in as they arrive
- New: the player's More menu is redesigned in UtilTube's look, grouped into Playback, Picture and This video, with shortcuts shown on the right
- New: a subtitle picker that finds the tracks by itself, groups them (uploader / automatic), has search, and lets you change the subtitle text size

## 1.0.1 - 2026-11-21
- New: drag the rows of the main menu into your own order (Setup > Re-order the main menu)
- New: Modules, your own entries added with a small text file, plus a documented template
- New: UtilTube has its own look, chrome and glass effect
- New: set-up guide, back button and function search
- New: ffmpeg and yt-dlp download with a progress bar that shows the time left
- New: choose whether the menu opens while a recording is running
- Fixed: the search bar did not take the keyboard
- Fixed: pasting from Win+V was slow
- Fixed: flicker and white hover flashes in UtilTube, jumpy scrolling
- Fixed: UtilTube no longer pauses games with its background downloads

## 1.0.0 - 2026-11-20
- First stable release: launcher, letter conversion En -> Ru, screenshots and recording, clipboard history, vault, macros, autoclicker, UtilTube and more
