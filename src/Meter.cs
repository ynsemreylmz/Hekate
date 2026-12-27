using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using Hekate.Core;
using Microsoft.Win32;

namespace Hekate;

/// <summary>Görev çubuğunda, simgelerin hemen solunda duran ping ve paket kaybı göstergesi.</summary>
sealed class Meter : Form
{
    const int PingW = 66, LossW = 50, Between = 2, Gap = 6;
    static int WidthOf(bool ping, bool loss) => ping && loss ? PingW + Between + LossW : ping ? PingW : LossW;
    readonly System.Windows.Forms.Timer _place = new() { Interval = 500 };
    readonly ToolTip _tip = new() { InitialDelay = 300, ReshowDelay = 100 };
    readonly WinEventProc _onForeground;
    readonly nint _hook;
    LinkStats _s;
    string _isp = "";
    bool _ping, _loss;
    Rectangle _at;
    bool _light;
    int _tick;

    public Meter(Action click, bool ping, bool loss)
    {
        (_ping, _loss) = (ping, loss);
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
        Text = "Hekate ping"; Cursor = Cursors.Hand;
        MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) click(); };
        _place.Tick += (_, _) => Place();
        _onForeground = (_, _, _, _, _, _, _) => Place();      // görev çubuğuna tıklanınca altında kalmasın
        _hook = SetWinEventHook(3, 3, 0, _onForeground, 0, 0, 2);
        _ = Handle;
        Place(); _place.Start();
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x80000 | 0x8000000 | 0x80 | 0x8; return c; } }   // katmanlı, odak almaz, Alt+Tab'da yok, üstte

    public void Choose(bool ping, bool loss) { (_ping, _loss) = (ping, loss); _tick = 0; Place(); Tip(); }

    public void Bind(LinkStats s, string? isp, int? ispMs)
    {
        var line = ispMs is { } ms ? $"{isp ?? "Sağlayıcı"}: {ms} ms" : isp ?? "";
        if (IsDisposed || s == _s && line == _isp) return;
        bool paint = s != _s;
        _s = s; _isp = line;
        if (paint) Paint();
        Tip();
    }

    void Tip()
    {
        string ping = _s.Ping is { } p ? $"İnternet: {p} ms" : "İnternet: yanıt yok", loss = _s.Loss is { } l ? $"Paket kaybı: %{l} (son 1 dakika)" : "Paket kaybı: ölçülemiyor";
        _tip.SetToolTip(this, (_isp.Length > 0 ? _isp + "\n" : "") + (_ping && _loss ? ping + "\n" + loss : _ping ? ping : loss));
    }

    // ---- yer ----
    void Place()
    {
        if (IsDisposed) return;
        nint bar = FindWindowW("Shell_TrayWnd", null), tray = bar == 0 ? 0 : FindWindowExW(bar, 0, "TrayNotifyWnd", null);
        if (tray == 0 || !IsWindowVisible(bar) || !GetWindowRect(bar, out var b) || !GetWindowRect(tray, out var t) || b.Width < b.Height || Hidden(b) || FullScreen(b)) { if (Visible) Hide(); return; }
        float k = GetDpiForWindow(bar) / 96f;
        var size = new Size((int)(WidthOf(_ping, _loss) * k), b.Height);
        int gap = (int)(Gap * k), x = t.Left - size.Width - gap;
        if (_tick++ % 4 == 0 || !Visible) x = Dodge(bar, b, new(new(x, b.Top), size), gap); else x = Math.Min(x, _at.X);
        var at = new Rectangle(new(x, b.Top), size);
        bool light = LightTaskbar(), moved = at != _at, redraw = at.Size != _at.Size || light != _light || !Visible;
        _at = at; _light = light;
        if (!Visible) Show();
        SetWindowPos(Handle, -1, at.X, at.Y, at.Width, at.Height, 0x10 | (moved ? 0u : 0x3u));
        if (redraw || moved) Paint();
    }

    /// <summary>Kendiliğinden gizlenen görev çubuğu ekranın dışına kaymışsa.</summary>
    static bool Hidden(Rect b) { var s = Screen.PrimaryScreen!.Bounds; return b.Top >= s.Bottom - 6 || b.Bottom <= s.Top + 6; }

    static bool FullScreen(Rect bar)
    {
        nint f = GetForegroundWindow();
        if (f == 0 || !GetWindowRect(f, out var r)) return false;
        var s = Screen.PrimaryScreen!.Bounds;
        return r.Left <= s.Left && r.Top <= s.Top && r.Right >= s.Right && r.Bottom >= s.Bottom && ClassOf(f) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow" or "ForegroundStaging");
    }

    /// <summary>Aynı yerde başka bir programın göstergesi varsa onun soluna geçer.</summary>
    int Dodge(nint bar, Rect b, Rectangle me, int gap)
    {
        GetWindowThreadProcessId(bar, out uint shell);
        var others = new List<Rect>();
        bool Look(nint h, nint _)
        {
            if (h == Handle || !IsWindowVisible(h) || !GetWindowRect(h, out var r)) return true;
            if (r.Top < b.Top - 4 || r.Bottom > b.Bottom + 4 || r.Width < 8 || r.Height < 8 || r.Width > b.Width / 3) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == shell || pid == Environment.ProcessId) return true;
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            others.Add(r); return true;
        }
        EnumWindows(Look, 0); EnumChildWindows(bar, Look, 0);
        foreach (var r in others.OrderByDescending(r => r.Right))
            if (r.Left < me.Right && r.Right > me.Left) me.X = r.Left - me.Width - gap;
        return Math.Max(me.X, b.Left);
    }

    static bool LightTaskbar()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue("SystemUsesLightTheme") is 1;
    }

    static string ClassOf(nint h) { var s = new StringBuilder(64); GetClassNameW(h, s, 64); return s.ToString(); }

    // ---- çizim ----
    static Color Level(int? v, int good, int fair, bool light) => v is null ? (light ? Color.FromArgb(120, 120, 130) : Color.FromArgb(150, 150, 160))
        : v <= good ? (light ? Color.FromArgb(20, 140, 70) : Color.FromArgb(80, 214, 130)) : v <= fair ? (light ? Color.FromArgb(180, 110, 0) : IconArt.Gold) : (light ? Color.FromArgb(200, 40, 50) : Color.FromArgb(255, 100, 105));

    public static Bitmap Draw(LinkStats s, Size size, bool light, bool ping = true, bool loss = true)
    {
        var bmp = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(1, 0, 0, 0));                     // tamamen saydam nokta tıklanamaz
        float k = size.Width / (float)WidthOf(ping, loss);
        g.ScaleTransform(k, k); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float cy = size.Height / k / 2;
        Color text = light ? Color.FromArgb(28, 28, 32) : Color.White, c1 = Level(s.Ping, 60, 120, light), c2 = Level(s.Loss, 2, 5, light);
        using var f = new Font("Segoe UI Semibold", 12.5f, GraphicsUnit.Pixel);
        if (ping)
        {
            using (var p = new Pen(c1, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })   // nabız
                g.DrawLines(p, [new PointF(3, cy), new(6.5f, cy), new(9, cy - 6), new(12.5f, cy + 6), new(15, cy), new(18, cy)]);
            Value(23, 41, s.Ping is { } ms ? $"{Math.Min(ms, 999)} ms" : "– ms", c1);
        }
        if (!loss) return bmp;
        if (!ping) g.TranslateTransform(-(PingW + Between), 0);
        using (var p = new Pen(c2, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {   // paket kutusu
            g.DrawPolygon(p, [new PointF(77, cy - 6.5f), new(83, cy - 3.5f), new(83, cy + 3.5f), new(77, cy + 6.5f), new(71, cy + 3.5f), new(71, cy - 3.5f)]);
            g.DrawLines(p, [new PointF(71, cy - 3.5f), new(77, cy - .5f), new(83, cy - 3.5f)]); g.DrawLine(p, 77, cy - .5f, 77, cy + 6.5f);
        }
        Value(87, 30, s.Loss is { } l ? $"%{l}" : "%–", c2);
        return bmp;

        void Value(float x, float w, string t, Color c)
        {
            using var b = new SolidBrush(text); using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(t, f, b, new RectangleF(x - 4, cy - 12, w + 8, 18), sf);
            using var bar = IconArt.Rounded(new(x, cy + 7.5f, w, 3), 1.49f); using var bb = new SolidBrush(c); g.FillPath(bb, bar);
        }
    }

    new void Paint()
    {
        if (_at.Width <= 0) return;
        using var bmp = Draw(_s, _at.Size, _light, _ping, _loss);
        nint screen = GetDC(0), mem = CreateCompatibleDC(screen), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hb);
        try
        {
            var pos = _at.Location; var size = _at.Size; var zero = Point.Empty;
            int blend = 0 | 0 << 8 | 255 << 16 | 1 << 24;      // AC_SRC_OVER, nokta başına saydamlık
            UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref zero, 0, ref blend, 2);
        }
        finally { SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(0, screen); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _place.Dispose(); _tip.Dispose(); }
        UnhookWinEvent(_hook);
        base.Dispose(disposing);
    }

    struct Rect { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    delegate bool EnumProc(nint h, nint l);
    delegate void WinEventProc(nint hook, uint ev, nint h, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowExW(nint parent, nint after, string cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint h, EnumProc p, nint l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint min, uint max, nint mod, WinEventProc p, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(nint h, nint dst, ref Point pos, ref Size size, nint src, ref Point from, int key, ref int blend, int flags);
    [DllImport("user32.dll")] static extern nint GetDC(nint h);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, int a, out int v, int size);
}
