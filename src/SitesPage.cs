using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using Hekate.Core;

namespace Hekate;

/// <summary>Panelin "Kendi sitelerim" sayfası ("Tüm yasaklı siteler" açıkken: hariç tutulanlar).</summary>
sealed partial class FlyoutPanel
{
    const float FieldTop = 80, FieldH = 40, SitesTop = 132, SiteH = 44;
    static readonly RectangleF Field = new(Pad, FieldTop, W - 2 * Pad - 74, FieldH);

    /// <summary>Adres kutusu. Yalnızca sayfa yerine oturunca görünür; kayarken yazısını panel çizer.</summary>
    readonly TextBox _box = new() { BorderStyle = BorderStyle.None, Visible = false, MaxLength = 4000, AccessibleName = "Site adresi" };
    string? _siteNote; bool _siteBad;

    public required Action<List<string>> SaveSites;

    void SetUpBox()
    {
        Controls.Add(_box);
        _box.GotFocus += (_, _) => { _focus = "field"; Invalidate(); };
        _box.LostFocus += (_, _) => Invalidate();
        _box.TextChanged += (_, _) => { if (_siteNote != null) { _siteNote = null; Invalidate(); } };
    }

    void PlaceBox()
    {
        bool show = Visible && _settings && _checking && _over == Over.Sites && !_asking && _knob["page"] >= 1 && _knob["check"] >= 1;
        if (!show) { HideBox(); return; }
        _box.BackColor = _to.Card; _box.ForeColor = _to.Text;
        if (_box.Visible) return;
        if (_box.Font.Unit != GraphicsUnit.Pixel || Math.Abs(_box.Font.Size - 14 * _k) > .01f) _box.Font = new("Segoe UI", 14 * _k, GraphicsUnit.Pixel);
        _box.SetBounds((int)((Field.X + 14) * _k), (int)(Field.Y * _k + (Field.Height * _k - _box.PreferredHeight) / 2), (int)((Field.Width - 26) * _k), _box.PreferredHeight);
        _box.Visible = true; FocusBox();
    }

    void HideBox()
    {
        if (!_box.Visible) return;
        bool had = _box.Focused; _box.Visible = false;
        if (had) LeaveBox();
    }

    void FocusBox() { if (_box.Visible) { _box.Focus(); _box.Select(_box.TextLength, 0); } }
    void LeaveBox() { ActiveControl = null; Focus(); }

    void OpenSites() { _box.Text = ""; _siteNote = null; GoOver(Over.Sites); }

