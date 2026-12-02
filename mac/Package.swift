// swift-tools-version:5.10
import PackageDescription

let package = Package(
    name: "MacVitals",
    platforms: [.macOS(.v14)],
    targets: [
        .executableTarget(name: "MacVitals", path: "Sources/MacVitals")
    ]
)
