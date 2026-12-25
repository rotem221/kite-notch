import Foundation

/// What Kitte tells its brain (the instructions with the memory, a request) is
/// not put on the command line, where any program on the Mac could read it. It
/// goes in a file that only the user may open, deleted as soon as it was read.
nonisolated enum PrivatePrompt {
    static func write(_ text: String, in folder: URL) -> URL? {
        let place = folder.appendingPathComponent("prompts", isDirectory: true)
        let files = FileManager.default
        try? files.createDirectory(at: place, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        // Left by a Kitte that was closed before its brain read them.
        for old in (try? files.contentsOfDirectory(at: place, includingPropertiesForKeys: [.contentModificationDateKey])) ?? [] {
            if let made = try? old.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate, made.timeIntervalSinceNow < -3600 { drop(old) }
        }
        let file = place.appendingPathComponent(UUID().uuidString)
        return files.createFile(atPath: file.path, contents: Data(text.utf8), attributes: [.posixPermissions: 0o600]) ? file : nil
    }

    /// The same flags, with the instructions in a file.
    static func hidden(_ arguments: [String], in folder: URL) -> (arguments: [String], file: URL?) {
        guard let i = arguments.firstIndex(of: "--system-prompt"), i + 1 < arguments.count, let file = write(arguments[i + 1], in: folder) else { return (arguments, nil) }
        var out = arguments
        out[i] = "--system-prompt-file"
        out[i + 1] = file.path
        return (out, file)
    }

    static func drop(_ file: URL?) {
        if let file { try? FileManager.default.removeItem(at: file) }
    }
}

/// True the first time only.
nonisolated final class Once: @unchecked Sendable {
    private let lock = NSLock()
    private var taken = false
    func take() -> Bool { lock.withLock { defer { taken = true }; return !taken } }
}
