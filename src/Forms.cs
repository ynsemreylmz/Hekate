namespace Hekate;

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
