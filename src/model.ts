import type { Context } from '@deepseek-ai/cordis'
import type { Agent, ModelSelection } from '@deepseek-ai/dsh-agent'
import type {} from '@deepseek-ai/cordis-plugin-loader'
import type {} from '@deepseek-ai/dsh-launch-environment'
import type {} from '@deepseek-ai/dsh-llm'
import type {} from '@deepseek-ai/dsh-llm-pi-ai'
import type {} from '@deepseek-ai/dsh-deepseek-account'
import type { CredentialRef } from '@deepseek-ai/dsh-credentials'
import { brandString } from '@deepseek-ai/dsh-brand'
import { defineDomain } from '@deepseek-ai/dsh-storage-domain'
import * as z from 'zod/mini'
import type { ZodType } from 'zod'
import { win } from './win.ts'
import { DEEPSEEK_MODEL, ROUTER_PROVIDER, readModelConfig } from './router.ts'

const MODEL = DEEPSEEK_MODEL
const routerKey = brandString<CredentialRef>('NINEROUTER_API_KEY')
const native = new Map([
  ['deepseek-official', '@deepseek-ai/dsh-llm-deepseek-api-key'],
  ['deepseek-account', '@deepseek-ai/dsh-llm-deepseek-account'],
])
let routerError: string | undefined

// Only inspect routing fields. DSH owns credentials and makes all model calls.
function field(config: unknown, name: string) {
  if (!config || typeof config !== 'object') return undefined
  const value = Reflect.get(config, name)
  return typeof value?.get === 'function' ? value.get() : value
}

/**
 * Register the panel's chosen 9router model with DSH's built-in pi-ai adapter.
 * The native settings window stores the provider choice and the selected model
 * profile in `deepfall-model.json`; the API key arrives only through the
 * inherited credential environment (`NINEROUTER_API_KEY`).
 */
export function installRouterProvider(ctx: Context) {
  const config = readModelConfig()
  if (config.provider !== ROUTER_PROVIDER || !config.profile) return
  ctx.inject(['piAiProviders'], scope => {
    try {
      scope.piAiProviders.register(ROUTER_PROVIDER, {
        displayName: '9router',
        apiKeyEnv: 'NINEROUTER_API_KEY',
        api: 'openai-completions',
        baseURL: config.baseURL,
        models: [config.profile!],
        // Slow free gateways may pause between stream chunks while reasoning; do not cut them off after a few minutes.
        streamIdleTimeoutMs: 30 * 60_000,
      })
      routerError = undefined
    } catch (error) {
      routerError = error instanceof Error ? error.message : String(error)
      ctx.logger.warn('Deepfall: could not register the 9router provider: %s', routerError)
    }
  })
}

export function configuredModel() {
  const config = readModelConfig()
  return config.provider === ROUTER_PROVIDER ? config.model : MODEL
}

export function connectingDetail() {
  return readModelConfig().provider === ROUTER_PROVIDER ? 'Connecting to 9router…' : 'Connecting to DeepSeek Flash…'
}

/** Whether a model selection is the one Deepfall configured (official Flash, or the chosen 9router model). */
export function isSupportedModel(selection?: { provider: string, model: string } | null) {
  if (!selection) return false
  const config = readModelConfig()
  if (config.provider === ROUTER_PROVIDER) return !!config.model && selection.provider === ROUTER_PROVIDER && selection.model === config.model
  return selection.model === MODEL && ['deepseek-account', 'deepseek-official'].includes(selection.provider)
}

export function checkRoutes(ctx: Context, selection: Readonly<ModelSelection>) {
  const config = readModelConfig()
  const { provider, model } = selection
  if (config.provider === ROUTER_PROVIDER) {
    if (!config.model || !config.profile) throw Error('9router is selected, but no vision model is configured. Fetch models and choose one in Deepfall settings.')
    if (provider !== ROUTER_PROVIDER || model !== config.model) throw Error('This task is pinned to the 9router model chosen in Deepfall settings: ' + config.model + '.')
    // The pi-ai route is registered by this plugin rather than a loader row;
    // title/session summarisers follow the session model, so there is no
    // fixed official-provider row to verify here.
    return
  }
  if (!native.has(provider) || model !== MODEL) throw Error('This task supports only DeepSeek Flash or the 9router model chosen in Deepfall settings.')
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
    if ((target || source) && (target !== MODEL || source !== provider)) {
      throw Error('A different model is set for titles or summaries; make them follow the current session.')
    }
  }
  if (!found) throw Error('The official Flash model service is not enabled in this environment.')
}

