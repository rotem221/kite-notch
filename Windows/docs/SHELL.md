# How the Windows shell is built

WPF, one process, one main thread. At rest there is a small capsule where the person chose (in the taskbar, floating, or at the top), or only an icon by the clock; it widens while something is going on. `PLACEMENT.md` says why, and its rules bind.

## The windows

| Window | Kind |
|---|---|
| Icon by the clock (`System/TrayIcon.cs`) | `Shell_NotifyIcon`. Left click: the line to write in. Right click: the menu |
| Capsule and its message (`UI/Bubble.cs`) | a `KitteWindow` in the place that was chosen (`Core/KitteHome.cs`). Takes the mouse only on the capsule and on the message. "Only when needed": not there at rest |
| Kitte's pointer (`UI/Overlay.cs`) | a **small** `KitteWindow` that is moved, so that nothing large is redrawn 60 times a second. Never takes the mouse |
| Marks on the screen, "show it something" (`UI/Overlay.cs`) | one see-through `KitteWindow` per display, only while there is something to show |
| Cards (`UI/Cards.cs`) | one `KitteWindow` each |
| The welcome, once (`UI/Greeting.cs`) | one `KitteWindow`: a card beside Kitte's place, with room for the way of the kite from it to the capsule. What there is to draw at each moment is in `Core/KitteIntro.cs`, and `UI/KitteIntroView.cs` draws it. The capsule stays away until the name is written |
| Settings, first run, guide, history | ordinary windows, one at a time, opened by the user |

`KitteWindow` (`UI/KitteWindow.cs`) is the base of all the floating ones: borderless, always on top, not in the taskbar or Alt+Tab, never activated by a click (unless asked: `TakesKeyboard`), left out of captures. Places and sizes are given in **global points = physical pixels** with `PlaceAt(CGRect)`; inside the window WPF's own units apply, and `UiScale` is the ratio. Ordinary windows are left out of captures too (`CaptureShield.Hide(window)`).

## The icon and the capsule

The capsule is black with fully round ends. Its place comes from `SeatKeeper.Next` (`Core/Seat.cs`), asked again 10 times a second while something is going on and up to once a second at rest, with what `Surroundings` (`System/Surroundings.cs`) sees; in the taskbar from `TaskbarSeat` (`Core/KitteHome.cs`).

| State | What is there, in units of 1/96 inch |
|---|---|
| At rest | 84 wide, without a word: the kite, and whether the microphone listens (red: muted). In the taskbar as tall as there is room, at the top a tab. "Only when needed": nothing on the screen, only the icon |
| Muting and unmuting | the capsule says so for 1.5 s (red when muted) and leaves. Speaking is not needed to learn that Kitte is muted |
| Left click on the icon, or the shortcut | the capsule opens as the line to write in, 420×44, with the keyboard. Esc or a click elsewhere closes it |
| Listening, working, waiting, paused | 210×36 (in the taskbar as wide as is free, up to 250): kite on one side, the state word in the middle, and the stop, continue or microphone button on the other. The same words, colours and bars as on the Mac. The light is on the capsule itself, a line on its edge and a glow inwards, and never around it: here it stands on a light taskbar or on a page, and not on the black of a menu bar. It rises 12 units while it fades in |
| Approval, question, message | grows upwards from the capsule, or stands above it, exactly as below the island on the Mac. Its bottom edge does not move |
| Done | stays as long as on the Mac, then it is at rest again |
| Another program fills the whole screen | does not come up by itself; comes when Kitte is spoken to or needs an approval |

`Bubble.LetThrough()` makes the window ignore the mouse at once (`WS_EX_TRANSPARENT`) and returns an `IDisposable` that ends it. `InputController` takes it, through a hook set at the start, around every click, drag and scroll of its own.

Movements: springs like the Mac's, 0.25 to 0.45 s; none when Windows' animations are off (`SystemParameters.ClientAreaAnimation`).

The menu of the Mac app (menu bar) is the right click on the icon, a normal Windows menu: write to Kitte, mute, settings, history, guide, check for updates (only when there is a repository), about, quit. Starting Kitte again while it runs opens Settings.

## Look

