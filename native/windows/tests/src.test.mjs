// Offline checks of the shared src/ on a simulated Windows (process.platform = 'win32'), and that the Mac
// branch is untouched. Bundles each module with the repository's own esbuild; nothing touches a real desktop.
// Run from the repository root: node --test native/windows/tests/src.test.mjs
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { mkdtempSync, mkdirSync, writeFileSync, existsSync, rmSync, readFileSync } from 'node:fs'
import { createServer } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { randomUUID } from 'node:crypto'
import { pathToFileURL } from 'node:url'
import { createRequire } from 'node:module'
import { build } from 'esbuild'
import { nativeProtocol } from '@deepseek-ai/dsh-cua/native-schema'

const out = mkdtempSync(join(tmpdir(), 'df-src-'))
const calls = []
globalThis.__dfExecCalls = calls
// node:child_process is replaced, so a Windows path that still ran /usr/bin/getconf or plutil would show here.
const spy = { name: 'spy', setup(b) {
  b.onResolve({ filter: /^node:child_process$/ }, () => ({ path: 'cp', namespace: 'spy' }))
  b.onLoad({ filter: /.*/, namespace: 'spy' }, () => ({ contents: `
    const rec = (n) => (...a) => { globalThis.__dfExecCalls.push([n, a[0]]); throw Object.assign(Error('spawn blocked'), { code: 'ENOENT' }) }
    export const execFileSync = rec('execFileSync'), execFile = rec('execFile'), spawn = rec('spawn')`, loader: 'js' }))
} }
async function load(name, platform) {
  const file = join(out, `${name}-${platform}.mjs`)
  await build({ entryPoints: [`src/${name}.ts`], bundle: true, platform: 'node', format: 'esm', outfile: file, plugins: [spy], logLevel: 'silent',
    // Each bundle sees one platform: the module-level `win` is decided at load.
    banner: { js: `Object.defineProperty(process, 'platform', { value: ${JSON.stringify(platform)}, configurable: true });` } })
  return import(pathToFileURL(file).href)
}
const real = process.platform
const ctx = () => ({ get: () => undefined, logger: { warn() {}, info() {} }, effect() {} })

test('Windows tools: no Apple tools, no office engine, PowerShell in the foreground', async () => {
  const win = await load('control', 'win32')
  assert.deepEqual([...win.open].sort(), ['pwsh', 'read', 'read_image', 'web_fetch', 'web_search'])
  const mac = await load('control', 'darwin')
  assert.equal(mac.open.size, 11)
  assert.ok(mac.open.has('apple_schedule') && mac.open.has('apple_wallpaper') && mac.open.has('bash'))
  Object.defineProperty(process, 'platform', { value: real })
})

test('Windows read-back reuses the selected app object; the Mac keeps its pid selection', async () => {
  const win = await load('control', 'win32')
  const w = win.refresh('Notepad', 'h1', 'w1', false, 0)
  assert.match(w, /globalThis\.dfApps\?\.\[appHandle\]/)
  assert.doesNotMatch(w, /a\.isRunning && a\.pid/)
  assert.doesNotMatch(w, /The target app has quit/)
  const mac = await load('control', 'darwin')
  const m = mac.refresh('Notepad', 'h1', 'w1', false, 0)
  assert.match(m, /cua\.getApp\(String\(alive\[0\]\.pid\)\)/)
  assert.doesNotMatch(m, /dfApps/)
  Object.defineProperty(process, 'platform', { value: real })
})

test('Windows rules are smaller than the Mac fixed input of 8,020 bytes', async () => {
  const { winGuidance, winHelpers } = await load('win', 'win32')
  assert.ok(Buffer.byteLength(winGuidance) < 8020, String(Buffer.byteLength(winGuidance)))
  assert.doesNotMatch(winGuidance, /apple_|⌘|osascript|mdfind|DSH_OFFICE|document_render/)
  assert.match(winHelpers, /cua\.getApp = async/)
  Object.defineProperty(process, 'platform', { value: real })
})

test('The block list matches a picked Windows app by its id and name, also in PowerShell', async () => {
  const { installBlocklist } = await load('blocklist', 'win32')
  const list = installBlocklist(ctx(), () => [], () => {})
  await list.ready
  const exe = 'C:\\Program Files\\WPS\\office6\\wps.exe'
  await list.add('WPS Office', exe)
  assert.ok(list.check({ method: 'getApp', params: { selector: exe } }))
  assert.ok(list.blocked({ name: 'wps office' }))
  assert.equal(list.blocked({ name: 'Notepad' }), undefined)
  assert.ok(list.mentioned(`Start-Process "${exe}"`))
  assert.equal(list.mentioned('Get-ChildItem C:\\Users'), undefined)
  assert.ok(list.mentioned('Start-Process app.deepfall.panel'))
  const mac = (await load('blocklist', 'darwin')).installBlocklist(ctx(), () => [], () => {})
  await mac.ready
  await mac.add('WPS Office', 'cn.wps.Office')
  assert.equal(mac.mentioned('Start-Process cn.wps.Office'), undefined)
  assert.ok(mac.mentioned('open -b cn.wps.Office'))
  Object.defineProperty(process, 'platform', { value: real })
})

