# lx

`lx` is a keyboard launcher for macOS and Windows. Open apps, files and
quicklinks, run your scripts, dig through clipboard history, look up or
translate words, grab emoji, copy text off the screen, or ask an AI that can
search the web.

It stays out of sight: no Dock or taskbar icon, no menu bar or tray icon unless
a timer runs or it keeps the computer awake, just a text-only panel in Iosevka
Term.

## Download

Get the latest version from the
[Releases page](https://github.com/KCMKiwa/lx/releases/latest).

### Windows

Requires Windows 10 (version 1903 or later) or Windows 11. Nothing else to
install: `lx.exe` is a single file.

1. Open PowerShell (Start → type `powershell` → ↵), paste these lines as they
   are and press ↵:

   ```powershell
   [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
   $d = "$env:LOCALAPPDATA\Programs\lx"
   New-Item -ItemType Directory -Force $d | Out-Null
   Get-Process lx -ErrorAction SilentlyContinue | Stop-Process -Force
   Start-Sleep 1
   $url = "https://github.com/KCMKiwa/lx/releases/latest/download/lx.exe"
   Invoke-WebRequest $url -OutFile "$d\lx.exe"
   Start-Process "$d\lx.exe"
   ```

   This downloads `lx.exe` to `%LOCALAPPDATA%\Programs\lx` and starts it. Run
   the same lines again to update: they quit a running lx first.

2. Press **Alt+Space**. The lx panel opens in the middle of the screen.

Prefer the browser? Download `lx.exe` from the Releases page, move it to a
folder it can stay in (lx starts itself at login from there) and double-click
it. If Windows shows "Windows protected your PC", click **More info → Run
anyway**: lx isn't signed with a paid certificate.

### macOS

Requires macOS 26.

1. Download `lx-macos.zip` from the Releases page and double-click it.

2. Drag `lx.app` into your Applications folder.

3. lx is signed ad hoc, not by an identified developer, so macOS blocks it on
   first launch. Open Terminal and run:

   ```sh
   xattr -dr com.apple.quarantine /Applications/lx.app && open /Applications/lx.app
   ```

   Or open it once, then click **Open Anyway** in System Settings → Privacy &
   Security.

4. Press **⌘Space**. To have ⌘Space for lx instead of Spotlight, turn off
   Spotlight's shortcut in System Settings → Keyboard → Keyboard Shortcuts →
   Spotlight. Until then, set another hotkey (see [Options](#options)).

macOS asks for Accessibility the first time lx pastes, and Screen Recording for
`ocr`.

## Getting started

lx has no window, Dock or taskbar icon: it waits for its hotkey and starts with
you at login. Press the hotkey and type:

- an app's name, like `notepad` or `safari`, then ↵ to open it
- `2^10`, `5 km to mi` or `100 usd to chf` to calculate or convert; ↵ copies
  the result
- `emoji heart` to find an emoji; ↵ pastes it into the app you were in
- `timer 10m tea` for a countdown
- `clipboard history`, then ↵ to start recording what you copy
- `lx settings` to change the hotkey and everything else

Esc closes the panel. `quit lx` quits it.

The panel uses [Iosevka Term](https://typeof.net/Iosevka/) if installed, else
the system monospace font (Consolas on Windows).

## Usage

| Mac  | Windows  | Action                                                  |
| ---- | -------- | ------------------------------------------------------- |
| ⌘␣   | Alt+␣    | open the launcher                                       |
| ↵    | Enter    | open the app or run the command                         |
| ⇥    | Tab      | on a mode command (`define`, `find`), enter it          |
| ⎋    | Esc      | go back a step (an editor, a mode), then close          |
| ⌘K   | Ctrl+K   | actions for the selection; type to filter, ⎋ goes back  |
| ⌘1–9 | Ctrl+1–9 | select the nth row; holding ⌘ (Ctrl) shows the numbers  |
| ↑ ↓  | ↑ ↓      | move the selection; ↑ on an empty query recalls history |

Elsewhere in this README and in [docs/behaviour.md](docs/behaviour.md), ⌘
means Ctrl and ⌥ means Alt on Windows.

Commands:

- `define`: look up a word (Dictionary.app on Mac, an online English
  dictionary on Windows)
- `find`: search files with Spotlight (Windows Search on Windows)
- `ai`: ask DeepSeek, which can search the web
- `translate`: translate text as you type (on-device on Mac, Google Translate
  on Windows)
- `clipboard history`: search and paste past clips (↵ to enable on first use)
- `emoji`: emoji and symbols by name
- `kill`: quit running apps, or whatever listens on a port
- `timer`: countdown in the menu bar (the tray on Windows)
- `keep awake`: keep the computer from sleeping
- `ocr`: copy the text in a screen region
- `lx settings`, `init config`, `quit lx`, plus your quicklinks and scripts

`ai` needs a [DeepSeek API key](https://platform.deepseek.com/api_keys) in
`DEEPSEEK_API_KEY`: on Mac in your login shell (`~/.zprofile`), on Windows as a
user environment variable (`setx DEEPSEEK_API_KEY your-key` in a terminal, then
restart lx). Without it, `ai` is hidden.

Typing `2^10`, `5 km to mi` or `100 usd to chf` calculates or converts. See
[docs/behaviour.md](docs/behaviour.md) for details, and
[its Windows section](docs/behaviour.md#windows) for what differs there.

## Options

Settings live in `~/.config/lx/config.toml` (or `$XDG_CONFIG_HOME/lx`); on
Windows that is `%USERPROFILE%\.config\lx\config.toml`. Edit
them in the launcher with `lx settings`, which writes the file for you, or by
hand. Problems show as the first launcher row.

| Key                 | Default       | Description                                 |
| ------------------- | ------------- | ------------------------------------------- |
| `launcher_hotkey`   | `"cmd+space"` | hotkey for the launcher (`"alt+space"` on Windows) |
| `clipboard_history` | `false`       | save the last 500 unpinned clips locally    |
| `launch_at_login`   | `true`        | start lx when you log in                    |
| `icons`             | `true`        | show app icons in the launcher              |
| `search_url`        | DuckDuckGo    | URL for "search the web", `""` turns it off |
| `[quicklinks]`      | none          | `keyword = "url"` entries, see Examples     |
| `[hotkeys]`         | none          | `"hotkey" = "app or command"` entries       |
| `[panel_hotkeys]`   | none          | the same, but only while the panel is open  |
| `[aliases]`         | none          | `keyword = "app or command"` entries        |

## Examples

```toml
launcher_hotkey = "opt+space"
clipboard_history = true
icons = false
search_url = "https://www.google.com/search?q={query}"

[quicklinks]
gh = "https://github.com/search?q={query}"
wiki = "https://en.wikipedia.org/wiki/Special:Search?search={query}"

[hotkeys]
"opt+v" = "clipboard history"
"ctrl+opt+e" = "emoji"
"opt+t" = "Ghostty"
"ctrl+opt+g" = "gh swift"

[panel_hotkeys]
"cmd+," = "lx settings"

[aliases]
gt = "Ghostty"
d = "define"
```

On Windows, `cmd` and `ctrl` both mean Ctrl, `opt` and `alt` mean Alt, and
`win` is the Windows key, so the same config works on both.

## Privacy

Clipboard history is off by default. Turning it off stops recording but keeps
saved clips. In `clipboard history`, ⇧⌘⌫ asks before clearing all unpinned
clips. ⌘⌫ deletes the selected clip immediately, even if pinned.

Clipboard history and currency rates stay in `~/Library/Application Support/lx`
(`%LOCALAPPDATA%\lx` on Windows). lx goes online only to fetch ECB exchange
rates and for `ai`, which sends your questions and attached images to DeepSeek.
On Windows, `define` and `translate` also go online, sending the word or text
to dictionaryapi.dev and Google Translate.

## Uninstall

Quit lx (`quit lx`), then delete:

- Mac: `~/Applications/lx.app` (or `/Applications/lx.app`),
  `~/Library/Application Support/lx` and `~/.config/lx`.
- Windows: `%LOCALAPPDATA%\Programs\lx`, `%LOCALAPPDATA%\lx` and
  `%USERPROFILE%\.config\lx`. Turn off `launch_at_login` in `lx settings`
  first, or remove the `lx` entry in Task Manager → Startup apps.

## Build from source

macOS needs Xcode 26 and [just](https://github.com/casey/just):

```sh
git clone https://github.com/KCMKiwa/lx && cd lx
just install
```

This builds a release binary, wraps it in `~/Applications/lx.app` (ad-hoc
signed) and starts it.

Windows needs the [.NET 8 SDK](https://dot.net):

```powershell
git clone https://github.com/KCMKiwa/lx
cd lx\windows
powershell -ExecutionPolicy Bypass -File install.ps1
```

This builds `lx.exe`, installs it to `%LOCALAPPDATA%\Programs\lx`, stops a
running lx and starts the new one. `cd windows; dotnet test` runs the tests.

To cut a release, run `just release 0.2.0` on a clean tree. It runs
`just check`, sets the version in `Info.plist`, bumps the build number, commits
and tags `v0.2.0`. It doesn't push. Pushing the tag
(`git push origin v0.2.0`) builds both downloads and publishes them as a GitHub
release.
