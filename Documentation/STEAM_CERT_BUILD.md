# Steam certification-verification build

A Development desktop build of Boss Room with Steamworks, used by GameDriver's Steam test suite (`GameDriver.Cert.Steam`) to prove that each automated check passes on a clean game and fails when the behaviour it checks is broken. It covers the Steam hardware compatibility criteria (`SC-101`…`SC-503`: Steam Deck, Steam Machine, Steam Frame) and the build-review readiness items (`SR-101`…`SR-403`). Those ids are GameDriver's own; the criteria are public. The test-to-switch mapping lives with the tests, outside this repository.

**Status: not compiled yet.** No Unity install or Steam client was available when this was written. Steamworks.NET calls were checked against the package sources; everything else needs a first build.

## What this branch adds

### Steamworks (any desktop build)
- **Package:** Steamworks.NET `2024.8.0` (Steamworks SDK 1.60) via git URL in `Packages/manifest.json`. The `Unity.BossRoom.Gameplay` assembly references it and gets the `STEAMWORKS_NET` define from it.
- **App id:** `steam_appid.txt` in the project root holds **480** (Valve's public test app, Spacewar). `Assets/Scripts/Editor/SteamAppIdPostBuild.cs` copies it next to the player for Development desktop builds. Release builds must use Boss Room's own app id and be launched by Steam.
- **`Assets/Scripts/Gameplay/Steam/`:**
  - `SteamPlatform.cs` is the only file that calls Steamworks. Without Steam it degrades to no-ops: package missing, a non-desktop platform (PS5, Android), the Steam client not running, or `SteamAPI.Init` failing. Each call returns quietly and the game plays normally.
  - `SteamManager.cs` starts Steam before the first scene, pumps callbacks, shuts down on quit, and picks the Steam Input action set per scene.
  - `SteamGameEvents.cs` holds the real game moments:

    | Moment | Steam call (app 480 names) |
    |---|---|
    | First enemy killed this session | achievement `NEW_ACHIEVEMENT_0_4` (Spacewar's fifth slot; `ACH_HEAVY_FIRE` is not in its live schema) |
    | Boss defeated | achievement `ACH_TRAVEL_FAR_ACCUM` |
    | Game won | achievement `ACH_WIN_ONE_GAME` |
    | Game over (won or lost) | stats `NumGames` and `NumWins`/`NumLosses`, `StoreStats`, leaderboard `Feet Traveled` (enemies killed), cloud save |

    App 480 only knows Spacewar's achievements and stats, so Boss Room's moments reuse Spacewar's API names. That way the Steam calls really succeed. Rename them when Boss Room gets its own app id.
  - **Cloud save:** `profile.json` (games, wins, best kills) goes under `persistentDataPath/SteamCloud/`, the folder to register for Auto-Cloud. When Steam is running, it is also written with `ISteamRemoteStorage.FileWrite`.
  - `SteamTextInputBridge.cs` opens Steam's floating on-screen keyboard when any `InputField`/`TMP_InputField` gains focus while the player is on a controller or on a Steam Deck. That covers the session name, join code, IP, port and profile name fields, with no prefab changes.
  - `GamepadMenuFocus`: Boss Room's menus leave nothing selected, so a controller had nowhere to start. When the pad is used with nothing selected, the first interactable button of the front-most canvas is selected.
  - `UiLocalizer.cs` gives the main-menu labels in English and French, so the build can list two languages:
    - The language comes from `-language en|fr`, else Steam's game language, else English.
    - A missing translation shows as `[[key]]`.
  - **Steam Input:** `SteamInput.Init` at boot. Action set `menu_controls` in menus and `ship_controls` in the dungeon (Spacewar's sets).
    - Launch with `-noSteamInput` if Steam Input hides the pad from Unity's Input System on some setup (**unverified**).
  - `SteamCallRecorder.cs` keeps a ring buffer of every Steamworks call made through `SteamPlatform`: achievements, stats, store, leaderboard, cloud writes, on-screen keyboard and Steam Input. It records **only** in `CERT_HARNESS` Development builds.
- **Game hooks (2 lines):** `ServerCharacter.OnLifeStateChanged` reports NPC deaths. `ServerBossRoomState.CoroGameOver` reports the game result. Both run on the server, which is the host in a solo game.

### Cert harness additions (`CERT_HARNESS` + Development only)
- `CertHarness/SteamCertProbe.cs`, on the `CertHarness` object, is read-only. All arguments and returns are strings, and JSON is used for structured data.

  | Method | Returns |
  |---|---|
  | `SteamInfo()` | Steam state, app id, Steam Deck yes/no, runtime (`windows`, `proton`, `linux-native`, `macos`), 64-bit, resolution, quality level, language, last input device, selected UI object, debug build, launched by Steam, install dir, XR eye size, recorder sequence |
  | `SteamCalls(afterSeq)` | recorded Steamworks calls after `afterSeq` |
  | `UiSnapshot()` | every visible text with its rendered size in screen pixels, and every visible sprite name |
  | `FrameTimes(afterSeq)` | `"<lastSeq>;<ms>,<ms>,…"` |
  | `SetKeyboardMouse("false"/"true")` | disables or re-enables keyboard and mouse devices |
  | `SetLanguage(code)` | switches the interface language |
  | `ResetSteamStats()` | clears achievements and stats (app 480 test accounts) |

- **Text size:** "rendered size" is the font's em size projected to the screen, in pixels. At 1280×800 that is the number compared with 9 px.
- **New `CertHarness` switches:** same `Enable`/`Disable`/`ResetAll`/`Active` methods as the PS5 ones. Names describe the fault.

| Switch | Effect when on |
|---|---|
| `KeyboardGlyphOnGamepad` | A "Press [Esc]…" prompt and a sprite named `kb_key_esc` stay on screen, whatever the device |
| `TextFieldSkipsKeyboard` | Focusing a text field no longer opens Steam's on-screen keyboard |
| `TinyText` | A 7 px label is shown (overlay canvas without a scaler, so font size = screen pixels) |
| `UnsupportedOsDialog` | A "your operating system is not supported" warning is shown |
| `FrameRateDrop` | The main thread sleeps 60 ms per frame (about 14 fps) |
| `AchievementNeverFires` | Defeating the boss doesn't unlock its achievement |
| `CloudSaveOutsidePath` | The profile is saved to `persistentDataPath/` instead of `SteamCloud/`, and not to remote storage |
| `MissingTranslation` | In French, the Change Profile label shows `[[menu.change_profile]]` |
| `CrashOnQuit` | The process crashes (forced access violation) while quitting |
| `CrashDuringPlay` | The process crashes after 90 s in the dungeon |
| `UnsupportedResolution` | The game switches to a 1024×768 window |
| `MenuUnreachableByPad` | The Change Profile button gets navigation mode None, so the pad can't reach it |
| `StatsNotStored` | `StoreStats` is skipped |
| `SteamInputSkipped` | Steam Input is never initialised. **Boot-time:** launch with `-certFault SteamInputSkipped` |
| `BlockedOnSteamOs` | Under Proton or native Linux, starting a game is cut off with an anti-cheat error. No effect on Windows or macOS |
| `BootErrorDialog` | The main menu is hidden behind a missing-runtime error, the symptom of a machine without a redistributable (simulated) |
| `JoinAlwaysFails` | Any client connection to another host is shut down before it completes |

- **Boot faults:** `-certFault A,B` on the command line, or the `CERT_FAULT` environment variable for direct launches, turns switches on from the first frame.
  - Through Steam: `steam -applaunch 480 -certFault BootErrorDialog`, or the launch options of the non-Steam shortcut.

## Build steps (Unity 6000.3.11f1)
1. Check out `feat/ps5-cert-harness`. Unity resolves Steamworks.NET from GitHub on first open.
2. Build with **Boss Room → Cert Builds → Linux / Windows / macOS**, or in batch mode, e.g.
   `Unity -batchmode -quit -projectPath . -buildTarget Linux64 -executeMethod CertBuild.Linux -logFile -`
   (`CertBuild.Windows` with `-buildTarget Win64`). Development build, `CERT_HARNESS` added for that build only, output in `Builds/Cert/<platform>/`.
   - Targets: **Linux** (native, for Steam Deck) and/or **Windows 64-bit** (Proton on Deck; Windows desktop).
   - By hand instead: add `CERT_HARNESS` to Player Settings → Standalone → Scripting Define Symbols and turn Development Build on.
4. **GameDriver agent:** `Assets/GDIO` is already in the project. Make sure the agent is enabled for Development builds and listens on **19734**. Linux players need the agent's Linux native support. **Check this on the first build.**
5. Build. Confirm `steam_appid.txt` (480) sits next to the executable. Record the SHA-256 of the archive.

## Running on a Steam Deck (or Linux / Proton desktop)
1. Copy the build to the Deck: Desktop Mode, `~/bossroom-cert/`. Mark the executable as runnable.
2. In Steam, use **Add a Non-Steam Game** for the executable.
   - Linux build: run natively.
   - Windows build: Properties → Compatibility → force a Proton version.
   - Launching from Steam sets `SteamGameId`, which the "launched by Steam" checks need. It also keeps the Steam overlay and on-screen keyboard available.
3. Steam must be running and logged in (any account works with app 480). Achievements land on that account; `ResetSteamStats()` clears them between runs.
4. Open port 19734 on the Deck firewall if it is enabled. Connect GameDriver to `<deck ip>:19734`.

## Smoke check
1. `//*[@name='CertHarness']` and `//*[@name='SteamManager']` exist. `Active` returns "".
2. `SteamInfo()` shows:
   - `steamRunning: true`, `appId: 480`;
   - `isSteamDeck: true` on the Deck;
   - `runtime` of `linux-native` or `proton`;
   - `recorderEnabled: true`.
3. `SteamCalls("0")` lists `steam-input-init` and an `action-set` call.
4. Focus the session-name field with the pad and check that an `osk` call appears.
5. `StartOfflineHost`, then the DebugCheats `KillAllEnemies`. Achievement calls appear with `ok: true`. After the post-game screen, the `stat`, `stats-store`, `leaderboard-*` and `cloud-write` calls appear.
6. `Enable("TinyText")`, then `UiSnapshot()`. `CertHarnessTinyText` is listed at about 7 px. `ResetAll` removes it.

## Known gaps and unverified points
- First compile pending, for Linux and Windows players.
- `SteamGameId` as the "launched by Steam" signal, and Proton detection via Wine's `wine_get_version` export: both need checking on a Deck.
- With app 480, Steam can't *install* Boss Room, so the "installed through the Steam client" half of `SR-104` can't be shown until Boss Room has its own app id and depot.
- Boss Room's in-dungeon controls have no gamepad bindings (click-to-move). Controller coverage (`SC-101`) is the menu tree only until gameplay gets pad support.
- Achievements and stats credit the host's Steam account only. That's fine for a solo test, wrong for a shipping multiplayer game.
- Text size is measured as em size in screen pixels. Valve doesn't say which glyph metric "9 px tall" means, so this is our reading.
