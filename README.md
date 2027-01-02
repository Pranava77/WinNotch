# WinNotch

A notch for Windows 11 that shows what is happening now and opens when you point at it.

Made by

<a href="https://www.webfixus.com"><img src="docs/images/webfixus.png" width="180" alt="Webfixus"></a>

![The open notch at the top of the screen, with a song playing, the fox mascot, brightness, the microphone and stay awake buttons, and the weather](docs/images/music.png)

## Download

**[Download WinNotch for Windows 11](https://github.com/Pranava77/WinNotch/releases/latest/download/WinNotchApp-win-Setup.exe)** (64-bit, about 80 MB)

This link always gets the newest version. Windows may warn about an unknown publisher, because the app is not code-signed
yet: choose **More info**, then **Run anyway**. After that, WinNotch updates itself.

See it in action on the [WinNotch website](https://pranava77.github.io/WinNotch/), or browse [all versions](https://github.com/Pranava77/WinNotch/releases).

## What it looks like

It stays small until you point at it. Here it shows the song playing, with a running timer in its own circle:

![The closed notch showing a song, with a timer ring beside it](docs/images/closed.png)

With lyrics turned on, it shows the current line instead of the title:

![The closed notch showing one line of lyrics](docs/images/lyrics.png)

It can also float as an island, away from the edge of the screen:

![The closed notch as a rounded island just below the top of the screen](docs/images/island.png)

**Volume for each app, and where the sound plays**

![The sound page, with a slider for each app and a choice of speakers or headphones](docs/images/sound.png)

**Favourite apps**

![The favourites page with six apps, a folder and an Add button](docs/images/favourites.png)

**Timer**

![The timer page, with 4:58 left and a ruler that shows the minutes](docs/images/timer.png)

**File shelf**

![The file shelf with five files on it](docs/images/shelf.png)

**Clipboard history**

![The clipboard page with recent copies of text and a picture](docs/images/clipboard.png)

**Mascots**

<img src="docs/images/mascots.png" width="450" alt="The mascot page in settings, with 12 characters to choose from">

These are from WinNotch on Windows, with sample music, sound, weather and files.

## What it does

| Feature | How it works |
| --- | --- |
| Music | Title, cover, seek bar and controls for whatever Windows sees playing: Spotify, browsers and most media apps |
| Timer | Drag the ruler to any length from 1 minute to 12 hours. It slides toward zero and says when the timer ends. Also shows in the pill, or in its own circle beside the music |
| Focus rounds | Four rounds of work with breaks in between: 15/3, 25/5 or 50/10 minutes, then a long break. A break starts by itself; the next round waits until you start it |
| Volume and brightness | Sliders, plus a short popup when you use the keyboard keys |
| Volume for each app | A slider and a mute button for every app that has sound open |
| Speakers and headphones | Click the device you want to hear, and all sound moves to it, calls included |
| Microphone mute | One button, or **Ctrl + Alt + Shift + M**, mutes every microphone in every app. It uses the mute in Windows, so it stays muted if you quit WinNotch |
| Stay awake | Keeps the PC and the screen on until you switch it off or quit. Updates wait while it is on |
| Favourite apps | Up to 24 apps, files and folders, one click away. Pick from everything in your Start menu |
| Weather | Temperature and sky beside the clock, with the chance of rain when you point at it. Off until you turn it on and type a city, because it sends that city to [Open-Meteo](https://open-meteo.com). Your own location is never used |
| Alerts | Charger connected, battery at 20% and 10%, and headphones connecting |
| Notifications | Messages from WhatsApp, Mail, Discord and other apps, with one click to copy a login code, and a page with the latest ones. Off until you turn it on. Kept in memory only. [Set it up](#see-notifications-in-the-notch) |
| Downloads | The size and speed of a browser download, and buttons to open the file or its folder when it is done. Works with Chrome, Edge, Firefox and others that save to your Downloads folder |
| Microphone and camera | An orange dot while an app uses the microphone, green for the camera. The orange dot turns red while you are muted. Open the notch to see which app |
| Lyrics | The current line, in time with the music. Off until you turn it on, because it sends each song's title, artist and length to [lrclib.net](https://lrclib.net) |
| Mascot | A small character in the notch and beside the music. It watches the pointer and reacts when you click it. 12 to choose from, or turn it off |
| File shelf | Drag files on, drag them out later. It stores links to files and never moves the originals |
| Send to your Mac | Drop files on the notch and choose the Mac, or press Send on the shelf. Files from the Mac arrive in Downloads and on the shelf. Needs [Xotch](https://github.com/Pranava77/Xotch) on the Mac and both on the same network |
| Send from your phone | Press **Send from your phone** on the shelf and scan the code with the phone's camera. It opens a page where you pick photos or files; there is nothing to install. They arrive in Downloads and on the shelf. [How it works](#send-from-your-phone) |
| Use your Mac's mouse and keyboard | Push the Mac's pointer past the side of its screen and it appears on the PC, with the keyboard following it. Off until you allow it under Your Mac in Settings. Needs Xotch 0.4 on the Mac. [Set it up](#use-the-pc-with-the-macs-mouse-and-keyboard) |
| Clipboard history | Last 30 text, image and file copies. In memory only; skips items marked private by password managers |
| Shared clipboard | Copy text on the Mac and paste it on the PC, or the other way round. Off until you turn it on under Your Mac in Settings. Skips what password managers mark as private. **Needs a version of Xotch that is not out yet** |
| Staying out of the way | Hides in full-screen apps and shrinks to a thin strip over maximized windows |
| Updates | Checks GitHub every 4 hours, downloads in the background, and installs when you have been away for 10 minutes or press Restart and update. The Updates page shows how far the download is, and the open notch gets an Update button when one is ready. Clipboard history is cleared by the restart |
| Settings | In pages: appearance, mascot, behaviour, alerts, features, your Mac and updates. Notch or floating island, display, hover or click, start with Windows, and a switch for each feature |

Open it by pointing at it, with **Ctrl + Alt + N**, or from the tray icon. Tab, the arrow keys and Escape work after the
shortcut. Right-click the tray icon for Settings and Quit.

`WinNotch.exe --demo` runs it with sample music, so you can look around without a player.

## Connect your Mac

1. On the Mac, open Xotch's settings, choose **Shelf & Clipboard**, and press **Connect a PC**.
2. On the PC, open WinNotch's settings, choose **Your Mac**, and pick the Mac. If it is not listed, type the
   address that Xotch shows.
3. Check that both show the same six digits, and confirm on both.

You do this once. After that they connect by themselves whenever both are awake on the same network. Files go straight
from one computer to the other, encrypted, with no account and no server in between. Guest and office networks often stop
computers from seeing each other, and then this does not work. The details are in
[PROTOCOL.md](src/WinNotch.Core/Drop/PROTOCOL.md).

### Use the PC with the Mac's mouse and keyboard

1. On the PC, open WinNotch's settings, choose **Your Mac**, and turn on **Let this Mac control this PC**.
2. On the Mac, open Xotch's settings, choose **Shelf & Clipboard**, turn on **Control the PC from this Mac**, and say
   on which side of the Mac the PC is. macOS asks to let Xotch use Accessibility.
3. Push the Mac's pointer past that side of the screen.

To go back, push the pointer over the edge it came from, press Option + Command + Esc on the Mac, or use the PC's own
mouse or keyboard. Command works as Ctrl, Option as Alt, and Control as the Windows key. A blue dot in the notch shows
that the Mac is in control. It does not work on the lock screen, when Windows asks for an administrator, or in programs
that run as administrator.

## See notifications in the notch

1. In WinNotch's settings, choose **Alerts** and turn on **Notifications**.
2. Press **Open Windows settings**. At the top of that page, turn on notification access and let apps access your notifications.

Windows still shows its own banner too. To see messages only in the notch, turn on Do not disturb in Windows. Each app
that has sent something gets a switch in WinNotch's settings, so you can silence it there.

## Send from your phone

The phone and the PC have to be on the same Wi-Fi. The first time, Windows may ask whether WinNotch may use the network:
choose **Allow**. The code has a long random key in it that is new every time, and WinNotch listens only until you press
Done or nothing has happened for 5 minutes. The phone can send files but cannot see anything on the PC. The files cross
your own network without encryption, because a phone's browser would show a warning otherwise, so do not use it for
secrets on a network you share with strangers.

## Build it

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet test tests/WinNotch.Core.Tests
dotnet publish src/WinNotch -c Release -o dist/app
dotnet publish tests/WinNotch.Peer -c Release -o dist/peer
pwsh tests/smoke.ps1 -App dist/app/WinNotch.exe -Out dist/smoke -Peer dist/peer/WinNotch.Peer.exe
```

The app is `dist/app/WinNotch.exe`. The last line runs it, moves the mouse, and checks the screen. A copy built this way
does not update itself.

## Release a new version

1. Change `<Version>` in `Directory.Build.props`, for example to `1.6.0`.
2. Merge it to `main`.

GitHub then tests the app on Windows, builds the installer, and publishes it under Releases. Installed copies pick it up
within about 4 hours. A merge that leaves the version alone is tested but not published. The steps are in
`.github/workflows/build.yml` and use [Velopack](https://velopack.io).

The repository has to be public for updates to reach people, because installed copies download them without signing in.

## Where things are

- `src/WinNotch.Core`: the rules with no Windows code in them, such as the timer, what to show when, and full-screen detection
- `src/WinNotch/Services`: music, lyrics, sound, microphone, brightness, weather, clipboard, alerts, updates, tray and full-screen watching
- `src/WinNotch/Views` and `NotchWindow`: what you see
- `docs`: the website. `index.html`, `site.css` and `site.js`, with no build step. Its buttons always get the newest release. The design rules are in `docs/DESIGN.md`
- `src/WinNotch.Core/Drop`: sending files to a Mac and being controlled by it, shared by the app and its tests
- `src/WinNotch.Core/Phone`: the page for the phone and the small server behind it
- `tests`: unit tests for the core, and `smoke.ps1`, which drives the real app. `WinNotch.Peer` stands in for the Mac

Settings, shelf, favourites, the paired Mac and error log are in `%LocalAppData%\WinNotch`.

## Credits

The mascot characters and the way they move come from [page-mascot](https://github.com/nilbuild/page-mascot) by Kamran Ahmed,
under the MIT licence. The licence is in `src/WinNotch/Assets/Mascots/LICENSE` and is installed with the app.

Weather data comes from [Open-Meteo](https://open-meteo.com) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
Its free service is for non-commercial use.

The code for the phone is drawn with [QrCodeGenerator](https://github.com/manuelbl/QrCodeGenerator) by Manuel Bleichenbacher, under the MIT licence.

## Known limits

- Windows still shows its own volume and brightness popup. There is no supported way to turn it off.
- Windows has no documented way to change the output device, so WinNotch uses the same undocumented call as other volume tools. A future Windows update could break that one feature.
- External monitors need DDC/CI switched on in the monitor's menu for the brightness slider to appear.
- The installer is not code-signed, so Windows SmartScreen warns the first time.
- Downloads have no percentage, because only the browser knows how big the file will be.
- x64 only. Windows on ARM should run it through emulation.
