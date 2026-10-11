import AppKit

final class NetTestWindowController: NSObject, NSWindowDelegate, @unchecked Sendable {
    private let window: NSWindow
    private let intro = NSTextField(wrappingLabelWithString: "正在读取测试配置…")
    private let log = NSTextView()
    private let startButton = NSButton(title: "开始测试", target: nil, action: nil)
    private let result = NSTextField(labelWithString: "")
    private var target: NetTestTarget?
    private var running = false
    private let cancel = TestCancel()

    init(config: AgentConfig) {
        window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 640, height: 480),
            styleMask: [.titled, .closable],
            backing: .buffered,
            defer: false
        )
        super.init()
        window.title = "网络测试"
        window.delegate = self
        window.isReleasedWhenClosed = false
        window.level = .floating
        build()
        loadConfig(config)
    }

    func present() {
        NSApp.activate(ignoringOtherApps: true)
        window.center()
        window.makeKeyAndOrderFront(nil)
        NSApp.runModal(for: window)
        window.orderOut(nil)
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        cancel.cancel()
        NSApp.stopModal()
        return true
    }

    private func build() {
        guard let content = window.contentView else { return }
        intro.frame = NSRect(x: 20, y: 400, width: 600, height: 64)
        intro.maximumNumberOfLines = 3
        intro.font = .systemFont(ofSize: 13)
        content.addSubview(intro)

        let scroll = NSScrollView(frame: NSRect(x: 20, y: 64, width: 600, height: 324))
        scroll.hasVerticalScroller = true
        scroll.borderType = .bezelBorder
        log.frame = scroll.bounds
        log.isEditable = false
        log.isRichText = false
        log.font = .monospacedSystemFont(ofSize: 12, weight: .regular)
        log.autoresizingMask = [.width]
        log.textContainer?.widthTracksTextView = true
        log.isHorizontallyResizable = false
        scroll.documentView = log
        content.addSubview(scroll)

        startButton.target = self
        startButton.action = #selector(startClicked)
        startButton.bezelStyle = .rounded
        startButton.isEnabled = false
        startButton.frame = NSRect(x: 20, y: 16, width: 108, height: 32)
        result.frame = NSRect(x: 140, y: 18, width: 470, height: 24)
        result.font = .systemFont(ofSize: 13)
        result.lineBreakMode = .byTruncatingTail
        content.addSubview(startButton)
        content.addSubview(result)
    }

    private func loadConfig(_ config: AgentConfig) {
        Task {
            do {
                let loaded = try await AgentClient.loadNetTest(config)
                await MainActor.run {
                    self.target = loaded
                    let shares = loaded.shares.isEmpty
                        ? "没有配置共享文件"
                        : loaded.shares.map { display($0) }.joined(separator: "；")
                    self.intro.stringValue = "\(loaded.firmName)\nPing：\(loaded.pingHost)    路由：\(loaded.tracertHost)\n共享：\(shares)"
                    self.startButton.isEnabled = true
                }
            } catch {
                let message = (error as? AgentError)?.message ?? error.localizedDescription
                await MainActor.run { self.intro.stringValue = message }
            }
        }
    }

    @objc private func startClicked() {
        guard !running, let target else { return }
        running = true
        startButton.isEnabled = false
        result.stringValue = ""
        log.string = ""
        let config = AgentConfig.load()
        Task {
            let records = await NetworkTester.run(target, progress: { [weak self] line in
                DispatchQueue.main.async { self?.append(line) }
            }, cancel: cancel)
            if cancel.isCancelled {
                await MainActor.run {
                    self.append("已取消")
                    self.running = false
                    self.startButton.isEnabled = self.target != nil
                }
                return
            }
            do {
                let info = try MachineInfo.read()
                let count = try await AgentClient.uploadNetTest(config, hostname: info.hostname, username: info.computerUsernames, records: records)
                await MainActor.run {
                    let text = "已上传 \(count) 条记录"
                    self.result.textColor = NSColor(srgbRed: 23 / 255, green: 122 / 255, blue: 98 / 255, alpha: 1)
                    self.result.stringValue = text
                    self.append(text)
                    self.running = false
                    self.startButton.isEnabled = true
                }
            } catch {
                let message = (error as? AgentError)?.message ?? error.localizedDescription
                await MainActor.run {
                    self.result.textColor = NSColor(srgbRed: 180 / 255, green: 35 / 255, blue: 24 / 255, alpha: 1)
                    self.result.stringValue = message
                    self.append(message)
                    self.running = false
                    self.startButton.isEnabled = true
                }
            }
        }
    }

    private func append(_ line: String) {
        log.string += (log.string.isEmpty ? "" : "\n") + line
        log.scrollToEndOfDocument(nil)
    }

    private func display(_ share: NetTestShare) -> String {
        let base = share.unc.replacingOccurrences(of: "/", with: "\\")
        return (base.hasSuffix("\\") ? base : base + "\\") + share.filename
    }
}
