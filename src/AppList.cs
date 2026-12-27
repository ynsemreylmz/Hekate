using Hekate.Core;

namespace Hekate;

/// <summary>"Uygulamalar" ekranındaki bir seçenek. Installed ve Open yalnızca bilgisayara kurulan programı olanlarda vardır.</summary>
sealed record SiteApp(string Id, string Name, Color Color, string[] Hosts, Func<bool>? Installed = null, Action<int>? Open = null, Func<Image?>? Logo = null);

/// <summary>Hazır uygulamalar. Yenisini eklemek için buraya bir satır yazmak yeter; ayarı, ekranı ve listesi kendiliğinden gelir.</summary>
static class AppList
{
    public static readonly SiteApp[] All =
    [
        new("discord", "Discord", Color.FromArgb(88, 101, 242), SiteList.Discord, () => DiscordApp.Installed, DiscordApp.Open, DiscordApp.Logo),
        new("roblox", "Roblox", Color.FromArgb(84, 88, 104), SiteList.Roblox, () => RobloxApp.Installed, RobloxApp.Open, RobloxApp.Logo),
    ];

    public static bool IsInstalled(SiteApp a) => a.Installed?.Invoke() == true;
}
