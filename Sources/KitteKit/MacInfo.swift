import Foundation
import IOKit.ps

/// Quick facts about this Mac, read directly (no screen, no Terminal), so
/// "how much space is left?" or "how's the battery?" is answered at once.
public enum MacInfo {
    public static func summary(now: Date = Date()) -> String {
        var lines: [String] = []
        let p = ProcessInfo.processInfo
        lines.append("macOS \(p.operatingSystemVersionString)")
        if let model = sysctl("hw.model") { lines.append("Model: \(model)") }
        lines.append("Memory: \(gb(Double(p.physicalMemory))) RAM, \(p.processorCount) CPU cores")
        let home = URL(fileURLWithPath: NSHomeDirectory())
        if let v = try? home.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey, .volumeTotalCapacityKey, .volumeNameKey]),
           let free = v.volumeAvailableCapacityForImportantUsage, let total = v.volumeTotalCapacity {
            lines.append("Disk \"\(v.volumeName ?? "Macintosh HD")\": \(gb(Double(free))) free of \(gb(Double(total)))")
        }
        if let battery = battery() { lines.append(battery) }
        let up = Int(p.systemUptime)
        lines.append("Up for \(up / 86400) d \((up % 86400) / 3600) h \((up % 3600) / 60) min")
        switch p.thermalState {
        case .serious, .critical: lines.append("Thermal state: hot (\(p.thermalState == .critical ? "critical" : "serious"))")
        default: break
        }
        if p.isLowPowerModeEnabled { lines.append("Low Power Mode is on") }
        return lines.joined(separator: "\n")
    }

    static func gb(_ bytes: Double) -> String {
        let g = bytes / 1_000_000_000
        return g >= 100 ? "\(Int(g.rounded())) GB" : String(format: "%.1f GB", g)
    }

    static func sysctl(_ name: String) -> String? {
        var size = 0
        guard sysctlbyname(name, nil, &size, nil, 0) == 0, size > 0 else { return nil }
        var buffer = [CChar](repeating: 0, count: size)
        guard sysctlbyname(name, &buffer, &size, nil, 0) == 0 else { return nil }
        return String(decoding: buffer.prefix { $0 != 0 }.map { UInt8(bitPattern: $0) }, as: UTF8.self)
    }

    static func battery() -> String? {
        guard let blob = IOPSCopyPowerSourcesInfo()?.takeRetainedValue(),
              let list = IOPSCopyPowerSourcesList(blob)?.takeRetainedValue() as? [CFTypeRef] else { return nil }
        for source in list {
            guard let d = IOPSGetPowerSourceDescription(blob, source)?.takeUnretainedValue() as? [String: Any],
                  let cap = d[kIOPSCurrentCapacityKey] as? Int, let max = d[kIOPSMaxCapacityKey] as? Int, max > 0 else { continue }
            let pct = cap * 100 / max
            let charging = (d[kIOPSIsChargingKey] as? Bool) == true
            let onAC = (d[kIOPSPowerSourceStateKey] as? String) == kIOPSACPowerValue
            var s = "Battery: \(pct)%" + (charging ? ", charging" : onAC ? ", on power" : ", on battery")
            if !onAC, let mins = d[kIOPSTimeToEmptyKey] as? Int, mins > 0 { s += ", about \(mins / 60) h \(mins % 60) min left" }
            return s
        }
        return nil
    }
}