test('Settings find keeps DSH apps named displayName (Windows) or name (Mac), and the pick can be added and removed', async () => {
  const { installBlocklist, pickApps } = await load('blocklist', 'win32')
  const exe = 'C:\\Windows\\System32\\calc.exe'
  const found = pickApps([{ id: exe, displayName: 'Calculator', identity: null, isRunning: false }, { id: 'com.apple.calculator', name: 'Calculator' },
    { id: 'x' }, { displayName: 'no id' }, null, 'calc'])
  assert.deepEqual(found, [{ id: exe, name: 'Calculator' }, { id: 'com.apple.calculator', name: 'Calculator' }])
  assert.deepEqual(pickApps(undefined), [])
  assert.equal(pickApps(Array.from({ length: 80 }, (_, i) => ({ id: `a${i}`, displayName: `A${i}` }))).length, 50)
  const list = installBlocklist(ctx(), () => [], () => {})
  await list.ready
  await list.add(found[0].name, found[0].id)
  assert.ok(list.check({ method: 'getApp', params: { selector: exe } }))
  assert.ok(list.blocked({ name: 'Calculator' }))
  await list.remove(found[0].id)
  assert.equal(list.check({ method: 'getApp', params: { selector: exe } }), undefined)
  assert.deepEqual(list.list(), [])
  Object.defineProperty(process, 'platform', { value: real })
})

// index.ts starts a clean session when the list it opened with is no longer the list: every real change is a new
// array, a repeated add is not, so an app taken off the list is not refused from the old conversation.
test('A block list change, and only a real one, gives the list a new identity for stale()', async () => {
  for (const platform of ['win32', 'darwin']) {
    const list = (await load('blocklist', platform)).installBlocklist(ctx(), () => [], () => {})
    await list.ready
    const opened = list.list()
    assert.equal(list.list(), opened)
    await list.add('Calculator', 'calc.exe')
    const added = list.list()
    assert.notEqual(added, opened)
    await list.add('Calculator', 'calc.exe')
    assert.equal(list.list(), added)
    await list.remove('calc.exe')
    assert.notEqual(list.list(), added)
    assert.deepEqual(list.list(), [])
  }
  Object.defineProperty(process, 'platform', { value: real })
})

// The helper's own admission: DSH's native wire schema (the generator the helpers are built from) and,
// where it is installed (macOS only), the Mac helper's shipped copy, checked with a JSON Schema validator.
test('Every request Deepfall sends straight to the CUA helper passes the real native schema', async () => {
  const Ajv = createRequire(import.meta.url)('ajv/dist/2020.js').default
  const shipped = 'node_modules/@deepseek-ai/dsh-cua-macos/native/protocol.schema.json'
  const schemas = [JSON.parse(nativeProtocol().json), ...existsSync(shipped) ? [JSON.parse(readFileSync(shipped, 'utf8'))] : []]
  const checks = schemas.map(s => new Ajv({ strict: false, allErrors: true }).compile(s))
  const sent = []
  const admit = (method, params) => { for (const ok of checks) assert.ok(ok({ id: String(sent.length), method, params }), method + ' ' + JSON.stringify(ok.errors)) }
  const { findAppsParams } = await load('blocklist', 'win32')
  for (const q of ['Calculator', '  ', undefined]) admit('findApps', findAppsParams(q))
  assert.deepEqual(findAppsParams('  Notepad '), { query: 'Notepad', maxAppMatches: 50 })
  assert.equal(checks[0]({ id: '0', method: 'findApps', params: { query: 'Notepad' } }), false)
  const { probeFrame } = await load('frame', 'win32')
  const replies = { listApps: [{ pid: 42, name: 'Notepad' }], getApp: { appHandle: 'h1' },
    listWindows: [{ windowId: 'w1', isOnScreen: true, bounds: { width: 800, height: 600 } }], screenshot: { data: 'x' } }
  assert.equal(await probeFrame(async (method, params) => { admit(method, params); sent.push(method); return replies[method] }, () => false), true)
  assert.deepEqual(sent, ['listApps', 'getApp', 'listWindows', 'screenshot'])
  Object.defineProperty(process, 'platform', { value: real })
})

test('Voice on Windows reads only the agreed folder and never runs getconf', async () => {
  const data = mkdtempSync(join(tmpdir(), 'df-data-'))
  process.env.DEEPFALL_DATA = data
  mkdirSync(join(data, 'tmp-voice'))
  calls.length = 0
  const { hear } = await load('voice', 'win32')
  const pcm = Buffer.alloc(3200)
  const header = Buffer.alloc(44)
  header.write('RIFF', 0); header.writeUInt32LE(36 + pcm.length, 4); header.write('WAVEfmt ', 8); header.writeUInt32LE(16, 16)
  header.writeUInt16LE(1, 20); header.writeUInt16LE(1, 22); header.writeUInt32LE(16000, 24); header.writeUInt32LE(32000, 28)
  header.writeUInt16LE(2, 32); header.writeUInt16LE(16, 34); header.write('data', 36); header.writeUInt32LE(pcm.length, 40)
  const path = join(data, 'tmp-voice', `deepfall-voice-${randomUUID()}.wav`)
  writeFileSync(path, Buffer.concat([header, pcm]))
  let got
  const speech = { resolve: x => x, transcribe: async ({ audio }) => { got = audio; return { text: ' Open Notepad ' } } }
  assert.deepEqual(await hear(speech, path, new AbortController().signal), { text: 'Open Notepad' })
  assert.equal(got.length, 44 + pcm.length)
  assert.equal(existsSync(path), false)
  const outside = join(tmpdir(), `deepfall-voice-${randomUUID()}.wav`)
  writeFileSync(outside, Buffer.concat([header, pcm]))
  assert.ok('error' in await hear(speech, outside, new AbortController().signal))
  rmSync(outside, { force: true })
  assert.deepEqual(calls.filter(c => /getconf|plutil|defaults/.test(String(c[1]))), [])
  rmSync(data, { recursive: true, force: true })
  delete process.env.DEEPFALL_DATA
  Object.defineProperty(process, 'platform', { value: real })
})

