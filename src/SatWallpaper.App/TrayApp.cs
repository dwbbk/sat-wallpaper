using System.Diagnostics;
using System.Drawing;
using SatWallpaper.Core;
using SatWallpaper.Core.Config;
using SatWallpaper.Core.Data;
using SatWallpaper.Core.Engine;
using SatWallpaper.Core.Imagery;
using SatWallpaper.Core.Info;
using SatWallpaper.Core.Places;

namespace SatWallpaper.App;

/// <summary>The whole app: a tray icon, its menu, the rotation engine and the hotkeys.</summary>
sealed class TrayApp : ApplicationContext
{
    readonly NotifyIcon _icon;
    readonly ContextMenuStrip _menu;
    readonly ToolStripMenuItem _version, _title, _region, _next, _maps, _copy, _toggle, _presetMenu, _settings, _settingsFile, _folder, _quit, _prev, _hold, _fav;
    readonly PlaceData _data;
    SettingsForm? _settingsForm;
    readonly RotatorEngine _engine;
    readonly WindowsWallpaper _wallpaper = new();
    readonly HttpClient _http;
    readonly CancellationTokenSource _cts = new();
    readonly SynchronizationContext _ui;
    readonly FileSystemWatcher _watcher;
    readonly Hotkeys _hotkeys = new();
    readonly EventWaitHandle _showEvent;
    readonly System.Windows.Forms.Timer _debounce = new() { Interval = 400 };
    AppConfig _cfg;

