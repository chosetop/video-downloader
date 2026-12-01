import AppKit
import SwiftUI

private struct DownloadFailure: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

enum DownloadQuality: String, CaseIterable, Sendable {
    case highest = "最高可用"
    case p1080 = "1080p"
    case p720 = "720p"

    var resolution: Int? {
        switch self {
        case .highest: return nil
        case .p1080: return 1080
        case .p720: return 720
        }
    }

    var format: String {
        guard let resolution else { return "bv*+ba/bv*/b" }
        // Match the short edge. If a site omits dimensions, confirm the size with ffprobe.
        let video = "(bv*[height=\(resolution)][width>=?\(resolution)]/bv*[width=\(resolution)][height>=?\(resolution)]/"
            + "bv*[height<=?0][width>=?\(resolution)]/bv*[width<=?0][height>=?\(resolution)])"
        return "\(video)+ba/\(video)"
    }

    var unavailableMessage: String { "此视频没有可用的 \(rawValue) 画质，请选「最高可用」或其他画质。" }
}

enum Downloader {
    private struct Media: Decodable {
        struct Stream: Decodable {
            let codec_type: String
            let codec_name: String?
            let pix_fmt: String?
            let width: Int?
            let height: Int?
        }

        let streams: [Stream]
    }

    static func webURL(_ text: String) -> URL? {
        // Share sheets include captions and tracking text around the actual URL.
        let text = text
            .replacingOccurrences(of: #"https\://"#, with: "https://", options: .caseInsensitive)
            .replacingOccurrences(of: #"http\://"#, with: "http://", options: .caseInsensitive)
        guard let expression = try? NSRegularExpression(
            pattern: #"https?://[^\s<>"“”‘’，。；！、（）【】《》「」]+"#, options: .caseInsensitive),
              let match = expression.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)),
              let range = Range(match.range, in: text) else { return nil }
        var candidate = String(text[range])
        let punctuation = CharacterSet(charactersIn: ".,;!")
        candidate = candidate.trimmingCharacters(in: punctuation)
        // Keep parentheses within a URL, but remove a surrounding caption's closing bracket.
        for (opening, closing) in [("(", ")"), ("[", "]"), ("{", "}")] {
            while candidate.hasSuffix(closing),
                  candidate.filter({ String($0) == closing }).count > candidate.filter({ String($0) == opening }).count {
                candidate.removeLast()
            }
        }
        guard let url = URL(string: candidate),
              ["http", "https"].contains(url.scheme?.lowercased() ?? ""),
              let host = url.host, !host.isEmpty,
              url.user == nil, url.password == nil else { return nil }
        return url
    }

    static func download(_ url: URL, to directory: URL, cookies: BrowserCookies = .none,
                         quality: DownloadQuality = .highest) throws -> URL {
        let files = FileManager.default
        let ytDlp = try tool("yt-dlp")
        let ffmpeg = try tool("ffmpeg")
        let ffprobe = try tool("ffprobe")
        let cookieArguments = try cookies.arguments()
        guard let plugins = Bundle.main.resourceURL?.appendingPathComponent("download-plugins"),
              files.isReadableFile(atPath: plugins.appendingPathComponent("douyin/yt_dlp_plugins/extractor/douyin.py").path) else {
            throw DownloadFailure(message: "缺少视频解析组件，请重新安装视频下载器。")
        }
        try files.createDirectory(at: directory, withIntermediateDirectories: true)
        let staging = directory.appendingPathComponent(".video-download-\(UUID().uuidString)")
        try files.createDirectory(at: staging, withIntermediateDirectories: false,
                                  attributes: [.posixPermissions: 0o700])
        defer { try? files.removeItem(at: staging) }

        let manifest = staging.appendingPathComponent("result.jsonl")
        do {
            _ = try run(ytDlp, [
                "--ignore-config", "--no-playlist", "--playlist-items", "1",
                "--no-simulate", "--no-progress", "--no-color", "--no-mtime",
                "--socket-timeout", "20", "--ffmpeg-location", ffmpeg.path,
                "--format", quality.format, "--format-sort-force",
                "--format-sort", "res,quality,lang,fps,hdr:12,vcodec:h264,acodec:aac",
                "-P", staging.path,
                "-o", "%(title).140B [%(id).40B].%(ext)s",
                "--print-to-file", "after_move:%(filepath)j", manifest.path,
            ] + cookieArguments + ["--plugin-dirs", plugins.path, "--", url.absoluteString])
        } catch let error as DownloadFailure where error.message.contains("Fresh cookies") {
            throw DownloadFailure(message: cookies == .none
                ? "抖音拒绝了请求。请在系统默认浏览器中打开并播放这条视频后重试。"
                : "抖音仍拒绝了请求。请在系统默认浏览器中打开并播放这条视频、完成网页验证后重试；若仍失败，可能是 yt-dlp 的抖音解析兼容问题。")
        } catch let error as DownloadFailure where quality.resolution != nil &&
            error.message.contains("Requested format is not available") {
            throw DownloadFailure(message: quality.unavailableMessage)
        }

        guard let manifestText = try? String(contentsOf: manifest, encoding: .utf8),
              let path = try? JSONDecoder().decode(String.self, from: Data(manifestText.utf8)) else {
            throw DownloadFailure(message: "下载完成后没有找到视频文件。请确认链接指向一条具体作品。")
        }
        let input = URL(fileURLWithPath: path).resolvingSymlinksInPath()
        guard input.deletingLastPathComponent().path == staging.resolvingSymlinksInPath().path,
              try input.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile == true else {
            throw DownloadFailure(message: "下载结果的文件路径无效。")
        }

        let metadata = try run(ffprobe, [
            "-v", "error", "-show_entries", "stream=codec_type,codec_name,pix_fmt,width,height",
            "-of", "json", input.path,
        ])
        let media = try JSONDecoder().decode(Media.self, from: metadata)
        guard let video = media.streams.first(where: { $0.codec_type == "video" }) else {
            throw DownloadFailure(message: "这个链接只提供了音频，找不到视频画面。")
        }
        if let resolution = quality.resolution, min(video.width ?? 0, video.height ?? 0) != resolution {
            throw DownloadFailure(message: quality.unavailableMessage)
        }
        let audio = media.streams.first { $0.codec_type == "audio" }
        let compatibleVideo = video.codec_name == "h264" && video.pix_fmt == "yuv420p"
        let compatibleAudio = audio == nil || audio?.codec_name == "aac"
        var result = input
        if !compatibleVideo || !compatibleAudio || input.pathExtension.lowercased() != "mp4" {
            result = staging.appendingPathComponent("converted-\(UUID().uuidString).mp4")
            var arguments = ["-v", "error", "-nostdin", "-xerror", "-i", input.path,
                             "-map", "0:v:0", "-map", "0:a:0?"]
            arguments += compatibleVideo
                ? ["-c:v", "copy"]
                : ["-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-pix_fmt", "yuv420p",
                   "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2"]
            arguments += compatibleAudio ? ["-c:a", "copy"] : ["-c:a", "aac", "-b:a", "192k"]
            _ = try run(ffmpeg, arguments + ["-movflags", "+faststart", result.path])
        }

        let name = input.deletingPathExtension().lastPathComponent
        var suffix = 1
        while true {
            let filename = suffix == 1 ? "\(name).mp4" : "\(name) (\(suffix)).mp4"
            let destination = directory.appendingPathComponent(filename)
            do {
                try files.moveItem(at: result, to: destination)
                return destination
            } catch let error as CocoaError where error.code == .fileWriteFileExists {
                suffix += 1
            }
        }
    }

    static func supportedExtractors() throws -> [String] {
        var args = ["--ignore-config", "--no-plugin-dirs", "--no-color"]
        if let plugins = Bundle.main.resourceURL?.appendingPathComponent("download-plugins") {
            args += ["--plugin-dirs", plugins.path]
        }
        let output = try run(tool("yt-dlp"), args + ["--list-extractors"])
        return String(decoding: output, as: UTF8.self).split(whereSeparator: \.isNewline)
            .map(String.init).filter { $0 != "generic" && !$0.hasPrefix("WARNING:") && !$0.contains("(CURRENTLY BROKEN)") }
    }

    private static func tool(_ name: String) throws -> URL {
        let paths = ["/opt/homebrew/bin", "/usr/local/bin"]
        if let path = paths.map({ "\($0)/\(name)" }).first(where: FileManager.default.isExecutableFile) {
            return URL(fileURLWithPath: path)
        }
        throw DownloadFailure(message: "找不到 \(name)。请在终端运行 brew install yt-dlp ffmpeg 后重试。")
    }

    private static func run(_ executable: URL, _ arguments: [String]) throws -> Data {
        let process = Process()
        let pipe = Pipe()
        process.executableURL = executable
        process.arguments = arguments
        var environment = ProcessInfo.processInfo.environment
        environment["PATH"] = "/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin"
        environment["PYTHONDONTWRITEBYTECODE"] = "1"
        environment.removeValue(forKey: "YTDLP_NO_PLUGINS")
        process.environment = environment
        process.standardOutput = pipe
        process.standardError = pipe
        process.standardInput = FileHandle.nullDevice
        try process.run()
        let output = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            let text = String(decoding: output, as: UTF8.self)
            if text.contains("find-generic-password failed") || text.contains("no key found") {
                throw DownloadFailure(message: "未能获得浏览器 Cookie 的解密权限。请在本机的钥匙串弹窗中允许访问后重新下载。")
            }
            let lines = String(decoding: output, as: UTF8.self).split(whereSeparator: \.isNewline)
            let reason = lines.last(where: { $0.hasPrefix("ERROR:") }) ?? lines.last
            throw DownloadFailure(message: reason.map(String.init) ?? "\(executable.lastPathComponent) 运行失败。")
        }
        return output
    }
}

