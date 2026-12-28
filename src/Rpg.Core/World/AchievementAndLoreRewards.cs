namespace Rpg.Core.World;

/// <summary>Concrete gameplay reward granted once when an achievement unlocks.</summary>
public sealed record AchievementRewardGrant(long FlameDust, long BonusXp, string? TitleKey);

/// <summary>Lore Codex milestone reached when the unlocked lore count crosses <see cref="RequiredCount"/>.</summary>
public sealed record LoreCodexMilestone(int RequiredCount, long FlameDust, long BonusXp, int BonusPassivePoints, string FlagId);

public static class AchievementRewardEvaluator
{
    /// <summary>Fallback Flame Dust for legacy achievement entries that define no reward.</summary>
    public const long DefaultFlameDust = 25;

    /// <summary>Fallback bonus XP for legacy achievement entries that define no reward.</summary>
    public const long DefaultBonusXp = 100;

    public const string ClaimFlagPrefix = "ACH_REWARD_";

    /// <summary>Story flag that marks the achievement reward as claimed (save/reload idempotency).</summary>
    public static string ClaimFlagFor(string achievementId) => ClaimFlagPrefix + achievementId;

    public static AchievementRewardGrant Resolve(AchievementData achievement)
    {
        ArgumentNullException.ThrowIfNull(achievement);
        long dust = achievement.RewardFlameDust > 0 ? achievement.RewardFlameDust : DefaultFlameDust;
        long xp = achievement.RewardBonusXp > 0 ? achievement.RewardBonusXp : DefaultBonusXp;
        string? title = string.IsNullOrWhiteSpace(achievement.RewardTitleKey) ? null : achievement.RewardTitleKey;
        return new AchievementRewardGrant(dust, xp, title);
    }

    /// <summary>
    /// Returns grants for unlocked achievements whose claim flag is absent, in ordinal id order.
    /// Unknown ids are skipped. Does not mutate <paramref name="claimedFlags"/>.
    /// </summary>
    public static IReadOnlyList<(string AchievementId, string FlagId, AchievementRewardGrant Grant)> EvaluateUnclaimed(
        IEnumerable<string> unlockedAchievementIds,
        IReadOnlyDictionary<string, AchievementData> catalog,
        ISet<string> claimedFlags)
    {
        var result = new List<(string, string, AchievementRewardGrant)>();
        foreach (string id in unlockedAchievementIds.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            string flag = ClaimFlagFor(id);
            if (claimedFlags.Contains(flag)) continue;
            if (!catalog.TryGetValue(id, out var def)) continue;
            result.Add((id, flag, Resolve(def)));
        }
        return result;
    }
}

public static class LoreCodexRewardEvaluator
{
    public static readonly IReadOnlyList<LoreCodexMilestone> Milestones =
    [
        new(5, 50, 250, 0, "LORE_CODEX_MILESTONE_05"),
        new(10, 100, 600, 0, "LORE_CODEX_MILESTONE_10"),
        new(20, 200, 1500, 0, "LORE_CODEX_MILESTONE_20"),
        new(25, 250, 2000, 1, "LORE_CODEX_MILESTONE_25"),
        new(35, 350, 3500, 0, "LORE_CODEX_MILESTONE_35"),
        new(50, 500, 6000, 1, "LORE_CODEX_MILESTONE_50"),
    ];

    /// <summary>
    /// Returns milestones crossed by <paramref name="unlockedLoreCount"/> whose flag is not yet claimed,
    /// in ascending order. Does not mutate <paramref name="claimedFlags"/>.
    /// </summary>
    public static IReadOnlyList<LoreCodexMilestone> EvaluateNewMilestones(int unlockedLoreCount, ISet<string> claimedFlags)
    {
        ArgumentNullException.ThrowIfNull(claimedFlags);
        var result = new List<LoreCodexMilestone>();
        foreach (var m in Milestones)
        {
            if (unlockedLoreCount < m.RequiredCount) break;
            if (!claimedFlags.Contains(m.FlagId)) result.Add(m);
        }
        return result;
    }
}
