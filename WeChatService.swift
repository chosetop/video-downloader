import AppKit
import Security
import SwiftUI
import SystemConfiguration

@MainActor
final class WeChatService: ObservableObject {
    enum Status: String {
        case stopped = "未启动"
        case starting = "正在启动…"
        case running = "代理已启动"
        case stopping = "正在停止…"
    }

    @Published private(set) var status = Status.stopped
    @Published private(set) var error: String?
    @Published private(set) var connection: Connection?
    @Published private(set) var activeDirectory: URL?
    @Published private(set) var checkingConnection = false

    enum Connection: String {
        case untrusted = "系统尚未信任本机证书。请按证书排查说明确认授权。"
        case waiting = "证书已信任，视频号页面尚未连接。关闭已打开的视频号页面，再从微信左侧「视频号」进入并播放一条普通视频。"
        case connected = "视频号页面已连接。请查看视频下方操作栏、右侧或底部的悬浮下载按钮。"
        case proxyChanged = "系统代理已变化。请停止服务，检查代理设置后再启动。"
        case unavailable = "暂时无法读取连接状态。请确认服务仍在运行后重试。"
    }

    private struct APIResponse<Value: Decodable>: Decodable {
        let code: Int
        let data: Value
    }

    private struct CertificateStatus: Decodable { let trusted: Bool }
    private struct PageStatus: Decodable { let available: Bool }

