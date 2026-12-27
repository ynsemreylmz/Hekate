using System.Diagnostics;
using System.Security.Cryptography;
using Hekate.Core;

namespace Hekate;

/// <summary>
/// GitHub'daki son sürüme bakar, kullanıcı onaylayınca indirir ve kurar. İmzası tutmayan ya da daha eski sürüm kurulmaz.
/// Kurulumu çalışan sürümün bir kopyası yapar; yeni sürüm açılmazsa eskisini geri koyar.
/// </summary>
static class Updater
{
    /// <summary>"kullanıcı/depo". Boşsa güncelleme kapalıdır.</summary>
    const string Repo = "ynsemreylmz/Hekate";
    const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAETaxU61ppbPYAYbf6j+JqTlQOuhtn/qb/Bc07aX7pGo1DGFk22hUzRv+uhVFO0ukiZPpsQ+xD16NiwTSHPI3lFg==";

#if DEBUG
    static readonly string? TestBase = Environment.GetEnvironmentVariable("HEKATE_GUNCELLEME");
    static string Key => Environment.GetEnvironmentVariable("HEKATE_ANAHTAR") ?? PublicKey;
    public static bool Enabled => TestBase != null || Repo.Length > 0;
    static string ManifestUrl => TestBase is null ? $"https://github.com/{Repo}/releases/latest/download/{UpdateManifest.FileName}" : TestBase + UpdateManifest.FileName;
    static string ExeUrl(Version v) => TestBase is null ? $"https://github.com/{Repo}/releases/download/v{v}/{UpdateManifest.ExeName}" : TestBase + UpdateManifest.ExeName;
#else
    static string Key => PublicKey;
    public static bool Enabled => Repo.Length > 0;
    static string ManifestUrl => $"https://github.com/{Repo}/releases/latest/download/{UpdateManifest.FileName}";
    static string ExeUrl(Version v) => $"https://github.com/{Repo}/releases/download/v{v}/{UpdateManifest.ExeName}";
#endif

    public static readonly Version Current = Version.Parse(FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).FileVersion!) is var v ? new(v.Major, v.Minor, v.Build) : null!;
    static readonly string Dir = Path.Combine(Settings.Dir, "guncelleme");
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "Hekate" } } };

    /// <returns>Daha yeni bir sürüm varsa künyesi, yoksa null.</returns>
    public static async Task<UpdateManifest?> CheckAsync(CancellationToken ct)
    {
        using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
        to.CancelAfter(TimeSpan.FromSeconds(30));
        using var res = await Http.GetAsync(ManifestUrl, HttpCompletionOption.ResponseHeadersRead, to.Token);
        res.EnsureSuccessStatusCode();
        await using var s = await res.Content.ReadAsStreamAsync(to.Token);
        var b = new byte[4096];
        int n = await s.ReadAtLeastAsync(b, b.Length, false, to.Token);
        var m = UpdateManifest.Read(System.Text.Encoding.UTF8.GetString(b, 0, n), Key);
        return m.Version > Current ? m : null;
    }

    /// <summary>İndirir, boyutunu ve özetini doğrular, kurulumu başlatır. Dönünce uygulama kapanmalıdır.</summary>
    public static async Task DownloadAndStartAsync(UpdateManifest m, IProgress<int> progress, CancellationToken ct)
    {
        var target = Environment.ProcessPath!;
        CheckWritable(Path.GetDirectoryName(target)!);
        Directory.CreateDirectory(Dir);
        string fresh = Path.Combine(Dir, "yeni.exe"), installer = Path.Combine(Dir, "kurucu.exe");
        using (var res = await Http.GetAsync(ExeUrl(m.Version), HttpCompletionOption.ResponseHeadersRead, ct))
        {
            res.EnsureSuccessStatusCode();
            await using var from = await res.Content.ReadAsStreamAsync(ct);
            await using var to = new FileStream(fresh, FileMode.Create, FileAccess.Write, FileShare.None);
            var b = new byte[1 << 17];
            long total = 0;
            for (int n; (n = await from.ReadAsync(b, ct)) > 0;)
            {
                if ((total += n) > m.Size) throw new CryptographicException("İndirilen dosya beklenenden büyük");
                await to.WriteAsync(b.AsMemory(0, n), ct);
                progress.Report((int)(total * 100 / m.Size));
            }
        }
        if (await Task.Run(() => UpdateManifest.HashFile(fresh), ct) != m.Sha256)
        {
            File.Delete(fresh);
            throw new CryptographicException("İndirilen dosya doğrulanamadı");
        }
        File.Copy(target, installer, true);
        Process.Start(new ProcessStartInfo(installer, ["--kur", $"{Environment.ProcessId}", target, fresh, m.Sha256]) { UseShellExecute = false, WorkingDirectory = Dir })!.Dispose();
    }

    static void CheckWritable(string dir)
    {
        try { using var f = new FileStream(Path.Combine(dir, $".hekate-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UnauthorizedAccessException("Hekate'nin bulunduğu klasöre yazılamıyor. Dosyayı başka bir klasöre taşı."); }
    }

    /// <summary>Kurucu süreç: eskisinin kapanmasını bekler, dosyayı değiştirir, yenisi açılmazsa geri alır.</summary>
    public static void Install(string pid, string target, string fresh, string sha, string appMutex)
    {
        try { using var old = Process.GetProcessById(int.Parse(pid)); if (!old.WaitForExit(30000)) return; }
        catch (ArgumentException) { }                      // çoktan kapanmış
        string temp = target + ".yeni", backup = target + ".eski", result = "--guncellendi";
        var home = Path.GetDirectoryName(target)!;
        try
        {
            File.Copy(fresh, temp, true);
            if (UpdateManifest.HashFile(temp) != sha) throw new CryptographicException();
            Retry(() => File.Move(target, backup, true));
            try { Retry(() => File.Move(temp, target)); } catch { File.Move(backup, target, true); throw; }
            using var p = Start(target, result, home);
            if (Opened(p, appMutex)) { Quiet(() => Retry(() => File.Delete(backup))); return; }
            Quiet(() => { p.Kill(); p.WaitForExit(5000); });
            Retry(() => File.Move(backup, target, true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or System.ComponentModel.Win32Exception)
        {
            Quiet(() => { if (File.Exists(backup)) File.Move(backup, target, true); });
        }
        Quiet(() => File.Delete(temp));
        Quiet(() => Start(target, "--guncellenemedi", home).Dispose());
    }

    static Process Start(string exe, string arg, string dir) => Process.Start(new ProcessStartInfo(exe, [arg]) { UseShellExecute = false, WorkingDirectory = dir })!;

    /// <summary>Yeni sürüm kilidini almış ve birkaç saniye ayakta kalmış mı?</summary>
    static bool Opened(Process p, string appMutex)
    {
        long up = 0;
        for (int i = 0; i < 150; i++)
        {
            if (p.WaitForExit(200)) return false;
            if (Mutex.TryOpenExisting(appMutex, out var m)) { m.Dispose(); if (++up >= 25) return true; }
        }
        return false;
    }

    static void Retry(Action a)
    {
        for (int i = 0; ; i++)
            try { a(); return; }
            catch (Exception e) when (i < 50 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(200); }
    }
    static void Quiet(Action a) { try { a(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { Debug.WriteLine(e); } }

    /// <summary>Önceki kurulumdan kalan dosyaları siler; kurucu hâlâ açıksa sonraki sefere kalır.</summary>
    public static void CleanUp() => Quiet(() => { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); });
}