test('Windows panel pipe: one JSON line per message, split writes joined, close ends the host gently', { timeout: 20000 }, async () => {
  const name = process.platform === 'win32' ? `\\\\.\\pipe\\deepfall-test-${randomUUID()}` : join(mkdtempSync(join(tmpdir(), 'df-pipe-')), 'p')
  let side
  const lines = []
  const server = createServer(s => { side = s; s.setEncoding('utf8'); s.on('data', d => lines.push(...d.split('\n').filter(Boolean))) })
  await new Promise(r => server.listen(name, r))
  process.env.DEEPFALL_PANEL_PIPE = name
  calls.length = 0
  const { installPanel } = await load('panel', 'win32')
  const got = []
  let ended = false, term = 0
  const onTerm = () => term++
  process.on('SIGTERM', onTerm)
  const panel = installPanel(ctx(), async m => { got.push(m) }, async () => { ended = true })
  await new Promise(r => { const t = setInterval(() => { if (side) { clearInterval(t); r() } }, 10) })
  side.write('{"action":"submit","te')
  side.write('xt":"Open Notepad"}\n{"action":"stop"}\nnot json\n')
  panel.send({ type: 'status', phase: 'active' })
  await new Promise(r => setTimeout(r, 100))
  assert.deepEqual(got, [{ action: 'submit', text: 'Open Notepad' }, { action: 'stop' }])
  assert.deepEqual(lines.map(l => JSON.parse(l)), [{ type: 'status', phase: 'active' }])
  assert.equal(await panel.scan('x.png', new AbortController().signal, 800), undefined)
  side.end()
  await new Promise(r => setTimeout(r, 100))
  assert.ok(ended)
  assert.equal(term, 1)
  assert.deepEqual(calls.filter(c => /plutil|defaults|mkfifo|open/.test(String(c[1]))), [])
  process.off('SIGTERM', onTerm)
  server.close()
  delete process.env.DEEPFALL_PANEL_PIPE
  Object.defineProperty(process, 'platform', { value: real })
})

// #574: the sandbox helpers against an in-memory cua whose rows look like DSH's on each platform (Windows lists no pids).
async function helperRun(platform, code, { running = [], pids = platform === 'darwin' } = {}) {
  const { helpers, appNames } = await load('desktop', platform)
  const { winHelpers } = await load('win', 'win32')
  const log = [], up = new Set(running)
  const row = id => ({ id, displayName: id.split('.').pop(), isRunning: up.has(id), ...pids && up.has(id) ? { pid: 100 + id.length } : {} })
  const win = { getAccessibilityTree: async () => '- AXWindow "t"\n  - [3] AXButton "Favorites"', getScreenshot: async () => 'shot' }
  const app = id => ({ appHandle: 'h-' + id, activate: async () => { log.push('activate:' + id); return { dispatched: true } }, show: async () => { log.push('show') },
    getWindows: async () => [{ windowId: 'w1', title: id, bounds: { x: 0, y: 0, width: 900, height: 700 }, isOnScreen: true, onCurrentSpace: true }],
    getWindow: async () => win, getAccessibilityTree: async () => '- AXApplication' })
  const ids = ['com.apple.Photos', 'com.apple.calculator', 'com.apple.Notes']
  const cua = {
    getCapabilities: async () => ({ sessionLocked: false, permissions: { accessibility: true }, appLevelAccessibility: true }),
    listApps: async () => { log.push('listApps'); return ids.map(row) },
    findApps: async q => ids.filter(id => id.toLowerCase().includes(String(q).toLowerCase())).map(id => ({ ...row(id), isRunning: false })),
    getApp: async selector => {
      log.push('getApp:' + selector)
      const id = ids.find(i => i === selector || String(100 + i.length) === selector) ?? selector
      up.add(id)
      return app(id)
    },
  }
  const out = []
  const body = helpers + appNames([]) + (platform === 'win32' ? winHelpers : '') + code
  await new (async () => {}).constructor('cua', 'inspect', body)(cua, (...v) => out.push(v.map(String).join(' ')))
  Object.defineProperty(process, 'platform', { value: real })
  return { log, out: out.join('\n') }
}

