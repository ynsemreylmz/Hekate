namespace Hekate;

/// <summary>Kullanıcının seçebildiği renk. Bütün tonlar mor temadan, parlaklığı korunarak türetilir; böylece okunaklılık değişmez.</summary>
/// <param name="Hue">Renk açısı (derece).</param>
/// <param name="Sat">Mora göre doygunluk çarpanı.</param>
/// <param name="Dim">Karanlık temada zeminin parlaklık çarpanı.</param>
/// <param name="Pale">Çok açık tonlarda ek doygunluk çarpanı.</param>
sealed record Palette(string Id, string Name, float Hue, float Sat, float Dim, Color Swatch, float Pale = 1)
{
    public static readonly Palette[] All =
    [
        new("mor", "Mor", -1, 1, 1, Color.FromArgb(146, 120, 238)),
        new("lacivert", "Lacivert", 226, 1.1f, .5f, Color.FromArgb(44, 66, 156)),
        new("mavi", "Mavi", 212, 1.05f, 1, Color.FromArgb(64, 142, 244)),
        new("turkuaz", "Turkuaz", 184, .95f, .9f, Color.FromArgb(34, 184, 196), Pale: .6f),
        new("yesil", "Yeşil", 146, .9f, .95f, Color.FromArgb(44, 176, 104), Pale: .5f),
        new("altin", "Altın", 42, .85f, .75f, Color.FromArgb(240, 192, 64), Pale: .75f),
        new("turuncu", "Turuncu", 22, 1, .85f, Color.FromArgb(244, 130, 50)),
        new("kirmizi", "Kırmızı", 354, .95f, .9f, Color.FromArgb(222, 54, 68)),
        new("pembe", "Pembe", 326, 1, 1, Color.FromArgb(240, 110, 184)),
        new("siyah", "Siyah", 240, .06f, .42f, Color.FromArgb(18, 18, 20)),
        new("gri", "Gri", 220, .1f, 1.1f, Color.FromArgb(142, 146, 154)),
        new("cam", "Liquid Glass", 226, .5f, .6f, Color.FromArgb(150, 200, 250)),   // hep sonda kalır
    ];

    public static Palette Of(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    /// <summary>Mor temadaki bir rengin bu paletteki karşılığı.</summary>
    public Color Tint(Color c, bool ground = false)
    {
        if (Hue < 0) return c;
        float s = Math.Min(1, c.GetSaturation() * Sat), lo = 0, hi = 1;
        if (Luminance(c) > .6) s *= Pale;
        double want = Luminance(c) * (ground ? Dim : 1);
        for (int i = 0; i < 14; i++) { float m = (lo + hi) / 2; if (Luminance(Hsl(Hue, s, m)) < want) lo = m; else hi = m; }
        return Hsl(Hue, s, (lo + hi) / 2);
    }

    static Color Hsl(float h, float s, float l)
    {
        float a = s * Math.Min(l, 1 - l);
        int F(float n) { float k = (n + h / 30) % 12; return (int)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)))); }
        return Color.FromArgb(F(0), F(8), F(4));
    }

    public static double Luminance(Color c)
    {
        static double L(int v) { double x = v / 255.0; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); }
        return .2126 * L(c.R) + .7152 * L(c.G) + .0722 * L(c.B);
    }
    public static double Contrast(Color a, Color b) { double x = Luminance(a), y = Luminance(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }
}
