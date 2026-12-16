import Foundation

/// User settings read from `config.toml`.
public struct Config: Equatable, Sendable {
  public var launcherHotkey = "cmd+space"
  public var clipboardHistory = false
  public var launchAtLogin = true
  public var icons = true
  /// Where "search the web" goes, with `{query}`; empty turns the row off.
  public var searchURL = "https://duckduckgo.com/?q={query}"
  /// The `[quicklinks]` table, in file order.
  public var quicklinks: [Quicklink] = []
  /// The `[hotkeys]` table, in file order: global, they work from anywhere.
  public var hotkeys: [HotkeyBinding] = []
  /// The `[panel_hotkeys]` table, in file order: they only work while the panel has focus.
  public var panelHotkeys: [HotkeyBinding] = []
  /// The `[aliases]` table, in file order.
  public var aliases: [Alias] = []

  public init() {}

  /// The config file: `$XDG_CONFIG_HOME/lx/config.toml`, else `~/.config/lx/config.toml`.
  public static func defaultURL(environment: [String: String] = ProcessInfo.processInfo.environment)
    -> URL
  {
    let base =
      environment["XDG_CONFIG_HOME"].flatMap { $0.isEmpty ? nil : URL(fileURLWithPath: $0) }
      ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".config")
    return base.appendingPathComponent("lx/config.toml")
  }

  /// Loads the file at `url`. A missing file yields the defaults.
  public static func load(from url: URL) throws -> Config {
    guard let text = try? String(contentsOf: url, encoding: .utf8) else { return Config() }
    return try parse(text)
  }

  /// Parses the TOML subset lx uses: `key = "string" | bool`, `#` comments, a
  /// `[quicklinks]` table of `keyword = "url"`, `[hotkeys]` and `[panel_hotkeys]` tables of
  /// `"keys" = "target"` and an `[aliases]` table of `keyword = "target"`.
  public static func parse(_ text: String) throws -> Config {
    var config = Config()
    var table: String?
    var seenTables: Set<String> = []
    var bound: [Hotkey: String] = [:]
    for (index, raw) in text.components(separatedBy: .newlines).enumerated() {
      let line = stripComment(raw).trimmingCharacters(in: .whitespaces)
      if line.isEmpty { continue }
      let lineNo = index + 1
      if line.hasPrefix("[") {
        let name = line.trimmingCharacters(in: CharacterSet(charactersIn: "[] "))
        guard line.hasSuffix("]"),
          ["quicklinks", "hotkeys", "panel_hotkeys", "aliases"].contains(name)
        else {
          throw ConfigError.syntax(line: lineNo, "unknown table \(line)")
        }
        guard seenTables.insert(name).inserted else {
          throw ConfigError.syntax(line: lineNo, "duplicate table \(line)")
        }
        table = name
        continue
      }
      guard let eq = assignment(in: line) else {
        throw ConfigError.syntax(line: lineNo, "expected key = value")
      }
      let key = line[..<eq].trimmingCharacters(in: .whitespaces)
      let value = line[line.index(after: eq)...].trimmingCharacters(in: .whitespaces)
      if table == "hotkeys" || table == "panel_hotkeys" {
        let keys = unquote(key)
        let hotkey: Hotkey
        do { hotkey = try Hotkey.parse(keys) } catch {
          throw ConfigError.syntax(line: lineNo, String(describing: error))
        }
        if let other = bound[hotkey] {
          throw ConfigError.syntax(line: lineNo, "\(keys) is already bound as \(other)")
        }
        bound[hotkey] = keys
        let target = try string(value, keys, lineNo).trimmingCharacters(in: .whitespaces)
        guard !target.isEmpty else {
          throw ConfigError.syntax(line: lineNo, "hotkey \(keys) needs an app or command")
        }
        let binding = HotkeyBinding(keys: keys, target: target)
        if table == "hotkeys" {
          config.hotkeys.append(binding)
        } else {
          config.panelHotkeys.append(binding)
        }
        continue
      }
      if table == "quicklinks" {
        let keyword = unquote(key)
        guard !keyword.isEmpty, !keyword.contains(" ") else {
          throw ConfigError.syntax(line: lineNo, "quicklink keyword must be one word")
        }
        guard !config.quicklinks.contains(where: { $0.keyword == keyword }) else {
          throw ConfigError.syntax(line: lineNo, "duplicate quicklink \(keyword)")
        }
        if config.aliases.contains(where: { $0.keyword.lowercased() == keyword.lowercased() }) {
          throw ConfigError.syntax(line: lineNo, "\(keyword) is already an alias")
        }
        let link = Quicklink(keyword: keyword, url: try string(value, keyword, lineNo))
        guard link.url(for: "") != nil else {
          throw ConfigError.syntax(line: lineNo, "quicklink \(keyword) is not a url")
        }
        config.quicklinks.append(link)
        continue
      }
      if table == "aliases" {
        let keyword = unquote(key)
        guard !keyword.isEmpty, !keyword.contains(" ") else {
          throw ConfigError.syntax(line: lineNo, "alias must be one word")
        }
        let lower = keyword.lowercased()
        guard !config.aliases.contains(where: { $0.keyword.lowercased() == lower }) else {
          throw ConfigError.syntax(line: lineNo, "duplicate alias \(keyword)")
        }
        if config.quicklinks.contains(where: { $0.keyword.lowercased() == lower }) {
          throw ConfigError.syntax(line: lineNo, "\(keyword) is already a quicklink")
        }
        let target = try string(value, keyword, lineNo).trimmingCharacters(in: .whitespaces)
        guard !target.isEmpty else {
          throw ConfigError.syntax(line: lineNo, "alias \(keyword) needs an app or command")
        }
        config.aliases.append(Alias(keyword: keyword, target: target))
        continue
      }
      switch key {
      case "launcher_hotkey": config.launcherHotkey = try string(value, key, lineNo)
      case "clipboard_history": config.clipboardHistory = try bool(value, key, lineNo)
      case "history_size":
        // Accept old configs without treating a size as consent to record.
        guard let n = Int(value), n > 0 else {
          throw ConfigError.syntax(line: lineNo, "history_size must be a positive integer")
        }
      case "launch_at_login": config.launchAtLogin = try bool(value, key, lineNo)
      case "icons": config.icons = try bool(value, key, lineNo)
      case "search_url":
        let url = try string(value, key, lineNo)
        guard url.isEmpty || Quicklink.expand(url, query: "") != nil else {
          throw ConfigError.syntax(line: lineNo, "search_url is not a url")
        }
        config.searchURL = url
      default:
        throw ConfigError.syntax(line: lineNo, "unknown key \(key)")
      }
    }
    return config
  }

  private static func string(_ value: String, _ key: String, _ line: Int) throws -> String {
    guard value.count >= 2, value.hasPrefix("\""), value.hasSuffix("\"") else {
      throw ConfigError.syntax(line: line, "\(key) must be a quoted string")
    }
    return String(value.dropFirst().dropLast())
  }

  /// The `=` of a `key = value` line, after the closing quote of a quoted key, so the `=`
  /// in `"cmd+=" = "x"` stays part of the key.
  static func assignment(in line: String) -> String.Index? {
    var start = line.startIndex
    if line.hasPrefix("\""), let close = line.dropFirst().firstIndex(of: "\"") { start = close }
    return line[start...].firstIndex(of: "=")
  }

  /// A bare key, or a quoted one without its quotes.
  private static func unquote(_ key: String) -> String {
    key.count >= 2 && key.hasPrefix("\"") && key.hasSuffix("\"")
      ? String(key.dropFirst().dropLast()) : key
  }

  private static func bool(_ value: String, _ key: String, _ line: Int) throws -> Bool {
    guard let b = Bool(value) else {
      throw ConfigError.syntax(line: line, "\(key) must be true or false")
    }
    return b
  }

  /// Drops a `#` comment that is not inside a quoted string.
  private static func stripComment(_ line: String) -> String {
    var quoted = false
    for (i, ch) in zip(line.indices, line) {
      if ch == "\"" { quoted.toggle() }
      if ch == "#" && !quoted { return String(line[..<i]) }
    }
    return line
  }
}

/// An `[aliases]` entry: typing `keyword` in the launcher means `target`, an app or command
/// as typed there, like `gh` for Ghostty; text after the keyword follows the target.
public struct Alias: Equatable, Sendable {
  public var keyword: String
  public var target: String

  public init(keyword: String, target: String) {
    self.keyword = keyword
    self.target = target
  }

  /// `query` with a leading alias keyword replaced by its target: `gh` → `Ghostty`,
  /// `d word` → `define word`. nil when the first word is no alias.
  public static func expand(_ query: String, _ aliases: [Alias]) -> String? {
    let text = query.trimmingCharacters(in: .whitespaces)
    let word = text.prefix { $0 != " " }
    guard !word.isEmpty,
      let alias = aliases.first(where: { $0.keyword.lowercased() == word.lowercased() })
    else { return nil }
    let rest = text.dropFirst(word.count).trimmingCharacters(in: .whitespaces)
    return rest.isEmpty ? alias.target : "\(alias.target) \(rest)"
  }
}

public enum ConfigError: Error, Equatable, CustomStringConvertible {
  case syntax(line: Int, String)

  public var description: String {
    switch self {
    case .syntax(let line, let message): "config line \(line): \(message)"
    }
  }
}
