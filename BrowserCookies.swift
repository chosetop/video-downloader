import AppKit

enum BrowserCookies: String {
    case systemDefault, none, egolite, chrome, edge, safari, firefox, brave, chromium

    private static var systemApplication: URL? {
        NSWorkspace.shared.urlForApplication(toOpen: URL(string: "https://example.com")!)
    }

    static var systemBrowserName: String {
        systemApplication?.deletingPathExtension().lastPathComponent ?? tr("未设置")
    }

    static func browser(for bundleID: String) -> Self? {
        switch bundleID.lowercased() {
        case "com.citrolabs.ego.lite": return .egolite
        case "com.google.chrome": return .chrome
        case "com.microsoft.edgemac": return .edge
        case "com.apple.safari": return .safari
        case "org.mozilla.firefox": return .firefox
        case "com.brave.browser": return .brave
        case "org.chromium.chromium": return .chromium
        default: return nil
        }
    }

    func arguments(home: URL = FileManager.default.homeDirectoryForCurrentUser,
                   plugins: URL? = Bundle.main.resourceURL?.appendingPathComponent("egolite-plugins")) throws -> [String] {
        if self == .none { return [] }
        if self == .systemDefault {
            guard let application = Self.systemApplication,
                  let bundleID = Bundle(url: application)?.bundleIdentifier,
                  let browser = Self.browser(for: bundleID) else {
                throw CookieFailure(tr("暂不支持读取系统默认浏览器「{0}」的 Cookie。支持 ego lite、Chrome、Edge、Safari、Firefox、Brave 和 Chromium。", Self.systemBrowserName))
            }
            return try browser.arguments(home: home, plugins: plugins)
        }
        if self != .egolite { return ["--cookies-from-browser", rawValue] }

        let root = home.appendingPathComponent("Library/Application Support/Citro Labs/ego lite")
        let state = root.appendingPathComponent("Local State")
        guard FileManager.default.fileExists(atPath: state.path) else {
            throw CookieFailure(tr("还没有找到 ego lite 的 Cookie。请先在 ego lite 中打开并播放目标视频，再重试。"))
        }
        let data: Data
        do {
            data = try Data(contentsOf: state)
        } catch {
            throw CookieFailure(tr("无法读取 ego lite 的浏览器数据：{0}", error.localizedDescription))
        }
        struct State: Decodable {
            struct Profile: Decodable { let last_used: String? }
            let profile: Profile?
        }
        let lastUsed: String
        do {
            lastUsed = try JSONDecoder().decode(State.self, from: data).profile?.last_used ?? "Default"
        } catch {
            throw CookieFailure(tr("无法识别 ego lite 的浏览器配置，请打开浏览器后重试。"))
        }
        guard !lastUsed.isEmpty, lastUsed != ".", lastUsed != "..",
              !lastUsed.contains("/"), !lastUsed.contains(":"), !lastUsed.contains("\0") else {
            throw CookieFailure(tr("ego lite 的当前用户目录无效，请打开浏览器后重试。"))
        }
        let profile = root.appendingPathComponent(lastUsed).resolvingSymlinksInPath()
        guard profile.deletingLastPathComponent() == root.resolvingSymlinksInPath(),
              ["Cookies", "Network/Cookies"].contains(where: {
                  FileManager.default.isReadableFile(atPath: profile.appendingPathComponent($0).path)
              }) else {
            throw CookieFailure(tr("无法读取 ego lite 当前用户的 Cookie，请先在浏览器打开目标视频。若系统提示访问权限，请在本机确认。"))
        }
        guard let plugins,
              FileManager.default.isReadableFile(atPath: plugins.appendingPathComponent("egolite/yt_dlp_plugins/extractor/egolite.py").path) else {
            throw CookieFailure(tr("缺少 ego lite 的 Cookie 读取组件，请重新安装视频下载器。"))
        }
        return ["--no-plugin-dirs", "--plugin-dirs", plugins.path,
                "--cookies-from-browser", "chromium:\(profile.path)"]
    }
}

private struct CookieFailure: LocalizedError {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}
