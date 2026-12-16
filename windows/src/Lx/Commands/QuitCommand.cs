using System.Windows.Media;

namespace Lx;

/// <summary><c>quit lx</c>: quits lx.</summary>
public sealed class QuitCommand : Command
{
    public override string Id => "quit";
    public override string Name => "quit lx";
    public override ImageSource? Icon => Lx.Icon.Symbol("power");

    public override Action Run(string argument)
    {
        // After the panel has gone, like NSApp.terminate's delay to the end of the event.
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() => App.Quit());
        return new Action.Close();
    }
}
