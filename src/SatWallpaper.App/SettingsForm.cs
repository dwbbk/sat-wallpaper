using System.Drawing;
using Microsoft.Win32;
using SatWallpaper.Core.Config;
using SatWallpaper.Core.Data;
using SatWallpaper.Core.Engine;
using SatWallpaper.Core.Info;
using SatWallpaper.Core.Places;
using SatWallpaper.Core.Rendering;
using SkiaSharp;

namespace SatWallpaper.App;

/// <summary>
/// Settings window: a nav rail on the left, one page per area, and a live preview of the
/// caption card (rendered with the real renderer on the current satellite photo).
/// Saving writes config.json; the running engine picks it up through the file watcher.
/// </summary>
sealed class SettingsForm : Form
{
    // ---- palette, matching the tray menu
    static readonly Color Bg = Color.FromArgb(16, 18, 24), Rail = Color.FromArgb(12, 14, 19), Card = Color.FromArgb(26, 29, 37),
        Line = Color.FromArgb(44, 49, 60), Fg = Color.FromArgb(236, 239, 244), Muted = Color.FromArgb(140, 148, 162),
        Accent = Color.FromArgb(0xFF, 0xB8, 0x4D);

    readonly AppConfig _cfg;
    readonly PlaceData _data;
    readonly RotatorEngine _engine;
    readonly string _lang;
    readonly Dictionary<string, Panel> _pages = new();
    readonly Dictionary<string, Button> _nav = new();
    readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Bg, Padding = new Padding(28, 22, 28, 12) };
    readonly Label _status = new() { AutoSize = true, ForeColor = Muted, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
    readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 120 };
    // every change is saved and applied by itself shortly after the last click or keystroke
    readonly System.Windows.Forms.Timer _applyTimer = new() { Interval = 600 };
    bool _ready;
    readonly SKBitmap _photo;
    readonly Target _target;
    readonly PlaceFacts _facts;

    // look
    readonly PictureBox _preview = new() { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Width = 640, Height = 360, Margin = new Padding(0, 0, 0, 14) };
    readonly Dictionary<string, PictureBox> _styleTiles = new();
    string _style;
    string _corner;
    readonly Segmented _cornerSeg, _sizeSeg, _langSeg;
    readonly TrackBar _opacity = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 300, BackColor = Bg };
    readonly CheckBox _globe;
    // places
    readonly Dictionary<string, CheckBox> _themes = new();
    readonly Dictionary<string, CheckBox> _continents = new();
    readonly CheckedListBox _countries = new() { CheckOnClick = true, Width = 360, Height = 220, BorderStyle = BorderStyle.None, BackColor = Card, ForeColor = Fg, IntegralHeight = false };
    readonly TextBox _countrySearch = new() { Width = 360, BorderStyle = BorderStyle.FixedSingle, BackColor = Card, ForeColor = Fg, PlaceholderText = "Search…" };
    readonly HashSet<string> _countrySel;
    readonly ComboBox _minPop;
    readonly ComboBox _presetPick = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Fg, Margin = new Padding(0, 8, 8, 0) };
    readonly TextBox _presetName = new() { Width = 300, BorderStyle = BorderStyle.FixedSingle, BackColor = Card, ForeColor = Fg, Margin = new Padding(0, 10, 8, 0) };
    PlacePresets _presets = PlacePresets.Load(Paths.Presets);
    readonly TextBox _districtCities = new() { Width = 420, BorderStyle = BorderStyle.FixedSingle, BackColor = Card, ForeColor = Fg, Margin = new Padding(0, 4, 8, 0) };
    // info
    readonly CheckBox _infoOn, _fact;
    readonly Dictionary<string, CheckBox> _fields = new();
    // timing & night
    readonly NumericUpDown _interval = new() { Minimum = 5, Maximum = 3600, Width = 90, BackColor = Card, ForeColor = Fg, BorderStyle = BorderStyle.FixedSingle };
    readonly CheckBox _nightOn;
    readonly Segmented _nightMode;
    readonly ComboBox _nightStart, _nightEnd;
    // schedule
    readonly CheckBox _schedOn, _hourly;
    readonly Dictionary<string, ComboBox> _days = new();
    // system
    readonly CheckBox _hotkeys, _autostart, _lockScreen, _pauseFs;

    static readonly int[] PopSteps = [15_000, 25_000, 50_000, 100_000, 250_000, 500_000, 1_000_000, 5_000_000];
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public SettingsForm(AppConfig cfg, PlaceData data, RotatorEngine engine)
    {
        _cfg = cfg; _data = data; _engine = engine; _lang = cfg.Lang;
        _style = cfg.Caption.Style; _corner = cfg.Caption.Corner;

        Text = T("Satellite Wallpaper — Settings", "Tapeta satelitarna — ustawienia");
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1120, 760);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Bg; ForeColor = Fg;
        Font = new Font("Segoe UI", 10f);
        try { using var s = typeof(SettingsForm).Assembly.GetManifestResourceStream("globe.ico"); if (s != null) Icon = new Icon(s); } catch (ArgumentException) { }
        DarkTitleBar.Apply(this);

        // ---- preview source: the photo on screen right now, or a neutral gradient
        var cur = engine.Current;
        _photo = (cur is not null ? SKBitmap.Decode(cur.Photo) : null) ?? Gradient();
        _target = cur?.Target ?? new Target { Lat = 27.98791, Lon = 86.92529, ZoomKm = 16, Theme = "mountains", Name = "Mount Everest", Region = "Nepal", CountryCode = "NP" };
        _facts = cur?.Facts ?? new PlaceFacts([new("elev", "8,848 m", T("Elevation", "Wysokość")), new("time", "02:13", T("Local time", "Czas lokalny"))], 8848, "02:13", "UTC+5:45", "");

        // ---- shell: rail + content + bottom bar
        var rail = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 210, BackColor = Rail, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14, 18, 14, 10) };
        rail.Controls.Add(new Label { Text = "SAT·WALL", Font = new Font("Consolas", 15f, FontStyle.Bold), ForeColor = Accent, AutoSize = true, Margin = new Padding(6, 0, 0, 2) });
        rail.Controls.Add(new Label { Text = T("settings", "ustawienia"), ForeColor = Muted, AutoSize = true, Margin = new Padding(8, 0, 0, 22) });
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Rail };
        var save = Btn(T("Save", "Zapisz"), true); save.Click += (_, _) => Save();
        var close = Btn(T("Close", "Zamknij"), false); close.Click += (_, _) => Close();
        save.Anchor = close.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        bottom.Controls.AddRange([save, close, _status]);
        bottom.Resize += (_, _) =>
        {
            save.Location = new Point(bottom.Width - save.Width - 24, 14);
            close.Location = new Point(save.Left - close.Width - 10, 14);
            _status.Location = new Point(230, 22);
        };
        Controls.Add(_content);
        Controls.Add(rail);
        Controls.Add(bottom);

        // ---- pages
        _cornerSeg = new Segmented([("tl", "↖"), ("tr", "↗"), ("bl", "↙"), ("br", "↘")], cfg.Caption.Corner, _ => Preview());
        _sizeSeg = new Segmented([("s", "S"), ("m", "M"), ("l", "L")], cfg.Caption.Size, _ => Preview());
        _langSeg = new Segmented([("en", "English"), ("pl", "Polski")], cfg.Lang, _ => Preview());
        _globe = Check(T("Show the mini globe", "Pokazuj mały globus"), cfg.Minimap);
        _opacity.Value = cfg.Caption.Opacity;
        _infoOn = Check(T("Show the numbers strip on the card", "Pokazuj pasek z liczbami na karcie"), cfg.Info.Enabled);
        _fact = Check(T("One-line fact from Wikipedia", "Ciekawostka z Wikipedii (jedno zdanie)"), cfg.Fact);
        _countrySel = new HashSet<string>(cfg.Countries);
        _minPop = Combo(PopSteps.Select(p => p >= 1_000_000 ? $"{p / 1_000_000} mln" : $"{p / 1000}k").ToArray(), 120);
        _minPop.SelectedIndex = Array.IndexOf(PopSteps, PopSteps.MinBy(p => Math.Abs(Math.Log((double)cfg.MinPop / p))));
        _interval.Value = cfg.Interval;
        _nightOn = Check(T("Night mode", "Tryb nocny"), cfg.Night.Enabled);
        _nightMode = new Segmented([("dark", T("Dim the photos", "Przyciemniaj zdjęcia")), ("blackmarble", T("City lights (NASA Black Marble)", "Światła miast (NASA Black Marble)"))], cfg.Night.Mode, _ => { });
        var times = Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{(i % 2) * 30:00}").ToArray();
        _nightStart = Combo(times, 90); _nightEnd = Combo(times, 90);
        SelectTime(_nightStart, cfg.Night.Start); SelectTime(_nightEnd, cfg.Night.End);
        _schedOn = Check(T("Use a weekly schedule", "Używaj harmonogramu tygodniowego"), cfg.Schedule.Enabled);
        _hourly = Check(T("A different country every hour", "Co godzinę inny kraj"), cfg.Schedule.HourlyCountry);
        _hotkeys = Check(T("Keyboard shortcuts: Ctrl+Alt+→ next, ← previous, H keep, F favourite, B on/off, P menu", "Skróty: Ctrl+Alt+→ następne, ← poprzednie, H zostaw, F ulubione, B wł./wył., P menu"), cfg.Hotkeys);
        _pauseFs = Check(T("Don't change it while a game or video is full screen", "Nie zmieniaj podczas gry lub filmu na pełnym ekranie"), cfg.PauseFullscreen);
        _autostart = Check(T("Start with Windows", "Uruchamiaj razem z Windows"), IsAutostart());
        _lockScreen = Check(T("Also show it on the lock screen", "Pokazuj też na ekranie blokady"), cfg.LockScreen);

        AddPage("look", T("Look", "Wygląd"), BuildLook());
        AddPage("places", T("Places", "Miejsca"), BuildPlaces());
        AddPage("info", T("Info card", "Informacje"), BuildInfo());
        AddPage("timing", T("Timing & night", "Czas i noc"), BuildTiming());
        AddPage("schedule", T("Schedule", "Harmonogram"), BuildSchedule());
        AddPage("system", T("System", "System"), BuildSystem());
        foreach (var b in _nav.Values) rail.Controls.Add(b);
        ShowPage("look");

        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); RenderPreview(); };
        _applyTimer.Tick += (_, _) => { _applyTimer.Stop(); Save(); };
        HookAutoApply(_content);
        FormClosing += (_, _) => { if (_applyTimer.Enabled) { _applyTimer.Stop(); Save(); } };
        _opacity.ValueChanged += (_, _) => Preview();
        _globe.CheckedChanged += (_, _) => Preview();
        _infoOn.CheckedChanged += (_, _) => Preview();
        Shown += (_, _) => { RenderStyleTiles(); RenderPreview(); _ready = true; };
        FormClosed += (_, _) => { _photo.Dispose(); _preview.Image?.Dispose(); foreach (var t in _styleTiles.Values) t.Image?.Dispose(); };
    }

    string T(string en, string pl) => _lang == "pl" ? pl : en;

    // ================= pages =================

    Control BuildLook()
    {
        var p = Page();
        p.Controls.Add(Header(T("Look", "Wygląd"), T("Pick a style for the caption card. The preview uses the photo on your desktop right now.", "Wybierz styl karty z podpisem. Podgląd używa zdjęcia, które masz teraz na pulpicie.")));
        p.Controls.Add(_preview);
        var gallery = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(700, 0), Margin = new Padding(0, 0, 0, 10), BackColor = Bg };
        foreach (var st in CardStyles.All)
        {
            var tile = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Margin = new Padding(0, 0, 12, 12), BackColor = Bg, Cursor = Cursors.Hand };
            var pic = new PictureBox { Width = 160, Height = 90, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Card, Margin = new Padding(0), Cursor = Cursors.Hand };
            var lbl = new Label { Text = st.Label(_lang), AutoSize = true, ForeColor = Fg, Margin = new Padding(0, 4, 0, 0) };
            var key = st.Key;
            void Pick(object? _, EventArgs __) { _style = key; MarkStyle(); Preview(); }
            pic.Click += Pick; lbl.Click += Pick; tile.Click += Pick;
            pic.Paint += (_, e) =>
            {
                if (_style != key) return;
                using var pen = new Pen(Accent, 3);
                e.Graphics.DrawRectangle(pen, 1, 1, pic.Width - 3, pic.Height - 3);
            };
            tile.Controls.Add(pic); tile.Controls.Add(lbl);
            _styleTiles[key] = pic;
            gallery.Controls.Add(tile);
        }
        p.Controls.Add(gallery);
        p.Controls.Add(Row(Lbl(T("Corner", "Róg"), 110), _cornerSeg));
        p.Controls.Add(Row(Lbl(T("Size", "Rozmiar"), 110), _sizeSeg));
        p.Controls.Add(Row(Lbl(T("Card darkness", "Przyciemnienie karty"), 110), _opacity));
        p.Controls.Add(Row(Lbl(T("Language", "Język"), 110), _langSeg));
        p.Controls.Add(_globe);
        p.Controls.Add(_lockScreen);
        p.Controls.Add(Note(T("Lock screen: updated at most once a minute. In Windows Settings → Personalization → Lock screen, set the background to \"Picture\" (Spotlight replaces it otherwise).",
            "Ekran blokady: zmiana najwyżej raz na minutę. W Ustawieniach Windows → Personalizacja → Ekran blokady ustaw tło na „Obraz” (inaczej Spotlight je zastąpi).")));
        return p;
    }

    Control BuildPlaces()
    {
        var p = Page();
        p.Controls.Add(Header(T("Places", "Miejsca"), T("What kinds of places to show. Pick several to mix them.", "Jakie miejsca pokazywać. Zaznacz kilka, żeby je mieszać.")));

        p.Controls.Add(Section(T("TEMPLATES", "SZABLONY")));
        p.Controls.Add(Note(T("Save this page's selection (place types, continents, countries, city size, district cities) under a name and switch back to it any time. Also in the tray menu.",
            "Zapisz wybór z tej strony (rodzaje miejsc, kontynenty, kraje, wielkość miast, miasta z dzielnicami) pod nazwą i wracaj do niego kiedy chcesz. Także w menu w zasobniku.")));
        var use = Btn(T("Use", "Użyj"), false); use.Width = 100;
        var del = Btn(T("Delete", "Usuń"), false); del.Width = 100;
        var saveAs = Btn(T("Save as template", "Zapisz jako szablon"), false); saveAs.Width = 200;
        _presetName.PlaceholderText = T("template name, e.g. My countries", "nazwa szablonu, np. Moje kraje");
        use.Click += (_, _) => UsePreset();
        del.Click += (_, _) => DeletePreset();
        saveAs.Click += (_, _) => SavePreset();
        _presetPick.SelectedIndexChanged += (_, _) => { if (_presetPick.SelectedItem is string n) _presetName.Text = n; };
        FillPresets();
        p.Controls.Add(Row(_presetPick, use, del));
        p.Controls.Add(Row(_presetName, saveAs));
        p.Controls.Add(Section(T("WHAT", "CO")));
        var grid = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(720, 0), WrapContents = true, BackColor = Bg, Margin = new Padding(0, 0, 0, 16) };
        foreach (var th in ThemeCatalog.All)
        {
            var cb = Toggle(th.Label(_lang), _cfg.Themes.Contains(th.Key));
            _themes[th.Key] = cb; grid.Controls.Add(cb);
        }
        p.Controls.Add(grid);
        p.Controls.Add(Row(Lbl(T("Cities from", "Miasta od"), 110), _minPop, Lbl(T("inhabitants", "mieszkańców"), 120)));

        p.Controls.Add(Section(T("CITY DISTRICTS", "DZIELNICE I OSIEDLA")));
        p.Controls.Add(Note(T("Close-ups of named districts and housing estates, from OpenStreetMap. Poland only for now. Leave empty for every city above the size limit, or list cities, e.g. Bielsko-Biała, Kraków.",
            "Zbliżenia na dzielnice i osiedla z OpenStreetMap. Na razie tylko Polska. Puste = każde miasto powyżej limitu wielkości, albo wpisz miasta, np. Bielsko-Biała, Kraków.")));
        _districtCities.Text = string.Join(", ", _cfg.DistrictCities);
        _districtCities.PlaceholderText = T("all cities", "wszystkie miasta");
        p.Controls.Add(Row(Lbl(T("Only in", "Tylko w"), 110), _districtCities));

        p.Controls.Add(Section(T("WHERE", "GDZIE")));
        p.Controls.Add(Note(T("Nothing selected = the whole world.", "Nic nie zaznaczone = cały świat.")));
        var conts = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(720, 0), WrapContents = true, BackColor = Bg, Margin = new Padding(0, 0, 0, 10) };
        var contNames = new Dictionary<string, (string En, string Pl)>
        {
            ["EU"] = ("Europe", "Europa"), ["AS"] = ("Asia", "Azja"), ["AF"] = ("Africa", "Afryka"), ["NA"] = ("North America", "Ameryka Płn."),
            ["SA"] = ("South America", "Ameryka Płd."), ["OC"] = ("Oceania", "Oceania"), ["AN"] = ("Antarctica", "Antarktyda"),
        };
        foreach (var k in AppConfig.ContinentOrder)
        {
            var cb = Toggle(_lang == "pl" ? contNames[k].Pl : contNames[k].En, _cfg.Continents.Contains(k));
            _continents[k] = cb; conts.Controls.Add(cb);
        }
        p.Controls.Add(conts);
        p.Controls.Add(_countrySearch);
        _countrySearch.Margin = new Padding(0, 0, 0, 6);
        p.Controls.Add(_countries);
        _countrySearch.TextChanged += (_, _) => FillCountries();
        _countries.ItemCheck += (_, e) =>
        {
            if (_countries.Items[e.Index] is CountryItem ci)
            {
                if (e.NewValue == CheckState.Checked) _countrySel.Add(ci.CC); else _countrySel.Remove(ci.CC);
            }
        };
        FillCountries();
        return p;
    }

    Control BuildInfo()
    {
        var p = Page();
        p.Controls.Add(Header(T("Info card", "Informacje"), T("Numbers shown under the place name. Country figures are for the whole country.", "Liczby pod nazwą miejsca. Dane krajowe dotyczą całego kraju.")));
        p.Controls.Add(_infoOn);
        var grid = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(720, 0), WrapContents = true, BackColor = Bg, Margin = new Padding(0, 6, 0, 14) };
        foreach (var k in _cfg.Info.Fields.Keys)
        {
            var cb = Toggle(Core.Strings.Get(_lang, k), _cfg.Info.Has(k));
            cb.CheckedChanged += (_, _) => Preview();
            _fields[k] = cb; grid.Controls.Add(cb);
        }
        p.Controls.Add(grid);
        p.Controls.Add(_fact);
        return p;
    }

    Control BuildTiming()
    {
        var p = Page();
        p.Controls.Add(Header(T("Timing & night", "Czas i noc"), T("How often the wallpaper changes, and what happens at night.", "Jak często zmienia się tapeta i co dzieje się w nocy.")));
        p.Controls.Add(Row(Lbl(T("Change every", "Zmieniaj co"), 110), _interval, Lbl(T("seconds", "sekund"), 80)));
        p.Controls.Add(_pauseFs);
        p.Controls.Add(Section(T("NIGHT", "NOC")));
        p.Controls.Add(_nightOn);
        p.Controls.Add(Row(Lbl(T("From", "Od"), 110), _nightStart, Lbl(T("to", "do"), 30), _nightEnd));
        p.Controls.Add(_nightMode);
        return p;
    }

    Control BuildSchedule()
    {
        var p = Page();
        p.Controls.Add(Header(T("Schedule", "Harmonogram"), T("A theme for each day of the week. \"As set\" uses the Places page.", "Rodzaj miejsc na każdy dzień tygodnia. „Jak ustawiono” bierze wybór z zakładki Miejsca.")));
        p.Controls.Add(_schedOn);
        p.Controls.Add(_hourly);
        var names = _lang == "pl"
            ? new[] { "Poniedziałek", "Wtorek", "Środa", "Czwartek", "Piątek", "Sobota", "Niedziela" }
            : ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
        var keys = new[] { "mon", "tue", "wed", "thu", "fri", "sat", "sun" };
        var items = new[] { T("As set", "Jak ustawiono") }.Concat(ThemeCatalog.All.Select(t => t.Label(_lang))).ToArray();
        for (var i = 0; i < 7; i++)
        {
            var c = Combo(items, 220);
            var cur = _cfg.Schedule.Days.TryGetValue(keys[i], out var v) ? v : "";
            c.SelectedIndex = cur.Length == 0 ? 0 : 1 + ThemeCatalog.All.ToList().FindIndex(t => t.Key == cur);
            _days[keys[i]] = c;
            p.Controls.Add(Row(Lbl(names[i], 130), c));
        }
        return p;
    }

    Control BuildSystem()
    {
        var p = Page();
        p.Controls.Add(Header(T("System", "System"), ""));
        p.Controls.Add(_autostart);
        p.Controls.Add(_hotkeys);
        p.Controls.Add(Section(T("ABOUT", "O PROGRAMIE")));
        p.Controls.Add(Note($"Satellite Wallpaper {Paths.Version}"));
        p.Controls.Add(Note(T("Imagery © Esri, Maxar, Earthstar Geographics · Place names © OpenStreetMap contributors · Night lights: NASA GIBS",
            "Zdjęcia © Esri, Maxar, Earthstar Geographics · Nazwy miejsc © współautorzy OpenStreetMap · Nocne światła: NASA GIBS")));
        var folder = Btn(T("Open app folder", "Otwórz folder aplikacji"), false);
        folder.Click += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Paths.AppDir) { UseShellExecute = true });
        p.Controls.Add(folder);
        return p;
    }

    // ================= preview =================

    void Preview() { _previewTimer.Stop(); _previewTimer.Start(); AutoApply(); }

    void AutoApply()
    {
        if (!_ready) return;
        _applyTimer.Stop(); _applyTimer.Start();
        _status.ForeColor = Muted; _status.Text = T("Applying…", "Stosuję…");
    }

    /// <summary>Saves on any change of any setting control, so there is no Save step to forget.</summary>
    void HookAutoApply(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c == _presetPick || c == _presetName || c == _countrySearch) continue;   // these don't change settings by themselves
            switch (c)
            {
                case CheckBox cb: cb.CheckedChanged += (_, _) => AutoApply(); break;
                case CheckedListBox lb: lb.ItemCheck += (_, _) => AutoApply(); break;
                case ComboBox co: co.SelectedIndexChanged += (_, _) => AutoApply(); break;
                case NumericUpDown n: n.ValueChanged += (_, _) => AutoApply(); break;
                case TrackBar tb: tb.ValueChanged += (_, _) => AutoApply(); break;
                case TextBox tx when tx == _districtCities: tx.TextChanged += (_, _) => AutoApply(); break;
                case Button b when b.Parent is Segmented: b.Click += (_, _) => AutoApply(); break;
            }
            HookAutoApply(c);
        }
    }

    RenderOptions Options(string style, int w, int h) => new()
    {
        Width = w, Height = h, Corner = _cornerSeg.Value, Size = _sizeSeg.Value, Opacity = _opacity.Value, Globe = _globe.Checked,
        Lang = _langSeg.Value, Serial = _engine.Current?.Serial ?? 1, Style = CardStyles.Get(style), Source = _engine.Current?.Source ?? "Esri World Imagery",
    };

    PlaceFacts PreviewFacts()
    {
        if (!_infoOn.Checked) return _facts with { Stats = [] };
        var on = _fields.Where(kv => kv.Value.Checked).Select(kv => kv.Key).ToHashSet();
        var stats = _facts.Stats.Where(s => on.Contains(s.Key)).ToList();
        return _facts with { Stats = stats.Count > 0 || _facts.Stats.Count == 0 ? stats : _facts.Stats.Take(3).ToList() };
    }

    void RenderPreview()
    {
        using var bmp = OverlayRenderer.Render(_photo, _target, PreviewFacts(), Options(_style, 1280, 720));
        var old = _preview.Image;
        _preview.Image = ToBitmap(bmp);
        old?.Dispose();
    }

    void RenderStyleTiles()
    {
        foreach (var st in CardStyles.All)
        {
            using var bmp = OverlayRenderer.Render(_photo, _target, _facts with { Fact = "" }, Options(st.Key, 960, 540) with { Corner = "bl", Size = "l" });
            // crop to the card's corner so the style is readable at thumbnail size
            using var crop = new SKBitmap(640, 360);
            using (var cv = new SKCanvas(crop)) cv.DrawBitmap(bmp, new SKRect(0, 180, 640, 540), new SKRect(0, 0, 640, 360));
            _styleTiles[st.Key].Image = ToBitmap(crop);
        }
        MarkStyle();
    }

    void MarkStyle() { foreach (var t in _styleTiles.Values) t.Invalidate(); }

    static Bitmap ToBitmap(SKBitmap bmp)
    {
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(data.ToArray());
        return new Bitmap(ms);
    }

    static SKBitmap Gradient()
    {
        var b = new SKBitmap(640, 360);
        using var c = new SKCanvas(b);
        using var p = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(640, 360), [new SKColor(46, 70, 52), new SKColor(120, 104, 74), new SKColor(36, 58, 80)], SKShaderTileMode.Clamp) };
        c.DrawRect(0, 0, 640, 360, p);
        return b;
    }

    // ================= save =================

    void Save()
    {
        var c = AppConfig.Load(Paths.Config); // keep fields this window does not show
        c.Caption.Style = _style; c.Caption.Corner = _cornerSeg.Value; c.Caption.Size = _sizeSeg.Value;
        c.Caption.Opacity = _opacity.Value; c.Caption.Polish = _langSeg.Value == "pl"; c.Minimap = _globe.Checked;
        ReadPlaces(c);
        c.Info.Enabled = _infoOn.Checked; c.Fact = _fact.Checked;
        foreach (var (k, cb) in _fields) c.Info.Fields[k] = cb.Checked;
        c.Interval = (int)_interval.Value;
        c.Night.Enabled = _nightOn.Checked; c.Night.Mode = _nightMode.Value;
        c.Night.Start = (string)_nightStart.SelectedItem!; c.Night.End = (string)_nightEnd.SelectedItem!;
        c.Schedule.Enabled = _schedOn.Checked; c.Schedule.HourlyCountry = _hourly.Checked;
        foreach (var (k, cb) in _days) c.Schedule.Days[k] = cb.SelectedIndex <= 0 ? "" : ThemeCatalog.All[cb.SelectedIndex - 1].Key;
        c.Hotkeys = _hotkeys.Checked;
        c.PauseFullscreen = _pauseFs.Checked;
        c.LockScreen = _lockScreen.Checked;
        try
        {
            c.Save(Paths.Config);
            SetAutostart(_autostart.Checked);
            _status.ForeColor = Color.FromArgb(110, 220, 150);
            _status.Text = T("Applied ✓", "Zastosowano ✓");
            Log.Write("settings saved from the settings window");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _status.ForeColor = Color.FromArgb(255, 120, 110);
            _status.Text = T("Could not save: ", "Nie udało się zapisać: ") + e.Message;
        }
    }

    void ReadPlaces(AppConfig c)
    {
        var themes = ThemeCatalog.Keys.Where(k => _themes[k].Checked).ToList();
        c.Themes = themes.Count > 0 ? themes : ["random"];
        c.MinPop = PopSteps[Math.Max(0, _minPop.SelectedIndex)];
        c.DistrictCities = _districtCities.Text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(50).ToList();
        c.Continents = AppConfig.ContinentOrder.Where(k => _continents[k].Checked).ToList();
        c.Countries = _countrySel.Order().ToList();
    }

    void ShowPlaces(AppConfig c)
    {
        foreach (var (k, cb) in _themes) cb.Checked = c.Themes.Contains(k);
        foreach (var (k, cb) in _continents) cb.Checked = c.Continents.Contains(k);
        _countrySel.Clear(); _countrySel.UnionWith(c.Countries);
        _minPop.SelectedIndex = Array.IndexOf(PopSteps, PopSteps.MinBy(p => Math.Abs(Math.Log((double)c.MinPop / p))));
        _districtCities.Text = string.Join(", ", c.DistrictCities);
        _countrySearch.Text = "";
        FillCountries();
    }

    void FillPresets(string? select = null)
    {
        _presets = PlacePresets.Load(Paths.Presets);   // the tray menu may have changed it
        _presetPick.Items.Clear();
        foreach (var x in _presets.Items) _presetPick.Items.Add(x.Name);
        if (select != null) _presetPick.SelectedItem = select;
        else if (_presetPick.Items.Count == 0) { _presetPick.Items.Add(T("(no templates yet)", "(brak szablonów)")); _presetPick.Enabled = false; _presetPick.SelectedIndex = 0; return; }
        _presetPick.Enabled = true;
    }

    void Status(string text, bool ok)
    {
        _status.ForeColor = ok ? Color.FromArgb(110, 220, 150) : Color.FromArgb(255, 120, 110);
        _status.Text = text;
    }

    void SavePreset()
    {
        var name = _presetName.Text.Trim();
        if (name.Length == 0) { Status(T("Type a name for the template first.", "Najpierw wpisz nazwę szablonu."), false); _presetName.Focus(); return; }
        if (name.Length > 60) name = name[..60];
        var c = new AppConfig();
        ReadPlaces(c);
        try
        {
            var existed = _presets.Get(name) != null;
            _presets.Put(PlacePreset.From(name, c));
            FillPresets(_presets.Get(name)!.Name);
            Status(existed ? T($"Template “{name}” updated.", $"Zaktualizowano szablon „{name}”.") : T($"Saved template “{name}”.", $"Zapisano szablon „{name}”."), true);
            Log.Write($"template saved: {name}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status(T("Could not save: ", "Nie udało się zapisać: ") + e.Message, false); }
    }

    void UsePreset()
    {
        if (!_presetPick.Enabled || _presetPick.SelectedItem is not string n || _presets.Get(n) is not { } preset) return;
        var c = new AppConfig();
        ReadPlaces(c);
        preset.ApplyTo(c);
        ShowPlaces(c);
        Save();   // takes effect right away, like picking it in the tray menu
        Status(T($"Using “{n}”. The next wallpaper follows it.", $"Używasz „{n}”. Następna tapeta będzie według niego."), true);
    }

    void DeletePreset()
    {
        if (!_presetPick.Enabled || _presetPick.SelectedItem is not string n) return;
        if (MessageBox.Show(this, T($"Delete the template “{n}”?", $"Usunąć szablon „{n}”?"), "SatWallpaper", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try { _presets.Remove(n); FillPresets(); Status(T($"Deleted “{n}”.", $"Usunięto „{n}”."), true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status(e.Message, false); }
    }

    static bool IsAutostart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("SatWallpaper") is string;
    }

    static void SetAutostart(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue("SatWallpaper", $"\"{Environment.ProcessPath}\"");
        else if (k.GetValue("SatWallpaper") is not null) k.DeleteValue("SatWallpaper");
    }

    // ================= countries =================

    sealed record CountryItem(string CC, string Name) { public override string ToString() => Name; }

    void FillCountries()
    {
        var q = _countrySearch.Text.Trim();
        _countries.BeginUpdate();
        _countries.Items.Clear();
        var items = _data.Countries.Keys
            .Select(cc => new CountryItem(cc, _data.CountryName(cc, _lang)))
            .Where(ci => q.Length == 0 || ci.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || ci.CC.Equals(q, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(ci => _countrySel.Contains(ci.CC)).ThenBy(ci => ci.Name, StringComparer.CurrentCulture);
        foreach (var ci in items) _countries.Items.Add(ci, _countrySel.Contains(ci.CC));
        _countries.EndUpdate();
    }

    // ================= small UI kit =================

    void AddPage(string key, string title, Control page)
    {
        page.Visible = false;
        _pages[key] = (Panel)page;
        _content.Controls.Add(page);
        var b = new Button
        {
            Text = "  " + title, TextAlign = ContentAlignment.MiddleLeft, Width = 180, Height = 40, FlatStyle = FlatStyle.Flat,
            ForeColor = Fg, BackColor = Rail, Margin = new Padding(0, 0, 0, 4), Cursor = Cursors.Hand, Font = new Font("Segoe UI", 10.5f),
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 34, 44);
        b.Click += (_, _) => ShowPage(key);
        _nav[key] = b;
    }

    void ShowPage(string key)
    {
        foreach (var (k, p) in _pages) p.Visible = k == key;
        foreach (var (k, b) in _nav)
        {
            b.BackColor = k == key ? Color.FromArgb(34, 38, 50) : Rail;
            b.ForeColor = k == key ? Accent : Fg;
        }
    }

    static FlowLayoutPanel Page() => new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Bg,
    };

    static Control Header(string title, string sub)
    {
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, BackColor = Bg, Margin = new Padding(0, 0, 0, 14) };
        p.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 20f), ForeColor = Fg, Margin = new Padding(0) });
        if (sub.Length > 0) p.Controls.Add(new Label { Text = sub, AutoSize = true, MaximumSize = new Size(700, 0), ForeColor = Muted, Margin = new Padding(2, 2, 0, 0) });
        return p;
    }

    static Label Section(string text) => new() { Text = text, AutoSize = true, ForeColor = Accent, Font = new Font("Consolas", 9.5f, FontStyle.Bold), Margin = new Padding(0, 18, 0, 6) };
    static Label Note(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(700, 0), ForeColor = Muted, Margin = new Padding(0, 0, 0, 8) };
    static Label Lbl(string text, int width) => new() { Text = text, Width = width, Height = 30, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Fg, Margin = new Padding(0, 0, 8, 0) };

    static FlowLayoutPanel Row(params Control[] items)
    {
        var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Bg, Margin = new Padding(0, 0, 0, 10) };
        r.Controls.AddRange(items);
        return r;
    }

    static CheckBox Check(string text, bool on) => new()
    {
        Text = text, Checked = on, AutoSize = true, ForeColor = Fg, BackColor = Bg, Margin = new Padding(0, 4, 0, 8), Cursor = Cursors.Hand,
    };

    /// <summary>A chip-style toggle (checkbox drawn as a button).</summary>
    static CheckBox Toggle(string text, bool on)
    {
        var cb = new CheckBox
        {
            Text = text, Checked = on, Appearance = Appearance.Button, AutoSize = false, Width = 168, Height = 38, TextAlign = ContentAlignment.MiddleCenter,
            FlatStyle = FlatStyle.Flat, ForeColor = Fg, BackColor = Card, Margin = new Padding(0, 0, 8, 8), Cursor = Cursors.Hand,
        };
        cb.FlatAppearance.BorderColor = Line;
        cb.FlatAppearance.CheckedBackColor = Color.FromArgb(70, 54, 26);
        cb.FlatAppearance.MouseOverBackColor = Color.FromArgb(36, 40, 50);
        void Paint() { cb.FlatAppearance.BorderColor = cb.Checked ? Accent : Line; }
        cb.CheckedChanged += (_, _) => Paint();
        Paint();
        return cb;
    }

    static ComboBox Combo(string[] items, int width)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Fg, Margin = new Padding(0, 2, 8, 0) };
        c.Items.AddRange(items);
        return c;
    }

    static void SelectTime(ComboBox c, string hhmm)
    {
        var i = c.Items.IndexOf(hhmm);
        if (i < 0 && TimeSpan.TryParse(hhmm, out var ts)) i = Math.Clamp((int)Math.Round(ts.TotalMinutes / 30), 0, 47);
        c.SelectedIndex = Math.Max(0, i);
    }

    static Button Btn(string text, bool primary)
    {
        var b = new Button
        {
            Text = text, Width = 130, Height = 38, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = primary ? Accent : Card, ForeColor = primary ? Color.FromArgb(20, 16, 8) : Fg,
            Font = new Font("Segoe UI Semibold", 10f), Margin = new Padding(0, 6, 0, 0),
        };
        b.FlatAppearance.BorderSize = primary ? 0 : 1;
        b.FlatAppearance.BorderColor = Line;
        return b;
    }

    /// <summary>Row of mutually exclusive options.</summary>
    sealed class Segmented : FlowLayoutPanel
    {
        readonly Dictionary<string, Button> _buttons = new();
        public string Value { get; private set; }

        public Segmented((string Key, string Text)[] options, string value, Action<string> changed)
        {
            AutoSize = true; WrapContents = false; BackColor = Bg; Margin = new Padding(0, 0, 0, 8);
            Value = options.Any(o => o.Key == value) ? value : options[0].Key;
            foreach (var (key, text) in options)
            {
                var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(48, 34), FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 6, 0), Cursor = Cursors.Hand, Padding = new Padding(8, 0, 8, 0) };
                b.FlatAppearance.BorderColor = Line;
                b.Click += (_, _) => { Value = key; Refresh(); changed(key); };
                _buttons[key] = b; Controls.Add(b);
            }
            Refresh();
        }

        public override void Refresh()
        {
            foreach (var (k, b) in _buttons)
            {
                var on = k == Value;
                b.BackColor = on ? Color.FromArgb(70, 54, 26) : Card;
                b.ForeColor = on ? Accent : Fg;
                b.FlatAppearance.BorderColor = on ? Accent : Line;
            }
            base.Refresh();
        }
    }
}

/// <summary>Dark title bar on Windows 10 20H1+ / 11.</summary>
static class DarkTitleBar
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Apply(Form f)
    {
        f.HandleCreated += (_, _) =>
        {
            var on = 1;
            try
            {
                DwmSetWindowAttribute(f.Handle, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            }
            catch (DllNotFoundException) { }
        };
    }
}
