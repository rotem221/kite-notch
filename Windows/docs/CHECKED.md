# What was checked, and what was not

Kitte for Windows was written and built on a Mac. It was then run on a real Windows, a rented computer at GitHub, by a check that takes pictures. **On a person's own PC it was installed and used for short times. A crash that was met there is fixed, and that was not yet tried again on the same PC.** So this page keeps apart what was run and seen to work, and what was not.

## Run on Windows, and works

On Windows Server 2025 (the same base as Windows 11 24H2), one display of 1920 x 1080 at 100%, without a microphone or a sound card. `tools/look.ps1` does it, and `.github/workflows/windows.yml` runs it. The answers came from a **made-up brain**: the real Claude Code for Windows, with a made-up key and written replies.

| What | How it went |
|---|---|
| The tests | All that can run without a real brain pass there |
| A whole task | "Write hello": Kitte opened Notepad and wrote a line in English and in Hebrew, and the check read it back from Notepad |
| A command in the terminal | Asked first. "Deny": it did not run. "Approve": it ran |
| Stopping | Esc twice stopped a task in the middle |
| Where Kitte stays | Each of the four places was chosen on the last page of the first run and Kitte went there at once. In the taskbar it stood beside the clock and covered nothing, showed "Working" there during a task, and the line to write in opened right above it. A taskbar that is full, that hides itself or is right-to-left, and a second display, were not seen |
| A wrong choice in the first run | Back to every page before, and the other language on every page; the page stays the same one |
| Another place | The capsule was dragged by the mouse in the middle of a task, stayed there with its message, and the place was kept. At the top the approval hangs under the capsule, and in the top left corner it works as well |
| The welcome after it | The kite writes the name in a card, the capsule opens, the kite flies to its place there, and then the words come: in the taskbar, floating and at the top. With Windows' animations off there are only the words. It leaves by itself |
| The first run | Every page opens, in Hebrew and in English, and nothing is cut |
| The settings | The first page, in Hebrew, in English, and in dark |
| Writing | Ctrl+Alt+K opens the line, and it has the keyboard; Esc closes it |
| A long use | `tools/long.ps1`: eight minutes of work without a pause (237 rounds: Notepad, a long web page, drawing, a plan, cards) and eight minutes of mouse, keyboard, windows and changes of resolution (319 rounds). Kitte stayed open and its memory did not grow without end. This is how a crash that a person met on a real PC was found and fixed: the text of a rectangle told itself without end |
| Not in pictures | A picture taken by another program does not show Kitte's windows |
| Reading a window | The controls of Notepad and of the taskbar were read by name |
| Speech | The files came down and opened in both languages, and a recording of an English computer voice was understood, though not word for word: "open the calculator and write hello world" came out as "Opened the calculator and right hello world" |
| Building | `tools/build.ps1` makes the program and the installer |
| The installer | Walked through with the mouse by `tools/look-setup.ps1`, page by page, in Hebrew (light) and in English (dark): for whom, the terms, the folder, the shortcuts, the end. Also a folder of one's own, for everyone on the PC, an update to the same folder, and the removal; what Kitte remembers stays |

## Run on a Mac, and works

