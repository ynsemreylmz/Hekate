using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Hekate.Core;

/// <summary>Yolun bir noktasına atılan pinglerin özeti. Süreler ms.</summary>
/// <param name="Base">En iyi yanıt.</param>
/// <param name="Typical">Ortanca.</param>
/// <param name="High">Yanıtların en yavaş onda birinin sınırı.</param>
public sealed record Spot(int Sent, int Lost, int Base, int Typical, int High)
{
    public double Loss => Sent == 0 ? 0 : 100.0 * Lost / Sent;
    /// <summary>Tek tük kayıp sorun sayılmaz.</summary>
    public bool Lossy => Lost >= 3 && Loss >= 2;
    public int Rise => High - Base;

    /// <summary>Hiç yanıt vermeyen nokta ölçülemiyor demektir, kayıp değil: null.</summary>
    public static Spot? From(IReadOnlyCollection<int?> pings)
    {
        var ok = pings.Where(x => x != null).Select(x => x!.Value).Order().ToList();
        return ok.Count == 0 ? null : new(pings.Count, pings.Count - ok.Count, ok[0], ok[ok.Count / 2], ok[Math.Min(ok.Count - 1, ok.Count * 9 / 10)]);
    }
}

public enum Fault { None, Home, Busy, Isp, AfterModem, Beyond, Somewhere, Offline, Silent }

/// <param name="Done">Ölçümün tamamlanan kısmı (0-1).</param>
/// <param name="Down">Bu bilgisayarın indirme hızı (Mbps).</param>
public sealed record LineReport(double Done, Spot? Modem, Spot? Isp, Spot? Net, double Down, double Up, bool Wifi, bool HasModem, bool Online = true)
{
    internal const int Slow = 50, SlowHome = 30;

    public Fault Fault => Diagnose().Fault;

    /// <summary>
    /// Sorun, internete giden pinglerde görülmüyorsa yoktur: modemler ve sağlayıcılar kendilerine atılan pingi sık sık geciktirir ya da atar.
    /// Görülüyorsa aynı sorunu gösteren ilk nokta, başladığı yerdir.
    /// </summary>
    public (Fault Fault, string Title, string Advice) Diagnose()
    {
        if (Net is null)
            return Online ? (Fault.Silent, "Ölçülemedi", "İnternet çalışıyor ama ağın ölçüm paketlerine yanıt vermiyor.")
                : (Fault.Offline, "İnternete ulaşılamıyor", Modem is null ? "Modeme de ulaşılamıyor. Wi-Fi'ı ya da kabloyu kontrol et." : "Modem yanıt veriyor, internet gelmiyor. Modemi yeniden başlat; sürerse sağlayıcını ara.");

        bool slow = Net.Rise >= Slow;
        if (!Net.Lossy && !slow) return (Fault.None, "Sorun görünmüyor", "Bağlantın şu an düzgün. Sorun ara sıra oluyorsa tam o anda yeniden ölç.");

        string what = Net.Lossy ? "Kayıp" : "Gecikme";
        if (Shares(Modem, SlowHome))
            return Wifi ? (Fault.Home, "Sorun Wi-Fi'da", $"{what} bilgisayarınla modem arasında başlıyor. Modeme yaklaş ya da kabloyla dene.")
                : (Fault.Home, "Sorun evin içinde", $"{what} bilgisayarınla modem arasında başlıyor. Kabloyu değiştir, modemi yeniden başlat.");
        if (slow && (Down >= 4 || Up >= .8))
            return (Fault.Busy, "Hattın dolu", $"Bu bilgisayar şu an {(Down >= 4 || Down > Up ? $"{Down:0} Mbps indiriyor" : $"{Up:0.#} Mbps yüklüyor")}. Gecikme büyük olasılıkla bundan.");
        const string Call = "Modemi yeniden başlat; sürerse sağlayıcını ara. Evdeki başka bir cihaz da hattı dolduruyor olabilir.";
        if (Shares(Isp, Slow)) return (Fault.Isp, "Sorun sağlayıcı hattında", $"{what} modemden sonra başlıyor. {Call}");
        if (Trusted(Isp)) return (Fault.Beyond, "Sorun sağlayıcıdan sonra", $"{what} sağlayıcının ilk durağından sonra başlıyor. Senin yapabileceğin bir şey yok, genelde kendiliğinden düzelir.");
        if (Trusted(Modem)) return (Fault.AfterModem, "Sorun modemden sonra", $"{what} evinin dışında başlıyor. {Call}");
        return (Fault.Somewhere, $"{what} var, yeri bulunamadı", "Modem ve sağlayıcı ölçüme yanıt vermiyor. VPN açıksa kapatıp yeniden ölç.");
    }

    /// <summary>Bir durak, arkasındaki internetten belirgin biçimde çok kaybediyorsa pinge yanıt vermeyi kısıyordur; ona bakarak karar verilmez.</summary>
    bool Trusted(Spot? s) => s != null && s.Loss <= 2 * Net!.Loss + 5;

    bool Shares(Spot? s, int slow) => Trusted(s) && (Net!.Lossy ? s!.Lossy && s.Loss >= Net.Loss / 2 : s!.Rise >= slow && s.Rise >= Net.Rise / 2);
}

/// <summary>
/// Modemi, sağlayıcının ilk durağını ve interneti aynı anda ölçüp sorunun nerede başladığını bulur.
/// Sağlayıcılar aynı adrese saniyede birkaçtan fazla pingi atabiliyor; bu yüzden internet asıl olarak oyunların da kullandığı UDP ile ölçülür, ping seyrek yedektir.
/// </summary>
public static class LineCheck
{
    public const int Seconds = 30;
    const int PerSecond = 6, PingEvery = 3;                    // ping: saniyede iki
    static readonly IPAddress[] Far = [IPAddress.Parse("8.8.4.4"), IPAddress.Parse("9.9.9.9")];   // göstergenin adresi değil: onun pingleri sınıra takılmasın
    static readonly IPEndPoint Quic = new(IPAddress.Parse("8.8.8.8"), 443);

    public static async Task<LineReport> RunAsync(IProgress<LineReport>? progress, CancellationToken ct, int seconds = Seconds)
    {
        var (nic, modem) = Route();
        var isp = await FindIspAsync(ct);
        List<int?> m = [], s = []; List<int?>[] far = [[], [], []];
        var gate = new object();
        void Add(List<int?> to, int? ms) { lock (gate) to.Add(ms); }
        async Task RoundAsync(bool ping) => await Task.WhenAll(
            modem is null ? Task.CompletedTask : Direct(modem, m),
            Udp(far[2]),
            !ping || isp is not { } h ? Task.CompletedTask : h.Answers ? Direct(h.Ip, s) : Passing(h.Ttl),
            !ping ? Task.CompletedTask : Task.WhenAll(Direct(Far[0], far[0]), Direct(Far[1], far[1])));
        async Task Udp(List<int?> to) => Add(to, await QuicAsync());
        async Task Direct(IPAddress ip, List<int?> to) { var r = await Provider.SendAsync(ip, 128); Add(to, r.Reached ? r.Ms : null); }
        async Task Passing(int ttl) { var r = await Provider.SendAsync(Quic.Address, ttl); Add(s, r.Ip != null ? r.Ms : null); }

        var clock = Stopwatch.StartNew(); var (down0, up0) = Bytes(nic);
        LineReport Report(double done, bool online = true)
        {
            var (down, up) = Bytes(nic); double sec = Math.Max(.5, clock.Elapsed.TotalSeconds);
            lock (gate)
                return new(done, Spot.From(m), Spot.From(s), far.Select(Spot.From).Where(x => x != null).OrderBy(x => x!.Lossy ? x.Loss : 0).ThenBy(x => x!.Rise >= LineReport.Slow).ThenBy(x => x!.Typical).FirstOrDefault(),
                    Math.Max(0, down - down0) * 8 / 1e6 / sec, Math.Max(0, up - up0) * 8 / 1e6 / sec, nic?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, modem != null, online);
        }

        var rounds = new List<Task>(); int total = seconds * PerSecond;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000.0 / PerSecond));
        for (int i = 1; i <= total; i++)
        {
            rounds.Add(RoundAsync(i % PingEvery == 0));
            await timer.WaitForNextTickAsync(ct);
            if (i % PerSecond == 0) progress?.Report(Report((double)i / total));
        }
        await Task.WhenAll(rounds);
        var end = Report(1);
        return end.Net != null ? end : end with { Online = await OnlineAsync(ct) };
    }

