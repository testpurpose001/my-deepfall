import AppKit
import AVFoundation
import SwiftUI

// First-run onboarding. The flow (a pure state machine with resume and fixed
// gates), the step pills, the bottom bar and the permission rows follow
// Freefall's OnboardingFlow and OnboardingView (MIT, third-party/LICENSE.Freefall).
enum Card: Int, CaseIterable, Comparable {
    case welcome, account, permissions, hotkey, office, trial
    static func < (a: Card, b: Card) -> Bool { a.rawValue < b.rawValue }
    var label: String { ["Welcome", "Connect", "Permissions", "Wake", "Office", "Try It"][rawValue] }
}

enum OnboardingFlow {
    static var done: Bool {
        get { UserDefaults.standard.bool(forKey: "onboarding.done") }
        set { UserDefaults.standard.set(newValue, forKey: "onboarding.done") }
    }
    // Back to the card the user left. Permissions and later need the host, so
    // without it (first install, or the host is gone) resume at the account card.
    static func resume(bridged: Bool) -> Card {
        let saved = Card(rawValue: UserDefaults.standard.integer(forKey: "onboarding.card")) ?? .welcome
        return bridged ? saved : min(saved, .account)
    }
    static func save(_ card: Card) { UserDefaults.standard.set(card.rawValue, forKey: "onboarding.card") }
    // Two gates nothing skips: DeepSeek connected with the host installed, then
    // accessibility and screen recording. The microphone stays optional.
    static func gate(_ card: Card, _ s: Setup) -> String? {
        switch card {
        case .account:
            if s.account == nil { return "Connect DeepSeek first" }
            if case .failed = s.install { return "Background setup failed. Click “Retry.”" }
            return s.install == .done ? nil : "Background is still installing. Please wait."
        case .permissions: return s.accessibility && s.screenRecording ? nil : "Turn on Accessibility and Screen Recording first"
        default: return nil
        }
    }
}

final class Onboarding: NSObject, ObservableObject, NSWindowDelegate {
    let setup: Setup
    // The settings model, whose office card the optional office step drives; set in the host's panel, which shows that step.
    weak var office: Settings?
    var finished: () -> Void = {}
    @Published var card: Card { didSet { OnboardingFlow.save(card); setup.watch(card == .permissions && window.isVisible) } }
    @Published var busy = ""
    lazy var window: NSWindow = {
        let w = NSWindow(contentRect: NSRect(origin: .zero, size: Onboarding.size),
                         styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: false)
        w.titlebarAppearsTransparent = true
        w.titleVisibility = .hidden
        w.isMovableByWindowBackground = true
        w.isReleasedWhenClosed = false
        w.delegate = self
        w.contentViewController = NSHostingController(rootView: OnboardingView(flow: self, setup: setup))
        return w
    }()
    static let size = NSSize(width: 640, height: 592)
    private var centre = true

    init(setup: Setup) {
        self.setup = setup
        card = OnboardingFlow.resume(bridged: setup.bridged)
    }
    func show(from start: Card? = nil) {
        if let start { card = start }
        Setup.present(window, size: Onboarding.size, center: &centre)
        setup.watch(card == .permissions)
    }
    func windowWillClose(_ notification: Notification) { setup.watch(false) }

