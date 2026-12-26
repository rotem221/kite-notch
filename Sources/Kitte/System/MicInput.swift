import CoreAudio

/// The loudness of the microphone the Mac uses now. Nothing is recorded here.
enum MicInput {
    /// 0…1, or nil when this microphone has no loudness the Mac controls.
    static var level: Double? {
        guard let device else { return nil }
        let all = elements(of: device).compactMap { element -> Double? in
            var a = address(element), value: Float32 = 0, size = UInt32(MemoryLayout<Float32>.size)
            return AudioObjectGetPropertyData(device, &a, 0, nil, &size, &value) == noErr ? Double(value) : nil
        }
        return all.min()
    }

    /// False when it could not be changed.
    @discardableResult static func set(_ level: Double) -> Bool {
        guard let device else { return false }
        var done = false
        for element in elements(of: device) {
            var a = address(element), value = Float32(max(0, min(1, level)))
            done = AudioObjectSetPropertyData(device, &a, 0, nil, UInt32(MemoryLayout<Float32>.size), &value) == noErr || done
        }
        return done
    }

    private static func address(_ element: AudioObjectPropertyElement) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyVolumeScalar, mScope: kAudioDevicePropertyScopeInput, mElement: element)
    }

    /// One control for the whole microphone, or one for each channel.
    private static func elements(of device: AudioDeviceID) -> [AudioObjectPropertyElement] {
        func settable(_ element: AudioObjectPropertyElement) -> Bool {
            var a = address(element), can: DarwinBoolean = false
            return AudioObjectHasProperty(device, &a) && AudioObjectIsPropertySettable(device, &a, &can) == noErr && can.boolValue
        }
        return settable(kAudioObjectPropertyElementMain) ? [kAudioObjectPropertyElementMain] : [1, 2].filter(settable)
    }

    private static var device: AudioDeviceID? {
        var a = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultInputDevice, mScope: kAudioObjectPropertyScopeGlobal,
                                           mElement: kAudioObjectPropertyElementMain)
        var id = AudioDeviceID(0), size = UInt32(MemoryLayout<AudioDeviceID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &a, 0, nil, &size, &id) == noErr, id != 0 else { return nil }
        return id
    }
}
