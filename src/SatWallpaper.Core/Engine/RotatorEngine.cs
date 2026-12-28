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
    readonly SemaphoreSlim _pickGate = new(1, 1);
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

    public void Next() { _back = false; _skip = true; _wake.Release(); }

    /// <summary>Goes back to the picture shown before this one (up to <see cref="KeepFiles"/> - 1 steps).</summary>
    public void Previous() { _back = true; _skip = true; _wake.Release(); }

    /// <summary>Keep the current picture until "next" or until this is turned off.</summary>
    public bool Held { get => _held; set { _held = value; _wake.Release(); } }

    /// <summary>When this returns true (a game or video is full screen), the picture is not changed.</summary>
    public Func<bool>? Busy { get; set; }

    const int KeepFiles = 6;
    readonly List<Shown> _shown = [];   // newest last, for "previous"
    int _backIndex = -1;
    volatile bool _back, _held;
    public void ConfigChanged() { _reload = true; _wake.Release(); }
    public void SetEnabled(bool on) { Enabled = on; _wake.Release(); }

    sealed record Prepared(Target Target, string File, PlaceFacts Facts, string Key, int Serial, byte[] Photo, string Source);

    /// <summary>
    /// How many pictures to prepare ahead. One picture takes anywhere from 3 to 30 s to fetch and draw
    /// (new district lookups and big imagery are the slow ones), so with short intervals a single
    /// prefetch often was not ready in time and some pictures stayed up much longer than others.
    /// </summary>
    public static int BufferDepth(int intervalSec) => intervalSec < 15 ? 3 : intervalSec < 60 ? 2 : 1;

    sealed record Pending(Task<Prepared?> Task, CancellationTokenSource Cts);

    public async Task RunAsync(CancellationToken ct)
    {
        var buffer = new List<Pending>();
        string? bufferKey = null;
        DateTime shownAt = DateTime.MinValue;
        foreach (var f in Directory.EnumerateFiles(_dir, "pf_*")) TryDelete(f);

        void DiscardAll() { foreach (var b in buffer) Discard(b.Task, b.Cts); buffer.Clear(); }
        void TopUp(AppConfig cfg, string key)
        {
            while (buffer.Count < BufferDepth(cfg.Interval))
            {
                var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var token = cts.Token;
                buffer.Add(new Pending(Task.Run(() => SafePrepareAsync(cfg, key, token), token), cts));
            }
        }

        while (!ct.IsCancellationRequested)
        {
            if (!Enabled)
            {
                DiscardAll();
                StatusChanged?.Invoke(Strings.Get(_config().Lang, "off"));
                await _wake.WaitAsync(ct);
                continue;
            }
            var cfg = _config();
            var key = PrepKey(cfg);
            if (key != bufferKey) { DiscardAll(); bufferKey = key; }   // settings changed: old pictures no longer match
            TopUp(cfg, key);

            // show whichever prepared picture is ready first
            Prepared? next = null;
            var failures = 0;
            if (!buffer.Any(b => b.Task.IsCompleted)) StatusChanged?.Invoke(Strings.Get(cfg.Lang, "loading"));
            while (next == null && !ct.IsCancellationRequested && failures < BufferDepth(cfg.Interval) + 2)
            {
                var done = await Task.WhenAny(buffer.Select(b => b.Task));
                var item = buffer.First(b => b.Task == done);
                buffer.Remove(item);
                item.Cts.Dispose();
                next = done.IsCompletedSuccessfully ? done.Result : null;
                if (next == null) failures++;
                TopUp(cfg, key);
            }
            ct.ThrowIfCancellationRequested();

            if (next != null && Enabled)
            {
                try
                {
                    Show(next, cfg);
                    shownAt = DateTime.UtcNow;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // e.g. the prepared file was removed by something else: skip it and take the next one
                    _log("could not show a prepared picture: " + e.Message);
                    TopUp(cfg, key);
                    continue;
                }
                TopUp(cfg, key);
            }
            else if (next != null) TryDelete(next.File);
            else
            {
                _log("no image this round (offline?), retrying in 30 s");
                DiscardAll();
                shownAt = DateTime.UtcNow - TimeSpan.FromSeconds(Math.Max(0, cfg.Interval - 30));
            }

            // wait for the interval or a command
            _skip = false; _reload = false;
            while (!ct.IsCancellationRequested)
            {
                var left = shownAt + TimeSpan.FromSeconds(cfg.Interval) - DateTime.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    // time is up, but hold the picture while it is pinned or a game/video is full screen
                    if (!_held && Busy?.Invoke() != true) break;
                    left = TimeSpan.FromSeconds(5);
                }
                await _wake.WaitAsync(left, ct);
                if (_skip && _back) { _skip = false; _back = false; ShowPrevious(); shownAt = DateTime.UtcNow; continue; }
                if (_skip || !Enabled) break;   // "next" uses a picture that is already prepared
                if (_reload)
                {
                    _reload = false;
                    var nc = _config();
                    if (PlaceKey(nc) != PlaceKey(cfg) || Current is not { } cur) break;   // different places: show a matching one now
                    try { Rerender(cur, nc); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log("redraw failed: " + e.Message); }
                    cfg = nc;   // the new interval applies to the picture on screen too
                    var nk = PrepKey(nc);
                    if (nk != bufferKey) { DiscardAll(); bufferKey = nk; TopUp(nc, nk); }
                }
            }
            while (_wake.CurrentCount > 0) _wake.Wait(0);
        }
        DiscardAll();
    }

    async Task<Prepared?> SafePrepareAsync(AppConfig cfg, string key, CancellationToken ct)
    {
        try { return await PrepareAsync(cfg, key, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
        catch (Exception e) { _log("prepare error: " + e.Message); return null; }
    }

    /// <summary>Cancels a background preparation and removes its file if it finished anyway.</summary>
    static void Discard(Task<Prepared?>? task, CancellationTokenSource? cts)
    {
        cts?.Cancel();
        task?.ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } p) TryDelete(p.File); cts?.Dispose(); }, TaskScheduler.Default);
    }

    async Task<Prepared?> PrepareAsync(AppConfig cfg, string key, CancellationToken ct)
    {
        Target? t;
        await _pickGate.WaitAsync(ct);   // the picker keeps a "recently shown" list and is not thread-safe
        try { t = await _picker.PickAsync(cfg, ct); }
        finally { _pickGate.Release(); }
        if (t == null) { _log("no target found"); return null; }
        var (w, h, work) = _sink.Screen;
        var night = cfg.Night.Enabled && AppConfig.IsInWindow(DateTime.Now.TimeOfDay, cfg.Night.Start, cfg.Night.End);
        var bm = night && cfg.Night.Mode == "blackmarble";
        var img = await _imagery.GetAsync(t.Lat, t.Lon, t.ZoomKm, w, h, bm, ct);
        if (img == null) return null;
        var style = CardStyles.Get(cfg.Caption.Style);
        // the Simple style shows only the name, so skip the lookups for numbers and facts
        var facts = style.Simple ? new PlaceFacts([], null, "", "", "") : await _info.BuildAsync(t, cfg, ct);
        var serial = Interlocked.Increment(ref _serial);
        var shownT = t with { ZoomKm = img.WidthKm };
        var png = RenderPng(img.Bytes, t, facts, cfg, img.Source, serial);
        if (png == null) { _log("could not decode imagery"); return null; }
        var file = Path.Combine(_dir, $"pf_{DateTime.UtcNow:yyyyMMddHHmmssfff}_{serial}.png");
        await File.WriteAllBytesAsync(file, png, ct);
        return new Prepared(shownT, file, facts, key, serial, img.Bytes, img.Source);
    }

    /// <summary>Draws the caption on a photo. PNG, not JPEG: Windows re-compresses JPEG wallpapers, which blurs the text.</summary>
    byte[]? RenderPng(byte[] photoBytes, Target t, PlaceFacts facts, AppConfig cfg, string source, int serial)
    {
        var (w, h, work) = _sink.Screen;
        var night = cfg.Night.Enabled && AppConfig.IsInWindow(DateTime.Now.TimeOfDay, cfg.Night.Start, cfg.Night.End);
        using var photo = SKBitmap.Decode(photoBytes);
        if (photo == null) return null;
        using var bmp = OverlayRenderer.Render(photo, t, facts, new RenderOptions
        {
            Width = w, Height = h, WorkArea = work, Corner = cfg.Caption.Corner, Size = cfg.Caption.Size, Opacity = cfg.Caption.Opacity,
            Globe = cfg.Minimap, NightDim = night && !source.Contains("Black Marble"), Lang = cfg.Lang, Source = source, Serial = serial,
            Style = CardStyles.Get(cfg.Caption.Style),
        });
        return OverlayRenderer.EncodePng(bmp);
    }

    /// <summary>Look-only change (style, corner, size, language…): redraw the picture on screen now instead of waiting for the next one.</summary>
    void Rerender(Shown cur, AppConfig cfg)
    {
        var png = RenderPng(cur.Photo, cur.Target, cur.Facts, cfg, cur.Source, cur.Serial);
        if (png == null) return;
        var file = Path.Combine(_dir, $"wp_{DateTime.UtcNow:yyyyMMddHHmmssfff}.png");
        File.WriteAllBytes(file, png);
        _sink.SetWallpaper(file);
        foreach (var old in Directory.EnumerateFiles(_dir, "wp_*.png").OrderDescending().Skip(KeepFiles)) TryDelete(old);
        var shown = cur with { File = file };
        Current = shown;
        lock (_lock) { var i = _shown.IndexOf(cur); if (i >= 0) _shown[i] = shown; }
        _log("redrawn with the new look");
        WallpaperChanged?.Invoke(shown);
    }

    void ShowPrevious()
    {
        Shown? prev;
        lock (_lock)
        {
            var i = (_backIndex < 0 ? _shown.Count - 1 : _backIndex) - 1;
            prev = i >= 0 && i < _shown.Count && File.Exists(_shown[i].File) ? _shown[i] : null;
            if (prev != null) _backIndex = i;
        }
        if (prev == null) { _log("no earlier picture to go back to"); return; }
        _sink.SetWallpaper(prev.File);
        Current = prev;
        _log($"back to {prev.Target.Caption}");
        StatusChanged?.Invoke(prev.Target.Caption);
        WallpaperChanged?.Invoke(prev);
    }

    /// <summary>Settings that decide which places come up. Changing anything else only changes how a picture looks.</summary>
    static string PlaceKey(AppConfig c) => string.Join("|", string.Join(",", c.Themes), string.Join(",", c.Countries), string.Join(",", c.Continents),
        c.MinPop, string.Join(",", c.DistrictCities), c.Schedule.Enabled, c.Schedule.HourlyCountry, string.Join(",", c.Schedule.Days.Select(kv => kv.Key + kv.Value)),
        c.Night.Enabled, c.Night.Mode, c.Night.Start, c.Night.End, c.Caption.Polish);

    void Show(Prepared p, AppConfig cfg)
    {
        var file = Path.Combine(_dir, $"wp_{DateTime.UtcNow:yyyyMMddHHmmssfff}.png");
        File.Move(p.File, file, overwrite: true);
        _sink.SetWallpaper(file);
        foreach (var old in Directory.EnumerateFiles(_dir, "wp_*.png").OrderDescending().Skip(KeepFiles)) TryDelete(old);
        var shown = new Shown(p.Target, file, p.Facts, DateTime.Now, p.Serial, p.Photo, p.Source);
        Current = shown;
        lock (_lock)
        {
            _shown.Add(shown);
            if (_shown.Count > KeepFiles) _shown.RemoveAt(0);
            _backIndex = -1;
        }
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
