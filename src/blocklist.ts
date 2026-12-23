import type { Context } from '@deepseek-ai/cordis'
import type {} from '@deepseek-ai/dsh-app-boot'
import type { CuaOperation } from '@deepseek-ai/dsh-cua/api'
import { defineDomain } from '@deepseek-ai/dsh-storage-domain'
import * as z from 'zod/mini'
import type { ZodType } from 'zod'
import { win } from './win.ts'

// The user's own list of applications Deepfall must not operate. Empty by
// default: every application is allowed. Only Deepfall itself is always
// excluded so the panel never drives its own window.
const text = z.string().check(z.minLength(1))
const entry = z.object({ name: text, id: z.optional(text), aliases: z.optional(z.array(z.string())) })
export type Blocked = z.infer<typeof entry>
export type Known = { id: string, name: string, aliases: string[] }
type App = { name?: string, id?: string }

// PowerShell's routes to an app on Windows: starting, opening, scripting or ending it.
const winShell = /\bStart-Process\b|\bsaps\b|\bInvoke-Item\b|\bii\b|-ComObject\b|\btaskkill\b|\bStop-Process\b|\bexplorer\b/iu
const self: Blocked = { name: 'Deepfall', id: 'app.deepfall.panel' }
const fold = (s: string) => s.normalize('NFKC').trim().toLowerCase()
// Settings' search asks the helper directly (CuaAccess control), past the host that adds the
// resource limit to a model's findApps, so the request carries it itself: the helper's schema
// requires maxAppMatches next to the query. The same 50 bound the picks below.
const picks = 50
export const findAppsParams = (query?: string) => ({ query: query?.trim() || null, maxAppMatches: picks })
// DSH names a found or listed app `displayName` (CuaAppInfo); a plain `name` is taken too.
export const pickApps = (rows: unknown) => (Array.isArray(rows) ? rows as { id?: unknown, displayName?: unknown, name?: unknown }[] : [])
  .map(r => ({ id: r?.id, name: r?.displayName ?? r?.name }))
  .filter((r): r is { id: string, name: string } => typeof r.id === 'string' && typeof r.name === 'string' && r.name.trim() !== '')
  .slice(0, picks)
export const refusal = (name: string) => '「' + name + '」 is on your block list, so I\'ll leave it alone.'

