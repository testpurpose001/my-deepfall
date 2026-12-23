import type { Known } from './blocklist.ts'
import { openApp, program } from './desktop.ts'

// Like Freefall instant, match the entire request or leave it to the planner.
// Quoted text and the lines below a header are data, never command syntax.
export type Instant = {
  name: string
  args: Record<string, unknown>
  summary?: string
  // The caller fills the opening read (dfDiscover) for this one request.
  observeOnly?: boolean
}

function desktop(command: string, quoted: string[], appId: (name: string) => string | undefined): Instant | undefined {
  const open = command.match(/^(?:open|launch|switch\s+to)\s+(.+)$/iu)
  const target = open?.[1]
  const app = target === '\0' ? quoted.shift() : target
  if (!app || !/^[\p{L}\d][\p{L}\d &+.-]{0,59}$/u.test(app) || quoted.length) return
  if (target !== '\0' && /\b(?:and|then|or|after|open|switch|click|close|input|enter|type|file|webpage|web page|window)\b|\./iu.test(app)) return
  // Only a name that is one known app: "open Notes and add a reminder to buy milk" is a task for the planner, not an app name.
  const id = appId(app)
  if (!id) return
  return { name: program, args: { code: openApp(id), description: 'Open and verify the app window' }, summary: 'Opened or switched to ' + app + '.' }
}

// The one installed or running app a name stands for: an exact name or id, else the one
// name ending in it ("Chrome" → "Google Chrome"), as openApp picks.
export function knownId(apps: readonly Known[], name: string): string | undefined {
  const q = name.toLowerCase()
  const ids = (hit: (n: string) => boolean) => [...new Set(apps.filter(k => [k.id, k.name, ...k.aliases].some(n => hit(n.toLowerCase()))).map(k => k.id))]
  const exact = ids(n => n === q), found = exact.length ? exact : ids(n => n.endsWith(' ' + q))
  return found.length === 1 ? found[0] : undefined
}

// A question or condition, and a denial or a choice: never a reason for a local step. Quoted text is data, not syntax.
const quotes = /“([^“”]+)”|"([^"]+)"|‘([^‘’]+)’/gu
const asking = /[?]|\b(?:can|could|would|should|will|may|might|do|does|did|is|are|am|was|were|have|has|had|if|whether|how|what|when|where|which|who|why|suppose|supposing|assuming|for example|e\.g\.)\b|deepfall/iu
const declining = /\b(?:not|no|never|don't|doesn't|won't|cannot|can't|avoid|or|without|only|just|instead|rather|skip|block|forbid)\b/iu
// The same checks over a whole line, for the opening read that may start the one app a line names (#586).
export const tentative = (text: string) => { const t = text.replace(quotes, '\0'); return asking.test(t) || declining.test(t) }

// appId resolves the app an open request names; unresolved, the request goes to the planner untouched.
export function instant(text: string, localizedId: (name: string) => string | undefined, appId = localizedId): Instant | undefined {
  if (/[\u0000-\u0009\u000b\u000c\u000e-\u001f\u007f]/u.test(text)) return
  const [header, ...body] = text.replace(/\r?\n$/u, '').split(/\r\n?|\n/u)
  const quoted: string[] = []
  const command = header.trim().replace(/^(?:please|help me(?:\s+to)?)\s*/iu, '').replace(/\.$/u, '')
    .replace(quotes, (_, a, b, c) => { quoted.push(a ?? b ?? c); return '\0' })
  if (body.length) return
  const shortcut = desktop(command, quoted, appId)
  if (shortcut) return shortcut
  // Only an explicit target and an imperative in the first clause justify
  // observing a window. Quoted material still cannot supply either one.
  const target = command.match(/^(?:in|on|inside|within|using)\s+([\p{L}\d][\p{L}\d.&+-]{0,39}?(?: [a-zA-Z\d&+.-]{1,24}){0,3})(?:\s*,\s*|\s+)((?:switch(?:\s+to)?|tap|click|select|choose|type|enter|write|show|display|adjust|set|change|drag|open|find|search)\b[^,.;]+)/iu)
  if (!target || asking.test(command)) return
  const [, app, action] = target
  if (/\b(?:or|and|as well as|current|this|that|application|program|window)\b/iu.test(app) || declining.test(action)) return
  const id = localizedId(app)
  if (/deepfall/iu.test(id ?? '')) return
  return { name: program, observeOnly: true, args: {} }
}
