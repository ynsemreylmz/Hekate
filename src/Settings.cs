using System.Text.Json;
using System.Text.Json.Serialization;
using Hekate.Core;

namespace Hekate;

public sealed class Settings
{
    static readonly string Root = Program.Trial ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static readonly string Dir = Path.Combine(Root, "Hekate");
    static readonly string OldDir = Path.Combine(Root, "DpiTepsi");
    static readonly string FilePath = Path.Combine(Dir, "ayarlar.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Kullanıcının açtığı ve kapattığı uygulamalar. Burada olmayana hiç dokunulmamıştır: yüklüyse açık, değilse kapalı sayılır.</summary>
    public Dictionary<string, bool> Apps { get; set; } = [];
    /// <summary>Eski sürümlerin kaydı; okununca Apps içine taşınır.</summary>
    public bool? Discord { get; set; }
    public bool? Roblox { get; set; }
    public bool IsOn(string id) => Apps.TryGetValue(id, out var on) ? on : AppList.All.Any(a => a.Id == id && AppList.IsInstalled(a));
    public bool AllBlocked { get; set; }
    /// <summary>Kullanıcının kendi eklediği siteler.</summary>
    public List<string> Sites { get; set; } = [];
    /// <summary>"Tüm yasaklı siteler" açıkken dokunulmayacak siteler.</summary>
    public List<string> Excluded { get; set; } = [];
    public bool DarkTheme { get; set; } = true;
    public string? Color { get; set; }
    /// <summary>Görev çubuğundaki gösterge: ping ve paket kaybı ayrı ayrı açılır.</summary>
    public bool PingMeter { get; set; }
    public bool LossMeter { get; set; }
    public int Version { get; set; }
    /// <summary>Kullanıcının haberdar olduğu son sürüm ve son bildirimin zamanı.</summary>
    public string? NotifiedVersion { get; set; }
    public DateTime? NotifiedAt { get; set; }

    public SiteList ToSiteList() =>
        new([.. AppList.All.Where(a => IsOn(a.Id)).SelectMany(a => a.Hosts), .. Sites], AllBlocked, Excluded);

    public int Port { get; set; } = 48080;
    /// <summary>Ağ kimliği (geri döndürülemez özet) -> o ağda çalışan yöntem.</summary>
    public Dictionary<string, string> Networks { get; set; } = [];
    /// <summary>Bizden önceki Windows vekil bayrakları; kapanışta geri konur.</summary>
    public int? OriginalProxyFlags { get; set; }

    public static Settings Load()
    {
        try
        {
            // Uygulamanın eski adıyla kaydedilmiş ayarları devral.
            if (!Directory.Exists(Dir) && Directory.Exists(OldDir)) Directory.Move(OldDir, Dir);
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new() { Version = 2 };
            s.Sites ??= []; s.Excluded ??= [];
            if (s.Version < 2)
            {   // eski sürümde hazır siteler de aynı listedeydi
                s.Discord = s.Sites.Contains("discord.com"); s.Roblox = s.Sites.Contains("roblox.com");
                s.Sites.RemoveAll(x => SiteList.Discord.Contains(x) || SiteList.Roblox.Contains(x));
                s.Version = 2;
            }
            s.Networks ??= []; s.Apps ??= [];
            if (s.Discord is { } d) s.Apps.TryAdd("discord", d);
            if (s.Roblox is { } b) s.Apps.TryAdd("roblox", b);
            s.Discord = s.Roblox = null;
            if (s.Port is < 1024 or > 65535) s.Port = 48080;
            return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new() { Version = 2 }; }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, true);
    }
}
