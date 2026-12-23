import AppKit
import AVFoundation
import EventKit
import SwiftUI

// The settings window: six panes over controls the tray menu used to hold. The
// layout follows Freefall's SettingsView (MIT, third-party/LICENSE.Freefall): a
// fixed sidebar beside grouped forms. Every action reuses the
// panel's pipe messages, the onboarding's Setup and the plugin's deepfall script.
enum Pane: Int, CaseIterable, Identifiable {
    case general, account, permissions, blocklist, actions, memo, experience, about
    var id: Int { rawValue }
    var label: String { ["General & Wake", "DeepSeek Account", "Permissions", "App Block List", "Quick Actions", "Notebook", "Experience", "About & Uninstall"][rawValue] }
    var icon: String { ["gearshape", "person.crop.circle", "lock.shield", "hand.raised", "bolt", "book.closed", "sparkles", "info.circle"][rawValue] }
}

final class Settings: NSObject, ObservableObject, NSWindowDelegate {
    unowned let app: Deepfall
    var setup: Setup { app.onboarding.setup }
    @Published var pane: Pane? = .general
    @Published var login = false
    @Published var helper = false
    // The host's answer to `settings`: provider, keychain and the computer-use component.
    @Published var host = [String: Any]()
    @Published var busy = ""
    static let plist = NSHomeDirectory() + "/Library/LaunchAgents/app.deepfall.host.plist"
    static let job = "gui/\(getuid())/app.deepfall.host"
    lazy var window: NSWindow = {
        let w = NSWindow(contentRect: NSRect(origin: .zero, size: Settings.size),
                         styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView], backing: .buffered, defer: false)
        w.title = "Deepfall Settings"
        w.isReleasedWhenClosed = false
        w.delegate = self
        w.contentViewController = NSHostingController(rootView: SettingsView(model: self, setup: setup))
        return w
    }()
    static let size = NSSize(width: 720, height: 500)
    private var centre = true
    // Set once this window saves a key or switches the account source: only then is restarting the obvious next step.
    @Published var switched = false
    // The action being written and the notebook being edited: unsaved work an update must not cut.
    @Published var draft = Act(run: true)
    @Published var actNote = ""
    @Published var memoText: String?
    @Published var memoNote = ""
    // Imported skins (folder name, name, author, license) and the last import's outcome.
    @Published var skins = [[String]]()
    @Published var skinNote = ""
    var unsaved: Bool { !draft.name.isEmpty || !draft.text.isEmpty || memoText.map { Quick.lines($0) != app.memo } == true }
    func saveDraft() {
        actNote = Quick.problem(name: draft.name, text: draft.text, others: app.actions.filter { $0.id != draft.id }) ?? app.saveAct(draft) ?? ""
        if actNote.isEmpty { draft = Act(run: true) }
        app.render()
    }

    init(app: Deepfall) { self.app = app }
    // A normal window of an accessory app: activating it lets the fields take
    // typing and paste, while the panel keeps its own non-activating level.
    func show(_ to: Pane? = nil) {
        if let to { pane = to }
        refresh()
        app.emit("settings")
        if !window.isVisible { switched = false }
        Setup.present(window, size: Settings.size, center: &centre)
        setup.watch(true)
    }
    func windowWillClose(_ notification: Notification) { setup.watch(false); (draft, actNote, memoText, memoNote) = (Act(run: true), "", nil, ""); app.render() }
    func changed() { objectWillChange.send() }

    static func output(_ path: String, _ args: [String]) -> String {
        let p = Process(), out = Pipe()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        p.standardOutput = out
        p.standardError = FileHandle.nullDevice
        guard (try? p.run()) != nil else { return "" }
        let data = out.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        return String(decoding: data, as: UTF8.self)
    }
    func refresh() {
        login = FileManager.default.fileExists(atPath: Settings.plist) && !Setup.loginDisabled
        helper = Setup.run("/usr/bin/pgrep", ["-qx", "dsh-cua-native"]) == 0
        skins = Mascot.shelved()
        if officeJob == nil { officeSize() }
        setup.refresh()
    }
    // Off leaves the running host alone and only skips the next login; on
    // writes the login item again when it was removed.
    func setLogin(_ on: Bool) {
        Setup.run("/bin/launchctl", [on ? "enable" : "disable", Settings.job])
        if on, !FileManager.default.fileExists(atPath: Settings.plist) { setup.activate { [weak self] _ in self?.refresh() } } else { refresh() }
    }

    var source: String {
        if host["keychain"] as? Bool == true { return "Dedicated API key (in Keychain)" }
        switch host["provider"] as? String {
        case "deepseek-account": return "Everyday DSH sign-in"
        case "deepseek-official": return "Everyday DSH sign-in (using its API key)"
        default:
            if !host.isEmpty { return "Not connected. Choose an account source." }
            return Setup.agent["DEEPFALL_KEYCHAIN_SERVICE"] == Setup.service ? "Dedicated API key (in Keychain)" : "Everyday DSH sign-in"
        }
    }
    // The host closes its session first and answers `restart`; writing the login
    // item then restarts it with the chosen account, and the new panel reopens here.
    func restart(_ pane: Pane? = .account) {
        busy = "Restarting the background service…"
        if let pane { UserDefaults.standard.set(pane.rawValue, forKey: "settings.reopen") }
        app.emit("restart")
    }
    func relaunch() {
        setup.activate { [weak self] ok in
            self?.setup.keepAccount = false
            guard !ok else { return }
            UserDefaults.standard.removeObject(forKey: "settings.reopen")
            self?.busy = "The background service didn't restart. Please try again."
            self?.app.say("The background service didn't restart. Please try again.")
        }
    }

    // The optional office extension: the plugin's script installs or removes its own Python (bin/deepfall office), then
    // the host restarts to take it up or drop it. A run goes on while this window is closed; Cancel ends it and its downloads.
    static let officeDir = ProcessInfo.processInfo.environment["DEEPFALL_OFFICE_VENV"] ?? NSHomeDirectory() + "/.local/share/deepfall/office-venv"
    @Published var officeNote = ""
    @Published var officeSeconds = 0
    @Published var officeMB: Int?
    @Published private(set) var officeJob: Process?
    private var officeClock: Timer?
    var officeLine: String {
        if officeJob != nil { return officeNote + " · \(officeSeconds)s elapsed" }
        if let mb = officeMB { return "Installed · about \(mb) MB" }
        return officeNote.isEmpty ? "Not installed" : officeNote
    }
    func officeSize() {
        officeMB = FileManager.default.fileExists(atPath: Settings.officeDir + "/bin/python")
            ? Int(Settings.output("/usr/bin/du", ["-sm", Settings.officeDir]).split(separator: "\t").first ?? "") ?? 0 : nil
    }
    // From the onboarding (reopen nil), which runs on a live host, the restart reopens no settings pane.
    func office(_ verb: String, reopen: Pane? = .experience) {
        guard officeJob == nil else { return }
        let p = Process(), out = Pipe()
        p.executableURL = URL(fileURLWithPath: Setup.tool)
        p.arguments = ["office", verb]
        p.environment = ProcessInfo.processInfo.environment.merging(Setup.agent) { $1 }.filter { $0.key != "DEEPSEEK_API_KEY" }
        p.standardOutput = out
        p.standardError = out
        var last = ""
        out.fileHandleForReading.readabilityHandler = { [weak self] h in
            let lines = String(decoding: h.availableData, as: UTF8.self).split(separator: "\n").map(String.init)
            DispatchQueue.main.async {
                for line in lines {
                    if line.hasPrefix("DEEPFALL_PROGRESS:") { self?.officeNote = "Installing: " + line.split(separator: ":", maxSplits: 2).last! } else { last = line }
                }
            }
        }
        p.terminationHandler = { [weak self] p in
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
                out.fileHandleForReading.readabilityHandler = nil
                guard let self else { return }
                self.officeJob = nil
                self.officeClock?.invalidate()
                self.officeSize()
                self.officeNote = p.terminationStatus == 0 ? "" : last.isEmpty ? "Installation failed. Please try again." : last
                // Installed or removed: the host picks the change up at its next start.
                if p.terminationStatus == 0, reopen == nil || !self.host.isEmpty { self.setup.keepAccount = true; self.restart(reopen) }
            }
        }
        officeNote = verb == "install" ? "Installing: choosing a download source" : "Uninstalling"
        officeSeconds = 0
        officeClock = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in self?.officeSeconds += 1 }
        officeJob = p
        if (try? p.run()) == nil { officeJob = nil; officeClock?.invalidate(); officeNote = "Couldn't launch the installer." }
    }

    var version: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "Unknown" }
    // The plugin the running host really loaded, when it is not this panel's build.
    var stalePlugin: String? {
        guard let build = host["pluginBuild"] as? Int, build != Setup.ownBuild else { return nil }
        return host["pluginVersion"] as? String ?? "Unknown"
    }

    // Only on the button: GitHub's latest-release redirect names the tag; nothing is downloaded.
    @Published var update = ""
    @Published var release: URL?
    func checkUpdate() {
        update = "Checking…"
        release = nil
        var request = URLRequest(url: URL(string: "https://github.com/kingcharleslzy-ai/deepfall/releases/latest")!, timeoutInterval: 12)
        request.httpMethod = "HEAD"
        URLSession(configuration: .ephemeral).dataTask(with: request) { [weak self] _, response, _ in
            DispatchQueue.main.async {
                guard let self else { return }
                guard (response as? HTTPURLResponse)?.statusCode == 200, let url = response?.url, let tag = Settings.tag(url) else {
                    self.update = "Couldn't check for updates right now. Try again later."; return
                }
                let newer = Settings.newer(tag, than: self.version)
                self.update = newer ? "New version available: v\(tag)" : "You're up to date (current: v\(self.version))"
                self.release = newer ? url : nil
            }
        }.resume()
    }
    // "0.15.0" from github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.15.0 only.
    static func tag(_ url: URL) -> String? {
        let p = url.pathComponents
        guard url.scheme == "https", url.host == "github.com", p.count == 6, Array(p[1...4]) == ["kingcharleslzy-ai", "deepfall", "releases", "tag"],
              p[5].range(of: "^v[0-9]{1,4}(\\.[0-9]{1,4}){2}$", options: .regularExpression) != nil else { return nil }
        return String(p[5].dropFirst())
    }
    // Part by part as numbers, so 0.10.0 is newer than 0.9.0.
    static func newer(_ a: String, than b: String) -> Bool {
        let x = a.split(separator: ".").map { Int($0) ?? 0 }, y = b.split(separator: ".").map { Int($0) ?? 0 }
        for i in 0..<max(x.count, y.count) where (i < x.count ? x[i] : 0) != (i < y.count ? y[i] : 0) {
            return (i < x.count ? x[i] : 0) > (i < y.count ? y[i] : 0)
        }
        return false
    }
    // The first three are processes; the last is a setting.
    var rows: [(String, Bool, String)] {
        [("Background Host", !host.isEmpty, "Running"), ("Floating Panel", true, "Running"), ("Computer-Use Helper", helper, "Running"), ("Start at Login", login, "On")]
    }
    static func state(_ row: (String, Bool, String)) -> String { row.1 ? row.2 : row.2 == "On" ? "Off" : "Not running" }
    // Versions, architecture and on/off states only: no key, user name or path.
    var diagnostics: String {
        var arch = "x86_64"
        #if arch(arm64)
        arch = "arm64"
        #endif
        let os = ProcessInfo.processInfo.operatingSystemVersion
        return (["Deepfall \(version) (\(arch))", "macOS \(os.majorVersion).\(os.minorVersion).\(os.patchVersion)"]
            + rows.map { "\($0.0): \(Settings.state($0))" }
            + ["Computer-use component: \(host["cua"] as? Bool == true ? "Ready" : "Not ready")", "Account source: \(source)",
               "Accessibility: \(setup.accessibility ? "Allowed" : "Not allowed")", "Screen Recording: \(setup.screenRecording ? "Allowed" : "Not allowed")",
               "Microphone: \(setup.microphone == .authorized ? "Allowed" : "Not allowed")"]).joined(separator: "\n")
    }

    // The plugin's script stops the host and its signed parent, then removes the login
    // item, Deepfall's folder and keychain item; only once it reports the host gone do
    // the app copies the dmg and the installer placed go to the Trash, so a failure
    // leaves everything to retry. The daily DSH stays as it is.
    func uninstall() {
        var env = ProcessInfo.processInfo.environment
        env.merge(Setup.agent) { $1 }
        // A custom DEEPFALL_HOST or DEEPFALL_HOME in the login item names where the script really lives.
        let installed = [Setup.agent["DEEPFALL_HOST"], Setup.agent["DEEPFALL_HOME"]].compactMap { $0 }
            .map { URL(fileURLWithPath: $0).appendingPathComponent("bin/deepfall").path }
            .first { FileManager.default.isExecutableFile(atPath: $0) }
        guard Setup.run(installed ?? Setup.tool, ["uninstall", "--all"], env: env) == 0 else {
            busy = "Uninstall didn't finish: the background service didn't exit or some files couldn't be removed. The app is still here—try again later."; return
        }
        for path in ["/Applications/Deepfall.app", NSHomeDirectory() + "/Applications/Deepfall.app"]
            where Bundle(path: path)?.bundleIdentifier == "app.deepfall.panel" {
            try? FileManager.default.trashItem(at: URL(fileURLWithPath: path), resultingItemURL: nil)
        }
        UserDefaults.standard.removePersistentDomain(forName: "app.deepfall.panel")
        NSApp.terminate(nil)
    }
}