// The isolated profile defaults to the API route even for account-only users.
// Check presence through DSH, never read a token or switch on a request error.
export async function flashProvider(ctx: Context) {
  const config = readModelConfig()
  if (config.provider === ROUTER_PROVIDER) {
    if (!config.model || !config.profile) return undefined
    if ((await ctx.get('credentials')?.describe(routerKey))?.configured) return ROUTER_PROVIDER
    return undefined
  }
  const key = brandString<CredentialRef>('DEEPSEEK_API_KEY')
  if ((await ctx.get('credentials')?.describe(key))?.configured) return 'deepseek-official'
  if ((await ctx.get('deepseekAccount')?.getState())?.status === 'credential-stored') return 'deepseek-account'
  return undefined
}

export const thinkingLevels = ['off', 'low', 'medium', 'high'] as const
export type Thinking = typeof thinkingLevels[number]
export const isThinking = (v: unknown): v is Thinking => thinkingLevels.includes(v as Thinking)

const effortOrder = ['off', 'minimal', 'low', 'medium', 'high', 'xhigh', 'max'] as const
/** Match the panel's thinking level to what the selected model advertises; never trade "off" for a reasoning level. */
export function chooseEffort(efforts: readonly { id: string }[], thinking: Thinking) {
  if (efforts.length === 0) return undefined
  const exact = efforts.find(e => e.id === thinking)
  if (exact) return exact
  if (thinking === 'off') return undefined
  const wanted = effortOrder.indexOf(thinking)
  let next: { id: string } | undefined, nextRank = Infinity
  for (const effort of efforts) {
    const rank = effortOrder.indexOf(effort.id as typeof effortOrder[number])
    if (rank >= wanted && rank < nextRank) { next = effort; nextRank = rank }
  }
  return next ?? efforts[efforts.length - 1]
}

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
  const config = readModelConfig()
  if (config.provider === ROUTER_PROVIDER) {
    if (!config.model || !config.profile) throw Error('No vision model is selected for 9router. In Deepfall settings, fetch models and choose one first.')
    if (!(await ctx.get('credentials')?.describe(routerKey))?.configured) throw Error('Not connected to 9router yet: add your 9router API key in Deepfall settings first.')
    const target: ModelSelection = { provider: ROUTER_PROVIDER, model: config.model }
    checkRoutes(ctx, target)
    const listed = await ctx.llm.listModels(ROUTER_PROVIDER)
    if (listed.length === 0) throw Error('The 9router model is not ready yet' + (routerError ? ': ' + routerError : '') + '. Check the API key and gateway URL in Deepfall settings.')
    if (!listed.some(m => m.id === config.model)) throw Error('The chosen 9router model is no longer offered: ' + config.model + '. Fetch models in Deepfall settings and choose again.')
    const info = await ctx.llm.resolveModelInfo(ROUTER_PROVIDER, config.model, signal)
    if (!info.inputModalities?.includes('image')) throw Error('The chosen 9router model does not accept images. Deepfall needs a vision-capable model to see the screen; choose another model in settings.')
    const effort = chooseEffort(info.reasoning?.efforts ?? [], thinking)
    if (effort) target.reasoningEffort = effort.id as ModelSelection['reasoningEffort']
    await ctx.llm.resolveCallConfig(target, signal)
    signal.throwIfAborted()
    return target
  }

  const current = agent.model.current()?.provider
  const provider = !current || current === 'deepseek-official' || current === ROUTER_PROVIDER ? await flashProvider(ctx) : current
  if (!provider) throw Error('Not connected to DeepSeek yet: enter an API key in Deepfall settings or sign in to your official DeepSeek account first.')
  const target: ModelSelection = { provider, model: MODEL }
  checkRoutes(ctx, target)
  const listed = await ctx.llm.listModels(provider)
  if (!listed.some(m => m.id === MODEL)) throw Error('Flash was not found; check your DeepSeek account, API key, and network.')
  const info = await ctx.llm.resolveModelInfo(provider, MODEL, signal)
  if (!info.inputModalities?.includes('image')) throw Error('The current Flash configuration does not provide image input.')
  const effort = chooseEffort(info.reasoning?.efforts ?? [], thinking)
  if (effort) target.reasoningEffort = effort.id as ModelSelection['reasoningEffort']
  await ctx.llm.resolveCallConfig(target, signal)
  signal.throwIfAborted()
  return target
}