| What | How |
|---|---|
| The core: the work loop, the approval rules, who Kitte is spoken to, memory, cards, drawings, "tell me when", "watch how I do it", the place of the capsule | Its own tests, with made-up screens and a made-up brain: every Mac test that has a meaning on Windows, and more. They run with `dotnet run --project Tests` |
| The way to Claude and to Codex with an API key | The real Claude Code and the real Codex, on a Mac, against a made-up server with a made-up key: answers, pictures, a second question in the same conversation, the web tools, a wrong key |
| Codex on a ChatGPT plan | The sign-in, its checks, the new token each hour, signing out and the limits, against a made-up OpenAI; and the real Codex, on a Mac, with a made-up plan: it sends nothing that OpenAI does not take on a plan |
| Whole requests with the real Claude | On a Mac, with drawn screens and made-up programs, through Claude Code: 24 of 25 tools chosen right (the other one asked first), 36 of 36 right on who is spoken to, three talks drawn while they were said, selected text, "tell me when", "watch how I do it", the guide, a search on the web. Drawing along came late at times: half of the labels of one talk were more than 14 seconds after the word |
| The quicker start of 1.0.1, with the real Claude | On a Mac, words given one by one at a person's pace to a pretend program: 8 of 8 done right; the first step came 5.1 s after the first word instead of 6.0 s, the work was over after 8.9 s instead of 10.1 s, and the brain answered "wait" 2 times instead of 14. Words meant for other people moved nothing (6 of 6), and a talk was drawn to its end on a page whose letter keys do nothing |
| Corrections of a drawing, with the real Claude | On a Mac, on a pretend screen: 8 corrections of a cat, a house and a diagram (larger ears, a hat, the sun on the other side, no tree, a blue door). Each was made in the drawing that was there: 83% to 98% of the shapes stayed the very same, and the pen drew only what was new. When a correction comes while the pen is still at work, it goes on with what it had not come to (worked out from its plan, and looked at in pictures the tests paint). 7 of the 8 took 2 to 10 seconds, one 18. On a pretend drawing board, 2 corrections were made with the mouse without clearing it |
| A speech part that is missing (1.0.5) | On a Mac, with the same speech library: without its file .NET ended the program a moment after the error was caught, with the very error that a person's PC had recorded twice. Now it is looked for first, and the program goes on |
| Numbers that make no sense (1.0.7) | On a Mac: every tool but two (the web search, and the one that waits for somebody to talk), and every action with a place or a number, were given numbers that are far too large, below zero or no number at all. None ends the program or its loop |
| Drawing with the mouse in another program (1.0.5) | On a Mac, with made-up screens: whole curves, painted areas, the outlines of a made-up emblem copied from a picture, words in the middle, a stop between two lines, another window over the place, and no line on a button that sends or deletes |
| Speech into text, in Hebrew and in English | The real speech files, on a Mac, with recordings of a computer voice given as a live microphone: also quiet sound, a change of microphone in the middle, and the download of the files from a local server |
| The calls to Windows | The 167 Windows functions in the program of 1.0.0 were compared with Microsoft's own description of Windows: the names, the number and size of what is given and returned, and the structures. 158 are the same; the other 9 were looked at one by one and are right (for example a function that Microsoft lists under a newer name of the same file). This says the calls are written correctly, not that they do what Kitte needs |
| How the first run fits its window | The heights of the pages were worked out from the font's own measures. Two were too tall and are fixed |
| The program itself | Compiles without errors or warnings, and a folder for x64 and for arm64 comes out. |

## Not checked at all

- **A real microphone, and a person's voice.** Nothing was heard live on Windows. With the computer voice, on the Mac, "כרום" was heard as "חירום" and "קייט" sometimes as "קיץ"; Kitte takes both into account, but that was not tried in a conversation.
- **A real ChatGPT plan**: the sign-in on OpenAI's page, in a browser on Windows, and any task on it.
- **A real API key,** with a real task, from beginning to end; and the real Codex, which has answered only a made-up server.
- **A mouse click of Kitte's in another program,** browsers, closing programs, reading the selected text, "tell me when" and "watch how I do it" in real programs.
- **Sounds, the camera, the panel with the history, the drawings and the pen, and the other pages of the settings.**
- **The update,** and the wizard of the installer as a person sees it.
- **Windows 10 and Windows 11 themselves,** a PC with arm64, text at another size than 100%, and more than one display.
- **What 1.0.1 added, on Windows itself:** the start in the middle of a sentence with a real voice; the letter keys while the keyboard is in Hebrew (which programs take the change of language, and how fast); the live picture at 15 a second on a weak PC.
- **A correction of a drawing, on Windows itself:** that the sheet keeps its place, that nothing blinks when a part changes, and where the pencil stands.
- **The repairs of 1.0.5 and 1.0.7 on Windows itself:** the missing speech part, the clipboard of a program that does not answer, a card taken by hand while it glides, a window at the edge between two displays. The long use above was last done before 1.0.1.
- **What 1.0.5 added, on Windows itself:** drawing with the mouse in Paint or on a page, copying a shape from the screen, and reading a program's menus and buttons.
- **Speed on a PC,** and most of all on a weak one.

A first round of corrections on the PC is to be expected.

## The first hour on a PC, in this order

