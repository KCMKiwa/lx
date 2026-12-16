# lx

`lx` is a keyboard launcher for macOS and Windows. Open apps, files and
quicklinks, run your scripts, dig through clipboard history, look up or
translate words, grab emoji, copy text off the screen, or ask an AI that can
search the web.

It stays out of sight: no Dock icon, no menu bar icon unless a timer runs or it
keeps the Mac awake, just a text-only panel in Iosevka Term.

## Install

Requires macOS 26, Xcode 26 and [just](https://github.com/casey/just).

```sh
git clone https://github.com/xrzks/lx && cd lx
just install
```

This builds a release binary, wraps it in `~/Applications/lx.app` (ad-hoc
signed) and starts it. To use ⌘Space, turn off Spotlight's shortcut in System
Settings → Keyboard → Keyboard Shortcuts → Spotlight. macOS asks for
Accessibility the first time lx pastes, and Screen Recording for `ocr`. The
panel uses [Iosevka Term](https://typeof.net/Iosevka/) if installed, else the
system monospace font.

To cut a release, run `just release 0.2.0` on a clean tree. It runs
`just check`, sets the version in `Info.plist`, bumps the build number, commits
and tags `v0.2.0`. It doesn't push.

### Windows

Requires Windows 10 1903 or later (or Windows 11) and the
[.NET 8 SDK](https://dot.net).

```powershell
git clone https://github.com/xrzks/lx
cd lx\windows
powershell -ExecutionPolicy Bypass -File install.ps1
```

This publishes a self-contained `lx.exe` to `%LOCALAPPDATA%\Programs\lx`,
stops a running lx and starts the new one. Or download the `lx-windows-x64`
artifact of a CI run. The default hotkey is Alt+Space; in the shortcuts below, ⌘
means Ctrl and ⌥ means Alt. The panel uses Iosevka Term if installed, else
Consolas. See [docs/behaviour.md](docs/behaviour.md#windows) for the other
differences.

## Usage

| Key  | Action                                                   |
| ---- | -------------------------------------------------------- |
| ⌘␣   | open the launcher                                        |
| ↵    | open the app or run the command                          |
| ⇥    | on a mode command (`define`, `find`), enter it           |
| ⎋    | go back a step (an editor, a mode), then close           |
| ⌘K   | actions for the selection; type to filter, ⎋ goes back   |
| ⌘1–9 | select the nth row; holding ⌘ shows the numbers          |
| ↑ ↓  | move the selection; ↑ on an empty query recalls history  |

Commands:

- `define`: look up a word in Dictionary.app
- `find`: search files with Spotlight
- `ai`: ask DeepSeek, which can search the web
- `translate`: translate text on-device
- `clipboard history`: search and paste past clips (↵ to enable on first use)
- `emoji`: emoji and symbols by name
- `kill`: quit running apps, or whatever listens on a port
- `timer`: countdown in the menu bar
- `keep awake`: keep the Mac from sleeping
- `ocr`: copy the text in a screen region
- `lx settings`, `init config`, `quit lx`, plus your quicklinks and scripts

Typing `2^10`, `5 km to mi` or `100 usd to chf` calculates or converts. See
[docs/behaviour.md](docs/behaviour.md) for details.

## Options

Settings live in `~/.config/lx/config.toml` (or `$XDG_CONFIG_HOME/lx`). Edit
them in the launcher with `lx settings`, which writes the file for you, or by
hand. Problems show as the first launcher row.

| Key                 | Default       | Description                                 |
| ------------------- | ------------- | ------------------------------------------- |
| `launcher_hotkey`   | `"cmd+space"` | hotkey for the launcher                     |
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

## Privacy

Clipboard history is off by default. Turning it off stops recording but keeps
saved clips. In `clipboard history`, ⇧⌘⌫ asks before clearing all unpinned
clips. ⌘⌫ deletes the selected clip immediately, even if pinned.

Clipboard history and currency rates stay in `~/Library/Application Support/lx`.
lx goes online only to fetch ECB exchange rates and for `ai`, which sends your
questions and attached images to DeepSeek. `ai` needs `DEEPSEEK_API_KEY` in your
login shell and is hidden without it.

## Uninstall

Quit lx (`quit lx`), then delete `~/Applications/lx.app`,
`~/Library/Application Support/lx` and `~/.config/lx`.
