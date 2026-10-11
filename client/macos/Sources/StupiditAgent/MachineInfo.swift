import Darwin
import Foundation
import IOKit
import Metal
import SystemConfiguration

struct MachineInfo: Sendable {
    static let hostnameLimit = 64
    static let ipLimit = 64
    static let userLimit = 128
    static let cpuLimit = 160
    static let ramLimit = 64
    static let graphicLimit = 160
    static let boardLimit = 160
    static let modelLimit = 160
    static let snLimit = 128

    var hostname: String
    var ip: String
    var computerUsernames: String
    var cpu: String
    var ram: String
    var graphicCard: String
    var motherboard: String
    var model: String
    var sn: String

    var fields: [String: String] {
        [
            "hostname": hostname,
            "ip": ip,
            "computerusernames": computerUsernames,
            "cpu": cpu,
            "ram": ram,
            "graphiccard": graphicCard,
            "motherboard": motherboard,
            "model": model,
            "sn": sn,
        ]
    }

    struct Payload: Encodable {
        let hostname: String
        let ip: String
        let computerusernames: String
        let cpu: String
        let ram: String
        let graphiccard: String
        let motherboard: String
        let model: String
        let sn: String
    }

    var payload: Payload {
        Payload(
            hostname: hostname,
            ip: ip,
            computerusernames: computerUsernames,
            cpu: cpu,
            ram: ram,
            graphiccard: graphicCard,
            motherboard: motherboard,
            model: model,
            sn: sn
        )
    }

    static func read() throws -> MachineInfo {
        do {
            let profile = ProfilerSnapshot.load()
            let registry = PlatformRegistry.load()
            guard let serial = firstReal([
                profile.serial,
                registry.serial,
                registry.uuid,
            ]) else {
                throw AgentError(message: "没有读到可用的序列号或主板 UUID")
            }

            let maker = present(registry.manufacturer) ?? "Apple Inc."
            let modelName = present(profile.machineName) ?? present(profile.machineModel) ?? present(registry.model)
            let board = present(registry.board) ?? present(profile.machineModel)
            return MachineInfo(
                hostname: required(readHostname(), hostnameLimit),
                ip: required(readIP(), ipLimit),
                computerUsernames: required(readUser(), userLimit),
                cpu: required(readCPU(profile), cpuLimit),
                ram: required(readRAM(profile), ramLimit),
                graphicCard: required(readGPU(profile.gpus), graphicLimit),
                motherboard: required(joinPair(maker, board), boardLimit),
                model: required(joinPair(maker, modelName), modelLimit),
                sn: required(serial, snLimit)
            )
        } catch let error as AgentError {
            throw error
        } catch {
            throw AgentError(message: "读取本机信息失败：\(error.localizedDescription)")
        }
    }

    private static func readHostname() -> String {
        if let name = SCDynamicStoreCopyComputerName(nil, nil) as String? {
            let text = name.trimmingCharacters(in: .whitespacesAndNewlines)
            if !text.isEmpty { return text }
        }
        return Host.current().localizedName ?? ProcessInfo.processInfo.hostName
    }

    private static func readUser() -> String {
        if let name = SCDynamicStoreCopyConsoleUser(nil, nil, nil) as String? {
            let text = name.trimmingCharacters(in: .whitespacesAndNewlines)
            if !text.isEmpty, text != "loginwindow" { return text }
        }
        let user = NSUserName()
        return user.isEmpty ? "未知" : user
    }

    private static func readIP() -> String {
        if let primary = primaryIPv4(), isUsefulIPv4(primary) { return primary }
        return scanIPv4() ?? "未知"
    }

    private static func primaryIPv4() -> String? {
        guard let store = SCDynamicStoreCreate(nil, "StupiditAgent" as CFString, nil, nil),
              let global = SCDynamicStoreCopyValue(store, "State:/Network/Global/IPv4" as CFString) as? [String: Any],
              let addresses = global["Addresses"] as? [String] else {
            return nil
        }
        return addresses.first(where: isUsefulIPv4)
    }

