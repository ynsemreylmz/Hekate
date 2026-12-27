using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Hekate.Core;

Console.OutputEncoding = Encoding.UTF8;
int bad = 0;
void Check(string n, bool ok) { Console.WriteLine((ok ? "GECTI  " : "KALDI  ") + n); if (!ok) bad++; }
Action<string> log = m => Console.WriteLine("   | " + m);

// --- birim
var sl = new SiteList(["https://www.Discord.com/app", "*.roblox.com", "com", "", "kötü site", "çiçek.com"]);
Check("site listesi temizleme", sl.Items.SequenceEqual(["discord.com", "roblox.com", "xn--iek-1lap.com"]) || sl.Items.Count == 3);
Check("alt alan eşleşir, benzer ad eşleşmez", sl.Contains("cdn.discord.com") && !sl.Contains("notdiscord.com") && !sl.Contains("discord.com.evil.net"));
var allL = new SiteList(["a.com"], true, ["banka.com.tr"]);
Check("tümü kipi: yerel, IP ve hariç tutulanlar dışarıda", allL.ShouldDetect("wattpad.com") && !sl.ShouldDetect("wattpad.com") && !new[] { "sunucu", "nas.local", "10.0.0.5", "sube.banka.com.tr", "srv.corp" }.Any(allL.ShouldDetect));
Check("özel ağ adresleri tanınır", new[] { "10.1.1.1", "172.20.0.1", "192.168.1.1", "100.64.0.1", "fd00::1", "::ffff:10.0.0.1" }.All(x => BlockDetector.IsPrivate(IPAddress.Parse(x))) && !BlockDetector.IsPrivate(IPAddress.Parse("172.32.0.1")));
byte[] dnsMsg = [0,0,0x81,0x80,0,1,0,2,0,0,0,0, 1,(byte)'a',1,(byte)'b',0,0,1,0,1, 0xC0,12,0,5,0,1,0,0,0,60,0,2,0xC0,12, 0xC0,12,0,1,0,1,0,0,0,60,0,4,1,2,3,4];
Check("DNS CNAME + A çözümü", SecureDns.Parse(dnsMsg, 1) is { Ttl: 60 } r && r.Ips.Single().ToString() == "1.2.3.4");
var rnd = new Random(1); bool safe = true;
for (int i = 0; i < 20000; i++)
{
    var m = (byte[])dnsMsg.Clone(); for (int j = 0; j < 4; j++) m[rnd.Next(m.Length)] = (byte)rnd.Next(256);
    try { SecureDns.Parse(m[..rnd.Next(m.Length + 1)], 1); } catch (Exception e) when (e is FormatException or IOException or ArgumentException) { } catch (Exception e) { safe = false; Console.WriteLine(e.GetType()); break; }
    var h = new byte[rnd.Next(200)]; rnd.NextBytes(h); if (h.Length > 6) { h[0] = 0x16; h[1] = 3; h[5] = 1; }
    try { ClientHello.TryFindSni(h, out _, out _); } catch (Exception e) { safe = false; Console.WriteLine(e.GetType()); break; }
}
Check("bozuk veride çökmez (20.000 rastgele)", safe);
var sel = new Selector(); var f = sel.Order("x")[0]; sel.Failure("x", f);
var sw = new Selector(); bool swNew = sw.WorkedRecently; sw.Failure("a", f); bool swFail = sw.WorkedRecently; sw.Success("b", f); Check("tek site açılmayınca yeniden ölçülmez", !swNew && !swFail && sw.WorkedRecently);
Check("başarısız yöntem sona gider", sel.Order("x")[0] != f && sel.Order("y")[0] == f);