Each step needs the ones before it. When one fails, stop there: the log (`%APPDATA%\Kite\voice.log`) and what the build wrote say why.

1. **Build:** `tools\build.ps1 -Only win-x64`. The tests pass, and there is `out\Kitte\win-x64\Kitte.exe`.
2. **Open it.** The pages, then the brain, the key, the microphone, and where Kitte stays. Go back once and change the language once on the way. Then Kitte is where you chose.
3. **Write a request:** click the kite, "open Notepad and write hello". The capsule widens, Notepad opens, the words are there, and the capsule is small again.
4. **Say one,** in Hebrew and in English. "Listening" shows from the first word.
5. **Stop it in the middle:** Esc twice, the button, and the word "stop". The mouse and the keyboard are yours at once, and no key stays pressed.
6. **An approval:** ask for a message to yourself in a mail or chat program. It asks once before it works there and once before it sends. Say no: nothing was sent.
7. **The terminal:** ask it to run `dir`. It asks for the command itself.
8. **Protection:** ask for Windows Settings, Privacy & security, and to turn a switch. It asks. When Windows asks for an administrator, Kitte does not touch that window.
9. **A password field:** open any sign-in page while Kitte works. It takes no picture of the password and does not type there.
10. **"Stop looking":** say it in the middle of a task, also inside a longer sentence and while another program is in a call. The task waits at once and the capsule says so until "you can look".
11. **Hard to hear:** play loud music and speak to Kitte; open a call in another program and turn Kitte's microphone on. It says what is wrong within a few seconds.
12. **Two displays with different scaling,** if there are: clicks land in the right place on both.
13. **A program in full screen:** the capsule stays away unless you turn to Kitte.
14. **A letter in Hebrew:** with the keyboard in Hebrew, open a drawing page (Excalidraw) and ask for a rectangle. The tool is chosen by its key, and a second later the keyboard is in Hebrew again.
15. **The abilities:** select text and ask to shorten it; "tell me when the download ends"; "watch how I do it"; work while you talk; draw something, and then ask for a change in one part of it (only that part changes).
16. **Speech files:** Settings, Remove while Kitte listens, and download them again.
17. **The installer:** the full `tools\build.ps1`, then `Kitte-Setup.exe`, then an install over it, then the removal (your memory stays unless you say so).

## Look closer at these

The code was read once more only for faults of a first run, and the 25 that were found are fixed. These could not be settled by reading:

- **The keyboard stays where you were:** with the caret in Notepad, click the capsule's buttons, the arrows of the guide and a card. Only a click on the writing line may take it.
- **The sound of the welcome:** its pictures were checked, and nobody has heard it on a PC yet. Nor was it seen with "Only when needed".
- **Not in pictures:** a Win+Shift+S picture shows no capsule, card or hint.
- **In the taskbar:** open many programs until there is no room beside the clock, and close them; click the taskbar, open Start and the quick settings: Kitte is there again each time and covers no button. Let the taskbar hide itself: Kitte floats.
- **Another place for Kitte:** Settings, "Place on the screen", each of the four; the message hangs under it at the top. Floating: drag it by its middle: it follows the hand, does not leave the main display, stays where it was let go, and is there after a restart. A plain click still opens the line, and its buttons still work.
- **Dragging** a card or the guide while Notepad is in front: does it move with the mouse, or only when it is let go?
- **Text at 125% and 150%:** no word is cut in long answers and in cards of one line.
- **Two displays at 100% and 150%:** with a window in use on the second one, the shortcut opens the line on the main one, right by the capsule. A film over the whole second display does not hide Kitte. The panel, a card and Kitte's pointer keep their size when they move between them. The settings window may be too tall on the larger one.
- **High contrast:** the chosen item in a list can be read.
- **A password field in a browser that was just opened:** listen, and click one. Kitte says so within a second.
- **A question of an administrator, and a locked screen, in the middle of a task:** the task waits and goes on afterwards, and no Ctrl or Shift stays pressed.
- **The clipboard:** copy a picture, let Kitte type several lines into Notepad, wait two seconds and paste. It is your picture.
- **No yellow frame** around the screen during a task (Windows 11).
- **The icon by the clock:** Enter on it opens the writing line once, and does not close it again.
- **A display added in the middle of a task:** Kitte may say it is gone; it has to go on.
