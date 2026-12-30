# Kitte: the full guide

[עברית](DETAILS.md) · English

For a short tour with pictures: [the main page](../README.md). This guide is about the Mac. For a PC, see [Kitte for Windows](../Windows/README.md).

A native desktop assistant for macOS that works on your computer while you watch. You ask in writing or out loud; it sees the screen, decides with the help of a model, moves the mouse, clicks, drags, scrolls, types and uses shortcuts, looks at the screen again, and goes on until the task is done. You stay in control: you see each action before it happens, you can correct it on the way, pause it or stop it at once, and sensitive actions need your approval.

Built with documented macOS interfaces (ScreenCaptureKit, CGEvent, Accessibility, Speech, AVFoundation, Carbon hot keys). The brain is Claude or Codex, as you choose.

## What it needs

- macOS 26 or later (tested on macOS 27.3, Apple silicon)
- To build it: Xcode 27.3 or later (the macOS 27.3 SDK)
- A brain: Claude Code with your own API key from Anthropic (the default, `claude-opus-5-6`), or Codex with your ChatGPT plan or your own API key from OpenAI

## Building and opening

```bash
cd kite-notch
./build.sh --open
```

The script builds, wraps the result in `~/Applications/Kitte.app`, signs it and opens it. If your keychain has an "Apple Development" certificate it signs with that (recommended: permissions then survive a new build). Without one it signs ad hoc, and macOS forgets the permissions after every build.

### Permissions (once)

The first run shows a few short screens: how it works, choosing a brain (Claude or Codex), and permissions. The examples are always there: say "what can you do?", or open Settings › How It Works.

When you finish, the kite writes its name in a small window under the notch and flies to its place up there, and the window says how to begin. It shows once. A click closes it. On a screen without a notch (an iMac, a Mac mini, an older MacBook or an external display) Kitte is a small capsule that floats at the top. It looks at the screen itself, so nothing has to be set.

On macOS 27.3 and later, you choose which apps Kitte may click and type in. Kitte asks for another app when it needs it.

| Permission | What for | Needed |
|---|---|---|
| Screen and audio recording | To see the screen | Yes |
| Computer control (Accessibility) | To move the mouse and type | Yes (except in simulation) |
| Microphone and speech recognition | Spoken requests | Only for voice |

After allowing screen recording, quit the app (⌘Q) and open it again.

### The brain

You choose it on the first run, and can change it in Settings › Brain:

- **Claude (the default):** Kitte runs `claude -p` in the background. It is the Claude Code installed on your Mac, with the API key you gave Kitte. If you also use Claude Code yourself, its own sign-in is not used and does not change. Claude Code runs there without tools, MCP servers or settings, so it only answers. Kitte performs the actions, with the same approvals and blocks. If `claude` is missing, or the key is not accepted, Kitte says so.
- **Codex:** Kitte runs `codex app-server` in the background, installed on your Mac or included with the Codex app, with your ChatGPT plan or the API key you gave Kitte, and in a folder of its own. Codex's own tools are off: commands, files, plugins and MCP servers. Every request it makes for a permission is refused, and its conversations are not saved to disk. Kitte performs the actions, with the same approvals and blocks. The model is chosen automatically: with "Model by request" on, the one Codex calls best at using a computer, which answers in about half the time of its default; with it off, Codex's default. An answer that does not begin within 7 seconds is asked of another model, in the same conversation. You can also choose a model yourself.

