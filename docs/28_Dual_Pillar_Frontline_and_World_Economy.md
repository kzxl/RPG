# 28 — Dual-Pillar Architecture: Frontline & World/Town Economy

## 1. Purpose

Unifies two complementary RPG loops inside a **single authoritative character and account state** (`Rpg.Core` + `Rpg.Application` + `Rpg.Api`):

- **Pillar 1 — Frontline (`WorldPillar.Frontline`)**: Fast, deterministic, renewable action-RPG instances (`/world/new-instance`), boss choreography, gear/Unique/Ashmarked Relic chasing, high-tier monster/boss materials, Resonance Sites (`T1`–`T20`), and Endless Spire.
- **Pillar 2 — World & Town Economy (`WorldPillar.WorldEconomy`)**: Regional trade sanctuaries (`AR04`, `AR15`, `AR16`), outskirt gathering nodes, **Rare Resource Guardian Bosses** guarding high-value veins, smelting/alchemy/elixir crafting, gathering & monster-family mastery, inter-town supply/demand trade, and the escrowed **Adventurer Commission Board** + stackable Marketplace.

Both pillars share one `SaveModel`, `ComponentStash`, `FlameDustBalance`, `Shared Account Stash`, and `Marketplace`, allowing players to move freely between combat grinding and living-world economy without split databases or separate characters.

## 2. Feature Ownership & Coherence Matrix

| Feature | Owner Pillar | Exclusive Output | Bridge Role |
| :--- | :--- | :--- | :--- |
| Campaign Boss Arenas (`AR03`, `AR06`), Dungeons (`AR02`, `AR07`), Endgame (`AR09`–`AR14`, `T1`–`T20`), Endless Spire | **Pillar 1: Frontline** | Fast XP, Uniques (`UNI*`), Ashmarked Relics (`MI*`), `MAT_VOIDESSENCE`, `SovereignCore`, Flame Dust | Recharges **Vigor** (`+2` Normal, `+6` Elite, `+20` Boss, `+30` Quest) and funds **Commissions** |
| Outskirt Resource Areas (`AR01`, `AR05`, `AR08`) & Bonus Field Veins | **Pillar 2: World Economy** | `MAT_ASH_ORE`, `MAT_EMBER_HERB`, `MAT_FROST_CRYSTAL` | Consumes **Vigor** (`10` normal / `25` rare vein) and feeds Smelting/Alchemy |
| **Rare Resource Guardian Bosses** (`RareResourceVein`) | **Pillar 2: World Economy** (Cross-pillar combat encounter) | `MAT_RARE_HEARTSTONE`, bonus raw mats, Flame Dust, Crafting Orb | Requires defeating a spawned Rare Guardian before harvesting |
| Smelting Kiln & Alchemy Lab (`WorldRecipeCatalog`) | **Pillar 2: World Economy** | `MAT_ASH_INGOT`, `MAT_FROST_VIAL`, **Elixirs** (`ELX_*`), **Catalyst** (`CAT_AFFINITY_SEAL`) | **Elixirs** buff Frontline DPS/defense/rarity; **Catalyst** combines `MAT_RARE_HEARTSTONE` (World) + `MAT_VOIDESSENCE` (Frontline) |
| Gathering Mastery (`GatheringMasteryTracker`) & Monster Family Mastery | **Shared Progression** | `+10%/rank` gathering yield; `+3/+6/+10%` family damage | Rewards specialization across both pillars |
| 3-Town Supply/Demand Trade (`AR04`, `AR15`, `AR16`) | **Pillar 2: World Economy** | Profitable cross-town arbitrage only (same-town `buy > sell`) | Creates a reason to visit all 3 regional hubs |
| Commission Board (Escrow) & Stackable Marketplace (`CUR_FLAME_CRYSTAL`) | **Bidirectional Bridge** | Escrowed Flame Dust orders (`3%` burn fee), stackable lot trading | Frontline players buy mats/elixirs; World/Crafter players earn Dust/Crystals |

## 3. Coherence Invariants

1. **Zero Mandatory Gating**: Pillar 1 (`T1`–`T20`, Spire, Campaign) remains 100% playable without ever engaging in gathering or trading.
2. **Bidirectional Value**: Elixirs and `CAT_AFFINITY_SEAL` provide meaningful advantages in Pillar 1, while Pillar 1 recharges Vigor and drops `MAT_VOIDESSENCE` required by top-tier recipes.
3. **Deterministic Isolation**: `ProceduralMapGenerator.AddWorldEconomyResourceNodes` uses a derived `SeededRng(inst.Seed ^ 0x5245534F55524345UL)` strictly after `AddExplorationSecrets`, keeping base terrain and `PerfProbe` SHA-256 unchanged (`b13a9e7d273ccb64`).
4. **Inflation & Arbitrage Controls**:
   - `TownTradeEngine` guarantees `buyPrice > sellPrice` for every item inside the same town; profit requires hauling goods between `AR04` / `AR15` / `AR16`.
   - `CommissionOrder` and stackable `MarketListing` transactions both apply the canonical `3%` `FlameCrystalEconomy` burn fee.
   - `Vigor` (`max 200`, `+1 / 12s` passive, accelerated by combat kills/quests) prevents infinite AFK gathering.

## 4. Regional 3-Town Trade Matrix

| Town | Biome | Surplus (`0.8x` Buy) | High Demand (`1.35x` Sell) |
| :--- | :--- | :--- | :--- |
| `AR04` Hearthfall Sanctuary | Ashen Fields | `MAT_EMBER_HERB` | `MAT_ASH_INGOT`, `MAT_FROST_CRYSTAL` |
| `AR15` Ironwatch Camp | Iron Garrison | `MAT_ASH_ORE` | `MAT_EMBER_HERB`, `ELX_IRONSKIN`, `ELX_EMBER_FURY` |
| `AR16` Frosthollow Haven | Frost Tundra | `MAT_FROST_CRYSTAL` | `MAT_ASH_INGOT`, `ELX_WARD_BREAKER`, `MAT_RARE_HEARTSTONE` |

## 5. Rare Resource Guardian Boss Flow

1. Player discovers a `RareResourceVein` in an exploration outskirt, dungeon, or endgame map (`>= 16m` from entry).
2. First interaction awakens the biome-matched **Rare Resource Guardian** (`EffectiveMonsterLevel + 2`, `MonsterRarity.Rare`, rolled `RareAffixPack`, `+120%` More Health) and locks the vein.
3. Interacting while the guardian is alive fails with a status message and preserves the encounter.
4. Once defeated, harvesting consumes `25` Vigor and yields `1–2 MAT_RARE_HEARTSTONE`, `3–5` raw category materials, `60–110` Flame Dust, `+60` Gathering XP, and `1` crafting orb.
