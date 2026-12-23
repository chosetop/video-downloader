
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using static PingCodeDownloader.Language;

namespace PingCodeDownloader;

internal sealed partial class MainWindow
{
    // A reserved local origin, served from the assembly. No files or HTTP listener are needed.
    private const string InterfaceOrigin = "https://picode.invalid/";
    private WebView2? surface;
    private bool pageReady;
    private bool classic;
    private TransferControl? transfer;
    private CancellationTokenSource? lifetime;
    private readonly System.Windows.Forms.Timer readyTimer = new() { Interval = 12000 };

    private void PrepareInterface()
    {
        foreach (Control control in Controls) control.Visible = false;
        AcceptButton = null;
        readyTimer.Tick += (_, _) => UseClassicView();
        FormClosed += (_, _) => readyTimer.Dispose();
        Shown += async (_, _) => await StartInterface();
    }

    private async Task StartInterface()
    {
        try {
            readyTimer.Start();
            var browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = theme.Surface };
            surface = browser;
            Controls.Add(browser);
            browser.BringToFront();
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(UserDir, "Interface"));
            if (IsDisposed || classic) return;
            await browser.EnsureCoreWebView2Async(environment);
            if (IsDisposed || classic) return;
            browser.ClientSizeChanged += (_, _) => FitInterface();
            FitInterface();
            var page = browser.CoreWebView2;
            var settings = page.Settings;
            settings.AreDevToolsEnabled = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.AreHostObjectsAllowed = false;
            settings.IsStatusBarEnabled = false;
            settings.IsZoomControlEnabled = false;
            settings.IsPinchZoomEnabled = false;
            settings.IsSwipeNavigationEnabled = false;
            // Older WebView2 builds still have AppWindow's default drag strip.
            try { settings.IsNonClientRegionSupportEnabled = true; }
            catch (NotImplementedException) { }
            settings.IsBuiltInErrorPageEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            settings.IsWebMessageEnabled = true;

