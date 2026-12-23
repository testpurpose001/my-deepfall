import AppKit
import ImageIO

// Desktop pet: an optional pet on the desktop that the bar opens beside. The capsule look creates none of this: no window,
// no image read, no observer. A skin is data only (skin.json and images); which action plays, loops or stops is
// decided here from the bar's own state, never by the skin.

struct Refusal: Error { let why: String; init(_ why: String) { self.why = why } }

// One action's frames: an animated or still PNG, WebP or GIF read by ImageIO, or a PNG grid read left to right,
// top to bottom, with one time for every frame or one per frame.
struct Clip {
    let url: URL, columns: Int, delays: [Double], cell: CGSize
    var count: Int { delays.count }
}

struct Skin {
    // The bar's six, then a task's steps, the gestures and the pet's own pastimes (#589). A skin may have any of them
    // past idle: a missing step plays working, anything else missing plays idle, and a gesture or pastime it lacks never starts.
    static let acts = ["idle", "listening", "thinking", "working", "wait", "done", "typing", "pointing", "blackboard", "drawing", "surfing",
                       "carrying", "sweating", "picked_up", "petted", "peek_side", "sleep", "night_lamp", "eating", "bubble", "stretch"]
    // A task's step by its kind in the plugin's heartbeat (#586 actionKind).
    static let steps = ["type": "typing", "point": "pointing", "code": "blackboard", "draw": "drawing", "web": "surfing", "carry": "carrying", "error": "sweating"]
    static func fallback(_ act: String) -> String { steps.values.contains(act) ? "working" : "idle" }
    var clips: [String: Clip]
    let size: CGSize

    static func json(_ url: URL) -> [String: Any]? { (try? Data(contentsOf: url)).flatMap { try? JSONSerialization.jsonObject(with: $0) as? [String: Any] } }
    static func manifest(_ dir: URL) -> [String: Any]? { json(dir.appendingPathComponent("skin.json")) }

    // Every named action is checked; a missing or broken one plays idle, and without a readable idle there is no skin.
    init?(_ dir: URL) {
        guard let m = Skin.manifest(dir), let states = m["states"] as? [String: [String: Any]] else { return nil }
        var clips = [String: Clip]()
        for act in Skin.acts { if let s = states[act], let file = s["file"] as? String { clips[act] = try? Skin.clip(dir, file, s) } }
        guard let idle = clips["idle"] else { return nil }
        let scale = max(1, min(4, m["scale"] as? Double ?? 2))
        (self.clips, size) = (clips, CGSize(width: round(idle.cell.width / scale), height: round(idle.cell.height / scale)))
    }

    // A plain relative path inside the folder, with no link anywhere on the way, to a regular image file of at most 8 MB.
    static func file(_ dir: URL, _ path: String) throws -> URL {
        let parts = path.split(separator: "/", omittingEmptySubsequences: false).map(String.init)
        guard !path.hasPrefix("/"), !parts.contains(where: { ["", ".", ".."].contains($0) }),
               ["png", "apng", "webp", "gif"].contains((path as NSString).pathExtension.lowercased()) else { throw Refusal("“\(path)” is not an image inside this folder.") }
        var url = dir, attrs: [FileAttributeKey: Any] = [:]
        for p in parts {
            url.appendPathComponent(p)
            attrs = (try? FileManager.default.attributesOfItem(atPath: url.path)) ?? [:]
            guard attrs[.type] as? FileAttributeType != .typeSymbolicLink else { throw Refusal("“\(path)” goes through a symbolic link, so it won't be imported.") }
        }
        guard attrs[.type] as? FileAttributeType == .typeRegular, (attrs[.size] as? Int ?? .max) <= 8 << 20 else { throw Refusal("“\(path)” doesn't exist or is larger than 8 MB.") }
        return url
    }

    // A real PNG, WebP or GIF: a moving or still picture up to 512 × 512 and 240 frames, or a grid up to
    // 2048 × 2048 of at most 240 cells up to 512 × 512 each.
    static func clip(_ dir: URL, _ path: String, _ s: [String: Any]) throws -> Clip {
        let url = try file(dir, path)
        guard let src = CGImageSourceCreateWithURL(url as CFURL, nil), let type = CGImageSourceGetType(src) as String?,
              ["public.png", "org.webmproject.webp", "com.compuserve.gif"].contains(type),
              let p = CGImageSourceCopyPropertiesAtIndex(src, 0, nil) as? [CFString: Any],
              let w = p[kCGImagePropertyPixelWidth] as? Int, let h = p[kCGImagePropertyPixelHeight] as? Int, w > 0, h > 0
        else { throw Refusal("“\(path)” is not a readable PNG, WebP, or GIF.") }
        let frames = CGImageSourceGetCount(src), columns = s["columns"] as? Int ?? 0
        if columns > 0 {
            let count = s["count"] as? Int ?? columns
            let ms = s["ms"] as? [Int] ?? Array(repeating: s["ms"] as? Int ?? 100, count: max(0, count))
            guard frames == 1, w <= 2048, h <= 2048, (1...240).contains(count), ms.count == count else { throw Refusal("“\(path)” has an invalid frame-grid count.") }
            let rows = (count + columns - 1) / columns, cw = w / columns, ch = h / rows
            guard (1...512).contains(cw), (1...512).contains(ch) else { throw Refusal("“\(path)” has grid cells larger than 512×512.") }
            return Clip(url: url, columns: columns, delays: ms.map { max(Double($0), 40) / 1000 }, cell: CGSize(width: cw, height: ch))
        }
        guard w <= 512, h <= 512, (1...240).contains(frames) else { throw Refusal("“\(path)” exceeds 512×512 or 240 frames.") }
        return Clip(url: url, columns: 0, delays: (0..<frames).map { delay(src, $0) }, cell: CGSize(width: w, height: h))
    }

