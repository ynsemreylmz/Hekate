using System.Net;
using System.Net.NetworkInformation;

namespace Hekate.Core;

/// <summary>
/// Süre sınırını kendisi tutan ping. Windows bir saniyenin altındaki sınırları yarım saniyelik adımlarla sayar: adımın hemen öncesinde
/// gönderilen ping birkaç ms sonra "süre doldu" olur ve yanıtı yoldayken kayıp görünür. Bu yüzden Windows'a uzun süre verilir.
/// </summary>
public static class Icmp
{
    const int SystemLimit = 4000;

    /// <returns>Yanıt; süresinde gelmediyse ya da gönderilemediyse null.</returns>
    public static async Task<PingReply?> SendAsync(IPAddress to, int limit, int ttl = 128)
    {
        var ping = SendAsync(to, ttl);
        return await Task.WhenAny(ping, Task.Delay(limit)) == ping ? await ping : null;
    }

    static async Task<PingReply?> SendAsync(IPAddress to, int ttl)
    {
        try { using var p = new Ping(); return await p.SendPingAsync(to, SystemLimit, new byte[32], new PingOptions(ttl, true)); }
        catch (Exception e) when (e is PingException or InvalidOperationException) { return null; }
    }
}
