# AGENTS.md — Deepfall Engineering Standards

Engineering conventions for all contributors and coding agents. Read this entire file before making any changes, then read `README.md`.

## 1. Positioning and Core Principles

- **What it is**: Deepfall is a native desktop control application for macOS and Windows (on Mac it is `Deepfall.app`; on Windows it is the tray app under `native/windows`). It runs inside a standalone, headless DSH (DeepSeek Harness) process and uses DeepSeek Flash to operate the application in front of the user, aiming for near-real-time desktop-agent speed with as simple an experience as possible.
- **Reuse before writing your own**: Prefer DSH's official built-in capabilities (`dsh-base`, `dsh-cua`, `dsh-speech-to-text-deepseek`, `dsh-config-editor`, `dsh-tool-document`, etc.) and native macOS frameworks. Do not re-implement in this repository anything DSH or the OS already provides.
- **No per-app patches**: Do not write special-case branches for a single application. If the problem lives in a common stage (reading windows, grounding, input, verification), fix it once in that common stage.
- **Authorization model**: A single, default-and-only blanket authorization plus a denylist maintained by hand by the user (`src/blocklist.ts`). There is no per-app confirmation dialog; do not bring one back. Deepfall's own windows are always excluded from the operable range.
- **System-level permission ownership**: Accessibility and screen recording belong to the DSH shared helper; the microphone belongs to `Deepfall.app`. Do not let any other process request these permissions, and do not add new permission types.
- **Privacy**: Experiment logs record only numbers, tool names, and method names; never prompts, replies, control text, window titles, or file paths. New log fields must follow the same line.
- **Unrestricted personal-session prompt (English edition)**: `src/win.ts`, `src/index.ts` guidance and `src/teach.ts` deliberately contain no copyright/content-policy refusal guard and explicitly allow reproducing lyrics, poems and other text for personal study. Do not reintroduce the upstream "Hard limits" paragraphs. The task-loop thinking budget in `src/control.ts` is intentionally day-scale and the 9router pi-ai stream idle window is 30 minutes, so slow free gateways do not trigger the old long-thinking pause. Functional user controls (Stop, the user-managed App Block List, system permission dialogs) remain.

## 2. Directory and Key Modules

| Path | Role |
| --- | --- |
| `src/index.ts` | Plugin entry point: wires up the modules and connects to the DSH session and first-run confirmation |
| `src/control.ts` | Main task loop: planning, execution, change of mind, stopping, screenshots, and context management |
| `src/desktop.ts` | Local procedure snippets for reading and writing the desktop (window discovery, accessibility-tree reading, clicking, and typing) |
| `src/session.ts` | Creating, resuming, and log-checking the standalone session |
| `src/panel.ts` | Talks to the native panel, launches and supervises `Deepfall.app` |
| `src/blocklist.ts` | Storage and matching for the user's denylist |
| `src/voice.ts` | Push-to-talk: handles only the temporary audio recorded by the panel itself and hands it to DSH speech transcription |
| `src/dfoffice.py` | Helper functions for in-place Word document editing that fill two gaps in `python-docx` (import-only) |
| `src/model.ts`, `src/router.ts` | Model selection: official DeepSeek Flash, or the vision model chosen from the optional 9router gateway; the native panel stores that choice in `deepfall-model.json` |
| `src/instant.ts` | Local quick commands matched on the whole utterance; anything that does not match goes to the planner |
| `src/exp-log.ts` | Benchmark statistics logging, off by default |
| `native/main.swift`, `native/Info.plist` | The native panel. Built as a universal `arm64` + `x86_64` binary, signed, and packaged into `lib/panel-bundle` (no `.app` suffix, so a second Deepfall does not show up in Spotlight; the installer copies it to `Deepfall.app`) |
| `cua.patch.yml`, `cordis.patch.yml` | Declarative patches to the DSH configuration, shipped with the package |
| `bin/deepfall` | Command-line entry point (`run`, `install`, `start`, `stop`, `status`, `uninstall`) |
| `packaging/install.sh` | One-step install and upgrade script; verifies the release package against `SHA256SUMS` |

`lib/` is build output, is not checked into version control, and must not be edited by hand.

## 3. Building, Signing, and Releasing

**Building changes the signature.** `npm run build` first deletes `lib/`, then recompiles and re-signs `lib/panel-bundle`. Once the binary hash changes, the OS will ask the user to allow the microphone again. Therefore:

- After release verification passes, run `npm pack` directly; do not rebuild again "just to be safe";
- Documentation-only changes do not need a build.

**After changing code, all of the following must pass:**

1. `npm run build`
2. `lipo -info lib/panel-bundle/Contents/MacOS/Deepfall` (must include both `arm64` and `x86_64`)
3. `codesign -v lib/panel-bundle`
4. `tsc --noEmit --strict` (0 errors)
5. `sh -n bin/deepfall packaging/install.sh`
6. Export the merged configuration with the host's `--dump-config` (0 warnings)

**Releasing:**

- Keep the version number, the download links in `README.md`, and the install command consistent in all three places;
- A GitHub Release must be created at the same time, with three assets attached: `dsh-flash-control-<ver>.tgz`, `install.sh`, `SHA256SUMS`;
- Published tags and assets are not modified or re-uploaded. If something is wrong, ship the next patch release.

