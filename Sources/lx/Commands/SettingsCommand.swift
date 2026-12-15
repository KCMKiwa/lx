import AppKit
import LxCore

/// `lx settings`: every setting with its value and what it does. ↵ toggles a switch or
/// opens an editor that checks the new value as you type; ⌘⌫ resets a setting. Quicklinks,
/// hotkeys, panel hotkeys and aliases each have their own page, where ⌘⌫ removes one. Saving
/// rewrites only that line of `config.toml`.
final class SettingsCommand: ModeCommand {
  enum Page {
    case main, quicklinks, hotkeys, panelHotkeys, aliases

    var title: String { self == .panelHotkeys ? "panel hotkeys" : "\(self)" }
  }

  let id: String
  let name: String
  let heading: String?
  let prompt = ""
  let placeholder = ""
  private(set) lazy var icon: NSImage? = Icon.symbol("gearshape")

  /// After a save, to apply it at once instead of on the next file check.
  var onSave: () -> Void = {}
  /// For the problems lx found and for naming what a hotkey runs.
  weak var launcher: LauncherController?

  private typealias Choice = SettingEditor.Choice
  private let url: URL
  private let page: Page
  private var shown: [Entry] = []

  init(url: URL, page: Page = .main) {
    self.url = url
    self.page = page
    switch page {
    case .main: (id, name, heading) = ("settings", "lx settings", "settings")
    case .quicklinks:
      (id, name, heading) = ("settings-quicklinks", "quicklinks", "settings › quicklinks")
    case .hotkeys: (id, name, heading) = ("settings-hotkeys", "hotkeys", "settings › hotkeys")
    case .panelHotkeys:
      (id, name, heading) = (
        "settings-panel-hotkeys", "panel hotkeys", "settings › panel hotkeys"
      )
    case .aliases: (id, name, heading) = ("settings-aliases", "aliases", "settings › aliases")
    }
  }

  /// The page for `page`, saving and checking through the same launcher.
  private func subpage(_ page: Page) -> SettingsCommand {
    let sub = SettingsCommand(url: url, page: page)
    sub.onSave = onSave
    sub.launcher = launcher
    return sub
  }

  // MARK: - List

  private enum Entry {
    case problem(String)
    case setting(Setting, Config)
    case page(Page, count: Int)
    case quicklink(Quicklink)
    case addQuicklink
    case hotkey(HotkeyBinding)
    case addHotkey
    case alias(Alias)
    case addAlias
    case openFile
  }

  func output(for query: String) async -> Output {
    var entries: [Entry] = []
    let config: Config
    do {
      config = try ConfigFile.load(from: url).parse()
      if let notice = launcher?.notice { entries.append(.problem(notice)) }
    } catch {
      entries.append(.problem("\(error), fix it in the file to change settings here"))
      config = Config()
    }
    switch page {
    case .main:
      entries += Setting.all.map { .setting($0, config) }
      entries.append(.page(.quicklinks, count: config.quicklinks.count))
      entries.append(.page(.hotkeys, count: config.hotkeys.count))
      entries.append(.page(.panelHotkeys, count: config.panelHotkeys.count))
      entries.append(.page(.aliases, count: config.aliases.count))
      entries.append(.openFile)
    case .quicklinks:
      entries += [.addQuicklink] + config.quicklinks.map(Entry.quicklink)
    case .hotkeys:
      entries += [.addHotkey] + config.hotkeys.map(Entry.hotkey)
    case .panelHotkeys:
      entries += [.addHotkey] + config.panelHotkeys.map(Entry.hotkey)
    case .aliases:
      entries += [.addAlias] + config.aliases.map(Entry.alias)
    }

    let text = query.trimmingCharacters(in: .whitespaces)
    let rows = entries.map(row)
    let matched = zip(entries, rows).compactMap { entry, row -> (Entry, PanelRow)? in
      if case .problem = entry { return (entry, row) }
      // Hotkeys also match as typed in the config, like `opt+t` for ⌥T.
      var haystack = row.title + " " + row.hint
      if case .hotkey(let binding) = entry { haystack += " " + binding.keys }
      guard Fuzzy.score(text, haystack) != nil else { return nil }
      var row = row
      row.matches = Fuzzy.positions(text, row.title)
      return (entry, row)
    }
    shown = matched.map(\.0)
    guard !shown.isEmpty else { return .text("nothing matches “\(text)”") }
    return .list(matched.map(\.1)) { [weak self] in self?.detail($0) ?? .text("") }
  }

