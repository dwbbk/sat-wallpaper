using System.Text.Json;
using SatWallpaper.Core.Config;
using SatWallpaper.Core.Imagery;
using SatWallpaper.Core.Info;
using SatWallpaper.Core.Places;
using SatWallpaper.Core.Rendering;
using SkiaSharp;

namespace SatWallpaper.Core.Engine;

public interface IWallpaperSink
{
    /// <summary>Screen size in physical pixels and the work area (screen minus taskbar).</summary>
    (int Width, int Height, SKRectI WorkArea) Screen { get; }
    void SetWallpaper(string path);
}

/// <param name="Photo">the raw satellite image, used by the settings window for live previews</param>
public sealed record Shown(Target Target, string File, PlaceFacts Facts, DateTime At, int Serial, byte[] Photo, string Source);

public sealed record HistoryItem(long Ts, string Time, string Caption, string Name, string Region, double Lat, double Lon, double Zoom, string Theme);

/// <summary>
/// The rotation loop. Runs inside the app's single process: the next image is prepared on a
/// background task while the current one is shown, and commands (next, reload, pause) wake the
/// loop immediately instead of being polled from files.
/// </summary>
public sealed class RotatorEngine : IDisposable
{
    readonly Func<AppConfig> _config;
    readonly PlacePicker _picker;
    readonly PlaceInfoBuilder _info;
    readonly IImagerySource _imagery;
    readonly IWallpaperSink _sink;
    readonly string _dir;
    readonly Action<string> _log;
    readonly SemaphoreSlim _wake = new(0);
    readonly object _lock = new();
    readonly List<HistoryItem> _history = [];
    volatile bool _skip, _reload;
    int _serial;

    public event Action<Shown>? WallpaperChanged;
    public event Action<string>? StatusChanged;
    public Shown? Current { get; private set; }
    public bool Enabled { get; private set; } = true;
    public IReadOnlyList<HistoryItem> History { get { lock (_lock) return _history.ToList(); } }

    public RotatorEngine(Func<AppConfig> config, PlacePicker picker, PlaceInfoBuilder info, IImagerySource imagery,
        IWallpaperSink sink, string workDir, Action<string>? log = null)
    {
        _config = config; _picker = picker; _info = info; _imagery = imagery; _sink = sink; _dir = workDir;
        _log = log ?? (_ => { });
        Directory.CreateDirectory(_dir);
        _serial = ReadSerial();
        LoadHistory();
    }

    public void Next() { _skip = true; _wake.Release(); }
    public void ConfigChanged() { _reload = true; _wake.Release(); }
    public void SetEnabled(bool on) { Enabled = on; _wake.Release(); }

    sealed record Prepared(Target Target, string File, PlaceFacts Facts, string Key, int Serial, byte[] Photo, string Source);

