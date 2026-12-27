using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Hekate.Core;

namespace Hekate;

/// <summary>Bu bilgisayarda kurulu Discord ile ilgili işler.</summary>
static class DiscordApp
{
    static readonly string Root = Path.Combine(Program.Trial ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord");
    static readonly (string Process, string Settings)[] Editions = [.. new[] { "Discord", "DiscordPTB", "DiscordCanary" }.Select(n =>
        (Program.Trial is null ? n : "Deneme" + n, Path.Combine(Program.Trial ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), n.ToLowerInvariant(), "settings.json")))];

    public static bool Installed => File.Exists(Path.Combine(Root, "Update.exe"));

    /// <summary>Logo pakete eklenmez, kurulu Discord'un kendi simgesi kullanılır.</summary>
    public static Image? Logo()
    {
        try { using var i = new Icon(Path.Combine(Root, "app.ico"), 256, 256); return i.ToBitmap(); }
        catch (Exception e) when (e is IOException or ArgumentException or Win32Exception or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Kurulu Roblox'un kendi simgesi; yoksa null.</summary>
    public static Image? RobloxLogo()
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");
            if (!Directory.Exists(dir)) return null;
            var exe = Directory.EnumerateDirectories(dir).Select(d => Path.Combine(d, "RobloxPlayerBeta.exe")).Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            using var i = exe is null ? null : Icon.ExtractIcon(exe, 0, 128);
            return i?.ToBitmap();
        }
        catch (Exception e) when (e is IOException or ArgumentException or Win32Exception or UnauthorizedAccessException) { return null; }
    }

    static bool Running(string name)
    {
        var p = Process.GetProcessesByName(name);
        foreach (var x in p) x.Dispose();
        return p.Length > 0;
    }

    /// <summary>Açık Discord ayar dosyasını kendisi yönettiği için bağlama, kapandığında yapılır.</summary>
    public static void Link(int port)
    {
        foreach (var (name, file) in Editions)
            if (!DiscordLink.IsLinked(file, port) && !Running(name)) Try(() => DiscordLink.Apply(file, port));
    }

    public static void Unlink() { foreach (var (_, file) in Editions) Try(() => DiscordLink.Apply(file, null)); }

    static void Try(Action a)
    {
        try { a(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Debug.WriteLine(e); }
    }

    const string UpdaterTitle = "Discord Updater";   // Discord'un açılıştaki güncelleme penceresi

    /// <summary>
    /// Discord bizden önce açılıp güncelleme ekranında kaldı mı? O sırada ayarı okumuş olduğu için kendiliğinden kurtulamaz.
    /// Pencere gizliyse (simge durumunda başlatma) hidden true döner.
    /// </summary>
    public static bool StuckInUpdater(int port, out bool hidden)
    {
        hidden = false;
        var (name, file) = Editions[0];
        if (DiscordLink.IsLinked(file, port)) return false;
        var all = Process.GetProcessesByName(name);
        var ids = all.Select(p => (uint)p.Id).ToHashSet();
        foreach (var p in all) p.Dispose();
        if (ids.Count == 0) return false;
        bool found = false, visible = false;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint pid);
            if (!ids.Contains(pid)) return true;
            var t = new char[64];
            if (new string(t, 0, GetWindowText(h, t, t.Length)) != UpdaterTitle) return true;
            found = true; visible = IsWindowVisible(h);
            return false;
        }, 0);
        hidden = found && !visible;
        return found;
    }

    delegate bool EnumProc(nint h, nint l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, nint l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] static extern int GetWindowText(nint h, [Out] char[] s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);

    public static void Open(int port)
    {
        bool hidden = false;
        // Bağlanmadan önce açılıp güncelleme ekranında kalmış Discord'u yeniden başlat.
        if (StuckInUpdater(port, out hidden))
            foreach (var p in Process.GetProcessesByName(Editions[0].Process))
                using (p)
                    try { p.Kill(); p.WaitForExit(3000); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        Link(port);
        var launcher = Path.Combine(Root, "Discord.exe");
        // Yönetici olarak çalışıyorsak Discord'u Gezgin üzerinden normal yetkiyle başlat.
        var psi = Environment.IsPrivilegedProcess && File.Exists(launcher)
            ? new ProcessStartInfo("explorer.exe", $"\"{launcher}\"")
            : new ProcessStartInfo(Path.Combine(Root, "Update.exe"), "--processStart Discord.exe" + (hidden ? " --process-start-args=--start-minimized" : "")) { UseShellExecute = false };
        Process.Start(psi)?.Dispose();
    }
}