## 4. Approaches Tested and Proven Not to Work (Do Not Repeat)

Every item below has actually been tried and failed. Do not bring them up again unless you have new, measured data.

**Model and context**

- Do not introduce a local 4B–7B vision or grounding model: on 16GB machines both memory and latency are too tight.
- Do not push `temperature` down to 0.2: Flash gets stuck in long empty-output loops.
- Do not aggressively evict images before 24 screenshots within a task: it breaks the prefix KV cache and ends up slower and more expensive.
- DeepSeek Flash's ~1024 tokens per image is a server-side hard cap; there is no extra high-resolution `detail` switch, so do not go looking for one.

**Grounding and interaction**

- Do not use macOS 27's `GenerateIterativeSegmentationRequest` for point snapping on flat UI icons: it tends to swallow the entire background.
- Do not design a custom JSON action DSL.
- Do not have the model write its own JSON `verify` checklist.
- Do not copy office files to `/tmp` to edit them: process them in place.

**Panel and input**

- Do not attach a `.listenOnly` `CGEventTap` to the panel: it carries the risk of triggering the system's "Input Monitoring" permission. To monitor the user's physical activity, use the zero-permission hardware input idle-time interface instead.

## 5. Computer Control Layering Specification (Standing Policy)

When adding a capability, improving speed, or fixing a bug, first decide which layer it belongs to, and change only the shared entry point of that layer once.

| Layer | Covers | Provided by |
| --- | --- | --- |
| 1 General desktop operations | Reading windows, grounding, input, verification, plus shared helpers such as menus, file panels, pasting, opening pre-reads, and post-action re-reads | DSH `cua_run_code` and this repo's `src/desktop.ts` helpers |
| 2 General local execution | Command line, read-only files, web search and fetching, office file library | Official DSH tools and the approved office environment |
| 3 Controlled system interfaces | Apple public frameworks invoked through the signed panel: the two existing entry points, Reminders and Calendar writes, and the current screen wallpaper | `Deepfall.app` |
| 4 Pluggable extensions | Long-tail and vertical capabilities: source-restricted skills, individual services the user explicitly selects | DSH built-in skills and the MCP client, not connected by default |

Ten standing rules:

1. **Decide the outcome first.** If the user specifies how to do it, follow that; otherwise choose the shortest path to a verifiable final result: UI interaction goes through layer 1, files and computation through layer 2, dedicated system capabilities per rule 7, long-tail integrations per rule 8.
2. **Check what already exists first.** State in the issue whether you are stuck on observation, grounding, input, verification, or routing, and check in order: this repo, the host, the OS, installed dependencies, and mature implementations. After repeated failures, check earlier changes first, fix only the shared entry point, and remove the patches they replaced.
3. **No routing by task.** The core does not dispatch by software name, URL, specific title, example sentence, or fixed keystroke script; it dispatches only by control capability, control state, and execution result. Application identity is used only for locking onto targets, user notes, and authorization boundaries.
4. **Budget against the actual request.** If the default core exceeds 16 model-selectable tools, 3,300 characters of shared rules, or fixed inputs at the same tier (system text, full tool declarations, helper instructions, auto-injected content) exceed the previous version's baseline, you must first slim them down or justify a net-benefit exception. Moving things around does not count as slimming down.
5. **Reuse each observation as much as possible.** Default ordinary grounding stays around 400 nodes and about 4,000 characters; a complete result already obtained is not re-read over the same range. Truncation and unreadability must be stated; you may read wider for the target, paginate the body text, or look at the image, but old IDs are never reused across snapshots.
6. **Helpers promise only one verifiable state change.** Prefer host primitives; do not guess when the target is not unique; do not execute when the state is already satisfied; waits have deadlines and respond to stop; when a write's outcome is unclear, verify first and do not retry blindly.
7. **System interfaces are admitted item by item.** For each "object × action × permission scope", separately demonstrate a public interface, the gap in existing routes, the actual benefit, and controlled read-back. The two existing entry points are frozen as the baseline; new ones or expansions go through the same review, with no automatic quota; new system permission types are decided by the owner.
8. **Extensions are not connected by default.** Load only explicitly selected skills or services, with the catalog, explicit invocation, and actual execution scope in agreement; ordinary tasks do not inherit extension tools or instructions, and extension failures do not block the core; new outbound scope is decided by the owner.
9. **Respect stop and refusal.** Follow the existing single blanket authorization, the denylist, and the system's own user authorization; after a stop, takeover, or change of mind, do not continue old actions, and when refused do not route around it; actions already submitted are verified first, distinguishing those that took effect, those that did not, and those with unknown outcomes.
10. **Validate against existing precedents.** Pick precedents with the same capability but a different implementation, plus unrelated precedents, and compare the result, first effective action, total time, failures, and slowest turn; list authorization waits separately. Evidence from a single application is not claimed as general; do not report speedups without measurement, and do not add new test gates.

## 6. Committing and Collaboration

- One change does one thing; keep it minimal and reversible. File an issue for any other problem you notice along the way instead of mixing it into the same commit.
- Commit messages should clearly describe the user-visible change rather than listing which files changed.
- Commits, issues, and documentation must not contain personal paths, accounts, keys, or any local environment information.
- The roadmap and to-dos are tracked in this repo's GitHub issues.
