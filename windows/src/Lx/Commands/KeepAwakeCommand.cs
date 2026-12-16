using System.Windows.Media;

namespace Lx;

/// <summary>
/// <c>keep awake</c>: toggles keeping the PC awake, even with the lid closed (<see cref="KeepAwake"/>).
/// A toast says which way it went; the tray shows a cup while it is on.
/// </summary>
public sealed class KeepAwakeCommand : Command
{
    private readonly KeepAwake awake;

    internal KeepAwakeCommand(KeepAwake awake)
    {
        this.awake = awake;
    }

    public override string Id => "keep-awake";
    public override string Name => "keep awake";
    public override ImageSource? Icon => Lx.Icon.Symbol("cup.and.heat.waves");

    public override Action Run(string argument)
    {
        var keeper = awake;
        return new Action.Background(async () =>
        {
            keeper.Reload();
            var on = !keeper.On;
            if (await keeper.Set(on) is { } problem) return new Action.Show(problem);
            return new Action.Toast(on ? "keeping awake" : "sleep allowed");
        });
    }
}
