import AppKit
import SwiftUI

struct WeChatWindow: View {
    @ObservedObject var service: WeChatService

    @ObservedObject var folder: DownloadFolder

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            PanelHeading(title: "微信视频号", subtitle: "先启动服务，再从电脑版微信左侧打开「视频号」。")
            FolderRow(folder: folder)
            if let active = service.activeDirectory, active != folder.url {
                Text("本次服务保存到 " + active.path + "。重新启动服务后使用新位置。")
                    .font(.callout).foregroundStyle(Brand.secondary).textSelection(.enabled)
            }

            HStack(spacing: 8) {
                if service.status == .starting || service.status == .stopping {
                    ProgressView().controlSize(.small)
                } else {
                    Circle().fill(service.status == .running ? Brand.turquoise : Color.secondary)
                        .frame(width: 8, height: 8).accessibilityHidden(true)
                }
                Text(service.status.rawValue).font(.subheadline.weight(.medium))
                Spacer()
                if service.status == .stopped {
                    Button("启动服务") { folder.withWritableDirectory { service.start(downloadDirectory: $0) } }
                        .buttonStyle(PrimaryStyle())
                        .disabled(!service.installed)
                } else {
                    Button("停止服务") { service.stop() }
                        .disabled(service.status == .stopping)
                }
                Button("打开微信") {
                    if let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.tencent.xinWeChat") {
                        NSWorkspace.shared.openApplication(at: app, configuration: .init())
                    }
                }
                .disabled(service.status != .running)
                if service.status == .running {
                    Button("检查连接") { Task { await service.checkConnection() } }
                        .disabled(service.checkingConnection)
                }
            }

            Divider()
            if let error = service.error {
                Text(error).font(.callout).foregroundStyle(.red).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
            } else if !service.installed {
                Link("需要先安装微信视频号下载组件", destination: URL(string: "https://github.com/ltaoo/wx_channels_download/releases")!)
            } else if service.status == .running, let connection = service.connection {
                Text(connection.rawValue).font(.callout).fixedSize(horizontal: false, vertical: true)
                if connection != .connected {
                    Link("没有下载按钮的排查说明", destination: URL(string: "https://ltaoo.github.io/wx_channels_download/faq/button_inject_failed.html")!)
                }
            } else {
                Text("运行时会临时启用系统代理，首次启动可能需要 macOS 证书授权。用完请停止服务。")
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(28)
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

private enum Brand {
    static let rail = Color(red: 0.098, green: 0.090, blue: 0.082)
    static let surface = Color(red: 0.141, green: 0.129, blue: 0.122)
    static let field = Color(red: 0.106, green: 0.098, blue: 0.090)
    static let ink = Color(red: 0.965, green: 0.937, blue: 0.898)
    static let secondary = Color(red: 0.757, green: 0.722, blue: 0.671)
    static let border = Color(red: 0.286, green: 0.259, blue: 0.235)
    static let orange = Color(red: 1, green: 0.412, blue: 0.251)
    static let turquoise = Color(red: 0.329, green: 0.808, blue: 0.855)
    static let selected = Color(red: 0.251, green: 0.161, blue: 0.125)
}

@MainActor
final class DownloadFolder: ObservableObject {
    private static let preference = "downloadDirectoryPath"
    @Published private var path = UserDefaults.standard.string(forKey: preference) ?? "" {
        didSet { UserDefaults.standard.set(path, forKey: Self.preference) }
    }
    @Published var problem: String?

    var url: URL {
        path.isEmpty ? .downloadsDirectory : URL(fileURLWithPath: path, isDirectory: true)
    }

    func choose() {
        let picker = NSOpenPanel()
        picker.title = "选择下载位置"
        picker.prompt = "选择文件夹"
        picker.canChooseFiles = false
        picker.canChooseDirectories = true
        picker.canCreateDirectories = true
        picker.allowsMultipleSelection = false
        picker.directoryURL = url
        let finish: (NSApplication.ModalResponse) -> Void = { response in
            if response == .OK, let selected = picker.url {
                self.path = selected.path
            }
        }
        if let window = NSApp.keyWindow {
            picker.beginSheetModal(for: window, completionHandler: finish)
        } else {
            picker.begin(completionHandler: finish)
        }
    }

    func withWritableDirectory(_ perform: (URL) -> Void) {
        let target = url
        let files = FileManager.default
        if target.standardizedFileURL == URL.downloadsDirectory.standardizedFileURL {
            do {
                try files.createDirectory(at: target, withIntermediateDirectories: true)
            } catch {
                problem = error.localizedDescription
                return
            }
        }
        var isDirectory: ObjCBool = false
        guard files.fileExists(atPath: target.path, isDirectory: &isDirectory),
              isDirectory.boolValue, files.isWritableFile(atPath: target.path) else {
            problem = "无法写入「" + target.path + "」。请检查文件夹权限或重新选择下载位置。"
            return
        }
        perform(target)
    }
}

private struct FolderRow: View {
    @ObservedObject var folder: DownloadFolder

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "folder").foregroundStyle(Brand.turquoise)
            Text("保存到")
            Text((folder.url.path as NSString).abbreviatingWithTildeInPath)
                .lineLimit(1).truncationMode(.middle)
                .help(folder.url.path)
            Spacer(minLength: 8)
            Button("更改…") { folder.choose() }
                .accessibilityLabel("更改下载位置")
        }
        .foregroundStyle(Brand.secondary)
    }
}

