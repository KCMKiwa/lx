import Foundation
import Testing

@testable import LxCore

@Suite struct ConfigTests {
  @Test func defaultsWhenEmpty() throws {
    #expect(try Config.parse("") == Config())
  }

  @Test func clipboardHistoryRequiresOptIn() throws {
    #expect(try !Config.parse("").clipboardHistory)
    let legacy = try Config.parse("history_size = 50\nicons = false")
    #expect(!legacy.clipboardHistory)
    #expect(!legacy.icons)
    #expect(throws: ConfigError.self) { try Config.parse("clipboard_history = 500") }
  }

  @Test func parsesAllKeys() throws {
    let config = try Config.parse(
      """
      # lx
      launcher_hotkey = "opt+space"  # trailing comment
      clipboard_history = true
      launch_at_login = false
      icons = false
      """)
    #expect(config.launcherHotkey == "opt+space")
    #expect(config.clipboardHistory)
    #expect(config.launchAtLogin == false)
    #expect(config.icons == false)
  }

  @Test func rejectsBadInput() {
    #expect(throws: ConfigError.syntax(line: 1, "unknown key nope")) {
      try Config.parse("nope = 1")
    }
    #expect(throws: ConfigError.self) { try Config.parse("history_size = 0") }
    #expect(throws: ConfigError.self) { try Config.parse("launcher_hotkey = cmd+space") }
    #expect(throws: ConfigError.self) { try Config.parse("just words") }
  }

  @Test func parsesQuicklinksAndSearchURL() throws {
    let config = try Config.parse(
      """
      search_url = "https://www.google.com/search?q={query}"

      [quicklinks]
      gh = "https://github.com/search?q={query}"  # code
      "wiki" = "https://en.wikipedia.org/wiki/Special:Search?search={query}#top"
      """)
    #expect(config.searchURL == "https://www.google.com/search?q={query}")
    #expect(
      config.quicklinks == [
        Quicklink(keyword: "gh", url: "https://github.com/search?q={query}"),
        Quicklink(
          keyword: "wiki", url: "https://en.wikipedia.org/wiki/Special:Search?search={query}#top"),
      ])
    #expect(Config().searchURL == "https://duckduckgo.com/?q={query}")
    #expect(try Config.parse("search_url = \"\"").searchURL == "")
  }

  @Test func rejectsBadQuicklinks() {
    #expect(throws: ConfigError.syntax(line: 1, "unknown table [nope]")) {
      try Config.parse("[nope]")
    }
    #expect(throws: ConfigError.syntax(line: 3, "duplicate quicklink a")) {
      try Config.parse("[quicklinks]\na = \"https://a/{query}\"\na = \"https://b\"")
    }
    #expect(throws: ConfigError.self) { try Config.parse("[quicklinks]\na = 1") }
    #expect(throws: ConfigError.self) { try Config.parse("[quicklinks]\na = \"not a url\"") }
    #expect(throws: ConfigError.self) { try Config.parse("[quicklinks]\n[quicklinks]") }
    #expect(throws: ConfigError.self) { try Config.parse("search_url = \"nope\"") }
  }

  @Test func parsesHotkeys() throws {
    let config = try Config.parse(
      """
      [hotkeys]
      "opt+t" = "Ghostty"
      ctrl+opt+d = "define"  # mode
      "opt+g" = " gh swift "
      """)
    #expect(
      config.hotkeys == [
        HotkeyBinding(keys: "opt+t", target: "Ghostty"),
        HotkeyBinding(keys: "ctrl+opt+d", target: "define"),
        HotkeyBinding(keys: "opt+g", target: "gh swift"),
      ])
  }

  @Test func parsesPanelHotkeys() throws {
    let config = try Config.parse(
      """
      [hotkeys]
      "shift+cmd+v" = "clipboard history"

      [panel_hotkeys]
      "cmd+," = "lx settings"
      """)
    #expect(config.hotkeys == [HotkeyBinding(keys: "shift+cmd+v", target: "clipboard history")])
    #expect(config.panelHotkeys == [HotkeyBinding(keys: "cmd+,", target: "lx settings")])
    #expect(throws: ConfigError.syntax(line: 4, "opt+t is already bound as opt+t")) {
      try Config.parse("[hotkeys]\n\"opt+t\" = \"a\"\n[panel_hotkeys]\n\"opt+t\" = \"b\"")
    }
  }

  @Test func rejectsBadHotkeys() {
    #expect(throws: ConfigError.syntax(line: 2, "invalid hotkey \"t\"")) {
      try Config.parse("[hotkeys]\nt = \"Ghostty\"")
    }
    #expect(throws: ConfigError.syntax(line: 3, "alt+t is already bound as opt+t")) {
      try Config.parse("[hotkeys]\n\"opt+t\" = \"a\"\n\"alt+t\" = \"b\"")
    }
    #expect(throws: ConfigError.self) { try Config.parse("[hotkeys]\n\"opt+t\" = \" \"") }
    #expect(throws: ConfigError.self) { try Config.parse("[hotkeys]\n\"opt+t\" = 1") }
    #expect(throws: ConfigError.self) { try Config.parse("[hotkeys]\n[hotkeys]") }
  }

  @Test func parsesAQuotedKeyWithAnEqualsSign() throws {
    let config = try Config.parse("[hotkeys]\n\"cmd+=\" = \"Calculator\"  # zoom")
    #expect(config.hotkeys == [HotkeyBinding(keys: "cmd+=", target: "Calculator")])
  }

  @Test func parsesAliases() throws {
    let config = try Config.parse(
      """
      [aliases]
      gh = "Ghostty"
      "d" = " define "
      """)
    #expect(
      config.aliases == [
        Alias(keyword: "gh", target: "Ghostty"), Alias(keyword: "d", target: "define"),
      ])
  }

  @Test func rejectsBadAliases() {
    #expect(throws: ConfigError.syntax(line: 3, "duplicate alias GH")) {
      try Config.parse("[aliases]\ngh = \"a\"\nGH = \"b\"")
    }
    #expect(throws: ConfigError.syntax(line: 4, "gh is already an alias")) {
      try Config.parse("[aliases]\ngh = \"a\"\n[quicklinks]\ngh = \"https://a\"")
    }
    #expect(throws: ConfigError.syntax(line: 4, "gh is already a quicklink")) {
      try Config.parse("[quicklinks]\ngh = \"https://a\"\n[aliases]\ngh = \"a\"")
    }
    #expect(throws: ConfigError.self) { try Config.parse("[aliases]\n\"a b\" = \"x\"") }
    #expect(throws: ConfigError.self) { try Config.parse("[aliases]\ngh = \" \"") }
    #expect(throws: ConfigError.self) { try Config.parse("[aliases]\ngh = 1") }
  }

  @Test func expandsAliases() {
    let aliases = [Alias(keyword: "gh", target: "Ghostty"), Alias(keyword: "d", target: "define")]
    #expect(Alias.expand("gh", aliases) == "Ghostty")
    #expect(Alias.expand(" GH ", aliases) == "Ghostty")
    #expect(Alias.expand("d  some word", aliases) == "define some word")
    #expect(Alias.expand("ghost", aliases) == nil)
    #expect(Alias.expand("", aliases) == nil)
  }

  @Test func quicklinksEncodeTheQuery() {
    let link = Quicklink(keyword: "gh", url: "https://github.com/search?q={query}&type=code")
    #expect(
      link.url(for: "a b&c+d#é/?")?.absoluteString
        == "https://github.com/search?q=a%20b%26c%2Bd%23%C3%A9%2F%3F&type=code")
    #expect(Quicklink.expand("https://x.org/{query}/{query}", query: "1")?.path == "/1/1")
    #expect(
      Quicklink.expand("https://x.org/", query: "ignored")?.absoluteString == "https://x.org/")
    #expect(Quicklink.expand("no scheme {query}", query: "") == nil)
  }

  @Test func missingFileGivesDefaults() throws {
    let url = URL(fileURLWithPath: "/nonexistent/lx/config.toml")
    #expect(try Config.load(from: url) == Config())
  }

  @Test func honoursXDG() {
    let url = Config.defaultURL(environment: ["XDG_CONFIG_HOME": "/tmp/xdg"])
    #expect(url.path == "/tmp/xdg/lx/config.toml")
  }
}

