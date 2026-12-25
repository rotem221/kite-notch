import AppKit
import CoreAudio

/// Which other apps are recording from a microphone right now (a FaceTime,
/// Zoom or Meet call…). Core Audio process objects, macOS 14 and later.
enum MicUsage {
    /// App names (helpers count as their app), without Kitte and system daemons.
    static func otherAppsUsingInput() -> [String] {
        let system = AudioObjectID(kAudioObjectSystemObject)
        var address = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyProcessObjectList,
                                                 mScope: kAudioObjectPropertyScopeGlobal,
                                                 mElement: kAudioObjectPropertyElementMain)
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(system, &address, 0, nil, &size) == noErr, size > 0 else { return [] }
        var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(system, &address, 0, nil, &size, &ids) == noErr else { return [] }

        let me = getpid()
        var names: [String] = []
        for id in ids {
            var running: UInt32 = 0
            var s = UInt32(MemoryLayout<UInt32>.size)
            var a = AudioObjectPropertyAddress(mSelector: kAudioProcessPropertyIsRunningInput,
                                               mScope: kAudioObjectPropertyScopeGlobal,
                                               mElement: kAudioObjectPropertyElementMain)
            guard AudioObjectGetPropertyData(id, &a, 0, nil, &s, &running) == noErr, running != 0 else { continue }
            var pid: pid_t = 0
            s = UInt32(MemoryLayout<pid_t>.size)
            a.mSelector = kAudioProcessPropertyPID
            guard AudioObjectGetPropertyData(id, &a, 0, nil, &s, &pid) == noErr, pid != me else { continue }
            guard let name = appName(for: pid), !names.contains(name) else { continue }
            names.append(name)
        }
        return names
    }

    /// The app a process belongs to (outermost .app in its path), only for
    /// apps in an Applications folder: system daemons (Siri's listener…) are left out.
    private static func appName(for pid: pid_t) -> String? {
        guard let app = NSRunningApplication(processIdentifier: pid) else { return nil }
        guard app.bundleIdentifier != Bundle.main.bundleIdentifier else { return nil }
        guard let path = (app.bundleURL ?? app.executableURL)?.path else { return nil }
        let home = NSHomeDirectory()
        guard path.hasPrefix("/Applications/") || path.hasPrefix("/System/Applications/") || path.hasPrefix(home + "/Applications/") else { return nil }
        if let range = path.range(of: ".app/") ?? path.range(of: ".app", options: .backwards) {
            let bundle = String(path[..<range.lowerBound])
            return (bundle as NSString).lastPathComponent
        }
        return app.localizedName
    }
}