  private func row(_ entry: Entry) -> PanelRow {
    switch entry {
    case .problem(let text): PanelRow(title: "! \(text)", dim: true, id: "problem")
    case .setting(let setting, let config):
      PanelRow(title: setting.title, hint: setting.shown(config), id: setting.key)
    case .page(let page, let count):
      PanelRow(title: page.title, hint: count == 0 ? "none" : "\(count)", id: "page:\(page)")
    case .quicklink(let link):
      PanelRow(
        title: link.keyword, hint: link.url(for: "")?.host() ?? "",
        id: "quicklink:\(link.keyword)")
    case .addQuicklink: PanelRow(title: "add quicklink", hint: "+", id: "add-quicklink")
    case .hotkey(let binding):
      PanelRow(
        title: "run \(binding.target)", hint: Self.symbols(binding.keys),
        id: "hotkey:\(binding.keys)")
    case .addHotkey: PanelRow(title: "add hotkey", hint: "+", id: "add-hotkey")
    case .alias(let alias):
      PanelRow(title: alias.keyword, hint: alias.target, id: "alias:\(alias.keyword)")
    case .addAlias: PanelRow(title: "add alias", hint: "+", id: "add-alias")
    case .openFile: PanelRow(title: "open config.toml", hint: "file", id: "open-file")
    }
  }

  private func detail(_ row: Int) -> Detail {
    guard shown.indices.contains(row) else { return .text("") }
    switch shown[row] {
    case .problem(let text): return .text(text)
    case .setting(let setting, _): return .text(setting.about)
    case .page(.hotkeys, _):
      return .text(
        "Shortcuts that open an app or run a command from anywhere, without the launcher.")
    case .page(.panelHotkeys, _):
      return .text(Self.panelHotkeysAbout)
    case .page(.aliases, _):
      return .text(Self.aliasAbout)
    case .page:
      return .text(
        "Keywords that open a URL with the rest of the query in it, like “gh swift”.")
    case .quicklink(let link):
      return .text(
        "Typing “\(link.keyword) something” opens\n\n\(link.url)\n\nwith the query in place of {query}."
      )
    case .addQuicklink:
      return .text(
        "A keyword that opens a URL with the rest of the query in it, like “gh swift”.")
    case .hotkey(let binding):
      return .text(
        "\(Self.symbols(binding.keys)) runs “\(binding.target)” \(scope), as if typed in the launcher."
      )
    case .addHotkey:
      return .text(
        page == .panelHotkeys
          ? Self.panelHotkeysAbout
          : "A shortcut that opens an app or runs a command from anywhere, without the launcher.")
    case .alias(let alias):
      return .text("Typing “\(alias.keyword)” in the launcher puts “\(alias.target)” first.")
    case .addAlias:
      return .text(Self.aliasAbout)
    case .openFile:
      return .text(
        "\(url.path)\n\nChanges made in the file apply within two seconds of saving.")
    }
  }

  func submit(_ query: String, row: Int) -> Action {
    actions(query, row: row).first.map { $0.run() } ?? .stay
  }

