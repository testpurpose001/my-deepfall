import AppKit
import AVFoundation

// Install, account and permission state behind the onboarding cards. The key
// check, permission polling and hidden main menu follow Freefall (MIT, see
// third-party/LICENSE.Freefall): KeyCheck.swift, PermissionsModel, main.swift.
final class Setup: ObservableObject {
    enum Install: Equatable { case idle, running, done, failed(String) }
    enum Key: Equatable { case none, checking, saved, rejected(String) }
    static let service = "app.deepfall.api-key"
    static let support = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/Deepfall")
    // The plugin in the profile the login item names, else the default one.
    static var plugin: String { (agent["DEEPFALL_HOME"] ?? support.appendingPathComponent("home").path) + "/profiles/deepfall/node_modules/dsh-flash-control" }
    static var tool: String { plugin + "/bin/deepfall" }
    static func build(_ info: [String: Any]?) -> Int { Int(info?["CFBundleVersion"] as? String ?? "") ?? 0 }
    static let ownBuild = build(Bundle.main.infoDictionary)
    // 0.14.0 and earlier carry the panel as lib/Deepfall.app.
    static var pluginBuild: Int {
        ["lib/panel-bundle", "lib/Deepfall.app"].map { build(NSDictionary(contentsOfFile: plugin + "/" + $0 + "/Contents/Info.plist") as? [String: Any]) }.first { $0 > 0 } ?? 0
    }
    // An installed Deepfall.app in an Applications folder, with its checked package.
    static var packed: Bool {
        let files = (try? FileManager.default.contentsOfDirectory(atPath: Bundle.main.resourcePath ?? "")) ?? []
        return ["/Applications", NSHomeDirectory() + "/Applications"].contains((Bundle.main.bundlePath as NSString).deletingLastPathComponent)
            && files.contains("SHA256SUMS") && files.contains { $0.hasPrefix("dsh-flash-control-") && $0.hasSuffix(".tgz") }
    }
    // Newer than the plugin it would wake: it upgrades the plugin first, or offers a retry after
    // a failure. An upgrade to this build whose new panel never reported back (upgrade.to still
    // set, the plugin of this build or unreadable) opens the same window to recover.
    static var upgradable: Bool {
        let installed = pluginBuild
        return packed && (installed > 0 && ownBuild > installed
            || UserDefaults.standard.integer(forKey: "upgrade.to") == ownBuild && [0, ownBuild].contains(installed))
    }
    static var loginDisabled: Bool { Settings.output("/bin/launchctl", ["print-disabled", "gui/\(getuid())"]).contains("\"app.deepfall.host\" => disabled") }
    static let daily = (ProcessInfo.processInfo.environment["DAILY_DSH_HOME"] ?? NSHomeDirectory() + "/.dsh") + "/.credentials.yaml"

    // Started by the host through its pipe: installed, and the host answers permission questions.
    let bridged: Bool
    var emit: (String, String?) -> Void = { _, _ in }
    var pickHotkey: (Int) -> Void = { _ in }
    var tryPrompt: (String) -> Void = { _ in }
    var installed: (Bool) -> Void = { _ in }
    var hotkeys = [String]()
    @Published var install: Install
    @Published var progress = 0.0
    @Published var step = ""
    // Seconds the running install has taken, shown beside its step.
    @Published var elapsed = 0
    @Published var key: Key = .none
    @Published var account = UserDefaults.standard.string(forKey: "onboarding.account") {
        didSet { UserDefaults.standard.set(account, forKey: "onboarding.account") }
    }
    @Published var accessibility = false { didSet { probe() } }
    @Published var screenRecording = false { didSet { probe() } }
    // Both grants on and no frame seen yet: the host takes one through DSH Computer Use (never this app),
    // so macOS 27's second screen question comes up here. Once per opening of a permission page.
    enum Frame { case none, asking, ok, failed }
    @Published var frame: Frame = UserDefaults.standard.bool(forKey: "frame.ok") ? .ok : .none
    var frameNote: String? {
        switch frame {
        case .asking: return "If macOS asks again, click “Allow,” and it won't need to ask again when it's working."
        case .failed: return "No screen image yet. Keep another window on screen (System Settings, for example). When macOS asks again, click “Allow.” Reopening this page will try again."
        default: return nil
        }
    }
    @Published var microphone = AVCaptureDevice.authorizationStatus(for: .audio)
    @Published var hotkey = ""
    let dailyLogin = ((try? FileManager.default.attributesOfItem(atPath: Setup.daily)[.size] as? Int) ?? 0) > 0
    // An upgrade keeps the login item's keychain item name as it is.
    var keepAccount = false
    private var job: Process?, node: String?, poll: Timer?, clock: Timer?

