using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace PingCodeDownloader;

internal sealed class CreditsForm : Form
{
    private sealed record Project(string Platform, string Name, string Purpose, string Github,
        string License, string LicenseURL);

    public CreditsForm()
    {
        Text = "开源致谢";
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = MainWindow.Surface;
        ForeColor = MainWindow.Ink;
        ClientSize = new Size(520, 450);
        MinimumSize = new Size(400, 270);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16) };
        var rows = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(scroll);
        scroll.Controls.Add(rows);

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("credits.json")!;
        var projects = JsonSerializer.Deserialize<Project[]>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        foreach (var project in projects.Where(p => p.Platform is "all" or "windows")) {
            rows.Controls.Add(new Label { Text = project.Name, AutoSize = true,
                Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 2) });
            rows.Controls.Add(new Label { Text = project.Purpose, Dock = DockStyle.Fill, AutoSize = true });
            var links = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty };
            links.Controls.Add(ProjectLink("GitHub", project.Github, project.Name));
            links.Controls.Add(ProjectLink(project.License, project.LicenseURL, project.Name + " 许可证"));
            rows.Controls.Add(links);
        }
    }

    private LinkLabel ProjectLink(string label, string url, string context)
    {
        var link = new LinkLabel { Text = label, AccessibleName = context + " " + label,
            AutoSize = true, LinkColor = MainWindow.Orange, Margin = new Padding(3, 4, 12, 4) };
        link.LinkClicked += (_, _) => {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { MessageBox.Show(this, "无法打开默认浏览器。\n" + url); }
        };
        return link;
    }
}