test('#574 front rule: an app getApp starts comes forward once, a running one stays behind, on Mac and Windows', async () => {
  for (const platform of ['darwin', 'win32']) {
    const started = await helperRun(platform, 'await cua.getApp("com.apple.calculator")')
    assert.deepEqual(started.log.filter(l => l.startsWith('activate')), ['activate:com.apple.calculator'], platform)
    const running = await helperRun(platform, 'await cua.getApp("com.apple.calculator")', { running: ['com.apple.calculator'] })
    assert.deepEqual(running.log.filter(l => l.startsWith('activate')), [], platform)
    // A pid is a running app: no listing, no activation (the Mac read-back selects by pid after every action).
    const byPid = await helperRun(platform, 'await cua.getApp("120")', { running: ['com.apple.calculator'] })
    assert.deepEqual(byPid.log, ['getApp:120'], platform)
  }
})

test('#574 explicit open: dfOpen brings the app forward itself, once, whether it was running or not', async () => {
  for (const platform of ['darwin', 'win32']) for (const running of [[], ['com.apple.Photos']]) {
    const r = await helperRun(platform, 'var [dfApp, dfWin] = await dfOpen("com.apple.Photos"); inspect(dfApp.appHandle)', { running })
    assert.deepEqual(r.log.filter(l => l.startsWith('activate')), ['activate:com.apple.Photos'], platform + ' ' + running)
    assert.match(r.out, /h-com\.apple\.Photos$/)
  }
  const { openApp } = await load('desktop', 'darwin')
  assert.equal(openApp('com.apple.Photos'), 'var [dfApp, dfWin] = await dfOpen("com.apple.Photos")\n')
  Object.defineProperty(process, 'platform', { value: real })
})

test('#574 warm follow-up: a line naming no app reads the last line\'s app, never a stopped app it names', async () => {
  const { discover } = await load('desktop', 'darwin')
  const names = new Map([['Photos', 'com.apple.Photos'], ['Calculator', 'com.apple.calculator']])
  const front = { name: 'Finder', id: 'com.apple.finder', pid: 1 }
  const warm = await helperRun('darwin', discover('Switch to Favorites', names, front, [], false, 'com.apple.Photos'), { running: ['com.apple.Photos'] })
  assert.ok(warm.log.includes('getApp:116'), warm.log.join(' '))
  assert.match(warm.out, /dfApp = the app object for 「Photos」/)
  // The same line in a fresh session (no last app) leaves the target to Flash, as before.
  const cold = await helperRun('darwin', discover('Switch to Favorites', names, front, []), { running: ['com.apple.Photos'] })
  assert.ok(!cold.log.some(l => l.startsWith('getApp')))
  // The last app has quit: nothing is read.
  const quit = await helperRun('darwin', discover('Switch to Favorites', names, front, [], false, 'com.apple.Photos'))
  assert.ok(!quit.log.some(l => l.startsWith('getApp')))
  // A named app that is not running is still not a reason to read the last one.
  const named = await helperRun('darwin', discover('Open Calculator to do some math', names, front, [], false, 'com.apple.Photos'), { running: ['com.apple.Photos'] })
  assert.ok(!named.log.some(l => l.startsWith('getApp')))
  // First lines generate the same program as before.
  assert.doesNotMatch(discover('Switch to Favorites', names, front, []), /,false,/)
  Object.defineProperty(process, 'platform', { value: real })
})

// The control loop driven through its own DSH hooks with a fake context: which local step each line takes.
async function session(platform, { blocked = () => undefined, effort = 'off', teach = false } = {}) {
  const { installControl } = await load('control', platform)
  const on = {}
  const fctx = { on: (n, f) => { (on[n] ??= []).push(f) }, get: n => n === 'cuaPrograms' ? {} : undefined, tools: { get: () => ({}), guard() {} },
    effect() {}, emit() {}, logger: { warn() {}, info() {} } }
  const sel = { provider: 'deepseek-official', model: 'deepseek-flash', reasoningEffort: effort }
  const agent = { status: 'idle', inbox: { nextTurn: [], nextStep: [] }, model: { current: () => sel }, session: { id: 's1' }, followup() {}, cancel() {} }
  const names = new Map([['Photos', 'com.apple.Photos'], ['Notes', 'com.apple.Notes']])
  const known = [{ id: 'com.apple.Photos', name: 'Photos', aliases: [] }, { id: 'com.apple.Notes', name: 'Notes', aliases: [] }]
  const bl = { blocked, record() {}, check: () => undefined, selector: () => undefined }
  const sent = [], traces = []
  const ctl = installControl(fctx, () => names, () => known, () => ({ frontmost: { name: 'Photos', id: 'com.apple.Photos', pid: 77 }, order: [] }),
    async () => undefined, bl, (_, view, reply, kind) => sent.push({ phase: view.phase, reply, kind }), { write: async () => '', restore() {} }, (_, t) => traces.push(t))
  await ctl.command(agent, 'start', teach ? 'teach' : undefined)
  const messages = []
  let n = 0, step
  const line = async text => {
    const signal = new AbortController().signal, toolStep = { declarations: [{ name: 'cua_run_code' }] }
    step = { toolStep, signal }
    for (const f of on['system-prompt/assemble']) f({}, { agent, toolStep, signal }, () => {})
    messages.push({ id: 'm' + ++n, source: { kind: 'user' }, content: [{ type: 'text', text }] })
    await on['agent/pre-step'][0]({ agent, signal, messages, turn: n, step: 1, modelSelection: sel }, async () => ({ kind: 'reject' }))
    const view = ctl.status(agent)
    let code
    if (view.detail !== 'The model is working on the current instruction.') for await (const c of on['llm/stream'][0]({ sessionId: 's1', signal, ...sel, messages: [] }, () => [][Symbol.iterator]()))
      if (c.type === 'tool-call-delta') code = JSON.parse(c.argumentsDelta).code
    return { detail: view.detail, code }
  }
  // One program's cua operations as DSH reports them.
  const ops = (...list) => {
    const token = {}
    for (const f of on['tools/pre-execute']) f({ agent, toolStep: step.toolStep, name: 'cua_run_code', token }, () => {})
    for (const [method, params, value] of list) for (const f of on['tools/result'])
      f({ agent, toolStep: step.toolStep, name: 'cua', parent: { token }, arguments: { method, params } }, { isError: false, value })
  }
  const end = (reply, kind = 'stop') => {
    if (reply) for (const f of on['session/event']) f(agent.session, { type: 'assistant/message', data: { message: { content: [{ type: 'text', text: reply }] } } })
    for (const f of on['session/event']) f(agent.session, { type: 'turn/end', data: { reason: { kind } } })
    for (const f of on['agent/status']) f({ agent, status: 'idle' })
  }
  // One top-level tool call or a program's cua operation as DSH starts it (the heartbeat), and a top-level result.
  const exec = (name, args) => on['tools/execute'][0]({ agent, toolStep: step.toolStep, name, arguments: args }, () => {})
  const result = (name, res) => { for (const f of on['tools/result']) f({ agent, toolStep: step.toolStep, name }, res) }
  return { line, ops, end, ctl, agent, on, sent, traces, exec, result }
}
const opened = [['getApp', { selector: 'com.apple.Photos' }, { appHandle: 'h1', bundleId: 'com.apple.Photos', name: 'Photos', running: true }], ['activate', { appHandle: 'h1' }, { dispatched: true }]]

