import Foundation

/// How an utterance sounded: average loudness of the speech (dBFS) and the
/// recognizer's average pitch feature. nil when not measured.
public struct SpeechProfile: Sendable, Equatable, Codable {
    public var level: Double?
    public var pitch: Double?
    public init(level: Double? = nil, pitch: Double? = nil) {
        self.level = level
        self.pitch = pitch
    }
}

/// Learns, from the user's own answers to "בשבילי?", which words and which
/// way of speaking (loudness, pitch) mean "I'm talking to Kitte". A small
/// naive-Bayes model kept on this Mac (addressee.json). It decides only when
/// it has seen enough and is clearly sure; otherwise Kitte keeps asking.
public struct AddressLearning: Codable, Sendable, Equatable {
    public static let fileName = "addressee.json"

    struct Gauss: Codable, Sendable, Equatable {
        var n = 0
        var mean = 0.0
        var m2 = 0.0
        mutating func add(_ x: Double) {
            n += 1
            let d = x - mean
            mean += d / Double(n)
            m2 += d * (x - mean)
        }
        var variance: Double { n > 1 ? max(m2 / Double(n - 1), 1e-3) : 1 }
        func logPDF(_ x: Double) -> Double {
            let v = variance
            return -0.5 * log(2 * .pi * v) - (x - mean) * (x - mean) / (2 * v)
        }
    }

    var yesWords: [String: Int] = [:]
    var noWords: [String: Int] = [:]
    public private(set) var yesCount = 0
    public private(set) var noCount = 0
    var yesLevel = Gauss(), noLevel = Gauss()
    var yesPitch = Gauss(), noPitch = Gauss()

    public init() {}

    public var examples: Int { yesCount + noCount }

    public mutating func learn(_ text: String, profile: SpeechProfile, addressed: Bool) {
        for w in Memory.keywords(text) {
            if addressed { yesWords[w, default: 0] += 1 } else { noWords[w, default: 0] += 1 }
        }
        if addressed { yesCount += 1 } else { noCount += 1 }
        if let l = profile.level { if addressed { yesLevel.add(l) } else { noLevel.add(l) } }
        if let p = profile.pitch { if addressed { yesPitch.add(p) } else { noPitch.add(p) } }
    }

    /// log(P(addressed) / P(not)) for this utterance; nil until there are at
    /// least 3 answers of each kind.
    public func logOdds(_ text: String, profile: SpeechProfile) -> Double? {
        guard yesCount >= 3, noCount >= 3 else { return nil }
        var odds = log(Double(yesCount) / Double(noCount))
        let vocab = Double(Set(yesWords.keys).union(noWords.keys).count + 1)
        let yesTotal = Double(yesWords.values.reduce(0, +)), noTotal = Double(noWords.values.reduce(0, +))
        // Only words seen before say something: counting new ones made every
        // long sentence look like the side with fewer examples.
        for w in Memory.keywords(text) where yesWords[w] != nil || noWords[w] != nil {
            odds += log((Double(yesWords[w] ?? 0) + 1) / (yesTotal + vocab))
            odds -= log((Double(noWords[w] ?? 0) + 1) / (noTotal + vocab))
        }
        // The voice: how loud (near the microphone, facing it) and how pitched.
        if let l = profile.level, yesLevel.n >= 3, noLevel.n >= 3 {
            odds += max(-3, min(3, yesLevel.logPDF(l) - noLevel.logPDF(l)))
        }
        if let p = profile.pitch, yesPitch.n >= 3, noPitch.n >= 3 {
            odds += max(-2, min(2, yesPitch.logPDF(p) - noPitch.logPDF(p)))
        }
        return odds
    }

    /// What to do with an utterance Kitte was unsure about: true = act,
    /// false = ignore, nil = still ask.
    public func settle(_ text: String, profile: SpeechProfile, threshold: Double = 2.5) -> Bool? {
        guard let o = logOdds(text, profile: profile) else { return nil }
        if o >= threshold { return true }
        if o <= -threshold { return false }
        return nil
    }
}
