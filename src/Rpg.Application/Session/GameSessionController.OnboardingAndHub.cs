using System.Numerics;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.World;

namespace Rpg.Application.Session;

public sealed partial class GameSessionController
{
    public enum InteractiveCreditKind
    {
        SupplyCache,
        AmbushBeaconClear,
        FlameVein,
        HealingWell,
        DevotionShrine,
        TreasureTrove,
        ResourceNode,
        RareResourceVein
    }

    public sealed record InteractivePersonalCredit(
        InteractiveCreditKind Kind,
        string? InteractiveId = null,
        int FlameDust = 0,
        string? MaterialId = null,
        int OrbCount = 0,
        int ComponentCount = 0,
        long Experience = 0,
        string? Toast = null,
        Rpg.Application.Contracts.StatusToastDto? ToastStructured = null,
        int VigorCost = 0,
        int MaterialQty = 1,
        string? SecondaryMaterialId = null,
        int SecondaryMaterialQty = 0,
        GatheringProfession? Profession = null,
        int GatheringXp = 0);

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
        StoryFlags.Remove("AR01_SUPPLY_CACHE_CREDITED");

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
        string ar01Key = "loc.map.ar01.name";
        string ar01Name = Loc.Key(ar01Key);
        string archKey = $"loc.arch.{ActiveBuildArchetype.ToLowerInvariant()}.name";
        SetStatusToast(
            $"Started Lv.1 {ActiveBuildArchetype} expedition in {ar01Name}.",
            new Rpg.Application.Contracts.StatusToastDto("toast.expedition.started", [new(ActiveBuildArchetype, archKey), new(ar01Name, ar01Key)]));
    }

    public bool HasClaimedSupplyCacheCredit()
    {
        if (StoryFlags.Contains("AR01_SUPPLY_CACHE_CREDITED") || StoryFlags.Contains("PROLOGUE_DONE"))
            return true;
        if (Quests.States.TryGetValue("QST_PROLOGUE_01", out var st))
        {
            if (st.Status == QuestStatus.Completed) return true;
            if (st.ObjectiveCounts.GetValueOrDefault("OBJ_PRO_CACHE", 0) >= 1) return true;
        }
        return false;
    }

    public void ApplyInteractivePersonalCredit(
        InteractivePersonalCredit credit,
        string? fallbackToast = null,
        Rpg.Application.Contracts.StatusToastDto? fallbackStructured = null)
    {
        void ApplyToast(string defaultText, Rpg.Application.Contracts.StatusToastDto defaultDto)
        {
            string msg = credit.Toast ?? fallbackToast ?? defaultText;
            var dto = credit.ToastStructured ?? fallbackStructured ?? defaultDto;
            SetStatusToast(msg, dto);
        }

        switch (credit.Kind)
        {
            case InteractiveCreditKind.SupplyCache:
                if (!HasClaimedSupplyCacheCredit())
                {
                    UnlockManualLore("LRE013");
                    Events.Publish(new Rpg.Core.Events.CombatEvent(Rpg.Core.Events.CombatEventKind.PropInteracted, Player.Id, Guid.Empty, RefId: "SUPPLY_CACHE"));
                    foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.InteractProp, "SUPPLY_CACHE", 1, playerLevel: Progression.Level))
                        ApplyQuestRewards(grant);
                    if (credit.Experience > 0)
                        Progression.GrantExperience(credit.Experience, Player, Events);
                    StoryFlags.Add("AR01_SUPPLY_CACHE_CREDITED");
                    BumpBuildVersion();
                }
                RecordAudioVfx("SFX_LOOT_DROP");
                ApplyToast("Opened Wayfarer Supply Cache! Starter gear dropped.", new("toast.world.supply_cache_opened"));
                break;

            case InteractiveCreditKind.AmbushBeaconClear:
                if (credit.FlameDust > 0) FlameDustBalance += credit.FlameDust;
                if (credit.OrbCount > 0 || credit.ComponentCount > 0)
                    GrantRandomOrbAndComponent(orbCount: credit.OrbCount, componentCount: credit.ComponentCount);
                if (credit.Experience > 0) Progression.GrantExperience(credit.Experience, Player, Events);
                BumpBuildVersion();
                RecordAudioVfx("SFX_LEVEL_UP");
                ApplyToast("Ambush cleared! Claimed cache and Flame Dust.", new("toast.world.ambush_cleared"));
                break;

            case InteractiveCreditKind.FlameVein:
                if (credit.FlameDust > 0) FlameDustBalance += credit.FlameDust;
                if (!string.IsNullOrEmpty(credit.MaterialId))
                    ComponentStash[credit.MaterialId] = ComponentStash.GetValueOrDefault(credit.MaterialId) + 1;
                BumpBuildVersion();
                RecordAudioVfx("SFX_LOOT_DROP");
                var (matLabel, matKey) = ResolveStashRewardLabelAndKey(credit.MaterialId ?? "MAT_FALLGLASSDUST");
                ApplyToast(
                    $"Flame Vein gathered: +{matLabel}.",
                    new("toast.world.flame_vein_gathered", [new(matLabel, string.IsNullOrEmpty(matKey) ? null : matKey)]));
                break;

            case InteractiveCreditKind.HealingWell:
                DoTs.ClearTarget(Player.Id);
                Player.RestoreFullResources();
                FlaskCooldownUntil.Clear();
                RefillAllFlaskCharges();
                RecordAudioVfx("SFX_LEVEL_UP");
                ApplyToast("Healing Well restored your resources and flasks.", new("toast.world.healing_well_restored"));
                break;

            case InteractiveCreditKind.DevotionShrine:
                if (credit.InteractiveId == "SHRINE_HUB_BLESSING" && !StoryFlags.Add("SHRINE_HUB_BLESSING_CLAIMED"))
                {
                    Player.RestoreFullResources();
                    FlaskCooldownUntil.Clear();
                    RefillAllFlaskCharges();
                    RecordAudioVfx("SFX_LEVEL_UP");
                    SetStatusToast(
                        "Sanctuary Blessing restored vitals and flasks (blessing already claimed).",
                        new Rpg.Application.Contracts.StatusToastDto("toast.world.sanctuary_blessing_claimed"));
                    break;
                }
                bool firstTimeShrine = credit.InteractiveId == "SHRINE_HUB_BLESSING" || StoryFlags.Add($"SHRINE_CLAIMED_{credit.InteractiveId}");
                bool grantedPoint = false;
                if (firstTimeShrine && Progression.BonusPassivePoints < RuntimeConfig.MaxBonusPassivePoints)
                {
                    Progression.GrantBonusPassivePoints(1);
                    grantedPoint = true;
                }
                Player.RestoreFullResources();
                if (credit.OrbCount > 0 || credit.ComponentCount > 0)
                    GrantRandomOrbAndComponent(orbCount: credit.OrbCount, componentCount: credit.ComponentCount);
                BumpBuildVersion();
                RecordAudioVfx("SFX_LEVEL_UP");
                if (grantedPoint)
                {
                    SetStatusToast(
                        $"Devotion Shrine cleansed! +1 Devotion Point ({Progression.TotalPassivePointsEarned} total) & +Orbs/Component.",
                        new Rpg.Application.Contracts.StatusToastDto("toast.world.shrine_cleansed_point", [new(Progression.TotalPassivePointsEarned.ToString())]));
                }
                else
                {
                    SetStatusToast(
                        "Devotion Shrine cleansed! (Passive point already claimed for this area) +Orbs/Component.",
                        new Rpg.Application.Contracts.StatusToastDto("toast.world.shrine_cleansed_repeat"));
                }
                break;

            case InteractiveCreditKind.TreasureTrove:
                if (credit.OrbCount > 0 || credit.ComponentCount > 0)
                    GrantRandomOrbAndComponent(orbCount: credit.OrbCount, componentCount: credit.ComponentCount);
                if (credit.Experience > 0) Progression.GrantExperience(credit.Experience, Player, Events);
                BumpBuildVersion();
                RecordAudioVfx("SFX_LOOT_DROP");
                ApplyToast("Unlocked Ancient Treasure Trove!", new("toast.world.trove_unlocked"));
                break;

            case InteractiveCreditKind.ResourceNode:
                if (credit.VigorCost > 0) Vigor = Math.Max(0, Vigor - credit.VigorCost);
                if (!string.IsNullOrEmpty(credit.MaterialId) && credit.MaterialQty > 0)
                    ComponentStash[credit.MaterialId] = ComponentStash.GetValueOrDefault(credit.MaterialId) + credit.MaterialQty;
                if (credit.Profession.HasValue && credit.GatheringXp > 0)
                    GatheringMastery.AddXp(credit.Profession.Value, credit.GatheringXp);
                if (credit.FlameDust > 0) FlameDustBalance += credit.FlameDust;
                BumpBuildVersion();
                RecordAudioVfx("SFX_LOOT_DROP");
                ApplyToast("Resource gathered.", new("toast.gather.gathered"));
                break;

            case InteractiveCreditKind.RareResourceVein:
                if (credit.VigorCost > 0) Vigor = Math.Max(0, Vigor - credit.VigorCost);
                if (!string.IsNullOrEmpty(credit.MaterialId) && credit.MaterialQty > 0)
                    ComponentStash[credit.MaterialId] = ComponentStash.GetValueOrDefault(credit.MaterialId) + credit.MaterialQty;
                if (!string.IsNullOrEmpty(credit.SecondaryMaterialId) && credit.SecondaryMaterialQty > 0)
                    ComponentStash[credit.SecondaryMaterialId] = ComponentStash.GetValueOrDefault(credit.SecondaryMaterialId) + credit.SecondaryMaterialQty;
                if (credit.FlameDust > 0) FlameDustBalance += credit.FlameDust;
                if (credit.Profession.HasValue && credit.GatheringXp > 0)
                    GatheringMastery.AddXp(credit.Profession.Value, credit.GatheringXp);
                if (credit.OrbCount > 0 || credit.ComponentCount > 0)
                    GrantRandomOrbAndComponent(orbCount: credit.OrbCount, componentCount: credit.ComponentCount);
                BumpBuildVersion();
                RecordAudioVfx("SFX_LEVEL_UP");
                ApplyToast("Rare resource vein harvested.", new("toast.gather.harvested_rare"));
                break;
        }
    }

    /// <summary>Handles clicking signature interactive stations in Prologue `AR01` and Safe Hub `AR04`.</summary>
    public bool TryInteractWorldObjectAt(Vector2 worldPos, out string? navigateScreen, float radiusMeters = 2.6f)
        => TryInteractWorldObjectAt(worldPos, out navigateScreen, out _, radiusMeters, applyPersonalCredit: true);

    public bool TryInteractWorldObjectAt(
        Vector2 worldPos,
        out string? navigateScreen,
        out InteractivePersonalCredit? personalCredit,
        float radiusMeters = 2.6f,
        bool applyPersonalCredit = true,
        int? availableVigor = null)
    {
        navigateScreen = null;
        personalCredit = null;
        string? areaId = WorldMap.CurrentArea?.Id;
        float rSq = radiusMeters * radiusMeters;

        if (areaId == "AR01" && !IntroSupplyCacheOpened)
        {
            var cachePos = new Vector2(6f, 2f);
            if (Vector2.DistanceSquared(worldPos, cachePos) <= rSq)
            {
                IntroSupplyCacheOpened = true;
                var affixes = Catalog.AffixPool;
                var armor = AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE010"], ItemRarity.Rare, 2, affixes, Rng);
                var charm = AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE019"], ItemRarity.Magic, 2, affixes, Rng);
                GroundLoot.Add(new GroundLootEntry(armor, cachePos + new Vector2(0.8f, 0.3f)));
                GroundLoot.Add(new GroundLootEntry(charm, cachePos + new Vector2(-0.8f, 0.5f)));
                const string toast = "Opened Wayfarer Supply Cache! Starter gear dropped.";
                var toastDto = new Rpg.Application.Contracts.StatusToastDto("toast.world.supply_cache_opened");
                personalCredit = new InteractivePersonalCredit(InteractiveCreditKind.SupplyCache, "AR01_CACHE", Experience: 60, Toast: toast, ToastStructured: toastDto);
                if (applyPersonalCredit)
                {
                    ApplyInteractivePersonalCredit(personalCredit, toast, toastDto);
                }
                else
                {
                    RecordAudioVfx("SFX_LOOT_DROP");
                    SetStatusToast(toast, toastDto);
                }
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
                SetStatusToast("Opened Caravan Stash & Equipment.", new Rpg.Application.Contracts.StatusToastDto("toast.town.opened_stash"));
                return true;
            }

            if (Vector2.DistanceSquared(worldPos, new Vector2(2.4f, -5.4f)) <= rSq)
            {
                navigateScreen = "Stash";
                SetStatusToast("Opened Account Shared Vault.", new Rpg.Application.Contracts.StatusToastDto("toast.town.opened_vault"));
                return true;
            }

            if (Vector2.DistanceSquared(worldPos, new Vector2(5.4f, -2.4f)) <= rSq)
            {
                navigateScreen = "Crucible";
                SetStatusToast("Opened Ash Crucible.", new Rpg.Application.Contracts.StatusToastDto("toast.town.opened_crucible"));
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
                string? townKey = !string.IsNullOrWhiteSpace(areaId) && Catalog.Maps.TryGetValue(areaId, out var tm) ? tm.Name : null;
                string townName = townKey != null ? Loc.Key(townKey) : "Hearthfall";
                SetStatusToast(
                    $"Activated {townName} Waygate Obelisk.",
                    new Rpg.Application.Contracts.StatusToastDto("toast.town.activated_obelisk", [new(townName, townKey)]));
                return true;
            }
        }

        // Procedural Map Interactive Objects: Secret Walls, Desecrated Devotion Shrines, Treasure Troves
        if (WorldMap.CurrentMapInstance is { } mapInst)
        {
            if (mapInst.TryBreakSecretWallAt(worldPos, radiusMeters + 0.6f))
            {
                RecordAudioVfx("SFX_HIT_PHYS");
                SetStatusToast(
                    "Collapsed secret ruin wall! Hidden chamber revealed.",
                    new Rpg.Application.Contracts.StatusToastDto("toast.world.secret_wall_collapsed"));
                return true;
            }

            var targetObj = mapInst.Interactives.FirstOrDefault(o =>
                o.Kind != MapInteractiveKind.SecretBarrier &&
                !o.IsActivated &&
                Vector2.DistanceSquared(o.Position, worldPos) <= rSq);
            if (targetObj != null)
            {
                return ActivateProceduralInteractive(targetObj, out personalCredit, applyPersonalCredit, availableVigor);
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
        string? townKey = WorldMap.CurrentArea?.Name;
        string townLabel = townKey != null ? Loc.Key(townKey) : "Sanctuary";
        SetStatusToast(
            $"{townLabel} Wellspring: Vitals restored & Flasks recharged.",
            new Rpg.Application.Contracts.StatusToastDto("toast.town.wellspring_restored", [new(townLabel, townKey)]));
    }

    public bool TryInteractById(string interactiveId, out string? navigateScreen, float playerRangeMeters = RuntimeConfig.WorldInteractRangeMeters + 0.6f)
        => TryInteractById(interactiveId, out navigateScreen, out _, applyPersonalCredit: true, playerRangeMeters: playerRangeMeters);

    public bool TryInteractById(
        string interactiveId,
        out string? navigateScreen,
        out InteractivePersonalCredit? personalCredit,
        bool applyPersonalCredit = true,
        float playerRangeMeters = RuntimeConfig.WorldInteractRangeMeters + 0.6f,
        int? availableVigor = null)
    {
        navigateScreen = null;
        personalCredit = null;
        if (string.IsNullOrWhiteSpace(interactiveId)) return false;

        var breakable = WorldMap.CurrentMapInstance?.Breakables.FirstOrDefault(b => !b.IsBroken && b.Id.Equals(interactiveId, StringComparison.OrdinalIgnoreCase));
        string areaId = WorldMap.CurrentArea?.Id ?? string.Empty;
        Vector2? targetPos = interactiveId switch
        {
            "AR01_CACHE" when areaId == "AR01" && !IntroSupplyCacheOpened => new Vector2(6f, 2f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_WELL", StringComparison.OrdinalIgnoreCase) => new Vector2(-2.2f, 3.8f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_STASH", StringComparison.OrdinalIgnoreCase) => new Vector2(-0.8f, -5.2f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_VAULT", StringComparison.OrdinalIgnoreCase) => new Vector2(2.4f, -5.4f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_CRUCIBLE", StringComparison.OrdinalIgnoreCase) => new Vector2(5.4f, -2.4f),
            _ when IsTownArea(areaId) && interactiveId.Equals($"{areaId}_OBELISK", StringComparison.OrdinalIgnoreCase) => new Vector2(5.2f, 3.2f),
            _ => breakable?.Position ?? WorldMap.CurrentMapInstance?.Interactives.FirstOrDefault(o => !o.IsActivated && o.Id.Equals(interactiveId, StringComparison.OrdinalIgnoreCase))?.Position
        };

        if (!targetPos.HasValue)
        {
            SetStatusToast(
                "Object is no longer available.",
                new Rpg.Application.Contracts.StatusToastDto("toast.world.object_unavailable"));
            return false;
        }

        float distSq = Vector2.DistanceSquared(Player.Position, targetPos.Value);
        if (distSq > playerRangeMeters * playerRangeMeters)
        {
            MoveTargetWorld = targetPos.Value;
            SetStatusToast(
                "Moving closer to interact...",
                new Rpg.Application.Contracts.StatusToastDto("toast.world.moving_to_interact"));
            return false;
        }

        if (breakable != null)
        {
            bool broken = ShatterBreakable(breakable);
            if (broken) BumpBuildVersion();
            return broken;
        }
        return TryInteractWorldObjectAt(targetPos.Value, out navigateScreen, out personalCredit, radiusMeters: 1.5f, applyPersonalCredit: applyPersonalCredit, availableVigor: availableVigor);
    }

    public bool TryReturnToHub()
    {
        string curArea = WorldMap.CurrentArea?.Id ?? "AR01";
        string targetTown = ResolveTownForArea(curArea);
        if (!UnlockedWaypointIds.Contains(targetTown)) targetTown = "AR04";
        string? townKey = Catalog.Maps.TryGetValue(targetTown, out var tm) ? tm.Name : null;
        string townName = townKey != null ? Loc.Key(townKey) : "Town";
        if (!UnlockedWaypointIds.Contains(targetTown))
        {
            SetStatusToast(
                $"Reach {townName} on foot first to unlock the way back.",
                new Rpg.Application.Contracts.StatusToastDto("toast.portal.town_locked", [new(townName, townKey)]));
            return false;
        }
        if (IsTownArea(curArea))
        {
            SetStatusToast(
                $"Already in {townName}.",
                new Rpg.Application.Contracts.StatusToastDto("toast.portal.already_in_town", [new(townName, townKey)]));
            return false;
        }

        TownReturnAreaId = curArea;
        TownReturnPosition = Player.Position;
        TownReturnFieldZoneId = ActiveFieldZoneId;
        EnterArea(targetTown, WorldMap.CurrentEndgameTier);
        SetStatusToast(
            $"Opened Town Portal to {townName}.",
            new Rpg.Application.Contracts.StatusToastDto("toast.portal.opened_to_town", [new(townName, townKey)]));
        return true;
    }

    public bool TryReturnFromHubPortal()
    {
        string curArea = WorldMap.CurrentArea?.Id ?? "AR01";
        if (!IsTownArea(curArea) || string.IsNullOrWhiteSpace(TownReturnAreaId))
        {
            SetStatusToast(
                "No active return portal.",
                new Rpg.Application.Contracts.StatusToastDto("toast.portal.no_return"));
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
        string? destKey = Catalog.Maps.TryGetValue(destArea, out var dm) ? dm.Name : null;
        string destName = destKey != null ? Loc.Key(destKey) : destArea;
        SetStatusToast(
            $"Returned via Town Portal to {destName}.",
            new Rpg.Application.Contracts.StatusToastDto("toast.portal.returned", [new(destName, destKey)]));
        return true;
    }

    private bool ActivateProceduralInteractive(
        MapInteractiveObject obj,
        out InteractivePersonalCredit? personalCredit,
        bool applyPersonalCredit,
        int? availableVigor = null)
    {
        personalCredit = null;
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
                SetStatusToast(
                    "Ambush awakened! Slay the guardians to claim the cache.",
                    new Rpg.Application.Contracts.StatusToastDto("toast.world.ambush_awakened"));
                return true;
            }
            if (_ambushGuardianIds.TryGetValue(obj.Id, out var guardianIds) &&
                ActiveMonsters.Any(m => m.Combatant.IsAlive && guardianIds.Contains(m.Combatant.Id)))
            {
                SetStatusToast(
                    "Defeat the ambush guardians first!",
                    new Rpg.Application.Contracts.StatusToastDto("toast.world.ambush_guardians_first"));
                return false;
            }
            obj.IsActivated = true;
            _ambushGuardianIds.Remove(obj.Id);
            int dust = Rng.NextInt(45, 76);
            var ambushBases = Catalog.BaseItemPool;
            if (ambushBases.Count > 0)
            {
                GroundLoot.Add(new GroundLootEntry(AffixAndLootGenerator.GenerateItem(ambushBases[Rng.NextInt(0, ambushBases.Count)], ItemRarity.Rare, Math.Max(1, WorldMap.MinimumLootItemLevel), Catalog.AffixPool, Rng), obj.Position + new Vector2(0.8f, 0.4f)));
            }
            const string ambushToast = "Ambush cleared! Claimed cache and Flame Dust.";
            var ambushDto = new Rpg.Application.Contracts.StatusToastDto("toast.world.ambush_cleared");
            personalCredit = new InteractivePersonalCredit(InteractiveCreditKind.AmbushBeaconClear, obj.Id, FlameDust: dust, OrbCount: 1, ComponentCount: 1, Experience: 100, Toast: ambushToast, ToastStructured: ambushDto);
            if (applyPersonalCredit) ApplyInteractivePersonalCredit(personalCredit, ambushToast, ambushDto);
            else { RecordAudioVfx("SFX_LEVEL_UP"); SetStatusToast(ambushToast, ambushDto); }
            return true;
        }
        if (obj.Kind == MapInteractiveKind.ResourceNode)
            return TryInteractResourceNode(obj, out personalCredit, applyPersonalCredit, availableVigor);
        if (obj.Kind == MapInteractiveKind.RareResourceVein)
            return TryInteractRareResourceVein(obj, out personalCredit, applyPersonalCredit, availableVigor);
        if (obj.Kind == MapInteractiveKind.FlameVein)
        {
            obj.IsActivated = true;
            int dust = Rng.NextInt(15, 36);
            string material = Rng.NextInt(0, 2) == 0 ? "MAT_FALLGLASSDUST" : "MAT_IRONSHARD";
            var (matLabel, matKey) = ResolveStashRewardLabelAndKey(material);
            string veinToast = $"Flame Vein gathered: +{matLabel}.";
            var veinDto = new Rpg.Application.Contracts.StatusToastDto("toast.world.flame_vein_gathered", [new(matLabel, string.IsNullOrEmpty(matKey) ? null : matKey)]);
            personalCredit = new InteractivePersonalCredit(InteractiveCreditKind.FlameVein, obj.Id, FlameDust: dust, MaterialId: material, Toast: veinToast, ToastStructured: veinDto);
            if (applyPersonalCredit) ApplyInteractivePersonalCredit(personalCredit, veinToast, veinDto);
            else { RecordAudioVfx("SFX_LOOT_DROP"); SetStatusToast(veinToast, veinDto); }
            return true;
        }
        if (obj.Kind == MapInteractiveKind.HealingWell)
        {
            obj.IsActivated = true;
            const string wellToast = "Healing Well restored your resources and flasks.";
            var wellDto = new Rpg.Application.Contracts.StatusToastDto("toast.world.healing_well_restored");
            personalCredit = new InteractivePersonalCredit(InteractiveCreditKind.HealingWell, obj.Id, Toast: wellToast, ToastStructured: wellDto);
            if (applyPersonalCredit) ApplyInteractivePersonalCredit(personalCredit, wellToast, wellDto);
            else { RecordAudioVfx("SFX_LEVEL_UP"); SetStatusToast(wellToast, wellDto); }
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
                SetStatusToast(
                    "Corrupted Devotion Shrine awakened guardians! Slay them to purify it.",
                    new Rpg.Application.Contracts.StatusToastDto("toast.world.shrine_awakened"));
                return true;
            }

            bool guardsNearbyAlive = ActiveMonsters.Any(m =>
                m.Combatant.IsAlive &&
                Vector2.DistanceSquared(m.Combatant.Position, obj.Position) <= 100f);
            if (obj.IsCorruptedShrine && guardsNearbyAlive)
            {
                SetStatusToast(
                    "Defeat nearby Shrine Guardians first to cleanse the Devotion Shrine!",
                    new Rpg.Application.Contracts.StatusToastDto("toast.world.shrine_guardians_first"));
                return false;
            }

            obj.IsActivated = true;
            if (obj.Id != "SHRINE_HUB_BLESSING")
            {
                var reward = AffixAndLootGenerator.GenerateItem(
                    bases[Rng.NextInt(0, bases.Count)], ItemRarity.Rare, Math.Max(1, WorldMap.MinimumLootItemLevel), affixes, Rng);
                GroundLoot.Add(new GroundLootEntry(reward, obj.Position + new Vector2(0.9f, 0.4f)));
            }
            personalCredit = new InteractivePersonalCredit(InteractiveCreditKind.DevotionShrine, obj.Id, OrbCount: 2, ComponentCount: 1);
            if (applyPersonalCredit)
            {
                if (obj.Id == "SHRINE_HUB_BLESSING" && !StoryFlags.Contains("SHRINE_HUB_BLESSING_CLAIMED"))
                {
                    var reward = AffixAndLootGenerator.GenerateItem(
                        bases[Rng.NextInt(0, bases.Count)], ItemRarity.Rare, Math.Max(1, WorldMap.MinimumLootItemLevel), affixes, Rng);
                    GroundLoot.Add(new GroundLootEntry(reward, obj.Position + new Vector2(0.9f, 0.4f)));
                }
                ApplyInteractivePersonalCredit(personalCredit);
            }
            else
            {
                RecordAudioVfx("SFX_LEVEL_UP");
                SetStatusToast(
                    "Devotion Shrine cleansed!",
                    new Rpg.Application.Contracts.StatusToastDto("toast.world.shrine_cleansed"));
            }
            return true;
        }

        if (obj.Kind == MapInteractiveKind.TreasureTrove)
        {
            obj.IsActivated = true;
            for (int i = 0; i < 2; i++)
            {
                var rareItem = AffixAndLootGenerator.GenerateItem(
                    bases[Rng.NextInt(0, bases.Count)], ItemRarity.Rare, Math.Max(2, WorldMap.MinimumLootItemLevel + 2), affixes, Rng);
                GroundLoot.Add(new GroundLootEntry(rareItem, obj.Position + new Vector2((i - 0.5f) * 1.1f, 0.4f)));
            }
            const string troveToast = "Unlocked Ancient Treasure Trove!";
            var troveDto = new Rpg.Application.Contracts.StatusToastDto("toast.world.trove_unlocked");
            personalCredit = new InteractivePersonalCredit(InteractiveCreditKind.TreasureTrove, obj.Id, OrbCount: 2, ComponentCount: 1, Experience: 80, Toast: troveToast, ToastStructured: troveDto);
            if (applyPersonalCredit) ApplyInteractivePersonalCredit(personalCredit, troveToast, troveDto);
            else { RecordAudioVfx("SFX_LOOT_DROP"); SetStatusToast(troveToast, troveDto); }
            return true;
        }

        return false;
    }

    public string GetActiveQuestObjectiveText()
        => Quests.GetTrackedObjectiveText(WorldMap.CurrentArea?.Id ?? "AR01");
}