  func actions(_ query: String, row: Int) -> [CommandAction] {
    guard shown.indices.contains(row) else { return [] }
    var list: [CommandAction] = []
    switch shown[row] {
    case .problem, .openFile:
      break
    case .page(let page, _):
      list.append(
        CommandAction(title: "open", key: .enter) { [weak self] in
          self.map { .enter($0.subpage(page), query: "") } ?? .stay
        })
    case .setting(let setting, let config):
      if case .toggle(let path) = setting.kind {
        let on = config[keyPath: path]
        list.append(
          CommandAction(title: on ? "turn off" : "turn on", key: .enter) { [weak self] in
            self?.commit { $0.set(setting.key, .bool(!on)) }.map(Action.show) ?? .refresh
          })
      } else {
        list.append(
          CommandAction(title: "change", key: .enter) { [weak self] in
            self?.editor(setting, config).map { .enter($0, query: setting.raw(config)) } ?? .stay
          })
      }
      if setting.shown(config) != setting.shown(Config()) {
        list.append(
          CommandAction(title: "reset to \(setting.shown(Config()))", key: .command("⌫")) {
            [weak self] in
            self?.commit { $0.set(setting.key, nil) }.map(Action.show) ?? .refresh
          })
      }
    case .quicklink(let link):
      list.append(
        CommandAction(title: "edit", key: .enter) { [weak self] in
          self.map { .enter($0.keywordEditor(link), query: link.keyword) } ?? .stay
        })
      list.append(
        CommandAction(title: "remove", key: .command("⌫")) { [weak self] in
          self?.commit { $0.removeEntry("quicklinks", link.keyword) }.map(Action.show)
            ?? .refresh
        })
    case .addQuicklink:
      list.append(
        CommandAction(title: "add", key: .enter) { [weak self] in
          self.map { .enter($0.keywordEditor(nil), query: "") } ?? .stay
        })
    case .hotkey(let binding):
      list.append(
        CommandAction(title: "edit", key: .enter) { [weak self] in
          self.map { .enter($0.keysEditor(binding), query: binding.keys) } ?? .stay
        })
      list.append(
        CommandAction(title: "change what it runs") { [weak self] in
          self.map {
            .enter($0.hotkeyTargetEditor(keys: binding.keys, old: binding), query: binding.target)
          }
            ?? .stay
        })
      list.append(
        CommandAction(title: "remove", key: .command("⌫")) { [weak self] in
          self.flatMap { s in s.commit { $0.removeEntry(s.hotkeyTable, binding.keys) } }
            .map(Action.show) ?? .refresh
        })
    case .addHotkey:
      list.append(
        CommandAction(title: "add", key: .enter) { [weak self] in
          self.map { .enter($0.keysEditor(nil), query: "") } ?? .stay
        })
    case .alias(let alias):
      list.append(
        CommandAction(title: "edit", key: .enter) { [weak self] in
          self.map { .enter($0.aliasEditor(alias), query: alias.keyword) } ?? .stay
        })
      list.append(
        CommandAction(title: "change what it stands for") { [weak self] in
          self.map {
            .enter($0.aliasTargetEditor(keyword: alias.keyword, old: alias), query: alias.target)
          }
            ?? .stay
        })
      list.append(
        CommandAction(title: "remove", key: .command("⌫")) { [weak self] in
          self?.commit { $0.removeEntry("aliases", alias.keyword) }.map(Action.show) ?? .refresh
        })
    case .addAlias:
      list.append(
        CommandAction(title: "add", key: .enter) { [weak self] in
          self.map { .enter($0.aliasEditor(nil), query: "") } ?? .stay
        })
    }
    list.append(
      CommandAction(title: "open config.toml", key: .command("o")) { [weak self] in
        self?.openFile() ?? .close
      })
    return list
  }

  // MARK: - Editors

  /// The editor for a top-level setting; none for switches, which toggle in place.
  private func editor(_ setting: Setting, _ config: Config) -> SettingEditor? {
    switch setting.kind {
    case .toggle:
      return nil
    case .hotkey(let path):
      return SettingEditor(
        prompt: "settings › \(setting.title) ›", placeholder: "press the keys", records: true,
        about: setting.about
      ) { [weak self] text in
        guard let self else { return [] }
        return self.hotkeyChoices(text, except: config[keyPath: path]) { hotkey in
          self.saveChoice("set to \(hotkey.symbols)", hint: hotkey.text) {
            $0.set(setting.key, .string(hotkey.text))
          }
        }
      }
    case .url:
      return SettingEditor(
        prompt: "settings › \(setting.title) ›",
        placeholder: "https://example.com/search?q={query}",
        about: setting.about
      ) { [weak self] text in
        guard let self else { return [] }
        let value = text.trimmingCharacters(in: .whitespaces)
        if value.isEmpty {
          return [self.saveChoice("turn web search off") { $0.set(setting.key, .string("")) }]
        }
        let host = Quicklink.expand(value, query: "")?.host() ?? value
        return [
          self.saveChoice(
            "search with \(host)", hint: value.contains("{query}") ? "" : "no {query} in it"
          ) { $0.set(setting.key, .string(value)) }
        ]
      }
    }
  }

