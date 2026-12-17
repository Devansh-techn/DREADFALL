# DREADFALL

A single-player 3D roguelite built in Unity. You descend procedurally-assembled
dungeon realms as a melee hero, fighting skeletons, orcs and other foes with a
combo-driven combat system (light/heavy attacks, a dash/ability slot, and an
ultimate), collecting loot, and saving progress between runs.

## Status

This repository is the **P5** build line: a realistic-proportion hero and
enemy roster (Quaternius-based models) on a dedicated animation/combat driver,
with the earlier **P4** KayKit-based knight kept in as a tested fallback model
if the P5 asset library fails to load.

## Core features

- Procedural dungeon/level generation (`ProceduralLevelGenerator.cs`)
- Combo melee combat: light/heavy chains, dash, Q ability, X ultimate
- Enemy roster: skeletons (warrior/mage/rogue/minion), orcs, elves, imps
- Save/load system with envelope-based save migration (`Saving/`)
- In-game audio, UI and world systems under `Assets/Game/Roguelite/`
- Automated smoke/showcase tests under `Assets/Game/Roguelite/Tests/`

## Requirements

- Unity **2022.3.50f1** (LTS) — see `ProjectSettings/ProjectVersion.txt`
- Target platform: Windows x64 standalone

See `BUILD_INSTRUCTIONS.md` for setup and build steps, `PROJECT_STRUCTURE.md`
for how the codebase is organized, and `ASSET_LICENSES.md` for third-party
asset attribution.

## Project history

DREADFALL is migrated from an internal development project
(`AIQG_P5_Dev`). The original development project is kept untouched and
separate; this repository is a clean copy prepared for version control and
distribution.