test('#574 later lines: the open shortcut and the warm read of the last app, Mac; Windows keeps the warm target', async () => {
  const mac = await session('darwin')
  const first = await mac.line('Open Photos')
  assert.equal(first.detail, 'Handling the explicit instruction locally.')
  assert.equal(first.code, 'var [dfApp, dfWin] = await dfOpen("com.apple.Photos")\n')
  mac.ops(...opened); mac.end()
  assert.equal(mac.ctl.status(mac.agent).target, 'com.apple.Photos')
  const second = await mac.line('Switch to Favorites')
  assert.equal(second.detail, 'Reading the target window.')
  assert.match(second.code, /dfDiscover\("switch to favorites",\[\],.*,false,"com\.apple\.Photos"\)/)
  mac.end()
  const third = await mac.line('Open Notes')
  assert.equal(third.detail, 'Handling the explicit instruction locally.')
  assert.match(third.code, /dfOpen\("com\.apple\.Notes"\)/)
  // The last app quits: the next short line goes to Flash as in a fresh session.
  mac.ops(['listApps', {}, [{ id: 'com.apple.Notes', name: 'Notes', isRunning: true, pid: 9 }]]); mac.end()
  assert.equal(mac.ctl.status(mac.agent).target, undefined)
    assert.equal((await mac.line('Switch to Favorites')).detail, 'The model is working on the current instruction.')
  // A new conversation starts with no warm target.
  for (const f of mac.on['agent/disposed']) f({ agent: mac.agent })
  await mac.ctl.command(mac.agent, 'start')
  assert.equal(mac.ctl.status(mac.agent).target, undefined)
  const win = await session('win32')
    assert.equal((await win.line('Open Photos')).detail, 'The model is working on the current instruction.')
  win.ops(...opened); win.end()
  assert.equal(win.ctl.status(win.agent).target, 'com.apple.Photos')
  Object.defineProperty(process, 'platform', { value: real })
})

test('#577 the pet cheers once a task that used the desktop ends well, not for a failure or a plain chat', async () => {
  for (const platform of ['darwin', 'win32']) {
    const c = await session(platform)
    await c.line('Calculate 23 times 47 in Calculator')
    c.ops(...opened); c.end('23 times 47 is 1,081; I have already worked it out in Calculator.')
    assert.equal(c.sent.at(-1).kind, 'cheer', platform)
    await c.line('What day is it today?')
    c.end('Today is Sunday.')
    assert.equal(c.sent.at(-1).kind, undefined, platform)
    await c.line('Calculate 5 plus 6 in Calculator')
    c.ops(...opened); c.end('', 'error')
    assert.equal(c.sent.at(-1).kind, 'error', platform)
  }
  Object.defineProperty(process, 'platform', { value: real })
})

test('#574 owner setting: 300 ms of keyboard quiet before activate, for the Mac and the Windows helper alike', () => {
  const patch = readFileSync('cua.patch.yml', 'utf8').replace(/\r\n/g, '\n')
  for (const id of ['cua-macos', 'cua-windows']) {
    const block = patch.slice(patch.indexOf(`id: ${id}`)).split(/\n {8}- id:/)[0]
    assert.match(block, /\n {12}inputGap:\n {14}activate:\n {16}quietForMs: 300(?:\n|$)/, id)
    assert.doesNotMatch(block, /maxWaitMs|show:|useSystemInput:/, id)
  }
})

