using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Hekate.Core;

/// <summary>İnternet sağlayıcısının adı ve sağlayıcının ağına (modemden sonraki ilk durağa) gecikme.</summary>
public sealed class Provider(SecureDns dns)
{
    static readonly Dictionary<int, string> Known = new()
    {
        [34984] = "Superonline", [16135] = "Turkcell", [9121] = "Türk Telekom", [47331] = "Türk Telekom", [20978] = "Türk Telekom Mobil",
        [15897] = "Vodafone", [8386] = "Vodafone Net", [12735] = "TurkNet", [47524] = "Türksat", [34296] = "Millenicom", [12978] = "D-Smart",
    };

    int _ttl;
    IPAddress? _hop;
    bool _answers;
    long _nextName, _nextHop;

    public string? Name { get; private set; }
    public int? Ms { get; private set; }

    /// <summary>Aynı anda yalnızca bir kez çağrılmalıdır. Bulunamayan bilgi boş kalır, hata vermez.</summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        await Task.WhenAll(RefreshNameAsync(ct), RefreshMsAsync());
    }

    async Task RefreshNameAsync(CancellationToken ct)
    {
        if (Name != null || Environment.TickCount64 < _nextName) return;
        _nextName = Environment.TickCount64 + 60_000;
        try
        {
            // Adresin son bölümü sorguya konmaz; sağlayıcıyı bulmaya ilk üçü yeter.
            var ip = (await dns.PublicIpAsync(ct)).GetAddressBytes();
            var origin = (await dns.TextAsync($"0.{ip[2]}.{ip[1]}.{ip[0]}.origin.asn.cymru.com", ct)).FirstOrDefault();
            if (origin is null || !int.TryParse(origin.Split('|')[0].Trim().Split(' ')[0], out int asn)) return;
            Name = Known.GetValueOrDefault(asn) ?? Clean((await dns.TextAsync($"AS{asn}.asn.cymru.com", ct)).FirstOrDefault());
        }
        catch (Exception e) when (e is IOException or HttpRequestException or FormatException or OperationCanceledException or ArgumentException or IndexOutOfRangeException) { }
    }

    /// <summary>"12735 | TR | ripencc | 1999-10-18 | ASTurkNet - TurkNet Iletisim Hizmetleri A.S., TR" -> "TurkNet Iletisim".</summary>
    public static string? Clean(string? record)
    {
        if (record?.Split('|') is not [_, _, _, _, var s, ..]) return null;
        s = s.Trim();
        if (s.LastIndexOf(", ", StringComparison.Ordinal) is > 0 and var c) s = s[..c];
        if (s.IndexOf(" - ", StringComparison.Ordinal) is >= 0 and var d) s = s[(d + 3)..];
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2);
        s = string.Join(' ', words).TrimEnd(',', '.');
        return s.Length is 0 ? null : s.Length > 28 ? s[..28] : s;
    }

    /// <summary>Yoldaki durak evin dışında mı? Sağlayıcılar kendi ağında özel adres de kullanır.</summary>
    public static bool Outside(IPAddress ip, int ttl)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        if (b is [192, 168, ..] or [169, 254, ..]) return false;
        return ttl > 1 || !(b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32);
    }

    async Task RefreshMsAsync()
    {
        if (_hop is null)
        {
            if (Environment.TickCount64 < _nextHop) return;
            _nextHop = Environment.TickCount64 + 30_000;
            for (int ttl = 1; ttl <= 5 && _hop is null; ttl++)
                if (await SendAsync(LinkMonitor.Outside, ttl) is { Ip: { } ip } && Outside(ip, ttl)) (_hop, _ttl) = (ip, ttl);
            if (_hop is null) return;
            _answers = (await SendAsync(_hop, 128)).Reached;
        }
        int? best = null;
        for (int i = 0; i < 3; i++)
        {
            var r = _answers ? await SendAsync(_hop, 128) : await SendAsync(LinkMonitor.Outside, _ttl);
            if ((_answers ? r.Reached : r.Ip != null) && (best is null || r.Ms < best)) best = r.Ms;
        }
        Ms = best;
    }

    internal static async Task<(IPAddress? Ip, bool Reached, int Ms)> SendAsync(IPAddress to, int ttl)
    {
        try
        {
            using var p = new Ping();
            var w = Stopwatch.StartNew();
            var r = await p.SendPingAsync(to, 800, new byte[32], new PingOptions(ttl, true));
            bool ok = r.Status == IPStatus.Success;
            return ok || r.Status is IPStatus.TtlExpired or IPStatus.TimeExceeded ? (r.Address, ok, ok ? (int)r.RoundtripTime : (int)w.ElapsedMilliseconds) : default;
        }
        catch (Exception e) when (e is PingException or InvalidOperationException) { return default; }
    }
}
