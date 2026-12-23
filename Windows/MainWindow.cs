using static PingCodeDownloader.Language;
using System.Text;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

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

internal sealed record Preferences(string Folder, string? Appearance = null, string? UiLanguage = null, string? InterfaceTheme = null);

internal sealed record AppearancePalette(bool Dark)
{
    public Color Surface => Shade(0xFAF8F7, 0x181818);
    public Color Paper => Shade(0xFFFFFF, 0x222220);
    public Color Ink => Shade(0x242C39, 0xF2F2F2);
    public Color Border => Shade(0xE7DFDA, 0x3D3C38);
    public Color Selected => Shade(0xF3E9E5, 0x302622);
    public Color Accent => Shade(0xB4482E, 0xFF9A72);
    private Color Shade(int light, int dark) => Color.FromArgb((Dark ? dark : light) | unchecked((int)0xFF000000));
}

internal sealed partial class MainWindow : Form
{
    private static readonly string UserDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PingCodeVideoDownloader");
    private static readonly string SettingsPath = Path.Combine(UserDir, "preferences.json");

    private sealed record LoginChoice(string Label, string? Browser = null, bool FromFile = false);
    private static readonly LoginChoice Automatic = new("自动");
    private LoginChoice loginChoice = Automatic;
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

    private AppearancePalette theme = new(false);
    private Preferences prefs = new(DefaultDownloads());
    private BasicPane? basic;
    private string link = "";
    private int qualityIndex;
    private string? latest;
    private bool busy;