  /// Step one of a quicklink: its keyword. `old` is the link being edited.
  private func keywordEditor(_ old: Quicklink?) -> SettingEditor {
    SettingEditor(
      prompt: "settings › quicklinks › keyword ›", placeholder: "like gh",
      about: "The word you type before the query, like “gh” in “gh swift”. Next comes the URL."
    ) { [weak self] text in
      guard let self else { return [] }
      let keyword = text.trimmingCharacters(in: .whitespaces)
      if keyword.isEmpty { return [Self.note("type a keyword")] }
      if keyword.contains(" ") { return [Self.note("a keyword is one word")] }
      let config = try? ConfigFile.load(from: self.url).parse()
      if keyword != old?.keyword,
        config?.quicklinks.contains(where: { $0.keyword == keyword }) == true
      {
        return [Self.note("\(keyword) is already a quicklink")]
      }
      let next = self.urlEditor(keyword: keyword, old: old)
      return [
        Choice(row: PanelRow(title: "next: the URL for \(keyword)", hint: "↵")) {
          .replace(next, query: old?.url ?? "")
        }
      ]
    }
  }

  /// Step two of a quicklink: its URL.
  private func urlEditor(keyword: String, old: Quicklink?) -> SettingEditor {
    SettingEditor(
      prompt: "settings › quicklinks › \(keyword) ›",
      placeholder: "https://example.com/search?q={query}",
      about: "The URL “\(keyword)” opens. {query} is replaced by what you type after it."
    ) { [weak self] text in
      guard let self else { return [] }
      let value = text.trimmingCharacters(in: .whitespaces)
      if value.isEmpty { return [Self.note("type a URL with {query} where the query goes")] }
      return [
        self.saveChoice(
          "\(old == nil ? "add" : "save") \(keyword)",
          hint: value.contains("{query}") ? "" : "no {query} in it"
        ) { $0.setEntry("quicklinks", keyword, value, replacing: old?.keyword) }
      ]
    }
  }

  /// Step one of a hotkey: its keys. `old` is the binding being edited.
  private func keysEditor(_ old: HotkeyBinding?) -> SettingEditor {
    SettingEditor(
      prompt: "settings › \(page.title) › keys ›", placeholder: "press the keys", records: true,
      about: "Press the shortcut, with at least one of ⌘ ⌥ ⌃, or type it like ctrl+opt+t. "
        + "Next comes what it runs."
    ) { [weak self] text in
      guard let self else { return [] }
      return self.hotkeyChoices(text, except: old?.keys) { hotkey in
        let next = self.hotkeyTargetEditor(keys: hotkey.text, old: old)
        return Choice(row: PanelRow(title: "next: what \(hotkey.symbols) runs", hint: "↵")) {
          .replace(next, query: old?.target ?? "")
        }
      }
    }
  }

  /// Step two of a hotkey: the app or command it runs, picked from the matches.
  private func hotkeyTargetEditor(keys: String, old: HotkeyBinding?) -> SettingEditor {
    targetEditor(
      prompt: "settings › \(page.title) › \(Self.symbols(keys)) ›", verb: "run",
      about: "What the hotkey runs, as typed in the launcher: an app or command by name, "
        + "or a command and its argument, like “gh swift”."
    ) { [table = hotkeyTable] name in
      { $0.setEntry(table, keys, name, replacing: old?.keys) }
    }
  }

  /// The table this page's hotkeys live in.
  private var hotkeyTable: String { page == .panelHotkeys ? "panel_hotkeys" : "hotkeys" }

  /// Where this page's hotkeys work, for the descriptions.
  private var scope: String { page == .panelHotkeys ? "while the panel is open" : "from anywhere" }

  private static let panelHotkeysAbout =
    "Shortcuts that open an app or run a command only while the lx panel has focus, "
    + "like ⌘, for settings; other apps keep the keys."

  private static let aliasAbout =
    "Short words for an app or command: typing one in the launcher puts what it stands for "
    + "first, like “gt” for Ghostty; with a command, the rest is its argument."

  /// Step one of an alias: its keyword. `old` is the alias being edited.
  private func aliasEditor(_ old: Alias?) -> SettingEditor {
    SettingEditor(
      prompt: "settings › aliases › keyword ›", placeholder: "like gt",
      about: "The word you type in the launcher, like “gt” for Ghostty. Next comes what it "
        + "stands for."
    ) { [weak self] text in
      guard let self else { return [] }
      let keyword = text.trimmingCharacters(in: .whitespaces)
      if keyword.isEmpty { return [Self.note("type a keyword")] }
      if keyword.contains(" ") { return [Self.note("an alias is one word")] }
      let config = try? ConfigFile.load(from: self.url).parse()
      let lower = keyword.lowercased()
      if lower != old?.keyword.lowercased(),
        config?.aliases.contains(where: { $0.keyword.lowercased() == lower }) == true
      {
        return [Self.note("\(keyword) is already an alias")]
      }
      if config?.quicklinks.contains(where: { $0.keyword.lowercased() == lower }) == true {
        return [Self.note("\(keyword) is already a quicklink")]
      }
      let next = self.aliasTargetEditor(keyword: keyword, old: old)
      return [
        Choice(row: PanelRow(title: "next: what \(keyword) stands for", hint: "↵")) {
          .replace(next, query: old?.target ?? "")
        }
      ]
    }
  }

