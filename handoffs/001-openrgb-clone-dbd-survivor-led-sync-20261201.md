# 001 · For the assistant cloning this app with OpenRGB · 2026-12-01

Astra, 2026-12-01: "There's another program that's going to basically clone the one that we just made, but they're
going to use OpenRGB." This card says what is here and safe to copy. Copy from `main` at release **v1.0.1** or later.

## What I did

- **The app:** `server/dbd-survivor-led-sync-server-20261201.cs` (+ `server/dbd-survivor-led-sync-hits-20261201.cs`) is
  one .NET Framework 4 program, built with Windows' own `csc.exe` (`server/build-dbd-survivor-led-sync-20261201.ps1`).
  It serves its page at `http://127.0.0.1:38790/` (this PC only), sits by the clock, and drives the lights.
- **How it sees the game:** screen reading only (Windows' own text recognition plus shapes in `server/data/*.json`),
  never the game's memory, so it is safe with Easy Anti-Cheat. Keep it that way in the clone.
- **The page:** `dbd-survivor-led-sync-20261201.html`: Automatic / On / Off, the effects chart (colour, pattern, Hz,
  length, tick, Test per game moment), the devices list with yellow **+ Add your own device** and **+ Request another
  device**, the unified footer (red line edge to edge, as on the Anthropic IPO page). Opened as a file, it jumps to the
  running program's address.
- **Lights it drives today:** Govee (LAN, Bluetooth, cloud), Corsair (Corsair's iCUE SDK file, which users copy in
  themselves; never ship it), Razer Chroma, Akai APC64. This is the part an OpenRGB clone replaces.
- **Installer:** `installer/` packs `build\app` into one setup exe (`--silent`, `--uninstall`, `--no-autostart`,
  `--snapshot <png>`); the cover picture is made from `docs/images/dbd-survivor-led-sync-cover-20261201.html` by
  `installer/make-dbd-survivor-led-sync-cover-20261201.ps1`. The rainbow bar on the cover stays (Astra: "I liked it").

## Traps

- **Two programs on one set of lights fight.** On Astra's PC, Light Hive's own server (findastra/rgbee, port 38780)
  drives the same lights; don't run this app or a clone at the same time as it.
- `PROGRAM_FOLDER` was once used without being defined and the page's whole devices script died (fixed in #1). If you
  rename things, open the page and check the pills render.
- PowerShell 5.1 `Start-Process -ArgumentList` with an array doesn't quote paths with spaces (`Astra's PetOS`): pass
  one quoted string.
- Use your own name, port and install folder, so both programs can be installed side by side.
- "DBD" and "Dead by Daylight" are Behaviour Interactive's names: free fan project only unless Astra decides otherwise.

## Not done

- No page screenshot in the README (taking one means running the program while Light Hive drives her lights).

Claude Opus 5.5 (`claude-opus-5-5`), 2026-12-01.