    func next() {
        guard OnboardingFlow.gate(card, setup) == nil, busy.isEmpty else { return }
        switch card {
        case .welcome: setup.startInstall(); card = .account
        case .account where !setup.registered:
            // Writing the login item starts (or restarts) the host, which opens
            // its own panel; that instance resumes on the permission card.
            busy = "Starting the background service…"
            OnboardingFlow.save(.permissions)
            setup.activate { [weak self] ok in
                guard let self else { return }
                if !ok { self.busy = ""; OnboardingFlow.save(.account); self.setup.install = .failed("Couldn't start the background service. Please try again."); return }
                if self.setup.bridged { return }
                self.handoff(20)
            }
        case .trial: finish()
        default: card = Card(rawValue: card.rawValue + 1)!
        }
    }
    func back() { if card > .welcome, busy.isEmpty { card = Card(rawValue: card.rawValue - 1)! } }
    // The first-run instance leaves once the host's panel is up, so the window hands over without a gap.
    private func handoff(_ tries: Int) {
        let me = ProcessInfo.processInfo.processIdentifier
        if NSRunningApplication.runningApplications(withBundleIdentifier: "app.deepfall.panel").contains(where: { $0.processIdentifier != me }) {
            NSApp.terminate(nil); return
        }
        // No panel within 20 s: the window stays and says so, with Retry, instead of vanishing.
        if tries == 0 { busy = ""; OnboardingFlow.save(.account); setup.install = .failed("Couldn't start the background service. Click “Retry” to try again."); return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { self.handoff(tries - 1) }
    }
    func finish(_ prompt: String? = nil) {
        OnboardingFlow.done = true
        OnboardingFlow.save(.welcome)
        window.orderOut(nil)
        setup.watch(false)
        if let prompt { setup.tryPrompt(prompt) } else { finished() }
    }
}

// Opened from Finder before anything is installed: only the onboarding window.
final class Bootstrap: NSObject, NSApplicationDelegate {
    let onboarding = Onboarding(setup: Setup(bridged: false))
    func applicationDidFinishLaunching(_ notification: Notification) {
        Setup.installMainMenu()
        onboarding.show()
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
    func applicationWillTerminate(_ notification: Notification) { onboarding.setup.stopInstall() }
    static func run() -> Never {
        let delegate = Bootstrap()
        NSApplication.shared.setActivationPolicy(.accessory)
        NSApp.appearance = Theme.appearance()
        NSApplication.shared.delegate = delegate
        withExtendedLifetime(delegate) { NSApplication.shared.run() }
        exit(0)
    }
}

// Opened from Finder with the host installed: the login item was started; if no panel shows up within
// 8 s, say so and offer a retry, the onboarding again, or a copy of what is wrong.
final class Revive: NSObject, NSApplicationDelegate {
    static var up: Bool {
        let me = ProcessInfo.processInfo.processIdentifier
        return NSRunningApplication.runningApplications(withBundleIdentifier: "app.deepfall.panel").contains { $0.processIdentifier != me }
    }
    var onboarding: Onboarding?
    private var left = 8
    func applicationDidFinishLaunching(_ notification: Notification) {
        // Checked in every run loop mode, so a panel that comes up while the message is open still ends it.
        let timer = Timer(timeInterval: 1, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(timer, forMode: .common)
    }
    private func tick() {
        guard onboarding == nil else { return }
        if Revive.up { exit(0) }
        if left > 0 { left -= 1; if left == 0 { ask() } }
    }
    private func ask() {
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.messageText = "Deepfall couldn't start its background service"
        alert.informativeText = "Try again. If that doesn't work, rerun onboarding to reinstall the background service. You can also copy diagnostics and send them to us."
        alert.addButton(withTitle: "Retry")
        alert.addButton(withTitle: "Rerun Onboarding")
        alert.addButton(withTitle: "Copy Diagnostics")
        switch alert.runModal() {
        case .alertFirstButtonReturn: _ = Setup.wake(); left = 8
        case .alertSecondButtonReturn:
            Setup.installMainMenu()
            let flow = Onboarding(setup: Setup(bridged: false))
            onboarding = flow
            flow.show(from: .welcome)
        default:
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(Revive.diagnosis(), forType: .string)
            ask()
        }
    }
    // Versions, switches and the background's own status lines; the home folder is written as ~.
    static func diagnosis() -> String {
        let info = Bundle.main.infoDictionary, os = ProcessInfo.processInfo.operatingSystemVersionString
        let status = FileManager.default.isExecutableFile(atPath: Setup.tool) ? Settings.output(Setup.tool, ["status"]) : "Background plugin is missing.\n"
        return ("Deepfall \(info?["CFBundleShortVersionString"] as? String ?? "") (\(Setup.ownBuild)), background plugin build \(Setup.pluginBuild)\n"
            + "macOS \(os)\nLogin item: \(Setup.agent.isEmpty ? "none" : Setup.loginDisabled ? "off" : "on")\n" + status)
            .replacingOccurrences(of: NSHomeDirectory(), with: "~")
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { onboarding != nil }
    func applicationWillTerminate(_ notification: Notification) { onboarding?.setup.stopInstall() }
    static func run() -> Never {
        if up { exit(0) }
        let delegate = Revive()
        NSApplication.shared.setActivationPolicy(.accessory)
        NSApp.appearance = Theme.appearance()
        NSApplication.shared.delegate = delegate
        withExtendedLifetime(delegate) { NSApplication.shared.run() }
        exit(0)
    }
}

// Opened from Finder as an installed app newer than the plugin: its own package
// upgrades the plugin, keeping the account and the login item's on/off state;
// only then does the new host start this app on its pipe. Done means that panel
// reported the plugin of this build (main.swift clears upgrade.to and says so).
final class Upgrade: NSObject, NSApplicationDelegate, NSWindowDelegate {
    let setup = Setup(bridged: false)
    lazy var window: NSWindow = {
        let w = NSWindow(contentRect: .zero, styleMask: [.titled, .closable], backing: .buffered, defer: false)
        w.title = "Upgrade Deepfall"
        w.isReleasedWhenClosed = false
        w.delegate = self
        w.contentViewController = NSHostingController(rootView: UpgradeView(setup: setup, retry: { [weak self] in self?.start() }))
        return w
    }()
    // Seconds left for the new panel to report back; nil while not waiting.
    private var waiting: Int?
    func applicationDidFinishLaunching(_ notification: Notification) {
        Setup.installMainMenu()
        var centre = true
        Setup.present(window, size: NSSize(width: 440, height: 180), center: &centre)
        // Never stops a running task: once the old panel quits, which ends its host, this continues.
        // A menu bar app sends no termination notification, so its exit is polled, as is the report.
        Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.tick() }
        DistributedNotificationCenter.default().addObserver(forName: .init("app.deepfall.upgraded"), object: nil, queue: .main) { [weak self] _ in self?.tick() }
        // The login item keeps its account, custom keychain item name included.
        setup.keepAccount = true
        // Failed at this build before: opened by hand, it offers a retry instead of running again.
        if UserDefaults.standard.integer(forKey: "upgrade.failed") == Setup.ownBuild { setup.install = .failed("The last attempt didn't succeed. Click “Retry” to try again.") }
        else { start() }
    }
    private func tick() {
        if setup.install == .idle { return start() }
        guard let left = waiting else { return }
        CFPreferencesAppSynchronize(kCFPreferencesCurrentApplication)
        if UserDefaults.standard.integer(forKey: "upgrade.to") != Setup.ownBuild {
            UserDefaults.standard.removeObject(forKey: "upgrade.failed")
            Upgrade.trashOlder()
            exit(0)
        }
        if left > 0 { waiting = left - 1 } else { fail("The new background service didn't respond in time.") }
    }
    // Rewriting the login item keeps its switch (bin/deepfall install). None before the first
    // attempt, kept for a retry, counts as off: it is written for the new plugin, then kept off.
    lazy var disabled = Setup.agent.isEmpty
    func start() {
        let me = ProcessInfo.processInfo.processIdentifier
        waiting = nil
        setup.install = .idle
        if NSRunningApplication.runningApplications(withBundleIdentifier: "app.deepfall.panel").contains(where: { $0.processIdentifier != me }) {
            setup.step = "A new version of Deepfall is available. Make sure no task is running, then quit the old Deepfall from the menu bar. The upgrade will continue automatically."
            return
        }
        // Marked before the plugin is touched: until the new panel reports, opening this app recovers.
        UserDefaults.standard.set(Setup.ownBuild, forKey: "upgrade.to")
        setup.installed = { [weak self] ok in
            guard ok, Setup.pluginBuild == Setup.ownBuild else { self?.fail(ok ? "The installed background plugin version still doesn't match." : nil); return }
            self?.restart()
        }
        // The plugin of this build is already in place (an earlier try): restart the background only,
        // unless that already failed at this build; then Retry installs the package again.
        if Setup.pluginBuild == Setup.ownBuild, UserDefaults.standard.integer(forKey: "upgrade.failed") != Setup.ownBuild { setup.install = .done; setup.progress = 0.9; restart() } else { setup.startInstall() }
    }
    private func restart() {
        let disabled = self.disabled
        setup.step = "Restarting the background service…"
        setup.activate { [weak self] ok in
            guard let self else { return }
            if !ok { return self.fail("Couldn't restart the background service.") }
            if disabled { Setup.run("/bin/launchctl", ["disable", Settings.job]) }
            self.setup.step = "Waiting for the new panel to respond…"
            self.waiting = 45
        }
    }
    // An older Deepfall.app left in the other Applications folder goes to the Trash: Spotlight lists one.
    static func trashOlder() {
        for path in ["/Applications/Deepfall.app", NSHomeDirectory() + "/Applications/Deepfall.app"] where path != Bundle.main.bundlePath {
            guard let other = Bundle(path: path), other.bundleIdentifier == "app.deepfall.panel", Setup.build(other.infoDictionary) < Setup.ownBuild else { continue }
            try? FileManager.default.trashItem(at: URL(fileURLWithPath: path), resultingItemURL: nil)
        }
    }
    func fail(_ why: String?) {
        waiting = nil
        UserDefaults.standard.set(Setup.ownBuild, forKey: "upgrade.failed")
        if let why { setup.install = .failed(why) }
    }
    // Closing the window must not cut off writing the plugin, restarting the background or the wait
    // for the new panel; waiting for the old version to quit, or after a failure, it closes.
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if case .failed = setup.install { return true }
        return setup.install == .idle
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
    // Closed after a failure: the old version runs as before; this build is not tried again on its own.
    func applicationWillTerminate(_ notification: Notification) {
        setup.stopInstall()
        if case .failed = setup.install { _ = Setup.wake() }
    }
}

struct UpgradeView: View {
    @ObservedObject var setup: Setup
    let retry: () -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Upgrade to Deepfall \(Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "")").font(.headline)
            if case .failed(let why) = setup.install {
                Label("Upgrade incomplete: " + why, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange).lineLimit(3)
                HStack {
                    // Only an older plugin still in place keeps working after this window closes.
                    if (1..<Setup.ownBuild).contains(Setup.pluginBuild) {
                        Text("Closing this window keeps using the old version.").font(.caption).foregroundStyle(.secondary)
                    } else {
                        Link("If Retry doesn't work, download and install again", destination: URL(string: "https://github.com/kingcharleslzy-ai/deepfall/releases/latest")!).font(.caption)
                    }
                    Spacer(); Button("Retry", action: retry)
                }
            } else {
                ProgressView(value: setup.progress)
                Text(setup.install == .running ? setup.stepLine : setup.step).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }.padding(20).frame(width: 440)
    }
}

// The theme for every window: System (nil) by default, or light or dark. A color below carries both looks and
// resolves when drawn; a layer's CGColor is fixed, so `paint` sets those again whenever the look changes.
enum Theme {
    static let choices = [("system", "System"), ("light", "Light"), ("dark", "Dark")]
    static var value: String { UserDefaults.standard.string(forKey: "theme") ?? "system" }
    static func appearance(_ v: String = value) -> NSAppearance? {
        v == "light" ? NSAppearance(named: .aqua) : v == "dark" ? NSAppearance(named: .darkAqua) : nil
    }
}
func tone(_ dark: NSColor, _ light: NSColor) -> NSColor {
    NSColor(name: nil) { $0.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? dark : light }
}
// Text on the glass, its base, its edge, the brand blue and a warning orange that stays readable on white.
func ink(_ a: CGFloat = 1) -> NSColor { tone(NSColor(white: 1, alpha: a), NSColor(srgbRed: 0.09, green: 0.1, blue: 0.12, alpha: a)) }
func base(_ a: CGFloat) -> NSColor { tone(NSColor(srgbRed: 0.038, green: 0.063, blue: 0.094, alpha: a), NSColor(srgbRed: 0.98, green: 0.985, blue: 0.99, alpha: min(a + 0.12, 0.96))) }
let edge = tone(NSColor(white: 1, alpha: 0.15), NSColor(white: 0, alpha: 0.13))
let brand = tone(NSColor(srgbRed: 0.28, green: 0.87, blue: 1, alpha: 1), NSColor(srgbRed: 0, green: 0.43, blue: 0.7, alpha: 1))
let warm = tone(.systemOrange, NSColor(srgbRed: 0.66, green: 0.26, blue: 0, alpha: 1))

let whaleBlue = Color(nsColor: brand), onBrand = Color(nsColor: tone(.black, .white))

struct OnboardingView: View {
    @ObservedObject var flow: Onboarding
    @ObservedObject var setup: Setup
    @State private var keyText = ""
    // The optional folder row: nil until clicked, then Requesting… and the tally. Never asked unless clicked.
    @State private var folders: String?

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                ForEach(Card.allCases, id: \.self) { c in
                    HStack(spacing: 4) {
                        if c < flow.card { Image(systemName: "checkmark").font(.caption2.bold()) }
                        Text(c.label).font(.caption.weight(.medium))
                    }
                    .padding(.horizontal, 10).padding(.vertical, 4)
                    .background(Capsule().fill(c == flow.card ? whaleBlue.opacity(0.9) : Color.secondary.opacity(0.12)))
                    .foregroundStyle(c == flow.card ? onBrand : Color.secondary)
                }
            }
            .padding(.top, 34)
            Group {
                switch flow.card {
                case .welcome: welcome
                case .account: account
                case .permissions: permissions
                case .hotkey: hotkey
                case .office: office
                case .trial: trial
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .padding(.horizontal, 48).padding(.top, 28)
            Divider()
            HStack {
                if flow.card > .welcome {
                    Button("Back") { flow.back() }.keyboardShortcut(.cancelAction)
                }
                Spacer()
                Text(flow.busy.isEmpty ? OnboardingFlow.gate(flow.card, setup) ?? "" : flow.busy)
                    .font(.callout).foregroundStyle(.secondary)
                if flow.card < .office {
                    Button(flow.card == .welcome ? "Get Started" : "Continue") { flow.next() }
                        .keyboardShortcut(.defaultAction).controlSize(.large)
                        .disabled(OnboardingFlow.gate(flow.card, setup) != nil || !flow.busy.isEmpty)
                }
            }
            .padding(.horizontal, 24).padding(.vertical, 14)
        }
        .frame(width: Onboarding.size.width, height: Onboarding.size.height)
    }

