# Project Structure

```
UnityProject/
├── Assets/
│   ├── Editor/              Editor-only scripts/tools
│   ├── Scenes/
│   │   ├── Main.unity              Main menu scene
│   │   ├── Game.unity              Primary gameplay scene
│   │   └── RoguelitePrototype.unity  Earlier prototype scene (kept for reference)
│   ├── Scripts/             Top-level gameplay scripts predating the
│   │                        Roguelite/ subsystem (player, enemy, procedural
│   │                        level generator, UI, save API, etc.)
│   ├── Game/Roguelite/      Main roguelite game subsystem
│   │   ├── Audio/                  Audio manager/driver scripts
│   │   ├── Core/                   Core game loop, UI fonts, shared utilities
│   │   ├── Player/                 Player input/control scripts
│   │   ├── Saving/                 Save envelope + save migration logic
│   │   ├── Visuals/                Character rigs, hero builder, enemy visuals,
│   │   │                           P4/P5 asset-library dressing
│   │   ├── World/                  Enemy AI, world/level-runtime scripts
│   │   ├── Tests/                  PlayMode smoke/showcase/combat tests
│   │   └── Resources/
│   │       ├── P4/                 KayKit-derived baked character/texture data
│   │       │                       (tested fallback hero + legacy enemies)
│   │       ├── P5/                 Quaternius-derived baked character/texture
│   │       │                       data (current hero + current enemy roster)
│   │       └── RogueliteShaders/   Custom PBR/particle/portal/sky/post-fx shaders
│   └── TextMesh Pro/        Unity's TextMeshPro package assets (fonts,
│                            materials, shaders, sprites) — bundled with the
│                            TMP Essentials import, not project-authored
├── Packages/
│   ├── manifest.json        Package dependency list
│   └── packages-lock.json   Resolved package versions
└── ProjectSettings/         Unity project configuration (input, quality,
                              graphics, tags, physics, build target, etc.)
```

## Key scripts

| File | Role |
|---|---|
| `Assets/Game/Roguelite/Visuals/RogueliteCharacters.cs` | `BuildHero()` — spawns the P5 hero, falls back to the P4 knight, falls back to a procedural placeholder if both asset libraries fail to load. |
| `Assets/Game/Roguelite/Visuals/RogueliteP5Lib.cs` | P5 (Quaternius) character/asset registry: `CharacterNames = { "Hero", "Warborn", "Orc", "Elf", "Imp" }` — a full asset catalog; only `"Hero"` and the enemy names are spawned by active code (`"Warborn"` is unused asset data, not an active spawn path). |
| `Assets/Game/Roguelite/Visuals/RogueliteAssetLib.cs` | P4 (KayKit) character/asset registry used by the fallback "Knight" hero and legacy enemies. |
| `Assets/Game/Roguelite/Saving/SaveEnvelope.cs`, `SaveMigration.cs` | Save file format and version migration. |
| `Assets/Game/Roguelite/World/RogueliteEnemy.cs` | Enemy runtime behaviour. |
| `Assets/Scripts/ProceduralLevelGenerator.cs` | Top-level procedural level generation (pre-Roguelite subsystem, still in use). |

## Design note: P4 vs P5

The project supports two parallel art/animation pipelines, toggled by static
flags in `RogueliteCharacters.cs`:

- `UseP5Hero = true` — P5 (Quaternius) hero is the default, active path.
- `UseP5Enemies` — off by default; P4 (KayKit) enemies remain the default
  enemy roster outside the P5 vertical slice.

Both asset sets are kept so the fallback path stays testable without needing
the P5 data in every scenario.
