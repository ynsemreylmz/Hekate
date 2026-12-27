using Hekate.Core;

namespace Hekate;

sealed class SitesForm : Form
{
    readonly TextBox _box = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, AcceptsReturn = true, BorderStyle = BorderStyle.None };
    readonly Label _hint = new() { Dock = DockStyle.Top, AutoSize = false, Height = 34 };
    readonly Theme _t;
    public List<string> Result { get; private set; } = [];

    public SitesForm(string title, string hint, IEnumerable<string> sites, bool dark)
    {
        _t = Theme.Of(dark);
        AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new(96, 96);
        Text = title; _hint.Text = hint; ClientSize = new(360, 420); FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen; Font = new("Segoe UI", 10.5f); Padding = new(18, 14, 18, 16);
        MinimizeBox = MaximizeBox = ShowIcon = false; BackColor = _t.Back; ForeColor = _t.Text;
        _hint.ForeColor = _t.Soft; _box.BackColor = _t.Card; _box.ForeColor = _t.Text;
        _box.Text = string.Join(Environment.NewLine, sites);
        var card = new Panel { Dock = DockStyle.Fill, BackColor = _t.Card, Padding = new(12, 10, 4, 10) };
        card.Controls.Add(_box);
        var ok = Make("Kaydet", _t.Accent, _t.OnAccent);
        var cancel = Make("Vazgeç", _t.Card, _t.Text); cancel.DialogResult = DialogResult.Cancel;
        var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 52, Padding = new(0, 14, 0, 0) };
        row.Controls.AddRange([ok, cancel]);
        Controls.AddRange([card, _hint, row]);
        CancelButton = cancel;
        ok.Click += (_, _) => Save();
        HandleCreated += (_, _) => _t.ApplyTo(this);
        _box.HandleCreated += (_, _) => _t.ApplyScrollbar(_box);
        Shown += (_, _) => { Activate(); _box.Select(_box.TextLength, 0); };
    }

    static Button Make(string text, Color back, Color fore)
    {
        var b = new Button { Text = text, Size = new(96, 36), FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = fore, Margin = new(8, 0, 0, 0) };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    void Save()
    {
        var lines = _box.Lines.Where(l => l.Trim().Length > 0).ToList();
        var bad = lines.FirstOrDefault(l => SiteList.Normalize(l) is null);
        if (bad != null)
        {
            _hint.ForeColor = IconArt.Colors(AppState.Problem).A;
            _hint.Text = $"Bu bir site adresi değil: {bad.Trim()}";
            return;
        }
        Result = [.. new SiteList(lines).Items];
        DialogResult = DialogResult.OK;
    }
}

sealed class LogForm : Form
{
    public LogForm(string text)
    {
        Text = "Günlük"; Size = new(720, 460); StartPosition = FormStartPosition.CenterScreen;
        var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Font = new("Consolas", 9.5f), Text = text };
        Controls.Add(box);
        Shown += (_, _) => { Activate(); box.Select(box.TextLength, 0); box.ScrollToCaret(); };
    }
}
