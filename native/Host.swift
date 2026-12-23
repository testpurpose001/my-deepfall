import Darwin
import Foundation

// `Deepfall --host <bin/deepfall> run`: the login item's program. Before any
// NSApplication exists it spawns the plugin's own `run`, whose node then has
// this signed app as its responsible process, so the system asks for Desktop,
// Downloads and Documents as Deepfall with Info.plist's reasons, not as node.
// It forwards a stop, waits, and leaves with the host: no keep-alive, no
// window, no Dock icon, and no Launch Services check-in that could pass for
// the panel.
enum Host {
    // Global: dispatchMain() never returns, so locals may be released early and drop the signals.
    static var sources = [DispatchSourceProtocol]()
    static var child: pid_t = 0

    static func run(_ argv: [String]) -> Never {
        guard !argv.isEmpty else { fputs("Usage: Deepfall --host <deepfall script> run\n", stderr); exit(64) }
        var attr: posix_spawnattr_t? = nil
        posix_spawnattr_init(&attr)
        // TERM and INT are ignored here only for the dispatch sources: the host gets
        // them back at their defaults. HUP stays as inherited, so `nohup` still holds.
        var reset = sigset_t(), mask = sigset_t()
        sigemptyset(&reset); sigemptyset(&mask)
        for sig in [SIGTERM, SIGINT, SIGPIPE] { sigaddset(&reset, sig) }
        posix_spawnattr_setsigdefault(&attr, &reset)
        posix_spawnattr_setsigmask(&attr, &mask)
        posix_spawnattr_setflags(&attr, Int16(POSIX_SPAWN_SETSIGDEF | POSIX_SPAWN_SETSIGMASK))
        for sig in [SIGTERM, SIGINT] {
            signal(sig, SIG_IGN)
            let s = DispatchSource.makeSignalSource(signal: sig, queue: .main)
            s.setEventHandler { stop() }
            s.resume()
            sources.append(s)
        }
        // The whole environment as given: the login item's paths and keychain item name.
        let args = ["/bin/sh"] + argv
        let cArgs = args.map { strdup($0) } + [nil]
        let rc = posix_spawn(&child, "/bin/sh", nil, &attr, cArgs, environ)
        cArgs.forEach { free($0) }
        posix_spawnattr_destroy(&attr)
        guard rc == 0 else { fputs("Deepfall background failed to start: \(String(cString: strerror(rc)))\n", stderr); exit(70) }
        let exited = DispatchSource.makeProcessSource(identifier: child, eventMask: .exit, queue: .main)
        exited.setEventHandler { reap() }
        exited.resume()
        sources.append(exited)
        reap()
        dispatchMain()
    }

    // Leaves with the host's own exit code once it is gone; WNOHANG also covers an exit before the source.
    static func reap() {
        var status: Int32 = 0
        guard waitpid(child, &status, WNOHANG) == child else { return }
        exit((status & 0x7f) == 0 ? (status >> 8) & 0xff : 128 + (status & 0x7f))
    }

    // The first stop passes on and allows five seconds; a second, or the deadline, kills.
    static var stopping = false
    static func stop() {
        if stopping { kill(child, SIGKILL); return }
        stopping = true
        kill(child, SIGTERM)
        DispatchQueue.main.asyncAfter(deadline: .now() + 5) { kill(child, SIGKILL) }
    }
}