@Suite struct HotkeyTests {
  @Test func parsesModifiersAndKeys() throws {
    #expect(try Hotkey.parse("cmd+space") == Hotkey(keyCode: 0x31, modifiers: Hotkey.command))
    #expect(
      try Hotkey.parse("Shift+Cmd+V")
        == Hotkey(keyCode: 0x09, modifiers: Hotkey.command | Hotkey.shift))
    #expect(try Hotkey.parse("ctrl+opt+f12").keyCode == 0x6F)
  }

  @Test func rejectsInvalid() {
    #expect(throws: HotkeyError.self) { try Hotkey.parse("space") }
    #expect(throws: HotkeyError.self) { try Hotkey.parse("hyper+v") }
    #expect(throws: HotkeyError.self) { try Hotkey.parse("cmd+nope") }
  }
}

@Suite struct FuzzyTests {
  @Test func matchesSubsequences() {
    #expect(Fuzzy.score("sfr", "Safari") != nil)
    #expect(Fuzzy.score("xyz", "Safari") == nil)
    #expect(Fuzzy.score("", "Safari") == 0)
  }

  @Test func prefersPrefixAndWordStarts() throws {
    let prefix = try #require(Fuzzy.score("ter", "Terminal"))
    let middle = try #require(Fuzzy.score("ter", "Theater"))
    #expect(prefix > middle)
    let acronym = try #require(Fuzzy.score("vsc", "Visual Studio Code"))
    let scattered = try #require(Fuzzy.score("vsc", "Vivaldi Snapshot Cache"))
    #expect(acronym >= scattered)
  }

  @Test func reportsMatchedPositions() {
    #expect(Fuzzy.positions("vsc", "Visual Studio Code") == [0, 7, 14])
    #expect(Fuzzy.positions("ter", "Terminal") == [0, 1, 2])
    #expect(Fuzzy.positions("xyz", "Safari") == [])
    #expect(Fuzzy.positions("", "Safari") == [])
  }

  @Test func rankerUsesFrecencyAsTiebreak() {
    let names = ["Notes", "Notion"]
    let ranked = Ranker.rank(names, query: "no", name: { $0 }) { $0 == "Notion" ? 20 : 0 }
    #expect(ranked == ["Notion", "Notes"])
    let byName = Ranker.rank(names, query: "", name: { $0 }) { _ in 0 }
    #expect(byName == ["Notes", "Notion"])
  }
}

@Suite struct FrecencyTests {
  @Test func weightsRecentLaunches() {
    #expect(Frecency.score(count: 2, age: 60) == 8)
    #expect(Frecency.score(count: 2, age: 7200) == 4)
    #expect(Frecency.score(count: 2, age: 10 * 86400) == 0.5)
  }