            // Only our embedded HTML can navigate in this WebView. No network or remote script.
            page.NavigationStarting += (_, e) => { if (pageReady || e.Uri != InterfaceOrigin) e.Cancel = true; };
            page.NewWindowRequested += (_, e) => e.Handled = true;
            page.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            page.DownloadStarting += (_, e) => e.Cancel = true;
            page.ProcessFailed += (_, e) => {
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessExited) PostToForm(UseClassicView);
            };
            page.WebMessageReceived += (_, e) => {
                if (e.Source != InterfaceOrigin || classic) return;
                string json = e.WebMessageAsJson;
                if (json.Length <= 850000) PostToForm(() => ReceiveAction(json));
            };
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PiCode.html")
                        ?? throw new IOException("PiCode.html");
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            byte[] html = copy.ToArray();
            // WebView2 reads response streams asynchronously. Each response owns a managed buffer
            // view, detached from the assembly stream and independent of NavigateToString's size cap.
            page.AddWebResourceRequestedFilter("https://*", CoreWebView2WebResourceContext.All);
            page.WebResourceRequested += (_, e) => {
                bool document = !pageReady && e.Request.Uri == InterfaceOrigin && e.Request.Method == "GET" &&
                                e.ResourceContext == CoreWebView2WebResourceContext.Document;
                e.Response = document
                    ? environment.CreateWebResourceResponse(new MemoryStream(html, writable: false), 200, "OK",
                        "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff")
                    : environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "Cache-Control: no-store");
            };
            page.Navigate(InterfaceOrigin);
        } catch (Exception) when (!IsDisposed) { UseClassicView(); }
        catch (Exception) when (IsDisposed) { }
    }

    private void PostToForm(Action command)
    {
        if (!IsDisposed && !Disposing && IsHandleCreated)
            BeginInvoke(new Action(() => { if (!IsDisposed && !classic) command(); }));
    }

    private void UseClassicView()
    {
        if (classic || IsDisposed) return;
        readyTimer.Stop();
        pageReady = false;
        classic = true;
        if (surface != null) {
            Controls.Remove(surface);
            surface.Dispose();
            surface = null;
        }
        transfer?.Resume();
        UpdateWindowBounds();
        foreach (Control control in Controls) control.Visible = true;
        ActiveControl = source;
        AcceptButton = go;
        if (!busy) ShowDownloadStatus(T("当前使用基础界面。安装或更新 Microsoft Edge WebView2 Runtime 后重启即可使用新主题。"), DownloadStatus.Notice);
    }

    private void ToPage(object message)
    {
        if (!pageReady || classic || surface?.CoreWebView2 == null || IsDisposed) return;
        try { surface.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message)); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { UseClassicView(); }
    }

    private void SyncPreferences() => ToPage(new {
        type = "prefs",
        prefs = new { theme = prefs.InterfaceTheme == "glass" ? "glass" : "post",
            scheme = theme.Dark ? "dark" : "light", lang = Language.Current,
            folder = prefs.Folder, windows = true, login = T(loginChoice.Label) }
    });

    private void SaveInterfacePreference(string key, string value)
    {
        var next = (key, value) switch {
            ("lang", "zh" or "en") => prefs with { UiLanguage = value },
            ("scheme", "dark" or "light") => prefs with { Appearance = value },
            ("theme", "post" or "glass") => prefs with { InterfaceTheme = value },
            _ => null
        };
        if (next == null) return;
        if (!Save(next)) { SyncPreferences(); return; }
        if (key == "lang") { Language.Current = value; ApplyLanguage(); }
        if (key == "scheme") UpdateAppearance();
    }

    private void ChooseDirectory()
    {
        using var picker = new FolderBrowserDialog { Description = T("选择下载位置"), UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(prefs.Folder) ? prefs.Folder : DefaultDownloads(), ShowNewFolderButton = true };
        if (picker.ShowDialog(this) == DialogResult.OK && Save(prefs with { Folder = picker.SelectedPath })) {
            UpdateFolder();
            SyncPreferences();
        }
    }

    private async void ReceiveAction(string json)
    {
        try {
            using var data = JsonDocument.Parse(json);
            var body = data.RootElement;
            if (body.ValueKind != JsonValueKind.Object) return;
            string Read(string key) => body.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String
                                    ? field.GetString() ?? "" : "";
            string action = Read("action");
            if (!pageReady && action != "ready") return;
            switch (action)
            {
                case "ready" when !pageReady:
                    readyTimer.Stop();
                    pageReady = true;
                    FitInterface();
                    SyncPreferences();
                    surface?.Focus();
                    break;
                case "preference": SaveInterfacePreference(Read("key"), Read("value")); break;
                case "folder" when !busy: ChooseDirectory(); break;
                case "sites":
                    using (var form = new PlatformsForm(theme)) form.ShowDialog(this);
                    break;
                case "login" when !busy: loginMenu.Show(Cursor.Position); break;
                case "paste" when !busy:
                    try {
                        var text = Clipboard.GetText();
                        var url = DownloadEngine.ParseLink(text[..Math.Min(text.Length, 32768)]);
                        ToPage(new { type = "paste", text = url.OriginalString });
                    } catch (ArgumentException ex) { ToPage(new { type = "notice", text = ex.Message }); }
                    catch (ExternalException) { ToPage(new { type = "notice", text = T("暂时无法读取剪贴板。请再试一次。") }); }
                    break;
                case "reset" when !busy: ClearDownloadStatus(); break;
                case "reveal" when !busy:
                    RevealFile();
                    if (statusStyle == DownloadStatus.Error) ToPage(new { type = "failure", text = linkStatus.Text });
                    break;
                case "start" when !busy:
                    var link = Read("url");
                    if (link.Length > 131072 || !body.TryGetProperty("quality", out var q) ||
                        q.ValueKind != JsonValueKind.Number || !q.TryGetInt32(out var index) || index is < 0 or > 2)
                        throw new ArgumentException(T("无效的视频链接。"));
                    source.Text = DownloadEngine.ParseLink(link).OriginalString;
                    quality.SelectedIndex = index;
                    await Download();
                    break;
                case "cancel": lifetime?.Cancel(); break;
                case "pause":
                    if (transfer?.Pause() == true) ToPage(new { type = "paused" });
                    break;
                case "resume":
                    if (transfer?.Resume() == true) ToPage(new { type = "resumed" });
                    break;
            }
        } catch (JsonException) { }
        catch (Exception ex) { ToPage(new { type = "failure", text = ex.Message, transfer = !busy }); }
    }

    private void BeginTransfer()
    {
        if (!pageReady) return;
        lifetime = new CancellationTokenSource();
        var owner = lifetime;
        transfer = new TransferControl(new Progress<TransferUpdate>(update => {
            if (owner == lifetime && !owner.IsCancellationRequested && transfer is { IsPaused: false })
                ToPage(new { type = "progress", phase = update.Phase, value = update.Percent, title = update.Title });
        }));
    }

    private void EndTransfer()
    {
        transfer = null;
        lifetime?.Dispose();
        lifetime = null;
    }
}
