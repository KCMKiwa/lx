# File map

Each C# file and the Swift original it ports. `Sources/LxCore` and `Tests/LxCoreTests` are the
Mac originals; the C# port keeps their names, algorithms, constants and tables.

## Solution

- `Lx.sln` — the solution: LxCore, Lx and LxCore.Tests.
- `.gitignore` — build output (`bin/`, `obj/`).
- `tools/unicode_symbols.py` — generates `src/LxCore/Resources/UnicodeSymbols.txt` from the Unicode Character Database (Ubuntu's `unicode-data`).

## src/LxCore (net8.0, namespace `Lx.Core`, no Windows dependencies)

- `src/LxCore/LxCore.csproj` — class library; Markdig and Microsoft.Data.Sqlite; ← `Package.swift` target `LxCore`.
- `src/LxCore/AI.cs` — DeepSeek chat client, SSE stream reader (`ChatStream`), search/fetch tools, `HTTP` seam; ← `AI.swift`.
- `src/LxCore/AIImage.cs` — data URLs and MIME sniffing for pasted images, `IImageShrinker` seam; ← `AIImage.swift`.
- `src/LxCore/Apps.cs` — `AppItem`, `AppIndex` (`.app` scan), `Frecency`, `Ranker`, `IAppSource` seam; ← `Apps.swift`.
- `src/LxCore/Calculator.cs` — arithmetic parser and `%.10g` formatting; ← `Calculator.swift`.
- `src/LxCore/ClipboardStore.cs` — `ClipEntry`, `NewClip`, SQLite clipboard history with PNG files; ← `ClipboardStore.swift`.
- `src/LxCore/Config.cs` — `Config` TOML subset parser, `Alias`, `ConfigError`, default path; ← `Config.swift`.
- `src/LxCore/ConfigFile.cs` — line-preserving config editor and the starter file; ← `ConfigFile.swift`.
- `src/LxCore/Countdown.cs` — `TimerSpec`, timer and alarm parsing, duration and clock formats; ← `Countdown.swift`.
- `src/LxCore/CurrencyConverter.cs` — ECB rates parsing and currency conversion; ← `CurrencyConverter.swift`.
- `src/LxCore/Database.cs` — minimal SQLite wrapper over SQLitePCLRaw (Microsoft.Data.Sqlite's engine); ← `Database.swift`.
- `src/LxCore/Definition.cs` — layout of dictionary text, `IDictionaryLookup` seam; ← `Definition.swift`.
- `src/LxCore/FileSearch.cs` — Spotlight predicate, result ranking, folder hint, `IFileSearchProvider` seam; ← `FileSearch.swift`.
- `src/LxCore/Fuzzy.cs` — fuzzy subsequence scoring and match positions; ← `Fuzzy.swift`.
- `src/LxCore/Hotkey.cs` — `Hotkey` parse/text/symbols, Win32 translation, `Platform`, `HotkeyBinding`; ← `Hotkey.swift`.
- `src/LxCore/Languages.cs` — language lookup, names, scripts, `LanguagePair`, `ILanguageRecognizer` seam; ← `Languages.swift`.
- `src/LxCore/Markdown.cs` — Markdown to styled runs, tables, wrapping (inline parsing via Markdig); ← `Markdown.swift`.
- `src/LxCore/Ports.cs` — `Listener`, port queries, `lsof -F` parsing, `IPortListenerSource` seam; ← `Ports.swift`.
- `src/LxCore/QueryHistory.cs` — SQLite query history and `HistoryCursor`; ← `QueryHistory.swift`.
- `src/LxCore/Quicklink.cs` — quicklink URL expansion and encoding; ← `Quicklink.swift`.
- `src/LxCore/ScreenText.cs` — OCR/QR result picking and summaries, `IScreenTextReader` seam; ← `ScreenText.swift`.
- `src/LxCore/Scripts.cs` — `Script`, scripts folder scan and `lx.name`/`lx.mode` headers; ← `Scripts.swift`.
- `src/LxCore/SleepSetting.cs` — `pmset -g` parsing (Mac only); ← `SleepSetting.swift`.
- `src/LxCore/Symbols.cs` — `Symbol`, emoji and symbol table, symbol search; ← `Symbols.swift`.
- `src/LxCore/UnitConverter.cs` — unit table and conversion; ← `UnitConverter.swift`.
- `src/LxCore/SwiftText.cs` — Swift/Foundation string and number semantics the port relies on (character sets, grapheme counts, printf, `Double` description, NSString paths); no Swift original.
- `src/LxCore/Resources/UnicodeSymbols.txt` — Unicode names and emoji presentation for `Symbols` (Swift reads `Unicode.Scalar.Properties`); generated.

## src/Lx (net8.0-windows10.0.19041.0, WPF + Windows Forms)

- `src/Lx/Lx.csproj` — the Windows app, `lx.exe`; references LxCore; ← `Package.swift` target `lx`.
- `src/Lx/App.xaml` — application markup; placeholder.
- `src/Lx/App.xaml.cs` — application class; placeholder for the panel, tray and hotkeys (`Sources/lx`).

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
