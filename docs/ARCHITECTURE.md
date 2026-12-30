# Kitte – Architecture

Kitte is a native macOS (26+) app that lives in the notch. It operates the user's own Mac
in a loop: **see → decide → act → re-check**, with the user able to watch,
correct, pause or stop at any moment.

```
 ┌──────────────── Kitte (app target, AppKit + SwiftUI, main actor) ─────────────────┐
 │                                                                                       │
 │  FloatingPanel / PanelView      Overlay (per display)        Settings window          │
 │  chat, plan, action log,        action pulse, model's        model, safety, voice,    │
 │  confirm/question cards,        annotations, user draw       context notes,           │
 │  Stop / Pause                   mode (pen/rect/arrow/text)   permissions              │
 │            │                           ▲                                              │
 │            ▼                           │                                              │
 │  AppModel (AgentDelegate) ── confirmations, questions, takeover pause, voice, store   │
 │            │                                                                          │
 │  ScreenCapturer        InputController        ActivityMonitor      HotKeyCenter       │
 │  (ScreenCaptureKit)    (CGEvent, tagged)      (NSEvent global)     (Carbon hot keys)  │
 │  VoiceController (Speech)                                                             │
 └────────────┬──────────────────────────────────────────────────────────────────────────┘
              │ protocols: ScreenProvider, InputDriver, AgentDelegate, ModelSession
 ┌────────────▼───────────── KitteKit (pure Swift, unit-tested) ──────────────────────┐
 │  AgentLoop          batch execution, halting, pause/stop/interject, custom tools      │
 │  ClaudeCodeSession  the user's Claude Code; CodexServer: the user's Codex             │
 │  Drawing            a picture read while the brain still writes it, in strokes        │
 │  Language           Hebrew or English: say("…", "…"), and the direction               │
 │  ComputerAction     parses the 17 toolset members                                     │
 │  KeyMapping         xdotool-style names → macOS virtual key codes + the letter       │
 │  Geometry           screenshot sizing, pixel ↔ global point mapping, panel placement │
 │  SafetyPolicy       risk levels, sensitive/blocked apps, confirmation modes           │
 │  Prompts            system prompt, custom tool schemas, voice stop/yes/no words      │
 │  Store              settings, task history, context notes (JSON in App Support)       │
 └───────────────────────────────────────────────────────────────────────────────────────┘
```

## The loop (`AgentLoop.run`)

1. Pick the active display (the one under the cursor), take a screenshot
   (Kitte's own windows are excluded), send it with the request.
2. The model answers with text and/or tool calls. Computer actions
   have the names of `computer_toolset_20260801` (`left_click`, `type`,
   `zoom`, …); Kitte adds its own tools (`KitteTools`): `draw`, `annotate`,
   `show_card`, `open_app`, `research_web`, `request_confirmation`, …
3. Calls run **in order**. Before each input action:
   - coordinates are validated and mapped from screenshot pixels to global
     points (`ScreenshotGeometry`);
   - `SafetyPolicy` classifies the action (blocked app → refused; sensitive
     or dangerous → the user confirms in the panel or by voice). Working in a
     sensitive app is approved once per task; sending, deleting, permissions
     and commands there still ask each time;
   - the overlay shows where the action will land, the panel moves out of
     the way, and there is a short preview delay;
   - stop / pause / a new instruction from the user halts the rest of the batch.
4. Every call gets a result. After a failure, the rest of the batch gets the
   documented halt text. If a batch changed the screen but did not end with
   a screenshot, a fresh one is attached to the last result.
5. Repeat until the model ends its turn, the user stops, or the step limit.

Follow-up messages reuse the same conversation (context is kept). Results
that never reached the model (after a stop or a network error) are sent at
the start of the next request, so the history always stays valid.

A long conversation with Claude Code is renewed (`ClaudeCodeSession`): Claude
Code keeps at most 100 pictures, and each time it takes old ones out the whole
conversation is read again (10 to 12 s). From 50 pictures the brain is asked to
put its notes (`keep_notes`) in front of its next actions; the next message
with a picture of the screen then starts a new process, told the words said so
far and the notes. Without notes this happens at 80. Codex is left as it is.

## Coordinates and multiple displays

* Global space = Quartz points, origin at the main display's top-left (what
  `CGDisplayBounds` and `CGEvent` use). Displays left of / above the main
  one have negative coordinates.