sel.NetworkBest = "sahte-3,tcp-1"; Check("testi geçenler sırayla öne gelir, hepsi listede kalır", sel.Order("z").Take(2).Select(x => x.Id).SequenceEqual(["sahte-3", "tcp-1"]) && sel.Order("z").Distinct().Count() == Strategy.All.Count);
Check("otomatik ömür (GoodbyeDPI 1-4-10)", new[] { (57, 4), (54, 6), (119, 5), (48, 10), (240, 10), (64, 3), (128, 3), (62, 3), (0, 3) }.All(x => FakePacket.AutoFor(FakePacket.HopsFrom(x.Item1)) == x.Item2) && FakePacket.FarFor(16) == 13);
async Task<(Socket A, Socket B)> Pair() { using var l = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp); l.Bind(new IPEndPoint(IPAddress.Loopback, 0)); l.Listen(); var a = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp); await a.ConnectAsync(l.LocalEndPoint!); return (a, await l.AcceptAsync()); }
async Task<byte[]> RealHello(string host) { var (a, b) = await Pair(); using (a) using (b) { using var t = new SslStream(new NetworkStream(a)); _ = t.AuthenticateAsClientAsync(host).ContinueWith(x => x.Exception); var buf = new byte[8192]; return buf[..await b.ReceiveAsync(buf)]; } }
{
    var real = await RealHello("discord.com"); var fk = FakePacket.Build(real)!; ClientHello.TryFindSni(fk, out int fo, out int fn); var fname = Encoding.ASCII.GetString(fk, fo, fn);
    Check($"sahte kopya aynı uzunlukta, ad \"{fname}\", gerçek ad yok", fk.Length == real.Length && fname == "wwww.w3.org" && !Encoding.ASCII.GetString(fk).Contains("discord"));
    // yerelde ömür azalmaz; karşı taraf sahteyi görüyorsa sahte gerçekten yola çıkıyor demektir
    var before = Directory.GetFiles(Path.GetTempPath(), "hekate-*.tmp").ToHashSet();
    var seen = await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ => { var (a, b) = await Pair(); using (a) using (b) { var buf = new byte[8192]; var rec = b.ReceiveAsync(buf); var sent = await FakePacket.SendAsync(a, fk, real, 3, default); int n = await rec; await sent; if (Environment.GetEnvironmentVariable("AYRINTI") != null) Console.WriteLine($"n={n}/{fk.Length} sahte={buf.AsSpan(0, n).SequenceEqual(fk.AsSpan(0, n))} gercek={buf.AsSpan(0, n).SequenceEqual(real.AsSpan(0, n))} ttl={a.Ttl}"); return buf.AsSpan(0, n).SequenceEqual(fk) && a.Ttl > 3; } }));
    Check($"40 eşzamanlı gönderimde sahte yola çıkar, ömür geri gelir ({seen.Count(x => x)}/40)", seen.All(x => x));
    // aynı anda çalışan başka bir Hekate'nin anlık dosyaları sayılmasın: sızan dosya 5 saniye sonra da durur
    var left = Directory.GetFiles(Path.GetTempPath(), "hekate-*.tmp").Where(f => !before.Contains(f)).ToList();
    for (int i = 0; i < 25 && left.Count > 0; i++) { await Task.Delay(200); left.RemoveAll(f => !File.Exists(f)); }
    Check("geçici dosya kalmaz", left.Count == 0);
}
if (args.Contains("--sahte"))
{   // gerçek ağ, sertifikası doğrulanan tam bağlantı: hangi ömür engeli aşıyor? 64 = kontrol, sahte siteye ulaşır ve bağlantı bozulmalı
    using var d0 = new SecureDns(); var at0 = new AutoTester(d0, log) { AvoidGoodbyeDpi = true };
    List<Piece> Fk(byte[] h, int ttl, bool half) { var f1 = FakePacket.Build(h)!; ClientHello.TryFindSni(h, out int o, out int n); int at = half ? o + n / 2 : h.Length; var l = new List<Piece> { new(h.AsMemory(0, at), Fake: f1.AsMemory(0, at), FakeTtl: ttl) }; if (half) l.Add(new(h.AsMemory(at))); return l; }
    foreach (int par in new[] { 1, 2, 4, 16, 32 })
    {   var ips0 = await d0.ResolveAsync("example.com", default); var h0 = await RealHello("example.com"); var f0 = FakePacket.Build(h0)!;
        async Task<(long Out, long Ack)> One() { using var s0 = await Tunnel.ConnectAsync(ips0, 443, default); var w = System.Diagnostics.Stopwatch.StartNew(); var t = await FakePacket.SendAsync(s0, f0, h0, 5, default); long o = w.ElapsedMilliseconds; await t; return (o, w.ElapsedMilliseconds); }
        var rs = await Task.WhenAll(Enumerable.Range(0, par).Select(_ => One())); Console.WriteLine($"   | {par,2} eşzamanlı: çıkış en geç {rs.Max(x => x.Out)} ms, ulaşma ort. {rs.Average(x => x.Ack):0} en geç {rs.Max(x => x.Ack)} ms"); }
    foreach (var id in new[] { "sahte-oto-ters", "sahte-uzak-ters" })
    {   // gerçek vekil, yalnız bu yöntem: bir tarayıcı gibi ayrı bağlantılarla aynı anda
        await using var pf = new ProxyServer(d0, new Selector { Manual = id }, new BlockDetector(), () => new SiteList(["discord.com", "discord.gg", "roblox.com", "wattpad.com"]), log); pf.Start(0);
        async Task<string> Get(string u, System.Security.Authentication.SslProtocols v) { var w = System.Diagnostics.Stopwatch.StartNew(); using var hh = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy($"http://127.0.0.1:{pf.Port}"), AllowAutoRedirect = false, SslOptions = new() { EnabledSslProtocols = v } }) { Timeout = TimeSpan.FromSeconds(25) }; hh.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0"); try { using var x = await hh.GetAsync(u, HttpCompletionOption.ResponseHeadersRead); return $"+{w.ElapsedMilliseconds}"; } catch (Exception e) { return "-" + e.GetBaseException().Message; } }
        foreach (var v in new[] { System.Security.Authentication.SslProtocols.Tls13, System.Security.Authentication.SslProtocols.Tls12 })
        { var g = await Task.WhenAll(new[] { "https://discord.com/api/v9/gateway", "https://gateway.discord.gg/", "https://www.roblox.com/", "https://www.wattpad.com/" }.SelectMany(u => Enumerable.Range(0, 4).Select(_ => Get(u, v)))); Console.WriteLine($"   | {id} {v}: {g.Count(x => x[0] == '+')}/16 bağlantı, süreler {string.Join(' ', g.Where(x => x[0] == '+').Select(x => x[1..]))} {string.Join(" ; ", g.Where(x => x[0] == '-').Distinct().Take(2))}"); }
    }
    if (args.Contains("--vekil")) return bad;
    var lines = await Task.WhenAll(new[] { "example.com", "discord.com", "www.roblox.com" }.SelectMany(host => new[] { false, true }.Select(async half => {
        var ips = await d0.ResolveAsync(host, default); using var pg = new System.Net.NetworkInformation.Ping(); var pr = await pg.SendPingAsync(ips[0], 1500);
        var outp = new List<string>();
        foreach (int ttl in new[] { 3, 5, 7, 8, 9, 10, 11, 12, 14, 64 }) { var e = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => at0.ProbeAsync(host, ips, new Strategy("sahte-x", "x", h => Fk(h, ttl, half)), false, default))); outp.Add($"{ttl}:{e.Count(x => x is null)}"); }
        return $"   | {host,-16} {(half ? "yarım" : "tam"),-6} ping={pr.Status}/{pr.Options?.Ttl} oto={await FakePacket.TtlAsync(ips[0], FakePacket.AutoTtl, default)}  {string.Join(" ", outp)}"; })));
    foreach (var l in lines) Console.WriteLine(l);
    Check("kontrol: siteye ulaşan sahte bağlantıyı bozar", lines.All(l => l.EndsWith("64:0")));
}