struct SettingsView: View {
    @ObservedObject var model: Settings
    @ObservedObject var setup: Setup
    @State private var keyText = ""
    @State private var confirming = false
    @State private var copied = false
    @AppStorage("hint.noMic") private var noMicHint = true

    var body: some View {
        // A plain HStack keeps the sidebar at 196pt: NavigationSplitView's
        // column width is overridden by AppKit, which squeezed it to 144pt and
        // cut the longer pane names.
        HStack(spacing: 0) {
            List(selection: $model.pane) {
                ForEach(Pane.allCases) { p in Label(p.label, systemImage: p.icon).tag(p) }
            }
            .listStyle(.sidebar)
            .frame(width: 196)
            Divider()
            Form {
                switch model.pane ?? .general {
                case .general: general
                case .account: account
                case .permissions: permissions
                case .blocklist: blocklist
                case .actions: actions
                case .memo: memo
                case .experience: experience
                case .about: about
                }
            }
            .formStyle(.grouped)
            .navigationTitle((model.pane ?? .general).label)
        }
        .frame(width: Settings.size.width, height: Settings.size.height)
        .alert("Uninstall Deepfall Completely?", isPresented: $confirming) {
            Button("Uninstall", role: .destructive) { model.uninstall() }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("This stops the background service, removes the login item, deletes Deepfall's data folder and dedicated Keychain item, and moves Deepfall to the Trash. Your quick actions, notebook, and imported skins are deleted too. Your everyday DSH sign-in and data are unaffected. This can't be undone.")
        }
    }

