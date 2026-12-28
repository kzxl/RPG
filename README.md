# Ashen Reach: Ashwalker Chronicles

![Ashen Reach: Ashwalker Chronicles](docs/images/hero-banner.png)

A deterministic, 60 Hz dark-fantasy isometric action RPG monorepo built on a single **.NET 8** simulation core with a **Web-First** architecture:

![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![React 18 + TypeScript](https://img.shields.io/badge/React_18-TypeScript-3178C6?style=flat-square&logo=react&logoColor=white)
![SignalR](https://img.shields.io/badge/Realtime-SignalR_60Hz-0B6E4F?style=flat-square)
![Deterministic](https://img.shields.io/badge/Simulation-SeededRng_60Hz-B45309?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-4B5563?style=flat-square)

- **React 18 + TypeScript + Vite** isometric web client (`web-client/` — primary active online client)
- **ASP.NET Core + SignalR** multiplayer backend with EF Core SQLite Migrations (`src/Rpg.Api`)
- **Godot 4.3 (.NET)** desktop prototype (`src/Rpg.Godot` — **frozen**, see [`src/Rpg.Godot/FROZEN.md`](src/Rpg.Godot/FROZEN.md))

All combat math, loot generation, procedural maps, skill specialization, crafting, and persistence live inside shared libraries (`Rpg.Core`, `Rpg.Content`, `Rpg.Application`) so server, web client, desktop prototype, and balance benchmarks execute identical deterministic rules.

---

## Visual Showcase

| Isometric Combat & Forged-Iron ARPG HUD | Dual-Panel Character Sheet, Bag & Item Tooltip |
| :---: | :---: |
| ![Isometric Combat and HUD](docs/images/gameplay-combat-hud.png) | ![Character Sheet, Inventory and Item Tooltip](docs/images/character-inventory-tooltip.png) |
| Real-time 60 Hz combat inside `Ashen Fields` (`Solo Instance`) with engraved health/mana globes, 8-slot skill bar, quest tracker, minimap, and unified 2.5D Y-sort rendering. | Side-by-side Character Sheet (with automatic solo server pause), Paperdoll, Flame Currencies bar, and clean ARPG Item Tooltip (`Alt` hold or persistent `Detail` tier toggle). |

| World Atlas & Multi-Instance Travel (`15m TTL`) |
| :---: |
| ![World Atlas and Instance Travel](docs/images/world-atlas-skill-tree.png) |
| 16-area painted World Atlas spanning Campaign & Dungeons, 3 Regional Town Hubs, Resonance Sites (`Endgame Atlas`), and Pinnacle encounters alongside `Channels` and `Endless Spire` tabs. |

---

## Core Features

### Deterministic 60 Hz Combat & Single-Authority Field Zones
- Fixed-timestep simulation backed by `SeededRng` for reproducible combat, loot rolls, map generation, and balance benchmarks.
- Standardized 9-stage damage pipeline: **Base → More/Less → Increased/Reduced → Conversion → Resistance → Penetration → Crit → Ailments → Additive**.
- Target-kind resistance caps (Player `[-50%, +50%]`, Enemy `[-50%, +75%]`), 200% critical multiplier with crit avoidance, DoT stacking, status effects, area hazards, and multi-phase boss choreography.
- **Single-Authority `SharedFieldZoneActor`**: Non-town field areas run inside one authoritative zone actor (`IsMirroredFieldSession` keeps personal actor sessions empty of local monsters/hazards to eliminate split-brain ghost monsters). Supports solo and party occupancy, **15-minute dormant TTL**, up to **4 dormant instances per owner**, seamless solo-to-party ownership transfer, non-blocking cross-actor damage/reward dispatch, and **server-authoritative solo pause** while inspecting character panels.
- Respawn checkpoint grace protection (`IsImmuneToDamage`) with safe monster separation and automatic boss encounter reset on wipe.

### World, Biomes & Monster Biodiversity
- **16 authored areas (`AR01`–`AR16`)** including **3 regional town sanctuaries** (`AR04 Hearthfall Sanctuary`, `AR15 Ironwatch Camp`, `AR16 Frosthollow Haven`) with walkable hub stations (Wellspring, Stash, Shared Vault, Ash Crucible, Waygate Obelisk) and **15 NPCs**.
- **26 monsters & bosses** (`MON001`–`MON018`, `SB01`–`SB02`, `B01`–`B06`) backed by **32 combatant sprites** and **26 curated portraits**, **8 Boss Encounters** with choreography states (`Telegraphing`, `TransitionChannel`, `Vulnerable +25% DMG`, `Enraged`) and committed positional telegraphs (`Circle`/`Cone`/`Line`), **30 monster modifiers**, and **12 Rare Affix Pack** archetypes with counterplay hints.
- **46 biome prop sprites**, variable-size procedural maps (`100×52` / `140×72` / `180×96`) with 2-tier elevation terraces, room-anchored hazards and secrets, destructible breakables (yielding Flame Dust, flask charges, and materials), ambush beacons, Devotion Shrines, destructible secret walls, waypoints, boss-locked arenas, and fog-of-war minimap exploration.
- Multi-scene Canvas renderer with unified 2.5D Y-sort, seamless biome grounds, ambient lighting, pixel combat FX, and proximity-aware boss health bar focus (`18m` engage / `26m` disengage hysteresis).

### Skills, Itemization, Crafting & Lore
- **Active + Support Linking**: **12 active skills** (`SKL001`–`SKL012`), **12 support gems** (`SUP001`–`SUP012`), and **4 trigger gems** (`TRG001`–`TRG004`) validated by tag compatibility across an 8-slot skill bar (`1`–`8`) with linked lens indicators, cooldown sweeps, and hover tooltips.
- **Specialization & Passives**: **30 Fishbone specialization nodes** (spine prerequisites, exclusive apex transmuters, conversions, cascading refunds) plus **76 Constellation passive nodes**.
- **Loot & Crafting**: **30 base items** across 10 equipment slots (with Weapon Set I/II support and 12×8 inventory grid), local/global affix scoping (**44 affixes**), deterministic crafting (Annul, Lock Prefixes/Suffixes, targeted bench, Relic implicit upgrades), **6 Uniques** (`UNI001`–`UNI006`), **12 Ashmarked Relics** (`MI001`–`MI012`), **8 socketable Components** (`CMP001`–`CMP008`), **6 crafting orbs** (plus **10 currency definitions**), **6 drop tables**, and **18 loot tables**.
- **Progression & Bilingual Narrative**: **19 quests** (including repeatable bounties), **12 achievements**, **58 canonical Lore Codex entries** (`LRE001`–`LRE058`), Bestiary Mastery (`5/20/50` kills), Salvage Material Mastery, **Ash Crucible** forging workbench, and full **English (`en`) / Vietnamese (`vi`)** localization.

### Dual-Track Endgame
- **Track 1 — Resonance Sites (`AR09`–`AR14`)**: Tiered endgame ladder `T1`–`T20` (default `T1`–`T4`, uncapped progression up to `T20` with a 9-node Atlas Passive Tree and Sovereign Core sinks; `monsterLevel = base + (tier-1) * 5`) targeting pinnacle bosses (`B04`–`B06`), Unique relics, Ashmarked Relics, and Flame Crystal economy.
- **Track 2 — Endless Spire (Zero-Fee)**: Deterministic fracture floors cycling across `AR09`–`AR14` with layout/biome overrides and `SpireSurge` live-event modifiers, Milestone Bosses every 5 floors, component/material rewards, and persisted `HighestSpireFloor` leaderboard (`sort=spire`).

### Multiplayer Server & Forged-Iron ARPG Web Client
- JWT bearer authentication with refresh token rotation, multi-channel instance management, SQLite persistence via EF Core Migrations (`Database:Provider` abstraction), and operational **Admin Console** (`/admin`).
- Real-time SignalR hub (`/hubs/game`) streaming simulation ticks, zone-merged floating damage numbers and visual pings, active hazards, telegraphs, flask charges, statuses, tracked quests, sequenced audio/VFX events, `Ping` RTT probes, and `Channel`/`Area`/`Party` chat.
- Social & economy features: parties (invite countdown, kick, warp to leader), shared account stash, player marketplace (hydrated item tooltips & confirmation modals), and leaderboards.
- **Forged-Iron & Aged-Brass ARPG Web Client**: 100% tokenized CSS (`web-client/src/styles/tokens.css`, enforced by `cssDesignSystem.test.ts`), 3-tier typography, compositor-only motion, dual-panel ARPG windows, prologue cutscene, clean ARPG item tooltips (`Alt` hold or persistent `Detail` toggle), procedural Web Audio SFX, OpenAPI-generated TypeScript contracts (`npm run gen:api`), and Vitest tests.

---

## Architecture & Module Map

```mermaid
flowchart TD
    Core["Rpg.Core\n(Deterministic 60Hz Engine)"]
    Content["Rpg.Content\n(Catalog, Schemas, Asset Pipeline)"]
    App["Rpg.Application\n(GameSessionController, SharedFieldZoneActor, Party)"]
    Api["Rpg.Api\n(ASP.NET Core, SignalR, EF Core SQLite)"]
    Godot["Rpg.Godot\n(FROZEN Desktop Prototype)"]
    Sim["Rpg.Simulator\n(Exporter, L1-L4 Validator, PerfProbe, Sim)"]
    Web["web-client/\n(Active React 18 + TS + Vite Client)"]

    Content --> Core
    App --> Core
    App --> Content
    Api --> App
    Api --> Content
    Api --> Core
    Godot --> App
    Godot --> Content
    Godot --> Core
    Sim --> App
    Sim --> Content
    Sim --> Core
    Web -. "REST + SignalR + /assets" .-> Api
```

| Path | Responsibility |
| :--- | :--- |
| `src/Rpg.Core` | Pure .NET 8 deterministic simulation engine (combat, modifiers, AI, items, crafting, Fishbone tree, procedural maps, save models). |
| `src/Rpg.Content` | Immutable runtime catalog loader (`data/` JSON), schema exporter, and `Assets/` manifest & UI layout pipeline (`overwriteExisting: false`). |
| `src/Rpg.Application` | Headless `GameSessionController`, `GameInstanceActor`, single-authority `SharedFieldZoneActor`, `FieldZoneRegistry`, `ChannelDirectory`, `PartyDirectory`, and snapshot DTOs/mappers. |
| `src/Rpg.Api` | Minimal API REST endpoints, `GameHub` SignalR server, JWT auth, rate limiting, CORS, EF Core SQLite Migrations, `Services/Economy/*`, metrics, and static `/assets` hosting. |
| `src/Rpg.Godot` | **(FROZEN — Web-First)** Godot 4.3 C# desktop prototype kept compiling with thin shims. See [`src/Rpg.Godot/FROZEN.md`](src/Rpg.Godot/FROZEN.md). |
| `src/Rpg.Simulator` | CLI tool for exporting schemas/catalogs, running L1–L4 content validation, executing deterministic `PerfProbe` / balance simulations, and exporting UI layout manifests. |
| `web-client/` | Active React 18 + TypeScript + Vite isometric client with modular `game/render/`, `hooks/`, `components/hud/`, and tokenized `styles/`. |
| `tools/` | Standalone Python + Pillow asset tooling and PowerShell helpers (`arch-guard.ps1`, `server-ctl.ps1`). |
| `tests/Rpg.Tests` | Unit, contract, and regression tests (simulation, crafting, Fishbone tree, procedural maps, field zones, ghost-monster regressions). |
| `tests/Rpg.Api.Tests` | End-to-end integration tests for auth, persistence isolation, SignalR loop, parties, shared stash, and marketplace flows. |
| `assets/` | Original PNG artwork (combatants, portraits, props, NPCs, UI frames, tilesets) and WAV SFX plus manifests. |
| `data/` & `schemas/` | Single immutable runtime catalog (`data/`), bilingual locales (`data/locales/{en,vi}.json`), Draft-07 JSON Schemas, and OpenAPI contract (`schemas/openapi.v1.json`). |
| `docs/` | Technical design, combat math, narrative, scene, and traceability specifications (`00`–`27` + `R1`) plus showcase visuals (`docs/images/`). |

> **Layering invariant**: Keep all gameplay rules, RNG, and state transitions inside `Rpg.Core` and `Rpg.Application`. Clients (`web-client/`, `Rpg.Godot`) and transport layers (`Rpg.Api`) never duplicate combat or crafting formulas.

---

## Prerequisites

| Tool | Version | Required For |
| :--- | :--- | :--- |
| **.NET SDK** | `8.0+` | All C# projects, API server, Simulator, tests |
| **Node.js & npm** | `18+` | `web-client/` React + Vite frontend |
| **Godot (.NET / Mono)** | `4.3` | Optional — inspecting the frozen desktop prototype (`project.godot`) |
| **Python + Pillow** | `3.10+` | Optional — offline asset generation scripts in `tools/` |

---

## Quick Start

### One-Command Launcher (Windows)

```powershell
# Start both Rpg.Api (5080) and web-client (5174)
.\start-server.ps1 start

# Other actions: stop | restart | status | health | backup-db
.\start-server.ps1 status
.\start-server.ps1 restart -ApiOnly
```

### Manual Startup

#### 1. Run the Multiplayer API Server

```bash
dotnet run --project src/Rpg.Api
```

- Base URL: `http://localhost:5080`
- Swagger UI: `http://localhost:5080/swagger`
- Health checks: `GET /health`, `GET /health/live`, `GET /health/ready`
- SignalR hub: `ws://localhost:5080/hubs/game`
- Shared assets: `http://localhost:5080/assets/...`

In `Development`, the server applies EF Core SQLite Migrations automatically to `rpg_server.db` and configures a local JWT signing key fallback. For non-development environments, configure `Jwt:SigningKey` (minimum 32 characters), `Database:Provider`, and `ConnectionStrings:DefaultConnection`.

#### 2. Run the React Isometric Web Client

```bash
npm --prefix web-client install
npm --prefix web-client run dev
```

- Web client URL: `http://localhost:5174`
- Admin Console URL: `http://localhost:5174/admin`
- Vite proxies `/api`, `/hubs` (WebSockets), and `/assets` directly to `http://localhost:5080`.

#### 3. Run the Simulator & Content CLI

```bash
# Run all tasks (export data, validate L1-L4, run balance sim, export UI layouts)
dotnet run --project src/Rpg.Simulator

# Individual flags:
dotnet run --project src/Rpg.Simulator -- --export-data
dotnet run --project src/Rpg.Simulator -- --validate --perf-probe --compare
dotnet run --project src/Rpg.Simulator -- --sim
dotnet run --project src/Rpg.Simulator -- --export-ui-layouts
```

---

## API & SignalR Reference

| Group | Route Prefix | Purpose |
| :--- | :--- | :--- |
| **Health** | `GET /health`, `/health/live`, `/health/ready` | Server status, liveness probe, and database readiness check. |
| **Auth** | `/api/v1/auth` | `POST /register`, `/login`, `/refresh`, `/logout`, `GET /me`. |
| **Catalog & Locale** | `/api/v1` | `GET /catalog`, `GET /locale/{lang}` (`en` / `vi`). |
| **Channels** | `/api/v1/channels` | `GET /`, `GET /{channelId}`. |
| **Characters** | `/api/v1/characters` | `GET /`, `POST /`, `DELETE /{characterId}`. |
| **Instances & World** | `/api/v1/instances` | Enter/save, channel switch, chat, equip/unequip, craft orbs, salvage, components, attributes/passives/fishbone, skill slots, waypoints, new instance, town portal, respawn, Endless Spire, NPC dialogue, field-instance list. |
| **Party** | `/api/v1/party` | `GET /me`, `POST /create`, `/invite`, `/respond`, `/leave`, `/kick`, `/warp-to-leader`, `PUT /{partyId}/loot-mode`. |
| **Stash** | `/api/v1/stash`, `/api/v1/instances/{id}/stash/*` | Read shared account stash; deposit and withdraw items. |
| **Marketplace** | `/api/v1/market`, `/api/v1/instances/{id}/market/*` | Browse listings, view payouts, list/buy/cancel items, claim payouts. |
| **Leaderboard** | `GET /api/v1/leaderboard` | Ranked player progression (`sort=level` / `sort=spire`). |
| **Admin Ops** | `/api/v1/admin` | Maintenance gates, live events, deep health telemetry, and operator controls. |
| **SignalR Hub** | `/hubs/game` | Real-time gameplay loop, movement/skill casts, `QuickInteract`, `SetPaused`, `Respawn`, snapshots, party & chat events. |

---

## Testing, Validation & Build Gates

Run the verification suite before opening a PR (see `.project-rule.md` §4):

```bash
# 1. Unit, contract & regression tests (use -c Release if Debug Rpg.Api is running)
dotnet test tests/Rpg.Tests/Rpg.Tests.csproj -c Release --verbosity minimal

# 2. Content catalog validation (L1-L4) & PerfProbe baseline
dotnet run --project src/Rpg.Simulator -c Release -- --validate --perf-probe --compare

# 3. Architecture boundary & hard-zero guard
pwsh -NoProfile -File tools/arch-guard.ps1

# 4. Web client unit tests (incl. CSS design-system gate), type-check & build
npm --prefix web-client test && npm --prefix web-client run build

# 5. Verify shipped assets against assets/asset_manifest.json
python tools/generate_original_assets.py --verify

# 6. Regenerate TypeScript API contracts after changing Rpg.Api endpoints
npm --prefix web-client run gen:api
```

---

## Asset Pipeline & Originality Policy

- All textures, sprites, icons, tilesets, UI frames, audio effects, component definitions, and lore shipped in this repository are **100% original work**.
- `AssetManifestPipeline` (`src/Rpg.Content/Assets/`) invokes `ProceduralAssetExporter` with `overwriteExisting: false`, protecting curated artwork under `assets/` from being overwritten during manifest regeneration.
- Third-party game assets, external install paths, proprietary archive/record formats, and third-party proper nouns are strictly prohibited outside comparative design research tables in `docs/`. See [`.project-rule.md`](.project-rule.md) for the complete policy and IP grep gate.

---

## Design Specifications & Contributing

- **Authoritative Design Index**: [`docs/00_Index_and_Decision_Log.md`](docs/00_Index_and_Decision_Log.md) — specs `00`–`27` plus decision logs.
- **Canonical Lore & Economy**: [`docs/27_Canonical_Ash_Lore_and_Flame_Crystal_Economy.md`](docs/27_Canonical_Ash_Lore_and_Flame_Crystal_Economy.md).
- **Engineering Rules & UI Standard**: [`.project-rule.md`](.project-rule.md) — architecture boundaries, determinism rules, verification gates, and ARPG UI design tokens.
- **Commit Convention**: Follow **Conventional Commits** (`<type>(<scope>): <imperative lowercase English subject>`) with explicit targeted staging (`git add <paths>`). Never commit `bin/`, `obj/`, `.godot/`, `web-client/node_modules/`, `web-client/dist/`, `web-client/.vite/`, `*.tsbuildinfo`, or `*.db*`.

---

## License

This project is licensed under the **MIT License** — see [`LICENSE`](LICENSE) for details.