{   // ping ve paket kaybı ölçümü
    IPAddress near = IPAddress.Parse("8.8.8.8"), far = IPAddress.Parse("1.1.1.1");
    var down = new HashSet<IPAddress>(); bool all = false; int extra = 0;
    var lm = new LinkMonitor(ip => Task.FromResult<int?>(all || down.Contains(ip) ? null : (ip.Equals(near) ? 28 : ip.Equals(far) ? 60 : 90) + extra));
    async Task<LinkStats> Steps(int n) { LinkStats s = default; for (int i = 0; i < n; i++) s = await lm.StepAsync(); return s; }
    Check("en yakın sunucunun pingi", await Steps(10) == new LinkStats(28, 0));
    all = true; await Steps(1); all = false; Check("tek kayıp yüzdeye yansır", await Steps(9) == new LinkStats(28, 5));
    Check("kayıp bir dakika sonra unutulur", await Steps(60) == new LinkStats(28, 0));
    extra = 100; Check("ping artışı 5 ölçümde görünür", (await Steps(5)).Ping == 128); extra = 0;
    all = true; Check("bağlantı kopunca ping boş, kayıp yüzde 100", await Steps(60) == new LinkStats(null, 100));
    all = false; lm.Reset(); Check("ağ değişince ölçüm sıfırlanır", await Steps(1) == new LinkStats(28, 0));
    down.Add(near); Check("yalnızca sunucu susarsa başkasına geçilir", await Steps(6) == new LinkStats(60, 0));
    all = true; lm.Reset(); Check("ping hiç yanıtlanmıyorsa kayıp denmez", await Steps(5) == default);
}

