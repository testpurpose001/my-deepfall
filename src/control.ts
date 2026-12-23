import type { Context } from '@deepseek-ai/cordis'
import type { Agent } from '@deepseek-ai/dsh-agent'
import { createHash, randomUUID } from 'node:crypto'
import { statSync } from 'node:fs'
import { homedir } from 'node:os'
import { setTimeout as wait } from 'node:timers/promises'
import { brandString } from '@deepseek-ai/dsh-brand'
import type { ContentBlock, ImageBlock, StreamChunk, ToolCallId } from '@deepseek-ai/dsh-llm/types'
import type { JsonValue } from '@deepseek-ai/dsh-util-values'
import type {} from '@deepseek-ai/dsh-cua'
import type {} from '@deepseek-ai/dsh-attachment'
import type {} from '@deepseek-ai/dsh-compaction-basic'
import type {} from '@deepseek-ai/dsh-compaction-image-offload/projection'
import type {} from '@deepseek-ai/dsh-tool-skill'
import type {} from '@deepseek-ai/dsh-agent-instructions'
import type { SessionSeq } from '@deepseek-ai/dsh-session'
import type { CuaOperation } from '@deepseek-ai/dsh-cua/api'
import { createUserMessage } from '@deepseek-ai/dsh-llm/message'
import type { ToolExecutionToken, ToolRunContext, ToolStep } from '@deepseek-ai/dsh-tools'
import { appNames, discover, helpers, dropHelpers, named, program, type Front } from './desktop.ts'
import { instant, knownId, tentative, type Instant } from './instant.ts'
import { refusal, type Blocklist, type Known } from './blocklist.ts'
import { expLog, expOn } from './exp-log.ts'
import { isSupportedModel } from './model.ts'
import { closedTail, pick, snapshot, teachGate, unmark, type Mark, type Teach } from './teach.ts'
import { win, winHelpers, winKilling, winLaunching, winOpen, winPick, winScripting } from './win.ts'

declare module '@deepseek-ai/dsh-llm' {
  interface MessageSourceMap { 'deepfall-notice': { kind: 'deepfall-notice', form: 'notice', summary: string } }
}

type Phase = 'off' | 'ready' | 'active' | 'stopping' | 'paused' | 'blocked'
// target: the app of this step's latest input, so the panel yields only to the user's own input there.
// next: a redirect or a continuation is on its way, so the panel is not idle until it runs.
type Status = { phase: Phase, detail: string, yieldId?: string, yields?: number, target?: string, next?: boolean }
type Step = {
  tools: ToolStep
  signal: AbortSignal
  parents: Map<ToolExecutionToken, string>
  local?: Instant
  localId?: string
  started?: number
  generating?: boolean
  retried?: boolean
}
// One root cua_run_code call: its last dispatched input and the last target
// it addressed at all, for the summary appended after input or an error, and
// the order of its child results: n counts them, input and shot mark the last
// dispatched input and the last screenshot.
type Target = { appHandle: string, windowId?: string }
// pixel: the last input went to a coordinate; shown: the refresh screenshot, projected as the model sees it.
// click: this program's last input when it was a pixel click; shotOf: the window of its last screenshot.
type Click = { win: string, x: number, y: number }
type Run = { last?: Target, seen?: Target, extra?: string, n: number, input: number, shot: number, sent: number, tree?: string, read?: Target,
  click?: Click, shotOf?: string, snap?: boolean,
  scrolls?: { target: string, count: number }, pixel?: boolean, shown?: ContentBlock[],
  refresh?: (content: readonly { type: string }[]) => Promise<void> }
type Control = {
  agent: Agent
  view: Status
  revision: number
  cleanup?: Promise<void>
  step?: Step
  progress?: {
    seen: Set<string>, views: Set<string>, repeats: number, reads: number, since: number, stale: number, recent: string[]
    pointing?: { target: string, count: number }
    lastFrame?: { id: string, table: string }
    anchor?: { target: string, labels: Set<string>, digest: string }
    input?: { appHandle: string, windowId?: string, digest: string }
    // Windows this task has screenshot; rounds whose pixel input left the same screenshot.
    drawn?: Set<string>, frame?: string, still?: number, warned?: boolean, click?: Click
    // Page fetches failed in a row: a blocked or dead site is not retried by itself.
    web?: number
  }
  userText?: string
  // Set by a new task, extended by a redirect, kept across handoffs until the task ends.
  goal?: string
  asked?: number
  // The app the last input or activation went to, kept across lines as the warm target until it quits (#574).
  target?: string
  yields?: number
  // This turn's inputs and errors; unconfirmed until a later dispatched input is read back.
  // unread: an input was dispatched after the last read.
  tally?: { inputs: number, errors: number, unconfirmed?: boolean | 'read', unread?: boolean }
  outcome?: string
  reply?: string
  failure?: string
  deadline?: string
  redirectId?: string
  yieldId?: string
  continuation?: string
  next?: boolean
  needsRead?: boolean
  // menus: ids of the top menu-bar items in the app's newest full read.
  focus: Map<string, { windowId?: string, focusedWindowId?: string, popup?: boolean, menus?: string[] }>
  selectors: Map<string, string>
  windows: Map<string, string[]>
  // Window rectangles as last listed or read, by app handle and window id; aim: the window the last operation addressed.
  bounds?: Map<string, Bounds>
  aim?: string
  // Windows only: the windows this task's operations addressed, newest first.
  used?: string[]
  // This task's steps so far (a top-level tool call each) and the model's own line for the current one, shown as the bar's progress.
  steps?: number
  said?: string
  helpers?: boolean
  memoSent?: boolean
  // Set for a teaching session (locked on acceptance), which only looks.
  teach?: Teach
}

const keyboard = new Set<CuaOperation['method']>(['pressKey', 'sendKeyEvent', 'typeText', 'paste'])
// DSH also injects non-waking notices (e.g. a changed approval setting).
// They are not a user instruction and have no "remove from queue" button.
const queued = (agent: Agent) => agent.inbox.nextTurn.length > 0 ||
  agent.inbox.nextStep.some(message => message.source.kind === 'user')
const pending = 'There is still an old instruction queued; remove it from the queue before continuing.'
// A one-tap action is only ever a new task, never a redirect or continuation.
export const unsent = 'Something is still in progress, so this shortcut action was not sent.'
const flash = (model?: { provider: string, model: string } | null) => isSupportedModel(model)
const digest = (...parts: unknown[]) => createHash('sha256').update(JSON.stringify(parts)).digest('hex')

// Reading, office documents, web lookups and foreground commands stay with
// DSH's native sandbox and approval. File search and editing tools, agents,
// teams, schedules, workflows, goals, todos, plan mode and session control
// stay hidden: they only give a no-thinking Flash more ways to pick the wrong
// tool. Office tools appear after the office skill loads.
export const open = win ? winOpen : new Set(['read', 'bash',
  'web_search', 'web_fetch', 'read_image', 'skill', 'document_render', 'document_convert', 'document_recalculate', 'apple_schedule', 'apple_wallpaper'])
