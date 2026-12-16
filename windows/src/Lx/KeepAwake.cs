using System.Windows.Threading;
using Lx.Core;

namespace Lx;

/// <summary>
/// Keeps the PC awake, the Windows counterpart of <c>pmset disablesleep</c>: while on, lx tells
/// Windows the system is needed (<c>SetThreadExecutionState</c>) and the power plan's lid-close
/// action is "do nothing", set with <c>powercfg</c>, which needs no administrator. The plan's own
/// values are kept in <c>keep-awake.json</c> with the on state, so turning it off puts them back
/// and a restarted lx takes up where it was (the Mac reads its flag back from <c>pmset</c>). A tray
/// cup shows while it is on; its menu turns it off.
/// </summary>
internal sealed class KeepAwake
{
    private static readonly string File = System.IO.Path.Combine(AppPaths.Support, "keep-awake.json");
    private static readonly string Powercfg = System.IO.Path.Combine(Environment.SystemDirectory, "powercfg.exe");

    /// <summary>The execution state belongs to a thread: lx's UI thread, which lives as long as lx.</summary>
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private StatusItem? item;

    public bool On { get; private set; }

    /// <summary>Takes up the saved state: on, it keeps the system awake and the lid setting again.</summary>
    public void Start()
    {
        Reload();
        if (!On) return;
        var state = Read();
        _ = Task.Run(async () =>
        {
            if (await SetLid(state.Scheme, 0, 0) is { } problem) Log.Error($"keep awake: {problem}");
        });
    }

    /// <summary>Reads the saved state and shows it.</summary>
    public void Reload()
    {
        On = Read().On;
        Hold(On);
        Render();
    }

    /// <summary>Returns why it failed, or null.</summary>
    public async Task<string?> Set(bool on)
    {
        var state = Read();
        if (on)
        {
            if (!state.On)
            {
                var scheme = LidSetting.Scheme((await ProcessRunner.Run([Powercfg, "/getactivescheme"], timeout: 5)).Stdout);
                if (scheme == null) return "keep awake can't find the power plan with powercfg";
                var query = await ProcessRunner.Run([Powercfg, .. LidSetting.QueryArguments(scheme)], timeout: 5);
                if (LidSetting.Parse(query.Stdout) is not var (ac, dc))
                {
                    Log.Error($"keep awake: {query.Stdout} {query.Stderr}");
                    return "keep awake can't read the lid close action with powercfg";
                }
                // Saved before it changes anything, so the plan's own values are never lost.
                state = new KeepAwakeState(true, scheme, ac, dc);
                if (Write(state) is { } error) return $"keep awake can't save its state: {error}";
            }
            if (await SetLid(state.Scheme, 0, 0) is { } problem)
            {
                await SetLid(state.Scheme, state.AC, state.DC);
                Write(KeepAwakeState.Off);
                Reload();
                return problem;
            }
        }
        else
        {
            if (state.On && state.Scheme.Length > 0 && await SetLid(state.Scheme, state.AC, state.DC) is { } problem)
            {
                return problem;
            }
            if (Write(KeepAwakeState.Off) is { } error) return $"keep awake can't save its state: {error}";
        }
        Reload();
        return null;
    }

    /// <summary>Sets the lid-close action of <paramref name="scheme"/> and applies it; why it failed, or null.</summary>
    private static async Task<string?> SetLid(string scheme, uint ac, uint dc)
    {
        foreach (var arguments in LidSetting.SetArguments(scheme, ac, dc))
        {
            var result = await ProcessRunner.Run([Powercfg, .. arguments], timeout: 5);
            if (result.Status == 0) continue;
            var error = SwiftText.TrimAll(result.Stderr.Length > 0 ? result.Stderr : result.Stdout);
            Log.Error($"keep awake: powercfg {string.Join(" ", arguments)}: {error}");
            return $"keep awake can't set the lid close action with powercfg: {(error.Length > 0 ? error : $"status {result.Status}")}";
        }
        return null;
    }

    /// <summary>Tells Windows the system is needed, or no longer.</summary>
    private void Hold(bool on)
    {
        var flags = Win32.ES_CONTINUOUS | (on ? Win32.ES_SYSTEM_REQUIRED : 0);
        if (dispatcher.CheckAccess()) Win32.SetThreadExecutionState(flags);
        else dispatcher.Invoke(() => Win32.SetThreadExecutionState(flags));
    }

    private void Render()
    {
        if (!dispatcher.CheckAccess())
        {
            dispatcher.Invoke(Render);
            return;
        }
        if (!On)
        {
            item?.Dispose();
            item = null;
            return;
        }
        if (item != null) return;
        item = new StatusItem("cup.and.heat.waves", "keeping awake")
        {
            Menu = () => [("turn off keep awake", TurnOff)],
        };
    }

    private void TurnOff()
    {
        _ = Off();

        async Task Off()
        {
            if (await Set(false) is { } problem) Log.Error(problem);
        }
    }

    private static KeepAwakeState Read()
    {
        try
        {
            return System.IO.File.Exists(File) ? KeepAwakeState.Decode(System.IO.File.ReadAllText(File)) : KeepAwakeState.Off;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return KeepAwakeState.Off;
        }
    }

    private static string? Write(KeepAwakeState state)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Support);
            System.IO.File.WriteAllText(File, state.Encode());
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"keep awake: {e.Message}");
            return e.Message;
        }
    }
}