* Screenshots are captured at the display's pixel size and scaled down to fit
  the model's limits (≤ 1920 px long edge by default, ≤ 4784 visual tokens),
  keeping the aspect ratio. The model answers in screenshot pixels;
  `toGlobal` maps them back (`x_g = frame.minX + x · frame.width / imageWidth`).
* `zoom` captures a region at full Retina resolution, so small text stays
  readable without sending huge full screenshots.
* `switch_display` changes which display screenshots and coordinates refer to.

## Key state

`InputController` tracks every key and mouse button it holds down. Modifiers
go down in a fixed order and come up in reverse; `releaseAll()` runs on stop,
pause, end of run and after `hold_key`, so nothing stays stuck. Text is typed
as Unicode events (works with Hebrew and English layouts); newlines and tabs
are real Return/Tab presses. Shortcuts use key codes, so `cmd+c` works under
any input source.

## User in control

| Mechanism | Where |
|---|---|
| Emergency stop: ⌥⌘. , Esc twice, the Stop button, saying "עצור"/"stop" | `HotKeyCenter`, `ActivityMonitor`, `VoiceCommands` |
| Takeover pause: clicking, scrolling or typing yourself pauses the agent | `ActivityMonitor` (agent events carry a marker and are ignored) |
| Real-time correction: type or say something while it works | `AgentLoop.interject` → delivered next turn, rest of batch skipped |
| Confirmation before risky actions (policy + model-requested) | `SafetyPolicy`, `request_confirmation`, `ConfirmationCard` |
| Blocked apps (password managers, Keychain) | `SafetyPolicy.blockedApps` |
| Dry run: show every action without performing it | `DryRunInput` |
| Visible actions: overlay pulse + action log with risk badges | `OverlayView`, `PanelView` |
| On-screen text is data, never instructions (prompt-injection rule) | `SystemPrompt` |

## Brains

`ModelSession` is the only interface the loop needs. There are two brains, and
both run through the maker's own program on this Mac: Claude (Claude Code) with
the user's own API key, and Codex with a key or the user's ChatGPT plan. They share one
text protocol, described below, so every tool works with both;
`LiveToolboxTests` checks that with real requests.

## Files

| Path | What |
|---|---|
| `Sources/KitteKit/*` | Core logic (no AppKit) |
| `Sources/Kitte/App.swift` | Entry point, menus, hot keys, settings window |
| `Sources/Kitte/AppModel.swift` | App state, `AgentDelegate` |
| `Sources/Kitte/System/*` | Screen capture, input, activity monitor, permissions, voice |
| `Sources/Kitte/UI/*` | Panel, overlay, settings |
| `Tests/KitteKitTests/*` | Swift Testing suite with fakes for model, screen, input |
| `~/Library/Application Support/Kite/` | `settings.json`, `tasks.json` (text only, no screenshots) |


## The keys and the plan

`BrainKey` keeps one key for each brain in the login Keychain (service `app.kitenotch.kite.key`), checks a new one by asking its maker for the list of models, and hands it only to the process of that brain. It is never written to a file, the log, the settings or a prompt, and the user's own sign-in to Claude Code or Codex is neither read nor changed. Tests and `swift run` do not touch the Keychain: they read `ANTHROPIC_API_KEY` and `OPENAI_API_KEY`.

`ChatGPTPlan` signs in with a ChatGPT plan, the way OpenAI describes for open source apps that run on the user's own computer: the page opens in the browser, the answer comes back to an address on this Mac, and the sign-in is kept in the same Keychain. Codex gets a short-lived token through a provider of its own (`CodexServer`), never the lasting one, and Kitte renews it. Only models that the plan and Codex both offer are used. There is no such way for a Claude plan, and none is offered.

