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
        using var f = new FlyoutPanel { Toggle = () => { }, OpenDiscord = () => { }, ToggleDiscord = () => { }, ToggleRoblox = () => { }, ToggleAll = () => { }, EditSites = () => { }, ToggleAutostart = () => { }, ToggleTheme = () => { }, Quit = () => { }, InstallUpdate = () => { }, CheckUpdate = () => { }, DiscordLogo = DiscordApp.Logo(), RobloxLogo = DiscordApp.RobloxLogo() };
        (AppState S, bool Set, bool All)[] all = [(AppState.On, false, false), (AppState.Off, false, false), (AppState.Preparing, false, false), (AppState.Problem, false, false), (AppState.On, true, false), (AppState.Off, true, true)];
        foreach (bool dark in new[] { true, false })
        {
        var shots = all.Select(a => f.Preview(new(a.S, false, true, true, true, a.S == AppState.On, a.All, a.S == AppState.On ? "Yeni sürüm hazır: 2.0.0" : a.S == AppState.Off ? "İndiriliyor %42" : null, "Sürüm 1.9.0 · Güncel", dark), a.Set)).ToList();
        using var sheet = new Bitmap(shots.Sum(s => s.Width + 24), shots[0].Height + 150);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.DimGray); int x = 12;
            foreach (var s in shots) { g.DrawImage(s, x, 12, s.Width, s.Height); x += s.Width + 24; }
            x = 12; foreach (var st in Enum.GetValues<AppState>()) foreach (int z in new[] { 16, 32, 96 }) { using var i = IconArt.Render(z, st); g.DrawImage(i, x, shots[0].Height + 30, z, z); x += z + 14; }
        }
        sheet.Save(Path.Combine(dir, dark ? "panel.png" : "panel-acik.png"));
        }
        {   // tıklama ve klavye denemesi
            var log = new List<string>(); void Did(string n) => log.Add("    -> " + n);
            using var c = new FlyoutPanel { Toggle = () => Did("Toggle"), OpenDiscord = () => Did("OpenDiscord"), ToggleDiscord = () => Did("ToggleDiscord"), ToggleRoblox = () => Did("ToggleRoblox"), ToggleAll = () => Did("ToggleAll"), EditSites = () => Did("EditSites"), ToggleAutostart = () => Did("ToggleAutostart"), ToggleTheme = () => Did("ToggleTheme"), Quit = () => Did("Quit"), InstallUpdate = () => Did("Update"), CheckUpdate = () => Did("CheckUpdate") };
            c.Bind(new(AppState.On, false, true, false, true, true, false, "Yeni sürüm hazır: 2.0.0", "Sürüm 1.9.0 · Güncel")); c.TryKey(Keys.None);
            foreach (var (n, x, y) in new[] { ("ay", 160f, 172f), ("boşluk", 20f, 300f), ("çıkış", 290f, 28f), ("güncelle", 160f, 367f), ("ayarlara gir", 160f, 428f), ("sürüm", 160f, 444f), ("discord", 80f, 100f), ("discord aç", 220f, 105f), ("roblox", 280f, 160f), ("tümü", 100f, 215f), ("kendi", 100f, 265f), ("başlat", 100f, 350f), ("tema", 100f, 399f), ("alt boşluk", 160f, 463f), ("geri", 27f, 28f) }) { log.Add($"{n}:"); log.Add("  " + c.TryClick(x, y)); }
            foreach (var k in new[] { Keys.Tab, Keys.Enter, Keys.Tab, Keys.Enter, Keys.Tab, Keys.Tab, Keys.Space, Keys.Escape }) { log.Add($"[{k}]"); log.Add("  " + c.TryKey(k)); }
            File.WriteAllLines(Path.Combine(dir, "etkilesim.txt"), log);
        }
        using (var sf = new SitesForm("Kendi sitelerim", "Açılmasını istediğin siteler, her satıra bir tane", ["wattpad.com", "ornek.com"], false)) { sf.Opacity = 0; sf.ShowInTaskbar = false; sf.Show(); using var b = new Bitmap(sf.Width, sf.Height); sf.DrawToBitmap(b, new(Point.Empty, sf.Size)); b.Save(Path.Combine(dir, "siteler.png")); }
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