    func title(_ text: String, _ sub: String) -> some View {
        VStack(spacing: 6) {
            Text(text).font(.system(size: 24, weight: .semibold))
            Text(sub).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }.padding(.bottom, 18)
    }

    var welcome: some View {
        VStack(spacing: 14) {
            Group {
                if let url = Bundle.main.url(forResource: "Whale", withExtension: "svg"), let img = NSImage(contentsOf: url) {
                    Image(nsImage: img).resizable().scaledToFit()
                } else { Image(systemName: "water.waves").resizable().scaledToFit().foregroundStyle(whaleBlue) }
            }.frame(width: 96, height: 96).padding(.top, 10)
            title("Deepfall", "The open-source macOS Skydive, optimized for DeepSeek")
            VStack(alignment: .leading, spacing: 14) {
                point("mic.and.signal.meter", "Press a shortcut to talk, or just type", "It operates the app in front of you, and you can change your mind at any time.")
                point("square.on.square.dashed", "Isolated, with your everyday DSH left untouched", "It brings its own dedicated background service, so sessions and settings never interfere.")
                point("hand.raised", "Take over the app it's using, and it steps aside", "It only steps aside while you use the same app, then resumes after a few idle seconds. To stop it, click “Stop” in the panel or just say “Stop.”")
            }.frame(maxWidth: 420, alignment: .leading)
            Text("Screenshots and commands are sent to DeepSeek. Everything else stays on this Mac.").font(.footnote).foregroundStyle(.secondary).padding(.top, 8)
        }
    }
    func point(_ icon: String, _ head: String, _ body: String) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: icon).font(.title3).foregroundStyle(whaleBlue).frame(width: 28)
            VStack(alignment: .leading, spacing: 2) { Text(head).font(.headline); Text(body).font(.callout).foregroundStyle(.secondary) }
        }
    }

    var account: some View {
        VStack(alignment: .leading, spacing: 14) {
            title("Connect DeepSeek", "Choose an account source. Your key is checked once for free and stored in this Mac's Keychain only if it passes.").frame(maxWidth: .infinity)
            if setup.dailyLogin {
                choice(selected: setup.account == "daily") {
                    Image(systemName: "person.crop.circle.badge.checkmark").font(.title2).foregroundStyle(whaleBlue)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Everyday DSH is signed in on this Mac").font(.headline)
                        Text("Only checks whether you're signed in; it doesn't read the sign-in file.").font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Button(setup.account == "daily" ? "Selected" : "Reuse Everyday DSH Sign-In") {
                        setup.account = "daily"
                        if case .rejected = setup.key { setup.key = .none }
                    }
                        .disabled(setup.account == "daily")
                }
            }
            choice(selected: setup.account == "key") {
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text(setup.key == .saved ? "DeepSeek API Key Saved in Keychain" : "Use a DeepSeek API Key").font(.headline)
                        Spacer()
                        Link("Get a Key from DeepSeek", destination: URL(string: "https://platform.deepseek.com/api_keys")!).font(.callout)
                    }
                    HStack {
                        SecureField(setup.key == .saved ? "Paste a new key to replace it (⌘V)" : "Paste your sk- key (⌘V)", text: $keyText)
                            .textFieldStyle(.roundedBorder).onSubmit { setup.verify(keyText) }
                        Button("Verify & Save") { setup.verify(keyText) }.disabled(keyText.isEmpty || setup.key == .checking)
                        if setup.key == .saved && setup.account != "key" { Button("Use This Key") { setup.account = "key" } }
                    }
                    switch setup.key {
                    case .checking: Label("Verifying with DeepSeek…", systemImage: "hourglass").font(.caption).foregroundStyle(.secondary)
                    case .saved: Label("Ready to use", systemImage: "checkmark.circle.fill").font(.caption).foregroundStyle(.green)
                    case .rejected(let why): Label(why, systemImage: "exclamationmark.triangle.fill").font(.caption).foregroundStyle(.orange)
                    case .none: EmptyView()
                    }
                }
            }
            Spacer(minLength: 0)
            VStack(alignment: .leading, spacing: 6) {
                switch setup.install {
                case .done: Label("Background runtime is ready", systemImage: "checkmark.circle.fill").foregroundStyle(.green)
                case .failed(let why):
                    HStack { Label(why, systemImage: "xmark.octagon.fill").foregroundStyle(.red).lineLimit(2); Spacer()
                        Button("Retry") { setup.install = .idle; setup.startInstall() } }
                default:
                    ProgressView(value: setup.progress)
                    Text(setup.install == .idle ? "Click “Get Started” to install the background runtime" : "Installing background: " + setup.stepLine)
                }
            }.font(.callout).foregroundStyle(.secondary).padding(.bottom, 10)
        }
    }
    func choice<V: View>(selected: Bool, @ViewBuilder _ content: () -> V) -> some View {
        HStack(spacing: 12, content: content).padding(14)
            .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.07)))
            .overlay(RoundedRectangle(cornerRadius: 12).stroke(selected ? whaleBlue : Color.secondary.opacity(0.18), lineWidth: selected ? 2 : 1))
    }

    var permissions: some View {
        let rows: [(String, String, String, Bool, String)] = [
            ("accessibility", "Accessibility", "Clicks and types on your behalf. " + Setup.controlHint, setup.accessibility, "Privacy_Accessibility"),
            ("rectangle.dashed.badge.record", "Screen Recording", "It needs to see the screen to know where to click. Turn on DSH Computer Use in the list.", setup.screenRecording, "Privacy_ScreenCapture"),
            ("mic", "Microphone", "Lets Deepfall hear you—look for Deepfall in the list. You can skip this if you only type.", setup.microphone == .authorized, "Privacy_Microphone")]
        let first = rows.firstIndex { !$0.3 }
        return VStack(spacing: 10) {
            title("Allow Three System Permissions", "They turn green here automatically once enabled—no restart needed.")
            ForEach(rows.indices, id: \.self) { i in
                let r = rows[i]
                HStack(spacing: 12) {
                    Image(systemName: r.3 ? "checkmark.circle.fill" : r.0).font(.title2)
                        .foregroundStyle(r.3 ? Color.green : i == first ? whaleBlue : Color.secondary).frame(width: 30)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(r.1).font(.headline)
                        if !r.3 && i == first { Text(r.2).font(.callout).foregroundStyle(.secondary) }
                        if r.3, r.4 == "Privacy_ScreenCapture", let note = setup.frameNote { Text(note).font(.callout).foregroundStyle(.secondary) }
                    }
                    Spacer()
                    if r.3 { Text("Allowed").foregroundStyle(.green) }
                    else if i == first {
                        Button(r.4 == "Privacy_Microphone" && setup.microphone == .notDetermined ? "Allow" : "Open System Settings") { setup.open(r.4) }
                            .buttonStyle(.borderedProminent).tint(whaleBlue).foregroundStyle(onBrand)
                    } else { Button("Not Allowed · Open") { setup.open(r.4) }.buttonStyle(.link) }
                }
                .padding(.horizontal, 16).padding(.vertical, r.3 || i != first ? 10 : 16)
                .background(RoundedRectangle(cornerRadius: 12).fill(r.3 ? Color.green.opacity(0.08) : Color.secondary.opacity(i == first ? 0.1 : 0.05)))
                .overlay(RoundedRectangle(cornerRadius: 12).stroke(r.3 ? Color.green.opacity(0.4) : i == first ? whaleBlue.opacity(0.7) : .clear))
            }
            HStack(spacing: 12) {
                Image(systemName: "folder").font(.title2).foregroundStyle(Color.secondary).frame(width: 30)
                VStack(alignment: .leading, spacing: 2) {
                    Text("Desktop, Documents, and Downloads Folders (Optional)").font(.headline)
                    Text(folders.map { $0 == "Requesting…" ? "macOS will ask three times, one after another. Just click Allow each time." : $0 } ?? "You can skip this and start right away. macOS will ask the first time each folder is needed.").font(.callout).foregroundStyle(.secondary)
                }
                Spacer()
                Button(folders == "Requesting…" ? "Requesting…" : "Grant Access") { grantFolders() }.buttonStyle(.bordered).disabled(folders == "Requesting…")
            }
            .padding(.horizontal, 16).padding(.vertical, 10)
            .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.05)))
            Text("\(rows.filter { $0.3 }.count) of 3 allowed").font(.callout).foregroundStyle(.secondary).padding(.top, 6)
        }
    }

    // One read-only listing of each folder, off the main thread: the system asks once per folder, in turn.
    func grantFolders() {
        folders = "Requesting…"
        DispatchQueue.global(qos: .userInitiated).async {
            let home = FileManager.default.homeDirectoryForCurrentUser
            let n = ["Desktop", "Documents", "Downloads"].filter { (try? FileManager.default.contentsOfDirectory(atPath: home.appendingPathComponent($0).path)) != nil }.count
            DispatchQueue.main.async { folders = n == 3 ? "Granted 3/3" : "Granted \(n)/3. macOS will ask again when a remaining folder is needed." }
        }
    }

    var hotkey: some View {
        VStack(spacing: 18) {
            title("Wake and Talk", "Press the wake shortcut once to start listening, and again to collapse the panel and mute the mic.")
            Text(setup.hotkey.isEmpty ? "Not Set" : setup.hotkey)
                .font(.system(size: 34, weight: .medium, design: .rounded))
                .padding(.horizontal, 28).padding(.vertical, 14)
                .background(RoundedRectangle(cornerRadius: 14).fill(Color.secondary.opacity(0.1)))
                .overlay(RoundedRectangle(cornerRadius: 14).stroke(Color.secondary.opacity(0.3)))
            HStack(spacing: 8) {
                ForEach(setup.hotkeys.indices, id: \.self) { i in
                    Button(setup.hotkeys[i]) { setup.pickHotkey(i) }
                        .buttonStyle(.bordered).tint(setup.hotkeys[i] == setup.hotkey ? whaleBlue : nil)
                }
            }
            Text("If it conflicts with Skydive or another app, just choose another combination.").font(.caption).foregroundStyle(.secondary)
            HStack(spacing: 12) {
                tile("waveform", "Listen Continuously", "Runs automatically when you pause")
                tile("keyboard", "Type in the Panel", "Press Return to send")
                tile("hand.raised", "Take Over Anytime", "Only steps aside in the app it's using; resumes after 3 idle seconds")
            }.fixedSize(horizontal: false, vertical: true).padding(.top, 8)
        }
    }
    func tile(_ icon: String, _ head: String, _ sub: String) -> some View {
        VStack(spacing: 6) {
            Image(systemName: icon).font(.title2).foregroundStyle(whaleBlue)
            Text(head).font(.headline)
            Text(sub).font(.caption).foregroundStyle(.secondary)
        }.frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top).padding(.vertical, 16)
            .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.07)))
    }

    // Optional: skipping costs nothing; installing runs the settings card's own install and restarts the background after it.
    var office: some View {
        VStack(spacing: 14) {
            title("Edit Office Documents in Place (Word / Excel / PPT)", "Optional: install it to format Word documents with precision, write Excel formulas, and edit PowerPoint slides directly in their files. Takes about 30 seconds, and you can install or remove it anytime in Settings › Experience.")
            if let model = flow.office { OfficeStep(model: model, next: flow.next) }
            else { Button("Continue") { flow.next() }.controlSize(.large) }
        }
    }

    var trial: some View {
        VStack(spacing: 14) {
            title("Try a Sentence", "Pick one and onboarding closes while the panel at the top starts working.")
            ForEach(["Calculate 19 × 23", "Tell me what window is in front right now"], id: \.self) { prompt in
                Button { flow.finish(prompt) } label: {
                    HStack { Image(systemName: "play.circle.fill").foregroundStyle(whaleBlue); Text(prompt); Spacer() }
                        .font(.title3).padding(14).frame(maxWidth: 420)
                        .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.08)))
                }.buttonStyle(.plain)
            }
            Text("Or press \(setup.hotkey.isEmpty ? "the wake shortcut" : setup.hotkey) now and just say something.").font(.callout).foregroundStyle(.secondary)
            Button("Finish and Stay Ready") { flow.finish() }.controlSize(.large).padding(.top, 12)
            Text("You can rerun onboarding anytime from the Deepfall icon in the menu bar › Settings › Run Onboarding Again.").font(.caption).foregroundStyle(.secondary)
        }
    }
}

