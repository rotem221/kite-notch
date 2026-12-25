# Where Kitte is on Windows

A PC has no notch, so there is no one place that is right for everybody. **The person chooses,** on the last page of the first run and later in Settings, "Place on the screen". Kitte goes there at once.

| Place | At rest | When something is going on |
|---|---|---|
| **In the taskbar** (what Kitte starts with) | A small capsule beside the clock: the kite, and whether it listens | It widens with the word. The line to write in and what Kitte says open right above it |
| **Floating** | The same small capsule at the bottom, in the middle, above the taskbar, or where it was dragged | It widens there |
| **At the top** | A small tab at the upper edge, in the middle | It widens there, and what it says hangs under it |
| **Only when needed** | Nothing on the screen, only the icon by the clock | The capsule comes up above the taskbar, or where it was dragged, and leaves by itself |

In all four there is an icon by the clock: left click opens the line to write in, right click the short menu, and it is red when the microphone is muted.

Someone who had dragged Kitte to a place of their own, before there was a choice, finds it floating there.

## In the taskbar

Windows 11 has no supported way for a program to draw inside the taskbar, and Kitte does not break in: it puts a window of its own, always on top, over a part of the taskbar where nothing is.

- **Which part:** beside the clock and the icons, on the side of the open programs. What is there is read by UI Automation, once a second at rest. The rules are in `Core/KitteHome.cs`, without any Windows call, and are tested; also for a right-to-left Windows, where all of it is mirrored.
- **It widens only into what is free.** When the open programs come too near, it stays small, and what it has to say stands above.
- **When there is no room at all,** when the taskbar hides itself, is at a side (Windows 10), or cannot be read: it floats above, until there is room.
- **The taskbar comes over it** when it is clicked. Kitte comes up again at once.

## What speaks for each

| Place | For | Against |
|---|---|---|
| In the taskbar | Always in sight, and never over anything | Leans on how Windows builds its taskbar, which may change |
| Floating | Always in sight, and can be anywhere | Lies over a small part of the programs |
| At the top | As on the Mac | Covers a bit of tabs and titles |
| Only when needed | Takes no room at all | At rest nobody sees that Kitte is there: Windows hides new icons |

## What Microsoft says, and what follows

The two pages about the notification area ([design guide](https://learn.microsoft.com/en-us/windows/win32/uxguide/winenv-notification), [Win32](https://learn.microsoft.com/en-us/windows/win32/shell/notification-area)) were written for Windows 7, and the first says so itself. There is no newer one that we found.

- **A new icon is hidden behind the arrow, and only the user can bring it out.** So nothing may depend on the icon being seen: the voice and the shortcut always work, being muted is also told by the capsule, and whoever chooses "only when needed" gets a button to the place in Windows' settings where the icon is shown.
- The area is for programs without a window of their own that have a status to show, not for quick launching. Kitte fits: it listens in the background.
- Right click opens a normal menu, near the icon; left click opens what the user expects, on mouse up.
- Small windows of an icon should open near it. **Here Kitte differs on purpose:** the line to write in opens in the capsule's place, because the answer comes there too, and one place is easier than two.

## Dragging it

"Floating" and "only when needed" can stand anywhere:

- Take the capsule by its middle and let it go. Near an edge or near the middle it goes exactly there. Its right click menu then has "Back to the Usual Place".
- The place is kept as a part of the free area, so it is the same one after a restart, and when the display or its scaling changes.
- In the upper half the message hangs under the capsule, with its arrow pointing up, and the capsule moves aside downwards. At a side it grows inwards. Cards and labels keep clear of wherever it is.

## The rules of the place

They are in `Core/Seat.cs`, without any Windows call, and are tested.

1. **Which display:** always the main one, where the taskbar with the clock is, also when the window in use is on another: Kitte has one home, as it has the notch on the Mac, and the line to write in opens there too. (It used to go after the window in use, and the line then opened on the other display, away from the capsule.) Only what is about a place on the screen, such as a card with an answer, stands on the display Kitte works on.
2. **Height:** in its usual place, 12 units above the lower edge of the free area. A taskbar that hides itself leaves no trace in the free area, so its height is added, and it can slide in below the capsule. A taskbar at the top or at a side (Windows 10) needs nothing more.
3. **It moves aside** (floating, and only when needed) for the text field the user writes in, for the place where Kitte is about to click, and for any small window of another program that is always on top (the volume sign, voice typing, a video in a small window): first straight up, just above the thing in the way; if that would be higher than two fifths of the screen, to the side. (From a place that was chosen it may go a quarter of the screen.) It goes back only 1.5 s after the way is clear, so that it does not dance.
4. **Kitte's own clicks go through it.** Before every click, drag or scroll of its own the capsule stops taking the mouse, and takes it again right after.
5. **It never takes the keyboard**, except the line to write in, which the user opened.
6. **A program that fills the main display** (film, game, presentation): Kitte goes away, wherever it stays, and does not come up by itself. It comes when it is spoken to, or when it needs an approval.
7. **It is not in Kitte's own pictures of the screen** (`WDA_EXCLUDEFROMCAPTURE`, Windows 10 2004 and later). It is also missing from the user's own screenshots and recordings.
8. Scaling: all sizes are in units of 1/96 inch times the scale of the display it is on.

## What only a real PC can show

Everything here that is about Windows itself was read, not seen: where the volume sign really is and whether rule 3 sees it, voice typing, a game that takes the whole display (it may cover the capsule), a taskbar that hides itself, two displays with different scaling, a Hebrew Windows, the taskbar of Windows 10. It is in the list of checks, `CHECKED.md`.
