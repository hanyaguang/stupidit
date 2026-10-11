import AppKit

final class SettingsWindowController: NSObject, NSWindowDelegate {
    private let window: NSWindow
    private let serverField = NSTextField()
    private let usernameField = NSTextField()
    private let passwordField = NSSecureTextField()
    private let companyField = NSTextField()
    private let intervalField = NSTextField()
    private let stepper = NSStepper()
    private let startupCheck = NSButton(checkboxWithTitle: "登录后自动启动", target: nil, action: nil)
    private let hint = NSTextField(wrappingLabelWithString: "")
    private let saveButton = NSButton(title: "保存", target: nil, action: nil)
    private let cancelButton = NSButton(title: "取消", target: nil, action: nil)
    private var config = AgentConfig()
    private var saveGeneration = 0

    override init() {
        window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 460, height: 340),
            styleMask: [.titled, .closable],
            backing: .buffered,
            defer: false
        )
        super.init()
        window.title = "客户端设置"
        window.delegate = self
        window.isReleasedWhenClosed = false
        window.isRestorable = false
        window.level = .floating
        window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        saveButton.target = self
        saveButton.action = #selector(saveClicked)
        cancelButton.target = self
        cancelButton.action = #selector(cancelClicked)
        stepper.target = self
        stepper.action = #selector(stepperChanged)
        NotificationCenter.default.addObserver(
            self,
            selector: #selector(companyChanged),
            name: NSControl.textDidChangeNotification,
            object: companyField
        )
        build()
    }

    func present(config: AgentConfig) -> AgentConfig? {
        self.config = config
        loadFields()
        saveGeneration += 1
        saveButton.isEnabled = true
        NSApp.activate(ignoringOtherApps: true)
        window.center()
        window.makeKeyAndOrderFront(nil)
        window.makeFirstResponder(serverField)
        let response = NSApp.runModal(for: window)
        window.orderOut(nil)
        return response == .OK ? self.config : nil
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        saveGeneration += 1
        NSApp.stopModal(withCode: .cancel)
        return true
    }

    private func build() {
        guard let content = window.contentView else { return }
        let width: CGFloat = 480
        let height: CGFloat = 372
        let contentRect = NSRect(x: 0, y: 0, width: width, height: height)
        window.setFrame(window.frameRect(forContentRect: contentRect), display: false)

        let labelX: CGFloat = 16
        let labelWidth: CGFloat = 92
        let fieldX: CGFloat = 116
        let fieldWidth: CGFloat = 340
        let rowHeight: CGFloat = 26
        func rowY(_ index: Int) -> CGFloat {
            height - 22 - rowHeight - CGFloat(index) * 40
        }
        func addLabel(_ title: String, _ index: Int) {
            let label = NSTextField(labelWithString: title)
            label.frame = NSRect(x: labelX, y: rowY(index) - 1, width: labelWidth, height: rowHeight)
            label.alignment = .right
            label.font = .systemFont(ofSize: 13)
            content.addSubview(label)
        }
        func addField(_ field: NSTextField, _ index: Int, fieldWidth: CGFloat = fieldWidth) {
            field.frame = NSRect(x: fieldX, y: rowY(index), width: fieldWidth, height: rowHeight)
            field.font = .systemFont(ofSize: 13)
            content.addSubview(field)
        }

        addLabel("服务器", 0)
        addField(serverField, 0)
        addLabel("用户名", 1)
        addField(usernameField, 1)
        addLabel("密码", 2)
        addField(passwordField, 2)
        addLabel("公司代码", 3)
        addField(companyField, 3)
        addLabel("间隔(分钟)", 4)
        intervalField.alignment = .right
        addField(intervalField, 4, fieldWidth: 80)
        stepper.minValue = 5
        stepper.maxValue = 1440
        stepper.increment = 1
        stepper.valueWraps = false
        stepper.frame = NSRect(x: fieldX + 86, y: rowY(4), width: 20, height: rowHeight)
        content.addSubview(stepper)

        startupCheck.font = .systemFont(ofSize: 13)
        startupCheck.frame = NSRect(x: fieldX, y: rowY(5), width: 220, height: rowHeight)
        content.addSubview(startupCheck)

        hint.frame = NSRect(x: fieldX, y: 68, width: fieldWidth, height: 40)
        hint.font = .systemFont(ofSize: 12)
        hint.textColor = .secondaryLabelColor
        hint.maximumNumberOfLines = 2
        hint.lineBreakMode = .byWordWrapping
        hint.cell?.wraps = true
        hint.preferredMaxLayoutWidth = fieldWidth
        content.addSubview(hint)

        saveButton.bezelStyle = .rounded
        cancelButton.bezelStyle = .rounded
        saveButton.keyEquivalent = "\r"
        cancelButton.keyEquivalent = "\u{1b}"
        saveButton.frame = NSRect(x: width - 24 - 92, y: 18, width: 92, height: 32)
        cancelButton.frame = NSRect(x: saveButton.frame.minX - 8 - 92, y: 18, width: 92, height: 32)
        content.addSubview(cancelButton)
        content.addSubview(saveButton)
        window.defaultButtonCell = saveButton.cell as? NSButtonCell
    }

    private func loadFields() {
        serverField.stringValue = config.serverURL
        usernameField.stringValue = config.username
        passwordField.stringValue = ""
        passwordField.placeholderString = config.token.isEmpty ? "" : "留空则保持当前登录"
        companyField.stringValue = config.companyCode
        let interval = AgentConfig.clampInterval(config.intervalMinutes)
        intervalField.stringValue = String(interval)
        stepper.integerValue = interval
        startupCheck.state = config.startAtLogin ? .on : .off
        hint.stringValue = config.token.isEmpty
            ? "使用后台账号登录。密码只用于本次登录，不会保存。"
            : "已登录。密码留空则继续使用当前登录。"
    }

    @objc private func stepperChanged() {
        intervalField.stringValue = String(stepper.integerValue)
    }

    @objc private func companyChanged() {
        let text = companyField.stringValue
        if text.count > 32 {
            companyField.stringValue = String(text.prefix(32))
        }
    }

    @objc private func cancelClicked() {
        saveGeneration += 1
        NSApp.stopModal(withCode: .cancel)
        window.orderOut(nil)
    }

    @objc private func saveClicked() {
        let server = serverField.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        let lowered = server.lowercased()
        if !lowered.hasPrefix("http://") && !lowered.hasPrefix("https://") {
            alert("服务器地址需要以 http:// 或 https:// 开头。")
            return
        }
        let companyCode = AgentConfig.normalizeCode(companyField.stringValue)
        if companyCode.isEmpty {
            alert("请填写公司代码。代码在网页的用户视图里登记。")
            return
        }
        let interval = AgentConfig.clampInterval(Int(intervalField.stringValue) ?? stepper.integerValue)
        let password = passwordField.stringValue
        let username = usernameField.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        let startAtLogin = startupCheck.state == .on
        let current = config

        saveGeneration += 1
        let generation = saveGeneration
        saveButton.isEnabled = false
        Task { @MainActor in
            let outcome = await Self.save(
                config: current,
                server: server,
                username: username,
                password: password,
                companyCode: companyCode,
                interval: interval,
                startAtLogin: startAtLogin
            )
            guard generation == self.saveGeneration else { return }
            self.saveButton.isEnabled = true
            switch outcome {
            case .success(let updated, let warning):
                self.config = updated
                self.passwordField.stringValue = ""
                if let warning { self.alert(warning) }
                NSApp.stopModal(withCode: .OK)
                self.window.orderOut(nil)
            case .failure(let message):
                self.alert(message)
            }
        }
    }

    private func alert(_ message: String) {
        let alert = NSAlert()
        alert.messageText = "信息系统"
        alert.informativeText = message
        alert.alertStyle = .warning
        alert.runModal()
    }

    private enum Outcome {
        case success(AgentConfig, warning: String?)
        case failure(String)
    }

    private static func save(
        config: AgentConfig,
        server: String,
        username: String,
        password: String,
        companyCode: String,
        interval: Int,
        startAtLogin: Bool
    ) async -> Outcome {
        var updated = config
        if !password.isEmpty {
            let login = await AgentClient.login(serverURL: server, username: username, password: password)
            if !login.ok { return .failure(login.message) }
            updated.token = login.token
            updated.username = login.username
        } else if updated.token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return .failure("请填写密码以登录后台。")
        } else {
            updated.username = username
        }
        updated.serverURL = server
        updated.companyCode = companyCode
        updated.intervalMinutes = interval
        updated.startAtLogin = startAtLogin
        updated.save()
        do {
            try StartupRegistration.apply(enabled: startAtLogin)
            return .success(updated, warning: nil)
        } catch {
            let message = (error as? AgentError)?.message ?? error.localizedDescription
            return .success(updated, warning: message)
        }
    }
}