@MainActor
final class LinkDownload: ObservableObject {
    @Published var link = ""
    @Published var quality = DownloadQuality.highest
    @Published var downloading = false
    @Published var savedFile: URL?
    @Published var failure: String?

    func start(in directory: URL) {
        guard !downloading else { return }
        savedFile = nil
        guard let url = Downloader.webURL(link) else {
            failure = "未找到视频链接，请粘贴 http:// 或 https:// 链接，或包含链接的分享文字。"
            return
        }
        failure = nil
        downloading = true
        let selectedQuality = quality
        Task {
            defer { downloading = false }
            do {
                savedFile = try await Task.detached(priority: .userInitiated) {
                    try Downloader.download(url, to: directory, cookies: .systemDefault, quality: selectedQuality)
                }.value
            } catch {
                failure = error.localizedDescription
            }
        }
    }
}

private struct VideoDownloaderApp: App {
    @NSApplicationDelegateAdaptor(DesktopAppDelegate.self) private var delegate

    var body: some Scene {
        Window("视频下载器", id: "downloader") {
            DownloaderWindow(service: delegate.weChat)
        }
        .defaultSize(width: 710, height: 445)
        .windowResizability(.contentSize)
    }
}

@main
struct Launcher {
    static func main() {
        let args = CommandLine.arguments
        if args.count == 3, args[1] == "--verify-link" {
            guard let url = Downloader.webURL(args[2]) else {
                FileHandle.standardError.write(Data("无效的视频链接。\n".utf8))
                exit(1)
            }
            print(url.absoluteString)
            return
        }
        if (4...5).contains(args.count), ["--verify-download", "--verify-browser-download"].contains(args[1]) {
            do {
                guard let url = Downloader.webURL(args[2]) else {
                    throw DownloadFailure(message: "无效的视频链接。")
                }
                guard let quality = args.count == 5 ? DownloadQuality(rawValue: args[4]) : .highest else {
                    throw DownloadFailure(message: "无效的画质选项。")
                }
                print(try Downloader.download(url, to: URL(fileURLWithPath: args[3]),
                                              cookies: args[1] == "--verify-browser-download" ? .systemDefault : .none,
                                              quality: quality).path)
            } catch {
                FileHandle.standardError.write(Data("\(error.localizedDescription)\n".utf8))
                exit(1)
            }
            return
        }
        VideoDownloaderApp.main()
    }
}
