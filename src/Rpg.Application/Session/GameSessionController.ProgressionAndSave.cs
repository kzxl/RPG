using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.Save;
using Rpg.Core.Skills;
using Rpg.Core.Stats;

namespace Rpg.Application.Session;

public sealed partial class GameSessionController
{
    public void ApplyBuildArchetype(string archetypeId)
    {
        ActiveBuildArchetype = archetypeId.Trim().ToUpperInvariant() switch
        {
            "ARCANIST" => "ARCANIST",
            "VANGUARD" => "VANGUARD",
            _ => "ASSASSIN"
        };
        if (ActiveBuildArchetype == "ASSASSIN")
        {
            SkillBar[1] = ("SKL004", ["SUP006", "SUP011"]);
            SkillBar[2] = ("SKL006", ["SUP008", "SUP012"]);
            SkillBar[3] = ("SKL008", ["SUP001", "SUP006"]);
            SkillBar[4] = ("SKL009", ["SUP006", "SUP007"]);
        }
        else if (ActiveBuildArchetype == "VANGUARD")
        {
            SkillBar[1] = ("SKL005", ["SUP001", "SUP011"]);
            SkillBar[2] = ("SKL003", ["SUP004", "SUP008"]);
            SkillBar[3] = ("SKL008", ["SUP001"]);
            SkillBar[4] = ("SKL002", ["SUP011"]);
        }
        else
        {
            SkillBar[1] = ("SKL001", ["SUP001", "SUP002"]);
            SkillBar[2] = ("SKL002", ["SUP011", "SUP012"]);
            SkillBar[3] = ("SKL005", ["SUP002", "SUP011"]);
            SkillBar[4] = ("SKL003", ["SUP004", "SUP008"]);
        }
        foreach (var (skillId, supportIds) in SkillBar.Values)
        {
            if (!Progression.UnlockedSkillIds.Contains(skillId, StringComparer.Ordinal))
                Progression.UnlockedSkillIds.Add(skillId);
            foreach (string supId in supportIds)
            {
                if (!Progression.UnlockedSupportIds.Contains(supId, StringComparer.Ordinal))
                    Progression.UnlockedSupportIds.Add(supId);
            }
        }
        BumpBuildVersion();
        string archKey = $"loc.arch.{ActiveBuildArchetype.ToLowerInvariant()}.name";
        SetStatusToast(
            $"Applied {ActiveBuildArchetype} build preset",
            new Rpg.Application.Contracts.StatusToastDto("toast.build.applied_preset", [new(ActiveBuildArchetype, archKey)]));
    }

    public PassiveAllocationResult AllocatePassive(string nodeId)
    {
        var res = PassiveTree.Allocate(nodeId, Progression, Player);
        if (res.Success)
        {
            BumpBuildVersion();
            Achievements.RecordEvent("PassiveAllocated", nodeId, PassiveTree.AllocatedNodeIds.Count, isAbsoluteMax: true);
        }
        SetStatusToast(res.Message, BuildPassiveResultToast(nodeId, res, isRefund: false, isUndo: false));
        return res;
    }

    public PassiveAllocationResult RefundPassive(string nodeId)
    {
        var res = PassiveTree.RefundWithCascade(nodeId, Player);
        if (res.Success) BumpBuildVersion();
        SetStatusToast(res.Message, BuildPassiveResultToast(nodeId, res, isRefund: true, isUndo: false));
        return res;
    }

    public PassiveAllocationResult UndoLastPassive()
    {
        var res = PassiveTree.UndoLast(Player);
        if (res.Success) BumpBuildVersion();
        SetStatusToast(res.Message, BuildPassiveResultToast(null, res, isRefund: false, isUndo: true));
        return res;
    }

    public FishboneAllocationResult AllocateFishboneNode(string nodeId)
    {
        var res = FishboneTree.Allocate(nodeId, Progression);
        if (res.Success) BumpBuildVersion();
        SetStatusToast(res.Message, BuildFishboneResultToast(nodeId, res, isRefund: false));
        return res;
    }

