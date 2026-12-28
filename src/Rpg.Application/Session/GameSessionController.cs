using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.Save;
using Rpg.Core.Skills;
using Rpg.Core.Stats;
using Rpg.Core.Status;
using Rpg.Core.World;

namespace Rpg.Application.Session;

public sealed class FloatingDamageTextEntry
{
    public string Text { get; init; } = string.Empty;
    public System.Numerics.Vector2 WorldPosition { get; set; }
    public bool IsCritical { get; init; }
    public bool IsDot { get; init; }
    public bool IsImmune { get; init; }
    public float RemainingSeconds { get; set; } = 1.2f;
    public float TotalSeconds { get; init; } = 1.2f;
    /// <summary>Hidden until the skill visually lands; the hit itself is already resolved.</summary>
    public float DelaySeconds { get; set; }
    public Rpg.Application.Contracts.StatusToastDto? Structured { get; init; }
}

public sealed record GroundLootEntry(ItemInstance Item, System.Numerics.Vector2 WorldPosition);

public sealed record SkillVisualPing(
    System.Numerics.Vector2 CenterMeters,
    float RadiusMeters,
    DamageType DamageType,
    bool IsBeneficial,
    float RemainingSeconds,
    float TotalSeconds,
    string SkillId = "",
    System.Numerics.Vector2 OriginMeters = default,
    float ImpactDelaySeconds = 0f,
    IReadOnlyList<Guid>? HitTargetIds = null,
    IReadOnlyList<System.Numerics.Vector2>? HitPositions = null,
    bool AnyCritical = false,
    long Sequence = 0,
    float RangeMeters = 0f,
    float LineWidthMeters = 0f,
    float ConeAngleDegrees = 0f);

/// <summary>
/// Presentation-layer facade bridging Godot UI/gameplay scenes cleanly to `Rpg.Core` and `Rpg.Content` (`03` §3, `24` K-8).
/// Zero combat math or persistence parsing lives inside Godot Control scripts.
/// </summary>
public sealed partial class GameSessionController
{
    public ContentRegistry Catalog { get; }
    public GameClock Clock { get; } = new();
    public SeededRng Rng { get; private set; }
    public EventBus Events { get; }
    public DoTManager DoTs { get; } = new();
    public Combatant Player { get; }
    public CharacterProgression Progression { get; } = new();
    public PassiveTree PassiveTree { get; }
    public FishboneSkillTree FishboneTree { get; }
    public EquipmentManager Equipment { get; } = new();
    public InventoryGrid Inventory { get; } = new();
    public SkillExecutor SkillExecutor { get; } = new();

    /// <summary>Content triggers (`TRG001–TRG004`) + trigger-support linked skills wired onto <see cref="Events"/>.</summary>
    public TriggerRuntime TriggerRuntime { get; }

    /// <summary>Salt deriving the trigger RNG stream from the session seed so trigger rolls never perturb <see cref="Rng"/>.</summary>
    private const ulong TriggerRngSalt = 0x7A11_C0DE_2A00_0001UL;
    public EnemyAiSystem EnemyAi { get; } = new();
    public SpawnSystem SpawnSystem { get; } = new();
    public WorldMapManager WorldMap { get; } = new();
    public HazardSystem HazardSystem { get; } = new();
    public AchievementTracker Achievements { get; }
    public SaveManager SaveManager { get; } = new();

    public List<MonsterEntity> ActiveMonsters { get; } = [];
    public List<FloatingDamageTextEntry> FloatingNumbers { get; } = [];
    public List<GroundLootEntry> GroundLoot { get; } = [];
    public List<SkillVisualPing> VisualPings { get; } = [];
    public HashSet<string> UnlockedLoreIds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> UnlockedWaypointIds { get; } = new(StringComparer.Ordinal);
    public Guid? ActiveFieldZoneId { get; set; }
    public Guid? TownReturnFieldZoneId { get; set; }
    public bool IsMirroredFieldSession => ActiveFieldZoneId.HasValue;
    public Action<ExternalPlayerDamageEvent>? ExternalPlayerDamageSink { get; set; }
    public Action<ExternalKillRewardEvent>? ExternalKillRewardSink { get; set; }

    public sealed record ExternalPlayerDamageEvent(
        float RawDamage,
        DamageType DamageType,
        bool IsAttack,
        bool IsHazard,
        bool IsVolatileBurst,
        string? SourceName,
        string? SkillId,
        int SourceLevel,
        System.Numerics.Vector2 SourcePosition,
        float MaxEhpFraction = 0f,
        string? StatusId = null,
        float StatusDurationSeconds = 0f,
        float RadiusMeters = 0f);

