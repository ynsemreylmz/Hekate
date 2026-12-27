using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Hekate;

/// <summary>
/// "Liquid Glass" rengi: düğmeler, altlarındaki görüntüyü bulanıklaştırıp kenarlarında büken cam parçalarıdır.
/// Cam yalnızca düğme ve gezinmede kullanılır; yazı kartları düz ve hafif saydamdır.
/// </summary>
static class Glass
{
    /// <summary>Camın bükecek bir şeyi olsun diye renkli zemin. Birimler panelin 320×500'lük alanıdır.</summary>
    public static void Backdrop(Graphics g, bool dark, float strength)
    {
        (float X, float Y, float R, Color C)[] lights = dark
            ? [(300, 30, 210, Color.FromArgb(120, 20, 150, 190)), (10, 150, 170, Color.FromArgb(90, 90, 70, 220)), (30, 480, 230, Color.FromArgb(170, 40, 90, 235)), (305, 470, 190, Color.FromArgb(165, 190, 50, 170)), (175, 505, 90, Color.FromArgb(120, 255, 150, 80))]
            : [(300, 30, 210, Color.FromArgb(150, 150, 225, 240)), (10, 150, 170, Color.FromArgb(130, 200, 200, 255)), (30, 480, 230, Color.FromArgb(200, 140, 190, 255)), (305, 470, 190, Color.FromArgb(190, 250, 180, 225)), (175, 505, 90, Color.FromArgb(170, 255, 205, 150))];
        foreach (var (x, y, r, c) in lights)
        {
            using var p = new GraphicsPath(); p.AddEllipse(x - r, y - r, 2 * r, 2 * r);
            using var b = new PathGradientBrush(p) { CenterPoint = new(x, y), CenterColor = Color.FromArgb((int)(c.A * strength), c), SurroundColors = [Color.FromArgb(0, c)] };
            b.SetSigmaBellShape(1); g.FillPath(b, p);
        }
    }

