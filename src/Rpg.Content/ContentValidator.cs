using System.Text.RegularExpressions;
using Rpg.Core.Items;
using Rpg.Core.Progression;

namespace Rpg.Content;

public sealed record ContentValidationReport(
    bool Passed,
    bool L1SchemaPassed,
    bool L2CrossRefPassed,
    bool L3SemanticPassed,
    bool L4LintPassed,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Four-gate Content Validator implementing L1 (Schema/Patterns), L2 (Cross-Reference),
/// L3 (Business Semantics), and L4 (CI Counts, Telegraph & Lore Lint) from `18` §4 and `23` §8.
/// </summary>
public static partial class ContentValidator
{
    private static readonly Regex SkillIdRx = GeneratedSkillRegex();
    private static readonly Regex SupportIdRx = GeneratedSupportRegex();
    private static readonly Regex StatusIdRx = GeneratedStatusRegex();
    private static readonly Regex TriggerIdRx = GeneratedTriggerRegex();
    private static readonly Regex PassiveIdRx = GeneratedPassiveRegex();
    private static readonly Regex BaseItemIdRx = GeneratedBaseItemRegex();
    private static readonly Regex AffixIdRx = GeneratedAffixRegex();
    private static readonly Regex UniqueIdRx = GeneratedUniqueRegex();
    private static readonly Regex MonsterIdRx = GeneratedMonsterRegex();
    private static readonly Regex MonsterModIdRx = GeneratedMonsterModRegex();
    private static readonly Regex LootTableIdRx = GeneratedLootTableRegex();
    private static readonly Regex MapIdRx = GeneratedMapRegex();
    private static readonly Regex ActIdRx = GeneratedActRegex();
    private static readonly Regex MapModIdRx = GeneratedMapModRegex();
    private static readonly Regex HazardIdRx = GeneratedHazardRegex();
    private static readonly Regex AchIdRx = GeneratedAchRegex();
    private static readonly Regex LoreIdRx = GeneratedLoreRegex();
    private static readonly Regex DropTableIdRx = GeneratedDropTableRegex();
    private static readonly Regex CurrencyIdRx = GeneratedCurrencyRegex();
    private static readonly Regex BossEncounterIdRx = GeneratedBossEncounterRegex();
    private static readonly Regex QuestIdRx = GeneratedQuestRegex();
    private static readonly Regex NpcIdRx = GeneratedNpcRegex();

    public static ContentValidationReport Validate(ContentRegistry reg, bool strictSliceCounts = false, string? locale = null)
    {
        var l1Errors = new List<string>();
        var l2Errors = new List<string>();
        var l3Errors = new List<string>();
        var l4Errors = new List<string>();
        var warnings = new List<string>();

        ValidateL1(reg, l1Errors);
        ValidateL2(reg, l2Errors);
        ValidateL3(reg, l3Errors);
        ValidateL4(reg, l4Errors, warnings, strictSliceCounts, locale);

        var allErrors = new List<string>(l1Errors.Count + l2Errors.Count + l3Errors.Count + l4Errors.Count);
        allErrors.AddRange(l1Errors.Select(e => $"[L1] {e}"));
        allErrors.AddRange(l2Errors.Select(e => $"[L2] {e}"));
        allErrors.AddRange(l3Errors.Select(e => $"[L3] {e}"));
        allErrors.AddRange(l4Errors.Select(e => $"[L4] {e}"));

        return new ContentValidationReport(
            allErrors.Count == 0,
            l1Errors.Count == 0,
            l2Errors.Count == 0,
            l3Errors.Count == 0,
            l4Errors.Count == 0,
            allErrors,
            warnings);
    }

    private static void ValidateL1(ContentRegistry reg, List<string> errors)
    {
        // Global uniqueness check across all IDs (`18` §2.2)
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in reg.EnumerateAllIds())
        {
            if (!seenIds.Add(id))
            {
                errors.Add($"Duplicate content ID across catalog: {id}");
            }
        }

        foreach (var s in reg.Skills.Values)
        {
            if (!SkillIdRx.IsMatch(s.Id)) errors.Add($"Invalid Skill ID: {s.Id}");
            if (s.BaseDamage < 0 || s.Cooldown < 0 || s.ResourceCost < 0) errors.Add($"Skill {s.Id} has negative base numbers.");
            if (s.Tags.Count == 0) errors.Add($"Skill {s.Id} must have >= 1 tag.");
        }
        foreach (var sup in reg.Supports.Values)
        {
            if (!SupportIdRx.IsMatch(sup.Id)) errors.Add($"Invalid Support ID: {sup.Id}");
            if (sup.Modifiers.Count == 0) errors.Add($"Support {sup.Id} must have >= 1 modifier.");
        }
        foreach (var ste in reg.StatusEffects.Values)
        {
            if (!StatusIdRx.IsMatch(ste.Id)) errors.Add($"Invalid Status ID: {ste.Id}");
            if (ste.DurationSeconds < 0 || ste.MaxStacks is < 1 or > 20) errors.Add($"Status {ste.Id} out of bounds.");
        }
        foreach (var trg in reg.Triggers.Values)
        {
            if (!TriggerIdRx.IsMatch(trg.Id)) errors.Add($"Invalid Trigger ID: {trg.Id}");
            if (trg.Effects.Count == 0) errors.Add($"Trigger {trg.Id} requires >= 1 effect.");
        }
        foreach (var pns in reg.PassiveNodes.Values)
        {
            if (!PassiveIdRx.IsMatch(pns.Id)) errors.Add($"Invalid Passive ID: {pns.Id}");
        }
        foreach (var b in reg.BaseItems.Values)
        {
            if (!BaseItemIdRx.IsMatch(b.Id)) errors.Add($"Invalid BaseItem ID: {b.Id}");
            if (b.Width is < 1 or > 4 || b.Height is < 1 or > 4) errors.Add($"BaseItem {b.Id} has invalid grid dimensions.");
        }
        foreach (var afx in reg.Affixes.Values)
        {
            if (!AffixIdRx.IsMatch(afx.Id)) errors.Add($"Invalid Affix ID: {afx.Id}");
            if (afx.Tiers.Count == 0) errors.Add($"Affix {afx.Id} requires >= 1 tier.");
        }
        foreach (var u in reg.UniqueItems.Values)
        {
            if (!UniqueIdRx.IsMatch(u.Id)) errors.Add($"Invalid Unique ID: {u.Id}");
            if (u.RequiredItemLevel is < 1 or > 80 || u.UniqueEffects.Count == 0) errors.Add($"Unique {u.Id} invalid.");
        }
        foreach (var m in reg.Monsters.Values)
        {
            if (!MonsterIdRx.IsMatch(m.Id)) errors.Add($"Invalid Monster ID: {m.Id}");
            if (m.MaxHealth <= 0) errors.Add($"Monster {m.Id} health <= 0.");
        }
        foreach (var mm in reg.MonsterMods.Values)
        {
            if (!MonsterModIdRx.IsMatch(mm.Id)) errors.Add($"Invalid MonsterMod ID: {mm.Id}");
        }
        foreach (var lt in reg.LootTables.Values)
        {
            if (!LootTableIdRx.IsMatch(lt.Id)) errors.Add($"Invalid LootTable ID: {lt.Id}");
            if (lt.Entries.Count == 0) errors.Add($"LootTable {lt.Id} empty.");
        }
        foreach (var map in reg.Maps.Values)
        {
            if (!MapIdRx.IsMatch(map.Id)) errors.Add($"Invalid Map ID: {map.Id}");
            int minBudget = map.Layout == Rpg.Core.World.MapLayoutKey.Hub ? 0 : 1;
            if (map.SpawnBudget < minBudget || map.RecommendedLevel is < 1 or > 80) errors.Add($"Map {map.Id} invalid budget/level.");
        }
        foreach (var act in reg.Acts.Values)
        {
            if (!ActIdRx.IsMatch(act.Id)) errors.Add($"Invalid Act ID: {act.Id}");
        }
        foreach (var mpd in reg.MapModifiers.Values)
        {
            if (!MapModIdRx.IsMatch(mpd.Id)) errors.Add($"Invalid MapModifier ID: {mpd.Id}");
        }
        foreach (var hz in reg.Hazards.Values)
        {
            if (!HazardIdRx.IsMatch(hz.Id)) errors.Add($"Invalid Hazard ID: {hz.Id}");
        }
        foreach (var ach in reg.Achievements.Values)
        {
            if (!AchIdRx.IsMatch(ach.Id)) errors.Add($"Invalid Achievement ID: {ach.Id}");
        }
        foreach (var lre in reg.LoreEntries.Values)
        {
            if (!LoreIdRx.IsMatch(lre.Id)) errors.Add($"Invalid Lore ID: {lre.Id}");
        }
        foreach (var dt in reg.DropTables.Values)
        {
            if (!DropTableIdRx.IsMatch(dt.Id)) errors.Add($"Invalid DropTableV2 ID: {dt.Id}");
            if (dt.Pools == null || dt.Pools.Count == 0) errors.Add($"DropTableV2 {dt.Id} must have >= 1 pool.");
            if (dt.Pools != null)
            {
                foreach (var pool in dt.Pools)
                {
                    if (pool.Entries == null || pool.Entries.Count == 0)
                        errors.Add($"DropTableV2 {dt.Id} pool {pool.Id} is empty.");
                    else if (pool.Entries.Any(e => e.Weight < 0 || e.MinCount < 1 || e.MaxCount < e.MinCount))
                        errors.Add($"DropTableV2 {dt.Id} pool {pool.Id} has invalid weight or count bounds.");
                }
            }
        }
        foreach (var cur in reg.Currencies.Values)
        {
            if (!CurrencyIdRx.IsMatch(cur.Id)) errors.Add($"Invalid Currency ID: {cur.Id}");
            if (cur.SubunitValue < 1) errors.Add($"Currency {cur.Id} subunitValue must be >= 1.");
        }
        foreach (var enc in reg.BossEncounters.Values)
        {
            if (!BossEncounterIdRx.IsMatch(enc.Id)) errors.Add($"Invalid BossEncounter ID: {enc.Id}");
            foreach (var phase in enc.PhaseScripts)
            {
                if (phase.TelegraphSeconds < 0.6f)
                    errors.Add($"BossEncounter {enc.Id} phase {phase.Phase} telegraph {phase.TelegraphSeconds}s < 0.6s.");
            }
        }
        foreach (var npc in reg.Npcs.Values)
        {
            if (!NpcIdRx.IsMatch(npc.Id)) errors.Add($"Invalid NPC ID: {npc.Id}");
        }
        foreach (var q in reg.Quests.Values)
        {
            if (!QuestIdRx.IsMatch(q.Id)) errors.Add($"Invalid Quest ID: {q.Id}");
            if (q.Steps.Count == 0 || q.Steps.Any(s => s.Objectives.Count == 0))
                errors.Add($"Quest {q.Id} must have >= 1 step with >= 1 objective.");
        }
        foreach (var cmp in reg.Components.Values)
        {
            if (!GeneratedComponentRegex().IsMatch(cmp.Id)) errors.Add($"Invalid Component ID: {cmp.Id}");
        }
        foreach (var mi in reg.MonsterInfrequents.Values)
        {
            if (!GeneratedAshmarkedRelicRegex().IsMatch(mi.Id)) errors.Add($"Invalid AshmarkedRelic ID: {mi.Id}");
        }
        foreach (var fb in reg.FishboneNodes.Values)
        {
            if (!GeneratedFishboneRegex().IsMatch(fb.Id)) errors.Add($"Invalid FishboneNode ID: {fb.Id}");
            if (fb.MaxRank < 1) errors.Add($"FishboneNode {fb.Id} maxRank must be >= 1.");
        }
    }

    private static void ValidateL2(ContentRegistry reg, List<string> errors)
    {
        foreach (var sk in reg.Skills.Values)
        {
            foreach (var ef in sk.Effects)
            {
                if (!string.IsNullOrEmpty(ef.StatusId) && !reg.StatusEffects.ContainsKey(ef.StatusId))
                    errors.Add($"Skill {sk.Id} references unknown status {ef.StatusId}.");
                if (!string.IsNullOrEmpty(ef.MonsterId) && !reg.Monsters.ContainsKey(ef.MonsterId))
                    errors.Add($"Skill {sk.Id} references unknown summon monster {ef.MonsterId}.");
            }
        }

        foreach (var trg in reg.Triggers.Values)
        {
            foreach (var ef in trg.Effects)
            {
                if (!string.IsNullOrEmpty(ef.StatusId) && !reg.StatusEffects.ContainsKey(ef.StatusId))
                    errors.Add($"Trigger {trg.Id} references unknown status {ef.StatusId}.");
            }
        }

        foreach (var p in reg.PassiveNodes.Values)
        {
            if (p.Prerequisite != PassivePrerequisiteKind.None && !reg.PassiveNodes.ContainsKey(p.PrerequisiteNodeId))
                errors.Add($"Passive {p.Id} prerequisite {p.PrerequisiteNodeId} missing.");
            foreach (var alt in p.AlternativeNodes)
            {
                if (!reg.PassiveNodes.ContainsKey(alt))
                    errors.Add($"Passive {p.Id} alternative node {alt} missing.");
            }
        }

        foreach (var u in reg.UniqueItems.Values)
        {
            if (!reg.BaseItems.ContainsKey(u.BaseItemId))
                errors.Add($"Unique {u.Id} base item {u.BaseItemId} missing.");
        }

        foreach (var m in reg.Monsters.Values)
        {
            foreach (var skId in m.SkillIds)
            {
                if (skId.StartsWith("SKL", StringComparison.Ordinal) && !reg.Skills.ContainsKey(skId))
                    errors.Add($"Monster {m.Id} skill {skId} missing.");
            }
        }

        var areasInActs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var act in reg.Acts.Values)
        {
            foreach (var ar in act.AreaIds)
            {
                if (!reg.Maps.ContainsKey(ar))
                    errors.Add($"Act {act.Id} area {ar} missing.");
                if (areasInActs.TryGetValue(ar, out var otherAct))
                    errors.Add($"Area {ar} assigned to multiple acts: {otherAct} & {act.Id} (T-ACT1).");
                else
                    areasInActs[ar] = act.Id;
            }
        }

        foreach (var map in reg.Maps.Values)
        {
            if (!reg.LootTables.ContainsKey(map.SpawnTableId))
                errors.Add($"Map {map.Id} spawn table {map.SpawnTableId} missing.");
            if (!reg.LootTables.ContainsKey(map.LootTableId))
                errors.Add($"Map {map.Id} loot table {map.LootTableId} missing.");
            if (!string.IsNullOrEmpty(map.BossId) && !reg.Monsters.ContainsKey(map.BossId))
                errors.Add($"Map {map.Id} boss {map.BossId} missing.");
            foreach (var ex in map.Exits)
            {
                if (!reg.Maps.ContainsKey(ex.ToAreaId))
                    errors.Add($"Map {map.Id} exit {ex.ToAreaId} missing.");
            }
        }

        foreach (var hz in reg.Hazards.Values)
        {
            if (!string.IsNullOrEmpty(hz.StatusId) && !reg.StatusEffects.ContainsKey(hz.StatusId))
                errors.Add($"Hazard {hz.Id} status {hz.StatusId} missing.");
            foreach (string arId in hz.AreaIds)
            {
                if (!reg.Maps.ContainsKey(arId))
                    errors.Add($"Hazard {hz.Id} references unknown area {arId}.");
            }
        }

        foreach (var lore in reg.LoreEntries.Values)
        {
            bool exists = lore.UnlockRefId switch
            {
                _ when lore.UnlockRefId.StartsWith("AR", StringComparison.Ordinal) => reg.Maps.ContainsKey(lore.UnlockRefId),
                _ when lore.UnlockRefId.StartsWith("MON", StringComparison.Ordinal) || lore.UnlockRefId.StartsWith("B", StringComparison.Ordinal) || lore.UnlockRefId.StartsWith("SB", StringComparison.Ordinal) => reg.Monsters.ContainsKey(lore.UnlockRefId),
                _ when lore.UnlockRefId.StartsWith("SKL", StringComparison.Ordinal) => reg.Skills.ContainsKey(lore.UnlockRefId),
                _ when lore.UnlockRefId.StartsWith("ACT", StringComparison.Ordinal) => reg.Acts.ContainsKey(lore.UnlockRefId),
                _ when lore.UnlockRefId.StartsWith("UNI", StringComparison.Ordinal) => reg.UniqueItems.ContainsKey(lore.UnlockRefId),
                _ => false
            };
            if (!exists) errors.Add($"Lore {lore.Id} refId {lore.UnlockRefId} missing (T-LORE3).");
        }

        foreach (var dt in reg.DropTables.Values)
        {
            if (dt.Pools == null) continue;
            foreach (var pool in dt.Pools)
            {
                if (pool.Entries == null) continue;
                foreach (var entry in pool.Entries)
                {
                    switch (entry.Kind)
                    {
                        case DropEntryKind.TableRef when !reg.DropTables.ContainsKey(entry.RefId):
                            errors.Add($"DropTable {dt.Id} references unknown TableRef {entry.RefId}.");
                            break;
                        case DropEntryKind.Currency when !reg.Currencies.ContainsKey(entry.RefId) && !CurrencyAliasResolver.TryResolveCanonicalId(entry.RefId, out _):
                            errors.Add($"DropTable {dt.Id} references unknown Currency {entry.RefId}.");
                            break;
                        case DropEntryKind.Component when reg.Components.Count > 0 && !reg.Components.ContainsKey(entry.RefId):
                            errors.Add($"DropTable {dt.Id} references unknown Component {entry.RefId}.");
                            break;
                        case DropEntryKind.Unique when entry.RefId is not ("BOSS_RESTRICTED" or "RANDOM_UNIQUE") && !reg.UniqueItems.ContainsKey(entry.RefId):
                            errors.Add($"DropTable {dt.Id} references unknown Unique {entry.RefId}.");
                            break;
                        case DropEntryKind.AshmarkedRelic when entry.RefId != "MATCH_MONSTER" && !reg.MonsterInfrequents.ContainsKey(entry.RefId):
                            errors.Add($"DropTable {dt.Id} references unknown AshmarkedRelic {entry.RefId}.");
                            break;
                    }
                }
            }
        }

        foreach (var mi in reg.MonsterInfrequents.Values)
        {
            if (!reg.BaseItems.ContainsKey(mi.BaseItemId))
                errors.Add($"AshmarkedRelic {mi.Id} base item {mi.BaseItemId} missing.");
            foreach (string monId in mi.DropSourceMonsterIds)
            {
                if (!reg.Monsters.ContainsKey(monId))
                    errors.Add($"AshmarkedRelic {mi.Id} drop source monster {monId} missing.");
            }
        }

        foreach (var fb in reg.FishboneNodes.Values)
        {
            if (!reg.Skills.ContainsKey(fb.CoreSkillId))
                errors.Add($"FishboneNode {fb.Id} core skill {fb.CoreSkillId} missing.");
            if (!string.IsNullOrEmpty(fb.ParentNodeId) && !reg.FishboneNodes.ContainsKey(fb.ParentNodeId))
                errors.Add($"FishboneNode {fb.Id} parent node {fb.ParentNodeId} missing.");
            if (!string.IsNullOrEmpty(fb.ExclusiveWithNodeId) && !reg.FishboneNodes.ContainsKey(fb.ExclusiveWithNodeId))
                errors.Add($"FishboneNode {fb.Id} exclusive node {fb.ExclusiveWithNodeId} missing.");
        }

        foreach (var enc in reg.BossEncounters.Values)
        {
            if (!reg.Monsters.ContainsKey(enc.BossMonsterId))
                errors.Add($"BossEncounter {enc.Id} boss monster {enc.BossMonsterId} missing.");
            if (!string.IsNullOrEmpty(enc.AreaId) && !reg.Maps.ContainsKey(enc.AreaId))
                errors.Add($"BossEncounter {enc.Id} area {enc.AreaId} missing.");
            foreach (var phase in enc.PhaseScripts)
            {
                if (!string.IsNullOrEmpty(phase.HazardId) && !reg.Hazards.ContainsKey(phase.HazardId))
                    errors.Add($"BossEncounter {enc.Id} phase {phase.Phase} hazard {phase.HazardId} missing.");
                if (!string.IsNullOrEmpty(phase.AddMonsterId) && !reg.Monsters.ContainsKey(phase.AddMonsterId))
                    errors.Add($"BossEncounter {enc.Id} phase {phase.Phase} add monster {phase.AddMonsterId} missing.");
            }
        }

        foreach (var npc in reg.Npcs.Values)
        {
            if (!string.IsNullOrEmpty(npc.AreaId) && !reg.Maps.ContainsKey(npc.AreaId))
                errors.Add($"NPC {npc.Id} area {npc.AreaId} missing.");
        }

        foreach (var q in reg.Quests.Values)
        {
            if (!string.IsNullOrEmpty(q.ActId) && !reg.Acts.ContainsKey(q.ActId))
                errors.Add($"Quest {q.Id} act {q.ActId} missing.");
            if (!string.IsNullOrEmpty(q.Rewards.UnlockActId) && !reg.Acts.ContainsKey(q.Rewards.UnlockActId))
                errors.Add($"Quest {q.Id} reward unlock act {q.Rewards.UnlockActId} missing.");
            if (q.Rewards.UnlockWaypointIds != null)
            {
                foreach (string wp in q.Rewards.UnlockWaypointIds)
                {
                    if (!reg.Maps.ContainsKey(wp))
                        errors.Add($"Quest {q.Id} reward waypoint {wp} missing.");
                }
            }
            if (!string.IsNullOrEmpty(q.GiverNpcId) && !reg.Npcs.ContainsKey(q.GiverNpcId))
                errors.Add($"Quest {q.Id} giver NPC {q.GiverNpcId} missing.");
            if (!string.IsNullOrEmpty(q.TurnInNpcId) && !reg.Npcs.ContainsKey(q.TurnInNpcId))
                errors.Add($"Quest {q.Id} turn-in NPC {q.TurnInNpcId} missing.");
            foreach (string prereq in q.PrerequisiteQuestIds)
            {
                if (!reg.Quests.ContainsKey(prereq))
                    errors.Add($"Quest {q.Id} prerequisite quest {prereq} missing.");
            }
            if (!string.IsNullOrEmpty(q.Rewards.DropTableId) && !reg.DropTables.ContainsKey(q.Rewards.DropTableId))
                errors.Add($"Quest {q.Id} reward DropTable {q.Rewards.DropTableId} missing.");
            foreach (var step in q.Steps)
            {
                if (!string.IsNullOrEmpty(step.TargetAreaId) &&
                    !reg.Maps.ContainsKey(step.TargetAreaId))
                    errors.Add($"Quest {q.Id} step {step.Id} area {step.TargetAreaId} missing.");
                foreach (var obj in step.Objectives)
                {
                    if (obj.Kind is Rpg.Core.World.QuestObjectiveKind.KillBoss or Rpg.Core.World.QuestObjectiveKind.KillMonster &&
                        !obj.RefId.Equals("ANY", StringComparison.OrdinalIgnoreCase) &&
                        !reg.Monsters.ContainsKey(obj.RefId))
                        errors.Add($"Quest {q.Id} objective {obj.Id} monster {obj.RefId} missing.");
                }
            }
        }
    }

    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?SKL[0-9]{3,4}$")] private static partial Regex GeneratedSkillRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?SUP[0-9]{3,4}$")] private static partial Regex GeneratedSupportRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?STE[0-9]{3,4}$")] private static partial Regex GeneratedStatusRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?TRG[0-9]{3,4}$")] private static partial Regex GeneratedTriggerRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?PNS[0-9]{3,4}$")] private static partial Regex GeneratedPassiveRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?BASE[0-9]{3,4}$")] private static partial Regex GeneratedBaseItemRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?AFX_[A-Z0-9_]+$")] private static partial Regex GeneratedAffixRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?UNI[0-9]{3,4}$")] private static partial Regex GeneratedUniqueRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?(MON[0-9]{3,4}|(B|SB)[0-9]{2,4})$")] private static partial Regex GeneratedMonsterRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?MM[0-9]{2,4}$")] private static partial Regex GeneratedMonsterModRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?(LOT|LTT)_[A-Z0-9_]+$")] private static partial Regex GeneratedLootTableRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?AR[0-9]{2,4}$")] private static partial Regex GeneratedMapRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?ACT[0-9]{2,4}$")] private static partial Regex GeneratedActRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?MPD[0-9]{2,4}$")] private static partial Regex GeneratedMapModRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?HZ_[0-9]{2,4}$")] private static partial Regex GeneratedHazardRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?ACH[0-9]{3,4}$")] private static partial Regex GeneratedAchRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?LRE[0-9]{3,4}$")] private static partial Regex GeneratedLoreRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?DRP_[A-Z0-9_]+$")] private static partial Regex GeneratedDropTableRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?CUR_[A-Z0-9_]+$")] private static partial Regex GeneratedCurrencyRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?ENC_[A-Z0-9_]+$")] private static partial Regex GeneratedBossEncounterRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?QST_[A-Z0-9_]+$")] private static partial Regex GeneratedQuestRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?NPC_[A-Z0-9_]+$")] private static partial Regex GeneratedNpcRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?CMP[0-9]{3,4}$")] private static partial Regex GeneratedComponentRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?(MI|AMR)[0-9]{3,4}$")] private static partial Regex GeneratedAshmarkedRelicRegex();
    [GeneratedRegex(@"^(MOD_[A-Z0-9]+_)?FB_[A-Z0-9_]+$")] private static partial Regex GeneratedFishboneRegex();
}