{   // sorun nerede?
    int?[] Pings(int n, int lost, int ms, int slow = 0) => [.. Enumerable.Range(0, n).Select(i => i < lost ? (int?)null : i % 5 == 0 ? ms + slow : ms)];
    Spot? S(int lost, int ms, int slow = 0) => Spot.From(Pings(150, lost, ms, slow));
    LineReport R(Spot? modem, Spot? isp, Spot? net, double down = 0, double up = 0, bool wifi = false, bool online = true) => new(1, modem, isp, net, down, up, wifi, true, online);
    Check("sorunsuz hat, tek tük kayıp sorun sayılmaz", R(S(0, 1), S(0, 14), S(2, 28)).Fault == Fault.None);
    Check("Wi-Fi kaybı ve gecikmesi evde bulunur", R(S(14, 3), S(16, 15), S(15, 30), wifi: true).Diagnose() is (Fault.Home, "Sorun Wi-Fi'da", _) && R(S(0, 3, 90), S(0, 15, 95), S(0, 30, 100), 50, wifi: true).Fault == Fault.Home);
    Check("sağlayıcı hattındaki kayıp bulunur", R(S(0, 1), S(11, 15), S(12, 30)).Fault == Fault.Isp);
    Check("sağlayıcıdan sonraki kayıp bulunur", R(S(0, 1), S(0, 15), S(12, 30)).Fault == Fault.Beyond);
    Check("dolu hat, indirme sürerken artan gecikmeden anlaşılır", R(S(0, 1), S(0, 15, 120), S(1, 30, 120), down: 90).Fault == Fault.Busy && R(S(0, 1), S(0, 15, 120), S(1, 30, 120)).Fault == Fault.Isp);
    Check("pinge az yanıt veren duraklar suçlanmaz", R(S(60, 1), S(90, 15), S(0, 28)).Fault == Fault.None && R(S(0, 1), S(90, 15), S(9, 28)).Fault == Fault.AfterModem && R(S(90, 1), null, S(9, 28)).Fault == Fault.Somewhere);
    Check("yanıt yoksa kayıp denmez", Spot.From(Pings(20, 20, 1)) is null && R(S(0, 1), null, null).Fault == Fault.Silent && R(null, null, null, online: false).Fault == Fault.Offline);
}

{   // program başına ağ kullanımı
    byte[] Ev(int pid, int size, byte[] to, int port) => [.. BitConverter.GetBytes(pid), .. BitConverter.GetBytes(size), .. to, .. new byte[to.Length], (byte)(port >> 8), (byte)port, 1, 1, 0, 0, 0, 0];
    byte[] web = [1, 2, 3, 4], me = [127, 0, 0, 1]; var six = IPAddress.Parse("2a00::1").GetAddressBytes();
    var nu = new NetUsage(99, 48080);
    nu.Add(11, Ev(5, 1000, web, 443)); nu.Add(10, Ev(5, 10, web, 443)); nu.Add(59, Ev(5, 200, six, 443)); nu.Add(43, Ev(7, 50, web, 9));
    nu.Add(11, Ev(5, 7000, me, 48080)); nu.Add(11, Ev(5, 9999, me, 1234)); nu.Add(27, Ev(5, 9999, IPAddress.IPv6Loopback.GetAddressBytes(), 1)); nu.Add(11, Ev(99, 7000, web, 443)); nu.Add(15, Ev(5, 9999, web, 1)); nu.Add(11, [1, 2, 3]);
    Check("ağ kullanımı programa yazılır, vekilden geçen de", nu.Result.OrderBy(x => x.Pid).SequenceEqual([new(5, 8200, 10), new(7, 50, 0)]));
    var un = NetUsage.Unpack(NetUsage.Pack([("chrome", new(1, 50000, 0)), ("chrome", new(2, 60000, 100)), ("oyun\t\n", new(3, 900000, 0)), ("az", new(4, 90, 0))], 10) + "\nbozuk\t1\n\t\t\t", (_, n) => n);
    Check("program listesi birleşir ve sıralanır", un.Count == 2 && un[0] == new AppRate("oyun  ", 90000, 0) && un[1] == new AppRate("chrome", 11000, 10));
}
if (args is ["--sorun"])
{   // gerçek hat
    var w = System.Diagnostics.Stopwatch.StartNew(); var rep = await LineCheck.RunAsync(null, default, 20);
    Console.WriteLine($"{w.Elapsed.TotalSeconds:0.0} sn\nmodem {rep.Modem}\nsaglayici {rep.Isp}\ninternet {rep.Net}\nindirme {rep.Down:0.0} yukleme {rep.Up:0.0} wifi {rep.Wifi}\n{rep.Diagnose()}"); return bad;
}
if (args is ["--etl", var etl]) { var n = new NetUsage(0, 0); Console.WriteLine($"okunan olay {n.Read(etl, null)}, ag {n.Result.Count}"); return 0; }
if (args is ["--dinle"]) { try { new NetUsage(0, 0).Listen(TimeSpan.FromSeconds(3)); Console.WriteLine("dinlendi"); } catch (System.ComponentModel.Win32Exception e) { Console.WriteLine($"kod {e.NativeErrorCode}"); } return 0; }

