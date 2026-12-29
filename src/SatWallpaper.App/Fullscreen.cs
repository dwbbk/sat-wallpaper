using System.Runtime.InteropServices;

namespace SatWallpaper.App;

/// <summary>Whether a full-screen game, video or presentation is running (the same check Windows uses for "do not disturb").</summary>
static class Fullscreen
{
    enum QueryUserNotificationState { NotPresent = 1, Busy = 2, RunningD3DFullScreen = 3, PresentationMode = 4, AcceptsNotifications = 5, QuietTime = 6, App = 7 }

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out QueryUserNotificationState state);

    public static bool IsBusy()
    {
        try
        {
            return SHQueryUserNotificationState(out var s) == 0 &&
                   s is QueryUserNotificationState.Busy or QueryUserNotificationState.RunningD3DFullScreen or QueryUserNotificationState.PresentationMode;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
}
