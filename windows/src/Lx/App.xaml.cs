using System.Windows;

namespace Lx;

/// <summary>The lx app. Placeholder until the panel, tray and hotkeys are built.</summary>
// Fully qualified: UseWindowsForms (for NotifyIcon) also brings System.Windows.Forms.Application.
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
    }
}
