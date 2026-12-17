using System.Windows.Threading;
using Lx.Core;
using Microsoft.Win32;

namespace Lx;

/// <summary>
/// Builds lx and keeps it in step with <c>config.toml</c>: the launcher, its commands, the
/// global hotkeys and launch at login. <see cref="App"/> starts it; ports <c>main.swift</c>.
/// </summary>
internal sealed class AppDelegate : IDisposable
{
    private readonly HotkeyCenter hotkeys = new();
    private readonly ClipboardWatcher watcher = new();
    private readonly Timers timers = new();
    private readonly KeepAwake keepAwake = new();
    private readonly string configPath = Config.DefaultPath();
    private Database? database;
    private LauncherController launcher = null!;
    private SettingsCommand settings = null!;
    private InitConfigCommand initConfig = null!;
    private ClipboardCommand clipboard = null!;
    private ClipboardStore store = null!;
    private TimerMenu timerMenu = null!;
    private AICommand ai = null!;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private DateTime? configStamp;
    /// <summary><see cref="configStamp"/> as ticks, for the check on the thread pool.</summary>
    private long configTicks;
    private System.Threading.Timer? configTimer;
    /// <summary>A config check is running; a slow disk must not pile them up.</summary>
    private int checkingConfig;
    /// <summary>A hotkey is being recorded in settings, so lx's own hotkeys stay unregistered.</summary>
    private bool recording;
    private bool disposed;