    public MainWindow()
    {
        SuspendLayout();
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(920, 620);
        StartPosition = FormStartPosition.CenterScreen;
        if (File.Exists(SettingsPath)) {
            try {
                var saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath));
                if (saved != null && Path.IsPathFullyQualified(saved.Folder)) prefs = saved;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
                Shown += (_, _) => MessageBox.Show(this, T("未能读取保存位置：") + ex.Message);
            }
        }
        ApplyPreferences();
        PrepareInterface();
        FormClosing += (_, e) => {
            if (busy) { e.Cancel = true; MessageBox.Show(this, T("文件还在下载或转换，请在完成后关闭窗口。")); }
        };
        ResumeLayout(true);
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

    private bool UsesDarkAppearance() => prefs.Appearance switch {
        "dark" => true,
        "light" => false,
        _ => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) is 0
    };

    private void ApplyPreferences()
    {
        if (prefs.UiLanguage is "en" or "zh") Language.Current = prefs.UiLanguage;
        Text = T("视频下载器");
        theme = new(UsesDarkAppearance());
        BackColor = theme.Surface;
        ForeColor = theme.Ink;
        UpdateTitleBar();
        basic?.Apply();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        const int settingChanged = 0x001A;
        if (m.Msg == settingChanged && prefs is { Appearance: null } && UsesDarkAppearance() != theme.Dark) {
            ApplyPreferences();
            SyncPreferences();
        }
    }

    private bool Save(Preferences next)
    {
        var staging = Path.Combine(UserDir, Guid.NewGuid() + ".tmp");
        try {
            Directory.CreateDirectory(UserDir); File.WriteAllText(staging, JsonSerializer.Serialize(next));
            File.Move(staging, SettingsPath, true); prefs = next; return true;
        } catch (Exception ex) { MessageBox.Show(this, ex.Message, T("无法保存设置")); return false; }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }

    private void ShowPlatforms()
    {
        using var form = new PlatformsForm(theme);
        form.ShowDialog(this);
    }

    private void ClearDownloadStatus()
    {
        latest = null;
        basic?.Status("");
    }

    private void RevealFile()
    {
        if (latest == null) return;
        try {
            if (!File.Exists(latest)) throw new FileNotFoundException();
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            start.Arguments = "/select,\"" + latest + "\"";
            Process.Start(start);
        } catch (Exception ex) when (ex is FileNotFoundException or System.ComponentModel.Win32Exception) {
            string error = ex is FileNotFoundException ? T("找不到下载文件，文件可能已移动。")
                : T("无法打开文件夹。") + "\n" + Path.GetDirectoryName(latest);
            basic?.Status(error, true);
            ToPage(new { type = "failure", text = error });
        }
    }

    private void ShowLogin()
    {
        var menu = new ContextMenuStrip { BackColor = theme.Paper, ForeColor = theme.Ink,
            Renderer = new ToolStripProfessionalRenderer(new LoginMenuColors(theme)) };
        void Add(LoginChoice choice, string? label = null, bool isDefault = false) {
            var item = new ToolStripMenuItem(T(label ?? choice.Label) + (isDefault ? T("（系统默认）") : ""))
                { Checked = loginChoice == choice };
            item.Click += (_, _) => {
                loginChoice = choice;
                basic?.Apply();
                SyncPreferences();
            };
            menu.Items.Add(item);
        }
        Add(Automatic, "自动（按需使用默认浏览器）");
        Add(new LoginChoice("无需登录"));
        menu.Items.Add(new ToolStripSeparator());
        var id = DefaultBrowser();
        foreach (var b in browsers) Add(new LoginChoice(b.Name, b.Id), isDefault: b.Id == id);
        menu.Items.Add(new ToolStripSeparator());
        Add(new LoginChoice("Cookie 文件", FromFile: true), "选择本站 cookies.txt…");
        menu.Closed += (_, _) => {
            if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(menu.Dispose));
            else menu.Dispose();
        };
        if (basic != null) menu.Show(basic.Login, 0, basic.Login.Height);
        else menu.Show(Cursor.Position);
    }

    private sealed class LoginMenuColors(AppearancePalette palette) : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => palette.Paper;
        public override Color MenuItemSelected => palette.Selected;
        public override Color MenuItemBorder => palette.Border;
        public override Color MenuBorder => palette.Border;
        public override Color ImageMarginGradientBegin => palette.Paper;
        public override Color ImageMarginGradientMiddle => palette.Paper;
        public override Color ImageMarginGradientEnd => palette.Paper;
        public override Color SeparatorDark => palette.Border;
        public override Color SeparatorLight => palette.Paper;
    }

    private void CheckFolder()
    {
        if (prefs.Folder == DefaultDownloads()) Directory.CreateDirectory(prefs.Folder);
        if (!Directory.Exists(prefs.Folder)) throw new DirectoryNotFoundException(T("保存位置不可用，请点击「更改…」。"));
    }

    private async Task Download()
    {
        if (busy || string.IsNullOrWhiteSpace(link)) return;
        var choice = loginChoice;
        var quality = qualityIndex switch { 1 => DownloadQuality.P1080, 2 => DownloadQuality.P720, _ => DownloadQuality.Highest };
        string? cookieFile = null;
        if (choice.FromFile) {
            using var picker = new OpenFileDialog { Title = T("选择自己为此网站导出的 Netscape 格式 cookies.txt"),
                Filter = T("Cookie 文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*"), RestoreDirectory = true };
            if (picker.ShowDialog(this) != DialogResult.OK) { ToPage(new { type = "cancelled" }); return; }
            cookieFile = picker.FileName;
        }
        ClearDownloadStatus();
        busy = true;
        BeginTransfer();
        var token = lifetime?.Token ?? CancellationToken.None;
        basic?.SetBusy();
        bool chooseLogin = false;
        try {
            CheckFolder();
            latest = choice == Automatic
                ? await DownloadEngine.DownloadAutomatic(link, prefs.Folder, token, DefaultBrowser, id => {
                    transfer?.Report("auth");
                    basic?.Status(T("正在使用 {0} 的登录状态重试…", browsers.First(b => b.Id == id).Name));
                }, quality, transfer)
                : await DownloadEngine.Download(link, prefs.Folder, token, choice.Browser, cookieFile, quality, transfer);
            basic?.Status(T("下载完成") + "\n" + Path.GetFileName(latest));
            if (pageReady) {
                var output = new FileInfo(latest);
                ToPage(new { type = "done", file = output.Name, gif = output.Extension == ".gif",
                             bytes = output.Length, thumbnail = transfer?.Thumbnail });
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            ClearDownloadStatus();
            ToPage(new { type = "cancelled" });
        } catch (Exception ex) {
            chooseLogin = ex is LoginRequiredException;
            basic?.Status(ex.Message, true);
            ToPage(new { type = "failure", text = ex.Message, login = chooseLogin, transfer = true,
                         folder = ex is DirectoryNotFoundException or UnauthorizedAccessException });
        } finally {
            EndTransfer();
            busy = false;
            basic?.SetBusy();
            if (chooseLogin && basic != null) ShowLogin();
        }
    }

    // WinForms fallback. Build it only when the WebView2 runtime is missing or exits.
    private sealed class BasicPane : TableLayoutPanel
    {
        private readonly MainWindow host;
        private readonly TextBox source = new();
        private readonly Label title = new(), note = new(), qualityLabel = new(), status = new() { AutoEllipsis = true };
        private readonly Button language = new(), scheme = new(), paste = new(), folder = new(), go = new(), sites = new(), reveal = new();
        private readonly ComboBox quality = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ProgressBar progress = new() { Style = ProgressBarStyle.Marquee };
        private readonly ToolTip hints = new();
        private readonly PictureBox logo = new() { SizeMode = PictureBoxSizeMode.Zoom, AccessibleName = "PiCode.ai" };
        public readonly Button Login = new();

        public BasicPane(MainWindow owner)
        {
            host = owner;
            Dock = DockStyle.Fill;
            Font = new Font("Microsoft YaHei UI", 10);
            Padding = new Padding(owner.LogicalToDeviceUnits(22));
            RowCount = 8;
            ColumnCount = 4;
            foreach (var width in new[] { 18, 37, 23, 22 }) ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
            foreach (var height in new[] { 14, 12, 10, 12, 12, 12, 16, 12 }) RowStyles.Add(new RowStyle(SizeType.Percent, height));
            void Place(Control c, int x, int y, int span = 1) {
                c.Dock = DockStyle.Fill;
                if (c is Label label) label.TextAlign = ContentAlignment.MiddleLeft;
                Controls.Add(c, x, y);
                SetColumnSpan(c, span);
            }
            Place(logo, 0, 0); Place(language, 2, 0); Place(scheme, 3, 0);
            Place(title, 0, 1, 4); Place(note, 0, 2, 4);
            Place(source, 0, 3, 3); Place(paste, 3, 3);
            Place(folder, 0, 4, 4);
            Place(qualityLabel, 0, 5); Place(quality, 1, 5); Place(progress, 2, 5); Place(go, 3, 5);
            Place(status, 0, 6, 3); Place(reveal, 3, 6);
            Place(sites, 0, 7, 2); Place(Login, 2, 7, 2);
            title.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
            folder.AutoEllipsis = true;
            folder.UseMnemonic = status.UseMnemonic = false;
            source.Text = owner.link;
            quality.Items.AddRange(new[] { T("最高可用"), "1080p", "720p" });
            quality.SelectedIndex = owner.qualityIndex;
            source.TextChanged += (_, _) => { host.link = source.Text; host.ClearDownloadStatus(); SetBusy(); };
            quality.SelectionChangeCommitted += (_, _) => { host.qualityIndex = quality.SelectedIndex; if (host.latest == null) Status(""); };
            language.Click += (_, _) => host.SaveInterfacePreference("lang", Language.Current == "en" ? "zh" : "en");
            scheme.Click += (_, _) => host.SaveInterfacePreference("scheme", host.theme.Dark ? "light" : "dark");
            folder.Click += (_, _) => host.ChooseDirectory();
            paste.Click += (_, _) => {
                try {
                    var text = Clipboard.GetText();
                    if (string.IsNullOrWhiteSpace(text)) Status(T("剪贴板里没有文字。请先复制视频链接。"), true);
                    else { source.Text = text.ReplaceLineEndings(" "); source.Focus(); source.SelectAll(); }
                } catch (ExternalException) { Status(T("暂时无法读取剪贴板。请再试一次。"), true); }
            };
            Login.Click += (_, _) => host.ShowLogin();
            sites.Click += (_, _) => host.ShowPlatforms();
            go.Click += async (_, _) => await host.Download();
            reveal.Click += (_, _) => host.RevealFile();
            Disposed += (_, _) => { hints.Dispose(); logo.Image?.Dispose(); };
            Apply();
            Status(host.latest != null ? T("下载完成") + "\n" + Path.GetFileName(host.latest)
                : T("当前使用基础界面。安装或更新 Microsoft Edge WebView2 Runtime 后重启即可使用新主题。"));
        }

        public void ActivateEntry() { host.AcceptButton = go; source.Focus(); }

        public void SetBusy()
        {
            source.Enabled = folder.Enabled = quality.Enabled = paste.Enabled = Login.Enabled = language.Enabled = !host.busy;
            progress.Visible = host.busy;
            go.Enabled = !host.busy && !string.IsNullOrWhiteSpace(host.link);
            go.Text = T(host.busy ? "正在下载…" : "开始下载");
        }

        public void Status(string text, bool error = false)
        {
            status.Text = text;
            hints.SetToolTip(status, text);
            status.ForeColor = error ? host.theme.Accent : host.theme.Ink;
            reveal.Visible = host.latest != null;
        }

        public void Apply()
        {
            var palette = host.theme;
            foreach (Control c in Controls) {
                c.BackColor = c is Label or PictureBox ? palette.Surface : palette.Paper;
                c.ForeColor = palette.Ink;
            }
            if (logo.Tag is not bool dark || dark != palette.Dark) {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(palette.Dark ? "PiCode-light.png" : "PiCode-dark.png")!;
                using var image = Image.FromStream(stream);
                logo.Image?.Dispose();
                logo.Image = new Bitmap(image);
                logo.Tag = palette.Dark;
            }
            title.Text = T("下载视频");
            note.Text = T("视频保存为 MP4，X 动图自动存为 5 MB 以内的 GIF。");
            language.Text = Language.Current == "en" ? "中文" : "English";
            scheme.Text = T(palette.Dark ? "切换为浅色主题" : "切换为深色主题");
            source.PlaceholderText = T("粘贴作品链接或分享文字");
            source.AccessibleName = T("视频链接");
            paste.Text = T("粘贴");
            hints.SetToolTip(paste, T("从剪贴板粘贴视频链接"));
            hints.SetToolTip(language, T("语言"));
            folder.Text = T("保存到") + "  " + host.prefs.Folder + "    " + T("更改…");
            hints.SetToolTip(folder, host.prefs.Folder);
            qualityLabel.Text = quality.AccessibleName = T("画质");
            quality.Items[0] = T("最高可用");
            progress.AccessibleName = T("下载进度");
            reveal.Text = T("显示文件");
            reveal.AccessibleName = T("在文件夹中显示下载文件");
            sites.Text = T("支持平台");
            Login.Text = T("登录 · ") + T(host.loginChoice.Label);
            Login.AccessibleName = T("登录方式：") + T(host.loginChoice.Label);
            hints.SetToolTip(Login, T("选择下载时使用的登录方式"));
            SetBusy();
        }
    }

#if CHANNELS
    // Optional service stays hidden. No timer or process is created on startup.
    private void BuildWeChat()
    {
        var pane = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown };
        var status = new Label { AutoSize = true, Text = "未启动" };
        var launch = new Button { AutoSize = true, Text = "启动组件" };
        var directory = new Button { AutoSize = true, Text = prefs.Folder };
        string? active = null;
        directory.Click += (_, _) => {
            ChooseDirectory();
            directory.Text = prefs.Folder;
            if (active != null) status.Text = active == prefs.Folder ? "组件正在运行。" : $"组件正保存到 {active}。重启组件后会使用新位置。";
        };
        launch.Click += async (_, _) => {
            try {
                CheckFolder();
                var exe = Path.Combine(DownloadEngine.ToolsDirectory, "wechat", "wx_video_download.exe");
                if (!File.Exists(exe)) throw new FileNotFoundException("随包微信组件缺失，请重新完整解压便携包。");
                var work = Directory.CreateDirectory(Path.Combine(UserDir, "WeChat")).FullName;
                var config = Path.Combine(work, "config.json");
                File.WriteAllText(config, JsonSerializer.Serialize(new { workdir = work, download = new { dir = prefs.Folder },
                    filehelper = new { enabled = false } }));
                var start = new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = work };
                start.ArgumentList.Add("--config"); start.ArgumentList.Add(config);
                using var component = Process.Start(start) ?? throw new IOException("无法启动微信组件。");
                active = prefs.Folder;
                launch.Enabled = false;
                status.Text = "组件窗口已打开。请在该窗口确认服务状态。";
                await component.WaitForExitAsync();
                status.Text = component.ExitCode == 0 ? "组件已退出。" : $"组件已退出（代码 {component.ExitCode}）。请查看组件提示。";
            } catch (Exception ex) { status.Text = ex.Message; }
            finally { active = null; launch.Enabled = true; }
        };
        pane.Controls.AddRange(new Control[] { new Label { Text = "微信视频号", AutoSize = true }, directory, launch, status,
            new Label { AutoSize = true, Text = "启动组件后，在电脑版微信打开「视频号」。首次可能需要管理员或证书授权。用完后，在组件窗口按 Ctrl+C 停止服务。" } });
        Controls.Add(pane);
    }
#endif
}
