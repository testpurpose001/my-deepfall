import { type ChildProcess, execFile, execFileSync, spawn } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { closeSync, constants, createReadStream, mkdtempSync, openSync, readdirSync, rmSync } from 'node:fs'
import { Socket, connect } from 'node:net'
import { homedir, tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { promisify } from 'node:util'
import { createInterface } from 'node:readline'
import type { Readable, Writable } from 'node:stream'
import { fileURLToPath } from 'node:url'
import type { Context } from '@deepseek-ai/cordis'
import type { Known } from './blocklist.ts'
import { expLog } from './exp-log.ts'
import { win } from './win.ts'

// The plugin's own panel has no .app suffix, so Spotlight and Launchpad never
// list it beside the installed Deepfall.app.
const own = fileURLToPath(new URL('./panel-bundle', import.meta.url))
export const executable = join(own, 'Contents/MacOS/Deepfall')
const build = (app: string) => {
  try { return execFileSync('/usr/bin/plutil', ['-extract', 'CFBundleVersion', 'raw', '-o', '-', join(app, 'Contents/Info.plist')], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim() }
  catch { return undefined }
}
export const ownBuild = win ? 0 : Number(build(own)) || 0
const failedBuild = () => {
  try { return Number(execFileSync('/usr/bin/defaults', ['read', 'app.deepfall.panel', 'upgrade.failed'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] })) }
  catch { return 0 }
}
// The dmg's app carries the checked plugin package it upgrades from, as Deepfall.app checks too.
const packed = (app: string) => {
  try { const files = readdirSync(join(app, 'Contents/Resources')); return files.includes('SHA256SUMS') && files.some(f => /^dsh-flash-control-.*\.tgz$/.test(f)) }
  catch { return false }
}
// DEEPFALL_PANEL_APP first; then the installed Deepfall.app of this very build,
// so users run the one app that holds the microphone grant and an isolated
// newer plugin never starts an older installed app; else the plugin's own copy.
// A newer installed app carrying its package upgrades this plugin: undefined
// hands over to it, unless that build failed to upgrade before. Only the host
// of the login item's profile hands over, the one profile that app upgrades.
const loginHome = () => {
  try { return execFileSync('/usr/bin/plutil', ['-extract', 'EnvironmentVariables.DEEPFALL_HOME', 'raw', '-o', '-', join(homedir(), 'Library/LaunchAgents/app.deepfall.host.plist')], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim() }
  catch { return join(homedir(), 'Library/Application Support/Deepfall/home') }
}
function panelApp() {
  if (process.env.DEEPFALL_PANEL_APP) return process.env.DEEPFALL_PANEL_APP
  const apps = ['/Applications/Deepfall.app', join(homedir(), 'Applications/Deepfall.app')]
  const newer = ownBuild ? apps.find(app => Number(build(app)) > ownBuild && packed(app)) : undefined
  if (newer && Number(build(newer)) !== failedBuild() && !!process.env.DSH_HOME && resolve(process.env.DSH_HOME) === resolve(loginHome())) {
    spawn('/usr/bin/open', ['-a', newer], { stdio: 'ignore', detached: true }).unref()
    return
  }
  return apps.find(app => ownBuild && Number(build(app)) === ownBuild) ?? own
}
type Message = { action: string, id?: string, text?: string }
export type Front = { name: string, id: string, pid: number }
// The user's foreground app and front-to-back windows, excluding Deepfall and
// the apps hosting it. A hint for the first observation, never a grant.
export type Desk = { frontmost?: Front, order: Front[] }

// A private pipe belongs to exactly one local helper. No listening socket,
// web token, model credentials or desktop handles go to the floating panel.
export function installPanel(ctx: Context, receive: (message: Message) => Promise<void>, ended: () => Promise<void>) {
  let names = new Map<string,string>()
  let apps: Known[] = []
  let desk: Desk = { order: [] }
  const scans = new Map<string, (text?: string) => void>()
  // Releases the running panel's pipes, also when the host stops before the panel's close arrives.
  let release: (() => void) | undefined
  function start() {
    if (process.platform !== 'darwin' && !win) throw Error('The floating panel is only available on Mac.')
    const bundle = win ? own : panelApp()
    if (!bundle) {
      ctx.logger.info('A newer Deepfall.app is installed; handing over to it to upgrade the host.')
      process.kill(process.pid, 'SIGTERM')
      return
    }
    let dir: string | undefined, pipes: string[] = []
    let app: ChildProcess & { stdin: Writable, stdout: Readable }
    if (win) {
      // Windows: the panel is this host's parent and owns one private named pipe, named in
      // DEEPFALL_PANEL_PIPE (\\.\pipe\deepfall-<random>); the same JSON lines both ways, no port.
      const socket = connect(process.env.DEEPFALL_PANEL_PIPE!)
      app = Object.assign(socket, { stdin: socket, stdout: socket }) as unknown as typeof app
    } else if (bundle.endsWith('.app')) {
      // Launch Services starts Deepfall.app as its own responsible process, so the
      // microphone grant is Deepfall's, never node's or a terminal's. Two named
      // pipes in a private 0700 folder carry the JSON lines.
      dir = mkdtempSync(join(tmpdir(), 'deepfall-panel-')); pipes = [join(dir, 'in'), join(dir, 'out')]
      execFileSync('/usr/bin/mkfifo', ['-m', '600', ...pipes])
      const stdin = new Socket({ fd: openSync(pipes[0], constants.O_RDWR), readable: false, writable: true })
      // On macOS a large panel write can fill the FIFO before a socket read
      // event fires. Keep a file read pending so the writer can finish the line.
      const stdout = createReadStream(pipes[1])
      // Its own session: closing the terminal that started the host never hangs it up.
      app = Object.assign(spawn('/usr/bin/open', ['-n', '-W', '-a', bundle, '--stdin', pipes[0], '--stdout', pipes[1], '--args', '--deepfall-panel'],
        { stdio: 'ignore', detached: true }), { stdin, stdout })
    } else {
      // A folder without the suffix is no app to Launch Services: run its executable on a socket pair.
      const direct = spawn(join(bundle, 'Contents/MacOS/Deepfall'), [], { stdio: ['pipe', 'pipe', 'ignore'], detached: true })
      app = Object.assign(direct, { stdin: direct.stdin!, stdout: direct.stdout! })
    }
    const { stdin, stdout } = app
    child = app
    app.once('error', e => ctx.logger.warn('Deepfall panel failed to start: %s', e.message))
    const lines = createInterface({ input: stdout, crlfDelay: Infinity })
    lines.once('error', () => ctx.logger.warn('Deepfall panel communication was interrupted.'))
    lines.on('line', line => {
      if (child !== app) return
      let msg: Message
      try { msg = JSON.parse(line) } catch { return }
      if (typeof msg?.action !== 'string') return
      if (/^(?:scan|clip|schedule|wallpaper)(?:Result|Error)$/.test(msg.action)) {
        if (msg.id) scans.get(msg.id)?.(msg.action === 'scanError' ? undefined : msg.text ?? '')
        return
      }
      if (msg.action === 'names' && msg.text) {
        names = new Map(Object.entries<string>(JSON.parse(msg.text)))
        return
      }
      if (msg.action === 'context' && msg.text) {
        const value = JSON.parse(msg.text) as { frontmost?: Front | null, order?: Front[] }
        desk = { frontmost: value.frontmost ?? undefined, order: Array.isArray(value.order) ? value.order : [] }
        return
      }
      if (msg.action === 'apps' && msg.text) {
        const list: unknown = JSON.parse(msg.text)
        if (Array.isArray(list)) apps = list.filter((a): a is Known => typeof a?.id === 'string' && typeof a?.name === 'string' && Array.isArray(a?.aliases))
        return
      }
      void receive(msg).catch(error => {
        if (child === app) send({ type: 'error', text: error instanceof Error ? error.message : 'The operation did not complete.' })
      })
    })
    const clean = () => {
      lines.close()
      stdin.destroy()
      // Unblock a pending FIFO open if Launch Services failed before a writer attached.
      if (dir && 'pending' in stdout && stdout.pending) {
        try { closeSync(openSync(pipes[1], constants.O_RDWR)) } catch {}
      }
      stdout.destroy()
      if (dir) rmSync(dir, { recursive: true, force: true })
      dir = undefined
    }
    if (dir) release = clean
    app.once('close', () => {
      clean()
      for (const done of scans.values()) done()
      if (app !== child) return
      child = undefined
      void ended().catch(() => ctx.logger.warn('Could not confirm a clean stop after the floating panel closed.'))
      // The panel is this headless host's only surface: without it, exit cleanly.
      // Windows has no signals: emit DSH's own SIGTERM shutdown instead of terminating at once.
      if (win) process.emit('SIGTERM')
      else process.kill(process.pid, 'SIGTERM')
    })
    return app
  }
  let child: ReturnType<typeof start> | undefined
  function send(message: object) {
    if (child?.stdin.writable) child.stdin.write(JSON.stringify(message) + '\n')
  }
  // Scan a screenshot in the resident helper, whose text models are already
  // warm; without it, the same scan in a one-off process. A timeout or stop
  // resolves undefined at once and drops any late answer.
  async function scan(path: string, signal: AbortSignal, timeoutMs: number): Promise<string | undefined> {
    // Windows has no local text scan: the screenshot stands alone.
    if (signal.aborted || win) return
    if (!child?.stdin.writable) {
      expLog('scan-fallback')
      try { return (await promisify(execFile)(executable, ['scan', path], { timeout: timeoutMs, signal, maxBuffer: 1 << 16 })).stdout }
      catch { return }
    }
    return ask({ type: 'scan', path }, timeoutMs, signal)
  }
  // One numbered request to the helper; a timeout or stop resolves undefined at once.
  function ask(message: object, timeoutMs: number, signal?: AbortSignal): Promise<string | undefined> {
    const id = randomUUID()
    return new Promise(resolve => {
      const done = (text?: string) => {
        clearTimeout(timer)
        signal?.removeEventListener('abort', abort)
        scans.delete(id)
        resolve(text)
      }
      const abort = () => done()
      const timer = setTimeout(abort, timeoutMs)
      signal?.addEventListener('abort', abort, { once: true })
      scans.set(id, done)
      send({ ...message, id })
    })
  }
  // Clipboard delivery: '' once written, the helper's reason, or undefined when it never answered.
  const clip = (as: string, path: string) => child?.stdin.writable ? ask({ type: 'clip', as, path }, 4000) : Promise.resolve('The floating panel is not running; the clipboard is unavailable.')
  const clipRestore = () => send({ type: 'clipRestore' })
  // A reminder or calendar event written by the signed app, which holds the EventKit grant; JSON text, or undefined.
  const schedule = (item: object, signal: AbortSignal) => child?.stdin.writable ? ask({ type: 'schedule', ...item }, 60000, signal) : Promise.resolve(undefined)
  // The desktop picture, set by the panel app outside the command-line sandbox; JSON text, or undefined.
  const wallpaper = (path: string, signal: AbortSignal) => child?.stdin.writable ? ask({ type: 'wallpaper', path }, 15000, signal) : Promise.resolve(undefined)
  if (process.platform === 'darwin' || (win && process.env.DEEPFALL_PANEL_PIPE)) start()
  ctx.effect(() => () => {
    const app = child
    send({ type: 'quit' })
    child = undefined
    app?.stdin.end()
    release?.()
  }, 'deepfall: stop floating panel')
  return { send, names: (): ReadonlyMap<string, string> => names, apps: (): readonly Known[] => apps, context: (): Desk => desk, scan, clip, clipRestore, schedule, wallpaper }
}
