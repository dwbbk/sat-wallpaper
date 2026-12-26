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
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write("UI error: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("fatal: " + e.ExceptionObject);
        try
        {
            Paths.UnpackData();
            StopLegacyScripts();
            Application.Run(new TrayApp());
        }
        catch (Exception e)
        {
            Log.Write("startup failed: " + e);
            MessageBox.Show("Satellite Wallpaper could not start:\n\n" + e.Message + "\n\nDetails are in " + Paths.LogFile,
                "Satellite Wallpaper", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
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
    public static string Presets => Path.Combine(AppDir, "presets.json");
    public static string State => Path.Combine(AppDir, "state.txt");
    public static string LogFile => Path.Combine(AppDir, "log.txt");

    public static string DataDir => Path.Combine(AppDir, "data-v2");
    public static string Version => Application.ProductVersion is { } v && v.Contains('+') && v.Length > v.IndexOf('+') + 8
        ? v[..(v.IndexOf('+') + 8)] : Application.ProductVersion;

    /// <summary>Unpacks the bundled place data once per build.</summary>
    public static void UnpackData()
    {
        var stamp = Path.Combine(DataDir, ".build");
        if (File.Exists(stamp) && File.ReadAllText(stamp) == Application.ProductVersion) return;
        Directory.CreateDirectory(DataDir);
        var asm = typeof(Paths).Assembly;
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("data/")))
        {
            using var src = asm.GetManifestResourceStream(name)!;
            using var dst = File.Create(Path.Combine(DataDir, name["data/".Length..]));
            src.CopyTo(dst);
        }
        File.WriteAllText(stamp, Application.ProductVersion);
    }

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