    /// <summary>Starts lx; false when it cannot, e.g. its database would not open.</summary>
    public bool Start()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Support);
            database = new Database(System.IO.Path.Combine(AppPaths.Support, "lx.db"));
            store = new ClipboardStore(database, System.IO.Path.Combine(AppPaths.Support, "images"));
            settings = new SettingsCommand(configPath);
            clipboard = new ClipboardCommand(store, watcher, settings.EnableClipboardHistory);
            initConfig = new InitConfigCommand(configPath);
            var timerCommand = new TimerCommand(timers);
            var ai = new AICommand();
            timerMenu = new TimerMenu(timers);
            launcher = new LauncherController(
                new StartMenuApps(), new Frecency(database), new QueryHistory(database),
                BuiltIns.BuiltInCommands(
                    clipboard, new EmojiCommand(new QueryHistory(database, "emoji", 50)), settings, initConfig,
                    timerCommand, new KeepAwakeCommand(keepAwake), ai));
            timerMenu.OnTick = () => launcher.Refresh(timerCommand);
            ai.OnChange = () => launcher.Refresh(ai);
            ai.Columns = () => launcher.Panel.DetailColumns;
            this.ai = ai;
        }
        catch (Exception e)
        {
            Log.Error($"startup failed: {e}");
            return false;
        }

        watcher.OnClip = clip =>
        {
            try
            {
                store.Add(clip);
                launcher.Refresh(clipboard);
            }
            catch (Exception error) when (error is DatabaseError or IOException or UnauthorizedAccessException)
            {
                Log.Error($"storing clip failed: {error}");
            }
        };
        watcher.ImageDir = store.ImageDir;

        settings.Launcher = launcher;
        settings.OnSave = ApplyConfig;
        initConfig.OnSave = ApplyConfig;
        launcher.OnRecording = recording =>
        {
            this.recording = recording;
            if (recording) hotkeys.UnregisterAll();
            else ApplyConfig();
        };

        ai.OnAvailable = ApplyConfig;
        ai.Check();
        ApplyConfig();
        launcher.ForgetMissing();
        // Timers outlast lx, so one started before a restart still counts down.
        timers.Reload();
        keepAwake.Start();
        // Every 2 s on the thread pool: a slow disk then never holds up the hotkey.
        configTimer = new System.Threading.Timer(_ => CheckConfig(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        // Once lx has started and nothing else waits: what the first opening would do otherwise.
        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, launcher.Warm);
        return true;
    }

    /// <summary>A second start of lx.exe opens the panel, as the hotkey would.</summary>
    public void ShowLauncher()
    {
        if (!launcher.Panel.IsShown) launcher.Toggle();
    }

    /// <summary>Lets the panel close for good, before the app shuts down.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        configTimer?.Dispose();
        hotkeys.Dispose();
        watcher.Dispose();
        if (launcher != null)
        {
            launcher.WriteDeferred();
            launcher.Panel.AllowClose = true;
        }
        database?.Dispose();
    }

    /// <summary>On the thread pool: reloads the config, on the UI thread, when its modification date changes.</summary>
    private void CheckConfig()
    {
        if (Interlocked.Exchange(ref checkingConfig, 1) == 1) return;
        try
        {
            var stamp = Stamp();
            if (Ticks(stamp) == Volatile.Read(ref configTicks)) return;
            dispatcher.BeginInvoke(() =>
            {
                if (!disposed && stamp != configStamp) ApplyConfig();
            });
        }
        finally
        {
            Volatile.Write(ref checkingConfig, 0);
        }
    }

    private static long Ticks(DateTime? stamp) => stamp?.Ticks ?? -1;

    private DateTime? Stamp()
    {
        try
        {
            var info = new FileInfo(configPath);
            return info.Exists ? info.LastWriteTimeUtc : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ApplyConfig()
    {
        configStamp = Stamp();
        Volatile.Write(ref configTicks, Ticks(configStamp));
        var problems = new List<string>();
        Config config;
        try
        {
            config = Config.Load(configPath);
        }
        catch (ConfigError error)
        {
            problems.Add(error.ToString());
            config = new Config();
        }

        launcher.Icons = config.Icons;
        launcher.Quicklinks = config.Quicklinks.Select(link => (Command)new QuicklinkCommand(link)).ToList();
        launcher.SearchURL = config.SearchURL;
        launcher.Aliases = config.Aliases;
        foreach (var alias in config.Aliases.Where(a => !launcher.CanRun(a.Target, aliased: false)))
        {
            problems.Add($"alias {alias.Keyword}: no app or command named {alias.Target}");
        }
        watcher.IsEnabled = config.ClipboardHistory;
        launcher.Refresh(clipboard);

        SetLaunchAtLogin(config.LaunchAtLogin);
        if (recording) return;
        hotkeys.UnregisterAll();
        var bindings = new List<(string Name, string Text, System.Action Action)>
        {
            ("launcher_hotkey", config.LauncherHotkey, () =>
            {
                // DEEPSEEK_API_KEY may have been set since lx started; looked for without holding up the panel.
                ai.CheckSoon();
                launcher.Toggle();
            }),
        };
        foreach (var binding in config.Hotkeys)
        {
            var target = binding.Target;
            // Registered anyway: an app installed later works without touching the config.
            if (!launcher.CanRun(target)) problems.Add($"hotkey {binding.Keys}: no app or command named {target}");
            bindings.Add(("hotkey", binding.Keys, () =>
            {
                if (!launcher.Run(target)) Log.Error($"hotkey: no app or command named {target}");
            }));
        }
        var used = new Dictionary<Hotkey, string>();
        foreach (var (name, text, action) in bindings)
        {
            try
            {
                var hotkey = Hotkey.Parse(text);
                if (used.TryGetValue(hotkey, out var other)) problems.Add($"{name} {text} is already lx's {other}");
                else if (!hotkeys.Register(hotkey, action)) problems.Add($"{name} {text} is taken by another app");
                else used[hotkey] = name;
            }
            catch (HotkeyError error)
            {
                problems.Add($"{name}: {error}");
            }
        }
        var panelHotkeys = new Dictionary<Hotkey, string>();
        foreach (var binding in config.PanelHotkeys)
        {
            if (!launcher.CanRun(binding.Target))
            {
                problems.Add($"panel hotkey {binding.Keys}: no app or command named {binding.Target}");
            }
            Hotkey hotkey;
            try
            {
                hotkey = Hotkey.Parse(binding.Keys);
            }
            catch (HotkeyError)
            {
                continue;
            }
            if (used.TryGetValue(hotkey, out var other)) problems.Add($"panel hotkey {binding.Keys} is already lx's {other}");
            else panelHotkeys[hotkey] = binding.Target;
        }
        launcher.PanelHotkeys = panelHotkeys;
        launcher.Notice = problems.Count == 0 ? null : string.Join("; ", problems);
        foreach (var problem in problems) Log.Error(problem);
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>
    /// Starts lx at login through the current user's Run key, the Windows counterpart of
    /// <c>SMAppService.mainApp</c>.
    /// </summary>
    private static void SetLaunchAtLogin(bool enabled)
    {
        if (Environment.ProcessPath is not { } exe) return;
        var command = $"\"{exe}\"";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            var current = key.GetValue("lx") as string;
            if (enabled && current != command) key.SetValue("lx", command);
            else if (!enabled && current != null) key.DeleteValue("lx", throwOnMissingValue: false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Log.Error($"launch at login: {e.Message}");
        }
    }
}
