import AppKit
import Foundation

enum CLI {
    static func printMachine() -> Int32 {
        do {
            let info = try MachineInfo.read()
            let encoder = JSONEncoder()
            let data = try encoder.encode(info.payload)
            write(String(data: data, encoding: .utf8) ?? "")
            return 0
        } catch {
            write((error as? AgentError)?.message ?? error.localizedDescription)
            return 1
        }
    }

    static func reportOnce() -> Int32 {
        let box = ResultBox()
        let group = DispatchGroup()
        group.enter()
        Task.detached {
            let result = await AgentClient.report(AgentConfig.load())
            box.code = result.ok ? 0 : 1
            box.text = result.message
            group.leave()
        }
        group.wait()
        write(box.text)
        return box.code
    }

    static func write(_ text: String) {
        let line = text.hasSuffix("\n") ? text : text + "\n"
        if let data = line.data(using: .utf8) {
            FileHandle.standardOutput.write(data)
        }
        if let path = ProcessInfo.processInfo.environment["STUPIDIT_AGENT_OUTPUT"]?
            .trimmingCharacters(in: .whitespacesAndNewlines),
           !path.isEmpty {
            try? line.write(toFile: path, atomically: true, encoding: .utf8)
        }
    }
}

private final class ResultBox: @unchecked Sendable {
    var code: Int32 = 1
    var text = ""
}

let arguments = CommandLine.arguments.dropFirst()
if arguments.contains("--print") {
    exit(CLI.printMachine())
}
if arguments.contains("--report") {
    exit(CLI.reportOnce())
}

let application = NSApplication.shared
application.setActivationPolicy(.accessory)
let appDelegate = AppDelegate()
application.delegate = appDelegate
application.run()