    public sealed record ExternalKillRewardEvent(
        string MonsterTemplateId,
        bool IsBoss,
        bool IsMiniBoss,
        IReadOnlyList<string> MonsterTags,
        long XpReward,
        int MonsterLevel,
        System.Numerics.Vector2 Position,
        IReadOnlyDictionary<CurrencyOrbType, int> Currencies,
        IReadOnlyDictionary<string, int> Components,
        IReadOnlyList<string> UnlockedGemIds,
        IReadOnlyList<string> UnlockedLoreIds,
        int FlameDust = 0,
        int FlaskCharges = 0);
    public bool IsTownArea(string? areaId) => !string.IsNullOrWhiteSpace(areaId) && (string.Equals(areaId, "AR04", StringComparison.OrdinalIgnoreCase) || (Catalog.Maps.TryGetValue(areaId, out var m) && m.IsTown));
    public string ResolveTownForArea(string? areaId) => areaId switch
    {
        "AR01" or "AR05" or "AR06" => "AR04",
        "AR02" or "AR07" => UnlockedWaypointIds.Contains("AR15") ? "AR15" : "AR04",
        "AR08" or "AR03" or "AR09" or "AR10" or "AR11" or "AR12" or "AR13" or "AR14" => UnlockedWaypointIds.Contains("AR16") ? "AR16" : "AR04",
        _ => "AR04"
    };
    public HashSet<string> StoryFlags { get; } = new(StringComparer.Ordinal);
    public Dictionary<CurrencyOrbType, int> CurrencyStash { get; } = new();
    public long FlameDustBalance { get; private set; }
    public string? LastTalkedNpcId { get; private set; }
    public Dictionary<string, int> ComponentStash { get; } = new(StringComparer.Ordinal);
    public bool IsCampaignCompleted => WorldMap.CompletedActIds.Contains("ACT03");
    public Dictionary<int, (string SkillId, List<string> SupportIds)> SkillBar { get; } = new();
    private System.Numerics.Vector2? _moveTargetWorld;
    private float _moveTargetBestDist = float.PositiveInfinity;
    private float _moveTargetNoProgressSeconds;

    public System.Numerics.Vector2? MoveTargetWorld
    {
        get => _moveTargetWorld;
        set
        {
            bool isNewDestination = !value.HasValue
                || !_moveTargetWorld.HasValue
                || System.Numerics.Vector2.DistanceSquared(_moveTargetWorld.Value, value.Value) > 1e-4f;
            _moveTargetWorld = value;
            if (isNewDestination)
            {
                _moveTargetBestDist = float.PositiveInfinity;
                _moveTargetNoProgressSeconds = 0f;
            }
        }
    }
    public string ActiveBuildArchetype { get; private set; } = "ASSASSIN";

    public Func<string, ulong?>? ChannelAreaSeedResolver { get; set; }
    public bool IsPrivateMapInstance { get; private set; }
    private string _lastStatusToast = "Ready";
    public long LastStatusToastSequence { get; private set; }
    public string LastStatusToast
    {
        get => _lastStatusToast;
        private set
        {
            _lastStatusToast = value;
            LastStatusToastStructured = null;
            LastStatusToastSequence++;
        }
    }

    public Rpg.Application.Contracts.StatusToastDto? LastStatusToastStructured { get; private set; } =
        new("toast.system.ready");

    public void SetStatusToast(string message, Rpg.Application.Contracts.StatusToastDto? structured)
    {
        _lastStatusToast = message;
        LastStatusToastStructured = structured;
        LastStatusToastSequence++;
    }

