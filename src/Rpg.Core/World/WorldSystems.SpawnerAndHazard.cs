using System.Numerics;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;
using Rpg.Core.Status;

namespace Rpg.Core.World;

public readonly record struct MonsterRarityRates(float MagicPackChance, float RareMonsterChance);

public static class MonsterRarityRoller
{
    public static MonsterRarityRates ComputeRates(MapData map, int monsterLevel, int endgameTier = 1, int activeMapModifierCount = 0)
    {
        float magic = map.Kind switch { MapKind.Campaign => RuntimeConfig.MagicPackCampaignBaseRate, MapKind.Dungeon => RuntimeConfig.MagicPackDungeonBaseRate, _ => RuntimeConfig.MagicPackEndgameBaseRate };
        float rare = map.Kind switch { MapKind.Campaign => RuntimeConfig.RareMonsterCampaignBaseRate, MapKind.Dungeon => RuntimeConfig.RareMonsterDungeonBaseRate, _ => RuntimeConfig.RareMonsterEndgameBaseRate };
        magic += Math.Max(0, monsterLevel - 1) * .003f + Math.Max(0, endgameTier - 1) * .02f + Math.Max(0, activeMapModifierCount) * .015f;
        rare += Math.Max(0, monsterLevel - 1) * .0015f + Math.Max(0, endgameTier - 1) * .02f + Math.Max(0, activeMapModifierCount) * .015f;
        return new(Math.Clamp(magic, .10f, RuntimeConfig.MagicPackMaxRate), Math.Clamp(rare, .04f, RuntimeConfig.RareMonsterMaxRate));
    }
    public static MonsterRarity RollRarity(SeededRng rng, MonsterRarityRates rates)
    {
        float roll = rng.NextRange(0f, 1f);
        return roll < rates.RareMonsterChance ? MonsterRarity.Rare : roll < rates.RareMonsterChance + rates.MagicPackChance ? MonsterRarity.Magic : MonsterRarity.Normal;
    }
}

/// <summary>
/// Deterministic budget-controlled wave spawner & 10s OOC game-clock respawn manager (`16` §3, Tests W1–W3, W12).
/// </summary>
public sealed partial class SpawnSystem
{
    public const float MinSpawnDistanceFromPlayerMeters = 8.0f;
    public const int MaxActiveMonsters = 20;
    public static int GetMaxActiveMonsters(MapSizePreset preset) => preset switch { MapSizePreset.Small => RuntimeConfig.MaxActiveMonstersSmall, MapSizePreset.Medium => RuntimeConfig.MaxActiveMonstersMedium, _ => RuntimeConfig.MaxActiveMonstersLarge };
    public const double RespawnDelaySeconds = 10.0;

    private readonly List<MonsterEntity> _activeMonsters = [];
    private readonly List<(MonsterData Template, Vector2 SpawnPos, double DeadAt)> _respawnQueue = [];
    private int _spentBudget;
    private int _activeCap = MaxActiveMonsters;
    private int _nextEntityIdx = 1;

    public IReadOnlyList<MonsterEntity> ActiveMonsters => _activeMonsters;
    public int SpentBudget => _spentBudget;

