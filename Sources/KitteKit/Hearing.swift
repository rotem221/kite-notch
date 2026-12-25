import Foundation

/// One clear voice out of a microphone with several channels. While another
/// app has the microphone in call mode, macOS hands over the raw microphones
/// (three on a MacBook), quieter, and some may be silent: the speech
/// recognizer gets no words from that.
public struct MicMix: Sendable {
    public private(set) var channel = 0
    /// How loud the loudest lately was, dB. Falls very slowly, so the room
    /// stays as far below a voice as it was.
    private var loud = -48.0
    private var levels: [Double] = []

    public init() {}

    /// The channel to use for a buffer with these levels (dB), and how much
    /// louder to make it. One channel is left as it is.
    public mutating func next(levels now: [Double], seconds: Double) -> (channel: Int, gain: Float) {
        guard now.count > 1 else { channel = 0; return (0, 1) }
        if levels.count != now.count { levels = now; channel = now.indices.max { now[$0] < now[$1] } ?? 0 }
        for i in now.indices { levels[i] += (now[i] - levels[i]) * 0.2 }
        // Another one only when it is clearly better: a switch is a small click.
        if let best = levels.indices.max(by: { levels[$0] < levels[$1] }), levels[best] > levels[channel] + 6 { channel = best }
        loud = max(now[channel], loud - 0.2 * seconds)
        let up = min(20, max(0, -28 - loud))
        return (channel, Float(pow(10, up / 20)))
    }
}

/// Why nothing is heard although the microphone is open.
public enum HearingTrouble: Equatable, Sendable {
    /// Nothing at all comes from the microphone.
    case silent
    /// A voice comes in and no words come out.
    case noWords
    /// The microphone does not open: another app has it, or it is changing.
    case notOpening
    /// Words came before; now there is a voice and no words, over a loud room.
    case noise
    /// The same in a quiet room: far from the microphone, or another app in it.
    case faint

    /// `peak` is the loudest since the microphone opened (dB), `voice` the
    /// seconds of voice since then, `words` whether any words came.
    public static func now(open: Double, peak: Double, voice: Double, words: Bool) -> HearingTrouble? {
        guard !words, open >= 4 else { return nil }
        if peak < -90 { return .silent }
        return voice >= 5 ? .noWords : nil
    }

    /// Later on. `voice` is the seconds of voice since the last words, `room`
    /// the level between words (dB). Said to Kitte it is told soon; a video or
    /// people in the room take much longer.
    public static func later(voice: Double, toKitte: Bool, room: Double) -> HearingTrouble? {
        guard voice >= (toKitte ? 4 : 15) else { return nil }
        return isLoud(room) ? .noise : .faint
    }

    /// Louder than a fan or a quiet street.
    public static func isLoud(_ room: Double) -> Bool { room > -42 }
}