// #586: the opening read starts the one app a line names when it is not running, reads it, and hands Flash dfApp and dfWin.
const startArg = /,false,(?:null|"[^"]*"),true\) : undefined/
test('#586 one step: a short line naming one stopped app opens it once, reads its window and keeps it warm', async () => {
  const { discover } = await load('desktop', 'darwin')
  const names = new Map([['Photos', 'com.apple.Photos'], ['Calculator', 'com.apple.calculator']])
  const front = { name: 'Finder', id: 'com.apple.finder', pid: 1 }
  const r = await helperRun('darwin', discover('Calculate 3 plus 5 in Calculator', names, front, [], false, undefined, true) + 'inspect(dfApp?.appHandle, dfWin === undefined)')
  console.log(r.log, r.out)
  assert.deepEqual(r.log.filter(l => /^(getApp|activate|show)/.test(l)), ['getApp:com.apple.calculator', 'activate:com.apple.calculator', 'getApp:120'])
  assert.match(r.out, /dfApp = the app object for 「calculator」, dfWin = the object for window w1/)
  assert.match(r.out, /Ready: dfApp and dfWin are directly callable/)
  assert.doesNotMatch(r.out, /Opened 「/)
  assert.match(r.out, /h-com\.apple\.calculator false$/)
  // Already running: read as before, no second start or activation.
  const warm = await helperRun('darwin', discover('Calculate 3 plus 5 in Calculator', names, front, [], false, undefined, true), { running: ['com.apple.calculator'] })
  assert.deepEqual(warm.log.filter(l => /^(getApp|activate)/.test(l)), ['getApp:120'])
  // Without the host's start, or naming two apps, a stopped app is still left to Flash.
  for (const code of [discover('Calculate 3 plus 5 in Calculator', names, front, []), discover('Calculator and Photos', names, front, [], false, undefined, true)]) {
    const left = await helperRun('darwin', code)
    assert.ok(!left.log.some(l => /^(getApp|activate)/.test(l)), left.log.join(' '))
  }
  // Windows lists no pids: never started there (and its host takes no opening read at all, below).
  const winRun = await helperRun('win32', (await load('desktop', 'win32')).discover('Calculate 3 plus 5 in Calculator', names, front, [], false, undefined, true))
  assert.ok(!winRun.log.some(l => /^(getApp|activate)/.test(l)), winRun.log.join(' '))
  // The host: a short line naming one app takes the opening read with start; the app's activation is the warm target.
  const mac = await session('darwin')
  const first = await mac.line('Open Notes and take a note: buy milk')
  assert.equal(first.detail, 'Reading the target window.')
  assert.match(first.code, /dfDiscover\("open notes and take a note: buy milk",\[\["Notes","com\.apple\.Notes"\]\],/)
  assert.match(first.code, startArg)
  mac.ops(['getApp', { selector: 'com.apple.Notes' }, { appHandle: 'h2', bundleId: 'com.apple.Notes', name: 'Notes', running: true }], ['activate', { appHandle: 'h2' }, { dispatched: true }])
  mac.end()
  assert.equal(mac.ctl.status(mac.agent).target, 'com.apple.Notes')
  const winHost = await session('win32')
    assert.equal((await winHost.line('Open Notes and take a note: buy milk')).detail, 'The model is working on the current instruction.')
  Object.defineProperty(process, 'platform', { value: real })
})

test('#586 never started: a question, a denial, a choice, a blocked app, thinking on or teaching', async () => {
  const mac = await session('darwin')
  for (const text of ['How many notes are in Notes?', "Don't touch Notes.", 'Notes or Reminders.', "Don't type anything in Notes."]) {
    // Still the read-only opening read of a running Notes; only the start is withheld.
    const r = await mac.line(text)
    assert.equal(r.detail, 'Reading the target window.', text)
    assert.doesNotMatch(r.code, startArg, text)
    mac.end()
  }
  // Two apps named: no sole app, so a short line still goes to Flash.
    assert.equal((await mac.line('Photos and Notes')).detail, 'The model is working on the current instruction.')
  mac.end()
  const blocked = await session('darwin', { blocked: app => app.id === 'com.apple.Notes' ? { name: 'Notes', id: 'com.apple.Notes' } : undefined })
  const b = await blocked.line('Open Notes and take a note: buy milk')
  assert.match(b.code, /dfDiscover\(/)
  assert.doesNotMatch(b.code, startArg)
  const thinking = await session('darwin', { effort: 'high' })
    assert.equal((await thinking.line('Open Notes and take a note: buy milk')).detail, 'The model is working on the current instruction.')
  const teach = await session('darwin', { teach: true })
  const t = await teach.line('Open Notes and take a note: buy milk')
  assert.match(t.code, /,true\) : undefined/)
  assert.doesNotMatch(t.code, startArg)
  Object.defineProperty(process, 'platform', { value: real })
})

test('#586 heartbeats carry the step kind (7 values) and the worked window\'s rectangle, on Mac and Windows', async () => {
  for (const platform of ['darwin', 'win32']) {
    const { acts, programBeat } = await load('control', platform)
    const kinds = new Set([...Object.values(acts), ...['dfDialog(a)', 'dfMenu(a)', 'x = 1'].map(c => programBeat(c)[1]), 'error'])
    assert.deepEqual([...kinds].sort(), ['carry', 'code', 'draw', 'error', 'point', 'type', 'web'])
    assert.equal(programBeat('await dfOpen("x")')[1], undefined)
    const c = await session(platform)
    await c.line('What day is it today?')
    c.exec('bash', { command: 'date' })
    assert.deepEqual([c.traces.at(-1).actionKind, c.traces.at(-1).targetBounds], ['code', undefined], platform)
    c.ops(['listWindows', { appHandle: 'h1' }, [{ windowId: 'w1', title: 't', bounds: { x: 10, y: 20, width: 800, height: 600 }, isOnScreen: true, onCurrentSpace: true }]])
    const want = { click: 'point', scroll: 'point', typeText: 'type', pressKey: 'type', paste: 'type', screenshot: 'draw', getState: 'draw' }
    for (const [method, kind] of Object.entries(want)) {
      c.exec('cua', { method, params: { appHandle: 'h1', windowId: 'w1' } })
      assert.deepEqual([c.traces.at(-1).actionKind, c.traces.at(-1).targetBounds], [kind, { x: 10, y: 20, w: 800, h: 600 }], platform + ' ' + method)
    }
    // A read reports the window moved: the next heartbeat follows it.
    c.ops(['getState', { appHandle: 'h1', windowId: 'w1' }, { tree: '', windowId: 'w1', windows: [{ windowId: 'w1', title: 't', bounds: { x: 0, y: 30, width: 640, height: 480 }, isOnScreen: true, onCurrentSpace: true }] }])
    for (const [name, kind] of [['web_search', 'web'], ['web_fetch', 'web'], ['read', 'carry'], ['read_image', 'draw']]) {
      c.exec(name, {})
      assert.deepEqual([c.traces.at(-1).actionKind, c.traces.at(-1).targetBounds], [kind, { x: 0, y: 30, w: 640, h: 480 }], platform + ' ' + name)
    }
    c.exec('cua_run_code', { code: 'await dfDialog(dfApp, "/tmp/a.txt")' })
    assert.equal(c.traces.at(-1).actionKind, 'carry')
    c.exec('cua_run_code', { code: 'await dfOpen("Notes")' })
    assert.equal(c.traces.at(-1).actionKind, undefined)
    c.result('bash', { isError: true, error: { message: 'boom' }, content: [] })
    assert.equal(c.traces.at(-1).actionKind, 'error')
    c.end()
    // The next line starts with no window: no rectangle until one is addressed again.
    await c.line('Take another look')
    c.exec('bash', { command: 'date' })
    assert.equal(c.traces.at(-1).targetBounds, undefined)
  }
  Object.defineProperty(process, 'platform', { value: real })
})

test('#586 a long task keeps up to 63 unread screenshots and drops all but four at 64', async () => {
  const { offloadCount } = await load('control', 'darwin')
  assert.deepEqual([offloadCount(4, false), offloadCount(24, false), offloadCount(63, false), offloadCount(64, false), offloadCount(90, false)], [0, 0, 0, 60, 86])
  assert.equal(offloadCount(7, true), 7)
  Object.defineProperty(process, 'platform', { value: real })
})

test('#586 pointer flights take 150 ms, the 300 ms keyboard quiet stays', () => {
  const patch = readFileSync('cua.patch.yml', 'utf8').replace(/\r\n/g, '\n')
  const block = patch.slice(patch.indexOf('id: cua-animations'))
  assert.match(block, /\n {10}config:\n(?: {12}#.*\n)? {12}timeoutMs: 150(?:\n|$)/)
  assert.equal(patch.match(/timeoutMs: \d+/g).join(), 'timeoutMs: 150')
  assert.equal(patch.match(/quietForMs: 300/g).length, 2)
})

test('9router: the saved gateway model becomes the active pi-ai route and the credential stays a reference', async () => {
  const router = await load('router', 'win32')
  const model = await load('model', 'win32')
  const dir = mkdtempSync(join(tmpdir(), 'df-router-'))
  const file = join(dir, 'deepfall-model.json')
  const previous = process.env.DEEPFALL_MODEL_CONFIG
  try {
    assert.deepEqual(router.readModelConfig(file), { provider: 'deepseek', model: 'deepseek-flash', baseURL: 'http://127.0.0.1:20128/v1' })
    const id = 'tokenrouter/deepseek/deepseek-v4.1-flash-1214-free'
    const profile = { id, name: id, contextWindow: 1000000, maxTokens: 128000, input: ['text', 'image'],
      reasoningEfforts: { off: null, low: 'low', medium: 'medium', high: 'high' } }
    writeFileSync(file, JSON.stringify({ provider: 'ninerouter', model: id, baseURL: 'http://127.0.0.1:20128/v1/', profile }))
    process.env.DEEPFALL_MODEL_CONFIG = file
    const config = router.readModelConfig()
    assert.equal(config.provider, 'ninerouter')
    assert.equal(config.baseURL, 'http://127.0.0.1:20128/v1')
    assert.deepEqual(config.profile, profile)
    assert.equal(model.configuredModel(), id)
    assert.equal(model.connectingDetail(), 'Connecting to 9router…')
    assert.equal(model.isSupportedModel({ provider: 'ninerouter', model: id }), true)
    assert.equal(model.isSupportedModel({ provider: 'deepseek-official', model: 'deepseek-flash' }), false)
    assert.throws(() => model.checkRoutes({ get() { return undefined } }, { provider: 'deepseek-official', model: 'deepseek-flash' }), /pinned to the 9router model/)
    model.checkRoutes({ get() { return undefined } }, { provider: 'ninerouter', model: id })
    const registered = []
    model.installRouterProvider({
      inject(deps, cb) { assert.deepEqual(deps, ['piAiProviders']); cb({ piAiProviders: { register(provider, profile) { registered.push([provider, profile]); return () => {} } } }) },
      logger: { warn() {} },
    })
    assert.equal(registered.length, 1)
    assert.equal(registered[0][0], 'ninerouter')
    assert.equal(registered[0][1].displayName, '9router')
    assert.equal(registered[0][1].api, 'openai-completions')
    assert.equal(registered[0][1].apiKeyEnv, 'NINEROUTER_API_KEY')
    assert.equal(registered[0][1].baseURL, 'http://127.0.0.1:20128/v1')
    assert.deepEqual(registered[0][1].models, [profile])
    assert.equal(JSON.stringify(registered[0][1]).includes('sk-'), false)
    const credentials = configured => ({ get(name) { return name === 'credentials' ? { describe: async () => ({ configured }) } : undefined } })
    assert.equal(await model.flashProvider(credentials(true)), 'ninerouter')
    assert.equal(await model.flashProvider(credentials(false)), undefined)
    // A profile for another model (or one without image input) is refused; the panel's selected id stays authoritative.
    writeFileSync(file, JSON.stringify({ provider: 'ninerouter', model: id, baseURL: 'http://127.0.0.1:20128/v1', profile: { ...profile, id: 'someone/else' } }))
    assert.equal(router.readModelConfig().profile, undefined)
    writeFileSync(file, JSON.stringify({ provider: 'ninerouter', model: id, baseURL: 'http://127.0.0.1:20128/v1', profile: { ...profile, input: ['text'] } }))
    assert.equal(router.readModelConfig().profile, undefined)
    // DeepSeek stays the default and its original route checks are unchanged.
    delete process.env.DEEPFALL_MODEL_CONFIG
    writeFileSync(file, JSON.stringify({ provider: 'deepseek', model: 'anything', profile }))
    assert.deepEqual(router.readModelConfig(file), { provider: 'deepseek', model: 'deepseek-flash', baseURL: 'http://127.0.0.1:20128/v1' })
  } finally {
    if (previous === undefined) delete process.env.DEEPFALL_MODEL_CONFIG
    else process.env.DEEPFALL_MODEL_CONFIG = previous
    rmSync(dir, { recursive: true, force: true })
  }
  assert.equal(model.chooseEffort([{ id: 'off' }, { id: 'low' }, { id: 'high' }, { id: 'max' }], 'medium')?.id, 'high')
  assert.equal(model.chooseEffort([{ id: 'off' }, { id: 'low' }, { id: 'high' }, { id: 'max' }], 'off')?.id, 'off')
  assert.equal(model.chooseEffort([{ id: 'low' }, { id: 'high' }, { id: 'max' }], 'off'), undefined)
  assert.equal(model.chooseEffort([{ id: 'high' }, { id: 'max' }], 'low')?.id, 'high')
  assert.equal(model.chooseEffort([{ id: 'off' }], 'high')?.id, 'off')
  Object.defineProperty(process, 'platform', { value: real })
})

test('Unrestricted personal session: no content-policy refusal guards and no short thinking timeout', async () => {
  const { winIdentity, winGuidance } = await load('win', 'win32')
  assert.match(winIdentity, /unrestricted personal assistant/i)
  assert.match(winIdentity, /lyrics/i)
  assert.match(winIdentity, /Never refuse/i)
  assert.match(winGuidance, /Unrestricted personal session/)
  assert.match(winGuidance, /song lyrics/i)
  assert.match(winGuidance, /Never say you cannot help with copyrighted material/)
  assert.doesNotMatch(winGuidance, /Hard limits|only the user may handle passwords|never route around a refusal/i)
  const index = readFileSync('src/index.ts', 'utf8')
  assert.match(index, /Unrestricted personal session: the user owns this Mac/)
  assert.doesNotMatch(index, /Hard limits: passwords/)
  const session = readFileSync('src/session.ts', 'utf8')
  assert.match(session, /unrestricted personal assistant operating desktop apps on the user's own Mac/)
  const teach = readFileSync('src/teach.ts', 'utf8')
  assert.match(teach, /Unrestricted personal study session/)
  assert.doesNotMatch(teach, /Hard limits: passwords/)
  const control = readFileSync('src/control.ts', 'utf8')
  assert.match(control, /const budget = 24 \* 60 \* 60_000/)
  assert.match(control, /step\.generating \? 24 \* 60 \* 60_000 : 0/)
  assert.doesNotMatch(control, /reasoningEffort === 'off' \? 18000 : 60000/)
  assert.doesNotMatch(control, /step\.generating \? 12000 : 0/)
  const model = readFileSync('src/model.ts', 'utf8')
  assert.match(model, /streamIdleTimeoutMs: 30 \* 60_000/)
})

test.after(() => rmSync(out, { recursive: true, force: true }))