  @Test func recordsLaunches() throws {
    let frecency = try Frecency(db: Database(path: ":memory:"))
    let now = Date()
    try frecency.record("/Applications/Safari.app", at: now)
    try frecency.record("/Applications/Safari.app", at: now)
    #expect(try frecency.scores(now: now) == ["/Applications/Safari.app": 8])
  }

  @Test func agesCountsPastMaxAge() throws {
    let frecency = try Frecency(db: Database(path: ":memory:"), maxAge: 10)
    let now = Date()
    for _ in 0..<10 { try frecency.record("old", at: now) }
    try frecency.record("new", at: now)
    // Total 11 > 10: scaled to 9, so old 10 → ~8.2 and new 1 → ~0.8, which is dropped.
    let scores = try frecency.scores(now: now)
    #expect(scores.keys.sorted() == ["old"])
    #expect(abs(scores["old"]! - 4 * 10 * 9 / 11) < 1e-9)
  }

  @Test func prunesRejectedKeys() throws {
    let frecency = try Frecency(db: Database(path: ":memory:"))
    let now = Date()
    try frecency.record("/Applications/Gone.app", at: now)
    try frecency.record("/Applications/Safari.app", at: now)
    try frecency.prune { $0 != "/Applications/Gone.app" }
    #expect(try frecency.scores(now: now).keys.sorted() == ["/Applications/Safari.app"])
  }
}

@Suite struct AppIndexTests {
  @Test func findsBundlesNotInsideThem() throws {
    let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    defer { try? FileManager.default.removeItem(at: root) }
    for dir in [
      "apps/A.app/Contents/Helper.app", "apps/Utilities/B.app", "apps/x/y/z/Deep.app", "core/C.app",
    ] {
      try FileManager.default.createDirectory(
        at: root.appendingPathComponent(dir), withIntermediateDirectories: true)
    }
    let bundles = ["core/C.app", "core/Missing.app"].map { root.appendingPathComponent($0).path }
    let names = AppIndex.scan([root.appendingPathComponent("apps").path], bundles: bundles).map(
      \.name
    ).sorted()
    #expect(names == ["A", "B", "C"])
  }
}

@Suite struct ClipboardStoreTests {
  func makeStore() throws -> (ClipboardStore, URL) {
    let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    let store = try ClipboardStore(
      db: Database(path: ":memory:"), imageDir: dir.appendingPathComponent("images"))
    return (store, dir)
  }

  func text(_ s: String) -> NewClip {
    var clip = NewClip(kind: .text)
    clip.text = s
    return clip
  }

  @Test func dedupesToTop() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    let t = Date()
    try store.add(text("a"), at: t)
    try store.add(text("b"), at: t + 1)
    try store.add(text("a"), at: t + 2)
    #expect(try store.list().map(\.text) == ["a", "b"])
  }

  @Test func skipsBlank() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    try store.add(text("  \n "))
    #expect(try store.list().isEmpty)
  }

  @Test func trimsUnpinnedAndKeepsPinned() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    let t = Date()
    try store.add(text("old"), at: t)
    let old = try #require(try store.list().first)
    try store.setPinned(id: old.id, true)
    for i in 1...501 {
      try store.add(text(String(i)), at: t + Double(i))
    }
    let kept = (2...501).reversed().map(String.init)
    #expect(try store.list().map(\.text) == ["old"] + kept)
    try store.setPinned(id: old.id, false)
    #expect(try store.list().map(\.text) == kept)
  }

  @Test func storesImagesAsFilesAndDeletesThem() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    var clip = NewClip(kind: .image)
    clip.png = Data([0x89, 0x50, 0x4E, 0x47])
    clip.width = 1280
    clip.height = 720
    try store.add(clip)
    let entry = try #require(try store.list().first)
    #expect(entry.title == "[img] 1280×720 png")
    let url = try #require(store.imageURL(entry))
    #expect(FileManager.default.fileExists(atPath: url.path))
    try store.delete(id: entry.id)
    #expect(!FileManager.default.fileExists(atPath: url.path))
  }

  @Test func clearKeepsPinnedAndDeletesImages() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    let t = Date()
    var image = NewClip(kind: .image)
    image.png = Data([0x89, 0x50, 0x4E, 0x47])
    try store.add(image, at: t)
    try store.add(text("keep"), at: t + 1)
    try store.add(text("drop"), at: t + 2)
    let url = try #require(try store.list().last.flatMap(store.imageURL))
    let keep = try #require(try store.list().first { $0.text == "keep" })
    try store.setPinned(id: keep.id, true)
    try store.clear()
    #expect(try store.list().map(\.text) == ["keep"])
    #expect(!FileManager.default.fileExists(atPath: url.path))
  }

  @Test func keepsRichPayload() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    var clip = NewClip(kind: .rich)
    clip.text = "hello"
    clip.html = Data("<b>hello</b>".utf8)
    try store.add(clip)
    let entry = try #require(try store.list().first)
    #expect(entry.kind == .rich)
    #expect(try store.richData(id: entry.id).html == Data("<b>hello</b>".utf8))
  }

  @Test func skipsClipsOverTheCaps() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    try store.add(text(String(repeating: "a", count: ClipboardStore.maxTextBytes + 1)))
    var image = NewClip(kind: .image)
    image.png = Data(count: ClipboardStore.maxImageBytes + 1)
    try store.add(image)
    #expect(try store.list().isEmpty)
    try store.add(text(String(repeating: "a", count: ClipboardStore.maxTextBytes)))
    #expect(try store.list().count == 1)
  }

  @Test func dropsOversizedRichPayload() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    var clip = NewClip(kind: .rich)
    clip.text = "hello"
    clip.html = Data(count: ClipboardStore.maxTextBytes + 1)
    try store.add(clip)
    let entry = try #require(try store.list().first)
    #expect(entry.kind == .text)
    #expect(try store.richData(id: entry.id).html == nil)
  }

  @Test func titles() {
    func entry(_ kind: ClipEntry.Kind, _ text: String) -> ClipEntry {
      ClipEntry(
        id: 1, kind: kind, text: text, length: text.count, imageFile: nil, width: 0, height: 0,
        app: nil,
        pinned: false, date: Date())
    }
    #expect(entry(.text, "\n  first   line \nsecond").title == "first line")
    #expect(entry(.files, "/a/b.pdf").title == "[file] b.pdf")
    #expect(entry(.files, "/a/b.pdf\n/c/d.txt").title == "[files] 2 · b.pdf, d.txt")
  }

  @Test func filtersByAllWords() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    var clip = text("git push origin main")
    clip.app = "Ghostty"
    try store.add(clip)
    try store.add(text("hello world"))
    #expect(try store.search("push ghost").map(\.text) == [clip.text])
    #expect(try store.search("").count == 2)
    #expect(try store.search("nothing").isEmpty)
    try store.add(text("nothing here"))
    #expect(try store.search("nothing").count == 1)
  }

  @Test func listsPreviewAndLoadsFullText() throws {
    let (store, dir) = try makeStore()
    defer { try? FileManager.default.removeItem(at: dir) }
    let long = String(repeating: "x", count: ClipboardStore.previewLength) + "tail"
    try store.add(text(long))
    let entry = try #require(try store.list().first)
    #expect(entry.text.count == ClipboardStore.previewLength)
    #expect(entry.length == long.count)
    #expect(try store.text(id: entry.id) == long)
    #expect(try store.text(id: entry.id, maxLength: 3) == "xxx")
  }
}

