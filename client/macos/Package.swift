// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "StupiditAgent",
    platforms: [
        .macOS(.v13),
    ],
    targets: [
        .executableTarget(
            name: "StupiditAgent",
            swiftSettings: [
                .swiftLanguageMode(.v5),
            ],
            linkerSettings: [
                .linkedFramework("CoreWLAN"),
            ]
        ),
    ]
)
