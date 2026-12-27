using System.Globalization;
using System.Text.Json;

namespace Hekate.Core;

/// <param name="all">Listede olmayan sitelerde de engel aransın mı?</param>
/// <param name="excluded">"all" açıkken hiç dokunulmayacak siteler.</param>
public sealed class SiteList(IEnumerable<string> raw, bool all = false, IEnumerable<string>? excluded = null)
{
    public static readonly string[] Discord = ["discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.media", "discordcdn.com", "discord.co"];
    public static readonly string[] Roblox = ["roblox.com", "rbxcdn.com"];
    static readonly string[] LocalSuffixes = ["local", "lan", "internal", "home", "corp", "intranet", "localhost", "test", "arpa"];

    readonly HashSet<string> _set = [.. raw.Select(Normalize).OfType<string>()];
    readonly HashSet<string> _excluded = [.. (excluded ?? []).Select(Normalize).OfType<string>()];

    public IReadOnlyList<string> Items => [.. _set];
    public bool All => all;

    /// <summary>Seçilen site: atlatma her zaman uygulanır.</summary>
    public bool Contains(string host) => Match(_set, host);

    /// <summary>Seçilmemiş ama engel denetimi yapılacak site.</summary>
    public bool ShouldDetect(string host) =>
        all && host.Contains('.') && !System.Net.IPAddress.TryParse(host, out _) &&
        !LocalSuffixes.Contains(host[(host.LastIndexOf('.') + 1)..]) && !Match(_excluded, host);

    static bool Match(HashSet<string> set, string host)
    {
        host = host.TrimEnd('.').ToLowerInvariant();
        while (true)
        {
            if (set.Contains(host)) return true;
            int dot = host.IndexOf('.');
            if (dot < 0) return false;
            host = host[(dot + 1)..];
        }
    }

    /// <summary>"https://www.ornek.com/x" gibi girdileri "ornek.com" yapar; geçersizse null.</summary>
    public static string? Normalize(string? s)
    {
        s = (s ?? "").Trim();
        int sch = s.IndexOf("://", StringComparison.Ordinal);
        if (sch >= 0) s = s[(sch + 3)..];
        s = s.Split('/', '?', '#', ':')[0].TrimStart('*', '.').TrimEnd('.');
        if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        try { s = new IdnMapping().GetAscii(s).ToLowerInvariant(); } catch (ArgumentException) { return null; }
        // En az bir nokta: "com" gibi tüm bir uzantı yanlışlıkla eklenemesin.
        return s.Contains('.') && Uri.CheckHostName(s) == UriHostNameType.Dns ? s : null;
    }

    /// <summary>Program kapanırsa tarayıcı DIRECT ile normal bağlantıya döner.</summary>
    public string BuildPac(int port)
    {
        static string Obj(IEnumerable<string> l) => "{" + string.Join(',', l.Select(i => JsonSerializer.Serialize(i) + ":1")) + "}";
        return $$"""
            var d={{Obj(_set)}},x={{Obj(_excluded)}},l={{Obj(LocalSuffixes)}},all={{(all ? "true" : "false")}},P="PROXY 127.0.0.1:{{port}}; DIRECT";
            function has(s,h){while(true){if(s.hasOwnProperty(h))return true;var i=h.indexOf('.');if(i<0)return false;h=h.substring(i+1);} }
            function FindProxyForURL(url,host){
            host=host.toLowerCase();
            if(has(d,host))return P;
            if(!all||(url.substring(0,6)!="https:"&&url.substring(0,4)!="wss:"))return "DIRECT";
            if(host.indexOf('.')<0||host.indexOf(':')>=0||/^[0-9.]+$/.test(host)||l.hasOwnProperty(host.substring(host.lastIndexOf('.')+1))||has(x,host))return "DIRECT";
            return P;}
            """;
    }
}
