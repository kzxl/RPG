using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.Stats;
using Rpg.Core.Status;
using Rpg.Core.World;

namespace Rpg.Content;

public static partial class ContentValidator
{
    private static void ValidateL3(ContentRegistry reg, List<string> errors)
    {
        // Rule 1 & 5: Status stacking rules (`18` §4.2, C6)
        CheckStacking(reg, "STE001", StatusStackingRule.HighestOnly, errors);
        CheckStacking(reg, "STE002", StatusStackingRule.Independent, errors);
        CheckStacking(reg, "STE003", StatusStackingRule.Independent, errors);
        CheckStacking(reg, "STE004", StatusStackingRule.Independent, errors);
        CheckStacking(reg, "STE005", StatusStackingRule.SingleRefresh, errors);
        CheckStacking(reg, "STE006", StatusStackingRule.SingleRefresh, errors);
        CheckStacking(reg, "STE007", StatusStackingRule.SingleRefresh, errors);
        CheckStacking(reg, "STE008", StatusStackingRule.SingleRefresh, errors);

        // Rule: Self-trigger guard >= 0.1s (`D-C18`)
        foreach (var trg in reg.Triggers.Values)
        {
            if (trg.MinIntervalSeconds < 0.1f)
                errors.Add($"Trigger {trg.Id} violates 0.1s self-trigger guard.");
        }

        // Rule: Monster resistance enemy envelope [-50, +75] (`D-C07`)
        foreach (var m in reg.Monsters.Values)
        {
            foreach (var kv in m.BaseResistances)
            {
                if (kv.Value < RuntimeConfig.EnemyResistanceMin || kv.Value > RuntimeConfig.EnemyResistanceMax)
                    errors.Add($"Monster {m.Id} resistance {kv.Key}={kv.Value} outside [{RuntimeConfig.EnemyResistanceMin}, {RuntimeConfig.EnemyResistanceMax}].");
            }
        }

        // Rule: SpawnBudget >= cheapest monster cost in map's spawn table (`C8`), skip hubs
        foreach (var map in reg.Maps.Values)
        {
            if (map.Layout == MapLayoutKey.Hub) continue;
            if (reg.LootTables.TryGetValue(map.SpawnTableId, out var st) && st.Entries.Count > 0)
            {
                int cheapest = st.Entries
                    .Select(e => reg.Monsters.TryGetValue(e.RefId, out var m) ? m.SpawnCost : int.MaxValue)
                    .Min();
                if (map.SpawnBudget < cheapest)
                    errors.Add($"Map {map.Id} spawnBudget ({map.SpawnBudget}) < cheapest monster ({cheapest}).");
            }
            if (map.MaxMapModifiers > RuntimeConfig.MaxMapModifiers)
                errors.Add($"Map {map.Id} maxMapModifiers > {RuntimeConfig.MaxMapModifiers}.");
        }

        // Rule: Passive tree BFS reachability from root gateways (`None`), zero orphans, >=5 Alt pairs (`12` §4.3, `C9`)
        var roots = reg.PassiveNodes.Values.Where(n => n.Prerequisite == PassivePrerequisiteKind.None).ToList();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var q = new Queue<string>();
        foreach (var r in roots)
        {
            visited.Add(r.Id);
            q.Enqueue(r.Id);
        }
        while (q.Count > 0)
        {
            string curr = q.Dequeue();
            foreach (var n in reg.PassiveNodes.Values)
            {
                if (!visited.Contains(n.Id) && n.Prerequisite != PassivePrerequisiteKind.None && n.PrerequisiteNodeId == curr)
                {
                    visited.Add(n.Id);
                    q.Enqueue(n.Id);
                }
            }
        }
        if (visited.Count != reg.PassiveNodes.Count)
        {
            var orphans = reg.PassiveNodes.Keys.Except(visited);
            errors.Add($"PassiveTree unreachable/orphan nodes detected: {string.Join(", ", orphans)} (C9).");
        }

        var altPairs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in reg.PassiveNodes.Values)
        {
            foreach (var alt in n.AlternativeNodes)
            {
                string pairKey = string.CompareOrdinal(n.Id, alt) < 0 ? $"{n.Id}:{alt}" : $"{alt}:{n.Id}";
                altPairs.Add(pairKey);
                if (!reg.PassiveNodes.TryGetValue(alt, out var other) || !other.AlternativeNodes.Contains(n.Id))
                    errors.Add($"Passive Alternative pair asymmetric between {n.Id} and {alt}.");
            }
        }
        if (altPairs.Count < 5) errors.Add($"PassiveTree has {altPairs.Count} Alternative pairs (< 5 required).");

