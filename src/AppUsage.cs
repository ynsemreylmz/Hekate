using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using Hekate.Core;

namespace Hekate;

/// <summary>
/// "Hangi program kullanıyor?": Windows bu bilgiyi yalnızca yöneticiye verir. Hekate yönetici olmaz; bunun için ayrı, birkaç saniyelik bir yardımcı açar.
/// Yardımcı ölçer, sonucu tek yönlü bir borudan yollar ve kapanır. Dosya yazmaz, borudan hiçbir şey okumaz.
/// </summary>
static class AppUsage
{
    public const string Arg = "--ag-kullanimi";
    public const int Seconds = 8;
    const string Prefix = "hekate-ag-";
    const int Most = 64 * 1024;

    public sealed class Refused : Exception;

    /// <summary>Windows'un izin penceresini açar. Kullanıcı izin vermezse <see cref="Refused"/>.</summary>
    public static async Task<List<AppRate>> MeasureAsync(int proxyPort, CancellationToken ct)
    {
        string name = Prefix + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var helper = await Task.Run(() =>
        {
            try { return Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [Arg, name, $"{Environment.ProcessId}", $"{proxyPort}"]) { UseShellExecute = true, Verb = "runas" }); }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { throw new Refused(); }
        }, ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(Seconds + 20));
        try
        {
            await pipe.WaitForConnectionAsync(limit.Token);
            var buf = new byte[Most]; int n = 0;
            for (int got; n < buf.Length && (got = await pipe.ReadAsync(buf.AsMemory(n), limit.Token)) > 0;) n += got;
            var text = Encoding.UTF8.GetString(buf, 0, n);
            if (!text.StartsWith("tamam\n", StringComparison.Ordinal)) throw new IOException(text.Length is > 0 and < 200 ? text : "Yardımcı yanıt vermedi.");
            return NetUsage.Unpack(text[6..], Friendly);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("Ölçüm zamanında bitmedi."); }
    }

    /// <summary>Yönetici izniyle açılan yardımcı.</summary>
    public static void Help(string pipeName, string hekate, string port)
    {
        if (!pipeName.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(pipeName[Prefix.Length..], "N", out _) || !int.TryParse(hekate, out int pid) || !int.TryParse(port, out int proxy)) return;
        try
        {
            // Karşı taraf yalnızca kim olduğumuzu görebilsin, yönetici kimliğini kullanamasın.
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect(5000);
            string text;
            try
            {
                var use = new NetUsage(pid, proxy); var w = Stopwatch.StartNew();
                use.Listen(TimeSpan.FromSeconds(Seconds));
                text = "tamam\n" + NetUsage.Pack(use.Result.OrderByDescending(a => a.Down + a.Up).Take(100).Select(a => (NameOf(a.Pid), a)), Math.Min(w.Elapsed.TotalSeconds, Seconds));
            }
            catch (System.ComponentModel.Win32Exception e) { text = $"Windows ölçüme izin vermedi ({e.NativeErrorCode})."; }
            pipe.Write(Encoding.UTF8.GetBytes(text)); pipe.WaitForPipeDrain();
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { }
    }

    static string NameOf(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return "Kapanmış program"; }
    }

    /// <summary>"chrome" yerine "Google Chrome". Okunamazsa süreç adı kalır.</summary>
    static string Friendly(int pid, string name)
    {
        if (name is "System" or "svchost" or "Idle") return "Windows";
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.ProcessName == name && p.MainModule?.FileVersionInfo.FileDescription?.Trim() is { Length: > 0 and <= 40 } d) return d;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or FileNotFoundException) { }
        return name;
    }
}
