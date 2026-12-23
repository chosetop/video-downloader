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
    public Color Field => Shade(0xFFFFFF, 0x191919);
    public Color Ink => Shade(0x242C39, 0xF2F2F2);
    public Color Muted => Shade(0x645B57, 0xC3C0BD);
    public Color Border => Shade(0xE7DFDA, 0x3D3C38);
    public Color Selected => Shade(0xF3E9E5, 0x302622);
    public Color Accent => Shade(0xB4482E, 0xFF9A72);
    public Color Primary => Shade(0xB4482E, 0xF75614);
    public Color OnPrimary => Shade(0xFFFFFF, 0x1C100B);
    public Color Success => Shade(0x216553, 0x9BDBBC);
    public Color SuccessBackground => Shade(0xEAF5EF, 0x203329);
    public Color ErrorBackground => Shade(0xF7F0EC, 0x2B211D);

    private Color Shade(int light, int dark) => Color.FromArgb((Dark ? dark : light) | unchecked((int)0xFF000000));
}

internal sealed partial class MainWindow : Form
{
    private static readonly string UserDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PingCodeVideoDownloader");
    private static readonly string SettingsPath = Path.Combine(UserDir, "preferences.json");

    private readonly Panel headerLine = new() { Height = 1, Dock = DockStyle.Top };
    private readonly PictureBox mark = new() { Size = new Size(110, 33), Anchor = AnchorStyles.Left,
        SizeMode = PictureBoxSizeMode.Zoom, AccessibleName = "PiCode.ai" };
    private readonly Button appearance = CreateButton("");
    private readonly List<Action<AppearancePalette>> themeStyles = new();
    private AppearancePalette theme = new(false);
    private enum DownloadStatus { Notice, Success, Error }
    private DownloadStatus statusStyle;
    private readonly Panel body = new() { Dock = DockStyle.Fill };
    private readonly Panel links = new() { Dock = DockStyle.Fill, AutoScroll = true },
        wechat = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly TextBox source = new() { PlaceholderText = "粘贴作品链接或分享文字", BorderStyle = BorderStyle.FixedSingle,
        AccessibleName = "视频链接" };
    private readonly Label linkStatus = new() { AutoSize = true }, serviceStatus = new() { Text = "未启动", AutoSize = true };
    private readonly Button go = CreateButton("开始下载"), paste = CreateButton("粘贴"),
        reveal = CreateButton("显示文件");
    private readonly ProgressBar progress = new() { Style = ProgressBarStyle.Marquee, Width = 84, Height = 5,
        Visible = false, AccessibleName = "下载进度" };
    private readonly TableLayoutPanel result = Inline();
    private readonly ComboBox quality = new() { DropDownStyle = ComboBoxStyle.DropDownList,
        AccessibleName = "画质", FlatStyle = FlatStyle.Flat };
    private sealed record QualityChoice(string Label, DownloadQuality Value)
    {
        public override string ToString() => Label;
    }

    private readonly Button login = CreateButton("登录 · 自动");
    private readonly ContextMenuStrip loginMenu = new();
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

    private readonly Button launch = CreateButton("启动组件");
    private readonly ToolTip hints = new();
    private readonly List<Label> folderLabels = new();
    private readonly Button language = CreateButton("");
    private readonly List<Action> languageBindings = new();
    private Preferences prefs;
    private string? latest;
    private bool busy;
    private Process? component;
    private string? activeFolder;
    private readonly System.Windows.Forms.Timer serviceTimer = new() { Interval = 1000 };