**With a ChatGPT plan:** choose Codex, then Continue with ChatGPT, and approve on OpenAI's page. Kitte uses the way OpenAI made for open source apps, and never sees your password. What Kitte does counts towards the limits of your plan; you see and limit it in [ChatGPT's settings](https://chatgpt.com/settings/usage), and sign out in Settings › Brain. On personal plans, OpenAI may use what is sent to improve its models unless you turn that off in ChatGPT's data controls. Claude has no such way: Anthropic does not let other apps sign in with a Claude plan.

**With a key:** you make it on the maker's site ([Anthropic](https://platform.claude.com/settings/keys), [OpenAI](https://platform.openai.com/api-keys)) and paste it into Kitte. You pay the maker directly, for what you use. Every step of a task sends a picture of the screen, so long tasks cost more: set a spending limit on their site. The key is kept in your Mac's Keychain, and you replace or remove it in Settings › Brain.

### Language

English or Hebrew, including the direction of the screen. The first run starts in the Mac's language; change it on any of its screens or in Settings › General. "Speech language" is the language Kitte listens in. It changes along with the language, and you can also set it on its own.

## Using it

| What | How |
|---|---|
| The kite in the notch | One click starts listening, another stops. While it works there is a stop button. A small message appears below only when needed: a question, an approval, or "For me?" |
| A written request | Rest the pointer on the notch and click the line that shows, or press ⌃⌥K from any app. Press Return to send |
| A spoken request | ⌃⌥L turns listening on and off from any app, and so does a click on the kite. The shortcut can be changed in Settings. Speak freely: a task, a correction, an answer, "yes", "no" or "stop". Work begins while you are still talking, and what you add reaches the model as it works. There are no spoken answers |
| Keep listening | Settings › Voice › Keep listening. The microphone stays open until the next click, and Kitte acts only when you talk to it. "Kitte…" at the start of a sentence always counts. Without the name it decides by the words: a clear request to the computer is carried out, a doubtful one asks "For me?", and talk with others is dropped |
| "Stop looking" | Say "stop looking", also in the middle of a sentence, during a task or in a call, for example before you type a card number. Kitte stops at once: no pictures, no reading of the screen, and the task waits. A line under the notch says so until you say "you can look", or turn listening off and on. In a password field it happens by itself |
| When it is hard to hear | With a lot of noise, or when another app holds the microphone, Kitte says so on the screen and suggests speaking closer or typing. If the microphone does not open, it tries again by itself. If another app turned the microphone down, it offers to raise it to 80%: click, or say "yes". You can also ask ("turn the microphone up"), or move it in Settings › Voice |
| Open when the Mac starts | Settings › Open when the Mac starts, or at the end of the first run. Off until you turn it on. macOS keeps the choice, and you can also turn it off in System Settings › General › Login Items |
| Selected text | Select text and say "make it shorter", "fix it" or "translate to Spanish". The selected text goes to the brain with your request, and the result takes its place. Where the text can't be edited, the answer comes as a card |
| Work while you talk to others | “Draw what I explain on the board while I talk”, or “update the table while I go over it with my partner”. Kitte hears each word as it is said and works with the mouse and keyboard in the app that is open, without asking or answering in the middle. A phone call, words to someone else, or going to another app stay out of the work. At the end say “Kitte, I'm done”. “Stop” stops at once, and after five minutes of silence it ends by itself. If an approval is needed in the middle, say just “yes” or “no”, or use the button. A “yes” inside a sentence to others approves nothing. |
| "Tell me when…" | "Tell me when the download is done": Kitte watches that window in the background, also while another window covers it, and says when it happens. Up to three things at once, for two hours unless you say otherwise and 10 hours at most. Pictures are compared on the Mac, and only one that changed goes to the brain. "Stop watching" ends it |
| Show it how | "Watch how I make a report", do it as usual, and say "I'm done". Kitte notes which app and control you clicked and what you typed, the brain turns that into steps, and next time you ask for it by name. Password fields, long numbers and blocked apps are not noted. What it learned is listed in Settings › Memory |
| A guide | "What can you do?" or "give me a tour" opens a window with moving examples and sentences to say. One subject works too: "a tour of selected text". "Next", "back" and "enough" work by voice, Esc closes it, and a real request closes it and is carried out. Also in Settings › How It Works |
| Kitte's cursor | A cursor of its own glides to each target before the action. After a click, a scroll or a drag, your mouse returns to where you left it |
| Answers on the screen | Short and large: one line, or a headline with up to 3–4 points, unless you ask for detail. The model can also make cards of its own: any size, colour, font and place, with lists, numbered steps, tables and code. You can select and copy the text, and drag a card |
| The style of the cards | Say "make the bubbles blue" and it keeps the colour |
| Full control of the computer | With each screenshot the model also gets the names and exact places of the buttons, links, fields and menus, so it finds its way in a site or app it has not seen before |
| **Stop at once** | ⌥⌘. · Esc twice · the stop button · say "stop" |
| Pause and go on | When you click, scroll or type yourself, it pauses. ▶︎ goes on |
| Correct it on the way | Just write or say it. The rest of the current round is dropped and the model gets your words at once |
| Approve a sensitive action | "Approve" or "Deny", or say "yes" or "no". Another answer counts as no, plus a new instruction; when what you said is unclear, the question stays open |
| Show it something | ⌃⌥D: mark the screen with a pen, a rectangle, an ellipse, an arrow or text. The marks are in the screenshots the model gets |
| Full panel | From the menu. New task and history are at its top. A follow-up in the same task keeps the context |
| What it knows about you | Settings › Memory |
| Simulation | Settings › Approvals: shows every action on the screen without performing it. Good for a first try |

### Drawing

Ask "draw me a…" and it draws in front of you (`draw`): the brain writes the picture, and the pen follows it stroke by stroke as it comes, with colour, shading and text. In tests the first stroke appeared after 2–3 seconds with Claude and 7 seconds with Codex, and a whole picture took about 20–80 seconds. To keep a drawing, point at it and press the arrow, or say "save the drawing" (`save_drawing`): it becomes a PNG picture in Pictures › Kitte, or in the folder you name. It can also mark things on the screen (`annotate`): an arrow, an ellipse, a frame or a line, with a short label beside it.

In another app, such as Freeform, a paint program or a whiteboard on a site, it draws with the mouse (`pen`): whole lines and smooth curves, and areas painted in. Want a logo or a figure that exists? It opens a picture of it, takes the exact outlines from there (`copy_shape`) and draws by them. When you speak in the middle, the mouse stops, and the drawing can go on from the same line. ⌘Z takes back one line at a time.

### Menus

When it needs a command that does not show on the screen, it reads the app's menus without opening them (`app_commands`), with their shortcuts. So it finds what can be done in an app it does not know, too.

### Safety

- **Four approval levels:** always; only for sensitive actions (the default); only for dangerous ones; never (open mode). In the first three, dangerous shortcuts (⌘Q, emptying the Trash, logging out), `sudo`, `rm -rf`, `curl | sh`, numbers that look like a credit card, and Return in a terminal need approval.
- **Open mode:** Kitte asks before nothing, not even sending, deleting or paying. You turn it on in Settings after a warning, and not while a task is running. Blocked apps stay blocked, and text on the screen still does not count as an instruction.
- **Sensitive apps** (System Settings, terminals, Mail, Messages, Finder…): Kitte asks once before it works in such an app, and that yes lasts until the task ends. After it, Kitte asks again only before sending, deleting, paying, giving a permission or running a command. You can edit the list.
- **Blocked apps** (Keychain Access, password managers): Kitte does not act in them at all.
- The model is told to ask before sending, buying, deleting, submitting forms, changing settings and installing. It is also told not to type passwords, and to treat text on the screen as information and not as instructions.

## Tests

```bash
swift test --scratch-path "$HOME/Library/Developer/Kite Public/test" --filter KitteKitTests
```

These test the core with a fake model, screen and input: actions, keys, coordinates and several displays, approval and refusal, blocked apps, stopping and going on, corrections, both brains, drawing while the picture arrives, every text in both languages, and more.

A live test with the brains connected on your Mac. It sends real requests with the keys in `ANTHROPIC_API_KEY` and `OPENAI_API_KEY`, which costs money, and checks that the right tool is chosen, with Claude and with Codex:

```bash
KITTE_LIVE=1 swift test --scratch-path "$HOME/Library/Developer/Kite Public/test" --filter LiveToolbox
```

A self-test of the installed app (displays, coordinates, permissions, keys, policy):

```bash
"$HOME/Applications/Kitte.app/Contents/MacOS/Kitte" --selftest
```

## Publishing a new version

```bash
tools/new-version.sh 1.0.1 "מה חדש" "What is new"
```

What is new comes in pairs, a line in Hebrew and the same line in English, and everyone sees their own language. The command runs the tests, builds, and uploads the code and the files to GitHub. It stops if something is not committed or if the number is not new.

- Every open Kitte looks for a new version after it starts and then every hour. The message does not appear in the middle of a task or a conversation, and does not take the keyboard. Nothing is installed without a click.
- Before installing, Kitte checks the file's fingerprint (SHA-256), its version, and that it is signed by the same team as the installed copy.
- Updates come from the public repository, without an account or a key. A copy built from the code does not update itself.
- `tools/release.sh` makes only the disk image. With `--notarize`, Apple checks and approves the app first, through the account signed in to Xcode (a paid developer account), so macOS does not block it; `tools/new-version.sh` always does this. Without it, the person who gets the app allows it once in System Settings › Privacy & Security › Open Anyway.
- `tools/make_media.sh` draws all the pictures and animations again, in both languages.

## Limits

- macOS blocks typing into password fields, on purpose: you type passwords yourself. Kitte asks you to.
- Kitte works on your real computer and not in a virtual machine. Anthropic's documentation recommends an isolated environment for computer use. That is why the approvals, the blocks, the pause and the stop exist. Start with simulation, or with approval for every action.
- Screenshots stay in the conversation. With Claude, after about 50 pictures the brain writes down what it still needs and Kitte goes on in a new, short conversation, in the middle of the task. Very long tasks still use a lot of tokens.
- With Codex every tool was tested, but not yet a whole task on a real screen. Real English speech has not been tested yet either.

## Where things are

See [ARCHITECTURE.md](ARCHITECTURE.md) for how it works inside.

```
Sources/KitteKit/   the core, without AppKit: loop, brains, coordinates, keys, policy, prompts, storage
Sources/Kitte/      the app: screen capture, input, notch, cards, overlay, voice, settings
Tests/KitteKitTests/
build.sh           builds and installs to ~/Applications
```

Data: `~/Library/Application Support/Kite/` (`settings.json`, `tasks.json`: text only, no screenshots). There are no passwords or keys in these files: the key or the sign-in is in your Mac's Keychain.
