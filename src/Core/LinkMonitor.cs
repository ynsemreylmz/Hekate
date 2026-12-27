using System.Net;
using System.Net.NetworkInformation;

namespace Hekate.Core;

/// <param name="Ping">Son yanıtların ortalaması (ms); yanıt yoksa null.</param>
/// <param name="Loss">Son bir dakikada yanıtsız kalanların yüzdesi; henüz ölçülemediyse null.</param>
public readonly record struct LinkStats(int? Ping, int? Loss);

/// <summary>Saniyede bir ping atıp gecikmeyi ve paket kaybını ölçer. Yanıt veren en yakın sunucuyu seçer.</summary>
public sealed class LinkMonitor(Func<IPAddress, Task<int?>>? probe = null)
{
    public const int Window = 60, Recent = 5, Suspicious = 5;
    static readonly IPAddress[] Targets = [IPAddress.Parse("1.1.1.1"), IPAddress.Parse("8.8.8.8"), IPAddress.Parse("9.9.9.9")];

    /// <summary>Yolu ölçmek için dışarıdaki bir adres.</summary>
    public static IPAddress Outside => Targets[0];

    readonly Func<IPAddress, Task<int?>> _probe = probe ?? ProbeAsync;
    readonly Queue<int?> _last = new();
    IPAddress? _target;
    int _missed;
    volatile bool _reset;

    /// <summary>Ağ değişince eski ağın ölçümleri unutulur.</summary>
    public void Reset() => _reset = true;

    public async Task RunAsync(Action<LinkStats> changed, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try { do changed(await StepAsync()); while (await timer.WaitForNextTickAsync(ct)); }
        catch (OperationCanceledException) { }
    }

    /// <summary>Tek ölçüm. Aynı anda yalnızca bir kez çağrılmalıdır.</summary>
    public async Task<LinkStats> StepAsync()
    {
        if (_reset) { _reset = false; _target = null; Clear(); }
        if (_target is null && (_target = await NearestAsync()) is null) return default;   // hiçbiri yanıt vermiyor: kayıp değil, ölçülemiyor

        var ms = await _probe(_target);
        _missed = ms is null ? _missed + 1 : 0;
        if (_missed >= Suspicious && _missed % Suspicious == 0 && await NearestAsync() is { } other && !other.Equals(_target))
        {   // bağlantı sağlam, susan yalnızca o sunucu
            _target = other; Clear();
            ms = await _probe(other);
        }
        _last.Enqueue(ms);
        while (_last.Count > Window) _last.Dequeue();
        var ok = _last.Where(x => x != null).TakeLast(Recent).ToList();
        int lost = _last.Count(x => x is null);
        return new(_missed >= 3 || ok.Count == 0 ? null : (int)Math.Round(ok.Average()!.Value), (int)Math.Ceiling(100.0 * lost / _last.Count));
    }

    void Clear() { _last.Clear(); _missed = 0; }

    async Task<IPAddress?> NearestAsync()
    {
        var r = await Task.WhenAll(Targets.Select(async t => (Target: t, Ms: await _probe(t))));
        return r.Where(x => x.Ms != null).OrderBy(x => x.Ms).Select(x => x.Target).FirstOrDefault();
    }

    static async Task<int?> ProbeAsync(IPAddress ip)
    {
        try
        {
            using var p = new Ping();
            var r = await p.SendPingAsync(ip, 950);
            return r.Status == IPStatus.Success ? (int)r.RoundtripTime : null;
        }
        catch (Exception e) when (e is PingException or InvalidOperationException) { return null; }
    }
}