private struct PanelHeading: View {
    let title: String
    let subtitle: String

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(title).font(.system(size: 30, weight: .bold))
            Text(subtitle).foregroundStyle(Brand.secondary)
        }
    }
}

private struct PrimaryStyle: ButtonStyle {
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label.padding(.horizontal, 14).padding(.vertical, 8)
            .font(.body.weight(.semibold))
            .foregroundStyle(enabled ? Brand.field : Brand.secondary)
            .background(enabled ? Brand.orange : Brand.selected, in: RoundedRectangle(cornerRadius: 7))
            .opacity(configuration.isPressed ? 0.82 : 1)
    }
}

private struct LinksPanel: View {
    @ObservedObject var download: LinkDownload
    @ObservedObject var folder: DownloadFolder
    @FocusState private var focused: Bool
    @State private var showingPlatforms = false

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            PanelHeading(title: "链接下载", subtitle: "粘贴作品链接或分享文字，保存为 MP4。")
            VStack(alignment: .leading, spacing: 7) {
                Text("视频链接").font(.body.weight(.medium))
                HStack {
                    Image(systemName: "link").foregroundStyle(Brand.secondary)
                    TextField("https://…", text: $download.link)
                        .textFieldStyle(.plain).focused($focused)
                        .accessibilityLabel("视频链接")
                        .onSubmit(start)
                }
                .padding(.horizontal, 12).frame(height: 41)
                .background(Brand.field, in: RoundedRectangle(cornerRadius: 7))
                .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(focused ? Brand.turquoise : Brand.border))
                .disabled(download.downloading)
            }
            FolderRow(folder: folder)
            Picker("画质", selection: $download.quality) {
                ForEach(DownloadQuality.allCases, id: \.self) { quality in
                    Text(quality.rawValue).tag(quality)
                }
            }
            .pickerStyle(.menu)
            .fixedSize()
            .disabled(download.downloading)
            Button(action: start) {
                Label("下载视频", systemImage: "arrow.down.to.line")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(PrimaryStyle())
            .disabled(download.downloading || download.link.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            Divider()
            Group {
                if download.downloading {
                    HStack {
                        ProgressView().controlSize(.small)
                        Text("正在下载并检查播放格式…")
                    }
                } else if let file = download.savedFile {
                    HStack {
                        Image(systemName: "checkmark.circle.fill").foregroundStyle(Brand.turquoise)
                        Text(file.lastPathComponent).lineLimit(1).truncationMode(.middle)
                        Spacer()
                        Button("在 Finder 中显示") { NSWorkspace.shared.activateFileViewerSelecting([file]) }
                    }
                } else if let error = download.failure {
                    Label(error, systemImage: "exclamationmark.triangle")
                        .foregroundStyle(Brand.orange).textSelection(.enabled)
                }
            }
            .font(.callout).foregroundStyle(Brand.secondary)
            HStack {
                Text("由 yt-dlp 解析").font(.callout).foregroundStyle(Brand.secondary)
                Button("查看支持平台") { showingPlatforms = true }
                    .buttonStyle(.link)
            }
            .font(.callout).foregroundStyle(Brand.secondary)
        }
        .padding(28)
        .onAppear { focused = true }
        .sheet(isPresented: $showingPlatforms) { PlatformsSheet() }
    }

    private func start() {
        folder.withWritableDirectory { download.start(in: $0) }
    }
}

struct DownloaderWindow: View {
    @ObservedObject var service: WeChatService
    @StateObject private var download = LinkDownload()
    @StateObject private var folder = DownloadFolder()
    @State private var page = Page.links
    @State private var showingCredits = false

    private enum Page: String, CaseIterable {
        case links = "链接下载"
        case wechat = "微信视频号"

