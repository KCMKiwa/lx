import AppKit
import LxCore

/// One row of the result list: text on the left, a dim hint on the right.
struct PanelRow {
  var title: String
  var hint = ""
  var dim = false
  var icon: NSImage?
  /// Character offsets of the title drawn bold, e.g. where the query matched.
  var matches: [Int] = []
  /// Identifies the row across refreshes, so the selection can stay on it.
  var id = ""
}

/// One entry of the ⌘K menu; `key` is its shortcut, shown as the hint.
struct PanelAction {
  var title: String
  var key = ""
  var run: () -> Void
}

/// The floating text-only panel: a prompt and query line, then a list,
/// a detail pane, or both side by side.
final class Panel: NSPanel, NSWindowDelegate, NSTextFieldDelegate, NSTableViewDataSource,
  NSTableViewDelegate, NSTextViewDelegate
{
  enum Layout { case list, listAndDetail, detail }

  static let font = mono(15)
  static let queryFont = mono(19)
  static let metaFont = mono(12.5)

  /// Iosevka Term, or the system monospace font when it is not installed.
  static func mono(_ size: CGFloat) -> NSFont {
    NSFont(name: "Iosevka-Term", size: size)
      ?? .monospacedSystemFont(ofSize: size * 0.9, weight: .regular)
  }

  var onQuery: ((String) -> Void)?
  var onSelect: ((Int) -> Void)?
  var onSubmit: ((Int) -> Void)?
  var onTab: ((Int) -> Bool)?
  var onCancel: (() -> Void)?
  var onKey: ((NSEvent, Int) -> Bool)?
  /// ↑ (-1) or ↓ (1) before it moves the selection; true means it was handled.
  var onHistory: ((Int) -> Bool)?
  /// The ⌘K menu for a row; none means ⌘K does nothing.
  var onActions: ((Int) -> [PanelAction])?
  /// While set, a key pressed with ⌘, ⌥ or ⌃ goes here instead of the field, for recording
  /// a hotkey; true means it was taken.
  var onRecord: ((NSEvent) -> Bool)?
  /// A key pressed with ⌘, ⌥ or ⌃, for `[panel_hotkeys]`, before the panel's own shortcuts;
  /// true means it was taken. Recording comes first.
  var onHotkey: ((NSEvent) -> Bool)?
  /// After the panel hides, however that happened.
  var onDismiss: (() -> Void)?
  /// A link in the text was clicked.
  var onLink: ((URL) -> Void)?

  /// Whether any row has an icon; a list with none needs no room for them.
  private var rowsHaveIcons = false
  /// Leaves room for an icon in front of every row; rows without one stay aligned.
  var showIcons = false {
    didSet {
      guard showIcons != oldValue else { return }
      // reloadData drops the selection; keep it, or a refresh jumps back to the top.
      let row = table.selectedRow
      table.reloadData()
      if rows.indices.contains(row) { table.selectRowIndexes([row], byExtendingSelection: false) }
    }
  }

  private let prompt = NSTextField(labelWithString: "")
  private let field = NSTextField()
  /// Instead of the query line, for a list you browse. The field stays first responder,
  /// invisible, until `/` brings it back to filter.
  private let headingLabel = NSTextField(labelWithString: "")
  /// `/` was pressed under a heading: the query line is back, prompted by "heading /".
  private var searching = false
  /// The mode's own prompt and placeholder, for when no heading replaces them.
  private var modePrompt = ""
  private var modePlaceholder = ""
  private let separator = NSBox()
  private let table = HoverTable()
  private let spinner = NSProgressIndicator()
  private let emptyLabel = NSTextField(labelWithString: "no results")
  private let listScroll = NSScrollView()
  // TextKit 1 from the start: `detailTextHeight` reads its layout manager, and the switch from
  // TextKit 2 that this forces left stale lines of the previous text on screen.
  let detailText = NSTextView(usingTextLayoutManager: false)
  private let detailScroll = NSScrollView()
  let detailImage = NSImageView()
  let detailMeta = NSTextField(labelWithString: "")
  private let detailPane = NSView()

  /// The ⌘K overlay: the selected row's actions above the bottom-right corner, with their
  /// own filter line, while the list and preview stay visible behind.
  private let menuBox = NSView()
  private let menuEffect = NSVisualEffectView()
  private let menuTable = HoverTable()
  private let menuScroll = NSScrollView()
  private let menuSeparator = NSBox()
  private let menuField = NSTextField()
  private var menuActions: [PanelAction] = []
  private var menuShown: [PanelAction] = []
  private var menuOpen: Bool { !menuBox.isHidden }

  private var rows: [PanelRow] = []
  private var layoutMode = Layout.list
  /// ⌘ alone is held: the first nine visible rows show `⌘1`…`⌘9` as their hint.
  private var commandHeld = false {
    didSet {
      if commandHeld != oldValue { updateHints() }
    }
  }
  /// Shows the hints once ⌘ has been held alone for `hintDelay`, so chords like ⌘K
  /// don't flash them.
  private var hintTimer: Timer?
  /// ⌘ took part in a chord since it went down; no hints until it is released.
  private var chordUsed = false
  private static let hintDelay: TimeInterval = 0.3
  private let size: NSSize
  private static let queryHeight: CGFloat = 52

  /// Shrinks the panel to the query line, keeping its top edge in place.
  var collapsed = false {
    didSet {
      guard collapsed != oldValue else { return }
      fit()
    }
  }

  /// Slow work is running: a spinner shows at the end of the query line, once it has
  /// taken long enough to notice.
  var busy = false {
    didSet {
      guard busy != oldValue else { return }
      if !busy {
        spinner.stopAnimation(nil)
        spinner.isHidden = true
        return
      }
      DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { [weak self] in
        guard let self, self.busy, self.spinner.isHidden else { return }
        self.spinner.isHidden = false
        self.spinner.startAnimation(nil)
      }
    }
  }

  /// As tall as the content needs, up to `size`: the rows, the text, or the ⌘K menu.
  private var currentHeight: CGFloat {
    let q = Self.queryHeight
    if collapsed { return q }
    var content: CGFloat
    switch layoutMode {
    case .list: content = CGFloat(max(rows.count, 1)) * table.rowHeight
    case .listAndDetail: content = size.height
    case .detail: content = detailTextHeight + 22
    }
    if menuOpen { content = max(content, menuBox.frame.height + 8) }
    return min(size.height, (q + 10 + content).rounded())
  }

  private var detailTextHeight: CGFloat {
    guard let manager = detailText.layoutManager, let container = detailText.textContainer
    else { return size.height }
    container.size.width = size.width - 24 - 2 * detailText.textContainerInset.width
    manager.ensureLayout(for: container)
    return manager.usedRect(for: container).height + 2 * detailText.textContainerInset.height
  }

  /// Resizes to `currentHeight`, keeping the top edge in place.
  private func fit() {
    let height = currentHeight
    if height != frame.height {
      setFrame(
        NSRect(x: frame.minX, y: frame.maxY - height, width: size.width, height: height),
        display: isVisible)
    }
    layoutPanel()
  }

  init(size: NSSize) {
    self.size = size
    super.init(
      contentRect: NSRect(origin: .zero, size: size),
      styleMask: [.nonactivatingPanel, .borderless, .fullSizeContentView],
      backing: .buffered, defer: false)
    isFloatingPanel = true
    level = .floating
    collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient]
    hidesOnDeactivate = false
    isMovable = false
    backgroundColor = .clear
    isOpaque = false
    hasShadow = true
    delegate = self
    buildViews()
  }

  override var canBecomeKey: Bool { true }

  // MARK: - Public API

  var query: String {
    get { field.stringValue }
    set {
      field.stringValue = newValue
      if heading != nil {
        searching = !newValue.isEmpty
        applyHeading()
      }
    }
  }

  /// Pastes the clipboard at the end of the query, as ⌘V would after moving there.
  func pasteIntoQuery() {
    if field.currentEditor() == nil { makeFirstResponder(field) }
    guard let editor = field.currentEditor() else { return }
    editor.selectedRange = NSRange(location: (editor.string as NSString).length, length: 0)
    editor.paste(nil)
  }

  /// Shows `heading`, like "settings › hotkeys", in place of the query line, until `/` starts
  /// a search; nil brings the query line back. Earlier parts of the path are dim.
  var heading: String? {
    didSet {
      let parts = heading?.components(separatedBy: " › ") ?? []
      let text = NSMutableAttributedString()
      for (i, part) in parts.enumerated() {
        let last = i == parts.count - 1
        text.append(
          NSAttributedString(
            string: last ? part : part + " › ",
            attributes: [
              .font: Self.queryFont,
              .foregroundColor: last ? NSColor.labelColor : NSColor.secondaryLabelColor,
            ]))
      }
      headingLabel.attributedStringValue = text
      searching = false
      applyHeading()
    }
  }

  /// The heading while browsing; while searching, the query line prompted by the heading.
  private func applyHeading() {
    let browsing = heading != nil && !searching
    headingLabel.isHidden = !browsing
    field.alphaValue = browsing ? 0 : 1
    if let heading, searching {
      prompt.stringValue = heading + " /"
      prompt.isHidden = false
      field.placeholderString = "filter"
    } else {
      prompt.stringValue = modePrompt
      prompt.isHidden = modePrompt.isEmpty
      field.placeholderString = modePlaceholder
    }
    layoutPanel()
  }

  /// Back from searching to the heading, with the filter cleared.
  private func endSearch() {
    searching = false
    field.stringValue = ""
    applyHeading()
    onQuery?("")
  }

  var selectedIndex: Int { table.selectedRow }

  func setPrompt(_ text: String, placeholder: String) {
    modePrompt = text
    modePlaceholder = placeholder
    applyHeading()
  }

  func setLayout(_ layout: Layout) {
    layoutMode = layout
    fit()
  }

  /// Replaces the rows and selects `select` (clamped). Closes the ⌘K menu.
  func setRows(_ rows: [PanelRow], select: Int = 0) {
    closeMenu()
    self.rows = rows
    rowsHaveIcons = rows.contains { $0.icon != nil }
    table.reloadData()
    fit()
    let index = rows.isEmpty ? -1 : min(max(select, 0), rows.count - 1)
    if index >= 0 {
      table.selectRowIndexes([index], byExtendingSelection: false)
      table.scrollRowToVisible(index)
    } else {
      table.deselectAll(nil)
    }
    onSelect?(index)
  }

  /// Shows `text` from the top, or with `follow` where it was scrolled to, staying at the
  /// end if it was there, so text that grows, like a streamed answer, can be read as it comes.
  func showDetail(text: String, follow: Bool = false) {
    showDetail(runs: [TextRun(text)], follow: follow)
  }

  /// How many characters fit on a line of detail text filling the panel's width.
  var detailColumns: Int {
    let padding =
      2 * (detailText.textContainerInset.width + detailText.textContainer!.lineFragmentPadding)
    // The body's and the detail pane's insets on both sides.
    let width = size.width - 24 - padding
    let advance = ("0" as NSString).size(withAttributes: [.font: Self.font]).width
    return max(Int(width / advance), 20)
  }

  /// Shows styled text like `showDetail(text:)`; links open on click.
  func showDetail(runs: [TextRun], follow: Bool = false) {
    let text = NSMutableAttributedString()
    for run in runs {
      text.append(NSAttributedString(string: run.text, attributes: Self.attributes(run)))
    }
    // The same text, like `ai`'s transcript while a follow-up is typed, keeps its scroll.
    if !detailScroll.isHidden, detailText.textStorage?.isEqual(to: text) == true { return }
    showDetail(follow: follow) { detailText.textStorage?.setAttributedString(text) }
  }

  private static func attributes(_ run: TextRun) -> [NSAttributedString.Key: Any] {
    var font = Self.font
    if run.style.contains(.bold) {
      font = NSFontManager.shared.convert(font, toHaveTrait: .boldFontMask)
    }
    if run.style.contains(.italic) {
      font = NSFontManager.shared.convert(font, toHaveTrait: .italicFontMask)
    }
    var color = NSColor.labelColor
    if run.style.contains(.code) { color = .systemOrange }
    if run.style.contains(.dim) { color = .secondaryLabelColor }
    var attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: color]
    if run.style.contains(.strike) {
      attributes[.strikethroughStyle] = NSUnderlineStyle.single.rawValue
    }
    if let link = run.link { attributes[.link] = link }
    return attributes
  }

  private func showDetail(follow: Bool, set: () -> Void) {
    let clip = detailScroll.contentView
    let atEnd =
      clip.bounds.maxY >= (detailScroll.documentView?.frame.height ?? 0) - 4
    let origin = clip.bounds.origin
    detailImage.isHidden = true
    detailScroll.isHidden = false
    set()
    fit()
    if !follow {
      detailText.scrollToBeginningOfDocument(nil)
    } else if atEnd {
      detailText.scrollToEndOfDocument(nil)
    } else {
      clip.scroll(to: origin)
      detailScroll.reflectScrolledClipView(clip)
    }
  }

  func showDetail(image: NSImage?) {
    detailScroll.isHidden = true
    detailImage.isHidden = false
    detailImage.image = image
  }

  func present() {
    let mouse = NSEvent.mouseLocation
    let screen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main
    if let visible = screen?.visibleFrame {
      let origin = NSPoint(
        x: visible.midX - size.width / 2,
        y: visible.maxY - visible.height / 3 - currentHeight)
      setFrame(
        NSRect(origin: origin, size: NSSize(width: size.width, height: currentHeight)),
        display: false)
    }
    layoutPanel()
    // ⌘ may still be down from the hotkey; hints wait for it to be pressed again.
    resetHints(chordUsed: NSEvent.modifierFlags.contains(.command))
    makeKeyAndOrderFront(nil)
    makeFirstResponder(field)
  }

  func dismiss() {
    closeMenu()
    busy = false
    resetHints(chordUsed: false)
    orderOut(nil)
    onDismiss?()
  }

  // MARK: - Views

  private func buildViews() {
    let background = NSVisualEffectView(frame: NSRect(origin: .zero, size: size))
    background.material = .menu
    background.blendingMode = .behindWindow
    background.state = .active
    background.maskImage = Self.roundedMask(radius: 12)
    contentView = background

    prompt.font = Self.queryFont
    prompt.textColor = .secondaryLabelColor
    prompt.isHidden = true

    headingLabel.isHidden = true
    headingLabel.lineBreakMode = .byTruncatingHead

    field.font = Self.queryFont
    field.isBordered = false
    field.drawsBackground = false
    field.focusRingType = .none
    field.delegate = self
    // Not usesSingleLineMode: it draws text ~5 pt higher than a label, breaking the prompt line.
    field.cell?.wraps = false
    field.cell?.isScrollable = true

    separator.boxType = .separator

    spinner.style = .spinning
    spinner.controlSize = .small
    spinner.isDisplayedWhenStopped = false
    spinner.isHidden = true

    emptyLabel.font = Self.font
    emptyLabel.textColor = .tertiaryLabelColor
    emptyLabel.isHidden = true

    style(table, in: listScroll)
    table.action = #selector(clicked)
    // The ⌘1…⌘9 hints follow the rows as the list scrolls.
    listScroll.contentView.postsBoundsChangedNotifications = true
    NotificationCenter.default.addObserver(
      self, selector: #selector(listScrolled), name: NSView.boundsDidChangeNotification,
      object: listScroll.contentView)
    // Hovering over the list behind the ⌘K menu would close it.
    table.onHover = { [weak self] row in
      guard let self, !self.menuOpen else { return }
      self.select(row, in: self.table)
    }

    detailText.isEditable = false
    detailText.isSelectable = true
    detailText.delegate = self
    detailText.linkTextAttributes = [
      .foregroundColor: NSColor.linkColor, .underlineStyle: NSUnderlineStyle.single.rawValue,
      .cursor: NSCursor.pointingHand,
    ]
    detailText.drawsBackground = false
    detailText.font = Self.font
    detailText.textColor = .labelColor
    detailText.textContainerInset = NSSize(width: 6, height: 8)
    detailText.isVerticallyResizable = true
    detailText.autoresizingMask = [.width]
    detailText.minSize = .zero
    detailText.maxSize = NSSize(width: 100_000, height: 10_000_000)
    detailText.textContainer?.widthTracksTextView = true
    detailScroll.documentView = detailText
    detailScroll.drawsBackground = false
    detailScroll.hasVerticalScroller = true
    detailScroll.scrollerStyle = .overlay

    detailImage.imageScaling = .scaleProportionallyDown
    detailImage.isHidden = true
    detailMeta.font = Self.metaFont
    detailMeta.textColor = .tertiaryLabelColor
    detailMeta.lineBreakMode = .byTruncatingTail

    for view in [detailScroll, detailImage, detailMeta] { detailPane.addSubview(view) }
    buildMenu()
    for view in [
      prompt, field, headingLabel, spinner, separator, listScroll, emptyLabel,
      detailPane, menuBox,
    ] {
      background.addSubview(view)
    }
    layoutPanel()
  }

  private func style(_ table: NSTableView, in scroll: NSScrollView) {
    table.addTableColumn(NSTableColumn(identifier: .init("row")))
    table.headerView = nil
    table.backgroundColor = .clear
    table.style = .plain
    table.intercellSpacing = .zero
    table.rowHeight = 26
    table.focusRingType = .none
    table.refusesFirstResponder = true
    table.columnAutoresizingStyle = .uniformColumnAutoresizingStyle
    table.dataSource = self
    table.delegate = self
    table.target = self
    scroll.documentView = table
    scroll.drawsBackground = false
    scroll.hasVerticalScroller = true
    scroll.scrollerStyle = .overlay
  }

  private func buildMenu() {
    menuBox.isHidden = true
    let shadow = NSShadow()
    shadow.shadowColor = NSColor.black.withAlphaComponent(0.3)
    shadow.shadowBlurRadius = 14
    shadow.shadowOffset = NSSize(width: 0, height: -4)
    menuBox.shadow = shadow
    menuBox.wantsLayer = true

    menuEffect.material = .popover
    menuEffect.blendingMode = .withinWindow
    menuEffect.state = .active
    menuEffect.wantsLayer = true
    menuEffect.layer?.cornerRadius = 10
    menuEffect.layer?.masksToBounds = true
    menuEffect.layer?.borderWidth = 1
    menuEffect.layer?.borderColor = NSColor.separatorColor.cgColor

    style(menuTable, in: menuScroll)
    menuTable.action = #selector(menuClicked)
    menuTable.onHover = { [weak self] row in
      guard let self else { return }
      self.select(row, in: self.menuTable)
    }
    menuSeparator.boxType = .separator
    menuField.font = Self.font
    menuField.isBordered = false
    menuField.drawsBackground = false
    menuField.focusRingType = .none
    menuField.placeholderString = "search actions"
    menuField.delegate = self
    menuField.cell?.wraps = false
    menuField.cell?.isScrollable = true

    for view in [menuScroll, menuSeparator, menuField] { menuEffect.addSubview(view) }
    menuBox.addSubview(menuEffect)
  }

  /// Sized for all of the item's actions, so filtering does not make it jump.
  private func layoutMenu() {
    let width: CGFloat = 280
    let fieldHeight: CGFloat = 36
    let listHeight = CGFloat(min(menuActions.count, 8)) * menuTable.rowHeight + 8
    menuBox.frame = NSRect(
      x: size.width - width - 14, y: 14, width: width, height: listHeight + fieldHeight)
    menuEffect.frame = menuBox.bounds
    let lineHeight = menuField.cell?.cellSize.height ?? 20
    menuField.frame = NSRect(
      x: 14, y: ((fieldHeight - lineHeight) / 2).rounded(), width: width - 28, height: lineHeight)
    menuSeparator.frame = NSRect(x: 0, y: fieldHeight, width: width, height: 1)
    menuScroll.frame = NSRect(x: 4, y: fieldHeight + 4, width: width - 8, height: listHeight - 8)
    menuTable.tableColumns.first?.width = menuScroll.contentSize.width
  }

  /// Plain frame layout; the panel only resizes when it collapses to the query line.
  private func layoutPanel() {
    let w = size.width
    // The window's real height, so the query line stays at its top even when the
    // window was sized without a layout, or for content that has since changed.
    let h = contentView?.bounds.height ?? currentHeight
    let pad: CGFloat = 16
    let queryHeight = Self.queryHeight
    let lineY = h - queryHeight

    // Both fields get the same frame height and are centred, so prompt and query share a baseline.
    let lineHeight = field.cell?.cellSize.height ?? 22
    let textY = (lineY + (queryHeight - lineHeight) / 2).rounded()
    var x = pad
    if !prompt.isHidden {
      prompt.sizeToFit()
      prompt.frame = NSRect(x: x, y: textY, width: prompt.frame.width, height: lineHeight)
      x += prompt.frame.width + 4
    }
    let spin: CGFloat = 16
    spinner.frame = NSRect(
      x: w - pad - spin, y: (lineY + (queryHeight - spin) / 2).rounded(), width: spin, height: spin)
    field.frame = NSRect(x: x, y: textY, width: w - x - pad - spin - 8, height: lineHeight)
    if !headingLabel.isHidden {
      headingLabel.sizeToFit()
      headingLabel.frame = NSRect(
        x: pad, y: textY, width: min(headingLabel.frame.width + 4, w - 2 * pad - spin - 8),
        height: lineHeight)
    }
    separator.frame = NSRect(x: 0, y: lineY, width: w, height: 1)
    separator.isHidden = collapsed
    emptyLabel.isHidden = collapsed || layoutMode != .list || !rows.isEmpty
    if collapsed {
      listScroll.isHidden = true
      detailPane.isHidden = true
      return
    }

    let body = NSRect(x: 6, y: 6, width: w - 12, height: lineY - 10)
    switch layoutMode {
    case .list:
      listScroll.isHidden = false
      detailPane.isHidden = true
      listScroll.frame = body
      emptyLabel.sizeToFit()
      emptyLabel.frame.origin = NSPoint(
        x: body.minX + 10, y: body.maxY - (table.rowHeight + emptyLabel.frame.height) / 2)
    case .detail:
      listScroll.isHidden = true
      detailPane.isHidden = false
      detailPane.frame = body.insetBy(dx: 6, dy: 0)
    case .listAndDetail:
      listScroll.isHidden = false
      detailPane.isHidden = false
      let listWidth = (body.width * 0.5).rounded()
      listScroll.frame = NSRect(x: body.minX, y: body.minY, width: listWidth, height: body.height)
      detailPane.frame = NSRect(
        x: body.minX + listWidth + 10, y: body.minY, width: body.width - listWidth - 16,
        height: body.height)
    }
    table.tableColumns.first?.width = listScroll.contentSize.width
    let pane = detailPane.bounds
    guard pane.width > 12, pane.height > 34 else { return }
    detailMeta.frame = NSRect(x: 6, y: 0, width: pane.width - 12, height: 18)
    let content = NSRect(x: 0, y: 22, width: pane.width, height: pane.height - 22)
    detailScroll.frame = content
    detailImage.frame = content.insetBy(dx: 6, dy: 6)
    detailText.frame.size.width = detailScroll.contentSize.width
  }

  static func roundedMask(radius: CGFloat) -> NSImage {
    let edge = radius * 2 + 1
    let image = NSImage(size: NSSize(width: edge, height: edge), flipped: false) { rect in
      NSColor.black.setFill()
      NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius).fill()
      return true
    }
    image.capInsets = NSEdgeInsets(top: radius, left: radius, bottom: radius, right: radius)
    image.resizingMode = .stretch
    return image
  }

  // MARK: - Keyboard

  override func performKeyEquivalent(with event: NSEvent) -> Bool {
    let mods = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
    if mods == .command, event.keyCode == 0x28 {  // k
      if menuOpen { closeMenu() } else { openMenu() }
      return true
    }
    if let digit = Self.rowDigit(event), !menuOpen {
      selectVisible(digit - 1)
      return true
    }
    // Shortcuts still act on the selected item while the menu is open.
    if onKey?(event, selectedIndex) == true {
      closeMenu()
      return true
    }
    return super.performKeyEquivalent(with: event)
  }

  /// Esc from anywhere else, like the selectable detail text after a click. The query
  /// fields handle it themselves, so an input method can still cancel its composition.
  override func sendEvent(_ event: NSEvent) {
    let mods = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
    if event.type == .flagsChanged { modifiersChanged(event.modifierFlags) }
    if event.type == .keyDown, mods.contains(.command) {
      chordUsed = true
      cancelHintTimer()
    }
    if event.type == .keyDown, !mods.isDisjoint(with: [.command, .option, .control]),
      onRecord?(event) == true || onHotkey?(event) == true
    {
      return
    }
    if event.type == .keyDown, event.keyCode == 0x35, mods.isEmpty,
      !isEditing(field), !isEditing(menuField)
    {
      if menuOpen { closeMenu() } else { onCancel?() }
      return
    }
    super.sendEvent(event)
  }

  private func isEditing(_ control: NSTextField) -> Bool {
    guard let editor = control.currentEditor() else { return false }
    return firstResponder === editor
  }

  func controlTextDidChange(_ obj: Notification) {
    if obj.object as? NSTextField === menuField {
      filterMenu()
      return
    }
    if field.stringValue.contains(where: \.isNewline) {
      field.stringValue = field.stringValue.split(whereSeparator: \.isNewline).joined(
        separator: " ")
    }
    // Under a heading, keys do nothing until `/` starts a search.
    if heading != nil && !searching {
      let typed = field.stringValue
      field.stringValue = ""
      if typed == "/" {
        searching = true
        applyHeading()
      }
      return
    }
    onQuery?(field.stringValue)
  }

  func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
    if control === menuField { return menuCommand(selector) }
    switch selector {
    case #selector(NSResponder.moveUp(_:)): if onHistory?(-1) != true { move(-1) }
    case #selector(NSResponder.moveDown(_:)): if onHistory?(1) != true { move(1) }
    case #selector(NSResponder.scrollPageUp(_:)), #selector(NSResponder.pageUp(_:)): move(-8)
    case #selector(NSResponder.scrollPageDown(_:)), #selector(NSResponder.pageDown(_:)): move(8)
    case #selector(NSResponder.insertNewline(_:)): onSubmit?(selectedIndex)
    case #selector(NSResponder.insertTab(_:)): return onTab?(selectedIndex) ?? false
    case #selector(NSResponder.cancelOperation(_:)):
      if searching { endSearch() } else { onCancel?() }
    case #selector(NSResponder.deleteBackward(_:)) where searching && field.stringValue.isEmpty:
      endSearch()
    default: return false
    }
    return true
  }

  private func move(_ delta: Int) {
    if layoutMode == .detail {
      let clip = detailScroll.contentView
      let y = clip.bounds.origin.y + CGFloat(delta) * 3 * Self.font.boundingRectForFont.height
      let maxY = max(0, (detailScroll.documentView?.frame.height ?? 0) - clip.bounds.height)
      clip.scroll(to: NSPoint(x: 0, y: min(max(0, y), maxY)))
      detailScroll.reflectScrolledClipView(clip)
      return
    }
    step(table, delta)
  }

  private func step(_ table: NSTableView, _ delta: Int) {
    let count = table.numberOfRows
    guard count > 0 else { return }
    select(min(max(table.selectedRow + delta, 0), count - 1), in: table)
  }

  private func select(_ row: Int, in table: NSTableView) {
    guard row != table.selectedRow else { return }
    table.selectRowIndexes([row], byExtendingSelection: false)
    table.scrollRowToVisible(row)
  }

  func textView(_ textView: NSTextView, clickedOnLink link: Any, at charIndex: Int) -> Bool {
    let url = (link as? URL) ?? (link as? String).flatMap(URL.init(string:))
    guard let url, let onLink else { return false }
    onLink(url)
    return true
  }

  @objc private func clicked() {
    if table.clickedRow >= 0 { onSubmit?(table.clickedRow) }
  }

  // MARK: - Row shortcuts

  /// Modifiers that make a chord; caps lock and the keypad flag don't count.
  private static let chordFlags: NSEvent.ModifierFlags = [.command, .shift, .option, .control]

  /// The digit-row keys by key code, for layouts like AZERTY whose top row isn't digits.
  private static let digitKeys: [UInt16: Int] = [
    0x12: 1, 0x13: 2, 0x14: 3, 0x15: 4, 0x17: 5, 0x16: 6, 0x1A: 7, 0x1C: 8, 0x19: 9,
  ]

  /// 1…9 for ⌘1…⌘9 with no other modifier, else nil.
  private static func rowDigit(_ event: NSEvent) -> Int? {
    guard event.modifierFlags.intersection(chordFlags) == .command else { return nil }
    if let chars = event.charactersIgnoringModifiers, let digit = Int(chars),
      (1...9).contains(digit)
    {
      return digit
    }
    return digitKeys[event.keyCode]
  }

  /// The top row of the list, counting one only once at least half of it shows.
  private var firstVisibleRow: Int {
    let top = table.visibleRect.minY + table.rowHeight / 2
    return max(table.row(at: NSPoint(x: 0, y: top)), 0)
  }

  /// Selects the `offset`th row from the top of the list, as ↑ ↓ would.
  private func selectVisible(_ offset: Int) {
    guard !collapsed, layoutMode != .detail else { return }
    let row = firstVisibleRow + offset
    if rows.indices.contains(row) { select(row, in: table) }
  }

  /// The hint for `row`: its shortcut while ⌘ is held, else its own.
  private func hint(_ row: Int) -> String {
    let offset = row - firstVisibleRow
    guard commandHeld, !menuOpen, (0..<9).contains(offset) else { return rows[row].hint }
    return "⌘\(offset + 1)"
  }

  /// Starts the hint delay when ⌘ alone goes down, hides the hints otherwise.
  private func modifiersChanged(_ flags: NSEvent.ModifierFlags) {
    if !flags.contains(.command) { chordUsed = false }
    guard flags.intersection(Self.chordFlags) == .command, !chordUsed else {
      cancelHintTimer()
      commandHeld = false
      return
    }
    guard !commandHeld, hintTimer == nil else { return }
    let timer = Timer(timeInterval: Self.hintDelay, repeats: false) { [weak self] _ in
      MainActor.assumeIsolated {
        self?.hintTimer = nil
        self?.commandHeld = true
      }
    }
    RunLoop.main.add(timer, forMode: .common)
    hintTimer = timer
  }

  private func cancelHintTimer() {
    hintTimer?.invalidate()
    hintTimer = nil
  }

  private func resetHints(chordUsed: Bool) {
    cancelHintTimer()
    self.chordUsed = chordUsed
    commandHeld = false
  }

  /// Redraws the hints of every loaded row, e.g. when ⌘ goes down or up.
  private func updateHints() {
    table.enumerateAvailableRowViews { view, row in
      guard rows.indices.contains(row), let cell = view.view(atColumn: 0) as? RowCell else {
        return
      }
      cell.setHint(hint(row))
    }
  }

  @objc private func listScrolled() {
    if commandHeld { updateHints() }
  }

  // MARK: - Action menu

  private func openMenu() {
    guard !collapsed else { return }
    let actions = onActions?(selectedIndex) ?? []
    guard !actions.isEmpty else { return }
    menuActions = actions
    menuField.stringValue = ""
    layoutMenu()
    filterMenu()
    menuBox.isHidden = false
    updateHints()
    fit()
    makeFirstResponder(menuField)
  }

  /// Hides the menu and puts the cursor back at the end of the query.
  private func closeMenu() {
    guard menuOpen else { return }
    menuBox.isHidden = true
    menuActions = []
    menuShown = []
    updateHints()
    fit()
    makeFirstResponder(field)
    field.currentEditor()?.selectedRange = NSRange(
      location: (field.stringValue as NSString).length, length: 0)
  }

  private func filterMenu() {
    menuShown = menuActions.filter { Fuzzy.score(menuField.stringValue, $0.title) != nil }
    menuTable.reloadData()
    if menuShown.isEmpty {
      menuTable.deselectAll(nil)
    } else {
      menuTable.selectRowIndexes([0], byExtendingSelection: false)
      menuTable.scrollRowToVisible(0)
    }
  }

  private func runMenu(_ index: Int) {
    guard menuShown.indices.contains(index) else { return }
    let action = menuShown[index]
    closeMenu()
    action.run()
  }

  private func menuCommand(_ selector: Selector) -> Bool {
    switch selector {
    case #selector(NSResponder.moveUp(_:)): step(menuTable, -1)
    case #selector(NSResponder.moveDown(_:)): step(menuTable, 1)
    case #selector(NSResponder.insertNewline(_:)): runMenu(menuTable.selectedRow)
    case #selector(NSResponder.cancelOperation(_:)): closeMenu()
    case #selector(NSResponder.insertTab(_:)): break
    default: return false
    }
    return true
  }

  @objc private func menuClicked() {
    if menuTable.clickedRow >= 0 { runMenu(menuTable.clickedRow) }
  }

  func windowDidResignKey(_ notification: Notification) {
    dismiss()
  }

  // MARK: - Table

  func numberOfRows(in tableView: NSTableView) -> Int {
    tableView === menuTable ? menuShown.count : rows.count
  }

  func tableView(_ tableView: NSTableView, rowViewForRow row: Int) -> NSTableRowView? {
    RowBackground()
  }

  func tableView(_ tableView: NSTableView, viewFor tableColumn: NSTableColumn?, row: Int) -> NSView?
  {
    let cell =
      tableView.makeView(withIdentifier: RowCell.id, owner: nil) as? RowCell ?? RowCell()
    if tableView === menuTable {
      let action = menuShown[row]
      let matches = Fuzzy.positions(menuField.stringValue, action.title)
      cell.show(
        PanelRow(title: action.title, hint: action.key, matches: matches), iconColumn: false)
    } else {
      var shown = rows[row]
      shown.hint = hint(row)
      cell.show(shown, iconColumn: showIcons && rowsHaveIcons)
    }
    return cell
  }

  func tableViewSelectionDidChange(_ notification: Notification) {
    guard notification.object as? NSTableView === table else { return }
    // A click on another row leaves the menu's item behind.
    closeMenu()
    onSelect?(selectedIndex)
  }
}

