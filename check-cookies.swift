import Foundation

@main
struct CookieChecks {
    static func main() throws {
        precondition(BrowserCookies.browser(for: "com.citrolabs.ego.lite") == .egolite)
        precondition(BrowserCookies.browser(for: "com.google.Chrome") == .chrome)
        precondition(BrowserCookies.browser(for: "com.microsoft.edgemac") == .edge)
        precondition(BrowserCookies.browser(for: "unknown.browser") == nil)
        let none = try BrowserCookies.none.arguments()
        let chrome = try BrowserCookies.chrome.arguments()
        precondition(none.isEmpty)
        precondition(chrome == ["--cookies-from-browser", "chrome"])

        let files = FileManager.default
        let home = files.temporaryDirectory.appendingPathComponent("cookie-check-\(UUID())")
        defer { try? files.removeItem(at: home) }
        let root = home.appendingPathComponent("Library/Application Support/Citro Labs/ego lite")
        try files.createDirectory(at: root, withIntermediateDirectories: true)
        let state = root.appendingPathComponent("Local State")
        let plugins = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("egolite-plugins")
        func rejects(_ check: () throws -> Void) {
            do { try check(); preconditionFailure("Expected invalid cookie source to fail") }
            catch { }
        }
        rejects { _ = try BrowserCookies.egolite.arguments(home: home) }
        let profile = root.appendingPathComponent("Profile 3")
        try files.createDirectory(at: profile.appendingPathComponent("Network"), withIntermediateDirectories: true)
        try Data().write(to: profile.appendingPathComponent("Network/Cookies"))
        try Data(#"{"profile":{"last_used":"Profile 3"}}"#.utf8).write(to: state)
        let arguments = try BrowserCookies.egolite.arguments(home: home, plugins: plugins)
        precondition(arguments == ["--no-plugin-dirs", "--plugin-dirs", plugins.path,
                                   "--cookies-from-browser", "chromium:\(profile.resolvingSymlinksInPath().path)"])
        rejects { _ = try BrowserCookies.egolite.arguments(home: home, plugins: nil) }
        for invalid in ["../escape", "/tmp", "..", "Profile:3", ""] {
            let data = try JSONSerialization.data(withJSONObject: ["profile": ["last_used": invalid]])
            try data.write(to: state)
            rejects { _ = try BrowserCookies.egolite.arguments(home: home) }
        }
        try Data("invalid JSON".utf8).write(to: state)
        rejects { _ = try BrowserCookies.egolite.arguments(home: home) }
        try Data(#"{"profile":{"last_used":"Other"}}"#.utf8).write(to: state)
        rejects { _ = try BrowserCookies.egolite.arguments(home: home) }
        try files.createSymbolicLink(at: root.appendingPathComponent("Other"), withDestinationURL: files.temporaryDirectory)
        rejects { _ = try BrowserCookies.egolite.arguments(home: home) }
        print("Default-browser mapping, browser arguments, ego lite profile selection, and invalid paths passed.")
    }
}