  /// Step two of an alias: the app or command it stands for, picked from the matches.
  private func aliasTargetEditor(keyword: String, old: Alias?) -> SettingEditor {
    targetEditor(
      prompt: "settings › aliases › \(keyword) ›", verb: "stand for", aliased: false,
      about: "What “\(keyword)” stands for, as typed in the launcher: an app or command by "
        + "name, or a command and its argument, like “gh swift”."
    ) { name in { $0.setEntry("aliases", keyword, name, replacing: old?.keyword) } }
  }

  /// An app or command, picked from the matches or kept as typed; `save` writes the pick.
  private func targetEditor(
    prompt: String, verb: String, aliased: Bool = true, about: String,
    save: @escaping (String) -> (inout ConfigFile) -> Void
  ) -> SettingEditor {
    SettingEditor(prompt: prompt, placeholder: "app or command", about: about) {
      [weak self] text in
      guard let self else { return [] }
      let target = text.trimmingCharacters(in: .whitespaces)
      var choices: [Choice] = []
      let suggestions = target.isEmpty ? [] : (self.launcher?.suggestions(target) ?? [])
      if !target.isEmpty,
        !suggestions.contains(where: { $0.title.lowercased() == target.lowercased() })
      {
        let known = self.launcher?.canRun(target, aliased: aliased) ?? true
        choices.append(
          self.saveChoice(
            "\(verb) “\(target)”", hint: known ? "as typed" : "nothing has this name yet",
            edit: save(target)))
      }
      for row in suggestions {
        var choice = self.saveChoice(row.title, hint: row.hint, edit: save(row.title))
        choice.row.icon = row.icon
        choice.row.matches = row.matches
        choices.append(choice)
      }
      return choices.isEmpty
        ? [Self.note("type an app or command, like Safari or define")] : choices
    }
  }

  /// A row for valid hotkey text, or why it is not one.
  private func hotkeyChoices(
    _ text: String, except: String?, valid: (Hotkey) -> Choice
  ) -> [Choice] {
    let value = text.trimmingCharacters(in: .whitespaces)
    if value.isEmpty { return [Self.note("press the keys, or type them like opt+space")] }
    guard let hotkey = try? Hotkey.parse(value) else {
      return [Self.note("not a hotkey yet: \(value)")]
    }
    if let owner = owner(of: hotkey, except: except) {
      return [Self.note("\(hotkey.symbols) is already \(owner)")]
    }
    return [valid(hotkey)]
  }

  /// What in lx already uses `hotkey`, apart from the entry whose keys are `except`.
  private func owner(of hotkey: Hotkey, except: String?) -> String? {
    guard let config = try? ConfigFile.load(from: url).parse() else { return nil }
    let skip = except.flatMap { try? Hotkey.parse($0) }
    var owners = [(config.launcherHotkey, "the launcher hotkey")]
    owners += config.hotkeys.map { ($0.keys, "the hotkey for \($0.target)") }
    owners += config.panelHotkeys.map { ($0.keys, "the panel hotkey for \($0.target)") }
    return owners.first { keys, _ in
      let other = try? Hotkey.parse(keys)
      return other == hotkey && other != skip
    }?.1
  }

  // MARK: - Saving

  func enableClipboardHistory() -> Action {
    commit { $0.set("clipboard_history", .bool(true)) }.map(Action.show) ?? .stay
  }

  /// A row whose ↵ saves `edit`, or says why the file would not take it.
  private func saveChoice(
    _ title: String, hint: String = "", edit: @escaping (inout ConfigFile) -> Void
  ) -> Choice {
    var file = ConfigFile.load(from: url)
    edit(&file)
    do {
      _ = try file.parse()
    } catch {
      return Self.note((error as? ConfigError)?.message ?? String(describing: error))
    }
    return Choice(row: PanelRow(title: title, hint: hint.isEmpty ? "↵" : hint)) { [weak self] in
      self?.commit(edit).map(Action.show) ?? .back
    }
  }