    /// <summary>Bilinmeyen sürümle açılan QUIC bağlantısına sunucu tek paketle "şu sürümleri bilirim" der. Bağlantı kurulmaz, veri taşınmaz.</summary>
    static async Task<int?> QuicAsync()
    {
        var hello = new byte[1200]; Random.Shared.NextBytes(hello);
        hello[0] = 0xC3; hello.AsSpan(1, 4).Fill(0x1A); hello[5] = 8; hello[14] = 8;       // uzun başlık, ayrılmış sürüm, 8 baytlık kimlikler
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        using var limit = new CancellationTokenSource(900);
        try
        {
            await s.ConnectAsync(Quic); long t = Stopwatch.GetTimestamp();
            await s.SendAsync(hello, limit.Token);
            await s.ReceiveAsync(new byte[1500], limit.Token);
            return (int)Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { return null; }
    }

    /// <summary>İnternete çıkan ağ kartı ve modemin adresi. VPN'de modem adresi olmayabilir.</summary>
    static (NetworkInterface? Nic, IPAddress? Modem) Route()
    {
        try
        {
            using var u = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            u.Connect(Far[0], 53);                               // paket göndermez, yalnızca yolu seçtirir
            var me = ((IPEndPoint)u.LocalEndPoint!).Address;
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(me)));
            var gw = nic?.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            return (nic, gw);
        }
        catch (Exception e) when (e is SocketException or NetworkInformationException) { return default; }
    }

    static (long Down, long Up) Bytes(NetworkInterface? nic)
    {
        try { return nic?.GetIPStatistics() is { } s ? (s.BytesReceived, s.BytesSent) : default; }
        catch (NetworkInformationException) { return default; }
    }

    static async Task<(IPAddress Ip, int Ttl, bool Answers)?> FindIspAsync(CancellationToken ct)
    {
        for (int ttl = 1; ttl <= 5; ttl++)
            for (int go = 0; go < 2; go++)
            {
                ct.ThrowIfCancellationRequested();
                if (await Provider.SendAsync(Far[0], ttl) is not { Ip: { } ip }) continue;
                if (Provider.Outside(ip, ttl)) return (ip, ttl, (await Provider.SendAsync(ip, 128)).Reached);
                break;
            }
        return null;
    }

    static async Task<bool> OnlineAsync(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(3000);
        foreach (var ip in Far)
            try { using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp); await s.ConnectAsync(ip, 443, limit.Token); return true; }
            catch (Exception e) when (e is SocketException or OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
        return false;
    }
}