    public FishboneAllocationResult RefundFishboneNode(string nodeId)
    {
        var res = FishboneTree.RefundNode(nodeId);
        if (res.Success) BumpBuildVersion();
        SetStatusToast(res.Message, BuildFishboneResultToast(nodeId, res, isRefund: true));
        return res;
    }

    public void HandlePlayerRespawnInZone(System.Numerics.Vector2 checkpoint, bool isFullWipe, float safeRadius = 14.0f)
    {
        bool resetBossEncounter = false;

        foreach (var m in ActiveMonsters)
        {
            if (!m.Combatant.IsAlive || m.State == MonsterAiState.Dead) continue;

            if (m.Template.Kind == CombatantKind.Boss)
            {
                if (isFullWipe && WorldMap.CurrentBossController != null &&
                    (WorldMap.CurrentBossController.IsAggroLocked || m.State != MonsterAiState.Idle || m.Combatant.Health < m.Combatant.MaxHealth))
                {
                    WorldMap.CurrentBossController.ResetOnPlayerWipe(m, m.SpawnPosition);
                    resetBossEncounter = true;
                }
                else if (System.Numerics.Vector2.Distance(m.Combatant.Position, checkpoint) < safeRadius)
                {
                    m.Combatant.Position = ResolveSafeCheckpointPushPosition(m.Combatant.Position, checkpoint, safeRadius);
                    m.ResetCooldownsAndThreat();
                    m.PendingSkill = null;
                    m.State = MonsterAiState.Idle;
                }
                continue;
            }

            bool tooCloseToCheckpoint = System.Numerics.Vector2.Distance(m.Combatant.Position, checkpoint) < safeRadius;
            if (tooCloseToCheckpoint)
            {
                m.Combatant.Position = ResolveSafeCheckpointPushPosition(m.Combatant.Position, checkpoint, safeRadius);
            }

            if (isFullWipe || tooCloseToCheckpoint)
            {
                if (m.State == MonsterAiState.Returning)
                {
                    m.Combatant.IsImmuneToDamage = false;
                }
                m.ResetCooldownsAndThreat();
                m.PendingSkill = null;
                m.State = MonsterAiState.Idle;
            }
        }

        if (resetBossEncounter)
        {
            ActiveBossChoreographer?.ResetOnWipe();
            _transitionAddIds.Clear();
            _announcedBossAggroIds.Clear();
        }
    }

    private System.Numerics.Vector2 ResolveSafeCheckpointPushPosition(
        System.Numerics.Vector2 currentPos,
        System.Numerics.Vector2 checkpoint,
        float safeRadius)
    {
        var delta = currentPos - checkpoint;
        var dir = delta.LengthSquared() > 0.0001f
            ? System.Numerics.Vector2.Normalize(delta)
            : System.Numerics.Vector2.UnitX;
        var candidate = checkpoint + dir * safeRadius;

        if (WorldMap.CurrentMapInstance is { } map)
        {
            var walkable = map.FindNearestWalkablePosition(candidate, maxSearchRadius: 6f, bossDoorLocked: WorldMap.IsBossDoorLocked);
            if (map.IsFootprintWalkable(walkable, WorldMap.IsBossDoorLocked) &&
                System.Numerics.Vector2.Distance(walkable, checkpoint) > System.Numerics.Vector2.Distance(currentPos, checkpoint))
            {
                return walkable;
            }
            return currentPos;
        }

        return candidate;
    }

    public void RespawnAtCheckpoint()
    {
        MoveTargetWorld = null;
        SkillExecutor.TryInterruptCast(Player, Clock.ElapsedSeconds);
        DoTs.ClearTarget(Player.Id);
        Player.SetStatusModifiers([]);

        var checkpoint = WorldMap.ActiveCheckpoint;
        HandlePlayerRespawnInZone(checkpoint, isFullWipe: true);

        Player.Position = checkpoint;
        Player.RestoreFullResources();
        GrantRespawnGrace(RespawnGraceDurationSeconds);
        WorldMap.CurrentMapInstance?.RevealAround(Player.Position);
        SetStatusToast(
            "Respawned at area waypoint (20s protection until you move).",
            new Rpg.Application.Contracts.StatusToastDto("toast.player.respawned", [new(((int)RespawnGraceDurationSeconds).ToString())]));
    }

