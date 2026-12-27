using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Hekate;

/// <summary>Tepsi simgesinden açılan panelin gösterdiği bilgi.</summary>
sealed record PanelView(AppState State, bool NoInternet, bool CanOpenDiscord, bool Autostart, bool Discord, bool Roblox, bool All,
    string? Update = null, string VersionLine = "", bool Dark = true, bool Ping = false, bool Loss = false,
    string? Provider = null, int? ProviderMs = null, int? InternetMs = null, string Color = "mor");

/// <summary>İki sayfa: ana ekranda yalnızca ay (aç/kapat), ikincisinde site seçimi ve ayarlar.</summary>
sealed class FlyoutPanel : Form
{
    const int W = 320, H = 500, Pad = 14, RowH = 54;
    const float MoonR = 74;
    static readonly PointF Moon = new(W / 2f, 176);
    sealed record Hit(string Id, RectangleF Rect, Action Run);

    public required Action Toggle, OpenDiscord, ToggleDiscord, ToggleRoblox, ToggleAll, EditSites, ToggleAutostart, ToggleTheme, TogglePing, ToggleLoss, Quit, InstallUpdate, CheckUpdate;
    public required Action<string> PickColor;
    public Image? DiscordLogo, RobloxLogo;
    public DateTime HiddenAt { get; private set; }

