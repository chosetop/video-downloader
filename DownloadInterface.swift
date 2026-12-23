import AppKit
import SwiftUI

@MainActor
final class DownloadFolder: ObservableObject {
    private static let preference = "downloadDirectoryPath"
    @Published private var path = UserDefaults.standard.string(forKey: preference) ?? "" {
        didSet { UserDefaults.standard.set(path, forKey: Self.preference) }
    }
    @Published var problem: String?
    var url: URL { path.isEmpty ? .downloadsDirectory : URL(fileURLWithPath: path, isDirectory: true) }

    func choose(onSelection: (() -> Void)? = nil) {
        let picker = NSOpenPanel()
        picker.title = tr("选择下载位置")
        picker.prompt = tr("选择文件夹")
        picker.canChooseFiles = false
        picker.canChooseDirectories = true
        picker.canCreateDirectories = true
        picker.directoryURL = url
        let finish: (NSApplication.ModalResponse) -> Void = { response in
            guard response == .OK, let selected = picker.url else { return }
            self.path = selected.path
            self.problem = nil
            onSelection?()
        }
        if let window = NSApp.keyWindow { picker.beginSheetModal(for: window, completionHandler: finish) }
        else { picker.begin(completionHandler: finish) }
    }

    func withWritableDirectory(_ perform: (URL) -> Void) {
        let target = url, files = FileManager.default
        problem = nil
        if target.standardizedFileURL == URL.downloadsDirectory.standardizedFileURL {
            do { try files.createDirectory(at: target, withIntermediateDirectories: true) }
            catch { problem = error.localizedDescription; return }
        }
        var isDirectory: ObjCBool = false
        guard files.fileExists(atPath: target.path, isDirectory: &isDirectory),
              isDirectory.boolValue, files.isWritableFile(atPath: target.path) else {
            problem = tr("无法写入「{0}」。请检查文件夹权限或重新选择下载位置。", target.path)
            return
        }
        perform(target)
    }
}

private struct FolderRow: View {
    @ObservedObject var folder: DownloadFolder
    var body: some View {
        HStack {
            Label(tr("保存到"), systemImage: "folder")
            Text((folder.url.path as NSString).abbreviatingWithTildeInPath)
                .lineLimit(1).truncationMode(.middle).foregroundStyle(.secondary).help(folder.url.path)
            Spacer()
            Button(tr("更改…")) { folder.choose() }.accessibilityLabel(tr("更改下载位置"))
        }
    }
}

// Only instantiated if the bundled interface cannot load. The session owns both views' downloads.
struct DownloaderWindow: View {
    @ObservedObject var session: ThemeSession
    @ObservedObject var folder: DownloadFolder
    @Environment(\.colorScheme) private var scheme
    @State private var link = ""
    @State private var quality = 0
    @FocusState private var focused: Bool
    static let marks = ["dark", "light"].map {
        Bundle.main.url(forResource: "PiCode-" + $0, withExtension: "png", subdirectory: "Interface")
            .flatMap(NSImage.init(contentsOf:))
    }

    var body: some View {
        let dark = scheme == .dark
        let empty = link.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        let start = { if !empty { session.start(link, quality) } }
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                if let mark = Self.marks[dark ? 1 : 0] {
                    Image(nsImage: mark).resizable().scaledToFit().frame(width: 110).accessibilityLabel("PiCode.ai")
                } else { Text("PiCode.ai").bold() }
                Spacer()
                Button(session.language == "en" ? "中文" : "English") {
                    session.save(key: "lang", value: session.language == "en" ? "zh" : "en")
                }
                Button { session.save(key: "scheme", value: dark ? "light" : "dark") } label: {
                    Image(systemName: dark ? "sun.max" : "moon")
                }.accessibilityLabel(dark ? tr("切换为浅色主题") : tr("切换为深色主题"))
            }
            Text(tr("下载视频")).font(.title.bold())
            Text(tr("视频保存为 MP4，X 动图自动存为 5 MB 以内的 GIF。")).foregroundStyle(.secondary)
            Group {
                HStack {
                    TextField(tr("粘贴作品链接或分享文字"), text: $link)
                        .focused($focused).accessibilityLabel(tr("视频链接")).onSubmit(start)
                    Button(tr("粘贴")) {
                        focused = true
                        if let text = NSPasteboard.general.string(forType: .string),
                           !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                            link = text.split(whereSeparator: \.isNewline).joined(separator: " ")
                        } else { session.issue = tr("剪贴板里没有文字。请先复制视频链接。") }
                    }.help(tr("从剪贴板粘贴视频链接"))
                }
                FolderRow(folder: folder)
                HStack {
                    Picker(tr("画质"), selection: $quality) {
                        ForEach(DownloadQuality.allCases.indices, id: \.self) { i in
                            Text(tr(DownloadQuality.allCases[i].rawValue)).tag(i)
                        }
                    }.fixedSize()
                    Spacer()
                    if session.busy { ProgressView().controlSize(.small) }
                    Button(tr(session.busy ? "正在下载…" : "开始下载"), action: start)
                        .buttonStyle(.borderedProminent).disabled(empty)
                }
            }.disabled(session.busy)
            if let message = session.issue {
                Text(message).foregroundStyle(.red).textSelection(.enabled).lineLimit(3).help(message)
            } else if let file = session.latest {
                HStack {
                    Label(tr("下载完成"), systemImage: "checkmark.circle")
                    Text(file.lastPathComponent).lineLimit(1).truncationMode(.middle).help(file.lastPathComponent)
                    Spacer()
                    Button(tr("显示文件")) { session.reveal() }.accessibilityLabel(tr("在 Finder 中显示下载文件"))
                }
            }
            Button(tr("支持平台")) { session.showSites = true }.buttonStyle(.link)
        }
        .padding(30).frame(minWidth: 580, idealWidth: 710, minHeight: 440, idealHeight: 490)
        .onAppear { focused = true }
        .onChange(of: link) { _ in session.clearResult() }
        .onChange(of: quality) { _ in session.issue = nil }
        .onChange(of: session.language) { _ in session.issue = nil }
        .alert(tr("下载位置不可用"), isPresented: Binding(get: { folder.problem != nil }, set: { if !$0 { folder.problem = nil } })) {
            Button(tr("更改位置…")) { folder.choose() }
            Button(tr("取消"), role: .cancel) {}
        } message: { Text(folder.problem ?? "") }
    }
}

