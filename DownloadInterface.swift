import AppKit
import SwiftUI

struct WeChatWindow: View {
    @ObservedObject var service: WeChatService
    @ObservedObject var folder: DownloadFolder
    @State private var weChatError: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 20) {
            PanelHeading(title: "微信视频号", subtitle: "从电脑版微信保存视频号作品。")
            VStack(alignment: .leading, spacing: 14) {
                FolderRow(folder: folder)
                Rectangle().fill(Brand.border).frame(height: 1)
                HStack(spacing: 9) {
                    if service.status == .starting || service.status == .stopping {
                        ProgressView().controlSize(.small)
                    } else {
                        Circle().fill(service.status == .running ? Brand.success : Brand.secondary)
                            .frame(width: 7, height: 7).accessibilityHidden(true)
                    }
                    Text(service.status.rawValue).font(.body.weight(.medium))
                    Spacer()
                    actions
                }
                serviceDetails
            }
            .panelSurface()

            if let active = service.activeDirectory, active.standardizedFileURL != folder.url.standardizedFileURL {
                Text("服务正保存到 \(active.path)。重启服务后会使用新位置。")
                    .font(.callout).foregroundStyle(Brand.secondary).textSelection(.enabled)
            }
        }
        .workspace()
    }

    @ViewBuilder
    private var actions: some View {
        switch service.status {
        case .stopped:
            if service.installed {
                Button("启动服务") { folder.withWritableDirectory { service.start(downloadDirectory: $0) } }
                    .buttonStyle(PrimaryStyle())
            } else {
                Link("获取下载组件", destination: URL(string: "https://github.com/ltaoo/wx_channels_download/releases")!)
            }
        case .starting, .running:
            Button("停止服务") {
                weChatError = nil
                service.stop()
            }
            .buttonStyle(SecondaryStyle())
            if service.status == .running {
                Button("打开微信") {
                    guard let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.tencent.xinWeChat") else {
                        weChatError = "未找到电脑版微信。安装后即可打开视频号。"
                        return
                    }
                    weChatError = nil
                    NSWorkspace.shared.openApplication(at: app, configuration: .init())
                }
                .buttonStyle(PrimaryStyle())
            }
        case .stopping:
            EmptyView()
        }
    }

    @ViewBuilder
    private var serviceDetails: some View {
        if let error = service.error ?? weChatError {
            Label(error, systemImage: "exclamationmark.circle")
                .font(.callout).foregroundStyle(Brand.orange).textSelection(.enabled)
        } else if !service.installed {
            Text("安装下载组件后，就可以从电脑版微信保存视频。")
                .font(.callout).foregroundStyle(Brand.secondary)
        } else if service.status == .running {
            VStack(alignment: .leading, spacing: 8) {
                Text(service.connection?.rawValue ?? "打开微信左侧的「视频号」，播放一条视频。用完后请停止服务。")
                    .font(.callout).foregroundStyle(Brand.secondary)
                HStack(spacing: 14) {
                    Button(service.checkingConnection ? "正在检查…" : "检查连接") {
                        Task { await service.checkConnection() }
                    }
                    .buttonStyle(.link)
                    .disabled(service.checkingConnection)
                    if let connection = service.connection, connection != .connected {
                        Link("下载按钮排查", destination: URL(string: "https://ltaoo.github.io/wx_channels_download/faq/button_inject_failed.html")!)
                    }
                }
            }
        } else if service.status == .stopped {
            Text("服务会临时使用系统代理。首次启动可能需要授权证书。")
                .font(.callout).foregroundStyle(Brand.secondary)
        }
    }
}

private enum Brand {
    static let surface = color(0xFAF8F7, 0x181818)
    static let paper = color(0xFFFFFF, 0x222220)
    static let field = color(0xFFFFFF, 0x191919)
    static let ink = color(0x242C39, 0xF2F2F2)
    static let secondary = color(0x645B57, 0xC3C0BD)
    static let border = color(0xE7DFDA, 0x3D3C38)
    static let selected = color(0xF3E9E5, 0x302622)
    static let orange = color(0xB4482E, 0xFF9A72)
    static let button = color(0xB4482E, 0xF75614)
    static let buttonText = color(0xFFFFFF, 0x1C100B)
    static let success = color(0x216553, 0x9BDBBC)
    static let successBackground = color(0xEAF5EF, 0x203329)
    static let errorBackground = color(0xF7F0EC, 0x2B211D)

    private static func color(_ light: UInt32, _ dark: UInt32) -> Color {
        Color(nsColor: NSColor(name: nil) { appearance in
            let value = appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? dark : light
            return NSColor(srgbRed: CGFloat(value >> 16) / 255, green: CGFloat((value >> 8) & 255) / 255,
                           blue: CGFloat(value & 255) / 255, alpha: 1)
        })
    }
}

private extension View {
    func workspace() -> some View {
        frame(maxWidth: 624, alignment: .leading)
            .padding(.horizontal, 26)
            .padding(.vertical, 24)
            .frame(maxWidth: .infinity)
    }

