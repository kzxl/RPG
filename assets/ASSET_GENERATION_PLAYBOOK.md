# Ashen Reach — Asset Generation Playbook & Master Prompt Kit

Standardized prompt system for progressively generating visual textures and audio assets matching [`asset_manifest.json`](file:///e:/15. Other/RPG/assets/asset_manifest.json) (88 total slots across 8 runtime categories in [`AssetRegistry`](file:///e:/15. Other/RPG/src/Rpg.Godot/Adapters/AssetRegistry.cs)).

All drop-in assets are optional: when a file is absent, the Godot client renders procedural fallback shapes using [`UiDesignTokens`](file:///e:/15. Other/RPG/src/Rpg.Godot/UI/Common/UiDesignTokens.cs). Adding matching PNG/OGG files to `assets/` automatically replaces fallbacks on next load (or immediately at runtime after calling `AssetRegistry.ClearCaches()`).

---

## 1. Master Style Block (Mandatory Prefix)

Prepend this style block verbatim before every image prompt to lock style, surface material, and palette consistency across batches:

> Dark gothic action RPG artwork, weathered dark fantasy realism, hand-painted PBR surface textures, aged forged iron, tarnished bronze, cracked obsidian, soot-stained parchment, muted desaturated palette with high-contrast chiaroscuro rim lighting (`#0B0D12` obsidian canvas, `#1C212E` slate iron, `#C89B3C` antique brass, `#B91C1C` crimson blood, `#14B8A6` beneficial seal, `#7C3AED` void violet), sharp silhouette readability at small UI scale, intricate etched micro-details, cohesive isometric dark-fantasy studio lighting.

### Mandatory Negative Prompt Block

> neon cyberpunk, anime, cel-shaded cartoon, flat vector clipart, bright pastel colors, plastic glossy 3D toy render, modern sci-fi HUD, embedded text labels, watermarks, signatures, blurry edges, cutoff borders, busy noisy background behind icons.

---

## 2. Category Prompt Templates & Manifest Mapping

### Category A — Skill, Support, Item & Unique Icons (`icons/`)

- **Template**:
  `[MASTER STYLE BLOCK], centered ornate ARPG square inventory/skill icon, dramatic dark obsidian radial backdrop (#0B0D12) framed with subtle weathered bronze corner vignette, [SUBJECT DESCRIPTION], single clear focal object, high readability at 48x48–64x64 px, PNG icon asset --ar 1:1`
- **Post-process**: Resize crisp to target resolution, keep opaque or cleanly feathered border for UI buttons.

| Subdirectory | Manifest Category | IDs | Target Size | Subject Prompts & In-Game Subjects |
| :--- | :--- | :--- | :--- | :--- |
| `assets/icons/skills/` | `SkillIcon` (10) | `SKL001`–`SKL010` | `64x64` (gen `512x512` downscale) | `SKL001` Fireball (molten ember orb); `SKL002` Ice Nova (shattering frost ring); `SKL003` Lightning Bolt (stormglass triple arc); `SKL004` Poison Cloud (toxic green-violet miasma skull mist); `SKL005` Emberfall (falling burning ash shards); `SKL006` Arcane Lash (curved charged lightning whip blade); `SKL007` Cold Snap (crystalline frost spikes erupting); `SKL008` Acid Spray (corrosive emerald cone jet); `SKL009` Chaos Wave (violet void rift beam); `SKL010` Energy Vortex (swirling lightning-violet veil sentinel orb). |
| `assets/icons/supports/` | `SupportIcon` (12) | `SUP001`–`SUP012` | `48x48` (circular/faceted gem look) | Faceted arcane runestone gem: `SUP001` Crimson Brute Stone; `SUP002` Ember Ruby; `SUP003` Glacial Sapphire; `SUP004` Storm Topaz; `SUP005` Blight Emerald; `SUP006` Void Amethyst; `SUP007` Serrated Garnet (Crit Mult); `SUP008` Keen Opal (Crit Chance); `SUP009` Chronometer Quartz (Cooldown); `SUP010` Hollow Silver Stone (Reduced Cost); `SUP011` Expanding Brass Seal (AoE); `SUP012` Piercing Iron Needle (Penetration). |
| `assets/icons/items/` | `ItemIcon` (30) | `BASE001`–`BASE030` | Grid proportional (`64px` per grid cell; e.g. `1x3` = `64x192`, `2x3` = `128x192`) | **Weapons**: `BASE001` Apprentice Wand, `BASE002` Ashwood Staff, `BASE003` Warden Shortsword, `BASE004` Fang Dagger, `BASE005` Ashwood Longbow, `BASE006` Kite Shield. **Armor**: `BASE007`–`009` Helms (`Ashen Cap`, `Warden Greathelm`, `Cinder Circlet`), `BASE010`–`012` Chests (`Tattered Gambeson`, `Rapt Vestment`, `Keep Brigandine`), `BASE013`–`015` Gloves, `BASE016`–`018` Boots. **Jewelry & Offhands**: `BASE019`–`022` Amulets, `BASE023`–`027` Rings, `BASE028` Ranger Quiver, `BASE029` Bonehead Shield, `BASE030` Focus Grimoire. |
| `assets/icons/uniques/` | `UniqueIcon` (6) | `UNI001`–`UNI006` | Same cell ratio + antique amber glow (`#C88A36`) | `UNI001` The Long Vigil (19-year-scarred tower kite shield); `UNI002` Vestment of the Rapt (ash-washed crimson choir shroud); `UNI003` Oathbound Greathelm (fused iron knight visor); `UNI004` Hound-Tooth Dirk (serrated bone-fang dagger); `UNI005` Siren's Circuit (humming lightning copper band); `UNI006` Signet of the Unremembered (engraved bronze soldier ring). |

---

### Category B — Combatant Sprites (`sprites/combatants/`)

- **Template**:
  `[MASTER STYLE BLOCK], 2.5D isometric action RPG character sprite at a fixed 35-degree top-down camera angle facing front-right, solid #00000000 pure transparent background (isolated cutout, zero floor shadow baked in), full body clear silhouette with dark iron rim light, [SUBJECT DESCRIPTION], PNG sprite asset --ar 1:1`
- **Dimension**: Generate `512x512`–`1024x1024`, key background cleanly to alpha transparency, export `256x256` RGBA PNG.

| ID | In-Game Entity | Subject Description |
| :--- | :--- | :--- |
| `HERO_ASHWALKER` | Player (`Ashwalker`) | Ash-cloaked wandering inquisitor-hunter holding a glowing Fallglass shard lantern and short blade, weathered leather coat, subtle teal rim aura. |
| `MON001` | Hollow Thrall | Emaciated ash-covered fieldhand husk with hollow eyes and rusted farm sickle. |
| `MON002` | Cinder Acolyte | Hooded crimson/soot robed cultist clutching a smoldering ember censor staff. |
| `MON003` | Plague Hound | Mutated gaunt multi-jointed hunting hound oozing dark green-violet corruption. |
| `MON004` | Bone Guard (Elite) | Towering skeleton royal sentinel in moss-furred plate armor with locked tower shield and halberd. |
| `MON005` | Storm Siren (Elite) | Floating tattered spectral sentinel wreathed in pale stormglass lightning arcs. |
| `B01` | The Warlord (Act 3 Boss) | Massive corrupted bastion general in scarred blackened plate, glowing fallglass shard embedded in chestplate, sweeping halberd & banner cloak. |
| `B02`–`B06`, `SB01`–`SB02` | Core Extension Bosses | `B02` The High Cantor; `B03` The Castellan; `B04` Stillmere Watcher; `B05` Fen Leviathan; `B06` Caldera Remnant; `SB01` Unlit Gatekeeper; `SB02` Shard Echo Ilvara. |

---

### Category C — Isometric 2:1 Floor Tilesets (`tilesets/`)

- **Template**:
  `[MASTER STYLE BLOCK], seamless tilable top-down ground texture module arranged for 2:1 isometric game terrain, flat even lighting without directional drop shadows so player lights and AoE telegraphs remain legible (`L0` terrain rule: dark luminance < 25%), [BIOME DESCRIPTION], seamless PNG tile --ar 1:1`

| Asset ID | Filename | Map Biome | Surface Prompt Details |
| :--- | :--- | :--- | :--- |
| `AR01` | `tileset_AR01.png` | `AR01`: Ashen Fields | Fused black volcanic glass furrows mixed with compacted grey ash and faint warm ember cracks. |
| `AR02` | `tileset_AR02.png` | `AR02`: Sunken Crypt | Damp mossy flagstones, dark tarnished brass grate seams, black stagnant subterranean water puddles. |
| `AR03` | `tileset_AR03.png` | `AR03`: Warlord's Keep | Basalt fortress flagstones inlaid with weathered bronze rune rings and worn crimson tapestry stone runners. |
| `AR04` | `tileset_AR04.png` | `AR04`: Hearthfall (Hub) | Warm dark timber planks, packed sanctuary cobbles, subtle warm lantern-lit threshold chalk markings. |

---

### Category D — Ornate UI Frames & Masks (`ui/`)

- **Template**:
  `[MASTER STYLE BLOCK], isolated grim-dark ARPG UI chrome element on pure transparent background, hammered tarnished brass and dark iron filigree with cracked gothic corners, [UI ELEMENT], crisp 9-slice friendly margins, PNG texture --ar 1:1`

| Asset ID | Filename | Role in Godot UI |
| :--- | :--- | :--- |
| `UI_FRAME_PANEL` | `UI_FRAME_PANEL.png` | Standard slate-obsidian (`#141820`) docked panel frame with thin brass rivets. |
| `UI_FRAME_ORNATE` | `UI_FRAME_ORNATE.png` | High-ornament gothic crest border for Boss frame, Inventory header, and Achievement banners. |
| `UI_GLOBE_MASK` | `UI_GLOBE_MASK.png` | Cracked crystal apothecary orb glass overlay & brass meridian ring for Life/Mana globes (`256x256`). |
| `UI_PAPERDOLL_BG` | `UI_PAPERDOLL_BG.png` | Vitruvian etched brass circle backdrop behind the 10-slot Equipment Paper-Doll (`512x512`). |

---

### Category E — Combat & Progression Audio SFX (`audio/`, `.wav`)

All 8 runtime event keys in `GameSessionController.RegisterAudioVfxObservers()` map directly to `assets/audio/*.wav` (mono, 16-bit PCM, 22050 Hz):

- `SFX_HIT_PHYS.wav` — Heavy steel cleavage / blunt meaty impact (< 0.35s).
- `SFX_HIT_CRIT.wav` — Sharp metallic chime + resonant crunch layer (< 0.45s).
- `SFX_SKILL_CAST.wav` — Short Fallglass shard crackle / breath-release whoosh (< 0.40s).
- `SFX_LOOT_DROP.wav` — Crisp heavy bronze coin/relic clink on stone (< 0.60s).
- `SFX_LOOT_PICKUP.wav` — Leather satchel clasp thump (< 0.25s).
- `SFX_EQUIP.wav` — Buckled plate-mail & scabbard slide click (< 0.35s).
- `SFX_BOSS_PHASE.wav` — Deep ward bell + subterranean bass rumble (`1.2s–1.8s`).
- `SFX_LEVEL_UP.wav` — Brass horn swell + clear crystal harmonic bell (`1.0s–1.5s`).

---

## 3. Sprite Sheet Packing & Validation Pipeline

- **Canonical Manifest**: `assets/sprites/sheets/sheets_manifest.json` (`schemaVersion: "2.0.0"`) registers Hero, Boss, Elite, Monster `4x4` (`1024x1024`, `256x256` cell) RGBA sprite sheets and additive VFX flipbooks under `assets/vfx/`.
- **Packing & Normalization**: Use `tools/pack_sprite_sheet.py` (`normalize-static`, `normalize-sheets`, `pack-sheet`, `pack-icon`) to foot-anchor cutouts (`footY = 246` static, `244` sheet cells), suppress chroma fringes, dilate edge RGB, and output `.webp` companions.
- **Validation**: Run `python tools/validate_assets.py` (checks manifest dimensions, WebP parity, `<=16px` foot margin, `<=4px` intra-row sheet jitter, corner transparency, and IP hygiene) and `python tools/generate_original_assets.py --verify`.
