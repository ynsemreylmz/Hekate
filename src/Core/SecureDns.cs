using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace Hekate.Core;

/// <summary>Şifreli DNS (DoH). Sunuculara IP ile bağlanır, sertifika doğrulanır; düz DNS'e geri düşmez.</summary>
public sealed class SecureDns : IDisposable
{
    static readonly string[] Servers =
        ["https://1.1.1.1/dns-query", "https://9.9.9.9/dns-query", "https://8.8.8.8/dns-query"];

    readonly HttpClient _http = new(new SocketsHttpHandler
    {
        UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(3), PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }) { Timeout = TimeSpan.FromSeconds(5), DefaultRequestVersion = HttpVersion.Version20 };

    readonly ConcurrentDictionary<string, (IPAddress[] Ips, long Until)> _cache = new();
    volatile int _preferred;

    public void Clear() => _cache.Clear();

    public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        if (_cache.TryGetValue(host, out var c) && c.Until > Environment.TickCount64) return c.Ips;
        Exception? last = null;
        int start = _preferred;
        for (int i = 0; i < Servers.Length; i++)
        {
            int n = (start + i) % Servers.Length;
            try
            {
                var (ips, ttl) = await QueryAsync(Servers[n], host, 1, ct);
                if (ips.Length == 0) (ips, ttl) = await QueryAsync(Servers[n], host, 28, ct);
                if (ips.Length == 0) continue;
                _preferred = n;
                if (_cache.Count > 2000) _cache.Clear();
                _cache[host] = (ips, Environment.TickCount64 + Math.Clamp(ttl, 30, 600) * 1000L);
                return ips;
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { last = e; }
        }
        throw new IOException("Güvenli DNS yanıt vermedi: " + host, last);
    }

    /// <summary>Alan adının TXT kayıtları.</summary>
    public async Task<List<string>> TextAsync(string host, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var server in Servers)
            try { return ParseText(await SendAsync(server, host, 16, ct)); }
            catch (Exception e) when (!ct.IsCancellationRequested) { last = e; }
        throw new IOException("Güvenli DNS yanıt vermedi: " + host, last);
    }

    /// <summary>İnternetteki adresimiz; DNS sunucumuz Cloudflare'e sorulur.</summary>
    public async Task<IPAddress> PublicIpAsync(CancellationToken ct)
    {
        var text = await _http.GetStringAsync("https://1.1.1.1/cdn-cgi/trace", ct);
        var line = text.Split('\n').FirstOrDefault(l => l.StartsWith("ip=", StringComparison.Ordinal)) ?? throw new FormatException("Adres yok");
        var ip = IPAddress.Parse(line[3..].Trim());
        return ip.AddressFamily == AddressFamily.InterNetwork ? ip : throw new FormatException("IPv4 değil");
    }

    async Task<(IPAddress[], int)> QueryAsync(string server, string host, ushort type, CancellationToken ct) => Parse(await SendAsync(server, host, type, ct), type);

    async Task<byte[]> SendAsync(string server, string host, ushort type, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, server) { Content = new ByteArrayContent(BuildQuery(host, type)) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
        req.Headers.Accept.Add(new("application/dns-message"));
        using var res = await _http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsByteArrayAsync(ct);
    }

    public static byte[] BuildQuery(string host, ushort type)
    {
        var ms = new MemoryStream();
        ms.Write([0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0]);
        foreach (var label in host.TrimEnd('.').Split('.'))
        {
            var b = Encoding.ASCII.GetBytes(label);
            if (b.Length is 0 or > 63) throw new FormatException("Geçersiz alan adı");
            ms.WriteByte((byte)b.Length); ms.Write(b);
        }
        ms.Write([0, (byte)(type >> 8), (byte)type, 0, 1]);
        return ms.ToArray();
    }

    public static (IPAddress[] Ips, int Ttl) Parse(byte[] m, ushort type)
    {
        if (m.Length < 12) throw new FormatException("Kısa DNS yanıtı");
        if ((m[3] & 15) is not (0 or 3)) throw new IOException("DNS hata kodu " + (m[3] & 15));
        int qd = U16(m, 4), an = U16(m, 6), p = 12, ttl = 600;
        for (int i = 0; i < qd; i++) p = SkipName(m, p) + 4;
        var ips = new List<IPAddress>();
        for (int i = 0; i < an; i++)
        {
            p = SkipName(m, p);
            int t = U16(m, p), len = U16(m, p + 8);
            uint rttl = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p + 4));
            p += 10;
            if (p + len > m.Length) throw new FormatException("Bozuk DNS yanıtı");
            if (t == type && len == (type == 1 ? 4 : 16))
            {
                ips.Add(new IPAddress(m.AsSpan(p, len)));
                ttl = (int)Math.Min((uint)ttl, rttl);
            }
            p += len;
        }
        return ([.. ips], ttl);
    }

    public static List<string> ParseText(byte[] m)
    {
        if (m.Length < 12) throw new FormatException("Kısa DNS yanıtı");
        int qd = U16(m, 4), an = U16(m, 6), p = 12;
        for (int i = 0; i < qd; i++) p = SkipName(m, p) + 4;
        var texts = new List<string>();
        for (int i = 0; i < an; i++)
        {
            p = SkipName(m, p);
            if (p + 10 > m.Length) throw new FormatException("Bozuk DNS yanıtı");
            int t = U16(m, p), end = p + 10 + U16(m, p + 8);
            p += 10;
            if (end > m.Length) throw new FormatException("Bozuk DNS yanıtı");
            if (t == 16)
            {
                var s = new StringBuilder();
                for (int q = p; q < end; q += m[q] + 1) s.Append(Encoding.UTF8.GetString(m, q + 1, Math.Min(m[q], end - q - 1)));
                texts.Add(s.ToString());
            }
            p = end;
        }
        return texts;
    }

    static int U16(byte[] m, int p) => BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(p, 2));

    static int SkipName(byte[] m, int p)
    {
        while (true)
        {
            if (p >= m.Length) throw new FormatException("Bozuk DNS adı");
            int l = m[p];
            if (l == 0) return p + 1;
            if ((l & 0xC0) == 0xC0) return p + 2;
            p += l + 1;
        }
    }

    public void Dispose() => _http.Dispose();
}
