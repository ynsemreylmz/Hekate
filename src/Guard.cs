using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace Hekate;

/// <summary>
/// Uygulama çökerse ya da zorla kapatılırsa Windows ve Discord ayarlarını geri alır.
/// Bekçi: ayrı bir süreç, uygulamanın kapanmasını bekler. Elektrik kesintisi için: oturum açılışında bir kez temizlik.
/// </summary>
static class Guard
{
    const string RunOnceName = "HekateTemizlik";
    static string RunOnceKey => Program.Trial is null ? @"Software\Microsoft\Windows\CurrentVersion\RunOnce" : @"Software\HekateDeneme";
    static string DoneName(int pid) => $@"Local\Hekate.Bekci.{pid}";

    // ---- uygulama tarafı ----
    static EventWaitHandle? _done;

    public static void Start()
    {
        _done = new(false, EventResetMode.ManualReset, DoneName(Environment.ProcessId));
        // Aracı süreç hemen çıkar; böylece bekçi uygulamanın alt süreci olmaz ve onunla birlikte sonlandırılmaz.
        using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--bekci-baslat", $"{Environment.ProcessId}"]) { UseShellExecute = false });
    }

    /// <summary>Temizlik zaten yapıldı, bekçi iş yapmadan çıksın.</summary>
    public static void Finish() => _done?.Set();

    public static void ArmLogon(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunOnceKey);
        if (on) k.SetValue(RunOnceName, $"\"{Environment.ProcessPath}\" --temizle"); else k.DeleteValue(RunOnceName, false);
    }

    // ---- bekçi tarafı ----
    public static void Launch(string pid) =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--bekci", pid]) { UseShellExecute = false })?.Dispose();

    public static void Watch(string pidText, string appMutex)
    {
        if (!int.TryParse(pidText, out int pid)) return;
        using var done = new EventWaitHandle(false, EventResetMode.ManualReset, DoneName(pid));
        try
        {
            using var app = Process.GetProcessById(pid);
            using var exited = new ProcessWait(app);
            if (WaitHandle.WaitAny([done, exited]) == 0) return;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }  // çoktan kapanmış
        if (!done.WaitOne(0)) Clean(appMutex);
    }

    /// <summary>Yeni bir Hekate açıldıysa ayarlar ona aittir, dokunma.</summary>
    public static void Clean(string appMutex)
    {
        if (Mutex.TryOpenExisting(appMutex, out var m)) { m.Dispose(); return; }
        DiscordApp.Unlink();
        try { SystemProxy.Restore(Settings.Load()); }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException) { return; } // kayıt kalsın, açılışta yeniden denensin
        ArmLogon(false);
    }

    sealed class ProcessWait : WaitHandle
    {
        public ProcessWait(Process p) => SafeWaitHandle = new(p.SafeHandle.DangerousGetHandle(), false);
    }
}