    public List<MonsterEntity> SpawnInitialAreaWaves(
        MapData map,
        LootTableData spawnTable,
        IReadOnlyDictionary<string, MonsterData> monsters,
        Vector2 playerPosition,
        int monsterLevel,
        SeededRng areaRng,
        IReadOnlyList<Modifier> monsterMapMods,
        IReadOnlyList<MonsterModData> eliteModPool,
        GeneratedMapInstance? mapInstance = null, int endgameTier = 1, int activeMapModifierCount = 0)
    {
        _activeMonsters.Clear();
        _respawnQueue.Clear();
        _spentBudget = 0;

        var points = new List<Vector2>();
        if (mapInstance != null)
        {
            points.AddRange(mapInstance.SpawnAnchors);
            points.AddRange(mapInstance.Rooms.Where(r => !new[] { "Entry", "Preamble", "Secret", "Hub" }.Contains(r.RoomTag, StringComparer.OrdinalIgnoreCase)).Select(r => r.Center));
        }
        points.AddRange(map.SpawnPoints);
        points = points.Where((p, i) => points.Take(i).All(q => Vector2.Distance(p, q) >= 6.5f)).ToList();
        if (points.Count == 0) points.AddRange([new Vector2(18f, 0f), new Vector2(26f, 6f), new Vector2(34f, -4f), new Vector2(44f, 0f)]);
        var rates = MonsterRarityRoller.ComputeRates(map, monsterLevel, endgameTier, activeMapModifierCount);

        int pointCursor = 0;
        int guard = 0;

        int cap = GetMaxActiveMonsters(map.SizePreset);
        _activeCap = cap;
        while (_spentBudget < map.SpawnBudget &&
               _activeMonsters.Count < cap &&
               guard < 200 &&
               spawnTable.Entries.Count > 0)
        {
            guard++;
            var entry = PickWeightedEntry(spawnTable.Entries, areaRng);
            if (!monsters.TryGetValue(entry.RefId, out var tmpl)) continue;
            if (tmpl.Kind == CombatantKind.Boss) continue;
            if (_spentBudget + tmpl.SpawnCost > map.SpawnBudget) break;

            var anchor = points[pointCursor % points.Count];
            pointCursor++;

            // Enforce minimum 8m distance from player (`16` §3.2, Test W1)
            if (Vector2.Distance(anchor, playerPosition) < MinSpawnDistanceFromPlayerMeters)
            {
                var pushDir = anchor == playerPosition ? new Vector2(1f, 0f) : Vector2.Normalize(anchor - playerPosition);
                anchor = playerPosition + pushDir * (MinSpawnDistanceFromPlayerMeters + 2.0f);
            }

            if (tmpl.Kind == CombatantKind.EliteMonster)
            {
                if (!TryFindSpawnPosition(anchor, playerPosition, areaRng, mapInstance, out var elitePos)) continue;
                var rarePack = RareAffixPackRoller.RollPack(eliteModPool, areaRng, 2, tmpl.Tags, monsterLevel);
                var leader = MonsterEntity.CreateScaled(tmpl, monsterLevel, elitePos, _nextEntityIdx++, monsterMapMods, rarePack.SelectedMods, MonsterRarity.Rare, rarePack);
                _activeMonsters.Add(leader);
                _spentBudget += tmpl.SpawnCost;
                SpawnRareEscorts(spawnTable, monsters, elitePos, playerPosition, monsterLevel, areaRng, monsterMapMods, mapInstance, map.SpawnBudget, cap);
                continue;
            }

            var packRarity = MonsterRarityRoller.RollRarity(areaRng, rates);
            if (packRarity == MonsterRarity.Magic)
            {
                int modCount = monsterLevel < 10 ? 1 : 2;
                var magicMods = MonsterModRoller.RollForElite(eliteModPool, areaRng, modCount, tmpl.Tags, monsterLevel);
                int remaining = cap - _activeMonsters.Count;
                if (remaining <= 0) break;
                int packCount = Math.Clamp(areaRng.NextInt(2, 4), Math.Min(2, remaining), remaining);
                for (int i = 0; i < packCount; i++)
                {
                    if (_spentBudget + tmpl.SpawnCost > map.SpawnBudget || _activeMonsters.Count >= cap) break;
                    if (!TryFindSpawnPosition(anchor, playerPosition, areaRng, mapInstance, out var spawnPos)) continue;
                    var entity = MonsterEntity.CreateScaled(tmpl, monsterLevel, spawnPos, _nextEntityIdx++, monsterMapMods, magicMods, MonsterRarity.Magic);
                    _activeMonsters.Add(entity);
                    _spentBudget += tmpl.SpawnCost;
                }
            }
            else if (packRarity == MonsterRarity.Rare)
            {
                if (!TryFindSpawnPosition(anchor, playerPosition, areaRng, mapInstance, out var leaderPos)) continue;
                var rarePack = RareAffixPackRoller.RollPack(eliteModPool, areaRng, monsterLevel >= 15 ? 3 : 2, tmpl.Tags, monsterLevel);
                var leader = MonsterEntity.CreateScaled(tmpl, monsterLevel, leaderPos, _nextEntityIdx++, monsterMapMods, rarePack.SelectedMods, MonsterRarity.Rare, rarePack);
                _activeMonsters.Add(leader);
                _spentBudget += tmpl.SpawnCost;
                SpawnRareEscorts(spawnTable, monsters, leaderPos, playerPosition, monsterLevel, areaRng, monsterMapMods, mapInstance, map.SpawnBudget, cap);
            }
            else
            {
                int packCount = Math.Clamp(areaRng.NextInt(entry.MinCount, entry.MaxCount + 1), 1, cap - _activeMonsters.Count);
                for (int i = 0; i < packCount; i++)
                {
                    if (_spentBudget + tmpl.SpawnCost > map.SpawnBudget || _activeMonsters.Count >= cap) break;
                    if (!TryFindSpawnPosition(anchor, playerPosition, areaRng, mapInstance, out var spawnPos)) continue;
                    var entity = MonsterEntity.CreateScaled(tmpl, monsterLevel, spawnPos, _nextEntityIdx++, monsterMapMods, rarityOverride: MonsterRarity.Normal);
                    _activeMonsters.Add(entity);
                    _spentBudget += tmpl.SpawnCost;
                }
            }
        }

        // Pity floor on non-Hub combat maps so players always encounter varied rarities
        ApplyRarityPityFloors(map, monsterLevel, areaRng, monsterMapMods, eliteModPool);

        // Boss funded separately (`16` §3.1) — always spawn, snapping to nearest walkable tile if needed
        if (!string.IsNullOrEmpty(map.BossId) && monsters.TryGetValue(map.BossId, out var bossData))
        {
            var bossRoom = mapInstance?.Rooms.LastOrDefault(r => string.Equals(r.RoomTag, "Boss", StringComparison.OrdinalIgnoreCase));
            var bossPos = bossRoom?.Center ?? points[^1];
            if (Vector2.Distance(bossPos, playerPosition) < MinSpawnDistanceFromPlayerMeters)
            {
                bossPos = playerPosition + new Vector2(16f, 0f);
            }
            if (mapInstance != null)
            {
                var snapped = mapInstance.FindNearestWalkablePosition(bossPos, 8f);
                if (Vector2.Distance(snapped, playerPosition) >= MinSpawnDistanceFromPlayerMeters)
                {
                    bossPos = snapped;
                }
            }
            var modsForBoss = map.MapModifiersApplyToBoss ? monsterMapMods : [];
            var bossEntity = MonsterEntity.CreateScaled(bossData, monsterLevel, bossPos, _nextEntityIdx++, modsForBoss);
            _activeMonsters.Add(bossEntity);
        }

        return _activeMonsters.ToList();
    }

