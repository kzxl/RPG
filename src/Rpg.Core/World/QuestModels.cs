namespace Rpg.Core.World;

public enum QuestCategory
{
    Main,
    Side,
    Bounty,
    Event
}

/// <summary>Reset cadence for repeatable quests (persisted as a string in <c>QuestDefinition.RepeatablePolicy</c>).</summary>
public enum RepeatablePolicy
{
    None,
    Daily,
    Weekly
}

public enum QuestStatus
{
    Locked,
    Available,
    Active,
    ReadyToTurnIn,
    Completed
}

public enum QuestObjectiveKind
{
    EnterArea,
    KillMonster,
    KillByTag,
    KillBoss,
    TalkNpc,
    InteractProp,
    CollectItem,
    CraftItem,
    ReachLevel,
    HaveFlag
}

public sealed record QuestObjectiveDef(
    string Id,
    QuestObjectiveKind Kind,
    string RefId,
    int RequiredCount = 1,
    bool Optional = false,
    string? DescriptionKey = null,
    IReadOnlyList<string>? OnCompleteFlags = null);

public sealed record QuestStepDef(
    string Id,
    string ObjectiveKey,
    string? TargetAreaId,
    IReadOnlyList<QuestObjectiveDef> Objectives);

public sealed record QuestRewardDef(
    long Xp = 0,
    long FlameDust = 0,
    string? DropTableId = null,
    int PassivePoints = 0,
    IReadOnlyList<string>? UnlockWaypointIds = null,
    string? UnlockActId = null,
    IReadOnlyList<string>? SetFlags = null);

public sealed record QuestDefinition(
    string Id,
    string ActId,
    QuestCategory Category,
    string TitleKey,
    string SummaryKey,
    int MinLevel,
    IReadOnlyList<string> PrerequisiteQuestIds,
    IReadOnlyList<string> RequiredFlags,
    string? GiverNpcId,
    string? TurnInNpcId,
    bool AutoAccept,
    IReadOnlyList<QuestStepDef> Steps,
    QuestRewardDef Rewards,
    string RepeatablePolicy = "None",
    string? LiveEventCode = null,
    string? ChoiceGroupId = null,
    string? ChoiceOptionId = null)
{
    /// <summary>Option identifier recorded when this quest is chosen inside its <see cref="ChoiceGroupId"/>.</summary>
    public string GetResolvedChoiceOptionId() => string.IsNullOrWhiteSpace(ChoiceOptionId) ? Id : ChoiceOptionId.Trim();

    /// <summary>Parses the string RepeatablePolicy leniently; unknown or empty values resolve to None.</summary>
    public RepeatablePolicy GetRepeatablePolicy()
        => Enum.TryParse<RepeatablePolicy>(RepeatablePolicy, ignoreCase: true, out var parsed) ? parsed : Rpg.Core.World.RepeatablePolicy.None;
}

public sealed class QuestProgressState
{
    public string QuestId { get; init; } = string.Empty;
    public QuestStatus Status { get; set; } = QuestStatus.Locked;
    public int CurrentStepIndex { get; set; }
    public Dictionary<string, int> ObjectiveCounts { get; } = new(StringComparer.Ordinal);
}

public sealed record QuestRewardGrant(
    string QuestId,
    string Title,
    QuestRewardDef Rewards);