struct PlatformsSheet: View {
    private struct Row: Identifiable {
        let id: String
        let label: String
        let key: String
    }
    @Environment(\.dismiss) private var dismiss
    @State private var rows: [Row]?
    @State private var search = ""
    @State private var error: String?
    private static let aliases: [String: String] = {
        guard let url = Bundle.main.url(forResource: "platforms", withExtension: "tsv"),
              let data = try? String(contentsOf: url, encoding: .utf8) else { return [:] }
        return data.split(whereSeparator: \.isNewline).reduce(into: [:]) { result, line in
            let fields = line.split(separator: "\t", maxSplits: 1)
            if fields.count == 2 { result[fields[0].lowercased()] = String(fields[1]) }
        }
    }()

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text(tr("支持平台")).font(.title2.bold())
                Spacer()
                Button(tr("完成")) { dismiss() }.keyboardShortcut(.cancelAction)
            }
            Text(tr("搜索可下载的平台。部分作品需要登录。")).font(.callout).foregroundStyle(.secondary)
            TextField(tr("搜索平台，如 B站、抖音、YouTube"), text: $search).accessibilityLabel(tr("搜索支持平台"))
            if let error { Text(error).foregroundStyle(.red) }
            else if let rows {
                let term = search.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: " ", with: "").lowercased()
                let matches = term.isEmpty ? rows : rows.filter { $0.key.contains(term) }
                if matches.isEmpty { Text(tr("没有匹配的平台")).foregroundStyle(.secondary) }
                List(matches) { row in
                    HStack {
                        Text(row.label)
                        Spacer()
                        if row.label.lowercased() != row.id.lowercased() {
                            Text(row.id).font(.caption).foregroundStyle(.secondary)
                        }
                    }
                }.listStyle(.plain)
            } else { ProgressView(tr("正在读取平台…")) }
            Spacer(minLength: 0)
        }
        .padding(22).frame(width: 480, height: 450)
        .task {
            do {
                let aliases = Self.aliases
                rows = try await Task.detached(priority: .userInitiated) {
                    var preferred = [Row](), other = [Row]()
                    for name in try Downloader.supportedExtractors() {
                        let id = name.lowercased(), alias = aliases[id]
                        let label = alias.map { tr($0) } ?? name
                        let key = alias == nil ? id : id + "\n" + label.lowercased()
                        let row = Row(id: name, label: label, key: key.replacingOccurrences(of: " ", with: ""))
                        if alias == nil { other.append(row) } else { preferred.append(row) }
                    }
                    return preferred + other
                }.value
                if rows?.isEmpty == true { error = tr("当前 yt-dlp 未返回解析器列表。") }
            } catch { self.error = error.localizedDescription }
        }
    }
}

#if CHANNELS
// Keep the optional service controls available for development without starting the service.
struct WeChatWindow: View {
    @ObservedObject var service: WeChatService
    @ObservedObject var folder: DownloadFolder
    @State private var launchProblem: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("微信视频号").font(.title)
            FolderRow(folder: folder)
            HStack {
                Text(service.status.rawValue)
                Spacer()
                if service.status == .starting || service.status == .stopping { ProgressView().controlSize(.small) }
                if service.status == .stopped {
                    if service.installed {
                        Button("启动服务") { folder.withWritableDirectory { service.start(downloadDirectory: $0) } }
                    } else {
                        Link("获取下载组件", destination: URL(string: "https://github.com/ltaoo/wx_channels_download/releases")!)
                    }
                } else if service.status != .stopping {
                    Button("停止服务") { launchProblem = nil; service.stop() }
                }
                if service.status == .running {
                    Button("打开微信") {
                        guard let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.tencent.xinWeChat") else {
                            launchProblem = "未找到电脑版微信。安装后即可打开视频号。"
                            return
                        }
                        launchProblem = nil
                        NSWorkspace.shared.openApplication(at: app, configuration: .init())
                    }
                }
            }
            if let problem = service.error ?? launchProblem { Text(problem).foregroundStyle(.red).textSelection(.enabled) }
            if service.status == .running {
                Text(service.connection?.rawValue ?? "打开微信左侧的「视频号」，播放一条视频。用完后请停止服务。")
                Button(service.checkingConnection ? "正在检查…" : "检查连接") {
                    Task { await service.checkConnection() }
                }.disabled(service.checkingConnection)
                if let connection = service.connection, connection != .connected {
                    Link("下载按钮排查", destination: URL(string: "https://ltaoo.github.io/wx_channels_download/faq/button_inject_failed.html")!)
                }
            } else if service.status == .stopped {
                Text(service.installed ? "服务会临时使用系统代理。首次启动可能需要授权证书。" : "安装下载组件后，就可以从电脑版微信保存视频。")
            }
            if let active = service.activeDirectory, active.standardizedFileURL != folder.url.standardizedFileURL {
                Text("服务正保存到 \(active.path)。重启服务后会使用新位置。").textSelection(.enabled)
            }
        }.padding(24)
    }
}
#endif
