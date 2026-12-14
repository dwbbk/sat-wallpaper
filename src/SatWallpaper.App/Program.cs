using System.Diagnostics;
using System.Management;

namespace SatWallpaper.App;

static class Program
{
    const string MutexName = @"Local\SatWallpaper.App";
    public const string ShowEventName = @"Local\SatWallpaper.App.ShowMenu";

    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out var first);
        if (!first)
        {
            // already running: ask the running instance to show its menu, then leave
            try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch (WaitHandleCannotBeOpenedException) { }
            return;
        }
        Paths.Init();
        StopLegacyScripts();
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }

    /// <summary>
    /// v1 ran as hidden PowerShell scripts; if they are still running they would fight over
    /// the wallpaper. Stop them once at startup (they are not started again by this app).
    /// </summary>
    static void StopLegacyScripts()
    {
        try
        {
            using var q = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='powershell.exe'");
            foreach (ManagementObject p in q.Get())
            {
                var cmd = p["CommandLine"] as string ?? "";
                if (cmd.Contains("SatWallpaper", StringComparison.OrdinalIgnoreCase) &&
                    (cmd.Contains("rotator.ps1", StringComparison.OrdinalIgnoreCase) || cmd.Contains("hotkeys.ps1", StringComparison.OrdinalIgnoreCase)))
                {
                    try { Process.GetProcessById(Convert.ToInt32(p["ProcessId"])).Kill(); Log.Write("stopped legacy script " + p["ProcessId"]); }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
                }
            }
        }
        catch (ManagementException e) { Log.Write("legacy check failed: " + e.Message); }
    }
}

static class Paths
{
    /// <summary>Same folder as v1, so settings, state and history carry over.</summary>
    public static string AppDir { get; private set; } = "";
    public static string Config => Path.Combine(AppDir, "config.json");
    public static string State => Path.Combine(AppDir, "state.txt");
    public static string LogFile => Path.Combine(AppDir, "log.txt");

    public static void Init()
    {
        AppDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SatWallpaper");
        Directory.CreateDirectory(AppDir);
    }
}

static class Log
{
    static readonly object Gate = new();
    public static void Write(string m)
    {
        lock (Gate)
        {
            try
            {
                var f = new FileInfo(Paths.LogFile);
                if (f.Exists && f.Length > 200 * 1024) File.Move(f.FullName, f.FullName + ".old", true);
                File.AppendAllText(Paths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {m}{Environment.NewLine}");
            }
            catch (IOException) { }
        }
    }
}