    public (string TargetAreaId, bool MovedToTown, bool WasRevived) PrepareForWorldLogin()
    {
        bool wasDead = !Player.IsAlive;
        MoveTargetWorld = null;
        SkillExecutor.TryInterruptCast(Player, Clock.ElapsedSeconds);
        DoTs.ClearTarget(Player.Id);
        Player.SetStatusModifiers([]);
        ClearRespawnGrace();
        TownReturnAreaId = null;
        TownReturnPosition = null;
        TownReturnFieldZoneId = null;

        string currentArea = WorldMap.CurrentArea?.Id ?? "AR01";
        string? lastTown = ResolveLastVisitedTownAreaId();
        string targetArea = lastTown ?? currentArea;
        bool movedToTown = !string.IsNullOrWhiteSpace(lastTown) &&
                           !string.Equals(currentArea, lastTown, StringComparison.OrdinalIgnoreCase);

        if (!movedToTown && wasDead)
        {
            var checkpoint = WorldMap.ActiveCheckpoint;
            HandlePlayerRespawnInZone(checkpoint, isFullWipe: true);
            Player.Position = checkpoint;
            WorldMap.CurrentMapInstance?.RevealAround(Player.Position);
        }

        Player.RestoreFullResources();
        RefillAllFlaskCharges();
        FlaskCooldownUntil.Clear();
        return (targetArea, movedToTown, wasDead);
    }

    public (bool Success, string AreaId, string Message) RespawnInTown()
    {
        string? targetTown = ResolveLastVisitedTownAreaId();
        if (string.IsNullOrWhiteSpace(targetTown))
        {
            SetStatusToast(
                "Reach a town sanctuary first to respawn in town.",
                new Rpg.Application.Contracts.StatusToastDto("toast.respawn.need_town"));
            return (false, WorldMap.CurrentArea?.Id ?? "AR01", LastStatusToast);
        }

        MoveTargetWorld = null;
        SkillExecutor.TryInterruptCast(Player, Clock.ElapsedSeconds);
        DoTs.ClearTarget(Player.Id);
        Player.SetStatusModifiers([]);
        ClearRespawnGrace();
        TownReturnAreaId = null;
        TownReturnPosition = null;
        TownReturnFieldZoneId = null;

        EnterArea(targetTown, WorldMap.CurrentEndgameTier);
        Player.RestoreFullResources();
        RefillAllFlaskCharges();
        FlaskCooldownUntil.Clear();

        string? townKey = Catalog.Maps.TryGetValue(targetTown, out var tm) ? tm.Name : null;
        string townName = townKey != null ? Rpg.Core.Common.Loc.Key(townKey) : targetTown;
        SetStatusToast(
            $"Respawned in {townName}.",
            new Rpg.Application.Contracts.StatusToastDto("toast.respawn.in_town", [new(townName, townKey)]));
        return (true, targetTown, LastStatusToast);
    }

    /// <summary>Explored fog per zone carried across saves; the current map's fog is merged in on every capture.</summary>
    private readonly Dictionary<string, List<string>> _persistedZoneFog = new(StringComparer.Ordinal);

    public SaveModel CaptureSaveModel()
    {
        var slots = SkillBar.Select(kv => new SavedSkillSlotDto(kv.Key, kv.Value.SkillId, kv.Value.SupportIds.ToList())).ToList();
        var model = SaveManager.CaptureState(
            Player, Progression, PassiveTree, Equipment, Inventory,
            slots, WorldMap, Achievements, UnlockedLoreIds, Rng, Clock, UiScalePercent,
            CurrencyStash, ComponentStash, FishboneTree, StoryFlags, CaptureQuestStates(),
            contentVersion: Catalog.ContentVersion,
            contentHash: string.IsNullOrEmpty(Catalog.ContentHash) ? Catalog.ComputeContentHash() : Catalog.ContentHash,
            previousZoneFog: _persistedZoneFog);
        _persistedZoneFog.Clear();
        foreach (var kv in model.ExploredZoneFog) _persistedZoneFog[kv.Key] = kv.Value.ToList();
        model.UnlockedWaypointIds = UnlockedWaypointIds.OrderBy(x => x, StringComparer.Ordinal).ToList();
        model.LastTownAreaId = LastTownAreaId;
        model.BestiaryKillCounts = BestiaryMastery.ExportKillCounts();
        model.MaterialMasteryXp = MaterialMastery.ExportXp();
        model.Vigor = Vigor;
        model.GatheringMasteryXp = GatheringMastery.ExportXp();
        model.ActiveElixirs = new Dictionary<string, float>(ActiveElixirs, StringComparer.Ordinal);
        model.UnlockedBlueprintIds = UnlockedCraftingBlueprints.OrderBy(x => x, StringComparer.Ordinal).ToList();
        model.HighestSpireFloor = Math.Max(model.HighestSpireFloor, SpireRun.HighestFloorCleared);
        return model;
    }

