import { execFileSync } from 'node:child_process'
import { lstat, readFile, realpath, unlink } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { basename, dirname } from 'node:path'
import type { Context } from '@deepseek-ai/cordis'
import type {} from '@deepseek-ai/dsh-experimental-speech-to-text'
import { voiceDir, win } from './win.ts'

// Only the panel's own recordings: deepfall-voice-<uuid>.wav in the user's temp folder.
const recording = /^deepfall-voice-[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\.wav$/i
// DSH's SpeechFailureCode, worded for the panel; host diagnostics and paths stay out.
const busy = "I didn't catch that—try again in a moment, or just type it."
const failures: Record<string, string> = {
  'sign-in-required': 'Speech recognition needs you to sign in to DeepSeek or configure an API key first.',
  'api-key-invalid': 'The DeepSeek API key is invalid; check it and try again.',
  'quota-exceeded': 'Your DeepSeek account is out of credit; speech recognition is unavailable right now.',
  'invalid-audio': 'The recording is too long or in the wrong format (120 seconds max); please say it again.',
  'rate-limited': busy,
  'timeout': 'Speech recognition timed out; check your network and try again.',
  'service-unavailable': busy,
  'service-error': busy,
}
// The panel writes to the user's temp folder; the host's TMPDIR may be unset.
let folders: Promise<string[]> | undefined
const userTemp = () => { try { return execFileSync('/usr/bin/getconf', ['DARWIN_USER_TEMP_DIR'], { encoding: 'utf8' }).trim() } catch { return tmpdir() } }
// Windows: the one folder the panel and the host agree on, no getconf.
const temporary = () => folders ??= Promise.all((win ? [voiceDir()] : [tmpdir(), userTemp()]).map(path => realpath(path).catch(() => path)))

// Read the panel's recording, delete it whatever happens, and transcribe it with
// the provider DSH resolves. Text is final speech; an error is a sentence for the panel.
export async function hear(speech: Context['speechToText'] | undefined, path: string, signal: AbortSignal)
  : Promise<{ text: string } | { error: string }> {
  if (!recording.test(basename(path)) || !(await temporary()).includes(await realpath(dirname(path)).catch(() => ''))) {
    return { error: 'The recording file is invalid; please say it again.' }
  }
  let audio: Uint8Array
  try {
    const info = await lstat(path)
    if (!info.isFile() || info.size > 8 << 20) return { error: 'The recording is too long or in the wrong format (120 seconds max); please say it again.' }
    audio = await readFile(path)
  } catch { return { error: 'The recording file is invalid; please say it again.' } }
  finally { await unlink(path).catch(() => {}) }
  if (!speech) return { error: 'Speech recognition is not enabled.' }
  try {
    const { text } = await speech.transcribe(speech.resolve({ audio }), signal)
    // Empty transcripts are normal during continuous listening. Acknowledge
    // the recording so the panel can advance its queue without submitting.
    return { text: text.trim() }
  } catch (error) {
    const code = (error as { name?: string, code?: string })?.name === 'SpeechTranscriptionError' ? (error as { code: string }).code : ''
    return { error: failures[code] ?? 'Speech recognition did not finish; please say it again.' }
  }
}
