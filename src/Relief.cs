using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Hekate;

/// <summary>Ayın üstündeki anahtarı kabarık, bir merceğin altındaymış gibi gösterir. Birimler ayın merkezine göredir.</summary>
sealed class Relief : IDisposable
{
    public const float Lens = 73;                      // merceğin yarıçapı: ayın tamamını kaplar
    const float Half = 76, Swell = .17f;
    static readonly Lazy<(GraphicsPath Key, GraphicsPath Flame)> Shapes = new(() =>
    {
        using var m = new Matrix(); m.Scale(1.7f, 1.7f); m.Translate(-32, -32.5f);
        return (Bulge(IconArt.KeyPath(), m), Bulge(IconArt.FlamePath(), m));
    });
    public static GraphicsPath Key => Shapes.Value.Key;
    public static GraphicsPath Flame => Shapes.Value.Flame;

    public readonly float Scale;
    readonly Bitmap _under, _over;                     // altta gölge; üstte ışık, kenar ve mercek parıltısı

    /// <summary>Merceğin büyütmesi: ortadaki noktalar dışa itilir, kenardakiler yerinde kalır.</summary>
    public static PointF Bend(PointF p)
    {
        float q = (p.X * p.X + p.Y * p.Y) / (Lens * Lens); if (q >= 1) return p;
        float s = 1 + Swell * (1 - q); return new(p.X * s, p.Y * s);
    }

