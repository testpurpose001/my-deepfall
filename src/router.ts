// Locally stored model-provider choice, written by the native settings window.
// DeepSeek stays the default; 9router is an OpenAI-compatible local gateway.
import { readFileSync } from 'node:fs'
import { join } from 'node:path'

export const ROUTER_PROVIDER = 'ninerouter'
export const DEEPSEEK_MODEL = 'deepseek-flash'
export const ROUTER_DEFAULT_URL = 'http://127.0.0.1:20128/v1'

export type RouterInput = 'text' | 'image'
export type RouterEfforts = Partial<Record<'off' | 'minimal' | 'low' | 'medium' | 'high' | 'xhigh' | 'max', string | null>>

/** The subset of a pi-ai model profile the panel writes for the chosen 9router model. */
export interface RouterProfile {
  id: string
  name?: string
  contextWindow?: number
  maxTokens?: number
  input?: RouterInput[]
  reasoningEfforts?: false | RouterEfforts
}

export interface ModelConfig {
  provider: 'deepseek' | typeof ROUTER_PROVIDER
  model: string
  baseURL: string
  profile?: RouterProfile
}

export const defaultModelConfig = (): ModelConfig => ({ provider: 'deepseek', model: DEEPSEEK_MODEL, baseURL: ROUTER_DEFAULT_URL })

export function modelConfigPath() {
  return process.env.DEEPFALL_MODEL_CONFIG || join(process.env.DSH_HOME || '.', 'deepfall-model.json')
}

const LEVELS = new Set(['off', 'minimal', 'low', 'medium', 'high', 'xhigh', 'max'])

function positiveInt(value: unknown, fallback: number) {
  return typeof value === 'number' && Number.isInteger(value) && value > 0 ? value : fallback
}

function cleanProfile(raw: unknown): RouterProfile | undefined {
  if (!raw || typeof raw !== 'object') return undefined
  const source = raw as Record<string, unknown>
  if (typeof source.id !== 'string' || source.id.length === 0) return undefined
  const input = Array.isArray(source.input) ? source.input.filter((x): x is RouterInput => x === 'text' || x === 'image') : undefined
  if (!input || !input.includes('image')) return undefined
  const profile: RouterProfile = {
    id: source.id,
    name: typeof source.name === 'string' && source.name.length > 0 ? source.name : source.id,
    contextWindow: positiveInt(source.contextWindow, 1_000_000),
    maxTokens: positiveInt(source.maxTokens, 128_000),
    input: input.includes('text') ? input : ['text', ...input],
  }
  if (source.reasoningEfforts === false) profile.reasoningEfforts = false
  else if (source.reasoningEfforts && typeof source.reasoningEfforts === 'object') {
    const efforts: RouterEfforts = {}
    for (const [key, value] of Object.entries(source.reasoningEfforts as Record<string, unknown>)) {
      if (!LEVELS.has(key)) continue
      if (value === null || typeof value === 'string') efforts[key as keyof RouterEfforts] = value
    }
    if (Object.keys(efforts).length > 0) profile.reasoningEfforts = efforts
  }
  return profile
}

/** Read the panel's model choice. A missing or malformed file keeps the official DeepSeek default. */
export function readModelConfig(path = modelConfigPath()): ModelConfig {
  let raw: unknown
  try { raw = JSON.parse(readFileSync(path, 'utf8')) } catch { return defaultModelConfig() }
  if (!raw || typeof raw !== 'object') return defaultModelConfig()
  const source = raw as Record<string, unknown>
  const provider = source.provider === ROUTER_PROVIDER ? ROUTER_PROVIDER : 'deepseek'
  let baseURL = ROUTER_DEFAULT_URL
  if (typeof source.baseURL === 'string' && source.baseURL.length > 0) {
    try {
      const url = new URL(source.baseURL)
      if (url.protocol === 'http:' || url.protocol === 'https:') baseURL = source.baseURL.replace(/\/+$/, '')
    } catch {}
  }
  if (provider === 'deepseek') return { provider, model: DEEPSEEK_MODEL, baseURL }
  if (typeof source.model !== 'string' || source.model.length === 0) return { provider, model: '', baseURL }
  const profile = cleanProfile(source.profile)
  if (!profile || profile.id !== source.model) return { provider, model: source.model, baseURL }
  return { provider, model: source.model, baseURL, profile }
}
