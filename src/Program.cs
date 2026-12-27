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
        var name = @"Local\Hekate" + (Trial is null ? "" : "Deneme");
        if (args is ["--bekci-baslat", var app]) { Guard.Launch(app); return; }
        if (args is ["--bekci", var watched]) { Guard.Watch(watched, name + ".Tek"); return; }
        if (args is ["--temizle"]) { Guard.Clean(name + ".Tek"); return; }
        if (args is ["--kur", var oldPid, var target, var fresh, var sha]) { Updater.Install(oldPid, target, fresh, sha, name + ".Tek"); return; }
        using var mutex = new Mutex(false, name + ".Tek");
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Kapat");
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Goster");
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
        using var f = new FlyoutPanel { Toggle = () => { }, OpenDiscord = () => { }, ToggleDiscord = () => { }, ToggleRoblox = () => { }, ToggleAll = () => { }, EditSites = () => { }, ToggleAutostart = () => { }, ToggleTheme = () => { }, TogglePing = () => { }, ToggleLoss = () => { }, PickColor = _ => { }, Quit = () => { }, InstallUpdate = () => { }, CheckUpdate = () => { }, DiscordLogo = DiscordApp.Logo(), RobloxLogo = DiscordApp.RobloxLogo() };
        (AppState S, int Set, bool All)[] all = [(AppState.On, 0, false), (AppState.Off, 0, false), (AppState.Problem, 0, false), (AppState.On, 1, false), (AppState.Off, 1, true), (AppState.On, 2, false), (AppState.On, 3, false)];
        foreach (bool dark in new[] { true, false })
        {
        var shots = all.Select(a => f.Preview(new(a.S, false, true, true, true, a.S == AppState.On, a.All, a.S == AppState.On ? "Yeni sürüm hazır: 2.0.0" : a.S == AppState.Off ? "İndiriliyor %42" : null, "Sürüm 1.12.1 · Güncel", dark, true, true, "Superonline", 16, a.S == AppState.Problem ? null : 29), a.Set)).ToList();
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
            var marks = new List<string>(); using var sheet = new Bitmap(5 * 440, 4 * 345); using var g = Graphics.FromImage(sheet); g.Clear(Color.DimGray);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < Palette.All.Length; i++) for (int d = 0; d < 2; d++)
            {
                var q = Palette.All[i]; var t = Theme.Of(d == 0, q.Id); int k = 0;
                foreach (int page in new[] { 0, 3 }) { using var b = f.Preview(new(page == 0 && d == 1 ? AppState.Off : AppState.On, false, true, true, true, true, false, page == 0 ? "Yeni sürüm hazır: 2.0.0" : null, "Sürüm 1.12.1 · Güncel", d == 0, true, false, "Superonline", 16, 29, q.Id), page); g.DrawImage(b, i % 5 * 440 + k++ * 216 + 4, (i / 5 * 2 + d) * 345 + 4, 211, 330); }
                marks.Add($"{q.Name,-8} {(d == 0 ? "karanlık" : "açık    ")} yazı/kart {Palette.Contrast(t.Text, t.Card):0.0} soluk/kart {Palette.Contrast(t.Soft, t.Card):0.0} soluk/gök {Palette.Contrast(t.Soft, t.SkyBottom):0.0} sekme {Palette.Contrast(t.OnAccent, t.Accent):0.0} altın/kart {Palette.Contrast(t.Gold, t.Card):0.0} anahtar açık/kapalı {Palette.Contrast(t.Accent, t.Card):0.0}/{Palette.Contrast(t.Track, t.Card):0.0}");
            }
            sheet.Save(Path.Combine(dir, "renkler.png")); File.WriteAllLines(Path.Combine(dir, "okunaklilik.txt"), marks);
        }
        {   // tıklama ve klavye denemesi
            var log = new List<string>(); void Did(string n) => log.Add("    -> " + n);
            using var c = new FlyoutPanel { Toggle = () => Did("Toggle"), OpenDiscord = () => Did("OpenDiscord"), ToggleDiscord = () => Did("ToggleDiscord"), ToggleRoblox = () => Did("ToggleRoblox"), ToggleAll = () => Did("ToggleAll"), EditSites = () => Did("EditSites"), ToggleAutostart = () => Did("ToggleAutostart"), ToggleTheme = () => Did("ToggleTheme"), TogglePing = () => Did("TogglePing"), ToggleLoss = () => Did("ToggleLoss"), PickColor = c => Did("PickColor " + c), Quit = () => Did("Quit"), InstallUpdate = () => Did("Update"), CheckUpdate = () => Did("CheckUpdate") };
            c.Bind(new(AppState.On, false, true, false, true, true, false, "Yeni sürüm hazır: 2.0.0", "Sürüm 1.12.1 · Güncel")); c.TryKey(Keys.None);
            foreach (var (n, x, y) in new[] { ("ay", 160f, 176f), ("boşluk", 20f, 330f), ("çıkış", 290f, 28f), ("güncelle", 160f, 411f), ("ayarlara gir", 160f, 460f), ("discord", 80f, 130f), ("discord aç", 220f, 131f), ("roblox", 280f, 185f), ("tümü", 100f, 240f), ("kendi", 100f, 293f), ("site altı boş", 160f, 400f), ("sekme gösterge", 160f, 73f), ("ping", 100f, 130f), ("kayıp", 100f, 185f), ("eski roblox yeri boş", 100f, 240f), ("sekme genel", 260f, 73f), ("başlat", 100f, 130f), ("tema", 100f, 185f), ("mor", 159f, 235f), ("lacivert", 189f, 235f), ("mavi", 219f, 235f), ("turkuaz", 249f, 235f), ("yeşil", 279f, 235f), ("altın", 159f, 265f), ("turuncu", 189f, 265f), ("kırmızı", 219f, 265f), ("pembe", 249f, 265f), ("siyah", 279f, 265f), ("renk yazısı", 40f, 250f), ("sürüm", 160f, 312f), ("sekme siteler", 60f, 73f), ("geri", 27f, 28f) }) { log.Add($"{n}:"); log.Add("  " + c.TryClick(x, y)); }
            foreach (var k in new[] { Keys.Tab, Keys.Enter, Keys.Tab, Keys.Enter, Keys.Tab, Keys.Tab, Keys.Space, Keys.Escape }) { log.Add($"[{k}]"); log.Add("  " + c.TryKey(k)); }
            File.WriteAllLines(Path.Combine(dir, "etkilesim.txt"), log);
        }
        {   // görev çubuğu göstergesi, koyu ve açık çubukta
            (LinkStats S, bool Light)[] m = [(new(28, 0), false), (new(96, 2), false), (new(240, 12), false), (new(null, 100), false), (default, false), (new(28, 0), true), (new(96, 3), true), (new(999, 100), true)];
            using var b = new Bitmap(4 * 480, 2 * 200); using var g = Graphics.FromImage(b); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            for (int i = 0; i < m.Length; i++) { using var br = new SolidBrush(m[i].Light ? Color.FromArgb(238, 238, 242) : Color.FromArgb(32, 32, 34)); g.FillRectangle(br, i % 4 * 480, i / 4 * 200, 480, 200); using var d = Meter.Draw(m[i].S, new(118, 48), m[i].Light); g.DrawImage(d, i % 4 * 480 + 4, i / 4 * 200 + 4, 472, 192); }
            b.Save(Path.Combine(dir, "gosterge.png"));
        }
        using (var sf = new SitesForm("Kendi sitelerim", "Açılmasını istediğin siteler, her satıra bir tane", ["wattpad.com", "ornek.com"], Theme.Of(true, "yesil"))) { sf.Opacity = 0; sf.ShowInTaskbar = false; sf.Show(); using var b = new Bitmap(sf.Width, sf.Height); sf.DrawToBitmap(b, new(Point.Empty, sf.Size)); b.Save(Path.Combine(dir, "siteler.png")); }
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
