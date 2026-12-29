# Kitte for Windows

**Ask out loud or in writing, and Kitte does it on your PC.**

Version 1.0.4 · Windows 10 (2004) or later, Windows 11 is better · x64 and Arm · Open source (GPL-3.0) · [עברית](README.he.md)

Kitte stays in the taskbar by the clock, floats on the screen, or sits at the top: you choose. It sees what is open, clicks and types with a cursor of its own, and checks that it worked. Before sending, paying or deleting it asks you, unless you turned that off in Settings.

What was checked, how, and what still has to be seen on a real PC: [docs/CHECKED.md](docs/CHECKED.md).

## Building it on a Windows PC

You need no experience for this. It takes two installations and one command.

**1. Install what builds it.** From the makers' own pages:

| What | Version | Page |
|---|---|---|
| .NET SDK | 10.0.405. Under "SDK", in the Windows row: x64 (or Arm64, on an Arm PC) | <https://dotnet.microsoft.com/download/dotnet/10.0> |
| Inno Setup, for the installer | 6.3 or a later 6 | <https://jrsoftware.org/isdl.php> |

**2. Get the code.** On the page of the code: Code, then Download ZIP. Right-click the file, Extract All, and open the folder that has this file (`Windows`).

**3. Open PowerShell there.** Click the address line at the top of the folder's window, write `powershell` and press Enter.

**4. Build.** Paste this line and press Enter:

```powershell
powershell -ExecutionPolicy Bypass -File tools\build.ps1
```

The first time it also downloads parts of .NET, so it takes longer. It runs the tests, then builds. If something is missing or fails, it stops and says what. It installs nothing. If only a test failed, copy what it wrote, and add `-SkipTests` to try the program anyway.

**5. The result** is in `out\Kitte`:

- `Kitte-Setup.exe`: the installer.
- `win-x64` and `win-arm64`: the program itself. `Kitte.exe` in them opens without installing.

Only for your own kind of PC, and faster: add `-Only win-x64`. (Without x64 no installer is made.)

## Installing

Open `Kitte-Setup.exe`: the one from the [latest version](https://github.com/rotem221/kite-notch/releases/latest/download/Kitte-Setup.exe), or the one you built. It installs for you alone and asks for no administrator. For everyone on the PC, choose that on its first page; Windows then asks for one. A copy you built is not signed, so Windows may say "Windows protected your PC": click More info, then Run anyway. Do that only with a file you built yourself or got from a place you trust. Where Smart App Control is on, a program that is not signed is blocked with no such button; there you need a signed copy (`-SignCommand`).

Kitte is already on the PC? Open the new installer over it. It says which version is there, closes Kitte, and replaces its files in the same folder. Your settings and what Kitte remembers stay.

To remove it: Settings, Apps, Installed apps, Kitte. It asks whether to delete also what Kitte remembers, your settings and your key. If you do not say so, they stay.

## The first run

1. **Three short pages** show how it works. The language is the one you chose in the installer. On every page you can change it, and go back.
2. **The brain:** Claude or Codex. If its program is not on the PC, a button opens a PowerShell window that installs it from its maker's site.
3. **The key or the plan:** Claude works with an API key of your own from [Anthropic](https://platform.claude.com/settings/keys). Codex works with your ChatGPT plan, which you approve on OpenAI's page, or with a key from [OpenAI](https://platform.openai.com/api-keys). With a key you pay them directly for what you use, so set a spending limit on their site; Kitte itself costs nothing. The key or the sign-in stays in Windows Credential Manager.
4. **Hearing:** the microphone, and one download of the files that turn speech into text (about 72 MB for each language). Sound stays on the PC. You can skip this and write to Kitte.
5. **Where Kitte stays:** in the taskbar, floating, at the top, or only when needed. You can change it any time in Settings. "Start with Windows" is there too.

At the end a small card opens beside Kitte's place: the kite writes its name in it, flies to its place, and the card says how to begin. It shows once, and a click closes it.

Then press <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>L</kbd> and talk, or click the kite and write.

## Privacy and safety

- **What leaves the PC:** during a task, your request, any text you selected and screenshots go to the brain you chose, with whatever Kitte remembers that matters for the task. So do pictures of a window you asked Kitte to watch, and what you do while you show it something. While Kitte listens, the words it heard go there too, to tell whether they were meant for Kitte.
- **What is kept on the PC:** history, memory, settings and the activity log. Sound never leaves it. The people who make Kitte receive none of it.
- **Sensitive programs** (mail, terminals, Windows Settings and what you add): Kitte asks once before it works in them, and again before sending, deleting or paying. In password managers it does not act at all. Both lists are in Settings.
- **Stop at once:** Esc twice, the stop button, or say "stop".
- It can make mistakes. Read before you approve.

## For whoever works on the code

- The core (`Core`) and its tests (`Tests`) run on any computer: `dotnet run --project Tests`.
- On a Mac, `tools/build.sh` runs the tests and builds the program for Windows. The installer is made only on Windows.
- `-p:KitteRepository=owner/name` and `-p:KitteSite=example.com` turn on updates and the links on the About page. Several at once: `-p:"KitteRepository=owner/name,KitteSite=example.com"` in `build.ps1`, one `-p:` for each in `build.sh`.
- `-SignCommand` in `build.ps1` signs the program and the installer.
- Updates come from the public releases of that repository. The file there must be called `Kitte-Setup.exe`.

## License

Copyright © 2026 the Kitte authors. Kitte is free software under the [GPL-3.0](LICENSE). It comes as it is, without warranty. It stands on the work of others: [credits](docs/CREDITS.md).

Kitte is an independent project. It is not made, approved or sponsored by Anthropic, OpenAI or Microsoft.