@Suite struct DefinitionTests {
  @Test func splitsSensesAndSections() {
    let raw = "run verb 1 move fast. sprint. 2 flee. ANTONYMS stay. ORIGIN 1754: Old English."
    #expect(
      Definition.format(raw)
        == "run verb\n\n1. move fast. sprint.\n\n2. flee.\n\nANTONYMS stay.\n\nORIGIN 1754: Old English."
    )
  }
}

@Suite struct CalculatorTests {
  @Test func evaluatesWithPrecedence() {
    #expect(Calculator.evaluate("2+3*4") == 14)
    #expect(Calculator.evaluate(" (2 + 3) * 4 ") == 20)
    #expect(Calculator.evaluate("2^3^2") == 512)
    #expect(Calculator.evaluate("-2^2") == -4)
    #expect(Calculator.evaluate("10 % 4") == 2)
    #expect(Calculator.evaluate("7 ÷ 2") == 3.5)
    #expect(Calculator.evaluate("=1.5*2") == 3)
    #expect(Calculator.evaluate("sqrt(16) + abs(-1)") == 5)
    #expect(Calculator.evaluate("2*pi") == 2 * .pi)
    #expect(Calculator.evaluate("=pi") == .pi)
    #expect(Calculator.evaluate("= 3") == 3)
    #expect(Calculator.evaluate("2*arcsin(1/3)") == 2 * asin(1.0 / 3))
    #expect(Calculator.evaluate("atan(1)*4") == .pi)
  }

  @Test func ignoresNonComputations() {
    for query in [
      "", "3", "-3", "(3)", "pi", "1Password", "2+", "2 3", "1/0", "foo(2)", "1.2.3+1", "=",
      "asin(2)",
    ] {
      #expect(Calculator.evaluate(query) == nil, "\(query)")
    }
  }

  @Test func formatsResults() {
    #expect(Calculator.format(14) == "14")
    #expect(Calculator.format(0.1 + 0.2) == "0.3")
    #expect(Calculator.format(-2.5) == "-2.5")
    #expect(Calculator.format(1e20) == "1e+20")
  }
}

@Suite struct QueryHistoryTests {
  @Test func recordsNewestFirstAndDedupes() throws {
    let history = try QueryHistory(db: Database(path: ":memory:"), limit: 2)
    let start = Date(timeIntervalSince1970: 1000)
    try history.record("safari", at: start)
    try history.record("  ", at: start.addingTimeInterval(1))
    try history.record("2+2", at: start.addingTimeInterval(2))
    try history.record("safari ", at: start.addingTimeInterval(3))
    #expect(try history.recent() == ["safari", "2+2"])
    try history.record("define cat", at: start.addingTimeInterval(4))
    #expect(try history.recent() == ["define cat", "safari"])
  }

  @Test func cursorWalksLikeAShell() {
    var cursor = HistoryCursor(["b", "a"])
    #expect(cursor.newer() == nil)
    #expect(cursor.older() == "b")
    #expect(cursor.older() == "a")
    #expect(cursor.older() == nil)
    #expect(cursor.newer() == "b")
    #expect(cursor.newer() == "")
    #expect(!cursor.isBrowsing)
    _ = cursor.older()
    cursor.reset()
    #expect(cursor.older() == "b")
  }

  @Test func calculationsAreForcedAndDeduped() {
    let entries = ["safari", "2+2", "=pi", "=2+2", "1Password", "sqrt(9)"]
    #expect(QueryHistory.calculations(entries) == ["=2+2", "=pi", "=sqrt(9)"])
  }

