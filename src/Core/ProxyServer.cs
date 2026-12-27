using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Hekate.Core;

/// <summary>Yalnızca 127.0.0.1'i dinleyen HTTP CONNECT vekili. Şifreli içeriği çözmez.</summary>
public sealed class ProxyServer(SecureDns dns, Selector selector, BlockDetector detector, Func<SiteList> sites, Action<string> log) : IAsyncDisposable
{
    public const string AllFailedText = "denenen yöntemlerle açılamadı";
    const int MaxClients = 4096, MaxHeader = 16384;
    /// <summary>Yalnızca testlerde kullanılır.</summary>
    public static Action<string>? Diagnostic { get; set; }

    readonly SemaphoreSlim _slots = new(MaxClients);
    readonly CancellationTokenSource _cts = new();
    TcpListener? _listener;
    Task? _loop;

    public int Port { get; private set; }

    public void Start(int preferredPort)
    {
        try { _listener = Listen(preferredPort); }
        catch (SocketException) { _listener = Listen(0); }
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = AcceptLoop(_listener);
    }

    static TcpListener Listen(int port)
    {
        var l = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        l.Start(256);
        return l;
    }

    async Task AcceptLoop(TcpListener l)
    {
        while (!_cts.IsCancellationRequested)
        {
            Socket c;
            try { await _slots.WaitAsync(_cts.Token); }
            catch (OperationCanceledException) { return; }
            try { c = await l.AcceptSocketAsync(_cts.Token); }
            catch (Exception e)
            {
                _slots.Release();
                if (_cts.IsCancellationRequested) return;
                log("Dinleyici hatası: " + e.Message);
                await Task.Delay(200);
                continue;
            }
            _ = Task.Run(async () =>
            {
                try { using (c) await HandleAsync(c, _cts.Token); }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or FormatException) { }
                catch (Exception e) { log("Beklenmeyen hata: " + e.Message); }
                finally { _slots.Release(); }
            });
        }
    }

    async Task HandleAsync(Socket c, CancellationToken ct)
    {
        c.NoDelay = true;
        var r = new Reader(c);
        string? head;
        using (var to = Timeout(ct, 15)) head = await r.ReadHeaderAsync(MaxHeader, to.Token);
        if (head is null) return;
        var parts = head.Split("\r\n")[0].Split(' ');
        if (parts.Length != 3) { await Reply(c, "400 Bad Request", ct); return; }

        if (parts[0] != "CONNECT") { await HandleHttpAsync(c, parts, head, ct); return; }

        if (!TryHostPort(parts[1], out var host, out int port)) { await Reply(c, "400 Bad Request", ct); return; }

        var list = sites();
        bool chosen = list.Contains(host);
        if (!chosen && (port != 443 || !list.ShouldDetect(host))) { await RawAsync(r, c, host, port, ct); return; }

        if (!chosen && !detector.IsBlocked(host))
        {
            IPAddress[] sys;
            try { sys = await SystemResolveAsync(host, ct); }
            catch (SocketException) { await Reply(c, "502 Bad Gateway", ct); return; } // olmayan adı dışarıya sorma
            if (sys.Any(BlockDetector.IsPrivate)) { await RawAsync(r, c, host, port, ct, sys); return; }
            await Established(c, ct);
            var h = await ReadHelloAsync(r, ct);
            if (h is null) { using var raw = await Tunnel.ConnectAsync(sys, port, ct); await PipeAsync(r, c, raw, ct); return; }
            if (!detector.IsBlockPage(sys))
            {
                try
                {
                    // Önce hiç değiştirmeden dene; engelsiz sitelerde iş burada biter.
                    var (up, first) = await Tunnel.OpenAsync(sys, port, h, Strategy.Direct, ct, allowAlert: true);
                    using (up) { await SendAll(c, first, ct); await PipeAsync(r, c, up, ct); }
                    return;
                }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException)
                {
                    ct.ThrowIfCancellationRequested();
                    if (e is Relayed) return;
                }
            }
            await BypassAsync(r, c, host, port, h, 3, chosen, ct);
            return;
        }

        try { await dns.ResolveAsync(host, ct); }
        catch (IOException e) { log(e.Message); await Reply(c, "502 Bad Gateway", ct); return; }
        await Established(c, ct);
        var hello = await ReadHelloAsync(r, ct);
        if (hello is null)
        {
            using var raw = await Tunnel.ConnectAsync(await dns.ResolveAsync(host, ct), port, ct);
            await PipeAsync(r, c, raw, ct);
            return;
        }
        await BypassAsync(r, c, host, port, hello, 5, chosen, ct);
    }

    static async Task<byte[]?> ReadHelloAsync(Reader r, CancellationToken ct)
    {
        using var to = Timeout(ct, 15);
        return await r.ReadTlsRecordAsync(to.Token);
    }

    static async Task<IPAddress[]> SystemResolveAsync(string host, CancellationToken ct) =>
        [.. (await Dns.GetHostAddressesAsync(host, ct)).OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)];

    /// <summary>Müdahalesiz bağlantı: normal DNS, değiştirilmemiş veri.</summary>
    static async Task RawAsync(Reader r, Socket c, string host, int port, CancellationToken ct, IPAddress[]? ips = null)
    {
        Socket up;
        try { up = await Tunnel.ConnectAsync(ips ?? await SystemResolveAsync(host, ct), port, ct); }
        catch (Exception e) when (e is SocketException or IOException) { await Reply(c, "502 Bad Gateway", ct); return; }
        using (up) { await Established(c, ct); await PipeAsync(r, c, up, ct); }
    }

    async Task BypassAsync(Reader r, Socket c, string host, int port, byte[] hello, int tries, bool chosen, CancellationToken ct)
    {
        var ips = await dns.ResolveAsync(host, ct);
        bool legacy = ClientHello.IsLegacy(hello);
        var key = Selector.Key(host, legacy);
        foreach (var st in selector.Order(host, legacy).Take(tries))
        {
            try
            {
                var (up, first) = await Tunnel.OpenAsync(ips, port, hello, st, ct);
                using (up)
                {
                    selector.Success(key, st);
                    if (!chosen) detector.MarkBlocked(host);
                    await SendAll(c, first, ct);
                    await PipeAsync(r, c, up, ct);
                }
                return;
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                if (e is Relayed) return;
                selector.Failure(key, st);
                if (chosen) log($"{host}{(legacy ? " (TLS 1.2)" : "")}: \"{st.Name}\" olmadı, sıradaki deneniyor");
            }
        }
        if (chosen) log($"{host}: {AllFailedText}");
    }

    /// <summary>Aktarım başladıktan sonra koptu; yeniden denenmez.</summary>
    sealed class Relayed : IOException;

    async Task HandleHttpAsync(Socket c, string[] parts, string head, CancellationToken ct)
    {
        // Host denetimi: dış bir web sitesi DNS hilesiyle site listesini okuyamasın.
        if (parts[0] == "GET" && parts[1].StartsWith("/proxy.pac", StringComparison.Ordinal) && LocalHost(head))
        {
            var body = Encoding.ASCII.GetBytes(sites().BuildPac(Port));
            await SendAll(c, Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\n" +
                $"Cache-Control: no-store\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), ct);
            await SendAll(c, body, ct);
            c.Shutdown(SocketShutdown.Send);
            return;
        }
        if (parts[0] == "GET" && LocalHost(head) && DiscordLink.TryMap(parts[1], out var target, out bool manifest))
        {
            await ServeDiscordAsync(c, target, manifest, head, ct);
            return;
        }
        // Şifresiz http:// istekleri https:// adresine yönlendirilir.
        if (Uri.TryCreate(parts[1], UriKind.Absolute, out var u) && u.Scheme == "http" && u.IsDefaultPort && sites().Contains(u.IdnHost))
            await Reply(c, "307 Temporary Redirect", ct, $"Location: https://{u.IdnHost}{u.PathAndQuery}\r\n");
        else await Reply(c, "403 Forbidden", ct);
    }

    bool LocalHost(string head) => head.Contains($"\r\nHost: 127.0.0.1:{Port}\r\n", StringComparison.OrdinalIgnoreCase);

    async Task ServeDiscordAsync(Socket c, Uri target, bool manifest, string head, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, target);
        foreach (var line in head.Split("\r\n").Skip(1))
            if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase))
                req.Headers.TryAddWithoutValidation(line[..line.IndexOf(':')], line[(line.IndexOf(':') + 1)..].Trim());
        HttpResponseMessage res;
        try { res = await Http().SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log("Discord güncellemesine ulaşılamadı: " + e.GetBaseException().Message);
            await Reply(c, "502 Bad Gateway", ct);
            return;
        }
        using (res)
        {
            byte[]? text = manifest ? Encoding.UTF8.GetBytes(DiscordLink.RewriteManifest(await res.Content.ReadAsStringAsync(ct), Port)) : null;
            var h = new StringBuilder($"HTTP/1.1 {(int)res.StatusCode} {res.StatusCode}\r\nConnection: close\r\n");
            if (res.Content.Headers.ContentType is { } type) h.Append($"Content-Type: {type}\r\n");
            if (res.Content.Headers.ContentRange is { } range) h.Append($"Content-Range: {range}\r\n");
            if ((text?.Length ?? res.Content.Headers.ContentLength) is { } len) h.Append($"Content-Length: {len}\r\n");
            await SendAll(c, Encoding.ASCII.GetBytes(h.Append("\r\n").ToString()), ct);
            if (text != null) await SendAll(c, text, ct);
            else
            {
                using var body = await res.Content.ReadAsStreamAsync(ct);
                var buf = new byte[65536];
                int n;
                while ((n = await body.ReadAsync(buf, ct)) > 0) await SendAll(c, buf.AsMemory(0, n), ct);
            }
            c.Shutdown(SocketShutdown.Send);
        }
    }

    HttpClient? _http;
    /// <summary>Kendi vekilimiz üzerinden çıkar; böylece yöntem seçimi ve sertifika doğrulaması aynen uygulanır.</summary>
    HttpClient Http() => _http ??= new(new SocketsHttpHandler
    {
        Proxy = new WebProxy($"http://127.0.0.1:{Port}"), AllowAutoRedirect = false,
    }) { Timeout = TimeSpan.FromSeconds(40) };

    /// <summary>Aktarım başladıktan sonraki kopmalar yöntemin hatası sayılmaz.</summary>
    static async Task PipeAsync(Reader r, Socket c, Socket up, CancellationToken ct)
    {
        try
        {
            if (r.TakeBuffered() is { Length: > 0 } extra) await SendAll(up, extra, ct);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var a = Copy(c, up, stop.Token);
            var b = Copy(up, c, stop.Token);
            var done = await Task.WhenAny(a, b);
            // Bir yön düzgün kapandıysa diğerine bitirmesi için süre ver; hata varsa ikisini de kes.
            if (done.IsCompletedSuccessfully) stop.CancelAfter(TimeSpan.FromSeconds(60)); else stop.Cancel();
            await Task.WhenAll(a, b);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            Diagnostic?.Invoke($"aktarım koptu: {e.GetBaseException().Message}");
            throw new Relayed();
        }
    }

    static async Task Copy(Socket from, Socket to, CancellationToken ct)
    {
        var buf = new byte[32768];
        int n;
        while ((n = await from.ReceiveAsync(buf, SocketFlags.None, ct)) > 0) await SendAll(to, buf.AsMemory(0, n), ct);
        to.Shutdown(SocketShutdown.Send);
    }

    static async Task SendAll(Socket s, ReadOnlyMemory<byte> d, CancellationToken ct)
    {
        while (d.Length > 0) d = d[await s.SendAsync(d, SocketFlags.None, ct)..];
    }

    static Task Established(Socket c, CancellationToken ct) => SendAll(c, "HTTP/1.1 200 Connection established\r\n\r\n"u8.ToArray(), ct);

    static async Task Reply(Socket c, string status, CancellationToken ct, string extra = "")
    {
        await SendAll(c, Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n{extra}Content-Length: 0\r\nConnection: close\r\n\r\n"), ct);
        c.Shutdown(SocketShutdown.Send);
    }

    static CancellationTokenSource Timeout(CancellationToken ct, int sec)
    {
        var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(TimeSpan.FromSeconds(sec));
        return t;
    }

    static bool TryHostPort(string s, out string host, out int port)
    {
        host = ""; port = 0;
        int i = s.LastIndexOf(':');
        if (i <= 0 || !int.TryParse(s.AsSpan(i + 1), out port) || port is < 1 or > 65535) return false;
        host = s[..i].Trim('[', ']').ToLowerInvariant();
        return Uri.CheckHostName(host) != UriHostNameType.Unknown;
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener?.Stop();
        _http?.Dispose();
        if (_loop != null) await _loop;
    }

    sealed class Reader(Socket s)
    {
        byte[] _b = new byte[4096];
        int _n;

        async Task<bool> FillAsync(CancellationToken ct)
        {
            if (_n == _b.Length) Array.Resize(ref _b, _b.Length * 2);
            int n = await s.ReceiveAsync(_b.AsMemory(_n), SocketFlags.None, ct);
            _n += n;
            return n > 0;
        }

        byte[] Take(int n)
        {
            var r = _b[..n];
            Buffer.BlockCopy(_b, n, _b, 0, _n - n);
            _n -= n;
            return r;
        }

        public byte[] TakeBuffered() => Take(_n);

        public async Task<string?> ReadHeaderAsync(int max, CancellationToken ct)
        {
            while (true)
            {
                int i = _b.AsSpan(0, _n).IndexOf("\r\n\r\n"u8);
                if (i >= 0) return Encoding.ASCII.GetString(Take(i + 4));
                if (_n >= max || !await FillAsync(ct)) return null;
            }
        }

        /// <summary>İlk TLS kaydını okur; TLS değilse null döner ve okunan veri tamponda kalır.</summary>
        public async Task<byte[]?> ReadTlsRecordAsync(CancellationToken ct)
        {
            while (_n < ClientHello.HeaderSize) if (!await FillAsync(ct)) return null;
            if (!ClientHello.LooksLikeHandshake(_b.AsSpan(0, _n))) return null;
            int len = ClientHello.HeaderSize + (_b[3] << 8 | _b[4]);
            if (len > ClientHello.MaxRecord) return null;
            while (_n < len) if (!await FillAsync(ct)) return null;
            return Take(len);
        }
    }
}
