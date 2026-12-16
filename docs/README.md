# UtilMaster3000 - developer notes (everything discussed so far)

This file is for whoever works on the project next (a person, or Claude in a fresh session). Read it instead of the
chat history. The user-facing manual is `../README.md`; the version history is `../CHANGELOG.md` (also shown inside the app).

## 1. What the project is

**UtilMaster3000**: a WinForms + WPF launcher for Windows (.NET 8, `net8.0-windows`, C#). It is a "futuristic flat" menu that
opens with a hotkey (default `Ctrl+Alt+U`) and holds a pile of small tools: app launcher / file finder, letter conversion
En -> Ru while typing (`Ctrl+Alt+R`), clipboard history, screenshots and screen recording (ffmpeg), vault, macros, autoclicker,
calculator, **UtilTube** (a YouTube client built on yt-dlp + a WPF `MediaElement` player), and, new in 1.0.3: **code mode, sticky notes,
dictation, a CapCut-style video editor**.

- Repo: `C:\Users\Idan\Downloads\WazzaProj\LatinToRussian`, GitHub `idandrutz-MrRandom/UtilMaster3000` (remotes `origin`, local `hub`).
- Current version: **1.0.5** in progress (csproj `<Version>`), changelog top entry `## 1.0.5 - 2026-12-10`. 1.0.4 is published.
- Package references: `Microsoft.Web.WebView2` (UtilTube sign-in), `System.Speech` (dictation + auto captions).
- External tools used at run time (not bundled): `ffmpeg` (Capture > Download ffmpeg, kept in the app's tools folder, else PATH / WinGet), `yt-dlp`.
- Settings: `%AppData%\UtilMaster3000\settings.json` (class `App/Settings.cs` `AppSettings`). Other files there: `stickies.json`,
  `sticky-media\`, `editor-media\`, `theme-assets\`.

## 2. The user and the standing rules (important)

The user is Idan (they/them). Works fast, corrects by example ("this looks mid"), wants things to look good and *work*.

- **"Install it"** = stop the running app, `dotnet build -c Debug`, start `bin\Debug\net8.0-windows\UtilMaster3000.exe`. Do this **only when asked**.
  PowerShell: `Get-Process UtilMaster3000 | Stop-Process -Force`, build, `Start-Process`, check one process is running.
- **Never test on the user's screen** ("dont overlay your testing"): tests are headless, windows at `-32000,-32000`, no key injection into the real desktop.
- The user does the publishing (commit/push/tag/GitHub release) themselves unless they ask. Do not commit or push unasked. No Co-Authored-By lines in commits (their `idan-code-style` skill).
- No emojis in prose they asked to be plain; keep answers short and concrete: what changed, where, what was tested and what was not (say failures plainly).
- Everything must **fit the menu's style** and be **customisable**; everything added needs a **README + CHANGELOG** line and a **"What's new" tutorial** row.
- Assets are **local**: nothing may be downloaded or bundled to grow the file (they refused a downloadable sticker/sound catalog). Looks are code (ffmpeg expressions); stickers/music/pictures are the user's own files.
- After finishing a feature: test for bugs, fix what is found, then say what remains untested.

## 3. Code layout

```
UtilMaster3000.Ui/            the UI kit (a class library): Kit.Style, controls (TabStrip, PanelSplitter), motion (FadeGhost, MorphGhost/MorphRun).
                              Knows nothing of the program; see docs/UI-LIBRARY.md. UI/MenuUiStyle.cs feeds it the menu's look.
Program.cs                    start-up, single-instance lock (Core/Elevation.cs), --startup, --wait-for
App/Settings.cs               AppSettings (all persisted options) - add a property here for every new option
Automation/                   hooks and input: PrintScreenHook.cs (ShortcutCatalog: rebindable global shortcuts),
                              GlobalTypingTranslator.cs, CodeMode.cs (live ';' + format selection), KeyInjector.cs (SendInput),
                              Dictation.cs (System.Speech), Macros.cs, AutoClicker.cs, Capture.cs (ffmpeg recorder), SystemAudio.cs
Core/                         Updater.cs (GitHub releases), Elevation.cs (run as administrator), Modules.cs, Utilities.cs, FfmpegInstaller.cs
Tools/                        CodeFormatter.cs (C# + Luau prettier), Calculator.cs, LinkDownloader.cs, TextStyler.cs
UI/Theme.cs                   THE theme: Background, ActiveRow, BorderColor, Accent, Text, Strong, BorderThickness, CornerRadius, menu font; event Configured
UI/MainForm/MainForm.*.cs     the menu (partial class): pages are built in BuildPages() as List<MenuEntry>; one file per feature
UI/StickyNotes.cs             sticky note windows + store
Media/                        video player (VideoPlayerForm), LocalMedia, and the VIDEO EDITOR (section 6)
YouTube/                      UtilTube
Vault/                        password vault
docs/                         this file + docs/test-harness (test programs saved as .txt so the app does not compile them)
make-release.ps1              local, gitignored: publishes a single-file exe to releases\v<Version>\ (run with -ExecutionPolicy Bypass)
```

Conventions: 4 spaces, file-scoped namespace `UtilMaster3000`, `internal` types, `private` helpers, short "why" comments, header comment on each
file with a usage example. **Implicit usings do NOT include `System.IO`** - add `using System.IO;`.

### Adding something to the menu (the usual recipe)
1. A `MainForm.<Feature>.cs` partial with `BuildXPage()` returning `Renumber(list)` of `MenuEntry(index, icon, label, targetPage|run|runAlt, expandText)`.
   Helpers: `Act`, `Info`, `BackEntry`, `Toast`, `OnOff`, `CaptureCycle(icon,label,values,get,set,format,tip)` (click = next, right-click = previous, saves + refreshes), `KeyLabel(id)`.
2. Register in `MainForm.Pages.cs` `BuildPages()` (`["X"] = BuildXPage()`), a row in the parent page, `ParentPageOf()` in `MainForm.cs`, and `FunctionPages` in `MainForm.Functions.cs` (function search).
3. Shortcuts: add to `ShortcutCatalog.All` in `Automation/PrintScreenHook.cs`, handle the id in `OnShortcut` (`MainForm.Capture.cs`) and in the `IsEnabled` lambda there.
4. Settings property in `AppSettings`; never overwrite values the user edited.
5. README line, CHANGELOG bullet (`## version - date` list, embedded resource), a `Lesson` in `MainForm.WhatsNew.cs` (shown once after each update).

## 4. Features added in this stretch (1.0.2 and 1.0.3)

### 1.0.2 (released)
Update checker + update log (About > Updates; GitHub releases API, sha256 asset digest, asset must be named `UtilMaster3000.exe`); Create shortcut tool;
UtilTube background picture scaling; scroll-strip fix; app/UtilTube icons in the menu's flat style (`UI/IconArt.cs`); open/close fades; local playlists +
account playlist cards + subtitle picker; capture quality settings; menu modes (Simple / Advanced / Master, asked on first start); menu stays visible in screenshots;
optional **Run as administrator** (UIPI: a normal process does not see keys while an elevated window such as Task Manager is focused).

### 1.0.3 (in preparation, installed locally, not released)
- **Code mode** (Tools > Code mode; `Ctrl+Alt+K` live on/off, `Ctrl+Alt+F` format selection): `Tools/CodeFormatter.cs` (line-based prettier for C# and Luau:
  lifts strings/comments into "holes", spacing rules, Allman braces, `;` / `then` / `do` insertion, indentation, warnings for missing `}`/`end`),
  `Automation/CodeMode.cs` (low-level hook, only installed while live is on; format = copy selection, format, paste, clipboard restored).
  Verified by formatting all 89 project files (~42k lines) and compiling the result (0 errors, idempotent). See `docs/test-harness/formatter-*`.
- **Sticky notes** (`UI/StickyNotes.cs`, `MainForm.Sticky.cs`; `Ctrl+Alt+N`, `Ctrl+Alt+Shift+N`): floating notes with text and dropped files (click opens, drag out), colours, fold, opacity, theme-following.
- **Dictation demo** (`Automation/Dictation.cs`, `MainForm.Dictation.cs`; `Ctrl+Alt+D`): Windows' offline recogniser, not Whisper. Recognisers are looked up lazily (loading System.Speech at start-up costs time).
- **What's new tutorial** after each update (`MainForm.WhatsNew.cs`, setting `SeenVersion`; About > What's new).
- **Video editor** - section 6.

## 5. How to test (the harnesses)

Headless programs live in the session scratchpad and are saved in `docs/test-harness/*.txt` (copy to a folder, rename to `.cs`/`.csproj`, fix the paths).
They load the built dll by reflection (internal types) - build the app into a scratch folder first: `dotnet build -c Debug -o <scratch>\chk`
(do **not** build into `bin\` while the app is running).

| harness | what it checks |
| --- | --- |
| `export-tests` | compiles `VideoOps`, `EditorModel`, `EditorCatalog`, `ProjectExport` directly and runs ~37 real-ffmpeg exports (all transitions, filters, effects, animations, shapes, text, stickers, green screen, mixed fps/sizes, size cap, GIF/MP3, old project formats) |
| `editor-ui-tests` | the real `VideoEditorForm` shown off-screen inside `Application.Run`: simulated mouse/keys (media tile click, select, slider drag, flip, layering drags, trims, drops, play/pause, filter tile, S/Delete, music, stage layers) + screenshots via `DrawToBitmap` |
| `formatter-corpus` + `formatter-cycle.sh` | formats every project `.cs` in a copy, then builds the copy: any error = the formatter broke code |

Test pitfalls: WinForms async needs a real message loop (`Application.Run` + timer, not `DoEvents` loops); `DrawToBitmap` does not capture WPF content (use `RenderTargetBitmap`);
`ElementHost` windows off-screen still work; reflection on `Select` is ambiguous (the editor's method is `SelectItem`); `ThemedDropDown.SelectedIndex = x` does not raise the event.

## 6. The video editor (Media/, the biggest piece)

Goal from the user: "like CapCut, almost all features, easy to use, light, in the menu's style, windowed / windowed fullscreen / fullscreen".

Files:
- `EditorModel.cs` - `EditProject` (lanes: 0 = main video, then overlay / text / sound lanes), `EditItem` (Video, Image, Text, Sticker, Audio; every property: time, transform, colour, filter/effect, chroma key, sound, animation, transition, text), undo (JSON snapshots, 60 deep), `Reflow()` (main lane has no gaps, a transition overlaps neighbours),
  `Place / PlaceAt / Relocate / Split / Remove / Duplicate / MoveMain / TrimStart / TrimEnd / Edit`, save/load `.umedit` (also reads the two older formats). Lane rules: `Accepts(laneKind,itemKind)`.
- `EditorCatalog.cs` - built-in looks as ffmpeg expressions: 14 filters, 11 effects, 21 transitions (xfade names), in/out animations, picture shapes, 8 text styles, fonts, emoji list. No assets.
- `ProjectExport.cs` - compiles a project into ONE ffmpeg `-filter_complex`: base colour canvas; main-lane clips each composed on a blurred/colour background, joined with `concat`/`xfade` (all streams are normalised to fps + `settb=AVTB` - mixed frame rates fail otherwise);
  overlay layers (`overlay` with expressions for position/slide, `enable=between`), text (`drawtext` from a temp text file, `expansion=none`, working directory = temp so no drive-letter escaping), stickers (PNG tinted with colorchannelmixer), sound mixed with `adelay` + `amix`; GIF / MP3 / MP4, size cap, loudnorm.
  The same compiler draws a single frame (`windowStart`, `frame: true`) for the exact preview.
- `VideoOps.cs` - `Inspect` (parses `ffmpeg -i`), `RunAsync(plan)` (progress via `-progress pipe:1`, cancel kills the process, temp files cleaned), `FrameAsync`, `ProjectFrameAsync`.
- `TimelineControl.cs` - multi-lane timeline: drag items between lanes (main <-> overlay, above the top lane = new layer), trim edges with snapping, ghost + lane highlight, drops from outside (`TileGrid.DragPayload`), ruler, thumbnails, waveform-like audio bars, transition diamonds, lane mute/hide.
- `EditorControls.cs` - `TabStrip` (widths follow the text), `TileGrid` (click on mouse-up, drag out), `StickerRenderer` (emoji -> PNG with WPF; the glyphs are one-colour, so they are tinted).
- `EditorStage.cs` - WPF stage inside the player: the live picture while playing (main video + every layer with size/position/rotation/opacity, text, stickers).
- `MenuSkin.cs` - the menu's colours, border thickness, corner radius and font + `MenuButton` (outlined buttons with icons). **All editor drawing uses `MenuSkin.*`, never hard-coded colours.**
- `VideoEditorForm*.cs` (partial): `.cs` layout, window modes, keys, caption buttons; `.Tools.cs` left tabs + actions (import, add, split, freeze, detach audio, drops, project save/load); `.Details.cs` right panel tabs (Video/Basic, Audio, Speed, Animation, Adjust, Text, Project);
  `.Playback.cs` clock-driven playback (`playClock`), `MediaElement` for the main clip, `MediaPlayer` per sound item, exact preview debounce (220 ms); `.Export.cs` export window (presets), compress window (`KeepQuality` + `ProjectExport.KeepZones` = x264 zones, so marked stretches stay sharp; `CompressModes`: Normal / Medium / Extreme = crf + `ExportOptions.SpeedUp` + height + fps + audio kbps; the whole result is sped up with `setpts` / chained `atempo`) + auto captions (`AutoCaptions.cs`, System.Speech on a 16 kHz wav).
- The editor's OWN LOOK (user: "make everything highly customizable, like the menu"): `EditorLook.cs` (settings.EditorLook: colours by key, font family/scale, thickness, radius, opacity, gap, background, pictures, layout JSON; empty = follow the menu) read through `MenuSkin.*` (`MenuSkin.Look` is set after the window is built, `ApplyLook()` then takes it: fonts, fixed heights scale with the text size, colours, background); `EditorBackdrop.cs` (picture/GIF/video->looping GIF behind the panels; every control paints the part behind it with `MenuSkin.Clear`, `SkinPanel` is the panel that does it, containers become Transparent while `EditorBackdrop.Glass`); `EditorSkin.cs` (pictures behind panels by role `header/tools/details/timeline/player`, button icons `icon:<first word>`); `EditorLayout.cs` + `VideoEditorForm.Layout.cs` (each side panel: edge left/right/top/bottom, rank, size, hidden; Alt+drag moves a panel through an IMessageFilter); `EditorStyleWindow.cs` + `.Style.cs` (the Style window, 5 tabs, live).
  Pitfalls learnt: controls that only inherit a font read the PARENT's new one, so read every size before setting any (`RefreshFonts`); the shared fonts are never disposed; panels must be Transparent (not just see-through colour) to show the backdrop; the test pictures must be calm, a 100% neon picture looks awful (default strength 40, panel cover 45).
- OPEN / CLOSE / RESIZE (editor, UtilTube, UtilMusic): Windows' own animation, nothing of ours on top. The window carries WS_CAPTION + WS_THICKFRAME so DWM animates it, and the frame is taken away again (`UtilMaster3000.Ui/Motion/WindowMotion.cs`; the editor has the same code in its own WndProc). Open with a plain `Show()` then `Refresh()`, close with a plain `Close()`: do NOT use `OpenAnimation` / `CloseAnimation` on these (their ghost replaces Windows' animation), and do not style them from outside (DWM corner or border attributes). The user's yardstick (2026-12-07) is their browser's maximise, which is this animation. The editor's overlay "morph" was removed: it waited 0.3-0.9 s before moving (morph.log). Keep layout on maximise short: `RefreshFonts` suspends every container (the zoom change went from ~230 to ~100-150 ms, pixel-identical). Test sizes on a separate desktop (`CreateDesktop` + `SetThreadDesktop` before any window), never by maximising on the user's screen; `DrawToBitmap` paints a classic title bar over such windows, which is a capture artefact. Tried and abandoned earlier: cover pictures, resizing every frame, DWM thumbnails. F11 / F still switch instantly. The video player and the app menu still use the fades.
- SCALING (`VideoEditorForm.Zoom.cs`): `MenuSkin.Zoom` = window size / 1600x900 (clamped 0.85-1.8, 5 % steps), multiplied with the Text size setting as `MenuSkin.TextPercent`; `MenuSkin.Scale` and `MenuSkin.Font` use it, so anything fixed in pixels must go through `MenuSkin.Scale` (the timeline's lane constants, tile sizes and the header height now do). Panel sizes are kept in design units (`PanelPlace.Size`; `Scaled()` when applied, `/ MenuSkin.Zoom` when a bar is dragged). `UpdateZoom` runs when a window change is over (not while an edge is dragged: `userResizing`) and repaints once after 80 ms. Caution: `PrintWindow` captures of the editor right after a zoom change show a black header (a capture artefact: `DrawToBitmap` of the header is fine).
- GUIDE: `EditorGuideWindow.cs` (a `MenuWindow` tool window, 5 tabs of plain text that wraps to the window width and is rebuilt on resize) opened by `VideoEditorForm.Guide.cs` (Guide button, F1). When a feature or key changes, update its text there too.
- MIXER: `VideoEditorForm.Mixer.cs` + `EditorMixer.cs` (strip under the player; `AudioLevels` measures each file once with ffmpeg into 50 ms peaks, `LevelMeter` draws dB; `RefreshMixer` is called on selection / project / playhead / clock changes; the slider uses `Live`/`EndLive` like Adjust).
- VOLUME PARTS: `EditItem.Segments` (`VolumeSegment` From/To in clip seconds, Percent of the clip volume), `SegmentGain/SegmentPeak`; export adds `volume=...:eval=frame` per part after speed; preview uses `PreviewVolume` (scaled down by the loudest part because the player caps at 100 %); Split divides the parts; UI in the Audio tab (`AddVolumePart` in Mixer.cs); colours keys `louder` / `quieter`.
- TRIM: `VideoEditorForm.Trim.cs` (Trim... window with first/last frame, Q / W trim to the playhead; In/Out are source seconds so a trim can be widened again; Reverse swaps start and end).
- Window modes: Windowed (resizable via WM_NCHITTEST, maximise/restore), Windowed fullscreen (`F11`), Fullscreen player (`F`: picture only, controls on mouse move). Settings: `EditorMode, EditorBounds, EditorFormat/Quality/Size/MaxSize/Normalize/Fps, EditorTimelineHeight, EditorFollowPlayhead, EditorThumbnails, EditorFolder`.
- Keys: Space play, S / Ctrl+B split, Delete remove (gap closes), Ctrl+D duplicate, Ctrl+Z/Y undo/redo, Ctrl+E export, Ctrl+S/O save/import, arrows step (Shift 5 s, Ctrl a frame), +/- zoom, `\` fit, F11, F, Esc.

Known limits (be honest about them): no keyframes/speed curves/masks/blend modes/AI features/voice recording/templates; transitions only on the main lane; stickers are one-colour icons (colour ones come from the user's PNGs);
filters/effects/animations show only in the exact paused picture and the export (live playback shows layers but not filters); auto captions are as accurate as the Windows recogniser; fullscreen modes were verified by size/visibility logic only, not on a real screen.

Things that went wrong and were fixed (so they are not repeated): layering did not exist (only reordering) - now drag between lanes; xfade failed after a `concat` and with mixed fps (timebase/fps mismatch); `drawtext` died on `%` and on `C:` paths; fades with negative start; `-t` placed after `-i` broke speed changes;
controls docked in the wrong order (the Fill control must be added first); sliders must not rebuild the details panel mid-drag (`editing` flag); keys such as S/Space must not fire while typing in a TextBox.

### Memory (the user's target: menu + UtilTube 100 - 120 MB, with the editor 200 - 220 MB)
Measured with harnesses that open MainForm / TubeClient / VideoEditorForm offscreen and print private bytes, working set and the managed heap (managed memory is tiny, 3 - 25 MB: the cost is native). What was found and done:
- The WPF media pipeline (MediaElement / MediaPlayer) costs about 90 - 110 MB the first time a video opens, and is never given back fully. So the editor no longer opens the player while paused: the exact ffmpeg picture is shown (`ShowMain` returns early when paused with nothing loaded), the player opens on Play and is released after 20 s of pause (`ReleaseMedia`).
- `WpfLite.Prepare()` sets WPF to software drawing (about 30 MB less; Setup > Video editor > Light video windows). It must run before the first WPF window.
- `EditorProxy`: big clips (> 600 px high) get a 480p copy in `%TEMP%\UtilMaster3000-preview` (made once by ffmpeg in the background) that the editor plays; paused picture and export use the original (Setup > Smooth preview).
- `MemoryTrimmer.StartGuard`: every 5 s, when another program has been in front for 10 s or nothing was touched for a minute, a full GC (+ LOH compaction) and `EmptyWorkingSet`; never during a recording or a playing video / editor. Each trim is logged to `memory.log` (last 200 lines).
- `ThumbCache` disposes evicted thumbnails (native memory that a quiet GC would never free); Store apps (`Get-StartApps` via PowerShell) are cached for 3 days in `startapps.json`.
- Helpers: each `yt-dlp` is a Python program (60 - 80 MB private, 2 - 4 run at once) that Task Manager counts under the app. `MemoryTrimmer.TrimHelpers` empties their working sets every 30 s (66 MB -> 0 in a test; they page back what they need) and, when away, ffmpeg's too; `PrefetchGate` is 1 (was 2). Measured with the harnesses: opening the video editor costs about 64 MB private and a closed editor gives none of it back, of which about 51 MB is the WPF runtime that the first `ElementHost` / MediaElement loads (an empty `ElementHost` alone: 11 -> 62 MB). The biggest memory win still open is creating the editor's WPF parts (`host`, `media`, `shown`, `effectMedia`, `stage`, about 60 uses) only when the first video is played, and showing the paused picture in a plain WinForms surface until then. UtilTube opens without WPF (about 30 MB private).
- Not worth it (measured): invariant globalization (2 MB), Release instead of Debug (same), decoding the 7500 px background (it is shrunk to 1200 px and freed).
- What the numbers look like (Debug build, offscreen, working set / private): menu 85 / 38; + UtilTube after browsing 120 / 80; + editor with clips, paused 185 / 120; while playing about 250 / 190, back near 20 / 110 after a pause and an away trim. Playing stays the peak because decoding a video costs memory no matter what.

## 7. Release process (the user does it)

1. Commit. 2. `powershell -ExecutionPolicy Bypass -File .\make-release.ps1` (needs `<Version>` bumped, CHANGELOG top entry). 3. `git push origin main`, `git tag v1.0.3`, `git push origin v1.0.3`.
4. GitHub release with `UtilMaster3000.exe` (exact name) + the zip. Dev builds (a `UtilMaster3000.dll` next to the exe) only open the release page when checking for updates.
Before releasing 1.0.3: verify a single-file publish still loads System.Speech (not yet checked), and decide the date in CHANGELOG.

## 8. Tooling pitfalls seen in this project

- Bash tool: unbalanced quotes inside long heredocs/`sed` break the command; `sed a\` multi-line inserts collapse to one line; an empty variable in `sed "${n}r file"` hits every line;
  `python - <<EOF` hangs (never use python here); `sed -i '/^{$/,$d'` deletes far more than intended. Prefer the Edit/Write tools, line numbers, or `r file` with a file made by Write.
- Write requires the file to have been Read in the session; Edit needs a unique match; icons in source are private-use characters (they print as nothing) - anchor edits on neighbouring text.
- `git checkout -- file` may be refused by the permission classifier; rebuild from `git show HEAD:file` instead.
- Build output paths: never build over `bin\` while the app runs (use `-o <scratch>`), then do the real build only for "Install it".

- Hidden-desktop tests: `SetThreadDesktop` covers only the thread that calls it; a thread the code under test starts lands on the user's real desktop
  and its windows are SEEN. Start the whole test as a child process with `STARTUPINFO.lpDesktop` set to the hidden desktop, and check the desktop's name before drawing.
- Chain "build then run" so a failed build runs nothing (a pipe through `grep` hides the failure and the old exe runs again).
- Never call the real `SetSystemCursor` in a test (it changes the user's pointer whatever the desktop): replace `SystemCursors.Put` / `Reload` / `Mark`.

## 9. Open items / ideas

- The user's plans for 1.0.4 (told 2026-12-05): (1) allow custom docking - the desktop bar docks to any edge (UI/DockBarWindow.cs, MainForm.DockBar.cs, add a part in BarParts + AddBarPart; style editor UI/DockBarStyleWindow.cs); free docking of other windows is not done, (2) improvements to the clip editor, (3) cursor effects, (4) a custom emoji menu where symbols can be saved, (5) the Ubuntu-style app menu - DONE (UI/AppGridWindow.cs, MainForm.AppGrid.cs lists the tools, App/AppGridSettings.cs, IconGrid in the UI kit; add a tool with one line in `AppTools()`). 1.0.4 is started: csproj `<Version>` 1.0.4; 1.0.3 is released and tagged.
- Media card (1.0.4): MainForm.Media.cs gives one `MediaState` (UtilTube, else `SystemMedia`, else window titles); UI/MediaCardWindow.cs shows the kit `MediaCard`. Automation/SystemMedia.cs calls Windows' media interface by method number (ids from System32WinMetadataWindows.Media.winmd; no TargetFramework change). Automation/AppVolume.cs is the per-program volume. To test without sound: a PowerShell 5.1 `MediaPlayer` playing a silent wav with `CommandManager.IsEnabled = $false` and its own SystemMediaTransportControls text and picture shows up as a player.

- Re-verify `docs/` claims after changes; keep README/CHANGELOG/What's new in step.
- Possible next steps the user may ask for: live filter preview, keyframes, speed curves, text-to-speech, voice-over recording, whisper.cpp dictation (local model the user supplies), effects on non-main items, undo for lane mute/hide.

- The user's plans for 1.0.5 (told 2026-12-10): (1) a desktop background system (animated, idle and the like); (2) app groups on the desktop: apps put together into one "folder" that opens on a single click and shows its apps the way Android does (a rounded panel over the desktop, not an Explorer folder). Reference: an Android app drawer with groups drawn as rounded tiles holding a 3 x 3 preview of their icons, a name under each. (2) is built: UI/DesktopGroups.cs (tiles owned by Progman and kept at the bottom, layered; the opened panel; WM_DROPFILES because OLE drops cannot reach an administrator copy), App/DesktopGroupSettings.cs, MainForm.Groups.cs, GroupArt in the UI kit. (1) is built (2026-12-14): `Wallpaper/` - `WallpaperEngine.cs` (a thread of its own, a window per screen under the desktop icons, pause rules, away / rotation), `DesktopLayer.cs` (where the window goes: Windows 11 24H2+ keeps it inside `Progman` under `SHELLDLL_DefView`, older ones in the `WorkerW` behind the icons), `WallpaperContent.cs` (scene, video, picture, GIF, folder), `Scenes.cs`; `App/WallpaperSettings.cs`, `UI/WallpaperWindow.cs`, `MainForm.Wallpaper.cs`. Needs `app.manifest` (a layered child window needs "Windows 8 or later" declared); WPF strips the layered flag from its own windows, so the window is a `NativeWindow` with an `HwndSource` inside. Never make these windows on the UI thread: their input queues join Explorer's. Tests use a made-up `Progman` on a hidden desktop; how it looks on a real screen only the user can see. "Idle" was taken to mean "a different one while you are away". Mouse interactions (2026-12-14): `Wallpaper/Interactions.cs` (lists, `PointerWatch`: a thread with no window that polls the mouse, never a hook and never on a thread with a desktop window; `WallpaperEffects` per screen) and `Wallpaper/Shaders.cs` (HLSL compiled at run time by Windows' d3dcompiler_47; ps_3_0 only draws with hardware rendering, so check shader effects in a window parked at -32000 captured with `PrintWindow(.., 2)`, after the video has its first picture). Wallpaper Engine items (2026-12-15): `Wallpaper/Workshop.cs` reads Steam's `steamapps/workshop/content/431960/<id>/project.json` (libraries from `libraryfolders.vdf`); Steam does the downloading (`steam://url/CommunityFilePage/<id>`, Subscribe needs Wallpaper Engine on the account); only video and picture items, a file cannot lead out of the item folder; `WallpaperWindow.FromSteam` waits up to 15 minutes by polling every 3 s; `WallpaperSettings.Titles` names the files. Own effects: `App/ParticleEffect.cs` (Roblox-like settings and presets), `Wallpaper/Particles.cs` (`Flipbook` frames tinted into cached premultiplied copies - lowering only alpha gives additive light in WPF; `ParticleSystem`), `UI/EffectEditorWindow.cs` (WPF preview in an ElementHost, `CurveEditor` / `GradientEditor` from the kit).

## 10. The general window system (UI/MenuWindow.cs)

New pop-up windows must NOT be built from the ground up. Derive from `MenuWindow` (header comment in the file has an example):
- `base(title, designSize, dialog: true)`: fixed dialog whose content scrolls inside `Body` (shrinks to small screens); `dialog: false` = resizable tool window (the editor Style window).
- `Rows` (`RowBuilder`): `Row`, `Wide`, `Head`, `Hint`, `Note`, `Drop`, `Slider(..., done:)` (live while dragging, `done` on release), `Toggle`, `Field`, `Folder` (`FolderPick`), plus static `Text`, `Check`, `MakeDrop`. Rows scale with the editor's text size. Call `Place(Rows.Table)`, then `Footer(Primary(...), Secondary(...))` (a pinned button bar). Use `Body.Controls.Add` for absolutely placed controls (Trim does).
- Free: menu colours/font/frame (`MenuSkin`), live re-skin on theme change (`Restyle()` virtual, call base), Esc closes, `CleanName`, `Shorten`.
- Ported so far: Export, Compress, Trim, Editor Style. Not yet: StickyNoteForm (custom painted), ImageAssetCropDialog, MenuOrderWindow, StyleStudio, VaultUi.
- Z-order gotcha: add the Fill control first, docked bars after it (WinForms lays out last-added first).
- **Live drags (rule):** anything resizable or draggable must update while the mouse moves, not on release. Cheap changes apply directly in the move handler; slow ones (an ffmpeg picture) go through `LatestWins` (`UI/LatestWins.cs`: `Request()` on every move, one run at a time from the newest values, `Stop()` on close/release). The video editor's `LiveFrame()` (Playback.cs) does this for sliders, clip edges and moves; `LiveRelayout()` (Layout.cs) re-wraps and redraws on window/panel resizing; `PanelSplitter.Live` fires per move.

Memory log: `%AppData%\UtilMaster3000\memory.log` also gets an "in use" line every 2 minutes (working set, private, windows open, ffmpeg / yt-dlp helpers). Task Manager counts those helpers under the app, so a high figure there is usually them.