    private void SpawnRareEscorts(
        LootTableData spawnTable,
        IReadOnlyDictionary<string, MonsterData> monsters,
        Vector2 leaderPos,
        Vector2 playerPosition,
        int monsterLevel,
        SeededRng areaRng,
        IReadOnlyList<Modifier> monsterMapMods,
        GeneratedMapInstance? mapInstance,
        int spawnBudget,
        int cap)
    {
        var escortTemplate = spawnTable.Entries
            .Select(e => monsters.TryGetValue(e.RefId, out var m) ? m : null)
            .FirstOrDefault(m => m is { Kind: CombatantKind.NormalMonster });
        if (escortTemplate == null) return;

        int escortCount = areaRng.NextInt(1, 3);
        for (int i = 0; i < escortCount; i++)
        {
            if (_spentBudget + escortTemplate.SpawnCost > spawnBudget || _activeMonsters.Count >= cap) break;
            if (!TryFindSpawnPosition(leaderPos, playerPosition, areaRng, mapInstance, out var escortPos)) continue;
            var escort = MonsterEntity.CreateScaled(escortTemplate, monsterLevel, escortPos, _nextEntityIdx++, monsterMapMods, rarityOverride: MonsterRarity.Normal);
            _activeMonsters.Add(escort);
            _spentBudget += escortTemplate.SpawnCost;
        }
    }

