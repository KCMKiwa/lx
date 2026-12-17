# File map

Each C# file and the Swift original it ports. `Sources/LxCore` and `Tests/LxCoreTests` are the
Mac originals; the C# port keeps their names, algorithms, constants and tables.

## Solution

- `Lx.sln` — the solution: LxCore, Lx and LxCore.Tests.
- `.gitignore` — build output (`bin/`, `obj/`, `out/`).
- `install.ps1` — publishes `lx.exe` and installs it to `%LOCALAPPDATA%\Programs\lx`; ← `just install`.
- `tools/unicode_symbols.py` — generates `src/LxCore/Resources/UnicodeSymbols.txt` from the Unicode Character Database (Ubuntu's `unicode-data`).

## src/LxCore (net8.0, namespace `Lx.Core`, no Windows dependencies)

- `src/LxCore/LxCore.csproj` — class library; Markdig and Microsoft.Data.Sqlite; internals visible to the tests and `lx`; ← `Package.swift` target `LxCore`.
- `src/LxCore/AI.cs` — DeepSeek chat client, SSE stream reader (`ChatStream`), search/fetch tools, `HTTP` seam; ← `AI.swift`.
- `src/LxCore/AIImage.cs` — data URLs and MIME sniffing for pasted images, `IImageShrinker` seam; ← `AIImage.swift`.
- `src/LxCore/Apps.cs` — `AppItem`, `AppIndex` (`.app` scan), `Frecency`, `Ranker`, `IAppSource` seam; ← `Apps.swift`.
- `src/LxCore/Calculator.cs` — arithmetic parser and `%.10g` formatting; ← `Calculator.swift`.
- `src/LxCore/ClipboardStore.cs` — `ClipEntry`, `NewClip`, SQLite clipboard history with PNG files, `ClipboardPrivacy` (the Windows formats that keep a copy out of history); ← `ClipboardStore.swift`.
- `src/LxCore/Config.cs` — `Config` TOML subset parser, `Alias`, `ConfigError`, default path; ← `Config.swift`.
- `src/LxCore/ConfigFile.cs` — line-preserving config editor and the starter file; ← `ConfigFile.swift`.
- `src/LxCore/Countdown.cs` — `TimerSpec`, timer and alarm parsing, duration and clock formats; ← `Countdown.swift`.
- `src/LxCore/CurrencyConverter.cs` — ECB rates parsing and currency conversion; ← `CurrencyConverter.swift`.
- `src/LxCore/Database.cs` — minimal SQLite wrapper over SQLitePCLRaw (Microsoft.Data.Sqlite's engine); ← `Database.swift`.
- `src/LxCore/Definition.cs` — layout of dictionary text, `IDictionaryLookup` seam; ← `Definition.swift`.
- `src/LxCore/Dib.cs` — `Dib.ToBmp`, a clipboard DIB as a BMP file; no Swift original.
- `src/LxCore/FreeDictionary.cs` — `FreeDictionary` (dictionaryapi.dev request and JSON to styled runs), `FreeDictionaryLookup` (the Windows `IDictionaryLookup`), `DictionaryError`; Windows counterpart of the Dictionary Services call in `Commands/DefineCommand.swift`.
- `src/LxCore/GoogleTranslate.cs` — `GoogleTranslate` (supported languages, request, answer parsing), `KnownLanguage` (an `ILanguageRecognizer` for the detected language), `TranslationError`; Windows counterpart of the Translation framework calls in `Commands/TranslateCommand.swift`.
- `src/LxCore/FileSearch.cs` — Spotlight predicate, result ranking, folder hint, `IFileSearchProvider` seam, plus the Windows Search SQL (`WindowsSearchSql`) and the bounded folder walk it falls back to (`Walk`); ← `FileSearch.swift`.
- `src/LxCore/Fuzzy.cs` — fuzzy subsequence scoring and match positions; ← `Fuzzy.swift`.
- `src/LxCore/Hotkey.cs` — `Hotkey` parse/text/symbols, Win32 translation both ways (`Win32VirtualKey`, `FromWin32`), `PlatformText` (`alt` for opt on Windows), `Platform`, `HotkeyBinding`; ← `Hotkey.swift`.
- `src/LxCore/KeyStroke.cs` — `KeyStroke`, a key press as the Windows panel sees it (the `NSEvent` the Mac's panel reads), and `Shortcut`, how shortcuts are named and matched (`Ctrl+P` on Windows, `⌘P` on the Mac); no Swift original (the key code checks in `Panel.swift`, `Command.swift`, `LauncherController.swift`).
- `src/LxCore/PanelGeometry.cs` — `Frame`, `PanelLayout` (`Panel.Layout`) and every size and frame of the panel, toast and ⌘K menu in AppKit points, top-down; no Swift original (the numbers in `Panel.swift` and `Toast.swift`).
- `src/LxCore/StartMenu.cs` — `StartMenuApps`, the Windows `IAppSource`: Start menu shortcuts, uninstallers skipped; Windows counterpart of `AppIndex` in `Apps.swift`.
- `src/LxCore/ScriptLauncher.cs` — which scripts Windows can run and through which interpreter (PowerShell, Python, cscript), `FindOnPath`; no Swift original (the Mac runs scripts through `/usr/bin/env` and their shebang).
- `src/LxCore/Languages.cs` — language lookup, names, scripts, `LanguagePair`, `ILanguageRecognizer` seam; ← `Languages.swift`.
- `src/LxCore/Markdown.cs` — Markdown to styled runs, tables, wrapping (inline parsing via Markdig); ← `Markdown.swift`.
- `src/LxCore/LidSetting.cs` — `LidSetting` (`powercfg` arguments and output for the lid-close action), `KeepAwakeState` (`keep-awake.json`); Windows counterpart of `SleepSetting.swift`.
- `src/LxCore/Ports.cs` — `Listener`, port queries, `lsof -F` parsing, `IPortListenerSource` seam, plus `GetExtendedTcpTable` parsing (`ParseTcpTable`, `Listeners`); ← `Ports.swift`.
- `src/LxCore/QueryHistory.cs` — SQLite query history and `HistoryCursor`; ← `QueryHistory.swift`.
- `src/LxCore/Quicklink.cs` — quicklink URL expansion and encoding; ← `Quicklink.swift`.
- `src/LxCore/RunningTimers.cs` — `RunningTimer`, `TimerNotice` (the toast), `TimerFile` (`timers.json`), `TimerTray` (tray title, badge, menu titles); Windows counterpart of the notification and menu bar parts of `Timers.swift`.
- `src/LxCore/ScreenText.cs` — OCR/QR result picking and summaries, `IScreenTextReader` seam, `OcrScale`; ← `ScreenText.swift`.
- `src/LxCore/Scripts.cs` — `Script`, scripts folder scan and `lx.name`/`lx.mode` headers; ← `Scripts.swift`.
- `src/LxCore/SleepSetting.cs` — `pmset -g` parsing (Mac only); ← `SleepSetting.swift`.
- `src/LxCore/Symbols.cs` — `Symbol`, emoji and symbol table, symbol search; ← `Symbols.swift`.
- `src/LxCore/UnitConverter.cs` — unit table and conversion; ← `UnitConverter.swift`.
- `src/LxCore/SwiftText.cs` — Swift/Foundation string and number semantics the port relies on (character sets, grapheme counts, printf, `Double` description, NSString paths); no Swift original.
- `src/LxCore/Resources/UnicodeSymbols.txt` — Unicode names and emoji presentation for `Symbols` (Swift reads `Unicode.Scalar.Properties`); generated.

## src/Lx (net8.0-windows10.0.19041.0, WPF + Windows Forms)

Namespace `Lx`. Built on Linux, run on Windows 10/11. ⌘ is Ctrl throughout, ⌥ is Alt.

- `src/Lx/Lx.csproj` — the Windows app, `lx.exe`; references LxCore, System.Data.OleDb (Windows Search) and ZXing.Net (QR codes); ← `Package.swift` target `lx`.
- `src/Lx/lx.ico` — the app icon, rendered from `assets/AppIcon.icon` at 16–256 px.
- `src/Lx/app.manifest` — per-monitor (v2) DPI awareness, Windows 10 and later.
- `src/Lx/App.xaml` — application markup: no main window, explicit shutdown.
- `src/Lx/App.xaml.cs` — `App`: single instance (a second start opens the panel), notification registration, unhandled-error logging, quit; ← the `MainActor.assumeIsolated` block of `main.swift`.
- `src/Lx/Main.cs` — `AppDelegate`: database, clipboard store and watcher, timers, keep awake, commands, launcher, config apply and 2 s file check, hotkey registration and problems, launch at login (`HKCU\…\Run`); ← `main.swift`.
- `src/Lx/LauncherController.cs` — `LauncherController`; ← `LauncherController.swift`.
- `src/Lx/Panel.cs` — `PanelRow`, `PanelAction`, `Panel` (the WPF window: acrylic or solid background, query line, heading, list, preview, text, ⌘K menu, number hints, keys, focus hand-back); ← `Panel.swift`.
- `src/Lx/PanelViews.cs` — `PanelFont`, `RowCell`, `HoverTable` (the list, `NSTableView` with hover selection), `OverlayScroller`, `Spinner`; ← the view classes at the end of `Panel.swift`.
- `src/Lx/Theme.cs` — light and dark colours from the Windows app theme (`labelColor` and friends), followed live; no Swift original (AppKit's system colours).
- `src/Lx/Toast.cs` — `Toast`; ← `Toast.swift`.
- `src/Lx/HotkeyCenter.cs` — `HotkeyCenter` over `RegisterHotKey` and a message-only window; ← `HotkeyCenter.swift`.
- `src/Lx/Paster.cs` — `Paster` (remembers and restores the foreground window, sends Ctrl+V) and `Pasteboard` (clipboard writes with retries); ← `Paster.swift` and the `NSPasteboard` calls of `LauncherController.swift`.
- `src/Lx/ProcessRunner.cs` — `ProcessRunner`; ← `ProcessRunner.swift`.
- `src/Lx/StatusItem.cs` — `StatusItem`, the tray icon a command shows while it runs, with an optional text badge (`NSStatusItem` in `Timers.swift`, `KeepAwake.swift`).
- `src/Lx/ClipboardWatcher.cs` — `ClipboardWatcher` (`AddClipboardFormatListener`, reading text, rich text, images and files, writing entries back); ← `ClipboardWatcher.swift`.
- `src/Lx/Images.cs` — `Images` (decode, PNG, DIB) and `ImageShrinker`, the WPF `IImageShrinker`; ← the image code of `ClipboardWatcher.swift` and `AIImage.swift`'s AppKit half.
- `src/Lx/Processes.cs` — `Processes`: the apps with windows, names, frontmost app, quit and force quit; ← the `NSRunningApplication` calls of `KillCommand.swift` and `ClipboardWatcher.swift`.
- `src/Lx/Notifications.cs` — `Notifications`: lx's AppUserModelID and scheduled toasts; ← the `UNUserNotificationCenter` calls of `Timers.swift`.
- `src/Lx/Timers.cs` — `Timers`, `TimerMenu` (the tray countdown); ← `Timers.swift`.
- `src/Lx/KeepAwake.cs` — `KeepAwake` (`SetThreadExecutionState`, `powercfg` lid action, tray cup); ← `KeepAwake.swift`.
- `src/Lx/ScreenRegion.cs` — `ScreenRegion`, the dimmed crosshair over every screen that picks a region or a window; Windows counterpart of `screencapture -i` in `Commands/OCRCommand.swift`.
- `src/Lx/Workspace.cs` — open, reveal, default app, shell icons; ← the `NSWorkspace` calls.
- `src/Lx/Win32.cs` — the Win32, DWM and shell P/Invoke declarations; no Swift original.
- `src/Lx/Log.cs` — `Log` (`%LOCALAPPDATA%\lx\lx.log`), `PhaseTimer` (logs a slow opening or query change, phase by phase) and `AppPaths`; ← `let log = Logger(…)` in `main.swift`.
- `src/Lx/Commands/Command.cs` — `Action`, `Output`, `Detail`, `CommandKey`, `CommandAction`, `Command`, `ModeCommand`, `Inline`, `InlineResult`, `BuiltIns`; ← `Commands/Command.swift`.
- `src/Lx/Commands/Icon.cs` — `Icon`: app icons and the tiled glyphs for SF Symbols; ← `Commands/Icon.swift`.
- `src/Lx/Commands/CalculatorInline.cs` — ← `Commands/CalculatorInline.swift`.
- `src/Lx/Commands/UnitInline.cs` — ← `Commands/UnitInline.swift`.
- `src/Lx/Commands/CurrencyInline.cs` — ← `Commands/CurrencyInline.swift`.
- `src/Lx/Commands/QuicklinkCommand.cs` — ← `Commands/QuicklinkCommand.swift`.
- `src/Lx/Commands/ScriptCommand.cs` — `ScriptCommand`, `ScriptListCommand`; ← `Commands/ScriptCommand.swift`.
- `src/Lx/Commands/WebSearchCommand.cs` — ← `Commands/WebSearchCommand.swift`.
- `src/Lx/Commands/SettingsCommand.cs` — `SettingsCommand`, `SettingEditor`; ← `Commands/SettingsCommand.swift`.
- `src/Lx/Commands/InitConfigCommand.cs` — ← `Commands/InitConfigCommand.swift`.
- `src/Lx/Commands/QuitCommand.cs` — ← `Commands/QuitCommand.swift`.
- `src/Lx/Commands/DefineCommand.cs` — ← `Commands/DefineCommand.swift`.
- `src/Lx/Commands/FindCommand.cs` — `FindCommand`, `WindowsFileSearch` (Windows Search over OLE DB, folder walk fallback); ← `Commands/FindCommand.swift`.
- `src/Lx/Commands/AICommand.cs` — ← `Commands/AICommand.swift`.
- `src/Lx/Commands/ClipboardCommand.cs` — ← `Commands/ClipboardCommand.swift`.
- `src/Lx/Commands/EmojiCommand.cs` — ← `Commands/EmojiCommand.swift`.
- `src/Lx/Commands/KillCommand.cs` — `KillCommand`, `WindowsPorts` (`GetExtendedTcpTable`); ← `Commands/KillCommand.swift`.
- `src/Lx/Commands/TranslateCommand.cs` — ← `Commands/TranslateCommand.swift`.
- `src/Lx/Commands/TimerCommand.cs` — ← `Commands/TimerCommand.swift`.
- `src/Lx/Commands/KeepAwakeCommand.cs` — ← `Commands/KeepAwakeCommand.swift`.
- `src/Lx/Commands/OCRCommand.cs` — `OCRCommand`, `WindowsScreenTextReader` (Windows.Media.Ocr, ZXing.Net); ← `Commands/OCRCommand.swift`.

## tests/LxCore.Tests (xUnit, net8.0)

- `tests/LxCore.Tests/LxCore.Tests.csproj` — test project; ← `Package.swift` target `LxCoreTests`.
- `tests/LxCore.Tests/GlobalUsings.cs` — `Xunit` and `Lx.Core` usings.
- `tests/LxCore.Tests/AITests.cs` — ← `AITests.swift`.
- `tests/LxCore.Tests/ConfigTests.cs` — Config, Hotkey, ConfigFile and HotkeyText suites, plus Windows hotkey cases; ← `LxCoreTests.swift`.
- `tests/LxCore.Tests/LanguagesTests.cs` — ← `LanguagesTests.swift`.
- `tests/LxCore.Tests/LxCoreTests.cs` — the other suites of `LxCoreTests.swift` (Fuzzy … SleepSetting).
- `tests/LxCore.Tests/MarkdownTests.cs` — ← `MarkdownTests.swift`.
- `tests/LxCore.Tests/ScreenTextTests.cs` — ← `ScreenTextTests.swift` (recognition through a fake reader).
- `tests/LxCore.Tests/SwiftTextTests.cs` — checks of `SwiftText`; no Swift original.
- `tests/LxCore.Tests/WindowsShellTests.cs` — `KeyStroke`, `Shortcut`, `Hotkey.FromWin32`/`PlatformText`, `PanelGeometry`, `StartMenuApps`, `ScriptLauncher`; no Swift original.
- `tests/LxCore.Tests/WindowsCommandsTests.cs` — the Windows halves of the commands: timers file and tray, dictionary and translation answers, Windows Search SQL and folder walk, TCP tables, `powercfg` output, DIBs, clipboard privacy, OCR scale; no Swift original.
