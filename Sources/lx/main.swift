import AppKit
import LxCore
import ServiceManagement
import os

let log = Logger(subsystem: "com.github.xrzks.lx", category: "lx")

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
  private let hotkeys = HotkeyCenter()
  private let watcher = ClipboardWatcher()
  private var launcher: LauncherController!
  private var clipboard: ClipboardCommand!
  private var store: ClipboardStore!
  private var configURL = Config.defaultURL()
  private var configStamp: Date?
  private var configTimer: Timer?
  private var settings: SettingsCommand!
  private var initConfig: InitConfigCommand!
  private let timers = Timers()
  private var timerMenu: TimerMenu!
  private let keepAwake = KeepAwake()
  private var ai: AICommand!
  /// A hotkey is being recorded in settings, so lx's own hotkeys stay unregistered.
  private var recording = false

  func applicationDidFinishLaunching(_ notification: Notification) {
    NSApp.mainMenu = Self.editMenu()
    do {
      let support = try FileManager.default.url(
        for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true
      ).appendingPathComponent("lx")
      try FileManager.default.createDirectory(at: support, withIntermediateDirectories: true)
      let db = try Database(path: support.appendingPathComponent("lx.db").path)
      store = try ClipboardStore(db: db, imageDir: support.appendingPathComponent("images"))
      settings = SettingsCommand(url: configURL)
      clipboard = ClipboardCommand(
        store: store, watcher: watcher, enable: settings.enableClipboardHistory)
      initConfig = InitConfigCommand(url: configURL)
      let timerCommand = TimerCommand(timers: timers)
      let ai = AICommand()
      timerMenu = TimerMenu(timers: timers)
      launcher = LauncherController(
        frecency: try Frecency(db: db), history: try QueryHistory(db: db),
        commands: builtInCommands(
          clipboard: clipboard,
          emoji: EmojiCommand(history: try QueryHistory(db: db, table: "emoji", limit: 50)),
          settings: settings, initConfig: initConfig, timer: timerCommand,
          keepAwake: KeepAwakeCommand(awake: keepAwake), ai: ai))
      timerMenu.onTick = { [weak self] in self?.launcher.refresh(timerCommand) }
      ai.onChange = { [weak self] in self?.launcher.refresh(ai) }
      ai.columns = { [weak self] in self?.launcher.panel.detailColumns ?? .max }
      self.ai = ai
    } catch {
      log.error("startup failed: \(String(describing: error), privacy: .public)")
      NSApp.terminate(nil)
      return
    }
    watcher.onClip = { [weak self] clip in
      guard let self else { return }
      do {
        try self.store.add(clip)
        self.launcher.refresh(self.clipboard)
      } catch {
        log.error("storing clip failed: \(String(describing: error), privacy: .public)")
      }
    }
    watcher.imageDir = store.imageDir

    settings.launcher = launcher
    settings.onSave = { [weak self] in self?.applyConfig() }
    initConfig.onSave = { [weak self] in self?.applyConfig() }
    launcher.onRecording = { [weak self] recording in
      guard let self else { return }
      self.recording = recording
      if recording { self.hotkeys.unregisterAll() } else { self.applyConfig() }
    }

    ai.onAvailable = { [weak self] in self?.applyConfig() }
    ai.check()
    applyConfig()
    launcher.forgetMissing()
    // Timers outlast lx, so one started before a restart still counts down.
    Task { await timers.reload() }
    keepAwake.start()
    let timer = Timer(timeInterval: 2, repeats: true) { [weak self] _ in self?.checkConfig() }
    RunLoop.main.add(timer, forMode: .common)
    configTimer = timer
  }

  /// Reloads the config when its modification date changes.
  private func checkConfig() {
    let stamp =
      (try? FileManager.default.attributesOfItem(atPath: configURL.path))?[.modificationDate]
      as? Date
    if stamp != configStamp { applyConfig() }
  }

  private func applyConfig() {
    configStamp =
      (try? FileManager.default.attributesOfItem(atPath: configURL.path))?[.modificationDate]
      as? Date
    var problems: [String] = []
    let config: Config
    do {
      config = try Config.load(from: configURL)
    } catch {
      problems.append(String(describing: error))
      config = Config()
    }

    launcher.icons = config.icons
    launcher.quicklinks = config.quicklinks.map(QuicklinkCommand.init)
    launcher.searchURL = config.searchURL
    launcher.aliases = config.aliases
    for alias in config.aliases where !launcher.canRun(alias.target, aliased: false) {
      problems.append("alias \(alias.keyword): no app or command named \(alias.target)")
    }
    watcher.isEnabled = config.clipboardHistory
    launcher.refresh(clipboard)

    setLaunchAtLogin(config.launchAtLogin)
    guard !recording else { return }
    hotkeys.unregisterAll()
    var bindings: [(String, String, () -> Void)] = [
      (
        "launcher_hotkey", config.launcherHotkey,
        { [weak self] in
          // DEEPSEEK_API_KEY may have been set since lx started.
          self?.ai.check()
          self?.launcher.toggle()
        }
      )
    ]
    for binding in config.hotkeys {
      let target = binding.target
      // Registered anyway: an app installed later works without touching the config.
      if !launcher.canRun(target) {
        problems.append("hotkey \(binding.keys): no app or command named \(target)")
      }
      bindings.append(
        (
          "hotkey", binding.keys,
          { [weak self] in
            if self?.launcher.run(target) == false {
              log.error("hotkey: no app or command named \(target, privacy: .public)")
            }
          }
        ))
    }
    var used: [Hotkey: String] = [:]
    for (name, text, action) in bindings {
      do {
        let hotkey = try Hotkey.parse(text)
        if let other = used[hotkey] {
          problems.append("\(name) \(text) is already lx's \(other)")
        } else if !hotkeys.register(hotkey, action: action) {
          problems.append("\(name) \(text) is taken by another app")
        } else {
          used[hotkey] = name
        }
      } catch {
        problems.append("\(name): \(error)")
      }
    }
    var panelHotkeys: [Hotkey: String] = [:]
    for binding in config.panelHotkeys {
      if !launcher.canRun(binding.target) {
        problems.append("panel hotkey \(binding.keys): no app or command named \(binding.target)")
      }
      guard let hotkey = try? Hotkey.parse(binding.keys) else { continue }
      if let other = used[hotkey] {
        problems.append("panel hotkey \(binding.keys) is already lx's \(other)")
      } else {
        panelHotkeys[hotkey] = binding.target
      }
    }
    launcher.panelHotkeys = panelHotkeys
    launcher.notice = problems.isEmpty ? nil : problems.joined(separator: "; ")
    for problem in problems { log.error("\(problem, privacy: .public)") }
  }

  private func setLaunchAtLogin(_ enabled: Bool) {
    guard Bundle.main.bundleIdentifier != nil else { return }
    let service = SMAppService.mainApp
    do {
      if enabled && service.status != .enabled {
        try service.register()
      } else if !enabled && service.status == .enabled {
        try service.unregister()
      }
    } catch {
      log.error("launch at login: \(String(describing: error), privacy: .public)")
    }
  }

  /// Without a main menu, ⌘C/⌘V/⌘A do nothing in text fields.
  private static func editMenu() -> NSMenu {
    let edit = NSMenu(title: "Edit")
    edit.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
    edit.addItem(withTitle: "Redo", action: Selector(("redo:")), keyEquivalent: "Z")
    edit.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
    edit.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
    edit.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
    edit.addItem(
      withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
    let item = NSMenuItem()
    item.submenu = edit
    let main = NSMenu()
    main.addItem(item)
    return main
  }
}

MainActor.assumeIsolated {
  let app = NSApplication.shared
  let delegate = AppDelegate()
  app.delegate = delegate
  app.setActivationPolicy(.accessory)
  app.run()
}
