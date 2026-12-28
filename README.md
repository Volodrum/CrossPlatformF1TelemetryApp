# F1 Telemetry (cross-platform)

Desktop telemetry app for **EA SPORTS F1 25**. It has two telemetry modes: **F1 25** (UDP format `2025`) and **F1 26** (the 2026 Season Pack, UDP format `2026`). It records sessions, calculates strategy (tyre wear, fuel, fuel-corrected tyre degradation, pit-stop loss), plans race strategy and ERS use per track, plots lap telemetry, draws circuit maps, and shows click-through HUD overlays over the game.

It is a rewrite of the Electron + React + DuckDB app on **.NET 10 + Avalonia 12**, and runs on Windows, macOS and Linux.

## Stack

| Concern | Choice | Why |
|---|---|---|
| Runtime | .NET 10 (C# 14) | One language from byte parsing to UI; fast, AOT-capable, first-class on Win/macOS/Linux |
| UI | Avalonia 12 + CommunityToolkit.Mvvm | Native cross-platform rendering (Skia), multi-window, transparent/topmost windows for overlays |
| Charts | ScottPlot 5 | Handles 10k+ point traces per series smoothly (Recharts struggled) |
| Track map / radar | Custom Avalonia `Control`s | Full control, zoom/pan, thousands of segments per frame |
| Storage | DuckDB (DuckDB.NET) | Columnar; per-lap aggregates for stint analytics are single queries |
| Global hotkeys | SharpHook (libuiohook) | Works while the game has focus, on all three desktop OSes |
| Controller buttons | SDL3 (ppy.SDL3-CS) | Reads DualSense, DualShock, Xbox and Switch pads directly, in the background, without touching their lights or rumble |
| Tests | xUnit v3 + Microsoft Testing Platform | |

## Architecture

```
            ┌──────────────┐  ┌──────────────┐  ┌──────────────────┐
 sources    │ UDP :20777   │  │ .f1rec replay│  │ Simulator (demo) │
            └──────┬───────┘  └──────┬───────┘  └────────┬─────────┘
                   └────────── IPacketSource ────────────┘
                                   │ raw datagrams (optionally teed to .f1rec)
                          TelemetryPipeline  (dedicated thread)
                                   │
                     PacketParser  │  exact size check per format (2025 / 2026)
                                   ▼
                         SessionEngine  (pure state machine, no I/O)
      lap types · fuel/tyre consumption · sector deltas · radar · strategy
          │ events                                   │ events
          ▼                                          ▼
 RecordingCoordinator ── ITelemetryStore       LiveDataHub (→ UI thread, ≤ 20 Hz)
 (auto-split, formation-lap and                 │
  flashback handling, lap upserts)              ├─ HUD overlays (8 windows)
          │                                     └─ Toolbar status (session, rate)
          ▼
 DuckDbTelemetryStore (single writer queue, batched appender)
          │
 SessionAnalysisService → LapClassifier + StintAnalyzer → LAPS / STINTS (with position history) / lap page
          ├─ CompoundLibraryBuilder → StrategyPlanner → race plans (Strategy)
          ├─ EnergyAnalyzer + ErsModelBuilder → ErsOptimizer → Energy tab, ERS plan overlay
          └─ SetupLibrary → SetupTuner, SetupComparer → Setups (Tune, Library)
```

### Projects

| Project | Responsibility | Depends on |
|---|---|---|
| `F1Telemetry.Protocol` | Zero-dependency UDP parser. `FormatLayout` holds every difference between the 2025 and 2026 formats | – |
| `F1Telemetry.Core` | Domain models, `SessionEngine`, strategy calculators, `LapClassifier`, `StintAnalyzer`, `PaceModel`, `PitStopAnalyzer`, `CompoundLibraryBuilder`, `StrategyPlanner`, `RecordingCoordinator`, energy analysis and ERS plans (`EnergyAnalyzer`, `ErsModelBuilder`, `LapSimulator`, `ErsOptimizer`), the setup library (`SetupLibrary`, `.f1setups` files), overlay layout maths (`CentreSnap`, `ScreenClamp`), track maps (`assets/track_maps/*_coords.json` from the original dashboard, with `.srtt` fallback) | Protocol |
| `F1Telemetry.Simulation` | Spec-exact `PacketWriter` and a physics-lite `SessionSimulator` (speed profile from track curvature, fuel, wear, pit stop, AI cars) | Core |
| `F1Telemetry.Ingest` | Packet sources (UDP, replay, simulator), `.f1rec` capture format, `TelemetryPipeline` | Core, Simulation |
| `F1Telemetry.Storage` | DuckDB schema and migrations, batched writer, analytics queries | Core |
| `F1Telemetry.App` | Avalonia desktop app: dashboard, overlays, hotkeys, settings | all |
| `tools/F1Telemetry.Cli` (`f1tel`) | Capture, replay, simulate, inspect, seed, list and re-import data without the game; check the ERS model | Ingest, Storage |
| `tools/F1Telemetry.Screenshots` | Renders the app's pages and overlays offscreen into `docs/screenshots` | App |
| `tests/F1Telemetry.Tests` | Protocol round-trips for both formats, analytics, end-to-end simulator → DuckDB | all |

### Telemetry modes: F1 25 and F1 26

Pick the mode with the **F1 25 / F1 26** switch in the toolbar. It must match the in-game **Settings → Telemetry → UDP Format** option. The pipeline processes only packets of the selected mode (checked against `m_packetFormat` in every header). If the game sends the other format, those packets are dropped and a banner tells you to switch. The demo simulator produces whichever format is selected. The mode is saved in the settings; for scripting, use `--mode f1-25|f1-26`.

The layout differences between the two formats are handled in `FormatLayout`:

- 24 car slots instead of 22.
- Motion g-forces are quantised `int16 / 1000`, so the slot is 54 bytes instead of 60.
- `engineTemperature` in car telemetry is `u8` instead of `u16`, so the slot is 59 bytes instead of 60.
- Car status gains `ersHarvestLimitPerLap`, so the slot is 59 bytes instead of 55.
- Participants' driver, network and team ids are 16-bit, so each car takes 60 bytes instead of 57.
- The session packet gains active-aero zones, DRS zones and assist flags (753 → 926 bytes).
- New packet 16, **CarTelemetry2**: active aero mode and overtake mode. These are recorded as `active_aero_mode`, `active_aero_available`, `overtake_active` and `overtake_available`.

Both formats also record ICE and MGU-K power (`engine_power_ice`, `engine_power_mguk`, in W) with the battery, and the player's **car setup** (packet 5) in `recording_setups`: the setup in use when a recording starts, then one row per change, such as a new front wing at a stop. Fuel load alone doesn't count as a change. The player's **tyre sets** (packet 12: the 13 dry and 7 wet sets of the weekend, each with its wear and whether it can still be used) go to `recording_tyre_sets` the same way, a snapshot when a recording starts and one per change; the lap deltas alone don't count. Each recording also keeps the game's session length setting (`session_length`: the race distance in a race), and `hub_sessions` holds the sessions saved to the track hub (see *Track hub*).

Packets whose length doesn't match their format are rejected and counted, never misread. The toolbar's status line shows the count.

### Official UDP specification

EA publishes the packet layouts, field meanings and lookup tables on its forum. Check them first whenever a question is about what the game sends:

- [EA SPORTS F1 25 and F1 25: 2026 Season Pack UDP specification](https://forums.ea.com/blog/f1-games-game-info-hub-en/ea-sports%e2%84%a2-f1%c2%ae25-2026-season-pack-udp-specification/12187347): the forum post. Its attachments are the actual spec:
  - *Data Output from F1 25 2026 Season Pack (Season 8).pdf*: the full document, including the appendices (session types, game mode ids, rulesets, team, driver and track ids, button flags).
  - *2026 Season Pack Telemetry Output Structures.txt*: the C structs of every packet in format `2026`, with comments.
  - *F1 25 Telemetry Output Structures.txt* and *Data Output from F1 25 v3.pdf*: the same for format `2025`.
- [Discussion thread](https://forums.ea.com/discussions/f1-25-general-discussion-en/discussion-f1%C2%AE25-2026-season-pack-udp-specification/13424444): questions, answers and bug reports about the spec.

The forum refuses automated fetches (HTTP 403). Open the post in a browser and download the attachments from there.

What real game data showed that the spec doesn't say (checked against a 2026 Season Pack practice capture):

| Field | Spec | What the game sends |
|---|---|---|
| `m_sessionType` | 0 unknown, 1–3 P1–P3, 4 short practice, 5–9 qualifying, 10–14 sprint shootout, 15–17 race, 18 time trial | As documented. |
| `m_sessionLength` | 0 = none, 2 = very short … 7 = full | **0 in practice** (and qualifying). Only a race carries its race length, so the app takes the weekend's race length from the race (see *Track hub*). |
| `m_weekendLinkIdentifier` | Identifier for the weekend, persists across saves | Set in Grand Prix mode. The app stores it as `weekend_id` and uses it to tie practice and qualifying to their race. |
| `m_weekendStructure[12]` | Session types of the weekend | For example `1, 2, 3, 8, 15` (P1, P2, P3, short qualifying, race). |
| Tyre stint `m_endLap` (session history) | Lap the stint ended on | **A lap early in practice**, and a garage refuel on the same set starts a new stint. The app corrects it from the garage visits it sees (`m_driverStatus` = 0, in garage). |
| `m_overtakeActive` (CarTelemetry2) | 0 = not active, 1 = active | **Equal to `m_overtakeAvailable`** in practice, on for most of the lap with nobody ahead, while MGU-K power still tapers with speed as it does without the override. The ERS model trusts the flag only in recordings where it sometimes differs from availability. |
| `m_ersDeployMode` | 0 none, 1 medium, 2 hotlap, 3 boost | As documented. |

## Download

The [Releases](https://github.com/Volodrum/CrossPlatformF1TelemetryApp/releases) page has an installer for each OS, built with [Velopack](https://velopack.io). They are self-contained (no .NET install needed) and **update themselves**: at startup an installed copy looks for a newer release, downloads it in the background and shows **UPDATE x.y.z · RESTART** in the toolbar. Restarting applies it (so does the next start). Settings → *Updates* shows the version, checks on demand and turns the startup check off.

| OS | Installer | Notes |
|---|---|---|
| Windows (x64) | `F1TelemetryApp-win-x64-Installer.exe` | Asks where to install (in English or Ukrainian, after Windows' language) and whether to add a desktop shortcut, then installs per user, with no admin rights and a Start-menu shortcut. Signed when the release was built with signing set up (see [Signing and notarisation](#signing-and-notarisation)); an unsigned one makes SmartScreen warn (*More info → Run anyway*). |
| Linux (x64) | the `.AppImage` | `chmod +x` and run. Needs an X11 session (overlays and global hotkeys don't work under Wayland, see [Overlays](#overlays)) and `libX11`, `libICE`, `libSM`, `fontconfig` and `libicu`. |
| macOS (Apple silicon) | the `osx-arm64` `Setup.pkg` | Signed and notarised when the release was built with the Apple secrets; otherwise right-click → *Open* the first time. Global hotkeys need the Accessibility permission. |

The install wizard (`installer/F1Telemetry.iss`, Inno Setup) only picks the folder and then runs the Velopack setup into it silently, so the app, its shortcuts, its updates and its entry in Settings → Apps are Velopack's. Uninstalling removes the whole install folder, so the wizard only accepts a new or empty folder, and one you can write to without admin rights (not Program Files); a folder picked with *Browse* gets `F1TelemetryApp` added. If the app is already installed, the wizard reinstalls it in the same folder; to move it, uninstall it first.

Windows and Linux also have a plain zip (`F1Telemetry-<version>-<rid>.zip`) to unzip and run; keep the `fonts/`, `track_maps/` and `tracks/` folders next to the program. A copy run from a folder doesn't update itself. Your recordings and settings live in the data folder (below), apart from the program, so installing, updating or uninstalling never touches them.

`.github/workflows/ci.yml` builds and tests every push and pull request on Windows, Linux and macOS. Releases are built by `.github/workflows/release.yml` on all three, each on its own runner, when a version tag is pushed:

```bash
git tag v0.5.0
```

```bash
git push origin v0.5.0
```

The version comes from the tag. Velopack packs each OS in its own channel, named after the runtime id (`win-x64`, `linux-x64`, `osx-arm64`), so the three sets of files can share one release; an installed copy follows its own channel.

**Delta updates.** Before packing, a tagged build downloads the previous release's package for its channel (`vpk download github`), so `vpk pack` also makes a `-delta.nupkg` of only what changed and lists it in `releases.<channel>.json`. A copy one version behind downloads just that; one further behind, or a first release, gets the full package.

The AppImage is one compressed file to Velopack, so it is packed from separate files instead of the single-file program: with one big program inside, a small change moved most of the compressed data and the delta was 65 MB; now it is about 1 MB. The Linux zip still has the single-file program. Before a release is published, the workflow starts the AppImage on a virtual screen, records the demo for a few seconds and stops the release if that fails.

### Signing and notarisation

The release workflow signs when the repository has the secrets for it (Settings → Secrets and variables → Actions), and builds unsigned packages otherwise.

| OS | What is signed | Secrets (and variables) |
|---|---|---|
| Windows | the program (also in the zip), Velopack's setup and updater (`vpk pack --signParams`), and the install wizard | **Azure Artifact Signing** (formerly Trusted Signing): secrets `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET` of an app registration with the *Artifact Signing Certificate Profile Signer* role, and variables `AZURE_SIGNING_ENDPOINT` (e.g. `https://weu.codesigning.azure.net`), `AZURE_SIGNING_ACCOUNT`, `AZURE_SIGNING_PROFILE`. Or a **.pfx** certificate: secrets `WINDOWS_CERTIFICATE` (the file, base64) and `WINDOWS_CERTIFICATE_PASSWORD` (no spaces). Certificates issued since 2023 live on hardware, so for a new one Artifact Signing is the way to sign in CI. |
| macOS | the app (hardened runtime, `installer/F1Telemetry.entitlements`) and the `.pkg`, then notarised and stapled by `vpk pack` | `MACOS_CERTIFICATE`: a `.p12` with both the *Developer ID Application* and *Developer ID Installer* identities, base64; `MACOS_CERTIFICATE_PASSWORD`; `APPLE_ID`, `APPLE_TEAM_ID` and `APPLE_APP_PASSWORD` (an app-specific password) for `notarytool`. |

The entitlements allow the JIT and loading the native libraries the single-file app extracts (Skia, DuckDB, SDL, libuiohook), which aren't signed with the app's identity. Linux AppImages aren't signed.

## Turning on telemetry in the game

The game only sends telemetry when you switch it on. In F1 25 (or with the 2026 Season Pack), go to **Game Options → Settings → Telemetry Settings** and set:

| Setting | Value | Notes |
|---|---|---|
| **UDP Telemetry** | On | Without this the game sends nothing. |
| **UDP Broadcast Mode** | Off | Turn it on only if you want every device on your network to receive the data. The app listens on all interfaces, so it works either way. |
| **UDP IP Address** | `127.0.0.1` if the app runs on the same PC as the game; otherwise the local IP of the PC/Mac running the app (e.g. `192.168.1.20`) | On PlayStation and Xbox it is always the computer's IP. To find it, run `ipconfig` on Windows, `ipconfig getifaddr en0` on macOS or `ip addr` on Linux. |
| **UDP Port** | `20777` | Must match **UDP port** in the app's Settings (gear button in the toolbar, *TELEMETRY & STRATEGY*). A change there applies as soon as you press **SAVE**, also while recording. |
| **UDP Send Rate** | 60 Hz | Lower rates work, but the input trace, radar and lap charts get coarser. |
| **UDP Format** | `2025` for F1 25, `2026` for the 2026 Season Pack | Must match the **F1 25 / F1 26** switch in the app's toolbar, see [Telemetry modes](#telemetry-modes-f1-25-and-f1-26). |
| **Your Telemetry** | Restricted or Public | Your own car is always sent in full. *Public* only lets other players' apps in an online lobby see your fuel, ERS and damage. |

Then, in the app, pick **Game (UDP)** in the Source dropdown (or switch on *Listen for the game on startup* in Settings) and drive onto the track. The toolbar shows the session and a green LIVE badge as soon as packets arrive.

If nothing shows up:

- **Firewall.** Allow the app through it when it first asks (on Windows, tick *Private networks*). Otherwise, allow incoming UDP on port 20777 yourself (on Linux, for example, `sudo ufw allow 20777/udp`).
- **Wrong format.** A banner in the app means the game is sending the other format: change the toolbar switch or the game's **UDP Format**.
- **Port already in use.** Only one program can listen on a port. Close other telemetry tools (SimHub, other dashboards) or have them forward the data to a different port, and set that port in both the game and the app. If the port is taken, **SAVE** in Settings says so; press it again once the other program is closed.
- **Console on Wi-Fi.** The console and the computer must be on the same network. Some routers block traffic between wired and wireless devices or between guest networks.

## Running

Requires the .NET 10 SDK.

```bash
dotnet run --project src/F1Telemetry.App
```

- **With the game:** turn on UDP telemetry in the game first, see [Turning on telemetry in the game](#turning-on-telemetry-in-the-game).
- **Without the game:** pick *Demo (simulator)* in the Source dropdown, or run:

```bash
dotnet run --project src/F1Telemetry.App -- --mode f1-26 --source demo --record
```

Other switches: `--mode f1-25|f1-26`, `--source udp|demo|replay=<file>`, `--record`, `--tab live|laps|lapdetail|stints|energy|setups|overlays|settings` (`settings` opens the settings page), `--select-latest`, `--lap <n>`, `--preview-overlays` (opens the Overlays page with the preview on), and `--exit-after <s>` for smoke tests.

Start and stop a recording with the button in the toolbar or <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>S</kbd>; Settings → **CONTROLS** rebinds every hotkey and can add a controller or wheel button. Delete a recording with the bin button above the recordings list.

Data is stored in `%LOCALAPPDATA%\F1Telemetry` on Windows, `~/Library/Application Support/F1Telemetry` on macOS and `~/.local/share/F1Telemetry` on Linux. Override it with `F1TELEMETRY_DATA_DIR`.

### Developer CLI

```bash
dotnet run --project tools/F1Telemetry.Cli -- simulate --format 2026 --laps 5 --pit 2 --track Silverstone --speed 4   # stream to the app over UDP
dotnet run --project tools/F1Telemetry.Cli -- record --out race.f1rec                                             # capture the real game
dotnet run --project tools/F1Telemetry.Cli -- replay race.f1rec --speed 2                                         # replay it to the app
dotnet run --project tools/F1Telemetry.Cli -- inspect race.f1rec                                                  # packet/format breakdown
dotnet run --project tools/F1Telemetry.Cli -- seed --db test.duckdb --laps 8 --track Spa                          # offline database seeding
dotnet run --project tools/F1Telemetry.Cli -- seed --db test.duckdb --laps 20 --pits 7,14 --track Spa             # a two-stop race (Medium → Hard → Medium)
dotnet run --project tools/F1Telemetry.Cli -- list --db test.duckdb                                               # recordings with laps and setups
dotnet run --project tools/F1Telemetry.Cli -- ers-check --db test.duckdb --recordings 1,2 [--train 2]             # replay laps through the ERS model
```

`reimport` rebuilds recordings from the app's raw captures (`captures/recording-<id>-….f1rec` in the data folder), so data that a newer version records, such as setups and ERS power, can be added to older sessions. The app only writes those captures while **Also save raw packets (.f1rec) while recording** is on (Settings → *TELEMETRY & STRATEGY*, off by default), so a recording made with it off can't be rebuilt. Deleting a recording in the app deletes its captures too. With `--replace` it deletes the original recording once the new one is in, and keeps its date and description. Close the app first: it locks the database.

```bash
dotnet run --project tools/F1Telemetry.Cli -- reimport --db telemetry.duckdb captures/recording-18-20261006-164715.f1rec --replace
```

### Tests

```bash
dotnet test
```

### Screenshots (offscreen)

`tools/F1Telemetry.Screenshots` renders the real main window tabs and HUD overlays with Avalonia.Headless and Skia. It seeds a simulated race into a temporary database and saves PNGs; no windows appear.

```bash
dotnet run --project tools/F1Telemetry.Screenshots -- docs/screenshots
```

`--overlays` renders only the HUD boards. The rest can run in parts, each into its own folder and all at the same time: `--session-looks`, `--session-acts`, `--session-links`, `--session-list` (`--session` runs all four; `--lap` and `--lap-picks` run only the lap page; `--alone` holds the times to what they are with nothing else running), `--hub-looks`, `--hub-figures`, `--hub-ers`, `--hub-live`, `--hub-tracks`, `--hub-speed` and `--hub-tune` (`--hub` runs all of the hub's one after another). Each prints `ok` or `FAILED` for what it checks on the way. `--frames` renders one loop of the data guide's animations as a PNG sequence; ffmpeg turns it into the README's GIF:

```bash
dotnet run --project tools/F1Telemetry.Screenshots -- frames --frames
```

```bash
ffmpeg -framerate 12 -i frames/frame-%03d.png -vf palettegen frames/palette.png
```

```bash
ffmpeg -framerate 12 -i frames/frame-%03d.png -i frames/palette.png -lavfi paletteuse=dither=none -loop 0 docs/screenshots/23-guide-animations.gif
```

`--plans` takes no pictures. It copies a real database (close the app first: it locks the file) and compares, track by track, the hub's ERS plan with the overlay's first plan from the same battery, zone by zone, then opens every session in the list and compares its laps with what the list and the hub say:

```bash
dotnet run --project tools/F1Telemetry.Screenshots -- plans --plans telemetry.duckdb
```

### Languages

The app is in English and Ukrainian: **Settings → Language** (applied when the app next starts; with no choice saved it follows the system language).

- **Keys.** Translations are keyed by the English text itself, in `src/F1Telemetry.Core/Localization/uk*.json`. The files are merged and embedded in Core.
- **Holes.** A key can have holes, which match texts built from it: `"{0} laps": "{0} {0|коло|кола|кіл}"`. Each hole's content is translated too. `{0|one|few|many}` picks the Ukrainian plural form for the number in hole 0.
- **Fallbacks.** A label in capitals finds its key in any case. A label joined with ` · ` is translated part by part.
- **No code changes for most texts.** `UiTranslation` swaps every `TextBlock` and `Run` text for its translation as it is shown, and bindings stay live. Text drawn in code (charts, the damage page) calls `Loc.T`.
- **Names stay as the game shows them.** Compounds (Soft, Medium, Hard) and deploy modes (None, Medium, Hotlap, Overtake) stay in English, as do DRS, ERS, SC and VSC. A word like "Medium" means both a compound and a mode, so translating it would be ambiguous.
- **Fonts.** Oswald, Manrope and JetBrains Mono have the Ukrainian letters. IBM Plex Sans steps in for the few signs they lack (▲).
- **Capitals.** `Caps.On` shows a text in capitals after it is translated, so the keys keep their ordinary case.

To find texts still missing a translation, render the pages in Ukrainian. The tool lists every shown text with no translation in `loc-missing.txt`:

```bash
dotnet run --project tools/F1Telemetry.Screenshots -- shots-uk --lang uk
```

### Packaging

Windows single-file exe (no .NET install needed). Output goes to `publish/win-x64/`: `F1Telemetry.exe` plus the `fonts/`, `track_maps/` and `tracks/` folders, which must stay next to it.

```bash
dotnet publish src/F1Telemetry.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish/win-x64
```

Other platforms:

```bash
dotnet publish src/F1Telemetry.App -c Release -r osx-arm64 --self-contained
dotnet publish src/F1Telemetry.App -c Release -r linux-x64 --self-contained
```

## Design system

The app's pages share the look of the GSL F1 26 website and the Race Telemetry app (leaning capitals, cut corners, thin lines) in this app's own black, white and red, so the three read as one series. The overlays over the game use the same tokens, fonts and red plate, kept dark and high in contrast to stay readable at a glance and when seen at an angle.

- **Tokens:** `src/F1Telemetry.App/Theme/Tokens.axaml` holds colours, fonts and radii for pages, charts and overlays alike (every corner is square; only toggles, badges and the ⓘ are round). The greys are neutral, as in the rest of the series. `ViewModels/Palette.cs` mirrors them for code. On the panel background, live values reach 16.9:1 contrast, secondary text 11.2:1, labels 6.6:1 and every status colour at least 6:1.
- **Type:** Oswald capitals for titles and buttons, JetBrains Mono for every number and, in capitals, for labels, tabs and the menu, Manrope for sentences and the names of settings, on the pages and the overlays. All are embedded (`Assets/Fonts`, SIL OFL). The overlays' numbers are medium weight, not bold, and times and gaps go to the thousandth.
- **Status is rarely colour alone:** purple = session best, green = faster, amber = slower, red = warning. Deltas carry a sign or ▲/▼ and compounds a letter (`CompoundBadge`). On the overlays the colour is in the text, not in a block behind it; only sector bars and the lap timing overlay's sector times tell a best from a slower one by colour alone. The shared `Chip` model and template (`App.axaml`) render the same way on overlays, the laps table and lap detail.
- **Navigation:** a rail on the left, top to bottom in the order you use it. At the top, the **GAME** the app is set up for (see *Games* below). Then review: **SESSION** (one recording). Prepare: **HUB** (a list of your tracks on the left, each opening its pages: **SESSIONS** saved and not, the hub's **STRATEGY** with its fuel, its **ENERGY** plan with the car model, and the **DATA GUIDE**; under the list the red **SETUPS** card, which belongs to no track, with **TUNE** and the **LIBRARY**) and **OVERLAYS** (the HUD over the game). **SETTINGS** (**CONTROLS**, **TELEMETRY & STRATEGY**, **DATA** and **UPDATES**) sits at the foot of the rail. Only SESSION follows the recordings sidebar, and only SESSION shows it: the current game's sessions under their tracks (`MONZA · F1 26`), the track driven last first and with its shape before the name, each session with what the hub has of it, a race's or a qualifying's position (the one FINISHED shows), a thin strip of its tyres (as long as the laps run on each; the tooltip names them), its laps and best lap. A click on a track folds it; to begin with only the newest is open; a session whose recording was deleted after it was saved stays listed as **HUB ONLY**, with its laps, stints, pit stops and the position at the end of each lap (no lap to open and no battery trace); what is saved, relabelled or deleted in the HUB shows there at once, without closing an open lap. Over its tabs stands the session's track, type and laps with a strip under it: what the hub has of the session (**RECORDING**, **NOT SAVED**, **CHANGED** or **SAVED**), a button to its track in the hub (on the track page last open there), and **SAVE TO THE HUB…** (or **UPDATE IN THE HUB…**), which opens the hub's save preview with only this session ticked. **MEASURED HERE** names the data guide's runs the session completed or moved forward (the track's guides with it against those without it; two by name, all in the tooltip), worked out once it is recorded. Under it, over the tabs, four figures: the best lap, the clean pace, and a race's finishing position and pit stops with the time they cost, or any other session's longest run and its tyre wear. A click opens the tab a figure is from. In a small window MEASURED HERE is only a number, with the names in its tooltip. An open lap takes the room of all of it. SESSION has three tabs, all on what happened in it: **LAPS** (the laps by stint, each stint under a heading that stays while you scroll, with a bar for how far a lap is off the best; click a lap to open its telemetry in place, or pick up to four with **+** and open them together; ← or Esc goes back to the same picks, and the sidebar makes room for the traces meanwhile), **STINTS** (its stints, pit stops and fuel beside your other sessions at the track) and **ENERGY** (what its battery did). Everything to plan with is in the HUB: the race plans, the ERS plan, the car model and the data guide. Starting a recording never changes the page.
- **Games:** everything that differs between games hangs off one entry in `GameCatalog` (`Core/Games`): its name, its telemetry modes (for F1 the toolbar's F1 25 / F1 26 switch) and the features its telemetry carries (`GameFeatures`: tyre compounds, ERS, setups, a timing feed, damage, a forecast). Pages and tabs built on a feature show only for games that have it, and the recordings sidebar lists the current game's recordings. F1 25 is supported; Le Mans Ultimate and Assetto Corsa Competizione are listed in the rail's game picker as planned. Adding one means its catalog entry, a packet source and an engine for its telemetry (`TelemetryRuntime.Game` is where they plug in), not changes to each page.
- **Pages:** every page opens with the same header: the title in leaning capitals over faint diagonal lines, and the page's own switches on the right. Above the title, a leaning red plate says what the page is about (the session's type, with its laps beside it, or the hub's game). Explanations sit behind an ⓘ next to the title, or at the end of the hub's tabs (tooltip) instead of taking page space. Each page leads with its answer: the race plan picked is the one open row of the ranked list, with its race time large and its start fuel beside it, the ENERGY page is one large map whose details open where you point, and a stint with too few clean laps says so instead of showing an empty chart. Section titles are capitals too (Oswald); names of settings and sentences keep their ordinary case (Manrope). What is only sometimes wanted (the plans past the third, where the fuel numbers come from, what is already measured) is a line that opens on a click. Toolbars sit at the list they act on (under the hub's sessions, above the setup library), and a panel with nothing to show says what goes there (no recordings yet, no setup picked). In the toolbar, solid red means a recording is running: idle, START RECORDING is a quiet button with a red dot, and only STOP RECORDING is filled red. The lap page gives each picked lap a letter and a colour (**A** to **D**), the same on its card, its box, its lines and its values.
- **Controls:** `Theme/Controls.axaml` defines the primary and secondary buttons, the navigation rail, the segmented mode toggle, section, segment and underlined tabs, card lists and text roles (`label`, `h1`, `row`, `data-xl`…`data-s`). The primary button is red with a cut corner and turns white under the pointer; on a red card it is white to begin with (`ActionButton`); the others are outlines. In a small window layouts change by themselves: `Narrow` puts columns under each other below a width and shortens what is tall below a height. What is selected is white with a red bar, since small red text on the panel has only about 4:1 contrast. Lines are 1 px and targets 44 px or larger; only the lap page, which needs the height for its traces, and the lap table, for its rows, use 36 px controls.
- **ERS deploy modes:** one blue ramp, lighter for more power (None `#3A3A42`, Medium `#1F5FD0`, Hotlap `#3DA5F5`, Overtake `#EAF7FF`; None is `#5C5C66` where it is a line), always with the mode letter N/M/H/O. It is kept apart from the status colours, so a mode never reads as good or bad.
- **Charts and map:** panel background, the title in Oswald capitals with the legend beside it, JetBrains Mono ticks, hairline axes and 2 px traces. Stints lean like the page titles, tinted in their compound's colour, in the ranked plans and under the predicted lap times alike; so do the rank and PIT plates, the progress bars and the tiles in the data guide's pictures (`SlantBorder`). The lap page stacks its charts instead (`TelemetryPlot.Compact`), as one table: rows of 84 px on one x axis, on the left the name over its unit and the scale's three round numbers, each in a tag that points at its own grid line, on the right a cell per lap with its colour, its number and its value at the cursor, where a dot marks it on its line. A line is drawn from only the points that move it by more than 0.3 px (`LineThinner`), so zooming stays smooth. The map draws the tarmac at its true width (at least 6 px) between 1 px track limits, with each picked lap in its colour, or lap A as a 2.5 px green/amber/red input ribbon, and a small car marker. Zoom (up to 60×) moves the points apart but keeps every line's on-screen width, so the lines of different laps separate instead of growing fatter.

| Laps | Lap detail | Stints |
|---|---|---|
| ![Laps](docs/screenshots/02-laps.png) | ![Lap detail](docs/screenshots/03-lap-detail.png) | ![Stints](docs/screenshots/11-stints-two-stops.png) |
![HUD overlays](docs/screenshots/07-overlays.png)

![Timing tower, sector box and damage page](docs/screenshots/08-hud-overlays.png)

## Strategy analytics

SESSION's **STINTS** tab puts a session's stints beside your other sessions at its track: for each its clean pace, what each lap on the tyre adds, the wear of the worst tyre and the tyre's life, with the others' figure and the difference under it (amber worse, green better), then the time each stop lost, the fuel a lap and the position chart. Both sides are the hub's own figures for the session's race length, and the others' clean pace is what their tyre model says for this stint's laps, with the same tyre ages and fuel; weather and track conditions aren't corrected for. What the others never measured is a dash, never a default. **THE TRACK'S PLANS** opens the race plans made from all of it, on the hub's **STRATEGY** page.

**Fuel-corrected tyre degradation.** Over a stint two things change the lap time: the tyres wear (slower) and the fuel burns off (faster). Raw lap times show only the net of the two, so they understate tyre wear. Each stint is fitted as *lap time = base + degradation × tyre age + fuel effect × fuel kg*, and SESSION's STINTS tab shows the degradation with the fuel taken out. The fit leaves out a race's standing-start lap 1 and laps that aren't pace. Those are judged against the stint's own trend, a Theil–Sen line through lap time against tyre age that a few bad laps can't tilt, so a lap late in a stint isn't taken for a slow one: more than 1.5 s above it is traffic, a lock-up or a spin, more than 1.0 s below it a cut corner, a tow or a lap stitched by a flashback. The band widens with the stint's own scatter, and laps on a set past the cliff wear may run up to 4 s above it. Stints of 3 laps or fewer keep the old rule: 3 s over their median.

**Bad data.** Every figure is built so one bad reading can't move it. Wear and fuel per lap are each stint's median over its laps (live too), not the mean, so a lap with a flashback, a refuel artefact or a trip through the gravel drops out. A measured fuel effect is used only when the laps pin it down to within 0.008 s/kg (its standard error, from the scatter left over and how far apart the fuel loads were); otherwise the 0.03 s/kg default is used and the guide says so. A compound's degradation above 1 s/lap is treated as noise and replaced by the others' mean, and a cliff slope is never taken above 2 s per lap past the cliff.

Within one stint the two effects can't be told apart, because fuel falls in step with tyre age. When a compound is run in two stints (Medium → Hard → Medium, say), the same tyre age comes round again with less fuel, and the fuel effect is **measured** from the race. Otherwise the app uses **0.03 s/kg**, the usual F1 figure (`StrategyOptions.FuelEffectSecondsPerKg`). The STINTS tab says which one it used (the tooltip of SLOWER EACH LAP).

**Pit-stop loss.** Each stop costs its in-lap plus out-lap minus what those two laps would have been as clean laps: the in-lap on the old tyres, the out-lap on the new ones, predicted from each stint's fit (or the median of the clean laps either side when a stint is too short to fit). The game's pit-lane timer (time in the lane, time stationary) is recorded per stop since v0.2.0. A stop made under a safety car or a virtual safety car is measured against the laps run behind it instead (see the race plans' pit-stop loss below), and a set fitted while the race is stopped by a red flag is no stop at all.

The fits need a few clean laps per stint: with only two or three, wear rates are noisy.

**Race plans (strategy optimiser).** On the hub's **STRATEGY** page, every session at the track in the same game format, practice included, builds a **compound library** (`CompoundLibraryBuilder`):

- each clean lap is fuel-corrected with one fuel effect for the whole library (the median of the sessions that measured it, else 0.03 s/kg) and fitted as *lap = compound pace + session offset + degradation × tyre age*;
- the **degradation** is the slope within each stint, pooled over the compound's stints, so a session that was quicker overall doesn't tilt it (never below 0; a compound with no stint long enough borrows the others' mean and says so);
- the **session offsets** take out what differs between sessions (track temperature, rubber, the day), so a soft run in practice and a medium run in the race still compare, in the conditions of the session with the most laps. That needs the sessions to be linked by a compound they share; a compound that isn't is taken as recorded and flagged;
- **tyre life** is the laps until the most worn tyre reaches the wear limit (Settings), from its recorded wear per lap;
- the **pit-stop loss** is the median of the recorded races' stops at the track (22 s until there is one), and the fuel burn the median of the stints'. Stops made under a safety car or a virtual safety car are kept apart: each lap of the stop run behind one is measured against the laps run behind it without stopping (in the same safety-car period when there are any), so the stop doesn't look a minute long against racing laps. Their medians are what a stop under each costs at the track;
- the **tyre cliff**: laps run with the most worn tyre past 60 % wear (`StrategyOptions.TyreCliffWearPercent`) lose time faster than the straight line. They stay out of the degradation fit, and what they lose beyond it, per lap past the cliff, is the compound's cliff slope (least squares, at least 3 such laps). A compound never run that far gets 0.2 s per lap past it, so the fifth lap past the cliff is 1 s slower than the straight line. **CLIFF** shows the tyre age where it starts and the slope, grey while assumed.

`StrategyPlanner` then builds every 1-, 2- and 3-stop plan for the race distance (the longest race recorded there, editable) that runs two different dry compounds and keeps each set within its life and at least 3 laps long. A lap's time is the compound's pace plus the straight-line degradation plus the cliff past it, so a stint that would run far past the cliff is cut short or split. A plan never runs more sets of a compound than the race has:

- **SETS FROM GAME · Qualifying 1 · 26 Dec** (while a weekend is under way at the track): the sets the game sent (packet 12) that can still be used, new and used, from the session named (`LoadWeekendSetsAsync`). That is the newest practice or qualifying that has them: what was left at its end. In a race being recorded they are the sets as it started (the last snapshot before any set wore further, so a set changed on the grid counts). Once the weekend's race is recorded, or the recording is deleted, the new sets typed in are back. A plan takes a compound's freshest sets first.
- Otherwise the new sets typed in next to the race distance, the F1 weekend allocation (8 soft, 3 medium, 2 hard) until you lower it to what is left after practice and qualifying (saved in the settings).

A **used set** runs like a new one as many laps old as its wear is worth (its wear over the compound's wear per lap), with that much less life; the plan bar marks it **U**. **START ON** picks the first stint's set: the plan's choice of a new set, the set fitted in the game (chosen in a race being recorded), any used set the game listed, or a used soft, medium or hard with the wear typed in, such as the set you qualified on.

For each mix of sets, dynamic programming over the laps picks the stint lengths with the lowest race time. The list ranks them by predicted race time, with the gap to the best, and the fastest plan of each stop count always shows. For each stop it gives:

- the **pit window**: the in-laps that cost at most 1 s more than the planned one, the other stops staying put;
- the **undercut**: what pitting one lap before a car on the same plan gains, its lap on the old set against your second lap on the new one. Negative means staying out (the overcut) gains. The out-lap's cold tyres are inside the pit-stop loss, so this is the tyre delta alone;
- the **safety-car windows** (**SC**, **VSC**): the laps up to the in-lap on which pitting under a safety car beats staying out and pitting as planned. A stop under a safety car costs what the stops recorded under one at the track cost; until there is one, 65 % of the loss, and under a virtual safety car 83 % (`PlannerOptions`), the figures measured over real F1 races (about 14.2 s and 18.1 s against 21.9 s under green). The page's ⓘ says which figure each comes from. An early stop runs the old set fewer laps and the stints after it longer, re-planned for the laps left within their sets' life; the window ends where that costs more than the stop saves. The laps behind the safety car count at racing pace on both sides.

The three best plans are listed, **SHOW n MORE** lists the rest. One plan is always picked, the best to begin with: a click on another opens it instead, with its stops. Changing the race goes back to the best one; the race stays as you set it up while you look at a session and come back. A chart under the list plots the predicted lap times of the three best plans, and of the picked one when it is further down, with their stints and stops on a timeline: the picked plan is a solid line, the others are dashed and faded. A stint's cost depends on its set and its length, not on the lap it starts on, so the order of the stints doesn't change the time: plans are shown softest first, after the start set when there is one. Wet compounds stay in the library but out of the dry plans.

![Race plans with the sets the game sent](docs/screenshots/27c-hub-strategy-game-sets.png)

**Data guide: what to drive to make the plans better.** The plans are only as good as what was recorded at the track, and most of it is measured best in practice. The hub's **DATA GUIDE** page lists every figure the race plans rest on (`DataGuideBuilder`; the ERS plan's are under *Energy data guide*), most important first, as **MEASURED**, **THIN** (recorded, but more steadies it) or **TO DO** (a default is used, or the compound is left out), with what is recorded now, the run that measures it and what the plans do without it:

- a **long run on each dry compound**: 3+ clean laps to be planned with at all, a run of 6+ in a row to show its degradation;
- **two compounds in one session**, so the day's conditions come out of the gap between them;
- the **fuel effect**: the same compound in two stints at different fuel loads in one session, else 0.03 s/kg is assumed;
- the **tyre cliff**: 3+ clean laps with a set past 60 % wear, else 0.2 s per lap past it is assumed;
- the **pit-stop loss**: a race with a green stop, else 22 s;
- a stop under a **safety car** (optional: it can't be set up, and isn't counted).

The page shows rather than tells. Each item is a card with a little animation of the run that measures it (`GuideIllustration`): a car lapping a little circuit while six equal lap tiles light up (a long run at one pace), a soft stint and a medium stint in one dashed session frame, the same tyre twice with a fuel tank draining from full and then from low, a wear bar crossing the dashed 60 % line as the lap-time line above bends up, a stop against a car that stays out with the time lost shown as a red gap, and the same stop under a safety car, rejoining ahead. How the page is laid out is under *Track hub*.

![Data guide animations](docs/screenshots/23-guide-animations.gif)

**Speed.** A finished recording never changes, so its laps and analysis are read once and kept (`SessionAnalysisService`); a live one is read afresh. The library reads every recording at the track, so after the first build it takes about 1–2 ms instead of 55–105 ms for six races, and opening a track builds its plans once, not once per input it fills in.

## Energy analysis

Two pages use the battery's data. SESSION's **ENERGY** tab says what the battery did in one session; the hub's **ENERGY** page says how to use it at the track: the **ERS plan** and the **car model** behind it. Both rest on **typical laps**: every timed lap except pit, safety car, virtual safety car and red-flag laps, and laps more than 3 % off their session's median (`SessionLaps`).

### SESSION's ENERGY tab

It covers the whole session, not one lap. An **MJ / % BATTERY** switch at the start of the figures shows every energy on it in megajoules or in percent of the 4 MJ battery (remembered).

- the **session's figures** in one row over the map: battery at the line at the start and end of the lap, and energy harvested and deployed per lap;
- the **hub's map with the lap as you drove it**, as wide as the page, with the distance per lap in each deploy mode in its corner: the typical laps averaged (the deploy mode most of them ran, the average battery every 25 m) and cut where the mode changes. The lines are wider for more power, and a tag stands where each stretch that deploys starts, with the mode's letter and the battery there ("H 45%"). Point at a stretch, or at a way that recharges (120 m of None or more that give 1 % back), for the battery at both ends, where it starts and where it ends. A mode run for less than 75 m belongs to the stretch before it. A session without a whole lap is drawn on the track's centre line;
- the **battery trace** along the lap: the average of the typical laps, with your deploy modes as a strip under it and a marker where the harvest limit was reached on average;
- a **lap table** as a breakdown (laps left out of the analysis are faded; its headings stay at the top while the laps scroll by): battery at the start and end of the lap, energy harvested and deployed, where the harvest limit was reached (2026 format), and waste flags. **FLAT** is time at full throttle with an empty battery, so no electric power. **FULL** is time braking with a full battery, so the energy is lost. **CAP** is time braking after the lap's harvest limit, so nothing more could be stored. **FADE** is time deploying above the speed where the mode's MGU-K output drops.

![Energy tab](docs/screenshots/13-energy.png)

The game resets its per-lap harvest and deploy counters at the line, but not always on the same packet as the lap number. `EnergyAnalyzer` takes each lap's totals from after the last reset, so a lap never inherits the previous lap's figures. The lap page's ENERGY charts add the battery difference to lap A, the deploy mode and ICE / MGU-K power.

### The hub's ENERGY page

- the **ERS plan**: which deploy mode to run in each flat-out zone, as **Race** or **Qualifying**. A race plan is built on the typical lap of the ticked sessions (their laps averaged segment by segment, `LapProfile.Average`) and deploys exactly what it harvests, so it ends with the charge it started with and every race lap runs the same plan. A qualifying plan is built on their fastest lap and starts with a full battery, charged on the out-lap; it may end empty. The page shows the predicted lap, what it gains, the battery to cross the line with and a confidence badge; its ⓘ has the energy harvested and deployed per lap and the battle budget (what 1 MJ more on one lap gains, and what winning it back costs). Recordings made before the app stored engine power have no plan until they are rebuilt with `f1tel reimport`; the page says so;
- **which sessions** it is built on: a button ("3 OF 4 SESSIONS") opens their list with a tick for each. More laps make a steadier plan, so all are ticked to begin with (see *Track hub*). The pick is saved per track and game format;
- the **map** of the plan, for a whole page (`DeployMap`): the track is turned to lie along the page (`FlatTurn`), with the deploy stretches in their modes' blues. Each zone carries a tag with its number and the battery at its start, kept clear of the track and of the other tags. Pointing at a stretch, or at its tag, lights it and opens its details beside it: the mode, the one you ran there most, where to press it, where to stop, the battery in and out and the time it gains (`PlanStretches`, `PopupPlacer`). A click keeps them open;
- the **car model** (**WHAT THE CAR MODEL LEARNED**, closed at the end of the page until clicked), learned from every lap recorded at the track in that game format (`ErsModelBuilder`):
  - a **deploy map**: MGU-K output by deploy mode and speed (median of full-throttle samples with charge in the battery and the overtake override off, 10 km/h bands, read in a straight line between bands), the speed where each mode fades, and what each mode **takes from the battery** there, from the game's deploy counter: about a tenth more than the MGU-K gives. None has a curve too: flat out above about 210 km/h the game still deploys about 120 kW in None (2026 race at Singapore). In a 2026 race at Spa, Overtake gave 315 kW from 220 to 260 km/h and 135 kW from 270 km/h; Medium a flat 126 kW, nothing below about 100 km/h;
  - **energy along the lap**: kJ harvested and deployed per 50 m on an average lap (counter resets at the line are not counted as harvest);
  - a **straight-line fit** per active-aero mode (DRS in 2025): *a = efficiency · P / (m · v) − drag · v² / m − resistance*, by least squares over full-throttle straight-line samples, with P the ICE plus MGU-K output and m the minimum car mass plus fuel. It reports the drag area C<sub>d</sub>A, the share of power that reaches the road and the fit's R². At Spa the low-drag active-aero mode fitted C<sub>d</sub>A 0.86 m² against 1.26 m², with R² 0.94 and 0.92.

  The deploy map and the fit need ICE and MGU-K power, recorded since v0.3.0; `f1tel reimport` adds it to older recordings that have a raw capture.
**How the plans are made.** `LapProfile` cuts the lap into 25 m segments; `LapSimulator` keeps your speeds through corners and braking zones (grip limits them, not power) and re-runs the flat-out stretches with the ICE output you had plus the MGU-K output of the chosen mode, less what the game harvests there flat out, never faster than you can still brake for the next corner. Each segment keeps the difference between your real acceleration and the straight-line fit's, so your own lap replays exactly and the fit only decides what a change of output does.

The game runs its own energy map under the deploy mode, so what a mode gives and takes is learned for every 25 m of the lap from every lap at the track (`PositionMap`), with the deploy map's speed curve where a mode was never run at that point. In a 2026 race at Melbourne, None at 240 km/h gave nothing out of one corner and about 290 kW out of another; there, speed and position explain 87 % of None's output, speed alone 35 %. At the end of some straights the game harvests flat out (**clipping**, about 70 kW at the end of Melbourne's back straight in None, hardly at all in Overtake), and that power comes off the wheels: about 1 m/s² less acceleration at 290 km/h. A plan keeps your lap's own clipping in your mode and moves it by what the map says another mode clips there. Only the share of a change of power that the tyres let through counts (`TractionMap`, learned by comparing samples at the same place and speed that had different output): at Melbourne 5 % below 100 km/h, 15 % at 100–140 km/h, 55 % at 140–170, 85 % at 170–200 and all of it above, so deploying out of slow corners buys little. Once speed is accounted for, lateral load mattered only at 100–140 km/h.

The battery pays what each mode takes by the game's deploy counter at the segment's mean speed (out of a slow corner the output climbs steeply with speed, and the entry speed alone undercounts it); off the flat-out stretches it pays what you deployed there. It takes your braking harvest, the chosen mode's clipping, and, where your lap had already reached its harvest limit, what the MGU-K takes there on laps that hadn't. All harvest stops at the lap's harvest limit and at a full battery, so a plan that clips less, or reaches the limit later, gets the energy it really would. Each lap calibrates the map against itself: its own modes must cost what its deploy counter paid on the flat-out stretches where the battery had charge and the override was off (`LapSimulator.DrawScale`). The game measures lap distance along the centre line, a little longer than the line you drive, so speeds are scaled per lap to match the real segment times.

`ErsOptimizer` then runs dynamic programming over the zones, the battery level in 0.025 MJ steps and what the lap has harvested in 0.1 MJ steps, so clipping is weighed against the harvest limit it uses up. Its options are ones a driver can follow: one mode, one mode until the speed it fades from and then another, or one mode for the first third or two thirds of the zone and then None. A race plan tries every starting level, holds the end of the lap at or above it, never takes the battery below a 0.4 MJ reserve (room for a lap not driven exactly to plan), and keeps the fastest. It saves charge where a joule buys little and spends it where it buys more: at Melbourne, None from 1250 to 1700 m to spend 2 MJ on the back straight. Plans take under a second. Gains are measured against your lap as driven, both simulated, so model errors cancel; the confidence badge says how close your modes, with the model's output, replay the lap (within 0.3 s is trusted).

`f1tel ers-check` replays every typical lap of recordings through the model with the lap's own modes and prints the time, end-of-lap battery and along-the-lap battery error, then the race plan (see Developer CLI). `--train` learns the model from other recordings only, for an out-of-sample check. On two 2026 Melbourne races the laps replay within 0.09 s and 0.06–0.12 MJ along the lap, against 0.17–0.22 s and 0.11–0.20 MJ with the speed-only map. The 50 laps of a 2026 race at Singapore end within 0.04 MJ of their real charge on average and replay within 0.04 s.

![The hub's ENERGY page](docs/screenshots/28-hub-energy.png)

![What the car model learned](docs/screenshots/28h-hub-car-model.png)

### Energy data guide

The hub's **DATA GUIDE** page has the ERS plan's figures beside the race plans'. `EnergyGuideBuilder` takes them from the track's car model and the laps of all its sessions:

| Item | Measured when | Run |
|---|---|---|
| Laps with engine power | 10+ laps with ICE and MGU-K power | any laps at the track |
| Race-pace run | the race plan averages 5+ typical laps | a run at race pace |
| Medium / Hotlap / Overtake by speed | the mode's speed curve covers 80 % of the lap's flat-out speed bands | flat out in that mode with the battery above 10 % |
| Every mode on every straight | each of N, M, H and O has its own output on 60 % of the flat-out stretches | a lap in each mode |
| Harvest under braking | braking harvest learned on 80 % of the braking and lifting (only with room in the battery and below the lap's limit) | deploy hard before the braking zones |
| Acceleration in every aero state | a straight-line fit for each aero / DRS state the lap uses | flat-out laps with and without it |
| Push lap from a full battery | the qualifying plan's lap starts with 90 % of the battery | fill up on the out-lap, then push |
| The model replays your lap | the model replays the typical lap within 0.3 s | more laps in the modes the plan uses |

## Track hub

Recordings are large, and the plans used to need every one of them: the compound library and the ERS car model were rebuilt from all the recordings at a track. The **HUB** keeps what each session taught them instead, so old recordings can be deleted without losing that progress.

- **The tracks** stand in a list on the left, each with its sessions, how much of what the plans rest on is measured there ("4 sessions · 8/17") and its outline. A click opens the track. The other tracks' scores are filled in one after another in the background, and not while a recording runs.
- **Key facts.** Over a track's pages stand four figures: the **race plan** picked (the best one until you pick another), the **race fuel** for it, what the **ERS plan** gains and how much is **measured**. Each is read from its page and opens it, so a race length changed there changes it here too. "…" means it is still being worked out, "—" that it can't be (the tooltip says why).
- **SESSIONS** lists, per track and game format, every recording and every session saved to the hub. Tick sessions and **SAVE TO THE HUB…**: a preview shows the plans' figures before and after (each compound's pace, degradation and wear, the pit loss, fuel, the best plan, the car model and the ERS plan laps), and nothing is saved until you confirm. Saving a recording again updates it. **DELETE RECORDINGS** then deletes the ticked recordings that are saved as they are (samples and raw captures); **REMOVE** takes sessions back out. **OPEN** on a row shows that recording's laps in SESSION.
- What a session keeps is small: its classified laps with per-lap fuel and wear (the stint analysis runs on them again, so the strategy is fitted exactly as from the recording), its part of the ERS car model as sums that add up across sessions (`ErsModelStats`: deploy-band output counts, the straight-line fit's normal equations, the position map, traction cells, energy along the lap), its typical laps averaged and its fastest lap as lap profiles, and its setup runs.
- The plans (the hub's **STRATEGY** and **ENERGY** pages and the ERS plan overlay) use the hub's sessions as saved plus every recording not saved to it.
- **TYPE** is filled in from the game (`m_sessionType`) and can be corrected per session if the game sent none or the wrong one. The change goes to the recording and its hub copy, and SESSION shows it at once.
- **Saved** always means saved to the hub: a recording that ends says how many laps it has and whether the hub has them ("Recording #12 finished · 12 laps · not saved to the hub"). A recording a crash cut off is an ordinary one, NOT SAVED, that can be saved or deleted. Laps are counted the same everywhere: those with a time. Before a recording is deleted in SESSION, the question says what goes with it: nothing the plans use when it is saved, only the laps driven since when it was saved earlier, and otherwise its laps and setup runs.
- **STRATEGY** is the race in one page: laps, race length, new sets and start tyre in a row, then the ranked plans, and beside them the **start fuel** of the plan picked, in laps first and in kilos. A − / + control sets how much to carry **over the race distance**, from −3 to +5 laps in half laps (+1 to begin with). Above zero it says what is left at the flag; below, what to save every lap to get there. The compounds and the predicted lap times follow, and at the end, closed until clicked, where the fuel numbers come from.
- **While a race is driven** at the open track, STRATEGY offers its length, its distance and the set it started on, until something else is picked. After a lap the hub's page on screen is read again, at most once a minute (`HubViewModel.FollowLapAsync`); what was set up on it stays.
- **How a plan's fuel is worked out** (`FuelModel.PlanRace`): race laps × the race-pace burn, less what the plan's stops save, plus the laps over the distance. A stop saves the difference between two race laps and the lap into and the lap out of the pits, measured from the track's races; stops under a safety car are left out, and it never adds fuel. It is small: 0.015 kg a stop, a hundredth of a lap, in a 2026 race at Jeddah with two stops. Until a race with a stop is recorded there, a stop saves nothing and every plan shows the same fuel, and the page's ⓘ says so. There is no formation lap: the game burns no fuel on it.
- **Which laps the fuel comes from** (`FuelModelBuilder`). Each run (one set on one fill of fuel) is read as a race, a qualifying run, or in practice a **race run** (5+ laps at a steady pace, or 3+ on a tank holding 6+ laps more than it ran) or a qualifying run (a short run on a tank holding at most 3 laps more than it ran, or with a lap within 1 % of the session's best); anything else feeds nothing. Inside a run, laps before the first timed lap are out-laps, laps after the last are in-laps, and timed laps more than 5 % off the run's best are cool-down laps. Each kind of lap gets its median burn (kg/lap, with the middle half as its range), by race length like the other figures. The race-pace burn comes from races, or from practice race runs until there is one. Qualifying runs are recognised only to keep them out of it: there is no qualifying fuel, as the game doesn't let you start with that little.
- **ENERGY** is the track's ERS plan on one large map, for the race or for qualifying (see *Energy analysis*). A button says how many sessions it is built on ("3 OF 4 SESSIONS") and opens their list, with a tick for each. New sessions are ticked, the one being recorded joins when it ends, and at least one stays ticked (`ErsSessions`). Beside it stands from how many laps the plan is. When the ticked sessions have fewer than 3 typical laps, the plan is built on the session being driven once that has 3. The **ERS plan overlay plans on the very same laps** (`TrackHubService.ErsPlanLapsAsync`). The car model and the data guide always use every session. **WHAT THE CAR MODEL LEARNED**, closed at the end of the page, has the straight-line fits, the deploy map and the energy along the lap; the page's ⓘ has the battle budget.
- **DATA GUIDE** tells what to drive by pictures, for the race and the energy plans together: how many runs are left and one score over both, the next run large with its moving picture, then a card for every other run by the session to drive it in (`GuideGroup`). A card's picture moves under the pointer, and its tooltip has the words. What is measured is closed at the bottom. Nothing is shown twice.
- **Race length.** The game scales tyre wear and fuel burn to the race length (very short to full), which the app reads from the session packet. Practice and qualifying send none (`m_sessionLength` is 0 there), so each session counts for a race length: a race its own; a practice or qualifying the race of the same weekend. The weekend is matched by the game's weekend link id, else by a race at the track within 12 hours. A race kept only in the hub still counts. You can change the race length per session, saved or not, and **ANY LENGTH** counts it for every one; a length you picked is never filled in over. STRATEGY has a **RACE LENGTH** picker: wear, degradation, cliff and fuel come from the sessions run at that length (from the other lengths for a compound never run there, marked ESTIMATED), while base paces and pit losses are shared by every length.

![SESSION's list, by track, with what the hub has](docs/screenshots/38-session-list.png)

![Track hub](docs/screenshots/24-hub-sessions.png)

![The hub's strategy page](docs/screenshots/27-hub-strategy.png)

![A zone's details on the hub's energy map](docs/screenshots/28b-hub-energy-zone.png)

![The hub's data guide](docs/screenshots/28c-hub-data-guide.png)

![Saving to the hub](docs/screenshots/25-hub-preview.png)

![Recordings deleted, sessions kept](docs/screenshots/29-hub-recordings-deleted.png)

## Setups

The red **SETUPS** card under the hub's track list shows where the tuner's sliders stand and how far the running test is ("Testing Monza · v4", "5 / 8 laps"), or its verdict. It opens two pages: **TUNE** changes a setup by what the car should do and tells you from your own laps whether it helped, and **LIBRARY** keeps every setup you drive.

### Tune

Setup advice usually starts from the settings. TUNE starts from the car: pick a setup you already drive and move one of four sliders, three steps each way. The page shows the values to enter in the game, what the change should do, and what it costs.

| Slider | Changes | To the right costs |
|---|---|---|
| **Rear on throttle**: lively → planted | on-throttle differential, rear suspension, rear anti-roll bar | drive out of corners |
| **Turning in**: calm → sharp | off-throttle differential, front anti-roll bar, brake bias | a rear that can step out when you lift |
| **Fast corners**: agile → secure | rear wing | top speed |
| **Straight speed**: grip → speed | both wings | grip in corners |

The rules (`SetupTuner`) come from general setup guides, not from measurements of this game, and the limits are the lowest and highest values found in published setups, widened by the setups you have driven. A slider stops where nothing changes any more and says which setting is at its limit. So the sliders are only a suggestion, and your laps decide:

1. **START TEST** saves the changed setup to the library as the next version.
2. Enter the values in the game. **IN GAME NOW** ticks each one the game has, and lists any other setting that differs from the starting setup, since laps count for a setup only when every setting matches (fuel aside).
3. Record laps on both setups as usual. Time trial is the best place, because the conditions are the same on every lap.
4. **RESULT** compares them after every recording. Sessions saved to the hub count after their recordings are deleted.

![Tuning a setup](docs/screenshots/32-tune.png)

![A finished test](docs/screenshots/33-tune-result.png)

**How it judges** (`SetupComparer`). Laps are compared only on the same tyre compound, in the same weather and in the same kind of session (time trial; practice and qualifying; race), corrected for fuel, and for tyre age where the track's data has that compound's degradation. The *typical lap* is the median of the valid laps. Laps more than 5 % off the setup's best (a spin, traffic or a cool-down lap) are counted apart as slow laps. The ± beside the difference is twice its standard error (with laps on several compounds, each compound's difference counts by its number of laps), and the first line that fits gives the verdict:

| Verdict | When |
|---|---|
| **NOTHING TO COMPARE YET** | the two setups have no laps on the same tyres, weather and kind of session |
| **NOT ENOUGH LAPS YET** | fewer than 8 laps that count on one of them; it says on which setup, tyres and kind of session to drive the rest |
| **KEEP IT** / **GO BACK** | faster / slower by more than the ± |
| **KEEP IT** (steadier) | no faster, but the lap spread at least halved, from 15 laps each |
| **NO BIG DIFFERENCE** | under 0.4 s either way, whichever is really faster |
| **CAN'T TELL YET** | about how many more laps would show it, or that it is too close to be worth them |

**What it can't see.** With lap times spreading by 0.3 s and 10 laps on each setup, a real gain of 0.5 s is recognised about 85 % of the time, 0.3 s about half the time and 0.2 s about a quarter. Two identical setups still get "keep it" or "go back" about 1 time in 12 with 8 to 10 laps each, and 1 in 8 from 15 laps, where "steadier" joins in. If all the laps on the old setup came before those on the new one, you may simply have learned the track, and the page says so. If you moved several sliders, it can't say which one helped.

### Library

The **LIBRARY** page keeps every setup you drive, without typing anything in. The game sends your setup twice a second (packet 5). A recording stores the setup it started with and every change, and the library holds one entry per track, game format and setup (fuel load aside, since the game reports the fuel in the tank). Setups loaded in the garage but never driven on a timed lap stay out, so going through your saved setups doesn't fill the list.

- Each setup lists its **runs**: the session, laps, best valid lap, top speed, and the weather and track and air temperature when it went out. Filter by track, by weather (dry: clear to overcast; wet: light rain; very wet: heavy rain and storm) or to your favourites.
- Setups are named "Spa · v3" in the order they were first driven at a track (or, for one from TUNE, tested; it says *to test* until you drive it). Rename them, add notes, and star the ones you keep.
- The detail shows every setting grouped like the game's setup menu, compared with the previous version at that track (or any other setup there), with ▲/▼ and the size of each change.
- **Export selected** writes the setups you tick, from one to all, to a `.f1setups` file (JSON: name, notes, game format, track, every setting, plus best lap and laps for whoever reads it). **Import** adds a file's setups and skips the ones the library already has. A removed setup stays removed until a file brings it back.

![Setup library](docs/screenshots/14-setups.png)

The game can't load a setup from outside: its setups live in the encrypted, signed profile save. Typing a saved setup into the in-game setup screen for you is the next step.

## Overlays

There are eight HUD windows: **lap timing**, **lap/sector delta**, **proximity radar**, **conditions & strategy**, **input trace**, **sector box**, **timing tower** and **ERS plan**. Each can be set to *Always*, *Session* (only while recording) or *Never*. The sector box and timing tower, plus the damage page, are meant to replace the game's own HUD. All of them open with the same red leaning plate (the input trace has only a red edge), and what is good or bad shows in the colour of the text.

The **proximity radar** is a top-down disc, you at the centre facing up, showing the closest 16 m. The disc itself is see-through, so the road shows behind it without fading the cars. Cars are made to be caught from the corner of the eye: a solid block turned the way the car faces, translucent white further away, amber and a size up when near, red, bigger again and glowing when alongside. The cars have square corners, like everything else. Your own car is white with a dark arrow at its front. The rim turns red on the side a car is beside you. It shows only while a car is on the disc.

**Darken screen edge** (on by default, on the radar's line of the Overlays page), as in Gran Turismo: while a car is alongside, the edge of the screen on its side goes dark, from the edge a quarter of the way in, darker the closer the car (fully dark wheel to wheel, nothing a lane and a half away or once it has dropped a car length clear; `SideShadeCalculator`). It eases in and out and is click-through, on the screen the radar is on.

![Radar and side shade](docs/screenshots/19-radar.png)

The **sector box** (top right by default) works like the TV qualifying graphic. It shows your position on the red plate and the reference lap, then three colour-only sector bars: purple = fastest of anyone this session, green = your personal best, yellow = slower. The live sector fills as you drive through it, using the session's sector boundaries. Below the bars is the lap time. For 4 s after each split, that sector's time replaces it, in the same large type, with the cumulative gap to the reference lap at that split in coloured text (green ahead, amber behind). The reference is the session's fastest lap (P1) or your personal best, chosen on the Overlays page. Colours and gaps are fixed when you cross the split. A finished lap is held for 4 s, with the lap time in its colour and the lap gap beside it (purple when it beats the session best). An invalid lap turns grey with a red strike-through.

The **timing tower** (top left) is as long as you want it: **CARS AHEAD** and **CARS BEHIND** on the Overlays page go from 0 to 21 each (3 and 2 until you change them), and **WHOLE FIELD** shows everyone. Near the front or back of the field the list shifts, so its length stays the same. It is 300 px wide with rows of 30 px. The header has the session, the lap or the time left, and what the numbers are. Each row has the place, team colour and driver code, the gap to the thousandth, tyre compound and age, battery charge as a small gauge (`ersStoreEnergy` against 4 MJ) and one penalty chip. The chip shows the most urgent item: an unserved stop-go (`SG`), an unserved drive-through (`DT`), time penalties (`+5s`) or, on a clean car, corner-cutting warnings (`2⚠`). Once a penalty is shown, the warning count stays visible as a small amber badge on the chip. In races the code of the driver who holds the fastest lap is purple, from the session history packets. In races the gap is either the *gap to me* (default, from `deltaToRaceLeader`) or the *interval* to the car ahead, chosen on the Overlays page. The gap's text is coloured, not its ground: green for the car ahead within 1 s, amber for a car within 1 s behind you, blue in the pits, grey for a car that is lapped, out or without a time. In qualifying and practice the gap compares best laps, and a red line marks the Q1/Q2 elimination cut-off. Names and teams come from the Participants packet. In 2026 its driver, network and team ids are 16-bit, so each car takes 60 bytes instead of 57. Online players with restricted telemetry have no battery gauge.

The **conditions & strategy** overlay has a second page: the car from above, drawn as a 2022-rules F1 car (swept front wing, nose, halo, sidepods, floor, engine cover, diffuser and rear wing), with damage per part (front wing L/R, rear wing, sidepods, engine, floor, diffuser, gearbox). It also shows tyre wear, brake damage and DRS/ERS faults. Parts are banded <10 % green, 10–29 % amber, 30–49 % orange, 50 %+ red; tyres use the strategy page's 35 % / 55 % thresholds. The **Strategy / damage page** hotkey (default <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>D</kbd>) switches pages. So does a wheel or pad button: bind a button to one of the game's **UDP Action 1–12** controls and pick that action in Settings. The game reports the press in its `BUTN` event, so this works with any wheel, on every OS, without a keyboard hook. On a controller you can also bind the button directly: in the **CONTROLS** table in Settings, press **SET…** in the controller column and then a button, or hold one button and press another for a combo (for example Touchpad + D-pad Right on a DualSense). This works for start / stop recording and toggle overlays too. Bindings are shown as button icons in the style of the connected pad (PlayStation symbols, Xbox letters), with the name in a tooltip. The game still sees the press, so pick a button or combo it doesn't use. When the car takes new bodywork, gearbox or engine damage, or gets a new fault, the overlay shows the damage page for a few seconds (8 s by default, adjustable, can be switched off) and then goes back. Tyre wear, tyre and brake damage, power-unit wear, and damage that goes down after a flashback or repair never trigger it.

![Controller buttons in Settings](docs/screenshots/12-controller.png)

The **ERS plan** overlay (bottom right by default) puts the ERS plan of the hub's **ENERGY** page on screen while you drive, built on the same laps: the typical laps of the sessions ticked there for a race, the fastest of them for qualifying, with the car model learned from every lap recorded at the track. A tick changed there changes the overlay's plan at once. When the ticked sessions have fewer than 3 typical laps, it waits until the session you are recording has 3, since the battery over a lap or two is a poor guide, and re-learns after every lap until 10. Then it plans each lap at the line from the battery you actually have, and again as you enter each deploy zone, from the battery and harvest you have there: a lap that went off plan gets the best plan from where it is, and an empty battery is never asked for Overtake unless Overtake still pays there (it stops the game clipping). It shows three things: the deploy mode the plan wants now (N/M/H/O in the deploy-mode ramp, ringed amber when the car runs a different mode, a dash between zones), the mode it switches to next, and how long until that switch: seconds at the current speed, metres below 40 km/h, or the speed for a switch made at a speed. A small tag in the corner names the plan running: RACE, ATTACK, RECOVER or QUALI. Qualifying sessions and time trial get qualifying plans, everything else race plans. The **ERS plan: next mode** hotkey (default <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>E</kbd>) or controller button steps through race normal → attack (end the lap 1 MJ lower) → recover (1 MJ higher) → qualifying. The app never changes the mode: you do, in the game.

![ERS plan overlay](docs/screenshots/16-ers-plan-overlay.png)

The **input trace** plots throttle (green) and brake (red) over the last few seconds (1–30 s, 6 by default), with a live bar for each pedal and no text at all: faint lines mark each quarter of pedal travel and each second. It is built for latency. The engine raises an allocation-free `InputsCaptured` event for every car-telemetry packet on the ingest thread, straight into a lock-guarded ring buffer (`InputHistory`). The overlay control reads that buffer and redraws on every display frame (`RequestAnimationFrame`), bypassing bindings and the 20 Hz UI tick. Samples sit on the game clock and are mapped to the local clock through the lowest observed arrival latency, so a 60 Hz feed scrolls smoothly on a high-refresh display. When packets stop, the trace freezes and the frame loop idles.

The **OVERLAYS** page has one line per overlay: SHOW (Always, Session, Never), SIZE, OPACITY (click a value to put it back to 100 %) and a PLACE menu of preset positions; what each overlay does is behind its ⓘ, and an overlay's own options sit on a second line (the tower's length and what its gaps are to). Switch on **PREVIEW** at the top to show every overlay with sample data. Overlays can then be **dragged into place**, snapped to a preset, **resized** (50–250 %) and faded (**opacity** 20–100 %), per overlay. While dragged, an overlay is **magnetic to the screen's centre lines**: its centre snaps onto the vertical and horizontal centre (within 16 px) and a blue guide shows while snapped. Overlays can't leave the screen: a drag stops at the screen's edges, and an overlay that would stick out after a resize, or after a saved position from another monitor layout, is pushed back inside (`ScreenClamp`). The overlay moves itself with its own pointer drag on every OS rather than the native move loop, which differs between machines and is hooked by window tools such as Windhawk's Slick Window Arrangement. Each position is computed afresh from the cursor (on Windows read with `GetCursorPos`), so a snapped overlay sits exactly on the centre line and lets go as soon as the cursor moves past the snap distance (`CentreSnap`). The preview bar never scrolls and always stays usable: an overlay dragged over it gets a see-through, click-through hole (outlined in red) where it covers the bar. On Windows the hole answers `WM_NCHITTEST` with `HTTRANSPARENT`, which hands the click to the main window underneath (same UI thread); on X11 it is cut out of the input shape. macOS can only ignore the mouse for a whole window, so there an overlay dropped on the bar is moved just below it instead. Leaving the Overlays page ends the preview and clears the sample data, so the delta pop-up stays hidden until your first real sector split. The **Toggle overlays** hotkey (default <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>O</kbd>) or the **OVERLAYS** switch in the toolbar hides or shows all of them.

| OS | Click-through | Notes |
|---|---|---|
| Windows | `WS_EX_LAYERED \| WS_EX_TRANSPARENT \| WS_EX_NOACTIVATE` | Use borderless-windowed mode; no desktop window can draw over exclusive full-screen |
| macOS | `NSWindow.ignoresMouseEvents` + screen-saver level | Global hotkeys need the Accessibility permission |
| Linux (X11) | Empty XShape input region | Wayland does not allow global overlays or hotkeys |

## Ported functionality and changes

**Kept:** recording with an auto-split on session change, the formation-lap exclusion, live lap classification (PIT > SC > VSC > REGULAR, with red flags now above them, see below), per-compound fuel and tyre averages with tyre-change detection, laps-remaining to a 75 % wear limit, and the stint post-mortem (wear rates, lifespan, fuel, linear-regression pace degradation). The lap-detail chart groups are unchanged, and so are the track maps (the same `track_maps` coordinate files) with input colouring, the position history, the overlays with visibility modes, and the global hotkeys.

**Changed:**
- Live data is pushed to the UI instead of the dashboard polling DuckDB 5× every 500 ms.
- Lap classification now lives in one place; it was duplicated in two files.
- Stints are split using the game's tyre-stint history, so a medium → medium stop is detected.
- Red flags are their own lap type (**RED**). From the game's red-flag event (`RDFL`, or the red-flag count in the session packet if the event is lost) to the restart, every lap is a red-flag lap: the lap the race was stopped on and the lap it restarts from. The restart is the first new lap after the lights go out for a standing restart, or the first line the car crosses after driving out of the pits. A set fitted while the race is stopped still starts a new stint, but it is not a pit stop: it used to show as one costing minutes, and went into the pit-loss median of the race plans. Red-flag laps never count as clean laps. Recordings made before this can be rebuilt with `f1tel reimport` if they have a raw capture.
- In races the post-hoc classification keeps safety-car and virtual-safety-car laps as SC and VSC instead of turning them into regular laps, so they stay out of the pace fits and the clean-lap references of a pit stop.
- Each lap also keeps the safety car that was out on it, apart from its type, so a pit stop under a safety car is known as one (a pit lap's type is PIT). Recordings made before this treat such a stop as a green one until they are rebuilt with `f1tel reimport` (if they have a raw capture).
- In practice, qualifying and time trial a lap holds only the lap itself. There the game keeps the lap number after a run that ends in the pits: the abandoned lap, the in-lap, the garage and the next out-lap carried the number of the flying lap that followed, so that lap's trajectory and charts showed two or three laps on top of each other. The car crosses the line without the number moving on (in the pit lane, and again at the end of the out-lap), and only the stretch after the last crossing is the lap; the rest, and the first out-lap before the line, is kept on lap 0, which is no lap (`LapRestarts`). Races count every crossing and are unchanged. Recordings made before this are corrected once when the app starts.
- Packets with session UID 0 (sent while the game leaves a session for the menus) are ignored. They used to look like a session change and back, which auto-split the recording into an extra, empty one.
- Lap charts plot against lap distance by default, so a corner stays in the same place for every lap, or against elapsed lap time (m:ss; DISTANCE / LAP TIME beside the chart tabs). The position chart uses session time. A plain mouse wheel scrolls the page; dragging and Ctrl + wheel zoom only move along the x axis (the value axis is locked), and the view stays within the recorded lap.
- One lap is one stack of graphs on one x axis (`TraceCatalog`), each 84 px high and laid out as a line of a table. On the left are the name and three numbers, each in a tag that points at its grid line: round, evenly spaced and at the middle of its cell (`GraphScale`), with the range wide enough for every lap drawn. Delta, speed, throttle, brake, gear and steering fit a 1440 × 900 window without scrolling; RPM, g-forces and race position follow below. A graph with a single line draws every lap compared, each in its own colour; delta and battery delta are measured from lap A, above zero = slower, or more charge. The graphs move together (`ChartSync`): the pointer shows as a cursor line down all of them with a dot on each line, its place on the axis, and each lap's value in its own cell on the right. The zoom stays from lap to lap, so one corner can be held while stepping; a double-click, another x axis or opening a lap from the list shows the whole lap again.
- ScottPlot draws on Avalonia's render thread, and an exception there stops the whole window from being drawn. So a chart passes its zoom on from the pointer events, on the UI thread, never from ScottPlot's render events, and it changes a plot only under `Plot.Sync`. The cursor line and its values are a layer over the traces, which are kept as a picture: pointing at a chart redraws no trace, only a zoom, a pan or another lap does. A zoom draws only what can be seen: of a lap's 2,000 or so samples, the points that move its line by more than 0.3 px (`LineThinner`), and only the rows scrolled into view; the others catch up when they come back. On a 2,176-sample Jeddah lap with ten rows that took zooming two laps from 26 to about 50 frames a second; four laps draw 34. The value column changes its texts in place.
- The time delta is amber above 0 (behind) and green below (ahead), with the words in the row, so colour is never the only cue.
- The sectors sit in a band above the rows, each over its own stretch of track (the boundaries come from the lap's sector times, so old recordings have them too). They and the corners come from the open session, whatever laps are picked; the times are on the cards.
- Corners are found from lateral g (`LapCorners`: at least 1 g after 0.3 s of smoothing, for at least 20 m, in one direction, so a chicane is two), once per recording on its fastest valid lap, and marked behind every row. The game sends no corner positions, so they are numbered C1, C2… and can differ from the official turn numbers.
- **←** and **→** move the lap picked last to the previous or next one of its session, **1** to **5** the chart tab, **Esc** goes back to the lap list. The track map has its own **TRAJECTORY** tab, with lap A over the others.
- The lap page starts with a strip (`LapStrip`): a card for each picked lap, up to four (A to D, white, blue, orange and pink), then a box for each lap of the session with its time and a bar for how far it is off the best. A click on a box adds or takes off the lap; a click on a card makes it lap A, which the others are measured from. The boxes stand in one line, in two when there are many (25 laps fit at 1440 px beside two cards), and scroll sideways after that. A card shows the lap time, its gap and the sectors, and at the pointer the speed, gear, throttle, brake and steering there. **+ FROM ANOTHER SESSION** picks a lap of any other recording at the track.
- What is picked (`LapPicks`) is kept in one place (`PickedLaps`). The page loads all picked laps before it shows any, so a label never stands beside another lap's values. Laps that go (driven again, or their recording deleted) leave the picks, and a session being recorded gets its new laps' boxes without touching the zoom.
- All SQL is parameterized.
- Samples are appended in batches every 250 ms instead of flushed row by row.
- Settings live in one JSON file instead of both the database and a JSON file.
- Raw `.f1rec` capture/replay and the built-in simulator replace the mock-data generator.
- The track map fits the recorded trajectory when a track has no outline file.
- **Fixed the old parser:** ERS store energy was read from `enginePowerICE`'s offset, and the F1 24 header offsets were wrong.

## Next steps

- Setup autopilot: dial a library or tuned setup into the game's setup screen with simulated key presses, checked against the live setup packet.
- Tyre slip per corner (the MotionEx packet, not recorded yet): understeer and wheelspin measured instead of felt, to suggest a slider and to show what a setup test changed.
- Race plans: an extra stop for fresh tyres under a late safety car, and the laps behind it at safety-car pace.
- A safety-car overlay that shows only while a real SC or VSC is out: box or stay out, from the race plan, the tyres' wear and the car's damage, with the stop costs recorded at the track (or the defaults until there are some).
- A first signed and notarised release, once the repository has the certificates (the workflow steps have only run unsigned so far).
- Le Mans Ultimate and Assetto Corsa Competizione: a shared-memory packet source and engine for each, behind the game picker.
- Checking click-through overlays on real macOS and X11 machines (only Windows has been run so far).
