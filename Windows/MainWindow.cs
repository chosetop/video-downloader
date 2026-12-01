using System.Text;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PingCodeDownloader;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainWindow());
    }
}

internal sealed record Preferences(string Folder);

internal sealed class MainWindow : Form
{
    internal static readonly Color Rail = Color.FromArgb(25, 23, 21), Surface = Color.FromArgb(36, 33, 31),
        Ink = Color.FromArgb(246, 239, 229), Orange = Color.FromArgb(255, 105, 64);
    private static readonly Color Muted = Color.FromArgb(199, 188, 178), Selected = Color.FromArgb(65, 42, 32);
    private static readonly string UserDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PingCodeVideoDownloader");
    private static readonly string SettingsPath = Path.Combine(UserDir, "preferences.json");

    private readonly Panel rail = new() { Dock = DockStyle.Left, Width = 156, BackColor = Rail };
    private readonly Panel body = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly Panel links = new() { Dock = DockStyle.Fill }, wechat = new() { Dock = DockStyle.Fill };
    private readonly TextBox source = new() { PlaceholderText = "https://…", BorderStyle = BorderStyle.FixedSingle,
        BackColor = Rail, ForeColor = Ink, AccessibleName = "视频链接" };
    private readonly Label linkStatus = CreateLabel(""), serviceStatus = CreateLabel("");
    private readonly Button go = CreateButton("下载视频"), reveal = CreateButton("在文件夹中显示");
    private readonly ComboBox quality = new() { DropDownStyle = ComboBoxStyle.DropDownList,
        AccessibleName = "画质", BackColor = Rail, ForeColor = Ink };
    private sealed record QualityChoice(string Label, DownloadQuality Value)
    {
        public override string ToString() => Label;
    }

    private readonly ComboBox login = new() { DropDownStyle = ComboBoxStyle.DropDownList,
        AccessibleName = "登录方式", BackColor = Rail, ForeColor = Ink };
    private sealed record LoginChoice(string Label, string? Browser = null, bool FromFile = false)
    {
        public override string ToString() => Label;
    }
    private readonly LoginChoice automatic = new("自动（需要登录时使用系统默认浏览器）");
    private static readonly (string Name, string Id, string ProgId)[] browsers = {
        ("Microsoft Edge", "edge", "MSEdgeHTM"), ("Google Chrome", "chrome", "ChromeHTML"),
        ("Firefox", "firefox", "FirefoxURL"), ("Brave", "brave", "BraveHTML"),
        ("Opera", "opera", "OperaStable"), ("Vivaldi", "vivaldi", "VivaldiHTM"),
        ("Chromium", "chromium", "ChromiumHTM")
    };

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryStringW(uint flags, uint query, string association,
        string? extra, [Out] StringBuilder output, ref uint length);

    private static string? DefaultBrowser()
    {
        const uint isProtocol = 0x1000, queryProgId = 20;
        var result = new StringBuilder(512);
        uint length = (uint)result.Capacity;
        if (AssocQueryStringW(isProtocol, queryProgId, "https", null, result, ref length) != 0) return null;
        var progId = result.ToString();
        foreach (var browser in browsers) {
            if (progId.Equals(browser.ProgId, StringComparison.OrdinalIgnoreCase) ||
                progId.StartsWith(browser.ProgId + "-", StringComparison.OrdinalIgnoreCase)) return browser.Id;
        }
        return null;
    }

    private readonly Button launch = CreateButton("启动组件");
    private readonly List<Label> folderLabels = new();
    private readonly Button navLinks = CreateButton("链接下载"), navWeChat = CreateButton("微信视频号");
    private Preferences prefs;
    private string? latest;
    private bool busy;
    private Process? component;
    private string? activeFolder;
    private readonly System.Windows.Forms.Timer serviceTimer = new() { Interval = 1000 };

