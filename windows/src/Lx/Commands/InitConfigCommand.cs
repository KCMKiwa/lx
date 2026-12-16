using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>init config</c>: writes a starter <c>config.toml</c> with the clipboard and settings hotkeys
/// and every other option commented out, then opens it. lx never writes the file on its own.
/// </summary>
public sealed class InitConfigCommand : Command
{
    private readonly string path;

    public InitConfigCommand(string path)
    {
        this.path = path;
    }

    public override string Id => "init-config";
    public override string Name => "init config";
    public override ImageSource? Icon => Lx.Icon.Symbol("doc.badge.plus");

    /// <summary>After writing, to apply the file at once instead of on the next file check.</summary>
    public System.Action OnSave { get; set; } = () => { };

    public override Action Run(string argument)
    {
        if (File.Exists(path)) return new Action.Show($"{path} already exists; open it from lx settings");
        try
        {
            new ConfigFile(ConfigFile.Starter).Save(path);
        }
        catch (Exception e)
        {
            return new Action.Show($"could not write {path}: {e.Message}");
        }
        OnSave();
        return SettingsCommand.Open(path);
    }
}
