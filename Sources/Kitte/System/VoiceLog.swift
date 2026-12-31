import Foundation
import KitteKit

/// A small timestamped log of what was heard and done with it
/// (~/Library/Application Support/Kite/voice.log), for checking timing:
/// when a request started relative to when the user stopped talking.
enum VoiceLog {
    static let url: URL = {
        #if KITTE_TEST_HOOKS
        // A test run can write to its own file (synthetic speech only).
        if let path = ProcessInfo.processInfo.environment["KITTE_VOICE_LOG"], !path.isEmpty {
            return URL(fileURLWithPath: path)
        }
        #endif
        let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Kite")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir.appendingPathComponent("voice.log")
    }()

    private static let formatter: DateFormatter = {
        let f = DateFormatter()
        f.dateFormat = "HH:mm:ss.SSS"
        return f
    }()

    /// Full text in the log only when turned on by hand
    /// (defaults write app.kitenotch.kite VoiceDebug -bool YES).
    static var debug: Bool { UserDefaults.standard.bool(forKey: "VoiceDebug") }
    static func said(_ text: String) -> String { LogPrivacy.spoken(text, debug: debug) }
    static func described(_ value: Any) -> String { LogPrivacy.described(value, debug: debug) }

    private static var lines = 0
    private static var waiting = Data()
    private static let atQuit: Void = { atexit { if Thread.isMainThread { MainActor.assumeIsolated { VoiceLog.flush() } } } }()

    /// Past 5 MB the log moves aside and a new one starts; one older file is
    /// kept (all of them with: defaults write app.kitenotch.kite KeepVoiceLog -bool YES).
    private static func rotate() {
        let files = FileManager.default
        guard let size = try? files.attributesOfItem(atPath: url.path)[.size] as? Int, size > 5_000_000 else { return }
        let keepAll = UserDefaults.standard.bool(forKey: "KeepVoiceLog")
        let name = keepAll ? "voice-\(Int(Date().timeIntervalSince1970)).log" : "voice-previous.log"
        let old = url.deletingLastPathComponent().appendingPathComponent(name)
        if !keepAll { try? files.removeItem(at: old) }
        try? files.moveItem(at: url, to: old)
    }

    /// The lines go to the file together, a second after the first of them: each write costs the
    /// disk a whole block, and one for every line came to two gigabytes in a day of talk.
    static func write(_ line: String) {
        _ = atQuit
        if waiting.isEmpty {
            Task {
                try? await Task.sleep(for: .seconds(1))
                flush()
            }
        }
        waiting.append(Data((formatter.string(from: Date()) + "  " + line + "\n").utf8))
        lines += 1
    }

    private static var checked = -500

    static func flush() {
        guard !waiting.isEmpty else { return }
        let data = waiting
        waiting = Data()
        if lines - checked >= 500 {
            checked = lines
            rotate()
            // Only this user reads it.
            if !FileManager.default.fileExists(atPath: url.path) { FileManager.default.createFile(atPath: url.path, contents: nil) }
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
        }
        if let handle = try? FileHandle(forWritingTo: url) {
            defer { try? handle.close() }
            _ = try? handle.seekToEnd()
            try? handle.write(contentsOf: data)
        } else {
            try? data.write(to: url)
        }
    }
}