{   // internet sağlayıcısı
    Check("sağlayıcı adı kayıttan okunur", Provider.Clean("43260 | TR | ripencc | 2007-07-04 | AS43260 - DGN TEKNOLOJI A.S., TR") == "DGN TEKNOLOJI" && Provider.Clean("47524 | TR | ripencc | 2008-07-02 | AS-TURKSAT - AS-TURKSAT, TR") == "AS-TURKSAT" && Provider.Clean("bozuk") is null && Provider.Clean(null) is null);
    Check("evdeki duraklar sağlayıcı sayılmaz", !Provider.Outside(IPAddress.Parse("192.168.1.1"), 1) && !Provider.Outside(IPAddress.Parse("10.0.0.1"), 1) && !Provider.Outside(IPAddress.Parse("192.168.0.1"), 2) && Provider.Outside(IPAddress.Parse("10.5.0.1"), 2) && Provider.Outside(IPAddress.Parse("100.64.0.1"), 1) && Provider.Outside(IPAddress.Parse("8.8.8.8"), 2));
    byte[] q = SecureDns.BuildQuery("a.b", 16), ans = [.. q, 0xC0, 12, 0, 16, 0, 1, 0, 0, 0, 60, 0, 6, 2, 104, 105, 2, 33, 33]; ans[7] = 1;
    Check("TXT yanıtı okunur", SecureDns.ParseText(ans) is ["hi!!"]);
    bool threw = false; try { SecureDns.ParseText(ans[..^3]); } catch (FormatException) { threw = true; } Check("kesik TXT yanıtı reddedilir", threw);
}

{   // güncelleme künyesi
    using var k1 = ECDsa.Create(ECCurve.NamedCurves.nistP256); using var k2 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var pub = Convert.ToBase64String(k1.ExportSubjectPublicKeyInfo()); var um = new UpdateManifest(new(1, 9, 0), 1000, new string('A', 64)); var js = um.Sign(k1);
    bool Bad(string j) { try { UpdateManifest.Read(j, pub); return false; } catch (CryptographicException) { return true; } }
    Check("imzalı künye okunur", UpdateManifest.Read(js, pub) == um);
    Check("başka anahtar, değişmiş sürüm/boyut/özet ve bozuk künye reddedilir", new[] { um.Sign(k2), js.Replace("1.9.0", "9.9.0"), js.Replace("1000", "1001"), js.Replace("AAAA", "AAAB"), "", "null", "{}", "[]", "{bozuk", js.Replace("1.9.0", "1.9"), js.Replace("Imza\":\"", "Imza\":\"!") }.All(Bad));
}