    init(bridged: Bool) {
        self.bridged = bridged
        install = bridged ? .done : .idle
        // Only asks whether the item exists; reading its value would prompt.
        if Setup.run("/usr/bin/security", ["find-generic-password", "-s", Setup.service]) == 0 { key = .saved }
        if account == nil, key == .saved { account = "key" }
        NotificationCenter.default.addObserver(forName: NSApplication.didBecomeActiveNotification, object: nil, queue: .main) { [weak self] _ in
            self?.refresh()
        }
    }

    @discardableResult static func run(_ path: String, _ args: [String], env: [String: String]? = nil, input: String? = nil) -> Int32 {
        let p = Process(), feed = Pipe()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        if let env { p.environment = env }
        p.standardInput = feed
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        guard (try? p.run()) != nil else { return -1 }
        if let input { feed.fileHandleForWriting.write(Data(input.utf8)) }
        try? feed.fileHandleForWriting.close()
        p.waitUntilExit()
        return p.terminationStatus
    }

    // The packaged install.sh, silently, with the plugin package beside it; it
    // prints DEEPFALL_PROGRESS:<percent>:<step> lines and stops before the login item.
    func startInstall() {
        guard !bridged, job == nil, install != .done else { return }
        let res = Bundle.main.resourceURL!
        guard let script = Bundle.main.path(forResource: "install", ofType: "sh") else {
            install = .failed("The installer package is incomplete. Download Deepfall again."); installed(false); return
        }
        var args = [script, "--from-app"]
        if let tgz = (try? FileManager.default.contentsOfDirectory(atPath: res.path))?.first(where: { $0.hasPrefix("dsh-flash-control-") && $0.hasSuffix(".tgz") }) {
            args += ["--tgz", res.appendingPathComponent(tgz).path]
        }
        let p = Process(), out = Pipe()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        p.arguments = args
        var env = ProcessInfo.processInfo.environment.merging(Setup.agent) { $1 }
        env["PATH"] = "/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin"
        env["LANG"] = "zh_CN.UTF-8"
        env["npm_config_yes"] = "true"
        p.environment = env
        p.standardInput = FileHandle.nullDevice
        p.standardOutput = out
        p.standardError = out
        var buffer = Data(), last = ""
        out.fileHandleForReading.readabilityHandler = { [weak self] h in
            let data = h.availableData
            buffer += data
            // At the end of the output, a last line without a newline counts too.
            if data.isEmpty, !buffer.isEmpty { buffer.append(10) }
            while let nl = buffer.firstIndex(of: 10) {
                let line = String(decoding: buffer[..<nl], as: UTF8.self).trimmingCharacters(in: .whitespaces)
                buffer.removeSubrange(...nl)
                DispatchQueue.main.async { self?.parse(line, &last) }
            }
            if data.isEmpty { h.readabilityHandler = nil }
        }
        p.terminationHandler = { [weak self] p in
            // The reader gets half a second to deliver the last lines, so the real reason is the one shown.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
                out.fileHandleForReading.readabilityHandler = nil
                guard let self else { return }
                self.job = nil
                self.clock?.invalidate()
                self.install = p.terminationStatus == 0 ? .done : .failed(last.isEmpty ? "Installation failed. Click “Retry” to try again." : last)
                self.installed(p.terminationStatus == 0)
            }
        }
        install = .running
        progress = 0.02
        step = "Preparing to install"
        elapsed = 0
        clock?.invalidate()
        clock = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.elapsed += 1 }
        job = p
        if (try? p.run()) == nil { job = nil; clock?.invalidate(); install = .failed("Couldn't launch the installer."); installed(false) }
    }
    // The running step with the time it has taken; past a minute, a word about slow networks.
    var stepLine: String {
        step + " (\(Int(progress * 100))%, \(elapsed)s elapsed)" + (elapsed > 60 ? "\nOn a slow connection this can take a few minutes. Keep this window open." : "")
    }
    private func parse(_ line: String, _ last: inout String) {
        let parts = line.split(separator: ":", maxSplits: 2).map(String.init)
        if parts.count == 3, parts[0] == "DEEPFALL_PROGRESS", let pct = Double(parts[1]) { progress = pct / 100; step = parts[2] }
        else if parts.count >= 2, parts[0] == "DEEPFALL_NODE" { node = parts.dropFirst().joined(separator: ":") }
        else if !line.isEmpty { last = line }
    }
    func stopInstall() { job?.terminate() }

    // Wakes the running panel, else starts the host's login item; false when nothing is installed.
    static func wake() -> Bool {
        let me = ProcessInfo.processInfo.processIdentifier
        if NSRunningApplication.runningApplications(withBundleIdentifier: "app.deepfall.panel").contains(where: { $0.processIdentifier != me }) {
            DistributedNotificationCenter.default().postNotificationName(.init("app.deepfall.show"), object: nil, userInfo: nil, deliverImmediately: true)
            return true
        }
        // A login item switched off in settings is not loaded after a restart: start the host from it.
        return run("/bin/launchctl", ["kickstart", "gui/\(getuid())/app.deepfall.host"]) == 0
            || !agent.isEmpty && run(tool, ["start"], env: ProcessInfo.processInfo.environment.merging(agent) { $1 }) == 0
    }

    static var agent: [String: String] {
        let plist = NSHomeDirectory() + "/Library/LaunchAgents/app.deepfall.host.plist"
        return (NSDictionary(contentsOfFile: plist)?["EnvironmentVariables"] as? [String: String]) ?? [:]
    }
    // The running host already uses the chosen account: nothing to restart.
    var registered: Bool { bridged && (Setup.agent["DEEPFALL_KEYCHAIN_SERVICE"] == Setup.service) == (account == "key") }
    // Writes the login item with the chosen account; launchd (re)starts the host from it.
    func activate(_ done: @escaping (Bool) -> Void) {
        var env = ProcessInfo.processInfo.environment.merging(Setup.agent) { $1 }
        env["DEEPFALL_NODE_DIR"] = node ?? Setup.agent["DEEPFALL_NODE_DIR"]
        if !keepAccount { env["DEEPFALL_KEYCHAIN_SERVICE"] = account == "key" ? Setup.service : nil }
        DispatchQueue.global(qos: .userInitiated).async {
            let ok = Setup.run(Setup.tool, ["install"], env: env) == 0
            DispatchQueue.main.async { done(ok) }
        }
    }

    // One free list-models request before saving: 401/403 refuse, 402/429 are a
    // valid key with no balance. The key reaches `security` on its standard input only.
    func verify(_ text: String) {
        let value = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard value.range(of: "^[A-Za-z0-9_.-]{16,200}$", options: .regularExpression) != nil else {
            key = .rejected("That doesn't look like a DeepSeek API key. Copy the entire key and paste it again."); return
        }
        key = .checking
        var request = URLRequest(url: URL(string: "https://api.deepseek.com/models")!, timeoutInterval: 12)
        request.setValue("Bearer " + value, forHTTPHeaderField: "Authorization")
        URLSession(configuration: .ephemeral).dataTask(with: request) { [weak self] _, response, _ in
            let code = (response as? HTTPURLResponse)?.statusCode ?? 0
            DispatchQueue.main.async {
                guard let self else { return }
                switch code {
                case 200, 402, 429:
                    let saved = Setup.run("/usr/bin/security", ["-i"],
                        input: "add-generic-password -U -a Deepfall -s \(Setup.service) -w \"\(value)\"\n") == 0
                    self.key = saved ? .saved : .rejected("Keychain couldn't save the key. Please try again.")
                    if saved { self.account = "key" }
                case 401, 403: self.key = .rejected("DeepSeek rejected this key. Check that you copied it completely and that it hasn't been deleted.")
                default: self.key = .rejected("Couldn't reach DeepSeek. Check your network connection and try again.")
                }
            }
        }.resume()
    }

    // Accessibility and screen recording belong to DSH Computer Use: only the host can tell.
    func watch(_ on: Bool) {
        poll?.invalidate()
        if on, frame == .failed { frame = .none }
        poll = on ? Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.microphone = AVCaptureDevice.authorizationStatus(for: .audio) } : nil
        if bridged { emit("permissions-watch", on ? "on" : "off") }
        refresh()
    }
    func refresh() { microphone = AVCaptureDevice.authorizationStatus(for: .audio) }
    func probe() {
        guard bridged, accessibility, screenRecording, frame == .none else { return }
        frame = .asking
        emit("frame", nil)
    }
    func framed(_ ok: Bool) {
        guard frame == .asking else { return }
        frame = ok ? .ok : .failed
        if ok { UserDefaults.standard.set(true, forKey: "frame.ok") }
    }
    // Where macOS lists the control grant: Accessibility before 27, Device Control and Data
    // Access from 27, and from 27.3 possibly the per-app System & App Protection Override.
    static let controlHint: String = {
        let v = ProcessInfo.processInfo.operatingSystemVersion
        if v.majorVersion < 27 { return "Turn on DSH Computer Use in the Accessibility list." }
        if v.majorVersion == 27, v.minorVersion < 3 { return "Turn on DSH Computer Use in Device Control and Data Access." }
        return "macOS may open System & App Protection Overrides: find DSH Computer Use and choose which apps it may control; Screen Recording must be enabled separately. You can also open System Settings → Privacy & Security manually."
    }()
    func open(_ pane: String) {
        if pane == "Privacy_Microphone", microphone == .notDetermined {
            AVCaptureDevice.requestAccess(for: .audio) { _ in DispatchQueue.main.async { self.refresh() } }
            return
        }
        // Bridged, the host has DSH request exactly the clicked grant and show its drag guide beside
        // Settings; Settings opens here too, so the guide has a window to follow and no click is silent.
        let grant = ["Privacy_Accessibility": "accessibility", "Privacy_ScreenCapture": "screenRecording"][pane]
        if let grant, bridged { emit("permissions", grant) }
        NSWorkspace.shared.open(Setup.paneURL(pane))
    }
    // 27.3 split Accessibility and its old anchor opens nothing: land on Privacy & Security instead.
    static func paneURL(_ pane: String) -> URL {
        let v = ProcessInfo.processInfo.operatingSystemVersion
        let split = v.majorVersion > 27 || v.majorVersion == 27 && v.minorVersion >= 3
        return URL(string: pane == "Privacy_Accessibility" && split ? "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension"
            : "x-apple.systempreferences:com.apple.preference.security?" + pane)!
    }

    // An accessory app's polite activate() loses to whatever app is in front,
    // so its windows come forward by force, at a fixed size centred once in the
    // visible frame before SwiftUI has measured anything.
    static func present(_ w: NSWindow, size: NSSize, center: inout Bool) {
        if center {
            center = false
            w.setContentSize(size)
            if let area = (NSScreen.main ?? w.screen)?.visibleFrame {
                let f = w.frameRect(forContentRect: NSRect(origin: .zero, size: size))
                w.setFrameOrigin(NSPoint(x: round(area.midX - f.width / 2), y: round(area.midY - f.height / 2)))
            }
        }
        NSApp.activate(ignoringOtherApps: true)
        w.orderFrontRegardless()
        w.makeKeyAndOrderFront(nil)
    }

    // An accessory app has no menu bar, so ⌘V, ⌘C, ⌘A and ⌘Z reach no SwiftUI
    // field without a main menu that is never shown.
    static func installMainMenu() {
        let main = NSMenu(), appItem = NSMenuItem(), editItem = NSMenuItem()
        appItem.submenu = NSMenu()
        // Reaches the panel's openSettings through the responder chain; disabled where there is none.
        appItem.submenu?.addItem(withTitle: "Settings…", action: #selector(Deepfall.openSettings), keyEquivalent: ",")
        appItem.submenu?.addItem(withTitle: "Close Window", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        let edit = NSMenu(title: "Edit")
        for (title, action, key) in [("Undo", Selector(("undo:")), "z"), ("Redo", Selector(("redo:")), "Z"),
                                     ("Cut", #selector(NSText.cut(_:)), "x"), ("Copy", #selector(NSText.copy(_:)), "c"),
                                     ("Paste", #selector(NSText.paste(_:)), "v"), ("Select All", #selector(NSText.selectAll(_:)), "a")] {
            edit.addItem(withTitle: title, action: action, keyEquivalent: key)
        }
        editItem.submenu = edit
        main.addItem(appItem)
        main.addItem(editItem)
        NSApp.mainMenu = main
    }
}
