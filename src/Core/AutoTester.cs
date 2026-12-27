using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

namespace Hekate.Core;

public sealed record TestResult(Strategy Strategy, bool Legacy, int Passed, int Total, long Milliseconds);

/// <summary>Her yöntemi gerçek siteye, sertifikası doğrulanan tam TLS bağlantısıyla dener.</summary>
public sealed class AutoTester(SecureDns dns, Action<string> log)
{
    /// <summary>GoodbyeDPI aynı anda açıksa test sonucunu etkilemesini önler.</summary>
    public bool AvoidGoodbyeDpi { get; init; }
    /// <summary>Gerekmese de sahte paketli yöntemleri dene.</summary>
    public bool Force { get; init; }

    public async Task<List<TestResult>> RunAsync(IReadOnlyList<string> hosts, IProgress<string>? progress, CancellationToken ct)
    {
        var resolved = new List<(string, IPAddress[])>();
        foreach (var h in hosts)
            try { resolved.Add((h, await dns.ResolveAsync(h, ct))); }
            catch (IOException e) { log(e.Message); }

        var results = new List<TestResult>();
        if (resolved.Count == 0) return results;
        progress?.Report($"{Strategy.All.Count} yöntem deneniyor");
        // Engellenen denemeler zaman aşımını beklediği için hepsi birlikte çalışır.
        await TryAll(Strategy.All.Where(s => !s.UsesFake), [false, true]);
        // Sahte paket yavaştır; yalnızca öncekilerin her siteyi açamadığı bağlantı türünde denenir.
        var missing = new[] { false, true }.Where(l => Force || Best(results, l)?.Passed != resolved.Count).ToArray();
        if (missing.Length > 0) await TryAll(Strategy.All.Where(s => s.UsesFake), missing);
        foreach (var r in results.OrderBy(r => r.Legacy).ThenByDescending(r => r.Passed).ThenBy(r => r.Milliseconds))
            log($"Test {(r.Legacy ? "TLS 1.2" : "TLS 1.3")} {r.Strategy.Name}: {r.Passed}/{r.Total} site, ort. {r.Milliseconds} ms");
        return results;

        Task TryAll(IEnumerable<Strategy> list, bool[] kinds) => Task.WhenAll(list.SelectMany(st => kinds.Select(async legacy =>
        {
            var tries = await Task.WhenAll(resolved.Select(async r =>
            {
                var sw = Stopwatch.StartNew();
                var err = await ProbeAsync(r.Item1, r.Item2, st, legacy, ct);
                return (host: r.Item1, err, ms: sw.ElapsedMilliseconds);
            }));
            var ok = tries.Where(t => t.err is null).ToList();
            var res = new TestResult(st, legacy, ok.Count, tries.Length, ok.Count == 0 ? 0 : (long)ok.Average(t => t.ms));
            lock (results) results.Add(res);
        })));
    }

    static IEnumerable<TestResult> Working(IEnumerable<TestResult> r, bool legacy) =>
        r.Where(x => x.Passed > 0 && x.Legacy == legacy).OrderByDescending(x => x.Passed).ThenBy(x => x.Milliseconds);

    public static TestResult? Best(IEnumerable<TestResult> r, bool legacy) => Working(r, legacy).FirstOrDefault();

    /// <summary>Çalışan tüm yöntemler, iyiden kötüye; ilki bir sitede tutmazsa sıradaki denenir.</summary>
    public static string? Ranked(IEnumerable<TestResult> r, bool legacy) =>
        string.Join(',', Working(r, legacy).Select(x => x.Strategy.Id)) is { Length: > 0 } s ? s : null;

    /// <returns>Başarılıysa null, değilse hata metni.</returns>
    public async Task<string?> ProbeAsync(string host, IPAddress[] ips, Strategy st, bool legacy, CancellationToken ct)
    {
        using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
        to.CancelAfter(TimeSpan.FromSeconds(st.UsesFake ? 40 : 8));   // sahte paket sırada bekler
        try
        {
            await using var inner = new FirstRecordStream(ips, st, AvoidGoodbyeDpi);
            await using var ssl = new SslStream(inner);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host, EnabledSslProtocols = legacy ? SslProtocols.Tls12 : SslProtocols.None,
            }, to.Token);
            await ssl.WriteAsync(Encoding.ASCII.GetBytes($"HEAD / HTTP/1.1\r\nHost: {host}\r\nUser-Agent: Mozilla/5.0\r\nConnection: close\r\n\r\n"), to.Token);
            var b = new byte[64];
            int n = await ssl.ReadAsync(b, to.Token);
            return n >= 5 && b.AsSpan(0, 5).SequenceEqual("HTTP/"u8) ? null : "HTTP yanıtı yok";
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { return e is OperationCanceledException ? "zaman aşımı" : e.GetBaseException().Message; }
    }

    /// <summary>SslStream'in ilk yazdığı ClientHello'yu yönteme göre gönderen akış.</summary>
    sealed class FirstRecordStream(IPAddress[] ips, Strategy st, bool avoid) : Stream
    {
        Socket? _s;
        byte[] _first = [];
        int _pos;

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> d, CancellationToken ct = default)
        {
            if (_s is null)
            {
                var hello = d.ToArray();
                if (avoid) hello[2] = 2; // GoodbyeDPI yalnızca 0301/0303 kayıtlarına dokunur
                (_s, _first) = await Tunnel.OpenAsync(ips, 443, hello, st, ct);
                return;
            }
            while (d.Length > 0) d = d[await _s.SendAsync(d, SocketFlags.None, ct)..];
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> d, CancellationToken ct = default)
        {
            if (_s is null) return 0;
            if (_pos < _first.Length)
            {
                int n = Math.Min(d.Length, _first.Length - _pos);
                _first.AsMemory(_pos, n).CopyTo(d);
                _pos += n;
                return n;
            }
            return await _s.ReceiveAsync(d, SocketFlags.None, ct);
        }

        public override Task WriteAsync(byte[] b, int o, int c, CancellationToken ct) => WriteAsync(b.AsMemory(o, c), ct).AsTask();
        public override Task<int> ReadAsync(byte[] b, int o, int c, CancellationToken ct) => ReadAsync(b.AsMemory(o, c), ct).AsTask();
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { _s?.Dispose(); base.Dispose(disposing); }
        public override void Flush() { }
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
    }
}
