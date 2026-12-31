<div align="center">

<img src="docs/media/icon.png" width="112" alt="Kitte's icon">

# Kitte

**Ask out loud or in writing, and Kitte does it on your computer.**

Version 1.0.7 · macOS 26 or later, Apple silicon · Windows 10 or 11 · Open source (GPL-3.0)

[Website](https://kitte.app) · [עברית](README.he.md) · English

</div>

This assistant lives in the notch at the top of a Mac's screen, or in the taskbar on Windows. It sees what is open, clicks and types with a cursor of its own, and checks that it worked. Before sending, paying or deleting it asks you, unless you turned that off in Settings.

## What it looks like

Watch the film, on [**a Mac**](site/media/en/kite-film.mp4) or on [**Windows**](site/media/en/win/kite-film.mp4) (no sound). The pictures below are from the Mac; the [website](https://kitte.app) shows both.

### Talk and get an answer

<img src="docs/media/en/talk.gif" width="720" alt="A click on the kite, a spoken question and an answer on the screen">

### It works in front of you

<img src="docs/media/en/work.gif" width="720" alt="Kitte goes through four emails and turns them into tasks">

### Select text and say what to do

<img src="docs/media/en/text.gif" width="720" alt="Selected text, the request “make it shorter”, and the short text takes its place">

### It tells you when something happens

<img src="docs/media/en/tell.gif" width="720" alt="“Tell me when the download is done”: work goes on, and a message appears when the download ends">

### Show it once

<img src="docs/media/en/teach.gif" width="720" alt="“Watch how I make a report”: Kitte watches, and next time makes the report by itself">

### It works while you talk

<img src="docs/media/en/follow.gif" width="720" alt="“Draw while I explain”: someone explains how rain is made, and Kitte draws it while they speak">

### The decision stays yours

<img src="docs/media/en/approve.gif" width="720" alt="Kitte writes a message and waits for approval before sending it">

<sub>These animations are simulations: they are drawn from the app's own views, with invented content, and run faster than real life.</sub>

### It draws in real time

<img src="docs/media/draw.gif" width="320" alt="Kitte draws a cat, stroke by stroke">

<sub>"Draw me a cat": a real drawing made by the Claude brain, as it appeared on the screen. Shown at double speed.</sub>

It also draws with the mouse in the app you have open, and can copy the outlines of a logo from a picture.

## Screens from the app

| First run | Choosing a brain | Permissions |
|:---:|:---:|:---:|
| <img src="docs/media/en/screen-talk.png" width="240" alt="The first screen"> | <img src="docs/media/en/screen-brain.png" width="240" alt="The choice between Claude and Codex"> | <img src="docs/media/en/screen-permissions.png" width="240" alt="The permissions screen"> |

| Settings | An answer as a card | A table in a card |
|:---:|:---:|:---:|
| <picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/en/screen-settings-dark.png"><img src="docs/media/en/screen-settings.png" width="240" alt="The settings page"></picture> | <img src="docs/media/en/card-list.png" width="240" alt="A summary card"> | <img src="docs/media/en/card-table.png" width="240" alt="A card with a table"> |

<details>
<summary><b>The whole first run, in order</b></summary>
<br>
<img src="docs/media/en/onboarding.gif" width="420" alt="The first-run screens in order">
</details>

| Help while giving a permission | A message when there is an update |
|:---:|:---:|
| <img src="docs/media/en/permission.gif" width="360" alt="Dragging Kitte into the list of permissions"> | <img src="docs/media/en/screen-update.png" width="270" alt="A message about a new version, with Update Now and Later"> |

## How it is built

The brain thinks, the app acts. The brain never touches the computer directly: it suggests a step, and the core checks whether that step is allowed.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/en/architecture-dark.png">
  <img src="docs/media/en/architecture.png" width="720" alt="Diagram: the person, Kitte on the Mac (interface, core, hands, eyes and ears), and the brain">
</picture>

### The loop

<img src="docs/media/en/loop.gif" width="720" alt="Sees, decides, acts, checks, and around again">

Every task repeats the same four steps until it is done or you stop it.

| Part | What it does | Where in the code |
|---|---|---|
| Loop | Runs a task from start to end | [`AgentLoop.swift`](Sources/KitteKit/AgentLoop.swift) |
| Safety | Decides what needs approval and what is blocked | [`SafetyPolicy.swift`](Sources/KitteKit/SafetyPolicy.swift) |
| Memory | Keeps preferences and ways that worked | [`Memory.swift`](Sources/KitteKit/Memory.swift) |
| Brain | Talks to Claude Code or Codex, with your own key or your ChatGPT plan | [`ClaudeCodeSession.swift`](Sources/KitteKit/ClaudeCodeSession.swift), [`CodexServer.swift`](Sources/KitteKit/CodexServer.swift) |
| Who is it for | Tells a request to Kitte from talk in the room | [`Addressee.swift`](Sources/KitteKit/Addressee.swift) |
| Eyes | Captures the screen | [`ScreenCapturer.swift`](Sources/Kitte/System/ScreenCapturer.swift) |
| Hands | Mouse and keyboard | [`InputController.swift`](Sources/Kitte/System/InputController.swift) |
| Interface | The notch, the cards and the cursor | [`UI`](Sources/Kitte/UI) |

This is the Mac's code. The Windows version has the same parts, in C#: [Windows](Windows/README.md).

The core (`KitteKit`) does not depend on a screen or a keyboard, so it can be tested on its own, automatically.

## Privacy and safety

- **What leaves the computer:** during a task, your request, any text you selected and screenshots go to the brain you chose (Claude or Codex), with whatever Kitte remembers that matters for the task. So do pictures of a window you asked Kitte to watch, and what you do while you show it something. While Kitte listens, sentences it heard go there too, to tell whether they were meant for Kitte. When something has to be looked up online, the brain searches for it itself. On a Mac, macOS turns speech into text, and the recording may be processed by Apple; on Windows the sound stays on the PC. The whole list: [privacy](https://kitte.app/privacy.html).
- **What is kept on it:** history, memory, settings and the activity log. The people who make Kitte receive none of it.
- **Stop at once:** Esc twice, the stop button, or say "stop".
- **Not to look:** say "stop looking", and it sees nothing on the screen until you say "you can look" or turn listening off and on.
- **Passwords:** Kitte is not meant to type them. Type them yourself.
- It can make mistakes. Read before you approve.

## Installing

| Your computer | Download |
|---|---|
| Mac: macOS 26 or later, Apple silicon | [Kitte.dmg](https://github.com/rotem221/kite-notch/releases/latest/download/Kitte.dmg) |
| Windows 10 or 11: Intel, AMD or Arm | [Kitte-Setup.exe](https://github.com/rotem221/kite-notch/releases/latest/download/Kitte-Setup.exe) |

Both are the same version, from the same [release](https://github.com/rotem221/kite-notch/releases/latest).

**On a Mac:** open the file, drag Kitte into the Applications folder and open it. The first time, macOS asks whether to open an app from the internet. Choose "Open".

**Updates:** when there is a new version, a small message appears with "Update Now" and "Later". It shows the download, and tells you when the update is done. You can also check in Settings. No account is needed. It works the same on a Mac and on Windows, and each gets the file of its own system.

**On a Mac, from the code** (needs Xcode 27.3 or later, with the macOS 27.3 SDK):

```bash
git clone https://github.com/rotem221/kite-notch.git
cd kite-notch
./build.sh --open
```

On the first run, on both systems, you choose a brain, Claude or Codex, and give permissions. Kitte works through the brain's own program, Claude Code or Codex. If it is not on the computer, a button on that screen installs it from its maker's site. Claude works with an API key of your own from [Anthropic](https://platform.claude.com/settings/keys). Codex works with your ChatGPT plan, which you approve on OpenAI's page, or with a key from [OpenAI](https://platform.openai.com/api-keys). With a key you pay them directly for what you use, so set a spending limit on their site; Kitte itself costs nothing. The key or the sign-in stays in your Mac's Keychain, or in Windows Credential Manager. Kitte speaks English and Hebrew: it starts in the computer's language, and you can change that on the first screen and in Settings.

**On Windows:** open `Kitte-Setup.exe`. It installs for you alone, or for everyone on the PC if you choose that. On the first run you also choose where Kitte stays: in the taskbar beside the clock, floating above it, at the top, or only when it is needed. It is not signed yet, so Windows may say "Windows protected your PC": if you got it from the link above, choose More info, then Run anyway. If Kitte is already installed, the installer sees it, replaces its files and keeps your settings. This is the first version for Windows, and it is new on real PCs. Its code, and how to build it: [Windows](Windows/README.md).

## More to read

- [The full guide](docs/DETAILS.en.md): use, safety, tests and limits
- [The architecture in depth](docs/ARCHITECTURE.md)
- [Credits](docs/CREDITS.md)

## License

Copyright © 2026 the Kitte authors. Kitte is free software under the [GPL-3.0](LICENSE): use it, change it and share it, and if you share your own version, share its code too. It comes as it is, without warranty. Want to help? See [CONTRIBUTING.md](CONTRIBUTING.md).

Kitte is an independent project. It is not made, approved or sponsored by Anthropic, OpenAI, Apple or Microsoft. See also the [terms of use](https://kitte.app/terms.html) and [privacy](https://kitte.app/privacy.html).
