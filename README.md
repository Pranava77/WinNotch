# WinNotch

A notch for Windows 11 that shows what is happening now and opens when you point at it.
WinNotch is a working name.

## What it does

| Feature | How it works |
| --- | --- |
| Music | Title, cover, seek bar and controls for whatever Windows sees playing: Spotify, browsers and most media apps |
| Timer | 1 minute to 12 hours. Shows in the pill, or in its own circle beside the music |
| Volume and brightness | Sliders, plus a short popup when you use the keyboard keys |
| File shelf | Drag files on, drag them out later. It stores links to files and never moves the originals |
| Clipboard history | Last 30 text, image and file copies. In memory only; skips items marked private by password managers |
| Staying out of the way | Hides in full-screen apps and shrinks to a thin strip over maximized windows |
| Settings | Notch or floating island, display, hover or click, start with Windows, and a switch for each feature |

Open it by pointing at it, with **Ctrl + Alt + N**, or from the tray icon. Tab, the arrow keys and Escape work after the
shortcut. Right-click the tray icon for Settings and Quit.

`WinNotch.exe --demo` runs it with sample music, so you can look around without a player.

## Build it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). [NSIS 3](https://nsis.sourceforge.io) is needed only for the installer.

```
dotnet test tests/WinNotch.Core.Tests
dotnet publish src/WinNotch -c Release -o dist/app
makensis -DVERSION=1.0.0 installer/WinNotch.nsi
```

For the small installer, publish with `-p:SelfContained=false -o dist/app-small` and add `-DSMALL` to `makensis`.
It needs the .NET 10 Desktop Runtime on the PC.

The app is then `dist/app/WinNotch.exe` and the installer is in `dist`.

## Where things are

- `src/WinNotch.Core`: the rules with no Windows code in them, such as the timer, what to show when, and full-screen detection
- `src/WinNotch/Services`: music, volume, brightness, clipboard, tray and full-screen watching
- `src/WinNotch/Views` and `NotchWindow`: what you see
- `tests`: unit tests for the core

Settings, shelf and error log are in `%LocalAppData%\WinNotch`.

## Known limits

- Windows still shows its own volume and brightness popup. There is no supported way to turn it off.
- External monitors need DDC/CI switched on in the monitor's menu for the brightness slider to appear.
- The installer is not code-signed, so Windows SmartScreen warns the first time.
- x64 only. Windows on ARM should run it through emulation.
