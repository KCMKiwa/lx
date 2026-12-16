using Microsoft.Win32;
using WinNotifications = Windows.UI.Notifications;
using WinXml = Windows.Data.Xml.Dom;

namespace Lx;

/// <summary>
/// lx's notifications: <c>UNUserNotificationCenter</c> on the Mac, Windows' toasts here. A scheduled
/// toast is held by Windows and shows when its time comes, even if lx quit. An app without a
/// package needs an AppUserModelID registered for its toasts, which <see cref="Register"/> does.
/// </summary>
internal static class Notifications
{
    /// <summary>lx's AppUserModelID: the Mac's bundle identifier.</summary>
    public const string AppId = "com.github.xrzks.lx";

    private static WinNotifications.ToastNotifier? notifier;

    /// <summary>
    /// Names lx's process and registers its AppUserModelID under the current user, so its toasts
    /// show as "lx". Call at startup, before any window shows.
    /// </summary>
    public static void Register()
    {
        try
        {
            var result = Win32.SetCurrentProcessExplicitAppUserModelID(AppId);
            if (result != 0) Log.Error($"notifications: can't set the app ID ({result:X8})");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Error($"notifications: {e.Message}");
        }
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppId}");
            if (key.GetValue("DisplayName") as string != "lx") key.SetValue("DisplayName", "lx");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Log.Error($"notifications: can't register lx ({e.Message})");
        }
    }

    private static WinNotifications.ToastNotifier Notifier() =>
        notifier ??= WinNotifications.ToastNotificationManager.CreateToastNotifier(AppId);

    /// <summary>
    /// Schedules the toast <paramref name="xml"/> for <paramref name="at"/>, tagged <paramref name="id"/>
    /// (at most 16 characters). Returns why it could not, or null.
    /// </summary>
    public static string? Schedule(string id, string xml, DateTimeOffset at)
    {
        try
        {
            var toasts = Notifier();
            if (Setting(toasts) is { } off) return off;
            var document = new WinXml.XmlDocument();
            document.LoadXml(xml);
            var toast = new WinNotifications.ScheduledToastNotification(document, at) { Id = id, Tag = id, Group = "timers" };
            toasts.AddToSchedule(toast);
            return null;
        }
        catch (Exception e)
        {
            Log.Error($"notifications: {e}");
            return $"can't start the timer: {e.Message}";
        }
    }

    /// <summary>Takes back the scheduled toast tagged <paramref name="id"/>.</summary>
    public static void Unschedule(string id)
    {
        try
        {
            var toasts = Notifier();
            foreach (var toast in toasts.GetScheduledToastNotifications())
            {
                if (toast.Id == id || toast.Tag == id) toasts.RemoveFromSchedule(toast);
            }
        }
        catch (Exception e)
        {
            Log.Error($"notifications: can't cancel {id}: {e.Message}");
        }
    }

    /// <summary>What to do when notifications for lx are off; null when they are on or Windows won't say.</summary>
    private static string? Setting(WinNotifications.ToastNotifier toasts)
    {
        try
        {
            return toasts.Setting switch
            {
                WinNotifications.NotificationSetting.Enabled => null,
                WinNotifications.NotificationSetting.DisabledByGroupPolicy => "notifications are turned off by your organisation",
                _ => "allow notifications for lx in Settings → System → Notifications",
            };
        }
        catch (Exception e)
        {
            // An app ID Windows does not know yet has no setting: it is on.
            Log.Info($"notifications: no setting for lx ({e.Message})");
            return null;
        }
    }
}
