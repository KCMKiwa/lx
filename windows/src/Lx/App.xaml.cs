using System.Threading.Tasks;
using System.Windows;

namespace Lx;

/// <summary>
/// The lx app: no window, taskbar button or Alt+Tab entry until the hotkey opens the panel, like
/// the Mac's accessory app. One copy runs; starting lx.exe again opens its panel.
/// </summary>
// Fully qualified: UseWindowsForms (for NotifyIcon) also brings System.Windows.Forms.Application.
public partial class App : System.Windows.Application
{
    private const string InstanceName = @"Local\lx-single-instance";
    private const string OpenName = @"Local\lx-open";

    private Mutex? instance;
    private EventWaitHandle? openRequest;
    private RegisteredWaitHandle? openWait;
    private AppDelegate? appDelegate;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Made before the check, so a second start can signal a first one that is still starting.
        openRequest = new EventWaitHandle(false, EventResetMode.AutoReset, OpenName);
        instance = new Mutex(true, InstanceName, out var first);
        if (!first)
        {
            // Let the running lx take the foreground for its panel.
            Win32.AllowSetForegroundWindow(Win32.ASFW_ANY);
            openRequest.Set();
            instance.Dispose();
            instance = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error($"unhandled: {args.Exception}");
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Error($"unhandled: {args.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error($"unobserved: {args.Exception}");
            args.SetObserved();
        };

        // Before a timer can schedule its notification, which Windows shows under lx's name.
        Notifications.Register();
        appDelegate = new AppDelegate();
        if (!appDelegate.Start())
        {
            Shutdown(1);
            return;
        }
        var shown = appDelegate;
        openWait = ThreadPool.RegisterWaitForSingleObject(openRequest,
            (_, _) => Dispatcher.BeginInvoke(shown.ShowLauncher), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        openWait?.Unregister(null);
        appDelegate?.Dispose();
        openRequest?.Dispose();
        if (instance != null)
        {
            try
            {
                instance.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
            instance.Dispose();
        }
        base.OnExit(e);
    }

    /// <summary>Quits lx, for <c>quit lx</c>.</summary>
    public static void Quit()
    {
        if (Current is App app) app.appDelegate?.Dispose();
        Current.Shutdown();
    }
}
