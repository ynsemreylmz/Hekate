using Hekate.Core;
using System.Diagnostics;

namespace Hekate;

static class Program
{
    /// <summary>Yalnızca Debug: ayarların yazılacağı deneme klasörü. Windows ve Discord ayarlarına dokunulmaz.</summary>
    public static string? Trial { get; private set; }

    [STAThread]
    static void Main(string[] args)
    {
#if DEBUG
        Trial = Environment.GetEnvironmentVariable("HEKATE_DENEME");
        if (args is ["--onizleme", var dir]) { Preview.Save(dir); return; }
#endif
        if (args is [AppUsage.Arg, var pipe, var pid, var port]) { AppUsage.Help(pipe, pid, port); return; }
        var name = @"Local\Hekate" + (Trial is null ? "" : "Deneme");
        if (args is ["--bekci-baslat", var app]) { Guard.Launch(app); return; }
        if (args is ["--bekci", var watched]) { Guard.Watch(watched, name + ".Tek"); return; }
        if (args is ["--temizle"]) { Guard.Clean(name + ".Tek"); return; }
        if (args is ["--kur", var oldPid, var target, var fresh, var sha]) { Updater.Install(oldPid, target, fresh, sha, name + ".Tek"); return; }
        if (args.Length == 0 && Trial is null && Elevation.StepDown()) return;
        Mutex mutex; EventWaitHandle quit, show;
        try { mutex = new(false, name + ".Tek"); quit = new(false, EventResetMode.AutoReset, name + ".Kapat"); show = new(false, EventResetMode.AutoReset, name + ".Goster"); }
        catch (UnauthorizedAccessException)
        {   // yönetici olarak açılmış bir kopya çalışıyor; normal izinle ona ulaşılamaz
            MessageBox.Show("Hekate zaten yönetici olarak açık. Önce saatin yanındaki simgesine sağ tıklayıp Çıkış'ı seç, sonra yeniden aç.", "Hekate", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var m1 = mutex; using var m2 = quit; using var m3 = show;
        bool first = Own(mutex, 0);
        if (args.Contains("--kapat")) { if (!first) quit.Set(); return; }
        if (!first)
        {
            if (Trial != null || !OtherVersionRunning()) { show.Set(); return; }
            quit.Set();                                    // eski sürüm düzgünce kapansın, yerini al
            if (!Own(mutex, 10000)) return;
        }
        CloseOldName();
        quit.Reset(); show.Reset();
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp(quit, show, args.FirstOrDefault()));
    }

    /// <summary>Uygulamanın eski adıyla (DPI Tepsi) çalışan sürümü düzgünce kapatır.</summary>
    static void CloseOldName()
    {
        var old = @"Local\DpiTepsi" + (Trial is null ? "" : "Deneme");
        for (int i = 0; i < 50 && Mutex.TryOpenExisting(old + ".Tek", out var m); i++)
        {
            m.Dispose();
            if (i == 0 && EventWaitHandle.TryOpenExisting(old + ".Kapat", out var e)) using (e) e.Set();
            Thread.Sleep(200);
        }
    }

    static bool Own(Mutex m, int ms) { try { return m.WaitOne(ms); } catch (AbandonedMutexException) { return true; } }

    static bool OtherVersionRunning()
    {
        foreach (var p in Process.GetProcesses())
            using (p)
                if (p.Id != Environment.ProcessId && p.ProcessName.StartsWith("Hekate", StringComparison.OrdinalIgnoreCase))
                    try { if (p.MainModule?.FileVersionInfo.FileVersion != FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion) return true; }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        return false;
    }
}

#if DEBUG
static class Preview
{
    public static void Save(string dir)
    {
        Directory.CreateDirectory(dir);
        ApplicationConfiguration.Initialize();
        using var f = new FlyoutPanel { Toggle = () => { }, OpenApp = _ => { }, ToggleApp = _ => { }, ToggleAll = () => { }, SaveSites = _ => { }, ToggleAutostart = () => { }, ToggleTheme = () => { }, TogglePing = () => { }, ToggleLoss = () => { }, StartCheck = () => { }, FindApps = () => { }, PickColor = _ => { }, Quit = () => { }, InstallUpdate = () => { }, CheckUpdate = () => { } };
        (AppState S, int Set, bool All)[] all = [(AppState.On, 0, false), (AppState.Off, 0, false), (AppState.Problem, 0, false), (AppState.On, 1, false), (AppState.Off, 1, true), (AppState.On, 2, false), (AppState.On, 3, false)];
        foreach (bool dark in new[] { true, false })
        {
        var shots = all.Select(a => f.Preview(new(a.S, false, true, a.All, a.S == AppState.On ? "Yeni sürüm hazır: 2.0.0" : a.S == AppState.Off ? "İndiriliyor %42" : null, "Sürüm 1.15.6 · Güncel", dark, true, true, "Superonline", 16, a.S == AppState.Problem ? null : 29), a.Set)).ToList();
        using var sheet = new Bitmap(shots.Sum(s => s.Width + 24), shots[0].Height + 150);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.DimGray); int x = 12;
            foreach (var s in shots) { g.DrawImage(s, x, 12, s.Width, s.Height); x += s.Width + 24; }
            x = 12; foreach (var st in Enum.GetValues<AppState>()) foreach (int z in new[] { 16, 32, 96 }) { using var i = IconArt.Render(z, st); g.DrawImage(i, x, shots[0].Height + 30, z, z); x += z + 14; }
        }
        sheet.Save(Path.Combine(dir, dark ? "panel.png" : "panel-acik.png"));
        }
        {   // bütün renkler: üstte karanlık, altta açık tema; ayrıca okunaklılık oranları
            var marks = new List<string>(); using var sheet = new Bitmap(6 * 440, 4 * 345); using var g = Graphics.FromImage(sheet); g.Clear(Color.DimGray);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < Palette.All.Length; i++) for (int d = 0; d < 2; d++)
            {
                var q = Palette.All[i]; var t = Theme.Of(d == 0, q.Id); int k = 0;
                foreach (int page in new[] { 0, 3 }) { using var b = f.Preview(new(page == 0 && d == 1 ? AppState.Off : AppState.On, false, true, false, page == 0 ? "Yeni sürüm hazır: 2.0.0" : null, "Sürüm 1.15.6 · Güncel", d == 0, true, false, "Superonline", 16, 29, q.Id), page); g.DrawImage(b, i % 6 * 440 + k++ * 216 + 4, (i / 6 * 2 + d) * 345 + 4, 211, 330); }
                marks.Add($"{q.Name,-8} {(d == 0 ? "karanlık" : "açık    ")} yazı/kart {Palette.Contrast(t.Text, t.Card):0.0} soluk/kart {Palette.Contrast(t.Soft, t.Card):0.0} soluk/gök {Palette.Contrast(t.Soft, t.SkyBottom):0.0} sekme {Palette.Contrast(t.OnAccent, t.Accent):0.0} altın/kart {Palette.Contrast(t.Gold, t.Card):0.0} anahtar açık/kapalı {Palette.Contrast(t.Accent, t.Card):0.0}/{Palette.Contrast(t.Track, t.Card):0.0}");
            }
            sheet.Save(Path.Combine(dir, "renkler.png")); File.WriteAllLines(Path.Combine(dir, "okunaklilik.txt"), marks);
        }
        {   // tıklama ve klavye denemesi
            var log = new List<string>(); void Did(string n) => log.Add("    -> " + n);
            using var c = new FlyoutPanel { Toggle = () => Did("Toggle"), OpenApp = id => Did("OpenApp " + id), ToggleApp = id => Did("ToggleApp " + id), ToggleAll = () => Did("ToggleAll"), SaveSites = l => Did("SaveSites " + string.Join(' ', l)), ToggleAutostart = () => Did("ToggleAutostart"), ToggleTheme = () => Did("ToggleTheme"), TogglePing = () => Did("TogglePing"), ToggleLoss = () => Did("ToggleLoss"), StartCheck = () => Did("StartCheck"), FindApps = () => Did("FindApps"), PickColor = c => Did("PickColor " + c), Quit = () => Did("Quit"), InstallUpdate = () => Did("Update"), CheckUpdate = () => Did("CheckUpdate") };
            c.Bind(new(AppState.On, false, false, false, "Yeni sürüm hazır: 2.0.0", "Sürüm 1.15.6 · Güncel") { Apps = FlyoutPanel.Sample(2) }); c.TryKey(Keys.None);
            foreach (var (n, x, y) in new[] { ("ay", 160f, 176f), ("boşluk", 20f, 330f), ("çıkış sorar", 290f, 28f), ("soruda ay basılmaz", 160f, 176f), ("çıkış sorar", 290f, 28f), ("kartın boşluğu", 160f, 350f), ("vazgeç", 80f, 450f), ("çıkış sorar", 290f, 28f), ("çık", 240f, 450f), ("dışına dokun", 160f, 100f), ("güncelle", 160f, 411f), ("ayarlara gir", 160f, 460f), ("discord satırı", 80f, 130f), ("discord aç", 264f, 131f), ("roblox aç", 264f, 185f), ("uygulamalar", 100f, 239f), ("discord kapat", 100f, 131f), ("roblox kapat", 280f, 185f), ("uygulamalar boş", 160f, 300f), ("uygulamalardan geri", 27f, 28f), ("tümü", 100f, 293f), ("kendi", 100f, 347f), ("site altı boş", 160f, 430f), ("sekme gösterge", 160f, 73f), ("ping", 100f, 130f), ("kayıp", 100f, 185f), ("sorun nerede", 100f, 252f), ("ölçerken program düğmesi yok", 160f, 335f), ("sorundan geri", 27f, 28f), ("sekme genel", 260f, 73f), ("başlat", 100f, 130f), ("tema", 100f, 185f), ("mor", 129f, 235f), ("lacivert", 159f, 235f), ("mavi", 189f, 235f), ("turkuaz", 219f, 235f), ("yeşil", 249f, 235f), ("altın", 279f, 235f), ("turuncu", 129f, 265f), ("kırmızı", 159f, 265f), ("pembe", 189f, 265f), ("siyah", 219f, 265f), ("liquid glass", 249f, 265f), ("renk boş köşe", 279f, 265f), ("renk yazısı", 40f, 250f), ("sürüm", 160f, 312f), ("sekme siteler", 60f, 73f), ("geri", 27f, 28f) }) { log.Add($"{n}:"); log.Add("  " + c.TryClick(x, y)); }
            foreach (var k in new[] { Keys.Tab, Keys.Enter, Keys.Tab, Keys.Enter, Keys.Tab, Keys.Tab, Keys.Space, Keys.Escape }) { log.Add($"[{k}]"); log.Add("  " + c.TryKey(k)); }
            c.Bind(new(AppState.On, false, false, false) { Apps = FlyoutPanel.Sample(12) }); c.TryKey(Keys.None); log.Add("[kalabalık liste]"); log.Add("  " + c.TryClick(160, 460));
            foreach (int w in new[] { 1, -1, -3, -50 }) log.Add($"  tekerlek {w}: {c.TryWheel(w)}");
            log.Add("  son satır (kendi): " + c.TryClick(100, 460)); log.Add("  üst satır yarım: " + c.TryClick(264, 100));
            for (int i = 0; i < 5; i++) c.TryKey(Keys.Tab); log.Add("  klavye başa döndürür: " + c.TryWheel(0));
            PanelView own = new(AppState.On, false, false, false) { Apps = FlyoutPanel.Sample(2) };
            c.Bind(own); log.Add("[kendi sitelerim]"); c.TryKey(Keys.Escape); c.TryWheel(50); log.Add("  aç: " + c.TryClick(100, 347));
            foreach (var t in new[] { "", "ornek", "https://www.Ornek.com/yol?x=1", "a.com, b.com\nörnek.com", "a.com yanlış b.com" })
            {
                log.Add($"  ekle '{t.Replace('\n', '|')}': " + c.TryAdd(t));
                if (log[^2].Contains("SaveSites")) c.Bind(own = own with { Sites = log[^2].Trim()[13..].Split(' ') });
            }
            log.Add("  yeniden aynı: " + c.TryAdd("ornek.com")); log.Add("  ilkini sil: " + c.TryClick(280, 154)); log.Add("  geri: " + c.TryKey(Keys.Escape));
            log.Add("[gerçek kutu]"); own = own with { Sites = [], Color = "gri" }; c.Bind(own); c.SaveSites = l => c.Bind(own = own with { Sites = l }); log.AddRange(c.TryBox(dir));
            File.WriteAllLines(Path.Combine(dir, "etkilesim.txt"), log);
        }
        {   // "Sorun nerede?" sayfası
            Spot ok(int ms) => new(150, 0, ms - 1, ms, ms + 1); Spot lossy(int ms) => new(150, 14, ms - 1, ms, ms + 8);
            LineReport R(double done, Spot? m, Spot? i, Spot? n, double down = 0) => new(done, m, i, n, down, 0, true, true);
            CheckView[] views = [new(true, R(.4, ok(1), ok(14), ok(28))), new(false, R(1, ok(1), ok(14), ok(28))), new(false, R(1, lossy(4), lossy(16), lossy(31))), new(false, R(1, ok(1), lossy(15), lossy(30)), AppsBusy: true),
                new(false, R(1, ok(1), new(150, 0, 14, 80, 190), new(150, 2, 28, 95, 210), 87), Apps: [new("Steam Client WebHelper", 9_800_000, 40_000), new("Google Chrome", 620_000, 90_000), new("Discord", 12_000, 11_000), new("Windows", 2000, 900)]), new(false, R(1, null, null, new(150, 9, 28, 30, 33)), AppsNote: "İzin verilmedi, program listesi alınmadı.")];
            using var b = new Bitmap(views.Length * 652, 2 * 1012); using var g = Graphics.FromImage(b); g.Clear(Color.DimGray);
            for (int i = 0; i < views.Length; i++) for (int d = 0; d < 2; d++) { using var s = f.Preview(new(AppState.On, false, true, false, Dark: d == 0, Provider: "Superonline", Color: d == 0 ? "mor" : "mavi") { Check = views[i] }, 4); g.DrawImage(s, i * 652 + 6, d * 1012 + 6, 640, 1000); }
            b.Save(Path.Combine(dir, "sorun.png"));
            using var yol = new Bitmap(Palette.All.Length * 200, 4 * 200); using var yg = Graphics.FromImage(yol); yg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            CheckView[] road = [views[0], new(false, R(1, ok(1), new(150, 0, 14, 80, 190), new(150, 2, 28, 95, 210), 87)), views[3] with { AppsBusy = false }];
            for (int i = 0; i < Palette.All.Length; i++) for (int d = 0; d < 4; d++) { using var s = f.Preview(new(AppState.On, false, true, false, Dark: d < 2, Provider: "Sağlayıcı", Color: Palette.All[i].Id) { Check = road[d % 2 == 0 ? 0 : i % 2 + 1] }, 4); yg.DrawImage(s, new Rectangle(i * 200, d * 200, 197, 197), new Rectangle(10, 110, 394, 394), GraphicsUnit.Pixel); }
            yol.Save(Path.Combine(dir, "yol.png"));
            using var cam = new Bitmap(6 * 652, 2 * 1012); using var cg = Graphics.FromImage(cam); cg.Clear(Color.DimGray);
            for (int i = 0; i < 6; i++) for (int d = 0; d < 2; d++) { using var s = f.Preview(new(i == 1 ? AppState.Off : AppState.On, false, true, false, i == 0 ? "Yeni sürüm hazır: 2.0.0" : null, "Sürüm 1.15.6 · Güncel", d == 0, true, false, "Superonline", 16, 29, "cam") { Check = views[3] with { AppsBusy = false } }, i < 2 ? 0 : i - 1); cg.DrawImage(s, i * 652 + 6, d * 1012 + 6, 640, 1000); }
            using var ask = new Bitmap(Palette.All.Length * 326, 6 * 506); using var ag = Graphics.FromImage(ask); ag.Clear(Color.DimGray); ag.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            int[] pages = [5, 0, 1]; for (int i = 0; i < Palette.All.Length; i++) for (int d = 0; d < 6; d++) { using var s = f.Preview(new(AppState.On, false, true, false, "Yeni sürüm hazır: 2.0.0", "", d % 2 == 0, Provider: "Superonline", ProviderMs: 16, InternetMs: 29, Color: Palette.All[i].Id), pages[d / 2]); ag.DrawImage(s, i * 326 + 3, d * 506 + 3, 320, 500); }
            ask.Save(Path.Combine(dir, "cikis.png"));
            using var ap = new Bitmap(8 * 326, 2 * 506); using var pg = Graphics.FromImage(ap); pg.Clear(Color.DimGray); pg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            (int Page, int N, Func<int, bool> On, string Color)[] sets = [(1, 2, i => true, "mor"), (6, 2, i => i == 0, "mor"), (1, 2, i => i == 0, "mor"), (1, 2, i => false, "mor"), (1, 12, i => true, "mavi"), (6, 12, i => i % 3 != 1, "mavi"), (1, 12, i => i < 5, "cam"), (6, 12, i => i < 5, "cam")];
            for (int i = 0; i < sets.Length; i++) for (int d = 0; d < 2; d++) { var z = sets[i]; using var s = f.Preview(new(AppState.On, false, true, false, Dark: d == 0, Color: z.Color) { Apps = FlyoutPanel.Sample(z.N, z.On) }, z.Page); pg.DrawImage(s, i * 326 + 3, d * 506 + 3, 320, 500); }
            ap.Save(Path.Combine(dir, "uygulamalar.png"));
            cam.Save(Path.Combine(dir, "cam.png"));
            File.WriteAllLines(Path.Combine(dir, "sure.txt"), new[] { "mor", "cam" }.SelectMany(c => new[] { 0, 1, 4 }.Select(n => $"{c} sayfa {n}: {f.Cost(c, n):0.0} ms")));
        }
        {   // görev çubuğu göstergesi, koyu ve açık çubukta
            (LinkStats S, bool Light)[] m = [(new(28, 0), false), (new(96, 2), false), (new(240, 12), false), (new(null, 100), false), (default, false), (new(28, 0), true), (new(96, 3), true), (new(999, 100), true)];
            using var b = new Bitmap(4 * 480, 2 * 200); using var g = Graphics.FromImage(b); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            for (int i = 0; i < m.Length; i++) { using var br = new SolidBrush(m[i].Light ? Color.FromArgb(238, 238, 242) : Color.FromArgb(32, 32, 34)); g.FillRectangle(br, i % 4 * 480, i / 4 * 200, 480, 200); using var d = Meter.Draw(m[i].S, new(118, 48), m[i].Light); g.DrawImage(d, i % 4 * 480 + 4, i / 4 * 200 + 4, 472, 192); }
            b.Save(Path.Combine(dir, "gosterge.png"));
        }
        {   // "Kendi sitelerim": her renkte dolu liste, sonra boş, hatalı, uzun ve hariç tutulanlar
            string[] few = ["wattpad.com", "ornek.com", "xn--rnek-4qa.com", "cok-uzun-bir-alt-alan-adi.ornek-site-adresi.com.tr"], many = [.. Enumerable.Range(1, 14).Select(i => $"site{i}.com")];
            using var b = new Bitmap(16 * 326, 2 * 506); using var g = Graphics.FromImage(b); g.Clear(Color.DimGray); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < 16; i++) for (int d = 0; d < 2; d++)
            {
                int k = i - Palette.All.Length; f.Type(k == 1 ? "ornek" : i % 2 == 0 ? "" : "ornek.net", k == 1 ? "Bu bir site adresi değil: ornek" : null);
                using var s = f.Preview(new(AppState.On, false, true, k == 3, Dark: d == 0, Color: k < 0 ? Palette.All[i].Id : "mor") { Sites = k switch { 0 => [], 2 => many, 3 => [], _ => few } }, 7); g.DrawImage(s, i * 326 + 3, d * 506 + 3, 320, 500);
            }
            b.Save(Path.Combine(dir, "siteler.png"));
        }
        WriteIco(Path.Combine(dir, "simge.ico"));
    }

    static void WriteIco(string path)
    {
        int[] sizes = [16, 20, 24, 32, 48, 64, 256];
        var png = sizes.Select(z => { using var b = IconArt.Render(z, AppState.On); var m = new MemoryStream(); b.Save(m, System.Drawing.Imaging.ImageFormat.Png); return m.ToArray(); }).ToList();
        using var w = new BinaryWriter(File.Create(path));
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int off = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++) { w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(png[i].Length); w.Write(off); off += png[i].Length; }
        foreach (var p in png) w.Write(p);
    }
}
#endif
