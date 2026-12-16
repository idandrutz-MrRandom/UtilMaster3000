# UtilMaster3000

A lightweight, offline Windows launcher (WinForms + WPF, .NET 8) that lives in the tray. It combines an app/file/window launcher, letter conversion En -> Ru, screenshots and screen recording, a macro recorder, an autoclicker, a password vault, a clipboard history, an offline YouTube client (UtilTube) and a lot of small everyday tools, all behind one customizable menu.

## Run it

```powershell
dotnet build
dotnet run
```

Or open the folder in VS Code and run the **Build UtilMaster3000** task. Only one copy runs at a time: starting it again just shows the running launcher. If something goes wrong, details are saved to `%APPDATA%\UtilMaster3000\crash.log`.

Settings live in `%APPDATA%\UtilMaster3000\settings.json` (Setup → About → *Open settings folder*).

## Important to know

**Requirements.** Windows 10/11 and the .NET 8 runtime (the SDK if you build it yourself). UtilTube sign-in uses the WebView2 runtime, which is included with Windows 11 and up-to-date Windows 10.

**Optional helpers.**
- **ffmpeg** gives MP4 screen recordings of any length and joins video and audio in UtilTube downloads. The app can download it for you (about 200 MB, checked against its published checksum, kept in `%APPDATA%\UtilMaster3000\tools`): use **Capture → Download ffmpeg**, the set-up guide, or UtilTube → Settings. Without it only short GIF recordings (30 s max) are possible.
- **yt-dlp** powers UtilTube. It is found on your `PATH` or downloaded from the project's official GitHub release into `%APPDATA%\UtilMaster3000\tools`.

**Keyboard hooks and antivirus.** The launcher registers global hotkeys and a global keyboard hook (Print Screen keys, macros, and letter conversion). Some antivirus tools flag this kind of program. The hook for letter conversion is removed completely when **Setup → Typing mode** is **Off**.

**Typing converter.** It rewrites what you type in every application (English letters to Russian, or weird text). If text suddenly looks wrong, press `Ctrl + Alt + R` or set the mode to Off in Setup > Typing converter.

**Vault.** The master password is never stored and cannot be recovered. If you forget it, the vault cannot be opened. Keep a backup of `vault.dat` if the passwords matter.

**Your data stays on your PC.** There is no account or sign-up of its own. Network use is what you ask for: web search, UtilTube, link downloads, and fetching yt-dlp. The Google sign-in for UtilTube happens on Google's own page; only session cookies are kept, encrypted for your Windows user, and **Sign out** deletes them.

**Recording and macros.** Recordings and screenshots hide the launcher's own pop-ups, but the menu itself is captured if you open it while recording (opening the menu does not stop the recording; the recording shortcuts do). Macros and the autoclicker act on the real mouse and keyboard, so know the stop key before you start (autoclicker `F6`, macros `F9` to record and `F10` to play) and avoid replaying macros over windows that hold unsaved work.

**One copy at a time.** Starting a second copy just shows the first. If a build fails because the file is in use, close the running launcher first (**System → Close app**).

**If something breaks.**
- Errors are logged to `%APPDATA%\UtilMaster3000\crash.log`.
- An unreadable `settings.json` is kept as `settings.json.bad` and the app starts with defaults, so nothing is lost.
- **Setup → Reset settings** and **Style → Reset appearance** restore defaults.
- Your look can be saved to a `.umlook.json` file from the Style page before you experiment.

## Opening the menu

| What | Default key |
| --- | --- |
| Open / close the launcher | `Ctrl + Alt + U` |
| Letter conversion En -> Ru on / off | `Ctrl + Alt + R` (hold it, 450 ms by default, to open the menu without toggling; the hold time is in Setup) |
| Tray icon | Double-click it to open the launcher (right-click for its menu) |

All shortcuts can be changed in **Setup → Shortcuts...** (or **Capture → Change shortcuts...**).

## Moving around the menu

| Input | Does |
| --- | --- |
| `Up` / `Down`, `Page Up` / `Page Down` | Move the selection |
| `Enter` or `Right` (with an empty search box) | Open / run the selected row |
| `Left` (with an empty search box) | Go back one page |
| `Esc` | Clear the search box, then go back, then hide |
| Click | Run the row |
| Right-click | Alternative action where a row has one (for example clipboard items: paste vs. open in the player) |
| Just type | Search from the home page; on other pages it filters that page |
| **‹ Back** button (top right of every page but home), the **Back** row, or the mouse's back button | Returns to the previous page |
| Search on the home page, or open **Functions** | Finds any action or setting by name, for example `screenshot`, `dark mode`, `slide`, `ffmpeg`, `hotkey` |
| Hover a row with long text | It unfolds to show the rest (delay is adjustable) |
| Hover a row that opens a menu | A menu slides out beside the launcher (optional, see Setup) |