/// A row: title left, hint right, both monospace.
private final class RowCell: NSTableCellView {
  static let id = NSUserInterfaceItemIdentifier("RowCell")
  private let title = NSTextField(labelWithString: "")
  private let hint = NSTextField(labelWithString: "")
  private let icon = NSImageView()
  private var iconColumn = false

  init() {
    super.init(frame: .zero)
    identifier = Self.id
    title.font = Panel.font
    title.lineBreakMode = .byTruncatingTail
    title.cell?.truncatesLastVisibleLine = true
    hint.font = Panel.font
    hint.textColor = .tertiaryLabelColor
    hint.alignment = .right
    hint.lineBreakMode = .byTruncatingHead
    icon.imageScaling = .scaleProportionallyUpOrDown
    addSubview(icon)
    addSubview(title)
    addSubview(hint)
  }

  required init?(coder: NSCoder) { fatalError("unused") }

  func show(_ row: PanelRow, iconColumn: Bool) {
    self.iconColumn = iconColumn
    icon.image = iconColumn ? row.icon : nil
    icon.isHidden = !iconColumn
    title.attributedStringValue = Self.title(row)
    setHint(row.hint)
  }

  func setHint(_ text: String) {
    hint.stringValue = text
    needsLayout = true
  }

  private static let bold = NSFontManager.shared.convert(Panel.font, toHaveTrait: .boldFontMask)