    public IReadOnlyList<string> LoadFromSaveModel(SaveModel model, string? archetype = null)
    {
        foreach (var slot in Equipment.EquippedItems.Keys.ToList())
            Equipment.Unequip(slot, Player);
        foreach (var id in Inventory.Items.Select(p => p.Item.InstanceId).ToList())
            Inventory.RemoveItem(id);
        foreach (var id in Inventory.OverflowItems.Select(o => o.InstanceId).ToList())
            Inventory.RemoveItem(id);

        Progression.UnlockedSkillIds.Clear();
        Progression.UnlockedSupportIds.Clear();
        PassiveTree.RestoreAllocated([], Player);
        DoTs.ClearTarget(Player.Id);
        Player.SetStatusModifiers([]);
        FlaskCooldownUntil.Clear();

        var warnings = SaveManager.ApplyToRuntime(
            model, Player, Progression, PassiveTree, Equipment, Inventory, WorldMap, Achievements, Clock,
            Catalog.BaseItems, Catalog.Affixes, Catalog.UniqueItems, Catalog.Skills,
            out var restoredSlots, out var restoredRng,
            Catalog.Components, Catalog.MonsterInfrequents, CurrencyStash, ComponentStash, FishboneTree,
            supports: Catalog.Supports);

        SkillBar.Clear();
        foreach (var s in restoredSlots) SkillBar[s.SlotIndex] = (s.SkillId, s.SupportIds);
        UnlockedLoreIds.Clear();
        foreach (var l in model.UnlockedLoreIds) UnlockedLoreIds.Add(l);
        foreach (var supId in model.UnlockedSupportIds)
        {
            if (Catalog.Supports.ContainsKey(supId) && !Progression.UnlockedSupportIds.Contains(supId))
                Progression.UnlockedSupportIds.Add(supId);
        }

        if (!string.IsNullOrWhiteSpace(archetype))
        {
            ActiveBuildArchetype = archetype.Trim().ToUpperInvariant() switch
            {
                "ASHWALKER_MALE" or "MALE" or "ASHWALKER" => "ASHWALKER_MALE",
                "ASHWALKER_FEMALE" or "FEMALE" => "ASHWALKER_FEMALE",
                "ARCANIST" => "ARCANIST",
                "VANGUARD" => "VANGUARD",
                _ => "ASSASSIN"
            };
        }

        RestoreWaypointsFromWorldState(model.CurrentAreaId);
        if (model.UnlockedWaypointIds is { Count: > 0 })
        {
            UnlockedWaypointIds.UnionWith(model.UnlockedWaypointIds);
        }
        LastTownAreaId = !string.IsNullOrWhiteSpace(model.LastTownAreaId) && IsTownArea(model.LastTownAreaId)
            ? model.LastTownAreaId
            : null;
        RestoreQuestStates(model);
        BestiaryMastery.RestoreKillCounts(model.BestiaryKillCounts);
        MaterialMastery.RestoreXp(model.MaterialMasteryXp);
        SetVigorForRestore(model.Vigor <= 0 && model.PlaytimeSeconds <= 0.1 ? VigorConstants.MaxVigor : model.Vigor);
        GatheringMastery.RestoreXp(model.GatheringMasteryXp);
        ActiveElixirs.Clear();
        if (model.ActiveElixirs != null)
        {
            foreach (var (elxId, rem) in model.ActiveElixirs)
            {
                if (rem > 0f && ElixirCatalog.Get(elxId) != null)
                    ActiveElixirs[elxId] = rem;
            }
        }
        SyncElixirModifiers();
        UnlockedCraftingBlueprints.Clear();
        if (model.UnlockedBlueprintIds is { Count: > 0 })
            UnlockedCraftingBlueprints.UnionWith(model.UnlockedBlueprintIds);
        SpireRun.Reset();
        SpireRun.RestoreHighestFloor(model.HighestSpireFloor);
        ActiveSpireFloor = null;
        IsCurrentSpireFloorCleared = false;
        UiScalePercent = model.UiScalePercent;
        Rng = restoredRng;
        _persistedZoneFog.Clear();
        if (model.ExploredZoneFog != null)
        {
            foreach (var kv in model.ExploredZoneFog)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null) _persistedZoneFog[kv.Key] = kv.Value.ToList();
            }
        }
        EnterArea(model.CurrentAreaId, Math.Max(1, WorldMap.HighestTierUnlocked));
        SaveManager.RestoreExploredZoneFog(_persistedZoneFog, WorldMap.CurrentMapInstance);
        Player.RestoreFullResources();
        return warnings;
    }

    public bool AllocateAttribute(string attributeName, int points = 1)
    {
        bool ok = Progression.TryAllocateAttribute(attributeName, points, Player);
        if (ok) BumpBuildVersion();
        string normAttr = (attributeName ?? string.Empty).Trim().ToUpperInvariant();
        string? attrKey = normAttr switch
        {
            "STR" or "STRENGTH" => "loc.stat.strength",
            "DEX" or "DEXTERITY" => "loc.stat.dexterity",
            "INT" or "INTELLIGENCE" => "loc.stat.intelligence",
            _ => null
        };
        if (ok)
        {
            SetStatusToast(
                $"Allocated +{points} {normAttr}.",
                new Rpg.Application.Contracts.StatusToastDto("toast.attr.allocated", [new(points.ToString()), new(normAttr, attrKey)]));
        }
        else
        {
            SetStatusToast(
                $"Cannot allocate {normAttr} (check unspent points).",
                new Rpg.Application.Contracts.StatusToastDto("toast.attr.cannot_allocate", [new(normAttr, attrKey)]));
        }
        return ok;
    }

    public bool AssignSkillBarSlot(int slotIndex, string skillId, IReadOnlyList<string> supportIds)
    {
        if (slotIndex < 1 || slotIndex > Rpg.Core.Common.RuntimeConfig.MaxSkillBarSlots)
        {
            int maxSlots = Rpg.Core.Common.RuntimeConfig.MaxSkillBarSlots;
            SetStatusToast(
                $"Skill slot {slotIndex} out of range (1–{maxSlots}).",
                new Rpg.Application.Contracts.StatusToastDto("toast.skill.slot_out_of_range", [new(slotIndex.ToString()), new(maxSlots.ToString())]));
            return false;
        }
        if (!Catalog.Skills.ContainsKey(skillId) || !Progression.UnlockedSkillIds.Contains(skillId))
        {
            var skArg = Catalog.Skills.TryGetValue(skillId, out var badSk)
                ? new Rpg.Application.Contracts.StatusToastArgDto(Rpg.Core.Common.Loc.Key(badSk.Name), badSk.Name)
                : new Rpg.Application.Contracts.StatusToastArgDto(skillId);
            SetStatusToast(
                $"Skill {skillId} is invalid or not unlocked.",
                new Rpg.Application.Contracts.StatusToastDto("toast.skill.invalid_or_locked", [skArg]));
            return false;
        }
        if (supportIds.Count > Rpg.Core.Common.RuntimeConfig.MaxSkillSockets)
        {
            int maxSup = Rpg.Core.Common.RuntimeConfig.MaxSkillSockets;
            SetStatusToast(
                $"Max {maxSup} supports per skill slot.",
                new Rpg.Application.Contracts.StatusToastDto("toast.skill.max_supports", [new(maxSup.ToString())]));
            return false;
        }
        var cleanSupports = new List<string>(supportIds.Count);
        foreach (string supId in supportIds)
        {
            if (!Catalog.Supports.ContainsKey(supId) || !Progression.UnlockedSupportIds.Contains(supId))
            {
                var supArg = Catalog.Supports.TryGetValue(supId, out var badSup)
                    ? new Rpg.Application.Contracts.StatusToastArgDto(Rpg.Core.Common.Loc.Key(badSup.Name), badSup.Name)
                    : new Rpg.Application.Contracts.StatusToastArgDto(supId);
                SetStatusToast(
                    $"Support {supId} is invalid or not unlocked.",
                    new Rpg.Application.Contracts.StatusToastDto("toast.skill.support_invalid_or_locked", [supArg]));
                return false;
            }
            if (!cleanSupports.Contains(supId, StringComparer.Ordinal))
                cleanSupports.Add(supId);
        }

        SkillBar[slotIndex] = (skillId, cleanSupports);
        BumpBuildVersion();
        var boundSkill = Catalog.Skills[skillId];
        string boundName = Rpg.Core.Common.Loc.Key(boundSkill.Name);
        SetStatusToast(
            $"Bound {boundName} to slot {slotIndex}.",
            new Rpg.Application.Contracts.StatusToastDto("toast.skill.bound", [new(boundName, boundSkill.Name), new(slotIndex.ToString())]));
        return true;
    }

    public SaveLoadResult SaveSlot(string path)
    {
        var model = CaptureSaveModel();
        bool inCombat = Player.InCombat(Clock.ElapsedSeconds);
        return SaveManager.SaveToFile(path, model, inCombat);
    }

    public SaveLoadResult LoadSlot(string path)
    {
        var load = SaveManager.LoadFromFile(path);
        if (!load.Success || load.Model == null) return load;

        LoadFromSaveModel(load.Model);
        return load;
    }

    public void PrepareRichPreviewState(string areaId = "AR03", string archetype = "ASSASSIN", int bossPhaseTarget = 2)
    {
        if (Progression.Level < 24)
        {
            long deltaXp = CharacterProgression.CumulativeXpForLevel(24) - Progression.ExperienceTotal;
            if (deltaXp > 0) Progression.GrantExperience(deltaXp, Player, Events);

            Progression.TryAllocateAttribute("dex", 20, Player);
            Progression.TryAllocateAttribute("int", 20, Player);
            Progression.TryAllocateAttribute("str", 10, Player);

            var rareArmor = AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE007"], ItemRarity.Rare, 20, Catalog.Affixes.Values.ToList(), Rng);
            Equipment.TryEquip(rareArmor, Player, Events);
            var dagger = AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE004"], ItemRarity.Rare, 22, Catalog.Affixes.Values.ToList(), Rng);
            Equipment.TryEquip(dagger, Player, Events);

            string[] nodes = archetype.Equals("ARCANIST", StringComparison.OrdinalIgnoreCase)
                ? ["PNS011", "PNS012", "PNS013", "PNS014", "PNS001", "PNS002", "PNS031", "PNS032"]
                : ["PNS021", "PNS022", "PNS023", "PNS024", "PNS025", "PNS011", "PNS012", "PNS031"];
            foreach (string nid in nodes)
            {
                PassiveTree.Allocate(nid, Progression, Player);
            }
        }

        UnlockedWaypointIds.UnionWith(["AR01", "AR02", "AR03", "AR04", "AR05", "AR06", "AR07", "AR08", "AR09", "AR10", "AR11", "AR12", "AR13", "AR14", "AR15", "AR16"]);
        WorldMap.UnlockEndgameTiers(4);
        ApplyBuildArchetype(archetype);
        EnterArea(areaId, tier: 2);

        if (ActiveMonsters.Count > 0)
        {
            var focus = ActiveMonsters.FirstOrDefault(m => m.Template.Kind == CombatantKind.Boss) ?? ActiveMonsters[0];
            Player.Position = focus.Combatant.Position + new System.Numerics.Vector2(-4.5f, 1.5f);
            if (focus.Template.Kind == CombatantKind.Boss && bossPhaseTarget >= 3)
            {
                float targetHp = focus.Combatant.MaxHealth * 0.28f;
                if (focus.Combatant.Health > targetHp)
                {
                    focus.Combatant.ApplyDamage(focus.Combatant.Health - targetHp);
                }
            }
            else if (focus.Template.Kind == CombatantKind.Boss && bossPhaseTarget == 2)
            {
                float targetHp = focus.Combatant.MaxHealth * 0.58f;
                if (focus.Combatant.Health > targetHp)
                {
                    focus.Combatant.ApplyDamage(focus.Combatant.Health - targetHp);
                }
            }
        }

        if (IsTownArea(areaId))
        {
            DoTs.ClearTarget(Player.Id);
            Player.SetStatusModifiers([]);
            Player.RestoreFullResources();
            return;
        }

        CastSlotSkillAtTarget(1);
        CastSlotSkillAtTarget(3);
        StepSimulationTicks(20);
        CastSlotSkillAtTarget(2);
        StepSimulationTicks(15);
    }

    private void RestoreWaypointsFromWorldState(string? savedAreaId)
    {
        UnlockedWaypointIds.Clear();
        UnlockedWaypointIds.Add("AR01");
        if (WorldMap.ClearedAreaIds.Contains("AR01") || WorldMap.CompletedActIds.Contains("ACT01") ||
            IsTownArea(savedAreaId) || IsTownArea(WorldMap.CurrentArea?.Id))
        {
            UnlockedWaypointIds.UnionWith(["AR04", "AR05"]);
        }
        if (WorldMap.ClearedAreaIds.Contains("AR05") || savedAreaId == "AR06" || WorldMap.CurrentArea?.Id == "AR06")
        {
            UnlockedWaypointIds.Add("AR06");
        }
        if (WorldMap.CompletedActIds.Contains("ACT01") || WorldMap.ClearedAreaIds.Contains("AR06") ||
            StoryFlags.Contains("B02_DEFEATED") || savedAreaId == "AR02" || WorldMap.CurrentArea?.Id == "AR02")
        {
            UnlockedWaypointIds.Add("AR02");
        }
        if (WorldMap.ClearedAreaIds.Contains("AR02") || savedAreaId == "AR07" || WorldMap.CurrentArea?.Id == "AR07")
        {
            UnlockedWaypointIds.Add("AR07");
        }
        if (WorldMap.CompletedActIds.Contains("ACT02") || WorldMap.ClearedAreaIds.Contains("AR07") ||
            StoryFlags.Contains("B03_DEFEATED") || savedAreaId == "AR08" || WorldMap.CurrentArea?.Id == "AR08")
        {
            UnlockedWaypointIds.Add("AR08");
        }
        if (WorldMap.ClearedAreaIds.Contains("AR08") || savedAreaId == "AR03" || WorldMap.CurrentArea?.Id == "AR03")
        {
            UnlockedWaypointIds.Add("AR03");
        }
        if (WorldMap.CompletedActIds.Contains("ACT03") || WorldMap.ClearedAreaIds.Contains("AR03") ||
            StoryFlags.Contains("B01_DEFEATED"))
        {
            UnlockedWaypointIds.UnionWith(["AR01", "AR02", "AR03", "AR04", "AR05", "AR06", "AR07", "AR08", "AR09"]);
        }
        if (WorldMap.ClearedAreaIds.Contains("AR09") || StoryFlags.Contains("B04_DEFEATED"))
        {
            UnlockedWaypointIds.UnionWith(["AR10", "AR11", "AR12", "AR13"]);
        }
        if (StoryFlags.Contains("B05_DEFEATED") ||
            WorldMap.ClearedAreaIds.Contains("AR10") || WorldMap.ClearedAreaIds.Contains("AR11") ||
            WorldMap.ClearedAreaIds.Contains("AR12") || WorldMap.ClearedAreaIds.Contains("AR13"))
        {
            UnlockedWaypointIds.Add("AR14");
        }
        if (!string.IsNullOrEmpty(savedAreaId))
        {
            UnlockedWaypointIds.Add(savedAreaId);
        }
        if (!string.IsNullOrEmpty(WorldMap.CurrentArea?.Id))
        {
            UnlockedWaypointIds.Add(WorldMap.CurrentArea.Id);
        }
    }
}