    private static func scanIPv4() -> String? {
        var pointer: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&pointer) == 0, let first = pointer else { return nil }
        defer { freeifaddrs(pointer) }
        var fallback: String?
        var cursor: UnsafeMutablePointer<ifaddrs>? = first
        while let current = cursor {
            defer { cursor = current.pointee.ifa_next }
            let flags = Int32(current.pointee.ifa_flags)
            guard (flags & IFF_UP) != 0, (flags & IFF_LOOPBACK) == 0 else { continue }
            guard let address = current.pointee.ifa_addr, address.pointee.sa_family == sa_family_t(AF_INET) else { continue }
            var host = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            let length = socklen_t(address.pointee.sa_len)
            guard getnameinfo(address, length, &host, socklen_t(host.count), nil, 0, NI_NUMERICHOST) == 0 else { continue }
            let ip = String(cString: host)
            guard isUsefulIPv4(ip) else { continue }
            if fallback == nil { fallback = ip }
        }
        return fallback
    }

    private static func isUsefulIPv4(_ ip: String) -> Bool {
        !ip.isEmpty && ip != "0.0.0.0" && !ip.hasPrefix("127.") && !ip.hasPrefix("169.254.")
    }

    private static func readCPU(_ profile: ProfilerSnapshot) -> String {
        if let brand = sysctlString("machdep.cpu.brand_string"), present(brand) != nil {
            return brand
        }
        if let chip = present(profile.chip) { return chip }
        if let cpu = present(profile.cpu) { return cpu }
        return "未知"
    }

    private static func readRAM(_ profile: ProfilerSnapshot) -> String {
        if let bytes = sysctlUInt64("hw.memsize"), bytes > 0 {
            return formatRAM(bytes)
        }
        if let memory = present(profile.memory) { return normalizeSpaces(memory) }
        return "未知"
    }

    private static func formatRAM(_ bytes: UInt64) -> String {
        let gb = Double(bytes) / 1_073_741_824
        let rounded = (gb * 10).rounded() / 10
        if abs(rounded - rounded.rounded()) < 0.001 {
            return "\(Int(rounded.rounded())) GB"
        }
        return String(format: "%.1f GB", rounded)
    }

    private static func readGPU(_ names: [String]) -> String {
        var found = names
        if found.isEmpty {
            found = MTLCopyAllDevices().map(\.name)
        }
        let real = found.filter { !isVirtualDisplay($0) }
        return join(real.isEmpty ? found : real)
    }

    private static func isVirtualDisplay(_ name: String) -> Bool {
        let markers = [
            "Basic Display", "Virtual", "IddDriver", "Indirect Display",
            "GameViewer", "Oray", "MuMu", "Parsec", "Sunshine", "spacedesk",
            "Remote Desktop", "Paravirtual", "llvmpipe", "DisplayLink",
        ]
        return markers.contains { name.range(of: $0, options: .caseInsensitive) != nil }
    }

    private static func joinPair(_ left: String?, _ right: String?) -> String {
        let parts = [left, right].compactMap { value -> String? in
            guard let value else { return nil }
            let text = normalizeSpaces(value)
            return text.isEmpty ? nil : text
        }
        return parts.isEmpty ? "未知" : parts.joined(separator: " ")
    }

    private static func join(_ values: [String]) -> String {
        var seen = Set<String>()
        var parts: [String] = []
        for value in values {
            let text = normalizeSpaces(value)
            let key = text.lowercased()
            if text.isEmpty || seen.contains(key) { continue }
            seen.insert(key)
            parts.append(text)
        }
        return parts.isEmpty ? "未知" : parts.joined(separator: " / ")
    }

    private static func present(_ value: String?) -> String? {
        guard let value else { return nil }
        let text = normalizeSpaces(value)
        if text.isEmpty || isPlaceholder(text) || isGenericModel(text) { return nil }
        return text
    }

    private static func firstReal(_ values: [String?]) -> String? {
        for value in values {
            guard let value else { continue }
            let text = value.trimmingCharacters(in: .whitespacesAndNewlines)
                .trimmingCharacters(in: CharacterSet(charactersIn: "{}"))
            if !isPlaceholder(text) { return text }
        }
        return nil
    }

    private static func isGenericModel(_ value: String) -> Bool {
        let text = value.lowercased()
        return text.contains("system product name")
            || text.contains("to be filled")
            || text.contains("default string")
    }

    private static func isPlaceholder(_ value: String) -> Bool {
        let text = value.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return placeholders.contains(text)
    }

    private static let placeholders: Set<String> = [
        "",
        "none",
        "default string",
        "to be filled by o.e.m.",
        "system serial number",
        "chassis serial number",
        "not specified",
        "not applicable",
        "o.e.m.",
        "0",
        "00000000",
        "123456789",
        "ffffffffffffffff-ffff-ffff-ffff-ffffffffffff",
        "ffffffff-ffff-ffff-ffff-ffffffffffff",
    ]

    private static func required(_ value: String, _ limit: Int) -> String {
        let text = clip(value, limit)
        return text.isEmpty ? "未知" : text
    }

    private static func clip(_ value: String, _ limit: Int) -> String {
        let text = normalizeSpaces(value)
        if text.unicodeScalars.count <= limit { return text }
        var scalars = String.UnicodeScalarView()
        for scalar in text.unicodeScalars.prefix(limit) {
            scalars.append(scalar)
        }
        return String(scalars)
    }

    private static func normalizeSpaces(_ value: String) -> String {
        value.replacingOccurrences(of: "\u{00A0}", with: " ")
            .replacingOccurrences(of: "\u{202F}", with: " ")
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private static func sysctlString(_ name: String) -> String? {
        var size = 0
        guard sysctlbyname(name, nil, &size, nil, 0) == 0, size > 1 else { return nil }
        var buffer = [CChar](repeating: 0, count: size)
        guard sysctlbyname(name, &buffer, &size, nil, 0) == 0 else { return nil }
        let text = String(cString: buffer).trimmingCharacters(in: .whitespacesAndNewlines)
        return text.isEmpty ? nil : text
    }

    private static func sysctlUInt64(_ name: String) -> UInt64? {
        var value: UInt64 = 0
        var size = MemoryLayout<UInt64>.size
        guard sysctlbyname(name, &value, &size, nil, 0) == 0, value > 0 else { return nil }
        return value
    }
}

