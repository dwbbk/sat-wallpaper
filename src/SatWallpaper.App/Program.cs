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
            Legacy.Disable();
            Application.Run(new TrayApp());
        }
        catch (Exception e)
        {
            Log.Write("startup failed: " + e);
            MessageBox.Show("Satellite Wallpaper could not start:\n\n" + e.Message + "\n\nDetails are in " + Paths.LogFile,
                "Satellite Wallpaper", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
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
    /// <summary>Pictures, history and serial of this version, apart from v1's files so its clean-ups can't touch them.</summary>
    public static string WorkDir => Path.Combine(AppDir, "v2");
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
