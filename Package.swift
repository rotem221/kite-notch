// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "Kitte",
    platforms: [.macOS(.v26)],
    targets: [
        // Pure logic: agent loop, model providers, coordinate math, key parsing,
        // safety policy. No AppKit, so it is fully unit-testable.
        .target(name: "KitteKit"),
        // The macOS app: screen capture, input injection, floating panel,
        // overlay, voice. Code runs on the main actor unless stated otherwise.
        .executableTarget(
            name: "Kitte",
            dependencies: ["KitteKit"],
            swiftSettings: [.defaultIsolation(MainActor.self)]
        ),
        .testTarget(name: "KitteKitTests", dependencies: ["KitteKit"]),
    ]
)