  @Test func cursorReturnsHome() {
    var cursor = HistoryCursor(["=1+1"], home: "=")
    #expect(cursor.older() == "=1+1")
    #expect(cursor.newer() == "=")
    #expect(!cursor.isBrowsing)
  }
}

@Suite struct UnitConverterTests {
  func convert(_ query: String) -> String? {
    UnitConverter.convert(query).map { Calculator.format($0.value) + " " + $0.unit }
  }

  @Test func converts() {
    #expect(convert("5 km to mi") == "3.106855961 mi")
    #expect(convert("1 ft in in") == "12 in")
    #expect(convert("5 in to cm") == "12.7 cm")
    #expect(convert("2*5 kg as lbs") == "22.04622622 lbs")
    #expect(convert("1/2 fl oz to ml") == "14.78676478 ml")
    #expect(convert("3 miles to meters") == "4828.032 meters")
    #expect(convert("90 min in h") == "1.5 h")
    #expect(convert("1 GiB to MB") == "1073.741824 MB")
    #expect(convert("100 mb to Mb") == "800 Mb")
    #expect(convert("180 deg to rad") == "3.141592654 rad")
    #expect(convert("=5 km to mi") == "3.106855961 mi")
  }

  @Test func convertsTemperatures() {
    #expect(convert("100f in c") == "37.77777778 c")
    #expect(convert("-40 °C to °F") == "-40 °F")
    #expect(convert("0 K to C") == "-273.15 C")
  }

  @Test func ignoresNonConversions() {
    for query in [
      "", "5 km", "km to mi", "5 km to", "5 km to s", "5 foo to m", "go to bed", "5 km mi",
      "x km to mi", "=", "== 5 km to mi",
    ] {
      #expect(UnitConverter.convert(query) == nil, "\(query)")
    }
  }
}

@Suite struct CurrencyConverterTests {
  let rates = CurrencyConverter.Rates(
    date: "2026-12-10", perEuro: ["EUR": 1, "USD": 1.25, "CHF": 0.9375, "GBP": 0.8, "TRY": 40])

  func convert(_ query: String) -> String? {
    CurrencyConverter.convert(query, rates: rates).map {
      CurrencyConverter.format($0.value) + " " + $0.currency
    }
  }

  @Test func parsesECBRates() {
    let xml = """
      <Cube><Cube time='2026-12-10'>
      <Cube currency='USD' rate='1.0812'/>
      <Cube currency='JPY' rate='162.5'/>
      </Cube></Cube>
      """
    let rates = CurrencyConverter.parse(xml)
    #expect(rates?.date == "2026-12-10")
    #expect(rates?.perEuro == ["EUR": 1, "USD": 1.0812, "JPY": 162.5])
    #expect(CurrencyConverter.parse("<html>maintenance</html>") == nil)
  }

  @Test func converts() {
    #expect(convert("100 usd to chf") == "75.00 CHF")
    #expect(convert("100usd in eur") == "80.00 EUR")
    #expect(convert("$20 to €") == "16.00 EUR")
    #expect(convert("€ 5*2 as gbp") == "8.00 GBP")
    #expect(convert("chf 3 to EUR") == "3.20 EUR")
    #expect(convert("=1 try to usd") == "0.03 USD")
    #expect(convert("1/3 eur to usd") == "0.42 USD")
  }

  @Test func flagsStaleRates() throws {
    let day: TimeInterval = 86400
    let set = try Date("2026-12-10T16:00:00Z", strategy: .iso8601)
    #expect(!rates.isStale(at: set + 3 * day))
    #expect(rates.isStale(at: set + 6 * day))
  }

  @Test func recognisesConversionsWithoutRates() {
    #expect(CurrencyConverter.convert("100 usd to chf", rates: .placeholder) != nil)
    #expect(CurrencyConverter.convert("5 km to mi", rates: .placeholder) == nil)
  }

  @Test func ignoresNonConversions() {
    for query in [
      "", "100 usd", "usd to chf", "100 usd to", "100 usd to xyz", "100 xyz to usd",
      "5 km to mi", "go to bed", "100 usd chf",
    ] {
      #expect(CurrencyConverter.convert(query, rates: rates) == nil, "\(query)")
    }
  }
}

@Suite struct ScriptTests {
  @Test func readsHeaders() {
    let header = ScriptIndex.parseHeader(
      """
      #!/bin/sh
      # lx.name: Say Hello
      #lx.mode: List
      echo hi
      """)
    #expect(header.name == "Say Hello")
    #expect(header.mode == .list)
    #expect(ScriptIndex.parseHeader("// lx.name: js thing\n").name == "js thing")
    #expect(ScriptIndex.parseHeader("-- lx.mode: run").mode == .run)
  }

  @Test func ignoresHeadersPastTenLinesAndOutsideComments() {
    let late = String(repeating: "#\n", count: 10) + "# lx.name: late"
    #expect(ScriptIndex.parseHeader(late).name == nil)
    #expect(ScriptIndex.parseHeader("echo lx.name: x").name == nil)
    #expect(ScriptIndex.parseHeader("# lx.name:   ").name == nil)
  }

  @Test func scansExecutables() throws {
    let fm = FileManager.default
    let dir = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    defer { try? fm.removeItem(at: dir) }
    try fm.createDirectory(
      at: dir.appendingPathComponent("folder"), withIntermediateDirectories: true)
    let files = [
      ("b.sh", "#!/bin/sh\n# lx.mode: list\n", 0o755), ("a.py", "#!/usr/bin/env python3\n", 0o755),
      ("notes.txt", "", 0o644), (".hidden", "", 0o755),
    ]
    for (name, text, mode) in files {
      let path = dir.appendingPathComponent(name).path
      fm.createFile(atPath: path, contents: Data(text.utf8), attributes: [.posixPermissions: mode])
    }
    let scripts = ScriptIndex.scan(dir)
    #expect(scripts.map(\.name) == ["a", "b"])
    #expect(scripts.map(\.mode) == [.run, .list])
    #expect(scripts[1].file == "b.sh")
  }

