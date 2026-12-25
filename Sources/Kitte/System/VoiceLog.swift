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

    static func write(_ line: String) {
        if lines % 500 == 0 {
            rotate()
            // Only this user reads it.
            if !FileManager.default.fileExists(atPath: url.path) { FileManager.default.createFile(atPath: url.path, contents: nil) }
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
        }
        lines += 1
        let text = formatter.string(from: Date()) + "  " + line + "\n"
        guard let data = text.data(using: .utf8) else { return }
        if let handle = try? FileHandle(forWritingTo: url) {
            defer { try? handle.close() }
            _ = try? handle.seekToEnd()
            try? handle.write(contentsOf: data)
        } else {
            try? data.write(to: url)
        }
    }
}