    // The frame's own time from its WebP, APNG or GIF properties; none or zero is 0.1 s, and nothing is faster than 25 a second.
    static func delay(_ src: CGImageSource, _ i: Int) -> Double {
        let p = CGImageSourceCopyPropertiesAtIndex(src, i, nil) as? [CFString: Any] ?? [:]
        for (d, u, c) in [(kCGImagePropertyWebPDictionary, kCGImagePropertyWebPUnclampedDelayTime, kCGImagePropertyWebPDelayTime),
                          (kCGImagePropertyPNGDictionary, kCGImagePropertyAPNGUnclampedDelayTime, kCGImagePropertyAPNGDelayTime),
                          (kCGImagePropertyGIFDictionary, kCGImagePropertyGIFUnclampedDelayTime, kCGImagePropertyGIFDelayTime)] {
            if let x = p[d] as? [CFString: Any], let t = (x[u] as? Double) ?? (x[c] as? Double), t > 0 { return max(t, 0.04) }
        }
        return 0.1
    }
}

// The pet's one serial queue, imports included: a frame in work and only the newest request waiting, each drawn
// there into an sRGB bitmap of its own, so the main thread only swaps the layer's contents. A moving picture's frame
// is left undecoded until that draw, which decodes it once straight into the bitmap: decoded ahead
// (kCGImageSourceShouldCacheImmediately), an animated WebP comes back from ImageIO with red and blue swapped.
final class Reel {
    static let queue = DispatchQueue(label: "app.deepfall.mascot", qos: .userInitiated)
    private var busy = false, waiting: (Clip, Int, (CGImage?) -> Void)?
    // Used on the queue only: the open picture, or the decoded grid, of the action playing.
    private var source: (URL, CGImageSource)?, sheet: (URL, CGImage)?
    func ask(_ clip: Clip, _ i: Int, _ done: @escaping (CGImage?) -> Void) { waiting = (clip, i, done); pump() }
    private func pump() {
        guard !busy, let (clip, i, done) = waiting else { return }
        (busy, waiting) = (true, nil)
        Reel.queue.async { [self] in
            let image = frame(clip, i)
            DispatchQueue.main.async { self.busy = false; done(image); self.pump() }
        }
    }
    func release() { Reel.queue.async { [self] in (source, sheet) = (nil, nil) } }
    private func frame(_ clip: Clip, _ i: Int) -> CGImage? {
        var image: CGImage?
        if clip.columns > 0 {
            if sheet?.0 != clip.url {
                sheet = nil
                sheet = CGImageSourceCreateWithURL(clip.url as CFURL, nil)
                    .flatMap { CGImageSourceCreateImageAtIndex($0, 0, [kCGImageSourceShouldCacheImmediately: true] as CFDictionary) }.map { (clip.url, $0) }
            }
            let w = Int(clip.cell.width), h = Int(clip.cell.height)
            image = sheet?.1.cropping(to: CGRect(x: i % clip.columns * w, y: i / clip.columns * h, width: w, height: h))
        } else {
            if source?.0 != clip.url { source = CGImageSourceCreateWithURL(clip.url as CFURL, [kCGImageSourceShouldCache: false] as CFDictionary).map { (clip.url, $0) } }
            image = source.flatMap { CGImageSourceCreateImageAtIndex($0.1, i, [kCGImageSourceShouldCache: false] as CFDictionary) }
        }
        guard let image, let c = CGContext(data: nil, width: image.width, height: image.height, bitsPerComponent: 8, bytesPerRow: 0,
            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)
        else { return nil }
        c.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        return c.makeImage()
    }
}

// The sides of a screen's free area the pet can hide behind, half out of sight; never the bottom, where the Dock is.
enum Edge: Int { case left = 1, right, top }

// Left where it is put, even past the top of the screen when it hides there.
final class PetWindow: NSPanel { override func constrainFrameRect(_ r: NSRect, to s: NSScreen?) -> NSRect { r } }

// A press moves the pet only past 3 points, so a shaky click stays a click; the window follows the pointer until the button is up.
final class PetView: Surface {
    var click = {}, drag = {}, drop = {}, context: (NSEvent) -> Void = { _ in }, rub: (NSPoint) -> Void = { _ in }
    private var press: (at: NSPoint, origin: NSPoint)?, moved = false, moves: NSTrackingArea?
    // The pointer passing over it with no button down, for a rub (no permission: only over its own window).
    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        guard moves == nil else { return }
        let area = NSTrackingArea(rect: .zero, options: [.activeAlways, .mouseMoved, .inVisibleRect], owner: self, userInfo: nil)
        addTrackingArea(area)
        moves = area
    }
    override func mouseMoved(with e: NSEvent) { rub(convert(e.locationInWindow, from: nil)) }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with e: NSEvent) { press = (NSEvent.mouseLocation, window?.frame.origin ?? .zero); moved = false }
    override func mouseDragged(with e: NSEvent) {
        guard let press, let window else { return }
        let p = NSEvent.mouseLocation, dx = p.x - press.at.x, dy = p.y - press.at.y
        guard moved || hypot(dx, dy) > 3 else { return }
        moved = true
        window.setFrameOrigin(NSPoint(x: press.origin.x + dx, y: press.origin.y + dy))
        drag()
    }
    override func mouseUp(with e: NSEvent) { guard press != nil else { return }; press = nil; if moved { drop() } else { click() } }
    override func rightMouseDown(with e: NSEvent) { context(e) }
}

