using System.Runtime.InteropServices;

namespace Hekate;

sealed record Theme(bool Dark, Color Back, Color Card, Color Hover, Color Line, Color Text, Color Soft, Color Accent, Color OnAccent, Color Track)
{
    /// <summary>Uygulamanın tek teması: gece göğü.</summary>
    public static readonly Theme Night = new(true, Color.FromArgb(24, 17, 50), Color.FromArgb(63, 50, 118), Color.FromArgb(78, 63, 142), Color.FromArgb(84, 70, 146),
        Color.FromArgb(246, 244, 253), Color.FromArgb(182, 174, 214), Color.FromArgb(146, 120, 238), Color.FromArgb(22, 15, 48), Color.FromArgb(94, 84, 140));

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
