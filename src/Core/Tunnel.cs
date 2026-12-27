using System.Net;
using System.Net.Sockets;

namespace Hekate.Core;

public static class Tunnel
{
    public static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Bağlanır, ClientHello'yu verilen yöntemle yollar ve sunucunun ilk yanıtını bekler.
    /// Yanıt gelmezse / RST gelirse hata fırlatır; istemciye henüz veri gitmediği için yeniden denenebilir.
    /// </summary>
    public static async Task<(Socket Socket, byte[] First)> OpenAsync(
        IPAddress[] ips, int port, byte[] hello, Strategy strategy, CancellationToken ct, bool allowAlert = false)
    {
        var s = await ConnectAsync(ips, port, ct);
        try
        {
            using var slot = strategy.UsesFake ? await FakePacket.EnterAsync(ct) : null;
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(ReplyTimeout);
            await strategy.SendAsync(s, hello, to.Token);
            slot?.Dispose();
            var buf = new byte[65536];
            int n = 0;
            do
            {
                int k = await s.ReceiveAsync(buf.AsMemory(n), SocketFlags.None, to.Token);
                if (k == 0) throw new IOException("Sunucu yanıtı tamamlamadan kapattı");
                n += k;
                if (buf[0] == 0x15 && allowAlert) break;   // sitenin kendi TLS uyarısı, engel değil
                if (buf[0] != 0x16) throw new IOException("Beklenen TLS yanıtı gelmedi");
            } while (n < buf.Length && !ClientHello.ServerReplyComplete(buf.AsSpan(0, n)));
            return (s, buf[..n]);
        }
        catch { s.Dispose(); throw; }
    }

    public static async Task<Socket> ConnectAsync(IPAddress[] ips, int port, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var ip in ips.Take(3))
        {
            var s = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(TimeSpan.FromSeconds(4));
            try { await s.ConnectAsync(new IPEndPoint(ip, port), to.Token); return s; }
            catch (Exception e) { s.Dispose(); last = e; ct.ThrowIfCancellationRequested(); }
        }
        throw new IOException("Sunucuya bağlanılamadı", last);
    }
}