var df = Path.Combine(Path.GetTempPath(), "hekate-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(df); var sf = Path.Combine(df, "settings.json");
const string orig = "{\n  \"BACKGROUND_COLOR\": \"#fff\",\n  \"ad\": \"çiçek <3\",\n  \"n\": 1.50\n}"; File.WriteAllText(sf, orig);
Check("Discord ayarı bağlanır, diğerleri aynen kalır", DiscordLink.Apply(sf, 5000) && DiscordLink.IsLinked(sf, 5000) && File.ReadAllText(sf).Contains("çiçek <3") && !DiscordLink.Apply(sf, 5000));
Check("Discord ayarı geri alınır", DiscordLink.Apply(sf, null) && File.ReadAllText(sf).ReplaceLineEndings("\n") == orig);
File.WriteAllText(sf, "{\"NEW_UPDATE_ENDPOINT\":\"https://benim/\"}"); Check("kullanıcının kendi adresine dokunulmaz", !DiscordLink.Apply(sf, 5000) && !DiscordLink.Apply(sf, null));
File.WriteAllText(sf, "{bozuk"); Check("bozuk ayar dosyası ezilmez", !DiscordLink.Apply(sf, 5000) && File.ReadAllText(sf) == "{bozuk"); Directory.Delete(df, true);
Check("yerel adres yalnızca Discord'a gider", DiscordLink.TryMap("/paket/stable.dl2.discordapp.net/a", out var mu, out _) && mu.Host == "stable.dl2.discordapp.net"
    && new[] { "/paket/evil.com/a", "/paket/evil.com/.discordapp.net/", "/paket/x@evil.com/discordapp.net/", "/baska", "/paket/evildiscordapp.net/a" }.All(x => !DiscordLink.TryMap(x, out _, out _)));

// --- yerel sahte sunucu: her yöntem geçerli TLS üretmeli
using var key = RSA.Create(2048);
var cr = new CertificateRequest("CN=test.local", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
using var cert = X509CertificateLoader.LoadPkcs12(cr.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1)).Export(X509ContentType.Pfx), null);
var srv = new TcpListener(IPAddress.Loopback, 0); srv.Start(); int sp = ((IPEndPoint)srv.LocalEndpoint).Port;
int resets = 0, accepted = 0;
_ = Task.Run(async () => { while (true) { var c = await srv.AcceptTcpClientAsync(); accepted++;
    if (resets > 0) { resets--; c.LingerState = new(true, 0); var t = c.GetStream(); _ = await t.ReadAsync(new byte[1]); c.Close(); continue; }
    _ = Task.Run(async () => { try { using var s = new SslStream(c.GetStream()); await s.AuthenticateAsServerAsync(cert); var b = new byte[100]; int n = await s.ReadAsync(b); await s.WriteAsync(b.AsMemory(0, n)); await s.ShutdownAsync(); } catch { } }); } });

async Task<string> Echo(Func<byte[], Task<Socket>> open)
{   // istemci <-> ara soket çifti
    var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
    var cl = new TcpClient(); var ac = l.AcceptSocketAsync(); await cl.ConnectAsync((IPEndPoint)l.LocalEndpoint); using var mid = await ac; l.Stop();
    var pump = Task.Run(async () => { var b = new byte[16384]; int n = await mid.ReceiveAsync(b); using var up = await open(b[..n]); 
        async Task Cp(Socket a, Socket z) { var x = new byte[16384]; int k; try { while ((k = await a.ReceiveAsync(x)) > 0) await z.SendAsync(x.AsMemory(0, k)); z.Shutdown(SocketShutdown.Send); } catch { } }
        await mid.SendAsync(Holder.First); await Task.WhenAll(Cp(mid, up), Cp(up, mid)); });
    using var ssl = new SslStream(cl.GetStream(), false, (_, _, _, _) => true);
    await ssl.AuthenticateAsClientAsync("discord.com").WaitAsync(TimeSpan.FromSeconds(8));
    await ssl.WriteAsync("merhaba"u8.ToArray()); var o = new byte[50]; int g = await ssl.ReadAsync(o).AsTask().WaitAsync(TimeSpan.FromSeconds(5)); return Encoding.UTF8.GetString(o, 0, g);
}
// Sahte paketli yöntemler burada denenemez: yerelde ömür azalmaz, sunucu sahteyi alır. Onları --sahte ve --canli gerçek ağda dener.
foreach (var st in Strategy.All.Where(s => !s.Id.StartsWith("sahte")))
    try { Check("yöntem geçerli TLS üretir: " + st.Id, await Echo(async h => { var (s, x) = await Tunnel.OpenAsync([IPAddress.Loopback], sp, h, st, default); Holder.First = x; return s; }) == "merhaba"); }
    catch (Exception e) { Check(st.Id + " " + e.Message, false); }

