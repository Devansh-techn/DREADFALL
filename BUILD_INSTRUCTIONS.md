# Build Instructions

## 1. Prerequisites

- **Unity Hub** installed.
- **Unity Editor 2022.3.50f1** installed via Unity Hub (must match exactly —
  check `ProjectSettings/ProjectVersion.txt`). Add module: **Windows Build
  Support (IL2CPP/Mono)** if not already present.
- Windows 10/11 x64 for the target build.

## 2. Open the project

1. Unity Hub → **Add** → **Add project from disk** → select the
   `UnityProject` folder (the one containing `Assets/`, `Packages/`,
   `ProjectSettings/`).
2. Open with Unity **2022.3.50f1** specifically. If Hub offers to upgrade the
   version, decline — use the exact matching editor version.
3. Let Unity import assets and resolve packages from `Packages/manifest.json`
   on first open (may take a few minutes; no internet packages beyond the
   Unity registry are required).

## 3. Verify before building

- Open `Assets/Scenes/Main.unity` (menu) and `Assets/Scenes/Game.unity`
  (gameplay) to confirm both load without console errors.
- Check **Window → Package Manager** for any package errors.
- Check the Console for missing script/reference warnings after the first
  import completes (a few warnings on first import are normal; errors are
  not).
- Optionally run the automated tests under
  `Assets/Game/Roguelite/Tests/` via **Window → General → Test Runner**
  (PlayMode tests) before building.

## 4. Build settings

1. **File → Build Settings**.
2. Platform: **Windows, Mac, Linux** → select **Windows** target, **x86_64**
   architecture.
3. Scenes in Build: ensure `Main.unity` is scene 0 (menu/entry point) and
   `Game.unity` is included.
4. **Player Settings** (gear icon): confirm company/product name, and under
   **Other Settings** confirm the API Compatibility Level matches the
   project's existing settings (do not change unless you have a specific
   reason to).

## 5. Build

1. **File → Build Settings → Build** (not *Build and Run*, so you can place
   it deliberately).
2. Choose a **new, separate output folder** outside this repo and outside
   the original `AIQG_P5_Dev`/`AIQG_P4_Dev` projects — e.g.
   `C:\Users\<you>\Documents\DREADFALL\Builds\Windows_x64\`.
3. Wait for the build to complete; Unity produces an `.exe` plus a
   `_Data` folder in that output folder.

## 6. Smoke-test the build

Launch the built `.exe` and check:

- [ ] Game launches to the main menu without errors
- [ ] Hero spawns correctly on entering a run
- [ ] Movement (WASD/controller) responds
- [ ] Light/heavy melee combat connects with enemies
- [ ] Q ability fires correctly
- [ ] X ultimate fires correctly (check any charge/cooldown gating)
- [ ] Enemies (skeletons/orcs/etc.) spawn, path, and react to damage
- [ ] Save triggers (end of run / manual save point) write a save file, and
      reloading restores state

## Notes

- Do not overwrite an existing build folder — always build to a fresh or
  explicitly cleared folder.
- The original `AIQG_P5_Dev` and `AIQG_P4_Dev` projects must never be opened
  as the *build* target — always build from this `DREADFALL` project.
