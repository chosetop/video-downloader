using static PingCodeDownloader.Language;
using System.Reflection;

namespace PingCodeDownloader;

internal sealed class PlatformsForm : Form
{
    private readonly TextBox search = new() { PlaceholderText = T("搜索平台，如 B站、抖音、YouTube"), Dock = DockStyle.Top };
    private readonly ListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None };
    private readonly Label note = new() { Dock = DockStyle.Top, Height = 47, Text = T("正在读取平台…") };
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, string> aliases = new(StringComparer.OrdinalIgnoreCase);
    private (string Label, string Key)[] rows = [];

    public PlatformsForm(AppearancePalette theme)
    {
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Text = T("支持平台"); StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(485, 430);
        BackColor = theme.Surface; ForeColor = theme.Ink; Font = new Font("Microsoft YaHei UI", 10);
        Padding = new Padding(18); MinimumSize = new Size(355, 290);
        list.BackColor = search.BackColor = theme.Paper; list.ForeColor = search.ForeColor = theme.Ink;
        Controls.Add(list); Controls.Add(search); Controls.Add(note);
        using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream("platforms.tsv")!;
        using var reader = new StreamReader(file);
        while (reader.ReadLine() is string line) {
            var fields = line.Split('\t');
            if (fields.Length == 2) aliases[fields[0]] = T(fields[1]);
        }
        search.TextChanged += (_, _) => Filter();
        Shown += async (_, _) => {
            try {
                var items = await DownloadEngine.Platforms(lifetime.Token);
                if (IsDisposed) return;
                rows = items.OrderByDescending(aliases.ContainsKey).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .Select(n => aliases.TryGetValue(n, out var a) && !a.Equals(n, StringComparison.OrdinalIgnoreCase) ? $"{a}   ·   {n}" : n)
                    .Select(label => (label, label.Replace(" ", ""))).ToArray();
                note.Text = T("搜索可下载的平台。部分作品需要登录。");
                Filter(); search.Focus();
            } catch (OperationCanceledException) { }
            catch (Exception ex) { if (!IsDisposed) note.Text = ex.Message; }
        };
        FormClosed += (_, _) => lifetime.Cancel();
    }

    private void Filter()
    {
        var term = search.Text.Trim().Replace(" ", "");
        var labels = rows.Where(r => r.Key.Contains(term, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Label).DefaultIfEmpty(T("没有匹配的平台")).ToArray();
        list.BeginUpdate(); list.Items.Clear();
        list.Items.AddRange(labels);
        list.EndUpdate();
    }
}