    public MainWindow()
    {
        Text = "视频下载器"; Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi; BackColor = Surface; ForeColor = Ink;
        ClientSize = new Size(748, 507); MinimumSize = new Size(710, 542);
        StartPosition = FormStartPosition.CenterScreen;
        prefs = new Preferences(DefaultDownloads());
        if (File.Exists(SettingsPath)) {
            try {
                var loaded = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath));
                if (loaded != null && Path.IsPathFullyQualified(loaded.Folder)) prefs = loaded;
            } catch (Exception ex) { linkStatus.Text = "未能读取保存位置：" + ex.Message; }
        }
        Controls.Add(body); Controls.Add(rail); body.Controls.Add(wechat); body.Controls.Add(links);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PingCodeAI.png")!;
        using var logo = Image.FromStream(stream);
        var mark = new PictureBox { Image = new Bitmap(logo), SizeMode = PictureBoxSizeMode.Zoom, AccessibleName = "PingCode AI" };
        Put(rail, mark, 15, 29, 124, 31);
        Put(rail, navLinks, 12, 89, 132, 36); Put(rail, navWeChat, 12, 130, 132, 36);
        var credits = CreateButton("开源致谢");
        credits.BackColor = Rail; credits.ForeColor = Muted;
        Put(rail, credits, 12, rail.ClientSize.Height - 50, 132, 36);
        credits.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        credits.Click += (_, _) => { using var form = new CreditsForm(); form.ShowDialog(this); };
        navLinks.Click += (_, _) => SelectPage(false); navWeChat.Click += (_, _) => SelectPage(true);
        BuildLinks(); BuildWeChat(); UpdateFolder(); SelectPage(false);
        serviceTimer.Tick += (_, _) => {
            if (component == null || !component.HasExited) return;
            var exit = component.ExitCode;
            component.Dispose(); component = null; activeFolder = null; serviceTimer.Stop();
            launch.Enabled = true;
            serviceStatus.Text = exit == 0 ? "组件已退出。" : $"组件已退出（代码 {exit}）。请查看组件提示。";
        };
        FormClosing += (_, e) => {
            if (busy) { e.Cancel = true; MessageBox.Show(this, "文件还在下载或转换，请在完成后关闭窗口。"); }
        };
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    private static string DefaultDownloads()
    {
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var path) == 0) {
            try { return Marshal.PtrToStringUni(path)!; } finally { Marshal.FreeCoTaskMem(path); }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    private static Label CreateLabel(string text) => new() { Text = text, ForeColor = Muted, AutoEllipsis = true };
    private static Button CreateButton(string text)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, ForeColor = Ink, BackColor = Surface, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderSize = 0; return b;
    }

    private static void Put(Control parent, Control child, int x, int y, int w, int h, bool wide = false)
    {
        child.SetBounds(x, y, w, h); parent.Controls.Add(child);
        if (wide) child.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
    }

    private void Heading(Panel parent, string title, string description)
    {
        var heading = CreateLabel(title); heading.Font = new Font(Font.FontFamily, 22, FontStyle.Bold); heading.ForeColor = Ink;
        Put(parent, heading, 24, 19, 460, 47, true);
        Put(parent, CreateLabel(description), 26, 71, 485, 31, true);
    }

    private void FolderRow(Panel parent, int top)
    {
        var label = CreateLabel(""); folderLabels.Add(label);
        Put(parent, label, 26, top + 4, 403, 27, true);
        var change = CreateButton("更改…"); change.AccessibleName = "更改下载位置"; change.ForeColor = Orange;
        Put(parent, change, 437, top, 74, 29); change.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        change.Click += (_, _) => {
            using var picker = new FolderBrowserDialog { Description = "选择下载位置", UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(prefs.Folder) ? prefs.Folder : DefaultDownloads(), ShowNewFolderButton = true };
            if (picker.ShowDialog(this) == DialogResult.OK && Save(prefs with { Folder = picker.SelectedPath })) UpdateFolder();
        };
    }

    private bool Save(Preferences next)
    {
        var staging = Path.Combine(UserDir, Guid.NewGuid() + ".tmp");
        try {
            Directory.CreateDirectory(UserDir); File.WriteAllText(staging, JsonSerializer.Serialize(next));
            File.Move(staging, SettingsPath, true); prefs = next; return true;
        } catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法保存设置"); return false; }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }

    private void UpdateFolder()
    {
        foreach (var label in folderLabels) label.Text = "保存到   " + prefs.Folder;
        if (activeFolder != null) serviceStatus.Text = "本次服务保存到 " + activeFolder + "。新位置在下次启动时生效。";
    }

    private void SelectPage(bool showWeChat)
    {
        wechat.Visible = showWeChat; links.Visible = !showWeChat;
        navLinks.BackColor = showWeChat ? Rail : Selected; navLinks.ForeColor = showWeChat ? Muted : Orange;
        navWeChat.BackColor = showWeChat ? Selected : Rail; navWeChat.ForeColor = showWeChat ? Orange : Muted;
        AcceptButton = showWeChat ? null : go;
        if (!showWeChat) source.Focus();
    }

    private void BuildLinks()
    {
        Heading(links, "链接下载", "粘贴作品链接或分享文字，保存为 MP4。");
        Put(links, CreateLabel("视频链接"), 26, 109, 200, 24);
        Put(links, source, 26, 138, 485, 33, true); FolderRow(links, 184);
        Put(links, CreateLabel("画质"), 26, 228, 84, 26);
        Put(links, quality, 114, 224, 397, 31, true);
        quality.Items.Add(new QualityChoice("最高可用", DownloadQuality.Highest));
        quality.Items.Add(new QualityChoice("1080p", DownloadQuality.P1080));
        quality.Items.Add(new QualityChoice("720p", DownloadQuality.P720));
        quality.SelectedIndex = 0;
        Put(links, CreateLabel("登录方式"), 26, 265, 84, 26);
        Put(links, login, 114, 261, 397, 31, true);
        login.Items.Add(automatic);
        login.Items.Add(new LoginChoice("无需登录"));
        var defaultId = DefaultBrowser();
        foreach (var browser in browsers) {
            var label = browser.Id == defaultId ? browser.Name + "（系统默认）" : browser.Name;
            login.Items.Add(new LoginChoice(label, browser.Id));
        }
        login.Items.Add(new LoginChoice("选择本站 cookies.txt…", FromFile: true));
        login.SelectedIndex = 0;
        Put(links, go, 26, 310, 485, 36, true);
        go.BackColor = Orange; go.ForeColor = Rail; go.Enabled = false;
        source.TextChanged += (_, _) => go.Enabled = !busy && !string.IsNullOrWhiteSpace(source.Text);
        go.Click += async (_, _) => await Download();
        var platforms = CreateButton("查看支持平台"); platforms.ForeColor = Orange;
        Put(links, CreateLabel("由 yt-dlp 解析"), 26, 365, 111, 28);
        Put(links, platforms, 136, 360, 115, 30);
        platforms.Click += (_, _) => { using var form = new PlatformsForm(); form.ShowDialog(this); };
        Put(links, linkStatus, 26, 402, 485, 50, true);
        Put(links, reveal, 26, 458, 142, 30); reveal.Visible = false;
        reveal.Click += (_, _) => {
            if (latest == null) return;
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            start.Arguments = "/select,\"" + latest + "\""; Process.Start(start);
        };
    }

    private void CheckFolder()
    {
        if (prefs.Folder == DefaultDownloads()) Directory.CreateDirectory(prefs.Folder);
        if (!Directory.Exists(prefs.Folder)) throw new DirectoryNotFoundException("保存位置不可用，请点击「更改…」。");
    }

    private async Task Download()
    {
        if (busy) return;
        var choice = (LoginChoice)login.SelectedItem!;
        var selectedQuality = ((QualityChoice)quality.SelectedItem!).Value;
        string? cookieFile = null;
        if (choice.FromFile) {
            using var picker = new OpenFileDialog { Title = "选择自己为此网站导出的 Netscape 格式 cookies.txt",
                Filter = "Cookie 文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*", RestoreDirectory = true };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            cookieFile = picker.FileName;
        }
        bool chooseLogin = false;
        busy = true; go.Enabled = source.Enabled = login.Enabled = quality.Enabled = false; reveal.Visible = false;
        try {
            CheckFolder(); linkStatus.Text = "正在下载并检查播放格式…";
            latest = choice == automatic
                ? await DownloadEngine.DownloadAutomatic(source.Text, prefs.Folder, CancellationToken.None,
                    DefaultBrowser, id => linkStatus.Text = $"网站要求登录，正在使用 {browsers.First(b => b.Id == id).Name} 重试…",
                    quality: selectedQuality)
                : await DownloadEngine.Download(source.Text, prefs.Folder, CancellationToken.None, choice.Browser, cookieFile,
                    quality: selectedQuality);
            linkStatus.Text = "已保存：" + Path.GetFileName(latest); reveal.Visible = true;
        } catch (LoginRequiredException ex) {
            linkStatus.Text = ex.Message;
            chooseLogin = true;
        } catch (Exception ex) { linkStatus.Text = ex.Message; }
        finally {
            busy = false; source.Enabled = login.Enabled = quality.Enabled = true; go.Enabled = !string.IsNullOrWhiteSpace(source.Text);
            if (chooseLogin && links.Visible) { login.Focus(); login.DroppedDown = true; }
        }
    }

    private void BuildWeChat()
    {
        Heading(wechat, "微信视频号", "使用 Windows 微信下载组件，启动后从电脑版微信打开「视频号」。");
        FolderRow(wechat, 111);
        Put(wechat, launch, 26, 164, 155, 36); launch.BackColor = Orange; launch.ForeColor = Rail;
        Put(wechat, CreateLabel("点击启动后，组件会单独打开窗口并使用系统代理。首次可能需要确认管理员或证书授权。用完请在组件窗口按 Ctrl+C 停止服务。"), 26, 224, 485, 89, true);
        Put(wechat, serviceStatus, 26, 323, 485, 68, true);
        launch.Click += (_, _) => {
            try {
                CheckFolder();
                var exe = Path.Combine(AppContext.BaseDirectory, "tools", "wechat", "wx_video_download.exe");
                if (!File.Exists(exe)) throw new FileNotFoundException("随包微信组件缺失，请重新完整解压便携包。");
                var work = Directory.CreateDirectory(Path.Combine(UserDir, "WeChat")).FullName;
                var config = Path.Combine(work, "config.json");
                File.WriteAllText(config, JsonSerializer.Serialize(new { workdir = work, download = new { dir = prefs.Folder },
                    filehelper = new { enabled = false } }));
                var start = new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = work };
                start.ArgumentList.Add("--config"); start.ArgumentList.Add(config);
                component = Process.Start(start) ?? throw new IOException("无法启动微信组件。");
                activeFolder = prefs.Folder; launch.Enabled = false; serviceTimer.Start();
                serviceStatus.Text = "组件窗口已打开。请在该窗口确认服务状态。";
            } catch (Exception ex) { serviceStatus.Text = ex.Message; }
        };
    }
}
