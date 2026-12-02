# PS5 certification-verification build

A Development build of Boss Room for a PS5 DevKit. GameDriver's certification test suite uses it to prove that each automated check passes on a clean game and fails when the behaviour it checks is broken. Test details live outside this repository.

## What this branch adds
- `Assets/Scripts/Gameplay/CertHarness/CertHarness.cs`: runtime fault switches, plus an offline host start, that GameDriver drives with `CallMethod`. It is compiled only with the `CERT_HARNESS` scripting define and runs only in Development builds. Release builds never include it.

| Switch | Effect when on |
|---|---|
| `CancelConfirms` | Pressing Circle (gamepad `buttonEast`) activates the selected menu item, as if confirmed |
| `HudOffCentre` | The in-game action bar is pushed against the left screen edge |
| `ResetOnResume` | After a resume from suspend or rest mode, the main menu disappears |
| `ShakePrompt` | An overlay prompt asks the player to shake the controller |
| `StallOnSuspend` | The main thread blocks for 8 s when the app is suspended. **Unverified on hardware**; adjust on the kit if it doesn't produce the expected system warning |

The harness also carries Steam switches and a `SteamCertProbe` component; they are described in `STEAM_CERT_BUILD.md`. On PS5 the Steam code compiles to no-ops (Steamworks.NET is desktop-only), so those switches have no effect there.

Methods: `Enable(name)`, `Disable(name)`, `ResetAll()`, `Active()`, `StartOfflineHost()`, `Select(objectName)` (gives UI focus for gamepad tests). All arguments and return values are strings.

`StartOfflineHost()` hosts over direct IP (127.0.0.1:9998) with no Unity Gaming Services sign-in, so a kit run doesn't depend on cloud services being reachable from the lab network.

## Build steps (Unity 6000.3.11f1, Windows, PS5 module installed)
1. Check out `feat/ps5-cert-harness`.
2. **Player Settings → PS5 → Scripting Define Symbols:** add `CERT_HARNESS`.
3. **Build Settings:**
   - Platform: PS5.
   - **Development Build: on**.
   - Script Debugging: off.
   - Scenes: the same list as the standalone build.
4. **GameDriver agent:**
   - The project carries the GameDriver Unity agent under `Assets/GDIO`, but it has **no PS5 native plugin**. Add the GameDriver PS5 agent plugin from the GameDriver licensing portal's PlayStation download category before building.
   - The agent listens on port **19734**. Make sure the agent is enabled for Development builds.
5. Build the package and copy it to the lab laptop. Record its SHA-256.

## Smoke check on the kit (before handing over)
From a machine on the kit VLAN:
1. Install and launch the package on the DevKit.
2. Connect GameDriver to `<kit ip>:19734` and confirm that `//*[@name='Session Start Button']` is found.
3. Confirm the harness is present: `//*[@name='CertHarness']`. Then call `Active` and check it returns an empty string.
4. Call `Enable("ShakePrompt")` and confirm the prompt appears on screen. Then call `ResetAll` and confirm it disappears.
5. Press Cross on the main menu with the pad and confirm the selected button activates.
6. Call `StartOfflineHost` and confirm the game reaches character select with no sign-in.

## Known gaps
- Not compiled yet: no PS5-enabled Unity install was available when this was written. Expect small fixes on first build.
- The main menu marker (`Session Start Button`) and the action bar name (`Hero Action Bar`) come from the standalone GameDriver suite and haven't been checked on PS5.
