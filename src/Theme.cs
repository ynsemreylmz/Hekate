using System.Runtime.InteropServices;

namespace Hekate;

sealed record Theme(bool Dark, Color SkyTop, Color SkyBottom, Color Back, Color Card, Color Hover, Color Line, Color Text, Color Soft,
    Color Accent, Color OnAccent, Color Track, Color Gold, MoonColors Moon)
{
    /// <summary>"Liquid Glass" seçili: düğmeler cam, kartlar hafif saydam.</summary>
    public bool Glass { get; init; }

    static Theme Clear(Theme t) => t.Dark
        ? t with { Glass = true, SkyTop = Color.FromArgb(10, 14, 32), SkyBottom = Color.FromArgb(24, 24, 58), Back = Color.FromArgb(18, 20, 44), Card = Color.FromArgb(44, 48, 82), Hover = Color.FromArgb(60, 66, 106), Line = Color.FromArgb(92, 98, 140),
            Text = Color.White, Soft = Color.FromArgb(214, 219, 238), Accent = Color.FromArgb(50, 140, 255), OnAccent = Color.FromArgb(6, 14, 40), Track = Color.FromArgb(104, 110, 148) }
        : t with { Glass = true, SkyTop = Color.FromArgb(246, 250, 255), SkyBottom = Color.FromArgb(226, 232, 252), Back = Color.FromArgb(240, 244, 254), Card = Color.White, Hover = Color.FromArgb(232, 240, 255), Line = Color.FromArgb(204, 212, 232),
            Text = Color.FromArgb(14, 20, 44), Soft = Color.FromArgb(66, 74, 104), Accent = Color.FromArgb(0, 98, 206), OnAccent = Color.White, Track = Color.FromArgb(168, 178, 206) };

    /// <summary>Karanlık tema: gece göğü. Açık tema: tan vakti. Buradaki tonlar mor paletindir, diğerleri bunlardan türer.</summary>
    static readonly Theme Night = new(true, Color.FromArgb(16, 11, 36), Color.FromArgb(50, 34, 104), Color.FromArgb(24, 17, 50),
        Color.FromArgb(63, 50, 118), Color.FromArgb(78, 63, 142), Color.FromArgb(84, 70, 146), Color.FromArgb(246, 244, 253), Color.FromArgb(182, 174, 214),
        Color.FromArgb(146, 120, 238), Color.FromArgb(22, 15, 48), Color.FromArgb(94, 84, 140), IconArt.Gold, MoonColors.Purple);
    static readonly Theme Day = new(false, Color.FromArgb(251, 249, 255), Color.FromArgb(222, 211, 246), Color.FromArgb(244, 240, 252),
        Color.FromArgb(255, 255, 255), Color.FromArgb(240, 234, 253), Color.FromArgb(228, 221, 243), Color.FromArgb(36, 26, 72), Color.FromArgb(92, 82, 128),
        Color.FromArgb(112, 84, 212), Color.White, Color.FromArgb(190, 181, 214), Color.FromArgb(150, 84, 0), MoonColors.Purple);

    static readonly Dictionary<(bool, string), Theme> Made = [];

    public static Theme Of(bool dark, string? color)
    {
        var p = Palette.Of(color);
        if (Made.TryGetValue((dark, p.Id), out var t)) return t;
        var b = dark ? Night : Day;
        t = new(dark, p.Tint(b.SkyTop, dark), p.Tint(b.SkyBottom, dark), p.Tint(b.Back, dark), p.Tint(b.Card, dark), p.Tint(b.Hover, dark), p.Tint(b.Line, dark),
            p.Tint(b.Text), p.Tint(b.Soft), p.Tint(b.Accent), p.Tint(b.OnAccent), p.Tint(b.Track, dark), b.Gold, b.Moon.Tint(p));
        if (p.Id == "siyah") t = dark ? t with { Accent = Color.FromArgb(222, 156, 44), OnAccent = Color.FromArgb(24, 18, 6) } : t with { Accent = Color.FromArgb(48, 48, 54) };   // gri düğme kapalı sanılmasın
        if (p.Id == "gri") t = dark ? t with { Accent = Color.FromArgb(208, 212, 220), OnAccent = Color.FromArgb(26, 28, 32),   // gümüş: kapalı düğme sanılmasın
                SkyTop = Color.FromArgb(32, 34, 38), SkyBottom = Color.FromArgb(56, 59, 65), Back = Color.FromArgb(40, 42, 47), Card = Color.FromArgb(75, 78, 86), Hover = Color.FromArgb(91, 95, 104),
                Line = Color.FromArgb(100, 104, 113), Soft = Color.FromArgb(200, 203, 210), Track = Color.FromArgb(114, 118, 128) }   // siyahtan ayrılsın
            : t with { Accent = Color.FromArgb(88, 94, 106), SkyTop = Color.FromArgb(238, 239, 242), SkyBottom = Color.FromArgb(208, 211, 217), Back = Color.FromArgb(228, 230, 234) };   // siyahın açık halinden ayrılsın
        if (p.Id == "lacivert" && !dark) t = t with { Accent = Color.FromArgb(44, 66, 156) };   // maviden ayrılsın
        if (p.Id == "altin" && dark) t = t with { Accent = Color.FromArgb(226, 178, 58) };   // hardal değil, altın
        if (p.Id == "cam") t = Clear(t);
        return Made[(dark, p.Id)] = t;
    }

    /// <summary>a'dan b'ye geçişin v anı.</summary>
    public static Theme Blend(Theme a, Theme b, float v)
    {
        if (v >= 1) return b;
        Color M(Func<Theme, Color> c) => Mix(c(a), c(b), v);
        return new(b.Dark, M(t => t.SkyTop), M(t => t.SkyBottom), M(t => t.Back), M(t => t.Card), M(t => t.Hover), M(t => t.Line), M(t => t.Text), M(t => t.Soft),
            M(t => t.Accent), M(t => t.OnAccent), M(t => t.Track), M(t => t.Gold), new(M(t => t.Moon.DarkA), M(t => t.Moon.DarkB), M(t => t.Moon.LitA), M(t => t.Moon.LitB),
            M(t => t.Moon.KeyOn), M(t => t.Moon.KeyOff), M(t => t.Moon.FlameOff), M(t => t.Moon.Glow))) { Glass = b.Glass };
    }

    public static Color Mix(Color a, Color b, float v) => Color.FromArgb((int)(a.R + (b.R - a.R) * v), (int)(a.G + (b.G - a.G) * v), (int)(a.B + (b.B - a.B) * v));

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h, int attr, ref int v, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(nint h, string app, string? id);
    public void ApplyScrollbar(Control c) { if (Dark) SetWindowTheme(c.Handle, "DarkMode_Explorer", null); }

    public void ApplyTo(Form f, bool roundPopup = false)
    {
        int dark = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);
        if (!roundPopup) return;
        int round = 2; DwmSetWindowAttribute(f.Handle, 33, ref round, 4);
        int line = Line.R | Line.G << 8 | Line.B << 16; DwmSetWindowAttribute(f.Handle, 34, ref line, 4);
    }
}

/// <summary>Ayın karanlık yüzü, hilali, üzerindeki anahtar ve halesi.</summary>
sealed record MoonColors(Color DarkA, Color DarkB, Color LitA, Color LitB, Color KeyOn, Color KeyOff, Color FlameOff, Color Glow)
{
    public static readonly MoonColors Purple = new(Color.FromArgb(58, 44, 112), Color.FromArgb(34, 25, 74), Color.FromArgb(196, 186, 226), Color.FromArgb(150, 138, 196),
        Color.FromArgb(52, 34, 112), Color.FromArgb(214, 206, 240), Color.FromArgb(134, 120, 184), Color.FromArgb(150, 115, 230));

    public MoonColors Tint(Palette p) => new(p.Tint(DarkA), p.Tint(DarkB), p.Tint(LitA), p.Tint(LitB), p.Tint(KeyOn), p.Tint(KeyOff), p.Tint(FlameOff), p.Tint(Glow));
}