    public TrayApp()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _cfg = AppConfig.Load(Paths.Config);
        try
        {
            if (PlacePresets.Load(Paths.Presets).SeedFrom(_cfg, _cfg.Lang == "pl" ? "Moja selekcja" : "My selection"))
                Log.Write("saved the current place selection as the first template");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("template seed failed: " + e.Message); }
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"SatWallpaper/{Application.ProductVersion.Split('+')[0]} (+https://github.com/dwbbk/sat-wallpaper)");

        var data = _data = new PlaceData(Paths.DataDir);
        var picker = new PlacePicker(data, new NominatimGeocoder(_http, Log.Write),
            districts: new OverpassDistricts(_http, Path.Combine(Paths.AppDir, "districts"), Log.Write));
        MigrateWorkDir();
        _engine = new RotatorEngine(() => _cfg, picker, new PlaceInfoBuilder(data, _http, Log.Write), new ImageryClient(_http, Log.Write),
            _wallpaper, Paths.WorkDir, Log.Write);

        // ---- menu
        _title = new ToolStripMenuItem("Satellite Wallpaper") { Enabled = false, Font = new Font("Segoe UI Variable Display", 11f, FontStyle.Bold) };
        _region = new ToolStripMenuItem("") { Enabled = false };
        _next = new ToolStripMenuItem("", null, (_, _) => _engine.Next()) { ShortcutKeyDisplayString = "Ctrl+Alt+→" };
        _prev = new ToolStripMenuItem("", null, (_, _) => _engine.Previous()) { ShortcutKeyDisplayString = "Ctrl+Alt+←" };
        _hold = new ToolStripMenuItem("", null, (_, _) => { _engine.Held = !_engine.Held; RefreshMenu(); }) { ShortcutKeyDisplayString = "Ctrl+Alt+H" };
        _fav = new ToolStripMenuItem("", null, (_, _) => SaveFavourite()) { ShortcutKeyDisplayString = "Ctrl+Alt+F" };
        _maps = new ToolStripMenuItem("", null, (_, _) => OpenMaps());
        _copy = new ToolStripMenuItem("", null, (_, _) => CopyCoords());
        _toggle = new ToolStripMenuItem("", null, (_, _) => Toggle()) { ShortcutKeyDisplayString = "Ctrl+Alt+B" };
        _presetMenu = new ToolStripMenuItem("");
        _presetMenu.DropDownOpening += (_, _) => FillPresetMenu();
        _presetMenu.DropDownItems.Add(new ToolStripMenuItem("…") { Enabled = false });   // so the arrow shows before the first open
        _settings = new ToolStripMenuItem("", null, (_, _) => ShowSettings()) { Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        _settingsFile = new ToolStripMenuItem("", null, (_, _) => Open(EnsureConfigFile()));
        _folder = new ToolStripMenuItem("", null, (_, _) => Open(Paths.AppDir));
        _quit = new ToolStripMenuItem("", null, (_, _) => ExitThread());
        _version = new ToolStripMenuItem("v" + Paths.Version) { Enabled = false, Font = new Font("Consolas", 8f) };
        _menu = new ContextMenuStrip { Renderer = new DarkRenderer(), ShowImageMargin = false, Padding = new Padding(4, 8, 4, 8) };
        _presetMenu.DropDown.Renderer = _menu.Renderer;
        _menu.Items.AddRange([_title, _region, new ToolStripSeparator(), _next, _prev, _hold, _fav, new ToolStripSeparator(), _maps, _copy, new ToolStripSeparator(), _toggle, _presetMenu, _settings, _settingsFile, _folder, new ToolStripSeparator(), _quit, _version]);
        _menu.Opening += (_, _) => RefreshMenu();

        _icon = new NotifyIcon { Icon = LoadIcon(), Text = "Satellite Wallpaper", ContextMenuStrip = _menu, Visible = true };
        _icon.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) ShowMenu(); };
        _icon.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) _engine.Next(); };

        // ---- engine events (background threads → UI thread)
        _engine.StatusChanged += s => _ui.Post(_ => SetTooltip(s), null);
        _engine.WallpaperChanged += shown =>
        {
            _ui.Post(_ => RefreshMenu(), null);
            if (_cfg.LockScreen) _ = LockScreenImage.SetAsync(shown.File);
        };

        // ---- settings file changes, debounced (editors save in several steps)
        _watcher = new FileSystemWatcher(Paths.AppDir, "config.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
        _watcher.Changed += (_, _) => _ui.Post(_ => { _debounce.Stop(); _debounce.Start(); }, null);
        _watcher.Created += (_, _) => _ui.Post(_ => { _debounce.Stop(); _debounce.Start(); }, null);
        _watcher.Renamed += (_, _) => _ui.Post(_ => { _debounce.Stop(); _debounce.Start(); }, null);
        _watcher.EnableRaisingEvents = true;
        _debounce.Tick += (_, _) => { _debounce.Stop(); ReloadConfig(); };

        // ---- second launch shows the menu
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => _ui.Post(_ => ShowMenu(), null), null, -1, false);

        ApplyHotkeys();
        _engine.Busy = () => _cfg.PauseFullscreen && Fullscreen.IsBusy();
        var on = !File.Exists(Paths.State) || File.ReadAllText(Paths.State).Trim() != "black";
        _engine.SetEnabled(on);
        if (!on) _wallpaper.SetBlack(Paths.AppDir);
        RefreshMenu();
        if (!File.Exists(Paths.Config)) _ui.Post(_ => ShowSettings(), null); // first run: say hello with the settings
        Log.Write($"app started, v{Application.ProductVersion}, data in {Paths.DataDir}");
        // the rotation must never stay dead: restart it after any unexpected error
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try { await _engine.RunAsync(_cts.Token); }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested) { break; }
                catch (Exception e) { Log.Write("engine error, restarting in 3 s: " + e); }
                try { await Task.Delay(3000, _cts.Token); } catch (OperationCanceledException) { break; }
            }
        });
        // the old version may be started again by something we don't know about; keep it off
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(30), _cts.Token); } catch (OperationCanceledException) { break; }
                if (Legacy.StopScripts() > 0) Legacy.Disable();
            }
        });
    }

    /// <summary>Earlier v2 builds kept pictures and history in the shared folder; move history and serial over once.</summary>
    static void MigrateWorkDir()
    {
        try
        {
            Directory.CreateDirectory(Paths.WorkDir);
            foreach (var f in new[] { "history.json", "serial.txt" })
            {
                var src = Path.Combine(Paths.AppDir, f);
                var dst = Path.Combine(Paths.WorkDir, f);
                if (File.Exists(src) && !File.Exists(dst)) File.Copy(src, dst);
            }
            foreach (var old in Directory.EnumerateFiles(Paths.AppDir, "*.png").Where(f => Path.GetFileName(f) is var n && (n.StartsWith("wp_") || n.StartsWith("pf_"))))
                try { File.Delete(old); } catch (IOException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("work folder setup: " + e.Message); }
    }

    string L(string key) => Strings.Get(_cfg.Lang, key);

    void RefreshMenu()
    {
        var cur = _engine.Current;
        _title.Text = cur?.Target.Name ?? "Satellite Wallpaper";
        _region.Text = cur is null ? L("loading") : $"{cur.Target.Region}   ·   {cur.Facts.LocalTime} {cur.Facts.UtcOffset}".Trim(' ', '·');
        _region.Visible = _engine.Enabled;
        _prev.Text = L("prev"); _hold.Text = L("hold"); _hold.Checked = _engine.Held; _fav.Text = L("fav");
        _prev.Enabled = _hold.Enabled = _fav.Enabled = _engine.Enabled && cur is not null;
        _next.Text = L("next"); _maps.Text = L("openMaps"); _copy.Text = L("copyCoords");
        _toggle.Text = _engine.Enabled ? L("turnOff") : L("turnOn");
        _presetMenu.Text = _cfg.Lang == "pl" ? "Szablony miejsc" : "Place templates";
        _settings.Text = L("settings"); _settingsFile.Text = L("settingsFile"); _folder.Text = L("openFolder"); _quit.Text = L("quit");
        _next.Enabled = _maps.Enabled = _copy.Enabled = _engine.Enabled && cur is not null;
        if (cur is not null && _engine.Enabled) SetTooltip(cur.Target.Caption);
    }

    /// <summary>Keeps the picture on screen in Pictures\Satellite Wallpaper, with where it is in the file name and favourites.json.</summary>
    void SaveFavourite()
    {
        if (_engine.Current is not { } cur) return;
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Satellite Wallpaper");
            Directory.CreateDirectory(dir);
            var safe = string.Concat(cur.Target.Caption.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
            if (safe.Length > 80) safe = safe[..80];
            var file = Path.Combine(dir, $"{safe} {DateTime.Now:yyyy-MM-dd HHmmss}.png");
            File.Copy(cur.File, file, overwrite: false);
            var list = Path.Combine(dir, "favourites.json");
            var arr = File.Exists(list) ? (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(list)) as System.Text.Json.Nodes.JsonArray ?? []) : [];
            arr.Add(new System.Text.Json.Nodes.JsonObject
            {
                ["file"] = Path.GetFileName(file), ["name"] = cur.Target.Name, ["region"] = cur.Target.Region,
                ["lat"] = Math.Round(cur.Target.Lat, 5), ["lon"] = Math.Round(cur.Target.Lon, 5), ["zoomKm"] = Math.Round(cur.Target.ZoomKm, 2),
                ["theme"] = cur.Target.Theme, ["saved"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            });
            File.WriteAllText(list, arr.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            Log.Write("favourite saved: " + file);
            _icon.ShowBalloonTip(2500, L("favSaved"), cur.Target.Caption, ToolTipIcon.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { Log.Write("favourite failed: " + e.Message); }
    }

    void SetTooltip(string s) => _icon.Text = s.Length > 120 ? s[..119] + "…" : (s.Length == 0 ? "Satellite Wallpaper" : s);

    void ShowMenu()
    {
        // NotifyIcon only shows the menu on right-click; this private method shows it at the cursor like the shell does
        typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(_icon, null);
    }

    void Toggle()
    {
        var on = !_engine.Enabled;
        File.WriteAllText(Paths.State, on ? "sat" : "black");
        _engine.SetEnabled(on);
        if (!on) _wallpaper.SetBlack(Paths.AppDir);
        Log.Write(on ? "toggle -> satellite" : "toggle -> black");
        RefreshMenu();
    }

    void ReloadConfig()
    {
        var wasLock = _cfg.LockScreen;
        _cfg = AppConfig.Load(Paths.Config);
        ApplyHotkeys();
        if (_cfg.LockScreen && !wasLock && _engine.Current is { } cur) _ = LockScreenImage.SetAsync(cur.File, force: true);
        _engine.ConfigChanged();
        Log.Write("settings reloaded");
    }

    void ApplyHotkeys()
    {
        if (_cfg.Hotkeys) _hotkeys.Enable(_engine.Next, Toggle, ShowMenu, _engine.Previous, () => { _engine.Held = !_engine.Held; _ui.Post(_ => RefreshMenu(), null); }, SaveFavourite);
        else _hotkeys.Disable();
    }

    void FillPresetMenu()
    {
        var pl = _cfg.Lang == "pl";
        var presets = PlacePresets.Load(Paths.Presets);
        _presetMenu.DropDownItems.Clear();
        if (presets.Items.Count == 0)
            _presetMenu.DropDownItems.Add(new ToolStripMenuItem(pl ? "Brak, zapisz je w Ustawieniach → Miejsca" : "None yet, save one in Settings → Places") { Enabled = false });
        var now = PlacePreset.From("", _cfg);
        foreach (var p in presets.Items)
        {
            var same = p.Themes.Order().SequenceEqual(now.Themes.Order()) && p.Countries.Order().SequenceEqual(now.Countries.Order())
                && p.Continents.Order().SequenceEqual(now.Continents.Order()) && p.MinPop == now.MinPop && p.DistrictCities.SequenceEqual(now.DistrictCities);
            var item = new ToolStripMenuItem(p.Name) { Checked = same };
            item.Click += (_, _) => UsePreset(p);
            _presetMenu.DropDownItems.Add(item);
        }
    }

    void UsePreset(PlacePreset p)
    {
        try
        {
            var c = AppConfig.Load(Paths.Config);
            p.ApplyTo(c);
            c.Save(Paths.Config);
            Log.Write($"template applied: {p.Name}");
            ReloadConfig();         // now, not after the file watcher's delay, so the next picture already follows it
            _engine.Next();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("template apply failed: " + e.Message); }
    }

    void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false }) { _settingsForm.Activate(); return; }
        _settingsForm = new SettingsForm(AppConfig.Load(Paths.Config), _data, _engine);
        _settingsForm.FormClosed += (_, _) => _settingsForm = null;
        _settingsForm.Show();
    }

    void OpenMaps() { if (_engine.Current is { } c) Open(c.Target.MapsUrl); }

    void CopyCoords()
    {
        if (_engine.Current is { } c) Clipboard.SetText(FormattableString.Invariant($"{c.Target.Lat:F5}, {c.Target.Lon:F5}"));
    }

    static string EnsureConfigFile()
    {
        if (!File.Exists(Paths.Config)) new AppConfig().Save(Paths.Config);
        return Paths.Config;
    }

    static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception e) { Log.Write("open failed: " + e.Message); }
    }

    static Icon LoadIcon()
    {
        using var s = typeof(TrayApp).Assembly.GetManifestResourceStream("globe.ico");
        return s is null ? SystemIcons.Application : new Icon(s, SystemInformation.SmallIconSize);
    }

    protected override void ExitThreadCore()
    {
        _cts.Cancel();
        _icon.Visible = false;
        _icon.Dispose();
        _hotkeys.Dispose();
        _watcher.Dispose();
        Log.Write("app exiting");
        base.ExitThreadCore();
    }
}

/// <summary>Dark, flat menu that matches the wallpaper card.</summary>
sealed class DarkRenderer() : ToolStripProfessionalRenderer(new DarkColors())
{
    static readonly Color Fg = Color.FromArgb(236, 239, 244), Muted = Color.FromArgb(150, 158, 172);

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Fg : (e.Item.Font.Bold ? Fg : Muted);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var r = new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height);
        using var b = new SolidBrush(e.Item.Selected && e.Item.Enabled ? Color.FromArgb(48, 54, 66) : Color.FromArgb(22, 25, 32));
        e.Graphics.FillRectangle(b, r);
    }

    sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(22, 25, 32);
        public override Color MenuBorder => Color.FromArgb(52, 58, 70);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color SeparatorDark => Color.FromArgb(46, 52, 63);
        public override Color SeparatorLight => Color.FromArgb(22, 25, 32);
        public override Color ImageMarginGradientBegin => Color.FromArgb(22, 25, 32);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(22, 25, 32);
        public override Color ImageMarginGradientEnd => Color.FromArgb(22, 25, 32);
    }
}
