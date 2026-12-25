import AppKit
import AVFoundation
import CoreImage
import KitteKit

/// Keeps the camera's latest frame (called on the capture queue).
nonisolated final class FrameGrabber: NSObject, AVCaptureVideoDataOutputSampleBufferDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private var latest: CVPixelBuffer?

    func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard let pb = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        lock.lock(); latest = pb; lock.unlock()
    }

    func take() -> CVPixelBuffer? {
        lock.lock(); defer { lock.unlock() }
        return latest
    }
}

/// "Look at what I'm showing you": a camera window with a countdown at the
/// top of the screen, then one photo. The camera runs only for those seconds.
enum CameraLook {
    static func photo(countdown: Double) async -> Result<ImagePayload, CameraError> {
        switch AVCaptureDevice.authorizationStatus(for: .video) {
        case .authorized: break
        case .notDetermined:
            guard await AVCaptureDevice.requestAccess(for: .video) else {
                return .failure(CameraError("The user did not allow the camera."))
            }
        default:
            return .failure(CameraError("No camera permission. Tell the user: " + say("הגדרות המערכת › פרטיות ואבטחה › מצלמה › Kitte.", "System Settings › Privacy & Security › Camera › Kitte.")))
        }
        guard let device = AVCaptureDevice.default(for: .video),
              let input = try? AVCaptureDeviceInput(device: device) else {
            return .failure(CameraError("No camera found on this Mac."))
        }
        let session = AVCaptureSession()
        session.sessionPreset = .high
        let output = AVCaptureVideoDataOutput()
        output.videoSettings = [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA]
        let grabber = FrameGrabber()
        output.setSampleBufferDelegate(grabber, queue: DispatchQueue(label: "kite.camera"))
        guard session.canAddInput(input), session.canAddOutput(output) else {
            return .failure(CameraError("The camera is busy."))
        }
        session.addInput(input)
        session.addOutput(output)

        let window = CameraWindow(session: session)
        window.show()
        nonisolated(unsafe) let running = session
        await Task.detached { running.startRunning() }.value
        defer {
            Task.detached { running.stopRunning() }
            window.close()
        }
        var left = Int(countdown.rounded())
        while left > 0 {
            window.setCount("\(left)")
            try? await Task.sleep(nanoseconds: 1_000_000_000)
            left -= 1
        }
        window.setCount("📸")
        try? await Task.sleep(nanoseconds: 150_000_000)
        guard let pb = grabber.take(), let payload = encode(pb) else {
            return .failure(CameraError("The camera gave no picture."))
        }
        return .success(payload)
    }

    private static func encode(_ pb: CVPixelBuffer) -> ImagePayload? {
        let ci = CIImage(cvPixelBuffer: pb)
        let scale = min(1, 1280 / max(ci.extent.width, 1))
        let scaled = ci.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        guard let cg = CIContext().createCGImage(scaled, from: scaled.extent) else { return nil }
        let rep = NSBitmapImageRep(cgImage: cg)
        guard let jpeg = rep.representation(using: .jpeg, properties: [.compressionFactor: 0.8]) else { return nil }
        return ImagePayload(base64: jpeg.base64EncodedString(), mediaType: "image/jpeg", width: cg.width, height: cg.height)
    }
}

/// A small mirrored camera view under the notch, with the countdown.
final class CameraWindow {
    private let panel: NSPanel
    private let label = NSTextField(labelWithString: "")

    init(session: AVCaptureSession) {
        let size = CGSize(width: 440, height: 300)
        let screen = NSScreen.main ?? NSScreen.screens[0]
        let origin = CGPoint(x: screen.frame.midX - size.width / 2, y: screen.visibleFrame.maxY - size.height - 70)
        panel = NSPanel(contentRect: CGRect(origin: origin, size: size), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .statusBar
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.ignoresMouseEvents = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        let view = NSView(frame: CGRect(origin: .zero, size: size))
        view.wantsLayer = true
        view.layer?.cornerRadius = 22
        view.layer?.masksToBounds = true
        view.layer?.backgroundColor = NSColor.black.cgColor
        let preview = AVCaptureVideoPreviewLayer(session: session)
        preview.frame = view.bounds
        preview.videoGravity = .resizeAspectFill
        if let c = preview.connection, c.isVideoMirroringSupported {
            c.automaticallyAdjustsVideoMirroring = false
            c.isVideoMirrored = true
        }
        view.layer?.addSublayer(preview)
        label.font = .systemFont(ofSize: 34, weight: .bold)
        label.textColor = .white
        label.alignment = .center
        label.wantsLayer = true
        label.shadow = { let s = NSShadow(); s.shadowBlurRadius = 6; s.shadowColor = .black; return s }()
        label.frame = CGRect(x: 0, y: 14, width: size.width, height: 44)
        view.addSubview(label)
        panel.contentView = view
    }

    func show() {
        panel.alphaValue = 0
        panel.orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { $0.duration = 0.25; panel.animator().alphaValue = 1 }
    }

    func setCount(_ text: String) { label.stringValue = text }

    func close() { panel.orderOut(nil) }
}
