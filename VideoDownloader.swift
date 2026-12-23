import AppKit
import SwiftUI
import os

private struct DownloadFailure: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

enum DownloadQuality: String, CaseIterable, Sendable {
    case highest = "最高可用"
    case p1080 = "1080p"
    case p720 = "720p"

    var resolution: Int? { Int(rawValue.dropLast()) }

    var format: String {
        guard let resolution else { return "bv*+ba/bv*/b" }
        // Match the short edge. If a site omits dimensions, confirm the size with ffprobe.
        let video = "(bv*[height=\(resolution)][width>=?\(resolution)]/bv*[width=\(resolution)][height>=?\(resolution)]/"
            + "bv*[height<=?0][width>=?\(resolution)]/bv*[width<=?0][height>=?\(resolution)])"
        return "\(video)+ba/\(video)"
    }

    var unavailableMessage: String { tr("此视频没有可用的 {0} 画质，请选「最高可用」或其他画质。", rawValue) }
}

enum Downloader {
    private struct DownloadRecord: Decodable {
        let filepath: String
        let url: String?

        var isXAnimation: Bool {
            guard let url, let source = URL(string: url) else { return false }
            return source.host?.lowercased() == "video.twimg.com" && source.path.hasPrefix("/tweet_video/")
        }
    }

    private static func isXLink(_ url: URL) -> Bool {
        guard let host = url.host?.lowercased() else { return false }
        return ["x.com", "twitter.com"].contains { host == $0 || host.hasSuffix("." + $0) }
    }

