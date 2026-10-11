import AppKit
import UserNotifications

final class AppController: NSObject {
    private var statusItem: NSStatusItem?
    private var timer: Timer?
    private var config = AgentConfig.load()
    private var reporting = false
    private var checkingUpdate = false
    private let settings = SettingsWindowController()
    private let status = StatusWindowController()

    func start() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = MenuIcon.image()
        item.button?.imageScaling = .scaleProportionallyDown
        item.button?.setAccessibilityLabel("信息系统")
        statusItem = item
        rebuildMenu()
        scheduleTimer()
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) { [weak self] in
            self?.startupReport()
        }
    }

    @objc func updateClicked() {
        Task { await report() }
    }

    @objc func showStatusClicked() {
        status.onReport = { [weak self] in
            guard let self else { return nil }
            await self.report()
            return self.config
        }
        status.present(config)
    }

    @objc func showSettingsClicked() {
        guard var updated = settings.present(config: config) else { return }
        if let currentDate = config.lastReportAt,
           currentDate > (updated.lastReportAt ?? .distantPast) {
            updated.lastReportAt = config.lastReportAt
            updated.lastReportMessage = config.lastReportMessage
            updated.lastReportOk = config.lastReportOk
            updated.save()
        }
        config = updated
        scheduleTimer()
        rebuildMenu()
    }

    @objc func netTestClicked() {
        let snapshot = config
        if snapshot.token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            alert("尚未登录，请先在设置中登录后台账号", style: .warning)
            return
        }
        if AgentConfig.normalizeCode(snapshot.companyCode).isEmpty {
            alert("请先在设置中填写公司代码", style: .warning)
            return
        }
        NetTestWindowController(config: snapshot).present()
    }

    @objc func upgradeClicked() {
        Task { await checkUpdate(interactive: true) }
    }

    @objc func quitClicked() {
        timer?.invalidate()
        if let statusItem {
            NSStatusBar.system.removeStatusItem(statusItem)
        }
        statusItem = nil
        NSApp.terminate(nil)
    }

    private func startupReport() {
        if config.token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            notify("尚未登录，请先打开设置并登录后台账号。")
            return
        }
        Task { await report() }
        Task { await checkUpdate(interactive: false) }
    }

    private func scheduleTimer() {
        timer?.invalidate()
        let interval = TimeInterval(AgentConfig.clampInterval(config.intervalMinutes) * 60)
        timer = Timer.scheduledTimer(withTimeInterval: interval, repeats: true) { [weak self] _ in
            Task { await self?.report() }
        }
    }

    private func report() async {
        let snapshot: AgentConfig? = await MainActor.run { () -> AgentConfig? in
            if self.reporting { return nil }
            self.reporting = true
            return self.config
        }
        guard let snapshot else { return }
        let result = await AgentClient.report(snapshot)
        await MainActor.run {
            self.config.lastReportAt = Date()
            self.config.lastReportOk = result.ok
            self.config.lastReportMessage = result.message
            self.config.save()
            self.reporting = false
            self.rebuildMenu()
            self.notify(result.message)
            self.status.showResult(self.config)
        }
    }

    private func rebuildMenu() {
        let menu = NSMenu()
        let summary = NSMenuItem(title: tipText(), action: nil, keyEquivalent: "")
        summary.isEnabled = false
        menu.addItem(summary)
        menu.addItem(.separator())
        menu.addItem(item("更新", #selector(updateClicked)))
        menu.addItem(item("本机信息", #selector(showStatusClicked)))
        menu.addItem(item("网络测试", #selector(netTestClicked)))
        menu.addItem(item("设置", #selector(showSettingsClicked)))
        menu.addItem(item("升级客户端", #selector(upgradeClicked)))
        menu.addItem(.separator())
        menu.addItem(item("退出", #selector(quitClicked)))
        statusItem?.menu = menu
        statusItem?.button?.toolTip = tipText()
    }

    private func item(_ title: String, _ action: Selector) -> NSMenuItem {
        let menuItem = NSMenuItem(title: title, action: action, keyEquivalent: "")
        menuItem.target = self
        return menuItem
    }

    private func tipText() -> String {
        let message = config.lastReportMessage.trimmingCharacters(in: .whitespacesAndNewlines)
        if message.isEmpty { return "信息系统客户端" }
        return "信息系统 " + message
    }

    private func checkUpdate(interactive: Bool) async {
        let shouldStart = await MainActor.run { () -> Bool in
            if self.checkingUpdate { return false }
            self.checkingUpdate = true
            return true
        }
        guard shouldStart else { return }
        let snapshot = await MainActor.run { self.config }
        let result = await AgentClient.checkUpdate(snapshot)
        await MainActor.run {
            self.checkingUpdate = false
            if !result.ok {
                if interactive { self.alert(result.message, style: .warning) }
                return
            }
            if !result.available {
                if interactive { self.alert(result.message, style: .informational) }
                return
            }
            if !interactive {
                self.notify(result.message + "，可在菜单栏里升级客户端。")
                return
            }
            let answer = self.confirm(result.message + "，是否现在升级？升级时客户端会退出，安装完成后自动重新打开。")
            guard answer else { return }
            guard let package = UpdateWindowController().download(snapshot) else { return }
            do {
                try AgentUpdate.launch(package: package)
                self.quitClicked()
            } catch {
                self.alert((error as? AgentError)?.message ?? error.localizedDescription, style: .warning)
            }
        }
    }

    private func alert(_ message: String, style: NSAlert.Style) {
        let dialog = NSAlert()
        dialog.messageText = "信息系统"
        dialog.informativeText = message
        dialog.alertStyle = style
        dialog.addButton(withTitle: "好")
        dialog.runModal()
    }

    private func confirm(_ message: String) -> Bool {
        let dialog = NSAlert()
        dialog.messageText = "信息系统"
        dialog.informativeText = message
        dialog.alertStyle = .informational
        dialog.addButton(withTitle: "升级")
        dialog.addButton(withTitle: "以后再说")
        return dialog.runModal() == .alertFirstButtonReturn
    }

    private func notify(_ body: String) {
        let content = UNMutableNotificationContent()
        content.title = "信息系统"
        content.body = body
        let request = UNNotificationRequest(identifier: "stupidit.agent.status", content: content, trigger: nil)
        UNUserNotificationCenter.current().add(request)
    }
}
