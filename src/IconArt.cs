using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Hekate;

public enum AppState { Off, Preparing, On, Problem }

/// <summary>Uygulama simgesi: hilalden bir anahtar, içinde meşale alevi. Rengi durumu gösterir.</summary>
static class IconArt
{
    public static (Color A, Color B) Colors(AppState s) => s switch
    {
        AppState.On => (Color.FromArgb(91, 63, 168), Color.FromArgb(36, 26, 82)),
        AppState.Preparing => (Color.FromArgb(255, 190, 70), Color.FromArgb(240, 130, 40)),
        AppState.Problem => (Color.FromArgb(250, 110, 100), Color.FromArgb(205, 50, 70)),
        _ => (Color.FromArgb(150, 156, 168), Color.FromArgb(104, 110, 124)),
    };

    /// <summary>Alevin rengi; açıkken meşale altını.</summary>
    static Color Flame(AppState s) => s switch
    {
        AppState.On => Gold,
        AppState.Preparing => Color.FromArgb(255, 240, 184),
        AppState.Problem => Color.FromArgb(255, 217, 168),
        _ => Color.FromArgb(213, 216, 224),
    };
    public static readonly Color Gold = Color.FromArgb(255, 194, 77);

    /// <summary>64 birimlik alanda çizilir.</summary>
    public static void Draw(Graphics g, RectangleF r, AppState state)
    {
        var old = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TranslateTransform(r.X, r.Y);
        g.ScaleTransform(r.Width / 64f, r.Height / 64f);
        var (a, b) = Colors(state);
        using (var bg = Rounded(new(1, 1, 62, 62), 16))
        using (var br = new LinearGradientBrush(new PointF(0, 0), new PointF(64, 64), a, b)) g.FillPath(br, bg);

        DrawKey(g, Color.White, Flame(state));
        g.Restore(old);
    }

    /// <summary>Ay anahtarı, 64 birimlik alanda.</summary>
    public static void DrawKey(Graphics g, Color keyColor, Color flameColor)
    {
        using (var kb = new SolidBrush(keyColor)) using (var key = KeyPath()) g.FillPath(kb, key);
        using (var fb = new SolidBrush(flameColor)) using (var flame = FlamePath()) g.FillPath(fb, flame);
    }

    public static GraphicsPath KeyPath()
    {
        var key = new GraphicsPath(FillMode.Winding);
        key.AddArc(17, 7.5f, 30, 30, -54.63f, 289.26f);                 // hilalin dışı
        key.AddArc(20.7f, 6.2f, 22.6f, 22.6f, 219.79f, -259.58f);       // hilalin içi
        key.CloseFigure();
        key.AddPolygon([new PointF(29.3f, 36), new(34.7f, 36), new(34.7f, 42), new(43, 42), new(43, 47), new(34.7f, 47),
            new(34.7f, 50.5f), new(41, 50.5f), new(41, 55.5f), new(34.7f, 55.5f), new(34.7f, 57.5f), new(29.3f, 57.5f)]);   // sap ve dişler
        return key;
    }

    public static GraphicsPath FlamePath()
    {
        var flame = new GraphicsPath();
        flame.AddBeziers([new PointF(0, 0), new(-6, 0), new(-8.5f, -5), new(-6.5f, -9.5f), new(-5, -13), new(-1, -14.5f), new(0, -21),
            new(2, -15.5f), new(7.5f, -12.5f), new(6.8f, -6), new(6.3f, -2), new(4, 0), new(0, 0)]);
        using var m = new Matrix(.88f, 0, 0, .88f, 32, 26.5f); flame.Transform(m);
        return flame;
    }

    public static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Bitmap Render(int size, AppState s)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        Draw(g, new(0, 0, size, size), s);
        return bmp;
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(nint h);

    public static Icon Tray(AppState s)
    {
        using var bmp = Render(Math.Max(16, SystemInformation.SmallIconSize.Width * 2), s);
        nint h = bmp.GetHicon();
        try { using var tmp = Icon.FromHandle(h); return (Icon)tmp.Clone(); }
        finally { DestroyIcon(h); }
    }
}