  /// Applies `edit` to the file and saves it; the problem, if it could not.
  private func commit(_ edit: (inout ConfigFile) -> Void) -> String? {
    var file = ConfigFile.load(from: url)
    edit(&file)
    do {
      try file.save(to: url)
    } catch {
      return "could not save: \((error as? ConfigError)?.message ?? error.localizedDescription)"
    }
    onSave()
    return nil
  }

  private func openFile() -> Action {
    if !FileManager.default.fileExists(atPath: url.path) {
      try? ConfigFile("").save(to: url)
    }
    return Self.open(url)
  }

  /// Opens the config file in the app for `.toml`, else TextEdit.
  static func open(_ url: URL) -> Action {
    if NSWorkspace.shared.urlForApplication(toOpen: url) == nil {
      NSWorkspace.shared.open(
        [url], withApplicationAt: URL(fileURLWithPath: "/System/Applications/TextEdit.app"),
        configuration: NSWorkspace.OpenConfiguration())
      return .close
    }
    return .open(url)
  }

  private static func note(_ text: String) -> Choice {
    Choice(row: PanelRow(title: "! \(text)", dim: true), pick: nil)
  }

  private static func symbols(_ keys: String) -> String {
    (try? Hotkey.parse(keys))?.symbols ?? keys
  }
}

/// A top-level setting as the list shows it.
private struct Setting {
  enum Kind {
    case hotkey(KeyPath<Config, String>)
    case toggle(KeyPath<Config, Bool>)
    case url(KeyPath<Config, String>)
  }

  let key: String
  let title: String
  let kind: Kind
  let about: String

  /// The value as the config file has it, to start an edit from.
  func raw(_ config: Config) -> String {
    switch kind {
    case .hotkey(let p), .url(let p): config[keyPath: p]
    case .toggle(let p): String(config[keyPath: p])
    }
  }

  /// The value as the list shows it, like ⌘Space or on.
  func shown(_ config: Config) -> String {
    switch kind {
    case .hotkey(let p): (try? Hotkey.parse(config[keyPath: p]))?.symbols ?? config[keyPath: p]
    case .toggle(let p): config[keyPath: p] ? "on" : "off"
    case .url(let p):
      config[keyPath: p].isEmpty
        ? "off" : Quicklink.expand(config[keyPath: p], query: "")?.host() ?? config[keyPath: p]
    }
  }

  static let all = [
    Setting(
      key: "launcher_hotkey", title: "launcher hotkey", kind: .hotkey(\.launcherHotkey),
      about: "Opens and closes the launcher from anywhere."),
    Setting(
      key: "icons", title: "show icons", kind: .toggle(\.icons),
      about: "Shows app and command icons in front of each row."),
    Setting(
      key: "launch_at_login", title: "launch at login", kind: .toggle(\.launchAtLogin),
      about: "Starts lx when you log in."),
    Setting(
      key: "clipboard_history", title: "clipboard history", kind: .toggle(\.clipboardHistory),
      about: "Saves the last \(ClipboardStore.limit) unpinned clips on this Mac. "
        + "Turning it off stops recording without deleting saved clips."),
    Setting(
      key: "search_url", title: "web search", kind: .url(\.searchURL),
      about: "Where “search the web for …” goes, with {query} where the query goes. "
        + "Empty turns the row off."),
  ]
}

/// One step of changing a setting: the query is the new value, checked as you type, and ↵
/// on a row saves it or goes on to the next step. ⎋ goes back to the settings.
final class SettingEditor: ModeCommand {
  struct Choice {
    var row: PanelRow
    /// What ↵ does; nil when the value cannot be saved and the row says why.
    var pick: (() -> Action)?
  }

  let id = "settings-edit"
  let name: String
  let prompt: String
  let placeholder: String
  let recordsHotkeys: Bool
  let icon: NSImage? = nil
  private let about: String
  private let check: (String) -> [Choice]
  private var shown: [Choice] = []

  init(
    prompt: String, placeholder: String, records: Bool = false, about: String,
    check: @escaping (String) -> [Choice]
  ) {
    name = prompt
    self.prompt = prompt
    self.placeholder = placeholder
    recordsHotkeys = records
    self.about = about
    self.check = check
  }

  func output(for query: String) async -> Output {
    shown = check(query)
    return .list(shown.map(\.row)) { [about] _ in .text(about) }
  }

  func submit(_ query: String, row: Int) -> Action {
    guard shown.indices.contains(row), let pick = shown[row].pick else { return .stay }
    return pick()
  }
}
