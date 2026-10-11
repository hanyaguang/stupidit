import AppKit

final class UpdateWindowController: NSObject, NSWindowDelegate, @unchecked Sendable {
    private let window: NSWindow
    private let label = NSTextField(labelWithString: "正在下载安装包…")
    private let progress = NSProgressIndicator()
    private let closeButton = NSButton(title: "取消", target: nil, action: nil)
    private var package: URL?

    override init() {
        window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 420, height: 150),
            styleMask: [.titled, .closable],
            backing: .buffered,
            defer: false
        )
        super.init()
        window.title = "升级客户端"
        window.delegate = self
        window.isReleasedWhenClosed = false
        window.level = .floating
        guard let content = window.contentView else { return }
        label.frame = NSRect(x: 20, y: 96, width: 380, height: 24)
        label.font = .systemFont(ofSize: 13)
        progress.frame = NSRect(x: 20, y: 64, width: 380, height: 18)
        progress.minValue = 0
        progress.maxValue = 100
        progress.isIndeterminate = false
        closeButton.target = self
        closeButton.action = #selector(closeClicked)
        closeButton.bezelStyle = .rounded
        closeButton.keyEquivalent = "\u{1b}"
        closeButton.frame = NSRect(x: 312, y: 16, width: 88, height: 32)
        content.addSubview(label)
        content.addSubview(progress)
        content.addSubview(closeButton)
    }

    func download(_ config: AgentConfig) -> URL? {
        package = nil
        label.stringValue = "正在下载安装包…"
        closeButton.title = "取消"
        progress.doubleValue = 0
        NSApp.activate(ignoringOtherApps: true)
        window.center()
        window.makeKeyAndOrderFront(nil)
        Task {
            do {
                let file = try await AgentClient.downloadUpdate(config) { [weak self] value in
                    DispatchQueue.main.async { self?.progress.doubleValue = Double(value) }
                }
                await MainActor.run {
                    self.package = file
                    NSApp.stopModal(withCode: .OK)
                    self.window.orderOut(nil)
                }
            } catch {
                let message = (error as? AgentError)?.message ?? error.localizedDescription
                await MainActor.run {
                    guard self.package == nil else { return }
                    self.label.stringValue = message
                    self.closeButton.title = "关闭"
                }
            }
        }
        let response = NSApp.runModal(for: window)
        window.orderOut(nil)
        return response == .OK ? package : nil
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        NSApp.stopModal(withCode: .cancel)
        return true
    }

    @objc private func closeClicked() {
        NSApp.stopModal(withCode: .cancel)
        window.orderOut(nil)
    }
}
