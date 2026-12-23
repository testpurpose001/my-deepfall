import type { Context } from '@deepseek-ai/cordis'
import type { Agent, ModelSelection } from '@deepseek-ai/dsh-agent'
import type {} from '@deepseek-ai/cordis-plugin-loader'
import type {} from '@deepseek-ai/dsh-launch-environment'
import type {} from '@deepseek-ai/dsh-llm'
import type {} from '@deepseek-ai/dsh-deepseek-account'
import type { CredentialRef } from '@deepseek-ai/dsh-credentials'
import { brandString } from '@deepseek-ai/dsh-brand'
import { defineDomain } from '@deepseek-ai/dsh-storage-domain'
import * as z from 'zod/mini'
import type { ZodType } from 'zod'
import { win } from './win.ts'

const model = 'deepseek-flash'
const native = new Map([
  ['deepseek-official', '@deepseek-ai/dsh-llm-deepseek-api-key'],
  ['deepseek-account', '@deepseek-ai/dsh-llm-deepseek-account'],
])

// Only inspect routing fields. DSH owns credentials and makes all model calls.
function field(config: unknown, name: string) {
  if (!config || typeof config !== 'object') return undefined
  const value = Reflect.get(config, name)
  return typeof value?.get === 'function' ? value.get() : value
}

export function checkRoutes(ctx: Context, selection: Readonly<ModelSelection>) {
  const { provider } = selection
  if (!native.has(provider) || selection.model !== model) throw Error('This task supports only official DeepSeek Flash.')
  const entries = ctx.get('loader')?.entries()
  if (!entries) throw Error('Unable to verify the DSH model configuration.')
  let found = false
  for (const row of entries) {
    if (row.disabled) continue
    const name = row.options.name
    const config = row.fiber?.effectiveConfig ?? row.options.config
    if (name === native.get(provider)) {
      const url = field(config, 'baseURL') || ctx.get('launchEnvironment')?.get('DEEPSEEK_BASE_URL')?.value ||
        process.env.DEEPSEEK_BASE_URL || 'https://api.deepseek.com/anthropic'
      if (new URL(url).origin !== 'https://api.deepseek.com') throw Error('Please use the official DeepSeek service endpoint.')
      found = true
    }
    // The panel mounts its own summarizer, which follows the session's model.
    if (!/^@deepseek-ai\/dsh-session-title-.*-llm$/.test(name)) continue
    const target = field(config, 'model'), source = field(config, 'provider')
    if ((target || source) && (target !== model || source !== provider)) {
      throw Error('A different model is set for titles or summaries; make them follow the current session.')
    }
  }
  if (!found) throw Error('The official Flash model service is not enabled in this environment.')
}

// The isolated profile defaults to the API route even for account-only users.
// Check presence through DSH, never read a token or switch on a request error.
export async function flashProvider(ctx: Context) {
  const key = brandString<CredentialRef>('DEEPSEEK_API_KEY')
  if ((await ctx.get('credentials')?.describe(key))?.configured) return 'deepseek-official'
  if ((await ctx.get('deepseekAccount')?.getState())?.status === 'credential-stored') return 'deepseek-account'
  return undefined
}

export const thinkingLevels = ['off', 'low', 'medium', 'high'] as const
export type Thinking = typeof thinkingLevels[number]
export const isThinking = (v: unknown): v is Thinking => thinkingLevels.includes(v as Thinking)

// The settings' thinking level, kept like the block list in one DSH storage
// domain of this profile. Low by default on the Mac: in the 0.22.0 retest the
// hard tasks passed 24 of 24 runs, against 12 of 24 with off, and short everyday
// ones took about as long. Windows has no such setting and stays off. DSH writes
// the file only once a level is picked, so whoever never picked one follows this
// default.
const standard: Thinking = win ? 'off' : 'low'
export function installThinking(ctx: Context) {
  let value = standard
  let domain: { global: { get(): { thinking: Thinking }, set(v: { thinking: Thinking }): Promise<void> }, close(): Promise<void> } | undefined
  const loaded = (async () => {
    const storage = ctx.get('storageDomain')
    if (!storage) return
    const opened = await storage.open(defineDomain({ name: 'deepfall_settings', version: 1, tables: {}, global: {
      schema: z.object({ thinking: z.enum(thinkingLevels) }) as unknown as ZodType<{ thinking: Thinking }>, initial: { thinking: standard } } }))
    domain = opened as unknown as typeof domain
    value = domain!.global.get().thinking
  })().catch(e => ctx.logger.warn('Failed to read the Deepfall thinking level: %s', e))
  ctx.effect(() => () => { void loaded.then(() => domain?.close()) }, 'deepfall: close settings')
  return {
    get: async () => { await loaded; return value },
    set: async (next: Thinking) => { await loaded; value = next; await domain?.global.set({ thinking: next }) },
  }
}

export async function prepareFlash(ctx: Context, agent: Agent, signal: AbortSignal, thinking: Thinking = 'off') {
  const current = agent.model.current()?.provider
  const provider = !current || current === 'deepseek-official' ? await flashProvider(ctx) : current
  if (!provider) throw Error('Not connected to DeepSeek yet: enter an API key in Deepfall settings or sign in to your official DeepSeek account first.')
  const target: ModelSelection = { provider, model }
  checkRoutes(ctx, target)
  const listed = await ctx.llm.listModels(provider)
  if (!listed.some(m => m.id === model)) throw Error('Flash was not found; check your DeepSeek account, API key, and network.')
  const info = await ctx.llm.resolveModelInfo(provider, model, signal)
  if (!info.inputModalities?.includes('image')) throw Error('The current Flash configuration does not provide image input.')
  // DSH lists the model's own efforts from least to most (DeepSeek: off, low,
  // high, max); the four levels take them in order, the highest when fewer.
  const efforts = info.reasoning?.efforts ?? []
  const effort = efforts[Math.min(thinkingLevels.indexOf(thinking), efforts.length - 1)]
  if (effort) target.reasoningEffort = effort.id
  await ctx.llm.resolveCallConfig(target, signal)
  signal.throwIfAborted()
  return target
}
