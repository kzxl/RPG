using System.Numerics;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.World;

namespace Rpg.Application.Session;

public sealed partial class GameSessionController
{
    public bool IsTrueStarterMode { get; private set; }
    public bool IntroSupplyCacheOpened { get; private set; }
    private readonly Dictionary<string, HashSet<Guid>> _ambushGuardianIds = [];

    /// <summary>
    /// Starts a fresh expedition either as a true Level 1 starter in Prologue `AR01`
    /// or as a Level 24 sandbox preview build.
    /// </summary>
    public void StartNewCampaignCharacter(string characterName, string archetype, bool trueLevel1Starter = true)
    {
        string normalizedArchetype = (archetype ?? "ASHWALKER_MALE").Trim().ToUpperInvariant() switch
        {
            "ASHWALKER_MALE" or "MALE" or "ASHWALKER" => "ASHWALKER_MALE",
            "ASHWALKER_FEMALE" or "FEMALE" => "ASHWALKER_FEMALE",
            "ARCANIST" => "ARCANIST",
            "VANGUARD" => "VANGUARD",
            _ => "ASSASSIN"
        };

        Player.Name = string.IsNullOrWhiteSpace(characterName) ? "Ashwalker" : characterName.Trim();
        IsTrueStarterMode = trueLevel1Starter;
        IntroSupplyCacheOpened = false;

        foreach (var slot in Equipment.EquippedItems.Keys.ToList())
        {
            Equipment.Unequip(slot, Player);
        }
        foreach (var id in Inventory.Items.Select(p => p.Item.InstanceId).ToList())
        {
            Inventory.RemoveItem(id);
        }
        foreach (var id in Inventory.OverflowItems.Select(o => o.InstanceId).ToList())
        {
            Inventory.RemoveItem(id);
        }

        PassiveTree.RestoreAllocated([], Player);
        Progression.RestoreState(1, 0, 0, 10, 10, 10, Player);
        DoTs.ClearTarget(Player.Id);
        Player.SetStatusModifiers([]);
        FlaskCooldownUntil.Clear();
        RefillAllFlaskCharges();
        TownReturnAreaId = null;
        TownReturnPosition = null;
        LastTownAreaId = null;
        UnlockedLoreIds.Clear();
        UnlockedWaypointIds.Clear();
        FlameDustBalance = 0;
        LastTalkedNpcId = null;
        BestiaryMastery.RestoreKillCounts(null);
        MaterialMastery.RestoreXp(null);
        UnlockedCraftingBlueprints.Clear();
        SpireRun.Reset();
        ActiveSpireFloor = null;
        IsCurrentSpireFloorCleared = false;
        ActiveBossChoreographer = null;
        ActiveRarePacks.Clear();
        _announcedBossAggroIds.Clear();
        _transitionAddIds.Clear();
        _enragedBossIds.Clear();
        _ambushGuardianIds.Clear();
        WorldMap.ResetCampaignProgress(initialTierUnlocked: 1);
        SeedStarterCraftingResources();

        if (!trueLevel1Starter)
        {
            PrepareRichPreviewState("AR01", normalizedArchetype, bossPhaseTarget: 1);
            IsTrueStarterMode = false;
            return;
        }

        ActiveBuildArchetype = normalizedArchetype;
        Progression.UnlockedSkillIds.Clear();
        Progression.UnlockedSupportIds.Clear();
        SkillBar.Clear();

        var affixes = Catalog.AffixPool;
        if (normalizedArchetype is "ASHWALKER_MALE" or "ASHWALKER_FEMALE")
        {
            // Classless Ashwalker (D-I03): everyone starts equal with Fallglass starter Skill Gems & 1 Support Lens.
            Progression.UnlockedSkillIds.AddRange(["SKL001", "SKL004", "SKL006"]);
            Progression.UnlockedSupportIds.Add("SUP001");
            Equipment.TryEquip(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE003"], ItemRarity.Magic, 1, affixes, Rng), Player, Events);
            Equipment.TryEquip(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE010"], ItemRarity.Common, 1, affixes, Rng), Player, Events);
            SkillBar[1] = ("SKL001", ["SUP001"]);
            SkillBar[2] = ("SKL006", []);
            SkillBar[3] = ("SKL004", []);
        }
        else if (normalizedArchetype == "ARCANIST")
        {
            Progression.UnlockedSkillIds.AddRange(["SKL001", "SKL002"]);
            Progression.UnlockedSupportIds.Add("SUP001");
            Equipment.TryEquip(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE001"], ItemRarity.Magic, 1, affixes, Rng), Player, Events);
            Equipment.TryEquip(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE007"], ItemRarity.Common, 1, affixes, Rng), Player, Events);
            SkillBar[1] = ("SKL001", ["SUP001"]);
            SkillBar[2] = ("SKL002", []);
        }
        else if (normalizedArchetype == "VANGUARD")
        {
            Progression.UnlockedSkillIds.AddRange(["SKL005", "SKL003"]);
            Progression.UnlockedSupportIds.Add("SUP001");
            Equipment.TryEquip(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE003"], ItemRarity.Magic, 1, affixes, Rng), Player, Events);
            Equipment.TryEquip(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE006"], ItemRarity.Common, 1, affixes, Rng), Player, Events);
            SkillBar[1] = ("SKL005", ["SUP001"]);
            SkillBar[2] = ("SKL003", []);
        }
        else
        {
            Progression.UnlockedSkillIds.AddRange(["SKL004", "SKL006"]);
            Progression.UnlockedSupportIds.Add("SUP006");
            Equipment.TryEquip(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE004"], ItemRarity.Magic, 1, affixes, Rng), Player, Events);
            Equipment.TryEquip(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE013"], ItemRarity.Common, 1, affixes, Rng), Player, Events);
            SkillBar[1] = ("SKL004", ["SUP006"]);
            SkillBar[2] = ("SKL006", []);
        }

        UnlockedWaypointIds.Add("AR01");
        EnterArea("AR01", tier: 1);
        Player.RestoreFullResources();
        LastStatusToast = $"Started Lv.1 {ActiveBuildArchetype} expedition in Ashen Fields (AR01).";
    }

    /// <summary>Handles clicking signature interactive stations in Prologue `AR01` and Safe Hub `AR04`.</summary>
    public bool TryInteractWorldObjectAt(Vector2 worldPos, out string? navigateScreen, float radiusMeters = 2.6f)
    {
        navigateScreen = null;
        string? areaId = WorldMap.CurrentArea?.Id;
        float rSq = radiusMeters * radiusMeters;

        if (areaId == "AR01" && !IntroSupplyCacheOpened)
        {
            var cachePos = new Vector2(6f, 2f);
            if (Vector2.DistanceSquared(worldPos, cachePos) <= rSq)
            {
                IntroSupplyCacheOpened = true;
                UnlockManualLore("LRE013");
                Events.Publish(new Rpg.Core.Events.CombatEvent(Rpg.Core.Events.CombatEventKind.PropInteracted, Player.Id, Guid.Empty, RefId: "SUPPLY_CACHE"));
                foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.InteractProp, "SUPPLY_CACHE", 1, playerLevel: Progression.Level))
                    ApplyQuestRewards(grant);
                var affixes = Catalog.AffixPool;
                var armor = AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE010"], ItemRarity.Rare, 2, affixes, Rng);
                var charm = AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE019"], ItemRarity.Magic, 2, affixes, Rng);
                GroundLoot.Add(new GroundLootEntry(armor, cachePos + new Vector2(0.8f, 0.3f)));
                GroundLoot.Add(new GroundLootEntry(charm, cachePos + new Vector2(-0.8f, 0.5f)));
                Progression.GrantExperience(60, Player, Events);
                RecordAudioVfx("SFX_LOOT_DROP");
                LastStatusToast = "Opened Wayfarer Supply Cache! Starter gear dropped.";
                return true;
            }
        }
        else if (IsTownArea(areaId))
        {
            if (Vector2.DistanceSquared(worldPos, new Vector2(-2.2f, 3.8f)) <= rSq)
            {
                ActivateHubWellspring();
                return true;
            }

            if (Vector2.DistanceSquared(worldPos, new Vector2(-0.8f, -5.2f)) <= rSq)
            {
                navigateScreen = "Inventory";
                LastStatusToast = "Opened Caravan Stash & Equipment.";
                return true;
            }

            if (Vector2.DistanceSquared(worldPos, new Vector2(2.4f, -5.4f)) <= rSq)
            {
                navigateScreen = "Stash";
                LastStatusToast = "Opened Account Shared Vault.";
                return true;
            }

            if (Vector2.DistanceSquared(worldPos, new Vector2(5.4f, -2.4f)) <= rSq)
            {
                navigateScreen = "Crucible";
                LastStatusToast = "Opened Ash Crucible.";
                return true;
            }

            if (Vector2.DistanceSquared(worldPos, new Vector2(5.2f, 3.2f)) <= rSq)
            {
                if (!string.IsNullOrWhiteSpace(areaId)) UnlockedWaypointIds.Add(areaId);
                UnlockedWaypointIds.UnionWith(["AR04", "AR05"]);
                if (WorldMap.CompletedActIds.Contains("ACT01")) UnlockedWaypointIds.UnionWith(["AR15", "AR02"]);
                if (WorldMap.CompletedActIds.Contains("ACT02")) UnlockedWaypointIds.UnionWith(["AR16", "AR08"]);
                if (WorldMap.CompletedActIds.Contains("ACT03")) UnlockedWaypointIds.Add("AR09");
                navigateScreen = "Map";
                string townName = !string.IsNullOrWhiteSpace(areaId) && Catalog.Maps.TryGetValue(areaId, out var tm)
                    ? Loc.Key(tm.Name)
                    : "Hearthfall";
                LastStatusToast = $"Activated {townName} Waygate Obelisk.";
                return true;
            }
        }

        // Procedural Map Interactive Objects: Secret Walls, Desecrated Devotion Shrines, Treasure Troves
        if (WorldMap.CurrentMapInstance is { } mapInst)
        {
            if (mapInst.TryBreakSecretWallAt(worldPos, radiusMeters + 0.6f))
            {
                RecordAudioVfx("SFX_HIT_PHYS");
                LastStatusToast = "Collapsed secret ruin wall! Hidden chamber revealed.";
                return true;
            }

            var targetObj = mapInst.Interactives.FirstOrDefault(o =>
                o.Kind != MapInteractiveKind.SecretBarrier &&
                !o.IsActivated &&
                Vector2.DistanceSquared(o.Position, worldPos) <= rSq);
            if (targetObj != null)
            {
                return ActivateProceduralInteractive(targetObj);
            }
            if (areaId == "AR01" && IntroSupplyCacheOpened && Vector2.DistanceSquared(worldPos, new Vector2(6f, 2f)) <= 1.5f * 1.5f)
            {
                return false;
            }
            float brRSq = MathF.Min(rSq, 1.6f * 1.6f);
            var breakable = mapInst.Breakables.FirstOrDefault(b => !b.IsBroken && Vector2.DistanceSquared(b.Position, worldPos) <= brRSq);
            if (breakable != null && ShatterBreakable(breakable))
            {
                BumpBuildVersion();
                return true;
            }
        }

        return false;
    }

    private void ActivateHubWellspring()
    {
        DoTs.ClearTarget(Player.Id);
        Player.SetStatusModifiers([]);
        Player.RestoreFullResources();
        FlaskCooldownUntil.Clear();
        RefillAllFlaskCharges();
        RecordAudioVfx("SFX_LEVEL_UP");
        string townLabel = WorldMap.CurrentArea != null ? Loc.Key(WorldMap.CurrentArea.Name) : "Sanctuary";
        LastStatusToast = $"{townLabel} Wellspring: Vitals restored & Flasks recharged.";
    }

    public bool TryInteractById(string interactiveId, out string? navigateScreen, float playerRangeMeters = RuntimeConfig.WorldInteractRangeMeters + 0.6f)
    {
        navigateScreen = null;
        if (string.IsNullOrWhiteSpace(interactiveId)) return false;

        string areaId = WorldMap.CurrentArea?.Id ?? string.Empty;
        Vector2? targetPos = interactiveId switch
        {
            "AR01_CACHE" when areaId == "AR01" && !IntroSupplyCacheOpened => new Vector2(6f, 2f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_WELL", StringComparison.OrdinalIgnoreCase) => new Vector2(-2.2f, 3.8f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_STASH", StringComparison.OrdinalIgnoreCase) => new Vector2(-0.8f, -5.2f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_VAULT", StringComparison.OrdinalIgnoreCase) => new Vector2(2.4f, -5.4f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_CRUCIBLE", StringComparison.OrdinalIgnoreCase) => new Vector2(5.4f, -2.4f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_OBELISK", StringComparison.OrdinalIgnoreCase) => new Vector2(5.2f, 3.2f),
            _ => WorldMap.CurrentMapInstance?.Interactives.FirstOrDefault(o => !o.IsActivated && o.Id.Equals(interactiveId, StringComparison.OrdinalIgnoreCase))?.Position
        };

        if (!targetPos.HasValue)
        {
            LastStatusToast = "Object is no longer available.";
            return false;
        }

        float distSq = Vector2.DistanceSquared(Player.Position, targetPos.Value);
        if (distSq > playerRangeMeters * playerRangeMeters)
        {
            MoveTargetWorld = targetPos.Value;
            LastStatusToast = "Moving closer to interact...";
            return false;
        }

        return TryInteractWorldObjectAt(targetPos.Value, out navigateScreen, radiusMeters: 1.5f);
    }

    public bool TryReturnToHub()
    {
        string curArea = WorldMap.CurrentArea?.Id ?? "AR01";
        string targetTown = ResolveTownForArea(curArea);
        if (!UnlockedWaypointIds.Contains(targetTown)) targetTown = "AR04";
        if (!UnlockedWaypointIds.Contains(targetTown)) return false;
        string townName = Catalog.Maps.TryGetValue(targetTown, out var tm) ? Loc.Key(tm.Name) : "Town";
        if (IsTownArea(curArea))
        {
            LastStatusToast = $"Already in {townName}.";
            return false;
        }

        TownReturnAreaId = curArea;
        TownReturnPosition = Player.Position;
        TownReturnFieldZoneId = ActiveFieldZoneId;
        EnterArea(targetTown, WorldMap.CurrentEndgameTier);
        LastStatusToast = $"Opened Town Portal to {townName}.";
        return true;
    }

    public bool TryReturnFromHubPortal()
    {
        string curArea = WorldMap.CurrentArea?.Id ?? "AR01";
        if (!IsTownArea(curArea) || string.IsNullOrWhiteSpace(TownReturnAreaId))
        {
            LastStatusToast = "No active return portal.";
            return false;
        }

        string destArea = TownReturnAreaId;
        var destPos = TownReturnPosition;
        TownReturnAreaId = null;
        TownReturnPosition = null;
        ActiveFieldZoneId = TownReturnFieldZoneId;
        TownReturnFieldZoneId = null;
        EnterArea(destArea, WorldMap.CurrentEndgameTier);
        if (destPos.HasValue)
        {
            Player.Position = ResolveMapMovement(Player.Position, destPos.Value);
            WorldMap.CurrentMapInstance?.RevealAround(Player.Position);
        }
        LastStatusToast = $"Returned via Town Portal to {destArea}.";
        return true;
    }

    private bool ActivateProceduralInteractive(MapInteractiveObject obj)
    {
        if (obj.Kind == MapInteractiveKind.AmbushBeacon)
        {
            if (obj.IsActivated) return false;
            if (!obj.GuardingWaveSpawned)
            {
                obj.GuardingWaveSpawned = true;
                var spawnedIds = new HashSet<Guid>();
                var monsters = Catalog.FrozenMonsters.Values;
                var normalTemplates = monsters.Where(m => m.Kind == Rpg.Core.Stats.CombatantKind.NormalMonster).ToList();
                var leaderTemplate = normalTemplates.Count > 0 ? normalTemplates[Rng.NextInt(0, normalTemplates.Count)] : monsters.First(m => m.Kind != Rpg.Core.Stats.CombatantKind.Boss);
                int level = Math.Max(1, WorldMap.EffectiveMonsterLevel);
                var mapMods = WorldMap.BuildSummedMonsterModifiers();
                for (int i = 0; i < 3; i++)
                {
                    float angle = i * (MathF.Tau / 3f);
                    var candidate = obj.Position + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 2.8f;
                    var spawn = WorldMap.CurrentMapInstance?.FindNearestWalkablePosition(candidate) ?? candidate;
                    var modPool = Catalog.MonsterModPool;
                    var mods = i == 0 && modPool.Count > 0 ? new[] { modPool[Rng.NextInt(0, modPool.Count)] } : null;
                    var escort = MonsterEntity.CreateScaled(leaderTemplate, level, spawn, Rng.NextInt(10000, int.MaxValue), mapMods, mods, i == 0 ? MonsterRarity.Magic : MonsterRarity.Normal);
                    ActiveMonsters.Add(escort);
                    spawnedIds.Add(escort.Combatant.Id);
                }
                var rareCandidate = obj.Position + new Vector2(0f, 2.8f);
                var rareSpawn = WorldMap.CurrentMapInstance?.FindNearestWalkablePosition(rareCandidate) ?? rareCandidate;
                var rarePack = RareAffixPackRoller.RollPack(Catalog.MonsterModPool, Rng, 2);
                var leader = MonsterEntity.CreateScaled(leaderTemplate, level, rareSpawn, Rng.NextInt(10000, int.MaxValue), mapMods, rarePack.SelectedMods, MonsterRarity.Rare, rarePack);
                ActiveMonsters.Add(leader);
                spawnedIds.Add(leader.Combatant.Id);
                ActiveRarePacks[leader.Combatant.Id] = rarePack;
                _ambushGuardianIds[obj.Id] = spawnedIds;
                RecordAudioVfx("SFX_BOSS_PHASE");
                LastStatusToast = "Ambush awakened! Slay the guardians to claim the cache.";
                return true;
            }
            if (_ambushGuardianIds.TryGetValue(obj.Id, out var guardianIds) &&
                ActiveMonsters.Any(m => m.Combatant.IsAlive && guardianIds.Contains(m.Combatant.Id)))
            {
                LastStatusToast = "Defeat the ambush guardians first!";
                return false;
            }
            obj.IsActivated = true;
            _ambushGuardianIds.Remove(obj.Id);
            FlameDustBalance += Rng.NextInt(45, 76);
            GrantRandomOrbAndComponent(orbCount: 1, componentCount: 1);
            var ambushBases = Catalog.BaseItemPool;
            if (ambushBases.Count > 0)
            {
                GroundLoot.Add(new GroundLootEntry(AffixAndLootGenerator.GenerateItem(ambushBases[Rng.NextInt(0, ambushBases.Count)], ItemRarity.Rare, Math.Max(1, WorldMap.MinimumLootItemLevel), Catalog.AffixPool, Rng), obj.Position + new Vector2(0.8f, 0.4f)));
            }
            Progression.GrantExperience(100, Player, Events);
            BumpBuildVersion(); RecordAudioVfx("SFX_LEVEL_UP");
            LastStatusToast = "Ambush cleared! Claimed cache and Flame Dust.";
            return true;
        }
        if (obj.Kind == MapInteractiveKind.ResourceNode)
            return TryInteractResourceNode(obj);
        if (obj.Kind == MapInteractiveKind.RareResourceVein)
            return TryInteractRareResourceVein(obj);
        if (obj.Kind == MapInteractiveKind.FlameVein)
        {
            obj.IsActivated = true;
            FlameDustBalance += Rng.NextInt(15, 36);
            string material = Rng.NextInt(0, 2) == 0 ? "MAT_FALLGLASSDUST" : "MAT_IRONSHARD";
            ComponentStash[material] = ComponentStash.GetValueOrDefault(material) + 1;
            BumpBuildVersion(); RecordAudioVfx("SFX_LOOT_DROP"); LastStatusToast = $"Flame Vein gathered: +{material}.";
            return true;
        }
        if (obj.Kind == MapInteractiveKind.HealingWell)
        {
            obj.IsActivated = true; DoTs.ClearTarget(Player.Id); Player.RestoreFullResources(); FlaskCooldownUntil.Clear(); RefillAllFlaskCharges();
            RecordAudioVfx("SFX_LEVEL_UP"); LastStatusToast = "Healing Well restored your resources and flasks.";
            return true;
        }
        var affixes = Catalog.AffixPool;
        var bases = Catalog.BaseItemPool;

        if (obj.Kind == MapInteractiveKind.DevotionShrine)
        {
            if (obj.IsCorruptedShrine && !obj.GuardingWaveSpawned)
            {
                obj.GuardingWaveSpawned = true;
                var monsters = Catalog.GetCombinedMonsters();
                var guardTemplate = monsters.TryGetValue("MON004", out var elite) ? elite : monsters["MON001"];
                int lvl = Math.Max(1, WorldMap.EffectiveMonsterLevel);
                var mapMods = WorldMap.BuildSummedMonsterModifiers();
                for (int i = 0; i < 3; i++)
                {
                    float ang = i * (MathF.Tau / 3f);
                    var offset = new Vector2(MathF.Cos(ang) * 2.4f, MathF.Sin(ang) * 2.4f);
                    ActiveMonsters.Add(MonsterEntity.CreateScaled(
                        guardTemplate, lvl, obj.Position + offset, 9000 + i, mapMods));
                }
                RecordAudioVfx("SFX_BOSS_PHASE");
                LastStatusToast = "Corrupted Devotion Shrine awakened guardians! Slay them to purify it.";
                return true;
            }

            bool guardsNearbyAlive = ActiveMonsters.Any(m =>
                m.Combatant.IsAlive &&
                Vector2.DistanceSquared(m.Combatant.Position, obj.Position) <= 100f);
            if (obj.IsCorruptedShrine && guardsNearbyAlive)
            {
                LastStatusToast = "Defeat nearby Shrine Guardians first to cleanse the Devotion Shrine!";
                return false;
            }

            obj.IsActivated = true;
            if (obj.Id == "SHRINE_HUB_BLESSING" && !StoryFlags.Add("SHRINE_HUB_BLESSING_CLAIMED"))
            {
                Player.RestoreFullResources();
                FlaskCooldownUntil.Clear();
                RefillAllFlaskCharges();
                RecordAudioVfx("SFX_LEVEL_UP");
                LastStatusToast = "Sanctuary Blessing restored vitals and flasks (blessing already claimed).";
                return true;
            }
            bool firstTimeShrine = obj.Id == "SHRINE_HUB_BLESSING" || StoryFlags.Add($"SHRINE_CLAIMED_{obj.Id}");
            bool grantedPoint = false;
            if (firstTimeShrine && Progression.BonusPassivePoints < RuntimeConfig.MaxBonusPassivePoints)
            {
                Progression.GrantBonusPassivePoints(1);
                grantedPoint = true;
            }
            Player.RestoreFullResources();
            GrantRandomOrbAndComponent(orbCount: 2, componentCount: 1);
            var reward = AffixAndLootGenerator.GenerateItem(
                bases[Rng.NextInt(0, bases.Count)], ItemRarity.Rare, Math.Max(1, WorldMap.MinimumLootItemLevel), affixes, Rng);
            GroundLoot.Add(new GroundLootEntry(reward, obj.Position + new Vector2(0.9f, 0.4f)));
            BumpBuildVersion();
            RecordAudioVfx("SFX_LEVEL_UP");
            LastStatusToast = grantedPoint
                ? $"Devotion Shrine cleansed! +1 Devotion Point ({Progression.TotalPassivePointsEarned} total) & +Orbs/Component."
                : "Devotion Shrine cleansed! (Passive point already claimed for this area) +Orbs/Component.";
            return true;
        }

        if (obj.Kind == MapInteractiveKind.TreasureTrove)
        {
            obj.IsActivated = true;
            GrantRandomOrbAndComponent(orbCount: 2, componentCount: 1);
            for (int i = 0; i < 2; i++)
            {
                var rareItem = AffixAndLootGenerator.GenerateItem(
                    bases[Rng.NextInt(0, bases.Count)], ItemRarity.Rare, Math.Max(2, WorldMap.MinimumLootItemLevel + 2), affixes, Rng);
                GroundLoot.Add(new GroundLootEntry(rareItem, obj.Position + new Vector2((i - 0.5f) * 1.1f, 0.4f)));
            }
            Progression.GrantExperience(80, Player, Events);
            RecordAudioVfx("SFX_LOOT_DROP");
            LastStatusToast = "Unlocked Ancient Treasure Trove!";
            return true;
        }

        return false;
    }

    public string GetActiveQuestObjectiveText()
        => Quests.GetTrackedObjectiveText(WorldMap.CurrentArea?.Id ?? "AR01");
}