    static GraphicsPath Bulge(GraphicsPath p, Matrix m)
    {
        using (p)
        {
            p.Flatten(m, .04f);
            var o = new GraphicsPath(FillMode.Winding); using var it = new GraphicsPathIterator(p); using var part = new GraphicsPath();
            for (int n = it.SubpathCount; n > 0; n--)
            {
                it.NextSubpath(part, out _); var pts = part.PathPoints; var l = new List<PointF>();
                for (int i = 0; i < pts.Length; i++)
                {   // uzun düz kenarlar da eğrilebilsin
                    PointF a = pts[i], b = pts[(i + 1) % pts.Length]; int c = Math.Max(1, (int)(MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) / 1.5f));
                    for (int j = 0; j < c; j++) l.Add(Bend(new(a.X + (b.X - a.X) * j / c, a.Y + (b.Y - a.Y) * j / c)));
                }
                o.AddPolygon(l.ToArray());
            }
            return o;
        }
    }

    public Relief(float k)
    {
        Scale = k; int n = (int)MathF.Ceiling(2 * Half * k); float c = n / 2f;
        var key = Mask(Key, n, k); var flame = Mask(Flame, n, k); var all = new float[n * n];
        for (int i = 0; i < all.Length; i++) all[i] = Math.Min(1, key[i] + flame[i]);
        float[] near = Blur(all, n, 1.1f * k), far = Blur(all, n, 3.4f * k);
        float[] hKey = Blur(key, n, 1.7f * k), hFlame = Blur(flame, n, 2.1f * k);

        _under = Paint(n, (x, y) =>
        {
            float a = .50f * At(far, n, x - 2.4f * k, y - 4.2f * k) + .34f * At(near, n, x - .8f * k, y - 1.4f * k);
            return (Math.Min(.8f, a), 0);
        });
        _over = Paint(n, (x, y) =>
        {
            int i = y * n + x; float white = 0, black = 0;
            void Slope(float[] h, float[] m, float gain)
            {   // sol üstten gelen ışık: ona bakan yamaç aydınlık, karşısı gölgeli
                if (m[i] < .01f) return;
                float gx = At(h, n, x + 1, y) - At(h, n, x - 1, y), gy = At(h, n, x, y + 1) - At(h, n, x, y - 1), s = (gx * .55f + gy * .83f) * k * gain * m[i];
                if (s > 0) white += Math.Min(.62f, s); else black += Math.Min(.50f, -s);
            }
            Slope(hKey, key, 1.5f); Slope(hFlame, flame, 1.6f);

            float dx = (x + .5f - c) / k / Lens, dy = (y + .5f - c) / k / Lens, q = MathF.Sqrt(dx * dx + dy * dy);
            if (q < 1)
            {
                float inside = Math.Clamp((1 - q) * Lens * k, 0, 1), dir = q < .01f ? 0 : -(dx * .55f + dy * .83f) / q;   // 1: ışığa bakan kenar
                black += inside * .30f * MathF.Pow(q, 7) * (.35f + .65f * Math.Max(0, -dir));
                white += inside * (.70f * MathF.Exp(-Sq((q - .962f) / .013f)) * (dir > 0 ? .25f + .75f * dir * dir : .12f + .4f * dir * dir)    // camın ince kenarı
                    + .34f * MathF.Exp(-Sq((q - .87f) / .06f)) * MathF.Pow(Math.Max(0, -dir), 3));                                   // ışığın karşı yanda toplanması
                float u = dx * .83f - dy * .55f, w = dx * .55f + dy * .83f;                                                          // parlama: ışığa dik, yassı leke
                white += inside * .72f * MathF.Exp(-Sq(u / .36f) * 1.2f - Sq((w + .80f - .55f * u * u) / .07f));
            }
            return (Math.Min(1, black), Math.Min(1, white));
        });
    }

    static float Sq(float v) => v * v;

    public void DrawUnder(Graphics g, PointF moon) => Stamp(g, _under, moon);
    public void DrawOver(Graphics g, PointF moon) => Stamp(g, _over, moon);

    /// <summary>Pikselleri birebir basar; yeniden ölçeklemek hem yavaş hem bulanık olurdu.</summary>
    static void Stamp(Graphics g, Bitmap b, PointF moon)
    {
        var at = new[] { moon }; using (var m = g.Transform) m.TransformPoints(at);
        var s = g.Save(); g.ResetTransform(); g.PixelOffsetMode = PixelOffsetMode.None; g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.DrawImageUnscaled(b, (int)MathF.Round(at[0].X - b.Width / 2f), (int)MathF.Round(at[0].Y - b.Height / 2f)); g.Restore(s);
    }

    static float At(float[] p, int n, float x, float y) => p[Math.Clamp((int)(y + .5f), 0, n - 1) * n + Math.Clamp((int)(x + .5f), 0, n - 1)];

    static float[] Mask(GraphicsPath p, int n, float k)
    {
        using var b = new Bitmap(n, n, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TranslateTransform(n / 2f, n / 2f); g.ScaleTransform(k, k); g.FillPath(Brushes.White, p); }
        var px = new int[n * n]; var d = b.LockBits(new(0, 0, n, n), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, px, 0, px.Length); b.UnlockBits(d);
        return Array.ConvertAll(px, v => (v >>> 24) / 255f);
    }

    /// <summary>Her piksel için koyu ve açık katmanın saydamlığını alıp görüntüye çevirir. Koyu katman sıcak kahverengidir.</summary>
    static Bitmap Paint(int n, Func<int, int, (float Black, float White)> f)
    {
        var px = new int[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            var (b, w) = f(x, y); float a = b + w - b * w; if (a < .003f) continue;
            int C(float dark, float light) => (int)(255 * (w * light + (1 - w) * b * dark) + .5f);
            px[y * n + x] = (int)(a * 255 + .5f) << 24 | C(.20f, 1) << 16 | C(.10f, .99f) << 8 | C(.09f, .95f);
        }
        var o = new Bitmap(n, n, PixelFormat.Format32bppPArgb); var d = o.LockBits(new(0, 0, n, n), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        System.Runtime.InteropServices.Marshal.Copy(px, 0, d.Scan0, px.Length); o.UnlockBits(d); return o;
    }

    static float[] Blur(float[] p, int n, float radius)
    {
        int r = Math.Max(1, (int)(radius + .5f)); for (int i = 0; i < 3; i++) p = Pass(Pass(p, n, r), n, r); return p;
    }
    static float[] Pass(float[] p, int n, int r)
    {
        var o = new float[n * n];
        for (int y = 0; y < n; y++)
        {
            float s = 0; int at = y * n; for (int i = -r; i <= r; i++) s += p[at + Math.Clamp(i, 0, n - 1)];
            for (int x = 0; x < n; x++) { o[x * n + y] = s / (2 * r + 1); s += p[at + Math.Min(n - 1, x + r + 1)] - p[at + Math.Max(0, x - r)]; }
        }
        return o;
    }

    public void Dispose() { _under.Dispose(); _over.Dispose(); }
}