    func caption(_ text: String) -> some View { Text(text).font(.caption).foregroundStyle(.secondary) }
    func toggle(_ title: String, _ sub: String, _ on: Binding<Bool>) -> some View {
        Toggle(isOn: on) { VStack(alignment: .leading, spacing: 2) { Text(title); caption(sub) } }
    }
    func dot(_ on: Bool) -> some View { Circle().fill(on ? Color.green : Color.secondary.opacity(0.35)).frame(width: 9, height: 9) }

    @ViewBuilder var general: some View {
        Section {
            HStack {
                Spacer()
                Text(setup.hotkey.isEmpty ? "Not Set" : setup.hotkey)
                    .font(.system(size: 30, weight: .medium, design: .rounded))
                    .padding(.horizontal, 24).padding(.vertical, 10)
                    .background(RoundedRectangle(cornerRadius: 12).fill(Color.secondary.opacity(0.1)))
                    .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color.secondary.opacity(0.3)))
                Spacer()
            }
            HStack(spacing: 6) {
                ForEach(setup.hotkeys.indices, id: \.self) { i in
                    Button(setup.hotkeys[i]) { setup.pickHotkey(i) }
                        .buttonStyle(.bordered).tint(setup.hotkeys[i] == setup.hotkey ? whaleBlue : nil)
                }
            }.frame(maxWidth: .infinity)
            HStack {
                Button("Record New Shortcut…") { model.app.recordHotkey() }
                Button("Restore Defaults") { model.app.resetHotkey() }
                Spacer()
                caption("Takes effect immediately. If another app is using the shortcut, your current one stays.")
            }
        } header: { Text("Wake Shortcut") }
        Section {
            toggle("Start at Login", "Turning this off leaves the current session running; the background service won't start at your next login.", Binding(get: { model.login }, set: { model.setLogin($0) }))
            LabeledContent("Onboarding") {
                Button("Run Onboarding Again…") { model.window.close(); model.app.onboarding.show(from: .welcome) }
            }
        }
    }

    @ViewBuilder var account: some View {
        Section {
            LabeledContent("Current Source") { Text(model.source).foregroundStyle(whaleBlue) }
        }
        Section {
            HStack {
                SecureField("", text: $keyText, prompt: Text("Paste a new sk- key (⌘V)")).labelsHidden()
                    .textFieldStyle(.roundedBorder).onSubmit { setup.verify(keyText) }
                Button("Verify & Save") { setup.verify(keyText) }.disabled(keyText.isEmpty || setup.key == .checking)
            }
            switch setup.key {
            case .checking: Label("Verifying with DeepSeek for free…", systemImage: "hourglass").font(.caption).foregroundStyle(.secondary)
            case .saved: Label("Key saved in Keychain. Restart the background service to apply it.", systemImage: "checkmark.circle.fill").font(.caption).foregroundStyle(.green)
            case .rejected(let why): Label(why, systemImage: "exclamationmark.triangle.fill").font(.caption).foregroundStyle(.orange)
            case .none: EmptyView()
            }
            Link("Get a Key from DeepSeek", destination: URL(string: "https://platform.deepseek.com/api_keys")!).font(.callout)
        } header: { Text("Replace API Key") } footer: { caption("Checks the key once against the free models endpoint; it's written to this Mac's Keychain only after it passes.") }
        .onChange(of: setup.key) { was, now in if was == .checking && now == .saved { model.switched = true } }
        if setup.dailyLogin {
            Section {
                LabeledContent {
                    Button("Use Everyday DSH Sign-In Instead") { setup.account = "daily"; model.switched = true; model.restart() }.disabled(!model.busy.isEmpty)
                } label: { VStack(alignment: .leading, spacing: 2) { Text("Everyday DSH is signed in on this Mac"); caption("Reuses the sign-in without reading the sign-in file. The key in Keychain is kept.") } }
            }
        }
        Section {
            HStack {
                caption(model.busy.isEmpty ? "Changing accounts restarts the Deepfall background service and ends the current conversation." : model.busy)
                Spacer()
                if model.switched {
                    Button("Restart Now to Apply") { model.restart() }.buttonStyle(.borderedProminent).tint(whaleBlue).disabled(!model.busy.isEmpty)
                } else {
                    Button("Restart Now to Apply") { model.restart() }.buttonStyle(.bordered).disabled(!model.busy.isEmpty)
                }
            }
        }
    }

    // Two fixed sections: an index-keyed ForEach of sections and rows let the grouped
    // form draw a row outside its card, in the footer's style.
    @ViewBuilder var permissions: some View {
        let ek = { (t: EKEntityType) in [EKAuthorizationStatus.fullAccess: 1, .notDetermined: 0][EKEventStore.authorizationStatus(for: t)] ?? -1 }
        Section {
            grant("accessibility", "Accessibility", "DSH Computer Use · Clicks and types for you", setup.accessibility ? 1 : -1, "Privacy_Accessibility", core: true)
            grant("rectangle.dashed.badge.record", "Screen Recording", (setup.screenRecording ? setup.frameNote : nil) ?? "DSH Computer Use · Sees the screen to know where to click", setup.screenRecording ? 1 : -1, "Privacy_ScreenCapture", core: true)
        } header: { Text("Computer Use (Required)") } footer: { caption(Setup.controlHint + " Once enabled, it turns green here automatically—no restart needed.") }
        Section {
            grant("mic", "Microphone", "Deepfall · Hears you speak; not needed if you only type", [AVAuthorizationStatus.authorized: 1, .notDetermined: 0][setup.microphone] ?? -1, "Privacy_Microphone")
            grant("calendar", "Calendar", "Deepfall · Adds events directly", ek(.event), "Privacy_Calendars")
            grant("checklist", "Reminders", "Deepfall · Adds reminders directly", ek(.reminder), "Privacy_Reminders")
            // No status light: a folder grant cannot be read without touching the folder.
            row(nil, "folder", "Desktop, Downloads, Documents", "Deepfall · macOS asks once when needed") { Button("Open System Settings") { setup.open("Privacy_FilesAndFolders") } }
        } header: { Text("Used as Needed") } footer: { caption("macOS asks when a feature needs access. If you decline, you can open System Settings here.") }
    }
    // 1 allowed, 0 not asked yet, -1 not allowed. Calendar and reminders show EventKit's own status.
    func grant(_ icon: String, _ title: String, _ sub: String, _ state: Int, _ pane: String, core: Bool = false) -> some View {
        row(state > 0, icon, title, sub) {
            if state > 0 { Text("Allowed").foregroundStyle(.green) }
            else if state == 0, pane == "Privacy_Microphone" { Button("Allow") { setup.open(pane) } }
            else if state == 0, !core { Text("Not Requested").foregroundStyle(.secondary) }
            else { Button(core ? "Open System Settings" : "Denied · Open System Settings") { setup.open(pane) } }
        }
    }
    func row(_ on: Bool?, _ icon: String, _ title: String, _ sub: String, @ViewBuilder trailing: () -> some View) -> some View {
        HStack(spacing: 10) {
            if let on { dot(on) } else { Color.clear.frame(width: 9, height: 9) }
            Image(systemName: icon).foregroundStyle(whaleBlue).frame(width: 22)
            VStack(alignment: .leading, spacing: 2) { Text(title); caption(sub) }
            Spacer()
            trailing()
        }.padding(.vertical, 2)
    }

    @ViewBuilder var blocklist: some View {
        Section {
            if model.app.blocked.isEmpty { caption("No blocked apps. All apps are allowed by default.") }
            ForEach(model.app.blocked, id: \.self) { a in
                HStack {
                    if let id = a["id"], let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) {
                        Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable().frame(width: 18, height: 18)
                    }
                    Text(a["name"] ?? "")
                    Spacer()
                    Button { model.app.send(a, as: "unblock") } label: { Image(systemName: "minus.circle.fill").foregroundStyle(.red) }
                        .buttonStyle(.borderless).help("Remove from Block List")
                }
            }
        } header: { Text("Blocked Apps") } footer: { caption("Deepfall won't operate apps on this list. Changes take effect immediately.") }
        Section {
            Menu("Add a Running App") {
                ForEach(model.app.runningApps(), id: \.processIdentifier) { a in
                    Button(a.localizedName ?? a.bundleIdentifier!) { model.app.send(["name": a.localizedName ?? a.bundleIdentifier!, "id": a.bundleIdentifier!], as: "block") }
                }
            }
            Button("Choose from Applications…") { model.app.pickApp() }
        }
    }

    @ViewBuilder var actions: some View {
        Section {
            if model.app.actionsRaw == nil { caption("Couldn't read quick action data, so quick actions are disabled. The original file wasn't changed.") }
            ForEach(Array((model.app.actionsRaw ?? []).enumerated()), id: \.offset) { _, entry in
                if let a = Act(entry) {
                    HStack {
                        VStack(alignment: .leading, spacing: 2) { Text(a.run ? a.name : "Saved Instruction"); caption(a.text).lineLimit(2) }
                        Spacer()
                        Button(a.run ? "Edit" : "Convert to Quick Action") { var d = a; d.run = true; model.draft = d; model.actNote = "" }
                        Button { model.app.dropAct(a.id) } label: { Image(systemName: "minus.circle.fill").foregroundStyle(.red) }.buttonStyle(.borderless).help("Delete")
                    }
                } else { caption("This entry is damaged and won't run.") }
            }
        } header: { Text("Quick Actions & Saved Instructions") } footer: { caption("Type or say a quick action's name in the panel to run it. It won't send while a task is in progress. Selecting a saved instruction only puts it in the input box.") }
        Section {
            TextField("Name", text: $model.draft.name, prompt: Text("1–24 characters, e.g. Daily Digest"))
            TextField("Instructions", text: $model.draft.text, prompt: Text("What to send. {field} asks you before sending; {clipboard} pastes for preview."), axis: .vertical).lineLimit(2...5)
            let slots = Quick.slots(model.draft.text)
            if !slots.isEmpty { caption("Asks before sending: " + slots.map { $0 == Quick.clip ? "Clipboard (paste & preview)" : $0 }.joined(separator: ", ")) }
            HStack {
                caption(model.actNote).foregroundStyle(.orange)
                Spacer()
                Button("Save") { model.saveDraft() }.buttonStyle(.borderedProminent).tint(whaleBlue)
            }
        } header: { Text(model.app.actions.contains { $0.id == model.draft.id } ? "Edit Quick Action" : "New Quick Action") }
    }

    @ViewBuilder var memo: some View {
        let text = model.memoText ?? model.app.memo.joined(separator: "\n")
        Section {
            TextEditor(text: Binding(get: { text }, set: { model.memoText = $0; model.app.render() })).font(.body).frame(height: 190)
            HStack {
                caption("\(Quick.lines(text).reduce(0) { $0 + $1.count })/400 characters used · One per line, up to 12 lines at 60 characters each")
                Spacer()
                Button("Clear All") { model.memoText = ""; model.app.saveMemo([], draft: "") }.disabled(model.app.memoSaving != nil)
                Button("Discard Changes") { model.memoText = nil; model.memoNote = ""; model.app.render() }.disabled(model.memoText == nil)
                Button("Save") { model.app.saveMemo(Quick.lines(text), draft: text) }.buttonStyle(.borderedProminent).tint(whaleBlue).disabled(model.app.memoSaving != nil)
            }
            if !model.memoNote.isEmpty { caption(model.memoNote) }
        } header: { Text("Notebook") } footer: { caption("Notes here are stored on this Mac and, once enabled, sent to DeepSeek with each new conversation. Don't store passwords. Changes take effect with your next new conversation.") }
    }

    @ViewBuilder var experience: some View {
        Section {
            Picker("Desktop Character", selection: Binding(get: { model.app.look }, set: { model.app.setLook($0) })) {
                Text("Bluebell (Default)").tag("bluebell")
                Text("Minimal Capsule").tag("capsule")
                ForEach(model.skins, id: \.self) { Text($0[1]).tag("skin:" + $0[0]) }
            }
            Picker("Theme", selection: Binding(get: { Theme.value }, set: { model.app.setTheme($0) })) {
                ForEach(Theme.choices, id: \.0) { Text($0.1).tag($0.0) }
            }.pickerStyle(.segmented)
            Picker("Pet Size", selection: Binding(get: { model.app.petSize }, set: { model.app.petSize = $0 })) {
                Text("Small").tag("small"); Text("Standard").tag("standard"); Text("Large").tag("large")
            }.pickerStyle(.segmented)
            if model.app.look == "capsule" { caption("The Minimal Capsule is active. This size applies when you switch back to Bluebell or a skin.") }
            Picker("Panel Size", selection: Binding(get: { model.app.barSize }, set: { model.app.barSize = $0 })) {
                Text("Compact").tag("compact"); Text("Standard").tag("standard"); Text("Large").tag("large")
            }.pickerStyle(.segmented)
            toggle("Animate", "Turn off to show only a still frame. It also pauses automatically when the screen is locked, battery is low, Reduce Motion is on, or the pet is covered.", Binding(get: { model.app.motion }, set: { model.app.motion = $0 }))
            if let m = model.app.lookDir(model.app.look).flatMap(Skin.manifest) {
                caption("Author: \(m["author"] as? String ?? "Not provided")    License: \(m["license"] as? String ?? "Not provided")")
            }
            HStack {
                caption(model.skinNote)
                Spacer()
                if model.app.look.hasPrefix("skin:") { Button("Delete This Skin") { model.app.dropSkin() } }
                Button("Import Skin Folder…") { model.app.importSkin() }
            }
        } header: { Text("Appearance") } footer: { caption("When Theme is set to System, the panel and Settings follow your Mac instantly when it switches between light and dark. Bluebell lives on your desktop: click her to type, or right-click for the menu. The input bar and replies appear beside her. You can import a folder containing skin.json, a community pet.json, or a single PNG. Only images are read; nothing is run.") }
        Section {
            toggle("Show Blue Outline and Pointer Animation", "While it operates an app, a blue outline highlights the window and the pointer flies to where it will click, so you can see it at a glance. Turn this off for a static marker and a slightly faster pace.", Binding(get: { model.app.animations ?? true },
                set: { model.app.emit($0 ? "animations-on" : "animations-off") })).disabled(model.app.animations == nil)
            toggle("Show Live Actions and Code Drawer by Default", "Shows each step and the code being run beneath the panel while a task is in progress.", Binding(get: { model.app.traceOn },
                set: { if $0 != model.app.traceOn { model.app.toggleTrace() } }))
            toggle("Suggest Typing When No Microphone Is Available", "Shows a hint in the panel if no usable microphone is found.", $noMicHint)
        }
        Section {
            Picker("Thinking Level", selection: Binding(get: { model.host["thinking"] as? String ?? "low" },
                set: { model.app.emit("thinking", text: $0) })) {
                Text("Off").tag("off"); Text("Low").tag("low"); Text("Medium").tag("medium"); Text("High").tag("high")
            }.pickerStyle(.segmented).disabled(model.host.isEmpty)
        } footer: { caption("The default is Low, which helps complete complex tasks. Choose Off for quick, simple tasks if you want more speed. Changing this starts a new conversation.") }
        Section {
            HStack {
                VStack(alignment: .leading, spacing: 2) { Text("Edit Office Documents in Place (Word / Excel / PPT)"); caption(model.officeLine) }
                Spacer()
                if let job = model.officeJob { Button("Cancel") { job.terminate() } }
                else if model.officeMB != nil { Button("Uninstall") { model.office("uninstall") } }
                else { Button("Install") { model.office("install") }.buttonStyle(.borderedProminent).tint(whaleBlue) }
            }
        } header: { Text("Optional Extensions") } footer: { caption("Once installed, the Word documents, spreadsheets, and presentations you name can be edited in batches right in their files, with better accuracy in a single pass. About 40 MB to download and 120 MB installed. It stays in its own folder and never touches the system Python. Uninstall it at any time; installing or removing it restarts the background service automatically.") }
    }

    // The plugin's own panel, or an app outside an Applications folder: a look at the release page only.
    var manualUpdate: some View {
        HStack {
            caption(model.update.isEmpty ? "Only checks GitHub releases when you click the button; it never connects automatically." : model.update)
            Spacer()
            if let url = model.release { Button("Download New Version") { NSWorkspace.shared.open(url) }.buttonStyle(.borderedProminent).tint(whaleBlue) }
            Button("Check for updates") { model.checkUpdate() }.disabled(model.update == "Checking…")
        }
    }

    @ViewBuilder var about: some View {
        Section {
            LabeledContent("Version", value: model.version)
            if let plugin = model.stalePlugin {
                Label("Background plugin version (\(plugin)) doesn't match the panel. Quit and reopen Deepfall to finish updating.", systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange)
            }
            ForEach(model.rows, id: \.0) { row in
                LabeledContent(row.0) { HStack(spacing: 6) { dot(row.1); Text(Settings.state(row)).foregroundStyle(.secondary) } }
            }
            HStack {
                Spacer()
                Button(copied ? "Copied" : "Copy Diagnostics") {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(model.diagnostics, forType: .string)
                    copied = true
                    DispatchQueue.main.asyncAfter(deadline: .now() + 2) { copied = false }
                }
            }
        } footer: { caption("Diagnostics include only version, architecture, and running states. They contain no keys, user names, or file paths.") }
        Section {
            #if DEEPFALL_SPARKLE
            if let updates = model.app.updates { AutoUpdateRows(updates: updates) } else { manualUpdate }
            #else
            manualUpdate
            #endif
        } header: { Text("Updates") }
        Section {
            HStack {
                caption(model.busy.isEmpty ? "Stops the background service, removes the login item, deletes Deepfall data and its dedicated Keychain item, then moves the app to the Trash." : model.busy)
                Spacer()
                Button("Uninstall Completely…", role: .destructive) { confirming = true }
            }
        } header: { Text("Uninstall") }
    }
}

#if DEEPFALL_SPARKLE
// Bound to Sparkle's own setting and button state, as its documentation asks: no second preference.
struct AutoUpdateRows: View {
    @ObservedObject var updates: AutoUpdate
    var body: some View {
        Toggle(isOn: Binding(get: { updates.updater.automaticallyChecksForUpdates },
                             set: { updates.updater.automaticallyChecksForUpdates = $0; updates.objectWillChange.send() })) {
            VStack(alignment: .leading, spacing: 2) {
                Text("Automatically Check for Updates on Launch")
                Text("Checks for a new version when Deepfall opens, then every 12 hours. You can turn this off at any time.").font(.caption).foregroundStyle(.secondary)
            }
        }
        HStack {
            Text("When a new version is available, you'll be asked to confirm. Click “Install Update” once. If a task is running, it waits until the task finishes.").font(.caption).foregroundStyle(.secondary)
            Spacer()
            Button("Check for updates") { updates.checkNow() }.disabled(!updates.canCheck)
        }
    }
}
#endif
