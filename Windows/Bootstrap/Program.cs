using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PiCode.Setup;

internal sealed class SetupWindow : Form
{
    private static readonly string Home = Path.Combine(Detection.Local, "PingCodeVideoDownloader");
    private readonly CancellationTokenSource stop = new();
    private readonly Label message = new() { AutoEllipsis = true };
    private readonly Label details = new() { AutoEllipsis = true, ForeColor = Color.DimGray };
    private readonly ProgressBar bar = new() { Maximum = 1000, MarqueeAnimationSpeed = 28 };
    private readonly Button cancel = new() { FlatStyle = FlatStyle.System };
    private readonly bool chinese = Chinese();
    private bool done;

    private static bool Chinese()
    {
        string file = Path.Combine(Home, "preferences.json");
        try
        {
            if (File.Exists(file) && new FileInfo(file).Length < 65536)
            {
                var m = Regex.Match(File.ReadAllText(file), "\"UiLanguage\"\\s*:\\s*\"(zh|en)\"");
                if (m.Success) return m.Groups[1].Value == "zh";
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    }

    private string T(string zh, string en) => chinese ? zh : en;
    private string NameOf(string id) => id switch
    {
        "core" => ".NET 8",
        "desktop" => ".NET Desktop",
        "foundation" or "windowing" => "Windows App SDK",
        "winrt" => "Windows SDK",
        "ffmpeg" => "FFmpeg + ffprobe",
        "deno" => "Deno",
        "yt-dlp" => "yt-dlp",
        "webview" => "Microsoft Edge WebView2",
        _ => Text
    };

    private SetupWindow()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Text = "PiCode Video Downloader";
        ClientSize = new Size(456, 190);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(26, 34, 44);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        var title = new Label { Text = T("正在准备视频下载器", "Setting up PiCode"), Font = new Font(Font.FontFamily, 15, FontStyle.Bold) };
        title.SetBounds(23, 20, 415, 35);
        message.SetBounds(25, 64, 407, 26);
        bar.SetBounds(28, 98, 400, 10);
        details.SetBounds(25, 131, 300, 40);
        cancel.SetBounds(335, 128, 94, 35);
        cancel.Text = T("取消", "Cancel");
        Controls.AddRange(new Control[] { title, message, bar, details, cancel });
        cancel.Click += (_, _) => Close();
        CancelButton = cancel;
        FormClosing += (_, e) =>
        {
            if (done) return;
            e.Cancel = true;
            cancel.Enabled = false;
            message.Text = T("正在取消…", "Cancelling…");
            stop.Cancel();
        };
        ResumeLayout(true);
    }

    private void UpdateStatus(string id, long bytes, long total)
    {
        if (stop.IsCancellationRequested || done) return;
        var name = NameOf(id);
        message.Text = id switch
        {
            "wait" => T("另一个窗口正在准备组件…", "Another window is setting up the app…"),
            "check" => T("正在检查本机组件…", "Checking installed components…"),
            "installWebView" => T("正在安装 Microsoft Edge WebView2…", "Installing Microsoft Edge WebView2…"),
            _ when bytes < total => T($"正在下载 {name}", $"Downloading {name}"),
            _ => T($"正在准备 {name}…", $"Preparing {name}…")
        };
        bar.Style = total == 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        if (total > 0) bar.Value = (int)(bytes * bar.Maximum / total);
        details.Text = total == 0 ? T("只安装缺少的组件。", "Only missing components are installed.")
            : $"{bytes / 1e6:0.0} / {total / 1e6:0.0} MB";
        if (!Visible) Show();
    }

    private async void Launch()
    {
        // A normal launch with all components installed should not flash a setup window.
        using var delay = new System.Windows.Forms.Timer { Interval = 650 };
        delay.Tick += (_, _) => { delay.Stop(); if (!Visible) UpdateStatus("check", 0, 0); };
        delay.Start();
        bool basic = false;
        try
        {
            using var downloads = new Downloader();
            while (!stop.IsCancellationRequested)
            {
                Installation install = null;
                try
                {
                    install = new Installation(Path.Combine(Home, "Runtime"), (id, n, total) =>
                        BeginInvoke(new Action(() => UpdateStatus(id, n, total))));
                    var start = await Task.Run(() => install.Prepare(downloads, Path.Combine(AppContext.BaseDirectory, "tools"),
                        Detection.ToolFolders(), Detection.RuntimeRoots(), Detection.HasWebView, stop.Token, basic));
                    stop.Token.ThrowIfCancellationRequested();
                    using var app = Process.Start(start);
                    break;
                }
                catch (Exception) when (stop.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    delay.Stop();
                    var name = NameOf(install?.Current);
                    bool optional = install?.Current == "webview";
                    string hint = optional
                        ? T("点「是」重试，点「否」先用基础界面。", "Yes retries setup. No opens the basic view.")
                        : T("请检查网络和可用空间后重试。已就绪的组件会保留。", "Check your connection and free space, then retry. Completed components are kept.");
                    var answer = MessageBox.Show(this, T($"未能准备 {name}。", $"Couldn’t prepare {name}.")
                        + "\n\n" + ex.GetBaseException().Message + "\n\n" + hint, Text,
                        optional ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning);
                    if (answer == DialogResult.Cancel) break;
                    basic = answer == DialogResult.No;
                }
            }
        }
        finally { done = true; Application.ExitThread(); }
    }

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.SystemDefault;
        using var window = new SetupWindow();
        _ = window.Handle;
        window.BeginInvoke(new Action(window.Launch));
        Application.Run();
    }
}
