import AppKit

// Point, don't click: one frame around the control the plugin named and its short line beside it, in a window that never
// takes a click, the keyboard or a screen capture. It follows its window while that only moves, and goes at the
// first real press or scroll, a resize, a closed or hidden window, another app in front, or after 15 seconds.
// Nothing here is reported to the plugin: it never counts as the user's activity or idleness.
final class Guide {
    private let win = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    private let ring = NSView(), pad = NSView(), line = NSTextField(wrappingLabelWithString: "")
    private var mark: (pid: pid_t, id: CGWindowID, window: CGRect, rect: CGRect)?
    private var since = 0.0, front: pid_t?, timer: Timer?
    var gone: () -> Void = {}
    var shown: Bool { mark != nil }
    // The marked window, in window-list coordinates (top left first), for the pet to keep out of its way.
    var window: CGRect? { mark?.window }

    init() {
        win.level = .statusBar
        win.ignoresMouseEvents = true
        win.sharingType = .none
        (win.backgroundColor, win.isOpaque, win.hasShadow) = (.clear, false, false)
        win.collectionBehavior = [.transient, .ignoresCycle, .fullScreenAuxiliary]
        win.contentView = NSView()
        for (v, radius) in [(ring, 6.0), (pad, 8.0)] { v.wantsLayer = true; v.layer?.cornerRadius = radius; win.contentView?.addSubview(v) }
        ring.layer?.borderWidth = 3
        pad.layer?.borderWidth = 1
        (line.font, line.textColor, line.preferredMaxLayoutWidth) = (.systemFont(ofSize: 13, weight: .medium), ink(), 260)
        pad.addSubview(line)
        paint()
    }
    // Under the app's current look (the panel's `paint`): a light bubble gets a thin edge, the dark one stays as it was.
    func paint() {
        ring.layer?.borderColor = NSColor.systemOrange.cgColor
        pad.layer?.backgroundColor = base(0.92).cgColor
        pad.layer?.borderColor = tone(.clear, NSColor(white: 0, alpha: 0.15)).cgColor
    }

    // Global points with the origin top left → AppKit: flipped by the primary screen's height only; x as it is
    // (negative on a screen to the left), never scaled for Retina. The same formula as DSH's WindowFeedback.
    static func flip(_ r: CGRect, _ primary: CGFloat) -> CGRect { CGRect(x: r.minX, y: primary - r.maxY, width: r.width, height: r.height) }
    // A move shifts the frame by as much; any other size is another layout, so no frame.
    static func follow(_ rect: CGRect, from: CGRect, to: CGRect?) -> CGRect? {
        guard let to, abs(to.width - from.width) <= 1, abs(to.height - from.height) <= 1 else { return nil }
        return rect.offsetBy(dx: to.minX - from.minX, dy: to.minY - from.minY)
    }
    // The same window list the panel already reads, which needs no screen recording: the owner and frame only.
    static func frame(_ id: CGWindowID, _ pid: pid_t) -> CGRect? {
        guard let w = (CGWindowListCopyWindowInfo([.optionIncludingWindow], id) as? [[String: Any]])?.first,
              w[kCGWindowOwnerPID as String] as? pid_t == pid, w[kCGWindowIsOnscreen as String] as? Bool == true,
              let b = w[kCGWindowBounds as String] as? NSDictionary else { return nil }
        return CGRect(dictionaryRepresentation: b)
    }

    // The plugin's mark: drawn only while its window is still there, the same app's, the same size, and the
    // control at least half on a screen; otherwise the reply alone stands.
    func show(_ d: [String: Any], text: String) {
        clear()
        guard let pid = (d["pid"] as? Int).map(pid_t.init), let id = (d["windowId"] as? Int).map(CGWindowID.init),
              let w = d["window"] as? [Double], let r = d["rect"] as? [Double], w.count == 4, r.count == 4,
              let now = Guide.frame(id, pid), let at = Guide.follow(CGRect(x: r[0], y: r[1], width: r[2], height: r[3]),
                                                                  from: CGRect(x: w[0], y: w[1], width: w[2], height: w[3]), to: now) else { return }
        mark = (pid, id, now, at)
        since = ProcessInfo.processInfo.systemUptime
        front = NSWorkspace.shared.frontmostApplication?.processIdentifier
        line.stringValue = text
        pad.isHidden = text.isEmpty
        guard place() else { return clear() }
        let timer = Timer(timeInterval: 0.08, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
        gone()
    }

    // The line goes under the frame, or above it at the screen's bottom edge, never over the control.
    private func place() -> Bool {
        guard let m = mark, let primary = NSScreen.screens.first?.frame.height else { return false }
        let target = Guide.flip(m.rect, primary), box = target.insetBy(dx: -4, dy: -4)
        guard let screen = NSScreen.screens.first(where: { let i = $0.frame.intersection(target); return i.width * i.height * 2 >= target.width * target.height })?.visibleFrame
        else { return false }
        let size = line.fittingSize
        var bubble = CGRect(x: box.minX, y: box.minY - 6 - size.height - 10, width: size.width + 16, height: size.height + 10)
        if bubble.minY < screen.minY { bubble.origin.y = box.maxY + 6 }
        bubble.origin.x = max(screen.minX, min(bubble.minX, screen.maxX - bubble.width))
        let all = pad.isHidden ? box : box.union(bubble)
        win.setFrame(all, display: true)
        ring.frame = box.offsetBy(dx: -all.minX, dy: -all.minY)
        pad.frame = bubble.offsetBy(dx: -all.minX, dy: -all.minY)
        line.frame = pad.bounds.insetBy(dx: 8, dy: 5)
        win.alphaValue = 1
        win.orderFrontRegardless()
        return true
    }

    // Each 80 ms while shown, as the panel samples input during a task: hardware idle times and the window list.
    private func tick() {
        guard let m = mark else { return }
        let now = ProcessInfo.processInfo.systemUptime
        let acted = [CGEventType.leftMouseDown, .rightMouseDown, .otherMouseDown, .scrollWheel].contains {
            let age = CGEventSource.secondsSinceLastEventType(.hidSystemState, eventType: $0)
            return age.isFinite && now - age > since + 0.01
        }
        guard !acted, now - since < 15, NSWorkspace.shared.frontmostApplication?.processIdentifier == front,
              let frame = Guide.frame(m.id, m.pid), let at = Guide.follow(m.rect, from: m.window, to: frame) else { return clear() }
        if now - since > 14.5, win.alphaValue == 1 { NSAnimationContext.runAnimationGroup { $0.duration = 0.4; win.animator().alphaValue = 0 } }
        if frame != m.window { mark = (m.pid, m.id, frame, at); if !place() { clear() } }
    }

    func clear() {
        timer?.invalidate()
        timer = nil
        win.orderOut(nil)
        if mark != nil { mark = nil; gone() }
    }
}