    public async Task RunAsync(CancellationToken ct)
    {
        Task<Prepared?>? prefetch = null;
        CancellationTokenSource? prefetchCts = null;
        DateTime shownAt = DateTime.MinValue;
        var forced = true;
        foreach (var f in Directory.EnumerateFiles(_dir, "pf_*")) TryDelete(f);

        while (!ct.IsCancellationRequested)
        {
            if (!Enabled)
            {
                Discard(prefetch, prefetchCts); prefetch = null;
                StatusChanged?.Invoke(Strings.Get(_config().Lang, "off"));
                await _wake.WaitAsync(ct);
                forced = true;
                continue;
            }
            var cfg = _config();
            var key = PrepKey(cfg);
            Prepared? next = null;
            if (!forced && prefetch != null)
            {
                try { next = await prefetch; } catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) { _log("prefetch error: " + e.Message); }
                if (next != null && next.Key != key) { TryDelete(next.File); next = null; }
            }
            else Discard(prefetch, prefetchCts);
            prefetch = null;

            if (next == null)
            {
                StatusChanged?.Invoke(Strings.Get(cfg.Lang, "loading"));
                for (var i = 0; i < 3 && next == null && !ct.IsCancellationRequested; i++)
                {
                    try { next = await PrepareAsync(cfg, key, ct); }
                    catch (Exception e) when (e is not OperationCanceledException) { _log("prepare error: " + e); }
                }
            }
            if (next != null && Enabled)
            {
                Show(next, cfg);
                shownAt = DateTime.UtcNow;
                prefetchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var pc = prefetchCts.Token; var pcfg = cfg; var pkey = key;
                prefetch = Task.Run(() => PrepareAsync(pcfg, pkey, pc), pc);
            }
            else if (next != null) TryDelete(next.File);
            else
            {
                _log("no image this round (offline?), retrying in 30 s");
                shownAt = DateTime.UtcNow - TimeSpan.FromSeconds(Math.Max(0, cfg.Interval - 30));
            }

            // wait for the interval, a command, or the next minute when the interval is long
            forced = false; _skip = false; _reload = false;
            while (!ct.IsCancellationRequested)
            {
                var left = shownAt + TimeSpan.FromSeconds(cfg.Interval) - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) break;
                await _wake.WaitAsync(left, ct);
                if (_skip || _reload || !Enabled) { forced = true; break; }
            }
            while (_wake.CurrentCount > 0) _wake.Wait(0);
        }
        Discard(prefetch, prefetchCts);
    }

    /// <summary>Cancels a background preparation and removes its file if it finished anyway.</summary>
    static void Discard(Task<Prepared?>? task, CancellationTokenSource? cts)
    {
        cts?.Cancel();
        task?.ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } p) TryDelete(p.File); }, TaskScheduler.Default);
    }

    async Task<Prepared?> PrepareAsync(AppConfig cfg, string key, CancellationToken ct)
    {
        var t = await _picker.PickAsync(cfg, ct);
        if (t == null) { _log("no target found"); return null; }
        var (w, h, work) = _sink.Screen;
        var night = cfg.Night.Enabled && AppConfig.IsInWindow(DateTime.Now.TimeOfDay, cfg.Night.Start, cfg.Night.End);
        var bm = night && cfg.Night.Mode == "blackmarble";
        var img = await _imagery.GetAsync(t.Lat, t.Lon, t.ZoomKm, w, h, bm, ct);
        if (img == null) return null;
        var style = CardStyles.Get(cfg.Caption.Style);
        // the Simple style shows only the name, so skip the lookups for numbers and facts
        var facts = style.Simple ? new PlaceFacts([], null, "", "", "") : await _info.BuildAsync(t, cfg, ct);
        using var photo = SKBitmap.Decode(img.Bytes);
        if (photo == null) { _log("could not decode imagery"); return null; }
        var serial = Interlocked.Increment(ref _serial);
        using var bmp = OverlayRenderer.Render(photo, t, facts, new RenderOptions
        {
            Width = w, Height = h, WorkArea = work, Corner = cfg.Caption.Corner, Size = cfg.Caption.Size, Opacity = cfg.Caption.Opacity,
            Globe = cfg.Minimap, NightDim = night && !img.Source.Contains("Black Marble"), Lang = cfg.Lang, Source = img.Source, Serial = serial,
            Style = style,
        });
        // PNG, not JPEG: Windows re-compresses JPEG wallpapers, which blurs the text and gradients
        var file = Path.Combine(_dir, $"pf_{DateTime.UtcNow:yyyyMMddHHmmssfff}.png");
        await File.WriteAllBytesAsync(file, OverlayRenderer.EncodePng(bmp), ct);
        return new Prepared(t with { ZoomKm = img.WidthKm }, file, facts, key, serial, img.Bytes, img.Source);
    }

    void Show(Prepared p, AppConfig cfg)
    {
        var file = Path.Combine(_dir, $"wp_{DateTime.UtcNow:yyyyMMddHHmmssfff}.png");
        File.Move(p.File, file, overwrite: true);
        _sink.SetWallpaper(file);
        foreach (var old in Directory.EnumerateFiles(_dir, "wp_*.png").OrderDescending().Skip(2)) TryDelete(old);
        var shown = new Shown(p.Target, file, p.Facts, DateTime.Now, p.Serial, p.Photo, p.Source);
        Current = shown;
        WriteSerial();
        AddHistory(p.Target, cfg.History);
        _log($"OK [{p.Target.Theme}] {p.Target.Caption} | {OverlayRenderer.Coord(p.Target.Lat, p.Target.Lon)} | {p.Target.ZoomKm:F1} km{(p.Target.Note.Length > 0 ? " | " + p.Target.Note : "")}");
        StatusChanged?.Invoke(p.Target.Caption);
        WallpaperChanged?.Invoke(shown);
    }

    /// <summary>Anything that changes what a prepared image looks like invalidates it.</summary>
    string PrepKey(AppConfig cfg)
    {
        var night = cfg.Night.Enabled && AppConfig.IsInWindow(DateTime.Now.TimeOfDay, cfg.Night.Start, cfg.Night.End);
        var json = cfg.ToJson();
        var i = json.IndexOf("\"saved\"", StringComparison.Ordinal);
        if (i > 0) json = json[..i];
        var (w, h, _) = _sink.Screen;
        return $"{json}|{night}|{w}x{h}";
    }

    string HistoryFile => Path.Combine(_dir, "history.json");

    void AddHistory(Target t, bool persist)
    {
        lock (_lock)
        {
            _history.Insert(0, new HistoryItem(DateTimeOffset.Now.ToUnixTimeSeconds(), DateTime.Now.ToString("HH:mm:ss"), t.Caption, t.Name, t.Region,
                Math.Round(t.Lat, 5), Math.Round(t.Lon, 5), Math.Round(t.ZoomKm, 1), t.Theme));
            if (_history.Count > 100) _history.RemoveRange(100, _history.Count - 100);
            try
            {
                if (persist) File.WriteAllText(HistoryFile, JsonSerializer.Serialize(_history, JsonOpts));
                else if (File.Exists(HistoryFile)) File.Delete(HistoryFile);
            }
            catch (IOException e) { _log("history error: " + e.Message); }
        }
    }

    void LoadHistory()
    {
        try
        {
            if (File.Exists(HistoryFile) && JsonSerializer.Deserialize<List<HistoryItem>>(File.ReadAllText(HistoryFile), JsonOpts) is { } h)
                _history.AddRange(h.Where(x => x.Caption is not null).OrderByDescending(x => x.Ts).Take(100));
        }
        catch (Exception e) when (e is IOException or JsonException) { }
    }

    static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    int ReadSerial() { try { return int.Parse(File.ReadAllText(Path.Combine(_dir, "serial.txt")).Trim()); } catch (Exception) { return 0; } }
    void WriteSerial() { try { File.WriteAllText(Path.Combine(_dir, "serial.txt"), _serial.ToString()); } catch (IOException) { } }
    static void TryDelete(string f) { try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    public void Dispose() => _wake.Dispose();
}
