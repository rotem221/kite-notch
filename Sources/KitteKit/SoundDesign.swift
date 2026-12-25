import Foundation

/// Kitte's interface sounds, made in code (no audio files): one soft voice that
/// swells in instead of striking, a few notes of D major, and a small room
/// around them.
public enum InterfaceSound: CaseIterable, Sendable {
    /// Kitte opens, or its bubble does.
    case open
    case close
    /// A request is finished: two notes going up, like a check mark.
    case done
    case error
    /// The microphone is on.
    case listen
    /// Kitte waits for the user: an approval, or a question.
    case wait

    /// (frequency Hz, start s, gain)
    var notes: [(frequency: Double, start: Double, gain: Double)] {
        switch self {
        case .open: [(293.7, 0, 0.7), (440, 0.08, 0.7), (740, 0.2, 0.5)]
        case .close: [(740, 0, 0.4), (440, 0.12, 0.7), (293.7, 0.24, 0.8)]
        case .done: [(587.3, 0, 0.7), (880, 0.14, 0.8)]
        case .error: [(293.7, 0, 0.9), (246.9, 0.22, 0.9)]
        case .listen: [(587.3, 0, 1)]
        case .wait: [(440, 0, 0.8), (659.3, 0.25, 0.8)]
        }
    }

    /// How loud the loudest tenth of a second is (RMS): the more a sound asks
    /// for attention, the louder.
    public var loudness: Double {
        switch self {
        case .open, .error: 0.06
        case .close: 0.05
        case .done: 0.08
        case .listen: 0.032
        case .wait: 0.075
        }
    }
}

public enum SoundDesign {
    public static let sampleRate = 44_100

    /// The voice: overtones (ratio, gain, decay per second), a slow attack.
    private static let partials: [(ratio: Double, gain: Double, decay: Double)] = [(1, 1, 2.6), (2, 0.1, 4), (3, 0.02, 6)]
    private static let attack = 0.09
    private static let detune = 0.0012
    /// How long the last note rings, and how long the end fades.
    private static let ring = 2.6
    private static let fade = 0.4

    /// Left and right, starting and ending in silence.
    public static func samples(for sound: InterfaceSound) -> (left: [Double], right: [Double]) {
        let rate = Double(sampleRate)
        let notes = sound.notes
        let count = Int(((notes.map(\.start).max() ?? 0) + ring) * rate)
        var left = [Double](repeating: 0, count: count)
        var right = left

        // Each overtone sounds twice, a hair apart in pitch and place: a wide, soft tone.
        for (index, note) in notes.enumerated() {
            let first = Int(note.start * rate)
            let pan = index % 2 == 1 ? 0.12 : -0.12
            for partial in partials {
                for side in [-1.0, 1.0] {
                    let step = 2 * Double.pi * note.frequency * partial.ratio * (1 + side * detune) / rate
                    let gain = note.gain * partial.gain * 0.5
                    let toLeft = gain * (1 - side * 0.3 - pan), toRight = gain * (1 + side * 0.3 + pan)
                    for i in 0..<(count - first) {
                        let t = Double(i) / rate
                        let rise = min(1, t / attack)
                        let value = rise * rise * (3 - 2 * rise) * exp(-partial.decay * t) * sin(step * Double(i))
                        left[first + i] += toLeft * value
                        right[first + i] += toRight * value
                    }
                }
            }
        }

        addRoom(&left, &right)

        let loudest = loudestRMS(left, right)
        let scale = loudest > 0 ? sound.loudness / loudest : 0
        for i in 0..<count {
            let end = min(1, Double(count - 1 - i) / (fade * rate)) * scale
            left[i] *= end
            right[i] *= end
        }
        return (left, right)
    }

    /// A small reverb: four delays that feed each other, darker with every pass.
    private static func addRoom(_ left: inout [Double], _ right: inout [Double]) {
        let lengths = [1557, 1867, 2203, 2533]
        let feedback = 0.8, brightness = 0.32, wet = 0.5
        var delays = lengths.map { [Double](repeating: 0, count: $0) }
        var smooth = [0.0, 0, 0, 0], out = smooth
        for i in left.indices {
            for j in 0..<4 { out[j] = delays[j][i % lengths[j]] }
            let half = (out[0] + out[1] + out[2] + out[3]) / 2
            let input = (left[i] + right[i]) / 2
            for j in 0..<4 {
                smooth[j] += brightness * ((out[j] - half) * feedback + input - smooth[j])
                delays[j][i % lengths[j]] = smooth[j]
            }
            left[i] += wet * (out[0] - out[2])
            right[i] += wet * (out[1] - out[3])
        }
    }

    /// The RMS of the loudest tenth of a second.
    static func loudestRMS(_ left: [Double], _ right: [Double]) -> Double {
        let window = sampleRate / 10
        var loudest = 0.0
        for start in stride(from: 0, to: left.count - window, by: window / 2) {
            var energy = 0.0
            for i in start..<(start + window) { energy += (left[i] * left[i] + right[i] * right[i]) / 2 }
            loudest = max(loudest, (energy / Double(window)).squareRoot())
        }
        return loudest
    }

    /// A 16-bit stereo WAV file, in memory.
    public static func wav(for sound: InterfaceSound) -> Data {
        let (left, right) = samples(for: sound)
        var data = Data(capacity: 44 + left.count * 4)
        func put<T: FixedWidthInteger>(_ value: T) { withUnsafeBytes(of: value.littleEndian) { data.append(contentsOf: $0) } }
        data.append(contentsOf: "RIFF".utf8); put(UInt32(36 + left.count * 4))
        data.append(contentsOf: "WAVEfmt ".utf8)
        put(UInt32(16)); put(UInt16(1)); put(UInt16(2))
        put(UInt32(sampleRate)); put(UInt32(sampleRate * 4))
        put(UInt16(4)); put(UInt16(16))
        data.append(contentsOf: "data".utf8); put(UInt32(left.count * 4))
        for i in left.indices {
            put(Int16(max(-1, min(1, left[i])) * Double(Int16.max)))
            put(Int16(max(-1, min(1, right[i])) * Double(Int16.max)))
        }
        return data
    }
}
