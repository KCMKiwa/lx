import CryptoKit
import Foundation

/// One clipboard history entry as listed; heavy payloads (RTF, HTML) load on demand.
public struct ClipEntry: Equatable, Sendable {
  public enum Kind: String, Sendable { case text, rich, image, files }

  public let id: Int64
  public let kind: Kind
  /// The first `ClipboardStore.previewLength` characters of the plain text, or for `.files`
  /// all file paths joined by newlines. Empty for images. `ClipboardStore.text(id:)` has
  /// the full text.
  public let text: String
  /// Characters in the full text.
  public let length: Int
  public let imageFile: String?
  public let width: Int
  public let height: Int
  public let app: String?
  public let pinned: Bool
  public let date: Date

  public var files: [String] { kind == .files ? text.components(separatedBy: "\n") : [] }

  /// The single line shown in the list.
  public var title: String {
    switch kind {
    case .text, .rich:
      let line = text.split(whereSeparator: \.isNewline).first { !$0.allSatisfy(\.isWhitespace) }
      return (line.map(String.init) ?? "").split(whereSeparator: \.isWhitespace).joined(
        separator: " ")
    case .image:
      return "[img] \(width)×\(height) png"
    case .files:
      let names = files.map { ($0 as NSString).lastPathComponent }
      if names.count == 1 { return "[file] \(names[0])" }
      return "[files] \(names.count) · \(names.joined(separator: ", "))"
    }
  }
}

/// What the pasteboard held, ready to be stored.
public struct NewClip: Sendable {
  public var kind: ClipEntry.Kind
  public var text = ""
  public var rtf: Data?
  public var html: Data?
  public var png: Data?
  public var width = 0
  public var height = 0
  public var app: String?

  public init(kind: ClipEntry.Kind) { self.kind = kind }
}

/// Clipboard history in SQLite, with images as PNG files next to the database.
public final class ClipboardStore {
  /// Pinned clips do not count towards this limit.
  public static let limit = 500
  /// Characters of text loaded per entry for listing and searching.
  public static let previewLength = 2000
  /// Text, RTF or HTML larger than this many bytes is not kept: the text skips the clip,
  /// an oversized RTF or HTML payload is dropped and the clip kept as plain text.
  public static let maxTextBytes = 1_000_000
  /// PNGs larger than this many bytes are not kept.
  public static let maxImageBytes = 20_000_000

  private let db: Database
  public let imageDir: URL
  /// The listed entries with their lowercased search text, until the next write.
  private var cache: [(entry: ClipEntry, haystack: String)]?

  public init(db: Database, imageDir: URL) throws {
    self.db = db
    self.imageDir = imageDir
    try FileManager.default.createDirectory(at: imageDir, withIntermediateDirectories: true)
    try db.exec(
      """
      CREATE TABLE IF NOT EXISTS clips (
        id INTEGER PRIMARY KEY,
        hash TEXT NOT NULL UNIQUE,
        kind TEXT NOT NULL,
        text TEXT NOT NULL,
        rtf BLOB,
        html BLOB,
        image TEXT,
        width INTEGER NOT NULL DEFAULT 0,
        height INTEGER NOT NULL DEFAULT 0,
        app TEXT,
        pinned INTEGER NOT NULL DEFAULT 0,
        ts REAL NOT NULL
      )
      """)
    try trim()
  }

  /// Stores a clip. A clip already in history moves to the top instead of duplicating.
  /// Clips over `maxTextBytes` or `maxImageBytes` are skipped.
  public func add(_ clip: NewClip, at date: Date = Date()) throws {
    guard let clip = Self.capped(clip) else { return }

    let hash = Self.hash(clip)
    var imageName: String?
    if let png = clip.png {
      let name = "\(hash).png"
      let url = imageDir.appendingPathComponent(name)
      if !FileManager.default.fileExists(atPath: url.path) { try png.write(to: url) }
      imageName = name
    }
    try db.run(
      """
      INSERT INTO clips (hash, kind, text, rtf, html, image, width, height, app, ts)
      VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
      ON CONFLICT(hash) DO UPDATE SET kind = excluded.kind, rtf = excluded.rtf,
        html = excluded.html, app = excluded.app, ts = excluded.ts
      """,
      [
        .text(hash), .text(clip.kind.rawValue), .text(clip.text), .optional(clip.rtf),
        .optional(clip.html), .optional(imageName), .int(Int64(clip.width)),
        .int(Int64(clip.height)), .optional(clip.app), .double(date.timeIntervalSince1970),
      ])
    cache = nil
    try trim()
  }

  /// All entries, pinned first, then newest first. Cached until the next write.
  public func list() throws -> [ClipEntry] {
    try entries().map(\.entry)
  }

