import AppKit

final class StatusWindowController: NSObject, NSWindowDelegate {
    private let window: NSWindow
    private let textView: NSTextView
    private let result = NSTextField(wrappingLabelWithString: "")
    private let reportButton = NSButton(title: "更新", target: nil, action: nil)
    private let closeButton = NSButton(title: "关闭", target: nil, action: nil)
    private var loadGeneration = 0
    var onReport: (() async -> AgentConfig?)?

    override init() {
        window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 540, height: 400),
            styleMask: [.titled, .closable],
            backing: .buffered,
            defer: false
        )
        let scroll = NSScrollView(frame: NSRect(x: 16, y: 60, width: 508, height: 324))
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false
        scroll.borderType = .noBorder
        scroll.autoresizingMask = [.width, .height]
        textView = NSTextView(frame: scroll.bounds)
        textView.minSize = NSSize(width: 0, height: 0)
        textView.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = false
        textView.autoresizingMask = [.width]
        textView.textContainer?.containerSize = NSSize(width: scroll.contentSize.width, height: CGFloat.greatestFiniteMagnitude)
        textView.textContainer?.widthTracksTextView = true
        textView.isEditable = false
        textView.isSelectable = true
        textView.isRichText = false
        textView.drawsBackground = false
        textView.backgroundColor = .clear
        textView.font = .systemFont(ofSize: 13)
        textView.textColor = .labelColor
        textView.textContainerInset = NSSize(width: 4, height: 8)
        scroll.documentView = textView
        super.init()

        window.title = "本机信息"
        window.delegate = self
        window.isReleasedWhenClosed = false
        window.isRestorable = false
        window.level = .floating
        window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        window.contentView?.addSubview(scroll)

        reportButton.target = self
        reportButton.action = #selector(reportClicked)
        reportButton.bezelStyle = .rounded
        reportButton.frame = NSRect(x: 20, y: 16, width: 88, height: 30)
        closeButton.target = self
        closeButton.action = #selector(closeClicked)
        closeButton.bezelStyle = .rounded
        closeButton.keyEquivalent = "\u{1b}"
        closeButton.frame = NSRect(x: 116, y: 16, width: 88, height: 30)
        result.frame = NSRect(x: 214, y: 10, width: 306, height: 40)
        result.font = .systemFont(ofSize: 12)
        result.maximumNumberOfLines = 2
        result.lineBreakMode = .byTruncatingTail
        result.preferredMaxLayoutWidth = 306
        window.contentView?.addSubview(reportButton)
        window.contentView?.addSubview(closeButton)
        window.contentView?.addSubview(result)
    }

    func present(_ config: AgentConfig) {
        showResult(config)
        loadMachine(companyCode: config.companyCode)
        NSApp.activate(ignoringOtherApps: true)
        window.center()
        window.makeKeyAndOrderFront(nil)
        NSApp.runModal(for: window)
        window.orderOut(nil)
    }

    func showResult(_ config: AgentConfig) {
        let message = config.lastReportMessage.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !message.isEmpty else {
            result.stringValue = ""
            return
        }
        let when: String
        if let date = config.lastReportAt {
            let formatter = DateFormatter()
            formatter.locale = Locale(identifier: "zh_CN")
            formatter.dateFormat = "MM-dd HH:mm"
            when = formatter.string(from: date) + " "
        } else {
            when = ""
        }
        result.stringValue = when + message
        result.textColor = config.lastReportOk
            ? NSColor(srgbRed: 15 / 255, green: 123 / 255, blue: 58 / 255, alpha: 1)
            : NSColor(srgbRed: 180 / 255, green: 35 / 255, blue: 24 / 255, alpha: 1)
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        loadGeneration += 1
        NSApp.stopModal(withCode: .cancel)
        return true
    }

    private func loadMachine(companyCode: String) {
        setBody("正在读取本机信息…")
        loadGeneration += 1
        let generation = loadGeneration
        let code = AgentConfig.normalizeCode(companyCode)
        DispatchQueue.global(qos: .userInitiated).async {
            let text: String
            do {
                let info = try MachineInfo.read()
                text = Self.describe(info, companyCode: code)
            } catch {
                text = (error as? AgentError)?.message ?? error.localizedDescription
            }
            DispatchQueue.main.async { [weak self] in
                guard let self, generation == self.loadGeneration else { return }
                self.setBody(text)
            }
        }
    }

    @objc private func reportClicked() {
        guard let onReport else { return }
        reportButton.isEnabled = false
        Task { @MainActor in
            let config = await onReport()
            if let config { showResult(config) }
            reportButton.isEnabled = true
        }
    }

    @objc private func closeClicked() {
        loadGeneration += 1
        NSApp.stopModal(withCode: .cancel)
        window.orderOut(nil)
    }

    private func setBody(_ text: String) {
        textView.string = text
        textView.font = .systemFont(ofSize: 13)
        textView.textColor = .labelColor
        let range = NSRange(location: 0, length: (text as NSString).length)
        if range.length > 0 {
            textView.textStorage?.addAttribute(.font, value: NSFont.systemFont(ofSize: 13), range: range)
            textView.textStorage?.addAttribute(.foregroundColor, value: NSColor.labelColor, range: range)
        }
    }

    private static func describe(_ info: MachineInfo, companyCode: String) -> String {
        let company = companyCode.isEmpty ? "尚未填写，请先打开设置" : companyCode
        return """
        公司代码：\(company)
        计算机名：\(info.hostname)
        SN：\(info.sn)
        IP：\(info.ip)
        系统用户名：\(info.computerUsernames)
        CPU：\(info.cpu)
        内存：\(info.ram)
        显卡：\(info.graphicCard)
        主板：\(info.motherboard)
        型号：\(info.model)

        更新时按公司代码归入对应公司，并按 SN 更新已有电脑。购买日期、使用者和备注仍在网页里维护。
        """
    }
}
