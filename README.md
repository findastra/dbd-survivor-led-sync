# DBD Survivor LED Sync

*By Astra.* Your room's lights play Dead by Daylight with you: strobes on skill checks, pitch black in lockers, a
heartbeat for the terror radius, and 130+ more effects for Survivor rounds.

<img src="docs/images/dbd-survivor-led-sync-cover-20261201.png" alt="DBD Survivor LED Sync: your room's lights play Dead by Daylight with you. Photosensitive seizure warning: every light in the room can strobe fast, up to 120 flashes a second." width="100%">

> [!WARNING]
> **Photosensitive seizure warning.** Every light in the room can strobe fast, up to 120 flashes a second. If you or
> anyone in the room has photosensitive epilepsy, don't use it.

<p align="center"><b><a href="https://github.com/findastra/dbd-survivor-led-sync/releases/latest">⬇ Download for Windows (Releases page)</a></b></p>

**Needs:** Windows 10 or 11 (English text recognition, which English Windows already has), Dead by Daylight in English
and 16:9, and lights it can reach: Govee, Razer Chroma, Corsair iCUE or an Akai APC64.

## Install

<img src="docs/images/dbd-survivor-led-sync-installer-20261201.png" alt="The installer: the cover with the seizure warning, Install DBD Survivor LED Sync, Start with Windows, Open it when it's installed, Cancel and Install" width="480">

1. On the [Releases page](https://github.com/findastra/dbd-survivor-led-sync/releases/latest), download
   `dbd-survivor-led-sync-setup-20261201.exe` and open it. Windows may say **Windows protected your PC**, because the
   program is new and not signed: click **More info**, then **Run anyway** ([Quirk 2](#quirks)).
2. Click **Install**. It installs for you only, in your user folder, with no admin needed.
3. Its page opens in your browser, on this PC only. Later, open it from the Start menu or double-click
   its icon by the clock. Opening the page's `.html` file directly jumps to the program's page while the program runs.
4. To uninstall: Windows **Settings → Apps → Installed apps → DBD Survivor LED Sync → Uninstall**.

## The Page

| Part | What it does |
| --- | --- |
| **Automatic / On / Off** | At the top. Automatic turns the lights on when Dead by Daylight starts and gives them back when it closes. On and Off are by hand. |
| **Watch the game** | Reads the game's picture for its moments: the generator counter, score pop-ups, the action bar, the Endgame bar and the portraits. |
| **Your name in Dead by Daylight** | Optional: tells it which portrait is yours. |
| **The effects** | A chart with one row per game action: Type, Color (any color, rainbow or black), Pattern (strobe, solid, sparkle, Sable Sparkle, pulse, ramp up, ramp down), Pattern frequency in Hz, Length, **On** and **Test**. |
| **Your devices** | Pills for the lights it finds. Hover one and press **×** to take it off your list. |
| **Footer** | By Astra, her photostar, and Find Out More (GitHub). |

In the chart, untick **On** and the game never plays that row; **Test** plays it exactly as the game does (press it
again to stop). A **Moment** plays once; a **Buildup** follows the game's own bar and hands straight to its
**Completion**; a **Duration** lasts as long as the moment does (a chase, a locker, the hook).

## Your Devices

| Brand | What lights up | Set it up |
| --- | --- | --- |
| Govee | LED strips, light bars and lamps, whole-room or in sections | In the Govee Home app: the light → gear → turn on **LAN Control**; same Wi-Fi as the PC |
| Razer Chroma | Every Chroma keyboard, mouse, mouse pad, headset and mic at once | Razer Synapse with **Chroma Connect** on |
| Corsair iCUE | Every iCUE device | iCUE with its SDK option on, plus Corsair's own iCUE SDK file ([Quirk 5](#quirks)) |
| Akai APC64 | All 64 pads | Plug it in; close Ableton Live |

Under the device pills are two yellow pills: **+ Add your own device** walks you through setup for your brand, and
**+ Request another device** asks for a brand it can't light yet (send the exact model).

## Quirks

1. **Seizure warning:** it can strobe every light up to 120 times a second. Lower a row's Hz, change its pattern, or
   untick it.
2. **Antivirus and SmartScreen:** the program is new and not code-signed, so Windows asks before running it and some
   antivirus programs guess it's unusual. It reads the screen and listens to your speakers to see and hear the game;
   that is what such a guess looks at. If yours quarantines it, restore it and allow its folder,
   `%LOCALAPPDATA%\Programs\DBD Survivor LED Sync`.
3. **It never touches the game:** it only looks at the picture on your screen and listens to what your speakers play,
   like a person watching. It never reads the game's memory or files and never sends input to it.
4. **Govee strips light in sections**, at most 15 per strip: that's the smallest piece Govee's lights take.
5. **Corsair** needs `iCUESDK.x64_2019.dll` from Corsair's own
   [iCUE SDK](https://github.com/CorsairOfficial/cue-sdk/releases), copied into the program's folder. It is Corsair's
   file, so it can't come with this download. **+ Add your own device → Corsair** walks you through it.
6. **Razer** lights every Chroma device together; Razer's software doesn't say which devices you have.
7. **Screen reading** is made for an English game at 16:9. Other languages or shapes miss some moments.
8. **Between effects** every light is dim red. When the game closes, Automatic gives your lights back.
9. **Privacy:** everything stays on your PC. The program answers only its own page on this PC, keeps no pictures of
   the game, and its settings live in `%LOCALAPPDATA%\DBD Survivor LED Sync`.

## Developer Notes

1. **What's where:** `server/` holds the program (one C# file plus its skill-check hits file and the screen-reading
   data in `server/data/`); `dbd-survivor-led-sync-20261201.html` is its page; `installer/` builds the one-file
   download; `docs/images/` has the README pictures and the cover's source page.
2. **Build:** `powershell -NoProfile -ExecutionPolicy Bypass -File installer\build-dbd-survivor-led-sync-installer-20261201.ps1`
   builds the program into `build\app\` and the download into `build\`. It uses Windows' own .NET Framework compiler,
   plus the .NET Framework 4.8 Developer Pack (or Visual Studio Build Tools) for its reference files.
3. **Pictures:** `installer\make-dbd-survivor-led-sync-cover-20261201.ps1` remakes the cover from
   `docs\images\dbd-survivor-led-sync-cover-20261201.html` with Edge (rebuild afterwards: the installer carries it).
   The installer picture is the installer's own `--snapshot docs\images\dbd-survivor-led-sync-installer-20261201.png`.
4. **Run from source:** run `build\app\dbd-survivor-led-sync.exe`. The page uses the local port set in
   `server/dbd-survivor-led-sync-server-20261201.cs`; the program
   listens on 127.0.0.1 only and checks Host and Origin on every request.
5. **The installer** takes `--silent` (install with no window), `--silent --no-autostart`, `--silent --uninstall`,
   and `--snapshot file.png` (a picture of its window).
6. **Releases:** the download goes on the Releases page, never into the repo; `build/` is git-ignored.

## Credits

1. Built with Claude Opus 5.5, 2026-11-29 to 2026-12-01.
2. The seizure warning sign is ISO 7010 W001, the general warning sign.

## License

MIT, see [LICENSE](LICENSE).

Dead by Daylight is a trademark of Behaviour Interactive; Govee, Razer, Chroma, Corsair, iCUE, Akai, APC64 and
Ableton of their owners. This is an independent fan project, not made, endorsed or sponsored by any of them;
their names appear only to say what it works with.
