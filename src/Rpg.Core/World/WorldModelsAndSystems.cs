using System.Numerics;
using Rpg.Core.Combat;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.World;

public enum MapKind
{
    Campaign,
    Dungeon,
    EndgameMap
}

public enum MapLayoutKey
{
    Linear,
    Rooms,
    Hub,
    ArenaSingle,
    Crossroads,
    CourtyardGrid,
    CanyonSplit,
    SpiralDescent
}

public enum MapSizePreset
{
    Small,
    Medium,
    Large
}

public enum RespawnPolicy
{
    OnEnter,
    Never
}

public enum ExitGateType
{
    None,
    BossAlive,
    ActCompleted,
    QuestFlag
}

public sealed record MapExitDef(string ToAreaId, ExitGateType Gate = ExitGateType.None);

public sealed record MapData
{
    public bool IsTown => Layout == MapLayoutKey.Hub;
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public MapKind Kind { get; init; } = MapKind.Campaign;
    public int RecommendedLevel { get; init; } = 1;
    public string Tileset { get; init; } = "fields";
    public MapLayoutKey Layout { get; init; } = MapLayoutKey.Linear;
    public MapSizePreset SizePreset { get; init; } = MapSizePreset.Medium;
    public int SpawnBudget { get; init; } = 20;
    public string SpawnTableId { get; init; } = string.Empty;
    public string LootTableId { get; init; } = string.Empty;
    public bool MapModifiersAllowed { get; init; }
    public int MaxMapModifiers { get; init; } = 5;
    public bool MapModifiersApplyToBoss { get; init; } = true;
    public RespawnPolicy RespawnPolicy { get; init; } = RespawnPolicy.OnEnter;
    public IReadOnlyList<MapExitDef> Exits { get; init; } = [];
    public string? BossId { get; init; }
    public IReadOnlyList<string> AchievementIds { get; init; } = [];
    public int EndgameTierBase { get; init; } = 20;
    public IReadOnlyList<Vector2> SpawnPoints { get; init; } = [];
    public IReadOnlyList<Vector2> Checkpoints { get; init; } = [];
    public string VignetteKey { get; init; } = string.Empty;
    public string MotifKey { get; init; } = string.Empty;
}

public enum ActGateType
{
    None,
    ActCompleted,
    ExitReached
}

public enum ActCompletionType
{
    ExitReached,
    BossKilled,
    AreaCleared
}

public sealed record ActUnlockDef(string Kind, string RefId);

public sealed record ActData
{
    public string Id { get; init; } = string.Empty;
    public string TitleKey { get; init; } = string.Empty;
    public int Order { get; init; }
    public IReadOnlyList<string> AreaIds { get; init; } = [];
    public ActGateType GateInType { get; init; } = ActGateType.None;
    public string GateInRefId { get; init; } = string.Empty;
    public ActCompletionType CompletionType { get; init; } = ActCompletionType.ExitReached;
    public string CompletionRefId { get; init; } = string.Empty;
    public IReadOnlyList<ActUnlockDef> Unlocks { get; init; } = [];
    public string FlavorKey { get; init; } = string.Empty;
}

public sealed record LootTableEntry(string RefId, int Weight, int MinCount = 1, int MaxCount = 1, int MinItemLevel = 1);

public sealed record BossGuarantees(int Unique = 1, int Rare = 3, int SkillGem = 1);

public sealed record LootTableData
{
    public string Id { get; init; } = string.Empty;
    public string Kind { get; init; } = "Loot"; // "Loot" or "Spawn"
    public float BaseDropChance { get; init; } = 0.35f;
    public int CommonWeight { get; init; } = 600;
    public int MagicWeight { get; init; } = 300;
    public int RareWeight { get; init; } = 95;
    public int UniqueWeight { get; init; } = 5;
    public IReadOnlyList<LootTableEntry> Entries { get; init; } = [];
    public BossGuarantees? BossGuarantees { get; init; }
}

public enum MapModifierScope
{
    Monster,
    Player,
    Loot
}

public sealed record MapModifierData
{
    public string Id { get; init; } = string.Empty;
    public string NameKey { get; init; } = string.Empty;
    public MapModifierScope Scope { get; init; } = MapModifierScope.Monster;
    public required Modifier Modifier { get; init; }
    public int Weight { get; init; } = 100;
    public string RequiresMapFlag { get; init; } = "mapModifiersAllowed";
}

public sealed record HazardData
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public IReadOnlyList<string> AreaIds { get; init; } = [];
    public float WindupSeconds { get; init; } = 0.7f;
    public float ActiveSeconds { get; init; } = 2.0f;
    public float CooldownSeconds { get; init; } = 5.0f;
    public float RadiusMeters { get; init; } = 3.0f;
    public float LineWidthMeters { get; init; }
    public DamageType DamageType { get; init; } = DamageType.Fire;
    public float BaseDamage { get; init; } = 30f;
    public float TickDpsMaxEhpFraction { get; init; }
    public string StatusId { get; init; } = string.Empty;
    public float StatusDurationSeconds { get; init; } = 4.0f;
}

public enum AchievementCategory
{
    Combat,
    Progression,
    Loot,
    Endgame,
    Secrets
}

public sealed record AchievementRequirement(
    string Event,
    int Count = 1,
    string RefId = "",
    int Modifiers = 0);

public sealed record AchievementData
{
    public string Id { get; init; } = string.Empty;
    public string NameKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public AchievementCategory Category { get; init; } = AchievementCategory.Combat;
    public bool Hidden { get; init; }
    public IReadOnlyList<AchievementRequirement> Requirements { get; init; } = [];
    public string RewardTextKey { get; init; } = string.Empty;
    public long RewardFlameDust { get; init; }
    public long RewardBonusXp { get; init; }
    public string? RewardTitleKey { get; init; }
}

public enum LoreKind
{
    Area,
    Monster,
    Boss,
    Item,
    Faction,
    LoreFragment,
    Tip
}

public sealed record LoreEntryData
{
    public string Id { get; init; } = string.Empty;
    public LoreKind Kind { get; init; }
    public string Name { get; init; } = string.Empty;
    public string BodyKey { get; init; } = string.Empty;
    public string IntroKey { get; init; } = string.Empty;
    public string UnlockEvent { get; init; } = "AreaEntered";
    public string UnlockRefId { get; init; } = string.Empty;
    public bool Hidden { get; init; }
    public int MaxWords { get; init; } = 80;
}