  @Test func scriptsSitBesideConfig() {
    let config = URL(fileURLWithPath: "/tmp/xdg/lx/config.toml")
    #expect(ScriptIndex.directory(config: config).path == "/tmp/xdg/lx/scripts")
  }
}

@Suite struct FileSearchTests {
  @Test func buildsAnEscapedPredicate() {
    #expect(FileSearch.predicate("  ") == nil)
    #expect(FileSearch.predicate("Report") == #"kMDItemFSName == "*Report*"cd"#)
    #expect(
      FileSearch.predicate(#"a"b *c\"#)
        == #"kMDItemFSName == "*a\"b*"cd && kMDItemFSName == "*\*c\\*"cd"#)
  }

  @Test func ranksHomeFirstThenNameMatch() {
    let paths = [
      "/Library/notes.txt", "/Users/me/Documents/old notes.txt", "/Users/me/notes",
      "/Users/me/Documents/notes.txt", "/Users/me/notes", "/Users/meg/notes",
      "/System/Volumes/Preboot/notes",
    ]
    #expect(
      FileSearch.rank(paths, query: "Notes", home: "/Users/me") == [
        "/Users/me/notes", "/Users/me/Documents/notes.txt", "/Users/me/Documents/old notes.txt",
        "/Users/meg/notes", "/Library/notes.txt",
      ])
    #expect(FileSearch.rank(paths, query: "notes", home: "/Users/me", limit: 1).count == 1)
  }

  @Test func abbreviatesTheFolder() {
    #expect(FileSearch.folder("/Users/me/a.txt", home: "/Users/me") == "~")
    #expect(FileSearch.folder("/Users/me/Docs/a.txt", home: "/Users/me") == "~/Docs")
    #expect(FileSearch.folder("/Users/meg/a.txt", home: "/Users/me") == "/Users/meg")
  }
}

@Suite struct ConfigFileTests {
  @Test func starterParsesToDefaultsPlusItsHotkeys() throws {
    var expected = Config()
    expected.hotkeys = [HotkeyBinding(keys: "shift+cmd+v", target: "clipboard history")]
    expected.panelHotkeys = [HotkeyBinding(keys: "cmd+,", target: "lx settings")]
    #expect(try ConfigFile(ConfigFile.starter).parse() == expected)
    #expect(ConfigFile(ConfigFile.starter).text == ConfigFile.starter)
  }

  let sample = """
    # my lx
    launcher_hotkey = "opt+space"  # mine

    [quicklinks]
    gh = "https://github.com/search?q={query}"

    [hotkeys]
    "opt+t" = "Ghostty"
    """

  @Test func replacesAKeyAndKeepsComments() throws {
    var file = ConfigFile(sample)
    file.set("launcher_hotkey", .string("cmd+space"))
    file.set("icons", .bool(false))
    #expect(
      file.lines.prefix(4) == ["# my lx", "launcher_hotkey = \"cmd+space\"", "icons = false", ""])
    #expect(try file.parse().icons == false)
    file.set("launcher_hotkey", nil)
    #expect(try file.parse().launcherHotkey == Config().launcherHotkey)
  }

  @Test func addsKeysBeforeTheFirstTable() throws {
    var file = ConfigFile("[quicklinks]\ngh = \"https://github.com\"\n")
    file.set("clipboard_history", .bool(true))
    #expect(file.text == "clipboard_history = true\n\n[quicklinks]\ngh = \"https://github.com\"\n")
    #expect(try file.parse().clipboardHistory)
    file.set("clipboard_history", nil)
    #expect(try !file.parse().clipboardHistory)
    var empty = ConfigFile("")
    empty.set("icons", .bool(true))
    #expect(empty.text == "icons = true\n")
  }

  @Test func editsTableEntries() throws {
    var file = ConfigFile(sample)
    file.setEntry("quicklinks", "wiki", "https://en.wikipedia.org/?search={query}")
    file.setEntry("hotkeys", "ctrl+opt+t", "Safari", replacing: "opt+t")
    file.setEntry("hotkeys", "opt+d", "define")
    let config = try file.parse()
    #expect(config.quicklinks.map(\.keyword) == ["gh", "wiki"])
    #expect(
      config.hotkeys == [
        HotkeyBinding(keys: "ctrl+opt+t", target: "Safari"),
        HotkeyBinding(keys: "opt+d", target: "define"),
      ])
    file.removeEntry("quicklinks", "gh")
    #expect(try file.parse().quicklinks.map(\.keyword) == ["wiki"])
  }

  @Test func addsAMissingTable() throws {
    var file = ConfigFile("icons = false\n")
    file.setEntry("quicklinks", "gh", "https://github.com/search?q={query}")
    #expect(
      file.text == "icons = false\n\n[quicklinks]\ngh = \"https://github.com/search?q={query}\"\n")
  }

  @Test func editsAHotkeyOnTheEqualsKey() throws {
    var file = ConfigFile("[hotkeys]\n")
    file.setEntry("hotkeys", "cmd+=", "Calculator")
    file.setEntry("hotkeys", "cmd+=", "define")
    #expect(file.text == "[hotkeys]\n\"cmd+=\" = \"define\"\n")
    #expect(try file.parse().hotkeys == [HotkeyBinding(keys: "cmd+=", target: "define")])
    file.removeEntry("hotkeys", "cmd+=")
    #expect(try file.parse().hotkeys.isEmpty)
  }

  @Test func renamingOntoALaterEntryReplacesIt() throws {
    var file = ConfigFile("[aliases]\ngt = \"Ghostty\"\nsf = \"Safari\"\n")
    file.setEntry("aliases", "sf", "Ghostty", replacing: "gt")
    #expect(file.text == "[aliases]\nsf = \"Ghostty\"\n")
    #expect(try file.parse().aliases == [Alias(keyword: "sf", target: "Ghostty")])
  }

  @Test func refusesToSaveWhatDoesNotParse() {
    var file = ConfigFile("")
    file.set("search_url", .string("not a url"))
    let url = FileManager.default.temporaryDirectory.appendingPathComponent(
      "lx-\(UUID().uuidString)/config.toml")
    #expect(throws: ConfigError.self) { try file.save(to: url) }
    #expect(!FileManager.default.fileExists(atPath: url.path))
  }
}

