using System.Diagnostics;
using System.Net.NetworkInformation;
using Hekate.Core;
using Microsoft.Win32;

namespace Hekate;

sealed class TrayApp : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Hekate";

    readonly Settings _cfg = Settings.Load();
    readonly SecureDns _dns = new();
    readonly Selector _sel = new();
    readonly BlockDetector _detector = new();
    readonly Queue<string> _log = new();
    readonly SynchronizationContext _ui;
    readonly NotifyIcon _tray = new();
    readonly FlyoutPanel _panel;
    readonly ToolStripMenuItem _toggle = new(), _log2 = new("Günlük");
    readonly System.Windows.Forms.Timer _linkTimer = new() { Interval = 3000 }, _robloxTimer = new() { Interval = 1000 };
    DateTime _onSince;
    readonly System.Windows.Forms.Timer _netTimer = new() { Interval = 4000 };
    readonly RegisteredWaitHandle _quitWait, _showWait;

    volatile SiteList _sites;
    ProxyServer? _proxy;
    CancellationTokenSource? _test;
    string? _network;
    long _lastTest;
    bool _busy, _closing, _noInternet;
    AppState _state;

    readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 20_000 };   // ilk denetim açılıştan biraz sonra, sonra günde bir
    UpdateManifest? _update;
    string? _updateText;
    string _updateNote = "";
    bool _updateFailed;            // son kurulum tutmadı; düğmede yazar
    bool _updating;

    Meter? _meter;
    LinkMonitor? _link;            // yalnızca panel ya da gösterge açıkken ölçülür
    Provider? _provider;
    LinkStats _stats;
    CancellationTokenSource? _check;
    CheckView? _checkView;
    bool _checkUnseen;             // sonuç panel kapalıyken geldi; panel açılınca doğrudan o sayfa gelsin

    public TrayApp(EventWaitHandle quit, EventWaitHandle show, string? startArg)
    {
        using (new Control()) { }                      // WinForms eşitleme bağlamını kurar
        _ui = SynchronizationContext.Current!;
        _sites = _cfg.ToSiteList(); _apps = InstalledApps(); LoadLogos();
        _panel = new()
        {
            Toggle = async () => await ToggleAsync(), OpenApp = id => Try(() => OpenApp(id)), EditSites = () => Try(EditSites),
            ToggleApp = id => Choose(() => _cfg.Apps[id] = !_cfg.IsOn(id)),
            ToggleAll = () => Choose(() => _cfg.AllBlocked = !_cfg.AllBlocked),
            ToggleAutostart = () => { Try(ToggleAutostart); Refresh(); }, ToggleTheme = () => { _cfg.DarkTheme = !_cfg.DarkTheme; Try(_cfg.Save); Refresh(); }, TogglePing = () => { _cfg.PingMeter = !_cfg.PingMeter; Try(_cfg.Save); ShowMeter(); Refresh(); }, ToggleLoss = () => { _cfg.LossMeter = !_cfg.LossMeter; Try(_cfg.Save); ShowMeter(); Refresh(); }, StartCheck = async () => await CheckLineAsync(), FindApps = async () => await FindAppsAsync(), PickColor = c => { _cfg.Color = c; Try(_cfg.Save); Refresh(); }, Quit = ExitThread, InstallUpdate = async () => await UpdateAsync(), CheckUpdate = async () => await CheckUpdateAsync(manual: true), 
        };

        // Sağ tık: kısa menü. Günlük yalnızca Shift basılıyken görünür.
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        _toggle.Click += async (_, _) => await ToggleAsync();
        _log2.Click += (_, _) => new LogForm(LogText()).Show();
        menu.Items.AddRange([_toggle, _log2, new ToolStripMenuItem("Çıkış", null, (_, _) => _ui.Post(_ => ShowPanel(quitting: true), null))]);
        menu.Opening += (_, _) => { _toggle.Text = _proxy is null ? "Aç" : "Kapat"; _log2.Visible = Control.ModifierKeys.HasFlag(Keys.Shift); };
        _tray.ContextMenuStrip = menu;
        _tray.MouseClick += (_, e) =>
        {
            // Panel açıkken simgeye basınca odak kaybıyla kapanır; hemen yeniden açılmasın.
            if (e.Button == MouseButtons.Left && (DateTime.UtcNow - _panel.HiddenAt).TotalMilliseconds > 300) ShowPanel();
        };
        SetState(AppState.Off);
        _tray.Visible = true;
        if (Program.Trial is null) FixAutostartPath();

        _robloxTimer.Tick += (_, _) => Try(RescueRoblox);
        _linkTimer.Tick += (_, _) => { FollowApps(); LinkDiscord(); Try(RescueDiscord); };
        _netTimer.Tick += async (_, _) => { _netTimer.Stop(); _link?.Reset(); _provider = null; _check?.Cancel(); await NetworkChangedAsync(); };
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        SystemEvents.SessionEnding += OnSessionEnding;
        _tray.BalloonTipClicked += (_, _) => { if (_update != null) ShowPanel(); };
        _updateTimer.Tick += async (_, _) => { _updateTimer.Interval = 24 * 3600 * 1000; Updater.CleanUp(); await CheckUpdateAsync(manual: false); };
#if DEBUG
        if (Environment.GetEnvironmentVariable("HEKATE_OTOMATIK") == "1") _updateTimer.Interval = 3000;
        if (Environment.GetEnvironmentVariable("HEKATE_ELLE") == "1") _tray.BalloonTipShown += (_, _) => Log("BİLDİRİM GÖSTERİLDİ");
        if (Environment.GetEnvironmentVariable("HEKATE_ELLE") == "1")
        {   // elle denetlemeyi dener: bildirim çıkmamalı
            var hand = new System.Windows.Forms.Timer { Interval = 5000 };
            hand.Tick += async (_, _) => { hand.Dispose(); await CheckUpdateAsync(manual: true); Log($"elle denetlendi: {_updateNote} / {_updateText}"); };
            hand.Start();
        }
#endif
        _updateTimer.Start();
        if (startArg == "--guncellendi") { Log($"{Updater.Current} sürümüne güncellendi"); }
        if (startArg == "--guncellenemedi") { Log("Güncelleme kurulamadı, önceki sürüm geri kondu"); _updateFailed = true; }
        _quitWait = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => _ui.Post(_ => ExitThread(), null), null, Timeout.Infinite, true);
        _showWait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => _ui.Post(_ => ShowPanel(), null), null, Timeout.Infinite, false);
        Try(Guard.Start);
        Try(ShowMeter);
        _ui.Post(async _ => await ToggleAsync(), null);
    }

    void ShowPanel(bool quitting = false)
    {
        if (_closing) return;
        FollowApps(); Refresh(); if (quitting) { _panel.Popup(ask: true); return; }
        _panel.Popup(_checkUnseen || _checkView is { Running: true } or { AppsBusy: true });
        _checkUnseen = false;
        _ = MeasureAsync();
#if DEBUG
        if (Program.Trial is { } dir)
        {
            using var b = new Bitmap(_panel.Width, _panel.Height);
            _panel.DrawToBitmap(b, new(Point.Empty, _panel.Size));
            b.Save(Path.Combine(dir, "canli.png"));
            File.WriteAllText(Path.Combine(dir, "canli.txt"), $"{_state} {_panel.Bounds} ekran={Screen.PrimaryScreen!.WorkingArea} dpi={_panel.DeviceDpi}\n{LogText()}");
        }
#endif
    }

    void Try(Action a)
    {
        try { a(); }
        catch (Exception e) { Log("Hata: " + e.Message); Balloon(e.Message, ToolTipIcon.Error); }
    }

    // ---- aç / kapat ----
    async Task ToggleAsync()
    {
        if (_busy || _closing) return;
        _busy = true;
        try { if (_proxy is null) await TurnOnAsync(); else await TurnOffAsync(); }
        catch (Exception e)
        {
            Log("Hata: " + e.Message);
            await TurnOffAsync();
            SetState(AppState.Problem);
            Balloon(e.Message, ToolTipIcon.Error);
        }
        finally { _busy = false; }
        if (_proxy != null) await UseNetworkAsync();
    }

    async Task TurnOnAsync()
    {
        var p = new ProxyServer(_dns, _sel, _detector, () => _sites, Log);
        p.Start(_cfg.Port);
        _proxy = p;
        Try(() => Guard.ArmLogon(true));
        if (!SystemProxy.Enable(p.Port, _cfg))
        {
            await TurnOffAsync();
            throw new InvalidOperationException("Bu bilgisayarda başka bir ağ aracı açık. Onu kapatıp yeniden dene.");
        }
        Log($"Açıldı (127.0.0.1:{p.Port})");
        LinkDiscord();
        _onSince = DateTime.Now; _linkTimer.Start(); _robloxTimer.Start();
    }

    async Task TurnOffAsync()
    {
        _test?.Cancel(); _test = null;
        _linkTimer.Stop(); _robloxTimer.Stop();
        DiscordApp.Unlink();
        Try(() => { SystemProxy.Restore(_cfg); Guard.ArmLogon(false); });
        var p = _proxy; _proxy = null;
        if (p != null) { await p.DisposeAsync(); Log("Kapatıldı"); }
        SetState(AppState.Off);
    }

    // ---- ağ ve otomatik seçim ----
    void OnNetworkChanged(object? s, EventArgs e) => _ui.Post(_ => { if (!_closing) { _netTimer.Stop(); _netTimer.Start(); } }, null);

    async Task NetworkChangedAsync()
    {
        if (_proxy is null) return;
        if (await Task.Run(NetworkId.Current) == _network) return;
        Log("Ağ değişti");
        await UseNetworkAsync();
    }

    async Task UseNetworkAsync()
    {
        _network = await Task.Run(NetworkId.Current);
        _dns.Clear(); _sel.Reset(); _detector.Reset(); FakePacket.Forget();
        _sel.NetworkBest = _sel.NetworkBestLegacy = null;
        if (_proxy is null) return;
        if (_network is null) { SetState(AppState.Problem, noInternet: true); return; }
        _ = Task.Run(() => _detector.LearnAsync(_dns, CancellationToken.None));
        // "yöntemler|TLS 1.2 yöntemleri"; ilk sürümün "|" içermeyen kaydı yeniden test edilir.
        if (_cfg.Networks.TryGetValue(_network, out var saved) && saved.Split('|') is [var a, var b] && Strategy.Find(a.Split(',')[0]) != null)
        {
            _sel.NetworkBest = a; _sel.NetworkBestLegacy = b.Length > 0 ? b : null;
            SetState(AppState.On);
            return;
        }
        await TestAsync();
    }

    async Task TestAsync()
    {
        if (_proxy is null) return;
        _test?.Cancel();
        var cts = _test = new CancellationTokenSource();
        _lastTest = Environment.TickCount64;
        SetState(AppState.Preparing);
        try
        {
            var hosts = _sites.Items.Where(SiteList.Discord.Concat(SiteList.Roblox).Contains).Concat(["discord.com", "www.roblox.com", "www.wattpad.com"]).Distinct().Take(4).ToList();
            var res = await Task.Run(() => new AutoTester(_dns, Log) { AvoidGoodbyeDpi = Process.GetProcessesByName("goodbyedpi").Length > 0 }.RunAsync(hosts, null, cts.Token), cts.Token);
            if (_test != cts || cts.IsCancellationRequested || _proxy is null) return;
            _test = null;
            if ((AutoTester.Best(res, false) ?? AutoTester.Best(res, true)) is not { } best)
            {
                Log(res.Count == 0 ? "Güvenli DNS'e ulaşılamadı" : "Çalışan yöntem bulunamadı");
                SetState(AppState.Problem);
                return;
            }
            _sel.Reset();
            var old = AutoTester.Best(res, true);
            _sel.NetworkBest = AutoTester.Ranked(res, best.Legacy);
            _sel.NetworkBestLegacy = AutoTester.Ranked(res, true);
            if (_network != null) { _cfg.Networks[_network] = $"{_sel.NetworkBest}|{_sel.NetworkBestLegacy}"; Try(_cfg.Save); }
            Log($"Seçilen: {best.Strategy.Name} ({best.Passed}/{best.Total} site), TLS 1.2 için: {old?.Strategy.Name ?? "bulunamadı"}");
            SetState(AppState.On);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log("Test hatası: " + e.Message); _test = null; SetState(AppState.Problem); }
    }

    /// <summary>Kullanım sırasında tüm yöntemler başarısız olursa, en sık 10 dakikada bir yeniden seçer.</summary>
    void OnAllFailed() => _ui.Post(async _ =>
    {
        if (_proxy is null || _test != null || _sel.WorkedRecently || Environment.TickCount64 - _lastTest < 600_000) return;
        Log("Yöntemler çalışmamaya başladı, yeniden deneniyor");
        await TestAsync();
    }, null);

    // ---- menü işlemleri ----
    void EditSites()
    {
        using var f = _cfg.AllBlocked
            ? new SitesForm("Hariç tutulan siteler", "Bu sitelere hiç dokunulmaz", _cfg.Excluded, Theme.Of(_cfg.DarkTheme, _cfg.Color))
            : new SitesForm("Kendi sitelerim", "Açılmasını istediğin siteler, her satıra bir tane", _cfg.Sites, Theme.Of(_cfg.DarkTheme, _cfg.Color));
        if (f.ShowDialog() != DialogResult.OK) return;
        Choose(() => { if (_cfg.AllBlocked) _cfg.Excluded = f.Result; else _cfg.Sites = f.Result; });
    }

    /// <summary>Seçimi kaydeder ve kapatıp açmaya gerek kalmadan uygular.</summary>
    void Choose(Action change) => Try(() =>
    {
        change();
        _cfg.Save();
        _sites = _cfg.ToSiteList();
        if (_proxy != null)
        {
            SystemProxy.Enable(_proxy.Port, _cfg);
            if (_cfg.IsOn("discord") || _cfg.AllBlocked) LinkDiscord(); else DiscordApp.Unlink();
        }
        Refresh();
    });

    string _apps;
    readonly Dictionary<string, Image?> _logos = [];
    static string InstalledApps() => string.Join(',', AppList.All.Where(AppList.IsInstalled).Select(a => a.Id));
    void LoadLogos() { foreach (var a in AppList.All) _logos[a.Id] = a.Logo?.Invoke(); }

    /// <summary>Hekate açıkken bir uygulama kurulur ya da kaldırılırsa, seçilmemiş ayarlar ve logolar buna uyar.</summary>
    void FollowApps()
    {
        var now = InstalledApps();
        if (now == _apps) return;
        _apps = now;
        LoadLogos();
        Choose(() => { });
    }

    int _stuckTicks;
    /// <summary>Windows açılışında Discord bizden önce başlayıp güncelleme ekranında kaldıysa bir kez yeniden başlatır.</summary>
    void RescueDiscord()
    {
        bool stuck = _state == AppState.On && _proxy != null && (_cfg.IsOn("discord") || _cfg.AllBlocked) && DiscordApp.StuckInUpdater(_proxy.Port, out _);
        _stuckTicks = stuck ? _stuckTicks + 1 : 0;
        if (_stuckTicks < 3) return;       // engelsiz bir bağlantıda bu ekran birkaç saniyede kendisi geçer
        _stuckTicks = 0;
        Log("Discord güncelleme ekranında kalmıştı, yeniden başlatıldı");
        DiscordApp.Open(_proxy!.Port);
    }

    void LinkDiscord() { if (_proxy != null && (_cfg.IsOn("discord") || _cfg.AllBlocked)) DiscordApp.Link(_proxy.Port); }

    void OpenApp(string id)
    {
        if (_proxy != null && _state == AppState.On) AppList.All.First(a => a.Id == id).Open?.Invoke(_proxy.Port);
    }

    /// <summary>Kısayoldan ya da tarayıcıdan açılan Roblox da Hekate üzerinden gitsin.</summary>
    void RescueRoblox()
    {
        if (_proxy != null && _state == AppState.On && (_cfg.IsOn("roblox") || _cfg.AllBlocked) && RobloxApp.Rescue(_proxy.Port, _onSince)) Log("Roblox Hekate'yi kullanmadan açılmıştı, yeniden başlatıldı");
    }

    static string RunCommand => $"\"{Environment.ProcessPath}\"";
    static bool AutostartOn()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return string.Equals(k?.GetValue(RunName) as string, RunCommand, StringComparison.OrdinalIgnoreCase);
    }
    static void ToggleAutostart()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (AutostartOn()) k.DeleteValue(RunName, false); else k.SetValue(RunName, RunCommand);
    }

    /// <summary>Dosya taşındıysa ya da yeni sürüm açıldıysa otomatik başlatma onu göstersin.</summary>
    void FixAutostartPath() => Try(() =>
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (k is null) return;
        bool old = k.GetValue("DpiTepsi") != null;        // eski addaki kayıt
        if (old) k.DeleteValue("DpiTepsi", false);
        if (old || k.GetValue(RunName) is string v && v != RunCommand) k.SetValue(RunName, RunCommand);
    });

    // ---- görünüm ----
    void SetState(AppState s, bool noInternet = false)
    {
        _state = s; _noInternet = noInternet;
        _tray.Text = "Hekate - " + s switch { AppState.On => "Açık", AppState.Preparing => "Hazırlanıyor", AppState.Problem => noInternet ? "İnternet yok" : "Bağlanılamadı", _ => "Kapalı" };
        var old = _tray.Icon;
        _tray.Icon = IconArt.Tray(s);
        old?.Dispose();
        Refresh();
    }

    void Refresh() => _panel.Bind(new(_state, _noInternet, AutostartOn(), _cfg.AllBlocked,
        _updateText, $"Sürüm {Updater.Current}" + (Updater.Enabled ? " · " + (_updateNote.Length > 0 ? _updateNote : "Güncelleme denetle") : ""), _cfg.DarkTheme, _cfg.PingMeter, _cfg.LossMeter, _provider?.Name, _provider?.Ms, _stats.Ping, Palette.Of(_cfg.Color).Id) { Check = _checkView, Apps = [.. AppList.All.Select(a => new AppRow(a.Id, a.Name, a.Color, _logos.GetValueOrDefault(a.Id), _cfg.IsOn(a.Id), AppList.IsInstalled(a)))] });

    /// <summary>"Sorun nerede?" ölçümü. Panel kapansa da sürer.</summary>
    async Task CheckLineAsync()
    {
        if (_closing || _checkView is { Running: true } or { AppsBusy: true }) return;
        using var cts = _check = new();
        Show(new(true));
        try
        {
            var progress = new Progress<LineReport>(r => { if (_checkView is { Running: true } && r.Done < 1) Show(new(true, r)); });
            var end = await Task.Run(() => LineCheck.RunAsync(progress, cts.Token));
            Log($"Sorun nerede: {end.Fault}, modem {Text(end.Modem)}, sağlayıcı {Text(end.Isp)}, internet {Text(end.Net)}, {end.Down:0.0}/{end.Up:0.0} Mbps");
            _checkUnseen = !_panel.Visible;
            Show(new(false, end));
        }
        catch (OperationCanceledException) { Show(new(false)); }
        catch (Exception e) { Log("Hat ölçülemedi: " + e.GetBaseException().Message); Show(new(false)); }
        finally { _check = null; }

        void Show(CheckView v) { _checkView = v; if (!_closing) Refresh(); }
        static string Text(Spot? s) => s is null ? "yok" : $"%{s.Loss:0.#} {s.Base}/{s.Typical}/{s.High} ms";
    }

    async Task FindAppsAsync()
    {
        if (_closing || _checkView is not { Running: false, AppsBusy: false } v) return;
        using var cts = _check = new();
        _checkView = v with { AppsBusy = true, Apps = null, AppsNote = null }; Refresh();
        try { v = v with { Apps = await AppUsage.MeasureAsync(_cfg.Port, cts.Token), AppsNote = null }; }
        catch (AppUsage.Refused) { v = v with { AppsNote = "İzin verilmedi, program listesi alınmadı." }; }
        catch (OperationCanceledException) { v = v with { AppsNote = "Ağ değişti, yeniden dene." }; }
        catch (Exception e) { Log("Program listesi alınamadı: " + e.GetBaseException().Message); v = v with { AppsNote = "Program listesi alınamadı." }; }
        finally { _check = null; }
        _checkView = v;
        if (_closing) return;
        Refresh();
        if (!_panel.Visible) { _checkUnseen = true; ShowPanel(); }     // izin penceresi paneli kapatır; sonuçla geri gelsin
    }

    /// <summary>Göstergeyi ayarlara uydurur.</summary>
    void ShowMeter()
    {
        if (_closing || !_cfg.PingMeter && !_cfg.LossMeter) { _meter?.Dispose(); _meter = null; return; }
        if (_meter != null) { _meter.Choose(_cfg.PingMeter, _cfg.LossMeter); return; }
        _meter = new Meter(() => { if ((DateTime.UtcNow - _panel.HiddenAt).TotalMilliseconds > 300) ShowPanel(); }, _cfg.PingMeter, _cfg.LossMeter);
        _ = MeasureAsync();
    }

    /// <summary>Panel ya da gösterge göründüğü sürece saniyede bir ölçer; ikisi de kapanınca durur.</summary>
    async Task MeasureAsync()
    {
        if (_link != null) return;
        var link = _link = new(); _stats = default;
        Task look = Task.CompletedTask;                    // sağlayıcı sorgusu uzarsa ping beklemesin
        try
        {
            for (int i = 0; !_closing && (_meter != null || _panel.Visible); i++)
            {
                var next = Task.Delay(1000);
                var provider = _provider ??= new(_dns);
                var stats = await Task.Run(link.StepAsync);
                if (_closing) return;
                _stats = stats; Show(provider);
                if (i % 4 == 0 && look.IsCompleted) look = LookAsync(provider);
                await next;
            }
        }
        catch (Exception e) { Log("Bağlantı ölçülemedi: " + e.GetBaseException().Message); }
        finally { _link = null; }

        async Task LookAsync(Provider p)
        {
            try { await Task.Run(() => p.RefreshAsync(CancellationToken.None)); } catch (Exception e) { Debug.WriteLine(e); }
            if (!_closing) Show(p);
        }

        void Show(Provider p)
        {
            if (p != _provider) return;                    // bu arada ağ değişmiş
            _meter?.Bind(_stats, p.Name, p.Ms);
            if (_panel.Visible) Refresh();
        }
    }

    // ---- güncelleme ----
    async Task CheckUpdateAsync(bool manual)
    {
        if (!Updater.Enabled || _updating || _closing) return;
        if (manual) { _updateNote = "Denetleniyor"; Refresh(); }
        try
        {
            _update = await Updater.CheckAsync(CancellationToken.None);
            _updateNote = _update is null ? "Güncel" : "Yeni sürüm var";
            _updateText = _update is null ? null : _updateFailed ? "Kurulamadı, yeniden dene" : $"Yeni sürüm hazır: {_update.Version}";
        }
        catch (Exception e) { Log("Güncelleme denetlenemedi: " + e.GetBaseException().Message); _updateNote = manual ? "Denetlenemedi" : ""; }
        if (_closing) return;
        // Elle denetleyen ya da paneli açık olan sonucu zaten görüyor; ona bildirim gelmez.
        if (_update?.Version.ToString() is { } found && (manual || _panel.Visible))
        {
            if (_cfg.NotifiedVersion != found) { _cfg.NotifiedVersion = found; Try(_cfg.Save); }
        }
        else if (_update != null && !_updateFailed && UpdateNotice.Due(_update.Version.ToString(), _cfg.NotifiedVersion, _cfg.NotifiedAt, DateTime.UtcNow))
        {
            _cfg.NotifiedVersion = _update.Version.ToString(); _cfg.NotifiedAt = DateTime.UtcNow; Try(_cfg.Save);
            Balloon($"Yeni sürüm hazır: {_update.Version}. Güncellemek için tıkla.", ToolTipIcon.Info);
        }
        Refresh();
#if DEBUG
        if (_update != null && Environment.GetEnvironmentVariable("HEKATE_OTOMATIK") == "1") await UpdateAsync();
#endif
    }

    async Task UpdateAsync()
    {
        if (_update is not { } m || _updating || _closing) return;
        _updating = true;
        try
        {
            _updateText = "İndiriliyor"; Refresh();
            int last = -1;
            await Updater.DownloadAndStartAsync(m, new Progress<int>(p => { if (p == last || !_updating) return; last = p; _updateText = $"İndiriliyor %{p}"; Refresh(); }), CancellationToken.None);
            Log($"{m.Version} kuruluyor");
            ExitThread();
        }
        catch (Exception e)
        {
            _updating = false;
            Log("Güncelleme yapılamadı: " + e.GetBaseException().Message);
            _updateText = e is UnauthorizedAccessException ? "Klasöre yazılamıyor, Hekate'yi taşı" : "Güncellenemedi, yeniden dene"; Refresh();
        }
    }

    void Balloon(string text, ToolTipIcon icon) => _tray.ShowBalloonTip(5000, "Hekate", text, icon);

    /// <summary>Günlük yalnızca bellekte tutulur, diske yazılmaz.</summary>
    void Log(string m)
    {
        lock (_log) { _log.Enqueue($"{DateTime.Now:HH:mm:ss}  {m}"); while (_log.Count > 400) _log.Dequeue(); }
        if (m.EndsWith(ProxyServer.AllFailedText, StringComparison.Ordinal)) OnAllFailed();
    }
    string LogText() { lock (_log) return string.Join(Environment.NewLine, _log); }

    // ---- kapanış ----
    void OnSessionEnding(object s, SessionEndingEventArgs e) => Try(() => { DiscordApp.Unlink(); SystemProxy.Restore(_cfg); Guard.ArmLogon(false); });

    protected override async void ExitThreadCore()
    {
        if (_closing) return;
        _closing = true; _check?.Cancel();
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        SystemEvents.SessionEnding -= OnSessionEnding;
        _quitWait.Unregister(null); _showWait.Unregister(null);
        _panel.Hide();
        ShowMeter();
        _netTimer.Dispose(); _linkTimer.Dispose(); _robloxTimer.Dispose(); _updateTimer.Dispose();
        try { await TurnOffAsync(); } catch (Exception e) { Debug.WriteLine(e); }
        Guard.Finish();
        _tray.Visible = false;
        _tray.Dispose();
        _dns.Dispose();
        _panel.Dispose();
        base.ExitThreadCore();
    }
}
