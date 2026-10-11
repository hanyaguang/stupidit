import CoreWLAN
import Darwin
import Foundation
import SystemConfiguration

struct NetTestShare: Sendable {
    var unc: String
    var filename: String
}

struct NetTestTarget: Sendable {
    var firmName: String
    var pingHost: String
    var tracertHost: String
    var shares: [NetTestShare]
}

struct NetTestRecord {
    var kind: String
    var title: String
    var ok: Bool
    var summary: String
    var detail: [String: Any]

    func payload() -> [String: Any] {
        [
            "kind": kind,
            "title": title,
            "ok": ok,
            "summary": summary,
            "detail": detail,
        ]
    }
}

final class TestCancel: @unchecked Sendable {
    private let lock = NSLock()
    private var flag = false
    var isCancelled: Bool {
        lock.lock()
        defer { lock.unlock() }
        return flag
    }

    func cancel() {
        lock.lock()
        flag = true
        lock.unlock()
    }
}

enum NetworkTester {
    static func run(_ target: NetTestTarget, progress: @escaping (String) -> Void, cancel: TestCancel) async -> [NetTestRecord] {
        var records: [NetTestRecord] = []
        records.append(ping(target.pingHost, progress: progress, cancel: cancel))
        if cancel.isCancelled { return records }
        records.append(traceroute(target.tracertHost, progress: progress, cancel: cancel))
        if cancel.isCancelled { return records }
        records.append(contentsOf: adapters(progress: progress))
        for share in target.shares {
            if cancel.isCancelled { break }
            records.append(contentsOf: copyShare(share, progress: progress, cancel: cancel))
        }
        return records
    }