    private bool TryFindSpawnPosition(
        Vector2 anchor,
        Vector2 playerPosition,
        SeededRng rng,
        GeneratedMapInstance? mapInstance,
        out Vector2 resolved)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            Vector2 offset = attempt == 0
                ? new(rng.NextRange(-1.5f, 1.5f), rng.NextRange(-1.5f, 1.5f))
                : new(MathF.Cos(attempt * (MathF.Tau / 5f)) * (1.8f + attempt * 0.6f),
                      MathF.Sin(attempt * (MathF.Tau / 5f)) * (1.8f + attempt * 0.6f));
            Vector2 candidate = anchor + offset;
            if (Vector2.Distance(candidate, playerPosition) < MinSpawnDistanceFromPlayerMeters)
            {
                var dir = candidate == playerPosition ? Vector2.UnitX : Vector2.Normalize(candidate - playerPosition);
                candidate = playerPosition + dir * MinSpawnDistanceFromPlayerMeters;
            }
            if (mapInstance != null && !mapInstance.IsFootprintWalkable(candidate))
            {
                candidate = mapInstance.FindNearestWalkablePosition(candidate, 4f);
            }
            if (Vector2.Distance(candidate, playerPosition) < MinSpawnDistanceFromPlayerMeters) continue;
            if (mapInstance != null && !mapInstance.IsFootprintWalkable(candidate)) continue;
            if (_activeMonsters.Any(m => Vector2.Distance(m.SpawnPosition, candidate) < RuntimeConfig.MinMonsterSpawnSeparationMeters)) continue;
            resolved = candidate;
            return true;
        }

        resolved = default;
        return false;
    }

    private void ApplyRarityPityFloors(
        MapData map,
        int monsterLevel,
        SeededRng areaRng,
        IReadOnlyList<Modifier> monsterMapMods,
        IReadOnlyList<MonsterModData> eliteModPool)
    {
        if (map.Layout == MapLayoutKey.Hub || map.SpawnBudget < 25) return;

        bool hasMagic = _activeMonsters.Any(m => m.Rarity == MonsterRarity.Magic);
        if (!hasMagic)
        {
            var normalIdx = _activeMonsters.FindIndex(m => m.Template.Kind == CombatantKind.NormalMonster && m.Rarity == MonsterRarity.Normal);
            if (normalIdx >= 0)
            {
                var seedMob = _activeMonsters[normalIdx];
                var magicMods = MonsterModRoller.RollForElite(eliteModPool, areaRng, 1, seedMob.Template.Tags, monsterLevel);
                var candidates = Enumerable.Range(0, _activeMonsters.Count)
                    .Where(idx => _activeMonsters[idx].Template.Kind == CombatantKind.NormalMonster && _activeMonsters[idx].Rarity == MonsterRarity.Normal)
                    .OrderBy(idx => Vector2.DistanceSquared(_activeMonsters[idx].SpawnPosition, seedMob.SpawnPosition))
                    .Take(2)
                    .ToList();
                foreach (int idx in candidates)
                {
                    var old = _activeMonsters[idx];
                    _activeMonsters[idx] = MonsterEntity.CreateScaled(old.Template, monsterLevel, old.SpawnPosition, old.EntityIndex, monsterMapMods, magicMods, MonsterRarity.Magic);
                }
            }
        }

        if (map.SpawnBudget >= 50 && !_activeMonsters.Any(m => m.Rarity == MonsterRarity.Rare))
        {
            int normalIdx = _activeMonsters.FindIndex(m => m.Template.Kind == CombatantKind.NormalMonster && m.Rarity == MonsterRarity.Normal);
            if (normalIdx >= 0)
            {
                var old = _activeMonsters[normalIdx];
                var rarePack = RareAffixPackRoller.RollPack(eliteModPool, areaRng, monsterLevel >= 15 ? 3 : 2, old.Template.Tags, monsterLevel);
                _activeMonsters[normalIdx] = MonsterEntity.CreateScaled(old.Template, monsterLevel, old.SpawnPosition, old.EntityIndex, monsterMapMods, rarePack.SelectedMods, MonsterRarity.Rare, rarePack);
            }
        }
    }

    public void OnMonsterKilled(MonsterEntity entity, GameClock clock)
    {
        if (entity.Template.Kind == CombatantKind.Boss) return;
        _spentBudget = Math.Max(0, _spentBudget - entity.Template.SpawnCost);
        _respawnQueue.Add((entity.Template, entity.SpawnPosition, clock.ElapsedSeconds));
    }

    public List<MonsterEntity> TickRespawns(
        GameClock clock,
        Combatant player,
        int monsterLevel,
        IReadOnlyList<Modifier> monsterMapMods,
        GeneratedMapInstance? mapInstance = null, IReadOnlyList<MonsterModData>? eliteModPool = null, SeededRng? rng = null)
    {
        var spawned = new List<MonsterEntity>();
        if (clock.IsPaused || player.InCombat(clock.ElapsedSeconds)) return spawned;

        for (int i = _respawnQueue.Count - 1; i >= 0; i--)
        {
            var item = _respawnQueue[i];
            if ((clock.ElapsedSeconds - item.DeadAt) >= RespawnDelaySeconds &&
                _activeMonsters.Count(m => m.Combatant.IsAlive) < _activeCap)
            {
                var spawnPos = item.SpawnPos;
                if (mapInstance != null && !mapInstance.IsFootprintWalkable(spawnPos))
                {
                    spawnPos = mapInstance.FindNearestWalkablePosition(spawnPos, 3f);
                    if (!mapInstance.IsFootprintWalkable(spawnPos)) continue;
                }
                _respawnQueue.RemoveAt(i);
                var respawned = MonsterEntity.CreateScaled(item.Template, monsterLevel, spawnPos, _nextEntityIdx++, monsterMapMods);
                _activeMonsters.Add(respawned);
                _spentBudget += item.Template.SpawnCost;
                spawned.Add(respawned);
            }
        }

        return spawned;
    }

    private static LootTableEntry PickWeightedEntry(IReadOnlyList<LootTableEntry> entries, SeededRng rng)
    {
        int totalWeight = entries.Sum(e => Math.Max(1, e.Weight));
        int roll = rng.NextInt(0, totalWeight);
        int acc = 0;
        foreach (var e in entries)
        {
            acc += Math.Max(1, e.Weight);
            if (roll < acc) return e;
        }
        return entries[^1];
    }
}

