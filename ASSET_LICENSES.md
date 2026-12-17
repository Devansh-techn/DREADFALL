# Asset Licenses

This file tracks the origin and licensing of third-party assets bundled in
this repository. **Confirmed** entries have a license file present in-tree.
**Inferred** entries are based on asset naming/source conventions from the
original project and should be verified against the original download
source before any public release or distribution.

| Asset | Location | Source | License | Status |
|---|---|---|---|---|
| LiberationSans (font + SDF) | `Assets/TextMesh Pro/Fonts/`, `Assets/TextMesh Pro/Resources/Fonts & Materials/` | Bundled with Unity's TextMeshPro package | SIL Open Font License (OFL) | **Confirmed** — `LiberationSans - OFL.txt` present in-tree |
| TextMesh Pro package assets (shaders, sprites, default materials) | `Assets/TextMesh Pro/` | Unity Technologies (TMP Essentials import) | Unity Companion License / bundled with Unity Editor | **Confirmed** — standard Unity package import |
| P4 character/prop/texture data (`chr_Barbarian`, `chr_Knight`, `chr_Skeleton_*`, `props.bytes`, `tex_*.bytes`, `weapons.bytes`) | `Assets/Game/Roguelite/Resources/P4/` | KayKit asset packs (per original project naming) | CC0 (per KayKit's standard license) | **Inferred** — verify against the original KayKit pack's license file before distribution |
| P5 character/texture data (`chr_Elf`, `chr_Hero`, `chr_Imp`, `chr_Orc`, `tex_*`, `anims_ual.bytes`, `weapons_p5.bytes`) | `Assets/Game/Roguelite/Resources/P5/` | Quaternius asset packs (per original project naming) + Universal Animation Library | CC0 (per Quaternius's standard license) | **Inferred** — verify against the original Quaternius pack's license before distribution |
| AlegreyaSans (Bold/Regular) | `Assets/Game/Roguelite/Resources/P4/Fonts/` | Google Fonts (per font name) | SIL Open Font License (OFL), typical for Google Fonts | **Inferred** — no license file present in-tree; confirm before distribution |
| Cinzel | `Assets/Game/Roguelite/Resources/P4/Fonts/` | Google Fonts (per font name) | SIL Open Font License (OFL), typical for Google Fonts | **Inferred** — no license file present in-tree; confirm before distribution |
| Custom shaders (`RogueliteParticle`, `RoguelitePBR`, `RoguelitePortal`, `RoguelitePostFX`, `RogueliteSky`) | `Assets/Game/Roguelite/Resources/RogueliteShaders/` | Project-authored | Project-owned | Confirmed project-original code |
| All C# gameplay scripts | `Assets/Scripts/`, `Assets/Game/Roguelite/` (excluding `Resources/`) | Project-authored | Project-owned | Confirmed project-original code |

## Action needed before public release

1. Locate the original KayKit and Quaternius pack download pages/license
   files (not bundled in this repo) and copy their CC0 license text into
   this repo under e.g. `Assets/Game/Roguelite/Resources/P4/LICENSE-KayKit.txt`
   and `.../P5/LICENSE-Quaternius.txt`.
2. Confirm the AlegreyaSans and Cinzel font licenses (Google Fonts OFL
   license files) and add them alongside the `.ttf` files, matching the
   `LiberationSans - OFL.txt` pattern already in-tree.
3. If any of the above cannot be confirmed as CC0/OFL, do not distribute the
   repository publicly until resolved — keep it private.
