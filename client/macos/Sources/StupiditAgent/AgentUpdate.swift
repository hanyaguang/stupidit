import Foundation

enum AgentUpdate {
    static func launch(package: URL) throws {
        let script = FileManager.default.temporaryDirectory.appendingPathComponent("stupidit-upgrade.sh")
        let current = Bundle.main.bundleURL.path
        let installed = "/Applications/信息系统客户端.app"
        let body = """
        #!/bin/bash
        PID="$1"
        PKG="$2"
        APP="$3"
        while kill -0 "$PID" 2>/dev/null; do
          sleep 1
        done
        if osascript -e 'on run argv
          do shell script "installer -pkg " & quoted form of item 1 of argv & " -target /" with administrator privileges
        end run' "$PKG"; then
          rm -f "$PKG"
          open "\(installed)"
        else
          open "$APP"
        fi
        rm -f "$0"
        """
        try body.write(to: script, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: script.path)
        let shell = Process()
        shell.executableURL = URL(fileURLWithPath: "/bin/bash")
        shell.arguments = [
            "-c",
            "nohup /bin/bash \(quote(script.path)) \(ProcessInfo.processInfo.processIdentifier) \(quote(package.path)) \(quote(current)) >/tmp/stupidit-upgrade.log 2>&1 &",
        ]
        try shell.run()
        shell.waitUntilExit()
    }

    private static func quote(_ value: String) -> String {
        "'" + value.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }
}

final class FileDownload: NSObject, URLSessionDownloadDelegate {
    private let onProgress: (Int) -> Void
    private var continuation: CheckedContinuation<URL, Error>?
    private var session: URLSession?
    private var failed = false

    init(progress: @escaping (Int) -> Void) {
        onProgress = progress
    }

    func start(_ request: URLRequest) async throws -> URL {
        try await withCheckedThrowingContinuation { continuation in
            self.continuation = continuation
            let session = URLSession(configuration: .default, delegate: self, delegateQueue: nil)
            self.session = session
            session.downloadTask(with: request).resume()
        }
    }

    func urlSession(
        _ session: URLSession,
        downloadTask: URLSessionDownloadTask,
        didWriteData bytesWritten: Int64,
        totalBytesWritten: Int64,
        totalBytesExpectedToWrite: Int64
    ) {
        guard totalBytesExpectedToWrite > 0 else { return }
        let value = Int(min(100, totalBytesWritten * 100 / totalBytesExpectedToWrite))
        DispatchQueue.main.async { self.onProgress(value) }
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
        let status = (downloadTask.response as? HTTPURLResponse)?.statusCode ?? 0
        let destination = FileManager.default.temporaryDirectory.appendingPathComponent("stupidit-setup.pkg")
        do {
            if !(200..<300).contains(status) {
                let data = (try? Data(contentsOf: location)) ?? Data()
                failed = true
                continuation?.resume(throwing: AgentError(message: Self.message(data)))
                continuation = nil
                return
            }
            try? FileManager.default.removeItem(at: destination)
            try FileManager.default.moveItem(at: location, to: destination)
            continuation?.resume(returning: destination)
        } catch {
            failed = true
            continuation?.resume(throwing: error)
        }
        continuation = nil
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        if let error, continuation != nil, !failed {
            continuation?.resume(throwing: error)
            continuation = nil
        }
        session.finishTasksAndInvalidate()
    }

    private static func message(_ data: Data) -> String {
        guard let object = try? JSONSerialization.jsonObject(with: data) else { return "安装包下载失败" }
        var parts: [String] = []
        func collect(_ value: Any) {
            switch value {
            case let text as String:
                let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
                if !trimmed.isEmpty { parts.append(trimmed) }
            case let list as [Any]:
                list.forEach(collect)
            case let object as [String: Any]:
                object.values.forEach(collect)
            default:
                break
            }
        }
        collect(object)
        return parts.isEmpty ? "安装包下载失败" : parts.joined(separator: "；")
    }
}