  private static func title(_ row: PanelRow) -> NSAttributedString {
    let text = NSMutableAttributedString(
      string: row.title,
      attributes: [
        .font: Panel.font, .foregroundColor: row.dim ? NSColor.secondaryLabelColor : .labelColor,
      ])
    guard !row.matches.isEmpty else { return text }
    let matched = Set(row.matches)
    var offset = 0
    for (i, character) in row.title.enumerated() {
      let length = character.utf16.count
      if matched.contains(i) {
        text.addAttribute(.font, value: bold, range: NSRange(location: offset, length: length))
      }
      offset += length
    }
    return text
  }

  override func layout() {
    super.layout()
    hint.sizeToFit()
    let h = title.intrinsicContentSize.height
    let y = (bounds.height - h) / 2
    // A long hint, like a folder path, gives way to the title.
    let hintWidth = hint.stringValue.isEmpty ? 0 : min(hint.frame.width, bounds.width * 0.45)
    hint.frame = NSRect(x: bounds.width - hintWidth - 10, y: y, width: hintWidth, height: h)
    let iconSize: CGFloat = 18
    icon.frame = NSRect(
      x: 10, y: (bounds.height - iconSize) / 2, width: iconSize, height: iconSize)
    let x: CGFloat = iconColumn ? 10 + iconSize + 8 : 10
    title.frame = NSRect(x: x, y: y, width: bounds.width - hintWidth - x - 20, height: h)
  }
}

/// Selects the row under the pointer as it moves; scrolling under a still pointer does not.
private final class HoverTable: NSTableView {
  var onHover: ((Int) -> Void)?
  private var hoverArea: NSTrackingArea?

  override func updateTrackingAreas() {
    super.updateTrackingAreas()
    guard hoverArea == nil else { return }
    let area = NSTrackingArea(
      rect: .zero, options: [.mouseMoved, .activeAlways, .inVisibleRect], owner: self)
    addTrackingArea(area)
    hoverArea = area
  }

  override func mouseMoved(with event: NSEvent) {
    let index = row(at: convert(event.locationInWindow, from: nil))
    if index >= 0 { onHover?(index) }
  }
}

/// A quiet fill for the selected row instead of the accent-coloured highlight.
private final class RowBackground: NSTableRowView {
  override var interiorBackgroundStyle: NSView.BackgroundStyle { .normal }

  override func drawSelection(in dirtyRect: NSRect) {
    NSColor.labelColor.withAlphaComponent(0.1).setFill()
    NSBezierPath(roundedRect: bounds.insetBy(dx: 2, dy: 1), xRadius: 6, yRadius: 6).fill()
  }
}
