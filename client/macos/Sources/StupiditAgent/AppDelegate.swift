import AppKit
import UserNotifications

final class AppDelegate: NSObject, NSApplicationDelegate, UNUserNotificationCenterDelegate {
    private let controller = AppController()

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        let center = UNUserNotificationCenter.current()
        center.delegate = self
        center.requestAuthorization(options: [.alert]) { _, _ in }

        guard SingleInstance.acquire() else {
            let alert = NSAlert()
            alert.messageText = "信息系统"
            alert.informativeText = "客户端已在运行，请查看菜单栏图标。"
            alert.alertStyle = .informational
            alert.runModal()
            NSApp.terminate(nil)
            return
        }
        controller.start()
    }

    func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        willPresent notification: UNNotification,
        withCompletionHandler completionHandler: @escaping (UNNotificationPresentationOptions) -> Void
    ) {
        completionHandler([.banner, .list])
    }
}

enum SingleInstance {
    private static var fd: Int32 = -1

    static func acquire() -> Bool {
        let url = AgentConfig.fileURL.deletingLastPathComponent().appendingPathComponent("agent.lock")
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        fd = open(url.path, O_CREAT | O_RDWR, 0o644)
        if fd < 0 { return true }
        return flock(fd, LOCK_EX | LOCK_NB) == 0
    }
}

enum MenuIcon {
    static func image() -> NSImage {
        let size = NSSize(width: 18, height: 18)
        let image = NSImage(size: size, flipped: false) { _ in
            let path = NSBezierPath()
            let center = NSPoint(x: 9, y: 8.6)
            let radius: CGFloat = 7.2
            for index in 0..<5 {
                let angle = -Double.pi / 2 + Double(index) * 2 * Double.pi / 5
                let point = NSPoint(
                    x: center.x + CGFloat(cos(angle)) * radius,
                    y: center.y + CGFloat(sin(angle)) * radius
                )
                if index == 0 {
                    path.move(to: point)
                } else {
                    path.line(to: point)
                }
            }
            path.close()
            NSColor.black.setFill()
            path.fill()
            return true
        }
        image.isTemplate = true
        return image
    }
}
