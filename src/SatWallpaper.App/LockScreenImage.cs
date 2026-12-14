using Windows.Storage;
using Windows.System.UserProfile;

namespace SatWallpaper.App;

/// <summary>
/// Puts the current image on the Windows lock screen (WinRT LockScreen API, no admin needed).
/// Throttled, because the lock screen is only seen now and then and each call copies the file.
/// Windows Spotlight overrides this: the lock screen background must be set to "Picture".
/// </summary>
static class LockScreenImage
{
    static DateTime _last = DateTime.MinValue;
    static readonly SemaphoreSlim Gate = new(1, 1);
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(60);

    public static async Task SetAsync(string path, bool force = false)
    {
        if (!force && DateTime.UtcNow - _last < MinGap) return;
        if (!await Gate.WaitAsync(0)) return;
        try
        {
            // the API keeps a reference to the file, so hand it a stable copy
            var copy = Path.Combine(Paths.AppDir, "lockscreen" + Path.GetExtension(path));
            File.Copy(path, copy, overwrite: true);
            var file = await StorageFile.GetFileFromPathAsync(copy);
            await LockScreen.SetImageFileAsync(file);
            _last = DateTime.UtcNow;
            Log.Write("lock screen updated");
        }
        catch (Exception e)
        {
            Log.Write("lock screen error: " + e.Message);
        }
        finally { Gate.Release(); }
    }
}
