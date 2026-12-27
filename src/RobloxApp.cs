using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Hekate;

/// <summary>Bu bilgisayarda kurulu Roblox: kendi kurulumu, Bloxstrap gibi bir başlatıcı ya da Microsoft Store sürümü.</summary>
static class RobloxApp
{
    /// <summary>Deneme kipinde gerçek Roblox'a dokunulmaz (HEKATE_ROBLOX=1 ile özellikle istenmedikçe).</summary>
    static readonly bool Real = Program.Trial is null || Environment.GetEnvironmentVariable("HEKATE_ROBLOX") == "1";
    const string StorePackages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    public static bool Installed => Handler() != null || Player() != null || Store() != null;

    /// <summary>Kurulu Roblox'un kendi simgesi; yoksa null.</summary>
    public static Image? Logo()
    {
        try { using var i = (Player() ?? Handler()?.Exe) is { } exe ? Icon.ExtractIcon(exe, 0, 128) : null; return i?.ToBitmap(); }
        catch (Exception e) when (e is IOException or ArgumentException or Win32Exception or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Roblox Windows'un vekil ayarına bakmaz; yalnızca başlatılırken ortam değişkeniyle verilen adresi kullanır.
    /// Bu yüzden Hekate üzerinden gitmesi için onu bizim başlatmamız gerekir.
    /// </summary>
    static void Start(string exe, string args, int port)
    {
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        psi.Environment["HTTPS_PROXY"] = psi.Environment["HTTP_PROXY"] = $"http://127.0.0.1:{port}";
        psi.Environment["NO_PROXY"] = "localhost,127.0.0.1";
        Process.Start(psi)?.Dispose();
    }

    public static void Open(int port)
    {
        // Bizi kullanmadan açılmış, bağlanamayan Roblox varsa önce kapat.
        foreach (var p in Players()) using (p) if (Route(p.Id, port) == Way.Around) Close(p);
        // Kayıtlı bağlantı hem Roblox'un kendisini hem Bloxstrap gibi başlatıcıları doğru biçimde açar.
        if (Handler() is { } h) Start(h.Exe, h.Args.Replace("%1", "roblox-player:1+launchmode:app"), port);
        else if (Player() is { } exe) Start(exe, "--app", port);
        else if (Store() is { } id) Process.Start("explorer.exe", $@"shell:AppsFolder\{id}")?.Dispose();
    }

    static readonly HashSet<int> _done = [];
    static long _lastRescue = -60_000;

    /// <summary>
    /// Masaüstünden ya da tarayıcıdan açılan Roblox bizi atlar ve engele takılır. Yeni açılmışsa aynı komutla, adresimiz verilerek
    /// yeniden başlatılır. Eskiden beri açık olana dokunulmaz. Yeniden başlatıldıysa true döner.
    /// </summary>
    public static bool Rescue(int port, DateTime since)
    {
        if (!Real || Environment.IsPrivilegedProcess) return false;
        var all = Players();
        try
        {
            _done.IntersectWith(all.Select(p => p.Id));
            foreach (var p in all)
            {
                if (_done.Contains(p.Id)) continue;
                var way = Route(p.Id, port);
                if (way == Way.None) continue;                 // henüz bağlanmadı
                _done.Add(p.Id);
                // Yeniden başlatma işe yaramadıysa üst üste deneme.
                if (way == Way.Through || p.StartTime < since || (DateTime.Now - p.StartTime).TotalSeconds > 20 || Environment.TickCount64 - _lastRescue < 30_000) continue;
                if (Command(p.Id) is not { } c || c.Exe.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) continue;
                _lastRescue = Environment.TickCount64;
                Close(p);
                Start(c.Exe, c.Args, port);
                return true;
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { Debug.WriteLine(e); }     // bu arada kapandı
        finally { foreach (var p in all) p.Dispose(); }
        return false;
    }

    static Process[] Players() => Real ? Process.GetProcessesByName("RobloxPlayerBeta") : [];

    static void Close(Process p)
    {
        try { p.Kill(entireProcessTree: true); p.WaitForExit(3000); } catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException) { }
    }

    enum Way { None, Through, Around }

    /// <summary>Program internete bizim üzerimizden mi gidiyor, bizi atlayarak mı?</summary>
    static Way Route(int pid, int port)
    {
        bool around = false;
        foreach (bool v4 in new[] { true, false })
        {
            int size = 0, family = v4 ? 2 : 23, row = v4 ? 24 : 56;
            GetExtendedTcpTable(0, ref size, false, family, 5, 0);
            var buf = Marshal.AllocHGlobal(size += 4096);
            try
            {
                if (GetExtendedTcpTable(buf, ref size, false, family, 5, 0) != 0) continue;
                for (int i = 0, n = Marshal.ReadInt32(buf); i < n; i++)
                {
                    var at = buf + 4 + i * row;
                    if (Marshal.ReadInt32(at, row - 4) != pid || Marshal.ReadInt32(at, v4 ? 0 : 48) == 2) continue;       // 2: yalnızca dinliyor
                    var ip = new byte[v4 ? 4 : 16];
                    Marshal.Copy(at + (v4 ? 12 : 24), ip, 0, ip.Length);
                    int remote = IPAddress.NetworkToHostOrder(Marshal.ReadInt16(at, v4 ? 16 : 44)) & 0xFFFF;
                    if (!IPAddress.IsLoopback(new IPAddress(ip))) around |= remote == 443;
                    else if (remote == port) return Way.Through;
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        return around ? Way.Around : Way.None;
    }

    /// <summary>Programın yolu ve aldığı komut. Komutta oturum bilgisi olabilir: günlüğe yazılmaz.</summary>
    static (string Exe, string Args)? Command(int pid)
    {
        const int size = 65536 + 16;
        var h = OpenProcess(0x1000, false, pid);               // yalnızca sınırlı bilgi okuma
        if (h == 0) return null;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            var path = new char[1024]; int len = path.Length;
            if (!QueryFullProcessImageName(h, 0, path, ref len) || NtQueryInformationProcess(h, 60, buf, size, out _) != 0) return null;
            var line = Marshal.PtrToStringUni(Marshal.ReadIntPtr(buf, 8), (ushort)Marshal.ReadInt16(buf) / 2);
            return Split(line) is { } s ? (new string(path, 0, len), s.Args) : null;
        }
        finally { Marshal.FreeHGlobal(buf); CloseHandle(h); }
    }

    static (string Exe, string Args)? Split(string? line)
    {
        line = (line ?? "").Trim();
        int end = line.StartsWith('"') ? line.IndexOf('"', 1) + 1 : line.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) + 4;
        return end < 5 ? null : (line[..end].Trim('"'), line[end..].Trim());
    }

    [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(nint table, ref int size, bool order, int family, int kind, int reserved);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(nint process, int kind, nint info, int size, out int used);
    [DllImport("kernel32.dll")] static extern nint OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] static extern bool QueryFullProcessImageName(nint process, int flags, [Out] char[] path, ref int length);

    /// <summary>Tarayıcıdaki "Oyna" düğmesinin çalıştırdığı program.</summary>
    static (string Exe, string Args)? Handler()
    {
        if (!Real) return null;
        try
        {
            using var k = Registry.ClassesRoot.OpenSubKey(@"roblox-player\shell\open\command");
            return Split(k?.GetValue(null) as string) is { } c && c.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(c.Exe) ? c : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    static string? Player()
    {
        string[] roots = !Real ? [Program.Trial!] : [Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
        try
        {
            return roots.Select(r => Path.Combine(r, "Roblox", "Versions")).Where(Directory.Exists).SelectMany(Directory.GetDirectories)
                .Select(d => Path.Combine(d, "RobloxPlayerBeta.exe")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Microsoft Store sürümünün uygulama kimliği (aile adı!uygulama); yüklü değilse null.</summary>
    static string? Store()
    {
        if (!Real) return null;
        try
        {
            using var all = Registry.CurrentUser.OpenSubKey(StorePackages);
            foreach (var name in all?.GetSubKeyNames() ?? [])
            {   // ad_sürüm_mimari_kaynak_yayıncı
                if (!name.StartsWith("ROBLOXCORPORATION.ROBLOX", StringComparison.OrdinalIgnoreCase)) continue;
                using var k = all!.OpenSubKey(name);
                if (name.Split('_') is { Length: 5 } p) return $"{p[0]}_{p[4]}!{k?.GetSubKeyNames().FirstOrDefault() ?? "App"}";
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return null;
    }
}
