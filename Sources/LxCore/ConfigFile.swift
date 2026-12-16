import Foundation

/// Edits `config.toml` line by line, keeping comments, order and everything it does not touch.
/// Every edit is checked with `Config.parse`, so a save never leaves a broken file.
public struct ConfigFile: Equatable, Sendable {
  public private(set) var lines: [String]

  public init(_ text: String) {
    lines = text.isEmpty ? [] : text.components(separatedBy: "\n")
    if lines.last == "" { lines.removeLast() }
  }

  /// The file at `url`, or an empty one when it does not exist yet.
  public static func load(from url: URL) -> ConfigFile {
    ConfigFile((try? String(contentsOf: url, encoding: .utf8)) ?? "")
  }

  public var text: String { lines.isEmpty ? "" : lines.joined(separator: "\n") + "\n" }

  /// What `init config` writes: the clipboard and settings hotkeys, and every other option
  /// commented out at its default.
  public static let starter = """
    # lx settings. Changes apply within two seconds of saving.

    # launcher_hotkey = "cmd+space"
    # clipboard_history = false
    # launch_at_login = true
    # icons = true
    # search_url = "https://duckduckgo.com/?q={query}"

    [quicklinks]
    # gh = "https://github.com/search?q={query}"

    [hotkeys]
    "shift+cmd+v" = "clipboard history"

    [panel_hotkeys]
    "cmd+," = "lx settings"

    [aliases]
    # gt = "Ghostty"

    """

  /// The config this text describes.
  public func parse() throws -> Config { try Config.parse(text) }

  /// Writes the file, creating its folder. Throws without writing when it does not parse.
  public func save(to url: URL) throws {
    _ = try parse()
    try FileManager.default.createDirectory(
      at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
    try text.write(to: url, atomically: true, encoding: .utf8)
  }

  // MARK: - Edits

  /// Sets a top-level `key`, replacing its line or adding one after the other top-level
  /// keys; nil removes it, so the default applies.
  public mutating func set(_ key: String, _ value: Value?) {
    let end = firstTable ?? lines.count
    let found = (0..<end).first { Self.key(of: lines[$0]) == key }
    let line = value.map { "\(key) = \($0.toml)" }
    switch (found, line) {
    case (let i?, let line?): lines[i] = line
    case (let i?, nil): lines.remove(at: i)
    case (nil, let line?):
      let last = (0..<end).last { Self.key(of: lines[$0]) != nil }
      if let last {
        lines.insert(line, at: last + 1)
      } else if let table = firstTable {
        lines.insert(contentsOf: [line, ""], at: table)
      } else {
        lines.append(line)
      }
    case (nil, nil): break
    }
  }

  /// Sets `key` in `[table]`, adding the table at the end when missing. With `replacing`,
  /// that entry is rewritten in place, so renaming keeps its position.
  public mutating func setEntry(
    _ table: String, _ key: String, _ value: String, replacing old: String? = nil
  ) {
    let line = "\(Self.tomlKey(key)) = \(Value.string(value).toml)"
    let range = ensureTable(table)
    let target =
      (old.flatMap { o in range.first { Self.key(of: lines[$0]) == o } })
      ?? range.first { Self.key(of: lines[$0]) == key }
    if let target {
      lines[target] = line
      if old != nil, old != key,
        let dup = body(table)?.first(where: { $0 != target && Self.key(of: lines[$0]) == key })
      {
        lines.remove(at: dup)
      }
      return
    }
    let last = range.last { Self.key(of: lines[$0]) != nil } ?? (range.lowerBound - 1)
    lines.insert(line, at: last + 1)
  }

  /// Removes `key` from `[table]`; the table header stays.
  public mutating func removeEntry(_ table: String, _ key: String) {
    if let i = entryIndex(table, key) { lines.remove(at: i) }
  }

  public enum Value: Equatable, Sendable {
    case string(String)
    case bool(Bool)

    var toml: String {
      switch self {
      case .string(let s): "\"\(s)\""
      case .bool(let b): String(b)
      }
    }
  }

  // MARK: - Lines

  private var firstTable: Int? { lines.firstIndex { Self.tableName(of: $0) != nil } }

  /// The lines inside `[table]`, after its header up to the next table.
  private func body(_ table: String) -> Range<Int>? {
    guard let header = lines.firstIndex(where: { Self.tableName(of: $0) == table }) else {
      return nil
    }
    let end =
      lines[(header + 1)...].firstIndex { Self.tableName(of: $0) != nil } ?? lines.count
    return (header + 1)..<end
  }

  private mutating func ensureTable(_ table: String) -> Range<Int> {
    if let range = body(table) { return range }
    while lines.last?.trimmingCharacters(in: .whitespaces).isEmpty == true { lines.removeLast() }
    if !lines.isEmpty { lines.append("") }
    lines.append("[\(table)]")
    return lines.count..<lines.count
  }

  private func entryIndex(_ table: String, _ key: String) -> Int? {
    body(table)?.first { Self.key(of: lines[$0]) == key }
  }

  /// The unquoted key of a `key = value` line; nil for comments, blanks and headers.
  static func key(of line: String) -> String? {
    let trimmed = line.trimmingCharacters(in: .whitespaces)
    guard !trimmed.hasPrefix("#"), !trimmed.hasPrefix("["), let eq = Config.assignment(in: trimmed)
    else { return nil }
    let key = trimmed[..<eq].trimmingCharacters(in: .whitespaces)
    return key.count >= 2 && key.hasPrefix("\"") && key.hasSuffix("\"")
      ? String(key.dropFirst().dropLast()) : key
  }

  static func tableName(of line: String) -> String? {
    let trimmed = line.trimmingCharacters(in: .whitespaces)
    guard trimmed.hasPrefix("["), let close = trimmed.firstIndex(of: "]") else { return nil }
    return trimmed[trimmed.index(after: trimmed.startIndex)..<close]
      .trimmingCharacters(in: .whitespaces)
  }

  /// Bare when it is letters, digits, `_` and `-`, quoted otherwise, like `"opt+t"`.
  static func tomlKey(_ key: String) -> String {
    let bare = CharacterSet(
      charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-")
    return !key.isEmpty && key.unicodeScalars.allSatisfy(bare.contains) ? key : "\"\(key)\""
  }
}

extension ConfigError {
  /// The message without the line number, for showing next to an edit.
  public var message: String {
    switch self {
    case .syntax(_, let message): message
    }
  }
}
