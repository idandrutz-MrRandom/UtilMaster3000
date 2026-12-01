# UtilMaster3000 - notes for Claude

Read `docs/README.md` first: it holds everything discussed so far (the user's standing rules, the code layout, how to test, the video editor design, pitfalls).

Rules that matter most:
- "Install it" means stop the app, `dotnet build -c Debug`, restart `bin\Debug\net8.0-windows\UtilMaster3000.exe`. Only when asked. Build tests into a scratch folder with `-o`.
- Never test on the user's screen: headless, windows at -32000, no injected keys on the real desktop.
- Do not commit or push unasked (no Co-Authored-By lines). The user publishes releases.
- Everything must follow the menu's style (`UI/Theme.cs`, `Media/MenuSkin.cs`), be customisable, and have a README line, a CHANGELOG bullet and a "What's new" row.
- Nothing may be downloaded or bundled to grow the app: assets are the user's own local files.
- Avoid python and long quoted heredocs in the shell; use the Edit/Write tools.
- New pop-up windows derive from `MenuWindow` (UI/MenuWindow.cs, see docs/README.md section 10); do not hand-build rows, buttons and dialog setup.
- Reusable UI (controls, animations) goes in the UI kit `UtilMaster3000.Ui/`: read `UtilMaster3000.Ui/CLAUDE.md` first (rules, recipes, template). It draws only with `Kit.Style`, never `MenuSkin`/`Theme`/settings; new controls derive from `KitControl` and are registered with `[KitComponent]` + `[KitSample]`; move old ones in when you touch them.
