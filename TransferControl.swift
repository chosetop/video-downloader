import Foundation
import Darwin

/// One owner for the active child process, including yt-dlp's merger when it has its own group.
final class TransferControl: @unchecked Sendable {
    private let condition = NSCondition()
    private var process: Process?
    private var paused = false
    private var cancelled = false
    private var committing = false
    private let onProgress: @Sendable (String, Int?, String?) -> Void
    private(set) var thumbnail: String?

    init(onProgress: @escaping @Sendable (String, Int?, String?) -> Void) {
        self.onProgress = onProgress
    }

    func report(_ step: String, _ percent: Int? = nil, title: String? = nil) {
        onProgress(step, percent, title)
    }

    func preview(_ data: Data) {
        guard data.count < 500_000, data.starts(with: [0xff, 0xd8, 0xff]) else { return }
        thumbnail = data.base64EncodedString()
    }

    private func signal(_ code: Int32) {
        guard let process, process.isRunning else { return }
        let pid = process.processIdentifier
        guard pid > 1 else { return }
        let group = getpgid(pid)
        // Never signal the app's group, or a group not led by this exact tool.
        kill(group == pid && group != getpgrp() ? -pid : pid, code)
    }

    @discardableResult
    func setPaused(_ requested: Bool) -> Bool {
        condition.lock()
        defer { condition.unlock() }
        guard !committing && !cancelled && paused != requested else { return false }
        paused = requested
        signal(requested ? SIGSTOP : SIGCONT)
        if !requested { condition.broadcast() }
        return true
    }

    func cancel() {
        condition.lock()
        defer { condition.unlock() }
        guard !committing && !cancelled else { return }
        cancelled = true
        signal(SIGKILL)
        condition.broadcast()
    }

    private func waitForResume() throws {
        while paused && !cancelled { condition.wait() }
        if cancelled { throw CancellationError() }
    }

    func launch(_ child: Process) throws {
        condition.lock()
        defer { condition.unlock() }
        try waitForResume()
        try child.run()
        process = child
    }

    func finishProcess() throws {
        condition.lock()
        defer { condition.unlock() }
        process = nil
        try waitForResume()
    }

    func beginCommit() throws {
        condition.lock()
        defer { condition.unlock() }
        try waitForResume()
        committing = true
    }

    /// Only consume the two explicitly formatted yt-dlp records, never cookie or URL diagnostics.
    func processLine(_ line: Data) {
        guard let text = String(data: line, encoding: .utf8) else { return }
        if text.hasPrefix("PCDL:") {
            let number = text.dropFirst(5).trimmingCharacters(in: .whitespacesAndNewlines
                .union(CharacterSet(charactersIn: "%~")))
            let percent = Double(number).flatMap { $0.isFinite ? Int(min(100, max(0, $0))) : nil }
            report("fetch", percent)
        } else if text.hasPrefix("PCINFO:"),
                  let title = try? JSONDecoder().decode(String.self, from: Data(text.dropFirst(7).utf8)) {
            report("fetch", title: String(title.prefix(300)))
        } else if text == "PCMERGE" {
            report("merge")
        }
    }
}