private struct ProfilerSnapshot {
    var machineName: String?
    var machineModel: String?
    var chip: String?
    var cpu: String?
    var memory: String?
    var serial: String?
    var gpus: [String] = []

    static func load() -> ProfilerSnapshot {
        guard let data = run(),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return ProfilerSnapshot()
        }
        var snapshot = ProfilerSnapshot()
        if let hardware = (root["SPHardwareDataType"] as? [[String: Any]])?.first {
            snapshot.machineName = text(hardware["machine_name"])
            snapshot.machineModel = text(hardware["machine_model"])
            snapshot.chip = text(hardware["chip_type"])
            snapshot.cpu = text(hardware["cpu_type"])
            snapshot.memory = text(hardware["physical_memory"])
            snapshot.serial = text(hardware["serial_number"])
        }
        if let displays = root["SPDisplaysDataType"] as? [[String: Any]] {
            for item in displays {
                if let model = text(item["sppci_model"]) {
                    snapshot.gpus.append(model)
                } else if let name = text(item["_name"]) {
                    snapshot.gpus.append(name)
                }
            }
        }
        return snapshot
    }

    private static func text(_ value: Any?) -> String? {
        guard let text = value as? String else { return nil }
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? nil : trimmed
    }

    private static func run() -> Data? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/sbin/system_profiler")
        process.arguments = ["SPHardwareDataType", "SPDisplaysDataType", "-json"]
        let output = Pipe()
        process.standardOutput = output
        process.standardError = Pipe()
        do {
            try process.run()
        } catch {
            return nil
        }
        let deadline = Date().addingTimeInterval(8)
        while process.isRunning && Date() < deadline {
            Thread.sleep(forTimeInterval: 0.05)
        }
        if process.isRunning {
            process.terminate()
            process.waitUntilExit()
            return nil
        }
        return output.fileHandleForReading.readDataToEndOfFile()
    }
}

private struct PlatformRegistry {
    var serial: String?
    var uuid: String?
    var model: String?
    var manufacturer: String?
    var board: String?

    static func load() -> PlatformRegistry {
        let service = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("IOPlatformExpertDevice"))
        guard service != 0 else { return PlatformRegistry() }
        defer { IOObjectRelease(service) }
        var registry = PlatformRegistry()
        registry.serial = first(service, "IOPlatformSerialNumber")
        registry.uuid = first(service, "IOPlatformUUID")
        registry.model = first(service, "model")
        registry.manufacturer = first(service, "manufacturer")
        let compatible = strings(service, "compatible")
        let target = first(service, "target-type")
        registry.board = compatible.first { $0.hasSuffix("AP") } ?? target ?? compatible.first
        return registry
    }

    private static func first(_ service: io_registry_entry_t, _ key: String) -> String? {
        strings(service, key).first
    }

    private static func strings(_ service: io_registry_entry_t, _ key: String) -> [String] {
        guard let raw = copy(service, key) else { return [] }
        if let text = raw as? String { return split(text) }
        if let data = raw as? Data, let text = String(data: data, encoding: .utf8) {
            return split(text)
        }
        return []
    }

    private static func copy(_ service: io_registry_entry_t, _ key: String) -> Any? {
        guard let unmanaged = IORegistryEntryCreateCFProperty(service, key as CFString, kCFAllocatorDefault, 0) else {
            return nil
        }
        return unmanaged.takeRetainedValue()
    }

    private static func split(_ text: String) -> [String] {
        text.components(separatedBy: "\0").map {
            $0.trimmingCharacters(in: .whitespacesAndNewlines.union(.controlCharacters))
        }.filter { !$0.isEmpty }
    }
}