  /// Entries whose text preview, app or title contains every whitespace-separated word of
  /// `query`.
  public func search(_ query: String) throws -> [ClipEntry] {
    let words = query.lowercased().split(whereSeparator: \.isWhitespace)
    return try entries().filter { item in words.allSatisfy { item.haystack.contains($0) } }
      .map(\.entry)
  }

  private func entries() throws -> [(entry: ClipEntry, haystack: String)] {
    if let cache { return cache }
    var out: [(entry: ClipEntry, haystack: String)] = []
    try db.run(
      """
      SELECT id, kind, CASE kind WHEN 'files' THEN text ELSE substr(text, 1, ?) END,
        length(text), image, width, height, app, pinned, ts FROM clips
      ORDER BY pinned DESC, ts DESC
      """, [.int(Int64(Self.previewLength))]
    ) { row in
      let entry = ClipEntry(
        id: row.int(0), kind: ClipEntry.Kind(rawValue: row.text(1) ?? "") ?? .text,
        text: row.text(2) ?? "", length: Int(row.int(3)), imageFile: row.text(4),
        width: Int(row.int(5)), height: Int(row.int(6)), app: row.text(7),
        pinned: row.int(8) != 0, date: Date(timeIntervalSince1970: row.double(9)))
      out.append((entry, "\(entry.text) \(entry.app ?? "") \(entry.title)".lowercased()))
    }
    cache = out
    return out
  }

  /// The full plain text of an entry, or its first `maxLength` characters.
  public func text(id: Int64, maxLength: Int? = nil) throws -> String {
    var text = ""
    try db.run(
      "SELECT substr(text, 1, ?) FROM clips WHERE id = ?",
      [.int(Int64(maxLength ?? Int(Int32.max))), .int(id)]
    ) { row in text = row.text(0) ?? "" }
    return text
  }

  /// The rich payloads of an entry, for writing it back to the pasteboard.
  public func richData(id: Int64) throws -> (rtf: Data?, html: Data?) {
    var result: (Data?, Data?) = (nil, nil)
    try db.run("SELECT rtf, html FROM clips WHERE id = ?", [.int(id)]) { row in
      result = (row.blob(0), row.blob(1))
    }
    return result
  }

  public func imageURL(_ entry: ClipEntry) -> URL? {
    entry.imageFile.map { imageDir.appendingPathComponent($0) }
  }

  public func setPinned(id: Int64, _ pinned: Bool) throws {
    try db.run("UPDATE clips SET pinned = ? WHERE id = ?", [.int(pinned ? 1 : 0), .int(id)])
    cache = nil
    if !pinned { try trim() }
  }

  public func delete(id: Int64) throws {
    try deleteRows("WHERE id = ?", [.int(id)])
  }

  /// Deletes every unpinned entry.
  public func clear() throws {
    try deleteRows("WHERE pinned = 0", [])
  }

  /// Drops the oldest unpinned entries beyond `limit`.
  private func trim() throws {
    try deleteRows(
      """
      WHERE pinned = 0 AND id NOT IN (
        SELECT id FROM clips WHERE pinned = 0 ORDER BY ts DESC LIMIT ?)
      """, [.int(Int64(Self.limit))])
  }

  private func deleteRows(_ whereClause: String, _ values: [Database.Value]) throws {
    var images: [String] = []
    try db.run("SELECT image FROM clips \(whereClause)", values) { row in
      if let name = row.text(0) { images.append(name) }
    }
    try db.run("DELETE FROM clips \(whereClause)", values)
    cache = nil
    for name in images {
      try? FileManager.default.removeItem(at: imageDir.appendingPathComponent(name))
    }
  }

  /// The clip as it is stored: nil when blank or too large, without RTF or HTML over
  /// `maxTextBytes`.
  static func capped(_ clip: NewClip) -> NewClip? {
    var clip = clip
    if clip.kind == .image {
      guard let png = clip.png, png.count <= maxImageBytes else { return nil }
      return clip
    }
    guard clip.text.utf8.count <= maxTextBytes, !clip.text.allSatisfy(\.isWhitespace) else {
      return nil
    }
    if let rtf = clip.rtf, rtf.count > maxTextBytes { clip.rtf = nil }
    if let html = clip.html, html.count > maxTextBytes { clip.html = nil }
    if clip.kind == .rich, clip.rtf == nil, clip.html == nil { clip.kind = .text }
    return clip
  }

  static func hash(_ clip: NewClip) -> String {
    let key: Data
    switch clip.kind {
    case .text, .rich: key = Data("t:\(clip.text)".utf8)
    case .files: key = Data("f:\(clip.text)".utf8)
    case .image: key = Data("i:".utf8) + (clip.png ?? Data())
    }
    return SHA256.hash(data: key).prefix(16).map { String(format: "%02x", $0) }.joined()
  }
}