    private lazy var diagnostics: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.connectionProxyDictionary = [:]
        return URLSession(configuration: config)
    }()

    private let installation: URL
    private let proxyPort = 2023
    private let apiPort = 2022
    private var process: Process?
    private var stopSignal: FileHandle?
    private var startupTimeout: Task<Void, Never>?
    private var usesSystemProxy = false
    var onExit: (() -> Void)?

    init(installation: URL = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Applications/wx_channels_download", isDirectory: true)) {
        self.installation = installation
    }

    var installed: Bool {
        FileManager.default.isExecutableFile(atPath: installation.appendingPathComponent("wx_video_download").path)
    }

    var ownsActiveProxy: Bool { usesSystemProxy && activeProxyCount > 0 }

    func start(usingSystemProxy: Bool = true, workDirectory: URL? = nil,
               downloadDirectory: URL = .downloadsDirectory) {
        guard process == nil else { return }
        error = nil
        connection = nil

        let files = FileManager.default
        let cert = installation.appendingPathComponent("certs/local-ca.pem")
        let key = installation.appendingPathComponent("certs/local-ca.key")
        guard installed, files.isReadableFile(atPath: key.path), let certName = Self.certificateName(at: cert) else {
            error = "找不到微信下载组件或本机证书。请先安装组件并配置本机证书。"
            return
        }
        if usingSystemProxy {
            guard let settings = systemProxies else {
                error = "无法读取系统代理设置，请检查网络后重试。"
                return
            }
            let proxySwitches = ["HTTPEnable", "HTTPSEnable", "SOCKSEnable", "ProxyAutoConfigEnable", "ProxyAutoDiscoveryEnable"]
            guard !proxySwitches.contains(where: { (settings[$0] as? NSNumber)?.boolValue == true }) else {
                error = "系统已有代理。请先关闭当前代理，再启动微信下载服务。"
                return
            }
        }

        do {
            let work = workDirectory ?? URL.applicationSupportDirectory
                .appendingPathComponent("VideoDownloader/WeChat", isDirectory: true)
            try files.createDirectory(at: work, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            let config = work.appendingPathComponent("config.json")
            let values: [String: Any] = [
                "workdir": work.path,
                "db": ["filepath": work.appendingPathComponent("data.db").path],
                "download": ["dir": downloadDirectory.path],
                "api": ["hostname": "127.0.0.1", "port": apiPort],
                "proxy": ["enabled": true, "system": usingSystemProxy, "hostname": "127.0.0.1",
                          "port": proxyPort, "skipInstallRootCert": !usingSystemProxy],
                "cert": ["name": certName, "file": cert.path, "key": key.path],
                "filehelper": ["enabled": false],
            ]
            try JSONSerialization.data(withJSONObject: values, options: [.prettyPrinted, .sortedKeys])
                .write(to: config, options: .atomic)

            let child = Process()
            let input = Pipe()
            let log = work.appendingPathComponent("service.log")
            try Data().write(to: log, options: .atomic)
            let reader = try FileHandle(forReadingFrom: log)
            let writer = try FileHandle(forWritingTo: log)
            defer { try? writer.close() }
            child.executableURL = URL(fileURLWithPath: "/bin/bash")
            child.arguments = ["-c", Self.watchdog, "wx-service", installation.appendingPathComponent("wx_video_download").path,
                               "--config", config.path]
            child.currentDirectoryURL = work
            var environment = ProcessInfo.processInfo.environment
            environment["PATH"] = "/usr/bin:/bin:/usr/sbin:/sbin:/opt/homebrew/bin:/usr/local/bin"
            child.environment = environment
            child.standardInput = input
            child.standardOutput = writer
            child.standardError = writer
            try child.run()
            process = child
            stopSignal = input.fileHandleForWriting
            usesSystemProxy = usingSystemProxy
            activeDirectory = downloadDirectory
            status = .starting

            startupTimeout = Task { [weak self] in
                try? await Task.sleep(for: .seconds(90))
                guard !Task.isCancelled, let self, self.status == .starting else { return }
                self.error = "启动超时。请检查系统是否仍在等待证书授权。"
                self.stop()
            }
            Task { await monitor(child, log: reader) }
        } catch {
            self.error = "启动失败：\(error.localizedDescription)"
        }
    }

    func stop() {
        guard let signal = stopSignal else { return }
        status = .stopping
        stopSignal = nil
        try? signal.close()
    }

    func checkConnection() async {
        guard status == .running, let child = process, !checkingConnection else { return }
        checkingConnection = true
        let result: Connection
        if usesSystemProxy && activeProxyCount != 2 {
            result = .proxyChanged
        } else {
            do {
                let certificate: CertificateStatus = try await diagnostic("/api/proxy/certificate/status")
                if certificate.trusted {
                    let page: PageStatus = try await diagnostic("/api/channels/status")
                    result = page.available ? .connected : .waiting
                } else {
                    result = .untrusted
                }
            } catch {
                result = .unavailable
            }
        }
        guard process === child else { return }
        checkingConnection = false
        if status == .running { connection = result }
    }

    private func diagnostic<Value: Decodable>(_ path: String) async throws -> Value {
        let url = URL(string: "http://127.0.0.1:\(apiPort)\(path)")!
        let request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 5)
        let (body, response) = try await diagnostics.data(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        let result = try JSONDecoder().decode(APIResponse<Value>.self, from: body)
        guard result.code == 0 else { throw URLError(.badServerResponse) }
        return result.data
    }

    private static func certificateName(at url: URL) -> String? {
        guard let pem = try? String(contentsOf: url, encoding: .utf8),
              let der = Data(base64Encoded: pem.split(whereSeparator: \.isNewline)
                .filter { !$0.hasPrefix("-----") }.joined()),
              let certificate = SecCertificateCreateWithData(nil, der as CFData) else { return nil }
        var name: CFString?
        guard SecCertificateCopyCommonName(certificate, &name) == errSecSuccess else { return nil }
        return name as String?
    }

    private func monitor(_ child: Process, log: FileHandle) async {
        defer { try? log.close() }
        var pending = Data()
        while true {
            let running = child.isRunning
            pending.append(log.availableData)
            while let newline = pending.firstIndex(of: 10) {
                let line = String(decoding: pending[..<newline], as: UTF8.self)
                pending.removeSubrange(...newline)
                await received(line, from: child)
            }
            if !running { break }
            try? await Task.sleep(for: .milliseconds(200))
        }
        finished(child)
    }

    private func received(_ line: String, from child: Process) async {
        guard process === child else { return }
        let text = line.replacingOccurrences(of: #"\x1B\[[0-9;]*m"#, with: "", options: .regularExpression)
        if text.contains("[ERROR]") || text.contains("Failed to stop proxy service") {
            error = text.trimmingCharacters(in: .whitespacesAndNewlines)
        }
        guard status == .starting, text.contains("Proxy service started successfully") else { return }
        if usesSystemProxy {
            for _ in 0..<12 {
                if activeProxyCount == 2 { break }
                try? await Task.sleep(for: .milliseconds(150))
                guard process === child, status == .starting else { return }
            }
            guard activeProxyCount == 2 else {
                error = "本地服务已启动，但 macOS 没有启用对应代理。请检查当前网络权限后重试。"
                stop()
                return
            }
        }
        startupTimeout?.cancel()
        status = .running
        if usesSystemProxy { Task { await checkConnection() } }
    }

    private func finished(_ child: Process) {
        guard process === child else { return }
        startupTimeout?.cancel()
        startupTimeout = nil
        if ownsActiveProxy {
            error = "系统代理尚未关闭。请在「系统设置 → 网络 → 代理」关闭由此工具启用的本地代理。"
        } else if status != .stopping, error == nil {
            error = "微信下载服务已退出。请检查端口 2022 和 2023 是否被占用。"
        }
        process = nil
        try? stopSignal?.close()
        stopSignal = nil
        connection = nil
        checkingConnection = false
        activeDirectory = nil
        status = .stopped
        let callback = onExit
        onExit = nil
        callback?()
    }

    private var systemProxies: [String: Any]? {
        SCDynamicStoreCopyProxies(nil) as? [String: Any]
    }

    private var activeProxyCount: Int {
        guard let settings = systemProxies else { return 0 }
        return ["HTTP", "HTTPS"].filter { type in
            (settings["\(type)Enable"] as? NSNumber)?.boolValue == true &&
                (settings["\(type)Proxy"] as? String) == "127.0.0.1" &&
                (settings["\(type)Port"] as? NSNumber)?.intValue == proxyPort
        }.count
    }

    // A closed stdin also stops the backend if the desktop app is force-quit.
    private static let watchdog = """
    exec 3<&0
    "$@" </dev/null 3<&- &
    backend=$!
    (
        while IFS= read -r line; do :; done
        kill -TERM "$backend" 2>/dev/null || :
    ) <&3 &
    watcher=$!
    wait "$backend"
    result=$?
    kill "$watcher" 2>/dev/null || :
    wait "$watcher" 2>/dev/null || :
    exit "$result"
    """
}

@MainActor
final class DesktopAppDelegate: NSObject, NSApplicationDelegate {
    static var activeTransfer = false
    #if CHANNELS
    lazy var weChat = WeChatService()
    #endif

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if Self.activeTransfer {
            let alert = NSAlert()
            alert.messageText = UserDefaults.standard.string(forKey: "language") == "en" ||
                (UserDefaults.standard.string(forKey: "language") == nil && Locale.preferredLanguages.first?.hasPrefix("zh") != true)
                ? "Finish or cancel the download before quitting." : "请等下载完成或取消下载后再退出。"
            alert.runModal()
            return .terminateCancel
        }
        #if CHANNELS
        guard weChat.status != .stopped else {
            return weChat.ownsActiveProxy ? .terminateCancel : .terminateNow
        }
        weChat.onExit = { [weak self] in
            sender.reply(toApplicationShouldTerminate: self?.weChat.ownsActiveProxy != true)
        }
        weChat.stop()
        return .terminateLater
        #else
        return .terminateNow
        #endif
    }
}
