import Foundation

struct AgentError: Error, CustomStringConvertible, LocalizedError, Sendable {
    let message: String
    var description: String { message }
    var errorDescription: String? { message }
}

struct AgentConfig: Codable, Sendable {
    var serverURL: String = "http://127.0.0.1:8000"
    var token: String = ""
    var username: String = ""
    var companyCode: String = ""
    var intervalMinutes: Int = 30
    var startAtLogin: Bool = false
    var lastReportAt: Date?
    var lastReportMessage: String = ""
    var lastReportOk: Bool = false

    enum CodingKeys: String, CodingKey {
        case serverURL = "ServerUrl"
        case token = "Token"
        case username = "Username"
        case companyCode = "CompanyCode"
        case intervalMinutes = "IntervalMinutes"
        case startAtLogin = "StartAtLogin"
        case startWithWindows = "StartWithWindows"
        case lastReportAt = "LastReportAt"
        case lastReportMessage = "LastReportMessage"
        case lastReportOk = "LastReportOk"
    }

    static var fileURL: URL {
        if let override = ProcessInfo.processInfo.environment["STUPIDIT_AGENT_CONFIG"]?
            .trimmingCharacters(in: .whitespacesAndNewlines),
           !override.isEmpty {
            return URL(fileURLWithPath: override)
        }
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return base.appendingPathComponent("Stupidit/agent.json")
    }

    static func load() -> AgentConfig {
        guard let data = try? Data(contentsOf: fileURL) else { return AgentConfig() }
        guard var config = try? decoder().decode(AgentConfig.self, from: data) else { return AgentConfig() }
        config.sanitize()
        return config
    }

    func save() {
        var config = self
        config.sanitize()
        do {
            let data = try Self.encoder().encode(config)
            let directory = Self.fileURL.deletingLastPathComponent()
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let temp = Self.fileURL.appendingPathExtension("tmp")
            try data.write(to: temp, options: .atomic)
            if FileManager.default.fileExists(atPath: Self.fileURL.path) {
                _ = try FileManager.default.replaceItemAt(Self.fileURL, withItemAt: temp)
            } else {
                try FileManager.default.moveItem(at: temp, to: Self.fileURL)
            }
        } catch {
            // 磁盘暂时不可写时保留内存中的配置，下次保存会再写。
        }
    }

    static func normalizeCode(_ code: String?) -> String {
        (code ?? "").trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
    }

    static func normalizeURL(_ url: String?) -> String {
        var text = (url ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        while text.hasSuffix("/") {
            text.removeLast()
        }
        return text.isEmpty ? "http://127.0.0.1:8000" : text
    }

    static func clampInterval(_ value: Int) -> Int {
        min(1440, max(5, value))
    }

    mutating func sanitize() {
        serverURL = Self.normalizeURL(serverURL)
        companyCode = Self.normalizeCode(companyCode)
        intervalMinutes = Self.clampInterval(intervalMinutes)
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(serverURL, forKey: .serverURL)
        try container.encode(token, forKey: .token)
        try container.encode(username, forKey: .username)
        try container.encode(companyCode, forKey: .companyCode)
        try container.encode(intervalMinutes, forKey: .intervalMinutes)
        try container.encode(startAtLogin, forKey: .startAtLogin)
        try container.encodeIfPresent(lastReportAt, forKey: .lastReportAt)
        try container.encode(lastReportMessage, forKey: .lastReportMessage)
        try container.encode(lastReportOk, forKey: .lastReportOk)
    }

    init() {}

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        serverURL = try container.decodeIfPresent(String.self, forKey: .serverURL) ?? "http://127.0.0.1:8000"
        token = try container.decodeIfPresent(String.self, forKey: .token) ?? ""
        username = try container.decodeIfPresent(String.self, forKey: .username) ?? ""
        companyCode = try container.decodeIfPresent(String.self, forKey: .companyCode) ?? ""
        intervalMinutes = try container.decodeIfPresent(Int.self, forKey: .intervalMinutes) ?? 30
        if let start = try container.decodeIfPresent(Bool.self, forKey: .startAtLogin) {
            startAtLogin = start
        } else {
            startAtLogin = try container.decodeIfPresent(Bool.self, forKey: .startWithWindows) ?? false
        }
        lastReportMessage = try container.decodeIfPresent(String.self, forKey: .lastReportMessage) ?? ""
        lastReportOk = try container.decodeIfPresent(Bool.self, forKey: .lastReportOk) ?? false
        if let text = try container.decodeIfPresent(String.self, forKey: .lastReportAt) {
            lastReportAt = Self.parseDate(text)
        }
    }

    private static func decoder() -> JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let container = try decoder.singleValueContainer()
            let text = try container.decode(String.self)
            guard let date = parseDate(text) else {
                throw DecodingError.dataCorruptedError(in: container, debugDescription: text)
            }
            return date
        }
        return decoder
    }

    private static func encoder() -> JSONEncoder {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        encoder.dateEncodingStrategy = .custom { date, encoder in
            var container = encoder.singleValueContainer()
            try container.encode(formatDate(date))
        }
        return encoder
    }

    static func formatDate(_ date: Date) -> String {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime]
        return formatter.string(from: date)
    }

    static func parseDate(_ text: String) -> Date? {
        let formatter = ISO8601DateFormatter()
        for options: ISO8601DateFormatter.Options in [
            [.withInternetDateTime, .withFractionalSeconds],
            [.withInternetDateTime],
        ] {
            formatter.formatOptions = options
            if let date = formatter.date(from: text) { return date }
        }
        return nil
    }
}