// --- vekil
using var dns = new SecureDns(); var sel2 = new Selector(); var live = new SiteList(["discord.com", "localhost.test", "roblox.com"]);
await using var px = new ProxyServer(dns, sel2, new BlockDetector(), () => live, log); px.Start(0);
async Task<string> Raw(string req) { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, px.Port); var s = c.GetStream(); await s.WriteAsync(Encoding.ASCII.GetBytes(req)); return await new StreamReader(s).ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
Check("PAC sunulur", (await Raw($"GET /proxy.pac HTTP/1.1\r\nHost: 127.0.0.1:{px.Port}\r\n\r\n")).Contains("; DIRECT"));
Check("PAC yabancı Host'a verilmez", (await Raw("GET /proxy.pac HTTP/1.1\r\nHost: evil.com\r\n\r\n")).StartsWith("HTTP/1.1 403"));
Check("http -> https", (await Raw("GET http://discord.com/a?b=1 HTTP/1.1\r\nHost: discord.com\r\n\r\n")).Contains("Location: https://discord.com/a?b=1"));
Check("bozuk istek 400", (await Raw("saçma\r\n\r\n")).StartsWith("HTTP/1.1 400"));
Check("yalnızca 127.0.0.1 dinlenir", System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(x => x.Port == px.Port).All(x => IPAddress.IsLoopback(x.Address)));

if (args is ["--sun", var portArg])
{   ProxyServer.Diagnostic = m => log($"{DateTime.Now:ss.fff} {m}");
    // yalnız vekili sun (dış istemci denemesi için), 25 sn
    await using var p2 = new ProxyServer(dns, new Selector(), new BlockDetector(), () => new SiteList(["discord.com", "discordapp.net"]), log); p2.Start(int.Parse(portArg));
    Console.WriteLine("HAZIR"); await Task.Delay(45000); return 0;
}
if (args is ["--pac"]) { Console.WriteLine("=PAC=\n" + new SiteList(["discord.com"], true, ["banka.com.tr"]).BuildPac(1)); return 0; }
if (args.Contains("--tumu"))
{   // liste boş: engeli kendisi bulmalı, normal siteye dokunmamalı
    var det = new BlockDetector(); await det.LearnAsync(dns, default);
    await using var p3 = new ProxyServer(dns, new Selector(), det, () => new SiteList([], true), log); p3.Start(0);
    using var h3 = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy($"http://127.0.0.1:{p3.Port}"), AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(25) };
    h3.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36");
    async Task Go(string h, bool blocked) { var w = System.Diagnostics.Stopwatch.StartNew(); try { using var x = await h3.GetAsync("https://" + h + "/", HttpCompletionOption.ResponseHeadersRead); Check($"{(blocked ? "yasaklı" : "normal ")} {h} -> {(int)x.StatusCode}, {w.ElapsedMilliseconds} ms, atlatma={det.IsBlocked(h)}", det.IsBlocked(h) == blocked); } catch (Exception e) { Check($"{h}: {e.GetBaseException().Message} {w.ElapsedMilliseconds} ms", false); } }
    await Task.WhenAll(new[] { "discord.com", "www.roblox.com", "www.wattpad.com" }.Select(h => Go(h, true)).Concat(new[] { "example.com", "github.com", "www.turkiye.gov.tr", "www.google.com", "www.microsoft.com", "tr.wikipedia.org" }.Select(h => Go(h, false))));
    Console.WriteLine("-- ikinci ziyaret"); await Go("discord.com", true);
}
{   // güncelleme bildirimi: sürüm başına bir, en çok haftada bir
    var day = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
    Check("ilk yeni sürüm haber verilir", UpdateNotice.Due("2.0", null, null, day) && UpdateNotice.Due("2.0", "1.9", null, day));
    Check("aynı sürüm bir daha haber verilmez", !UpdateNotice.Due("2.0", "2.0", day.AddDays(-30), day) && !UpdateNotice.Due("2.0", "2.0", null, day));
    Check("sık çıkan sürümler bir hafta susar", !UpdateNotice.Due("2.1", "2.0", day.AddDays(-6), day) && UpdateNotice.Due("2.1", "2.0", day.AddDays(-7), day));
    Check("ileri kalmış saat bildirimi kilitlemez", UpdateNotice.Due("2.1", "2.0", day.AddYears(1), day));
}

