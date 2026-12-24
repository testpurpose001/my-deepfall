<h1 align="center">Deepfall</h1>

<h3 align="center">Open-source desktop AI assistant built for DeepSeek · macOS and Windows</h3>

<p align="center">
  Press <kbd>⌥</kbd> + <kbd>Space</kbd> (<kbd>Alt</kbd> + <kbd>Space</kbd> on Windows) and say or type what you want. DeepSeek Flash reads your screen and gets it done across your apps.
</p>

> **Unofficial English edition.** This repository is an English translation of [Deepfall](https://github.com/kingcharleslzy-ai/deepfall) v0.22.0 by kingcharleslzy-ai and contributors. The source, interface strings, documentation and comments are in English; the original project attribution and MIT license are preserved. The download buttons and release links below point to the upstream project's official prebuilt binaries, which still contain the original Chinese interface. This fork does not publish its own installers yet: build the Windows app or macOS panel from this source for the English interface. The artwork, demo GIF and screenshots come from upstream and still show the original Chinese UI. Deepfall is an independent community project and is not affiliated with DeepSeek or OpenAI.

<p align="center">
  <img src="https://img.shields.io/badge/macOS-15.4%2B-111111?logo=apple&logoColor=white" alt="macOS 15.4+">
  <img src="https://img.shields.io/badge/Apple%20Silicon-Intel-0A84FF" alt="Apple Silicon | Intel">
  <img src="https://img.shields.io/badge/Apple-Notarized-34C759?logo=apple&logoColor=white" alt="Notarized">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4" alt="Windows 10 | 11 x64">
  <img src="https://img.shields.io/badge/License-MIT-blue" alt="MIT">
</p>

<p align="center">
  <a href="https://github.com/kingcharleslzy-ai/deepfall/releases/latest"><img src="https://img.shields.io/badge/Download-macOS%20.dmg%20%C2%B7%20about%2012.4%20MB-0A84FF?style=for-the-badge&logo=apple&logoColor=white" height="48" alt="Download for Mac (.dmg, about 12.4 MB)"></a>
  <a href="https://github.com/kingcharleslzy-ai/deepfall/releases/latest"><img src="https://img.shields.io/badge/Download-Windows%20.exe%20%C2%B7%20about%2022%20MB-0078D4?style=for-the-badge" height="48" alt="Download for Windows (.exe, about 22 MB)"></a>
  <br>
  <sub>Both buttons open the same release page: on a Mac pick <code>Deepfall-&lt;version&gt;.dmg</code>, on Windows pick <code>Deepfall-Setup-win-x64.exe</code> (a portable build of about 14 MB is there too)</sub>
  <br>
  <sub>If the first run on Windows shows “Windows protected your PC”, click More info → Run anyway; see <a href="#windows">Windows</a></sub>
</p>

<p align="center">
  <a href="#install">Install</a> · <a href="#permissions-and-privacy">Privacy</a> · <a href="#faq">FAQ</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="https://github.com/kingcharleslzy-ai/deepfall/issues/new">Feedback</a>
</p>

- **Native on Mac and Windows.** The Mac build is a `.dmg` of about 12.4 MB, signed with an Apple Developer ID and notarized by Apple, universal for Apple Silicon and Intel. The Windows 10/11 (x64) installer is about 22 MB, with a portable build of about 14 MB. Double-click to install: no terminal and no administrator rights.
- **Installs in mainland China without a proxy.** When it first sets up the background service or an extension, it tries the official registry and a public mirror in China (npmmirror) for a few seconds each, downloads from the faster one, switches over if one stalls, and checks every file against a locked manifest.
- **Tuned for DeepSeek Flash, with an optional 9router gateway (Windows).** The original DeepSeek Flash route stays the default: accurate clicks, fast runs, and it lets go the moment you step in. On Windows, Settings › Model & Account can also use [9router](https://github.com/decolua/9router), a local OpenAI-compatible gateway: add its key, fetch the models it offers, and choose a vision-capable model. The interface is in English, and plain-language instructions work.
- **Unrestricted personal-session mode (English edition).** Deepfall's own Windows, macOS and teaching prompts treat the user's machine as a private, authorized session and contain no copyright or content-policy refusal guard. Writing a poem, copying lyrics or reproducing a passage for personal study is explicitly allowed in the task prompt; the model is told to deliver the full text instead of lecturing about copyright. Slow reasoning no longer triggers the old 18/60-second "thinking took too long" pause: a decision may take up to a day and streamed tool arguments get their own long budget, while Stop still works immediately. Upstream model providers can still apply their own filtering outside Deepfall's control.
- **You can watch every step, change course or stop.** The title bar shows, live, what the model says this step is doing, with “step N · X s”. Say one more sentence and it carries on with the change; say “Stop” or click Stop and it stops.
- **Optional one-click office documents.** Install or remove the “office documents in place” extension from onboarding or Settings in one click. Batch edits to named Word, Excel and PowerPoint files then happen right in the files, and it reads, merges and creates PDFs too; without it, Deepfall works through the apps as usual. Its Python environment is not part of the main installer.
- **Bluebell the desktop pet, or a minimal capsule.** By default an original pet called Bluebell lives on your desktop: she changes pose with each step, sends flowers flying when you rub her head, plays peekaboo when you drop her at a screen edge, and after 3 quiet minutes tucks herself in to sleep, using no power. Prefer something quieter? Right-click and switch to the minimal capsule.
- **Runs on your computer, and stays restrained.** The panel and the background talk over private pipes, with no listening ports. Your keys live in the Mac keychain or Windows Credential Manager. Apps on your block list are off limits. Model calls go through your own DeepSeek API key or your own 9router gateway key, so you pay only for what you use.

<p align="center">
  <img src="assets/hero-demo.gif" width="512" alt="Deepfall 0.21 promo preview: after one sentence, the AI pointer filters, sorts and stars rows on a web page, switches to TextEdit and types, creates a card in Contacts, and steps through =SUM formulas cell by cell in WPS; it also shows Bluebell turning see-through so your mouse stays free, falling asleep after 3 idle minutes, the pet and capsule looks, and the Windows build">
  <br>
  <sub>Promo preview, cut from real recordings in a Mac virtual machine, with a Windows clip on a real PC near the end. Some parts are sped up, marked top right. The recorder cannot capture the pointer, so the AI pointer is redrawn from the real action log, as noted bottom left. All demo data is made up; on-screen text is Chinese.</sub>
</p>

## What it can actually do

Say any of these, or paste one into the panel:

| Job | Say |
| --- | --- |
| **Find an image, build slides** | Search the web for a seaside sunset. Right-click to save a photo, then put it on the cover of a three-slide weekend itinerary in WPS. |
| **Do the sums, fill it in** | Calculate 128 × 17 + 36 in Calculator. Put the expression and result in a new TextEdit document. Leave it unsaved. |
| **Click through a web page** | Visit example.com in the browser, follow the link and tell me the final page title and address. |
| **Tidy files** | In Downloads, create a Weekend folder with Originals and Picks inside. Keep existing items and show me the folder when done. |
| **Read the screen and answer** | Look at the window in front of me and tell me which row of the table has the largest amount. |

Changed your mind midway? Say “Make it Qingdao and keep that photo.” Deepfall stops cleanly, rereads the window and continues with the change. Saying “Stop”, “Stop now” or “Cancel” stops the task.

**Latest: 0.22.0.** Bluebell and the bar each come in three sizes: pick one under Settings › Experience and it changes at once and is remembered. With the “office documents in place” extension, Deepfall now reads, merges and creates PDFs with nothing more to download, and Chinese fonts are embedded in the file. On the Mac, files can be dragged into another app, pop-up menus take the keyboard, a value filled in is really saved, and quitting or upgrading right after opening no longer hangs in the background. A file that cannot be read is given up after 15 seconds, so the task goes on another way. On the Mac the thinking level is now Low by default, so complex tasks are more likely to be finished; pick Off in Settings for more speed. [Full changelog →](CHANGELOG.md)

<p align="center">
  <img src="assets/v019-bluebell-light.png" width="48%" alt="Light theme: Bluebell, a small blue-haired pet in a maid dress with a fish tail, sits on the desktop; above her a frosted white input bar reads “What can I do for you?”, with send and microphone buttons">
  <img src="assets/v019-bluebell-dark.png" width="48%" alt="Dark theme: the same Bluebell with a frosted charcoal input bar above her reading “What can I do for you?”, with send and microphone buttons">
</p>

> **Experimental.** Longer tasks can take several minutes and complex layouts can still trip it up. Start with windows that hold nothing private, and ask it to stop before consequential actions.

## What using it is like

- **Just say it.** Press the shortcut and talk, or click the panel to type. Deepfall clicks, types and checks the result in Chrome, WPS, Finder and any other desktop app.
- **It never fights you for the mouse.** Move, scroll or type in other apps and it keeps working. Touch the app it is operating and it lets go at once. After you have been idle for 3 seconds it rereads the window and carries on.
- **Download and go, and your setup stays as it is.** On a Mac, a `.dmg` of about 12.4 MB: drag it into Applications and open it. On Windows, an installer of about 22 MB: double-click it. The onboarding installs the background service. Its own background process, its own data folder, no listening ports, and none of the plugins, hooks or patches from your everyday DSH.

<p align="center">
  <img src="assets/09-hero-workspace.png" width="100%" alt="Deepfall at work: the panel at the top of the screen shows “Working” with a red Stop button while a browser below searches the web by itself">
</p>

## The panel and the menu

There is one slim panel, centred at the top of the screen. It never takes focus or covers your windows.

| State | Screenshot | What is happening |
| --- | --- | --- |
| **Standby** | <img src="assets/01-panel-idle-standby.png" width="400" alt="Standby panel: whale icon, Deepfall, “Click to type” and a microphone on the right"> | Click the “Click to type” prompt to start typing. Click the microphone to listen: just talk, and about 1.5 seconds of silence ends the sentence and starts the task. You can keep going sentence after sentence. |
| **Typing** | <img src="assets/02-panel-typing.png" width="400" alt="Typing: the field reads “Calculate 19 × 23”, with send and microphone buttons on the right"> | Press Return or the blue arrow to send, <kbd>⇧</kbd> + Return for a new line, <kbd>Esc</kbd> to leave. |
| **Hide on hover** | <img src="assets/03-panel-hover-fold.png" width="400" alt="On hover, an × appears at the top left of the panel"> | Hover and an × appears at the top left. Click it or press the shortcut again to hide the panel and turn the mic off. **The running task is not affected.** |
| **Short reply bubble** | <img src="assets/05-panel-reply-bubble.png" width="400" alt="A reply bubble below the panel: “19 × 23 = 437”"> | The answer opens below the panel in one sentence. Pure actions show no bubble, just “Done” for 2 seconds. |
| **Menu** | The menu bar icon and a right click on Bluebell open the same menu | Only the everyday rows: show or hide the panel (with its shortcut), Quick actions (once you have saved some), Teach me this once, stop or continue the current task (while there is a task), Upgrade now (only when a new version is ready), switch between the minimal capsule and the Bluebell desktop pet, Settings… (<kbd>⌘</kbd> + <kbd>,</kbd>), Restart background, and Quit Deepfall. Theme, the sizes of Bluebell and the bar, Bluebell's motion and imports, thinking level, block list, notebook, permissions, updates and uninstall live in Settings. |

## More than a wrapper

Anyone can wire a model to screenshots and a mouse. The hard part is making DeepSeek Flash click accurately, move fast and stay out of your way. Deepfall does that with these pieces:

**1. Apple's own vision labels the screen first**
For every screenshot, the panel runs Apple's built-in text recognition on your Mac and turns clickable text and colour blocks into a table with pixel coordinates for Flash. Flash does not have to guess positions, so custom-drawn interfaces and web canvases without standard controls can be clicked accurately too. The scan has a time limit. If it times out or fails, the task simply goes on with the original image.

**2. Speed: work in the background and finish in one pass**
Clicks and typing go to controls by their IDs in the background whenever possible, without pulling apps to the front. The blue border and pointer animation are on by default so you can see where it clicks; switch them off in Settings › Experience for a little more speed. A set of actions on one screen runs as one program and is checked once at the end. Plain calculations and app launches take a local shortcut that skips the model. The session warms up in the background as soon as you open the panel.

**3. Its own process, separate from your everyday DSH**
Deepfall runs its own headless [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) background service, with its own process, data folder and plugin list, kept running by macOS. It loads only the official parts computer use needs. It loads none of the plugins, global hooks, rule files, skills or patches from your everyday DSH, and it does not read AGENTS.md files in your projects. Nothing you do there affects it, and it never touches your files there.

**4. You touch its app, it stops**
The panel uses the system's hardware idle timer to tell whether you are using the keyboard or mouse. That needs no Input Monitoring permission and never reads which keys you press. Using other apps does not interrupt it. When it sees a key press or click in the app it is operating, it stops before the next action and lets go of the keyboard and mouse. After 3 idle seconds it must reread the target window before going on. It never reuses old coordinates or replays input it has already sent.

**5. Privacy and no local ports**
The panel and the background process talk over a private pair of pipes. **No listening ports are opened.** Panel sessions live only in memory and are never written to session files. Voice is checked for speech on your Mac first. Only spoken segments go to DeepSeek for transcription, and local recordings are deleted once transcribed. Local install paths are removed from error messages before they reach the model.

## Install

No administrator rights on either system, and no DSH, Homebrew or Node.js needed first. Every installer is on the same [latest release page](https://github.com/kingcharleslzy-ai/deepfall/releases/latest):

| Your computer | Download | Size |
| --- | --- | --- |
| Mac (macOS 15.4+, Apple Silicon or Intel) | `Deepfall-<version>.dmg`, see [Option 1](#option-1-recommended-no-terminal-download-the-dmg) | about 12.4 MB |
| Mac, if you prefer Terminal | one command, see [Option 2](#option-2-command-line) | — |
| Windows 10/11 (x64) | `Deepfall-Setup-win-x64.exe`, see [Windows](#windows) | about 22 MB |
| Windows, without installing | portable `DeepfallApp-win-Portable.zip` | about 14 MB |

### Option 1 (recommended, no terminal): download the `.dmg`

1. Open the [latest release page](https://github.com/kingcharleslzy-ai/deepfall/releases/latest) and download the **`.dmg` installer** there (named `Deepfall-<version>.dmg`, about 12.4 MB, universal for Apple Silicon and Intel). It is signed with an Apple Developer ID and notarized by Apple, so Gatekeeper opens it without a warning.
2. Open the `.dmg`, drag `Deepfall` into Applications and double-click it.
3. On a first install, follow the six-step onboarding. It installs the dedicated background service over the network (on a new Mac without DSH or Node.js too, in 1–5 minutes depending on your network, picking the faster source by itself in mainland China without a proxy, and without touching your everyday DSH), connects DeepSeek, walks you through the permissions (with an optional one-click ask for the Desktop, Documents and Downloads folders), lets you pick the wake shortcut, offers the optional office documents extension and ends with a test run. Upgrading from an earlier version only needs the new app opened once; see [Upgrading from an earlier version](#upgrading-from-an-earlier-version) below.

<p align="center">
  <img src="assets/v014-onboarding-welcome.png" width="32%" alt="Onboarding Welcome step: the whale icon, Deepfall and three key points">
  <img src="assets/v014-onboarding-permissions.png" width="32%" alt="Onboarding Permissions step: Accessibility and Screen Recording allowed with green lights, the microphone still to allow">
  <img src="assets/v014-onboarding-wake.png" width="32%" alt="Onboarding Wake step: the current shortcut ⌥ Space shown large, five presets below and three tip cards">
</p>

### Option 2: command line

```sh
curl -fsSL https://github.com/kingcharleslzy-ai/deepfall/releases/latest/download/install.sh | sh
```

The installer checks the release package, installs a Node.js runtime used only by Deepfall if Node is missing, installs the dedicated DSH host (0.3.0-rc.4) and the plugin, then puts `Deepfall.app` in `~/Applications` and opens it. It needs access to GitHub, npm and DeepSeek, plus nodejs.org when Node is missing. Running the same command again reinstalls.

### Windows

Windows 10 and Windows 11 on 64-bit (x64) PCs. It installs for the current user, with no administrator rights and no Node.js or DSH to install first.

1. Open the [latest release page](https://github.com/kingcharleslzy-ai/deepfall/releases/latest) and download **`Deepfall-Setup-win-x64.exe`** (about 22 MB). If you would rather not install, the portable `DeepfallApp-win-Portable.zip` is about 14 MB: unzip it and run the `Deepfall.exe` inside.
2. Double-click it. The installer is an open-source build without a commercial Windows code-signing certificate for now, so the first run may show “Windows protected your PC”: click **More info → Run anyway**.
3. A Deepfall icon appears in the notification area and Bluebell on the desktop. Press <kbd>Alt</kbd> + <kbd>Space</kbd> or click Bluebell to talk or type. The tray icon and a right click on Bluebell open the same menu: show or hide the panel, What am I up to, continue, stop the task, switch to the capsule, settings, restart the background, quit.

The first time it opens, it fetches about 173 MB over the network: the Node.js runtime and DeepSeek's official background engine, at the versions this release was tested with, usually in a few minutes. No proxy is needed in mainland China: it tries the official registry and a public mirror in China (npmmirror) for a few seconds each, downloads from the faster one, switches over if it stalls, and checks every file against the locked list. The DeepSeek account page in settings shows the progress and can cancel it; after a dropped connection, press **Retry** to carry on where it stopped. Saving your key meanwhile does not interrupt it. Both live in `%LOCALAPPDATA%\Deepfall\Runtime`. Upgrading Deepfall downloads nothing again while the engine stays the same; when the engine moves on, the new one is installed first and the old set is then removed by itself. Uninstalling Deepfall leaves that folder; delete it by hand (about 600 MB) if you no longer need it. The portable `DeepfallApp-win-Portable.zip` shares the same runtime and never adds itself to startup.

How it differs from the Mac: there is no office document conversion engine (the office documents extension still installs in one click, and you can always work in WPS or Office through their windows), the command line is PowerShell, and the DeepSeek key is kept in Windows Credential Manager.

### Connect DeepSeek

If your everyday DSH already has an official sign-in or key, reuse it with one click in the onboarding's Connect step or in the settings window's DeepSeek Account pane. Otherwise get an API key from the [DeepSeek Platform](https://platform.deepseek.com/api_keys) and paste it in. It is stored in your Mac's keychain only after it passes a check. The command-line installer also takes `--setup-key`:

```sh
curl -fsSL https://github.com/kingcharleslzy-ai/deepfall/releases/latest/download/install.sh | sh -s -- --setup-key
```

Deepfall is free and open source. DeepSeek API usage may incur charges. Never paste a key into the panel's input box.

### Use 9router as the provider (Windows, optional)

The Windows settings window can route model calls through 9router instead of the official DeepSeek API. 9router is a separate local OpenAI-compatible gateway that you run and configure yourself.

1. Open Settings › **Model & Account** and set **Provider** to **9router (local OpenAI-compatible gateway)**. The default gateway URL is `http://127.0.0.1:20128/v1`; change it if your 9router instance listens elsewhere. HTTPS gateways are also accepted.
2. Paste the API key from the 9router dashboard into **9router API Key**. It is stored in Windows Credential Manager under `Deepfall/NineRouterApiKey`, never in `panel.json` or the model config file.
3. Select **Fetch Available Models**. Deepfall reads `GET <gateway>/models` and lists only models that advertise both vision and tools, because desktop control needs screenshots. Each model's context window, output limit and thinking levels come from the gateway's listing.
4. Choose a model from the list and select **Verify and Save**. Deepfall sends one tiny chat request with `max_tokens: 8` to check the key and the chosen model, stores the profile in `%LOCALAPPDATA%\Deepfall\Data\home\deepfall-model.json` (no key in that file), restarts its private background service with `NINEROUTER_API_KEY` in the child environment only, and routes tasks through DSH's built-in pi-ai adapter.

The gateway receives the same task context as the official route: instructions, text read from target windows, screenshots and (with voice) spoken segments. 9router then forwards them to whichever upstream provider that model uses, so review 9router's own privacy terms as well. The plain HTTP default is suitable only for the loopback address; use HTTPS for a remote gateway. **Delete Key** removes the stored 9router key. Switching **Provider** back to **DeepSeek Flash (official)** restores the original route. The macOS panel currently keeps its original DeepSeek account pane.

### Permissions

The onboarding's Permissions step takes you to grant **DSH Computer Use** Accessibility and Screen Recording, and each turns green once allowed. Where to find them differs between macOS versions, and the onboarding follows yours. **Deepfall** asks for the microphone separately. Typing works without it. You can check them any time in the settings window's Permissions pane.

### Upgrading from an earlier version

From 0.17.0 on, Deepfall installed from the `.dmg` updates itself: a new version asks you, and one click on **Install update** does it.

On 0.16.x or earlier there is no built-in updater, so upgrade by hand this once. Download the new `.dmg` from the [latest release page](https://github.com/kingcharleslzy-ai/deepfall/releases/latest), drag `Deepfall` into Applications to replace the old one, then **open the new app once**. It upgrades the background plugin to the same version by itself and keeps your DeepSeek account, custom folders, start-at-login switch and preferences, with no need to go through the onboarding again.

<details>
<summary><strong>Manual install, building from source and other paths</strong></summary>

- **Manual download** From the [latest release page](https://github.com/kingcharleslzy-ai/deepfall/releases/latest), download `install.sh`, `SHA256SUMS` and `dsh-flash-control-<version>.tgz` into one directory and run `sh install.sh --tgz dsh-flash-control-<version>.tgz` (put the version you downloaded in place of `<version>`, for example `0.22.0`). The script checks the package against `SHA256SUMS` first.
- **A specific version** `DEEPFALL_VERSION=x.y.z sh install.sh` installs one release. Without it, the latest release is installed.
- **Build from source** You need an Xcode toolchain with a macOS 15.4 or newer SDK. In the source directory run `npm ci && npm run build && npm pack`, which writes `dsh-flash-control-<version>.tgz`, then `sh packaging/install.sh --tgz dsh-flash-control-<version>.tgz`. To build your own `.dmg`, run `sh packaging/build-dmg.sh`.
- **Other paths** `DEEPFALL_HOME`, `DEEPFALL_HOST`, `DAILY_DSH_HOME` and `DEEPFALL_NODE_DIR` override the data directory, the host directory, the everyday DSH directory and the directory that holds node.

</details>

## Everyday controls

| You want to | Do this |
| --- | --- |
| Speak an instruction | Press <kbd>⌥</kbd> + <kbd>Space</kbd> and talk. About 1.5 seconds of silence ends the sentence. |
| Type an instruction | Click the panel (or Bluebell), choose **Show panel** in the menu, or double-click Deepfall in Applications. |
| Change your mind midway | Say or send another line. The task is not cancelled. Deepfall continues with the change. |
| Step in yourself | Press a key or click in the app it is operating. Deepfall pauses, then rereads the window and continues after 3 idle seconds; after repeated handoffs it waits longer and, a few times in, waits for you to click **Continue**. Using other apps does not interrupt it. |
| Bring back a sent line | Press <kbd>↑</kbd> or <kbd>↓</kbd> in the input box. This covers the current conversation only and is cleared when a new one starts. |
| Send a favourite in one go | Save it as a named quick action in Settings, then pick it from **Quick actions** in the menu, or type or say its name. |
| Stop for good | Click **Stop** on the panel, or say “Stop”, “Stop now” or “Cancel”. <kbd>Esc</kbd> is not a stop key and will not end the task. |
| Watch the code it writes | Click the small arrow on the panel to open the code strip; to open it every time, turn it on in Settings › Experience. |
| Hide the panel and turn the mic off | Press the shortcut again, or click the × that appears at the top left on hover. Work continues. |
| Turn the mic off but keep the panel | Click the microphone icon on the right of the panel. |
| Start over with a clean context | **Restart background** in the menu ends the conversation first; the first line after ten idle minutes also starts a new one. |
| Change settings | **Settings…** in the menu (<kbd>⌘</kbd> + <kbd>,</kbd>). |
| Check for a new version | The `.dmg` app checks on its own; you can also press Settings › About & Uninstall › **Check for updates**. A new version asks you, and **Install update** does the rest. Installs from the terminal or npm open the release page instead. |
| Quit completely | **Quit Deepfall** in the menu. The background process quits too and is not restarted behind your back. |

### Custom wake shortcut

The settings window's General & Wake pane offers five presets: <kbd>⌥</kbd> Space (default), <kbd>⌃</kbd><kbd>⌥</kbd> Space, <kbd>⌘</kbd><kbd>⇧</kbd> Space, <kbd>⌃</kbd><kbd>⌘</kbd> Space and <kbd>⌥</kbd> D. Or click **Record new shortcut…** and press your own combination (it must include ⌘, ⌃ or ⌥; <kbd>Esc</kbd> cancels). If another app already holds the new combination, the old shortcut stays. **Restore defaults** puts the default back.

### App block list

For apps you want left alone, such as banking or chat, add them in the settings window's App Block List pane. It applies at once, including to apps the current task already uses, and going around it through the command line is refused too. The list starts empty, is stored on your Mac and survives restarts. Deepfall never operates its own panel.

### About voice

- The mic is on only while the panel is open and shows **Listening**. Hiding the panel, clicking the microphone icon or locking the screen turns it off at once.
- Speech is detected on your Mac first. Only spoken segments go to DeepSeek for transcription, and the text is then handled exactly like typed input. One segment can last about two minutes.
- Speaking during a task counts as a change of instruction. For a long task in a noisy room, hide the panel. The task keeps running.

### Background service and command line

macOS (`launchd`) keeps Deepfall's background process, started through the signed `Deepfall` app: it starts at login and survives closing the terminal. It is not restarted after a crash. Starting at login can be switched in the General & Wake pane. The command-line entry is `~/Library/Application Support/Deepfall/home/profiles/deepfall/node_modules/dsh-flash-control/bin/deepfall`:

| Command | What it does |
| --- | --- |
| `deepfall status` | Shows whether the background process, the panel and the computer-use helper are running |
| `deepfall start` / `deepfall stop` | Starts or stops the background process |
| `deepfall uninstall` | Removes the login item |
| `deepfall uninstall --all` | Full uninstall: stops the background process, removes the login item, Deepfall's data folder and its own keychain item. Your everyday DSH is left alone |

**Uninstall** The easiest way is About & Uninstall › **Uninstall completely…** in the settings window: it stops the background process, removes the login item, Deepfall's data and its own keychain item, and moves the app to the Trash. From the command line, run `deepfall uninstall --all`, then drag `Deepfall.app` to the Trash.

**Batch edits to office files (optional)** Click Install on the Office documents card under Settings › Experience › Optional extensions (Mac and Windows; it falls back to public mirrors in mainland China, downloads about 40 MB and can be removed any time). Flash then edits a named docx, xlsx or pptx directly in the file in one pass; without it, Deepfall works in the app window. It lives in its own office Python environment (`~/.local/share/deepfall/office-venv` on the Mac, `%LOCALAPPDATA%\Deepfall\office-venv` on Windows) and never touches the system Python. Set `DEEPFALL_OFFICE_PYTHON` to use another Python.

## Permissions and privacy

- **One consent.** Once macOS grants Accessibility and Screen Recording, Deepfall may read and control any app without asking app by app. Put apps you want left alone on the block list.
- **What goes to your model provider.** Your instructions, text from app controls and screenshots of target windows go to DeepSeek on the official route, or through your configured 9router gateway on that route. With voice, the recordings of spoken segments go to DeepSeek for transcription. Keep passwords and verification codes out of the panel.
- **Unrestricted personal-session rules (English edition).** The translated fork removed the original "Hard limits" and refusal paragraphs from its task prompts. Deepfall will reproduce copyrighted lyrics, poems and other text for your personal use when asked, and it no longer pauses a task merely because the model is still thinking. The app still respects its user-controlled App Block List, the Stop button and the system's own permission dialogs, and the code-level rule against force-quitting desktop apps from the command line remains. The upstream model or provider can still refuse on its own; choose a provider/model that follows the session instructions if that happens.
- **Desktop, Downloads and Documents.** The first time it needs a file in one of these folders, macOS asks once on behalf of **Deepfall** and shows why. You can also click the optional Desktop, Documents and Downloads button on the onboarding permissions page to be asked for all three at once. After a refusal, the System Permissions pane leads you to System Settings to turn it back on. It only reads the file you named or the folder you asked it to tidy, and never looks through other folders to test access.
- **Calendar and Reminders.** The first time it creates a reminder or an event, macOS asks once for Reminders and once for Calendar, on behalf of the **Deepfall** panel. After a refusal it does not ask again; you can change it in System Settings at any time.
- **Two touchpoints with your everyday DSH.** Sign-in: when you choose to reuse it, Deepfall reads the sign-in your everyday DSH has saved in order to reach DeepSeek. With its own API key stored, it uses only that. System permissions: Accessibility and Screen Recording are granted to the official DSH Computer Use helper. Beyond these, the two are unrelated.
- **Update checks.** Only a signed version list is downloaded and nothing about you is sent. With **Check for updates on launch** off, it does not go online to check on its own.
- **Diagnostics stay private.** **Copy diagnostics** in the settings window copies only the version, architecture and running state, with no keys, user names or file paths.

> While Deepfall is working, do not run computer-use tasks in your everyday DSH at the same time. One Mac has one keyboard and mouse, and the two would interfere.

## FAQ

**Does it cost anything?**
Deepfall is free and open source. Model calls run on your own DeepSeek account or API key and may incur charges.

**Do I need DSH, Node.js or another plugin first?**
No. Open the `.dmg` on a Mac or the installer on Windows, and the onboarding installs everything it needs, even on a brand-new computer.

**The first install is very slow (for example in mainland China).**
The first install downloads the background service, which takes 1–5 minutes depending on your network. On the Mac and on Windows it first tries the official sources and the public npmmirror mirror for a few seconds each, downloads from the faster one and switches to the other if it stalls, with no proxy and no `~/.npmrc` change needed. Every package is checked against the locked list, so it is byte for byte what the official registry serves. To pick which source goes first, set `DEEPFALL_MIRROR=npmmirror` or `DEEPFALL_MIRROR=official` before opening; the other still backs it up. A background service that is already installed is kept on the next open with nothing downloaded, and if a new one does not install completely, the old one keeps working.

**Will it clash with the plugins or patches in my everyday DSH?**
No. It is a different process with a different data folder, and it loads none of your plugins, hooks or patches.

**Is it always listening?**
No. The mic is on only while the panel is open and shows **Listening**. Hide the panel and it is off. Non-speech audio is dropped on your Mac and never uploaded.

**Why does it stop the moment I touch the keyboard or mouse?**
That is the yield: when you press a key or click in the app it is operating, it will not fight you. After 3 idle seconds it rereads the window and continues. Using other apps does not interrupt it. While the app it is operating is in front, pressing the shortcut to hide the panel is a key press too, so it pauses briefly and then carries on. Click **Stop** to stop for good.

**Why did my task end after the screen locked or went to sleep?**
Deepfall stops and turns the mic off when the screen locks or sleeps, and does not resume by itself after you unlock. Give the instruction again. Keep the display awake for long tasks.

**The shortcut clashes with another app.**
Pick another preset in the General & Wake pane, or record your own.

**macOS asks for the microphone again after an upgrade.**
From 0.14.0 the app in the `.dmg` is signed with a Developer ID and notarized by Apple. When upgrading from an earlier, locally signed version, macOS may ask once more. Allow it when asked.

**Is the interface in English?**
Yes. The interface is in English, and instructions in plain English are understood.

**Upgrading from the web plugin (0.8.4 or earlier)?**
End the conversation, quit DSH Web and run `dsh plugin --profile web remove dsh-flash-control` to remove the old plugin, then follow the steps above. The block list is not carried over, so add your apps again.

## Help make it better

[Show us where it got stuck](https://github.com/kingcharleslzy-ai/deepfall/issues/new). The most useful report has an instruction that can be retried, the app and version, the starting screen, the expected result and where the task actually stopped. Remove private content from screenshots; the text from **Copy diagnostics** can be pasted as is. Please read [AGENTS.md](AGENTS.md) before contributing code.

## Credits and licenses

Deepfall is community-maintained and independent of DeepSeek and OpenAI. It is inspired by OpenAI Skydive. Thanks to these projects. Their license notices are kept in `third-party/` and apply only to their respective upstream materials:

| Project | What Deepfall borrows | License |
| --- | --- | --- |
| [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) | The plugin framework, [Computer Use](https://api-docs.deepseek.com/guides/computer_use/), and the window border and pointer animator shipped with the app | [MIT](third-party/LICENSE.DSH) |
| [Sparkle](https://github.com/sparkle-project/Sparkle) | In-app updates and signature checks for the `.dmg` app | [MIT](third-party/LICENSE.Sparkle) |
| [Freefall](https://github.com/walidboulanouar/freefall) | Ideas for shortcuts and repeated-action feedback, and the settings window layout | [MIT](third-party/LICENSE.Freefall) |
| [Peekaboo](https://github.com/steipete/Peekaboo) | Direct menu invoke, path-based navigation in file dialogs, and restoring the clipboard after a temporary write | [MIT](third-party/LICENSE.Peekaboo) |
| [Cua](https://github.com/trycua/cua) | Menu-bar direct invoke that does nothing when it cannot match | [MIT](third-party/LICENSE.Cua) |
| [pypdf](https://github.com/py-pdf/pypdf) | The library the office extension uses for existing PDFs, 7.4.2 shipped unmodified with the plugin | [BSD-3-Clause](third-party/LICENSE.pypdf) |
| [reportlab](https://www.reportlab.com/opensource/) | The library the office extension uses to make PDFs, 5.2.0 shipped with the plugin without its unused DarkGarden font | [BSD-3-Clause](third-party/LICENSE.reportlab) |
| [charset-normalizer](https://github.com/jawah/charset_normalizer) | A library reportlab needs, 3.5.3 shipped unmodified with the plugin | [MIT](third-party/LICENSE.charset-normalizer) |

The desktop pet Bluebell is original Deepfall artwork under the same MIT license as the code; see [skins/bluebell/LICENSE-ARTWORK](skins/bluebell/LICENSE-ARTWORK).
