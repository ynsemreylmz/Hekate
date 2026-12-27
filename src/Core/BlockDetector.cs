using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Hekate.Core;

/// <summary>Engelleri tanır. Öğrendikleri yalnızca bellekte durur; gezilen siteler kaydedilmez.</summary>
public sealed class BlockDetector
{
    /// <summary>Türk Telekom'un engellenen siteler için verdiği adres. Diğerleri LearnAsync ile bulunur.</summary>
    volatile HashSet<IPAddress> _blockIps = [IPAddress.Parse("195.175.254.2")];
    readonly ConcurrentDictionary<string, byte> _blocked = new();

    public bool IsBlocked(string host) => _blocked.ContainsKey(host);
    public void MarkBlocked(string host) { if (_blocked.Count > 5000) _blocked.Clear(); _blocked[host] = 1; }
    public void Reset() => _blocked.Clear();
    public bool IsBlockPage(IPAddress[] ips) => ips.Any(_blockIps.Contains);

    /// <summary>Birbiriyle ilgisiz engelli sitelere sağlayıcı aynı adresi veriyorsa o adres engel sayfasıdır.</summary>
    public async Task LearnAsync(SecureDns dns, CancellationToken ct)
    {
        string[] unrelated = ["discord.com", "www.roblox.com", "www.wattpad.com"];
        var seen = await Task.WhenAll(unrelated.Select(async h =>
        {
            try
            {
                var real = await dns.ResolveAsync(h, ct);
                return (await Dns.GetHostAddressesAsync(h, ct)).Except(real).ToArray();
            }
            catch (Exception e) when (e is IOException or SocketException) { return []; }
        }));
        var found = seen.SelectMany(x => x).GroupBy(x => x).Where(g => g.Count() >= 2).Select(g => g.Key);
        _blockIps = [.. _blockIps, .. found];
    }

    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6SiteLocal;
        var b = ip.GetAddressBytes();
        return b[0] is 10 or 0 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 ||
               b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and <= 127;
    }
}