    private static func ping(_ host: String, progress: (String) -> Void, cancel: TestCancel) -> NetTestRecord {
        progress("正在 ping \(host)")
        guard validHost(host) else {
            return record("ping", "Ping \(host)", false, "服务器地址不正确", ["host": host])
        }
        let result = runCommand("/sbin/ping", ["-c", "4", "-W", "2000", host], timeout: 20, cancel: cancel)
        if cancel.isCancelled { return record("ping", "Ping \(host)", false, "已取消", ["host": host]) }
        let output = result.text
        let sent = firstInt(output, #"(\d+) packets transmitted"#) ?? 4
        let received = firstInt(output, #"(\d+) (?:packets )?received"#) ?? 0
        let loss = sent == 0 ? 100 : (sent - received) * 100 / sent
        let stats = firstMatch(output, #"min/avg/max(?:/stddev)? = ([0-9.]+)/([0-9.]+)/([0-9.]+)"#)
        var detail: [String: Any] = [
            "host": host,
            "sent": sent,
            "received": received,
            "loss_percent": loss,
            "output": clip(output, 8000),
        ]
        if stats.count == 3 {
            detail["min_ms"] = Double(stats[0]) ?? 0
            detail["avg_ms"] = Double(stats[1]) ?? 0
            detail["max_ms"] = Double(stats[2]) ?? 0
        }
        let summary = received == 0
            ? "\(host) 没有响应"
            : "\(host) 丢包 \(loss)%，平均 \(stats.count > 1 ? stats[1] : "0") ms"
        progress(summary)
        return record("ping", "Ping \(host)", received > 0, summary, detail)
    }

    private static func traceroute(_ host: String, progress: (String) -> Void, cancel: TestCancel) -> NetTestRecord {
        progress("正在 traceroute \(host)")
        guard validHost(host) else {
            return record("tracert", "路由 \(host)", false, "服务器地址不正确", ["host": host])
        }
        let result = runCommand("/usr/sbin/traceroute", ["-n", "-m", "20", "-w", "1", host], timeout: 50, cancel: cancel)
        if cancel.isCancelled { return record("tracert", "路由 \(host)", false, "已取消", ["host": host]) }
        var output = result.text.trimmingCharacters(in: .whitespacesAndNewlines)
        if result.timedOut { output = output.isEmpty ? "超时" : output }
        let clipped = clip(output, 8000)
        let hops = clipped.split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.filter { line in
            guard let first = line.first else { return false }
            return first.isNumber
        }
        let addresses = resolve(host)
        let reached = hops.contains { line in
            !line.contains("*") && addresses.contains { line.localizedCaseInsensitiveContains($0) }
        }
        let summary = result.timedOut && !reached
            ? "\(host) 路由跟踪超时"
            : (reached ? "\(host) 已到达，约 \(hops.count) 跳" : "\(host) 没有到达")
        progress(summary)
        return record("tracert", "路由 \(host)", reached && !result.timedOut, summary, [
            "host": host,
            "reached": reached,
            "hops": hops.count,
            "output": clipped,
        ])
    }

    private static func adapters(progress: (String) -> Void) -> [NetTestRecord] {
        progress("正在读取网卡")
        let ports = hardwarePorts()
        let wifi = wifiNames()
        let radios = wifiRadios()
        let speeds = interfaceSpeeds()
        var seen = Set<String>()
        var records: [NetTestRecord] = []
        var pointer: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&pointer) == 0, let first = pointer else {
            return [record("adapter", "网卡", false, "没有已连接的网卡", ["status": "Down"])]
        }
        defer { freeifaddrs(pointer) }
        var names: [String] = []
        var cursor: UnsafeMutablePointer<ifaddrs>? = first
        while let current = cursor {
            let name = String(cString: current.pointee.ifa_name)
            let flags = Int32(current.pointee.ifa_flags)
            if (flags & IFF_UP) != 0, (flags & IFF_LOOPBACK) == 0, isPhysical(name), !seen.contains(name) {
                seen.insert(name)
                names.append(name)
            }
            cursor = current.pointee.ifa_next
        }
        for name in names {
            let ips = ipv4Addresses(name, from: first)
            if ips.isEmpty && !name.hasPrefix("en") { continue }
            let mac = macAddress(name, from: first)
            let network = interfaceNetwork(name)
            let port = ports[name] ?? name
            let radio = radios[name]
            let ssid = (radio?.ssid.isEmpty == false ? radio?.ssid : nil) ?? wifi[name] ?? ""
            let speed = (speeds[name] ?? 0) > 0 ? speeds[name]! : (radio?.mbps ?? 0)
            var parts = [port]
            if !ssid.isEmpty { parts.append("WiFi \(ssid)") }
            if !ips.isEmpty { parts.append(ips.joined(separator: "、")) }
            parts.append("\(speed) Mbps")
            records.append(record("adapter", port, true, parts.joined(separator: "，"), [
                "name": port,
                "description": "\(port) (\(name))",
                "status": "Up",
                "ssid": ssid,
                "ips": ips,
                "mac": mac,
                "gateways": network.gateways,
                "dns": network.dns,
                "speed_mbps": speed,
            ]))
        }
        if records.isEmpty {
            records.append(record("adapter", "网卡", false, "没有已连接的网卡", ["status": "Down"]))
        }
        progress("已连接网卡 \(records.filter(\.ok).count) 块")
        return records
    }

    private static func copyShare(_ share: NetTestShare, progress: (String) -> Void, cancel: TestCancel) -> [NetTestRecord] {
        let display = displayPath(share)
        guard let parsed = parseUNC(share.unc) else {
            let message = "共享地址不正确"
            return [record("smb", "下载 \(display)", false, message, shareDetail(share, "下载", 0, 0, 0, false, message))]
        }
        let mounted = openShare(host: parsed.host, share: parsed.share)
        defer { mounted.cleanup() }
        guard let root = mounted.root else {
            let message = mounted.error.isEmpty ? "无法连接共享" : mounted.error
            return [
                record("smb", "下载 \(display)", false, message, shareDetail(share, "下载", 0, 0, 0, false, message)),
                record("smb", "上传 \(share.unc)", false, "没有可上传的数据", shareDetail(share, "上传", 0, 0, 0, false, "没有可上传的数据")),
            ]
        }
        let source = (root as NSString).appendingPathComponent(share.filename)
        let local = FileManager.default.temporaryDirectory.appendingPathComponent("stupidit-nettest-\(UUID().uuidString)").path
        let remoteName = "stupidit-nettest-\(UUID().uuidString).bin"
        let remote = (root as NSString).appendingPathComponent(remoteName)
        defer {
            try? FileManager.default.removeItem(atPath: local)
            try? FileManager.default.removeItem(atPath: remote)
        }
        progress("正在下载 \(display)")
        let download = measureCopy(from: source, to: local, cancel: cancel)
        let downloadRecord = speedRecord(share, "下载", display, download)
        progress(downloadRecord.summary)
        progress("正在上传到 \(share.unc)")
        let upload: CopyMeasure
        if download.total <= 0 {
            upload = CopyMeasure(total: 0, seconds: 0, stopped: false, error: "没有可上传的数据")
        } else {
            upload = measureCopy(from: local, to: remote, cancel: cancel)
        }
        let uploadRecord = speedRecord(share, "上传", share.unc, upload)
        progress(uploadRecord.summary)
        return [downloadRecord, uploadRecord]
    }

    private static func measureCopy(from source: String, to destination: String, cancel: TestCancel) -> CopyMeasure {
        guard let input = FileHandle(forReadingAtPath: source) else {
            return CopyMeasure(total: 0, seconds: 0, stopped: false, error: "无法读取 \(source)")
        }
        FileManager.default.createFile(atPath: destination, contents: nil)
        guard let output = FileHandle(forWritingAtPath: destination) else {
            return CopyMeasure(total: 0, seconds: 0, stopped: false, error: "无法写入 \(destination)")
        }
        let started = Date()
        let deadline = started.addingTimeInterval(60)
        var total: Int64 = 0
        var stopped = false
        var failure = ""
        while failure.isEmpty {
            if cancel.isCancelled {
                failure = "已取消"
                break
            }
            if Date() >= deadline {
                stopped = true
                break
            }
            let chunk: Data
            do {
                guard let data = try input.read(upToCount: 128 * 1024), !data.isEmpty else { break }
                chunk = data
            } catch let readError {
                failure = readError.localizedDescription
                break
            }
            do {
                try output.write(contentsOf: chunk)
                total += Int64(chunk.count)
            } catch let writeError {
                failure = writeError.localizedDescription
                break
            }
        }
        try? input.close()
        try? output.close()
        return CopyMeasure(total: total, seconds: Date().timeIntervalSince(started), stopped: stopped, error: failure)
    }

    private static func speedRecord(_ share: NetTestShare, _ direction: String, _ titlePath: String, _ measured: CopyMeasure) -> NetTestRecord {
        if !measured.error.isEmpty && measured.total <= 0 {
            return record("smb", "\(direction) \(titlePath)", false, measured.error, shareDetail(share, direction, 0, measured.seconds, 0, measured.stopped, measured.error))
        }
        if measured.total <= 0 {
            let empty = measured.stopped ? "\(direction)在 1 分钟内没有数据" : "\(direction)没有读到数据"
            return record("smb", "\(direction) \(titlePath)", false, empty, shareDetail(share, direction, 0, measured.seconds, 0, measured.stopped, empty))
        }
        let seconds = max(measured.seconds, 0.001)
        let mbps = (Double(measured.total) * 8 / seconds / 1_000_000 * 100).rounded() / 100
        let summary = measured.stopped
            ? "\(direction)速度 \(mbps) Mbps，已测 60 秒，\(formatSize(measured.total))"
            : "\(direction)速度 \(mbps) Mbps，\(formatSize(measured.total))"
        return record("smb", "\(direction) \(titlePath)", true, summary, shareDetail(share, direction, measured.total, seconds, mbps, measured.stopped, ""))
    }

    private static func shareDetail(_ share: NetTestShare, _ direction: String, _ bytes: Int64, _ seconds: Double, _ mbps: Double, _ stopped: Bool, _ error: String) -> [String: Any] {
        var detail: [String: Any] = [
            "unc": share.unc,
            "filename": share.filename,
            "direction": direction,
            "bytes": Int(bytes),
            "seconds": (seconds * 1000).rounded() / 1000,
            "mbps": mbps,
            "stopped": stopped,
        ]
        if !error.isEmpty { detail["error"] = error }
        return detail
    }

    private struct ShareMount {
        var root: String?
        var error: String
        var cleanup: () -> Void
    }

    private static func openShare(host: String, share: String) -> ShareMount {
        if let existing = existingMount(host: host, share: share) {
            return ShareMount(root: existing, error: "", cleanup: {})
        }
        let point = FileManager.default.temporaryDirectory.appendingPathComponent("stupidit-smb-\(UUID().uuidString)")
        do {
            try FileManager.default.createDirectory(at: point, withIntermediateDirectories: true)
        } catch {
            return ShareMount(root: nil, error: error.localizedDescription, cleanup: {})
        }
        let encodedShare = share.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) ?? share
        let result = runCommand("/sbin/mount_smbfs", ["-N", "//guest@\(host)/\(encodedShare)", point.path], timeout: 20, cancel: TestCancel())
        if result.status == 0 {
            return ShareMount(root: point.path, error: "", cleanup: {
                _ = runCommand("/sbin/umount", [point.path], timeout: 10, cancel: TestCancel())
                try? FileManager.default.removeItem(at: point)
            })
        }
        try? FileManager.default.removeItem(at: point)
        let message = result.text.trimmingCharacters(in: .whitespacesAndNewlines)
        return ShareMount(root: nil, error: message.isEmpty ? "无法连接共享 //\(host)/\(share)" : message, cleanup: {})
    }

    private static func existingMount(host: String, share: String) -> String? {
        let result = runCommand("/sbin/mount", [], timeout: 5, cancel: TestCancel())
        for line in result.text.split(separator: "\n") {
            let text = String(line)
            guard text.localizedCaseInsensitiveContains("smbfs") else { continue }
            guard text.localizedCaseInsensitiveContains(host), text.localizedCaseInsensitiveContains(share) else { continue }
            guard let onRange = text.range(of: " on ") else { continue }
            let rest = text[onRange.upperBound...]
            guard let end = rest.range(of: " (") else { continue }
            let path = String(rest[..<end.lowerBound])
            if FileManager.default.fileExists(atPath: path) { return path }
        }
        return nil
    }

    private static func parseUNC(_ unc: String) -> (host: String, share: String)? {
        var text = unc.replacingOccurrences(of: "\\", with: "/")
        while text.hasPrefix("/") { text.removeFirst() }
        let parts = text.split(separator: "/").map(String.init).filter { !$0.isEmpty }
        guard parts.count >= 2 else { return nil }
        return (parts[0], parts[1])
    }

    private static func displayPath(_ share: NetTestShare) -> String {
        let base = share.unc.replacingOccurrences(of: "/", with: "\\")
        if base.hasSuffix("\\") { return base + share.filename }
        return base + "\\" + share.filename
    }

    private static func hardwarePorts() -> [String: String] {
        let result = runCommand("/usr/sbin/networksetup", ["-listallhardwareports"], timeout: 8, cancel: TestCancel())
        var map: [String: String] = [:]
        var port = ""
        for raw in result.text.split(separator: "\n") {
            let line = raw.trimmingCharacters(in: .whitespaces)
            if line.hasPrefix("Hardware Port:") || line.hasPrefix("硬件端口:") {
                port = line.split(separator: ":", maxSplits: 1).last.map { String($0).trimmingCharacters(in: .whitespaces) } ?? ""
            } else if line.hasPrefix("Device:") || line.hasPrefix("设备:") {
                let device = line.split(separator: ":", maxSplits: 1).last.map { String($0).trimmingCharacters(in: .whitespaces) } ?? ""
                if !device.isEmpty && !port.isEmpty { map[device] = port }
            }
        }
        return map
    }

    private static func wifiRadios() -> [String: (ssid: String, mbps: Int)] {
        var map: [String: (ssid: String, mbps: Int)] = [:]
        for iface in CWWiFiClient.shared().interfaces() ?? [] {
            guard let name = iface.interfaceName, !name.isEmpty else { continue }
            let rate = iface.transmitRate()
            map[name] = (iface.ssid() ?? "", rate > 0 ? Int(rate.rounded()) : 0)
        }
        return map
    }

    private static func wifiNames() -> [String: String] {
        let ports = hardwarePorts()
        var names: [String: String] = [:]
        for (device, port) in ports where port.localizedCaseInsensitiveContains("wi-fi") || port.contains("无线") {
            let result = runCommand("/usr/sbin/networksetup", ["-getairportnetwork", device], timeout: 8, cancel: TestCancel())
            let line = result.text.trimmingCharacters(in: .whitespacesAndNewlines)
            guard let split = line.split(separator: ":", maxSplits: 1).last else { continue }
            let value = split.trimmingCharacters(in: .whitespaces)
            if value.isEmpty || line.localizedCaseInsensitiveContains("not associated") || line.contains("没有") { continue }
            names[device] = value
        }
        return names
    }

    private static func interfaceSpeeds() -> [String: Int] {
        let result = runCommand("/sbin/ifconfig", ["-a"], timeout: 8, cancel: TestCancel())
        var map: [String: Int] = [:]
        var current = ""
        for raw in result.text.split(separator: "\n") {
            let line = String(raw)
            if !line.hasPrefix("\t"), !line.hasPrefix(" "), let name = line.split(separator: ":").first {
                current = String(name)
            }
            guard line.contains("media:"), let match = firstMatch(line, #"([0-9]+)base"#).first, let speed = Int(match) else { continue }
            map[current] = speed
        }
        return map
    }

    private static func interfaceNetwork(_ name: String) -> (gateways: [String], dns: [String]) {
        var gateways: [String] = []
        var dns: [String] = []
        if let store = SCDynamicStoreCreate(nil, "StupiditAgent" as CFString, nil, nil) {
            if let ipv4 = SCDynamicStoreCopyValue(store, "State:/Network/Interface/\(name)/IPv4" as CFString) as? [String: Any] {
                if let router = ipv4["Router"] as? String, router.contains(".") { gateways = [router] }
            }
            if let dnsInfo = SCDynamicStoreCopyValue(store, "State:/Network/Interface/\(name)/DNS" as CFString) as? [String: Any],
               let servers = dnsInfo["ServerAddresses"] as? [String] {
                dns = servers.filter { $0.contains(".") }
            }
            if dns.isEmpty, let global = SCDynamicStoreCopyValue(store, "State:/Network/Global/DNS" as CFString) as? [String: Any],
               let servers = global["ServerAddresses"] as? [String] {
                dns = servers.filter { $0.contains(".") }
            }
        }
        return (gateways, dns)
    }

    private static func ipv4Addresses(_ name: String, from first: UnsafeMutablePointer<ifaddrs>) -> [String] {
        var values: [String] = []
        var cursor: UnsafeMutablePointer<ifaddrs>? = first
        while let current = cursor {
            if String(cString: current.pointee.ifa_name) == name,
               let address = current.pointee.ifa_addr,
               address.pointee.sa_family == sa_family_t(AF_INET) {
                var host = [CChar](repeating: 0, count: Int(NI_MAXHOST))
                if getnameinfo(address, socklen_t(address.pointee.sa_len), &host, socklen_t(host.count), nil, 0, NI_NUMERICHOST) == 0 {
                    let ip = String(cString: host)
                    if !ip.hasPrefix("127.") && ip != "0.0.0.0" { values.append(ip) }
                }
            }
            cursor = current.pointee.ifa_next
        }
        return values
    }

    private static func macAddress(_ name: String, from first: UnsafeMutablePointer<ifaddrs>) -> String {
        var cursor: UnsafeMutablePointer<ifaddrs>? = first
        while let current = cursor {
            if String(cString: current.pointee.ifa_name) == name,
               let address = current.pointee.ifa_addr,
               address.pointee.sa_family == UInt8(AF_LINK) {
                let link = UnsafeRawPointer(address).assumingMemoryBound(to: sockaddr_dl.self)
                let nlen = Int(link.pointee.sdl_nlen)
                let alen = Int(link.pointee.sdl_alen)
                if alen > 0 {
                    return withUnsafeBytes(of: link.pointee.sdl_data) { raw in
                        let bytes = raw.bindMemory(to: UInt8.self)
                        return (0..<alen).map { String(format: "%02X", bytes[nlen + $0]) }.joined(separator: "-")
                    }
                }
            }
            cursor = current.pointee.ifa_next
        }
        return ""
    }

    private static func isPhysical(_ name: String) -> Bool {
        let skipped = ["utun", "awdl", "llw", "gif", "stf", "bridge", "ap", "pktap", "ipsec", "lo"]
        return !skipped.contains { name == $0 || name.hasPrefix($0) }
    }

    private static func resolve(_ host: String) -> [String] {
        var hints = addrinfo()
        hints.ai_socktype = SOCK_STREAM
        hints.ai_family = AF_UNSPEC
        var info: UnsafeMutablePointer<addrinfo>?
        var values = [host]
        guard getaddrinfo(host, nil, &hints, &info) == 0, let info else { return values }
        defer { freeaddrinfo(info) }
        var cursor: UnsafeMutablePointer<addrinfo>? = info
        while let current = cursor {
            if let address = current.pointee.ai_addr {
                var buffer = [CChar](repeating: 0, count: Int(NI_MAXHOST))
                if getnameinfo(address, current.pointee.ai_addrlen, &buffer, socklen_t(buffer.count), nil, 0, NI_NUMERICHOST) == 0 {
                    values.append(String(cString: buffer))
                }
            }
            cursor = current.pointee.ai_next
        }
        return values
    }

    private static func validHost(_ host: String) -> Bool {
        guard !host.isEmpty, host.count <= 253, !host.contains("..") else { return false }
        return host.range(of: #"^[A-Za-z0-9.-]+$"#, options: .regularExpression) != nil
    }

    private struct CommandResult {
        var status: Int32
        var text: String
        var timedOut: Bool
    }

    private struct CopyMeasure {
        var total: Int64
        var seconds: Double
        var stopped: Bool
        var error: String
    }

    private static func runCommand(_ path: String, _ arguments: [String], timeout: TimeInterval, cancel: TestCancel) -> CommandResult {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: path)
        process.arguments = arguments
        var environment = ProcessInfo.processInfo.environment
        environment["LC_ALL"] = "C"
        process.environment = environment
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = pipe
        do {
            try process.run()
        } catch {
            return CommandResult(status: 1, text: error.localizedDescription, timedOut: false)
        }
        let deadline = Date().addingTimeInterval(timeout)
        var timedOut = false
        while process.isRunning && Date() < deadline {
            if cancel.isCancelled {
                process.terminate()
                break
            }
            Thread.sleep(forTimeInterval: 0.1)
        }
        if process.isRunning {
            timedOut = true
            process.terminate()
            process.waitUntilExit()
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        let text = String(data: data, encoding: .utf8) ?? ""
        return CommandResult(status: process.terminationStatus, text: text, timedOut: timedOut)
    }

    private static func record(_ kind: String, _ title: String, _ ok: Bool, _ summary: String, _ detail: [String: Any]) -> NetTestRecord {
        NetTestRecord(kind: kind, title: String(title.prefix(160)), ok: ok, summary: String(summary.prefix(500)), detail: detail)
    }

    private static func clip(_ text: String, _ limit: Int) -> String {
        text.count <= limit ? text : String(text.prefix(limit))
    }

    private static func formatSize(_ bytes: Int64) -> String {
        if bytes >= 1024 * 1024 { return String(format: "%.1f MB", Double(bytes) / 1024 / 1024) }
        if bytes >= 1024 { return String(format: "%.1f KB", Double(bytes) / 1024) }
        return "\(bytes) B"
    }

    private static func firstInt(_ text: String, _ pattern: String) -> Int? {
        Int(firstMatch(text, pattern).first ?? "")
    }

    private static func firstMatch(_ text: String, _ pattern: String) -> [String] {
        guard let regex = try? NSRegularExpression(pattern: pattern) else { return [] }
        let range = NSRange(text.startIndex..., in: text)
        guard let match = regex.firstMatch(in: text, range: range) else { return [] }
        return (1..<match.numberOfRanges).compactMap { index in
            Range(match.range(at: index), in: text).map { String(text[$0]) }
        }
    }
}
