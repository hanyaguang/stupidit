import Foundation

enum StartupRegistration {
    static let label = "com.stupidit.agent"

    static var plistURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/LaunchAgents/\(label).plist")
    }

    static func apply(enabled: Bool) throws {
        let plist = plistURL
        let domain = "gui/\(getuid())"
        _ = launchctl(["bootout", domain, plist.path])
        if !enabled {
            if FileManager.default.fileExists(atPath: plist.path) {
                try FileManager.default.removeItem(at: plist)
            }
            return
        }

        try FileManager.default.createDirectory(at: plist.deletingLastPathComponent(), withIntermediateDirectories: true)
        let object: [String: Any] = [
            "Label": label,
            "ProgramArguments": [currentExecutable()],
            "RunAtLoad": true,
            "LimitLoadToSessionType": "Aqua",
        ]
        let data = try PropertyListSerialization.data(fromPropertyList: object, format: .xml, options: 0)
        try data.write(to: plist, options: .atomic)
        let (code, output) = launchctl(["bootstrap", domain, plist.path])
        guard code == 0 else {
            let detail = output.isEmpty ? "launchctl 退出码 \(code)" : output
            throw AgentError(message: "无法设置登录后自动启动：\(detail)")
        }
    }

    static func currentExecutable() -> String {
        if let path = Bundle.main.executableURL?.path, FileManager.default.isExecutableFile(atPath: path) {
            return path
        }
        let argument = CommandLine.arguments[0]
        if argument.hasPrefix("/") { return argument }
        return URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
            .appendingPathComponent(argument).path
    }

    private static func launchctl(_ arguments: [String]) -> (Int32, String) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/launchctl")
        process.arguments = arguments
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = pipe
        do {
            try process.run()
        } catch {
            return (1, error.localizedDescription)
        }
        process.waitUntilExit()
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        let text = String(data: data, encoding: .utf8)?
            .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return (process.terminationStatus, text)
    }
}
