# UtilMaster3000.Ui - instructions for working in the UI kit

Read this before adding or changing anything in this folder. (Longer notes: `../docs/UI-LIBRARY.md`.)

## What this folder is

The reusable interface layer of UtilMaster3000: controls, motion (animations), and the style they draw with. It is a separate
project (`UtilMaster3000.Ui.csproj`) that the program references. **It must not know the program.**

## Hard rules

1. **No program types.** Never reference `MenuSkin`, `Theme`, `AppSettings`, `MainForm`, the editor, UtilTube, or anything from
   the main project. The project cannot see them (and must keep it that way). Data comes in through constructors, properties, events.
2. **Draw only with the style.** Colours, thickness, radius, fonts and sizes come from `Kit.Style` (`IUiStyle`). Inside a
   `KitControl` use `Style`, `S(designPixels)` and `F(size, style)`. No hard-coded colours, no `new Font(...)`, no raw pixel sizes
   (a literal like `7` or `22` is a design size: wrap it in `S(...)`).
3. **No settings, no files, no network.** The kit has no persistence.
4. **Public API gets XML docs** (`/// <summary>`), one short sentence about when to use it.
5. **Every component is registered:** `[KitComponent("Group", "one sentence")]` on the class, and if it can be shown alone, one
   `[KitSample] public static Control Sample()`. The catalog, the gallery and `KitCatalog.Describe()` are built from these.
6. **Cleanup:** every timer, event subscription and native handle is released on every exit path (dispose, handle destroyed).

## Recipe: a new control (copy `Templates/Control.template.cs.txt`)

1. File `Controls/<Name>.cs`, namespace `UtilMaster3000.Ui`, `public sealed class <Name> : KitControl`.
2. Put `[KitComponent("Controls", "...")]` on it and a `[KitSample]` method.
3. Override `PaintContent(Graphics g)` only (the background is already painted). Use `Draw.FillRounded`, `Draw.OutlineRounded`,
   `Draw.Text`, `UiColor.Mix` for the usual things. Keep painting cheap (no allocations in hot loops other than short `using` pens/brushes).
4. Cache anything built from the style in `OnStyleChanged()` (it runs when the theme, text size or zoom changes; the control is
   repainted right after).
5. Raise events for what the program must react to; take what the program must provide through the constructor or a property
   (use `Func<>` / `Action` for callbacks).
6. Add the file's one-liner to the table in `../docs/UI-LIBRARY.md` (or regenerate it from `KitCatalog.Describe()`).
7. Check: build, then open `KitGallery.Create()` off-screen and capture it (see Testing).

## Recipe: something the style does not offer yet

Add it in **three places only**: the `IUiStyle` interface and the plain default inside `Kit.cs`, and `MenuUiStyle` in the main
project (`../UI/MenuUiStyle.cs`). Then every control can use it. Do not read it from anywhere else.

## Recipe: motion (animations)

Put it in `Motion/`. It must work from plain inputs (pictures, rectangles, durations), never from program state. Heavy animation
runs on its own thread (see `MorphRun`) so a busy window does not stall it. Mark with `[KitComponent("Motion", ...)]`.

## Moving an old control in from the main project

Replace `MenuSkin.X` with `Kit.Style.X` (or `Style.X` in a `KitControl`), program types with constructor arguments or events,
change the base to `KitControl`, rename `OnPaint` to `PaintContent` (drop its own `Clear`), add the attributes, move the file, build the whole
solution. Keep behaviour identical; if the old one painted something unusual, say so in a comment.

## Naming and layout

- `Controls/` one control per file, file name = class name. `Motion/` animations. `Kit.cs` style and the global. `Draw.cs` drawing
  helpers. `Catalog.cs` / `Gallery.cs` discovery and the demo window. `Templates/` copy-paste starts (`.txt`, never compiled).
- Names are plain words: `TabStrip`, `PanelSplitter`, `FadeGhost`. No `My`, no `Custom`, no prefix.
- Design sizes are what the control would be at zoom 1.0 (the program's reference window is 1600 x 900).

## Testing

- Build the whole thing into a scratch folder: `dotnet build UtilMaster3000.csproj -c Debug -o <scratch>`.
- Headless: create `KitGallery.Create()` (or just the control), put it at (-32000, -32000), show it, `PrintWindow(handle, dc, 2)` into a
  bitmap and look at the PNG. Never test on the user's screen. See `../docs/test-harness/kit-gallery.cs.txt`.
- Without `Kit.Style` set the plain dark style is used, so a control can be tested without the program.
