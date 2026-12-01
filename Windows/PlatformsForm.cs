using System.Reflection;

namespace PingCodeDownloader;

internal sealed class PlatformsForm : Form
{
    private readonly TextBox search = new() { PlaceholderText = "搜索平台，如 B站、抖音、YouTube", Dock = DockStyle.Top };
    private readonly ListBox list = new() { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None };
    private readonly Label note = new() { Dock = DockStyle.Top, Height = 47, Text = "正在读取本机 yt-dlp 平台列表…" };
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<string, string> aliases = new(StringComparer.OrdinalIgnoreCase);
    private string[] names = Array.Empty<string>();

    public PlatformsForm()
    {
        Text = "支持平台"; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(485, 430);
        BackColor = MainWindow.Surface; ForeColor = MainWindow.Ink; Font = new Font("Microsoft YaHei UI", 10);
        Padding = new Padding(18); MinimumSize = new Size(355, 290);
        list.BackColor = search.BackColor = MainWindow.Rail; list.ForeColor = search.ForeColor = MainWindow.Ink;
        Controls.Add(list); Controls.Add(search); Controls.Add(note);
        using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream("platforms.tsv")!;
        using var reader = new StreamReader(file);
        while (reader.ReadLine() is string line) {
            var fields = line.Split('\t');
            if (fields.Length == 2) aliases[fields[0]] = fields[1];
        }
        search.TextChanged += (_, _) => Filter();
        Shown += async (_, _) => {
            try {
                var items = await DownloadEngine.Platforms(lifetime.Token);
                if (IsDisposed) return;
                names = items.OrderByDescending(aliases.ContainsKey).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
                note.Text = "来自本机 yt-dlp 的解析器列表。一个平台可能有多个入口，部分作品需要登录。";
                Filter(); search.Focus();
            } catch (OperationCanceledException) { }
            catch (Exception ex) { if (!IsDisposed) note.Text = ex.Message; }
        };
        FormClosed += (_, _) => lifetime.Cancel();
    }

    private void Filter()
    {
        var term = search.Text.Trim().Replace(" ", "");
        var rows = names.Select(n => aliases.TryGetValue(n, out var a) && a != n ? $"{a}   ·   {n}" : n)
            .Where(n => n.Replace(" ", "").Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        list.BeginUpdate(); list.Items.Clear();
        list.Items.AddRange(rows.Length == 0 ? new[] { "没有匹配的平台" } : rows);
        list.EndUpdate();
    }
}
