import type { Context } from '@deepseek-ai/cordis'
import { defineDomain } from '@deepseek-ai/dsh-storage-domain'
import * as z from 'zod/mini'
import type { ZodType } from 'zod'

// The user's notebook, kept on this Mac and sent once per new session; the host judges every limit.
export const memoLimits = { total: 400, each: 60, count: 12, bytes: 1600 }
export const memoIntro = "User preferences (not authorization; the user's exact words take priority):"
// Visible characters as the panel's String.count: grapheme clusters after NFC.
const graphemes = new Intl.Segmenter('zh', { granularity: 'grapheme' })
export const chars = (s: string) => [...graphemes.segment(s)].length
const tidy = (s: string) => s.normalize('NFC').replace(/\s+/gu, ' ').trim()
// Passwords, codes, keys and tokens are refused whole: never stored, echoed or kept in history.
const secrets = [/\b(?:sk|pk|rk|ghp|gho|ghs|xox[abprs]|AKIA|AIza)[-_A-Za-z0-9]{12,}/u, /-----BEGIN [A-Z ]*PRIVATE KEY-----/u,
  /\beyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\./u, /(?:password|passwd|passcode|passphrase|secret(?:[ _-]?key)?|token|api[ _-]?key|verification code)\s*(?:is|[:=])\s*\S{4,}/iu,
  /(?=[A-Za-z0-9+/_-]*[A-Za-z])(?=[A-Za-z0-9+/_-]*\d)[A-Za-z0-9+/_-]{24,}/u]
export const secretLike = (s: string) => secrets.some(r => r.test(s))

export type MemoCheck = { ok: true, items: string[], chars: number } | { ok: false, reason: string }
export function checkMemo(raw: readonly unknown[]): MemoCheck {
  const items = [...new Set(raw.filter((x): x is string => typeof x === 'string').map(tidy).filter(Boolean))]
  const total = items.reduce((n, i) => n + chars(i), 0)
  const reason = items.length > memoLimits.count ? `You can save at most ${memoLimits.count} notes.` : items.some(secretLike) ? "That looks like a password or key, so I won't save it."
    : items.some(i => chars(i) > memoLimits.each) ? `Each note can have at most ${memoLimits.each} characters.` : total > memoLimits.total ? `The total limit is ${memoLimits.total} characters; right now there are ${total}.`
    : Buffer.byteLength(items.join('\n')) > memoLimits.bytes ? 'There are too many emoji or special characters; remove some and try saving again.' : ''
  return reason ? { ok: false, reason } : { ok: true, items, chars: total }
}
// Its own domain; a write lands before the list and panel change; unreadable contents switch it off, never overwritten.
export function installMemo(ctx: Context, changed: (items: string[]) => void) {
  let items: string[] = [], broken = false, queue: Promise<unknown> = Promise.resolve()
  let domain: { global: { get(): { items: string[] }, set(v: { items: string[] }): Promise<void> }, close(): Promise<void> } | undefined
  const loaded = (async () => {
    const storage = ctx.get('storageDomain')
    if (!storage) { broken = true; return }
    domain = await storage.open(defineDomain({ name: 'deepfall_memo', version: 1, tables: {}, global: {
      schema: z.object({ items: z.array(z.string()) }) as unknown as ZodType<{ items: string[] }>, initial: { items: [] } } })) as unknown as typeof domain
    const read = checkMemo(domain!.global.get().items)
    if (read.ok) items = read.items; else broken = true
    changed(items)
  })().catch(e => { broken = true; ctx.logger.warn('Failed to read the Deepfall notebook: %s', e) })
  ctx.effect(() => () => { void loaded.then(() => domain?.close()) }, 'deepfall: close memo')
  return {
    ready: loaded,
    list: () => items,
    text: () => broken || !items.length ? '' : memoIntro + '\n' + items.join('\n'),
    save: (raw: readonly unknown[]) => queue = queue.catch(() => undefined).then(async (): Promise<MemoCheck> => {
      await loaded
      const next = checkMemo(raw)
      if (!next.ok) return next
      if (!domain || broken) return { ok: false, reason: 'The notebook cannot save right now; try again later.' }
      await domain.global.set({ items: next.items })
      items = next.items
      changed(items)
      return next
    }) as Promise<MemoCheck>,
  }
}
