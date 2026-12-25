import AVFoundation
import Foundation
import Observation
import Speech
import KitteKit

/// Speech recognition (Speech framework): one request at a time, or always
/// on. Recognition ends after a short silence.
@Observable
final class VoiceController: NSObject {
    private(set) var isListening = false
    private(set) var partial = ""
    var lastError: String?

    @ObservationIgnored private var engine = AVAudioEngine()
    @ObservationIgnored private var request: SFSpeechAudioBufferRecognitionRequest?
    /// The audio tap writes into whichever request is current, so recognition
    /// can restart mid-utterance without touching the microphone.
    @ObservationIgnored private let sink = RequestSink()
    @ObservationIgnored private var recognizer: SFSpeechRecognizer?
    /// Text from recognition rounds that already ended in this utterance.
    @ObservationIgnored private var committed = ""
    /// The latest text of the current recognition round.
    @ObservationIgnored private var roundText = ""
    /// Token of the current recognition round (late results of older rounds are ignored).
    @ObservationIgnored private var restarts = 0
    /// Rounds the current utterance has used.
    @ObservationIgnored private var roundsInUtterance = 0
    /// Always-on: the microphone stays open and every pause ends an utterance.
    private(set) var continuous = false
    @ObservationIgnored private var refreshTimer: Timer?
    @ObservationIgnored private var task: SFSpeechRecognitionTask?
    @ObservationIgnored private var silenceTimer: Timer?
    @ObservationIgnored private var onFinal: ((String) -> Void)?
    @ObservationIgnored private var onPartial: ((String) -> Void)?
    @ObservationIgnored private var onEnd: (() -> Void)?
    /// When the utterance last handed over (or now being said) began.
    @ObservationIgnored private(set) var lastSpeechBegan: Date?
    @ObservationIgnored private var deviceObserver: Any?
    @ObservationIgnored private var reopening: Task<Void, Never>?
    /// Recognition that fails at once, again and again (dictation is off, no
    /// internet): given up after a few tries.
    @ObservationIgnored private var roundBegan = Date.distantPast
    @ObservationIgnored private var quickFailures = 0
    /// Starts listening. `onPartial` gets live text, `onFinal` the full
    /// utterance after ~2.4 s of silence (work already starts at shorter pauses) (or `stopListening`).
    func startListening(localeID: String, onPartial: @escaping (String) -> Void, onFinal: @escaping (String) -> Void, onEnd: (() -> Void)? = nil) async {
        await open(localeID: localeID, continuous: false, onPartial: onPartial, onFinal: onFinal, onEnd: onEnd)
    }

    /// Always-on listening: stays open until `stopListening`. Each utterance
    /// (speech followed by a short silence) goes to `onUtterance`.
    /// Recognition runs on this Mac when the language allows it.
    func startContinuous(localeID: String, onPartial: @escaping (String) -> Void, onUtterance: @escaping (String) -> Void, onEnd: (() -> Void)? = nil) async {
        await open(localeID: localeID, continuous: true, onPartial: onPartial, onFinal: onUtterance, onEnd: onEnd)
    }

    private func open(localeID: String, continuous: Bool, onPartial: @escaping (String) -> Void, onFinal: @escaping (String) -> Void, onEnd: (() -> Void)?) async {
        guard !isListening else { return }
        guard await Permissions.requestMicrophoneAndSpeech() else {
            lastError = say("אין הרשאה למיקרופון או לזיהוי דיבור.", "No permission for the microphone or speech recognition.")
            return
        }
        let recognizer = SFSpeechRecognizer(locale: Locale(identifier: localeID)) ?? SFSpeechRecognizer()
        guard let recognizer, recognizer.isAvailable else {
            lastError = say("זיהוי דיבור לא זמין לשפה \(localeID).", "Speech recognition is not available for \(localeID).")
            return
        }
        self.onFinal = onFinal
        self.onPartial = onPartial
        self.onEnd = onEnd
        partial = ""
        committed = ""
        roundsInUtterance = 0
        roundText = ""
        self.continuous = continuous
        lastError = nil
        quickFailures = 0
        self.recognizer = recognizer
        // Another app in a call, or a device that is just changing: the first
        // try can fail. A new engine sees the microphone as it is now.
        openings += 1
        let mine = openings
        openingSince = Date()
        for attempt in 1... {
            if openMicrophone() { break }
            VoiceLog.write("the microphone did not open (try \(attempt)); \(formatsLine)")
            guard attempt < Self.openTries else { openingSince = nil; return }
            lastError = nil // not yet a failure
            try? await Task.sleep(nanoseconds: attempt < 4 ? 300_000_000 : 1_500_000_000)
            // Turned off meanwhile.
            guard mine == openings else { return }
            renewEngine()
        }
        openingSince = nil
        lastError = nil
        if deviceObserver == nil { observeDevice() }
        isListening = true
        beginRound()
        if continuous {
            // Recognition requests are limited to about a minute: refresh while quiet.
            refreshTimer = Timer.scheduledTimer(withTimeInterval: 40, repeats: true) { [weak self] _ in
                MainActor.assumeIsolated {
                    guard let self, self.isListening, self.partial.isEmpty else { return }
                    self.restartRound()
                }
            }
        } else {
            armSilenceTimer(initial: true)
        }
    }

