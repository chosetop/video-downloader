import Foundation

@main
struct CheckWeChat {
    @MainActor
    static func main() async throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: directory) }
        let installedPath = CommandLine.arguments.dropFirst().first { !$0.hasPrefix("--") }
        let installation = installedPath.map { URL(fileURLWithPath: $0) }
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Applications/wx_channels_download")
        let service = WeChatService(installation: installation)
        defer { service.stop() }

        let output = directory.appendingPathComponent("自选 下载位置", isDirectory: true)
        try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
        service.start(usingSystemProxy: false, workDirectory: directory, downloadDirectory: output)
        for _ in 0..<100 where service.status == .starting {
            try await Task.sleep(for: .milliseconds(100))
        }
        guard service.status == .running else {
            throw CheckFailure(message: service.error ?? "Local service did not start")
        }

        let config = try Data(contentsOf: directory.appendingPathComponent("config.json"))
        let settings = try JSONSerialization.jsonObject(with: config) as? [String: Any]
        guard (settings?["download"] as? [String: String])?["dir"] == output.path,
              service.activeDirectory == output else {
            throw CheckFailure(message: "The service did not use the selected download directory")
        }

        let session = URLSession(configuration: .ephemeral)
        let (certificate, response) = try await session.data(from: URL(string: "http://127.0.0.1:2023/cert")!)
        let expected = installation.appendingPathComponent("certs/local-ca.pem")
        guard (response as? HTTPURLResponse)?.statusCode == 200, try certificate == Data(contentsOf: expected) else {
            throw CheckFailure(message: "The service did not use the configured local certificate")
        }
        if CommandLine.arguments.contains("--abrupt-exit") {
            exit(0)
        }

        await service.checkConnection()
        if CommandLine.arguments.contains("--untrusted") {
            guard service.connection == .untrusted else {
                throw CheckFailure(message: "Untrusted local certificate was not detected")
            }
        } else {
            guard service.connection == .waiting else {
                throw CheckFailure(message: "Expected a trusted certificate and no connected page, got \(String(describing: service.connection))")
            }
            let page = session.webSocketTask(with: URL(string: "ws://127.0.0.1:2022/ws/channels")!)
            defer { page.cancel(with: .goingAway, reason: nil) }
            page.resume()
            for _ in 0..<10 where service.connection != .connected {
                try await Task.sleep(for: .milliseconds(100))
                await service.checkConnection()
            }
            guard service.connection == .connected else {
                throw CheckFailure(message: "A local test page connection was not detected")
            }
        }

        service.stop()
        for _ in 0..<100 where service.status == .stopping {
            try await Task.sleep(for: .milliseconds(100))
        }
        guard service.status == .stopped, service.error == nil else {
            throw CheckFailure(message: service.error ?? "Local service did not stop")
        }
        print("WeChat service started and stopped, and reported the expected certificate and page connection state.")
    }

    private struct CheckFailure: LocalizedError {
        let message: String
        var errorDescription: String? { message }
    }
}
