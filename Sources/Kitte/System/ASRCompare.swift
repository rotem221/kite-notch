#if KITTE_TEST_HOOKS
import AVFoundation
import Foundation
import Speech

/// Test hook (`--asr-compare <folder>`): runs the old recognizer and the new
/// on-device dictation model on the folder's s1…sN.aiff test clips and writes
/// both transcripts to results.txt. Synthetic test audio only.
enum ASRCompare {
    static func run(folder: String) async {
        var out = ""
        var i = 1
        while FileManager.default.fileExists(atPath: "\(folder)/s\(i).aiff") {
            let url = URL(fileURLWithPath: "\(folder)/s\(i).aiff")
            let ref = (try? String(contentsOfFile: "\(folder)/s\(i).txt", encoding: .utf8))?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            let t0 = Date()
            let o = await old(url)
            let t1 = Date()
            let n = await new(url)
            let t2 = Date()
            out += "REF: \(ref)\nOLD (\(String(format: "%.1f", t1.timeIntervalSince(t0)))s): \(o)\nNEW (\(String(format: "%.1f", t2.timeIntervalSince(t1)))s): \(n)\n\n"
            i += 1
        }
        try? out.write(toFile: "\(folder)/results.txt", atomically: true, encoding: .utf8)
    }

    private static func old(_ url: URL) async -> String {
        await withCheckedContinuation { c in
            guard let r = SFSpeechRecognizer(locale: Locale(identifier: "he-IL")) else { c.resume(returning: "no recognizer"); return }
            let req = SFSpeechURLRecognitionRequest(url: url)
            req.requiresOnDeviceRecognition = true
            req.addsPunctuation = true
            let once = OnceBox()
            r.recognitionTask(with: req) { res, err in
                if let res, res.isFinal { once.fire { c.resume(returning: res.bestTranscription.formattedString) } }
                else if let err { once.fire { c.resume(returning: "ERR \(err.localizedDescription)") } }
            }
        }
    }

    private static func new(_ url: URL) async -> String {
        do {
            let t = DictationTranscriber(locale: Locale(identifier: "he_IL"), preset: .longDictation)
            let a = SpeechAnalyzer(modules: [t])
            let file = try AVAudioFile(forReading: url)
            async let text: String = {
                var s = ""
                for try await r in t.results where r.isFinal { s += String(r.text.characters) }
                return s
            }()
            try await a.start(inputAudioFile: file, finishAfterFile: true)
            return try await text
        } catch { return "ERR \(error)" }
    }
}

final class OnceBox: @unchecked Sendable {
    private var done = false
    private let lock = NSLock()
    func fire(_ f: () -> Void) {
        lock.lock(); defer { lock.unlock() }
        guard !done else { return }
        done = true
        f()
    }
}
#endif
