using System.Net;
using System.Net.Sockets;

namespace Hekate.Core;

/// <summary>
/// Gönderilecek parça. LowTtl: hedefe ulaşmadan düşer, Windows aynı veriyi sonra yeniden yollar.
/// Fake: yerine önce FakeTtl ömürlü bu sahte veri gider.
/// </summary>
public readonly record struct Piece(ReadOnlyMemory<byte> Data, bool LowTtl = false, ReadOnlyMemory<byte> Fake = default, int FakeTtl = 0);

public sealed record Strategy(string Id, string Name, Func<byte[], List<Piece>> Plan)
{
    public static readonly IReadOnlyList<Strategy> All =
    [
        new("kayit", "TLS kaydını böl", h => [new(SplitRecord(h, SniMid(h)))]),
        new("coklu", "Çok parçaya böl", Multi),
        new("tcp-sni", "Paketi site adından böl", h => Cut(h, SniMid(h))),
        new("tcp-1", "Paketi ilk bayttan böl", h => Cut(h, 1)),
        new("kayit-tcp", "TLS kaydını ve paketi böl", h =>
            { int m = SniMid(h); return Cut(SplitRecord(h, m), m); }),
        new("ters-1", "Ters sıra (ilk bayt)", h => Cut(h, 1, lowTtlFirst: true)),
        new("ters-sni", "Ters sıra (site adı)", h => Cut(h, SniMid(h), lowTtlFirst: true)),
        new("kayit-ters", "TLS kaydını böl + ters sıra", h =>
            { int m = SniMid(h); return Cut(SplitRecord(h, m), m, lowTtlFirst: true); }),
        // GoodbyeDPI-Turkey tariflerinin karşılıkları. İlk paket yeniden yollandığı için ~300 ms yavaştır; gerekmedikçe seçilmez.
        new("sahte-3", "Sahte paket (kısa ömür)", h => Fake(h, h.Length, 3)),                          // alternatif 1 ve 3: --set-ttl 3
        new("sahte-oto-ters", "Sahte paket (uzaklığa göre) + ters sıra", h => Fake(h, SniMid(h), FakePacket.AutoTtl)), // alternatif 2 ve 4: -5
        new("sahte-5-ters", "Sahte paket (orta ömür) + ters sıra", h => Fake(h, SniMid(h), 5)),        // ana tarif: -5 --set-ttl 5
        new("sahte-uzak-ters", "Sahte paket (uzun ömür) + ters sıra", h => Fake(h, SniMid(h), FakePacket.FarTtl)),   // engel uzaktaysa
        new("dogrudan", "Yalnızca güvenli DNS", h => [new(h)]),
    ];

    public static readonly Strategy Direct = All.First(s => s.Id == "dogrudan");

    /// <summary>Sahte paket yollar; aynı anda ikiden fazlası gönderilemez.</summary>
    public bool UsesFake { get; init; } = Id.StartsWith("sahte");

    public static Strategy? Find(string? id) => All.FirstOrDefault(s => s.Id == id);

    public async Task SendAsync(Socket s, byte[] hello, CancellationToken ct)
    {
        s.NoDelay = true;
        var pieces = Plan(hello);
        var ip = (s.RemoteEndPoint as IPEndPoint)?.Address;
        bool v4 = ip?.AddressFamily == AddressFamily.InterNetwork;
        Task? faked = null;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (v4 && !pieces[i].Fake.IsEmpty)
            {
                int ttl = await FakePacket.TtlAsync(ip!, pieces[i].FakeTtl, ct);
                faked = await FakePacket.SendAsync(s, pieces[i].Fake, pieces[i].Data, ttl, ct);
                continue;
            }
            bool low = pieces[i].LowTtl && v4;
            short old = 0;
            if (low) { old = s.Ttl; s.Ttl = 1; }
            try
            {
                var d = pieces[i].Data;
                while (d.Length > 0) d = d[await s.SendAsync(d, SocketFlags.None, ct)..];
            }
            finally { if (low) s.Ttl = old; }
            if (i < pieces.Count - 1) await Task.Delay(5, ct);
        }
        if (faked != null) await FakePacket.WaitAckAsync(faked, ct);
    }

    static int SniMid(byte[] h) =>
        ClientHello.TryFindSni(h, out int o, out int n) ? o + Math.Max(1, n / 2) : Math.Min(6, h.Length - 1);

    static List<Piece> Cut(byte[] h, int at, bool lowTtlFirst = false) =>
        [new(h.AsMemory(0, at), lowTtlFirst), new(h.AsMemory(at))];

    static List<Piece> Fake(byte[] h, int at, int ttl)
    {
        if (FakePacket.Build(h) is not { } f) return [new(h)];
        var first = new Piece(h.AsMemory(0, at), Fake: f.AsMemory(0, at), FakeTtl: ttl);
        return at == h.Length ? [first] : [first, new(h.AsMemory(at))];
    }

    static List<Piece> Multi(byte[] h)
    {
        var cuts = new SortedSet<int> { 1, 5, h.Length };
        if (ClientHello.TryFindSni(h, out int o, out int n))
            for (int p = o; p <= o + n; p += 4) cuts.Add(p);
        var list = new List<Piece>();
        int prev = 0;
        foreach (int c in cuts) { list.Add(new(h.AsMemory(prev, c - prev))); prev = c; }
        return list;
    }

    /// <summary>Tek TLS kaydını, el sıkışma içeriğini değiştirmeden iki geçerli kayda ayırır.</summary>
    public static byte[] SplitRecord(byte[] h, int at)
    {
        const int H = ClientHello.HeaderSize;
        if (at <= H || at >= h.Length) return h;
        var r = new byte[h.Length + H];
        h.AsSpan(0, at).CopyTo(r);
        r[3] = (byte)((at - H) >> 8); r[4] = (byte)(at - H);
        int rest = h.Length - at;
        h.AsSpan(0, 3).CopyTo(r.AsSpan(at));
        r[at + 3] = (byte)(rest >> 8); r[at + 4] = (byte)rest;
        h.AsSpan(at).CopyTo(r.AsSpan(at + H));
        return r;
    }
}