        var symbol: String { self == .links ? "link" : "play.rectangle" }
    }

    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 5) {
                if let logo = Bundle.main.image(forResource: "PingCodeAI") {
                    Image(nsImage: logo).resizable().scaledToFit().frame(width: 120)
                        .blendMode(.lighten)
                        .accessibilityLabel("PingCode AI")
                        .padding(.leading, 4).padding(.bottom, 18)
                }
                ForEach(Page.allCases, id: \.self) { item in
                    Button {
                        page = item
                    } label: {
                        Label(item.rawValue, systemImage: item.symbol)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(10)
                            .foregroundStyle(page == item ? Brand.orange : Brand.secondary)
                            .background(page == item ? Brand.selected : .clear, in: RoundedRectangle(cornerRadius: 7))
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(page == item ? .isSelected : [])
                }
                Spacer()
                Button {
                    showingCredits = true
                } label: {
                    Label("开源致谢", systemImage: "info.circle")
                        .foregroundStyle(Brand.secondary).padding(10)
                }
                .buttonStyle(.plain).padding(.bottom, 12)
            }
            .padding(.horizontal, 12).padding(.top, 24)
            .frame(width: 156)
            .background(Brand.rail)
            Divider()
            ScrollView {
                if page == .links {
                    LinksPanel(download: download, folder: folder)
                } else {
                    WeChatWindow(service: service, folder: folder)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .frame(minWidth: 640, idealWidth: 718, maxWidth: 980, minHeight: 394, idealHeight: 408, maxHeight: 780)
        .background(Brand.surface).foregroundStyle(Brand.ink)
        .preferredColorScheme(.dark).tint(Brand.orange)
        .sheet(isPresented: $showingCredits) { CreditsSheet() }
        .alert("下载位置不可用", isPresented: Binding(get: { folder.problem != nil },
                                               set: { if !$0 { folder.problem = nil } })) {
            Button("更改位置…") { folder.choose() }
            Button("取消", role: .cancel) {}
        } message: { Text(folder.problem ?? "") }
    }
}

private struct PlatformsSheet: View {
    @Environment(\.dismiss) private var dismiss
    @State private var names: [String] = []
    @State private var search = ""
    @State private var error: String?
    @State private var loading = true
    private let aliases: [String: String] = {
        guard let url = Bundle.main.url(forResource: "platforms", withExtension: "tsv"),
              let data = try? String(contentsOf: url, encoding: .utf8) else { return [:] }
        return data.split(whereSeparator: \.isNewline).reduce(into: [:]) { result, line in
            let fields = line.split(separator: "\t", maxSplits: 1)
            if fields.count == 2 { result[fields[0].lowercased()] = String(fields[1]) }
        }
    }()

    private func label(_ name: String) -> String {
        aliases[name.lowercased()] ?? name
    }

    private var filtered: [String] {
        let term = search.trimmingCharacters(in: .whitespacesAndNewlines)
        return names.filter { term.isEmpty || label($0).replacingOccurrences(of: " ", with: "").localizedCaseInsensitiveContains(term.replacingOccurrences(of: " ", with: "")) || $0.localizedCaseInsensitiveContains(term) }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("支持平台").font(.title2.bold())
                Spacer()
                Button("完成") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            Text("来自本机 yt-dlp 的解析器列表。一个平台可能有多个入口，部分作品需要登录。")
                .font(.callout).foregroundStyle(Brand.secondary)
            TextField("搜索平台，如 B站、抖音、YouTube", text: $search)
                .accessibilityLabel("搜索支持平台")
            if loading { ProgressView("正在读取平台…") }
            else if let error { Text(error).foregroundStyle(Brand.orange) }
            else if filtered.isEmpty { Text("没有匹配的平台").foregroundStyle(Brand.secondary) }
            else {
                List(filtered, id: \.self) { name in
                    HStack {
                        Text(label(name))
                        Spacer()
                        if label(name) != name { Text(name).font(.caption).foregroundStyle(Brand.secondary) }
                    }
                }.listStyle(.plain)
            }
            Spacer(minLength: 0)
        }
        .padding(22).frame(width: 480, height: 450)
        .background(Brand.surface).foregroundStyle(Brand.ink).preferredColorScheme(.dark)
        .task {
            do {
                let list = try await Task.detached(priority: .userInitiated) { try Downloader.supportedExtractors() }.value
                names = Array(Set(list)).sorted {
                    let a = aliases[$0.lowercased()] != nil, b = aliases[$1.lowercased()] != nil
                    return a == b ? $0.localizedCaseInsensitiveCompare($1) == .orderedAscending : a
                }
                if names.isEmpty { error = "当前 yt-dlp 未返回解析器列表。" }
            } catch { self.error = error.localizedDescription }
            loading = false
        }
    }
}


private struct CreditsSheet: View {
    private struct Project: Decodable {
        let platform, name, purpose, license: String
        let github, licenseURL: URL
    }

    @Environment(\.dismiss) private var dismiss
    private let projects: [Project] = {
        guard let url = Bundle.main.url(forResource: "credits", withExtension: "json"),
              let data = try? Data(contentsOf: url),
              let items = try? JSONDecoder().decode([Project].self, from: data) else { return [] }
        return items.filter { $0.platform == "all" || $0.platform == "mac" }
    }()

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("开源致谢").font(.title2.bold())
                Spacer()
                Button("完成") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            if projects.isEmpty { Text("无法载入组件清单。") }
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    ForEach(projects, id: \.name) { project in
                        Divider()
                        Text(project.name).font(.headline)
                        Text(project.purpose).foregroundStyle(Brand.secondary)
                        HStack(spacing: 18) {
                            Link("GitHub", destination: project.github)
                                .accessibilityLabel(project.name + " GitHub")
                            Link(project.license, destination: project.licenseURL)
                                .accessibilityLabel(project.name + " 许可证 " + project.license)
                        }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
        .padding(22).frame(width: 475, height: 425)
        .background(Brand.surface).foregroundStyle(Brand.ink)
        .preferredColorScheme(.dark).tint(Brand.orange)
    }
}