    /// Eleven or so seconds in all.
    private static let openTries = 10
    @ObservationIgnored private var openings = 0
    @ObservationIgnored private var openingSince: Date?

    /// Headphones connected or taken out: macOS stops the microphone.
    private func observeDevice() {
        if let deviceObserver { NotificationCenter.default.removeObserver(deviceObserver) }
        deviceObserver = NotificationCenter.default.addObserver(forName: .AVAudioEngineConfigurationChange, object: engine, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.microphoneChanged() }
        }
    }

    /// An engine keeps the form the microphone had when it was first used,
    /// also after `reset`: with another one it never opens again.
    private func renewEngine() {
        engine.stop()
        engine.inputNode.removeTap(onBus: 0)
        engine = AVAudioEngine()
        observeDevice()
    }

    /// For the log: numbers only.
    private var formatsLine: String {
        let i = engine.inputNode.inputFormat(forBus: 0), o = engine.inputNode.outputFormat(forBus: 0)
        return "device \(Int(i.sampleRate)) Hz \(i.channelCount) ch, engine \(Int(o.sampleRate)) Hz \(o.channelCount) ch"
    }

    /// False, with the reason in `lastError`, when there is nothing to listen with.
    private func openMicrophone() -> Bool {
        let input = engine.inputNode
        input.removeTap(onBus: 0)
        if input.outputFormat(forBus: 0).sampleRate != input.inputFormat(forBus: 0).sampleRate { engine.reset() }
        let format = input.outputFormat(forBus: 0)
        // A Mac with no microphone (a Mac mini, a closed lid) has an empty format.
        // (While a device changes, the two sides disagree for a moment; a tap
        // put in then would bring the app down.)
        let device = input.inputFormat(forBus: 0)
        guard format.sampleRate > 0, format.channelCount > 0, device.sampleRate == format.sampleRate else {
            lastError = say("לא נמצא מיקרופון. אפשר לחבר אחד, או לכתוב ל-Kitte.", "No microphone was found. Connect one, or type to Kitte.")
            return false
        }
        input.installTap(onBus: 0, bufferSize: 1024, format: format, block: Self.tapBlock(sink))
        engine.prepare()
        do {
            sink.opened()
            wordsSinceOpened = false
            try engine.start()
            return true
        } catch {
            lastError = say("המיקרופון לא נפתח: \(error.localizedDescription)", "The microphone did not open: \(error.localizedDescription)")
            input.removeTap(onBus: 0)
            return false
        }
    }

    private var wordsSinceOpened = false
    /// Why nothing is heard, when something is wrong.
    var trouble: HearingTrouble? {
        if let openingSince { return Date().timeIntervalSince(openingSince) > 2 ? .notOpening : nil }
        guard isListening else { return nil }
        let s = sink.sinceOpened
        return HearingTrouble.now(open: s.seconds, peak: s.peak, voice: s.voice, words: wordsSinceOpened)
    }
    /// Words came before, and now a voice is heard and none come.
    func laterTrouble(toKitte: Bool) -> HearingTrouble? {
        guard isListening, wordsSinceOpened, partial.isEmpty else { return nil }
        return HearingTrouble.later(voice: sink.voiceSinceWords, toKitte: toKitte, room: MicLevel.shared.room)
    }
    var isNoisy: Bool { HearingTrouble.isLoud(MicLevel.shared.room) }
    /// The recognition begins afresh, when nothing is being said to it.
    func refresh() { if isListening, partial.isEmpty { restartRound() } }
    var channelsLine: String { sink.channelsLine }

    /// Opens the microphone and the recognition afresh, still listening.
    func reopen() {
        guard isListening else { return }
        renewEngine()
        if openMicrophone() { restartRound() } else { finish() }
    }

    private func microphoneChanged() {
        guard isListening else { return }
        reopening?.cancel()
        reopening = Task { [weak self] in
            // Several changes come together while a device connects.
            try? await Task.sleep(nanoseconds: 500_000_000)
            guard !Task.isCancelled, let self, self.isListening, !self.engine.isRunning else { return }
            VoiceLog.write("the microphone changed: opening it again")
            for attempt in 1...5 {
                if self.openMicrophone() { self.lastError = nil; self.restartRound(); return }
                guard attempt < 5 else { break }
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                guard !Task.isCancelled, self.isListening else { return }
                self.renewEngine()
            }
            self.finish()
        }
    }

    /// Ends the current request and starts a fresh one (the microphone stays open).
    private func restartRound() {
        restarts += 1
        roundText = ""
        request?.endAudio()
        task?.cancel()
        task = nil
        beginRound()
    }

    /// One recognition round. The recognizer may end a round on its own at a
    /// pause; the utterance goes on until our own silence timer says so.
    private func beginRound() {
        guard let recognizer else { return }
        let request = SFSpeechAudioBufferRecognitionRequest()
        request.shouldReportPartialResults = true
        request.addsPunctuation = true
        // The wake word, so it is heard as the name and not as "Kate".
        request.contextualStrings = ["Kite", "Kitte", "קייט", "היי קייט"] + Self.vocabulary
        if continuous, recognizer.supportsOnDeviceRecognition {
            // Always-on audio never leaves the Mac.
            request.requiresOnDeviceRecognition = true
            // Names seen on the screen help only here: they stay on the Mac too.
            request.contextualStrings = Array((["Kite", "Kitte", "קייט", "היי קייט"] + Self.vocabulary.prefix(65) + Self.onScreen).prefix(100))
        }
        self.request = request
        sink.set(request)
        let round = restarts
        roundBegan = Date()
        task = recognizer.recognitionTask(with: request, resultHandler: Self.resultHandler({ [weak self] text, isFinal, failed in
            guard let self, self.restarts == round else { return }
            self.handle(text: text, isFinal: isFinal, failed: failed)
        }, sink: sink))
    }

    /// Built outside the main actor: the audio tap runs on a realtime thread.
    nonisolated private static func tapBlock(_ sink: RequestSink) -> AVAudioNodeTapBlock {
        { buffer, _ in sink.append(buffer) }
    }

    /// Loudness and pitch of what was said since the last call.
    func takeSpeechProfile() -> SpeechProfile { sink.takeProfile() }

    nonisolated private static func resultHandler(_ forward: @escaping @MainActor (String?, Bool, Bool) -> Void, sink: RequestSink? = nil) -> (SFSpeechRecognitionResult?, Error?) -> Void {
        { result, error in
            if let r = result, r.isFinal, let sink {
                let frames = r.bestTranscription.segments.compactMap { $0.voiceAnalytics?.pitch.acousticFeatureValuePerFrame }.flatMap { $0 }
                if !frames.isEmpty { sink.addPitch(frames.reduce(0, +) / Double(frames.count)) }
            }
            let text = result?.bestTranscription.formattedString
            let isFinal = result?.isFinal ?? false
            let failed = error != nil
            Task { @MainActor in forward(text, isFinal, failed) }
        }
    }

    private func handle(text: String?, isFinal: Bool, failed: Bool) {
        if let text, !text.isEmpty {
            // After a pause the recognizer may start over inside the same
            // round and send only the new words: keep what it had.
            if VoiceController.restartedSegment(previous: roundText, now: text) {
                // A sentence break where the recognizer started over.
                let kept = ".?!,".contains(roundText.last ?? " ") ? roundText : roundText + "."
                committed = committed.isEmpty ? kept : committed + " " + kept
                VoiceLog.write("recognizer started over; kept \(VoiceLog.said(roundText))")
            }
            roundText = text
            quickFailures = 0
            wordsSinceOpened = true
            sink.wordsCame()
            let full = committed.isEmpty ? text : committed + " " + text
            partial = full
            onPartial?(full)
            // Always-on: room talk is not written to disk, only its length.
            VoiceLog.write("partial: \(VoiceLog.said(full))")
            armSilenceTimer(initial: false)
        }
        guard isFinal || failed else { return }
        VoiceLog.write("recognizer round \(restarts) ended (final: \(isFinal), error: \(failed)) with: \(VoiceLog.said(text ?? ""))")
        // The recognizer closed this round. Keep listening in a new round
        // (the user may only be pausing); our silence timer ends the utterance.
        if continuous, isListening {
            committed = partial
            let brief = Date().timeIntervalSince(roundBegan) < 1
            if !brief { quickFailures = 0 }
            if failed, partial.isEmpty, brief {
                quickFailures += 1
                guard quickFailures < 8 else {
                    lastError = say("זיהוי הדיבור לא עובד כרגע. כדאי לבדוק שיש אינטרנט ושההכתבה פעילה בהגדרות המערכת › מקלדת.", "Speech recognition is not working right now. Check the internet, and that Dictation is on in System Settings › Keyboard.")
                    finish()
                    return
                }
                let round = restarts
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.4 * Double(quickFailures)) { [weak self] in
                    MainActor.assumeIsolated {
                        guard let self, self.isListening, self.restarts == round else { return }
                        self.restartRound()
                    }
                }
                return
            }
            restartRound()
            if failed, partial.isEmpty { VoiceLog.write("recognizer error while quiet; restarted") }
        } else if isListening, roundsInUtterance < 8, !(failed && partial.isEmpty && roundsInUtterance > 0) {
            committed = partial
            roundsInUtterance += 1
            restartRound()
        } else {
            finish()
        }
    }

    /// Names the user says to Kitte (apps, sites), so "ג'ימייל" is not heard
    /// as "אימייל". The running apps are added by the app.
    static var vocabulary: [String] = VoiceController.commonNames
    /// Names in the app Kitte last looked at (memory only).
    static var onScreen: [String] = []
    static let commonNames = [
        "IT", "IT Alert", "IT Alerts", "Alert", "Alerts", "Inbox",
        "ג'ימייל", "Gmail", "אאוטלוק", "Outlook", "וואטסאפ", "WhatsApp", "כרום", "Chrome", "ספארי", "Safari",
        "צייר", "Paint", "פתקים", "מחשבון", "יוטיוב", "YouTube", "גוגל", "Google", "פייסבוק", "אינסטגרם",
        "טלגרם", "זום", "Zoom", "טימס", "Teams", "אקסל", "Excel", "וורד", "Word", "פאוורפוינט", "סלאק", "Slack",
        "פיגמה", "Figma", "נוטיון", "Notion", "ספוטיפיי", "Spotify", "פיינדר", "Finder", "טרמינל", "Terminal",
        "צ'אט ג'י פי טי", "ChatGPT", "קלוד", "Claude", "דרייב", "Drive", "לוח שנה", "תזכורות", "הודעות",
    ]
    /// Times the end was put off because the microphone still heard a voice.
    private var extensions = 0
    /// When the current utterance's first words came (room talk can go on
    /// for minutes; a request to Kitte is short).
    private var utteranceStart: Date?

    private func armSilenceTimer(initial: Bool) {
        if !initial {
            extensions = 0
            let start = utteranceStart ?? Date()
            utteranceStart = start
            lastSpeechBegan = start
            // Long talk is cut into pieces, so a request said in the middle
            // of it is not lost in one endless utterance.
            if continuous, Date().timeIntervalSince(start) > 20 {
                VoiceLog.write("utterance too long; cut")
                endUtterance()
                return
            }
        }
        silenceTimer?.invalidate()
        // Longer wait before the first word.
        silenceTimer = Timer.scheduledTimer(withTimeInterval: initial ? 8 : (continuous ? (Date().timeIntervalSince(utteranceStart ?? Date()) > 12 ? 0.9 : 1.6) : 2.4), repeats: false) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                // The recognizer lags behind the voice: while the microphone
                // still hears speech, the words are on their way.
                self.silenceFired()
            }
        }
    }

    private func silenceFired() {
        let long = Date().timeIntervalSince(utteranceStart ?? Date()) > 12
        if !long, MicLevel.shared.sinceVoice < 0.9, extensions < 4 {
            extensions += 1
            silenceTimer?.invalidate()
            silenceTimer = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: false) { [weak self] _ in
                MainActor.assumeIsolated { self?.silenceFired() }
            }
            return
        }
        VoiceLog.write("silence timer\(extensions > 0 ? " (after \(extensions) waits for the voice)" : "")")
        if continuous { endUtterance() } else { finish() }
    }

    /// True when `now` is not a revision of `previous` but a fresh start:
    /// much shorter, and not beginning the way `previous` began.
    nonisolated static func restartedSegment(previous: String, now: String) -> Bool {
        let old = previous.split(whereSeparator: \.isWhitespace)
        let new = now.split(whereSeparator: \.isWhitespace)
        guard old.count >= 3, new.count + 2 <= old.count, let first = new.first else { return false }
        let clean: (Substring) -> String = { $0.trimmingCharacters(in: .punctuationCharacters.union(.init(charactersIn: "\u{200E}\u{200F}"))) }
        return clean(first) != clean(old[0])
    }

    /// Always-on: hands the utterance over and goes on listening.
    private func endUtterance() {
        silenceTimer?.invalidate()
        utteranceStart = nil
        let text = partial.trimmingCharacters(in: .whitespacesAndNewlines)
        partial = ""
        committed = ""
        restartRound()
        if !text.isEmpty { onFinal?(text) }
    }

    /// Ends listening and delivers what was heard.
    func stopListening() { finish() }

    private func finish() {
        openings += 1 // still opening: no longer wanted
        openingSince = nil
        guard isListening else { return }
        utteranceStart = nil
        isListening = false
        continuous = false
        reopening?.cancel()
        silenceTimer?.invalidate()
        silenceTimer = nil
        refreshTimer?.invalidate()
        refreshTimer = nil
        engine.stop()
        engine.inputNode.removeTap(onBus: 0)
        sink.set(nil)
        restarts += 1 // late results of the last round are ignored
        request?.endAudio()
        task?.cancel()
        task = nil
        request = nil
        let text = partial.trimmingCharacters(in: .whitespacesAndNewlines)
        let callback = onFinal
        let ended = onEnd
        onFinal = nil
        onPartial = nil
        onEnd = nil
        partial = ""
        if !text.isEmpty { callback?(text) }
        ended?()
    }
}

