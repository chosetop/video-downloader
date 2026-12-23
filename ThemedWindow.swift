import AppKit
import SwiftUI
import WebKit

struct ThemedWindow: View {
    @StateObject private var session = ThemeSession()
    @Environment(\.colorScheme) private var systemScheme

    var body: some View {
        Group {
            if session.unavailable {
                DownloaderWindow(session: session, folder: session.folder)
            } else {
                Group {
                    if session.unloaded { Color.clear }
                    else { LocalInterface(session: session) }
                }
                .frame(minWidth: 726, idealWidth: 920, maxWidth: .infinity,
                       minHeight: 490, idealHeight: 620, maxHeight: .infinity)
                .ignoresSafeArea(.container, edges: .top)
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didMiniaturizeNotification)) { _ in session.reclaimWhenHidden() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didHideNotification)) { _ in session.reclaimWhenHidden() }
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didDeminiaturizeNotification)) { _ in session.wake() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.willUnhideNotification)) { _ in session.wake() }
        .sheet(isPresented: $session.showSites) { PlatformsSheet() }
        .navigationTitle(session.language == "en" ? "Video Downloader" : "视频下载器")
        .preferredColorScheme(session.appearance == "dark" ? .dark :
                              session.appearance == "light" ? .light : nil)
        .onChange(of: systemScheme) { _ in
            if session.appearance.isEmpty { session.preferences() }
        }
    }
}

// The web view paints through the title bar, but AppKit still owns its drag region.
private final class WindowWebView: WKWebView {
    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        window?.titlebarSeparatorStyle = .none
    }

    override func mouseDown(with event: NSEvent) {
        guard let window, event.locationInWindow.y >= window.contentLayoutRect.maxY else {
            super.mouseDown(with: event)
            return
        }
        if event.clickCount == 2 {
            window.performZoom(nil)
        } else {
            window.performDrag(with: event)
        }
    }
}

private struct LocalInterface: NSViewRepresentable {
    @ObservedObject var session: ThemeSession

    func makeNSView(context: Context) -> WKWebView {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.userContentController.add(session, name: "picode")
        config.preferences.javaScriptCanOpenWindowsAutomatically = false
        let web = WindowWebView(frame: .zero, configuration: config)
        web.allowsBackForwardNavigationGestures = false
        web.allowsMagnification = false
        web.navigationDelegate = session
        session.connect(web)
        return web
    }

    func updateNSView(_ view: WKWebView, context: Context) {}
    static func dismantleNSView(_ view: WKWebView, coordinator: Void) {
        view.configuration.userContentController.removeScriptMessageHandler(forName: "picode")
        view.navigationDelegate = nil
    }
}

@MainActor
final class ThemeSession: NSObject, ObservableObject, WKScriptMessageHandler, WKNavigationDelegate {
    @Published private(set) var language = AppLanguage.current
    @Published private(set) var appearance = UserDefaults.standard.string(forKey: "appearance") ?? ""
    @Published var showSites = false
    @Published private(set) var unavailable = false

    private let document = Bundle.main.url(forResource: "PiCode", withExtension: "html", subdirectory: "Interface")
    private weak var web: WKWebView?
    let folder = DownloadFolder()
    @Published var issue: String?
    var busy: Bool { control != nil }
    private var theme = UserDefaults.standard.string(forKey: "interfaceTheme") == "glass" ? "glass" : "post"
    @Published private var control: TransferControl?
    @Published private(set) var latest: URL?
    private var currentLink = ""
    private var currentQuality = 0
    private var taskID = UUID()
    private var paused = false
    private var lastProgress: [String: Any]?
    private var ready = false
    private var finished: [String: Any]?
    private var startup: Task<Void, Never>?

    @Published private(set) var unloaded = false
    private var reclaim: Task<Void, Never>?

    // Only release an untouched, hidden view. Downloads, input, dialogs, and results stay live.
    func reclaimWhenHidden() {
        reclaim?.cancel()
        reclaim = Task { @MainActor [weak self] in
            do { try await Task.sleep(for: .seconds(20)) } catch { return }
            guard let self, let view = self.web, self.ready, !self.busy, !self.showSites,
                  NSApp.isHidden || view.window?.isMiniaturized == true,
                  (try? await view.evaluateJavaScript("window.PiCode.canRelease()")) as? Bool == true,
                  !Task.isCancelled, !self.busy, self.web === view,
                  NSApp.isHidden || view.window?.isMiniaturized == true else { return }
            self.ready = false
            self.unloaded = true
        }
    }

    func wake() {
        reclaim?.cancel()
        unloaded = false
    }