    /// <summary>Boşluk, virgül ya da satırla ayrılmış bir ya da daha çok adresi ekler; biri bile geçersizse hiçbirini eklemez.</summary>
    void AddSites(string text)
    {
        var typed = text.Split([' ', ',', ';', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (typed.Length == 0) { FocusBox(); return; }
        if (typed.FirstOrDefault(x => SiteList.Normalize(x) is null) is { } wrong) { Say($"Bu bir site adresi değil: {wrong}", bad: true); FocusBox(); return; }
        var fresh = typed.Select(x => SiteList.Normalize(x)!).Distinct().Where(x => !_v.Sites.Contains(x)).ToList();
        _box.Text = "";
        if (fresh.Count > 0) { SaveSites([.. _v.Sites, .. fresh]); _scroll["own"] = float.MaxValue; }
        Say(fresh.Count switch { 0 => "Zaten listede", 1 => $"{Readable(fresh[0])} eklendi", var n => $"{n} site eklendi" });
        FocusBox();
    }

    void RemoveSite(string site) { SaveSites([.. _v.Sites.Where(x => x != site)]); Say($"{Readable(site)} kaldırıldı"); }

    void Say(string note, bool bad = false) { _siteNote = note; _siteBad = bad; _hover = null; Invalidate(); }

    /// <summary>Türkçe harfli adresler listede okunduğu gibi yazılır.</summary>
    static string Readable(string site) { try { return new IdnMapping().GetUnicode(site); } catch (ArgumentException) { return site; } }

    /// <summary>Kutu odaktayken yazmaya ait tuşlar panele değil kutuya gider.</summary>
    bool? BoxKey(ref Message m, Keys k)
    {
        if (!_box.Focused) return null;
        switch (k)
        {
            case Keys.Enter: AddSites(_box.Text); return true;
            case Keys.Space or Keys.Left or Keys.Right: return base.ProcessCmdKey(ref m, k);
            case Keys.Control | Keys.V or Keys.Shift | Keys.Insert:
                string paste = "";
                try { paste = Clipboard.GetText().Trim(); } catch (ExternalException) { }
                if (!paste.Contains('\n')) return base.ProcessCmdKey(ref m, k);
                AddSites(paste); return true;                                // satır satır liste: tek satırlık kutuya sığmaz
        }
        return null;
    }

    void SitesPage(Graphics g)
    {
        Header(g, _v.All ? "Hariç tutulan siteler" : "Kendi sitelerim");
        Write(g, _siteNote ?? (_v.All ? "Hekate'nin hiç dokunmayacağı siteyi yaz." : "Açılmasını istediğin siteyi yaz."), 12, _siteBad && _siteNote != null, _siteBad && _siteNote != null ? Alarm() : _t.Soft, new(Pad + 4, 53, W - 2 * Pad - 8, 22));

        if (_live) _hits.Add(new("field", Field, FocusBox));
        using (var path = IconArt.Rounded(Field, 12))
        {   // kutunun zemini düz renk olmalı: Windows yazı kutusu saydam olamaz
            using var b = new SolidBrush(_t.Card); g.FillPath(b, path);
            using var p = new Pen(_box.Focused ? _t.Accent : _t.Glass ? Mix(_t.Card, _t.Text, .3f) : _t.Line, _box.Focused ? 2 : 1); g.DrawPath(p, path);
        }
        if (!_box.Visible) Write(g, _box.Text, 14, false, _t.Text, new(Field.X + 11, Field.Y, Field.Width - 22, Field.Height));
        Pill(g, "add", new(W - Pad - 66, FieldTop, 66, FieldH), "Ekle", () => AddSites(_box.Text), main: true);

        int n = _v.Sites.Count;
        if (n == 0)
        {
            Paragraph(g, _v.All ? "Hariç tutulan site yok." : "Henüz site eklemedin.", 13, _t.Soft, new(Pad + 20, SitesTop + 34, W - 2 * Pad - 40, 40));
            return;
        }
        Scroller(g, "own", n * SiteH, () =>
        {
            Card(g, new(Pad, SitesTop, W - 2 * Pad, n * SiteH));
            for (int i = 0; i < n; i++)
            {
                string site = _v.Sites[i], id = "del:" + site; var row = new RectangleF(Pad, SitesTop + i * SiteH, W - 2 * Pad, SiteH);
                if (i > 0) Separator(g, row, 18);
                Write(g, Readable(site), 14, true, _t.Text, new(row.X + 15, row.Y, row.Width - 66, SiteH));
                var x = new RectangleF(row.Right - 42, row.Y + 6, 32, 32);
                Area(g, id, x, () => RemoveSite(site), 10, null);
                using var p = new Pen(_hover == id ? _t.Text : _t.Soft, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                float cx = x.X + 16, cy = x.Y + 16; g.DrawLine(p, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f); g.DrawLine(p, cx - 4.5f, cy + 4.5f, cx + 4.5f, cy - 4.5f);
            }
        }, SitesTop);
    }

#if DEBUG
    /// <summary>Paneli gerçekten açıp sayfaya gider, kutuya tuş yollar (yalnızca deneme).</summary>
    public IEnumerable<string> TryBox(string dir)
    {
        void Wait(int ms) { var w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); } }
        void Shot(string name) { using var b = new Bitmap(Width, Height); DrawToBitmap(b, new(Point.Empty, Size)); b.Save(Path.Combine(dir, name)); }
        void Key(Keys k) { var m = new Message(); if (!ProcessCmdKey(ref m, k)) foreach (var c in k == Keys.Space ? " " : "") SendMessageW(_box.Handle, 0x102, c, 0); }
        string Now(string what) => $"  {what}: panel={Visible} görünür={_box.Visible} odak={_box.Focused}/{_focus} yazı='{_box.Text}' not='{_siteNote}' siteler={string.Join(' ', _v.Sites)}";
        Popup(); Wait(200); Go(true); Wait(700); yield return Now("ayarlar"); OpenSites(); Wait(60); yield return Now("kayarken"); Wait(900); yield return Now("sayfa");
        foreach (var c in "wattpad.com") SendMessageW(_box.Handle, 0x102, c, 0);
        Wait(100); Shot("kutu1.png"); yield return Now("yazınca"); Key(Keys.Enter); Wait(100); yield return Now("enter");
        foreach (var c in "a b") if (c == ' ') Key(Keys.Space); else SendMessageW(_box.Handle, 0x102, c, 0);
        yield return Now("boşluklu yazı"); Key(Keys.Enter); Wait(100); Shot("kutu2.png"); yield return Now("hatalı");
        Key(Keys.Tab); yield return Now("tab"); Key(Keys.Tab); yield return Now("tab"); Key(Keys.Enter); Wait(100); yield return Now("çarpıda enter");
        Key(Keys.Tab | Keys.Shift); Key(Keys.Escape); Wait(60); yield return Now("escape"); Wait(700); Shot("kutu3.png"); yield return Now("ayarlar"); Dismiss(); yield return $"  kapandı: {!Visible}";
    }
#endif
}