/// The microphone's loudness right now, 0…1 (for the glow around the notch).
/// Written by the audio thread, read by the screen.
nonisolated final class MicLevel: @unchecked Sendable {
    static let shared = MicLevel()
    private let lock = NSLock()
    private var value = 0.0
    private var at = Date.distantPast

    private var floor = -60.0
    private var voiceAt = Date.distantPast
    /// The last seconds, to tell the room from the words.
    private var lately: [Double] = []

    /// How loud it is between the words, dB.
    var room: Double {
        lock.lock(); defer { lock.unlock() }
        guard lately.count >= 50 else { return -100 }
        return lately.sorted()[lately.count / 10]
    }

    @discardableResult func set(_ db: Double) -> Bool {
        // -55 dB (a quiet room) … -15 dB (talking close): 0 … 1.
        let v = max(0, min(1, (db + 55) / 40))
        lock.lock()
        value = v; at = Date()
        // The room's own level, followed slowly; a voice stands well above it.
        if db < floor { floor = db } else { floor += (db - floor) * 0.01 }
        let voice = db > floor + 10 && db > -52
        if voice { voiceAt = at }
        lately.append(db)
        if lately.count > 400 { lately.removeFirst(200) }
        lock.unlock()
        return voice
    }

    /// Seconds since the microphone last heard something like a voice.
    var sinceVoice: Double {
        lock.lock(); defer { lock.unlock() }
        return Date().timeIntervalSince(voiceAt)
    }

    /// 0 once the microphone has been silent (or off) for a moment.
    var current: Double {
        lock.lock(); defer { lock.unlock() }
        return Date().timeIntervalSince(at) < 0.3 ? value : 0
    }
}