    /// <summary>r alanına (hedefin pikselleriyle) cam döker. tint'in saydamlığı camın ne kadar boyalı olduğudur.</summary>
    public static unsafe void Pour(Bitmap target, RectangleF r, float rad, float k, bool dark, Color tint, float hover)
    {
        int m = (int)(22 * k), x0 = Math.Max(0, (int)r.X - m), y0 = Math.Max(0, (int)r.Y - m);
        int w = Math.Min(target.Width, (int)MathF.Ceiling(r.Right) + m) - x0, h = Math.Min(target.Height, (int)MathF.Ceiling(r.Bottom) + m) - y0;
        if (w < 8 || h < 8) return;
        var data = target.LockBits(new(x0, y0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            var src = new int[w * h];
            for (int y = 0; y < h; y++) new ReadOnlySpan<int>((byte*)data.Scan0 + y * data.Stride, w).CopyTo(src.AsSpan(y * w));
            var soft = Blur(Blur(src, w, h, Math.Max(1, (int)(3.5f * k))), w, h, Math.Max(1, (int)(3.5f * k)));

            float hw = r.Width / 2, hh = r.Height / 2, cx = r.X + hw - x0, cy = r.Y + hh - y0;
            rad = Math.Min(rad * k, Math.Min(hw, hh));
            float band = Math.Min(15 * k, Math.Min(hw, hh)), bend = 20 * k, ta = tint.A / 255f, shade = dark ? .30f : .13f;
            for (int y = 0; y < h; y++)
            {
                int* row = (int*)((byte*)data.Scan0 + y * data.Stride);
                for (int x = 0; x < w; x++)
                {
                    float px = x + .5f - cx, py = y + .5f - cy, d = Edge(px, py, hw, hh, rad, out float nx, out float ny);   // d: kenardan içeri uzaklık
                    if (d < -.5f)
                    {   // camın altına düşen yumuşak gölge
                        float sd = -Edge(px, py - 3 * k, hw, hh, rad, out _, out _), fall = 1 - Math.Max(0, sd) / (9 * k);
                        if (fall > 0) row[x] = Scale(src[y * w + x], 1 - shade * fall * fall);
                        continue;
                    }
                    float t = Math.Max(0, 1 - d / band), lens = t * t * t;
                    var (R, G, B) = Sample(soft, w, h, x + nx * lens * bend, y + ny * lens * bend);                          // kenar, dışarıdaki görüntüyü içeri çeker
                    float lum = .3f * R + .59f * G + .11f * B; R = lum + (R - lum) * 1.35f; G = lum + (G - lum) * 1.35f; B = lum + (B - lum) * 1.35f;
                    R += (tint.R - R) * ta; G += (tint.G - G) * ta; B += (tint.B - B) * ta;

                    // ışık sol üstten gelir, karşı kenarda hafifçe yansır
                    float facing = -(nx * .55f + ny * .835f), rim = Math.Clamp(1 - (d - .2f * k) / (1.3f * k), 0, 1);
                    float shine = rim * (facing > 0 ? .30f + .55f * facing : .16f - .30f * facing) * (dark ? .85f : 1) + lens * .10f + (dark ? .05f : .12f) * Math.Max(0, -py / hh) + .10f * hover;
                    shine = Math.Clamp(shine, 0, 1); R += (255 - R) * shine; G += (255 - G) * shine; B += (255 - B) * shine;

                    float cover = Math.Clamp(d + .5f, 0, 1); int s = src[y * w + x];
                    row[x] = 255 << 24 | Mix(s >> 16 & 255, R, cover) << 16 | Mix(s >> 8 & 255, G, cover) << 8 | Mix(s & 255, B, cover);
                }
            }
        }
        finally { target.UnlockBits(data); }
    }

    static int Mix(int a, float b, float v) => (int)Math.Clamp(a + (b - a) * v + .5f, 0, 255);
    static int Scale(int c, float v) => c & 255 << 24 | (int)((c >> 16 & 255) * v) << 16 | (int)((c >> 8 & 255) * v) << 8 | (int)((c & 255) * v);

    /// <summary>Yuvarlatılmış dikdörtgenin kenarına uzaklık (içeride artı) ve dışa bakan yön.</summary>
    static float Edge(float x, float y, float hw, float hh, float rad, out float nx, out float ny)
    {
        float qx = Math.Abs(x) - hw + rad, qy = Math.Abs(y) - hh + rad; int sx = Math.Sign(x), sy = Math.Sign(y);
        if (qx > 0 && qy > 0) { float l = MathF.Sqrt(qx * qx + qy * qy); nx = sx * qx / l; ny = sy * qy / l; return rad - l; }
        if (qx > qy) { nx = sx; ny = 0; return rad - qx; }
        nx = 0; ny = sy; return rad - qy;
    }

    static (float R, float G, float B) Sample(int[] p, int w, int h, float x, float y)
    {
        x = Math.Clamp(x, 0, w - 1.001f); y = Math.Clamp(y, 0, h - 1.001f);
        int ix = (int)x, iy = (int)y, i = iy * w + ix; float fx = x - ix, fy = y - iy;
        int a = p[i], b = p[i + 1], c = p[i + w], d = p[i + w + 1];
        float At(int s) => ((a >> s & 255) * (1 - fx) + (b >> s & 255) * fx) * (1 - fy) + ((c >> s & 255) * (1 - fx) + (d >> s & 255) * fx) * fy;
        return (At(16), At(8), At(0));
    }

    /// <summary>Kutu bulanıklığı: önce satırlar, sonra sütunlar.</summary>
    static int[] Blur(int[] p, int w, int h, int r) => Pass(Pass(p, w, h, r), h, w, r);

    /// <summary>Satırları yumuşatır ve sonucu yan çevirir; iki kez çağrılınca görüntü yerine döner.</summary>
    static int[] Pass(int[] p, int w, int h, int r)
    {
        var o = new int[w * h]; int n = 2 * r + 1;
        for (int y = 0; y < h; y++)
        {
            int R = 0, G = 0, B = 0, at = y * w;
            for (int i = -r; i <= r; i++) { int c = p[at + Math.Clamp(i, 0, w - 1)]; R += c >> 16 & 255; G += c >> 8 & 255; B += c & 255; }
            for (int x = 0; x < w; x++)
            {
                o[x * h + y] = 255 << 24 | R / n << 16 | G / n << 8 | B / n;
                int a = p[at + Math.Min(w - 1, x + r + 1)], z = p[at + Math.Max(0, x - r)];
                R += (a >> 16 & 255) - (z >> 16 & 255); G += (a >> 8 & 255) - (z >> 8 & 255); B += (a & 255) - (z & 255);
            }
        }
        return o;
    }
}