// The foreground command tool: DSH mounts PowerShell instead of bash on Windows.
const shell = win ? 'pwsh' : 'bash'
// A bash call without its own timeoutMs ends here instead of DSH's 120 s
// default: one stuck command must not consume the whole task.
const bashLimit = 15000
const bashTimeout = `The command did not finish within ${bashLimit / 1000} seconds and was terminated. Pass timeoutMs explicitly if it really needs longer.`
// A file read has no limit of its own and one held an open for 285 s: same limit, except on a folder the user may still be asked about.
const readTimeout = `Reading the file did not return within ${bashLimit / 1000} seconds; this read was abandoned. Do not retry it as-is; try another approach.`
// Screenshots a task may hold unread before the oldest all but four are dropped at once (see offload).
export const offloadCount = (live: number, all: boolean) => all ? live : live >= 64 ? live - 4 : 0
// Scripting another app raises the system automation prompt nobody can answer.
const scripting = win ? winScripting : /\bosascript\b|tell\s+application/iu
const scriptingRefusal = 'Do not drive apps with osascript: it triggers a system automation prompt and can hang. Use cua_run_code to operate apps, and file tools or direct commands to handle files.'
// Launching from the shell (open -a/-b, open X.app, a bundle's binary) skips the app-access gate.
const launching = win ? winLaunching : /\bopen\s+(?:-\S+\s+)*-[a-z]*[ab]\b|\bopen\b[^;&|\n]*\.app(?:["'\s/]|$)|(?:^|[;&|(\n])\s*(?:exec\s+|nohup\s+)?["']?\/[^;&|\n]*?\.app\/Contents\/MacOS\//u
const launchRefusal = 'Do not launch apps from the command line. To open an app or open a file with an app, do it in one step inside cua_run_code: var [dfApp, dfWin] = await dfOpen("AppName", "/absolute/path/to/file"); omit the second argument when not opening a file.'
// Ending a desktop app by name, or by the pid of an app seen here, loses its unsaved documents; so does its Activity Monitor.
const killing = win ? winKilling : /(?:^|[;&|(\n`]|\b(?:sudo|xargs|exec)\s+)\s*(?:\/(?:usr\/)?bin\/)?(killall|pkill|kill)\b(?!\s+-[0l]\b)([^;&|\n]*)/u
const killRefusal = 'Do not quit apps from Activity Monitor, Force Quit, or the command line; unsaved user content would be lost. If an app is frozen or unresponsive, stop, explain the situation clearly to the user, and let the user decide. Use ps to inspect processes.'
// A top menu-bar item opened by invoke keeps its menu tracking: later keys run as menu shortcuts past an open sheet and can deadlock the app.
// A made-up helper name (#504: one program error in seven) gets the real list, on that error only.
export const helperHint = (text: string) => /\b(?:df\w*|cua_run_code) is not defined\b/.test(text) ? 'The only available helpers are dfFind, dfReadPage, dfMenu, dfDialog, dfPasteFile, dfOpen, and the cua object; dfApp and dfWin exist only during the opening read or after var [dfApp, dfWin] = await dfOpen(...).' : undefined
// A program that timed out before touching any window was doing a file or command job (#610): point it at those tools.
const idleTimeout = 'This program timed out without operating on any window. Programs should only perform window operations; use read to read files and the command-line tool to run commands. Do not retry it as-is.'
const menuRefusal = 'Do not open top-level menu-bar menus directly: an open menu intercepts subsequent key presses and can deadlock the app. Trigger menu commands in one step with await dfMenu(dfApp, "File > Save"); to inspect menu contents, pass only the top-level menu name to dfMenu.'
// Reading these folders makes macOS ask whether node may access them. Never
// probe them; time a real call, tell the user, and remember only the system's own refusal.
const home = homedir()
const guarded = ['Desktop', 'Documents', 'Downloads', 'Library/Mobile Documents']
const foldersOf = (args: unknown) => { const text = JSON.stringify(args ?? null); return guarded.filter(d => [home, '~', '$HOME'].some(h => text.includes(`${h}/${d}`))) }
const asking = 'If the system asks for permission to access a folder, please respond; if you decline, I will complete the task in the app UI instead.'
const folderDenied = 'The user did not allow access to this folder. Do not retry or work around it with another command; complete the task in the app UI instead.'
const unfocused = 'Keyboard focus is in another window; re-check the target.'
// An open menu or drop-down list may get these; a shortcut would go to the window behind it.
const plainKey = (op: { method: string, params: object }) => op.method === 'typeText' || op.method === 'pressKey' && !(op.params as { modifiers?: unknown[] }).modifiers?.length
const dropHint = 'The start or end point is outside the source window. To drag into another window or application: await sourceWindow.drag(start, end, { into: targetWindow }); give the start point in source-window screenshot pixels and the end point in target-window screenshot pixels; foreground/background and window position are handled automatically.'
// dfPasteFile's nested paste: deepfall-clip:<file|image>:<absolute path>.
const clipPrefix = /^deepfall-clip:(file|image):(\/.*)$/s
const clipRefusal = (path: string) => {
  if (path.split('/').some(part => part.startsWith('.')) || path.startsWith(`${home}/Library/`) || !/^\/(?:Users|tmp|private\/tmp|Volumes)\//.test(path))
    return 'Files at this location cannot be put on the clipboard.'
  if (guarded.some(d => path.startsWith(`${home}/${d}/`))) return
  try { const st = statSync(path); if (!st.isFile() || st.size > 32 << 20) return 'Only regular files up to 32 MB can be delivered.' }
  catch { return 'The file does not exist or cannot be read.' }
}
// A reasonable diff goes as is, a whole tree in its place is summarized; otherwise,
// or after an error, a bounded summary of the same window from dfFind. Never more than the limit.
const refreshLimit = 3500
// The most a read after an action waits for the window to settle.
const settleLimit = 600
const scanLimit = 800
// Replaces DSH's generic checkpoint request in this session's summaries only.
const brief = 'Write a desktop-task handoff summary for the model taking over. Output only the summary text and do not call tools: the original user goal (keep the exact wording), the app and window currently being operated, completed items, remaining items, anything the user prohibited or declined, and the involved file paths. If a summary already exists, merge in the parts that still hold. Drop stale UI coordinates, control IDs, and screenshot details of pages already turned past.'
// The local date, weekday, 24-hour time and zone, appended after a new task,
// a redirect or a resume as a notice: the user's words and the system prompt stay as they are.
const clock = (at: number) => {
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone
  const p = Object.fromEntries(new Intl.DateTimeFormat('en-US', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit',
    weekday: 'long', hour: '2-digit', minute: '2-digit', hourCycle: 'h23', timeZoneName: 'longOffset' }).formatToParts(at).map(x => [x.type, x.value]))
  const day = `${p.year}-${p.month}-${p.day}`
  return { day, text: `${day} ${p.weekday} ${p.hour}:${p.minute}, ${zone}, ${(p.timeZoneName ?? 'GMT').replace('GMT', 'UTC')}` }
}
const shotNote = 'Latest full-window screenshot of the custom-drawn area. Use the pixel coordinates of this image directly; do not convert them:'
const shotMissing = '\nThis is a custom-drawn area; the control tree does not reflect visual changes. Take a screenshot to verify.'
const stuck = 'Several clicks produced no visible response, so I stopped. Check the window, try rephrasing, or tell me where to click.'
const scanHeader = (w: number, h: number) => `This image is ${w}×${h} in pixel coordinates; pass them as-is to win.click([x,y]). Do not scale them to the window size (prefer control IDs, batch known operations, and verify only once at the end):`
// Host install paths (DSH packages, its work tree, file URLs) become [host];
// stack lines left pointing only at host or Node internals are dropped. A
// user's own document path carries none of these markers and stays intact.
const hostPath = /file:\/\/[^\s()'"`]+|\/[^\s()'"`]*?(?:node_modules|\bdsh(?:-[a-z0-9-]+)?)\b[^\s()'"`]*/g
const hostFrame = /^\s*at\s.*(?:\[host\]|node:internal)[^\n]*\n?/gm
// A plain operation whose result is in the window answers with exactly this
// word; the panel then shows no bubble. Any other text is shown in full.
const receipt = 'Done'
const bare = (text: string) => text.replace(/[\s\p{P}]/gu, '')
export const silent = (text: string) => bare(text) === receipt
export const maybeSilent = (text: string) => receipt.startsWith(bare(text))
const unconfirmed = 'I could not confirm the last step; take a quick look at the window.'
const scrubHost = (text: string) => text.replace(hostPath, '[host]').replace(hostFrame, '')
// The panel's live drawer: a one-line heartbeat and the code or steps behind it, never a model call.
// actionKind and targetBounds (#586) are for the pet: what kind of step this is, and the screen rectangle
// of the window being worked in, so it fades only over that window. Panels that do not know them ignore them.
export type ActionKind = 'type' | 'point' | 'code' | 'draw' | 'web' | 'carry' | 'error'
export type Bounds = { x: number, y: number, w: number, h: number }
export type Trace = { beat?: string, kind?: 'code' | 'step', text?: string, reset?: true, step?: number, actionKind?: ActionKind, targetBounds?: Bounds }
// Streamed tool arguments are JSON: a small scanner emits only the text of the
// top-level "code" or "command" string, decoding escapes as they arrive, and
// stops at that string's closing quote, so no later key ever reaches the drawer.
export const argText = () => {
  let depth = 0, str = false, esc = false, hex: string | undefined, key = false, expectKey = false, name = '', last = '', out = false
  const decode: Record<string, string> = { n: '\n', t: '\t', r: '', b: '', f: '' }
  return (chunk: string) => {
    let text = ''
    for (const c of chunk) {
      if (str) {
        let ch: string | undefined
        if (hex !== undefined) {
          hex += c
          if (hex.length < 4) continue
          ch = String.fromCharCode(parseInt(hex, 16) || 0)
          hex = undefined
        } else if (esc) {
          esc = false
          if (c === 'u') { hex = ''; continue }
          ch = decode[c] ?? c
        } else if (c === '\\') { esc = true; continue }
        else if (c === '"') { str = false; if (key) last = name; else { out = false; last = '' }; continue }
        else ch = c
        if (key) name += ch
        else if (out) text += ch
        continue
      }
      if (c === '"') {
        str = true
        key = depth === 1 && expectKey
        name = ''
        out = !key && depth === 1 && (last === 'code' || last === 'command')
      } else if (c === '{' || c === '[') { depth++; expectKey = c === '{' && depth === 1 }
      else if (c === '}' || c === ']') depth--
      else if (c === ',' && depth === 1) expectKey = true
      else if (c === ':' && depth === 1) expectKey = false
    }
    return text
  }
}
const beats: Record<string, string> = { click: 'Clicking…', drag: 'Dragging…', invoke: 'Clicking…', performAction: 'Clicking…',
  typeText: 'Typing…', setValue: 'Typing…', paste: 'Pasting…', pressKey: 'Pressing key…', sendKeyEvent: 'Pressing key…',
  scroll: 'Scrolling…', screenshot: 'Looking at the screen…', getState: 'Reading window…', activate: 'Switching apps…', show: 'Opening app…',
  launchApp: 'Opening app…', bash: 'Running command…', pwsh: 'Running command…', read: 'Reading file…', web_search: 'Searching…', web_fetch: 'Opening webpage…' }
// The same steps by kind (#586): keys, pointer, code and commands, looking, the web, files. Opening or switching apps has none.
export const acts: Record<string, ActionKind> = { click: 'point', drag: 'point', invoke: 'point', performAction: 'point', scroll: 'point',
  typeText: 'type', setValue: 'type', paste: 'type', pressKey: 'type', sendKeyEvent: 'type', screenshot: 'draw', getState: 'draw', read_image: 'draw',
  bash: 'code', pwsh: 'code', document_render: 'code', document_convert: 'code', document_recalculate: 'code', web_search: 'web', web_fetch: 'web', read: 'carry' }
export const programBeat = (code: string): [string, ActionKind?] => /\bdfOpen\(/.test(code) ? ['Opening app…'] : /\bdfDialog\(/.test(code) ? ['Filling file panel…', 'carry'] :
  /\bdfMenu\(/.test(code) ? ['Clicking menu…', 'point'] : /\bdfPasteFile\(/.test(code) ? ['Pasting file…', 'carry'] : ['Running action code…', 'code']
// A heartbeat's fields for the pet: the step's kind, and the rectangle of the window last addressed while it is known.
const pet = (s: Control, actionKind?: ActionKind): Pick<Trace, 'actionKind' | 'targetBounds'> => {
  const targetBounds = s.aim ? s.bounds?.get(s.aim) : undefined
  return { ...actionKind && { actionKind }, ...targetBounds && { targetBounds } }
}
const macPick = String.raw`
  // getApp starts an app that is not running, so an app the program just quit
  // would come straight back. Select only a running process, by its pid.
  const key = selector.toLowerCase()
  const alive = (await cua.listApps()).filter(a => a.isRunning && a.pid &&
    [a.id, a.identity, String(a.pid), a.displayName].some(v => v && v.toLowerCase() === key))
  if (!alive.length) return inspect("The target app has quit; its windows will not be read again.")
  if (alive.length !== 1) return
  const app = await cua.getApp(String(alive[0].pid))
  if (app.appHandle !== appHandle) return
  const whole = true, rest = () => app // Read once a window is gone or empty: the app itself, which is its focused window.
`
// pixel 1: the last input went to a coordinate and nothing was shot since, so an
// unchanged tree gets the window's screenshot; 2: this task already screenshot the window, so it does anyway.
// read: the program itself read this window after its last input, the baseline an unchanged diff is against.
export function refresh(selector: string, appHandle: string, windowId: string | undefined, failed: boolean, pixel: number, listed?: string[], read?: boolean, used?: string[]) {
  return helpers + String.raw`
await (async ({ selector, appHandle, windowId, limit, failed, pixel, note, listed, read, cap }) => {${win ? winPick(used) : macPick}  let target = windowId ? await app.getWindow(windowId) : app
  const known = (globalThis.dfKnown ??= {})[appHandle] ?? listed
  // Read until two diffs in a row agree, at most cap ms. A window of the same app that appears
  // meanwhile (a form, a panel) is read instead. One changed diff is the whole change since the action.
  let added, diff, bare, closed, moves = 0
  const look = () => target.getAccessibilityTree({ showDiff: true, maxElements: 400 }), say = v => { if (closed) inspect(closed); return inspect(v) }
  // The window just used, a menu or a dialog, is gone once the whole list, hidden windows and other Spaces included, lacks it.
  const swap = async all => {
    if (!windowId || all.some(w => w.windowId === windowId)) return
    target = await rest(all); windowId = undefined; moves = bare ? moves : 0
    return closed = "The previous window has closed; here are the current windows of this app:"
  }
  // A long menu's own window, or one about to close, has an empty tree: the app's is read, then that window once more, since
  // the next key asks which window was read last.
  const back = () => bare && !closed && app.getWindow(windowId).then(w => w.getAccessibilityTree()).catch(() => {})
  const settled = await dfSettle(async i => {
    const all = await app.getWindows(), wins = all.filter(w => w.isOnScreen && w.onCurrentSpace !== false)
    globalThis.dfKnown[appHandle] = wins.map(w => w.windowId)
    added = known && wins.find(w => !known.includes(w.windowId) && w.windowId !== windowId && w.bounds.width >= 160 && w.bounds.height >= 120)
    await swap(all)
    if (added || failed) return true
    let d = await look().catch(async e => { if (await swap(await app.getWindows())) return look(); throw e })
    if (whole && windowId && !bare && !d.trim()) { bare = true; target = app; d = await look() }
    const quiet = /^There has been no change/.test(d)
    if (!quiet) { moves++; diff = d }
    return i > 0 && quiet && !(bare && !moves && !closed)
  }, cap).finally(back)
  if (added) try { return inspect("New window " + added.windowId + " (" + added.title.slice(0, 60) + "):\n" + await dfFind(await app.getWindow(added.windowId), [], limit)) } catch {}
  if (!failed) {
    if (pixel && windowId && (pixel > 1 || !moves)) try { const shot = await (bare && !closed ? await app.getWindow(windowId) : target).getScreenshot(); inspect(note); return say(shot) } catch {}
    if (!moves && !closed) return inspect(read ? "The screen has not changed since the program read it." : "No visual change: the control tree after the action is the same as before it.")
    if (moves === 1 && settled && diff.length <= limit && !/^Accessibility tree truncated/m.test(diff)) return say(diff)
    // No baseline to compare (first read, new frame, cut or unreadable): the host sent the whole current tree; summarize it, no second read.
    if (moves === 1 && settled && !/^The following is a diff/.test(diff)) return say(dfBrief(diff, [], limit))
  }
  say((settled || failed${win ? ' || /^No UIA notifications received/.test(diff)' : ''} ? "" : "The screen kept changing for " + cap + " ms; here is the latest state:\n") + await dfFind(target, [], limit).finally(back))
})(${JSON.stringify({ selector, appHandle, windowId, limit: refreshLimit, failed, pixel, note: shotNote, listed, read, cap: settleLimit })})
`
}

// DSH owns snapshot validation. This classification is for panel feedback.
function isInput(op: CuaOperation) {
  switch (op.method) {
    case 'getCapabilities': case 'listApps': case 'findApps': case 'getApp':
    case 'launchApp': case 'activate': case 'show': case 'listWindows':
    case 'getState': case 'screenshot': case 'listActions': case 'getActionSchema':
      return false
    default: return true
  }
}

export function installControl(ctx: Context, names: () => ReadonlyMap<string, string>, catalog: () => readonly Known[],
  desk: () => { frontmost?: Front, order: Front[] },
  scanImage: (path: string, signal: AbortSignal, timeoutMs: number) => Promise<string | undefined>, blocklist: Blocklist, notify: (agent: Agent, status: Status, reply?: string, kind?: 'done' | 'error' | 'notice' | 'cheer', mark?: Mark) => void,
  clip: { write: (as: string, path: string) => Promise<string | undefined>, restore: () => void },
  trace: (agent: Agent, trace: Trace) => void, memo: () => string = () => '') {
  let current: Control | undefined
  // Protected folders this host run has read (true) or the user refused (false).
  const folders = new Map<string, boolean>()

  function status(agent: Agent): Status {
    if (current?.agent === agent) return { ...current.view }
    return { phase: 'off', detail: current ? 'The other side is using the computer; wait for it to finish.' : 'Not active yet' }
  }

  function show(s: Control, phase: Phase, detail: string) {
    if (s !== current) return
    if (phase === 'active') delete s.next
    s.view = { phase, detail, target: s.target, next: s.next }
    if (phase === 'paused' && s.yieldId && !queued(s.agent) && !s.deadline)
      s.view = { phase, detail: 'Paused. Take your time; I will wait.', yieldId: s.yieldId, yields: s.yields, target: s.target }
    const reply = phase === 'ready' ? s.failure ?? s.reply ?? s.outcome : undefined
    // A bare receipt never covers a last step that failed or was not confirmed.
    const done = !s.failure && !!reply && silent(reply), held = done && !!s.tally?.unconfirmed
    // A task that used the desktop and ended well, its last input confirmed, earns the pet's one-off cheer with its reply too.
    const cheer = phase === 'ready' && !done && !s.failure && !!reply && !s.teach && !!s.tally && !s.tally.unconfirmed
    if (done) expLog('receipt', { inputs: s.tally?.inputs ?? 0, errors: s.tally?.errors ?? 0, held })
    // A teaching answer's frame follows its reply once, only when the turn ended well.
    const mark = phase === 'ready' && !s.failure ? s.teach?.mark : undefined
    if (phase !== 'active') delete s.teach?.mark
    notify(s.agent, s.view, held ? unconfirmed : reply, held || (reply && s.failure) ? 'error' : done ? 'done' : cheer ? 'cheer' : undefined, mark)
  }

  function forget(s: Control) {
    if (s !== current) return
    current = undefined
    notify(s.agent, status(s.agent))
  }

  // Invalidate the step synchronously, including calls still awaiting approval.
  // Never wait on the driver inside its own event or tool callback.
  function halt(s: Control): Promise<void> {
    if (s.cleanup) return s.cleanup
    const interrupted = Boolean(s.step?.parents.size)
    delete s.step
    delete s.helpers
    s.focus.clear()
    delete s.userText
    delete s.reply
    delete s.outcome
    delete s.failure
    show(s, 'stopping', 'Stopping; waiting for the task to exit and release keyboard and mouse…')
    const agent = s.agent
    const programs = ctx.get('cuaPrograms')
    const drain = async () => {
      agent.cancel({ kind: 'user' }, { keepInbox: true })
      if (!programs) throw new Error('Computer control is not available right now; wait a moment and try again.')
      // Release just the interrupted CUA worker. A non-cooperative JS timer
      // would otherwise keep the entire stop waiting for the PTC grace period.
      if (interrupted) await programs.release(agent)
      await agent.whenIdle()
      await programs.releaseInputs(agent)
      if (agent.status !== 'idle') throw new Error('Another action is still in progress; wait for it to settle before trying again.')
    }
    let timer: ReturnType<typeof setTimeout>
    const deadline = new Promise<never>((_, reject) => {
      timer = setTimeout(() => reject(new Error('It did not settle after several seconds; click Stop again to try once more.')), 6000)
    })
    s.cleanup = Promise.race([drain(), deadline]).then(
      () => show(s, 'paused', queued(agent) ? pending : s.deadline ?? 'Paused; keyboard and mouse have been released. Check the last step in the window.'),
      () => show(s, 'blocked', 'Stop is not yet confirmed; keyboard or mouse input may still be held. Check the window and click Stop again.'),
    ).finally(() => {
      clearTimeout(timer)
      delete s.cleanup
    })
    return s.cleanup
  }

  function checkReady(agent: Agent) {
    if (agent.status !== 'idle') throw new Error('Stop the current task first.')
    if (queued(agent)) throw new Error(pending)
    if (!flash(agent.model.current())) throw new Error('The model was changed outside Deepfall. Switch back to the model selected in Deepfall settings before continuing.')
    if (!ctx.get('cuaPrograms') || !ctx.tools.get(program, agent)) {
      throw new Error('Automatic computer control is not enabled yet; turn it on before I can act.')
    }
  }

  // A temporary handoff uses exactly the stop path, including draining the
  // old worker. Only a matching idle signal can continue this particular task.
  function yieldInput(agent: Agent) {
    const s = current
    if (!s || s.agent !== agent || s.view.phase !== 'active' || !s.step || s.failure || s.cleanup) return
    s.yieldId = randomUUID()
    s.yields = (s.yields ?? 0) + 1
    s.revision++
    expLog('input-yield')
    void halt(s)
  }

  function idle(agent: Agent, id?: string) {
    const s = current
    if (!s || s.agent !== agent || !id || id !== s.yieldId || id !== s.view.yieldId ||
        s.view.phase !== 'paused' || s.cleanup || s.deadline || s.failure || queued(agent)) return
    delete s.yieldId
    checkReady(agent)
    // The original request is already in the session. Do not send it twice or
    // turn a suspended program (and its stale coordinates) into a new action.
    const message = createUserMessage({
      source: { kind: 'deepfall-notice', form: 'notice', summary: 'Continue after a temporary yield of control' },
      content: [{ type: 'text', text: 'Keyboard and mouse are idle. Continue the task that was not finished: re-read the target window first, then handle the remaining part as originally requested. The previous step may already have taken effect; do not replay input. Preserve any changes made by the user, and stop to explain if the target is unclear or conflicts.' }],
    })
    s.continuation = message.id
    s.next = true
    show(s, 'ready', 'Keyboard and mouse are idle; re-checking the target window.')
    expLog('input-resume')
    agent.followup(message)
  }

  // at: when the host received the instruction, the base of its "today" even if the first step starts after midnight.
  async function command(agent: Agent, action: string, text?: string, at = Date.now(), only = false): Promise<Status> {
    if (action === 'start') {
      if (current) throw new Error('Computer control is still active on the other side; turn it off there first.')
      checkReady(agent)
      current = { agent, revision: 0, focus: new Map(), selectors: new Map(), windows: new Map(), teach: text === 'teach' ? { pids: new Set(), n: 0, gen: 0 } : undefined,
        view: { phase: 'ready', detail: 'Type an instruction and press Enter to start.' } }
      notify(agent, current.view)
      return status(agent)
    }
    const s = current
    if (!s || s.agent !== agent) throw new Error('This side has not started yet; first send a message saying what you want to do.')
    if (only && (action !== 'submit' || s.view.phase !== 'ready' || s.next || s.yieldId || s.continuation || queued(agent))) throw new Error(unsent)
    // A submit outside ready redirects: busy through its stop until the follow-up runs.
    s.next = action === 'submit' && s.view.phase !== 'ready'
    if (s.yieldId) {
      delete s.yieldId
      if (s.view.yieldId) show(s, 'paused', 'Paused; keyboard and mouse have been released.')
    }
    if (action === 'submit' && s.view.phase === 'ready') {
      if (!text?.trim()) throw Error('Please enter what you want done.')
      checkReady(agent)
      s.asked = at
      agent.followup(createUserMessage({source: {kind: 'user'}, content: [{ type: 'text', text }]}))
      return status(agent)
    }
    if (action === 'submit') action = 'redirect'
    if (action === 'resume') {
      if (s.view.phase !== 'paused') throw new Error('It has not settled yet; click Stop first.')
      checkReady(agent)
      s.revision++
      delete s.deadline
      show(s, 'ready', 'Resumed. Send a new instruction; the window will be re-checked before acting.')
      return status(agent)
    }
    if (!['pause', 'stop', 'takeover', 'redirect', 'disable'].includes(action)) {
      throw new Error('Unknown command.')
    }
    const request = text ?? ''
    if (action === 'redirect' && (!request.trim() || s.view.phase === 'blocked')) {
      throw new Error('Confirm that it has settled first, then enter a new request.')
    }
    const revision = ++s.revision
    if (s.view.phase !== 'paused') await halt(s)
    if (current !== s || s.revision !== revision || s.view.phase !== 'paused') return status(agent)
    if (action === 'disable') {
      if (queued(agent)) throw new Error(pending)
      forget(s)
    } else if (action === 'redirect') {
      checkReady(agent)
      const message = createUserMessage({
        source: { kind: 'user' },
        content: [
          { type: 'text', text: 'The user changed the request; the original task is not cancelled. Re-read the target window first and stop to report any unexpected result; otherwise adjust to the change and finish the task. The change is:\n' },
          { type: 'text', text: request },
        ],
      })
      s.redirectId = message.id
      show(s, 'ready', 'Settled; preparing to re-check the target.')
      agent.followup(message)
    }
    return status(agent)
  }

  // The prompt assembly and all tools in its step share the exact same ToolStep.
  // A later approval must never adopt whatever step happens to be current then.
  ctx.on('system-prompt/assemble', (_assembly, { agent, toolStep, signal }, next) => {
    const s = current
    if (s && s.agent === agent && toolStep && signal) {
      if (s.view.phase === 'active' || s.view.phase === 'ready') {
        s.step = { tools: toolStep, signal, parents: new Map() }
      } else {
        // Cancelling before step admission returns the unconsumed claim to
        // the inbox. Simply rejecting the step would consume the message.
        agent.cancel({ kind: 'user' }, { keepInbox: true })
      }
    }
    return next()
  }, { prepend: true })

  ctx.on('agent/pre-step', async ({ agent, signal, messages, turn, step, modelSelection }, next) => {
    const s = current
    if (!s || s.agent !== agent) return next()
    const fresh = messages.findLast(message => message.source.kind === 'user' || (!!s.continuation && message.id === s.continuation))
    if (s.step?.signal !== signal || signal.aborted || !flash(modelSelection) || (step === 1 && !fresh)) {
      void halt(s)
      return Promise.resolve({ kind: 'reject' as const })
    }
    if (fresh) {
      s.progress = { seen: new Set(), views: new Set(), repeats: 0, reads: 0, since: 0, stale: 0, recent: [] }
      delete s.tally
      s.focus.clear()
      delete s.failure
      delete s.deadline
      delete s.outcome
      delete s.reply
      delete s.teach?.snap
      delete s.aim
      delete s.used
      // DSH preserves message identity through the inbox. Never quote the
      // redirect wrapper, injected instructions, tools or earlier messages.
      s.needsRead = fresh.id === s.continuation
      const blocks = fresh.id === s.continuation ? [] : fresh.id === s.redirectId ? fresh.content.slice(1) : fresh.content
      delete s.continuation
      s.userText = blocks.length === 1 && blocks[0]?.type === 'text' ? blocks[0].text : undefined
      if (!s.needsRead) {
        s.goal = fresh.id === s.redirectId ? [s.goal, s.userText].filter(Boolean).join('\nRedirect: ') || undefined : s.userText
        if (fresh.id !== s.redirectId) { trace(agent, { reset: true }); s.steps = 0; delete s.said }
        delete s.yields
      }
      // A teaching session reads the window with frames before every instruction and never takes the local open shortcut.
      // Any new line, the first or a later one, may take the local open and the opening read (#574); a redirect keeps its task.
      if (s.userText && !win && (s.teach || fresh.id !== s.redirectId)) {
        const apps = names()
        // A local step is an assistant tool call with no reasoning. With thinking
        // on, DeepSeek rejects the next request of the same turn that carries it,
        // so Flash takes the first step itself; off keeps the local opening read.
        const thinking = !!modelSelection.reasoningEffort && modelSelection.reasoningEffort !== 'off'
        // Installed apps and the windows on screen, so only a real app name opens one.
        const { frontmost, order } = desk(), known = [...catalog(), ...[frontmost, ...order].flatMap(a => a ? [{ ...a, aliases: [] }] : [])]
        s.step.local = thinking || s.teach ? undefined : instant(s.userText, name => apps.get(name), name => apps.get(name) ?? knownId(known, name))
        const text = s.userText.trim(), last = s.teach ? undefined : s.target
        // One installed app the line names, however short the line (#586): it takes the opening read, which may start it
        // when it is not running, unless the line asks, denies or weighs a choice, or the app is on the block list.
        const ids = [...new Set(named(text, apps).map(([, id]) => id))]
        const sole = ids.length === 1 && !thinking && !s.teach && !s.step.local?.summary ? catalog().find(k => k.id === ids[0]) ?? { id: ids[0], name: ids[0] } : undefined
        const start = !!sole && !tentative(text) && !blocklist.blocked(sole)
        // "In <some app>, ...", a long request, a line naming one app and a follow-up to the last line's app all take the one opening read.
        if (s.step.local?.observeOnly || !thinking && step === 1 && !s.step.local && (!!s.teach || !!last || !!sole || text.length >= 38 || (text.length >= 20 && /[，,、；;。\n]/u.test(text)))) {
          // The user's front window first; a blocked app is skipped, not read.
          const { frontmost, order } = desk()
          const allowed = [frontmost, ...order].filter((a): a is Front => !!a && !blocklist.blocked(a))
          const front = allowed[0]
          s.step.local = { name: program, observeOnly: true, args: {
            code: discover(text, apps, front, allowed.filter(a => a.pid !== front?.pid).slice(0, 4), !!s.teach, last, start),
            description: 'Inspect the visible windows and find running apps mentioned in the instruction' } }
        }
      }
      if (fresh.id === s.redirectId) delete s.redirectId
    }
    show(s, 'active', !s.step.local ? 'The model is working on the current instruction.' : s.step.local.summary ? 'Handling the explicit instruction locally.' : 'Reading the target window.')
    let decision = await next()
    if (decision.kind !== 'reject') {
      await offload(agent, !!fresh && !s.needsRead)
      // The panel's rules name its one skill; DSH's catalog lists unrelated ones.
      decision = { ...decision, messages: decision.messages.filter(m => m.source.kind !== 'skill-catalog' && m.source.kind !== 'agent-instructions') }
      if (fresh) {
        // Across midnight the submission day stays the base of "today" and "tomorrow".
        const now = clock(Date.now()), from = s.asked ? clock(s.asked) : now
        const text = from.day === now.day ? `(Now: ${now.text})` : `(The original instruction was submitted at ${from.text}; now: ${now.text}. "Today" and "tomorrow" in the original message are calculated from the submission day.)`
        // The notebook rides the first real instruction of a session once: never a redirect, a continuation or a later turn.
        const note = !s.memoSent && fresh.source.kind === 'user' ? memo() : ''
        if (fresh.source.kind === 'user') s.memoSent = true
        decision = { ...decision, messages: [...decision.messages, createUserMessage({
          source: { kind: 'deepfall-notice', form: 'notice', summary: 'Local time' }, content: [{ type: 'text', text: note ? text + '\n' + note : text }] })] }
      }
    }
    const progress = s.progress
    // A changed coordinate, a transient menu or a screenshot-only program used
    // to evade exact input/tree matching. Evidence here only prompts a replan.
    const pointing = progress?.pointing?.count ?? 0
    const still = progress?.still === 3 && !progress.warned
    const web = (progress?.web ?? 0) >= 2
    const stalled = progress && (still || web || pointing >= 7 || progress.repeats >= 2 || progress.reads >= 5 ||
      (progress.recent.length >= 5 && new Set(progress.recent).size <= 2))
    if (decision.kind !== 'reject' && progress && progress.since >= (still || web ? 0 : stalled ? 6 : 16) &&
        s.step?.signal === signal && !signal.aborted && !fresh && !s.step.local && !s.failure && !s.outcome && !s.reply && !s.teach) {
      expLog('notice', { turn, pointing, repeats: progress.repeats, reads: progress.reads, rounds: progress.since, stalled: !!stalled })
      // Stuck or going round: the pet shows it, with no line in the drawer.
      if (stalled) trace(agent, pet(s, 'error'))
      progress.since = progress.reads = progress.repeats = progress.recent.length = progress.web = 0
      if (still) progress.warned = true
      delete progress.anchor
      delete progress.pointing
      const goal = s.goal && s.goal.length <= 640 ? 'Current instruction (reference only; do not redo completed items): ' + s.goal + '\n' : ''
      const reason = still ? 'After several rounds of pixel clicks in the same window, the screen did not change at all. First check the target and coordinates against the latest screenshot (use its pixel coordinates directly, with no conversion), or switch to control IDs, menus, or the keyboard. If there is still no change, stop and report the blocker.' : web ? 'Web pages keep failing to open or timing out. Do not retry the same site; try other sources from the search results or other sites that can be reached from here.' : pointing >= 7 ? 'You have clicked or dragged repeatedly in the same window. If this is an optional adjustment, skip it immediately and move to the next item. If it is a required step but is not working, switch to native batch operations or other controls.' : stalled ? 'Recently the task keeps stopping at similar screens. If there is no real progress toward the result the user requested, drop the current local adjustment immediately and complete the other required items first; only switch paths if this blocks later steps. Do not replay actions already sent.' : 'The task has run for several rounds; first check which required result is still missing.'
      // Loop requests are frozen. Admit the reminder once, as a non-user
      // notice scoped to the ongoing task in the panel's in-memory log.
      const notice = createUserMessage({
        source: { kind: 'deepfall-notice', form: 'notice', summary: 'Task progress reminder' },
        content: [{ type: 'text', text: goal + reason + 'Follow the specified way of operating. Based on the original wording, do the missing required items directly in the next step, and do not split work that can be done as a batch. If everything is already satisfied, verify and deliver, then finish without additional edits. If switching paths still makes no progress, report the blocker.' }],
      })
      return { ...decision, messages: [...decision.messages, notice] }
    }
    return decision
  }, { prepend: true })

  // Keep the newest four screenshots. Only a long task reaching 64 unread ones
  // drops the oldest 60 at once (#579: DeepSeek takes 600 images a request, and a
  // cached old image costs 1/50 of the prefix a drop recomputes), so an ordinary
  // task keeps its cached prefix intact and a long one breaks it once per batch; a
  // new task drops all earlier ones. Same durable event as dsh-compaction-image-offload.
  async function offload(agent: Agent, all: boolean) {
    const session = agent.session
    const events = new Map((await session.readEvents()).map(e => [e.seq, e]))
    const live: [SessionSeq, number][] = []
    for (const seq of session.surface.nodes) {
      const event = events.get(seq)
      if (event?.type !== 'user/message' && event?.type !== 'tool/result') continue
      let index = 0
      for (const block of session.deriveEventMessage(event)?.content ?? [])
        if (block.type === 'image') { if (!block.offloaded) live.push([seq, index]); index++ }
    }
    const count = offloadCount(live.length, all)
    if (!count) return
    const targets = new Map<SessionSeq, number[]>()
    for (const [seq, index] of live.slice(0, count)) targets.set(seq, [...targets.get(seq) ?? [], index])
    try {
      session.append('image/offload', { targets: [...targets].map(([seq, imageIndexes]) => ({ seq, imageIndexes })) })
      expLog('offload', { count, reason: all ? 'task' : 'batch' })
    } catch { expLog('offload', { count: 0, reason: 'failed' }) }
  }

  // Use the native stream routing point. Only this turn's exact session and
  // abort signal may consume a local decision. The normal agent loop owns
  // history, application approval, each child dispatch, and cancellation.
  ctx.on('llm/stream', async function* (options, next): AsyncGenerator<StreamChunk> {
    const s = current, step = s?.step
    if (s && options.purpose === 'compaction' && options.sessionId === s.agent.session.id) {
      const last = options.messages.at(-1)
      return yield* last?.role === 'user' && !(last.content[0]?.type === 'text' && last.content[0].text === brief)
        ? ctx.llm.stream({ ...options, messages: [...options.messages.slice(0, -1), { role: 'user', content: [{ type: 'text', text: brief }] }] })
        : next()
    }
    if (!s || !step || options.sessionId !== s.agent.session.id || options.signal !== step.signal ||
        options.purpose || !flash(options)) return yield* next()
    step.signal.throwIfAborted()
    // DSH owns the native program definition. Its verified local result
    // needs only a reply, without another network request for Flash.
    const terminal = s.failure ?? (!step.local ? s.outcome : undefined)
    if (terminal) {
      yield { type: 'text-delta', index: 0, text: terminal }
      yield { type: 'finish', reason: { kind: 'stop' } }
      return
    }
    const call = step.local
    if (call) {
      if (s.step !== step || step.localId || !step.tools.declarations.some(t => t.name === call.name))
        throw Error('This step is already stale; I did not redo it.')
      const id = brandString<ToolCallId>('deepfall_' + randomUUID().replaceAll('-', ''))
      step.localId = id
      const args = JSON.stringify(call.args)
      yield { type: 'block-start', index: 0, blockType: 'tool-call' }
      yield { type: 'tool-call-delta', index: 0, id, name: call.name, argumentsDelta: args }
      yield { type: 'block-end', index: 0, block: { type: 'tool-call', id, name: call.name, arguments: args } }
      yield { type: 'finish', reason: { kind: 'tool-calls' } }
      return
    }
    // Unlike connection-idle time, reasoning tokens do not buy more time.
    // One budget per decision including native retries, never around a tool.
    // dsh-llm-retry retries failed requests only, so a stalled first decision
    // is resent here once: everything before the first tool-call or visible
    // text is held back, so dropping that attempt has no visible effect.
    step.started ??= Date.now()
    const budget = options.reasoningEffort === 'off' ? 18000 : 60000
    const live = () => current === s && s.step === step && !step.signal.aborted
    const expire = () => {
      if (!live()) return
      s.deadline = (step.generating ? 'The operation call was not received in full' : 'Thinking about the next step took too long') + '; I will pause for now. Check how far it got, then tell me how to continue.'
      void halt(s)
    }
    const remaining = () => Math.max(1, step.started! + budget + (step.generating ? 12000 : 0) - Date.now())
    const decisive = (c: StreamChunk) => c.type === 'tool-call-delta' || c.type === 'finish' ||
      (c.type === 'text-delta' && !!c.text.trim())
    let source = next()[Symbol.asyncIterator]()
    let retry: AbortController | undefined
    let held: StreamChunk[] = []
    let decided = false, late = false
    let pause: ReturnType<typeof setTimeout> | undefined
    let timer: ReturnType<typeof setTimeout> | undefined
    let reply = ''
    // Tool-call text for the drawer, sent at most every 100 ms and once at the end.
    let text = '', sentAt = 0, scan = argText(), callId: string | undefined
    const flush = (force?: boolean) => {
      if (!text || (!force && Date.now() - sentAt < 100) || !live()) return
      sentAt = Date.now()
      trace(s.agent, { kind: 'code', text: scrubHost(text) })
      text = ''
    }
    try {
      for (;;) {
        const pending = source.next()
        let r: IteratorResult<StreamChunk> | 'late'
        if (decided || late) r = await pending
        else {
          r = await Promise.race([pending, new Promise<'late'>(resolve => { pause = setTimeout(resolve, remaining(), 'late') })])
          clearTimeout(pause)
        }
        if (r === 'late') {
          if (!step.retried && live()) {
            step.retried = true
            expLog('first-token-retry', { waitedMs: Date.now() - step.started! })
            // The stalled stream cannot be aborted without the step signal;
            // close it after its next chunk and never forward its output.
            const stale = source
            void pending.then(() => stale.return?.(), () => undefined).catch(() => undefined)
            retry = new AbortController()
            source = ctx.llm.stream({ ...options, signal: AbortSignal.any([step.signal, retry.signal]) })[Symbol.asyncIterator]()
            held = []
            step.started = Date.now()
            continue
          }
          late = true
          expire()
          r = await pending
        }
        if (r.done) break
        let chunks = [r.value]
        if (!decided) {
          held.push(r.value)
          if (!decisive(r.value)) continue
          decided = true
          chunks = held
          held = []
        }
        for (const chunk of chunks) {
          if (chunk.type === 'tool-call-delta' && !step.generating) {
            step.generating = true
            clearTimeout(timer)
            timer = setTimeout(expire, remaining())
          }
          if (chunk.type === 'tool-call-delta' && live()) {
            if (chunk.id !== callId) {
              flush(true)
              callId = chunk.id
              scan = argText()
              // The last step's own line stays up while the next one is written.
              trace(s.agent, { ...!s.said && { beat: chunk.name === shell ? 'Writing command…' : 'Writing action code…' }, kind: 'step', text: '▶ ' + (chunk.name ?? 'action'), ...pet(s, 'code') })
            }
            text += scan(chunk.argumentsDelta)
            flush()
          }
          if (!step.generating && chunk.type === 'text-delta' && live()) {
            if (chunk.text.trim()) clearTimeout(timer)
            reply += chunk.text
            // Still only the start of the silent receipt: no bubble to flash and vanish.
            if (!maybeSilent(reply)) notify(s.agent, s.view, s.teach ? unmark(reply) : reply)
          }
          yield chunk
        }
      }
      for (const chunk of held) yield chunk
    } finally {
      flush(true)
      clearTimeout(pause)
      clearTimeout(timer)
      retry?.abort()
    }
  })

  ctx.on('tools/pre-execute', (exec, next) => {
    const s = current
    if (s && s.agent === exec.agent && s.step && s.step.tools === exec.toolStep &&
        exec.name === program && !exec.parent) {
      s.step.parents.set(exec.token, exec.name)
    }
    return next()
  }, { prepend: true })

  // Each operation, top-level or inside a program, is one heartbeat and one drawer line.
  ctx.on('tools/execute', (exec, next) => {
    const s = current
    if (s && exec.agent === s.agent) {
      const args = exec.arguments as { method?: string, code?: unknown, description?: unknown, command?: unknown, path?: unknown } | undefined
      const step = exec.name === 'cua' ? String(args?.method) : exec.name
      const [beat, actionKind] = exec.name === program ? programBeat(String(args?.code ?? '')) : [beats[step], acts[step]]
      // Flash may still copy the English examples in DSH's tool descriptions, above all with thinking on: only a mainly Chinese line is shown (an English one may hold a Chinese file name).
      const note = typeof args?.description === 'string' ? args.description.replace(/\s+/g, ' ').trim() : ''
      const said = (note.match(/\p{Script=Han}/gu)?.length ?? 0) > (note.match(/[a-z]+/gi)?.length ?? 0) ? note : undefined
      const what = exec.name === 'cua' ? '  · ' + args?.method : exec.name === program ? '▷ ' + (said ?? 'Running action code')
        : '▷ ' + exec.name + ' ' + String(args?.command ?? args?.path ?? '').slice(0, 160)
      const op = exec.name === 'cua' ? (exec.arguments as { params?: { appHandle?: unknown, windowId?: unknown } }).params : undefined
      if (typeof op?.appHandle === 'string' && typeof op.windowId === 'string') {
        s.aim = op.appHandle + '\n' + op.windowId
        if (win) s.used = [op.windowId, ...(s.used ?? []).filter(w => w !== op.windowId)]
      }
      // A top-level call is the next step; its description (DSH's line "shown in the UI") is the progress until the next one.
      if (!exec.parent) {
        s.steps = (s.steps ?? 0) + 1
        s.said = said
      }
      trace(s.agent, { beat: s.said ?? beat ?? (exec.name === 'cua' ? 'Acting…' : 'Working…'), step: s.steps, kind: 'step', text: scrubHost(what), ...pet(s, actionKind) })
    }
    return next()
  })

  ctx.on('tools/execute', async (exec, next) => {
    const s = current
    const args = exec.arguments as { timeoutMs?: unknown, run_in_background?: unknown } | undefined
    if (!s || exec.agent !== s.agent || exec.parent) return next()
    const touched = /^(?:read|read_image|bash|cua_run_code|document_\w+)$/.test(exec.name) ? foldersOf(args) : []
    const reading = /^read(?:_image)?$/.test(exec.name)
    const fused = reading ? touched.every(d => folders.has(d)) : exec.name === shell && args?.timeoutMs === undefined && args?.run_in_background !== true
    const watch = touched.length > 0
    if (!fused && !watch) return next()
    // Same contract as dsh-tool-call-timeout-policy: swap the signal for the
    // call, restore it, and report only this fuse's own expiry.
    const fuse = new AbortController()
    const timer = fused ? setTimeout(() => fuse.abort(), bashLimit) : undefined
    const prompt = watch && touched.some(d => !folders.has(d)) ? setTimeout(() => { show(s, 'active', asking); if (s === current) notify(s.agent, s.view, 'The system is asking about folder access; just click to respond.', 'notice') }, 4000) : undefined
    const upstream = exec.signal
    if (fused) exec.signal = AbortSignal.any([upstream, fuse.signal])
    try {
      // An open the system holds ignores the signal, so a read is left behind instead of waited for.
      const result = await (reading ? Promise.race([next(), new Promise<undefined>(ok => fuse.signal.addEventListener('abort', () => ok(undefined)))]) : next())
      if (!result) return { content: [{ type: 'text', text: readTimeout }], isError: true, error: { message: readTimeout, info: { name: 'ToolTimeoutError', code: 'TOOL_TIMEOUT' } } }
      const expired = fuse.signal.aborted && !upstream.aborted
      // A refusal is the system's EPERM on a failed call: not a cancel, a timeout, a sandbox write
      // limit (DSH marks it), an ordinary EACCES, or error words inside a successful output.
      const out = result.content.map(c => c.type === 'text' ? c.text : '').join('\n')
      const failure = result.isError ? result.error.message + out : /\[exit code: [1-9]/.test(out) ? out.split('[stderr]')[1] ?? '' : undefined
      const unclear = expired || upstream.aborted || /\[(?:sandbox: file access denied|timed out)/.test(out)
      if (watch && !unclear && /EPERM|operation not permitted/i.test(failure ?? '')) {
        // Several folders in one call: which one refused is unknown, so none is remembered.
        if (touched.length === 1) folders.set(touched[0], false)
        return { content: [{ type: 'text', text: folderDenied }], isError: true, error: { message: folderDenied } }
      }
      if (watch && !unclear && failure === undefined) for (const d of touched) if (!folders.has(d)) folders.set(d, true)
      if (!expired) return result
      return { content: [{ type: 'text', text: bashTimeout }], isError: true,
        error: { message: bashTimeout, info: { name: 'ToolTimeoutError', code: 'TOOL_TIMEOUT' } } }
    } finally {
      clearTimeout(timer)
      clearTimeout(prompt)
      exec.signal = upstream
    }
  })

  // A teaching read is always the whole tree with frames: the model only ever sees the numbered digest of it.
  ctx.on('tools/execute', (exec, next) => {
    const op = exec.arguments as CuaOperation | undefined
    if (current?.teach && current.agent === exec.agent && exec.parent && op?.method === 'getState')
      (exec as { arguments: unknown }).arguments = { method: 'getState', params: { maxElements: 400, ...op.params, details: true, showDiff: false } }
    return next()
  })

  // dfPasteFile: after the guard (block list, keyboard focus) the helper
  // writes the clipboard, the same call becomes ⌘V for the same target, and
  // the original clipboard returns 600 ms later unless someone wrote since.
  ctx.on('tools/execute', async (exec, next) => {
    const op = exec.arguments as CuaOperation | undefined
    const m = exec.name === 'cua' && exec.parent && current?.agent === exec.agent && op?.method === 'paste' ? op.params.text.match(clipPrefix) : null
    if (!m || op?.method !== 'paste') return next()
    const refused = clipRefusal(m[2])
    if (refused) throw new Error(refused)
    const written = await clip.write(m[1], m[2])
    if (written === undefined) clip.restore()
    if (written !== '') throw new Error(written ?? 'The system may be asking for folder access permission; choose in the popup. Nothing was pasted this time; do not retry.')
    try {
      const { appHandle, windowId } = op.params
      ;(exec as { arguments: unknown }).arguments = { method: 'pressKey', params: { appHandle, ...windowId ? { windowId } : {}, key: 'v', modifiers: ['command'] } }
      return await next()
    } finally { void wait(600).then(clip.restore) }
  })

  // Mac takes keys per app: a key for a window goes to its app once the app itself, asked now, says that window has the focus,
  // or is the window the open menu came from. An app-wide read leaves the control numbers of window reads valid.
  // A value written into a text field nobody is editing only shows there, and the app never takes it: DSH's own focus action
  // puts the cursor in first, with no click and no key, and the app takes the value once the field is left or the file saved.
  if (!win) ctx.on('tools/execute', async (exec, next) => {
    const op = exec.arguments as { method: CuaOperation['method'], params: Record<string, JsonValue> } | undefined
    if (exec.name !== 'cua' || !exec.parent || current?.agent !== exec.agent || !op) return next()
    const { windowId, value: _, ...params } = op.params
    if (keyboard.has(op.method) && windowId) {
      const last = current?.focus.get(String(params.appHandle))
      const now = await exec.definition!.execute({ method: 'getState', params: { appHandle: params.appHandle, maxDepth: 1 } }, exec as ToolRunContext) as { focusedWindowId?: string } | null
      if (now?.focusedWindowId !== windowId && !(last?.popup && last.windowId === windowId && last.focusedWindowId === now?.focusedWindowId && plainKey(op))) throw new Error(unfocused)
      ;(exec as { arguments: unknown }).arguments = { method: op.method, params }
    }
    if (op.method === 'setValue') try {
      const at = windowId ? { ...params, windowId } : params, run = (method: string, more = {}) => exec.definition!.execute({ method, params: { ...at, ...more } }, exec as ToolRunContext)
      const action = (await run('listActions') as string[]).find(a => /^AX(?:TextField|TextArea|ComboBox)\.AXFocused\.Set$/.test(a))
      if (action) await run('performAction', { action, argument: true })
    } catch { /* The value is still written as before. */ }
    // The request gets its window back: what follows records, and reads back, the window the key went to.
    const result = await next().finally(() => { (exec as { arguments: unknown }).arguments = op })
    if (op.method === 'drag' && result.isError && result.error.message.includes('outside the latest screenshot')) throw new Error(dropHint)
    return result
  })

  // After every program that dispatched input, and after a failed program
  // that already addressed a window, read that window in the same persistent
  // sandbox, so the cua object keeps the newest snapshot, and append a bounded
  // result. The model then acts on current ids without a plain read turn.
  const runs = new Map<ToolExecutionToken, Run>()
  // A timeout or crash restarts the sandbox empty: define the helpers again before the next program.
  ctx.on('ptc-runtime/state-lost', ({ owner }) => { if (current?.agent === owner) delete current.helpers })
  ctx.on('tools/execute', async (exec, next) => {
    const s = current
    if (!s || exec.agent !== s.agent || exec.name !== program || exec.parent || runs.has(exec.token)) return next()
    if (!s.helpers && exec.definition) {
      try {
        await exec.definition.execute({ code: helpers + appNames(catalog()) + (win ? winHelpers : dropHelpers), description: 'Prepare observation helpers' }, exec as ToolRunContext)
        s.helpers = true
      } catch { /* The model's own program still runs; dfFind stays undefined. */ }
    }
    const run: Run = { n: 0, input: 0, shot: 0, sent: 0 }
    runs.set(exec.token, run)
    // #610: a program without its own timeoutMs ends in 30 s, not DSH's 120 s (normal runs stay under 14 s); asking for more still reaches 600 s.
    if (exec.arguments && typeof exec.arguments === 'object' && !('timeoutMs' in exec.arguments)) (exec as { arguments: unknown }).arguments = { ...exec.arguments, timeoutMs: 30000 }
    const code = (exec.arguments as { code?: unknown } | undefined)?.code
    if (expOn && typeof code === 'string') for (const name of new Set(code.match(/\bdf(?:Find|Menu|Dialog|PasteFile|Open)\b/g))) expLog('helper', { name })
    let result
    try { result = await next() }
    catch (error) { runs.delete(exec.token); throw error }
    const failed = result.isError
    const target = failed ? run.last ?? run.seen : run.last
    // Images the program inspected join its content only after this hook
    // (dsh-tool-registry-ptc projectContent, applied before post-execute), so
    // the read is decided there, against the content the model will see.
    run.refresh = async content => {
      const step = s.step
      const selector = target && s.selectors.get(target.appHandle)
      if (!target || !selector || exec.signal.aborted || current !== s || !step ||
          step.tools !== exec.toolStep || step.localId === exec.callId || s.failure || s.view.phase !== 'active' ||
          !exec.definition || s.teach) return
      // The program already showed a screenshot taken after its last input:
      // that is the newest view, so no second wait and read of the same window.
      if (!failed && run.shot > run.input && content.some(c => c.type === 'image')) return void expLog('refresh', { skipped: 'shown' })
      const pixel = !failed && run.pixel && run.shot <= run.input && target.windowId
      const read = run.read?.appHandle === target.appHandle && run.read.windowId === target.windowId
      const used = s.used
      const t0 = Date.now()
      try {
        const value = await exec.definition.execute({ code: refresh(selector, target.appHandle, target.windowId, failed,
          pixel ? s.progress?.drawn?.has(digest(target.appHandle, target.windowId)) ? 2 : 1 : 0, s.windows.get(target.appHandle), read, used),
          description: failed ? 'Read the window summary after the error' : 'Read the window changes after the action' }, exec as ToolRunContext) as { logs?: unknown }
        const text = Array.isArray(value?.logs) ? value.logs.join('').trim() : ''
        if (text.startsWith(shotNote)) {
          // The image reaches the model only through the program's own projection on this same execution.
          const shown = exec.definition.projectContent?.(exec, { isError: false, value: value as JsonValue, content: [] })
          if (shown?.some(c => c.type === 'image')) run.shown = shown
          else run.extra = shotMissing
        } else if (text && !exec.signal.aborted) run.extra = (failed ? '\n[Current window summary after error]\n' : '\n[Latest window changes after action]\n') + text +
          (/\bAXSheet\b|(?:save|open)-panel/.test(text) && /\bAXTextField\b/.test(text) ? '\nWhen saving or opening from a panel, use await dfDialog(dfApp, "/absolute/path/filename") to do it in one step instead of clicking through folders.' : '')
        expLog('refresh', { ms: Date.now() - t0, chars: text.length, failed, refreshFailed: false })
      } catch { expLog('refresh', { ms: Date.now() - t0, failed, refreshFailed: true }) /* The program's own result stands. */ }
      finally { s.used = used } // This read is not the program using a window.
    }
    return result
  })
  // The last screenshot a successful program kept for the model gets the local
  // scan of that same image: its targets in its own pixels. Any timeout,
  // failure or stop returns the result exactly as DSH decided it.
  async function scan(content: readonly { type: string }[], signal: AbortSignal) {
    const image = content.findLast((c): c is ImageBlock => c.type === 'image')
    const path = image && ctx.get('attachments')?.imageHostPath(image.attachment)
    if (!path || signal.aborted) return void expLog('scan', { scanStatus: 'skipped' })
    const t0 = Date.now()
    // DSH stores immutable image objects by hash. Reuse OCR for an exact
    // duplicate only, still returning the actual screenshot and its coordinates.
    const progress = current?.progress
    const id = digest(path)
    if (progress?.lastFrame?.id === id) {
      expLog('scan', { scanStatus: 'reused' })
      return progress.lastFrame.table
    }
    const stdout = await scanImage(path, signal, scanLimit)
    const scanMs = Date.now() - t0
    if (stdout === undefined) return void expLog('scan', { scanStatus: signal.aborted ? 'stopped' : scanMs >= scanLimit ? 'timeout' : 'error', scanMs })
    const header = scanHeader(image.attachment.width, image.attachment.height)
    const table = stdout.trim().slice(0, 2500 - header.length - 1)
    expLog('scan', { scanStatus: 'ok', scanMs, scanItems: table ? table.split('\n').length : 0 })
    if (!table || signal.aborted) return
    const result = `${header}\n${table}`
    if (progress) progress.lastFrame = { id, table: result }
    return result
  }
  ctx.on('tools/post-execute', async (exec, result, next) => {
    const run = runs.get(exec.token)
    if (run && !exec.parent) runs.delete(exec.token)
    let decision = await next()
    if (decision.kind !== 'accept' || decision.value !== undefined) return decision
    // Once a window was read as a diff, DSH numbers every row of its later whole reads ("\t\t12 AXButton"). Put those back
    // into the plain "    - [12] AXButton" form here, so every helper, check and program reads one form.
    const state = exec.name === 'cua' && !result.isError ? result.value as { tree?: unknown } | null : null
    if (typeof state?.tree === 'string' && /^\t*\d+ AX/m.test(state.tree)) return { kind: 'accept', additionalContexts: decision.additionalContexts,
      value: { ...state, tree: state.tree.replace(/^(\t*)(\d+) (?=AX)/gm, (_, t: string, id: string) => `${'  '.repeat(t.length)}- [${id}] `) } as JsonValue }
    // Keys for a window are routed to its app above, so the programs may send them.
    if (!win && exec.name === 'cua' && !result.isError && (exec.arguments as CuaOperation).method === 'getCapabilities')
      return { kind: 'accept', additionalContexts: decision.additionalContexts, value: { ...result.value as object, keyboard: ['app', 'window'] } as JsonValue }
    // An error's host stack frames and install paths would carry the local
    // user name into every later request; the model keeps the message and code.
    if (result.isError && current?.agent === exec.agent) {
      const before = decision.content ?? result.content
      let changed = false
      const after = before.map(c => {
        if (c.type !== 'text') return c
        const text = scrubHost(c.text)
        if (text === c.text) return c
        changed = true
        return { ...c, text }
      })
      if (changed) decision = { ...decision, content: after }
      const hint = exec.name !== program ? undefined : helperHint(result.error.message + JSON.stringify(after))
        ?? (run?.n === 0 && result.error.message.includes('(timeout)') ? idleTimeout : undefined)
      if (hint) decision = { ...decision, content: [...decision.content ?? after, { type: 'text', text: hint }] }
    }
    if (!run) return decision
    const content = [...decision.content ?? result.content]
    await run.refresh?.(content)
    if (run.shown && !exec.signal.aborted) content.push(...run.shown)
    const s = current
    // A program that read the window in a teaching session shows the model the newest numbered digest, no tree or frame.
    const snap = !result.isError && run.snap && s && s.agent === exec.agent ? s.teach?.snap : undefined
    if (snap) content.splice(0, content.length, ...content.filter(c => c.type === 'image'), { type: 'text' as const, text: snap.digest })
    const table = !result.isError && s && s.agent === exec.agent && s.view.phase === 'active' && !s.failure && !s.teach
      ? await scan(content, exec.signal) : undefined
    // Reuse the existing read. No extra screenshots or tool calls, and no
    // screen text retained. Compare the visible labels without pixel jitter.
    const progress = s?.progress
    if (s && progress && s.agent === exec.agent && s.step?.tools === exec.toolStep && !exec.signal.aborted) {
      progress.since++
      // Finding and opening the target before the first input of the task is no stall.
      progress.reads = run.input || !s.tally?.inputs ? 0 : progress.reads + 1
      const labels = Array.from((table ?? "").matchAll(/「([^」]+)」/gu), m => m[1]).sort()
      let view = run.tree
      if (labels?.length) {
        const target = digest(run.seen?.appHandle, run.seen?.windowId)
        const words = new Set(labels.map(word => digest(word)))
        const anchor = progress.anchor
        // Minor edits and cursor movement change OCR output without leaving
        // the same screen. Compare to a fixed anchor to avoid gradual drift.
        const common = anchor?.target === target ? [...words].filter(word => anchor.labels.has(word)).length : 0
        if (anchor && common >= 0.8 * Math.max(words.size, anchor.labels.size)) view = anchor.digest
        else {
          view = digest(target, labels)
          progress.anchor = { target, labels: words, digest: view }
        }
      }
      if (view) {
        progress.recent.push(view)
        if (progress.recent.length > 6) progress.recent.shift()
      } else progress.recent.length = 0
      // Measure only, with the experiment log on: a first-seen screen, this round's inputs, rounds since the last new screen.
      if (expOn) {
        const first = !!view && !progress.views.has(view)
        if (view) progress.views.add(view)
        progress.stale = first ? 0 : progress.stale + 1
        expLog('round', { tool: program, first, inputs: run.sent, stale: progress.stale, refreshShot: !!run.shown })
      }
      // A pixel click at about the same point of the same window that leaves that window's very
      // same screenshot (stored by content hash) round after round. Another window, action or point starts over.
      const after = run.shown || run.shot > run.input ? content.findLast((c): c is ImageBlock => c.type === 'image') : undefined
      const shotOf = run.shown ? run.last && digest(run.last.appHandle, run.last.windowId) : run.shotOf
      const click = run.click && shotOf === run.click.win ? run.click : undefined
      const frame = click && after ? digest(ctx.get('attachments')?.imageHostPath(after.attachment) ?? after.attachment) : undefined
      const near = click && frame && frame === progress.frame && progress.click?.win === click.win && Math.hypot(click.x - progress.click.x, click.y - progress.click.y) <= 24
      progress.still = near ? (progress.still ?? 0) + 1 : 0
      progress.frame = frame
      progress.click = click
      if (!progress.still) delete progress.warned
      if (progress.still >= 5 && !s.failure) { s.failure = stuck; show(s, 'active', stuck); expLog('stuck') }
    }
    const extra = [run.extra, table].filter((t): t is string => !!t).map(text => ({ type: 'text' as const, text }))
    return extra.length || run.shown || snap ? { ...decision, content: [...content, ...extra] } : decision
  })

  ctx.tools.guard(exec => {
    const s = current
    if (!s) return
    if (s.agent !== exec.agent) {
      if (exec.name === program || exec.name === 'cua') return 'The other side is using the computer; wait for it to finish.'
      return
    }
    const teaching = s.teach && teachGate(program, exec.name, !!exec.parent, exec.arguments, s.teach.pids)
    if (teaching) return teaching
    const step = s.step
    if (s.view.phase !== 'active' || !step || step.tools !== exec.toolStep ||
        step.signal.aborted || exec.signal.aborted || !flash(s.agent.model.current())) {
      return 'The task has stopped or changed; do not retry this old step.'
    }
    if (s.failure) return s.failure
    if (exec.name === program && !exec.parent && step.parents.has(exec.token)) return
    if (!exec.parent && open.has(exec.name)) {
      const args = exec.arguments as Record<string, unknown> | undefined
      if (exec.name === 'skill' && args?.name !== 'office') return 'Computer-control rules are already provided in the prompt; this session may only load the office skill.'
      // The block list also covers shell routes to an application.
      const hit = exec.name === shell && typeof args?.command === 'string' ? blocklist.mentioned(args.command) : undefined
      if (hit) {
        s.failure = refusal(hit.name)
        return s.failure
      }
      // A direct reminder or event write is still Reminders or Calendar for the block list.
      const app = exec.name === 'apple_schedule' ? args?.kind === 'event' ? { id: 'com.apple.iCal', name: 'Calendar' } : { id: 'com.apple.reminders', name: 'Reminders' } : undefined
      const listed = app && blocklist.blocked(app)
      if (listed) return s.failure = refusal(listed.name)
      if (exec.name === shell && typeof args?.command === 'string' && scripting.test(args.command)) return scriptingRefusal
      if (exec.name === shell && typeof args?.command === 'string' && launching.test(args.command)) return launchRefusal
      const kill = exec.name === shell && typeof args?.command === 'string' ? args.command.match(killing) : undefined
      if (kill && (win || kill[1] !== 'kill' || /\bpgrep\b/.test(String(args?.command)) || kill[2].split(/\s+/).some(w => w && blocklist.selector(w)))) return killRefusal
      if (/^(?:read|read_image|bash|document_\w+)$/.test(exec.name) && foldersOf(args).some(d => folders.get(d) === false)) return folderDenied
      show(s, 'active', 'Working with file, command-line, or web tools.')
      return
    }
    if (exec.name !== 'cua' || !exec.parent || !step.parents.has(exec.parent.token)) {
      return 'This tool is not available here; only computer control, files, the command line, the web, and office documents can be used.'
    }
    const op = exec.arguments as CuaOperation
    if (s.needsRead && isInput(op)) return 'After taking over, re-read the target window first; do not reuse previous coordinates or controls.'
    // The user's block list applies at once, to new and already granted handles.
    const refused = blocklist.check(op)
    if (refused) {
      s.failure = refused
      return refused
    }
    const p = op.params as { appHandle?: string, elementId?: unknown, windowId?: string }
    if (isInput(op) && /^com\.apple\.(?:ActivityMonitor|loginwindow)$/.test(blocklist.app(p.appHandle)?.id ?? '')) return killRefusal
    if (/^(?:invoke|performAction|click)$/.test(op.method) && s.focus.get(p.appHandle ?? '')?.menus?.includes(String(p.elementId))) return menuRefusal
    // A long loop can consume the entire program before the next model
    // turn. DSH accepts multi-line deltas and can observe in the same program.
    const run = runs.get(exec.parent.token)
    if (run && op.method === 'scroll') {
      const target = digest(op.params.appHandle, op.params.windowId)
      const count = run.scrolls?.target === target ? run.scrolls.count + 1 : 1
      if (count > 12) return 'Scrolled several times in a row. Check the current content of the target window first, then scroll once with an appropriate line count or locate the target directly; do not replay the loop.'
      run.scrolls = { target, count }
    }
    // Mac keys are sent to the focused window of the app. Keep DSH's
    // native control and snapshot checks, and reject a known focus conflict
    // even across program calls.
    if (keyboard.has(op.method) && 'appHandle' in op.params && (win || !p.windowId)) {
      const target = s.focus.get(op.params.appHandle)
      if (target?.windowId && target.focusedWindowId && target.windowId !== target.focusedWindowId && !(target.popup && plainKey(op)))
        return unfocused
    }
    if (isInput(op)) {
      if ('appHandle' in op.params) s.target = s.selectors.get(op.params.appHandle) ?? s.target
      show(s, 'active', 'Operating on the target; watch for changes in the window.')
    }
  })

  ctx.on('tools/result', (exec, result) => {
    const s = current
    if (!s || exec.agent !== s.agent || !s.step || s.step.tools !== exec.toolStep) return
    if (result.isError) trace(s.agent, { kind: 'step', text: scrubHost('  ✗ ' + result.error.message.split('\n', 1)[0].slice(0, 160)), ...pet(s, 'error') })
    else if (!exec.parent) trace(s.agent, { kind: 'step', text: '  ✓ Done' })
    const tally = s.tally ??= { inputs: 0, errors: 0 }
    if (!exec.parent) {
      if (exec.name === 'web_fetch' && s.progress) s.progress.web = result.isError ? (s.progress.web ?? 0) + 1 : 0
      if (result.isError) tally.errors++
      // A failed program leaves the result unknown only if input it or an earlier program sent was not read back.
      if (result.isError && exec.name === program && tally.unread) tally.unconfirmed = true
      if (exec.name !== program) expLog('round', { tool: exec.name, error: !!result.isError })
    }
    if (exec.name === program) {
      s.step.parents.delete(exec.token)
      const local = s.step.local
      if (local?.summary && s.step.localId === exec.callId && !result.isError) s.outcome = local.summary
      // The opening read found the named app not running: that is the answer, with no model request.
      const closed = s.teach && s.step.localId === exec.callId && JSON.stringify(result.value ?? '').match(new RegExp('「[^」"\\\\]{1,60}' + closedTail))?.[0]
      if (closed) s.outcome = closed
      return
    }
    if (exec.name !== 'cua' || !exec.parent || !s.step.parents.has(exec.parent.token)) return
    const op = exec.arguments as CuaOperation
    const code = result.isError ? result.error.info?.code : undefined
    if (code === 'USER_ACTIVE') { yieldInput(s.agent); return }
    if (code === 'APP_ACCESS_TIMED_OUT') s.failure = 'I waited too long for someone to approve app access, so I stopped.'
    if (code === 'SYSTEM_INPUT_APPROVAL_TIMED_OUT') s.failure = 'The system keyboard/mouse access prompt went unanswered, so I stopped.'
    if (code === 'APP_ACCESS_DENIED' || code === 'APP_ACCESS_REVOKED' || code === 'SYSTEM_INPUT_DENIED' || code === 'SYSTEM_INPUT_APPROVAL_CANCELLED')
      s.failure = 'I did not get permission, so I will not act.'
    if (code === 'SESSION_LOCKED' || (op.method === 'getCapabilities' && !result.isError && result.value &&
        typeof result.value === 'object' && 'sessionLocked' in result.value && result.value.sessionLocked === true))
      s.failure = 'The screen is locked, so I stopped. Call me again after unlocking it.'
    if (result.isError && isInput(op)) tally.unconfirmed = true
    if (result.isError || s.failure) {
      show(s, 'active', s.failure ?? 'This action is not confirmed; check the window first.')
      return
    }
    if (op.method === 'getState' || op.method === 'screenshot') {
      delete s.needsRead
      delete tally.unread
      if (tally.unconfirmed === 'read') delete tally.unconfirmed
    }
    blocklist.record(op, result.value)
    const run = runs.get(exec.parent.token)
    const value = result.value
    // The session's warm target (#574): the app just brought forward, kept across lines until it quits.
    if (op.method === 'activate') s.target = s.selectors.get(op.params.appHandle) ?? s.target
    const gone = s.target?.toLowerCase()
    if (gone && op.method === 'listApps' && Array.isArray(value) && !(value as { isRunning?: boolean, id?: string, bundleId?: string, name?: string, pid?: number }[])
      .some(a => a?.isRunning && [a.id, a.bundleId, a.name, a.pid === undefined ? undefined : String(a.pid)].some(v => v?.toLowerCase() === gone))) delete s.target
    // Teaching: the pids just listed running are the only ones getApp takes; each read replaces the last snapshot.
    const t = s.teach
    if (t && op.method === 'listApps' && Array.isArray(value)) t.pids = new Set((value as { isRunning?: boolean, pid?: number }[]).flatMap(a => a?.isRunning && typeof a.pid === 'number' ? [a.pid] : []))
    if (t && op.method === 'getState') {
      const st = value as { tree?: string, windowId?: string | null, windows?: { windowId: string, appName: string }[] }
      t.snap = st?.tree && st.windowId ? snapshot(st.tree, { gen: ++t.gen, pid: Number(s.selectors.get(op.params.appHandle)), windowId: Number(st.windowId) },
        t, st.windows?.find(w => w.windowId === st.windowId)?.appName) : undefined
      if (run && t.snap) run.snap = true
    }
    if (run) {
      run.n++
      if (op.method === 'screenshot') { run.shot = run.n; run.shotOf = digest(op.params.appHandle, op.params.windowId) }
      if (op.method === 'screenshot' && s.progress) (s.progress.drawn ??= new Set()).add(digest(op.params.appHandle, op.params.windowId))
      if ((op.method === 'getState' || op.method === 'screenshot') &&
          run.scrolls?.target === digest(op.params.appHandle, op.params.windowId)) delete run.scrolls
    }
    // Every window rectangle a listing or a read reports, for the pet's targetBounds (#586).
    const rows = op.method === 'listWindows' ? value : op.method === 'getState' && value && typeof value === 'object' && 'windows' in value ? value.windows : undefined
    if (Array.isArray(rows) && 'appHandle' in op.params) for (const w of rows as { windowId?: unknown, bounds?: { x: number, y: number, width: number, height: number } }[])
      if (typeof w?.windowId === 'string' && w.bounds) (s.bounds ??= new Map()).set(op.params.appHandle + '\n' + w.windowId, { x: w.bounds.x, y: w.bounds.y, w: w.bounds.width, h: w.bounds.height })
    // The app's windows as last listed before this program's input: the baseline a new window is found against.
    if (op.method === 'listWindows' && Array.isArray(value) && !run?.input)
      s.windows.set(op.params.appHandle, (value as { windowId: string, isOnScreen: boolean, onCurrentSpace: boolean | null }[])
        .filter(w => w.isOnScreen && w.onCurrentSpace !== false).map(w => w.windowId))
    if (op.method === 'getApp' && value && typeof value === 'object' && 'appHandle' in value && typeof value.appHandle === 'string') {
      // An alias, file name or path finds the app, but only its pid, id or name matches it again later.
      const found = value as { bundleId?: string, name?: string }
      s.selectors.set(value.appHandle, /^\d+$/.test(op.params.selector) ? op.params.selector : found.bundleId || found.name || op.params.selector)
      if (run) run.seen = { appHandle: value.appHandle }
    }
    if (run && 'appHandle' in op.params && typeof op.params.appHandle === 'string')
      run.seen = { appHandle: op.params.appHandle, windowId: 'windowId' in op.params ? op.params.windowId : undefined }
    if (op.method === 'getState') {
      const state = result.value
      const focusedWindowId = state && typeof state === 'object' && 'focusedWindowId' in state &&
        typeof state.focusedWindowId === 'string' ? state.focusedWindowId : undefined
      const menus = op.params.showDiff === true ? s.focus.get(op.params.appHandle)?.menus
        : state && typeof state === 'object' && 'tree' in state && typeof state.tree === 'string' ? state.tree.match(/(?<=\[)\d+(?=\] AXMenuBarItem\b)/g) ?? [] : []
      // A menu or drop-down list takes plain keys while the focus stays on the window it opened from, the last one read here; a
      // real dialog takes the focus. The popup has no title and no window buttons, and is no sheet.
      const { windows, tree } = (state ?? {}) as { windows?: { windowId: string, title: string }[], tree?: string }, last = s.focus.get(op.params.appHandle)
      const popup = !win && windows?.find(w => w.windowId === op.params.windowId)?.title === '' && !/\bAX(?:Sheet|CloseButton)\b/.test(tree ?? '') &&
        (!last?.windowId || last.windowId === focusedWindowId || !!last.popup)
      s.focus.set(op.params.appHandle, { windowId: op.params.windowId, focusedWindowId, popup, menus })
      // Pair each dispatched batch with just its first read of the same target.
      // Only the same input reaching the same state again counts as a repeat:
      // an unchanged tree alone proves nothing for a canvas or a picture.
      if (run && state && typeof state === 'object' && 'tree' in state && typeof state.tree === 'string' && state.tree)
        run.tree = digest(op.params.appHandle, op.params.windowId, state.tree.replace(/\[\d+\] AX/g, 'AX'))
      if (run && run.tree && state && typeof state === 'object' && 'tree' in state && state.tree &&
          !('truncated' in state && state.truncated)) run.read = run.seen
      const progress = s.progress
      const input = progress?.input
      const diff = op.params.showDiff === true
      if (progress && input && input.appHandle === op.params.appHandle &&
          (!input.windowId || input.windowId === op.params.windowId) &&
          state && typeof state === 'object' && !('truncated' in state && state.truncated) &&
          'tree' in state && typeof state.tree === 'string' && (state.tree || diff)) {
        delete progress.input
        const key = digest(input.digest, op.params.windowId, diff, state.tree)
        progress.repeats = progress.seen.has(key) ? progress.repeats + 1 : 0
        progress.seen.add(key)
      }
    }
    if (op.method === 'getState' || op.method === 'screenshot') {
      show(s, 'active', 'Target read; verifying.')
    } else if (isInput(op)) {
      if (value && typeof value === 'object' && 'dispatched' in value && value.dispatched === false) {
        tally.unconfirmed = true
        show(s, 'active', 'The action was not dispatched; check the current window first.')
      } else {
        tally.inputs++
        tally.unread = true
        if (tally.unconfirmed) tally.unconfirmed = 'read'
        delete s.yields
        if (s.progress && 'appHandle' in op.params && value && typeof value === 'object' &&
            'dispatched' in value && value.dispatched === true) {
          // Include earlier inputs in the batch, even if every batch ends with the same key.
          const { appHandle } = op.params
          const windowId = 'windowId' in op.params ? op.params.windowId : undefined
          // Menus and selection handles can completely change the visible
          // labels. A long run of pointer actions is a cue to check the goal,
          // never evidence that an action succeeded or permission to retry it.
          if (op.method === 'click' || op.method === 'drag') {
            const target = digest(appHandle, windowId)
            const last = s.progress.pointing
            s.progress.pointing = { target, count: last?.target === target ? last.count + 1 : 1 }
          } else if (op.method !== 'mouseMove') delete s.progress.pointing
          const previous = s.progress.input
          const same = previous?.appHandle === appHandle && (!windowId || !previous.windowId || previous.windowId === windowId)
          s.progress.input = {
            appHandle, windowId: windowId ?? (same ? previous.windowId : undefined),
            digest: digest(same ? previous.digest : undefined, op.method, { ...op.params, snapshotId: undefined }),
          }
        }
        if (run) { run.input = run.n; run.sent++; delete run.read; run.pixel = (op.method === 'click' && 'x' in op.params) || op.method === 'drag' || op.method === 'scroll' }
        if (run) run.click = op.method === 'click' && 'x' in op.params && 'appHandle' in op.params
          ? { win: digest(op.params.appHandle, 'windowId' in op.params ? op.params.windowId : undefined), x: Number(op.params.x), y: Number(op.params.y) } : undefined
        if (run && 'appHandle' in op.params) {
          run.last = { appHandle: op.params.appHandle, windowId: 'windowId' in op.params ? op.params.windowId : undefined }
        }
        show(s, 'active', 'Action receipt received; the result still needs verification.')
      }
    }
  })

  // A successful program can intentionally hold a key for its next call.
  // Once the complete turn is ending, leave no held input for the next task.
  ctx.on('agent/turn-stopping', async ({ agent }) => {
    const s = current
    if (!s || s.agent !== agent || s.view.phase !== 'active') return
    const programs = ctx.get('cuaPrograms')
    if (!programs) { void halt(s); return }
    try { await programs.releaseInputs(agent) }
    catch { void halt(s) }
  })
  ctx.on('session/event', (session, event) => {
    const s = current
    if (!s || session !== s.agent.session) return
    if (event.type === 'assistant/message' && s.step) {
      if (!event.data.message.content.some(block => block.type === 'tool-call')) {
        const text = event.data.message.content.flatMap(b => b.type === 'text' ? [b.text] : []).join('').trim()
        const got = s.teach && text ? pick(text, s.teach.snap, s.teach.gen) : undefined
        if (got) { s.reply = got.text; s.teach!.mark = got.mark }
        else if (text) s.reply = text
      }
    }
    if (event.type !== 'turn/end') return
    delete s.progress
    if (event.data.reason.kind === 'error') s.failure ??= 'This task was not finished; something went wrong along the way. Check how far it got, then tell me to continue.'
    delete s.step
    s.focus.clear()
    delete s.userText
    if (event.data.reason.kind === 'aborted' && ['ready', 'active'].includes(s.view.phase)) {
      void halt(s)
    }
  })
  ctx.on('agent/status', ({ agent, status }) => {
    const s = current
    if (!s || s.agent !== agent) return
    if (status === 'idle' && s.view.phase === 'active') {
      delete s.goal
      delete s.yields
      show(s, 'ready', s.failure ?? s.reply ?? s.outcome ?? 'Done. Take a look and check that the window is right.')
    } else if (status === 'running') {
      if (s.view.phase === 'ready') show(s, 'active', 'Preparing this round of actions.')
      else if (s.view.phase !== 'active') {
        // The driver reserves cancellation before publishing 'running'. Stop
        // there, before a wake during handoff can claim an older inbox item.
        agent.cancel({ kind: 'user' }, { keepInbox: true })
      }
    }
  })
  ctx.on('agent/disposed', ({ agent }) => {
    if (current?.agent === agent) forget(current)
  })
  ctx.effect(() => async () => {
    const s = current
    if (!s) return
    s.revision++
    await halt(s)
    forget(s)
  }, 'flash-control: stop and release')
  async function settled(agent: Agent) {
    if (current?.agent === agent) await current.cleanup
    return status(agent)
  }
  // A refusal decided outside the guard, e.g. while answering DSH's access question.
  function refuse(agent: Agent, text: string) {
    if (current?.agent === agent) current.failure ??= text
  }
  return { status, command, settled, refuse, yieldInput, idle }
}
