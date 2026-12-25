# Where Kite is on Windows

A PC has no notch, so Kite does not live at the top of the screen. It has two places:

1. **At rest: an icon by the clock** (the notification area). It takes no room on the screen. Left click opens the line to write in, right click the short menu. When the microphone is muted the icon is red.
2. **While something is going on: a capsule at the bottom, in the middle, just above the taskbar.** Listening, working, asking, answering. It comes when there is something to say and leaves by itself. The user can choose another place for it: see below.

## Why the bottom, in the middle

| Place | For | Against |
|---|---|---|
| **Bottom, in the middle** (chosen) | Windows 11 shows its own passing signs there (volume, brightness), so the eye knows it. The same place in a right-to-left Windows, with icons on the left or in the middle, on every display. Titles, tabs and window buttons stay free | The line to write in of chat programs is there: see "it moves aside" |
| The corner by the clock | Near the icon | Notifications and quick settings open there and would cover Kite or be covered. The corner changes sides in a right-to-left Windows |
| Top, in the middle | As on the Mac | Covers tabs and titles. Voice typing (Win+H) is described there by some guides |
| Inside the taskbar | Never covers anything | Windows 11 has no supported way for a program to draw there |

## What Microsoft says, and what follows

The two pages about the notification area ([design guide](https://learn.microsoft.com/en-us/windows/win32/uxguide/winenv-notification), [Win32](https://learn.microsoft.com/en-us/windows/win32/shell/notification-area)) were written for Windows 7, and the first says so itself. There is no newer one that we found.

- **A new icon is hidden behind the arrow, and only the user can bring it out.** So nothing may depend on the icon being seen: the voice and the shortcut always work, being muted is also told by the capsule, and the last page of the first run has one button to the place in Settings where the icon is shown.
- The area is for programs without a window of their own that have a status to show, not for quick launching. Kite fits: it listens in the background.
- Right click opens a normal menu, near the icon; left click opens what the user expects, on mouse up.
- Small windows of an icon should open near it. **Here Kite differs on purpose:** the line to write in opens in the capsule's place, because the answer comes there too, and one place is easier than two.

## Another place, when this one is in the way

The capsule may stand just where somebody's windows are.

- **Settings, "Place on the screen":** bottom, bottom right, bottom left, top, top right, top left. The capsule shows itself there for a moment.
- **Or drag it:** take the capsule by its middle and let it go anywhere. Near an edge or near the middle it goes exactly there. Its right click menu then has "Back to the Usual Place".
- The place is kept as a part of the free area, so it is the same one on every display and after a restart.
- In the upper half the message hangs under the capsule, with its arrow pointing up, and the capsule moves aside downwards. At a side it grows inwards. Cards and labels keep clear of wherever it is.

## The rules of the place

They are in `Core/Seat.cs`, without any Windows call, and are tested.

1. **Which display:** the one with the window in use. While Kite works: the one it works on.
2. **Height:** in its usual place, 12 units above the lower edge of the free area. A taskbar that hides itself leaves no trace in the free area, so its height is added, and it can slide in below the capsule. A taskbar at the top or at a side (Windows 10) needs nothing more.
3. **It moves aside** for the text field the user writes in, for the place where Kite is about to click, and for any small window of another program that is always on top (the volume sign, voice typing, a video in a small window): first straight up, just above the thing in the way; if that would be higher than two fifths of the screen, to the side. (From a place that was chosen it may go a quarter of the screen.) It goes back only 1.5 s after the way is clear, so that it does not dance.
4. **Kite's own clicks go through it.** Before every click, drag or scroll of its own the capsule stops taking the mouse, and takes it again right after.
5. **It never takes the keyboard**, except the line to write in, which the user opened.
6. **A program that fills the screen** (film, game, presentation): Kite does not come up by itself. It comes when it is spoken to, or when it needs an approval.
7. **It is not in Kite's own pictures of the screen** (`WDA_EXCLUDEFROMCAPTURE`, Windows 10 2004 and later). It is also missing from the user's own screenshots and recordings.
8. Scaling: all sizes are in units of 1/96 inch times the scale of the display it is on.

## What only a real PC can show

Everything here that is about Windows itself was read, not seen: where the volume sign really is and whether rule 3 sees it, voice typing, a game that takes the whole display (it may cover the capsule), a taskbar that hides itself, two displays with different scaling, a Hebrew Windows. It is in the list of checks, `CHECKED.md`.
