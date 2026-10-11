import Foundation

enum AgentClient {
    static func login(serverURL: String, username: String, password: String) async -> (ok: Bool, token: String, username: String, message: String) {
        let name = username.trimmingCharacters(in: .whitespacesAndNewlines)
        if name.isEmpty || password.isEmpty {
            return (false, "", "", "请填写用户名和密码")
        }
        do {
            let (status, data) = try await post(
                serverURL: serverURL,
                path: "api/auth/login/",
                token: nil,
                body: ["username": name, "password": password]
            )
            if !(200..<300).contains(status) {
                return (false, "", "", readError(data, fallback: "登录失败"))
            }
            let object = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
            let token = object?["token"] as? String ?? ""
            let returned = object?["username"] as? String ?? name
            if token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                return (false, "", "", "登录失败")
            }
            return (true, token, returned, "登录成功")
        } catch {
            return (false, "", "", "无法连接服务器，请确认地址和后端是否可用")
        }
    }

    static func report(_ config: AgentConfig) async -> (ok: Bool, message: String) {
        if config.token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return (false, "尚未登录，请先在设置中登录后台账号")
        }
        let companyCode = AgentConfig.normalizeCode(config.companyCode)
        if companyCode.isEmpty {
            return (false, "请先在设置中填写公司代码")
        }

        let info: MachineInfo
        do {
            info = try await Task.detached(priority: .userInitiated) {
                try MachineInfo.read()
            }.value
        } catch let error as AgentError {
            return (false, error.message)
        } catch {
            return (false, "读取本机信息失败：\(error.localizedDescription)")
        }

        var body = info.fields
        body["company_code"] = companyCode
        body["interval_minutes"] = String(AgentConfig.clampInterval(config.intervalMinutes))
        do {
            let (status, data) = try await post(
                serverURL: config.serverURL,
                path: "api/agent/report/",
                token: config.token,
                body: body
            )
            if status == 401 {
                return (false, "登录已失效，请在设置中重新登录")
            }
            if !(200..<300).contains(status) {
                return (false, readError(data, fallback: "更新失败"))
            }
            var created = false
            var firmName = ""
            if let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                created = object["created"] as? Bool ?? false
                firmName = (object["firm_name"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            }
            let company = firmName.isEmpty ? "" : "（\(firmName)）"
            let verb = created ? "已登记" : "已更新"
            return (true, "\(verb) \(info.hostname)\(company)")
        } catch {
            return (false, "无法连接服务器，请确认地址和后端是否可用")
        }
    }

    static var versionText: String {
        let bundled = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String
        let text = (bundled ?? "1.1.0").trimmingCharacters(in: .whitespacesAndNewlines)
        return text.isEmpty ? "1.1.0" : text
    }

    static func checkUpdate(_ config: AgentConfig) async -> (ok: Bool, available: Bool, version: String, message: String) {
        if config.token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return (false, false, "", "尚未登录，请先在设置中登录后台账号")
        }
        do {
            let (status, data) = try await get(serverURL: config.serverURL, path: "download/info/", token: config.token, timeout: 30)
            if status == 401 {
                return (false, false, "", "登录已失效，请在设置中重新登录")
            }
            if !(200..<300).contains(status) {
                return (false, false, "", readError(data, fallback: "无法检查更新"))
            }
            let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
            let macos = root?["macos"] as? [String: Any]
            let ready = macos?["ready"] as? Bool ?? false
            let version = (macos?["version"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            if !ready || version.isEmpty {
                return (false, false, "", "安装包还没有准备好")
            }
            if !isNewer(version, than: versionText) {
                return (true, false, version, "已是最新版本 \(versionText)")
            }
            return (true, true, version, "发现新版本 \(version)")
        } catch {
            return (false, false, "", "无法连接服务器，请确认地址和后端是否可用")
        }
    }

    static func downloadUpdate(_ config: AgentConfig, progress: @escaping (Int) -> Void) async throws -> URL {
        if config.token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            throw AgentError(message: "尚未登录，请先在设置中登录后台账号")
        }
        guard let url = endpoint(config.serverURL, "download/macos/") else {
            throw AgentError(message: "安装包下载失败")
        }
        var request = URLRequest(url: url, timeoutInterval: 600)
        request.setValue("Token \(config.token)", forHTTPHeaderField: "Authorization")
        let file = try await FileDownload(progress: progress).start(request)
        let handle = try FileHandle(forReadingFrom: file)
        let head = try handle.read(upToCount: 4) ?? Data()
        try handle.close()
        if head.prefix(4) != Data("xar!".utf8) {
            try? FileManager.default.removeItem(at: file)
            throw AgentError(message: "下载的安装包无效")
        }
        progress(100)
        return file
    }

    static func loadNetTest(_ config: AgentConfig) async throws -> NetTestTarget {
        try ensureReady(config)
        let code = AgentConfig.normalizeCode(config.companyCode).addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? ""
        let (status, data) = try await get(
            serverURL: config.serverURL,
            path: "api/nettest/agent/config/?company_code=\(code)",
            token: config.token,
            timeout: 30
        )
        if status == 401 {
            throw AgentError(message: "登录已失效，请在设置中重新登录")
        }
        if !(200..<300).contains(status) {
            throw AgentError(message: readError(data, fallback: "无法读取网络测试配置"))
        }
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw AgentError(message: "无法读取网络测试配置")
        }
        var shares: [NetTestShare] = []
        if let list = root["shares"] as? [[String: Any]] {
            for item in list {
                shares.append(NetTestShare(
                    unc: item["unc"] as? String ?? "",
                    filename: item["filename"] as? String ?? ""
                ))
            }
        }
        return NetTestTarget(
            firmName: root["firm_name"] as? String ?? "",
            pingHost: root["ping_host"] as? String ?? "",
            tracertHost: root["tracert_host"] as? String ?? "",
            shares: shares
        )
    }

    static func uploadNetTest(_ config: AgentConfig, hostname: String, username: String, records: [NetTestRecord]) async throws -> Int {
        try ensureReady(config)
        let payload: [String: Any] = [
            "company_code": AgentConfig.normalizeCode(config.companyCode),
            "hostname": hostname,
            "windows_user": username,
            "tested_at": AgentConfig.formatDate(Date()),
            "records": records.map { $0.payload() },
        ]
        let (status, data) = try await postJSON(
            serverURL: config.serverURL,
            path: "api/nettest/agent/results/",
            token: config.token,
            body: payload,
            timeout: 30
        )
        if status == 401 {
            throw AgentError(message: "登录已失效，请在设置中重新登录")
        }
        if !(200..<300).contains(status) {
            throw AgentError(message: readError(data, fallback: "上传失败"))
        }
        let root = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
        return (root?["records"] as? [Any])?.count ?? records.count
    }

    private static func ensureReady(_ config: AgentConfig) throws {
        if config.token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            throw AgentError(message: "尚未登录，请先在设置中登录后台账号")
        }
        if AgentConfig.normalizeCode(config.companyCode).isEmpty {
            throw AgentError(message: "请先在设置中填写公司代码")
        }
    }

    private static func isNewer(_ remote: String, than local: String) -> Bool {
        let left = remote.split(separator: ".").map { Int($0) ?? 0 }
        let right = local.split(separator: ".").map { Int($0) ?? 0 }
        for index in 0..<max(left.count, right.count) {
            let a = index < left.count ? left[index] : 0
            let b = index < right.count ? right[index] : 0
            if a != b { return a > b }
        }
        return false
    }

    private static func get(serverURL: String, path: String, token: String?, timeout: TimeInterval) async throws -> (Int, Data) {
        guard let url = endpoint(serverURL, path) else { throw URLError(.badURL) }
        var request = URLRequest(url: url, timeoutInterval: timeout)
        request.httpMethod = "GET"
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let token, !token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            request.setValue("Token \(token)", forHTTPHeaderField: "Authorization")
        }
        let (data, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        return (status, data)
    }

    private static func postJSON(serverURL: String, path: String, token: String?, body: [String: Any], timeout: TimeInterval) async throws -> (Int, Data) {
        guard let url = endpoint(serverURL, path) else { throw URLError(.badURL) }
        var request = URLRequest(url: url, timeoutInterval: timeout)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let token, !token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            request.setValue("Token \(token)", forHTTPHeaderField: "Authorization")
        }
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        let (data, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        return (status, data)
    }

    private static func post(serverURL: String, path: String, token: String?, body: [String: String]) async throws -> (Int, Data) {
        guard let url = endpoint(serverURL, path) else { throw URLError(.badURL) }
        var request = URLRequest(url: url, timeoutInterval: 20)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let token, !token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            request.setValue("Token \(token)", forHTTPHeaderField: "Authorization")
        }
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        let (data, response) = try await URLSession.shared.data(for: request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        return (status, data)
    }

    private static func endpoint(_ serverURL: String, _ path: String) -> URL? {
        let base = AgentConfig.normalizeURL(serverURL)
        let relative = path.hasPrefix("/") ? String(path.dropFirst()) : path
        return URL(string: base + "/" + relative)
    }

    private static func readError(_ data: Data, fallback: String) -> String {
        guard let object = try? JSONSerialization.jsonObject(with: data.isEmpty ? Data("{}".utf8) : data) else {
            return fallback
        }
        var parts: [String] = []
        collect(object, into: &parts)
        let text = parts.joined(separator: "；")
        return text.isEmpty ? fallback : text
    }

    private static func collect(_ value: Any, into parts: inout [String]) {
        switch value {
        case let text as String:
            let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
            if !trimmed.isEmpty { parts.append(trimmed) }
        case let list as [Any]:
            for item in list { collect(item, into: &parts) }
        case let object as [String: Any]:
            for item in object.values { collect(item, into: &parts) }
        default:
            break
        }
    }
}
