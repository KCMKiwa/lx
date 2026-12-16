# Glossary

The words used for lx's parts, so a request like "the hint of the selected row
in a browse mode" means one thing. Code names follow in backticks where they
differ.

## Panel

- **panel**: the floating, text-only window lx shows. Never "window" or "popup".
- **query line**: the top line of the panel: the prompt, then the query.
- **query**: the text typed in the query line.
- **prompt**: the dim word before the query naming the mode, like `define`.
- **placeholder**: the grey text in an empty query line.
- **heading**: shown instead of the query line in a browse mode, a path like
  `settings › hotkeys`; `/` swaps it for the query line prompted by the heading.
- **list**: the rows under the query line.
- **row**: one entry of the list: icon, title, hint. `PanelRow`.
- **title**: the left text of a row; the characters the query matched are bold.
- **hint**: the dim text at the right of a row, like `command`, a path or a
  shortcut. While ⌘ is held, the first nine rows show **number hints**
  `⌘1`–`⌘9`.
- **selection**: the highlighted row, moved by ↑ ↓, ⌘1–9 or the pointer.
- **preview**: the pane beside the list showing the selected row, as in
  clipboard history. `Detail`.
- **meta line**: the dim line of facts under the preview.
- **text**: scrollable text filling the panel, as `define` or a script's output
  shows.
- **⌘K menu**: the overlay with the selected row's actions, bottom right, with
  its own filter line. Each entry is an **action** (`CommandAction`).
- **spinner**: at the end of the query line while slow work runs, or while a
  mode works on its own, like `ai` receiving an answer (`busy`).
- **toast**: a line at the bottom of the screen that fades out on its own,
  confirming work done without the panel, like `ocr`'s copy. Takes no focus.
- **problem row**: the first launcher row, showing a broken config.
- **collapse**: the panel shrinking to just the query line when there is nothing
  to show.
- **tray icon**: on Windows, the notification-area icon standing in for a menu
  bar item, like a running timer's; there only while it has something to show.
  Its tooltip is the item's title. A **badge** is short text drawn as the icon,
  like the time a timer has left (`12m`). `StatusItem`.
- **crosshair**: what `ocr` selects a screen region or window with: the
  system's on the Mac; on Windows, lx's own over every screen, dimmed but for
  the selection. `ScreenRegion`.

## Launcher

- **launcher**: the panel's default state, searching apps and commands; opened
  by the launcher hotkey (⌘␣). In code, "search".
- **result**: an app or command row in the launcher.
- **inline**: a result worked out from the query and shown first: the
  calculator, unit and currency conversion. `Inline`.
- **fallback rows**: the rows when nothing is named like the query: `define …`,
  `find …` (fallback modes) and "search the web for …".
- **query history**: past queries, recalled with ↑ on an empty query; on `=`,
  past calculations only.
- **launch count**: how often an app or command was run, which ranks results.

## Commands

- **app**: a macOS application, listed alongside commands.
- **command**: a launcher entry that is not an app, run with ↵. `Command`.
- **built-in command**: a command shipped in `Sources/lx/Commands`, listed in
  `builtInCommands`, as opposed to a script or quicklink.
- **argument**: the text typed after a command's name, like `swift` in
  `gh swift`.
- **mode**: a command that takes over the panel with its own prompt and output,
  like `define`, `find`, `emoji`. ↵ or ⇥ **enters** it, ⎋ **leaves** it.
  `ModeCommand`.
- **browse mode**: a mode under a heading, a list you look through rather than a
  prompt you answer: settings, clipboard history.
- **mode stack**: the modes that entered the current one; ⎋ goes back through
  them, then to the launcher, then closes.
- **page**: a part of settings with its own heading, like `settings › hotkeys`.
- **editor**: the step in settings where a value is typed and checked as you
  type; ↵ saves.
- **script**: an executable in `~/.config/lx/scripts`, a command named after the
  file. A **list script** (`lx.mode: list`) is a mode instead.
- **quicklink**: a keyword that opens a URL with the query in place of
  `{query}`.
- **alias**: a word standing for an app or command, from `[aliases]`.

## Keys

- **hotkey**: a key combination that works from any app, from `[hotkeys]` or
  `launcher_hotkey`.
- **panel hotkey**: like a hotkey, but only while the panel has focus, from
  `[panel_hotkeys]`.
- **shortcut**: a key a mode or the panel handles itself, like ⌘P to pin. Not
  configurable, unlike hotkeys.
- **recording**: pressing a combination to set a hotkey in settings; lx's own
  hotkeys pause meanwhile.

## Doing things

- **copy**: put something on the clipboard and close.
- **paste**: copy, close and type it into the frontmost app; needs Accessibility
  permission.
- **frontmost app**: the app that had focus before the panel opened.
- **open**: open a file, app or URL and close.
- **reveal**: show a file in Finder.
- **quit / force quit**: what `kill` does to an app with ↵ / ⌘↵; for a port,
  SIGTERM / SIGKILL.

## Clipboard history

- **clip** or **entry**: one recorded copy: text, rich text, image or files.
- **pinned**: kept until deleted or unpinned, outside the 500-clip limit.
- **clear unpinned**: the action that asks before deleting all unpinned clips,
  regardless of the query.
- **concealed** / **transient**: clips marked so by password managers; never
  recorded.

## In code

- **`Action`**: what the launcher does after a command runs, like `.copy`,
  `.enter`, `.show`. Not to be confused with a ⌘K action.
- **`Output`**: what a mode shows for its query: `.none`, `.text`, `.styled`
  (text with runs of bold, code and the like, as `Markdown.render` makes),
  `.rows`, or `.list` with a preview.
- **refresh**: asking a mode for its output again, keeping the selection.
- **conversation**: in `ai`, the questions and answers since it last started
  over; a follow-up sends DeepSeek the whole conversation, tool calls included.