final class Mascot {
    static let shelf = Setup.support.appendingPathComponent("skins")
    static let margin: CGFloat = 4
    // The import in progress; clearing it (an update accepted, the app quitting) makes its late result go unused.
    static var importing: UUID?
    let dir: URL
    let win = PetWindow(contentRect: NSRect(x: 0, y: 0, width: 128, height: 128), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    private let view = PetView(), pic = CALayer(), reel = Reel()
    private(set) var skin: Skin?
    var clicked = {}, moved = {}, broken = {}, menu: (NSEvent, NSView) -> Void = { _, _ in }
    private var act = "", base = "idle", cue: String?, cueEnd = 0.0, clip: Clip?, gen = 0, looped = false
    private var next: (Int, CGImage)?, due = false, timer: Timer?, napAt = 0.0, napping = false, asleep = false, running = false
    // #589: the task's step, when the action on screen began, when the task began and how long the last one took; the
    // window being worked in (AppKit coordinates) and whether the pet keeps out of the way; carried by the pointer;
    // a rub being felt and when the next may count; idle rounds rested since the last pastime.
    private var work: String?, began = 0.0, workFrom = 0.0, worked = 0.0, spot: CGRect?, shy = false, lifted = false
    private var rub = [(Double, CGFloat)](), petAfter = 0.0, rests = 0, pastime = 4, pastimes = 0
    private var off = Set<String>(), observers: [(NotificationCenter, NSObjectProtocol)] = [], closed = false
    // At an edge: the free area it hides in, whether it is tucked in now, and what holds it out (the bar open,
    // the pointer on it, a drag); out of the way of a full-screen window, it is off the screen and still.
    private(set) var dock: Edge?, tucked = false, covered = false
    private var area = CGRect.zero, held = false, hovering = false, dragging = false, tuck: Timer?, watch: Timer?
    // The size chosen in settings (#618): 0.75, 1 or 1.3125 times the skin's own, Bluebell's 128 points being 96, 128 or 168.
    // Its edges, the bar beside it, its head and a rub all go by the size it has; the pull to an edge grows with it.
    var zoom: CGFloat = 1 { didSet { if zoom != oldValue, skin != nil { fit(); moved() } } }

    init(_ dir: URL) {
        self.dir = dir
        win.level = .floating
        win.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenNone]
        (win.backgroundColor, win.isOpaque, win.hasShadow) = (.clear, false, false)
        // In the frames' own space, Core Animation takes each as it is instead of converting it on the main thread;
        // the window server matches the window to the display.
        win.colorSpace = .sRGB
        win.hidesOnDeactivate = false
        win.isReleasedWhenClosed = false
        win.contentView = view
        view.wantsLayer = true
        pic.contentsGravity = .resizeAspect
        pic.actions = ["contents": NSNull()]
        pic.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        view.layer?.addSublayer(pic)
        view.setAccessibilityElement(true)
        view.setAccessibilityRole(.button)
        view.setAccessibilityLabel("Deepfall desktop pet. Click to enter a command.")
        view.click = { [weak self] in self?.poke(hard: true); self?.clicked() }
        // Picked up, its legs kick until it is put down.
        view.drag = { [weak self] in
            guard let self else { return }
            if !lifted { (lifted, cue, asleep, napAt) = (true, nil, false, now + 180); retarget() }
            dragging = true
            moved()
        }
        view.drop = { [weak self] in self?.lifted = false; self?.dropped(); self?.retarget(); self?.moved() }
        view.rub = { [weak self] p in self?.felt(p) }
        view.context = { [weak self] e in if let self { self.menu(e, self.view) } }
        view.hover = { [weak self] inside in
            guard let self else { return }
            if inside { poke() }
            if inside != hovering { hovering = inside; settle() }
        }
        // Each stop signal is kept apart from its way back, so a screen waking never cancels a lock still on.
        let ws = NSWorkspace.shared.notificationCenter, dn = DistributedNotificationCenter.default(), nc = NotificationCenter.default
        let signals: [(NotificationCenter, String, String, Bool)] = [
            (dn, "com.apple.screenIsLocked", "lock", true), (dn, "com.apple.screenIsUnlocked", "lock", false),
            (ws, NSWorkspace.sessionDidResignActiveNotification.rawValue, "session", true), (ws, NSWorkspace.sessionDidBecomeActiveNotification.rawValue, "session", false),
            (ws, NSWorkspace.willSleepNotification.rawValue, "sleep", true), (ws, NSWorkspace.didWakeNotification.rawValue, "sleep", false),
            (ws, NSWorkspace.screensDidSleepNotification.rawValue, "screen", true), (ws, NSWorkspace.screensDidWakeNotification.rawValue, "screen", false),
            (nc, NSWindow.didChangeOcclusionStateNotification.rawValue, "", false), (nc, Notification.Name.NSProcessInfoPowerStateDidChange.rawValue, "", false),
            (ws, NSWorkspace.accessibilityDisplayOptionsDidChangeNotification.rawValue, "", false)]
        for (center, name, gate, on) in signals {
            let object: Any? = name == NSWindow.didChangeOcclusionStateNotification.rawValue ? win : nil
            observers.append((center, center.addObserver(forName: .init(name), object: object, queue: .main) { [weak self] _ in
                if on { self?.off.insert(gate) } else { self?.off.remove(gate) }
                self?.refresh()
            }))
        }
        // Moved (dragged, sliding at an edge, placed), it looks again whether it is over the window being worked in.
        observers.append((nc, nc.addObserver(forName: NSWindow.didMoveNotification, object: win, queue: .main) { [weak self] _ in self?.fade() }))
        // Checked when another app comes forward or the space changes, and again once its animation has played.
        for name in [NSWorkspace.didActivateApplicationNotification, NSWorkspace.activeSpaceDidChangeNotification] {
            observers.append((ws, ws.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                self?.cover()
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) { self?.cover() }
            }))
        }
        Reel.queue.async { [weak self, dir] in
            let skin = Skin(dir)
            DispatchQueue.main.async { self?.attach(skin) }
        }
    }
    private func attach(_ skin: Skin?) {
        guard !closed else { return }
        guard let skin else { return broken() }
        self.skin = skin
        fit()
        if !covered { win.orderFrontRegardless() }
        napAt = now + 180
        start(cue ?? scene)
        moved()
    }
    private func fit() {
        guard let skin else { return }
        win.setContentSize(NSSize(width: round(skin.size.width * zoom), height: round(skin.size.height * zoom)))
        pic.frame = view.bounds
        place()
    }
    // Where the bar goes beside it, the whole pet even while it hides at an edge; none until the skin has loaded
    // or while a full-screen window has it off the screen.
    var frame: NSRect? {
        guard skin != nil, !covered else { return nil }
        return NSRect(origin: dock.map { Mascot.docked(win.frame.origin, win.frame.size, $0, area, tucked: false) } ?? win.frame.origin, size: win.frame.size)
    }
    func close() {
        closed = true
        tuck?.invalidate()
        watch?.invalidate()
        halt()
        reel.release()
        for (center, o) in observers { center.removeObserver(o) }
        observers = []
        pic.contents = nil
        win.orderOut(nil)
    }

    // The bar's state, highest first: settling or stopping, handing back, speech heard, recognising, the task
    // running or sent, then (one-offs from flash) a fresh error or a done receipt, a manual pause, an update
    // waiting, the microphone open and quiet, idle. Urgent ones cut a one-off short.
    static func mood(phase: String, yielding: Bool, speaking: Bool, recognizing: Bool, submitted: Bool, holding: Bool, listening: Bool) -> (act: String, urgent: Bool) {
        if ["stopping", "blocked"].contains(phase) || yielding { return ("wait", true) }
        if speaking { return ("listening", true) }
        if recognizing { return ("thinking", true) }
        if phase == "active" { return ("working", true) }
        if submitted { return ("thinking", true) }
        if phase == "paused" { return ("wait", false) }
        if holding { return ("thinking", false) }
        return (listening ? "listening" : "idle", false)
    }
    // In a task or under a teaching frame (`shy`) every click goes through to what is below; the pet fades only while it
    // is over the window being worked in (`over`, AppKit coordinates) and stays clear on an empty part of the desktop.
    func update(_ act: String, urgent: Bool, shy: Bool, over: CGRect?) {
        (self.shy, spot) = (shy, over)
        win.ignoresMouseEvents = shy
        fade()
        if urgent { cue = nil }
        if act != base {
            if act == "working" { workFrom = now } else if base == "working" { (worked, work) = (now - workFrom, nil) }
            (base, asleep, napAt) = (act, false, now + 180)
        }
        retarget()
    }
    func fade() { win.alphaValue = shy && (spot?.intersects(win.frame) ?? false) ? 0.25 : 1 }
    // A task's step: typing, the pointer, the blackboard, drawing, the web, carrying files or sweating over an error;
    // one of no kind, or one this skin lacks, is plain working.
    func step(_ kind: String?) {
        work = kind.flatMap { Skin.steps[$0] }.flatMap { has($0) ? $0 : nil }
        retarget()
    }
    // A one-off for an event, played once and then back to the bar's state; a task of 15 s or more that ends well
    // stretches instead of cheering.
    func flash(_ act: String) {
        let long = act == "done" && (base == "working" ? now - workFrom : worked) >= 15 && has("stretch")
        (worked, napAt) = (0, now + 180)
        play(long ? "stretch" : act)
    }
    // Hover, a click, a drag or the bar opening wakes a sleeping pet, which stretches once it slept, and ends a pastime;
    // all but hover also end being petted.
    func poke(hard: Bool = false) {
        napAt = now + 180
        if asleep { asleep = false; return has("stretch") ? play("stretch") : start(scene) }
        if napping { return start(act) }
        if let c = cue, ["eating", "bubble"].contains(c) || hard && c == "petted" { cue = nil; retarget() }
    }

    private var now: Double { ProcessInfo.processInfo.systemUptime }
    private func has(_ act: String) -> Bool { skin?.clips[act] != nil }
    static func night(_ hour: Int) -> Bool { hour >= 23 || hour < 5 }
    static func busy(_ act: String) -> Bool { act == "working" || Skin.steps.values.contains(act) }
    // What the bar's state shows: carried, its legs kick; in a task, the current step; hiding at the left or right edge,
    // peeking round it; at rest, asleep once it fell asleep, the night lamp from 23:00 to 05:00, else idle.
    private var scene: String {
        if lifted, has("picked_up") { return "picked_up" }
        if base == "working" { return work ?? "working" }
        if tucked, dock != .top, has("peek_side") { return "peek_side" }
        guard base == "idle" else { return base }
        if asleep { return "sleep" }
        return Mascot.night(Calendar.current.component(.hour, from: Date())) && has("night_lamp") ? "night_lamp" : "idle"
    }
    // Plays what should show now, except that one step of a task gives way to another only after 1.5 s or a whole round.
    private func retarget() {
        let want = cue ?? scene
        guard want != act, !(Mascot.busy(want) && Mascot.busy(act) && now - began < 1.5 && !looped) else { return }
        start(want)
    }
    private func play(_ act: String, for seconds: Double = 0) { (cue, cueEnd) = (act, seconds > 0 ? now + seconds : 0); start(act) }
    // A rub: the pointer, no button down, going back and forth over the top half of a pet at rest, out in the open.
    private func felt(_ p: NSPoint) {
        let t = now
        guard p.y >= view.bounds.midY, base == "idle", cue == nil, !held, !tucked, !lifted, !asleep, t >= petAfter, has("petted") else { rub = []; return }
        rub = rub.filter { t - $0.0 <= 1.2 } + [(t, p.x / zoom)]
        guard Mascot.rubbing(rub) else { return }
        (rub, petAfter, napAt) = ([], t + 2.5 + 3, t + 180)
        play("petted", for: 2.5)
    }
    // Within the samples kept (1.2 s), the pointer turned back at least 3 times over at least 36 points of travel.
    static func rubbing(_ s: [(Double, CGFloat)]) -> Bool {
        var turns = 0, path: CGFloat = 0, last: CGFloat = 0
        for (a, b) in zip(s, s.dropFirst()) {
            let dx = b.1 - a.1
            guard abs(dx) >= 1 else { continue }
            if last != 0, (dx > 0) != (last > 0) { turns += 1 }
            (path, last) = (path + abs(dx), dx)
        }
        return turns >= 3 && path >= 36
    }
    private var playing: Bool {
        off.isEmpty && !napping && win.occlusionState.contains(.visible) && !ProcessInfo.processInfo.isLowPowerModeEnabled
            && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion && (UserDefaults.standard.object(forKey: "mascot.motion") as? Bool ?? true)
    }
    // From the first frame; while it may not move, that frame stands still and a one-off has nothing to play.
    private func start(_ name: String) {
        napping = false
        var name = name
        if cue == name, !playing { cue = nil; name = scene }
        (act, began, looped) = (name, now, false)
        halt()
        running = playing
        guard let skin else { return }
        clip = skin.clips[name] ?? skin.clips[Skin.fallback(name)] ?? skin.clips["idle"]
        due = true
        fetch(0)
    }
    // Stops the clock and drops any frame in work or waiting; the frame on screen stays.
    private func halt() { gen += 1; timer?.invalidate(); timer = nil; next = nil; due = false }
    private func fetch(_ i: Int) {
        guard let clip else { return }
        let g = gen
        reel.ask(clip, i) { [weak self] image in
            guard let self, g == self.gen else { return }
            guard let image else { return self.failed() }
            self.next = (i, image)
            if self.due { self.advance() }
        }
    }
    // A broken action plays what stands in for it from then on; a broken idle gives up the skin.
    private func failed() {
        let shown = has(act) ? act : has(Skin.fallback(act)) ? Skin.fallback(act) : "idle"
        guard shown != "idle" else { return broken() }
        skin?.clips[shown] = nil
        start(act)
    }
    private func advance() {
        guard let (i, image) = next, let clip else { return }
        (next, due) = (nil, false)
        pic.contents = image
        guard running else { return }
        let last = i == clip.count - 1
        if cue != nil, cueEnd > 0 ? now >= cueEnd : last { return wait(clip.count > 1 ? clip.delays[i] : 1) { $0.cue = nil; $0.start($0.scene) } }
        guard clip.count > 1 else { return }
        // Asleep: still on its last frame, with no timer and no picture held.
        if act == "sleep", last { napping = true; running = false; reel.release(); return }
        if cue == nil, Mascot.busy(act), scene != act, now - began >= 1.5 || looped { return start(scene) }
        // A round at rest played: what shows may have changed (the hour, the edge); else rest on its first frame, holding
        // no next frame, by day now and then a pastime instead, or after three quiet minutes fall asleep (peeking, just stop).
        if i == 0, looped, cue == nil, ["idle", "night_lamp", "peek_side"].contains(act) {
            looped = false
            if now >= napAt {
                if act != "peek_side", has("sleep") { asleep = true; return start("sleep") }
                napping = true; running = false; reel.release(); return
            }
            if scene != act { return start(scene) }
            cover()
            let pastime = ["eating", "bubble"].filter(has)
            if act == "idle", !pastime.isEmpty, (rests + 1) >= self.pastime {
                let pick = pastime[pastimes % pastime.count]
                (rests, self.pastime, pastimes) = (0, .random(in: 4...6), pastimes + 1)
                return play(pick)
            }
            rests += 1
            return wait(.random(in: 12...18), tolerance: 3) { $0.due = true; $0.fetch(1) }
        }
        if last { looped = true }
        wait(clip.delays[i]) { $0.due = true; if $0.next != nil { $0.advance() } }
        fetch(last ? 0 : i + 1)
    }
    private func wait(_ seconds: Double, tolerance: Double? = nil, _ then: @escaping (Mascot) -> Void) {
        let t = Timer(timeInterval: seconds, repeats: false) { [weak self] _ in if let self { self.timer = nil; then(self) } }
        t.tolerance = tolerance ?? seconds * 0.2
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }
    // Locked, asleep, hidden, low power, reduced motion or the user's switch: stop on the frame shown and let go
    // of the pictures; when all clear, play the current action again.
    func refresh() {
        guard skin != nil, playing != running else { return }
        if playing { return start(act) }
        cue = nil
        halt()
        running = false
        reel.release()
        if act != scene { start(scene) }
    }

    // At an edge it comes out while the bar is open, the pointer is on it or it is dragged, and tucks back in
    // 1.5 seconds after the last of these.
    func hold(_ on: Bool) { if on != held { held = on; if on { poke(hard: true) }; settle() } }
    private func settle() {
        tuck?.invalidate()
        tuck = nil
        guard dock != nil else { return }
        if held || hovering || dragging { return slide(false) }
        tuck = Timer.scheduledTimer(withTimeInterval: 1.5, repeats: false) { [weak self] _ in self?.tuck = nil; self?.slide(true) }
    }
    // Slides in 0.18 s. Tucked under the top it hangs upside down, so its head is what shows; at the right edge it holds
    // on and peeks round it, whole, and at the left the same mirrored; a skin without that peek hides half out of sight.
    private func slide(_ inside: Bool, animate: Bool = true) {
        let to = dock.map { Mascot.docked(win.frame.origin, win.frame.size, $0, area, tucked: inside, whole: has("peek_side")) } ?? win.frame.origin
        tucked = inside && dock != nil
        CATransaction.begin()
        CATransaction.setAnimationDuration(0.18)
        CATransaction.setDisableActions(!animate)
        pic.setAffineTransform(tucked && dock == .top ? CGAffineTransform(rotationAngle: .pi) : tucked && dock == .left && has("peek_side") ? CGAffineTransform(scaleX: -1, y: 1) : .identity)
        CATransaction.commit()
        retarget()
        guard to != win.frame.origin else { return }
        guard animate else { return win.setFrameOrigin(to) }
        NSAnimationContext.runAnimationGroup { c in
            c.duration = 0.18
            c.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
            win.animator().setFrame(NSRect(origin: to, size: win.frame.size), display: false)
        }
    }
    // Off the screen and still while the front app fills the pet's screen; back when it no longer does.
    func cover() {
        guard skin != nil, !closed else { return }
        var on = false
        let mid = NSPoint(x: area.midX, y: area.midY)
        if let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != getpid(), app.bundleIdentifier != "com.apple.finder",
           let screen = NSScreen.screens.first(where: { $0.frame.contains(mid) }), let top = NSScreen.screens.first?.frame.maxY,
           let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] {
            let s = screen.frame
            on = Mascot.fills(list, pid: app.processIdentifier, screen: CGRect(x: s.minX, y: top - s.maxY, width: s.width, height: s.height))
        }
        covering(on)
    }
    func covering(_ on: Bool) {
        // A borderless full-screen window on this Space can leave with no app or Space change to tell: looked at again
        // every 2 s, only while one hides the pet. A system full-screen Space (where the pet's window would not be) has
        // its own Space change, so there and in plain idle no timer runs.
        let borderless = on && win.isOnActiveSpace
        if borderless != (watch != nil) {
            watch?.invalidate()
            watch = borderless ? Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in self?.cover() } : nil
            watch?.tolerance = 0.5
        }
        guard on != covered else { return }
        covered = on
        if on { off.insert("full"); tuck?.invalidate(); tuck = nil; win.orderOut(nil) } else { off.remove("full"); win.orderFrontRegardless() }
        refresh()
        moved()
    }

    // The screen it was last dropped on, at the same share of that screen's free area; with that screen gone, the
    // main screen's bottom right above the Dock, the old place kept for when it comes back.
    func place() {
        let d = UserDefaults.standard, size = win.frame.size, last = d.string(forKey: "mascot.screen")
        if let screen = NSScreen.screens.first(where: { displayNumber($0).map(String.init) == last }),
           let at = (d.dictionary(forKey: "mascot.at") as? [String: [Double]])?[last ?? ""], at.count >= 2 {
            area = screen.visibleFrame
            dock = at.count > 2 ? Edge(rawValue: Int(at[2])).flatMap { Mascot.open($0, screen.frame, Mascot.others(screen)) ? $0 : nil } : nil
            win.setFrameOrigin(Mascot.origin(at, size, area))
        } else if let vf = NSScreen.screens.first?.visibleFrame {
            (area, dock) = (vf, nil)
            win.setFrameOrigin(NSPoint(x: vf.maxX - size.width - 16, y: vf.minY + 16))
        }
        slide(dock != nil && !held && !hovering, animate: false)
        cover()
    }
    // Only a drop by the user is remembered, never a placement by the program.
    private func dropped() {
        let f = win.frame
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(NSPoint(x: f.midX, y: f.midY)) }) ?? win.screen,
              let id = displayNumber(screen).map(String.init) else { return }
        let vf = screen.visibleFrame, edge = Mascot.edge(f, vf, screen.frame, others: Mascot.others(screen), was: dock, pull: zoom)
        let o = edge.map { Mascot.docked(f.origin, f.size, $0, vf, tucked: false) } ?? Mascot.snap(f, vf, pull: zoom), d = UserDefaults.standard
        (area, dock, dragging, hovering) = (vf, edge, false, false)
        tuck?.invalidate()
        if edge == nil { win.setFrameOrigin(o) }
        slide(edge != nil && !held, animate: edge != nil)
        var at = d.dictionary(forKey: "mascot.at") ?? [:]
        at[id] = Mascot.share(o, f.size, vf) + (edge.map { [Double($0.rawValue)] } ?? [])
        d.set(at, forKey: "mascot.at")
        d.set(id, forKey: "mascot.screen")
    }
    static func origin(_ at: [Double], _ size: CGSize, _ vf: CGRect) -> CGPoint {
        let w = vf.width - size.width - 2 * margin, h = vf.height - size.height - 2 * margin
        return CGPoint(x: vf.minX + margin + (w > 0 ? w * min(max(at[0], 0), 1) : w / 2), y: vf.minY + margin + (h > 0 ? h * min(max(at[1], 0), 1) : h / 2))
    }
    static func share(_ o: CGPoint, _ size: CGSize, _ vf: CGRect) -> [Double] {
        let w = vf.width - size.width - 2 * margin, h = vf.height - size.height - 2 * margin
        return [w > 0 ? Double((o.x - vf.minX - margin) / w) : 0.5, h > 0 ? Double((o.y - vf.minY - margin) / h) : 0.5]
    }
    // Kept inside the free area, and pulled to an edge within 24 points of it (`pull` times that for a pet of another size).
    static func snap(_ f: CGRect, _ vf: CGRect, pull: CGFloat = 1) -> CGPoint {
        func axis(_ v: CGFloat, _ len: CGFloat, _ lo: CGFloat, _ hi: CGFloat) -> CGFloat {
            let a = lo + margin, b = hi - len - margin
            guard b > a else { return (lo + hi - len) / 2 }
            let c = min(max(v, a), b)
            return c - a < 24 * pull ? a : b - c < 24 * pull ? b : c
        }
        return CGPoint(x: axis(f.minX, f.width, vf.minX, vf.maxX), y: axis(f.minY, f.height, vf.minY, vf.maxY))
    }
    // The edge a drop lands on: within 24 points of the left, right or top of the free area (32 to stay at the one it
    // is at; `pull` times those for a pet of another size), the nearest of them; never one another screen continues past,
    // where the hidden half would show.
    static func edge(_ f: CGRect, _ vf: CGRect, _ sf: CGRect, others: [CGRect], was: Edge?, pull: CGFloat = 1) -> Edge? {
        let reach: CGFloat = (was == nil ? 24 : 32) * pull
        return [(Edge.left, f.minX - vf.minX), (.right, vf.maxX - f.maxX), (.top, vf.maxY - f.maxY)]
            .filter { $0.1 <= reach && open($0.0, sf, others) }.min { $0.1 < $1.1 }?.0
    }
    static func open(_ e: Edge, _ sf: CGRect, _ others: [CGRect]) -> Bool {
        let beyond = e == .left ? CGRect(x: sf.minX - 1, y: sf.minY, width: 1, height: sf.height)
            : e == .right ? CGRect(x: sf.maxX, y: sf.minY, width: 1, height: sf.height) : CGRect(x: sf.minX, y: sf.maxY, width: sf.width, height: 1)
        return !others.contains { $0.intersects(beyond) }
    }
    static func others(_ screen: NSScreen) -> [CGRect] { NSScreen.screens.filter { $0 != screen }.map(\.frame) }
    // At an edge, along it where it was: out, against it inside the free area; tucked, past it until `peek` of it shows,
    // or (`whole`, peeking round the left or right edge) right against it.
    static let peek: CGFloat = 0.52
    static func docked(_ o: CGPoint, _ size: CGSize, _ e: Edge, _ vf: CGRect, tucked: Bool, whole: Bool = false) -> CGPoint {
        let x = min(max(o.x, vf.minX + margin), max(vf.minX + margin, vf.maxX - size.width - margin))
        let y = min(max(o.y, vf.minY + margin), max(vf.minY + margin, vf.maxY - size.height - margin))
        switch e {
        case .left: return CGPoint(x: tucked ? vf.minX - (whole ? 0 : size.width * (1 - peek)) : vf.minX + margin, y: y)
        case .right: return CGPoint(x: tucked ? vf.maxX - size.width * (whole ? 1 : peek) : vf.maxX - size.width - margin, y: y)
        case .top: return CGPoint(x: x, y: tucked ? vf.maxY - size.height * peek : vf.maxY - size.height - margin)
        }
    }
    // Any window of the front app covering the whole screen (`screen` in window-list coordinates, top left first):
    // a full-screen app, a borderless player or a remote desktop. The desktop and Deepfall's own windows never count.
    static func fills(_ windows: [[String: Any]], pid: pid_t, screen: CGRect) -> Bool {
        windows.contains { w in
            (w[kCGWindowOwnerPID as String] as? Int).map(pid_t.init) == pid && w[kCGWindowLayer as String] as? Int == 0
                && ((w[kCGWindowBounds as String] as? NSDictionary).flatMap { CGRect(dictionaryRepresentation: $0) }?.insetBy(dx: -1, dy: -1).contains(screen) ?? false)
        }
    }

    // The bar with what hangs under it (`stack` tall in all), centred on the pet: above it in the lower half of the
    // screen, below it near the top, the other side when only that one has room; whole inside the free area. Its top left.
    static func anchor(width: CGFloat, stack: CGFloat, pet: CGRect, in vf: CGRect, gap: CGFloat = 8) -> CGPoint {
        let x = max(vf.minX + margin, min(pet.midX - width / 2, vf.maxX - width - margin))
        let up = vf.maxY - margin - pet.maxY - gap >= stack, down = pet.minY - gap - vf.minY - margin >= stack
        let above = pet.midY < vf.midY ? up || !down : up && !down
        let top = above ? pet.maxY + gap + stack : pet.minY - gap
        return CGPoint(x: x, y: max(vf.minY + margin + stack, min(top, vf.maxY - margin)))
    }
}