        // Affix checks (`18` §4.2 #6)
        foreach (var afx in reg.Affixes.Values)
        {
            if (string.IsNullOrWhiteSpace(afx.StatGroup))
                errors.Add($"Affix {afx.Id} missing statGroup.");
            foreach (var t in afx.Tiers)
            {
                if (t.Min > t.Max) errors.Add($"Affix {afx.Id} tier {t.TierNumber} min > max.");
            }
        }

        // ItemRules validation: every CurrencyOrbType must have a crafting rule with valid tier bounds
        foreach (var orb in Enum.GetValues<CurrencyOrbType>())
        {
            if (!reg.ItemRules.CraftingRules.Any(r => r.OrbType == orb))
                errors.Add($"ItemRules missing crafting rule for {orb}.");
        }
        foreach (var rule in reg.ItemRules.CraftingRules)
        {
            if (rule.MinTier > rule.MaxTier || rule.MinTier < 1 || rule.MaxTier > 4)
                errors.Add($"CraftingRule {rule.CanonicalId} has invalid tier window [{rule.MinTier}, {rule.MaxTier}].");
        }

        // DropTables TableRef DAG cycle detection (DFS with active recursion stack)
        var visitState = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var dtId in reg.DropTables.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (visitState.GetValueOrDefault(dtId) == 0)
            {
                DetectDropTableCycle(dtId, reg.DropTables, visitState, [], errors);
            }
        }

        // Quests PrerequisiteQuestIds DAG cycle detection
        var qState = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var qId in reg.Quests.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (qState.GetValueOrDefault(qId) == 0)
            {
                DetectQuestCycle(qId, reg.Quests, qState, [], errors);
            }
        }

        // World map reachability BFS from AR01 across exits, act unlocks, quest waypoints, and boss on-kill waypoints
        if (reg.Maps.ContainsKey("AR01"))
        {
            var reachableMaps = new HashSet<string>(StringComparer.Ordinal) { "AR01" };
            var mapQueue = new Queue<string>();
            mapQueue.Enqueue("AR01");

            void EnqueueMap(string? id)
            {
                if (!string.IsNullOrEmpty(id) && reg.Maps.ContainsKey(id) && reachableMaps.Add(id))
                    mapQueue.Enqueue(id);
            }

            foreach (var act in reg.Acts.Values)
            {
                foreach (var unlock in act.Unlocks)
                {
                    if (string.Equals(unlock.Kind, "Area", StringComparison.OrdinalIgnoreCase))
                        EnqueueMap(unlock.RefId);
                }
            }
            foreach (var quest in reg.Quests.Values)
            {
                if (quest.Rewards.UnlockWaypointIds != null)
                {
                    foreach (string wp in quest.Rewards.UnlockWaypointIds)
                        EnqueueMap(wp);
                }
            }
            foreach (var enc in reg.BossEncounters.Values)
            {
                foreach (var eff in enc.OnKillEffects)
                {
                    if (eff.Kind == Rpg.Core.AI.BossOnKillEffectKind.UnlockWaypoints && eff.RefIds != null)
                    {
                        foreach (string wp in eff.RefIds)
                            EnqueueMap(wp);
                    }
                }
            }

            while (mapQueue.Count > 0)
            {
                string currentId = mapQueue.Dequeue();
                if (!reg.Maps.TryGetValue(currentId, out var currentMap)) continue;
                foreach (var exit in currentMap.Exits)
                    EnqueueMap(exit.ToAreaId);
            }

            if (reachableMaps.Count != reg.Maps.Count)
            {
                var unreachable = reg.Maps.Keys.Except(reachableMaps).OrderBy(k => k, StringComparer.Ordinal);
                errors.Add($"Unreachable maps detected from AR01: {string.Join(", ", unreachable)}.");
            }
        }

        // BossEncounter primary area boss parity check
        foreach (var enc in reg.BossEncounters.Values)
        {
            if (!string.IsNullOrEmpty(enc.AreaId) && reg.Maps.TryGetValue(enc.AreaId, out var encMap))
            {
                if (!string.Equals(encMap.BossId, enc.BossMonsterId, StringComparison.Ordinal))
                {
                    errors.Add($"BossEncounter {enc.Id} expects boss {enc.BossMonsterId} in {enc.AreaId}, but map BossId is '{encMap.BossId ?? "null"}'.");
                }
            }
        }
    }

    private static void DetectQuestCycle(
        string questId,
        IReadOnlyDictionary<string, QuestDefinition> quests,
        Dictionary<string, int> state,
        List<string> stack,
        List<string> errors)
    {
        state[questId] = 1;
        stack.Add(questId);
        if (quests.TryGetValue(questId, out var q))
        {
            foreach (string prereq in q.PrerequisiteQuestIds)
            {
                if (!quests.ContainsKey(prereq)) continue;
                int st = state.GetValueOrDefault(prereq);
                if (st == 1)
                {
                    int startIdx = stack.IndexOf(prereq);
                    string cycle = string.Join(" -> ", stack.Skip(Math.Max(0, startIdx)).Append(prereq));
                    errors.Add($"Quest prerequisite cycle detected: {cycle}.");
                }
                else if (st == 0)
                {
                    DetectQuestCycle(prereq, quests, state, stack, errors);
                }
            }
        }
        stack.RemoveAt(stack.Count - 1);
        state[questId] = 2;
    }

    private static void DetectDropTableCycle(
        string nodeId,
        IReadOnlyDictionary<string, DropTableV2> tables,
        Dictionary<string, int> visitState,
        List<string> stack,
        List<string> errors)
    {
        visitState[nodeId] = 1;
        stack.Add(nodeId);
        if (tables.TryGetValue(nodeId, out var table) && table.Pools != null)
        {
            foreach (var pool in table.Pools)
            {
                if (pool.Entries == null) continue;
                foreach (var entry in pool.Entries)
                {
                    if (entry.Kind != DropEntryKind.TableRef || !tables.ContainsKey(entry.RefId)) continue;
                    int st = visitState.GetValueOrDefault(entry.RefId);
                    if (st == 1)
                    {
                        int startIdx = stack.IndexOf(entry.RefId);
                        string cycle = string.Join(" -> ", stack.Skip(Math.Max(0, startIdx)).Append(entry.RefId));
                        errors.Add($"DropTable cycle detected: {cycle}.");
                    }
                    else if (st == 0)
                    {
                        DetectDropTableCycle(entry.RefId, tables, visitState, stack, errors);
                    }
                }
            }
        }
        stack.RemoveAt(stack.Count - 1);
        visitState[nodeId] = 2;
    }

    private static void ValidateL4(ContentRegistry reg, List<string> errors, List<string> warnings, bool strictSliceCounts, string? locale = null)
    {
        // Telegraph checklist (`15` §5.3): >=400 ms windup on non-basic monster skills
        foreach (var m in reg.Monsters.Values)
        {
            int minWindup = m.Kind == CombatantKind.Boss ? 600 : 400;
            foreach (var se in m.SkillEntries)
            {
                if (se.WindupMs < minWindup)
                    errors.Add($"Monster {m.Id} skill {se.SkillId} windup {se.WindupMs}ms < {minWindup}ms telegraph minimum (15 §5.3).");
            }
        }

        // Bestiary & Area Lore presence (`T-LORE1`) + Key-only display strings (`T-LORE6`) + word budget (`T-LORE2`)
        var sliceAreas = new HashSet<string>(StringComparer.Ordinal) { "AR01", "AR02", "AR03" };
        var sliceMonsters = new HashSet<string>(StringComparer.Ordinal) { "MON001", "MON002", "MON003", "MON004", "MON005", "B01" };
        foreach (var ar in reg.Maps.Keys)
        {
            if (!reg.LoreEntries.Values.Any(l => l.UnlockEvent == "AreaEntered" && l.UnlockRefId == ar))
            {
                if (sliceAreas.Contains(ar)) errors.Add($"Area {ar} lacks an AreaEntered LoreEntry (T-LORE1).");
                else warnings.Add($"Expansion area {ar} lacks an AreaEntered LoreEntry.");
            }
        }
        foreach (var mon in reg.Monsters.Values)
        {
            string expectedEvent = mon.Kind == CombatantKind.Boss ? "BossAggro" : "MonsterKilled";
            if (!reg.LoreEntries.Values.Any(l => l.UnlockEvent == expectedEvent && l.UnlockRefId == mon.Id))
            {
                if (sliceMonsters.Contains(mon.Id)) errors.Add($"Monster/Boss {mon.Id} lacks a {expectedEvent} LoreEntry (T-LORE1).");
                else warnings.Add($"Expansion monster/boss {mon.Id} lacks a {expectedEvent} LoreEntry.");
            }
        }
        foreach (var lore in reg.LoreEntries.Values)
        {
            if (!lore.BodyKey.StartsWith("loc.", StringComparison.Ordinal))
                errors.Add($"Lore {lore.Id} BodyKey must use Loc.Key() format (T-LORE6).");
            string text = locale == null ? Loc.Key(lore.BodyKey) : Loc.Get(lore.BodyKey, locale);
            int words = text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Length;
            if (words > lore.MaxWords)
                errors.Add($"Lore {lore.Id} word count {words} exceeds MaxWords {lore.MaxWords} (T-LORE2).");
        }

        // Act order continuity + slice ExitReached contract (`23` §8/§10, T-ACT3)
        var orderedActs = reg.Acts.Values.OrderBy(a => a.Order).ToList();
        for (int i = 0; i < orderedActs.Count; i++)
        {
            if (orderedActs[i].Order != i + 1)
                errors.Add($"Act {orderedActs[i].Id} order {orderedActs[i].Order} breaks contiguous sequence.");
        }

        // Reverse-reference lint warnings for unplaced hazards
        foreach (var hz in reg.Hazards.Values)
        {
            if (hz.AreaIds.Count == 0)
                warnings.Add($"Hazard {hz.Id} is not assigned to any area.");
        }

        // Baseline minimums & invariants (replace exact slice-count lock-in for extensible content authoring)
        if (!strictSliceCounts)
        {
            if (reg.Skills.Count < 10) errors.Add($"Skills count {reg.Skills.Count} < 10 baseline.");
            if (reg.Supports.Count < 12) errors.Add($"Supports count {reg.Supports.Count} < 12 baseline.");
            if (reg.PassiveNodes.Count < 40) errors.Add($"PassiveNodes count {reg.PassiveNodes.Count} < 40 baseline.");
            if (reg.BaseItems.Count < 30) errors.Add($"BaseItems count {reg.BaseItems.Count} < 30 baseline.");
            if (reg.Maps.Count < 3) errors.Add($"Areas count {reg.Maps.Count} < 3 baseline.");
            if (reg.Acts.Count < 3) errors.Add($"Acts count {reg.Acts.Count} < 3 baseline.");
            if (reg.MapModifiers.Count < 5) errors.Add($"MapModifiers count {reg.MapModifiers.Count} < 5.");
            if (reg.Achievements.Count < 10) errors.Add($"Achievements count {reg.Achievements.Count} < 10.");
            return;
        }

        // Strict Vertical Slice checks (opt-in only for Slice tests)
        var slicePassives = new HashSet<string>(
            Enumerable.Range(1, 40).Select(i => $"PNS{i:000}"),
            StringComparer.Ordinal);
        CheckExactCount("ActiveSkills", reg.Skills.Count, 10, errors);
        CheckExactCount("Supports", reg.Supports.Count, 12, errors);
        CheckExactCount("PassiveNodes", reg.PassiveNodes.Keys.Count(k => slicePassives.Contains(k)), 40, errors);
        CheckExactCount("BaseItems", reg.BaseItems.Count, 30, errors);
        CheckExactCount("NonBossMonsters", reg.Monsters.Values.Count(m => sliceMonsters.Contains(m.Id) && m.Kind != CombatantKind.Boss), 5, errors);
        CheckExactCount("BossMonsters", reg.Monsters.Values.Count(m => m.Id == "B01"), 1, errors);
        CheckExactCount("Areas", reg.Maps.Keys.Count(k => sliceAreas.Contains(k)), 3, errors);
        CheckExactCount("Acts", reg.Acts.Count, 3, errors);

        if (reg.MapModifiers.Count < 5) errors.Add($"Slice MapModifiers count {reg.MapModifiers.Count} < 5.");
        if (reg.Achievements.Count < 10) errors.Add($"Slice Achievements count {reg.Achievements.Count} < 10.");

        foreach (var act in reg.Acts.Values)
        {
            if (act.CompletionType != ActCompletionType.ExitReached)
                errors.Add($"Slice Act {act.Id} must use CompletionType=ExitReached (T-ACT3).");
        }
    }

    private static void CheckExactCount(string label, int actual, int expected, List<string> errors)
    {
        if (actual != expected)
            errors.Add($"Slice ledger mismatch for {label}: expected {expected}, found {actual} (D-N01).");
    }

    private static void CheckStacking(ContentRegistry reg, string id, StatusStackingRule expected, List<string> errors)
    {
        if (reg.StatusEffects.TryGetValue(id, out var ste) && ste.Stacking != expected)
            errors.Add($"Status {id} stacking must be {expected}, got {ste.Stacking} (C6/D-C11).");
    }
}