@Suite struct HotkeyTextTests {
  @Test func formatsCanonicallyAndAsSymbols() throws {
    let hotkey = try Hotkey.parse("cmd+shift+v")
    #expect(hotkey.text == "shift+cmd+v")
    #expect(hotkey.symbols == "⇧⌘V")
    #expect(try Hotkey.parse("opt+space").symbols == "⌥Space")
    #expect(try Hotkey.parse("ctrl+enter").text == "ctrl+return")
    #expect(try Hotkey.parse(Hotkey.parse("ctrl+opt+f12").text) == Hotkey.parse("ctrl+opt+f12"))
  }
}

@Suite struct SymbolsTests {
  let sample = [
    Symbol("🐷", name: "Pig Face", isEmoji: true),
    Symbol("❤️", name: "red heart", isEmoji: true),
    Symbol("😀", name: "grinning face", isEmoji: true),
    Symbol("π", name: "greek small letter pi", isEmoji: false),
    Symbol("⌘", name: "command key (place of interest sign)", isEmoji: false, keywords: "cmd"),
  ]

  func search(_ query: String, recent: [String] = []) -> [String] {
    Symbols.search(query, in: sample, recent: recent).map(\.symbol.value)
  }

  @Test func matchesWordPrefixesInAnyOrder() {
    #expect(search("face") == ["🐷", "😀"])
    #expect(search("FACE gri") == ["😀"])
    #expect(search("he r") == ["❤️"])
    #expect(search("face face").isEmpty)
    #expect(search("ace").isEmpty)
    #expect(search("grins") == ["😀"])
    #expect(search("grinxx").isEmpty)
  }

  @Test func wholeWordsAndFirstWordsWin() {
    let symbols = [
      Symbol("🐖", name: "pig", isEmoji: true), Symbol("π", name: "letter pi", isEmoji: false),
    ]
    #expect(Symbols.search("pi", in: symbols).map(\.symbol.value) == ["π", "🐖"])
    let stems = [
      Symbol("a", name: "piga", isEmoji: true), Symbol("b", name: "pigs", isEmoji: true),
    ]
    #expect(Symbols.search("pigs", in: stems).map(\.symbol.value) == ["b", "a"])
  }

  @Test func recentComeFirst() {
    #expect(search("", recent: ["π", "🐷"]) == ["π", "🐷", "❤️", "😀", "⌘"])
    #expect(search("face", recent: ["😀"]) == ["😀", "🐷"])
  }

  @Test func findsKeywordsSymbolsAndCodePoints() {
    #expect(search("cmd") == ["⌘"])
    #expect(search("❤") == ["❤️"])
    #expect(search("u+03c0") == ["π"])
    #expect(sample[1].codePoint == "U+2764")
  }

  @Test func reportsMatchedOffsets() {
    let found = Symbols.search("let pi", in: sample)
    #expect(found.first?.matches == [12, 13, 14, 19, 20])
    #expect(Symbols.search("cmd", in: sample).first?.matches == [])
  }

  @Test func loadsEmojiThenOtherSymbols() {
    let all = Symbols.all(appleNames: URL(fileURLWithPath: "/nonexistent"))
    let emoji = all.prefix { $0.isEmoji }
    #expect(emoji.contains { $0.value == "😀" && $0.name == "grinning face" })
    #expect(all.contains { $0.value == "→" && $0.name == "rightwards arrow" })
    #expect(all.contains { $0.value == "⌘" && $0.name.hasPrefix("command key") })
    #expect(!all.dropFirst(emoji.count).contains { $0.isEmoji })
    #expect(Set(all.map(\.value)).count == all.count)
    // ☀ is an emoji on macOS but has no emoji presentation in Unicode, so it stays a symbol.
    #expect(!emoji.contains { $0.value == "☀" })
  }

  @Test func readsAppleNames() throws {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("names.plist")
    let data = try PropertyListSerialization.data(
      fromPropertyList: ["☀️": "Sun", "😀": "grinning face"], format: .binary, options: 0)
    try data.write(to: url)
    let all = Symbols.all(appleNames: url)
    #expect(all.prefix(2).map(\.value) == ["☀️", "😀"])
    #expect(!all.contains { $0.value == "☀" })
    #expect(all.first?.name == "sun")
  }
}