Flat and clean. Colours and the glyph come from `UI/Theme.cs`; the same hex values as in the Mac code. Text: `Theme.Font` (Rubik when it is in `Assets/Fonts`, otherwise Segoe UI Variable, which has Hebrew). Icons: `Theme.Icon(name)` maps the Mac symbol names used in the code to Segoe Fluent Icons, falling back to Segoe MDL2 Assets on Windows 10. Blurred glass is not used: cards and messages are solid black or white, as in "black" on the Mac. Direction: `FlowDirection` from the language, on the root of each window; the code that builds a window is run again when the language changes.

The interface is written in C#, not in XAML files: the Mac views are functions of the state, and stay so. A view is a class derived from a WPF element that listens to `PropertyChanged` of the model and updates itself.

## System parts

| Part | Class (file) | How |
|---|---|---|
| Win32 declarations | `Native` (`System/Native.cs`) | one place for every `DllImport` that more than one file needs |
| Screenshots | `ScreenCapturer`, `LiveScreen` | Windows.Graphics.Capture with `SoftwareBitmap.CreateCopyFromSurfaceAsync`; its frames come only when the screen changed. `BitBlt` when capture is not possible. The pointer and the border are left out |
| A covered window ("tell me when…") | `WindowCapture` | Windows.Graphics.Capture of that window, `PrintWindow` as the second way |
| Mouse and keyboard | `InputController` | `SendInput`, every event marked in `dwExtraInfo` (`InputController.Marker`). Text as Unicode events. After its own click the user's pointer goes back |
| The user's own hands | `ActivityMonitor` | low-level mouse and keyboard hooks on a thread of their own; marked events are skipped |
| Shortcuts | `HotKeyCenter` | `RegisterHotKey` |
| Names of controls | `ElementReader` (`System/Elements.cs`; the Mac's `AXElementReader`) | UI Automation with one cached request, off the main thread, 0.6 s at most |
| Windows and the app in front | `WindowLookup`, `FrontApp` | `EnumWindows`, `DwmGetWindowAttribute` |
| Opening and closing apps | `AppLauncher` (`System/AppLauncher.cs`) | the Start menu's list (`shell:AppsFolder`), so Store apps are found too, in Hebrew and in English; closing with `WM_CLOSE`, never by force |
| Selected text, typing check | `SelectedText` (`System/SelectedText.cs`) | UI Automation `TextPattern`; the clipboard only as a second way, and given back |
| Microphone | `Microphone` (`System/Microphone.cs`) | `waveIn`, 16 kHz, one channel |
| Speech | `SpeechEngine` (`System/SpeechEngine.cs`), `VoiceController` (`System/Voice.cs`) | sherpa-onnx on a thread of its own; `VoiceController` has the same surface as on the Mac |
| Speech files | `SpeechModels` (`System/SpeechModels.cs`) | fetched once, fixed version, SHA-256 checked, `%LOCALAPPDATA%\Kite\Speech` |
| Who else uses the microphone | `MicUsage` | the registry's `ConsentStore\microphone` list, as Windows' own privacy page |
| Camera | `CameraLook` | `MediaCapture` |
| Sounds | `SoundFX` | the same tones from `SoundDesign`, played with `PlaySound` from memory |
| Start with Windows | `LoginItem` | `HKCU\…\Run` |
| Updates | `Updater` | public GitHub releases of `KitteRepository`, without an account; the installer's SHA-256 checked first, and its signature when the running copy is signed. Without a repository: nothing |
| The API keys | `CredentialVault` (`System/CredentialVault.cs`), an `IKeyStore` | Windows Credential Manager, for this user on this PC only |
| What is around the capsule | `Surroundings` (`System/Surroundings.cs`) | the main display, its free area, a hidden taskbar (`ABM_GETAUTOHIDEBAREX`), what stands in the taskbar (UI Automation), the field with the keyboard (UI Automation, off the main thread, last known answer), small windows that are always on top (`EnumWindows`), a full screen (`SHQueryUserNotificationState` and the size of the window in front) |
| Icon by the clock | `TrayIcon` | `Shell_NotifyIcon` with a fixed id, added again after `TaskbarCreated`, drawn anew for light, dark and scale |
| Locked screen | `LockState` | `WTSRegisterSessionNotification` |
| Log | `VoiceLog` | `%APPDATA%\Kite\voice.log`, with the same privacy rules |

Every call into another program can hang or fail: it has a time limit, and Kitte goes on without it.