/// <summary>
/// Evaluates environmental hazards `HZ_01`–`HZ_06` deterministically at 60 Hz (`22` §6.4).
/// </summary>
public sealed partial class HazardSystem
{
    public sealed class ActiveHazardZone
    {
        public int ZoneIndex { get; init; }
        public required HazardData Data { get; init; }
        public Vector2 Center { get; init; }

        /// <summary>Unit axis of a line hazard (<see cref="HazardData.LineWidthMeters"/> &gt; 0); ignored by circular hazards.</summary>
        public Vector2 LineAxis { get; init; } = Vector2.UnitX;

        public double CycleElapsed { get; set; }
        public bool IsTelegraphing => CycleElapsed < Data.WindupSeconds;
        public bool IsActive => CycleElapsed >= Data.WindupSeconds && CycleElapsed < Data.WindupSeconds + Data.ActiveSeconds;
    }

    private readonly List<ActiveHazardZone> _zones = [];
    private int _nextZoneIndex;
    private readonly Combatant _scratchSource = new("Hazard", CombatantKind.NormalMonster, 1);
    public IReadOnlyList<ActiveHazardZone> Zones => _zones;

    public void Clear()
    {
        _zones.Clear();
        _nextZoneIndex = 0;
    }

    public void AddDynamicHazard(HazardData hazard, Vector2 center)
    {
        if (_zones.Count >= 16) return;
        _zones.Add(new ActiveHazardZone
        {
            ZoneIndex = _nextZoneIndex++,
            Data = hazard,
            Center = center,
            CycleElapsed = 0.0
        });
    }