`Tests/fake_api.py` answers like both APIs on this Mac, so the whole way through the real Claude Code and Codex is checked with a made-up key and at no cost, including that no other sign-in is ever used.

## Claude

`ProviderKind.claudeCode` runs the model through the local Claude Code CLI, with the user's API key. `ClaudeCodeProcess` keeps one `claude -p --input-format stream-json --output-format stream-json` process per task, with `--bare`, `--tools ""`, `--strict-mcp-config`, `--setting-sources ""` and `--disable-slash-commands`, so Claude Code cannot act on its own. Every `CLAUDE*` and `ANTHROPIC_*` variable is taken out of the child environment, and only the key and a folder of Kitte's own (`CLAUDE_CONFIG_DIR`) are put in; in the bare mode Claude Code never looks at the user's own sign-in. (Web research runs without `--bare`, which has no web tools; given a key, Claude Code uses that key.) Its working directory is `Application Support/Kite/claude-code`. A stop kills the process; the next message restarts it with `--resume <session-id>`.

Because Claude Code exposes no tools here, `ClaudeCodeSession` uses a text protocol: the system prompt asks the model to end each reply with one ```json {"calls": [...]} block, which becomes `ToolCall`s. Results go back as one text summary plus the screenshots as image blocks. An unreadable block is sent back for correction up to twice.

## Codex

`ProviderKind.codex` runs the model through the installed Codex (`codex app-server`, JSON lines on stdin and stdout). It works in a folder of Kitte's own (`CODEX_HOME` is `Application Support/Kite/codex-home`), and gets the key over that connection when it starts, with the credential store set to `ephemeral`: Codex keeps it in memory and writes it to no file. A refused key (401) ends the turn at once instead of being tried again. `CodexServer` keeps one process for every conversation; each conversation is a thread that is not saved to disk. `CodexRunner` turns a thread's events into the events `ClaudeCodeSession` already reads, so both brains share the text protocol, the early actions and their tests. With no model chosen, `RequestTier` sends everyday and deep work to the quicker model (`CodexServer.quickModel`). When a turn shows no sign for `stuckAfter` seconds (thinking is a sign), `CodexRunner` interrupts it and asks another model in the same thread.

Codex never acts on its own: its features (shell, files, plugins, hooks, computer use and more) are off, the MCP servers of the user's configuration are disabled per thread, the sandbox is read-only, there is no environment, every request for permission is answered with an error, and a turn that starts a tool of its own is interrupted. A stop interrupts the turn and the thread goes on. Web research runs in a separate process that ends with the answer.

The brains are shown by name with a plain symbol (`Brand`): no company's logo is in this repository or in the app.


## Experience layer (bubble, cursor, callouts, sounds)

- `UI/Bubble.swift`: `BubbleController` owns a borderless non-activating `NSPanel` at `.statusBar` level, top-center by default (position saved in `UserDefaults`). Collapsed it is a 260×34 pt glass pill: one line (`AppModel.bubbleLine`, live speech while listening), and one button (mic; stop while running; resume + stop while paused). Expanded it adds `ChatList` (user and assistant lines only; runs of actions fold into one line) and an input. The window is resized to the pill when collapsed so it never blocks clicks around it; `avoid(_:)` hides it for a moment when the agent acts under it.
- `UI/Greeting.swift`: the welcome, once after the first run. One panel over the menu bar: `KitteIntro` draws the kite that writes the name (`Resources/Intro/kitte-intro.json`, 60 moments a second, from the shapes of the logo), then the island opens, the kite flies to `BubbleController.kiteHome`, and the words come. With Reduce Motion there are only the words.
- `UI/Overlay.swift`: `OverlayModel.agentCursor` is Kitte's own pointer. `AppModel.willPerform` glides it from the user's real cursor to each target (spring, ~0.5 s) before the action runs, and `click()` plays a ripple. `InputController.returnCursor` warps the real mouse back to where the user left it after clicks, scrolls and drags; `cursor_position` reports the agent's point.
- On-screen replies: `AgentLoop` emits `.focusRegion` for every zoom. On completion `AppModel.showOnScreen` draws the final reply straight on the screen (`ScreenText` in the overlay, not in the bubble) under the last zoom region (or the last action point) with a thin ring around it, or in the upper middle of the work display when there is nothing to point at. `AppSettings.answerStyle`: `.dark` (white on black), `.light` (black on white), `.bare` (text with a shadow). It stays for a reading time (6 s + 70 ms a character, at most 40 s) and a global click or key press dismisses it. Interim words appear in the same style by the agent cursor. There are no spoken replies. The system prompt asks the model to zoom on the result last and keep the reply short.
- Acting while the user speaks (`SpeechIntent`, `AppModel.heardPartial`): partial transcripts are watched; clear words start the task in the flow of the sentence (`UtteranceTracker.flow`, `AppModel.actInFlow`), (`FirstStep`: is there an action and what it is about? "I want you to" is not enough, "open the notes" is) and otherwise after a short pause (0.45 s without voice when the words are clear, 0.65 s when not) with at least 3 words that do not end on a hanging word ("and", "ואז", "את"…), the task starts with `SpeechIntent.earlyTask`. Later pauses and the final transcript reach the model through `AgentLoop.note` ("still speaking" / "finished speaking", each repeating everything said so far). Unlike `interject`, a note does not skip the rest of the current batch. When the brain has nothing to begin with yet, it is asked again as soon as there is, not after a fixed time (`AgentLoop.restOfWords`, `moreToGoOn`). Whether the words are for Kitte is asked of a quick model (`ProviderConfig.askingModel`) at the first breath, and a yes is kept while the same sentence goes on. "Stop" in a partial of up to 3 words stops at once.
- Along with a talk (`FollowTalk`, `TalkFeed`, `AgentLoop.nextOfTalk`): the next words go to the brain while the hands still carry out its last block, 7 words at a time, 4 when nothing is in hand, or at a breath. When it is time to look and the hands are still busy, a picture of the work as it stands goes along (`glance`). The first block of a talk is always looked at before the next one, because a way of working may do nothing in that app.
- A plain letter key goes out with its own character (`KeyCombo.character`), not only by its place on the keyboard. Otherwise "r" is "ר" while the keyboard is in Hebrew, and a page that picks a tool by the letter ignores it.
- Live screen (`System/LiveScreen.swift`): during a task an `SCStream` of the work display runs at up to 15 fps at the model's screenshot size, without the cursor and without Kitte's windows. ScreenCaptureKit delivers a frame only when the content changed, so the stream is also a change detector. `ScreenCapturer.capture` serves the newest frame when the screen has been quiet for 120 ms (no capture delay), and `waitForScreen` replaces the fixed settle delay: it returns once the screen changed and is still again, or after a while without a change; how long depends on what the action can do (`ScreenSettling.work`: typing or a drag shows at once, a click may load something). A click that changed nothing returns `AgentLoop.noChangeText` to the model. The stream stops 30 s after the task ends. The model is still called per turn (Claude Code has no realtime video input).
- `KitteKit/SoundDesign.swift`: open / close / done / error / listen / wait sounds, Kitte's own, one soft voice with a small reverb, made in code (no audio files). `System/SoundFX.swift` makes them in the background at launch and plays them.
- Screen capture: all Kitte windows use `sharingType = .readOnly` by default, so they appear in screenshots, recordings and screen sharing. `ScreenCapturer` excludes the app from the model's screenshots with an `SCContentFilter`, independent of that setting.
- `--no-takeover` (launch flag, for scripted checks) keeps the user's own clicks from pausing a task.

## Screen elements (Accessibility)

`AXElementReader` (`System/AXElements.swift`) reads the front app's focused window, its sheets and open menus, the menu bar and the Dock. It runs off the main thread with a 0.25 s messaging timeout and a 0.6 s budget, and sets `AXManualAccessibility` so Chromium and Electron build their trees. Web areas only list children in view. `ElementText.describe` (Kit) turns the snapshot into lines like `button "Save" (812,440)` in screenshot pixels, top to bottom. They go with every full screenshot: the first one of a task, `screenshot`, the automatic screenshot after a batch, `switch_display`, `open_app` and `open_url`. The model targets controls by name instead of estimating from the image, and uses the image for canvas, games and custom controls.

## Opening apps and addresses

`open_app` activates a running app by name, or finds the bundle by file name or localized (Dock) name in the usual Applications folders and opens it with `NSWorkspace.openApplication`. `open_url` takes only http(s) addresses and opens them with `NSWorkspace.open`, optionally in a named browser. Both wait for the screen to settle and return a screenshot with the element list.

## Cards

`show_card` → `ScreenCard.parse` (Kit, tested) → `AgentDelegate.showCard` → `CardWindows` (`UI/Cards.swift`).

Each card is its own borderless, non-activating `NSPanel` at status-bar level. Its text can be selected, the user can drag it by its background or the handle, and nothing elsewhere on the screen is blocked. Card text is parsed by `CardBlock.parse`: headings, bullets, numbered steps, code and paragraphs, with inline Markdown. The model chooses:
- size: `size`, or `font_size` from 9 to 300 (big words that do not fit the screen are made smaller, and stay whole);
- font: `fonts`, one name for the whole card or one for each line of text. `Fonts` finds the installed family by the name a person says, also for the words of a drawing (`font-family`), and tells the brain when one is not installed or has no Hebrew letters;
- colours: `text_color`, `background` (or `none`), `opacity`, `border`;
- `width`;
- placement: `near` a region, optionally with a `ring` drawn in the overlay; `at` a point; or a named `place`;
- `seconds`, where 0 means until closed;

The same `id` updates a card in place.

When the pointer is over a card, a small toolbar appears with close, pin, smaller/bigger (×1.15 from 0.5 to 4), copy and a drag handle (`performDrag`). Moving, pinning or rescaling a card pins it. Other cards close after their reading time, on a click elsewhere, or on Esc, but never while a task runs, because the agent's own input would close them. A card with `seconds: 0` stays until it is closed.

The final reply is shown as the card `answer`. If the model laid out its own cards during the task, the final words only go to the pill.

## Drawing

`draw` takes an SVG. `ScreenCard.drawing` (Kit, tested) reads it while the brain is still writing: whole elements only, turned into strokes and fills with curves, gradients and text. `PenPlan` gives every stroke its time, at a hand's pace but never far behind the brain, and `CardView` shows the pen where the line is now. A new version of the same drawing keeps what is already on the paper. Marks on the screen (`annotate`) go through the same `Pen`, with their label beside them.

`save_drawing` and the button on a drawing (`DrawingPicture`) paint the same strokes, finished, into a PNG of 2400 pixels. `DrawingFile` (Kit, tested) picks the place: a visible folder in the user's home, never over another file. The last eight drawings can be saved after they were closed.

`pen` draws in the app that is open. `MousePen` (Kit, tested) turns an SVG into lines of close points in the place the brain gave, and paints areas with strokes side by side, so nothing leaks as from a paint bucket. The first line begins through every check of a press of the button; each next one checks that the same window is still there. What lies outside the place is cut off, as in any SVG. A line that begins and ends on one button that sends, pays or deletes is not drawn: that is a click, and it needs its own approval. `copy_shape` (`ShapeCopy`) takes the outlines of a shape from the screen itself, on the computer. `app_commands` reads the menus through Accessibility (`MenuReader`, `MenuList`).

`HeadOn`: while the screen settles after a step, the shown cursor already sets out for the next place of the same reply. Nothing is pressed before that step's own checks.

`tools/make_media.sh` draws the documents' pictures; `draw.gif` replays a drawing with its real timing.

## Two languages

`AppLanguage.current` is Hebrew or English. Every text a person can see is written once, in both: `say("…", "…")`; `LanguageTests` fails on a text in Hebrew alone. The roots of the windows take their direction from the language and are built again when it changes; the menus too. The brain is told which language to answer in, and requests are understood in both, whatever the choice. What macOS asks comes from `Resources/*.lproj`.

## Voice across pauses

`Voice` feeds the microphone tap through a `RequestSink`, so recognition can restart without touching the audio engine. When the recognizer ends a round at a pause, a new round starts and its text is appended to what was already heard (up to 8 rounds). Only Kitte's 2.4 s silence timer ends the utterance. Every partial, pause decision, round end and the silence timer are logged to `voice.log`.

## Always-on listening

`Voice.startContinuous` keeps one on-device recognition running: an utterance
ends after 1.6 s of silence, the round restarts without closing the mic, and a
quiet round is refreshed every 40 s. Each utterance goes through
`Addressee.decide` (KitteKit, unit-tested) with an `AddressContext`:

1. a wake word ("קייט", "hey kite"...) in the first words: addressed, the name is removed;
2. another app holds the microphone (`MicUsage`, Core Audio process list): only the name counts;
3. a pending question or confirmation: a yes/no answer counts;
4. inside a conversation (8 s after the last exchange, longer while a task runs): everything counts, except fillers, talk to others and "תודה"/"זהו" (ends it);
5. otherwise a score: command verb, screen words, an app name, a screen question, a request opener, minus cues of talking to someone else. 3+ acts, 2 asks "זה אליי?" in the small window under the bar, less is dropped.

Partials only reach the agent (act-while-speaking) once the conversation is open.

## Bubble management

The agent owns every bubble: the prompt tells it to choose size, colours and
place, to close what no longer helps (`clear_cards`) and to move what is in the
way (`show_card` with the same id). `CardWindows.avoid` moves any bubble under
the next action point to the farthest free corner. Its current step is the
"status" bubble under the bar, the final reply the "answer" bubble. Default
colours come from the answer style (black or white), or from `set_bubble_style`,
which saves `cardBackground`/`cardText` in the settings. Hover shows only a small X.

## Name and short answers

The app is `~/Applications/Kitte.app`, bundle id `app.kitenotch.kite`. Permissions
belong to that id and the signature, so neither should change. The wake word is "קייט"/"Kitte"; `contextualStrings` helps the recognizer hear the name. Answers are
held short twice: the prompt asks for a line or a headline plus 3-4 bullets, and
`ScreenCard.condense` cuts any bubble to 6 lines / ~360 characters.

## Lessons from testing (Dec 2026)

- Room talk inside the conversation window used to become tasks (and each task
  kept the window open). Now, while engaged, an utterance still has to read like
  a request (score ≥ 1) or be a short follow-up (≤ 3 words), early action while
  speaking needs a score ≥ 2 or the name, and the window is 8 s, kept open only
  while a task runs.
- The Hebrew recognizer does not know "קייט": it drops it or writes "כעת", so
  "כעת" at the start counts as the name. The name is also
  given to the recognizer as a contextual string.
- Always-on mode writes no room talk to disk: ignored utterances are logged as a
  word count only.
- One soft shadow (`floatingShadow`) for every bubble, with 24+ pt of room in its
  window so it is never clipped into a grey box. The X is on the top-left corner.
- Notes in English are not shown to a Hebrew user; answers keep their Markdown
  headline (it used to be stripped).

## No name needed

While it listens, Kitte reads the words to tell who they are for: a clear request ("תפתח את המחשבון") runs with no name before it, room talk is
ignored, a borderline one gets a small "בשבילי?" bubble, and "שומע אותי?" is
answered at once. During a call nothing runs on its own: only a clearly worded
request gets the "בשבילי?" bubble. The name Kitte still works but is never needed.

Speech recognition puts a right-to-left mark (U+200F) before Hebrew text; it
hid the first word (the command, or the name) from matching until
`SpeechIntent.normalized` started dropping format characters.
For debugging, `defaults write app.kitenotch.kite VoiceDebug -bool YES` writes
ignored speech to voice.log in full; leave it off otherwise.
