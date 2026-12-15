import AppKit
import LxCore

/// `clipboard history`: search past clips with a preview beside them. ↵ pastes the
/// entry into the frontmost app, ⌘↵ only copies it, ⌘P pins or unpins it, ⌘⌫ deletes it,
/// ⇧⌘⌫ asks before deleting every unpinned entry.
final class ClipboardCommand: ModeCommand {
  let id = "clipboard"
  let name = "clipboard history"
  let heading: String? = "clipboard"
  let prompt = ""
  let placeholder = ""
  private(set) lazy var icon: NSImage? = Icon.symbol("doc.on.clipboard")

  private let store: ClipboardStore
  private let watcher: ClipboardWatcher
  private let enable: () -> Action
  private var offeringEnable = false
  /// The entries behind the rows last returned by `output`.
  private var shown: [ClipEntry] = []

  init(store: ClipboardStore, watcher: ClipboardWatcher, enable: @escaping () -> Action) {
    self.store = store
    self.watcher = watcher
    self.enable = enable
  }

  func output(for query: String) async -> Output {
    offeringEnable = false
    do {
      shown = try store.search(query)
      if shown.isEmpty {
        guard try store.list().isEmpty else { return .text("no match") }
        guard !watcher.isEnabled else { return .text("nothing copied yet") }
        offeringEnable = true
        return .rows([PanelRow(title: "Press ↵ to enable clipboard history")])
      }
    } catch {
      shown = []
      return .text("could not read clipboard history: \(error)")
    }
    let now = Date()
    let rows = shown.map { entry in
      PanelRow(
        title: (entry.pinned ? "* " : "") + entry.title, hint: Self.age(entry.date, now),
        id: String(entry.id))
    }
    return .list(rows) { [weak self] in self?.detail($0) ?? .text("") }
  }

  func submit(_ query: String, row: Int) -> Action {
    actions(query, row: row).first?.run() ?? .stay
  }

  func actions(_ query: String, row: Int) -> [CommandAction] {
    if offeringEnable, row == 0, !watcher.isEnabled {
      return [CommandAction(title: "enable clipboard history", key: .enter, run: enable)]
    }
    guard let entry = entry(row) else { return [] }
    return [
      CommandAction(title: "paste", key: .enter) { [weak self] in
        guard let self else { return .stay }
        return .paste(ClipboardWatcher.objects(entry, store: self.store))
      },
      CommandAction(title: "copy", key: .command("↵")) { [weak self] in
        guard let self else { return .stay }
        return .copyObjects(ClipboardWatcher.objects(entry, store: self.store))
      },
      CommandAction(title: entry.pinned ? "unpin" : "pin", key: .command("p")) { [weak self] in
        try? self?.store.setPinned(id: entry.id, !entry.pinned)
        return .refresh
      },
      CommandAction(title: "delete", key: .command("⌫")) { [weak self] in
        try? self?.store.delete(id: entry.id)
        return .refresh
      },
      CommandAction(title: "clear unpinned", key: .shiftCommand("⌫")) { [store] in
        .enter(ClearUnpinned(store: store), query: "")
      },
    ]
  }

  private final class ClearUnpinned: ModeCommand {
    let id = "clipboard-clear"
    let name = "clear unpinned"
    let heading: String? = "clipboard › clear all unpinned clips?"
    let prompt = ""
    let placeholder = ""
    let icon: NSImage? = nil
    private let store: ClipboardStore

    init(store: ClipboardStore) {
      self.store = store
    }

    func output(for query: String) async -> Output {
      .rows([
        PanelRow(title: "cancel", hint: "⎋"),
        PanelRow(title: "clear all unpinned clips", hint: "cannot be undone"),
      ])
    }

    func submit(_ query: String, row: Int) -> Action {
      guard row == 1 else { return .back }
      do {
        try store.clear()
        return .back
      } catch {
        return .show("could not clear clipboard history: \(error)")
      }
    }
  }

  private func entry(_ row: Int) -> ClipEntry? {
    shown.indices.contains(row) ? shown[row] : nil
  }

  private func detail(_ row: Int) -> Detail {
    guard let entry = entry(row) else { return .text("") }
    var meta = [entry.app, Self.dateFormat.string(from: entry.date)].compactMap { $0 }
    if entry.kind == .text || entry.kind == .rich { meta.append("\(entry.length) chars") }
    if entry.kind == .rich { meta.append("rich") }
    if entry.pinned { meta.append("pinned") }
    let line = meta.joined(separator: " · ")
    if entry.kind == .image {
      return .image(store.imageURL(entry).flatMap(NSImage.init(contentsOf:)), meta: line)
    }
    let text = entry.kind == .files ? entry.text : (try? store.text(id: entry.id, maxLength: 20000))
    return .text(text ?? "", meta: line)
  }

  private static let dateFormat: DateFormatter = {
    let f = DateFormatter()
    f.dateFormat = "d MMM HH:mm"
    return f
  }()

  static func age(_ date: Date, _ now: Date) -> String {
    let s = Int(now.timeIntervalSince(date))
    switch s {
    case ..<60: return "now"
    case ..<3600: return "\(s / 60)m"
    case ..<86400: return "\(s / 3600)h"
    default: return "\(s / 86400)d"
    }
  }
}
