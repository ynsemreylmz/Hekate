using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Hekate.Core;

/// <summary>
/// GoodbyeDPI'ın "--set-ttl" ve "--auto-ttl" yönteminin sürücüsüz karşılığı. Önce zararsız bir site adı taşıyan sahte veri
/// kısa ömürle (TTL) yola çıkar: engel onu görür, siteye varmadan düşer. Veri dosyadan gönderildiği için Windows
/// kaybolan paketi dosyanın o anki içeriğinden yeniden yollar; içerik bu arada gerçek veriyle değiştirilmiştir.
/// </summary>
public static class FakePacket
{
    public const int AutoTtl = -1, FarTtl = -2;
    /// <summary>Masaüstü Windows aynı anda iki dosya gönderimi yapar; sırayı burada beklemek bağlantı süresini yemez.</summary>
    static readonly SemaphoreSlim Slots = new(2);
    /// <summary>Gerçek veri bu sürede ulaşmadıysa engel sessizce yutuyordur; sırayı tıkamasın.</summary>
    static readonly TimeSpan AckTimeout = TimeSpan.FromSeconds(1.5);

    public static async Task<IDisposable> EnterAsync(CancellationToken ct) { await Slots.WaitAsync(ct); return new Slot(); }
    sealed class Slot : IDisposable { int _left; public void Dispose() { if (Interlocked.Exchange(ref _left, 1) == 0) Slots.Release(); } }

    public static async Task WaitAckAsync(Task sent, CancellationToken ct)
    {
        try { await sent.WaitAsync(AckTimeout, ct); }
        catch (TimeoutException) { throw new IOException("Gerçek veri ulaşmadı"); }
    }
    static readonly ConcurrentDictionary<IPAddress, int> Hops = new();

    /// <summary>Gerçek ClientHello'nun, site adı aynı uzunlukta zararsız bir adla değiştirilmiş kopyası. Ad yoksa null.</summary>
    public static byte[]? Build(byte[] hello)
    {
        if (!ClientHello.TryFindSni(hello, out int o, out int n)) return null;
        var f = (byte[])hello.Clone();
        var tail = ".w3.org"u8; if (n <= tail.Length) tail = ".org"u8; if (n <= tail.Length) tail = default;
        f.AsSpan(o, n).Fill((byte)'w');
        tail.CopyTo(f.AsSpan(o + n - tail.Length));
        return f;
    }

    /// <summary>Sahte veriyi yollar, yolda düşünce yerine gerçeği gitsin diye içeriği değiştirir.</summary>
    /// <returns>Karşı taraf gerçek veriyi alınca tamamlanır; geçici dosyayı da o zaman siler.</returns>
    public static async Task<Task> SendAsync(Socket s, ReadOnlyMemory<byte> fake, ReadOnlyMemory<byte> real, int ttl, CancellationToken ct)
    {
        if (fake.Length != real.Length) throw new ArgumentException("Uzunluklar aynı olmalı", nameof(fake));
        var file = new FileStream(Path.Combine(Path.GetTempPath(), $"hekate-{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        var acked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var e = new SocketAsyncEventArgs();
        Task sent;
        short old = s.Ttl;
        try
        {
            RandomAccess.Write(file.SafeFileHandle, fake.Span, 0);
            e.SendPacketsElements = [new SendPacketsElement(file, 0, fake.Length)];
#pragma warning disable CA1416 // yalnızca Windows'ta çalışır
            e.SendPacketsFlags = TransmitFileOptions.UseKernelApc | TransmitFileOptions.WriteBehind;
#pragma warning restore CA1416
            e.Completed += (_, x) => Done(x.SocketError);
            s.Ttl = (short)ttl;
            if (!s.SendPacketsAsync(e)) Done(e.SocketError);
            sent = Finish();
        }
        catch { e.Dispose(); file.Dispose(); throw; }
        // Windows dosya gönderimlerini sıraya koyabilir; içerik ancak sahte gerçekten çıktıktan sonra değişmeli.
        // Yeniden gönderim en erken ~300 ms sonradır, içerik ve ömür ondan önce düzelir.
        while (!sent.IsCompleted && BytesOut(s) < fake.Length) await Task.Delay(1, ct);
        try { RandomAccess.Write(file.SafeFileHandle, real.Span, 0); }
        catch (ObjectDisposedException) { }   // karşı taraf çoktan aldı ya da bağlantı koptu
        s.Ttl = old;
        return sent;

        void Done(SocketError err) { if (err == SocketError.Success) acked.TrySetResult(); else acked.TrySetException(new SocketException((int)err)); }
        async Task Finish() { try { await acked.Task; } finally { e.Dispose(); file.Dispose(); } }
    }

    /// <summary>Bağlantıda yola çıkan bayt sayısı (SIO_TCP_INFO, TCP_INFO_v0.BytesOut). Yöntem yeni açılmış bağlantıda kullanılır.</summary>
    static long BytesOut(Socket s)
    {
        var info = new byte[88];
        s.IOControl(unchecked((int)0xD8000027), new byte[4], info);
        return BitConverter.ToInt64(info, 48);
    }

    /// <summary>Sahte paketin engele ulaşıp siteye varmadan düşeceği ömür.</summary>
    public static async Task<int> TtlAsync(IPAddress ip, int wanted, CancellationToken ct)
    {
        if (wanted > 0) return wanted;
        int hops = await HopsAsync(ip, ct);
        return wanted == FarTtl ? FarFor(hops) : AutoFor(hops);
    }

    /// <summary>GoodbyeDPI'ın "--auto-ttl 1-4-10" hesabı; uzaklık bilinmiyorsa 3.</summary>
    public static int AutoFor(int hops)
    {
        if (hops < 3) return 3;
        int fake = hops - 4;
        if (fake < 4 && hops <= 9) fake = hops - 1 - (int)(3 * (hops / 10f));
        return Math.Min(fake, 10);
    }

    /// <summary>Engel uzaktaysa: siteden üç adım önce düşer. Uzaklık bilinmiyorsa 8.</summary>
    public static int FarFor(int hops) => hops < 5 ? 8 : hops - 3;

    /// <summary>Yanıtın kalan ömründen uzaklık (başlangıç 64, 128 ya da 255 olur). Anlaşılmıyorsa 0.</summary>
    public static int HopsFrom(int ttl) => ttl switch
    {
        > 34 and < 64 => 64 - ttl, > 98 and < 128 => 128 - ttl, > 225 and < 255 => 255 - ttl, _ => 0,
    };

    static async Task<int> HopsAsync(IPAddress ip, CancellationToken ct)
    {
        if (Hops.TryGetValue(ip, out int h)) return h;
        for (int i = 0; i < 2 && h == 0; i++)
            try
            {
                using var p = new Ping();
                var r = await p.SendPingAsync(ip, TimeSpan.FromMilliseconds(600), cancellationToken: ct);
                if (r.Status == IPStatus.Success) h = HopsFrom(r.Options?.Ttl ?? 0);
            }
            catch (Exception e) when (e is PingException or InvalidOperationException) { }
        if (h == 0) return 0;                    // ölçülemeyeni hatırlama
        if (Hops.Count > 2000) Hops.Clear();
        return Hops[ip] = h;
    }

    public static void Forget() => Hops.Clear();
}