    public MainWindow()
    {
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(920, 620); MinimumSize = new Size(750, 535);
        StartPosition = FormStartPosition.CenterScreen;
        prefs = new Preferences(DefaultDownloads());
        if (File.Exists(SettingsPath)) {
            try {
                var loaded = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath));
                if (loaded != null && Path.IsPathFullyQualified(loaded.Folder)) prefs = loaded;
            } catch (Exception ex) { linkStatus.Text = T("未能读取保存位置：") + ex.Message; }
        }
        theme = new AppearancePalette(UsesDarkAppearance());
        Controls.Add(body);
        if (prefs.UiLanguage is "en" or "zh") Language.Current = prefs.UiLanguage;
        body.Controls.Add(links);
        Controls.Add(headerLine);
        BuildHeader();
        BuildLinks(); UpdateFolder(); AcceptButton = go; ActiveControl = source;
        OnTheme(p => {
            BackColor = p.Surface;
            ForeColor = p.Ink;
            headerLine.BackColor = p.Border;
            source.BackColor = quality.BackColor = p.Field;
            source.ForeColor = quality.ForeColor = p.Ink;
        });
        ApplyLanguage();
        PrepareInterface();
        serviceTimer.Tick += (_, _) => {
            if (component == null || !component.HasExited) return;
            var exit = component.ExitCode;
            component.Dispose(); component = null; activeFolder = null; serviceTimer.Stop();
            launch.Enabled = true;
            serviceStatus.Text = exit == 0 ? "组件已退出。" : $"组件已退出（代码 {exit}）。请查看组件提示。";
        };
        FormClosing += (_, e) => {
            if (busy) { e.Cancel = true; MessageBox.Show(this, T("文件还在下载或转换，请在完成后关闭窗口。")); }
        };
        FormClosed += (_, _) => { hints.Dispose(); loginMenu.Dispose(); serviceTimer.Dispose(); mark.Image?.Dispose(); };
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

    private void OnTheme(Action<AppearancePalette> style)
    {
        themeStyles.Add(style);
        style(theme);
    }

    private void UpdateAppearance()
    {
        theme = new(UsesDarkAppearance());
        foreach (var style in themeStyles) style(theme);
        StyleResult();
        string label = theme.Dark ? T("切换为浅色主题") : T("切换为深色主题");
        appearance.Text = theme.Dark ? "☼" : "☾";
        appearance.AccessibleName = label;
        hints.SetToolTip(appearance, label);

        var file = theme.Dark ? "PiCode-light.png" : "PiCode-dark.png";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(file)!;
        using var logo = Image.FromStream(stream);
        var previous = mark.Image;
        mark.Image = new Bitmap(logo);
        previous?.Dispose();
        UpdateTitleBar();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateTitleBar();
    }

    private void UpdateTitleBar()
    {
        if (!IsHandleCreated) return;
        const int useImmersiveDarkMode = 20;
        int dark = theme.Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, useImmersiveDarkMode, ref dark, sizeof(int));
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        const int captionColor = 35, textColor = 36;
        int background = ColorTranslator.ToWin32(theme.Surface), text = ColorTranslator.ToWin32(theme.Ink);
        DwmSetWindowAttribute(Handle, captionColor, ref background, sizeof(int));
        DwmSetWindowAttribute(Handle, textColor, ref text, sizeof(int));
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        const int settingChanged = 0x001A;
        if (m.Msg == settingChanged && prefs is { Appearance: null } && UsesDarkAppearance() != theme.Dark)
        {
            UpdateAppearance();
            SyncPreferences();
        }
    }

    private void BuildHeader()
    {
        var header = new TableLayoutPanel { Dock = DockStyle.Top, Height = 56, ColumnCount = 3, RowCount = 1,
            Padding = new Padding(24, 0, 24, 0) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Controls.Add(header);
        header.Controls.Add(mark, 0, 0);
        language.Anchor = AnchorStyles.Right;
        language.Margin = new Padding(0, 0, 12, 0);
        StyleButton(language);
        language.Click += (_, _) => {
            var next = Language.Current == "en" ? "zh" : "en";
            if (!Save(prefs with { UiLanguage = next })) return;
            Language.Current = next;
            ApplyLanguage();
            if (latest != null) ShowDownloadStatus(T("下载完成") + "\n" + Path.GetFileName(latest), DownloadStatus.Success);
            else ClearDownloadError();
        };
        header.Controls.Add(language, 1, 0);

        appearance.Anchor = AnchorStyles.Right;
        appearance.AutoSize = false;
        appearance.Padding = Padding.Empty;
        appearance.Size = new Size(34, 34);
        appearance.Font = new Font("Segoe UI Symbol", 12);
        appearance.Click += (_, _) => {
            if (Save(prefs with { Appearance = theme.Dark ? "light" : "dark" })) UpdateAppearance();
        };
        header.Controls.Add(appearance, 2, 0);
        OnTheme(p => {
            header.BackColor = p.Surface;
            appearance.BackColor = p.Selected;
            appearance.ForeColor = p.Accent;
            appearance.FlatAppearance.MouseOverBackColor = p.Border;
        });
    }

    private Label CreateLabel(string text, bool emphasized = false)
    {
        var label = new Label { AutoSize = true };
        languageBindings.Add(() => label.Text = T(text));
        OnTheme(p => label.ForeColor = emphasized ? p.Ink : p.Muted);
        return label;
    }

    private static Button CreateButton(string text)
    {
        var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, AutoSize = true,
            MinimumSize = new Size(0, 32), Padding = new Padding(9, 0, 9, 0),
            Margin = Padding.Empty, Cursor = Cursors.Hand };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private void StyleButton(Button button, bool primary = false, bool link = false)
    {
        void Apply(AppearancePalette p) {
            button.BackColor = primary ? button.Enabled ? p.Primary : p.Selected : p.Paper;
            button.ForeColor = primary ? button.Enabled ? p.OnPrimary : p.Muted : link ? p.Accent : p.Ink;
            button.FlatAppearance.BorderSize = primary || link ? 0 : 1;
            button.FlatAppearance.BorderColor = p.Border;
            button.FlatAppearance.MouseOverBackColor = primary ? p.Primary : p.Selected;
            button.FlatAppearance.MouseDownBackColor = primary ? p.Primary : p.Border;
        }
        if (primary) {
            button.MinimumSize = new Size(110, 37);
            button.EnabledChanged += (_, _) => Apply(theme);
        }
        OnTheme(Apply);
    }

    private TableLayoutPanel Stack(Padding padding, bool card = false)
    {
        var table = Inline();
        OnTheme(p => table.BackColor = card ? p.Paper : p.Surface);
        table.Padding = padding;
        table.RowCount = 0;
        table.ColumnCount = 1;
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    private Panel Divider()
    {
        var panel = new Panel { Height = 1, Dock = DockStyle.Top };
        OnTheme(p => panel.BackColor = p.Border);
        return panel;
    }

    private static TableLayoutPanel Inline() => new() { Dock = DockStyle.Top, Margin = Padding.Empty,
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, RowCount = 1 };

    private static void AddColumn(TableLayoutPanel row, Control child, bool stretch = false)
    {
        int column = row.ColumnCount++;
        row.ColumnStyles.Add(stretch ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(child, column, 0);
    }

    private static void AddRow(TableLayoutPanel table, Control child, int top = 0)
    {
        child.Margin = new Padding(0, top, 0, 0);
        int row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(child, 0, row);
    }

    private TableLayoutPanel Page(Panel host, string title, string subtitle)
    {
        var table = Stack(new Padding(28, 24, 28, 24));
        host.Controls.Add(table);
        var heading = CreateLabel(title, emphasized: true);
        heading.Font = new Font(Font.FontFamily, 22, FontStyle.Bold);
        AddRow(table, heading);
        AddRow(table, CreateLabel(subtitle), 4);
        return table;
    }

    private TableLayoutPanel FolderRow()
    {
        var row = Inline();
        var name = CreateLabel("保存到", emphasized: true);
        name.Anchor = AnchorStyles.Left;
        name.Margin = new Padding(0, 0, 10, 0);
        var path = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
            Dock = DockStyle.Fill, MinimumSize = new Size(0, 32), Margin = new Padding(0, 0, 8, 0) };
        OnTheme(p => path.ForeColor = p.Muted);
        folderLabels.Add(path);
        var change = CreateButton("更改…");
        StyleButton(change);
        languageBindings.Add(() => {
            change.Text = T("更改…");
            change.AccessibleName = T("更改下载位置");
        });
        change.Click += (_, _) => ChooseDirectory();
        AddColumn(row, name);
        AddColumn(row, path, stretch: true);
        AddColumn(row, change);
        return row;
    }

    private static void WrapToPage(Panel host, Label label, int inset)
    {
        void UpdateWidth() => label.MaximumSize = new Size(
            Math.Max(140, host.ClientSize.Width - inset - SystemInformation.VerticalScrollBarWidth), 0);
        host.SizeChanged += (_, _) => UpdateWidth();
        UpdateWidth();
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

    private void UpdateFolder()
    {
        foreach (var label in folderLabels) {
            label.Text = prefs.Folder;
            hints.SetToolTip(label, prefs.Folder);
        }
        if (activeFolder != null)
            serviceStatus.Text = string.Equals(activeFolder, prefs.Folder, StringComparison.OrdinalIgnoreCase)
                ? "组件正在运行。请从电脑版微信打开「视频号」。"
                : "组件正保存到 " + activeFolder + "。重启组件后会使用新位置。";
    }

    private void ApplyLanguage()
    {
        SuspendLayout();
        Text = T("视频下载器");
        language.Text = Language.Current == "en" ? "中文" : "English";
        hints.SetToolTip(language, T("语言"));
        source.PlaceholderText = T("粘贴作品链接或分享文字");
        source.AccessibleName = T("视频链接");
        go.Text = T("开始下载");
        paste.Text = T("粘贴");
        reveal.Text = T("显示文件");
        progress.AccessibleName = T("下载进度");
        quality.AccessibleName = T("画质");
        hints.SetToolTip(paste, T("从剪贴板粘贴视频链接"));
        hints.SetToolTip(login, T("选择下载时使用的登录方式"));
        reveal.AccessibleName = T("在文件夹中显示下载文件");
        int index = quality.SelectedIndex;
        quality.Items[0] = new QualityChoice(T("最高可用"), DownloadQuality.Highest);
        quality.SelectedIndex = index;
        foreach (var apply in languageBindings) apply();
        UpdateLoginLabel();
        UpdateAppearance();
        ResumeLayout(true);
    }

    private void UpdateLoginLabel()
    {
        login.Text = T("登录 · ") + T(loginChoice.Label);
        login.AccessibleName = T("登录方式：") + T(loginChoice.Label);
    }

    private void BuildLinks()
    {
        var page = Page(links, "下载视频", "视频保存为 MP4，X 动图自动存为 5 MB 以内的 GIF。");
        var card = Stack(new Padding(18), card: true);
        AddRow(page, card, 18);
        var label = CreateLabel("视频链接", emphasized: true);
        StyleButton(paste);
        AddRow(card, label);

        var entry = Inline();
        source.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        source.Margin = new Padding(0, 0, 8, 0);
        AddColumn(entry, source, stretch: true);
        AddColumn(entry, paste);
        AddRow(card, entry, 6);
        paste.Click += (_, _) => PasteLink();
        source.TextChanged += (_, _) => {
            go.Enabled = !busy && !string.IsNullOrWhiteSpace(source.Text);
            ClearDownloadStatus();
        };

        AddRow(card, FolderRow(), 12);
        AddRow(card, Divider(), 9);

        var actions = Inline();
        var qualityLabel = CreateLabel("画质", emphasized: true);
        StyleButton(go, primary: true);
        qualityLabel.Anchor = AnchorStyles.Left;
        qualityLabel.Margin = new Padding(0, 0, 10, 0);
        quality.Anchor = AnchorStyles.Left;
        quality.Width = 148;
        quality.Margin = Padding.Empty;
        quality.Items.Add(new QualityChoice("最高可用", DownloadQuality.Highest));
        quality.Items.Add(new QualityChoice("1080p", DownloadQuality.P1080));
        quality.Items.Add(new QualityChoice("720p", DownloadQuality.P720));
        quality.SelectedIndex = 0;
        quality.SelectedIndexChanged += (_, _) => ClearDownloadError();
        progress.Anchor = AnchorStyles.Right;
        progress.Margin = new Padding(8, 0, 11, 0);
        AddColumn(actions, qualityLabel);
        AddColumn(actions, quality);
        AddColumn(actions, progress, stretch: true);
        AddColumn(actions, go);
        AddRow(card, actions, 12);
        go.Enabled = false;
        go.Click += async (_, _) => await Download();

        result.Padding = new Padding(10);
        result.Visible = false;
        linkStatus.Anchor = AnchorStyles.Left;
        linkStatus.Margin = Padding.Empty;
        reveal.Margin = new Padding(8, 0, 0, 0);
        AddColumn(result, linkStatus, stretch: true);
        AddColumn(result, reveal);
        WrapToPage(links, linkStatus, 218);
        AddRow(page, result, 12);
        reveal.Click += (_, _) => RevealFile();
        if (linkStatus.Text.Length != 0) ShowDownloadStatus(linkStatus.Text, DownloadStatus.Error);

        var utilities = Inline();
        var platforms = CreateButton("支持平台");
        languageBindings.Add(() => platforms.Text = T("支持平台"));
        StyleButton(platforms, link: true);
        platforms.Click += (_, _) => { using var form = new PlatformsForm(theme); form.ShowDialog(this); };
        login.Anchor = AnchorStyles.Right;
        StyleButton(login, link: true);
        AddColumn(utilities, platforms);
        AddColumn(utilities, login, stretch: true);
        AddRow(page, utilities, 10);
        BuildLoginMenu();
    }

    private void PasteLink()
    {
        try {
            var text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text)) {
                ShowDownloadStatus(T("剪贴板里没有文字。请先复制视频链接。"), DownloadStatus.Error);
            } else {
                source.Text = text.ReplaceLineEndings(" ");
                source.SelectionStart = source.TextLength;
                ClearDownloadStatus();
            }
        } catch (ExternalException) {
            ShowDownloadStatus(T("暂时无法读取剪贴板。请再试一次。"), DownloadStatus.Error);
        }
        source.Focus();
    }

    private void RevealFile()
    {
        if (latest == null) return;
        if (!File.Exists(latest)) {
            ShowDownloadStatus(T("找不到下载文件，文件可能已移动。"), DownloadStatus.Error);
            return;
        }
        try {
            var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            start.Arguments = "/select,\"" + latest + "\"";
            Process.Start(start);
        } catch (System.ComponentModel.Win32Exception) {
            ShowDownloadStatus(T("无法打开文件夹。") + "\n" + Path.GetDirectoryName(latest), DownloadStatus.Error);
        }
    }

    private void BuildLoginMenu()
    {
        void AddChoice(LoginChoice choice, string? menuLabel = null, bool isDefault = false) {
            var item = new ToolStripMenuItem { Checked = choice == Automatic };
            languageBindings.Add(() => item.Text = T(menuLabel ?? choice.Label) + (isDefault ? T("（系统默认）") : ""));
            item.Click += (_, _) => {
                loginChoice = choice;
                UpdateLoginLabel();
                SyncPreferences();
                foreach (var entry in loginMenu.Items.OfType<ToolStripMenuItem>())
                    entry.Checked = entry == item;
                ClearDownloadError();
            };
            loginMenu.Items.Add(item);
        }
        AddChoice(Automatic, "自动（按需使用默认浏览器）");
        AddChoice(new LoginChoice("无需登录"));
        loginMenu.Items.Add(new ToolStripSeparator());
        var defaultId = DefaultBrowser();
        foreach (var browser in browsers)
            AddChoice(new LoginChoice(browser.Name, browser.Id),
                isDefault: browser.Id == defaultId);
        loginMenu.Items.Add(new ToolStripSeparator());
        AddChoice(new LoginChoice("Cookie 文件", FromFile: true), "选择本站 cookies.txt…");
        login.Click += (_, _) => OpenLoginMenu();
        OnTheme(p => {
            loginMenu.BackColor = p.Paper;
            loginMenu.ForeColor = p.Ink;
            loginMenu.Renderer = new ToolStripProfessionalRenderer(new LoginMenuColors(p));
        });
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

    private void OpenLoginMenu() => loginMenu.Show(login, new Point(0, login.Height));

    private void ClearDownloadStatus()
    {
        latest = null;
        result.Visible = false;
        linkStatus.Text = "";
        reveal.Visible = false;
    }

    private void ClearDownloadError()
    {
        if (!busy && latest == null) ClearDownloadStatus();
    }

    private void ShowDownloadStatus(string message, DownloadStatus status)
    {
        linkStatus.Text = message;
        statusStyle = status;
        StyleResult();
        reveal.Visible = status == DownloadStatus.Success;
        result.Visible = true;
    }

    private void StyleResult()
    {
        (result.BackColor, linkStatus.ForeColor) = statusStyle switch {
            DownloadStatus.Success => (theme.SuccessBackground, theme.Success),
            DownloadStatus.Error => (theme.ErrorBackground, theme.Accent),
            _ => (theme.Paper, theme.Muted)
        };
        reveal.BackColor = result.BackColor;
        reveal.ForeColor = theme.Ink;
        reveal.FlatAppearance.MouseOverBackColor = theme.Selected;
    }

    private void CheckFolder()
    {
        if (prefs.Folder == DefaultDownloads()) Directory.CreateDirectory(prefs.Folder);
        if (!Directory.Exists(prefs.Folder)) throw new DirectoryNotFoundException(T("保存位置不可用，请点击「更改…」。"));
    }

    private async Task Download()
    {
        if (busy || string.IsNullOrWhiteSpace(source.Text)) return;
        var choice = loginChoice;
        var selectedQuality = ((QualityChoice)quality.SelectedItem!).Value;
        string? cookieFile = null;
        if (choice.FromFile) {
            using var picker = new OpenFileDialog { Title = T("选择自己为此网站导出的 Netscape 格式 cookies.txt"),
                Filter = T("Cookie 文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*"), RestoreDirectory = true };
            if (picker.ShowDialog(this) != DialogResult.OK) { ToPage(new { type = "cancelled" }); return; }
            cookieFile = picker.FileName;
        }
        bool chooseLogin = false;
        ClearDownloadStatus();
        busy = true;
        BeginTransfer();
        var token = lifetime?.Token ?? CancellationToken.None;
        language.Enabled = go.Enabled = source.Enabled = paste.Enabled = login.Enabled = quality.Enabled = false;
        go.Text = T("正在下载…");
        progress.Visible = true;
        try {
            CheckFolder();
            latest = choice == Automatic
                ? await DownloadEngine.DownloadAutomatic(source.Text, prefs.Folder, token,
                    DefaultBrowser, id => {
                        transfer?.Report("auth");
                        ShowDownloadStatus(T("正在使用 {0} 的登录状态重试…", browsers.First(b => b.Id == id).Name), DownloadStatus.Notice);
                    }, quality: selectedQuality, transfer: transfer)
                : await DownloadEngine.Download(source.Text, prefs.Folder, token, choice.Browser, cookieFile,
                    quality: selectedQuality, transfer: transfer);
            ShowDownloadStatus(T("下载完成") + "\n" + Path.GetFileName(latest), DownloadStatus.Success);
            if (pageReady) {
                var output = new FileInfo(latest);
                ToPage(new { type = "done", file = output.Name, gif = output.Extension == ".gif",
                             bytes = output.Length, thumbnail = transfer?.Thumbnail });
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            ClearDownloadStatus();
            ToPage(new { type = "cancelled" });
        } catch (LoginRequiredException ex) {
            ShowDownloadStatus(ex.Message, DownloadStatus.Error);
            ToPage(new { type = "failure", text = ex.Message, login = true, transfer = true });
            chooseLogin = true;
        } catch (Exception ex) {
            ShowDownloadStatus(ex.Message, DownloadStatus.Error);
            ToPage(new { type = "failure", text = ex.Message, transfer = true,
                         folder = ex is DirectoryNotFoundException or UnauthorizedAccessException });
        } finally {
            EndTransfer();
            busy = false;
            progress.Visible = false;
            go.Text = T("开始下载");
            language.Enabled = source.Enabled = paste.Enabled = login.Enabled = quality.Enabled = true;
            go.Enabled = !string.IsNullOrWhiteSpace(source.Text);
            if (chooseLogin && links.Visible) { login.Focus(); OpenLoginMenu(); }
        }
    }

    private void BuildWeChat()
    {
        var page = Page(wechat, "微信视频号", "从电脑版微信保存视频号作品。");
        var card = Stack(new Padding(18), card: true);
        AddRow(page, card, 18);
        AddRow(card, FolderRow());
        AddRow(card, Divider(), 10);
        var actions = Inline();
        StyleButton(launch, primary: true);
        OnTheme(p => serviceStatus.ForeColor = p.Muted);
        serviceStatus.Anchor = AnchorStyles.Left;
        serviceStatus.Margin = new Padding(0, 0, 10, 0);
        WrapToPage(wechat, serviceStatus, 234);
        AddColumn(actions, serviceStatus, stretch: true);
        AddColumn(actions, launch);
        AddRow(card, actions, 12);
        var instructions = CreateLabel("启动组件后，在电脑版微信打开「视频号」。首次可能需要管理员或证书授权。用完后，在组件窗口按 Ctrl+C 停止服务。");
        WrapToPage(wechat, instructions, 98);
        AddRow(card, instructions, 10);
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