    // yt-dlp rejects animated GIFs with /video/1. The post itself selects the first media item.
    // Keep explicit selections of later videos intact.
    static func downloadURL(_ url: URL) -> URL {
        guard isXLink(url),
              url.path.range(of: #"/status/[0-9]+/video/1/?$"#, options: .regularExpression) != nil
        else { return url }
        return url.deletingLastPathComponent().deletingLastPathComponent()
    }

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

    private static let sharedLink = try! NSRegularExpression(
        pattern: #"https?://[^\s<>"“”‘’，。；！、（）【】《》「」]+"#, options: .caseInsensitive)

    static func webURL(_ text: String) -> URL? {
        let text = text.contains("\\") ? text.replacingOccurrences(of: #"\://"#, with: "://") : text
        guard let match = sharedLink.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)),
              let range = Range(match.range, in: text) else { return nil }
        var candidate = text[range].trimmingCharacters(in: CharacterSet(charactersIn: ".,;!"))
        // Count each type once. Share sheets can add many closing brackets.
        for (open, close): (Character, Character) in [("(", ")"), ("[", "]"), ("{", "}")] where candidate.last == close {
            var extra = candidate.reduce(0) { $0 + ($1 == close ? 1 : $1 == open ? -1 : 0) }
            while extra > 0 && candidate.last == close { candidate.removeLast(); extra -= 1 }
        }
        guard let url = URL(string: candidate),
              ["http", "https"].contains(url.scheme?.lowercased() ?? ""),
              let host = url.host, !host.isEmpty,
              url.user == nil, url.password == nil else { return nil }
        return url
    }

    static func download(_ url: URL, to directory: URL, cookies: BrowserCookies = .none,
                         quality: DownloadQuality = .highest, control: TransferControl? = nil) throws -> URL {
        let files = FileManager.default
        let ytDlp = try tool("yt-dlp")
        let ffmpeg = try tool("ffmpeg")
        let ffprobe = try tool("ffprobe")
        guard let plugins = Bundle.main.resourceURL?.appendingPathComponent("download-plugins"),
              files.isReadableFile(atPath: plugins.appendingPathComponent("douyin/yt_dlp_plugins/extractor/douyin.py").path) else {
            throw DownloadFailure(message: tr("缺少视频解析组件，请重新安装视频下载器。"))
        }
        try files.createDirectory(at: directory, withIntermediateDirectories: true)
        let staging = directory.appendingPathComponent(".video-download-\(UUID().uuidString)")
        try files.createDirectory(at: staging, withIntermediateDirectories: false,
                                  attributes: [.posixPermissions: 0o700])
        defer { try? files.removeItem(at: staging) }

        // A GIF has only one source size, independent of the video quality picker.
        let format = quality.format + #"/b*[url^="https://video.twimg.com/tweet_video/"]"#
        let manifest = staging.appendingPathComponent("result.jsonl")
        func fetch(_ source: BrowserCookies) throws {
            let cookieArguments = try source.arguments()
            let progress = control == nil ? ["--no-progress"] : [
                "--newline", "--progress", "--progress-delta", "0.2",
                "--progress-template", "download:PCDL:%(progress._percent_str)s",
                "--print", "before_dl:PCINFO:%(title)j", "--print", "post_process:PCMERGE"
            ]
            _ = try run(ytDlp, [
                "--ignore-config", "--no-playlist", "--playlist-items", "1",
                "--no-simulate", "--no-color", "--no-mtime",
                "--socket-timeout", "20", "--ffmpeg-location", ffmpeg.path,
                "--format", format, "--format-sort-force",
                "--format-sort", "res,quality,lang,fps,hdr:12,vcodec:h264,acodec:aac",
                "-P", staging.path,
                "-o", "%(title).140B [%(id).40B].%(ext)s",
                "--print-to-file", "after_move:%(.{filepath,url})j", manifest.path,
             ] + progress + cookieArguments + ["--plugin-dirs", plugins.path, "--", downloadURL(url).absoluteString],
                control: control, listen: true)
        }
        do {
            // Public posts work without opening the browser keychain.
            if cookies == .systemDefault && isXLink(url) {
                do { try fetch(.none) }
                catch let error as DownloadFailure where
                    ["login", "log in", "sign in", "authentication", "--cookies", "http error 401"]
                        .contains(where: { error.message.lowercased().contains($0) }) {
                    control?.report("auth")
                    try fetch(cookies)
                }
            } else {
                try fetch(cookies)
            }
        } catch let error as DownloadFailure where error.message.contains("Fresh cookies") {
            throw DownloadFailure(message: cookies == .none
                ? tr("抖音拒绝了请求。请在系统默认浏览器中打开并播放这条视频后重试。")
                : tr("抖音仍拒绝了请求。请在系统默认浏览器中打开并播放这条视频、完成网页验证后重试；若仍失败，可能是 yt-dlp 的抖音解析兼容问题。"))
        } catch let error as DownloadFailure where quality.resolution != nil &&
            error.message.contains("Requested format is not available") {
            throw DownloadFailure(message: quality.unavailableMessage)
        }

        guard let record = try? JSONDecoder().decode(DownloadRecord.self, from: Data(contentsOf: manifest)) else {
            throw DownloadFailure(message: tr("下载完成后没有找到视频文件。请确认链接指向一条具体作品。"))
        }
        let input = URL(fileURLWithPath: record.filepath).resolvingSymlinksInPath()
        guard input.deletingLastPathComponent().path == staging.resolvingSymlinksInPath().path,
              try input.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile == true else {
            throw DownloadFailure(message: tr("下载结果的文件路径无效。"))
        }

        control?.report("check")
        let metadata = try run(ffprobe, [
            "-v", "error", "-show_entries", "stream=codec_type,codec_name,pix_fmt,width,height",
            "-of", "json", input.path,
        ], control: control)
        let media = try JSONDecoder().decode(Media.self, from: metadata)
        guard let video = media.streams.first(where: { $0.codec_type == "video" }) else {
            throw DownloadFailure(message: tr("这个链接只提供了音频，找不到视频画面。"))
        }
        let audio = media.streams.first { $0.codec_type == "audio" }
        let isGIF = record.isXAnimation && audio == nil
        if !isGIF, let resolution = quality.resolution, min(video.width ?? 0, video.height ?? 0) != resolution {
            throw DownloadFailure(message: quality.unavailableMessage)
        }
        let compatibleVideo = video.codec_name == "h264" && video.pix_fmt == "yuv420p"
        let compatibleAudio = audio == nil || audio?.codec_name == "aac"
        var result = input
        if isGIF {
            control?.report("gif")
            result = try makeGIF(input, ffmpeg: ffmpeg, longEdge: max(video.width ?? 0, video.height ?? 0),
                                 control: control)
        } else if !compatibleVideo || !compatibleAudio || input.pathExtension.lowercased() != "mp4" {
            control?.report("convert")
            result = staging.appendingPathComponent("converted-\(UUID().uuidString).mp4")
            // Limit the frames in flight for 4K transcodes. Leave stream copies and smaller files alone.
            let large = !compatibleVideo && max(video.width ?? 0, video.height ?? 0) >= 3840
            var arguments = ["-v", "error", "-nostdin", "-xerror"]
            if large { arguments += ["-threads", "4", "-filter_threads", "4"] }
            arguments += ["-i", input.path, "-map", "0:v:0", "-map", "0:a:0?"]
            arguments += compatibleVideo
                ? ["-c:v", "copy"]
                : ["-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-pix_fmt", "yuv420p",
                   "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2"]
            if large {
                let threads = min(10, ProcessInfo.processInfo.activeProcessorCount)
                arguments += ["-x264-params", "sync-lookahead=1:threads=\(threads)"]
            }
            arguments += compatibleAudio ? ["-c:a", "copy"] : ["-c:a", "aac", "-b:a", "192k"]
            _ = try run(ffmpeg, arguments + ["-movflags", "+faststart", result.path], control: control)
        }

        if let control {
            // Read only the locally produced video. A missing preview must not fail the download.
            if let jpeg = try? run(ffmpeg, [
                "-nostdin", "-v", "error", "-threads", "1", "-filter_threads", "1", "-i", result.path, "-frames:v", "1",
                "-vf", "scale=640:400:force_original_aspect_ratio=decrease", "-q:v", "3",
                "-c:v", "mjpeg", "-f", "image2pipe", "pipe:1"
            ], control: control) { control.preview(jpeg) }
            try control.beginCommit()
        }
        let name = input.deletingPathExtension().lastPathComponent
        let ext = isGIF ? "gif" : "mp4"
        var suffix = 1
        while true {
            let filename = suffix == 1 ? "\(name).\(ext)" : "\(name) (\(suffix)).\(ext)"
            let destination = directory.appendingPathComponent(filename)
            do {
                try files.moveItem(at: result, to: destination)
                return destination
            } catch let error as CocoaError where error.code == .fileWriteFileExists {
                suffix += 1
            }
        }
    }

    static func makeGIF(_ input: URL, ffmpeg: URL, longEdge: Int, control: TransferControl? = nil) throws -> URL {
        let limit = 5_000_000
        let staging = input.deletingLastPathComponent()
        let palette = staging.appendingPathComponent("palette.png")
        let output = staging.appendingPathComponent("animation.gif")
        let args = ["-v", "error", "-nostdin", "-xerror", "-y", "-threads", "1", "-filter_threads", "1",
                    "-filter_complex_threads", "1", "-i", input.path]
        var edge = longEdge
        for attempt in 0..<9 {
            let colors = attempt == 0 ? 256 : 128
            let filter = edge == longEdge ? "null"
                : "scale=\(edge):\(edge):force_original_aspect_ratio=decrease:flags=lanczos"
            // Separate passes avoid buffering every decoded frame while building the palette.
            _ = try run(ffmpeg, args + ["-vf", "\(filter),palettegen=max_colors=\(colors)",
                                         "-frames:v", "1", palette.path], control: control)
            _ = try run(ffmpeg, args + ["-i", palette.path, "-filter_complex",
                "[0:v:0]\(filter)[v];[v][1:v]paletteuse=dither=none:diff_mode=rectangle",
                "-loop", "0", output.path], control: control)
            guard let bytes = try output.resourceValues(forKeys: [.fileSizeKey]).fileSize, bytes > 0 else {
                throw DownloadFailure(message: tr("GIF 转换失败，未生成有效文件。"))
            }
            if bytes < limit { return output }
            // Keep every frame. Reduce the palette first, then estimate the next size by pixel area.
            if attempt > 0 {
                if edge <= 32 { break }
                let ratio = min(0.9, max(0.5, sqrt(Double(limit) / Double(bytes)) * 0.96))
                edge = max(32, Int(Double(edge) * ratio))
            }
        }
        throw DownloadFailure(message: tr("无法将这条动图压缩到 5 MB 以内。"))
    }

    // Only cache a successful list, invalidate on yt-dlp updates or symlink changes.
    private static let catalog = OSAllocatedUnfairLock(initialState: (path: "", date: Date.distantPast, items: [String]()))

    static func supportedExtractors() throws -> [String] {
        let exe = try tool("yt-dlp").resolvingSymlinksInPath()
        let modified = try? exe.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate
        if let hit = catalog.withLock({ $0.path == exe.path && $0.date == modified ? $0.items : nil }) { return hit }
        var args = ["--ignore-config", "--no-plugin-dirs", "--no-color"]
        if let plugins = Bundle.main.resourceURL?.appendingPathComponent("download-plugins") {
            args += ["--plugin-dirs", plugins.path]
        }
        let output = try run(exe, args + ["--list-extractors"])
        let items = String(decoding: output, as: UTF8.self).split(whereSeparator: \.isNewline)
            .map(String.init).filter { $0 != "generic" && !$0.hasPrefix("WARNING:") && !$0.contains("(CURRENTLY BROKEN)") }
        let names = Set(items).sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
        if let modified, !names.isEmpty { catalog.withLock { $0 = (exe.path, modified, names) } }
        return names
    }

    private static func tool(_ name: String) throws -> URL {
        let paths = ["/opt/homebrew/bin", "/usr/local/bin"]
        if let path = paths.map({ "\($0)/\(name)" }).first(where: FileManager.default.isExecutableFile) {
            return URL(fileURLWithPath: path)
        }
        throw DownloadFailure(message: tr("找不到 {0}。请在终端运行 brew install yt-dlp ffmpeg 后重试。", name))
    }

    private static func run(_ executable: URL, _ arguments: [String],
                            control: TransferControl? = nil, listen: Bool = false) throws -> Data {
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
        if let control { try control.launch(process) } else { try process.run() }
        var output = Data()
        if let control, listen {
            var pending = Data()
            while true {
                let block = pipe.fileHandleForReading.availableData
                if block.isEmpty { break }
                output.append(block)
                if output.count > 65536 { output = Data(output.suffix(65536)) }
                pending.append(block)
                while let newline = pending.firstIndex(of: 10) {
                    control.processLine(Data(pending[..<newline]))
                    pending.removeSubrange(...newline)
                }
                if pending.count > 65536 { pending = Data() }
            }
        } else {
            output = pipe.fileHandleForReading.readDataToEndOfFile()
        }
        process.waitUntilExit()
        try control?.finishProcess()
        guard process.terminationStatus == 0 else {
            let text = String(decoding: output, as: UTF8.self)
            if text.contains("find-generic-password failed") || text.contains("no key found") {
                throw DownloadFailure(message: tr("未能获得浏览器 Cookie 的解密权限。请在本机的钥匙串弹窗中允许访问后重新下载。"))
            }
            let lines = text.split(whereSeparator: \.isNewline)
            let reason = lines.last(where: { $0.hasPrefix("ERROR:") }) ?? lines.last
            throw DownloadFailure(message: reason.map(String.init) ?? tr("{0} 运行失败。", executable.lastPathComponent))
        }
        return output
    }
}

private struct VideoDownloaderApp: App {
    @NSApplicationDelegateAdaptor(DesktopAppDelegate.self) private var delegate

    var body: some Scene {
        Window(Text(tr("视频下载器")), id: "downloader") {
            ThemedWindow()
        }
        .windowStyle(.hiddenTitleBar)
        .defaultSize(width: 920, height: 620)
        .windowResizability(.contentSize)
    }
}

@main
struct Launcher {
    static func main() {
        let args = CommandLine.arguments
        if args.count == 3, args[1] == "--verify-link" {
            guard let url = Downloader.webURL(args[2]) else {
                FileHandle.standardError.write(Data((tr("无效的视频链接。") + "\n").utf8))
                exit(1)
            }
            print(url.absoluteString)
            return
        }
        if (4...5).contains(args.count), ["--verify-download", "--verify-browser-download"].contains(args[1]) {
            do {
                guard let url = Downloader.webURL(args[2]) else {
                    throw DownloadFailure(message: tr("无效的视频链接。"))
                }
                guard let quality = args.count == 5 ? DownloadQuality(rawValue: args[4]) : .highest else {
                    throw DownloadFailure(message: tr("无效的画质选项。"))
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
