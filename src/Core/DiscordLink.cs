using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hekate.Core;

/// <summary>
/// Discord'un güncelleyicisi Windows vekil ayarını yok sayar. Discord'un kendi NEW_UPDATE_ENDPOINT ayarı
/// yerel adrese çevrilince, Discord hangi kısayoldan açılırsa açılsın güncelleyici buradan geçer.
/// </summary>
public static partial class DiscordLink
{
    const string KeyName = "NEW_UPDATE_ENDPOINT";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Endpoint(int port) => $"http://127.0.0.1:{port}/";
    static bool IsOurs(string? v) => v != null && v.StartsWith("http://127.0.0.1:", StringComparison.Ordinal);

    /// <summary>Ayar dosyasını bağlar (port) ya da eski hâline döndürür (null). Kullanıcının kendi değerine dokunmaz.</summary>
    /// <returns>Dosya değiştiyse true.</returns>
    public static bool Apply(string file, int? port)
    {
        if (!Directory.Exists(Path.GetDirectoryName(file))) return false;
        JsonObject o;
        if (!File.Exists(file)) o = [];
        else
            try { if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject x) return false; o = x; }
            catch (JsonException) { return false; }     // anlamadığımız dosyayı ezme

        string? cur = o[KeyName] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
        if (o.ContainsKey(KeyName) && !IsOurs(cur)) return false;
        string? want = port is { } p ? Endpoint(p) : null;
        if (cur == want) return false;
        if (want is null) o.Remove(KeyName); else o[KeyName] = want;

        var tmp = file + ".hekate";
        File.WriteAllText(tmp, o.ToJsonString(Json), new UTF8Encoding(false));
        File.Move(tmp, file, true);
        return true;
    }

    public static bool IsLinked(string file, int port)
    {
        try { return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file))?[KeyName]?.ToString() == Endpoint(port); }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException) { return false; }
    }

    /// <summary>Yerel yolu yalnızca Discord'un güncelleme sunucularına eşler.</summary>
    public static bool TryMap(string path, [NotNullWhen(true)] out Uri? target, out bool manifest)
    {
        target = null;
        manifest = path.StartsWith("/distributions/", StringComparison.Ordinal);
        string? url = manifest ? "https://updates.discord.com" + path
            : PackagePath().Match(path) is { Success: true } m ? $"https://{m.Groups[1].Value}{m.Groups[2].Value}" : null;
        return url != null && Uri.TryCreate(url, UriKind.Absolute, out target);
    }

    /// <summary>Paket adreslerini de yerelden geçirir. Discord paketleri listedeki SHA-256 ile doğrular.</summary>
    public static string RewriteManifest(string json, int port) =>
        PackageUrl().Replace(json, m => $"{Endpoint(port)}paket/{m.Groups[1].Value}/");

    [GeneratedRegex(@"^/paket/((?:[a-z0-9-]+\.)+discordapp\.net)(/.*)$")] private static partial Regex PackagePath();
    [GeneratedRegex(@"https://((?:[a-z0-9-]+\.)+discordapp\.net)/")] private static partial Regex PackageUrl();
}
