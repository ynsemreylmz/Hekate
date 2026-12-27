using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Hekate.Core;

namespace Hekate;

/// <summary>Tepsi simgesinden açılan panelin gösterdiği bilgi.</summary>
sealed record PanelView(AppState State, bool NoInternet, bool Autostart, bool All,
    string? Update = null, string VersionLine = "", bool Dark = true, bool Ping = false, bool Loss = false,
    string? Provider = null, int? ProviderMs = null, int? InternetMs = null, string Color = "mor")
{
    public CheckView? Check { get; init; }
    public IReadOnlyList<AppRow> Apps { get; init; } = [];
    /// <summary>Kullanıcının siteleri; "Tüm yasaklı siteler" açıkken hariç tutulanlar.</summary>
    public IReadOnlyList<string> Sites { get; init; } = [];
}

/// <summary>Hazır bir uygulama: açıksa ana listede durur, kapalıysa yalnızca "Uygulamalar" sayfasında görünür.</summary>
sealed record AppRow(string Id, string Name, Color Color, Image? Logo, bool On, bool Installed);

/// <summary>"Sorun nerede?" sayfasının gösterdiği bilgi.</summary>
sealed record CheckView(bool Running, LineReport? Report = null, bool AppsBusy = false, IReadOnlyList<AppRate>? Apps = null, string? AppsNote = null);

/// <summary>İki sayfa: ana ekranda yalnızca ay (aç/kapat), ikincisinde site seçimi ve ayarlar.</summary>
sealed partial class FlyoutPanel : Form
{
    const int W = 320, H = 500, Pad = 14, RowH = 54;
    const float MoonR = 74;
    static readonly PointF Moon = new(W / 2f, 176);
    sealed record Hit(string Id, RectangleF Rect, Action Run);

    public required Action Toggle, ToggleAll, ToggleAutostart, ToggleTheme, TogglePing, ToggleLoss, StartCheck, FindApps, Quit, InstallUpdate, CheckUpdate;
    public required Action<string> PickColor, ToggleApp, OpenApp;
    public DateTime HiddenAt { get; private set; }