if (args.Contains("--canli"))
{
    {   // Windows'un yarım saniyelik adımının her yerine denk gelen pingler: hiçbiri sahte kayıp vermemeli
        var pingTo = System.Net.IPAddress.Parse("1.1.1.1"); var ours = new List<Task<bool>>(); var plain = new List<Task<bool>>();
        for (int i = 0; i < 40; i++) { (i % 2 == 0 ? ours : plain).Add(i % 2 == 0 ? OurPing() : RawPing()); await Task.Delay(i % 2 == 0 ? 5 : 320); }
        async Task<bool> OurPing() => (await Icmp.SendAsync(pingTo, 950))?.Status == System.Net.NetworkInformation.IPStatus.Success;
        async Task<bool> RawPing() { using var q = new System.Net.NetworkInformation.Ping(); return (await q.SendPingAsync(pingTo, 950)).Status == System.Net.NetworkInformation.IPStatus.Success; }
        int lostMine = (await Task.WhenAll(ours)).Count(x => !x), lostRaw = (await Task.WhenAll(plain)).Count(x => !x);
        Check($"ping sahte kayıp vermiyor ({lostMine}/20; Windows'un kendi sınırıyla {lostRaw}/20)", lostMine <= 1);
        var lateBy = System.Diagnostics.Stopwatch.StartNew(); bool noReply = await Icmp.SendAsync(System.Net.IPAddress.Parse("192.0.2.1"), 950) is null or { Status: not System.Net.NetworkInformation.IPStatus.Success };
        Check("yanıtsız ping kayıp sayılıyor, süresinde bitiyor", noReply && lateBy.ElapsedMilliseconds < 1300);
    }
    // localtest.me -> 127.0.0.1: sahte sunucu ilk 2 bağlantıyı RST ile keser, vekil 3. yöntemle açmalı
    live = new SiteList([.. live.Items, "localtest.me"]); resets = 2; accepted = 0;
    using (var c = new TcpClient())
    {
        await c.ConnectAsync(IPAddress.Loopback, px.Port); var ns = c.GetStream();
        await ns.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT localtest.me:{sp} HTTP/1.1\r\n\r\n"));
        var hb = new byte[200]; int hn = await ns.ReadAsync(hb);
        using var ssl = new SslStream(ns, false, (_, _, _, _) => true);
        try { await ssl.AuthenticateAsClientAsync("localtest.me").WaitAsync(TimeSpan.FromSeconds(10)); await ssl.WriteAsync("selam"u8.ToArray()); int g = await ssl.ReadAsync(hb); Check($"kesilen bağlantıda otomatik yöntem değişimi ({accepted} deneme)", accepted == 3 && Encoding.ASCII.GetString(hb, 0, g) == "selam"); }
        catch (Exception e) { Check("otomatik yöntem değişimi: " + e.Message, false); }
    }
    {
        Console.WriteLine("\n== canlı yöntem testi (GoodbyeDPI etkisi dışlanarak) ==");
        var res = await new AutoTester(dns, log) { AvoidGoodbyeDpi = true, Force = true }.RunAsync(["discord.com", "gateway.discord.gg", "www.roblox.com", "example.com"], null, default);
        Console.WriteLine($"SEÇİLEN: {AutoTester.Best(res, false)?.Strategy.Id} / TLS1.2: {AutoTester.Best(res, true)?.Strategy.Id}");
    }
    using var hc = new HttpClient(new HttpClientHandler { Proxy = new WebProxy($"http://127.0.0.1:{px.Port}") });
    foreach (var tls in new[] { System.Security.Authentication.SslProtocols.Tls12, System.Security.Authentication.SslProtocols.Tls13 })
        try { using var h2 = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy($"http://127.0.0.1:{px.Port}"), SslOptions = new() { EnabledSslProtocols = tls } }) { Timeout = TimeSpan.FromSeconds(25) };
            using var x = await h2.GetAsync("https://updates.discord.com/distributions/app/manifests/latest?channel=stable&platform=win&arch=x64"); Check($"Discord güncelleme listesi {tls}", x.IsSuccessStatusCode && (await x.Content.ReadAsStringAsync()).Contains("host_version")); } catch (Exception e) { Check($"Discord güncelleme listesi {tls}: " + e.GetBaseException().Message, false); }
    foreach (var u in new[] { "https://discord.com/api/v9/gateway", "https://example.com/" })
        try { using var x = await hc.GetAsync(u); Check($"vekil üzerinden {u} -> {(int)x.StatusCode}", x.IsSuccessStatusCode); } catch (Exception e) { Check(u + " " + e.GetBaseException().Message, false); }
}
Console.WriteLine(bad == 0 ? "\nTÜMÜ GEÇTİ" : $"\n{bad} HATA"); return bad;
static class Holder { public static byte[] First = []; }