    PanelView _v = new(AppState.Off, false, false, false, false, false, false);
    Theme _t = Theme.Of(true, null), _from = Theme.Of(true, null), _to = Theme.Of(true, null);
    float _fade = 1;     // renk ve tema geçişi
    readonly List<Hit> _hits = [];
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 15 };
    readonly Dictionary<string, float> _knob = [];
    static readonly (float X, float Y, float R, float Phase)[] Stars = MakeStars();
    string? _hover, _focus;
    bool _settings;      // seçim sayfası açık mı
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
    }

    protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x80; return c; } } // Alt+Tab'da görünmez

    public void Bind(PanelView v)
    {
        _v = v;
        var to = Theme.Of(v.Dark, v.Color);
        if (to != _to) { (_from, _to, _fade) = (_t, to, Visible ? 0 : 1); if (Visible) to.ApplyTo(this, roundPopup: true); }
        if (Visible) { _anim.Start(); Invalidate(); } else SnapKnobs();
    }

    (string Id, bool On)[] Switches => [("main", _v.State == AppState.On), ("page", _settings), ("discord", _v.Discord), ("roblox", _v.Roblox), ("all", _v.All), ("auto", _v.Autostart), ("dark", _v.Dark), ("ping", _v.Ping), ("loss", _v.Loss)];
    void SnapKnobs() { foreach (var (id, on) in Switches) _knob[id] = on ? 1 : 0; }

    void Fit()
    {
        _k = DeviceDpi / 96f;
        var size = new Size((int)MathF.Ceiling(W * _k), (int)MathF.Ceiling(H * _k));
        var a = Visible ? Screen.FromControl(this).WorkingArea : Screen.FromPoint(Cursor.Position).WorkingArea;
        int m = (int)(12 * _k);
        Bounds = new(a.Right - size.Width - m, a.Bottom - size.Height - m, size.Width, size.Height);
    }

    public void Popup()
    {
        _hover = _focus = null; _settings = false; _tabAt = _tab = 0;
        Location = Screen.FromPoint(Cursor.Position).WorkingArea.Location; // doğru ekranın ölçeği alınsın
        _ = Handle; Fit(); SnapKnobs();
        _to.ApplyTo(this, roundPopup: true);
        Show(); Fit(); Activate(); _anim.Start();
    }

    void Dismiss() { if (!Visible) return; HiddenAt = DateTime.UtcNow; _anim.Stop(); Hide(); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Dismiss(); }
    protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Dismiss(); } base.OnFormClosing(e); }

    void Go(bool settings) { _settings = settings; _hover = _focus = null; _anim.Start(); Invalidate(); }

    void GoTab(int i) { _tab = Math.Clamp(i, 0, Tabs.Length - 1); _hover = null; _anim.Start(); Invalidate(); }

    void Step()
    {
        // Ay ve yıldızlar yalnızca ana ekran açıkken, Windows efektleri kapalı değilse kıpırdar.
        bool busy = _v.State == AppState.Preparing || (!_settings && _v.State == AppState.On && SystemInformation.UIEffectsEnabled);
        foreach (var (id, on) in Switches)
        {
            float to = on ? 1 : 0, d = to - _knob[id];
            if (Math.Abs(d) < .004f) _knob[id] = to; else { _knob[id] += d * (id == "main" ? .12f : .24f); busy = true; }
        }
        if (Math.Abs(_tab - _tabAt) < .004f) _tabAt = _tab; else { _tabAt += (_tab - _tabAt) * .24f; busy = true; }
        if (_fade < 1) { _fade = Math.Min(1, _fade + .07f); busy = true; }
        _spin = (_spin + 5) % 360; _time += .03f;
        if (!busy) _anim.Stop();
        Invalidate();
    }

    // ---- çizim ----
    protected override void OnPaint(PaintEventArgs e) { e.Graphics.ScaleTransform(_k, _k); Render(e.Graphics); }

    public void Render(Graphics g)
    {
        _hits.Clear();
        _t = Theme.Blend(_from, _to, _fade);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var all = new RectangleF(-1, -1, W + 2, H + 2);
        using (var sky = new LinearGradientBrush(all, _t.SkyTop, _t.SkyBottom, 90f)) g.FillRectangle(sky, all);

        float p = _knob["page"], ease = p * p * (3 - 2 * p);
        DrawStars(g, (1 - ease) * _knob["dark"]);   // açık temada yıldız yok
        if (p < 1) Page(g, -W * ease, !_settings, Home);
        if (p > 0) Page(g, W * (1 - ease), _settings, Choices);
    }

    void Page(Graphics g, float dx, bool live, Action<Graphics> draw)
    {
        var s = g.Save(); g.TranslateTransform(dx, 0); _live = live; draw(g); g.Restore(s);
    }

    void Home(Graphics g)
    {
        Write(g, "HEKATE", 13, true, _t.Text, new(Pad + 6, 12, 160, 32), spacing: 3.2f);
        var close = new RectangleF(W - Pad - 32, 12, 32, 32);
        Area(g, "quit", close, Quit, 10, null);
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
            Area(g, "update", u, InstallUpdate, 12.9f, Color.FromArgb(48, IconArt.Gold));
            Write(g, text, 12, true, _t.Gold, u, center: true);
        }
        var b = new RectangleF(Pad, H - Pad - 52, W - 2 * Pad, 52);
        Area(g, "choices", b, () => Go(true), 16, _t.Card);
        using (var p = new Pen(_t.Gold, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            for (int i = 0; i < 3; i++)
            {   // ayar sürgüleri
                float x0 = b.X + 19, yy = b.Y + 19 + i * 7, kx = x0 + (i == 1 ? 5 : 12);
                g.DrawLine(p, x0, yy, x0 + 17, yy);
                using var kb = new SolidBrush(_t.Gold); g.FillEllipse(kb, kx - 2.6f, yy - 2.6f, 5.2f, 5.2f);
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
                g.FillEllipse(cr, Moon.X + x - r, Moon.Y + y - r, 2 * r, 2 * r);
            g.Restore(s);
        }

        var ks = g.Save();
        g.TranslateTransform(Moon.X, Moon.Y); g.ScaleTransform(1.85f, 1.85f); g.TranslateTransform(-32, -32.5f);
        IconArt.DrawKey(g, Mix(_t.Moon.KeyOff, _t.Moon.KeyOn, v), Mix(_t.Moon.FlameOff, Color.FromArgb(240, 138, 30), v));
        g.Restore(ks);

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
        var back = new RectangleF(Pad - 4, 12, 34, 32);
        Area(g, "back", back, () => Go(false), 10, null);
        Chevron(g, back.X + 17, back.Y + 16, right: false, _hover == "back" ? _t.Text : _t.Soft);
        Write(g, "Siteler ve ayarlar", 16, true, _t.Text, new(Pad + 36, 12, 220, 32));

        var strip = new RectangleF(Pad, 54, W - 2 * Pad, 38);
        float tw = (strip.Width - 6) / Tabs.Length;
        Card(g, strip);
        using (var path = IconArt.Rounded(new(strip.X + 3 + tw * _tabAt, strip.Y + 3, tw, strip.Height - 6), 11))
        using (var b = new SolidBrush(_t.Accent)) g.FillPath(b, path);
        for (int i = 0; i < Tabs.Length; i++)
        {
            int n = i; var cell = new RectangleF(strip.X + 3 + tw * i, strip.Y + 3, tw, strip.Height - 6);
            Area(g, "tab" + i, cell, () => GoTab(n), 11, null, paintHover: false);
            float on = Math.Max(0, 1 - Math.Abs(_tabAt - i));
            Write(g, Tabs[i], 13, true, Mix(_hover == "tab" + i ? _t.Text : _t.Soft, _t.OnAccent, on), cell, center: true);
        }

        bool live = _live;
        Action<Graphics>[] pages = [SiteTab, MeterTab, GeneralTab];
        for (int i = 0; i < pages.Length; i++)
            if (Math.Abs(i - _tabAt) < 1) Page(g, (i - _tabAt) * W, live && i == _tab, pages[i]);
        _live = live;
    }

    void SiteTab(Graphics g)
    {
        var pick = Rows(g, 4);
        Row(g, pick, 0, "discord", "Discord", null, ToggleDiscord, rc => Tile(g, rc, DiscordLogo, Color.FromArgb(88, 101, 242), "D"));
        Row(g, pick, 1, "roblox", "Roblox", null, ToggleRoblox, rc => Tile(g, rc, RobloxLogo, Color.FromArgb(84, 88, 104), "R"));
        Row(g, pick, 2, "all", "Tüm yasaklı siteler", "Engeli kendisi bulur", ToggleAll, rc => Globe(g, rc));
        if (_v is { CanOpenDiscord: true, Discord: true, State: AppState.On })
        {
            var btn = new RectangleF(pick.Right - 108, pick.Y + 13, 44, 28);
            Area(g, "open", btn, OpenDiscord, 9, null, paintHover: false);
            using var bp = IconArt.Rounded(btn, 9);
            using var bb = new SolidBrush(_hover == "open" ? Color.FromArgb(108, 120, 255) : Color.FromArgb(88, 101, 242));
            g.FillPath(bb, bp);
            Write(g, "Aç", 12.5f, true, Color.White, btn, center: true);
        }
        var own = new RectangleF(pick.X, pick.Y + 3 * RowH, pick.Width, RowH);
        Area(g, "sites", own, EditSites, 14, null);
        Separator(g, own, 60);
        using (var p = new Pen(_t.Gold, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {   // artı / eksi
            float cx = own.X + 31, cy = own.Y + RowH / 2f;
            using (var pb = new SolidBrush(Color.FromArgb(38, IconArt.Gold))) g.FillEllipse(pb, cx - 17, cy - 17, 34, 34);
            g.DrawLine(p, cx - 6, cy, cx + 6, cy); if (!_v.All) g.DrawLine(p, cx, cy - 6, cx, cy + 6);
        }
        Write(g, _v.All ? "Hariç tutulan siteler" : "Kendi sitelerim", 14, true, _t.Text, new(own.X + 60, own.Y, 180, RowH));
        Chevron(g, own.Right - 24, own.Y + RowH / 2f, right: true, _t.Soft);
    }

    void MeterTab(Graphics g)
    {
        var c = Rows(g, 2);
        Row(g, c, 0, "ping", "Ping", "Bağlantının gecikmesi", TogglePing);
        Row(g, c, 1, "loss", "Paket kaybı", "Son bir dakikada kaybolanlar", ToggleLoss);
        Write(g, "Açtıkların görev çubuğunda, saatin solunda durur.", 12, false, _t.Soft, new(Pad, c.Bottom + 12, W - 2 * Pad, 20), center: true);
    }

    void GeneralTab(Graphics g)
    {
        const float colorH = 76, cell = 30;
        const int perLine = 5;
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
            using (var b = new SolidBrush(q.Swatch)) g.FillEllipse(b, cx - d, cy - d, 2 * d, 2 * d);
            if (q == picked) { using var ring = new Pen(_t.Text, 2); g.DrawEllipse(ring, cx - 12.5f, cy - 12.5f, 25, 25); }
            else if (q.Id == "siyah") { using var edge = new Pen(_t.Soft, 1); g.DrawEllipse(edge, cx - d, cy - d, 2 * d, 2 * d); }
        }
        var ver = new RectangleF(Pad, c.Bottom + 10, W - 2 * Pad, 28);
        if (_v.VersionLine.Contains('·')) Area(g, "version", ver, CheckUpdate, 9, null);
        Write(g, _v.VersionLine, 12, false, _hover == "version" ? _t.Text : _t.Soft, ver, center: true);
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
        using var path = IconArt.Rounded(r, 14); using var b = new SolidBrush(_t.Card); g.FillPath(b, path);
    }
    void Separator(Graphics g, RectangleF row, float x) { using var p = new Pen(_t.Line); g.DrawLine(p, row.X + x, row.Y, row.Right - 16, row.Y); }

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
        var c = paintHover && _hover == id ? _t.Hover : fill;
        if (c is { } col) { using var b = new SolidBrush(col); g.FillPath(b, path); }
        if (_focus == id) { using var p = new Pen(_t.Accent, 2); g.DrawPath(p, path); }
    }

    static Color Mix(Color a, Color b, float v) => Theme.Mix(a, b, v);

    void Switch(Graphics g, float x, float y, float w, float h, float v)
    {
        using var path = IconArt.Rounded(new(x, y, w, h), h / 2 - .01f);
        using var b1 = new SolidBrush(Mix(_t.Track, _t.Accent, v));
        g.FillPath(b1, path);
        float s = h - 6;
        g.FillEllipse(Brushes.White, x + 3 + (w - s - 6) * v, y + 3, s, s);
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
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left && At(e.Location) is { } h) { _focus = null; h.Run(); } }

    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        string[] order = [.. _hits.Where(h => h.Id != "quit").Concat(_hits.Where(h => h.Id == "quit")).Select(h => h.Id)];
        int i = Array.IndexOf(order, _focus);
        switch (k)
        {
            case Keys.Escape: if (_settings) Go(false); else Dismiss(); return true;
            case Keys.Tab or Keys.Down: _focus = order[(i + 1) % order.Length]; Invalidate(); return true;
            case Keys.Tab | Keys.Shift or Keys.Up: _focus = order[(Math.Max(i, 0) + order.Length - 1) % order.Length]; Invalidate(); return true;
            case Keys.Left or Keys.Right when _settings: GoTab(_tab + (k == Keys.Right ? 1 : -1)); return true;
            case Keys.Enter or Keys.Space: _hits.FirstOrDefault(h => h.Id == _focus)?.Run(); return true;
        }
        return base.ProcessCmdKey(ref m, k);
    }

#if DEBUG
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint SendMessageW(nint h, int m, nint w, nint l);
    /// <summary>Pencereye gerçek fare mesajı yollar (yalnızca deneme).</summary>
    public string TryClick(float x, float y) { SendMessageW(Handle, 0x202, 0, (int)(y * _k) << 16 | (int)(x * _k)); return Redraw(); }
    public string TryKey(Keys k) { var m = new Message(); ProcessCmdKey(ref m, k); return Redraw(); }
    string Redraw() { SnapKnobs(); _tabAt = _tab; using var b = new Bitmap(W, H); using var g = Graphics.FromImage(b); Render(g); return $"{(_settings ? "ayarlar" + _tab : "ana")}:{string.Join(',', _hits.Select(h => h.Id))} odak={_focus}"; }

    public Bitmap Preview(PanelView v, int page)
    {
        _v = v; _to = Theme.Of(v.Dark, v.Color); _fade = 1; _settings = page > 0; _tabAt = _tab = Math.Max(0, page - 1); SnapKnobs(); _spin = 300; _time = 1;
        var bmp = new Bitmap(W * 2, H * 2);
        using var g = Graphics.FromImage(bmp); g.ScaleTransform(2, 2); Render(g);
        return bmp;
    }
#endif
}
