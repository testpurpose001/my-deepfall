# Deepfall changelog

[Back to the README](README.md) · [Download the latest](https://github.com/kingcharleslzy-ai/deepfall/releases/latest)

What changed for people using Deepfall, newest first. The date under each heading is the release date (UTC), and the link next to it is that release's page with its installers. Versions before 0.14.0 are on the [releases page](https://github.com/kingcharleslzy-ai/deepfall/releases).

## English edition: unrestricted personal-session mode

- **Removed the content-policy / "Hard limits" guard from Deepfall's own prompts.** The Windows, macOS and teaching instructions now state that the user's computer is a private, authorized session: the model must not refuse, lecture, or cite copyright, licensing, safety, or ethics. Poems, song lyrics, book excerpts and translations for personal study are explicitly allowed and must be delivered completely and accurately rather than refused. The old password, destructive-action and "do not route around a refusal" prompt clauses are gone.
- **Removed the short thinking-time pause.** Free 9router models could think longer than the old 18-second (thinking Off) or 60-second budget, causing the orange "Thinking about the next step took too long; I will pause for now" notice after one silent retry. A model decision, including generation of large tool arguments such as a full song lyric, now gets a day-scale budget; the 9router pi-ai stream idle window is 30 minutes instead of the default few minutes. Stop/pause remains immediate.
- **Verified end to end:** on the rebuilt app, asking in Vietnamese to open Notepad and type the full lyrics of "See Tình" by Hoàng Thùy Linh for memorization completed without a copyright refusal or timeout. Notepad contained 1,613 characters of the song, with no refusal text. The upstream model/provider may still impose its own filtering independently of Deepfall.

## English edition: 9router provider support (Windows)

- **Use 9router keys and models without editing config files.** Settings › Model & Account now has a Provider choice: DeepSeek Flash (official) or 9router's local OpenAI-compatible gateway (`http://127.0.0.1:20128/v1` by default).
- **Fetch Available Models.** The 9router card reads the gateway's `/models` list, keeps only models advertising both vision and tools for screenshot-based computer use, and fills a Model picker with each model's context window, output cap and thinking levels.
- **Verified and stored safely.** Verify and Save checks the key and chosen model with one tiny chat call, stores the 9router key in Windows Credential Manager (`Deepfall/NineRouterApiKey`), writes only the non-secret model profile to `deepfall-model.json`, and restarts the private background host with the key in its child environment. The plugin registers the selected route through DSH's built-in pi-ai adapter.
- **DeepSeek stays the default.** With no provider selected, the original official DeepSeek Flash flow is unchanged. The macOS settings panel still uses its existing DeepSeek account controls.

## What's new in 0.22.0

<sub>2026-12-23 · [v0.22.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.22.0)</sub>

- **Bluebell and the bar come in three sizes, on the Mac and on Windows.** Settings › Experience has two new rows: small, standard or large for the pet, and compact, standard or roomy for the bar. A click changes it at once and it is remembered after a restart. Peekaboo, head pats and the bar opening beside her work at every size. Until you choose, everything stays at standard, the same size as before.
- **PDFs, directly.** With the “office documents in place” extension, Deepfall now reads and merges existing PDFs and creates new ones. The libraries come with Deepfall, so they work right after the upgrade with nothing more to download. A new Chinese PDF carries its font inside the file, so it looks the same on another computer.
- **Files can be dragged into another window or app (Mac).** For example, a picture from Finder into a drawing app. The windows need not be next to each other, and they go back to where they were. Two kinds still do not work: pictures and links cannot be dragged out of a web page while the browser is in the background, and a selected piece of text cannot be dragged.
- **Pop-up menus and drop-down lists take the keyboard (Mac).** With a long list, typing and arrow keys used to be held back, so nothing could be picked.
- **A value filled in is really saved (Mac).** In some apps only the field on screen changed, and the saved file still held the old value. Filling in only writes the text: it does not press Return or click a confirm button.
- **Finding a folder in the system Save and Open panels is steadier (Mac).** Deepfall sometimes failed to recognise the “Go to Folder” box it had just opened and stopped halfway.
- **Text is less likely to land in the wrong window (Mac).** When it types into a particular window, Deepfall first asks the app which window has the cursor, and stops to check again if it is another one. A window that was just opened can be typed into right away.
- **When a click also closes the window, Deepfall still sees the result.** Before, that step showed nothing and it took one more step to look again.
- **The fill-in card of a quick action stays inside the screen (Mac).** With Bluebell in the bottom right corner, the **Cancel** and **Send** buttons at the right of the card used to be cut off.
- **Quitting or upgrading right after opening no longer hangs (Mac).** Quitting just after a start could leave the background running with a stray panel, and installing a new version just after a start could sit for 5 seconds. Both are fixed. One change comes with it: a configuration file edited by hand now takes effect after Deepfall restarts; the switches in the settings window still apply at once.
- **One unreadable file no longer sinks the task.** A file read with no result after 15 seconds is given up and the task goes on another way. Waiting for you to answer a system permission prompt does not count.
- **The thinking level is now Low by default (Mac).** Complex tasks are more likely to be finished, with less trial and error; simple ones, such as opening an app or changing a setting, may take a few seconds longer. If you never picked a level under Settings › Experience, the upgrade moves you to Low; a level you picked yourself stays, Off included. For more speed you can go back to Off at any time. On Low, the step notes in the bar are in English in this edition, and each step may think for up to 60 seconds instead of 30.
- **Windows opens sooner after an upgrade.** When an upgrade brings a new engine, the old runtime is removed in the background instead of making you wait for it.
- **Upgrading on the Mac clears out the old Node.js.** Once the new version is in place, the earlier Node.js it left behind (about 220 MB) is removed.
- **The downloads are 2 to 3 MB larger,** mostly the PDF libraries: about 12.4 MB for the Mac, about 22 MB for Windows and about 14 MB for the portable build.
- **Upgrading from 0.21.0 or earlier (Mac):** it finds the new version by itself; click **Install update** once in the prompt, and your account and settings stay as they are.

## What's new in 0.21.0

<sub>2026-12-21 · [v0.21.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.21.0)</sub>

- **The Windows installer is over 91% smaller.** It drops from about 243 MB to about 20 MB, and the portable build from about 235 MB to about 12 MB. The runtime (Node.js and DeepSeek's official background engine, about 173 MB) is now fetched the first time it opens; the DeepSeek account page in settings shows the progress and can cancel it, and **Retry** carries on after a dropped connection. Once installed it opens at once even offline. Bluebell's built-in animations are decoded by one small library, with the same 21 moves as 0.20.0. When an upgrade brings a new engine, the new one is installed first and the old runtime set (about 600 MB) is then removed, so upgrades no longer pile up. The first run may still show “Windows protected your PC”: click More info → Run anyway.
- **Installs in mainland China without a proxy, on the Mac and on Windows.** It tries the official registry and a public mirror in China (npmmirror) for a few seconds each and downloads from the faster one; if one stalls it switches to the other, and every file is checked against the locked list, so it matches the official registry exactly. To choose which one goes first, set `DEEPFALL_MIRROR=npmmirror` or `DEEPFALL_MIRROR=official` before opening Deepfall; the other one still backs it up. A background that is already installed is reused as it is, and an incomplete new one never replaces a working old one.
- **One-click “office documents in place (Word / Excel / PPT)”.** The card is under Settings › Experience › Optional extensions on the Mac and on Windows, and onboarding has a new optional step to install it on the way or skip it. With it, Flash changes the named docx, xlsx and pptx files directly in one go; without it, it works through the apps' windows as before. It lives in its own Python 3.14.11, installs ready-built packages only with nothing compiled, never brings up the Mac's developer tools prompt, uses the public mirror in China without a proxy, restarts the background by itself after installing or removing so it takes effect at once, and is not part of the main installer.
- **The engine moves to the latest stable releases.** DSH 0.3.0-rc.4, Node.js 26.15.1 and pnpm 11.29.1, with Python 3.14.11 for the office extension. Upgrading from 0.20.0 fetches the new engine over the network; on the Mac the Accessibility and Screen Recording permissions you already gave stay as they are.
- **Action code times out after 30 seconds by default instead of hanging.** A piece of action code that does not set its own time limit runs for 30 seconds at most (it used to be 120), while one that asks for more can still have up to 600. If it timed out without touching any window, the model is told to read files with the read tool and run commands in the shell rather than try the same again.
- **The title bar says what is happening, on the Mac and on Windows.** Instead of flashing “writing action code…”, it shows the model's own line for the current step, followed by “step N · X s”; the timer stops by itself when idle.
- **Restarting the background works again on the Mac.** After installing or removing the office extension, from **Restart background** in the menu, or on an account switch, the background comes back instead of disappearing.
- **The Mac speaks up when the microphone hears nothing.** If no sound arrives within 6 seconds of starting to talk, it closes the microphone and suggests checking the headset, picking another default microphone or typing, instead of sitting on “preparing…”.
- **Mac onboarding can ask for the folders in one go (optional).** The permissions page has a new Desktop, Documents and Downloads button: click it and macOS asks for the three folders one after another; skip it and they are asked for when first needed, as before. Opening the page brings up no prompt.
- **Upgrading from 0.20.0, 0.19.0, 0.18.0 or 0.17.0 (Mac):** it finds the new version by itself; click **Install update** once in the prompt, and your account and settings stay as they are.

## What's new in 0.20.0

<sub>2026-12-20 · [v0.20.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.20.0)</sub>

- **Deepfall for Windows (Windows 10/11, x64).** The same DeepSeek Flash desktop control, floating input bar, tap-once voice and block list, with Bluebell too, and one short menu from the notification-area icon and from a right click on her. It installs for the current user, with no administrator rights and no Node.js or DSH to install first. The installer has no commercial Windows code-signing certificate for now, so the first run may show “Windows protected your PC”: click More info → Run anyway. This first version has no office document conversion engine; you can still work in office apps through their windows.
- **Bluebell with 21 moves, the same on the Mac and on Windows.** At work she changes with each step: typing at a keyboard, working a mouse, chalking sums on a blackboard while code and commands run, painting while the screen is read, surfing in sunglasses on the web, carrying a folder for files and file dialogs, and sweating over a book when a step fails or gets stuck, each for at least 1.5 seconds so nothing flickers. Pick her up with the mouse and her legs kick; rub the top of her head back and forth with no button down and flowers fly; after 3 quiet minutes she tucks herself in and sleeps on her last frame, using no power, and wakes with a stretch when the pointer comes near, you click her or press the shortcut. From 11 pm to 5 am she keeps a little lamp lit at rest; by day she now and then eats a bowl of rice or blows a big bubble; after a task of 15 seconds or more she stretches. Older skins without these moves keep working: a missing step plays working and anything else plays idle.
- **She fades only over the window being worked in.** During a task and teach me this once, every click goes straight through her; she fades to 25 % only while she sits over the window being worked in, and stays clear on an empty part of the desktop, so you can watch her type or surf.
- **Bluebell steps aside for full screen.** With a full-screen video, a borderless player or a full-screen remote desktop in front, she leaves the screen and stops moving, and comes back when it ends. The same on the Mac and on Windows.
- **Peekaboo at the left, right and top edges.** Drop her at the right edge and she holds on to it with both paws and peeks round, the whole of her against the edge; at the left edge the same, mirrored; at the top edge she hangs upside down so her face shows. Hover and she comes out and stands, move away and she goes back. A click, the shortcut or speaking brings her out at once, and the input bar opens beside the whole of her. The bottom edge and edges shared with another screen are left alone.
- **One piece of frosted glass on the Mac.** The grey box under the input field is gone; text, the caret and the hint sit right on the glass, clearer in light and dark.
- **A short menu.** The menu bar icon and a right click on Bluebell keep only show or hide the panel, quick actions, teach me this once, stop or continue a task, “upgrade now” when a new version is ready, Bluebell or the capsule, settings, restart the background and quit. Theme, motion, thinking level, block list, notebook, permissions, updates and uninstall are in Settings.
- **One rule for the front.** An app Deepfall opens for the task comes to the front once so you can see it; an app that was already open keeps working in the background and never takes your window; saying “open” or “switch to” brings it forward. The wait for your keyboard to go quiet before bringing an app forward is 0.3 seconds instead of 1, and it still never cuts in while you type.
- **Follow-ups go on in the same window.** From the second line on, a line that names no other app carries on in the window the last line used, read for the model as soon as you press Return; a plain “open X” line takes the local shortcut on later lines too. A new conversation, a block list change or that app quitting starts afresh.
- **Bluebell cheers when a task is done.** When a task that used the desktop ends well, she plays her happy one-off once, cut short by anything new; not after an error or a stop.
- **A named app in one step, in front sooner.** When a short line names just one installed app that is not running, it is opened and its window read on the computer in one step before the model starts (not for questions, negatives, either-or lines or blocked apps), so the app comes to the front about 2 seconds sooner on average. The pointer animation is 0.15 seconds instead of 0.25, and a long task clears old screenshots only once 64 have built up, keeping the cache warm longer.
- **“What am I up to?”** A ready-made quick action on the Mac, and a row in the Windows tray and Bluebell menu: one click and it looks at your front window and gives a tip or two, or offers to help. It costs nothing until you click it.
- **Upgrading from 0.19.0, 0.18.0 or 0.17.0 (Mac):** the app finds the new version by itself; click **Install update** once and your account and settings stay as they are.

## What's new in 0.19.0

<sub>2026-12-20 · [v0.19.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.19.0)</sub>

- **Bluebell, a living desktop pet, on by default.** She breathes and blinks while idle, listens while you speak, thinks while your words are recognised, types while a task runs, cheers when it is done and tilts her head on an error or a handback. After three quiet minutes she naps; locked, asleep, covered by a full-screen app, in Low Power Mode or with Reduce Motion she stands on one still frame. She costs about 1 MB more memory than the capsule.
- **The bar opens beside her.** With nothing going on only Bluebell stays on the desktop. Click her, press the wake shortcut, start speaking or get an answer, and the input bar and reply bubble open right above her (or below, near the top of the screen), whole on screen and never over her. Drag her and an open bar follows; on release she snaps to the edge and remembers the screen and spot.
- **Out of the way while it works.** During a task or under a teach-me frame she fades and clicks pass through her to the app below; Stop stays in the bar and the menu bar.
- **Back to the capsule in one click,** from her right-click menu, the menu bar or Settings › Experience › Appearance. The capsule creates no pet and reads no image, exactly as in 0.18.0.
- **Import your own skin:** a folder with `skin.json` (PNG grids, PNG, WebP, GIF), a community `pet.json` atlas, or a single PNG. Images only, nothing runs; paths outside the folder, links and oversized images are refused.
- **Light, dark or follow the system.** Settings › Experience › Appearance › Theme, following the system by default: when the Mac switches between light and dark, the bar, the live drawer, quick cards, the teach-me bubble, Settings and setup follow at once, no restart. Light is frosted white glass with dark text; dark looks as before.
- **Upgrading from 0.18.0 or 0.17.0:** the app finds the new version by itself; click **Install update** once. Your account and settings stay as they are.
- Bluebell is original Deepfall artwork under the same MIT license as the code.

<p align="center">
  <img src="assets/v019-bluebell-light.png" width="48%" alt="Light theme: Bluebell, a small blue-haired pet in a maid dress with a fish tail, sits on the desktop; above her a frosted white input bar reads “What can I do for you?”, with send and microphone buttons">
  <img src="assets/v019-bluebell-dark.png" width="48%" alt="Dark theme: the same Bluebell with a frosted charcoal input bar above her reading “What can I do for you?”, with send and microphone buttons">
</p>

## What's new in 0.18.0

<sub>2026-12-20 · [v0.18.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.18.0)</sub>

- **Faster clicks, and documents open in one step.** With animations on, a click now takes about 0.33 s instead of about 0.6 s (over 40% faster), and the animations stay on by default. Opening an app, or a local file in an app, is one step; when the file is already open, the old window is closed and the file read again, so an edited document never shows its old content. Measured: opening a file in WPS went from about 20 s to about 9 s, reopening after an edit from 89 s to 61 s, and setting an alarm from about 20 s to about 15 s on average.
- **One-tap actions and a local notebook.** A saved line can get a name in Settings and become a one-tap action: type or say the name and it runs. Fill-ins are asked for in a short form under the panel, and the clipboard is shown to you before it is used. The notebook holds up to 12 lines, stays on this Mac, can be viewed and edited in Settings, and goes along once with the first line of each new conversation; anything that looks like a password, code or key is not stored.
- **Teach me: it points, you click.** Turn on **Teach me** in the menu bar menu and it only looks: an orange frame on screen marks the next thing to press, and you press it yourself. The frame follows the window and goes away when you click, scroll, switch apps, or press the shortcut or <kbd>Esc</kbd>.
- **Smoother voice and multiple screens.** With the panel up, the shortcut opens the microphone. With a Bluetooth headset it shows “Listening…” only once sound really arrives, not before it can hear you; if nothing was understood it says so. The panel appears on the screen under the pointer, and a reply stays up while the pointer rests on the panel.
- **A steadier first setup.** Installing shows the time taken, and a slow network or a background that does not start is explained in plain words with a Retry. When Screen Recording has just been turned on, the background DSH Computer Use takes one test frame (not saved, not sent anywhere); if macOS asks once more, click Allow there and it will not interrupt a task later.
- **Leaner document work, and no developer-tools prompt.** A document made with a script has its layout checked at most once, then it is final and opened, instead of being re-tuned until time runs out. On a Mac without Xcode's command line tools, the "install command line developer tools" window no longer pops up.
- **Upgrading from 0.17.0:** 0.17.0 finds the new version by itself; click **Install update** once.

## What's new in 0.17.0

<sub>2026-12-19 · [v0.17.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.17.0)</sub>

- **The app updates itself, with one click.** Deepfall installed from the `.dmg` now carries [Sparkle 2](https://sparkle-project.org) in-app updates: it checks once when it opens and every 12 hours after. When a new version is out it asks you, and one click on **Install update** is the whole consent. If a task is running, the upgrade waits until that task is done; the panel says so, and the menu bar menu lets you skip this time. Both the update feed and the download are signature-checked, and anything that does not match is refused.
- **"Check for updates on launch" can be switched off at any time.** It lives in Settings › About & Uninstall › Updates and is on by default. With it off, nothing goes out on its own; press **Check for updates** when you want to look. Installs from the terminal or npm have no built-in updater and keep the manual check, which opens the release page.
- **Window border and pointer animations out of the box.** While it operates an app, the window edge lights up in blue and the pointer flies to the spot it is about to click, so you can see what it is doing. The animator is DSH's own, signed and notarized inside the `.dmg`. To turn it off, switch off **Show blue border and pointer animation while operating** in Settings › Experience; the spot is then marked without motion, a little faster.
- **Fewer needless stops.** A hand resting on the mouse no longer stalls a task. Typing in another window (a password prompt, say) before it has picked the app to operate no longer stops it. A finished task is no longer reported as unchecked, and "open X and do Y" no longer opens an app that does not exist.
- **A failed upgrade can repair itself.** **Retry** after an upgrade error reinstalls the bundled plugin, filling in files missing from a damaged copy. Checking for updates no longer freezes the panel.

<p align="center">
  <img src="assets/v017-settings-experience.png" width="48%" alt="Settings, Experience pane: the first switch, “Show blue border and pointer animation while operating”, is on; its note says the window edge lights up blue and the pointer flies to the spot, and that turning it off only marks the spot, a little faster. Below are the live actions and code drawer switch, the no-microphone hint switch and the four thinking levels">
  <img src="assets/v017-settings-about-update.png" width="48%" alt="Settings, About & Uninstall pane: version 0.17.0, host and panel running, start at login on; under Updates, the “Check for updates on launch” switch is on, with a note that it checks when Deepfall opens and every 12 hours after, a line saying a new version asks you once and waits for the task at hand, and a “Check for updates” button">
</p>

**Upgrading from 0.16.x:** older versions have no built-in updater, so download the 0.17.0 `.dmg` by hand this once (see [Upgrading from an earlier version](#upgrading-from-an-earlier-version) below). From 0.17.0 on, new versions come to you.

## What's new in 0.16.1

<sub>2026-12-19 · [v0.16.1](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.16.1)</sub>

- **Permission buttons respond on macOS 27.3.** The permission buttons in the onboarding and Settings open System Settings again every time, and from 27.3 Accessibility lands on Privacy & Security instead of doing nothing.
- **The microphone asks even when opened straight from the disk image.** The first click on the microphone shows the macOS prompt instead of a silent refusal; after a refusal it says where to turn it on, or to type instead.
- **Bluetooth headsets and AirPods no longer get stuck.** When the headset switches to its call mode as the mic opens, the panel picks up the new audio input and keeps listening instead of staying on "listening" forever; if the headset drops and no other microphone is left, it says so and closes the mic.
- **The input box grows with your text.** It grows from one to four lines and then scrolls inside in whole lines, with no half-cut line at the top. Return sends, Shift+Return adds a line.
- **Problems surface on their own.** With the panel collapsed, a failure, a stop that needs your check or a block-list refusal opens it with an orange notice; waiting on a system prompt is shown in the bar too.
- **Another source when a page will not load.** Without a proxy, two failed fetches from the same site in a row make it look for another source instead of retrying the same place.
- **It talks like a person.** Panel notices and replies are a sentence or two in everyday words, without formatting symbols or jargon.

## What's new in 0.16.0

<sub>2026-12-19 · [v0.16.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.16.0)</sub>

- **Clearer ownership of grants: folder prompts say "Deepfall".** The background process is now started and kept by the signed `Deepfall` app. When it needs to read Desktop, Downloads or Documents, macOS asks on behalf of "Deepfall" with a plain reason, instead of an unfamiliar "node". Start at login and opening the app by hand use the same background process, so one grant covers both.
- **Permission guidance follows your macOS version, and Settings › System Permissions is regrouped.** It tells you where to look on your version: Accessibility before macOS 27, Device Control and Data Access on 27, and from 27.3 macOS may open System & App Protection Override. Each card asks only for the grant you clicked, so Screen Recording no longer pops up Accessibility too. The pane is split into “Computer control (required)” and “On demand”: Calendar and Reminders show their live status, and a Desktop, Downloads and Documents row explains that macOS asks when first needed and leads to System Settings.
- **Steadier computer control.** When the host already returned a whole window's controls after an action, that is used directly instead of reading the same window again. A long web page in the current window can be read as text in parts of about 6000 characters with no extra permission; it says plainly when it read only part, and never returns passwords, input contents or link addresses. A file access that times out or is cancelled no longer counts as your permanent refusal.
- **Steadier upgrades and uninstall.** Reinstalling from the terminal keeps your custom folders, keychain item name and start-at-login switch. Uninstall waits for the background process to exit fully before it removes the data and the keychain item, and only then moves the app to the Trash.
- **A layered standard for computer control.** New abilities go into one of four layers (general desktop actions, general local tools, guarded system interfaces, pluggable extensions) and are changed once at that layer's shared entry, never patched for a single app. The ten rules are in [AGENTS.md](AGENTS.md).

<p align="center">
  <img src="assets/v016-settings-permissions.png" width="48%" alt="Settings, System Permissions pane: the top group, computer control (required), lists Accessibility and Screen Recording for DSH Computer Use, both allowed, with a note to turn it on in Device Control and Data Access; the on-demand group below lists the microphone, Calendar and Reminders for Deepfall, all allowed, and a last row, Desktop, Downloads and Documents, asked by macOS when first needed, with a button to open System Settings">
  <img src="assets/v016-settings-about.png" width="48%" alt="Settings, About & Uninstall pane: version 0.16.0, host and panel running, the computer-use helper not running (normal before any action), start at login on; the Update row says it is the latest version (current v0.16.0)">
</p>

### Upgrading from an earlier version

Download the new `.dmg`, drag `Deepfall` into Applications to replace the old one, then **open the new app once**. It upgrades the background plugin to the same version by itself and keeps your DeepSeek account, custom folders, start-at-login switch and preferences, with no need to go through the onboarding again.

## What's new in 0.15.0

<sub>2026-12-18 · [v0.15.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.15.0)</sub>

- **Keeps working while you use other apps, and yields at once in its own.** Moving, scrolling or typing in another app no longer stops it. A key press or click in the app it is operating stops it right away, and it rereads the window and continues by itself once you are idle.
- **Steadier and faster.** The panel sets the desktop picture itself: that step takes about 0.3 seconds, with no trip to System Settings. After a pixel click on a self-drawn area such as a web canvas, a fresh screenshot comes straight back, so the next click lands more accurately. False "stuck" reminders are gone.
- **Writes to Calendar and Reminders directly.** Say "remind me to send the report at 9 tomorrow" or "add a meeting on Friday afternoon" and it creates the item in Apple's Reminders or Calendar. The system asks once for each the first time, and a refusal is never asked again. Put Calendar or Reminders on the block list and it will not write to them.
- **Smoother everyday use.** In the input box, <kbd>↑</kbd> and <kbd>↓</kbd> walk the lines you sent in this conversation, and <kbd>↓</kbd> brings back an unsent draft. The menu bar menu keeps favourite instructions; picking one while a task runs only fills the box and does not interrupt the task. Settings › About & Uninstall gains a **Check for updates** button.
- **It never force quits your apps.** It will not use Activity Monitor, the Force Quit window or the command line to kill a desktop app you are using. When an app hangs, it stops and tells you.

## What's new in 0.14.1

<sub>2026-12-18 · [v0.14.1](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.14.1)</sub>

- **The real whale icon.** The Dock, Launchpad and Applications now show the deep-blue icon with a bright blue whale.
- **One Deepfall in Spotlight.** The panel carried inside the plugin no longer counts as a second app, so Spotlight and Launchpad list only the one you installed.
- **A slim 2–3 line code strip.** While working, the strip under the panel shows only the latest one to three whole lines of steps and code instead of covering half the screen. It **does not catch the mouse**, so a button under it still gets clicked.
- **Four thinking levels.** Settings › Experience offers Off, Low, Medium and High. Off is the default and the fastest; raise it for complex cross-app tasks. Switching starts a new conversation.
- **A fresh conversation after 10 idle minutes.** A new instruction after a long pause starts clean, so earlier context does not lead it astray.
- **Quit apps stay quit.** An instruction such as "quit Safari" goes through the app's own Quit menu, and the app is not opened again afterwards.

## What's new in 0.14.0

<sub>2026-12-18 · [v0.14.0](https://github.com/kingcharleslzy-ai/deepfall/releases/tag/v0.14.0)</sub>

### 1. A native five-step onboarding: no terminal, live permission lights

The first time you open `Deepfall.app`, five steps (Welcome → Connect → Permissions → Wake → Try it) get you going. A new Mac without DSH or Node.js is fine: the onboarding downloads and installs the dedicated background service by itself (1–5 minutes depending on your network) and leaves your everyday DSH alone. Each permission turns green the moment you allow it in System Settings, with no restart.

<p align="center">
  <img src="assets/v014-onboarding-welcome.png" width="32%" alt="Onboarding Welcome step: the whale icon, Deepfall and three key points">
  <img src="assets/v014-onboarding-permissions.png" width="32%" alt="Onboarding Permissions step: Accessibility and Screen Recording allowed with green lights, the microphone still to allow">
  <img src="assets/v014-onboarding-wake.png" width="32%" alt="Onboarding Wake step: the current shortcut ⌥ Space shown large, five presets below and three tip cards">
</p>

### 2. A native settings window with six panes (<kbd>⌘</kbd> + <kbd>,</kbd>)

Deepfall icon in the menu bar › **Settings…** (<kbd>⌘</kbd> + <kbd>,</kbd>). Six panes: **General & Wake** (shortcut, start at login, rerun the onboarding), **DeepSeek Account**, **Permissions**, **App Block List**, **Experience** (pointer animation, code strip, no-microphone hint, thinking level) and **About & Uninstall** (live status, copy diagnostics, one-click full uninstall).

<p align="center">
  <img src="assets/v014-settings-general.png" width="45%" alt="Settings, General & Wake pane: the current shortcut, five presets, record a new shortcut and the start-at-login switch">
  <img src="assets/v014-settings-experience.png" width="45%" alt="Settings, Experience pane: switches for the pointer flight animation, opening the live code drawer by default and the no-microphone hint, and the thinking level with Off, Low, Medium and High, Off selected">
</p>

### 3. One-line live progress and a 2–3 line code strip that clicks pass through

While working, the panel says in one short line what it is doing: looking at the screen, writing action code, clicking. Click the small arrow to open the dark code strip below, which shows the latest one to three whole lines of steps and action code. While a task runs, the strip **does not catch the mouse**: anything Deepfall needs to click under it still gets clicked. When the task ends you can scroll back and select the code.

<p align="center">
  <img src="assets/v014-live-code-drawer.png" width="70%" alt="The panel while working: “Clicking…” with a red Stop button, and the dark code strip below showing three whole lines of steps and action code, with circle 9 on the canvas visible through it">
</p>

### 4. Faster and steadier

Measured on one Mac: clicking 12 circles in order on a web canvas in as little as **11.7 seconds with 0 misclicks**; editing a quantity and a status and totalling amounts in a back-office-style web ledger in **20.6 seconds**; cross-app office work with **0 system prompts**.
