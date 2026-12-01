# DBD Survivor LED Sync

*By Astra.* Your room's lights play Dead by Daylight with you: strobes on skill checks, pitch black in lockers, a
heartbeat for the terror radius, and 130+ more effects for Survivor rounds.

<img src="docs/images/dbd-survivor-led-sync-cover-20261201.png" alt="DBD Survivor LED Sync: syncs your Survivor rounds with the LEDs in your room" width="100%">

> [!WARNING]
> **Photosensitive seizure warning.** Every light in the room can strobe fast, up to 120 flashes a second. If you or
> anyone in the room has photosensitive epilepsy, don't use it.

<p align="center"><b><a href="https://github.com/findastra/dbd-survivor-led-sync/releases/latest/download/dbd-survivor-led-sync-setup-20261201.exe">⬇ Download for Windows</a></b></p>

**Needs:** Windows 10 or 11 (English text recognition, which English Windows already has), Dead by Daylight in English
and 16:9, and lights it can reach: Govee, Razer Chroma, Corsair iCUE or an Akai APC64.

## Install

<img src="docs/images/dbd-survivor-led-sync-installer-20261201.png" alt="The installer: the cover picture, the seizure warning, Start with Windows, Install" width="420">

1. Download the file above and open it. Windows may say **Windows protected your PC**, because the program is new and
   not signed: click **More info**, then **Run anyway** ([Quirk 2](#quirks)).
2. Click **Install**. It installs for you only, in your user folder, with no admin needed.
3. The page opens in your browser. Later, open it from the Start menu, or double-click the icon by the clock.
4. To uninstall: Windows **Settings → Apps → Installed apps → DBD Survivor LED Sync → Uninstall**.

## Your Lights

| Brand | What lights up | Set it up |
| --- | --- | --- |
| Govee | LED strips, light bars and lamps, whole-room or in sections | In the Govee Home app: the light → gear → turn on **LAN Control**; same Wi-Fi as the PC |
| Razer Chroma | Every Chroma keyboard, mouse, mouse pad, headset and mic at once | Razer Synapse with **Chroma Connect** on |
| Corsair iCUE | Every iCUE device | iCUE with its SDK option on, plus Corsair's SDK file ([Quirk 5](#quirks)) |
| Akai APC64 | All 64 pads | Plug it in; close Ableton Live |

The page lists the devices it finds on your PC. Hover a device and press **×** to take it off your list,
**+ Add your own device** for step-by-step setup by brand, and **+ Request another device** to ask for a brand it
can't light yet (send the exact model).

## The Page

| Part | What it does |
| --- | --- |
| **Automatic / On / Off** | Automatic turns the lights on when Dead by Daylight starts and back to normal when it closes. |
| **Watch the game** | Reads the game's picture for its moments: the generator counter, score pop-ups, the action bar, the Endgame bar and the portraits. |
| **Your name in Dead by Daylight** | Optional: tells it which portrait is yours. |
| **The effects** | Every game moment, one row each: its colour (any colour, rainbow or black), pattern (strobe, sparkle, Sable Sparkle, pulse, solid, ramp up, ramp down), speed in Hz and length. |
| **On** | Untick a row and the game never plays it. |
| **Test** | Plays the row exactly as the game does, for the row's own time (5 s for one that lasts as long as the moment, like a locker). Press it again to stop. |

**Types:** a **Moment** plays once; a **Buildup** follows the game's own bar as it fills and hands straight to its
**Completion**; a **Duration** lasts as long as the moment does (a chase, a locker, the hook).

## Quirks

1. **Seizure warning:** it can strobe every light up to 120 times a second. Lower a row's Hz, change its pattern, or
   untick it.
2. **Antivirus and SmartScreen:** the program is new and not code-signed, so Windows asks before running it and some
   antivirus programs guess it's unusual (Malwarebytes once quarantined it as "MachineLearning/Anomalous"). It reads
   the screen and listens to your speakers to see and hear the game; that is what such a guess looks at. If yours
   quarantines it, restore it and allow its folder, `%LOCALAPPDATA%\Programs\DBD Survivor LED Sync`.
3. **It never touches the game:** it only looks at the picture on your screen and listens to what your speakers play,
   like a person watching. It never reads the game's memory or files and never sends input to it.
4. **Govee strips light in sections**, at most 15 per strip: that's the smallest piece Govee's lights take.
5. **Corsair** needs `iCUESDK.x64_2019.dll` from Corsair's
   [iCUE SDK](https://github.com/CorsairOfficial/cue-sdk/releases) copied into the program's folder; it is Corsair's
   file, so it can't come with this download. The page's **+ Add your own device → Corsair** walks you through it.
6. **Razer** lights every Chroma device together; Razer's software doesn't say which devices you have.
7. **Screen reading** is made for an English game at 16:9. Other languages or shapes miss some moments.
8. **Between effects** every light is dim red. When the game closes, Automatic gives your lights back.
9. **Privacy:** everything stays on your PC. The program answers only its own page on this PC, keeps no pictures of
   the game, and its settings live in `%LOCALAPPDATA%\DBD Survivor LED Sync`.

## Developer Notes

1. **What's where:** `server/` holds the program (one C# file plus its skill-check hits file and the screen-reading
   data in `server/data/`); `dbd-survivor-led-sync-20261201.html` is its page; `installer/` builds the one-file
   download; `docs/images/` has the README pictures.
2. **Build:** `powershell -ExecutionPolicy Bypass -File installer\build-dbd-survivor-led-sync-installer-20261201.ps1`
   builds the program into `build\app\` and the download into `build\`. It uses Windows' own .NET Framework compiler,
   plus the .NET Framework 4.8 Developer Pack (or Visual Studio Build Tools) for its reference files. No other
   dependencies.
3. **Run from source:** run `build\app\dbd-survivor-led-sync.exe`. The page is `http://127.0.0.1:38790/`; the program
   listens on 127.0.0.1 only and checks Host and Origin on every request.
4. **The installer** takes `--silent` (install with no window), `--silent --uninstall`, and `--snapshot file.png` (a
   picture of its window for the README).
5. **Releases:** the download goes on the Releases page, never into the repo; `build/` is git-ignored.

## Credits

1. Built with Claude Opus 5.5, 2026-11-29 to 2026-12-01.
2. The seizure warning sign is ISO 7010 W001, the general warning sign.

## License

MIT, see [LICENSE](LICENSE).

Dead by Daylight is a trademark of Behaviour Interactive; Easy Anti-Cheat of Epic Games; Govee, Razer, Chroma,
Corsair, iCUE, Akai, APC64, Ableton and Malwarebytes of their owners. This is an independent fan project, not made,
endorsed or sponsored by any of them; their names appear only to say what it works with.