    public const float MinHazardDistanceFromEntryMeters = 6f;
    public const float MinHazardDistanceFromBossDoorMeters = 5f;
    private const float PreferredHazardSpacingMeters = 6f;

    public void InitializeAreaHazards(string areaId, IReadOnlyList<HazardData> allHazards, SeededRng rng, GeneratedMapInstance? mapInstance = null)
    {
        _zones.Clear();
        _nextZoneIndex = 0;
        var candidates = mapInstance != null ? CollectHazardCandidates(mapInstance) : null;
        var chosen = new List<Vector2>();
        int idx = 0;
        foreach (var hz in allHazards)
        {
            if (hz.AreaIds.Contains(areaId, StringComparer.OrdinalIgnoreCase))
            {
                Vector2 center = candidates != null
                    ? PickHazardCenter(mapInstance!, candidates, chosen, idx)
                    : new Vector2(12f + idx * 8f, idx % 2 == 0 ? 2f : -2f);
                chosen.Add(center);
                _zones.Add(new ActiveHazardZone
                {
                    ZoneIndex = _nextZoneIndex++,
                    Data = hz,
                    Center = center,
                    LineAxis = idx % 2 == 0 ? Vector2.UnitX : Vector2.UnitY,
                    CycleElapsed = rng.NextRange(0f, 1.0f)
                });
                idx++;
            }
        }
    }

    /// <summary>
    /// Valid hazard anchors in deterministic order: Combat / SideWing / SideAlcove / Alcove room centers, then corridor
    /// spawn anchors (bridges included), then Bridge tile centers; every candidate is walkable, &gt;= 6 m from the entry
    /// and spawn position, and &gt;= 5 m from the boss gate when one exists.
    /// </summary>
    private static List<Vector2> CollectHazardCandidates(GeneratedMapInstance map)
    {
        var raw = new List<Vector2>();
        foreach (var room in map.Rooms)
        {
            if (room.RoomTag is "Combat" or "SideWing" or "SideAlcove" or "Alcove") raw.Add(room.Center + new Vector2(0.5f, 0.5f));
        }
        raw.AddRange(map.SpawnAnchors);
        for (int gx = 0; gx < map.Width; gx++)
        {
            for (int gy = 0; gy < map.Height; gy++)
            {
                if (map.Tiles[gx, gy] == MapTileType.Bridge) raw.Add(map.GridToWorldCenter(gx, gy));
            }
        }

        var bossDoor = map.BossDoorPosition;
        var result = new List<Vector2>(raw.Count);
        foreach (var p in raw)
        {
            if (!ProceduralMapGenerator.IsWalkableTile(map.GetTileAtWorld(p), bossDoorLocked: true)) continue;
            if (Vector2.Distance(p, Vector2.Zero) < MinHazardDistanceFromEntryMeters) continue;
            if (Vector2.Distance(p, map.EntryPortalPosition) < MinHazardDistanceFromEntryMeters) continue;
            if (bossDoor.HasValue && Vector2.Distance(p, bossDoor.Value) < MinHazardDistanceFromBossDoorMeters) continue;
            if (result.Contains(p)) continue;
            result.Add(p);
        }
        return result;
    }

    private static Vector2 PickHazardCenter(GeneratedMapInstance map, List<Vector2> candidates, List<Vector2> chosen, int idx)
    {
        if (candidates.Count > 0)
        {
            // Spread zones: stride through the candidate list and prefer anchors away from already-placed hazards.
            int start = (idx * 3) % candidates.Count;
            for (int k = 0; k < candidates.Count; k++)
            {
                var c = candidates[(start + k) % candidates.Count];
                if (chosen.All(o => Vector2.Distance(o, c) >= PreferredHazardSpacingMeters)) return c;
            }
            return candidates[start];
        }

        // No valid room anchor: push a point along +X until it clears the entry and boss-gate distance rules.
        var bossDoor = map.BossDoorPosition;
        for (float x = map.EntryPortalPosition.X + MinHazardDistanceFromEntryMeters + idx * 4f; x < map.EntryPortalPosition.X + 80f; x += 1f)
        {
            var p = map.FindNearestWalkablePosition(new Vector2(x, map.EntryPortalPosition.Y), 4f, bossDoorLocked: true);
            if (!map.IsPointWalkable(p, bossDoorLocked: true)) continue;
            if (Vector2.Distance(p, Vector2.Zero) < MinHazardDistanceFromEntryMeters) continue;
            if (Vector2.Distance(p, map.EntryPortalPosition) < MinHazardDistanceFromEntryMeters) continue;
            if (bossDoor.HasValue && Vector2.Distance(p, bossDoor.Value) < MinHazardDistanceFromBossDoorMeters) continue;
            return p;
        }
        return map.EntryPortalPosition + new Vector2(MinHazardDistanceFromEntryMeters + 2f + idx * 4f, 0f);
    }

