import AVFoundation
import KitteKit

/// Plays Kitte's interface sounds (`SoundDesign`). They are made once, in the
/// background, when Kitte starts.
final class SoundFX {
    var enabled = true
    var volume: Float = 0.5
    /// Two players for each sound: when it comes again while it still rings,
    /// the first one fades and the second one starts, without a click.
    private var players: [InterfaceSound: [AVAudioPlayer]] = [:]
    /// Asked for before it was ready (the opening sound): played when it is.
    private var early: (sound: InterfaceSound, at: Date)?

    init() {
        for sound in InterfaceSound.allCases {
            Task { [weak self] in
                let wav = await Task.detached(priority: .userInitiated) { SoundDesign.wav(for: sound) }.value
                self?.ready(sound, wav)
            }
        }
    }

    private func ready(_ sound: InterfaceSound, _ wav: Data) {
        players[sound] = (0..<2).compactMap { _ in try? AVAudioPlayer(data: wav) }
        players[sound]?.forEach { $0.prepareToPlay() }
        if let early, early.sound == sound {
            self.early = nil
            if Date().timeIntervalSince(early.at) < 1 { play(sound) }
        }
    }

    func play(_ sound: InterfaceSound) { start(sound) }

    @discardableResult
    private func start(_ sound: InterfaceSound) -> AVAudioPlayer? {
        guard enabled else { return nil }
        guard let pair = players[sound] else { early = (sound, Date()); return nil }
        guard let player = pair.first(where: { !$0.isPlaying }) ?? pair.max(by: { $0.currentTime < $1.currentTime }) else { return nil }
        for other in pair where other !== player && other.isPlaying { other.setVolume(0, fadeDuration: 0.12) }
        player.currentTime = 0
        player.volume = volume
        player.play()
        return player
    }

    /// The closing sound when Kitte quits: its ring fades early, so that
    /// quitting stays quick. Returns the seconds to wait for it.
    func playGoodbye() -> TimeInterval {
        guard start(.close) != nil else { return 0 }
        let timer = Timer(timeInterval: 0.55, repeats: false) { [weak self] _ in
            MainActor.assumeIsolated { self?.players[.close]?.forEach { $0.setVolume(0, fadeDuration: 0.6) } }
        }
        // While macOS waits for the quit, only modal timers may run.
        RunLoop.main.add(timer, forMode: .common)
        RunLoop.main.add(timer, forMode: .modalPanel)
        return 1.2
    }
}
