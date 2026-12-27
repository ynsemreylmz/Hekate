using System.Runtime.InteropServices;

namespace Hekate;

sealed record Theme(bool Dark, Color SkyTop, Color SkyBottom, Color Back, Color Card, Color Hover, Color Line, Color Text, Color Soft,
    Color Accent, Color OnAccent, Color Track, Color Gold)
{
    /// <summary>Karanlık tema: gece göğü.</summary>
    public static readonly Theme Night = new(true, Color.FromArgb(16, 11, 36), Color.FromArgb(50, 34, 104), Color.FromArgb(24, 17, 50),
        Color.FromArgb(63, 50, 118), Color.FromArgb(78, 63, 142), Color.FromArgb(84, 70, 146), Color.FromArgb(246, 244, 253), Color.FromArgb(182, 174, 214),
        Color.FromArgb(146, 120, 238), Color.FromArgb(22, 15, 48), Color.FromArgb(94, 84, 140), IconArt.Gold);

    /// <summary>Açık tema: tan vakti.</summary>
    public static readonly Theme Day = new(false, Color.FromArgb(251, 249, 255), Color.FromArgb(222, 211, 246), Color.FromArgb(244, 240, 252),
        Color.FromArgb(255, 255, 255), Color.FromArgb(240, 234, 253), Color.FromArgb(228, 221, 243), Color.FromArgb(36, 26, 72), Color.FromArgb(92, 82, 128),
        Color.FromArgb(112, 84, 212), Color.White, Color.FromArgb(190, 181, 214), Color.FromArgb(158, 90, 0));

    public static Theme Of(bool dark) => dark ? Night : Day;

    /// <summary>İki tema arasındaki geçişin v anı (0: açık, 1: karanlık).</summary>
    public static Theme Blend(float v)
    {
        if (v <= 0) return Day;
        if (v >= 1) return Night;
        Color M(Func<Theme, Color> c) => Mix(c(Day), c(Night), v);
        return new(v > .5f, M(t => t.SkyTop), M(t => t.SkyBottom), M(t => t.Back), M(t => t.Card), M(t => t.Hover), M(t => t.Line), M(t => t.Text), M(t => t.Soft),
            M(t => t.Accent), M(t => t.OnAccent), M(t => t.Track), M(t => t.Gold));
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
