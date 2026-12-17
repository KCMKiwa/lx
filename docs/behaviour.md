# Behaviour

## Launcher

- Arithmetic shows its result as the first row; ↵ copies it. Supports
  `+ - * / % ^`, parentheses, `pi`, `e`,
  `sqrt abs round floor ceil ln log sin cos tan asin acos atan` (also
  `arcsin arccos arctan`). A leading `=` forces it; ↑ on `=` recalls past
  calculations.
- Conversions like `5 km to mi`, `100f in c` or `1/2 cup as ml`, optionally
  after `=`; ↵ copies the number. Covers length, area, volume, mass,
  temperature, time, speed, data, energy, pressure and angle.
- Currencies like `100 usd to chf`, `$20 in €` or `chf 3*4 as eur`, at the ECB's
  daily reference rates (about 30 currencies); the hint shows their date. Rates
  are cached and fetched again after six hours; the hint warns once they are
  over five days old. ↵ copies the amount.
- With no matching name and no leading `=`, rows offer the query to modes like
  `define` and `find`, and to "search the web", which opens `search_url`.

## Commands

- `define [word]`: definition from the first matching dictionary enabled in
  Dictionary.app. ↑ ↓ scroll.
- `find [name]`: up to 50 Spotlight matches containing every word, home folder
  first. ↵ opens, ⌘R reveals in Finder, ⌘L copies the path.
- `ai [question]`: streams an answer from DeepSeek (`deepseek-flash`), which may
  search and read the web, as Markdown with math in Unicode; links are
  clickable. Needs `DEEPSEEK_API_KEY` in your login shell; without it, `ai` is
  hidden. ↵ follows up, `ai` alone shows the last conversation, `ai question`
  starts a new one. ⌘N new conversation, ⌘. stop, ⌘↵ copy answer and close, ⌘T
  cycle thinking (low, high, max). ⌘V with an image or image file on the
  clipboard attaches it to the next question (shrunk to 2048 px), ⇧⌘⌫ drops
  attached images; images pasted from clipboard history attach the same way.
- `translate [from] <to>`: translates the text you type on-device with Apple
  Translation, as you type. Languages are codes (`de`, `pt-PT`); one is the
  target and the source is detected. With two, text already in the target goes
  the other way. `translate` alone takes the languages at the start of the
  query, like `en de Krankenhaus`. ↵ pastes, ⌘↵ copies. A language that isn't
  downloaded says so, and ↵ opens Language & Region to add it.
- `clipboard history [query]`: past clips with a preview. ↵ pastes, ⌘↵ copies,
  ⌘P pins, ⌘⌫ deletes, ⇧⌘⌫ asks before clearing unpinned clips. `/` searches.
- `emoji [name]`: emoji and symbols matched by word prefix, symbol or code point
  (`u+2192`); recent ones first. ↵ pastes, ⌘↵ copies, ⌘L copies the code point.
- `kill [name]`: running apps; ↵ quits, ⌘↵ force quits. `kill :3000` lists
  processes on that TCP port; ↵ SIGTERM, ⌘↵ SIGKILL.
- `timer [duration] [label]`: e.g. `timer 10m tea` or `1h30m`; a bare number is
  minutes. A time of day instead (`14:30`, `2pm`, `at 7:15am`) sets an alarm for
  its next occurrence. Notifies when done, even if lx quit. The menu bar counts
  down the soonest; `timer` alone lists them, ⌘⌫ cancels.
- `keep awake`: toggles `pmset disablesleep`, so the Mac stays awake even with
  the lid closed, until you toggle it off (it outlasts lx). A toast confirms;
  while on, a cup sits in the menu bar and its menu turns it off. Needs a
  sudoers rule like `you ALL=(root) NOPASSWD: /usr/bin/pmset disablesleep 1` and
  the same for `disablesleep 0`.
- `ocr`: select a screen region (space picks a window, ⎋ cancels); its text is
  copied and a toast at the bottom of the screen confirms it. If the region
  holds a QR code, only the code's contents are copied, never the text.
  Recognised on-device with Vision. Needs Screen Recording permission; lx asks
  the first time and needs a restart once granted.
- `init config`: writes a starter `config.toml` (never overwrites) and opens it.
- `<keyword> [query]`: opens a `[quicklinks]` URL with the query in `{query}`.

Pasting needs Accessibility permission; until granted, ↵ only copies.

## Scripts

