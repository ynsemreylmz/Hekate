using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Hekate;

/// <summary>Hekate yönetici olarak çalışmamalı: ondan açılan Discord da yönetici olur, bir açığı bütün bilgisayarı etkiler.</summary>
static class Elevation
{
    /// <summary>Yönetici olarak başlatıldıysa kendini masaüstünün normal izniyle yeniden açar. True dönerse bu kopya kapanmalıdır.</summary>
    public static bool StepDown()
    {
        // Kullanıcı hesabı denetimi kapalıysa ya da masaüstünün kendisi yöneticiyse inilecek daha düşük izin yoktur; döngüye girme.
        if (Read(Environment.ProcessId, 18) != 2) return false;                             // TokenElevationType: 2 = yükseltilmiş
        _ = GetWindowThreadProcessId(GetShellWindow(), out int shell);
        if (shell == 0 || Read(shell, 20) != 0) return false;                               // TokenElevation: 0 = yükseltilmemiş
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{Environment.ProcessPath}\"") { UseShellExecute = false });
            return p != null;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Sürecin izin bilgisi; okunamazsa -1.</summary>
    static int Read(int pid, int what)
    {
        nint process = OpenProcess(0x1000, false, pid), token = 0;
        try { return process != 0 && OpenProcessToken(process, 8, out token) && GetTokenInformation(token, what, out int v, 4, out _) ? v : -1; }
        finally { if (token != 0) CloseHandle(token); if (process != 0) CloseHandle(process); }
    }

    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("kernel32.dll")] static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(nint token, int what, out int value, int size, out int needed);
}