    PanelView _v = new(AppState.Off, false, false, false);
    Theme _t = Theme.Of(true, null), _from = Theme.Of(true, null), _to = Theme.Of(true, null);
    float _fade = 1;     // renk ve tema geçişi
    readonly List<Hit> _hits = [];
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 15 };
    readonly Dictionary<string, float> _knob = [];
    static readonly (float X, float Y, float R, float Phase)[] Stars = MakeStars();
    string? _hover, _focus;
    bool _settings;      // seçim sayfası açık mı
    enum Over { Check, Apps, Sites }
    bool _checking;      // ayarların üstünde bir sayfa açık mı
    Over _over;          // o sayfa hangisi: "Sorun nerede?", "Uygulamalar", "Kendi sitelerim"
    readonly Dictionary<string, float> _scroll = [];     // sığmayan listelerin kaydırması
    readonly Dictionary<string, (string List, float Top, float Bottom, float Room)> _spots = [];
    bool _asking;        // "Çıkılsın mı?" sorusu açık mı
    int _tab;            // seçim sayfasının açık sekmesi
    float _tabAt;        // sekme geçişinin o anki yeri
    bool _live;          // çizilen sayfa tıklanabilir mi
    float _k = 1, _spin, _time;

    public FlyoutPanel()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; KeyPreview = true;
        StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; Text = "Hekate"; BackColor = _t.Back;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _anim.Tick += (_, _) => Step();
        SetUpBox();
    }

    protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x80; return c; } } // Alt+Tab'da görünmez

    public void Bind(PanelView v)
    {
        _v = v;
        var to = Theme.Of(v.Dark, v.Color);
        if (to != _to) { (_from, _to, _fade) = (_t, to, Visible ? 0 : 1); if (Visible) to.ApplyTo(this, roundPopup: true); }
        if (Visible) { _anim.Start(); Invalidate(); } else SnapKnobs();
    }

    (string Id, bool On)[] Switches => [("main", _v.State == AppState.On), ("page", _settings), ("check", _checking), ("ask", _asking), .. _v.Apps.Select(a => ("app:" + a.Id, a.On)), ("all", _v.All), ("auto", _v.Autostart), ("dark", _v.Dark), ("ping", _v.Ping), ("loss", _v.Loss)];
    void SnapKnobs() { foreach (var (id, on) in Switches) _knob[id] = on ? 1 : 0; }

    void Fit()
    {
        _k = DeviceDpi / 96f;
        var size = new Size((int)MathF.Ceiling(W * _k), (int)MathF.Ceiling(H * _k));
        var a = Visible ? Screen.FromControl(this).WorkingArea : Screen.FromPoint(Cursor.Position).WorkingArea;
        int m = (int)(12 * _k);
        Bounds = new(a.Right - size.Width - m, a.Bottom - size.Height - m, size.Width, size.Height);
    }

    public void Popup(bool check = false, bool ask = false)
    {
        _box.Visible = false; _hover = _focus = null; _scroll.Clear(); _over = Over.Check; _asking = ask; _settings = _checking = check; _tabAt = _tab = check ? 1 : 0;
        Location = Screen.FromPoint(Cursor.Position).WorkingArea.Location; // doğru ekranın ölçeği alınsın
        _ = Handle; Fit(); SnapKnobs();
        _to.ApplyTo(this, roundPopup: true);
        Show(); Fit(); Activate(); _anim.Start();
    }

    void Dismiss() { if (!Visible) return; HiddenAt = DateTime.UtcNow; _anim.Stop(); Hide(); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Dismiss(); }
    protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Dismiss(); } base.OnFormClosing(e); }

    void Ask(bool on) { _asking = on; _hover = _focus = null; Cursor = Cursors.Default; _anim.Start(); Invalidate(); }
    void Back() { if (_checking) GoCheck(false); else Go(false); }
    void GoCheck(bool on) { HideBox(); _checking = on; if (on) _over = Over.Check; _hover = _focus = null; _anim.Start(); Invalidate(); }
    void GoOver(Over page) { GoCheck(true); _over = page; }
    void Go(bool settings) { HideBox(); _settings = settings; _checking = false; _hover = _focus = null; _anim.Start(); Invalidate(); }

    void GoTab(int i) { _tab = Math.Clamp(i, 0, Tabs.Length - 1); _hover = null; _anim.Start(); Invalidate(); }

    void Step()
    {
        // Ay ve yıldızlar yalnızca ana ekran açıkken, Windows efektleri kapalı değilse kıpırdar.
        bool move = _v.State == AppState.Preparing, idle = ((!_settings && _v.State == AppState.On || _checking && _over == Over.Check && _v.Check?.Running == true) && SystemInformation.UIEffectsEnabled);
        foreach (var (id, on) in Switches)
        {
            float to = on ? 1 : 0, d = to - _knob.GetValueOrDefault(id);
            if (Math.Abs(d) < .004f) _knob[id] = to; else { _knob[id] += d * (id == "main" ? .12f : .24f); move = true; }
        }
        if (Math.Abs(_tab - _tabAt) < .004f) _tabAt = _tab; else { _tabAt += (_tab - _tabAt) * .24f; move = true; }
        if (_fade < 1) { _fade = Math.Min(1, _fade + .07f); move = true; }
        _spin = (_spin + 5) % 360; _time += .002f * _anim.Interval;
        PlaceBox();
        if (!move && !idle) _anim.Stop();
        int pace = move ? 15 : 33;                                   // ayın yavaş ışıması için bu kadarı yeter
        if (_anim.Interval != pace) _anim.Interval = pace;
        Invalidate();
    }

    // ---- çizim ----
    protected override void OnPaint(PaintEventArgs e)
    {
        if (!_to.Glass) { DropGlass(); e.Graphics.ScaleTransform(_k, _k); Render(e.Graphics); return; }
        // cam altındaki pikselleri okuduğu için önce belleğe çizilir
        if (_canvas?.Size != ClientSize) { DropGlass(); _canvas = new(ClientSize.Width, ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); }
        using (var g = Graphics.FromImage(_canvas)) { g.ScaleTransform(_k, _k); Render(g, _canvas); }
        e.Graphics.CompositingMode = CompositingMode.SourceCopy; e.Graphics.DrawImageUnscaled(_canvas, 0, 0);
    }

    Bitmap? _canvas, _ground, _target;     // çizim alanı, hazır zemin, o an çizilen görüntü (yalnızca Liquid Glass'ta)
    bool _groundDark;
    Relief? _relief;                       // ayın üstündeki anahtarın gölgesi ve mercek ışığı
    void DropGlass() { _canvas?.Dispose(); _ground?.Dispose(); _canvas = _ground = null; }

    public void Render(Graphics g, Bitmap? target = null)
    {
        _hits.Clear(); _spots.Clear(); _target = target;
        _t = Theme.Blend(_from, _to, _fade);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var all = new RectangleF(-1, -1, W + 2, H + 2);
        if (_t.Glass && target != null && _fade >= 1)
        {   // renkli zemin pahalı: bir kez çizilir, sonra kopyalanır
            if (_ground?.Size != target.Size || _groundDark != _t.Dark)
            {
                _ground?.Dispose(); _ground = new(target.Width, target.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); _groundDark = _t.Dark;
                using var gg = Graphics.FromImage(_ground); gg.Transform = g.Transform; Sky(gg);
            }
            var s = g.Save(); g.ResetTransform(); g.CompositingMode = CompositingMode.SourceCopy; g.DrawImageUnscaled(_ground, 0, 0); g.Restore(s); g.CompositingMode = CompositingMode.SourceOver;
        }
        else Sky(g);
        void Sky(Graphics to)
        {
            using (var sky = new LinearGradientBrush(all, _t.SkyTop, _t.SkyBottom, 90f)) to.FillRectangle(sky, all);
            if (_t.Glass) Glass.Backdrop(to, _t.Dark, _fade);
        }

        float p = _knob["page"], ease = p * p * (3 - 2 * p);
        DrawStars(g, (1 - ease) * _knob["dark"]);   // açık temada yıldız yok
        if (p < 1) Page(g, -W * ease, !_settings && !_asking, Home);
        float q = _knob["check"], over = q * q * (3 - 2 * q);
        if (p > 0 && q < 1) Page(g, W * (1 - ease) - W * over, _settings && !_checking && !_asking, Choices);
        if (p > 0 && q > 0) Page(g, W * (1 - ease) + W * (1 - over), _settings && _checking && !_asking, _over switch { Over.Apps => AppsPage, Over.Sites => SitesPage, _ => Check });
        if (_knob["ask"] > 0) AskQuit(g);
    }

    /// <summary>Yanlışlıkla çıkılmasın: sayfa kararır, alttan soru kartı gelir.</summary>
    void AskQuit(Graphics g)
    {
        float v = _knob["ask"], ease = v * v * (3 - 2 * v);
        bool glass = _t.Glass && _target != null && !SystemInformation.HighContrast;
        using (var dim = new SolidBrush(Color.FromArgb((int)((glass ? 120 : _t.Dark ? 175 : 185) * ease), _t.SkyTop))) g.FillRectangle(dim, -1, -1, W + 2, H + 2);      // sayfa kendi göğünün renginde solar
        var s = g.Save(); g.TranslateTransform(0, 170 * (1 - ease)); _live = _asking;
        var card = new RectangleF(Pad, H - Pad - 152, W - 2 * Pad, 152);
        if (glass)
        {
            if (_ground != null)
            {   // camın arkasında sayfanın düğmeleri değil, yalnızca renkli zemin görünsün
                using var path = IconArt.Rounded(card, 26); var c = g.Save(); g.SetClip(path, CombineMode.Intersect); g.ResetTransform(); g.DrawImageUnscaled(_ground, 0, 0); g.Restore(c);
            }
            Pour(g, card, 26, 0);
        }
        else
        {
            using var path = IconArt.Rounded(card, 14); using var b = new SolidBrush(_t.Card); g.FillPath(b, path);
            using var p = new Pen(_t.Line); g.DrawPath(p, path);
        }
        Write(g, "Hekate'den çıkılsın mı?", 17, true, _t.Text, new(card.X, card.Y + 16, card.Width, 26), center: true);
        Paragraph(g, _v.State == AppState.On ? "Çıkarsan seçtiğin uygulama ve siteler açılmayabilir." : "Kullanmak için yeniden başlatman gerekir.", 13, _t.Soft, new(card.X + 20, card.Y + 45, card.Width - 40, 40));
        float bw = (card.Width - 42) / 2;
        Pill(g, "ask-stay", new(card.X + 16, card.Bottom - 56, bw, 40), "Vazgeç", () => Ask(false), main: false);
        Pill(g, "ask-quit", new(card.X + 26 + bw, card.Bottom - 56, bw, 40), "Çık", Quit, main: true);
        g.Restore(s);
    }

    /// <summary>Yazılı dolu düğme. main: temanın vurgu renginde, değilse soluk tonunda; Liquid Glass'ta boyalı ya da renksiz cam.</summary>
    void Pill(Graphics g, string id, RectangleF r, string text, Action run, bool main, float px = 14, float rad = 12)
    {
        bool hover = _hover == id; Color ink = main ? _t.OnAccent : _t.Text;
        if (_t.Glass && _target != null && !SystemInformation.HighContrast && g.ClipBounds.Contains(r))
        {
            Pour(g, r, r.Height / 2, hover ? 1 : 0, main ? _t.Dark ? Color.FromArgb(205, 18, 92, 220) : Color.FromArgb(238, _t.Accent) : _t.Dark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(150, 255, 255, 255));
            Area(g, id, r, run, r.Height / 2 - .01f, null, paintHover: false); if (main) ink = Color.White;
        }
        else
        {
            var fill = main ? _t.Accent : Mix(_t.Card, _t.Accent, .16f);
            Area(g, id, r, run, rad, hover ? Mix(fill, ink, .12f) : fill, paintHover: false);
        }
        Write(g, text, px, true, ink, r, center: true);
    }

    void Page(Graphics g, float dx, bool live, Action<Graphics> draw)
    {
        var s = g.Save(); g.TranslateTransform(dx, 0); _live = live; draw(g); g.Restore(s);
    }

    void Home(Graphics g)
    {
        Write(g, "HEKATE", 13, true, _t.Text, new(Pad + 6, 12, 160, 32), spacing: 3.2f);
        var close = new RectangleF(W - Pad - 32, 12, 32, 32);
        Button(g, "quit", close, () => Ask(true), bare: true);
        using (var p = new Pen(_hover == "quit" ? _t.Text : _t.Soft, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {   // güç simgesi
            float cx = close.X + 16, cy = close.Y + 16.5f;
            g.DrawArc(p, cx - 6, cy - 6, 12, 12, -55, 290); g.DrawLine(p, cx, cy - 8, cx, cy - 1);
        }

        DrawMoon(g);
        var (title, sub) = _v switch
        {
            { NoInternet: true } => ("İnternet yok", "Bağlantı gelince devam eder"),
            { State: AppState.On } => ("Açık", "Kapılar açık, keyfine bak"),
            { State: AppState.Preparing } => ("Hazırlanıyor", "Birkaç saniye sürer"),
            { State: AppState.Problem } => ("Bağlanılamadı", "Kapatıp yeniden aç"),
            _ => ("Kapalı", "Açmak için aya dokun"),
        };
        Write(g, title, 25, true, _t.Text, new(0, 286, W, 34), center: true);
        Write(g, sub, 13, false, _t.Soft, new(0, 320, W, 22), center: true);

        // sağlayıcı ve gecikmeler; ölçülemeyen yazılmaz
        if (_v.Provider is { } isp) Write(g, isp, 13.5f, true, _t.Text, new(0, 352, W, 20), center: true);
        var ms = string.Join("  ·  ", new[] { _v.ProviderMs is { } a ? $"Sağlayıcı {a} ms" : null, _v.InternetMs is { } n ? $"İnternet {n} ms" : null }.Where(x => x != null));
        if (ms.Length > 0) Write(g, ms, 12, false, _t.Soft, new(0, 371, W, 18), center: true);

        if (_v.Update is { } text)
        {   // güncelleme düğmesi, alt düğmenin hemen üstünde
            using var f = new Font("Segoe UI Semibold", 12, GraphicsUnit.Pixel);
            float w = g.MeasureString(text, f).Width + 26;
            var u = new RectangleF((W - w) / 2, 398, w, 26);
            Pill(g, "update", u, text, InstallUpdate, main: true, px: 12, rad: 12.9f);
        }
        var b = new RectangleF(Pad, H - Pad - 52, W - 2 * Pad, 52);
        Button(g, "choices", b, () => Go(true), 16);
        using (var p = new Pen(_t.Text, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            for (int i = 0; i < 3; i++)
            {   // ayar sürgüleri
                float x0 = b.X + 19, yy = b.Y + 19 + i * 7, kx = x0 + (i == 1 ? 5 : 12);
                g.DrawLine(p, x0, yy, x0 + 17, yy);
                using var kb = new SolidBrush(_t.Text); g.FillEllipse(kb, kx - 2.6f, yy - 2.6f, 5.2f, 5.2f);
            }
        Write(g, "Siteler ve ayarlar", 14, true, _t.Text, new(b.X + 50, b.Y, 190, 52));
        Chevron(g, b.Right - 24, b.Y + 26, right: true, _t.Soft);
    }

    void DrawMoon(Graphics g)
    {
        float v = _knob["main"];
        bool hover = _hover == "main";
        var disc = new RectangleF(Moon.X - MoonR, Moon.Y - MoonR, 2 * MoonR, 2 * MoonR);
        // hale: açıkken yavaşça soluk alır
        float glow = Math.Min(1, v * (.8f + .2f * MathF.Sin(_time * 1.6f)) + (hover ? .22f : .08f)), gr = MoonR * 1.62f;
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(Moon.X - gr, Moon.Y - gr, 2 * gr, 2 * gr);
            using var pb = new PathGradientBrush(gp)
            {
                CenterPoint = Moon,
                InterpolationColors = new ColorBlend { Positions = [0, .38f, .7f, 1], Colors = [Color.FromArgb(0, IconArt.Gold), Color.FromArgb((int)(130 * glow), IconArt.Gold), Color.FromArgb((int)(42 * glow), _t.Moon.Glow), Color.FromArgb(0, _t.Moon.Glow)] },
            };
            // InterpolationColors dıştan içe ilerler
            var ic = pb.InterpolationColors; Array.Reverse(ic.Colors); pb.InterpolationColors = new ColorBlend { Colors = ic.Colors, Positions = [0, .3f, .4f, 1] };
            g.FillPath(pb, gp);
        }
        using (var dark = new LinearGradientBrush(disc, _t.Moon.DarkA, _t.Moon.DarkB, 60f)) g.FillEllipse(dark, RectangleF.Inflate(disc, -v, -v));   // dolunayın kenarından taşmasın

        // evre: kapalıyken ince hilal, açılınca dolunay
        using (var lit = Phase(Moon, MoonR, MoonR * (.3f + 1.7f * v)))
        using (var lb = new LinearGradientBrush(RectangleF.Inflate(disc, 1, 1), Mix(_t.Moon.LitA, Color.FromArgb(255, 250, 234), v), Mix(_t.Moon.LitB, Color.FromArgb(250, 208, 122), v), 60f))
        {
            g.FillPath(lb, lit);
            var s = g.Save(); g.SetClip(lit);
            using var cr = new SolidBrush(Color.FromArgb((int)(16 + 14 * v), 120, 80, 40));
            foreach (var (x, y, r) in new[] { (-44f, -22f, 13f), (38f, -40f, 9f), (46f, 24f, 14f), (-34f, 40f, 9f), (-56f, 12f, 6f), (22f, 58f, 6f) })
            {   // mercek lekeleri de büyütür
                var c = Relief.Bend(new(x, y)); float z = r * (MathF.Sqrt(x * x + y * y) < Relief.Lens ? MathF.Sqrt((c.X * c.X + c.Y * c.Y) / (x * x + y * y)) : 1);
                g.FillEllipse(cr, Moon.X + c.X - z, Moon.Y + c.Y - z, 2 * z, 2 * z);
            }
            g.Restore(s);
        }

        var ks = g.Save();
        using (var m = g.Transform) if (_relief?.Scale != m.Elements[0]) { _relief?.Dispose(); _relief = new(m.Elements[0]); }
        _relief.DrawUnder(g, Moon);
        g.TranslateTransform(Moon.X, Moon.Y);
        using (var kb = new SolidBrush(Mix(_t.Moon.KeyOff, _t.Moon.KeyOn, v))) g.FillPath(kb, Relief.Key);
        using (var fb = new SolidBrush(Mix(_t.Moon.FlameOff, Color.FromArgb(240, 138, 30), v))) g.FillPath(fb, Relief.Flame);
        g.Restore(ks);
        _relief.DrawOver(g, Moon);

        var ring = RectangleF.Inflate(disc, 9, 9);
        if (_v.State == AppState.Preparing && !_v.NoInternet)
        {
            using var tr = new Pen(Color.FromArgb(40, IconArt.Gold), 3); g.DrawEllipse(tr, ring);
            using var p = new Pen(IconArt.Gold, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round }; g.DrawArc(p, ring, _spin, 100);
        }
        else if (_v.State == AppState.Problem)
        {
            using var p = new Pen(IconArt.Colors(AppState.Problem).A, 2.5f); g.DrawEllipse(p, ring);
        }
        Area(g, "main", ring, Toggle, ring.Width / 2 - .01f, null, paintHover: false);
    }

    /// <summary>Yarıçapı r olan ayın, gölgesi d kadar kaymış hâli (0: karanlık, 2r: dolunay).</summary>
    static GraphicsPath Phase(PointF c, float r, float d)
    {
        var p = new GraphicsPath();
        if (d >= 2 * r - .5f) { p.AddEllipse(c.X - r, c.Y - r, 2 * r, 2 * r); return p; }
        float b = MathF.Acos(d / (2 * r)) * 180 / MathF.PI;
        p.AddArc(c.X - r, c.Y - r, 2 * r, 2 * r, 180 + b, 360 - 2 * b);
        p.AddArc(c.X - d - r, c.Y - r, 2 * r, 2 * r, b, -2 * b);
        p.CloseFigure();
        return p;
    }

    static readonly string[] Tabs = ["Siteler", "Gösterge", "Genel"];
    const float RowTop = 104;

    void Choices(Graphics g)
    {
        Header(g, "Siteler ve ayarlar");

        var strip = new RectangleF(Pad, 54, W - 2 * Pad, 38);
        float tw = (strip.Width - 6) / Tabs.Length;
        bool glass = _t.Glass && _target != null;
        if (glass) Pour(g, strip, strip.Height / 2, 0); else Card(g, strip);
        using (var path = IconArt.Rounded(new(strip.X + 3 + tw * _tabAt, strip.Y + 3, tw, strip.Height - 6), glass ? 15.9f : 11))
        using (var b = new SolidBrush(!glass ? _t.Accent : _t.Dark ? Color.FromArgb(52, 255, 255, 255) : Color.FromArgb(215, 255, 255, 255))) g.FillPath(b, path);
        for (int i = 0; i < Tabs.Length; i++)
        {
            int n = i; var cell = new RectangleF(strip.X + 3 + tw * i, strip.Y + 3, tw, strip.Height - 6);
            Area(g, "tab" + i, cell, () => GoTab(n), 11, null, paintHover: false);
            float on = Math.Max(0, 1 - Math.Abs(_tabAt - i));
            Write(g, Tabs[i], 13, true, Mix(_hover == "tab" + i ? _t.Text : _t.Soft, glass ? _t.Text : _t.OnAccent, on), cell, center: true);
        }

        bool live = _live;
        Action<Graphics>[] pages = [SiteTab, MeterTab, GeneralTab];
        for (int i = 0; i < pages.Length; i++)
            if (Math.Abs(i - _tabAt) < 1) Page(g, (i - _tabAt) * W, live && i == _tab, pages[i]);
        _live = live;
    }

    void Header(Graphics g, string title)
    {
        var back = new RectangleF(Pad - 2, 12, 32, 32);
        Button(g, "back", back, Back, bare: true);
        Chevron(g, back.X + 15.5f, back.Y + 16, right: false, _hover == "back" ? _t.Text : _t.Soft);
        Write(g, title, 16, true, _t.Text, new(Pad + 36, 12, 220, 32));
    }

    // ---- sorun nerede? ----
    void Check(Graphics g)
    {
        Header(g, "Sorun nerede?");
        var c = _v.Check; var r = c?.Report; bool done = c is { Running: false } && r != null;
        var fault = done ? r!.Fault : Fault.None;
        // sorunun başladığı durak; ona gelen yol parçası sorunludur (0: bilgisayar, 1: modem, 2: sağlayıcı, 3: internet)
        int bad = fault switch
        {
            Fault.Home => 1, Fault.Isp or Fault.AfterModem or Fault.Busy => 2, Fault.Beyond or Fault.Somewhere => 3,
            Fault.Offline => r!.Modem is null ? 1 : r.Isp is null ? 2 : 3, _ => 0,
        };
        bool cut = fault == Fault.Offline || fault is not (Fault.None or Fault.Silent or Fault.Busy or Fault.Somewhere) && r!.Net!.Lossy;
        const float top = 70, step = 46, cx = Pad + 24, node = 11, wide = 11;
        float at = c?.Running == true ? (float)(r?.Done ?? 0) : 0, reach = done ? 3 : at * 3;       // ölçerken yol ilerledikçe aydınlanır
        Color hot = Alarm(), lit = _t.Accent;

        for (int i = 1; i < 4; i++)
        {   // yol parçaları
            float y0 = top + (i - 1) * step + node - 1, y1 = top + i * step - node + 1;
            bool here = bad == i;
            if (here && cut)
            {
                float mid = (y0 + y1) / 2; Road(y0, mid - 6, i == 1 || bad > 0 ? lit : _t.Track); Road(mid + 6, y1, _t.Track);
                using var p = new Pen(hot, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(p, cx - 9, mid - 4.5f, cx + 9, mid + .5f); g.DrawLine(p, cx - 9, mid, cx + 9, mid + 5);
                continue;
            }
            Road(y0, y1, here && fault != Fault.Somewhere ? hot : _t.Track);
            float part = Math.Clamp(reach - (i - 1), 0, 1);
            if (part > 0 && (bad == 0 || i < bad) && fault is not (Fault.Silent or Fault.Somewhere)) Road(y0, y0 + (y1 - y0) * part, lit);
        }
        if (c?.Running == true && reach > .15f && SystemInformation.UIEffectsEnabled)
        {   // ölçülen yolda gidip gelen paket
            float y = top + step * reach * (.5f - .5f * MathF.Cos(_time * 2.2f)), n = y - top - MathF.Round((y - top) / step) * step;
            if (Math.Abs(n) > node + 1) { using var b = new SolidBrush(_t.OnAccent); g.FillEllipse(b, cx - 2.6f, y - 2.6f, 5.2f, 5.2f); }
        }
        Stop(0, "Bu bilgisayar", null);
        Stop(1, "Modem", r?.Modem); Stop(2, _v.Provider ?? "Sağlayıcı", r?.Isp); Stop(3, "İnternet", r?.Net);

        const float say = 232;
        if (!done)
        {
            int left = (int)Math.Ceiling(LineCheck.Seconds * (1 - at)); bool run = c?.Running == true;
            Write(g, run ? "Ölçülüyor" : "Ölçüm yarım kaldı", 19, true, _t.Text, new(Pad + 4, say, W - 2 * Pad - 8, 28));
            Paragraph(g, !run ? "Ağ değişti, yeniden ölç." : (left > 1 ? $"{left} saniye kaldı." : "Bitmek üzere.") + " Bu sırada interneti kullanmaya devam et.", 13, _t.Soft, new(Pad + 4, say + 29, W - 2 * Pad - 8, 56), left: true);
        }
        else
        {
            var (_, title, advice) = r!.Diagnose();
            Write(g, title, 19, true, _t.Text, new(Pad + 4, say, W - 2 * Pad - 8, 28));
            Paragraph(g, advice, 13, _t.Soft, new(Pad + 4, say + 29, W - 2 * Pad - 8, 56), left: true);
        }

        if (c is { Running: false })
        {
            Apps(g, c, new(Pad, 320, W - 2 * Pad, 118));
            var again = new RectangleF(Pad, H - Pad - 40, W - 2 * Pad, 40);
            if (!c.AppsBusy) { Button(g, "again", again, StartCheck); Write(g, "Yeniden ölç", 14, true, _t.Text, again, center: true); }
        }

        void Road(float y0, float y1, Color color) { if (y1 > y0) { using var b = new SolidBrush(color); g.FillRectangle(b, cx - wide / 2, y0, wide, y1 - y0); } }

        void Stop(int i, string name, Spot? s)
        {
            float cy = top + i * step; bool here = bad == i && bad > 0, past = bad > 0 && i > bad;
            bool on = i == 0 || !past && reach >= i - .02f && s != null;
            using (var ring = new GraphicsPath())
            {
                ring.AddEllipse(cx - node, cy - node, 2 * node, 2 * node); ring.AddEllipse(cx - 4.5f, cy - 4.5f, 9, 9);
                using var b = new SolidBrush(here ? hot : on ? lit : _t.Track); g.FillPath(b, ring);
            }
            // durağın internete yansımayan kaybı yazılmaz: pinge yanıt vermeyi kısıyordur, gerçek kayıp değildir
            string text = i == 0 ? r is null ? "" : r.Wifi ? "Wi-Fi ile bağlı" : "Kabloyla bağlı"
                : s is null ? (done || r is { Done: > .2 } ? "Ölçülemedi" : "…") : here || past || i == 3 || !s.Lossy ? $"%{Math.Round(s.Loss)} kayıp · {Ms(s)}" : Ms(s);
            Write(g, name, 14, true, here ? hot : _t.Text, new(cx + 24, cy - 19, 220, 20));
            Write(g, text, 12.5f, false, here ? hot : _t.Soft, new(cx + 24, cy, 220, 18));
        }
    }

    /// <summary>Sorunlu yerin rengi: normalde kırmızı. Seçilen renk kırmızıya yakınsa sağlam yoldan ayrılsın diye başka bir uyarı rengi.</summary>
    Color Alarm()
    {
        Color[] warn = _t.Dark ? [Color.FromArgb(255, 150, 128), Color.FromArgb(255, 214, 92)] : [Color.FromArgb(182, 34, 40), Color.FromArgb(140, 88, 0), Color.FromArgb(166, 0, 112)];
        double Far(Color c) => Math.Sqrt(Math.Pow(c.R - _t.Accent.R, 2) + Math.Pow(c.G - _t.Accent.G, 2) + Math.Pow(c.B - _t.Accent.B, 2));
        int i = Array.FindIndex(warn, c => Far(c) > 75);
        return i >= 0 ? warn[i] : warn.MaxBy(Far);
    }

    static string Ms(Spot s) => s.Typical < 1 ? "<1 ms" : $"{s.Typical} ms";

    /// <summary>İsteğe bağlı program listesi: düğmeye basılınca Windows izin sorar.</summary>
    void Apps(Graphics g, CheckView c, RectangleF r)
    {
        if (c.Apps is { Count: > 0 } apps)
        {
            Card(g, r);
            Write(g, "En çok kullananlar", 12, true, _t.Soft, new(r.X + 16, r.Y + 7, 200, 20));
            for (int i = 0; i < apps.Count; i++)
            {
                float y = r.Y + 26 + i * 22;
                Write(g, apps[i].Name, 13, true, _t.Text, new(r.X + 16, y, 178, 22));
                WriteEnd(g, Speed(apps[i].Down + apps[i].Up), 13, _t.Text, new(r.Right - 106, y, 92, 22));
            }
            return;
        }
        var b = r with { Height = RowH };
        if (!c.AppsBusy) Area(g, "apps", b, FindApps, 14, _t.Card); else Card(g, b);
        Write(g, c.AppsBusy ? "Programlar ölçülüyor" : "Hangi program kullanıyor?", 14, true, _t.Text, new(b.X + 18, b.Y + 8, 220, 22));
        Write(g, c.AppsBusy ? $"İzin verince {AppUsage.Seconds} saniye sürer" : "Bunun için Windows izin sorar", 12, false, _t.Soft, new(b.X + 18, b.Y + 27, 220, 18));
        if (!c.AppsBusy) Chevron(g, b.Right - 24, b.Y + RowH / 2f, right: true, _t.Soft);
        if (c.AppsNote is { } note) Paragraph(g, note, 12, _t.Soft, new(b.X + 6, b.Bottom + 6, b.Width - 12, 40));
        else if (c.Apps != null) Paragraph(g, "Şu an interneti belirgin kullanan program yok.", 12, _t.Soft, new(b.X + 6, b.Bottom + 6, b.Width - 12, 40));
    }

    static string Speed(long bytes) { double m = bytes * 8 / 1e6; return m >= 10 ? $"{m:0} Mbps" : m >= .1 ? $"{m:0.0} Mbps" : "çok az"; }

    void SiteTab(Graphics g)
    {
        var on = _v.Apps.Where(a => a.On).ToList(); int n = on.Count;
        Scroller(g, "sites", (n + 3) * RowH, () =>
        {
            var card = Rows(g, n + 3);
            for (int i = 0; i < n; i++)
            {
                var a = on[i]; var row = Line(i);
                if (i > 0) Separator(g, row, 60);
                Tile(g, new(row.X + 14, row.Y + 10, 34, 34), a.Logo, a.Color, a.Name[..1]);
                Label(g, row, a.Name, a.Installed ? null : "Tarayıcıdan girebilirsin");
                if (a.Installed && _v.State == AppState.On) Pill(g, "open:" + a.Id, new(row.Right - 70, row.Y + 12, 56, 30), "Aç", () => OpenApp(a.Id), main: true, px: 13, rad: 9);
            }
            var edit = Line(n);
            Area(g, "apps", edit, () => GoOver(Over.Apps), 14, null);
            if (n > 0) Separator(g, edit, 60);
            Badge(edit, (cx, cy) =>
            {   // dört kare
                using var b = new SolidBrush(_t.Text);
                foreach (var (x, y) in new[] { (-7f, -7f), (1.5f, -7f), (-7f, 1.5f), (1.5f, 1.5f) }) { using var q = IconArt.Rounded(new(cx + x, cy + y, 5.5f, 5.5f), 1.6f); g.FillPath(b, q); }
            });
            Label(g, edit, "Uygulamalar", n == 0 ? "Listeye uygulama ekle" : "Ekle veya gizle");
            Chevron(g, edit.Right - 24, edit.Y + RowH / 2f, right: true, _t.Soft);

            Row(g, card, n + 1, "all", "Tüm yasaklı siteler", "Engeli kendisi bulur", ToggleAll, rc => Globe(g, rc));

            var own = Line(n + 2);
            Area(g, "sites", own, OpenSites, 14, null);
            Separator(g, own, 60);
            Badge(own, (cx, cy) =>
            {   // artı / eksi
                using var p = new Pen(_t.Text, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(p, cx - 6, cy, cx + 6, cy); if (!_v.All) g.DrawLine(p, cx, cy - 6, cx, cy + 6);
            });
            Label(g, own, _v.All ? "Hariç tutulan siteler" : "Kendi sitelerim", null);
            Chevron(g, own.Right - 24, own.Y + RowH / 2f, right: true, _t.Soft);

            RectangleF Line(int i) => new(card.X, card.Y + i * RowH, card.Width, RowH);
        });

        void Badge(RectangleF row, Action<float, float> draw)
        {
            float cx = row.X + 31, cy = row.Y + RowH / 2f;
            using (var b = new SolidBrush(Color.FromArgb(30, _t.Text))) g.FillEllipse(b, cx - 17, cy - 17, 34, 34);
            draw(cx, cy);
        }
    }

    /// <summary>Bütün hazır uygulamalar; açılan ana listeye gelir, kapatılan oradan kalkar.</summary>
    void AppsPage(Graphics g)
    {
        Header(g, "Uygulamalar");
        Write(g, "Açtıkların listede görünür, kapattıkların gizlenir.", 12, false, _t.Soft, new(Pad, 60, W - 2 * Pad, 28), center: true);
        Scroller(g, "apps", _v.Apps.Count * RowH, () =>
        {
            var card = Rows(g, _v.Apps.Count);
            for (int i = 0; i < _v.Apps.Count; i++)
            {
                var a = _v.Apps[i];
                Row(g, card, i, "app:" + a.Id, a.Name, a.Installed ? "Bu bilgisayarda yüklü" : "Yüklü değil", () => ToggleApp(a.Id), rc => Tile(g, rc, a.Logo, a.Color, a.Name[..1]));
            }
        });
    }

    /// <summary>Ekrana sığmayan listeyi kaydırır; sığıyorsa olduğu gibi çizer.</summary>
    void Scroller(Graphics g, string list, float height, Action draw, float top = RowTop)
    {
        float room = H - Pad - top, max = Math.Max(0, height - room), at = _scroll[list] = Math.Clamp(_scroll.GetValueOrDefault(list), 0, max);
        if (max == 0) { draw(); return; }
        var view = new RectangleF(Pad, top, W - 2 * Pad, room);
        int first = _hits.Count; var s = g.Save();
        using (var round = IconArt.Rounded(view, 14)) g.SetClip(round, CombineMode.Intersect);
        g.TranslateTransform(0, -at);
        draw();
        g.Restore(s);
        for (int i = first; i < _hits.Count; i++)
        {
            var h = _hits[i]; var r = h.Rect; r.Offset(0, -at);
            _spots[h.Id] = (list, h.Rect.Top - top, h.Rect.Bottom - top, room);
            _hits[i] = h with { Rect = RectangleF.Intersect(r, view) };
        }
        float size = room * room / height;
        using var bar = IconArt.Rounded(new(W - Pad + 4, top + (room - size) * at / max, 4, size), 1.99f);
        using var ink = new SolidBrush(Color.FromArgb(110, _t.Soft)); g.FillPath(ink, bar);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_asking || !_settings) return;
        var list = _checking ? _over switch { Over.Apps => "apps", Over.Sites => "own", _ => null } : _tab == 0 ? "sites" : null;
        if (list is null) return;
        _scroll[list] = _scroll.GetValueOrDefault(list) - e.Delta / 120f * RowH;
        _hover = null; Invalidate();
    }

    /// <summary>Klavyeyle gidilen satır görünmüyorsa liste oraya kayar.</summary>
    void Reveal()
    {
        if (_focus is null || !_spots.TryGetValue(_focus, out var p)) return;
        float at = _scroll.GetValueOrDefault(p.List);
        _scroll[p.List] = Math.Max(Math.Min(at, p.Top - 8), p.Bottom + 8 - p.Room);
    }

    void Label(Graphics g, RectangleF row, string name, string? note)
    {
        float x = row.X + 60, w = row.Width - 60 - 74;
        if (note is null) { Write(g, name, 14, true, _t.Text, new(x, row.Y, w, RowH)); return; }
        Write(g, name, 14, true, _t.Text, new(x, row.Y + 8, w, 22));
        Write(g, note, 12, false, _t.Soft, new(x, row.Y + 27, w, 18));
    }

    void MeterTab(Graphics g)
    {
        var c = Rows(g, 2);
        Row(g, c, 0, "ping", "Ping", "Bağlantının gecikmesi", TogglePing);
        Row(g, c, 1, "loss", "Paket kaybı", "Son bir dakikada kaybolanlar", ToggleLoss);
        Write(g, "Açtıkların görev çubuğunda, saatin solunda durur.", 12, false, _t.Soft, new(Pad, c.Bottom + 8, W - 2 * Pad, 20), center: true);
        var find = new RectangleF(Pad, c.Bottom + 38, W - 2 * Pad, RowH);
        Area(g, "check", find, () => { if (_v.Check?.Running != true && _v.Check?.AppsBusy != true) StartCheck(); GoCheck(true); }, 14, _t.Card);
        Write(g, "Sorun nerede?", 14, true, _t.Text, new(find.X + 18, find.Y + 8, 220, 22));
        Write(g, "Kaybın kaynağını 30 saniyede bulur", 12, false, _t.Soft, new(find.X + 18, find.Y + 27, 220, 18));
        Chevron(g, find.Right - 24, find.Y + RowH / 2f, right: true, _t.Soft);
    }

    void GeneralTab(Graphics g)
    {
        const float colorH = 76, cell = 30;
        const int perLine = 6;
        var c = Rows(g, 2, colorH);
        Row(g, c, 0, "auto", "Windows ile başlat", null, ToggleAutostart);
        Row(g, c, 1, "dark", "Karanlık tema", null, ToggleTheme);
        var row = new RectangleF(c.X, c.Y + 2 * RowH, c.Width, colorH);
        Separator(g, row, 18);
        var picked = Palette.Of(_v.Color);
        Write(g, "Renk", 14, true, _t.Text, new(row.X + 18, row.Y + 19, 90, 22));
        Write(g, picked.Name, 12, false, _t.Soft, new(row.X + 18, row.Y + 38, 90, 18));
        for (int i = 0; i < Palette.All.Length; i++)
        {
            var q = Palette.All[i]; var a = new RectangleF(row.Right - 12 - (perLine - i % perLine) * cell, row.Y + 8 + i / perLine * cell, cell, cell);
            float cx = a.X + cell / 2, cy = a.Y + 15, d = _hover == "color" + i ? 10.5f : 9.5f;
            Area(g, "color" + i, a, () => PickColor(q.Id), 9, null, paintHover: false);
            if (q.Id == "cam") GlassDot(g, cx, cy, d); else using (var b = new SolidBrush(q.Swatch)) g.FillEllipse(b, cx - d, cy - d, 2 * d, 2 * d);
            if (q == picked) { using var ring = new Pen(_t.Text, 2); g.DrawEllipse(ring, cx - 12.5f, cy - 12.5f, 25, 25); }
            else if (q.Id == "siyah") { using var edge = new Pen(_t.Soft, 1); g.DrawEllipse(edge, cx - d, cy - d, 2 * d, 2 * d); }
        }
        var ver = new RectangleF(Pad, c.Bottom + 10, W - 2 * Pad, 28);
        if (_v.VersionLine.Contains('·')) Area(g, "version", ver, CheckUpdate, 9, null);
        Write(g, _v.VersionLine, 12, false, _hover == "version" ? _t.Text : _t.Soft, ver, center: true);
    }

    /// <summary>Liquid Glass seçeneğinin damla biçimli örneği.</summary>
    static void GlassDot(Graphics g, float cx, float cy, float d)
    {
        var r = new RectangleF(cx - d, cy - d, 2 * d, 2 * d);
        using (var b = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1), Color.FromArgb(120, 214, 236), Color.FromArgb(214, 120, 214), 50f)) g.FillEllipse(b, r);
        using (var b = new SolidBrush(Color.FromArgb(70, 60, 120, 255))) g.FillEllipse(b, RectangleF.Inflate(r, -d * .32f, -d * .32f));
        using var p = new Pen(Color.FromArgb(235, 255, 255, 255), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(p, RectangleF.Inflate(r, -2, -2), 190, 90); g.DrawArc(p, RectangleF.Inflate(r, -2, -2), 30, 40);
    }

    RectangleF Rows(Graphics g, int n, float extra = 0) { var r = new RectangleF(Pad, RowTop, W - 2 * Pad, n * RowH + extra); Card(g, r); return r; }

    /// <summary>Anahtarlı satır; simge yoksa yazı sola yaslanır.</summary>
    void Row(Graphics g, RectangleF card, int i, string id, string name, string? note, Action run, Action<RectangleF>? logo = null)
    {
        var row = new RectangleF(card.X, card.Y + i * RowH, card.Width, RowH);
        float x = logo is null ? 18 : 60, w = row.Width - x - 62;
        Area(g, id, row, run, 14, null);
        if (i > 0) Separator(g, row, x);
        logo?.Invoke(new(row.X + 14, row.Y + 10, 34, 34));
        if (note is null) Write(g, name, 14, true, _t.Text, new(row.X + x, row.Y, w, RowH));
        else
        {
            Write(g, name, 14, true, _t.Text, new(row.X + x, row.Y + 8, w, 22));
            Write(g, note, 12, false, _t.Soft, new(row.X + x, row.Y + 27, w, 18));
        }
        Switch(g, row.Right - 54, row.Y + 16, 38, 22, _knob[id]);
    }

    // ---- parçalar ----
    static (float, float, float, float)[] MakeStars()
    {
        var r = new Random(7); var l = new List<(float, float, float, float)>();
        while (l.Count < 46)
        {
            float x = r.Next(6, W - 6), y = r.Next(6, H - 80);
            if (y > 284 || y < 40 && (x < 120 || x > W - 52)) continue;   // yazıların arkası boş kalsın
            if (MathF.Sqrt((x - Moon.X) * (x - Moon.X) + (y - Moon.Y) * (y - Moon.Y)) < MoonR + 16) continue;
            l.Add((x, y, .5f + (float)r.NextDouble() * .9f, (float)r.NextDouble() * 6.28f));
        }
        return [.. l];
    }

    void DrawStars(Graphics g, float strength)
    {
        float bright = .45f + .55f * _knob["main"];
        foreach (var (x, y, r, ph) in Stars)
        {
            using var b = new SolidBrush(Color.FromArgb((int)(210 * strength * bright * (.6f + .4f * MathF.Sin(_time * 1.3f + ph))), 236, 230, 255));
            g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
        }
    }

    void Card(Graphics g, RectangleF r)
    {
        using var path = IconArt.Rounded(r, 14); using var b = new SolidBrush(CardFill); g.FillPath(b, path);
        if (_t.Glass) CardEdge(g, path);
    }
    void CardEdge(Graphics g, GraphicsPath path) { using var p = new Pen(Color.FromArgb(_t.Dark ? 36 : 120, 255, 255, 255)); g.DrawPath(p, path); }

    Color CardFill => !_t.Glass || SystemInformation.HighContrast ? _t.Card : _t.Dark ? Color.FromArgb(120, 34, 38, 74) : Color.FromArgb(165, 255, 255, 255);

    /// <summary>Düğme: Liquid Glass'ta cam bir hap, diğer renklerde kart. bare: diğer renklerde zemini yok.</summary>
    void Button(Graphics g, string id, RectangleF r, Action run, float rad = 14, bool bare = false)
    {
        if (!_t.Glass || _target is null || SystemInformation.HighContrast) { Area(g, id, r, run, bare ? 10 : rad, bare ? null : _t.Card); return; }
        Pour(g, r, r.Height / 2, _hover == id ? 1 : 0);
        Area(g, id, r, run, r.Height / 2 - .01f, null, paintHover: false);
    }

    void Pour(Graphics g, RectangleF r, float rad, float hover, Color? tint = null)
    {
        g.Flush(FlushIntention.Sync);
        using var m = g.Transform; float k = m.Elements[0], dx = m.Elements[4], dy = m.Elements[5];
        Glass.Pour(_target!, new(r.X * k + dx, r.Y * k + dy, r.Width * k, r.Height * k), rad, k, _t.Dark, tint ?? (_t.Dark ? Color.FromArgb(120, 34, 38, 74) : Color.FromArgb(130, 255, 255, 255)), hover);
    }
    void Separator(Graphics g, RectangleF row, float x) { using var p = new Pen(_t.Glass ? Color.FromArgb(_t.Dark ? 36 : 40, _t.Dark ? Color.White : Color.Black) : _t.Line); g.DrawLine(p, row.X + x, row.Y, row.Right - 16, row.Y); }

    static void Chevron(Graphics g, float x, float y, bool right, Color c)
    {
        using var p = new Pen(c, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float d = right ? 3 : -3; g.DrawLines(p, [new PointF(x - d, y - 5.5f), new(x + d, y), new(x - d, y + 5.5f)]);
    }

    static void Tile(Graphics g, RectangleF r, Image? logo, Color c, string letter)
    {
        if (logo != null) { g.DrawImage(logo, r); return; }
        using var p = IconArt.Rounded(r, 10); using var b = new SolidBrush(c);
        g.FillPath(b, p); Write(g, letter, 17, true, Color.White, r, center: true);
    }

    static void Globe(Graphics g, RectangleF r)
    {
        using (var b = new LinearGradientBrush(r, IconArt.Gold, Color.FromArgb(236, 146, 52), 45f)) g.FillEllipse(b, r);
        using var pen = new Pen(Color.FromArgb(48, 34, 100), 1.7f);
        var c = RectangleF.Inflate(r, -8.5f, -8.5f);
        g.DrawEllipse(pen, c); g.DrawEllipse(pen, RectangleF.Inflate(c, -5, 0));
        g.DrawLine(pen, c.X, c.Y + c.Height / 2, c.Right, c.Y + c.Height / 2);
    }

    void Area(Graphics g, string id, RectangleF r, Action run, float rad, Color? fill, bool paintHover = true)
    {
        if (_live) _hits.Add(new(id, r, run));
        using var path = IconArt.Rounded(r, rad);
        var c = paintHover && _hover == id ? _t.Glass ? Color.FromArgb(_t.Dark ? 34 : 120, 255, 255, 255) : _t.Hover : fill == _t.Card ? CardFill : fill;
        if (c is { } col) { using var b = new SolidBrush(col); g.FillPath(b, path); if (_t.Glass && fill == _t.Card) CardEdge(g, path); }
        if (_focus == id) { using var p = new Pen(_t.Accent, 2); g.DrawPath(p, path); }
    }

    static Color Mix(Color a, Color b, float v) => Theme.Mix(a, b, v);

    void Switch(Graphics g, float x, float y, float w, float h, float v)
    {
        using var path = IconArt.Rounded(new(x, y, w, h), h / 2 - .01f);
        using var b1 = new SolidBrush(Mix(_t.Track, _t.Accent, v));
        g.FillPath(b1, path);
        float s = h - 6;
        float grow = _t.Glass ? 4 * v * (1 - v) : 0;                 // camda topuz kayarken büyür ve saydamlaşır
        var knob = Palette.Luminance(_t.Accent) > .6 ? Mix(Color.White, _t.OnAccent, v) : Color.White;   // çok açık vurgu üzerinde beyaz topuz seçilmez
        using var kb = new SolidBrush(Color.FromArgb((int)(255 - 110 * grow), knob));
        g.FillEllipse(kb, x + 3 + (w - s - 6) * v - 3.5f * grow, y + 3 - 2 * grow, s + 7 * grow, s + 4 * grow);
        if (grow > .05f) { using var kp = new Pen(Color.FromArgb((int)(230 * grow), 255, 255, 255), 1.2f); g.DrawEllipse(kp, x + 3 + (w - s - 6) * v - 3.5f * grow, y + 3 - 2 * grow, s + 7 * grow, s + 4 * grow); }
    }

    static void Write(Graphics g, string s, float px, bool bold, Color c, RectangleF r, bool center = false, float spacing = 0)
    {
        using var f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", px, GraphicsUnit.Pixel);
        using var b = new SolidBrush(c);
        using var sf = new StringFormat(spacing > 0 ? StringFormat.GenericTypographic : new StringFormat(StringFormatFlags.NoWrap)) { LineAlignment = StringAlignment.Center, Alignment = center ? StringAlignment.Center : StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter };
        if (spacing == 0) { g.DrawString(s, f, b, r, sf); return; }
        sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces; sf.Trimming = StringTrimming.None;
        foreach (var ch in s)
        {   // harf aralığı açık başlık
            var t = ch.ToString(); g.DrawString(t, f, b, r, sf);
            float w = g.MeasureString(t, f, PointF.Empty, sf).Width + spacing; r.X += w; r.Width -= w;
        }
    }

    static void WriteEnd(Graphics g, string s, float px, Color c, RectangleF r)
    {
        using var f = new Font("Segoe UI", px, GraphicsUnit.Pixel); using var b = new SolidBrush(c);
        using var sf = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        g.DrawString(s, f, b, r, sf);
    }

    static void Paragraph(Graphics g, string s, float px, Color c, RectangleF r, bool left = false)
    {
        using var f = new Font("Segoe UI", px, GraphicsUnit.Pixel); using var b = new SolidBrush(c);
        using var sf = new StringFormat { Alignment = left ? StringAlignment.Near : StringAlignment.Center, Trimming = StringTrimming.EllipsisWord };
        g.DrawString(s, f, b, r, sf);
    }

    // ---- etkileşim ----
    Hit? At(Point p) => _hits.LastOrDefault(h => h.Rect.Contains(p.X / _k, p.Y / _k));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var id = At(e.Location)?.Id;
        if (id == _hover) return;
        _hover = id; Cursor = id is null ? Cursors.Default : Cursors.Hand; Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = null; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button != MouseButtons.Left) return; if (At(e.Location) is { } h) { _focus = null; h.Run(); } else if (_asking && e.Y / _k < H - Pad - 152) Ask(false); }

    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        string[] order = [.. _hits.Where(h => h.Id != "quit").Concat(_hits.Where(h => h.Id == "quit")).Select(h => h.Id)];
        if (BoxKey(ref m, k) is { } done) return done;
        int i = Array.IndexOf(order, _box.Focused ? "field" : _focus);
        switch (k)
        {
            case Keys.Escape when _asking: Ask(false); return true;
            case Keys.Escape: if (_settings) Back(); else Dismiss(); return true;
            case Keys.Tab or Keys.Down: GoFocus(order[(i + 1) % order.Length]); return true;
            case Keys.Tab | Keys.Shift or Keys.Up: GoFocus(order[(Math.Max(i, 0) + order.Length - 1) % order.Length]); return true;
            case Keys.Left or Keys.Right when _settings && !_checking && !_asking: GoTab(_tab + (k == Keys.Right ? 1 : -1)); return true;
            case Keys.Enter or Keys.Space: _hits.FirstOrDefault(h => h.Id == _focus)?.Run(); return true;
        }
        return base.ProcessCmdKey(ref m, k);
    }

    void GoFocus(string id)
    {
        if (id == "field") FocusBox(); else if (_box.Focused) LeaveBox();
        _focus = id; Reveal(); Invalidate();
    }

#if DEBUG
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint SendMessageW(nint h, int m, nint w, nint l);
    /// <summary>Pencereye gerçek fare mesajı yollar (yalnızca deneme).</summary>
    public string TryClick(float x, float y) { SendMessageW(Handle, 0x202, 0, (int)(y * _k) << 16 | (int)(x * _k)); return Redraw(); }
    public string TryKey(Keys k) { var m = new Message(); ProcessCmdKey(ref m, k); return Redraw(); }
    string Redraw() { SnapKnobs(); _tabAt = _tab; using var b = new Bitmap(W, H); using var g = Graphics.FromImage(b); Render(g); return $"{(_asking ? "soru+" : "")}{(_checking ? _over switch { Over.Apps => "uygulamalar", Over.Sites => $"siteler({_siteNote})", _ => "sorun" } : _settings ? "ayarlar" + _tab : "ana")}:{string.Join(',', _hits.Select(h => h.Id))} odak={_focus}"; }

    /// <summary>Bir çizimin ortalama süresi (ms), 1,5 ölçekte.</summary>
    public double Cost(string color, int page)
    {
        Preview(new(AppState.On, false, true, false, Provider: "Superonline", ProviderMs: 16, InternetMs: 29, Color: color), page).Dispose();
        using var bmp = new Bitmap(W * 3 / 2, H * 3 / 2, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); var w = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 40; i++) { using var g = Graphics.FromImage(bmp); g.ScaleTransform(1.5f, 1.5f); Render(g, bmp); if (i == 9) w.Restart(); }
        return w.Elapsed.TotalMilliseconds / 30;
    }

    /// <summary>Örnek liste: ilk ikisi gerçek, gerisi kalabalık listeyi denemek için uydurma.</summary>
    public static AppRow[] Sample(int n, Func<int, bool>? on = null) => [.. Enumerable.Range(0, n).Select(i => i < AppList.All.Length
        ? new AppRow(AppList.All[i].Id, AppList.All[i].Name, AppList.All[i].Color, AppList.All[i].Logo?.Invoke(), on?.Invoke(i) ?? true, true)
        : new AppRow("ornek" + i, "Örnek " + (i - 1), Color.FromArgb(60 + i * 37 % 150, 60 + i * 71 % 150, 60 + i * 53 % 150), null, on?.Invoke(i) ?? true, i % 2 == 0))];

    public string TryAdd(string text) { AddSites(text); return Redraw(); }
    public void Type(string text, string? note = null) { _box.Text = text; _siteNote = note; _siteBad = note != null; }

    public string TryWheel(int notches) { OnMouseWheel(new(MouseButtons.None, 0, 100, 200, notches * 120)); return Redraw() + " kayma=" + string.Join(' ', _scroll.Select(x => $"{x.Key}:{x.Value:0}")); }

    public Bitmap Preview(PanelView v, int page)
    {
        _v = v.Apps.Count > 0 ? v : v with { Apps = Sample(2) }; _scroll.Clear(); _to = Theme.Of(v.Dark, v.Color); _fade = 1; _settings = page > 0; _over = page switch { 6 => Over.Apps, 7 => Over.Sites, _ => Over.Check }; _checking = page is 4 or 6 or 7; _asking = page == 5; if (_asking) _settings = false; _tabAt = _tab = Math.Clamp(page - 1, 0, 2); SnapKnobs(); _spin = 300; _time = page == 4 ? .61f : 1;   // ölçümde hareketli nokta iki durağın arasında görünsün
        var bmp = new Bitmap(W * 2, H * 2);
        using var g = Graphics.FromImage(bmp); g.ScaleTransform(2, 2); Render(g, bmp);
        return bmp;
    }
#endif
}
