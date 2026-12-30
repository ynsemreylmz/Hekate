using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Hekate.Core;
using Microsoft.Win32;

namespace Hekate;

/// <summary>
/// Simgelerin hemen solunda duran ping ve paket kaybı göstergesi. Görev çubuğunun alt penceresidir: çubukla birlikte kayar, gizlenir ve menülerin altında kalır.
/// Alt pencere explorer ile aynı girdi kuyruğunu paylaşır; Hekate'nin işleri görev çubuğunu bekletmesin diye kendi iş parçacığında yaşar.
/// </summary>
sealed class Meter : IDisposable
{
    const int PingW = 66, LossW = 50, Between = 2, Gap = 6;
    static int WidthOf(bool ping, bool loss) => ping && loss ? PingW + Between + LossW : ping ? PingW : LossW;
    readonly Thread _thread;
    readonly SynchronizationContext? _owner = SynchronizationContext.Current;
    readonly ManualResetEventSlim _ready = new();
    readonly Action _click;
    SynchronizationContext _ui = null!;
    Child _win = null!;
    LinkStats _s;
    string _isp = "", _tipText = "";
    bool _ping, _loss, _light;
    Rectangle _at;                   // çubuğun içindeki yeri
    int _tick;

    public Meter(Action click, bool ping, bool loss)
    {
        (_click, _ping, _loss) = (click, ping, loss);
        _thread = new(Run) { IsBackground = true, Name = "gösterge" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start(); _ready.Wait();
    }

    void Run()
    {
        _ui = new WindowsFormsSynchronizationContext(); SynchronizationContext.SetSynchronizationContext(_ui);
        _win = new(this);
        using var place = new System.Windows.Forms.Timer { Interval = 500 };
        place.Tick += (_, _) => Place();
        _ui.Post(_ => Place(), null); place.Start();
        _ready.Set();
        Application.Run();
        _win.Drop();
    }

    public void Choose(bool ping, bool loss) => _ui.Post(_ => { (_ping, _loss) = (ping, loss); _tick = 0; Place(); Tip(); }, null);

    public void Bind(LinkStats s, string? isp, int? ispMs) => _ui.Post(_ =>
    {
        var line = ispMs is { } ms ? $"{isp ?? "Sağlayıcı"}: {ms} ms" : isp ?? "";
        if (s == _s && line == _isp) return;
        bool paint = s != _s;
        _s = s; _isp = line;
        if (paint) Paint();
        Tip();
    }, null);

    public void Dispose() { _ui.Post(_ => Application.ExitThread(), null); _thread.Join(2000); }

    void Tip()
    {
        string ping = _s.Ping is { } p ? $"İnternet: {p} ms" : "İnternet: yanıt yok", loss = _s.Loss is { } l ? $"Paket kaybı: %{l} (son 1 dakika)" : "Paket kaybı: ölçülemiyor";
        _tipText = (_isp.Length > 0 ? _isp + "\n" : "") + (_ping && _loss ? ping + "\n" + loss : _ping ? ping : loss);
    }

    // ---- yer ----
    void Place()
    {
        nint bar = FindWindowW("Shell_TrayWnd", null), tray = bar == 0 ? 0 : FindWindowExW(bar, 0, "TrayNotifyWnd", null);
        if (tray == 0 || !GetWindowRect(bar, out var b) || !GetWindowRect(tray, out var t) || b.Width < b.Height) { _win.Drop(); return; }
        if (!_win.In(bar)) { _win.Drop(); _at = default; if (!_win.Enter(bar)) return; }      // ilk açılış ya da explorer yeniden başladı

        float k = GetDpiForWindow(bar) / 96f;
        var size = new Size((int)(WidthOf(_ping, _loss) * k), b.Height);
        int gap = (int)(Gap * k), x = FreeEdge(bar, t.Left) - size.Width - gap;
        if (_tick++ % 4 == 0 && OnScreen(b)) x = Dodge(bar, b, new(new(x, b.Top), size), gap); else if (_at.Width > 0) x = Math.Min(x, b.Left + _at.X);
        var at = new Rectangle(new(x - b.Left, 0), size);
        bool light = LightTaskbar(), moved = at != _at, redraw = at.Size != _at.Size || light != _light;
        _at = at; _light = light;
        if (redraw) Paint();
        if (moved || GetWindow(_win.Handle, 3) != 0) SetWindowPos(_win.Handle, 0, at.X, at.Y, at.Width, at.Height, 0x50);
    }

    /// <summary>
    /// Simgelerin solundaki boş yerin sağ sınırı. Windows 10'un haberler ve hava durumu düğmesi açıksa onun solu olur.
    /// Düğme explorer'ın olduğu için <see cref="Dodge"/> onu görmez; arama kutusundaki aynı sınıftan simge çubuğun doğrudan alt penceresi olmadığından karışmaz.
    /// </summary>
    static int FreeEdge(nint bar, int edge)
    {
        int free = edge;
        foreach (var cls in (string[])["DynamicContent1", "DynamicContent2"])
            for (nint h = 0; (h = FindWindowExW(bar, h, cls, null)) != 0;)
                if (IsWindowVisible(h) && GetWindowRect(h, out var r) && r.Width > 0 && r.Left < edge) free = Math.Min(free, r.Left);
        return free;
    }

    /// <summary>Çubuk şu an ekranda tam görünüyor mu? Gizliyken komşu göstergeler aranmaz, son yer korunur.</summary>
    static bool OnScreen(Rect b) { var s = Screen.PrimaryScreen!.Bounds; return b.Top >= s.Top - 2 && b.Bottom <= s.Bottom + 2; }

    /// <summary>Aynı yerde başka bir programın göstergesi varsa onun soluna geçer.</summary>
    int Dodge(nint bar, Rect b, Rectangle me, int gap)
    {
        GetWindowThreadProcessId(bar, out uint shell);
        var others = new List<Rect>();
        bool Look(nint h, nint _)
        {
            if (h == _win.Handle || !IsWindowVisible(h) || !GetWindowRect(h, out var r)) return true;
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

    void Paint()
    {
        if (_at.Width <= 0 || _win.Handle == 0) return;
        using var bmp = Draw(_s, _at.Size, _light, _ping, _loss);
        nint screen = GetDC(0), mem = CreateCompatibleDC(screen), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hb);
        try
        {
            var size = _at.Size; var zero = Point.Empty;
            int blend = 0 | 0 << 8 | 255 << 16 | 1 << 24;      // AC_SRC_OVER, nokta başına saydamlık
            UpdateLayeredWindow(_win.Handle, screen, 0, ref size, mem, ref zero, 0, ref blend, 2);
        }
        finally { SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(0, screen); }
    }

    /// <summary>Görev çubuğunun içindeki pencere. Explorer kapanırsa Windows onu da siler; <see cref="Place"/> yenisini kurar.</summary>
    sealed class Child(Meter m) : NativeWindow
    {
        readonly ToolTip _tip = new() { ShowAlways = true };
        nint _bar;
        bool _tracking;

        public bool In(nint bar) => Handle != 0 && _bar == bar;

        public bool Enter(nint bar)
        {
            try { CreateHandle(new() { Caption = "Hekate ping", Parent = bar, Style = 0x44000000, ExStyle = 0x8080000 }); _bar = bar; return true; }   // alt pencere; katmanlı, odak almaz
            catch (System.ComponentModel.Win32Exception e) { Debug.WriteLine(e); return false; }                                                    // explorer tam o sırada kapanmış
        }

        public void Drop() { _tracking = false; if (Handle != 0) { _tip.Hide(this); DestroyHandle(); } _bar = 0; }

        protected override void WndProc(ref Message w)
        {
            switch (w.Msg)
            {
                case 0x20: Cursor.Current = Cursors.Hand; w.Result = 1; return;            // WM_SETCURSOR
                case 0x21: w.Result = 3; return;                                            // WM_MOUSEACTIVATE: odak alma
                case 0x202: _tip.Hide(this); if (m._owner is { } o) o.Post(_ => m._click(), null); else m._click(); return;
                case 0x200 when !_tracking: _tracking = true; Track(); break;
                case 0x2A1: _tip.Show(m._tipText, this, 0, -(m._tipText.Count(c => c == '\n') + 1) * 16 - 14, 8000); return;   // WM_MOUSEHOVER
                case 0x2A3: _tracking = false; _tip.Hide(this); return;                      // WM_MOUSELEAVE
            }
            base.WndProc(ref w);
        }

        void Track() { var t = new TrackMouse { Size = Marshal.SizeOf<TrackMouse>(), Flags = 3, Window = Handle, Hover = 300 }; TrackMouseEvent(ref t); }
    }

    struct Rect { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    struct TrackMouse { public int Size; public uint Flags; public nint Window; public uint Hover; }
    delegate bool EnumProc(nint h, nint l);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TrackMouse t);
    [DllImport("user32.dll")] static extern nint GetWindow(nint h, uint which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowExW(nint parent, nint after, string cls, string? name);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint h, EnumProc p, nint l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(nint h, nint dst, nint pos, ref Size size, nint src, ref Point from, int key, ref int blend, int flags);
    [DllImport("user32.dll")] static extern nint GetDC(nint h);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint o);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, int a, out int v, int size);
}
