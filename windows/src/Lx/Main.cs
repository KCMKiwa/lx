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
    private readonly string configPath = Config.DefaultPath();
    private Database? database;
    private LauncherController launcher = null!;
    private SettingsCommand settings = null!;
    private InitConfigCommand initConfig = null!;
    private DateTime? configStamp;
    private DispatcherTimer? configTimer;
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
            settings = new SettingsCommand(configPath);
            initConfig = new InitConfigCommand(configPath);
            // The commands still to come (clipboard, emoji, timer, keep awake, ai) are built here
            // too, with what they need, and passed to BuiltInCommands; see Commands/Command.cs.
            launcher = new LauncherController(
                new StartMenuApps(), new Frecency(database), new QueryHistory(database),
                BuiltIns.BuiltInCommands(settings, initConfig));
        }
        catch (Exception e)
        {
            Log.Error($"startup failed: {e}");
            return false;
        }

        settings.Launcher = launcher;
        settings.OnSave = ApplyConfig;
        initConfig.OnSave = ApplyConfig;
        launcher.OnRecording = recording =>
        {
            this.recording = recording;
            if (recording) hotkeys.UnregisterAll();
            else ApplyConfig();
        };

        ApplyConfig();
        launcher.ForgetMissing();
        configTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        configTimer.Tick += (_, _) => CheckConfig();
        configTimer.Start();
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
        configTimer?.Stop();
        hotkeys.Dispose();
        if (launcher != null) launcher.Panel.AllowClose = true;
        database?.Dispose();
    }

    /// <summary>Reloads the config when its modification date changes.</summary>
    private void CheckConfig()
    {
        if (Stamp() != configStamp) ApplyConfig();
    }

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
        // The clipboard worker turns its watcher on and off here (config.ClipboardHistory) and
        // refreshes the clipboard command, as main.swift does.

        SetLaunchAtLogin(config.LaunchAtLogin);
        if (recording) return;
        hotkeys.UnregisterAll();
        var bindings = new List<(string Name, string Text, System.Action Action)>
        {
            // main.swift also checks for DEEPSEEK_API_KEY here; that comes with the ai command.
            ("launcher_hotkey", config.LauncherHotkey, () => launcher.Toggle()),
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