/// Holds the recognition request the microphone tap feeds (the tap runs on
/// an audio thread).
nonisolated final class RequestSink: @unchecked Sendable {
    private let lock = NSLock()
    private var request: SFSpeechAudioBufferRecognitionRequest?

    func set(_ r: SFSpeechAudioBufferRecognitionRequest?) {
        lock.lock(); request = r; lock.unlock()
    }

    private var mix = MicMix()
    /// What came in since the microphone opened (no sound is kept).
    private var heard = (openedAt: Date(), channels: 0, levels: [Double](), used: 0, peak: -200.0, voice: 0.0)
    /// Seconds of voice since the last words, and of quiet since that voice.
    private var unread = (voice: 0.0, quiet: 0.0)

    func wordsCame() { lock.lock(); unread = (0, 0); lock.unlock() }
    var voiceSinceWords: Double { lock.lock(); defer { lock.unlock() }; return unread.voice }

    /// The microphone was opened (again).
    func opened() {
        lock.lock(); mix = MicMix(); heard = (Date(), 0, [], 0, -200, 0); unread = (0, 0); lock.unlock()
    }

    var sinceOpened: (seconds: Double, peak: Double, voice: Double) {
        lock.lock(); defer { lock.unlock() }
        return (Date().timeIntervalSince(heard.openedAt), heard.peak, heard.voice)
    }

    /// For the log: numbers only.
    var channelsLine: String {
        lock.lock(); defer { lock.unlock() }
        return "microphone: \(heard.channels) channels, loudest \(heard.levels.map { String(Int($0)) }.joined(separator: "/")) dB, using \(heard.used + 1), voice \(String(format: "%.1f", heard.voice)) s"
    }

    /// Several channels (another app holds the microphone in call mode) become
    /// the one that hears best.
    private func oneChannel(_ buffer: AVAudioPCMBuffer) -> AVAudioPCMBuffer {
        guard let d = buffer.floatChannelData, buffer.frameLength > 0, !buffer.format.isInterleaved else { return buffer }
        let n = Int(buffer.frameLength), channels = Int(buffer.format.channelCount)
        let levels = (0..<channels).map { c -> Double in
            var sum: Float = 0
            for i in 0..<n { sum += d[c][i] * d[c][i] }
            return 20 * log10(Double(max(sqrt(sum / Float(n)), 1e-7)))
        }
        lock.lock()
        let use = mix.next(levels: levels, seconds: Double(n) / buffer.format.sampleRate)
        heard.channels = channels
        heard.used = use.channel
        heard.levels = heard.levels.count == channels ? zip(heard.levels, levels).map { max($0, $1) } : levels
        lock.unlock()
        guard channels > 1,
              let format = AVAudioFormat(standardFormatWithSampleRate: buffer.format.sampleRate, channels: 1),
              let one = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: buffer.frameLength), let out = one.floatChannelData?[0] else { return buffer }
        one.frameLength = buffer.frameLength
        for i in 0..<n { out[i] = max(-1, min(1, d[use.channel][i] * use.gain)) }
        return one
    }

    private var levelSum = 0.0
    private var levelCount = 0
    private var pitchSum = 0.0
    private var pitchCount = 0

    func append(_ buffer: AVAudioPCMBuffer) {
        let buffer = oneChannel(buffer)
        lock.lock(); let r = request; lock.unlock()
        r?.append(buffer)
        // Loudness of the speech (frames above a quiet gate), for learning
        // how the user sounds when talking to Kitte.
        guard let d = buffer.floatChannelData?[0], buffer.frameLength > 0 else { return }
        let n = Int(buffer.frameLength)
        var sum: Float = 0
        for i in 0..<n { sum += d[i] * d[i] }
        let db = 20 * log10(Double(max(sqrt(sum / Float(n)), 1e-7)))
        let voice = MicLevel.shared.set(db)
        lock.lock()
        heard.peak = max(heard.peak, db)
        let seconds = Double(n) / buffer.format.sampleRate
        if voice { heard.voice += seconds; unread = (unread.voice + seconds, 0) } else {
            // Six quiet seconds: whoever spoke has given up, or was not speaking to Kitte.
            unread.quiet += seconds
            if unread.quiet > 6 { unread = (0, 0) }
        }
        lock.unlock()
        guard db > -55 else { return }
        lock.lock(); levelSum += db; levelCount += 1; lock.unlock()
    }

    func addPitch(_ p: Double) {
        lock.lock(); pitchSum += p; pitchCount += 1; lock.unlock()
    }

    /// How the speech since the last call sounded; starts a new window.
    func takeProfile() -> SpeechProfile {
        lock.lock(); defer { levelSum = 0; levelCount = 0; pitchSum = 0; pitchCount = 0; lock.unlock() }
        return SpeechProfile(level: levelCount >= 3 ? levelSum / Double(levelCount) : nil,
                             pitch: pitchCount >= 1 ? pitchSum / Double(pitchCount) : nil)
    }
}