// Import: a folder the user picked, with skin.json (images it names), a community pet.json (a classic 8-column
// atlas, cut into one strip per action), or a single PNG as idle. Only the images used are read and copied, into a
// staging folder beside the skins that becomes a skin under a new name once everything passed.
extension Mascot {
    // Imported skins: folder name, name, author, license. A leftover of an unfinished import goes.
    static func shelved() -> [[String]] {
        ((try? FileManager.default.contentsOfDirectory(atPath: shelf.path)) ?? []).sorted().compactMap { id in
            if id.hasPrefix(".staging-") { if importing == nil { try? FileManager.default.removeItem(at: shelf.appendingPathComponent(id)) }; return nil }
            guard !id.hasPrefix("."), let m = Skin.manifest(shelf.appendingPathComponent(id)) else { return nil }
            return [id, m["name"] as? String ?? id, m["author"] as? String ?? "Not provided", m["license"] as? String ?? "Not provided"]
        }
    }
    static func install(_ src: URL, done: @escaping (Result<String, Error>) -> Void) {
        let token = UUID(), stage = shelf.appendingPathComponent(".staging-" + token.uuidString)
        do { try FileManager.default.createDirectory(at: stage, withIntermediateDirectories: true) } catch { return done(.failure(error)) }
        importing = token
        Reel.queue.async {
            let result = Result { try convert(src, into: stage) }
            DispatchQueue.main.async {
                let to = shelf.appendingPathComponent(token.uuidString)
                if importing == token, case .success = result, (try? FileManager.default.moveItem(at: stage, to: to)) != nil {
                    importing = nil
                    return done(.success(token.uuidString))
                }
                try? FileManager.default.removeItem(at: stage)
                if importing == token { importing = nil }
                done(result.flatMap { _ in .failure(Refusal("Import was canceled.")) })
            }
        }
    }
    // Writes only into the staging folder made before: once that is gone (an uninstall), every write fails.
    static func convert(_ src: URL, into stage: URL) throws {
        var manifest: [String: Any], states = [String: Any]()
        if let m = Skin.manifest(src) {
            guard let named = m["states"] as? [String: [String: Any]] else { throw Refusal("skin.json is missing states.") }
            var bytes = 0
            for act in Skin.acts {
                guard let s = named[act], let file = s["file"] as? String else { continue }
                let clip = try Skin.clip(src, file, s), name = act + "." + clip.url.pathExtension.lowercased()
                bytes += (try? clip.url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
                guard bytes <= 24 << 20 else { throw Refusal("Images exceed 24 MB in total.") }
                try FileManager.default.copyItem(at: clip.url, to: stage.appendingPathComponent(name))
                states[act] = s.filter { ["columns", "count", "ms"].contains($0.key) }.merging(["file": name]) { $1 }
            }
            manifest = m.filter { ["name", "author", "license", "attribution", "scale"].contains($0.key) }
        } else if let pet = Skin.json(src.appendingPathComponent("pet.json")) {
            let version = pet["spriteVersionNumber"] as? Int ?? 1, tall = version == 2 ? 2288 : 1872
            let url = try Skin.file(src, pet["spritesheetPath"] as? String ?? "spritesheet.webp")
            guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
                  let p = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
                  p[kCGImagePropertyPixelWidth] as? Int == 1536, p[kCGImagePropertyPixelHeight] as? Int == tall,
                  let sheet = CGImageSourceCreateImageAtIndex(source, 0, nil) else { throw Refusal("The sprite atlas for pet.json version \(version) must be 1536×\(tall).") }
            // Rows and frame times of the classic atlas (192 × 208 cells): idle, jumping, waiting, running, review.
            for (act, row, ms) in [("idle", 0, [280, 110, 110, 140, 140, 320]), ("done", 4, [140, 140, 140, 140, 280]), ("wait", 6, [150, 150, 150, 150, 150, 260]),
                                   ("working", 7, [120, 120, 120, 120, 120, 220]), ("thinking", 8, [150, 150, 150, 150, 150, 280])] {
                guard let strip = sheet.cropping(to: CGRect(x: 0, y: row * 208, width: 192 * ms.count, height: 208)),
                      let out = CGImageDestinationCreateWithURL(stage.appendingPathComponent(act + ".png") as CFURL, "public.png" as CFString, 1, nil)
                else { throw Refusal("Failed to slice the sprite sheet.") }
                CGImageDestinationAddImage(out, strip, nil)
                guard CGImageDestinationFinalize(out) else { throw Refusal("Failed to slice the sprite sheet.") }
                states[act] = ["file": act + ".png", "columns": ms.count, "count": ms.count, "ms": ms]
            }
            manifest = ["name": pet["displayName"] as? String ?? src.lastPathComponent, "scale": 1.625]
        } else {
            let pngs = ((try? FileManager.default.contentsOfDirectory(atPath: src.path)) ?? []).filter { !$0.hasPrefix(".") && $0.lowercased().hasSuffix(".png") }
            guard pngs.count == 1 else { throw Refusal("The folder has no skin.json or pet.json and isn't a single PNG.") }
            _ = try Skin.clip(src, pngs[0], [:])
            try FileManager.default.copyItem(at: src.appendingPathComponent(pngs[0]), to: stage.appendingPathComponent("idle.png"))
            states["idle"] = ["file": "idle.png"]
            manifest = ["name": src.lastPathComponent]
        }
        manifest["format"] = "deepfall-skin/1"
        manifest["states"] = states
        try JSONSerialization.data(withJSONObject: manifest, options: [.prettyPrinted, .sortedKeys]).write(to: stage.appendingPathComponent("skin.json"))
        guard Skin(stage) != nil else { throw Refusal("No playable “idle” action was found.") }
    }
}