## Home page

The home page lists the main sections:

**Set-up guide · Functions · Modules · Apps · Find · Capture · Tools · Text · Clipboard · Vault · Windows · Learn · Style · Setup · About · System**

New here? Start with **Set-up guide** (it also opens by itself the first time you run the app). It walks through the shortcuts, letter conversion, the look, slide-out menus, screenshots and recording, downloading ffmpeg, UtilTube, the clipboard, the vault and starting with Windows. Click a step to do it, rest on it to read more.

### Menu modes: Simple, Advanced, Master
The first time you start the app it asks how much of the menu you want on the home page. You can change it any time in **Setup → Menu mode**: it is an ordinary setting row, click it to go Simple → Advanced → Master (right-click goes back), and the home page changes at once. Nothing is ever removed: whatever the mode leaves off the home page is under **More...** (and every feature can still be found with the search).
- **Simple:** Apps, Find, Capture, Clipboard, Functions and Setup, then **More...**.
- **Advanced:** most of the important sections (Apps, Find, Capture, Tools, Text, Clipboard, Vault, Windows, Style, Setup, System and Functions); the set-up guide, Modules, Learn and About are under **More...**.
- **Master:** everything on the home page, as before. Copies of the app that were already in use stay on Master.

### Search from the home page

Start typing and you get mixed results:

| Type | You get |
| --- | --- |
| `firefox` | Matching apps (including Store apps) to launch |
| `2+2*3`, `5^2`, `sqrt(2)` | Calculator answer; `Enter` copies it |
| `10 km to mi`, `72 f to c` | Unit and temperature conversion |
| `> ipconfig` | Runs the command in a console |
| `github.com` | Opens the website |
| `youtube cats` | Searches UtilTube; a pasted YouTube link offers to save it for offline viewing |
| A link to a supported site | Offers *Download this link and copy the file* |
| Any word | Matching sections, tools, **functions** (any action or setting, shown as `Page > Name`), open windows, files, and a web search (engine is selectable in Setup) |

## Sections

### Functions
Searches every action and setting in the launcher from one page. Type `dark`, `screenshot`, `slide-out` or `hotkey` and pick the result to do it right there, or click a page result to open it. Names match first; descriptions match after that.

### Apps
Your recently launched apps; type to search every installed app.

### Find
With an empty search it is a **window switcher** for your open windows. Type to search open windows and files/folders.

### Capture
Screenshots and screen recording (default keys in brackets).

- **Screenshot:** choose area (`Print Screen`), full screen (`Ctrl + Print Screen`), active window (`Alt + Print Screen`). Goes to the clipboard, a file, or both.
- **Record:** choose area (`Shift + Print Screen`), full screen (`Ctrl + Shift + Print Screen`). MP4 with ffmpeg, otherwise a short GIF (30 s max). Press the same key to stop.
- **Options:** recording quality, frame rate, record system sound, send finished recordings to the clipboard, **Menu shortcut stops a recording** (off by default: the menu opens as usual and the recording keeps going; stop it with the recording shortcut, the tray icon or the Capture page).
- Screenshots go to `Pictures\UtilMaster3000`, recordings to `Videos\UtilMaster3000`; both have an *Open folder* row.
- **Quality and output** (Capture → *Quality and output...*):
  - *Screenshots:* format (PNG lossless, JPG, BMP), JPG quality, size (100 / 75 / 50 / 25 %), include the mouse pointer (full screen and window shots), a wait before capturing (3 / 5 / 10 s), and the folder.
  - *Video (MP4):* quality (small file, standard, high, max, near-lossless), frame rate (10 to 60), video size (100 / 75 / 50 / 25 %), **encoder** (CPU, or your NVIDIA / AMD / Intel graphics card: only ones this PC really supports are offered, each is tested first), CPU speed, the pointer, sound quality (96 to 320 kbps), a countdown before recording, and the folder.
  - *GIF:* frame rate, widest picture and longest length.
  - Click a row for the next value, right-click for the previous one. Folder rows: click to choose, right-click for the default.
- Toasts and the recording banner are hidden from the recording itself.
- **Screenshotting the menu:** normally the menu hides before a screenshot is taken. Turn on **Menu stays visible in screenshots** (Capture page) and it stays open, so *choose area* and *full screen* include it. **Screenshot: this menu** takes a picture of just the menu; with that option on, the window shortcut (`Alt + Print Screen`) pressed while the menu is active does the same.