struct OfficeStep: View {
    @ObservedObject var model: Settings
    let next: () -> Void
    var body: some View {
        VStack(spacing: 16) {
            if let job = model.officeJob {
                ProgressView().controlSize(.small)
                Text(model.officeLine).font(.callout).foregroundStyle(.secondary)
                Button("Cancel") { job.terminate() }
                Text("The background service will restart automatically when it's ready. You'll come back here to continue.").font(.caption).foregroundStyle(.secondary)
            } else if let mb = model.officeMB {
                Label("Ready (about \(mb) MB)", systemImage: "checkmark.circle.fill").font(.title3).foregroundStyle(.green)
                Button("Continue") { next() }.keyboardShortcut(.defaultAction).controlSize(.large)
            } else {
                if !model.officeNote.isEmpty { Text(model.officeNote).font(.callout).foregroundStyle(.orange).multilineTextAlignment(.center) }
                Button("Install Now") { model.office("install", reopen: nil) }
                    .buttonStyle(.borderedProminent).tint(whaleBlue).foregroundStyle(onBrand).controlSize(.large)
                Button("Skip and Get Started") { next() }.keyboardShortcut(.defaultAction).controlSize(.large)
                Text("About 40 MB to download. It stays in its own folder and never touches the system Python.").font(.caption).foregroundStyle(.secondary)
            }
        }.frame(maxWidth: 420).onAppear { if model.officeJob == nil { model.officeSize() } }
    }
}