    func panelSurface() -> some View {
        padding(18)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Brand.paper, in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(Brand.border).allowsHitTesting(false))
    }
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
        HStack(spacing: 9) {
            Text("保存到").font(.body.weight(.medium))
            Image(systemName: "folder").foregroundStyle(Brand.secondary).accessibilityHidden(true)
            Text((folder.url.path as NSString).abbreviatingWithTildeInPath)
                .foregroundStyle(Brand.secondary)
                .lineLimit(1).truncationMode(.middle)
                .help(folder.url.path)
            Spacer(minLength: 4)
            Button("更改…") { folder.choose() }
                .buttonStyle(SecondaryStyle())
                .accessibilityLabel("更改下载位置")
        }
    }
}

private struct PanelHeading: View {
    let title: String
    let subtitle: String

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(title).font(.system(size: 29, weight: .semibold))
                .accessibilityAddTraits(.isHeader)
            Text(subtitle).foregroundStyle(Brand.secondary)
        }
    }
}

private struct PrimaryStyle: ButtonStyle {
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label.padding(.horizontal, 16).padding(.vertical, 9)
            .font(.body.weight(.semibold))
            .foregroundStyle(enabled ? Brand.buttonText : Brand.secondary)
            .background(enabled ? Brand.button : Brand.selected, in: RoundedRectangle(cornerRadius: 7))
            .opacity(configuration.isPressed ? 0.8 : 1)
    }
}

private struct SecondaryStyle: ButtonStyle {
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.callout.weight(.medium))
            .foregroundStyle(enabled ? Brand.ink : Brand.secondary)
            .padding(.horizontal, 10).padding(.vertical, 6)
            .background(configuration.isPressed ? Brand.selected : Brand.paper, in: RoundedRectangle(cornerRadius: 6))
            .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(Brand.border).allowsHitTesting(false))
    }
}

private struct LinksPanel: View {
    @ObservedObject var download: LinkDownload
    @ObservedObject var folder: DownloadFolder
    @FocusState private var focused: Bool
    @State private var showingPlatforms = false

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            PanelHeading(title: "下载视频", subtitle: "视频保存为 MP4，X 动图自动存为 5 MB 以内的 GIF。")
            VStack(alignment: .leading, spacing: 14) {
                VStack(alignment: .leading, spacing: 7) {
                    Text("视频链接").font(.body.weight(.medium))
                    HStack(spacing: 8) {
                        HStack(spacing: 8) {
                            Image(systemName: "link").foregroundStyle(Brand.secondary).accessibilityHidden(true)
                            TextField("粘贴作品链接或分享文字", text: $download.link)
                                .textFieldStyle(.plain).focused($focused)
                                .accessibilityLabel("视频链接")
                                .onSubmit(start)
                        }
                        .padding(.horizontal, 11).frame(height: 38)
                        .background(Brand.field, in: RoundedRectangle(cornerRadius: 8))
                        .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(focused ? Brand.orange : Brand.border)
                            .allowsHitTesting(false))
                        Button("粘贴", action: paste)
                            .buttonStyle(SecondaryStyle())
                            .help("从剪贴板粘贴视频链接")
                    }
                    .disabled(download.downloading)
                }
                FolderRow(folder: folder).disabled(download.downloading)
                Rectangle().fill(Brand.border).frame(height: 1)
                HStack {
                    Picker("画质", selection: $download.quality) {
                        ForEach(DownloadQuality.allCases, id: \.self) { quality in
                            Text(quality.rawValue).tag(quality)
                        }
                    }
                    .pickerStyle(.menu)
                    .fixedSize()
                    .disabled(download.downloading)
                    Spacer()
                    Button(action: start) {
                        if download.downloading {
                            HStack(spacing: 6) {
                                ProgressView().controlSize(.small)
                                Text("正在下载…")
                            }
                        } else {
                            Label("开始下载", systemImage: "arrow.down.to.line")
                        }
                    }
                    .buttonStyle(PrimaryStyle())
                    .disabled(download.downloading || download.link.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }
            }
            .panelSurface()

            result