    func connect(_ view: WKWebView) {
        web = view
        ready = false
        guard let url = document else {
            DispatchQueue.main.async { self.unavailable = true }
            return
        }
        view.loadFileURL(url, allowingReadAccessTo: url.deletingLastPathComponent())
        startup?.cancel()
        startup = Task { @MainActor [weak self] in
            do { try await Task.sleep(for: .seconds(12)) } catch { return }
            if let self, !self.ready && self.control == nil { self.unavailable = true }
        }
    }

    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction,
                 decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        // Read access is limited to the bundled interface directory. Only its one document can navigate.
        decisionHandler(action.targetFrame?.isMainFrame == true &&
                        document != nil && action.request.url == document && !ready ? .allow : .cancel)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        connect(webView)
    }

    private func emit(_ payload: [String: Any]) {
        guard ready, let web else { return }
        web.callAsyncJavaScript("window.PiCode.receive(payload)", arguments: ["payload": payload],
                                in: nil, in: .page, completionHandler: nil)
    }

    func preferences() {
        let appearanceNow = web?.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua])
        let scheme = appearance.isEmpty ? (appearanceNow == .darkAqua ? "dark" : "light") : appearance
        emit(["type": "prefs", "prefs": [
            "theme": theme, "scheme": scheme, "lang": language,
            "folder": (folder.url.path as NSString).abbreviatingWithTildeInPath
        ]])
    }

    func save(key: String, value: String) {
        switch (key, value) {
        case ("lang", "en"), ("lang", "zh"):
            UserDefaults.standard.set(value, forKey: "language")
            language = value
        case ("scheme", "light"), ("scheme", "dark"):
            UserDefaults.standard.set(value, forKey: "appearance")
            appearance = value
        case ("theme", "post"), ("theme", "glass"):
            UserDefaults.standard.set(value, forKey: "interfaceTheme")
            theme = value
        default: break
        }
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.name == "picode", message.webView === web, message.frameInfo.isMainFrame,
              document != nil, message.webView?.url == document,
              let body = message.body as? [String: Any], let action = body["action"] as? String else { return }
        switch action {
        case "ready" where !ready:
            ready = true
            startup?.cancel()
            preferences()
            if control != nil || finished != nil {
                emit(["type": "restore", "url": currentLink, "quality": currentQuality])
                if let status = finished ?? lastProgress { emit(status) }
                if paused { emit(["type": "paused"]) }
            }
        case "preference":
            guard let key = body["key"] as? String, let value = body["value"] as? String else { return }
            save(key: key, value: value)
        case "sites": showSites = true
        case "paste" where control == nil:
            guard let value = NSPasteboard.general.string(forType: .string),
                  let link = Downloader.webURL(String(value.prefix(32768))) else {
                emit(["type": "notice", "text": tr("未找到视频链接，请粘贴 http:// 或 https:// 链接，或包含链接的分享文字。")])
                return
            }
            // Only the extracted URL is sent to the view. Clipboard contents are never persisted.
            emit(["type": "paste", "text": link.absoluteString])
        case "folder" where control == nil:
            folder.choose { [weak self] in self?.preferences() }
        case "start" where control == nil:
            guard let link = body["url"] as? String, let index = body["quality"] as? Int else {
                failure(tr("无效的视频链接。"), transfer: true)
                return
            }
            start(link, index)
        case "cancel": control?.cancel()
        case "pause", "resume":
            if control?.setPaused(action == "pause") == true {
                paused = action == "pause"
                emit(["type": paused ? "paused" : "resumed"])
            }
        case "reveal" where !busy: reveal()
        case "reset" where !busy: clearResult()
        default: break
        }
    }

    func reveal() {
        guard let latest, FileManager.default.fileExists(atPath: latest.path) else {
            return failure(tr("找不到下载文件，文件可能已移动。"))
        }
        NSWorkspace.shared.activateFileViewerSelecting([latest])
    }

    func clearResult() {
        if issue == nil && finished == nil && latest == nil && currentLink.isEmpty { return }
        issue = nil
        finished = nil
        latest = nil
        currentLink = ""
    }

    private func failure(_ text: String, transfer: Bool = false, folder: Bool = false) {
        if unavailable { issue = text }
        else { emit(["type": "failure", "text": text, "transfer": transfer, "folder": folder]) }
    }

    func start(_ text: String, _ index: Int) {
        guard !busy else { return }
        clearResult()
        guard text.utf8.count <= 131072, let url = Downloader.webURL(text),
              DownloadQuality.allCases.indices.contains(index) else {
            failure(tr("无效的视频链接。"), transfer: true)
            return
        }
        folder.withWritableDirectory { directory in
            begin(url, directory: directory, qualityIndex: index)
        }
        if let problem = folder.problem { failure(problem, transfer: true, folder: true) }
    }

    private func setRunning(_ next: TransferControl?) {
        control = next
        paused = false
        DesktopAppDelegate.activeTransfer = next != nil
        web?.window?.standardWindowButton(.closeButton)?.isEnabled = next == nil
    }

    private func begin(_ url: URL, directory: URL, qualityIndex: Int) {
        let quality = DownloadQuality.allCases[qualityIndex]
        let id = UUID()
        taskID = id
        currentLink = url.absoluteString
        currentQuality = qualityIndex
        lastProgress = nil
        let job = TransferControl { [weak self] phase, percent, title in
            Task { @MainActor [weak self] in
                guard let self, self.taskID == id, self.control != nil, !self.paused else { return }
                var data: [String: Any] = ["type": "progress", "phase": phase]
                if let percent { data["value"] = percent }
                if let title { data["title"] = title }
                self.lastProgress = data
                self.emit(data)
            }
        }
        setRunning(job)
        Task {
            defer { setRunning(nil) }
            do {
                let file = try await Task.detached(priority: .userInitiated) {
                    try Downloader.download(url, to: directory, cookies: .systemDefault,
                                            quality: quality, control: job)
                }.value
                latest = file
                if unavailable { return }
                let bytes = (try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
                var result: [String: Any] = ["type": "done", "file": file.lastPathComponent,
                                              "bytes": bytes, "gif": file.pathExtension.lowercased() == "gif"]
                if let thumbnail = job.thumbnail { result["thumbnail"] = thumbnail }
                finished = result
                emit(result)
            } catch is CancellationError {
                emit(["type": "cancelled"])
            } catch {
                failure(error.localizedDescription, transfer: true)
            }
        }
    }
}
