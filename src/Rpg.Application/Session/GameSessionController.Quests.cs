using Rpg.Content;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Items;
using Rpg.Core.Save;
using Rpg.Core.World;

namespace Rpg.Application.Session;

public sealed partial class GameSessionController
{
    public QuestEngine Quests { get; private set; } = null!;

    private void InitializeQuestEngine()
    {
        Quests = new QuestEngine(Catalog.Quests, StoryFlags);
        Quests.InitializeAndEvaluateAutoAccepts(Progression.Level);
        BumpBuildVersion();
    }

    public (bool Success, string Message, IReadOnlyList<NpcDialogueLine> Lines) TalkToNpc(string npcId)
    {
        if (string.IsNullOrWhiteSpace(npcId))
            return (false, "Invalid NPC ID.", []);

        NpcDefinition? npc = Catalog.Npcs.TryGetValue(npcId, out var fromCat)
            ? fromCat
            : NpcCatalog.DefaultNpcs.FirstOrDefault(n => n.Id.Equals(npcId, StringComparison.OrdinalIgnoreCase));
        if (npc == null)
            return (false, $"NPC '{npcId}' not found.", []);

        LastTalkedNpcId = npc.Id;
        Events.Publish(new CombatEvent(CombatEventKind.NpcTalked, Player.Id, Guid.Empty, RefId: npc.Id));
        var completed = Quests.RecordProgress(QuestObjectiveKind.TalkNpc, npc.Id, 1, playerLevel: Progression.Level);
        foreach (var grant in completed)
            ApplyQuestRewards(grant);

        if (npc.Id.Equals("NPC_ODVAR", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE016");
        }
        else if (npc.Id.Equals("NPC_CORVIN", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE010", "LRE015");
        }
        else if (npc.Id.Equals("NPC_ROOK", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE011");
            if (StoryFlags.Contains("B02_DEFEATED") || StoryFlags.Contains("ACT1_COMPLETE") || StoryFlags.Contains("ACT2_COMPLETE"))
                UnlockManualLore("LRE014");
            if (StoryFlags.Contains("B01_DEFEATED") || StoryFlags.Contains("ACT3_COMPLETE") || StoryFlags.Contains("SPIRE_MILESTONE_5"))
                UnlockManualLore("LRE058");
        }
        else if (npc.Id.Equals("NPC_ILVARA_LECTERN", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE011", "LRE014", "LRE055");
        }
        else if (npc.Id.Equals("NPC_ELIRA", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE050");
        }
        else if (npc.Id.Equals("NPC_ASSAYER", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE053");
        }
        else if (npc.Id.Equals("NPC_SMITH", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE054");
        }
        else if (npc.Id.Equals("NPC_BREN", StringComparison.OrdinalIgnoreCase)
            || npc.Id.Equals("NPC_KESTREL", StringComparison.OrdinalIgnoreCase)
            || npc.Id.Equals("NPC_ORIN", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE051");
        }
        else if (npc.Id.Equals("NPC_SOREN", StringComparison.OrdinalIgnoreCase)
            || npc.Id.Equals("NPC_MARA", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE052");
        }
        else if (npc.Id.Equals("NPC_TORVIK", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE056");
        }
        else if (npc.Id.Equals("NPC_SELA", StringComparison.OrdinalIgnoreCase))
        {
            UnlockManualLore("LRE057");
        }

        var unlockedLines = npc.Lines.Where(l => Quests.EvaluateCondition(l.UnlockCondition)).ToList();
        if (completed.Count > 0)
        {
            var doneTitleKey = Catalog.Quests.TryGetValue(completed[0].QuestId, out var cDef) ? cDef.TitleKey : null;
            SetStatusToast(
                $"Quest completed: {completed[0].Title}",
                new Rpg.Application.Contracts.StatusToastDto("toast.quest.completed", [new(completed[0].Title, doneTitleKey)]));
        }
        else
        {
            string npcKey = $"loc.npc.{npc.Id.ToLowerInvariant()}.name";
            SetStatusToast(
                $"Spoke with {npc.Name}.",
                new Rpg.Application.Contracts.StatusToastDto("toast.npc.spoke", [new(npc.Name, npcKey)]));
        }
        return (true, LastStatusToast, unlockedLines);
    }

    public (bool Success, string Message) AcceptQuest(string questId)
    {
        bool ok = Quests.AcceptQuest(questId, Progression.Level);
        bool foundDef = Catalog.Quests.TryGetValue(questId, out var def);
        string title = foundDef && def != null ? Loc.Key(def.TitleKey) : questId;
        if (!ok)
        {
            SetStatusToast(
                $"Cannot accept quest '{questId}'.",
                new Rpg.Application.Contracts.StatusToastDto("toast.quest.cannot_accept", [new(title, def?.TitleKey)]));
            return (false, LastStatusToast);
        }
        BumpBuildVersion();
        SetStatusToast(
            $"Accepted quest: {title}",
            new Rpg.Application.Contracts.StatusToastDto("toast.quest.accepted", [new(title, def?.TitleKey)]));
        return (true, LastStatusToast);
    }

    public (bool Success, string Message) TurnInQuest(string questId, string? npcId = null)
    {
        var grant = Quests.TurnInQuest(questId, npcId, Progression.Level);
        if (grant == null)
        {
            bool foundDef = Catalog.Quests.TryGetValue(questId, out var nrDef);
            string title = foundDef && nrDef != null ? Loc.Key(nrDef.TitleKey) : questId;
            SetStatusToast(
                $"Quest '{questId}' is not ready to turn in.",
                new Rpg.Application.Contracts.StatusToastDto("toast.quest.not_ready", [new(title, nrDef?.TitleKey)]));
            return (false, LastStatusToast);
        }
        ApplyQuestRewards(grant);
        BumpBuildVersion();
        Events.Publish(new CombatEvent(CombatEventKind.QuestCompleted, Player.Id, Guid.Empty, RefId: grant.QuestId));
        string? doneKey = Catalog.Quests.TryGetValue(grant.QuestId, out var doneDef) ? doneDef.TitleKey : null;
        SetStatusToast(
            $"Completed quest: {grant.Title} (+{grant.Rewards.Xp} XP)",
            new Rpg.Application.Contracts.StatusToastDto("toast.quest.completed_xp", [new(grant.Title, doneKey), new(grant.Rewards.Xp.ToString())]));
        return (true, LastStatusToast);
    }

    /// <summary>Story-flag prefixes that persist the last applied bounty rollover periods through StoryFlags save/load.</summary>
    public const string DailyBountyPeriodFlagPrefix = "BOUNTY_DAILY_PERIOD=";
    public const string WeeklyBountyPeriodFlagPrefix = "BOUNTY_WEEKLY_PERIOD=";

    /// <summary>Returns the chosen option for a branching quest choice group, or null when still open.</summary>
    public string? GetChosenQuestOption(string choiceGroupId) => Quests.GetChosenOption(choiceGroupId);

    /// <summary>Resets completed repeatable Bounty quests of the given cadence so they can be accepted again.</summary>
    public IReadOnlyList<string> ResetRepeatableBounties(RepeatablePolicy policy)
    {
        var reset = Quests.ResetRepeatableBounties(QuestCategory.Bounty, policy, Progression.Level);
        if (reset.Count > 0)
        {
            BumpBuildVersion();
            string policyKey = $"loc.bounty.policy.{policy.ToString().ToLowerInvariant()}";
            SetStatusToast(
                $"{policy} bounties refreshed ({reset.Count}).",
                new Rpg.Application.Contracts.StatusToastDto("toast.bounty.refreshed", [new(policy.ToString(), policyKey), new(reset.Count.ToString())]));
        }
        return reset;
    }

    /// <summary>
    /// Deterministic UTC rollover: resets Daily bounties once per UTC day and Weekly bounties once per UTC week
    /// (weeks start Monday 00:00 UTC). Applied periods are stored in StoryFlags so reloading a save never double-resets.
    /// </summary>
    public (IReadOnlyList<string> DailyReset, IReadOnlyList<string> WeeklyReset) RolloverRepeatableBounties(DateTimeOffset nowUtc)
    {
        long dayIndex = (long)Math.Floor((nowUtc.UtcDateTime - DateTime.UnixEpoch).TotalDays);
        // 1970-01-01 was a Thursday; shift by 3 days so week boundaries fall on Monday.
        long weekIndex = (long)Math.Floor((dayIndex + 3) / 7.0);

        IReadOnlyList<string> daily = [];
        IReadOnlyList<string> weekly = [];
        if (TryAdvanceBountyPeriod(DailyBountyPeriodFlagPrefix, dayIndex))
            daily = ResetRepeatableBounties(RepeatablePolicy.Daily);
        if (TryAdvanceBountyPeriod(WeeklyBountyPeriodFlagPrefix, weekIndex))
            weekly = ResetRepeatableBounties(RepeatablePolicy.Weekly);
        return (daily, weekly);
    }

    private bool TryAdvanceBountyPeriod(string prefix, long period)
    {
        long? last = null;
        foreach (string flag in StoryFlags)
        {
            if (flag.StartsWith(prefix, StringComparison.Ordinal) &&
                long.TryParse(flag.AsSpan(prefix.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long parsed))
            {
                last = last.HasValue ? Math.Max(last.Value, parsed) : parsed;
            }
        }
        if (last.HasValue && period <= last.Value) return false;
        StoryFlags.RemoveWhere(f => f.StartsWith(prefix, StringComparison.Ordinal));
        StoryFlags.Add(prefix + period.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // The very first observation only anchors the period; it never wipes an in-progress bounty.
        return last.HasValue;
    }

    /// <summary>Advances CollectItem quest objectives (bounties) for an item/material picked up or granted to the player.</summary>
    public void RecordQuestItemCollected(string itemOrMaterialId, int count = 1)
    {
        if (string.IsNullOrWhiteSpace(itemOrMaterialId) || count <= 0) return;
        var completed = Quests.RecordProgress(QuestObjectiveKind.CollectItem, itemOrMaterialId, count, playerLevel: Progression.Level);
        foreach (var grant in completed)
            ApplyQuestRewards(grant);
        BumpBuildVersion();
    }

    public void RecordPartyKillQuestCredit(string monsterTemplateId, bool isBoss)
    {
        if (string.IsNullOrWhiteSpace(monsterTemplateId)) return;
        var kind = isBoss ? QuestObjectiveKind.KillBoss : QuestObjectiveKind.KillMonster;
        var completed = Quests.RecordProgress(kind, monsterTemplateId, 1, playerLevel: Progression.Level);
        foreach (var grant in completed)
            ApplyQuestRewards(grant);
    }

    internal void UnlockManualLore(params string[] loreIds)
    {
        foreach (string id in loreIds)
        {
            if (Catalog.LoreEntries.ContainsKey(id))
                UnlockedLoreIds.Add(id);
        }
        ProcessAchievementAndLoreRewards();
    }

    private void ApplyQuestRewards(QuestRewardGrant grant)
    {
        var r = grant.Rewards;
        if (r.Xp > 0) GrantXpWithEventBonus(r.Xp);
        if (r.PassivePoints > 0) Progression.GrantBonusPassivePoints(r.PassivePoints);
        if (r.UnlockWaypointIds is { Count: > 0 }) UnlockedWaypointIds.UnionWith(r.UnlockWaypointIds);
        if (!string.IsNullOrWhiteSpace(r.UnlockActId)) WorldMap.CompletedActIds.Add(r.UnlockActId);
        if (r.SetFlags is { Count: > 0 })
        {
            if (r.SetFlags.Contains("PROLOGUE_DONE")) UnlockManualLore("LRE016");
            if (r.SetFlags.Contains("ACT1_ROAD_CLEARED") || r.SetFlags.Contains("ACT1_COMPLETE"))
                UnlockManualLore("LRE010", "LRE015");
            if (r.SetFlags.Contains("ACT2_COMPLETE")) UnlockManualLore("LRE011", "LRE014");
            if (r.SetFlags.Contains("ACT3_COMPLETE")) UnlockManualLore("LRE012");
            if (r.SetFlags.Contains("SIDE_HEARTH_LAMPS_DONE")) UnlockManualLore("LRE050");
            if (r.SetFlags.Contains("SIDE_IRONWATCH_TALLY_DONE")) UnlockManualLore("LRE051");
            if (r.SetFlags.Contains("SIDE_PASS_BANNERS_DONE")) UnlockManualLore("LRE052");
            if (r.SetFlags.Contains("SIDE_STILLMERE_FROST_DONE")) UnlockManualLore("LRE056");
            if (r.SetFlags.Contains("SIDE_FEN_SEEPAGE_DONE")) UnlockManualLore("LRE057");
            if (r.SetFlags.Contains("SPIRE_MILESTONE_5")) UnlockManualLore("LRE058");
        }
        if (r.FlameDust > 0)
        {
            FlameDustBalance += r.FlameDust;
        }
        if (!string.IsNullOrWhiteSpace(r.DropTableId) && Catalog.DropTables.ContainsKey(r.DropTableId))
        {
            var ctx = new ResolvedDropContext(
                grant.QuestId, "QuestReward", Math.Max(1, WorldMap.EffectiveMonsterLevel),
                WorldMap.CurrentEndgameTier, IsFirstKill: true, AllowMythic: WorldMap.EffectiveMonsterLevel >= 12);
            var drop = DropTableResolver.ResolveTable(r.DropTableId, Catalog.DropTables, ctx, Rng);
            foreach (var (orb, count) in drop.Currencies)
                CurrencyStash[orb] = CurrencyStash.GetValueOrDefault(orb, 0) + count;
            foreach (var (cid, count) in drop.Components)
                ComponentStash[cid] = ComponentStash.GetValueOrDefault(cid, 0) + count;
        }
        Quests.InitializeAndEvaluateAutoAccepts(Progression.Level);
        ProcessAchievementAndLoreRewards();
        RestoreVigor(Rpg.Core.Items.VigorConstants.QuestCompleteRecharge);
        BumpBuildVersion();
    }

    private List<SavedQuestStateDto> CaptureQuestStates()
        => Quests.CaptureRaw()
            .Select(s => new SavedQuestStateDto(s.QuestId, s.Status, s.StepIndex, s.Counts))
            .ToList();

    private void RestoreQuestStates(SaveModel model)
    {
        StoryFlags.Clear();
        Quests.States.Clear();
        var raw = (model.QuestStates ?? [])
            .Select(s => (s.QuestId, s.Status, s.CurrentStepIndex, s.ObjectiveCounts))
            .ToList();
        Quests.RestoreRaw(model.StoryFlags, raw, Progression.Level);
    }
}