### Tools
- **App menu** (`Ctrl + Alt + A`): a full-screen menu like Ubuntu's app screen or an Android app drawer, with the program's tools and all your installed apps (their real icons): a search box, a grid of icons in pages (mouse wheel or the dots), a bar of favourites and All / Apps / Tools / Favourites at the bottom. Type to find a tool and press Enter; right-click an icon to add it to the favourites, hide it, rename it or give it your own picture; drag icons to reorder them, or drag one onto the favourites bar (or the Favourites tab) to keep it there, and drag it off the bar onto the icons to remove it. It can also **replace the normal menu** (its cog, or Setup). The cog at the top right changes the icon size, how many go across, names on or off, where the favourites bar sits (left, right, bottom, off) and what is behind the icons (your screen blurred, the theme's colours or your own picture, darker or lighter). `Esc` or a click on empty space closes it. It scrolls smoothly as one sheet (or in pages: a setting under the cog). Its background can be see-through, and how long it takes to fade away is a setting. Search also finds the tools by related words ("youtube" for UtilTube, "util" for all of them). It stays ready in the background so it appears at once (a setting). The Windows taskbar is shaded with it (a setting). It has everything the small menu has: its actions as icons, and its search (sums, units, commands, files, windows, settings, the web) when you type. What shows through behind the menu keeps moving (the cog can switch to a still, blurred picture instead).
- **Desktop bar** (`Ctrl + Alt + B`, or Setup > Desktop bar): a bar on the top, bottom or a side of the screen. On it: the app menu, your app-menu favourites, previous / play-pause / next (UtilTube's player when it is open, otherwise whatever is playing; what is playing shows with its picture, title and artist, and the volume of just that player beside it; click it for the media card), the computer's volume (turn the wheel, click to mute), a timer, screenshot, record, sticky note, clipboard history, colour picker, typing converter, keep the PC awake (and Disable Caps Lock), processor and memory use, and a clock with a calendar. Hover any button for a hint saying what it does. With UtilTube it has a button for opening, searching and playing a copied link, and while a video plays it shows its picture, time and progress (wheel: back / forward 5 s, click: the player). Size and arrange it on the bar itself: drag things to move them, drag its inner edge or hold Ctrl and turn the wheel to resize, or set length, position, spacing and text size in the style editor. By default it keeps its own strip of the screen, so no window's buttons are ever under it (or have it hide while a window is maximised, or stay on top). Drag it by the dots at its start: near an edge it snaps to that edge's start, middle or end (twelve places, shown by a preview while you hold it; also in its right-click menu), in the middle of the screen it floats. Drag its ends to change its length. Clicking it never takes the keyboard from what you are doing. Right-click it to move it to another edge, take things off or open the **bar style editor**: edge, screen, length, gap, size, corners, see-through, your own colours, auto-hide, keeping its strip of the screen free like the taskbar, stepping aside for full-screen games and videos, how many favourites show and whether with names, the clock's format, and what is on the bar in which order.
- **Media card** (like FluentFlyout; Setup > Media card): what is playing with its picture, title and artist, previous / play / next, a time line to drag and that player's own volume, with colours from the picture. It comes up when you click the song or video on the desktop bar, or press a media or volume key, and goes by itself (1 second after the last volume key). Choose where and for how long, compact or full, what is on it, and whether it shows over full-screen games. It reads Windows' own list of players (Spotify, browsers and more) and UtilTube. UtilTube answers to the keyboard's media keys: next skips to the next video (or a recommended one after the last), previous goes back. Size, width, corners, colours, buttons, animation, what the desktop bar shows and what a click or the wheel does there are all settings. On the desktop bar the progress line under the title is a small timeline: click or drag it to jump. Windows' own volume pop-up is kept away (a setting).
- **Desktop background** (Tools > Desktop background, or the app menu): something alive behind the desktop icons. **Steam Workshop link...** takes a Wallpaper Engine Workshop link or item number, opens the page in Steam (press Subscribe there; it needs Wallpaper Engine on your account), and shows the item once Steam has it, under its title; video and picture items only for now, and a Wallpaper Engine item folder works with Add a folder. Drawn scenes (Aurora, Night sky, Waves, Code rain, Clock) in the theme's colours or your own, or your own videos, pictures, GIFs and folders (shown one after another); nothing is bundled or downloaded. Click a tile to put it up, right-click yours to take it off the list. Fit, darkening, video sound (silent unless turned up), "change every 10 minutes / hour / day", a different one while you are away, and one for each screen. It stands still, and takes nothing, while something fills the screen, a maximised window hides the desktop, on battery or locked. It shows only while the app runs; your Windows wallpaper is not changed. **Play with it** (same window): pick what the mouse does where the desktop shows. Moving: water, glow, spotlight, colour where you point, magnifying glass, swirl, sparks, fireflies, depth. Click: splash, sparks, ring. Hold and drag: paint with light, stream of sparks. Double-click an empty spot: next background, hide / show the icons, app menu, freeze. Strength, size, colour or rainbow. It works on any background, your own pictures and videos too; icons and clicks behave as always (water, swirl, lens and colour need a graphics card with pixel shader 3). **Your own effects** (same window > Your effects: click an effect to edit it, right-click to delete it, "+ New effect" makes one): particles set up like a Roblox ParticleEmitter. Load your own flipbook sheet (PNG, WebP, JPEG; 1x1, 2x2, 4x4, 8x8 or any grid; loop, once over its life, back and forth, random frames): the cut is detected, shown as lines over the sheet, and a new effect plays it large, once, in its own colours. Then set how many, how long, speed, direction, spread, gravity, drag and spin, draw size and see-through over life as graphs and the colour as a gradient, and how much is added as light (black in a picture disappears). The preview plays as you change it (click, hold and move in it), and so does the desktop. Start from Sparks, Fire, Smoke, Confetti or Snow, then give it to moving, clicking, letting go, holding, or all the time
- **Desktop groups** (Tools > Desktop groups): folders on the desktop like a phone's. A tile shows a small preview; one click opens a rounded panel with all its apps, a click outside or Esc closes it. The quickest way to make one: select icons on the desktop and press Ctrl + G, then name it. One click opens an app inside a group. Rename with a click on the open group's title, F2 or right-click. Add installed apps, files or folders by right-clicking, or drop them on the tile; drag desktop icons onto a tile to put them in, and drag an icon out of the open panel to put it on the desktop (an app added from the list gets a shortcut there); drag the tile to move it. Tiles sit in free places of the desktop's icon grid, like icons. Shortcuts, files and folders put in a group leave the desktop (so a program that expects a file at its old place will not find it there) and are kept in `Documents\UtilMaster3000\Desktop groups`; removing one, or ungrouping (right-click the group, or point at it and press Ctrl + Shift + G), puts it back where it was. Groups only show while the app runs. Inside a group, as on a phone: drag icons into order, drag one out onto the desktop or onto another group, turn pages with the wheel, click the title to rename it; a group left with one thing dissolves. The opened group is see-through, and **Group look** sets how solid it is, colours, corners, icon size, columns, darkening and the tiles themselves.
- **Finding your captures:** Capture > Show the newest screenshot or recording opens its folder with the file marked; in the clipboard history a click pastes, a double-click opens the picture or video and a right-click shows its file; right-click does that in file search too.
- **Screenshots are the moment you pressed:** the screen freezes as you press the shortcut, and an area is cut from that very picture, so a video frame stays the frame you saw.
- **Administrator without asking** (Setup > Administrator, don't ask again): one Yes to Windows, then no more questions. The app keeps a copy in `Program Files` and a scheduled task that starts it; a newer version asks once more. It lowers your protection (other programs can start it as administrator, and what it runs from your own folders gets those rights), so it is off unless you choose it.
- **Recording your voice** (Capture > Microphone and recording sound): while a video is recorded, buttons by the banner turn your microphone and the computer's sound on or off (switching the computer's sound off leaves videos and games out of the file; you still hear them), open the settings, or stop. Choose the microphone (the **Microphone** row on the Capture page, or the settings), what a recording starts with (the microphone is off unless you switch it on), the volume of each and whether rumble and hiss are removed. The banner and buttons fade after 2 seconds without the mouse and are not part of the recording.
- **Cursor effects** (Setup > Cursor effects): something drawn where you click (ripple, pulse, burst, sparks, target or your own picture, animated GIFs included; a colour or picture for each button, size and speed), a halo around the pointer (always or while a button is held) and a trail; screen recordings show them, and they stay away from full-screen games unless you allow it. Your own mouse pointers: a drawn arrow, dot, ring or crosshair in your colour and size, or your .cur, .ani or picture files (choose them one by one or point at a folder). Windows' settings are not changed and your usual pointers return when the program closes. Set a shortcut for on / off under Setup > Shortcuts.
- **UtilMusic** (Tools > UtilMusic, or the app menu): your playlists, offline, with UtilTube's look and top bar. Add a public Spotify playlist or album link (only the names are read; the first 100), a CSV export, or lines "Artist - Title". Songs are matched on YouTube and saved as audio in Music\UtilMaster3000; doubtful matches are flagged with the reason, missing ones marked. Right-click a song to pick another match or use a file of yours. Shuffle, repeat, search, keeps playing when closed; the desktop bar, media card and media keys control it. Easiest of all: with the window open, press Ctrl + A then Ctrl + C in Spotify and the songs appear by themselves. Double-click a playlist (or F2, or right-click) to rename it. Playlists added by link sync when you open it; copying a playlist again updates it.
- **UtilTube** (see below)
- **Download by link:** downloads from a pasted link and puts the file on the clipboard
- **Calculator:** full expression calculator (powers, roots, trig, percentages, `sum()`, `avg()`, `gcd()`, hex/binary, `ans`, variables)
- **Autoclicker:** click interval, start/stop key (default `F6`; by default it and the macro keys start things only while their page of the menu is open, and always stop what runs); also stops when you move the mouse into the top-left corner
- **Macros:** record and replay mouse and keyboard (record `F9`, play `F10`); edit steps, shift positions, change repeat and speed, remove mouse paths, rename or delete
- **Pin window on top:** pins the last window you used above everything; the **Pinned** row shows which windows are pinned and lets you unpin them
- **Code mode:** a code prettier for **C#** and **Luau** that works in any program. Pick the language and the indent (tabs, 2 or 4 spaces; each language remembers its own). `Ctrl + Alt + K` turns it on or off (like the En -> Ru shortcut): while it is on, pressing Enter adds the missing `;` to the C# line you typed, or the missing `then` / `do` to a Luau `if` / `for` / `while` (plain text such as chat messages is left alone). `Ctrl + Alt + F` formats the selected code (everything when nothing is selected): indentation, spacing, braces on their own line (C#), missing semicolons, Luau's `~=` / `and` / `or` / `not` instead of `!=` / `&&` / `||` / `!`, blank lines, and a warning when a `}` or an `end` is missing. Strings and comments are never changed. **Format the clipboard text** does the same to what you copied. Both shortcuts can be changed in Setup > Shortcuts.
- **Sticky notes:** small notes that float on top of everything (`Ctrl + Alt + N` makes one, `Ctrl + Alt + Shift + N` hides or shows them all). Drag by the title, resize from any edge, double-click the title to fold. Type text, and drop files, videos or pictures on a note (or paste them with `Ctrl + V`) as references: click one to open it (videos open in the built-in player), drag one out to use it in another program, right-click for more. Five paper colours or the menu's theme, keep-on-top per note, adjustable see-through. Notes and their position are remembered. Customise them in Tools > Sticky notes: default colour (the menu's theme by default, and they follow it live), text size, the menu's font, see-through.
- **Dictation (demo):** `Ctrl + Alt + D` starts and stops listening to your microphone; what you say is typed into the window in front (or collected on the clipboard). It uses the speech recogniser that comes with Windows (offline, nothing is uploaded), in any language with a recogniser installed. It is not Whisper, so expect mistakes with unusual words. Say "comma", "period", "question mark", "new line" ... for punctuation.
- **Video editor:** laid out like CapCut and light, and dressed like the menu: the menu's font, colours, border colour and thickness and corner radius, with outlined buttons that have icons (change them in Style and the editor follows). **Left:** tool tabs: *Media* (your clips and pictures), *Audio* (your music and sound files, or detach a clip's sound), *Text* (styles, and **auto captions** that listen to a clip and write what is said), *Stickers* (emoji, or your own PNGs), *Effects*, *Transitions* and *Filters*. **Middle:** the player. While the playhead is still it shows the exact finished picture (every layer, filter, text and animation), and you can choose the picture shape (16:9, 9:16, 1:1, 4:3, 3:4, 21:9). **Right:** the details of what you selected: *Video* (scale, position, rotation, opacity, flip, green screen, steady the shake), *Audio* (volume, fades), *Speed* (25% to 400%, backwards), *Animation* (come in / go out, transition to the next clip) and *Adjust* (filter and effect with their strength, brightness, contrast, saturation, temperature, sharpness, vignette, blur); text has its own tab (font, size, colour, bold, outline, shadow, box). **Bottom:** the timeline with lanes: overlay pictures / videos, text and stickers, the main video lane and sound lanes; **layering:** drag a clip up from the main lane onto an overlay lane (or above all the lanes for a new layer) and it plays on top of the main video; drag it back down to put it in the main lane again; drag clips, stickers and text styles from the left panel (or files from Explorer) straight onto any lane; items can be dragged along their lane, trimmed by their edges (they snap to neighbours), and lanes can be muted or hidden. `Space` plays, `S` or `Ctrl+B` splits, `Delete` removes (the gap on the main lane closes), `Ctrl+D` duplicates, `Ctrl+Z` / `Ctrl+Y` undo and redo, wheel scrolls, `Ctrl` + wheel zooms. **Freeze** holds the current picture for 2 seconds, **Snapshot** saves it as a PNG. **Export** (top right) has presets (YouTube 1080p, Shorts / TikTok 9:16, Square, Discord 8 MB, small GIF) or your own choice of format (MP4 / GIF / MP3), size, frame rate, quality, a maximum file size and even loudness. Save and open projects as `.umedit` files (older ones still open); closing with unsaved changes asks whether to save, and the window then fades out smoothly like the UtilTube player; stopping the video keeps the frame that was on show. Three window modes: a normal resizable **window**, **windowed fullscreen** (`F11`) and the **fullscreen player** (`F`, only the picture; move the mouse to show the controls); `Esc` goes back to a window. Everything comes from your own files or from looks built into the program (nothing is downloaded and nothing is bundled). While playing, the player shows the main video with every layer on top (size, place, turn, opacity, text, stickers) and plays the sound items; filters, effects and animations show when the playhead is still, and the export has everything. Needs ffmpeg (Capture > Download ffmpeg).
- **Video editor > scaling:** the editor is designed for a 1600 x 900 window and everything (text, rows, buttons, tiles, timeline lanes, panel sizes) scales in proportion to the window you give it, from 85 % to 180 %, so a maximised editor on a big screen is not a small interface lost in a big window. *Text size* in Style multiplies on top of it.
- **Video editor > Guide:** the *Guide* button in the top bar (or `F1`) opens a short manual in the menu's style, with pages for the window, editing, every key, arranging the panels, and saving / exporting. It wears the editor's own look.
- **Video editor > Compress:** a button next to Export with three modes: *Normal* (only lowers the quality, same length), *Medium* (lower quality and sped up 1.5x, so shorter, 720p) and *Extreme* (much lower quality, sped up 2x, 480p, 24 fps). The speed can be changed in the window, which shows the new length. With nothing loaded it asks for the video first.
- **Video editor > Keep quality:** select a video clip > Adjust > *Keep quality* (High / Very high / Near lossless) and a From / To stretch (shown as a green line on the clip). Compress and export keep that stretch sharp while the rest is compressed. **It makes the file bigger**, and while a clip has it the compressed picture keeps the size of the project instead of dropping to 720p / 480p.
- **Video editor > timeline:** a zoom control (- , a slider, +) sits at the right end of the ruler; the wheel over the ruler or Ctrl + wheel zooms too. Dragging is live: a clip follows the mouse along its lane (the others make room, one undo undoes it) and the bars between the panels resize them while you drag.
- **Memory:** the program keeps itself small. While you are away (another program in front for 10 seconds, or no keyboard / mouse for a minute) it gives freed memory back to Windows, except during a recording or a playing video. In the video editor, the player only opens when you press Play and lets go of the file after 20 seconds of pause; big clips play from a small 480p copy made in the background (Setup > Video editor > *Smooth preview*; the picture when paused and the export use the original), and the video windows draw without the graphics card (*Light video windows*, takes effect on the next start). Each trim is noted in `memory.log` in the program's data folder.
- **Video editor > Volume mixer:** a strip under the player with the clip's Volume slider (0 - 200 %), Mute / Unmute, and a dB level meter of the whole mix at the playhead (read from the files, so it works while paused). Over 100 % only shows in an export.
- **Video editor > Louder / quieter parts:** in Audio, *Louder part* and *Quieter part* add a part of the clip at the playhead; set its start, end and volume (0 - 400 % of the clip's volume). It shows as an orange / blue bar on the clip (colours in Style), the meter follows it, and splitting keeps the parts with their halves. The preview plays the loudest part at full and the rest lower; the export has the real levels.
- **Video editor > Trim:** select a clip and press *Trim...* (or right-click it): a window shows the whole length with the first and last picture, you pick where it starts and ends (it can be widened again). **Q** cuts the clip's start to the playhead, **W** its end; Ctrl+Z brings a cut back.
- **Video editor > Style:** the editor can have its own look, like the menu's Style: *Colours* (window, title bar, text, accent, frame lines, and the timeline's clip colours, effect bar, playhead; each can follow the menu), *Text and shape* (font, text size, frame thickness, corners, see-through window, gap between panels), *Background* (a picture, GIF or video behind the panels, with fit, position, strength and panel cover), *Pictures* (your own picture behind a panel, or in place of a button's icon, with the same crop window as the menu) and *Layout* (the timeline, tools and details on any edge, or hidden; hold **Alt** and drag a panel toward an edge: the window rearranges live as you drag and every change fades in smoothly; **Esc** puts it back). *Save this look...* / *Load a look...* keep it in a file; *Reset everything* goes back to the menu's look.
- Keep PC awake · Pick colour from the screen · Timers (5 / 10 / 25 min) · New GUID · Random password · Timestamp · Unix time · Quick note · System info

### Text
Works on the clipboard text or on what you type:
Letter conversion En -> Ru and Ru -> En, UPPERCASE, lowercase, Title Case, plain text, tidy whitespace, remove line breaks, sort lines, remove duplicate lines, reverse, Base64 encode/decode, URL encode/decode, JSON prettify/minify, word and character count. `Enter` copies the result; another row pastes it into the window you came from.

### Clipboard
History of copied text, pictures and files (`Win + V` opens it by default; you can turn that off on this page). Click to paste; right-click opens pictures and videos in the built-in player (can be swapped). You can pause history recording and clear it.

### Vault
An encrypted password vault (AES-256-GCM, PBKDF2 key from your master password, stored in `%APPDATA%\UtilMaster3000\vault.dat`). The master password is never stored and cannot be recovered.

- Add, edit and delete entries; import from a browser CSV export; change the master password; auto-lock timer
- Per entry: copy password or username, **type the login** (username, Tab, password) into the previous window, open the website, show password or notes

### Windows
Shortcuts to Settings, Task Manager, Control Panel, Device Manager, Services, Disk Management, Environment variables, Terminal, Calculator, Notepad, Snipping tool, plus toggles for dark mode, file extensions and hidden files, and *Empty Recycle Bin* (asks first).

### Learn
Short explanations: how it works, examples, using letter conversion En -> Ru, search tips, the alphabet mapping.

### Style
Everything about the look. The fastest way is **Style editor...**, one window with theme tiles, live colour pickers (the menu updates while you drag), sliders for sizes, animation and slide-out delays, and the background picture.

The same options are also available as lists:

- **Theme:** built-in presets (including Rose Pine, One Dark, Midnight, Ocean, Everforest, Sunset, Solarized, Paper) or Custom
- **Colours:** background, accent, text, active row, border, search bar (own background and see-through level)
- **Layout and animation:** width, row height, number of rows, border thickness, corner radius, animation speed, search bar
- **Text and font:** font and size
- **Background image:** picture, GIF or video, fit, alignment and strength
- **Skin images and icons:** replace the built-in assets
- **Notifications:** pop-up and banner type, position, size, how long they stay, see-through level, with a preview
- **Save / Load a look** (`.umlook.json`) and **Reset appearance**

### Setup
- Shortcuts and *hold to open menu*
- **Typing converter** (the one place for everything about it): the mode, **Letter conversion En -> Ru** (English letters become Russian as you type), **Weird text** (16 styles: random case, alternating case, bold, italic, script, gothic, double-struck, monospace, circled, wide, small caps, leet, look-alike symbols, chaos...) or **Off** (removes the keyboard hook entirely); on / off; its shortcuts (switch it on or off, and *next mode*, which has no key until you give it one); hold-to-open; the pop-up; converting what you copied (English -> Russian, Russian -> English, weird text); and how to use it with the alphabet. The Text and Learn pages and the app menu link there, and the tray, the status line, pop-ups and the Shortcuts page use the name of the mode you picked
- **Open the app menu instead of this menu:** the menu shortcut, holding the typing shortcut and the tray icon then open the app menu (the normal menu is one icon away in it)
- **App menu presets** (the app menu's cog): Standard, Compact, Big icons, Minimal, Glass, Launchpad and Plain and quick change the whole look at once; save your own look under a name, or delete it. Favourites, order, names and hidden tools are not touched
- **UtilTube playlists load ahead:** the two videos before and after the one playing are prepared as files while you listen, so going on or back starts at once; others are let go
- **Menus at your screen's frame rate:** their animations are drawn once for every picture the screen shows (the refresh rate set in Windows); Style > Layout > Menu frame rate holds them to less
- **One download limit for everything** (UtilTube > Settings > Download speed limit): all downloads together stay under it, shared evenly between those running (UtilMusic and Download by link too); up to 5 videos can be saved at once
- **Re-order the main menu:** opens a window where you drag the menu's rows up and down; the others slide out of the way and the menu has the new order as soon as you let go. The order is saved. *Back to the default order* undoes it
- Hide on focus loss
- **Disable Caps Lock** (off by default): you never type IN CAPITALS by accident, while the key still works as a button in programs and games (the capitals it switches on are switched off again as you let go, which programs see as one more quick press). In games - anything filling the screen, Roblox, and programs you add in Setup - the key is left exactly as you press it, and capitals are switched off when you leave or open a chat with Enter or /. A Setup row switches to the old way, where the key does nothing at all.
- **Slide-out menus on hover:** on/off, delay, side (automatic / right / left), position (level with the hovered row / launcher top), and the delay before long text unfolds
- Start with Windows · Web search engine · Reset settings
- **Run as administrator** (off by default): Windows hides keys pressed in windows that run as administrator (Task Manager, installers started "as administrator") from normal programs, so shortcuts like Print Screen do nothing while one of them is in front. Turn this on and the app restarts with administrator rights, so they work there too. Windows asks "Yes / No" each time the app starts (also at login if *Start with Windows* is on). Programs, files and folders you open from the menu still start at normal rights. Turning it off applies the next time the app starts.

### Modules
Add your own entries to the launcher without any programming. A **module** is a small `.json` file in `%APPDATA%\UtilMaster3000\modules` (a folder containing `module.json`, or a loose `.json` file). Open **Modules** on the home page. **See module template** opens a fully commented template in Notepad (every field and type explained: copy it into the modules folder, rename it and edit it). **Create an example module** writes a small working one instead. After editing, choose **Reload modules**.

Each entry has a `label` and a `type`:

| Type | Does |
| --- | --- |
| `open` / `url` | Opens a folder, file, website or program (`target`, optional `args`) |
| `command` | Runs a command in a console (`target`; `keep: true` leaves the window open, `hidden: true` hides it) |
| `script` | Runs a PowerShell file that sits next to the module (`target`, optional `args`) |
| `copy` | Puts `text` on the clipboard |
| `paste` | Types `text` into the window you came from |
| `message` | Shows `text` in a box |

Inside `target`, `args` and `text` you can use `{clipboard}`, `{clipboard-url}` (the clipboard, ready for a web address), `{date}`, `{time}`, `{folder}` (the module's folder) and `%ENVIRONMENT%` variables. `info` shows when you rest on a row and `icon` sets its glyph. Your entries also show up in the home search and in **Functions**.

```json
{
  "name": "My tools",
  "items": [
    { "label": "Open my projects", "type": "open", "target": "C:\\Projects" },
    { "label": "Search the clipboard", "type": "url", "target": "https://www.google.com/search?q={clipboard-url}" },
    { "label": "Git status", "type": "command", "target": "git status", "folder": "C:\\Projects", "keep": true }
  ]
}
```

A module that cannot be read still appears, with the reason. Modules run what their author wrote, so only add ones you trust.

### About
Version and build info, *Open settings folder*, and **Updates**.

**Updates** (About → Updates) asks this project's public GitHub releases whether a newer version exists. It shows what's new, and for the one-file `UtilMaster3000.exe` it can download the new file, check it against the SHA-256 checksum GitHub published for it, and restart on the new version (the old file is kept as `%APPDATA%\UtilMaster3000\update\previous.exe`). A build run from the source folder only opens the release page.
- It checks automatically at most once a day, a few seconds after start (turn off with *Check automatically*), or by hand with *Check for updates now*. *Skip version* silences one release.
- Only the public release list is read. No login, no token, nothing about you is sent. Files from anywhere but this project's release downloads, or without a matching checksum, are refused.
- **Update log** (About → Updates → Update log) lists what changed in every version, offline. It comes from `CHANGELOG.md`, which is built into the program: add a `## 1.0.3 - date` section with `- ` lines before each release.

### System
Hide to tray · Lock · Sleep · Sign out · Restart · Shut down (all confirm) · Close app.

## UtilTube

An offline-friendly YouTube client built on yt-dlp. Open it from **Tools → UtilTube**, or type `youtube` in the search.

- **Home:** your recommendations (sign in with Google once)
- **Subscriptions:** newest videos from channels you follow
- **Saved videos:** everything stored on the PC, watchable with no internet (filter by unwatched / in progress / watched, sort by newest, oldest, title, length)
- **History**, **Watch later** (no account needed), **Playlists**, **Downloads**, **Sources** (channels, playlists and topics kept up to date), **Settings**
- **Playlists:** two tabs. **My playlists** are made by you and kept on your PC (no account): click *+ New playlist*, then add videos with the **+** button in the player (or the **Q** key, or right-click a video > *Add to playlist*, which also has *Watch later*). Each playlist is a chip you can click; *Rename* and *Delete* are on the right. **From YouTube** fetches the playlists on your account by itself when you open it and shows them as cards like on YouTube (cover, number of videos, who can see it, when it was updated; sign in with Google once). Click a card to open it, and *All my playlists* to come back; you can also paste a link or reopen ones you loaded before. Videos can only be added to playlists made here (YouTube does not allow it from outside), so an open YouTube playlist has *Copy to my playlists*, which makes your own copy; the *Add to playlist* menu says so. For either tab, *Play*, *Shuffle*, *Loop* and *Save all* work on the list on screen.
- **In the player:** the **More** (...) menu is grouped into *Playback*, *Picture* and *This video*. **Subtitles** (also the **C** key) opens a picker that finds the tracks by itself, groups them (written by the uploader / automatic), has a search box when there are many, and a *Text size* control that is remembered.
- **Its look:** by default UtilTube matches the launcher: the same theme colours, border frame, font and background picture (shown behind the panels), with its own themed title bar and scroll bars. In **Settings → Look** you can give it colours of its own instead: pick a look (*Same as the launcher*, Dark, Midnight, Deep purple, Forest, Warm, Black, Light), pick the accent, background, panel and text colours yourself, and choose the video size (small / normal / large). It updates while you change it, and the video player follows it too.
- Click a video to watch immediately; the newest recommended and subscribed videos are saved in the background
- When UtilTube needs yt-dlp or ffmpeg it asks first, then shows a **download bar** with the percent, the speed and how long is left

Video files you open with "Open with UtilMaster3000" start only the built-in video player, with no launcher.

## Handy tips

- Slide-out menus are on by default; turn them off in **Setup** if you prefer clicking.
- **Hide on focus loss** (Setup) is off by default; turn it on to make the launcher disappear when you click elsewhere.
- Share a look with someone by saving it from **Style → Save this look to a file...**.
- The video editor's **Style → Presets** tab has the menu's themes as tiles: one click dresses the editor in that theme (then fine-tune in Colours), or **Follow the menu** to go back.