            Button("支持平台") { showingPlatforms = true }
                .buttonStyle(.plain)
                .foregroundStyle(Brand.orange)
        }
        .workspace()
        .onAppear { focused = !download.downloading }
        .onChange(of: download.link) { _ in
            download.savedFile = nil
            download.failure = nil
        }
        .onChange(of: download.quality) { _ in download.failure = nil }
        .sheet(isPresented: $showingPlatforms) { PlatformsSheet() }
    }

    @ViewBuilder
    private var result: some View {
        if let error = download.failure {
            Label(error, systemImage: "exclamationmark.circle.fill")
                .font(.callout).foregroundStyle(Brand.orange)
                .textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                .padding(11).frame(maxWidth: .infinity, alignment: .leading)
                .background(Brand.errorBackground, in: RoundedRectangle(cornerRadius: 8))
        } else if let file = download.savedFile {
            HStack(spacing: 9) {
                Image(systemName: "checkmark.circle.fill")
                    .foregroundStyle(Brand.success).accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Text("下载完成").font(.callout.weight(.semibold)).foregroundStyle(Brand.success)
                    Text(file.lastPathComponent).font(.callout).foregroundStyle(Brand.secondary)
                        .lineLimit(1).truncationMode(.middle).help(file.lastPathComponent)
                }
                Spacer()
                Button("显示文件") { NSWorkspace.shared.activateFileViewerSelecting([file]) }
                    .buttonStyle(SecondaryStyle())
                    .accessibilityLabel("在 Finder 中显示下载文件")
            }
            .padding(11)
            .background(Brand.successBackground, in: RoundedRectangle(cornerRadius: 8))
        }
    }

    private func paste() {
        focused = true
        guard let text = NSPasteboard.general.string(forType: .string),
              !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            download.failure = "剪贴板里没有文字。请先复制视频链接。"
            return
        }
        download.failure = nil
        download.link = text.split(whereSeparator: \.isNewline).joined(separator: " ")
    }

    private func start() {
        guard !download.downloading, !download.link.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
        folder.withWritableDirectory { download.start(in: $0) }
    }
}

struct DownloaderWindow: View {
    @ObservedObject var service: WeChatService
    @StateObject private var download = LinkDownload()
    @StateObject private var folder = DownloadFolder()
    @AppStorage("appearance") private var appearance = ""
    @State private var page = Page.links

    private enum Page: String, CaseIterable {
        case links = "链接下载"
        case wechat = "微信视频号"

        var symbol: String { self == .links ? "link" : "play.rectangle" }
    }

    private var preferredScheme: ColorScheme? {
        switch appearance {
        case "light": return .light
        case "dark": return .dark
        default: return nil
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            Navigation(page: $page, appearance: $appearance)
            Rectangle().fill(Brand.border).frame(height: 1)
            ScrollView {
                if page == .links {
                    LinksPanel(download: download, folder: folder)
                } else {
                    WeChatWindow(service: service, folder: folder)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .frame(minWidth: 580, idealWidth: 710, maxWidth: 980, minHeight: 368, idealHeight: 445, maxHeight: 780)
        .background(Brand.surface).foregroundStyle(Brand.ink)
        .preferredColorScheme(preferredScheme).tint(Brand.orange)
        .alert("下载位置不可用", isPresented: Binding(get: { folder.problem != nil },
                                               set: { if !$0 { folder.problem = nil } })) {
            Button("更改位置…") { folder.choose() }
            Button("取消", role: .cancel) {}
        } message: { Text(folder.problem ?? "") }
    }

    private struct Navigation: View {
        @Binding var page: Page
        @Binding var appearance: String
        @Environment(\.colorScheme) private var scheme

        var body: some View {
            HStack(spacing: 14) {
                logo.frame(width: 118, alignment: .leading)
                Spacer(minLength: 0)
                HStack(spacing: 3) {
                    ForEach(Page.allCases, id: \.self) { item in
                        Button {
                            page = item
                        } label: {
                            Label(item.rawValue, systemImage: item.symbol)
                                .font(.callout.weight(.medium))
                                .padding(.horizontal, 12).padding(.vertical, 6)
                                .foregroundStyle(page == item ? Brand.orange : Brand.secondary)
                                .background(page == item ? Brand.selected : .clear, in: Capsule())
                                .contentShape(Capsule())
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(page == item ? .isSelected : [])
                    }
                }
                .padding(3)
                .background(Brand.paper, in: Capsule())
                .overlay(Capsule().strokeBorder(Brand.border).allowsHitTesting(false))
                Spacer(minLength: 0)
                appearanceButton.frame(width: 118, alignment: .trailing)
            }
            .padding(.horizontal, 24)
            .padding(.vertical, 11)
        }

        private var logo: some View {
            let name = scheme == .dark ? "PingCodeAI" : "PingCodeAI-Light"
            return Group {
                if let image = Bundle.main.image(forResource: name) {
                    Image(nsImage: image).resizable().scaledToFit().frame(width: 110)
                        .accessibilityLabel("PingCode AI")
                } else {
                    Text("PingCode AI").font(.callout.weight(.semibold))
                }
            }
        }

        private var appearanceButton: some View {
            let isDark = scheme == .dark
            let label = isDark ? "切换为浅色主题" : "切换为深色主题"
            return Button {
                appearance = isDark ? "light" : "dark"
            } label: {
                Image(systemName: isDark ? "sun.max" : "moon")
                    .font(.system(size: 15, weight: .medium))
                    .foregroundStyle(Brand.orange)
                    .frame(width: 32, height: 32)
                    .background(Brand.selected, in: RoundedRectangle(cornerRadius: 7))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(label)
            .help(label)
        }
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
            Text("搜索可下载的平台。部分作品需要登录。")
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
        .background(Brand.surface).foregroundStyle(Brand.ink)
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