// Same storage as DSH's own application permissions (dsh-cua permission-store):
// one domain global per profile, so the list survives restarts of the host.
export function installBlocklist(ctx: Context, catalog: () => readonly Known[], changed: (apps: readonly Blocked[]) => void) {
  let apps: Blocked[] = []
  let domain: { global: { get(): { apps: Blocked[] }, set(v: { apps: Blocked[] }): Promise<void> }, close(): Promise<void> } | undefined
  let queue: Promise<unknown> = Promise.resolve()
  const loaded = (async () => {
    const storage = ctx.get('storageDomain')
    if (!storage) return ctx.logger.warn('The Deepfall block list cannot be saved to disk; changes will last only in memory for this session.')
    const opened = await storage.open(defineDomain({ name: 'deepfall_blocklist', version: 1, tables: {}, global: {
      // DSH validates with parse/safeParse only; the mini build keeps the bundle small.
      schema: z.object({ apps: z.array(entry) }) as unknown as ZodType<{ apps: Blocked[] }>, initial: { apps: [] } } }))
    domain = opened as unknown as typeof domain
    apps = [...domain!.global.get().apps]
    changed(apps)
  })().catch(e => ctx.logger.warn('Failed to read the Deepfall block list: %s', e))
  ctx.effect(() => () => { void loaded.then(() => domain?.close()) }, 'deepfall: close blocklist')

  // Running and discovered applications seen in this host, by selector.
  const seen = new Map<string, App>()
  const handles = new Map<string, App>()

  function resolve(text: string): Blocked {
    const key = fold(text)
    const hit = catalog().find(k => fold(k.id) === key || fold(k.name) === key || k.aliases.some(a => fold(a) === key))
    if (hit) return { name: hit.name, id: hit.id, aliases: [...new Set(hit.aliases.filter(a => a !== hit.name))] }
    return /^[\w-]+(\.[\w-]+)+$/u.test(text.trim()) ? { name: text.trim(), id: text.trim() } : { name: text.trim() }
  }
  function matches(e: Blocked, app: App) {
    if (e.id && app.id && fold(e.id) === fold(app.id)) return true
    return !!app.name && [e.name, ...e.aliases ?? []].some(n => fold(n) === fold(app.name!))
  }
  function blocked(app: App): Blocked | undefined {
    if (!app.name && !app.id) return
    return [self, ...apps].find(e => matches(e, app))
  }
  function save(next: Blocked[]) {
    const run = queue.then(async () => {
      await loaded
      apps = next
      if (domain) await domain.global.set({ apps })
      changed(apps)
      return apps
    })
    queue = run.catch(() => undefined)
    return run
  }

  return {
    ready: loaded,
    list: (): readonly Blocked[] => apps,
    add(name: string, id?: string) {
      const item = resolve(id ?? name)
      if (id) { item.id = id; if (name.trim()) item.name = name.trim() }
      if (!item.name) throw Error('Enter an app name or identifier.')
      if (matches(self, item)) throw Error('Deepfall itself is blocked from operation by default.')
      if (apps.some(e => (e.id && item.id && fold(e.id) === fold(item.id)) || fold(e.name) === fold(item.name)))
        return Promise.resolve(apps)
      return save([...apps, item])
    },
    remove(key: string) {
      return save(apps.filter(e => e.id !== key && e.name !== key))
    },
    // Admission for one nested cua operation. New and already granted handles alike.
    check(op: CuaOperation): string | undefined {
      const p = op.params as Record<string, unknown>
      const app = op.method === 'getApp' && typeof p.selector === 'string'
        ? seen.get(fold(p.selector)) ?? { id: p.selector, name: p.selector }
        : typeof p.appHandle === 'string' ? handles.get(p.appHandle) : undefined
      const hit = app && blocked(app)
      return hit ? refusal(hit.name) : undefined
    },
    blocked,
    // A shell command that launches or scripts a blocked application by name
    // or bundle id (on Windows, its picked path or app id). Deepfall itself is matched by its id only.
    mentioned(command: string): Blocked | undefined {
      if (win ? !winShell.test(command) : !/\bopen\b|osascript|tell\s+application|Application\(|\bshortcuts\b|\bkillall\b|\bpkill\b|\blsappinfo\b/iu.test(command)) return
      const text = fold(command)
      return [self, ...apps].find(e => [e.id, ...e === self ? [] : [e.name, ...e.aliases ?? []]]
        .some(n => !!n && fold(n).length > 1 && text.includes(fold(n))))
    },
    record(op: CuaOperation, value: unknown) {
      const rows = op.method === 'listApps' || op.method === 'findApps' ? value : undefined
      if (Array.isArray(rows)) for (const r of rows as { id?: string, identity?: string, pid?: number, displayName?: string }[]) {
        const app = { id: r.id, name: r.displayName }
        for (const key of [r.id, r.identity, r.pid && String(r.pid), r.displayName]) if (key) seen.set(fold(String(key)), app)
      }
      if (op.method === 'getApp' && value && typeof value === 'object' && 'appHandle' in value) {
        const v = value as { appHandle: string, name: string, bundleId?: string }
        const app = { name: v.name, id: v.bundleId }
        handles.set(v.appHandle, app)
        seen.set(fold((op.params as { selector: string }).selector), app)
      }
    },
    selector: (s: string) => seen.get(fold(s)),
    app: (handle?: string) => handle ? handles.get(handle) : undefined,
  }
}
export type Blocklist = ReturnType<typeof installBlocklist>
