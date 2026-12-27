using System.Collections.Concurrent;

namespace Hekate.Core;

/// <summary>Hangi yöntemin önce deneneceğine karar verir; site bazında öğrenir.</summary>
public sealed class Selector
{
    readonly ConcurrentDictionary<string, string> _good = new();
    readonly ConcurrentDictionary<(string, string), int> _fails = new();

    public string? Manual { get; set; }        // null = otomatik
    /// <summary>Bu ağda testi geçen yöntemler, iyiden kötüye, virgülle ayrılmış.</summary>
    public string? NetworkBest { get; set; }        // TLS 1.3 bağlantıları
    public string? NetworkBestLegacy { get; set; }  // TLS 1.2 bağlantıları

    /// <summary>Aynı sitenin TLS 1.2 ve 1.3 bağlantıları ayrı öğrenilir.</summary>
    public static string Key(string host, bool legacy) => legacy ? host + "|tls12" : host;

    public List<Strategy> Order(string host, bool legacy = false)
    {
        if (Strategy.Find(Manual) is { } m) return [m];
        host = Key(host, legacy);
        var best = (legacy ? NetworkBestLegacy ?? NetworkBest : NetworkBest)?.Split(',') ?? [];
        _good.TryGetValue(host, out var good);
        return Strategy.All
            .Select((s, i) => (s, rank: s.Id == good ? -1 : Array.IndexOf(best, s.Id) is >= 0 and var b ? b : best.Length + i,
                               fails: _fails.GetValueOrDefault((host, s.Id))))
            .OrderBy(x => x.fails).ThenBy(x => x.rank).Select(x => x.s).ToList();
    }

    long _lastSuccess = long.MinValue;
    /// <summary>Son bir dakikada açılan site oldu mu? Olduysa tek bir sitenin açılmaması yöntemlerin bozulduğu anlamına gelmez.</summary>
    public bool WorkedRecently => Interlocked.Read(ref _lastSuccess) is > long.MinValue and var t && Environment.TickCount64 - t < 60_000;

    public void Success(string host, Strategy s)
    {
        Interlocked.Exchange(ref _lastSuccess, Environment.TickCount64);
        if (_good.Count > 5000) _good.Clear();
        _good[host] = s.Id;
        _fails.TryRemove((host, s.Id), out _);
    }

    public void Failure(string host, Strategy s)
    {
        if (_fails.Count > 5000) _fails.Clear();
        _fails.AddOrUpdate((host, s.Id), 1, (_, n) => n + 1);
        if (_good.TryGetValue(host, out var g) && g == s.Id) _good.TryRemove(host, out _);
    }

    public void Reset() { _good.Clear(); _fails.Clear(); }
}