Each executable in `~/.config/lx/scripts` is a command named after the file
without its extension. ↵ runs it with the typed text as `$1`; output shows in
the panel, no output closes it, failure shows stderr. Runs via `/usr/bin/env`
with Homebrew and `~/.local/bin` on `PATH`, killed after 10 seconds. Comments
(`#`, `//`, `--`) in the first ten lines can set:

- `lx.name: <name>`: display name.
- `lx.mode: list`: re-run on every keystroke, one row per output line; ↵ copies
  the line.

## Clipboard history

Recording is off by default. When history is empty and recording is off,
`clipboard history` offers “Press ↵ to enable clipboard history”. ↵ saves
`clipboard_history = true` in `config.toml` and starts recording new copies.
Toggle recording in `lx settings` without deleting saved clips.

lx keeps the newest 500 unpinned clips plus all pinned clips. The old
`history_size` setting has no effect and does not turn recording on.

⇧⌘⌫ or `clear unpinned` in the ⌘K menu opens a confirmation with `cancel`
selected. Press ⎋ to go back, or select `clear all unpinned clips` and press ↵
to delete every unpinned clip, even those outside the current search.

Stores text, rich text, images and files in `~/Library/Application Support/lx`.
Skips concealed or transient entries (password managers), text over 1 MB and
images over 20 MB.

Pasting into the panel: a mode you type into, like `ai`, `define` or `find`,
counts as the frontmost app. A mode opened over it by a `[hotkeys]` or
`[panel_hotkeys]` entry stacks on top, so ⎋ goes back to it, and ↵ in clipboard
history or `emoji` pastes at the end of its query instead of into the app
behind. Opened from the launcher's search, or over a mode with a heading
(clipboard history, settings), they paste into the app behind as usual.

## Settings

`lx settings` lists every option. ↵ toggles or edits with live validation, ⌘⌫
resets or removes, ⌘O opens the file. Saving rewrites only that line and never
writes an invalid file. For hotkeys, press the keys or type them.

Hotkeys combine `cmd`, `shift`, `opt`, `ctrl` with a letter, digit, `space`,
`return`, `tab`, `f1`–`f12` or punctuation.

- `[hotkeys]`: run what you'd type in the launcher, from anywhere. Apps open
  without the panel, modes open it, scripts run in the background.
- `[panel_hotkeys]`: the same, only while the panel has focus. Can't share a key
  with `[hotkeys]`.
- `[aliases]`: a word that stands for an app or command; trailing text is passed
  on (`d word` → `define word`). Can't share a quicklink's keyword.

## Extending lx

Add a command by conforming to `Command` (or `ModeCommand` for its own prompt)
in `Sources/lx/Commands` and listing it in `builtInCommands`. Inline results
like the calculator conform to `Inline` and go in `builtInInlines`. Extensions
return an `Action` or `Output`; the launcher renders it.

## Windows

The Windows port (`windows/`) behaves the same except:

- ⌘ in shortcuts is Ctrl, ⌥ is Alt. `launcher_hotkey` defaults to
  `alt+space`. In hotkeys `cmd` is an alias of `ctrl`, `alt` of `opt`, and
  `win` adds the Windows key.
- `define`: English only, from dictionaryapi.dev.
- `find`: Windows Search's index; without it, walks the home folder. ⌘R shows
  the file in Explorer.
- `translate`: online with Google Translate.
- `kill`: ↵ closes the app's windows (`WM_CLOSE`), ⌘↵ ends the process. On a
  port, ↵ runs `taskkill`, ⌘↵ ends the process at once.
- `timer`: the tray counts down the soonest as a badge; done timers are Windows
  notifications, shown even if lx quit.
- `keep awake`: keeps the PC from sleeping while lx runs and sets the power
  plan's lid-close action to do nothing; turning it off restores the plan's
  action. Needs no administrator. A restarted lx takes it up again.
- `ocr`: Windows OCR, which needs an OCR language installed (Settings → Time &
  language → Language & region); QR codes are read with ZXing.
- No Accessibility or Screen Recording permissions.
- Scripts: files whose extension is in `PATHEXT` run by themselves, `.ps1` via
  PowerShell, `.py` via `py` (or `python`), Windows Script Host files via
  `cscript`.
- Config is `%USERPROFILE%\.config\lx\config.toml`; data, clipboard history
  and the log live in `%LOCALAPPDATA%\lx`. The log notes an opening of the
  panel or a query change that took over 200 ms, with where the time went.
- `launch_at_login` uses the current user's `Run` key
  (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`).
- The panel has DWM's acrylic backdrop on Windows 11 22H2 and later, a solid
  background on older versions.