@Suite struct EmojiHistoryTests {
  @Test func keepsItsOwnTable() throws {
    let db = try Database(path: ":memory:")
    let queries = try QueryHistory(db: db)
    let emoji = try QueryHistory(db: db, table: "emoji")
    try emoji.record("😀")
    #expect(try queries.recent().isEmpty)
    #expect(try emoji.recent() == ["😀"])
  }
}

@Suite struct PortsTests {
  @Test func readsPortQueries() {
    #expect(Ports.port(in: ":3000") == 3000)
    #expect(Ports.port(in: " 8080 ") == 8080)
    #expect(Ports.port(in: ":") == nil)
    #expect(Ports.port(in: "0") == nil)
    #expect(Ports.port(in: "70000") == nil)
    #expect(Ports.port(in: "slack") == nil)
    #expect(Ports.port(in: "+80") == nil)
  }

  @Test func parsesLsofFields() {
    let output =
      "p689\ncnode\nf13\nn*:3000\nf19\nn*:3000\nf20\nn[::1]:3000\np702\ncpython3\nf4\nn127.0.0.1:3000\n"
    #expect(
      Ports.parse(output) == [
        Listener(pid: 689, command: "node", addresses: ["*:3000", "[::1]:3000"]),
        Listener(pid: 702, command: "python3", addresses: ["127.0.0.1:3000"]),
      ])
    #expect(Ports.parse("").isEmpty)
  }
}

@Suite struct CountdownTests {
  @Test func parsesDurationAndLabel() {
    #expect(Countdown.parse("10m tea") == TimerSpec(seconds: 600, label: "tea"))
    #expect(Countdown.parse("1h30m") == TimerSpec(seconds: 5400, label: ""))
    #expect(
      Countdown.parse("1h 30m  pasta al dente") == TimerSpec(seconds: 5400, label: "pasta al dente")
    )
    #expect(Countdown.parse("10 min eggs") == TimerSpec(seconds: 600, label: "eggs"))
    #expect(Countdown.parse("1.5h") == TimerSpec(seconds: 5400, label: ""))
    #expect(Countdown.parse("5 eggs") == TimerSpec(seconds: 300, label: "eggs"))
    #expect(Countdown.parse("1h30") == TimerSpec(seconds: 5400, label: ""))
    #expect(Countdown.parse("1m 30") == TimerSpec(seconds: 90, label: ""))
    #expect(Countdown.parse("45S") == TimerSpec(seconds: 45, label: ""))
  }

  @Test func rejectsMissingDuration() {
    #expect(Countdown.parse("") == nil)
    #expect(Countdown.parse("tea") == nil)
    #expect(Countdown.parse("tea 10m") == nil)
    #expect(Countdown.parse("0m") == nil)
    #expect(Countdown.parse("10x") == nil)
  }

  @Test func rejectsDurationsTooLongToCount() {
    #expect(Countdown.parse("1000000h") == TimerSpec(seconds: 3_600_000_000, label: ""))
    #expect(Countdown.parse("99999999999999999999h tea") == nil)
    #expect(Countdown.parse(String(repeating: "9", count: 400)) == nil)
  }

  @Test func parsesAlarms() {
    var calendar = Calendar(identifier: .gregorian)
    calendar.timeZone = TimeZone(identifier: "Europe/Zurich")!
    let now = calendar.date(from: DateComponents(year: 2026, month: 12, day: 9, hour: 13))!
    func at(_ day: Int, _ hour: Int, _ minute: Int) -> Date {
      calendar.date(
        from: DateComponents(year: 2026, month: 12, day: day, hour: hour, minute: minute))!
    }
    func parse(_ text: String) -> TimerSpec? { Countdown.parse(text, now: now, calendar: calendar) }
    #expect(parse("14:30 tea") == TimerSpec(seconds: 5400, label: "tea", until: at(9, 14, 30)))
    #expect(parse("2pm")?.until == at(9, 14, 0))
    #expect(
      parse("2:30 PM call mom") == TimerSpec(seconds: 5400, label: "call mom", until: at(9, 14, 30))
    )
    #expect(parse("at 7am")?.until == at(10, 7, 0))
    #expect(parse("12am")?.until == at(10, 0, 0))
    #expect(parse("12pm")?.until == at(10, 12, 0))
    #expect(parse("13:00")?.until == at(10, 13, 0))
    #expect(parse("0:05")?.until == at(10, 0, 5))
    #expect(parse("25:00") == nil)
    #expect(parse("13pm") == nil)
    #expect(parse("14:3") == nil)
    #expect(parse("at") == nil)
    #expect(parse("14 tea") == TimerSpec(seconds: 840, label: "tea"))
    #expect(Countdown.time(at(9, 14, 30), calendar: calendar) == "14:30")
    #expect(Countdown.time(at(10, 7, 5), calendar: calendar) == "07:05")
  }

  @Test func formats() {
    #expect(Countdown.format(5400) == "1h 30m")
    #expect(Countdown.format(45) == "45s")
    #expect(Countdown.format(90) == "1m 30s")
    #expect(Countdown.clock(245) == "4:05")
    #expect(Countdown.clock(3723) == "1:02:03")
    #expect(Countdown.clock(-3) == "0:00")
  }
}

@Suite struct SleepSettingTests {
  @Test func readsDisableSleep() {
    let header = "System-wide power settings:\n"
    let rest = "Currently in use:\n standby              1\n sleep                1\n"
    #expect(SleepSetting.disabled(inPmset: header + " SleepDisabled\t\t1\n" + rest))
    #expect(!SleepSetting.disabled(inPmset: header + " SleepDisabled\t\t0\n" + rest))
    #expect(!SleepSetting.disabled(inPmset: header + rest))
  }
}
