using System.Diagnostics;
using System.Management;

namespace SatWallpaper.App;

/// <summary>
/// Version 1 ran as hidden PowerShell scripts started from a Startup-folder shortcut (launcher.vbs).
/// If it is still installed it starts again after every sign-in, rotates wallpapers on its own
/// schedule, rewrites config.json and deletes picture files, so this app must switch it off for good.
/// </summary>
static class Legacy
{
    static readonly string[] Scripts = ["rotator.ps1", "hotkeys.ps1", "panel.ps1", "launcher.vbs", "updater.ps1", "boot.ps1"];

    /// <summary>Moves v1's autostart shortcut aside (restorable) and stops its scripts.</summary>
    public static void Disable()
    {
        DisableAutostart();
        StopScripts();
    }

    static void DisableAutostart()
    {
        try
        {
            var startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (!Directory.Exists(startup)) return;
            var aside = Path.Combine(Paths.AppDir, "legacy-v1-disabled");
            foreach (var lnk in Directory.EnumerateFiles(startup, "*.lnk"))
            {
                var name = Path.GetFileName(lnk);
                // the v1 installer's shortcut is "Satellite Wallpaper Autostart.lnk" and points at launcher.vbs
                var bytes = File.ReadAllBytes(lnk);
                var text = System.Text.Encoding.Unicode.GetString(bytes) + System.Text.Encoding.Latin1.GetString(bytes);
                if (!name.StartsWith("Satellite Wallpaper", StringComparison.OrdinalIgnoreCase) && !text.Contains("launcher.vbs", StringComparison.OrdinalIgnoreCase)) continue;
                if (!text.Contains("SatWallpaper", StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(aside);
                File.Move(lnk, Path.Combine(aside, name), overwrite: true);
                Log.Write($"moved the old version's autostart shortcut \"{name}\" to {aside}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("legacy autostart check failed: " + e.Message); }
    }

    /// <summary>Stops any v1 script that is running. Cheap enough to repeat every minute.</summary>
    public static int StopScripts()
    {
        var stopped = 0;
        try
        {
            using var q = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='powershell.exe' OR Name='wscript.exe'");
            foreach (ManagementObject p in q.Get())
            {
                var cmd = p["CommandLine"] as string ?? "";
                if (!cmd.Contains("SatWallpaper", StringComparison.OrdinalIgnoreCase) || !Scripts.Any(s => cmd.Contains(s, StringComparison.OrdinalIgnoreCase))) continue;
                try { Process.GetProcessById(Convert.ToInt32(p["ProcessId"])).Kill(entireProcessTree: true); stopped++; Log.Write("stopped old version script " + p["ProcessId"]); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        catch (ManagementException e) { Log.Write("legacy check failed: " + e.Message); }
        return stopped;
    }
}