    /// <summary>
    /// Hit test for a hazard zone: circular hazards use <see cref="HazardData.RadiusMeters"/>; line hazards
    /// (<see cref="HazardData.LineWidthMeters"/> &gt; 0) use point-to-segment distance against a segment centered on
    /// <see cref="ActiveHazardZone.Center"/> with half-length <c>RadiusMeters</c> and half-width <c>LineWidthMeters / 2</c>.
    /// </summary>
    public static bool IsPointInsideZone(ActiveHazardZone zone, Vector2 point)
    {
        if (zone.Data.LineWidthMeters > 0f)
        {
            var axis = zone.LineAxis.LengthSquared() > 1e-6f ? Vector2.Normalize(zone.LineAxis) : Vector2.UnitX;
            var a = zone.Center - axis * zone.Data.RadiusMeters;
            var b = zone.Center + axis * zone.Data.RadiusMeters;
            return DistancePointToSegment(point, a, b) <= zone.Data.LineWidthMeters * 0.5f;
        }
        return Vector2.Distance(point, zone.Center) <= zone.Data.RadiusMeters;
    }

    private static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float lenSq = ab.LengthSquared();
        if (lenSq <= 1e-8f) return Vector2.Distance(p, a);
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / lenSq, 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }

    public void Tick(
        float dt,
        GameClock clock,
        Combatant player,
        IReadOnlyDictionary<string, StatusEffectDefinition> statusCatalog,
        DoTManager dots,
        SeededRng rng,
        Action<HazardData, Vector2, float>? onHazardHit = null)
    {
        if (clock.IsPaused || (!player.IsAlive && onHazardHit == null)) return;

        foreach (var zone in _zones)
        {
            zone.CycleElapsed += dt;
            double cycleLen = zone.Data.WindupSeconds + zone.Data.ActiveSeconds + zone.Data.CooldownSeconds;
            if (zone.CycleElapsed >= cycleLen) zone.CycleElapsed -= cycleLen;

            if (!zone.IsActive) continue;

            if (onHazardHit != null)
            {
                onHazardHit(zone.Data, zone.Center, dt);
                continue;
            }

            if (player.IsImmuneToDamage) continue;

            if (!IsPointInsideZone(zone, player.Position)) continue;

            if (zone.Data.TickDpsMaxEhpFraction > 0f)
            {
                float tickDmg = player.Derived.EffectiveHealthPool * zone.Data.TickDpsMaxEhpFraction * dt;
                player.ApplyDamage(tickDmg);
            }
            else if (zone.Data.BaseDamage > 0f)
            {
                _scratchSource.Name = zone.Data.Name;
                _scratchSource.Level = player.Level;
                var res = DamagePipeline.CalculateHit(_scratchSource, player, new HitRequest { BaseDamage = zone.Data.BaseDamage * dt, DamageType = zone.Data.DamageType, IsAttack = false }, rng);
                player.ApplyDamage(res.FinalDamage);
            }

            if (!string.IsNullOrEmpty(zone.Data.StatusId) &&
                statusCatalog.TryGetValue(zone.Data.StatusId, out var statusDef))
            {
                _scratchSource.Name = zone.Data.Name;
                _scratchSource.Level = player.Level;
                dots.ApplyStatus(statusDef, _scratchSource, player, statusDef.BaseDps, clock.ElapsedSeconds, zone.Data.StatusDurationSeconds);
            }
        }
    }
}