    internal (string Label, string Key) ResolveStashRewardLabelAndKey(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return (string.Empty, string.Empty);
        if (Catalog.Components.TryGetValue(id, out var comp))
        {
            string cKey = $"loc.cmp.{id.ToLowerInvariant()}.name";
            return (Loc.Get(cKey, "en") is var resolved && !resolved.StartsWith("loc.", StringComparison.Ordinal) ? resolved : comp.Name, cKey);
        }
        if (id.StartsWith("MAT_", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("ELX_", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("CAT_", StringComparison.OrdinalIgnoreCase))
        {
            string mKey = $"loc.mat.{id.ToLowerInvariant()}.name";
            string resolved = Loc.Get(mKey, "en");
            string fallback = WorldMaterialIds.IsTradeableMaterial(id)
                ? WorldMaterialIds.GetDisplayName(id)
                : id.ToUpperInvariant() switch
                {
                    "MAT_ASH_SLAG" => "Ash Slag",
                    _ => id
                };
            return (resolved.StartsWith("loc.", StringComparison.Ordinal) ? fallback : resolved, mKey);
        }
        if (CurrencyAliasResolver.TryResolveCanonicalId(id, out string canonicalId))
        {
            string curKey = $"loc.cur.{canonicalId.ToLowerInvariant()}.name";
            return (CurrencyAliasResolver.GetDisplayName(canonicalId), curKey);
        }
        return (id, string.Empty);
    }

    internal static string ResolveMaterialFamilyKey(MaterialFamily family) => family switch
    {
        MaterialFamily.IronShard => "loc.mat.mat_ironshard.name",
        MaterialFamily.AshHide => "loc.mat.mat_ashhide.name",
        MaterialFamily.FallglassDust => "loc.mat.mat_fallglassdust.name",
        MaterialFamily.VoidEssence => "loc.mat.mat_voidessence.name",
        _ => "loc.mat.mat_ironshard.name"
    };

    internal void SetLootGrantToast(IReadOnlyList<(int Count, string Name, string Key)> grants)
    {
        if (grants.Count == 0) return;
        string plain = $"Loot: {string.Join(", ", grants.Select(g => $"+{g.Count} {g.Name}"))}";
        var items = grants.Select(g => new Rpg.Application.Contracts.StatusToastDto(
            "toast.loot.grant_entry",
            [new(g.Count.ToString()), new(g.Name, string.IsNullOrEmpty(g.Key) ? null : g.Key)])).ToList();
        SetStatusToast(plain, new Rpg.Application.Contracts.StatusToastDto(
            "toast.loot.granted",
            [new(string.Join(", ", grants.Select(g => $"+{g.Count} {g.Name}")), Items: items)]));
    }

    internal static Rpg.Application.Contracts.StatusToastDto BuildEquipFailureToast(ItemInstance item, string reason)
    {
        if (reason.StartsWith("Requires Level ", StringComparison.Ordinal))
            return new("toast.equip.req_level", [new(item.BaseItem.RequiredLevel.ToString())]);
        if (reason.StartsWith("Requires ", StringComparison.Ordinal) && reason.EndsWith(" Strength", StringComparison.Ordinal))
            return new("toast.equip.req_str", [new(item.BaseItem.RequiredStrength.ToString())]);
        if (reason.StartsWith("Requires ", StringComparison.Ordinal) && reason.EndsWith(" Dexterity", StringComparison.Ordinal))
            return new("toast.equip.req_dex", [new(item.BaseItem.RequiredDexterity.ToString())]);
        if (reason.StartsWith("Requires ", StringComparison.Ordinal) && reason.EndsWith(" Intelligence", StringComparison.Ordinal))
            return new("toast.equip.req_int", [new(item.BaseItem.RequiredIntelligence.ToString())]);
        if (reason.Contains("Two-handed", StringComparison.OrdinalIgnoreCase))
            return new("toast.equip.two_handed_conflict");
        if (reason.Contains("Quiver", StringComparison.OrdinalIgnoreCase))
            return new("toast.equip.quiver_requires_bow");
        return new("toast.equip.failed", [new(reason)]);
    }

    internal static Rpg.Application.Contracts.StatusToastDto BuildOrbFailureToast(
        ItemInstance item,
        CurrencyOrbType orb,
        string orbDisplayName,
        string orbNameKey,
        string message,
        IReadOnlyList<CraftingOrbRuleDef>? rules)
    {
        if (item.Rarity == ItemRarity.Unique || message.Contains("Unique", StringComparison.OrdinalIgnoreCase))
            return new("toast.craft.cannot_craft_unique");
        if (message.Contains("Unsupported", StringComparison.OrdinalIgnoreCase))
            return new("toast.craft.unsupported_currency");
        if (message.Contains("requires a ", StringComparison.OrdinalIgnoreCase))
        {
            var rule = (rules ?? ItemRulesCatalog.CreateDefault().CraftingRules).FirstOrDefault(r => r.OrbType == orb);
            string reqRarity = rule?.RequiredRarity.ToString() ?? "Common";
            return new("toast.craft.requires_rarity", [new(orbDisplayName, orbNameKey), new(reqRarity, $"toast.rarity.{reqRarity.ToLowerInvariant()}")]);
        }
        if (message.Contains("maximum Rare affixes", StringComparison.OrdinalIgnoreCase))
            return new("toast.craft.max_rare_affixes", [new(HybridCraftingAndComponentSystem.MaxRarePrefixes.ToString()), new(HybridCraftingAndComponentSystem.MaxRareSuffixes.ToString())]);
        if (message.Contains("No eligible open affix", StringComparison.OrdinalIgnoreCase))
            return new("toast.craft.no_open_affix", [new(orbDisplayName, orbNameKey)]);
        if (message.Contains("No eligible affixes", StringComparison.OrdinalIgnoreCase))
            return new("toast.craft.no_eligible_affix", [new(orbDisplayName, orbNameKey)]);
        return new("toast.craft.failed", [new(message)]);
    }

    internal Rpg.Application.Contracts.StatusToastDto BuildPassiveResultToast(string? nodeId, PassiveAllocationResult res, bool isRefund, bool isUndo)
    {
        string? nodeKey = !string.IsNullOrWhiteSpace(nodeId) && Catalog.PassiveNodes.TryGetValue(nodeId, out var nodeDef)
            ? $"loc.passive.{nodeDef.Id.ToLowerInvariant()}.name"
            : null;
        string nodeLabel = nodeKey != null ? Loc.Get(nodeKey, "en") : (nodeId ?? string.Empty);

        if (isUndo)
        {
            if (!res.Success) return new("toast.passive.nothing_to_undo");
            return new("toast.passive.refunded_count", [new(res.RefundedNodes?.Count.ToString() ?? "1")]);
        }
        if (isRefund)
        {
            if (!res.Success) return new("toast.passive.not_allocated", [new(nodeLabel, nodeKey)]);
            return new("toast.passive.refunded_count", [new(res.RefundedNodes?.Count.ToString() ?? "1")]);
        }
        if (res.Success)
            return new("toast.passive.allocated", [new(nodeLabel, nodeKey)]);
        if (res.Message.StartsWith("Unknown passive", StringComparison.OrdinalIgnoreCase))
            return new("toast.passive.unknown");
        if (res.Message.Contains("already allocated", StringComparison.OrdinalIgnoreCase))
            return new("toast.passive.already_allocated", [new(nodeLabel, nodeKey)]);
        if (res.Message.Contains("PassivePointsAvailable", StringComparison.OrdinalIgnoreCase))
            return new("toast.passive.no_points");
        if (res.Message.Contains("prerequisite", StringComparison.OrdinalIgnoreCase))
        {
            string? reqId = !string.IsNullOrWhiteSpace(nodeId) && Catalog.PassiveNodes.TryGetValue(nodeId, out var nd) ? nd.PrerequisiteNodeId : null;
            string? reqKey = !string.IsNullOrWhiteSpace(reqId) ? $"loc.passive.{reqId.ToLowerInvariant()}.name" : null;
            string reqLabel = !string.IsNullOrWhiteSpace(reqId) && Catalog.PassiveNodes.TryGetValue(reqId, out var rd) ? rd.Name : (reqId ?? string.Empty);
            return new("toast.passive.req_prereq", [new(reqLabel, reqKey)]);
        }
        if (res.Message.Contains("mutually exclusive", StringComparison.OrdinalIgnoreCase))
        {
            string? blkId = !string.IsNullOrWhiteSpace(nodeId) && Catalog.PassiveNodes.TryGetValue(nodeId, out var nd)
                ? nd.AlternativeNodes.FirstOrDefault(a => PassiveTree.AllocatedNodeIds.Contains(a))
                : null;
            string? blkKey = !string.IsNullOrWhiteSpace(blkId) ? $"loc.passive.{blkId.ToLowerInvariant()}.name" : null;
            string blkLabel = !string.IsNullOrWhiteSpace(blkId) && Catalog.PassiveNodes.TryGetValue(blkId, out var bd) ? bd.Name : (blkId ?? string.Empty);
            return new("toast.passive.locked_exclusive", [new(blkLabel, blkKey)]);
        }
        return new("toast.passive.failed", [new(res.Message)]);
    }

    internal Rpg.Application.Contracts.StatusToastDto BuildFishboneResultToast(string nodeId, FishboneAllocationResult res, bool isRefund)
    {
        bool found = Catalog.FishboneNodes.TryGetValue(nodeId, out var nodeDef);
        string? nodeKey = found ? $"loc.fb.{nodeDef!.Id.ToLowerInvariant()}.name" : null;
        string nodeLabel = found ? nodeDef!.Name : nodeId;

        if (isRefund)
        {
            if (!res.Success) return new("toast.fishbone.zero_ranks", [new(nodeLabel, nodeKey)]);
            if (res.Message.StartsWith("Reduced ", StringComparison.Ordinal))
            {
                int cur = FishboneTree.GetNodeRank(nodeId);
                return new("toast.fishbone.reduced", [new(nodeLabel, nodeKey), new(cur.ToString()), new((nodeDef?.MaxRank ?? 1).ToString())]);
            }
            return new("toast.fishbone.refunded_count", [new(res.RefundedNodes?.Count.ToString() ?? "1")]);
        }
        if (res.Success)
        {
            int cur = FishboneTree.GetNodeRank(nodeId);
            return new("toast.fishbone.allocated", [new(nodeLabel, nodeKey), new(cur.ToString()), new((nodeDef?.MaxRank ?? 1).ToString())]);
        }
        if (res.Message.StartsWith("Unknown fishbone", StringComparison.OrdinalIgnoreCase))
            return new("toast.fishbone.unknown");
        if (res.Message.Contains("max rank", StringComparison.OrdinalIgnoreCase))
            return new("toast.fishbone.max_rank", [new(nodeLabel, nodeKey), new((nodeDef?.MaxRank ?? 1).ToString())]);
        if (res.Message.Contains("No fishbone", StringComparison.OrdinalIgnoreCase))
            return new("toast.fishbone.no_points");
        if (res.Message.Contains("parent spine", StringComparison.OrdinalIgnoreCase))
        {
            string? parentId = nodeDef?.ParentNodeId;
            string? parentKey = !string.IsNullOrWhiteSpace(parentId) ? $"loc.fb.{parentId.ToLowerInvariant()}.name" : null;
            string parentLabel = !string.IsNullOrWhiteSpace(parentId) && Catalog.FishboneNodes.TryGetValue(parentId, out var pd) ? pd.Name : (parentId ?? string.Empty);
            return new("toast.fishbone.req_parent", [new(parentLabel, parentKey)]);
        }
        if (res.Message.Contains("mutually exclusive", StringComparison.OrdinalIgnoreCase))
        {
            string? exclId = nodeDef?.ExclusiveWithNodeId;
            string? exclKey = !string.IsNullOrWhiteSpace(exclId) ? $"loc.fb.{exclId.ToLowerInvariant()}.name" : null;
            string exclLabel = !string.IsNullOrWhiteSpace(exclId) && Catalog.FishboneNodes.TryGetValue(exclId, out var ed) ? ed.Name : (exclId ?? string.Empty);
            return new("toast.fishbone.locked_exclusive", [new(exclLabel, exclKey)]);
        }
        return new("toast.fishbone.failed", [new(res.Message)]);
    }

    internal static Rpg.Application.Contracts.StatusToastDto BuildSkillFailureToast(SkillData skill, string failureReason)
    {
        var skillArg = new Rpg.Application.Contracts.StatusToastArgDto(Loc.Key(skill.Name), skill.Name);
        if (string.IsNullOrWhiteSpace(failureReason))
            return new Rpg.Application.Contracts.StatusToastDto("toast.skill.failed", [skillArg, new(string.Empty)]);

        string? exactKey = failureReason switch
        {
            "OnCooldown" => "toast.skill.fail.on_cooldown",
            "InsufficientMana" => "toast.skill.fail.insufficient_mana",
            "InsufficientEnergy" => "toast.skill.fail.insufficient_energy",
            "InsufficientLife" => "toast.skill.fail.insufficient_life",
            "Caster cannot act." => "toast.skill.fail.cannot_act",
            "Cannot cast while dead or crowd-controlled." => "toast.skill.fail.dead_or_cc",
            "In interrupt recovery lockout." => "toast.skill.fail.interrupt_lockout",
            "Already casting a skill." => "toast.skill.fail.already_casting",
            "Attribute or level requirements not met." => "toast.skill.fail.req_not_met",
            "Cast interrupted by CC; 0 Mana spent and 0 Cooldown triggered." => "toast.skill.fail.interrupted",
            "Empty skill slot." => "toast.skill.fail.empty_slot",
            "OutOfRange" => "toast.skill.fail.out_of_range",
            "Moving into melee range." => "toast.skill.moving_into_range",
            _ => null
        };
        if (exactKey != null)
            return new Rpg.Application.Contracts.StatusToastDto("toast.skill.failed", [skillArg, new(failureReason, exactKey)]);

        int cdStart = failureReason.IndexOf("is on cooldown (", StringComparison.Ordinal);
        if (cdStart >= 0)
        {
            int numStart = cdStart + "is on cooldown (".Length;
            int numEnd = failureReason.IndexOf("s)", numStart, StringComparison.Ordinal);
            if (numEnd > numStart)
            {
                string sec = failureReason[numStart..numEnd];
                return new Rpg.Application.Contracts.StatusToastDto("toast.skill.failed_cooldown_sec", [skillArg, new(sec)]);
            }
        }

        if (failureReason.StartsWith("Insufficient ", StringComparison.Ordinal))
        {
            int needIdx = failureReason.IndexOf(" (need ", StringComparison.Ordinal);
            if (needIdx > "Insufficient ".Length)
            {
                string resource = failureReason["Insufficient ".Length..needIdx];
                int costStart = needIdx + " (need ".Length;
                int costEnd = failureReason.IndexOf(')', costStart);
                if (costEnd > costStart)
                {
                    string cost = failureReason[costStart..costEnd];
                    return new Rpg.Application.Contracts.StatusToastDto(
                        "toast.skill.failed_insufficient_need",
                        [skillArg, new(resource, $"toast.resource.{resource.ToLowerInvariant()}"), new(cost)]);
                }
            }
        }

        return new Rpg.Application.Contracts.StatusToastDto("toast.skill.failed", [skillArg, new(failureReason)]);
    }
    public float UiScalePercent { get; set; } = 100f;
    public bool IsRealTimeMode { get; set; } = false;
    public bool IsPaused => Clock.IsPaused;
    public bool UseCastWindup { get; set; } = false;

    public void SetPaused(bool paused)
    {
        Clock.IsPaused = paused;
        if (paused) MoveTargetWorld = null;
    }
    public List<string> RecentAudioVfxEvents { get; } = [];
    public List<Rpg.Application.Contracts.AudioVfxEventDto> SequencedAudioVfxEvents { get; } = [];
    public long BuildVersion { get; private set; }
    public string? TownReturnAreaId { get; private set; }
    public System.Numerics.Vector2? TownReturnPosition { get; private set; }
    public string? LastTownAreaId { get; private set; }

    public string? ResolveLastVisitedTownAreaId()
    {
        if (!string.IsNullOrWhiteSpace(LastTownAreaId) &&
            IsTownArea(LastTownAreaId) &&
            UnlockedWaypointIds.Contains(LastTownAreaId))
        {
            return LastTownAreaId;
        }

        string[] progressionTowns = ["AR16", "AR15", "AR04"];
        foreach (string townId in progressionTowns)
        {
            if (UnlockedWaypointIds.Contains(townId))
                return townId;
        }

        return UnlockedWaypointIds.FirstOrDefault(IsTownArea);
    }
    public void BumpBuildVersion() => BuildVersion++;
    private long _audioSequence;
    private readonly IReadOnlyList<BaseItemData> _cachedBaseItems;
    private readonly IReadOnlyList<AffixData> _cachedAffixes;
    private readonly IReadOnlyList<UniqueItemData> _cachedUniques;
    private readonly IReadOnlyList<string> _cachedGemPool;
    private int _floatingStagger;
    private long _visualSequence;
    private double _realTimeAccumulator;

    public const float RespawnGraceDurationSeconds = 20.0f;
    public double RespawnGraceUntilSeconds { get; private set; } = -1.0;

    public float RespawnGraceRemainingSeconds => (Player.IsAlive && Player.IsImmuneToDamage && RespawnGraceUntilSeconds > Clock.ElapsedSeconds)
        ? MathF.Max(0f, (float)(RespawnGraceUntilSeconds - Clock.ElapsedSeconds))
        : 0f;

    public void GrantRespawnGrace(float durationSeconds = RespawnGraceDurationSeconds)
    {
        RespawnGraceUntilSeconds = Clock.ElapsedSeconds + MathF.Max(0f, durationSeconds);
        Player.IsImmuneToDamage = durationSeconds > 0f;
    }

    public void ClearRespawnGrace()
    {
        RespawnGraceUntilSeconds = -1.0;
        Player.IsImmuneToDamage = false;
    }

    public GameSessionController(ulong seed = 20261114UL, bool initializeStarterLoadout = true, ContentRegistry? catalog = null)
    {
        Catalog = catalog ?? ContentCatalogLoader.GetOrLoadDefaultRuntimeCatalog();
        _cachedBaseItems = Catalog.BaseItemPool;
        _cachedAffixes = Catalog.AffixPool;
        _cachedUniques = Catalog.UniqueItemPool;
        _cachedGemPool = Catalog.SkillAndSupportIdPool;
        Rng = new SeededRng(seed);
        Events = new EventBus(Clock);
        Player = new Combatant("Ashwalker", CombatantKind.Player, 1);
        PassiveTree = new PassiveTree(Catalog.PassiveNodes.Values);
        FishboneTree = new FishboneSkillTree(Catalog.FishboneNodes.Count > 0 ? Catalog.FishboneNodes.Values : null);
        Achievements = new AchievementTracker(Catalog.Achievements.Values);
        Achievements.RegisterHandlers(Events, WorldMap, Player);
        InitializeQuestEngine();
        AttachWave2Systems();
        RegisterAudioVfxObservers();
        TriggerRuntime = CreateTriggerRuntime(seed);

        if (initializeStarterLoadout)
        {
            InitializeStarterLoadout();
        }
    }

    private TriggerRuntime CreateTriggerRuntime(ulong seed)
    {
        var runtime = new TriggerRuntime(Events, Clock, new SeededRng(seed ^ TriggerRngSalt), DoTs, Catalog.StatusEffects, SkillExecutor)
        {
            LinkedSkillProvider = EnumerateLinkedSkillTriggers,
            WeaponDamageResolver = _ => Equipment.GetEquippedWeaponAverageDamage()
        };

        runtime.RegisterAll(Catalog.Triggers.Values.Select(t => new TriggerRuntimeDefinition
        {
            Id = t.Id,
            EventKind = TriggerRuntime.MapEventKind(t.Event.ToString()),
            Chance = t.Chance,
            Priority = t.Priority,
            MinIntervalSeconds = t.MinIntervalSeconds,
            Effects = t.Effects
        }));
        runtime.RegisterLinkedSkillHandlers();
        return runtime;
    }

    /// <summary>Skill-bar skills linked with a trigger support (`SupportData.IsTriggerSupport`), resolved lazily per event.</summary>
    private IEnumerable<LinkedSkillTrigger> EnumerateLinkedSkillTriggers()
    {
        foreach (var slot in SkillBar.OrderBy(kv => kv.Key))
        {
            if (!Catalog.Skills.TryGetValue(slot.Value.SkillId, out var skill)) continue;

            List<SupportData>? supports = null;
            bool hasTrigger = false;
            foreach (var supId in slot.Value.SupportIds)
            {
                if (!Catalog.Supports.TryGetValue(supId, out var sup)) continue;
                supports ??= new List<SupportData>();
                supports.Add(sup);
                hasTrigger |= sup.ResolveTriggerKind() != SupportTriggerKind.None;
            }

            if (hasTrigger && supports != null)
            {
                yield return new LinkedSkillTrigger(Player.Id, skill, supports);
            }
        }
    }

    /// <summary>Equips canonical classless starter gear (`12` §1.3) and starts Campaign Intro in `AR01`.</summary>
    public void InitializeStarterLoadout()
    {
        Progression.UnlockedSkillIds.Clear();
        Progression.UnlockedSkillIds.AddRange(["SKL001", "SKL002", "SKL003", "SKL004", "SKL005", "SKL006", "SKL008", "SKL009"]);
        Progression.UnlockedSupportIds.Clear();
        Progression.UnlockedSupportIds.AddRange(["SUP001", "SUP002", "SUP004", "SUP006", "SUP007", "SUP008", "SUP011", "SUP012"]);

        WorldMap.ResetCampaignProgress(initialTierUnlocked: 1);
        UnlockedWaypointIds.Clear();
        UnlockedWaypointIds.Add("AR01");

        var wand = AffixAndLootGenerator.GenerateItem(
            Catalog.BaseItems["BASE001"], ItemRarity.Magic, 1, Catalog.AffixPool, Rng);
        Equipment.TryEquip(wand, Player, Events);

        // Seed starter bag items so Inventory screen preview is rich & testable out of the box
        Inventory.TryAddItem(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE004"], ItemRarity.Rare, 15, Catalog.AffixPool, Rng));
        Inventory.TryAddItem(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE006"], ItemRarity.Unique, 20, Catalog.AffixPool, Rng, Catalog.UniqueItems["UNI001"]));
        Inventory.TryAddItem(AffixAndLootGenerator.GenerateItem(Catalog.BaseItems["BASE010"], ItemRarity.Common, 1, Catalog.AffixPool, Rng));

        SkillBar[1] = ("SKL001", ["SUP001", "SUP002"]);
        SkillBar[2] = ("SKL006", ["SUP004", "SUP012"]);
        SkillBar[3] = ("SKL004", ["SUP006", "SUP011"]);
        SkillBar[4] = ("SKL002", ["SUP011"]);

        SeedStarterCraftingResources();
        EnterArea("AR01", 1);
    }

    public void EnterArea(string areaId, int tier = 1, bool forcePrivateInstance = false, bool preserveSpireRun = false)
    {
        MapData? map;
        bool isTown = IsTownArea(areaId);
        if (isTown)
        {
            string nextHubTarget = !WorldMap.CompletedActIds.Contains("ACT01")
                ? (WorldMap.ClearedAreaIds.Contains("AR05") ? "AR06" : "AR05")
                : !WorldMap.CompletedActIds.Contains("ACT02")
                    ? (WorldMap.ClearedAreaIds.Contains("AR02") ? "AR07" : "AR02")
                    : !WorldMap.CompletedActIds.Contains("ACT03")
                        ? (WorldMap.ClearedAreaIds.Contains("AR08") ? "AR03" : "AR08")
                        : "AR09";

            Catalog.Maps.TryGetValue(areaId, out var baseHub);
            if (baseHub == null) Catalog.Maps.TryGetValue("AR04", out baseHub);
            map = new MapData
            {
                Id = areaId,
                Name = baseHub?.Name ?? "loc.map.ar04.name",
                Kind = MapKind.Campaign,
                RecommendedLevel = 1,
                Tileset = baseHub?.Tileset ?? "hub",
                Layout = MapLayoutKey.Hub,
                SizePreset = MapSizePreset.Small,
                SpawnBudget = 0,
                SpawnTableId = baseHub?.SpawnTableId ?? Catalog.LootTables.Keys.First(),
                MapModifiersAllowed = false,
                MaxMapModifiers = 0,
                Exits = [new MapExitDef(nextHubTarget), new MapExitDef("AR05"), new MapExitDef("AR02"), new MapExitDef("AR08"), new MapExitDef("AR01"), new MapExitDef("AR09")],
                Checkpoints = [new System.Numerics.Vector2(0, 0)],
                VignetteKey = baseHub?.VignetteKey ?? "vig.ar04",
                MotifKey = baseHub?.MotifKey ?? "motif.lamps"
            };
            IsPrivateMapInstance = false;
            ActiveFieldZoneId = null;
            RefillAllFlaskCharges();
        }
        else if (!Catalog.Maps.TryGetValue(areaId, out map))
        {
            return;
        }

        // Canonical Ashwalker lore places SB02 (Kennel-Master Vorn) in AR02 when SB02 is present in the catalog.
        if (string.Equals(map.Id, "AR02", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrEmpty(map.BossId) &&
            Catalog.Monsters.ContainsKey("SB02"))
        {
            map = map with { BossId = "SB02" };
        }

        ulong? explicitSeed = forcePrivateInstance ? null : ChannelAreaSeedResolver?.Invoke(areaId);
        if (!isTown) IsPrivateMapInstance = true;

        var spawned = WorldMap.EnterArea(
            map,
            Player,
            Catalog.LootTables,
            Catalog.FrozenMonsters,
            Catalog.MapModifierPool,
            Catalog.MonsterModPool,
            SpawnSystem,
            Rng,
            Events,
            tier,
            explicitAreaSeed: explicitSeed);

        ActiveMonsters.Clear();
        ActiveRarePacks.Clear();
        ActiveBossChoreographer = null;
        LastTalkedNpcId = null;
        _announcedBossAggroIds.Clear();
        _transitionAddIds.Clear();
        _enragedBossIds.Clear();
        _ambushGuardianIds.Clear();
        _summonedMinionIds.Clear();
        _hymnBuffedIds.Clear();
        _warBannerAuraBuffedIds.Clear();
        _sanctuaryAuraBuffedIds.Clear();
        _rareVeinGuardianIds.Clear();
        _pendingDeathBursts.Clear();
        bool mirrorFieldSession = IsMirroredFieldSession && !isTown;
        if (!mirrorFieldSession)
        {
            ActiveMonsters.AddRange(spawned);
        }
        if (!preserveSpireRun)
        {
            ActiveSpireFloor = null;
            IsCurrentSpireFloorCleared = false;
            SpireRun.AbandonRun();
        }
        if (!isTown && !mirrorFieldSession)
        {
            foreach (var elite in ActiveMonsters)
            {
                if (elite.Rarity == MonsterRarity.Rare || elite.Template.Kind == CombatantKind.EliteMonster)
                {
                    if (elite.RarePack != null) ActiveRarePacks[elite.Combatant.Id] = elite.RarePack;
                    else RollRareAffixPack(elite, 2);
                }
            }
        }
        FloatingNumbers.Clear();
        GroundLoot.Clear();
        VisualPings.Clear();
        MoveTargetWorld = null;
        ClearRespawnGrace();
        if (mirrorFieldSession) HazardSystem.Clear();
        else HazardSystem.InitializeAreaHazards(areaId, Catalog.HazardPool, Rng, WorldMap.CurrentMapInstance);

        UnlockedWaypointIds.Add(areaId);
        if (isTown)
        {
            LastTownAreaId = areaId;
            if (areaId == "AR04") UnlockedWaypointIds.Add("AR05");
            RefillAllFlaskCharges();
        }
        else if (areaId is "AR08" or "AR03")
        {
            UnlockManualLore("LRE012");
        }
        else if (string.Equals(TownReturnAreaId, areaId, StringComparison.OrdinalIgnoreCase))
        {
            TownReturnAreaId = null;
            TownReturnPosition = null;
        }
        foreach (var grant in Quests.RecordProgress(QuestObjectiveKind.EnterArea, areaId, 1, playerLevel: Progression.Level))
            ApplyQuestRewards(grant);

        foreach (var lore in Catalog.LoreEntries.Values)
        {
            if (lore.UnlockEvent == "AreaEntered" && lore.UnlockRefId == areaId)
                UnlockedLoreIds.Add(lore.Id);
        }

        string enteredAreaName = Loc.Key(map.Name);
        SetStatusToast(
            $"Entered {enteredAreaName} (Lv.{WorldMap.EffectiveMonsterLevel})",
            new Rpg.Application.Contracts.StatusToastDto(
                "toast.map.entered",
                [new(enteredAreaName, map.Name), new(WorldMap.EffectiveMonsterLevel.ToString())]));
    }

    public bool TravelToWaypoint(string areaId, int tier = 1)
    {
        if (!UnlockedWaypointIds.Contains(areaId))
        {
            string lockedMapKey = Catalog.Maps.TryGetValue(areaId, out var lockedMap)
                ? lockedMap.Name
                : $"loc.map.{areaId.ToLowerInvariant()}.name";
            string lockedMapName = Loc.Key(lockedMapKey);
            SetStatusToast(
                $"Waypoint {areaId} locked — advance campaign to unlock.",
                new Rpg.Application.Contracts.StatusToastDto(
                    "toast.map.waypoint_locked",
                    [new(lockedMapName, lockedMapKey)]));
            return false;
        }
        EnterArea(areaId, tier);
        return true;
    }

    /// <summary>Opens a fresh procedural Map Instance (new RNG seed, terrain, shrines, and modifiers).</summary>
    public bool OpenNewMapInstance(string? areaId = null, int? tier = null)
    {
        string targetId = string.IsNullOrWhiteSpace(areaId) ? (WorldMap.CurrentArea?.Id ?? "AR01") : areaId;
        if (!UnlockedWaypointIds.Contains(targetId) &&
            !Catalog.Maps.ContainsKey(targetId))
        {
            return false;
        }
        int effectiveTier = tier ?? WorldMap.CurrentEndgameTier;
        EnterArea(targetId, effectiveTier, forcePrivateInstance: true);
        string mapKey = Catalog.Maps.TryGetValue(targetId, out var targetMap)
            ? targetMap.Name
            : $"loc.map.{targetId.ToLowerInvariant()}.name";
        string mapName = Loc.Key(mapKey);
        string seedHex = $"{WorldMap.CurrentAreaSeed:X8}";
        SetStatusToast(
            $"Opened private instance of {targetId} (Seed 0x{seedHex})",
            new Rpg.Application.Contracts.StatusToastDto(
                "toast.map.private_instance",
                [new(mapName, mapKey), new(seedHex)]));
        return true;
    }

    public System.Numerics.Vector2? GetExitPortalWorldPosition()
    {
        var map = WorldMap.CurrentArea;
        if (map == null || map.Exits.Count == 0) return null;
        if (WorldMap.CurrentMapInstance != null)
            return WorldMap.CurrentMapInstance.ExitPortalPosition;

        return map.SpawnPoints.Count > 0
            ? map.SpawnPoints[^1] + new System.Numerics.Vector2(5f, 0f)
            : new System.Numerics.Vector2(10f, 0f);
    }

    public string? GetNextExitAreaId()
    {
        var map = WorldMap.CurrentArea;
        if (map == null || map.Exits.Count == 0) return null;

        return map.Id switch
        {
            "AR01" => "AR04",
            "AR04" => !WorldMap.CompletedActIds.Contains("ACT01")
                ? (WorldMap.ClearedAreaIds.Contains("AR05") ? "AR06" : "AR05")
                : !WorldMap.CompletedActIds.Contains("ACT02")
                    ? (WorldMap.ClearedAreaIds.Contains("AR02") ? "AR07" : "AR02")
                    : !WorldMap.CompletedActIds.Contains("ACT03")
                        ? (WorldMap.ClearedAreaIds.Contains("AR08") ? "AR03" : "AR08")
                        : "AR09",
            "AR03" => "AR04",
            "AR15" => "AR02",
            "AR16" => "AR08",
            _ => map.Exits[0].ToAreaId
        };
    }

    public bool TryUseExitPortalAt(System.Numerics.Vector2 worldPos, float radiusMeters = 2.4f)
    {
        HandleDefeatedMonsters();

        var map = WorldMap.CurrentArea;
        var exitWorld = GetExitPortalWorldPosition();
        if (map == null || exitWorld == null || map.Exits.Count == 0) return false;
        if (System.Numerics.Vector2.DistanceSquared(worldPos, exitWorld.Value) > radiusMeters * radiusMeters)
            return false;

        var primaryExit = map.Exits[0];
        if (!WorldMap.CanUseExit(primaryExit, Catalog.Acts))
        {
            if (!string.IsNullOrWhiteSpace(map.BossId) && Catalog.Monsters.TryGetValue(map.BossId, out var bossDef))
            {
                string bossName = Loc.Key(bossDef.Name);
                SetStatusToast(
                    $"Exit locked — defeat {bossName} first!",
                    new Rpg.Application.Contracts.StatusToastDto("toast.map.exit_locked_boss", [new(bossName, bossDef.Name)]));
            }
            else
            {
                SetStatusToast(
                    "Exit locked — defeat area boss first!",
                    new Rpg.Application.Contracts.StatusToastDto("toast.map.exit_locked_generic"));
            }
            return false;
        }

        string targetArea = GetNextExitAreaId() ?? primaryExit.ToAreaId;

        if (map.Id == "AR01")
        {
            WorldMap.ClearedAreaIds.Add("AR01");
            UnlockedWaypointIds.UnionWith(["AR04", "AR05"]);
        }
        else if (map.Id == "AR05")
        {
            WorldMap.ClearedAreaIds.Add("AR05");
            UnlockedWaypointIds.Add("AR06");
        }
        else if (map.Id == "AR06")
        {
            WorldMap.ClearedAreaIds.Add("AR06");
            WorldMap.CompletedActIds.Add("ACT01");
            UnlockedWaypointIds.UnionWith(["AR02", "AR04", "AR15"]);
            UnlockManualLore("LRE010", "LRE015");
        }
        else if (map.Id == "AR02")
        {
            WorldMap.ClearedAreaIds.Add("AR02");
            UnlockedWaypointIds.Add("AR07");
        }
        else if (map.Id == "AR07")
        {
            WorldMap.ClearedAreaIds.Add("AR07");
            WorldMap.CompletedActIds.Add("ACT02");
            UnlockedWaypointIds.UnionWith(["AR08", "AR16"]);
            UnlockManualLore("LRE011", "LRE014");
        }
        else if (map.Id == "AR08")
        {
            WorldMap.ClearedAreaIds.Add("AR08");
            UnlockedWaypointIds.Add("AR03");
            UnlockManualLore("LRE012");
        }
        else if (map.Id == "AR03")
        {
            WorldMap.ClearedAreaIds.Add("AR03");
            WorldMap.CompletedActIds.Add("ACT03");
            WorldMap.UnlockEndgameTiers(4);
            UnlockedWaypointIds.UnionWith(["AR01", "AR02", "AR03", "AR04", "AR05", "AR06", "AR07", "AR08", "AR09"]);
            UnlockManualLore("LRE012");
        }
        else if (map.Id == "AR09")
        {
            WorldMap.ClearedAreaIds.Add("AR09");
            UnlockedWaypointIds.UnionWith(["AR10", "AR11", "AR12", "AR13"]);
        }
        else if (map.Id is "AR10" or "AR11" or "AR12" or "AR13")
        {
            WorldMap.ClearedAreaIds.Add(map.Id);
            UnlockedWaypointIds.Add("AR14");
        }
        else
        {
            WorldMap.ClearedAreaIds.Add(map.Id);
            UnlockedWaypointIds.Add(targetArea);
        }

        EnterArea(targetArea, WorldMap.CurrentEndgameTier);
        return true;
    }
}
