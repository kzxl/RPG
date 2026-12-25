using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Progression;
using Rpg.Core.Stats;

namespace Rpg.Core.Skills;

public enum FishboneLane
{
    UpperBranch = 0,
    CenterTrunk = 1,
    LowerBranch = 2
}

public sealed record FishboneNodeData
{
    public string Id { get; init; } = string.Empty;
    public string CoreSkillId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public FishboneLane Lane { get; init; } = FishboneLane.CenterTrunk;
    public int ColumnIndex { get; init; } = 1;
    public int UiGridX { get; init; }
    public int UiGridY { get; init; }
    public string ParentNodeId { get; init; } = string.Empty;
    public string ExclusiveWithNodeId { get; init; } = string.Empty;
    public int MaxRank { get; init; } = 3;
    public int AddedProjectilesPerRank { get; init; }
    public int AddedPiercePerRank { get; init; }
    public float AreaRadiusBonusPerRank { get; init; }
    public float CooldownReductionPerRank { get; init; }
    public DamageType? ConvertedDamageType { get; init; }
    public IReadOnlyList<Modifier> ModifiersPerRank { get; init; } = [];
}

public sealed record SkillMutationSummary(
    int AddedProjectiles,
    int AddedPierceCount,
    float AreaRadiusBonus,
    float CooldownReductionPercent,
    DamageType? ConvertedDamageType,
    int AllocatedRanks,
    int ActiveSocketedGemCount,
    IReadOnlyList<Modifier> Modifiers);

public sealed record FishboneAllocationResult(
    bool Success,
    string Message,
    IReadOnlyList<string>? RefundedNodes = null);

/// <summary>
/// Deep Fishbone Skill Specialization Tree for Core Class Skills (`SKL001`, `SKL004`, `SKL006`),
/// combining spine prerequisites, mutually exclusive apex transmuters, cascade refunds, and Item-Socketed Gem Component mutations.
/// </summary>
public sealed partial class FishboneSkillTree
{
    public static readonly string[] CoreClassSkillIds = ["SKL001", "SKL004", "SKL006"];

    private readonly Dictionary<string, FishboneNodeData> _catalog = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _ranks = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, FishboneNodeData> Catalog => _catalog;
    public IReadOnlyDictionary<string, int> AllocatedRanks => _ranks;
    public int TotalAllocatedRanks => _ranks.Values.Sum();

    public FishboneSkillTree(IEnumerable<FishboneNodeData>? nodes = null)
    {
        foreach (var node in nodes ?? CreateCanonicalCatalog())
        {
            _catalog[node.Id] = node;
        }
    }

    public int GetNodeRank(string nodeId)
        => _ranks.TryGetValue(nodeId, out int rank) ? rank : 0;

    public int GetAllocatedRanksForSkill(string skillId)
        => _ranks.Sum(kv => _catalog.TryGetValue(kv.Key, out var n) && n.CoreSkillId == skillId ? kv.Value : 0);

    public int GetAvailablePoints(CharacterProgression progression)
        => Math.Max(0, progression.SpecializationPointsEarned + (progression.Level / 2) + 3 - TotalAllocatedRanks);

    public IReadOnlyList<FishboneNodeData> GetNodesForSkill(string skillId)
        => _catalog.Values
            .Where(n => string.Equals(n.CoreSkillId, skillId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => (int)n.Lane)
            .ThenBy(n => n.ColumnIndex)
            .ToList();

    public FishboneAllocationResult CanAllocate(string nodeId, CharacterProgression progression)
    {
        if (!_catalog.TryGetValue(nodeId, out var node))
            return new FishboneAllocationResult(false, $"Unknown fishbone node {nodeId}.");

        int currentRank = GetNodeRank(nodeId);
        if (currentRank >= node.MaxRank)
            return new FishboneAllocationResult(false, $"{node.Name} is already at max rank ({node.MaxRank}/{node.MaxRank}).");

        if (GetAvailablePoints(progression) <= 0)
            return new FishboneAllocationResult(false, "No fishbone specialization points available.");

        if (!string.IsNullOrEmpty(node.ParentNodeId) && GetNodeRank(node.ParentNodeId) <= 0)
        {
            string parentName = _catalog.TryGetValue(node.ParentNodeId, out var p) ? p.Name : node.ParentNodeId;
            return new FishboneAllocationResult(false, $"Requires parent spine node: {parentName}.");
        }

        if (!string.IsNullOrEmpty(node.ExclusiveWithNodeId) && GetNodeRank(node.ExclusiveWithNodeId) > 0)
        {
            string exclName = _catalog.TryGetValue(node.ExclusiveWithNodeId, out var ex) ? ex.Name : node.ExclusiveWithNodeId;
            return new FishboneAllocationResult(false, $"Locked by mutually exclusive apex transmuter: {exclName}.");
        }

        return new FishboneAllocationResult(true, "Allocatable");
    }

    public FishboneAllocationResult Allocate(string nodeId, CharacterProgression progression)
    {
        var check = CanAllocate(nodeId, progression);
        if (!check.Success) return check;

        int nextRank = GetNodeRank(nodeId) + 1;
        _ranks[nodeId] = nextRank;
        var node = _catalog[nodeId];
        return new FishboneAllocationResult(true, $"Allocated {node.Name} ({nextRank}/{node.MaxRank}).");
    }

    public FishboneAllocationResult RefundNode(string nodeId)
    {
        int currentRank = GetNodeRank(nodeId);
        if (currentRank <= 0)
            return new FishboneAllocationResult(false, $"Fishbone node {nodeId} has 0 allocated ranks.");

        var refunded = new List<string> { nodeId };
        if (currentRank > 1)
        {
            _ranks[nodeId] = currentRank - 1;
            return new FishboneAllocationResult(true, $"Reduced {_catalog[nodeId].Name} to {currentRank - 1}/{_catalog[nodeId].MaxRank}.", refunded);
        }

        _ranks.Remove(nodeId);
        string coreSkillId = _catalog[nodeId].CoreSkillId;

        // BFS from root spine nodes (`ParentNodeId == ""`) to prune any disconnected descendant nodes
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (var id in _ranks.Keys)
        {
            if (_catalog.TryGetValue(id, out var n) && n.CoreSkillId == coreSkillId && string.IsNullOrEmpty(n.ParentNodeId))
            {
                reachable.Add(id);
                queue.Enqueue(id);
            }
        }

        while (queue.Count > 0)
        {
            string curr = queue.Dequeue();
            foreach (var id in _ranks.Keys)
            {
                if (reachable.Contains(id)) continue;
                if (_catalog.TryGetValue(id, out var cand) && cand.CoreSkillId == coreSkillId && cand.ParentNodeId == curr)
                {
                    reachable.Add(id);
                    queue.Enqueue(id);
                }
            }
        }

        var orphans = _ranks.Keys
            .Where(id => _catalog.TryGetValue(id, out var n) && n.CoreSkillId == coreSkillId && !reachable.Contains(id))
            .ToList();
        foreach (string orphan in orphans)
        {
            _ranks.Remove(orphan);
            refunded.Add(orphan);
        }

        return new FishboneAllocationResult(true, $"Refunded {refunded.Count} fishbone node(s).", refunded);
    }

    public void RestoreRanks(IReadOnlyDictionary<string, int>? savedRanks)
    {
        _ranks.Clear();
        if (savedRanks == null) return;
        foreach (var kv in savedRanks)
        {
            if (_catalog.TryGetValue(kv.Key, out var node) && kv.Value > 0)
            {
                _ranks[kv.Key] = Math.Clamp(kv.Value, 1, node.MaxRank);
            }
        }
    }

    public SkillMutationSummary BuildSkillMutation(string skillId, IEnumerable<ItemComponentData>? socketedGemComponents = null)
    {
        int proj = 0;
        int pierce = 0;
        float aoe = 0f;
        float cdr = 0f;
        DamageType? converted = null;
        int allocatedRanks = 0;
        var mods = new List<Modifier>();

        foreach (var kv in _ranks)
        {
            if (kv.Value <= 0 || !_catalog.TryGetValue(kv.Key, out var node)) continue;
            if (!string.Equals(node.CoreSkillId, skillId, StringComparison.OrdinalIgnoreCase)) continue;

            int rank = kv.Value;
            allocatedRanks += rank;
            proj += node.AddedProjectilesPerRank * rank;
            pierce += node.AddedPiercePerRank * rank;
            aoe += node.AreaRadiusBonusPerRank * rank;
            cdr += node.CooldownReductionPerRank * rank;
            if (node.ConvertedDamageType.HasValue)
            {
                converted = node.ConvertedDamageType.Value;
            }

            foreach (var m in node.ModifiersPerRank)
            {
                mods.Add(m with
                {
                    Id = $"FB_{node.Id}_R{rank}_{m.Id}",
                    Value = m.Value * rank
                });
            }
        }

        return MergeGemComponentsIntoMutation(
            skillId, proj, pierce, aoe, cdr, converted, allocatedRanks, mods, socketedGemComponents);
    }

    public static SkillMutationSummary BuildGemOnlyMutation(string skillId, IEnumerable<ItemComponentData>? socketedGemComponents)
        => MergeGemComponentsIntoMutation(skillId, 0, 0, 0f, 0f, null, 0, [], socketedGemComponents);

    private static SkillMutationSummary MergeGemComponentsIntoMutation(
        string skillId,
        int proj,
        int pierce,
        float aoe,
        float cdr,
        DamageType? converted,
        int allocatedRanks,
        List<Modifier> mods,
        IEnumerable<ItemComponentData>? socketedGemComponents)
    {
        int activeGemCount = 0;
        if (socketedGemComponents != null)
        {
            foreach (var cmp in socketedGemComponents)
            {
                bool targetsAllCore = cmp.TargetCoreSkillIds is { Count: > 0 } &&
                    cmp.TargetCoreSkillIds.Contains(skillId, StringComparer.OrdinalIgnoreCase);
                if (!targetsAllCore) continue;

                activeGemCount++;
                proj += cmp.AddedProjectiles;
                pierce += cmp.AddedPierceCount;
                aoe += cmp.AreaRadiusBonus;
                cdr += cmp.CooldownReductionPercent;
                if (cmp.ConvertedDamageType.HasValue && !converted.HasValue)
                {
                    converted = cmp.ConvertedDamageType.Value;
                }

                // Gem skill modifiers are tagged for this skill mutation without double-counting item passive character modifiers
                if (cmp.AddedProjectiles > 0 || cmp.AddedPierceCount > 0 || cmp.AreaRadiusBonus > 0f)
                {
                    mods.Add(new Modifier
                    {
                        Id = $"GEM_SOCK_{cmp.Id}_{skillId}",
                        Type = ModifierType.DamageMultiplier,
                        Mode = ModifierMode.Increased,
                        AppliesTo = "All",
                        Value = 0.05f
                    });
                }
            }
        }

        return new SkillMutationSummary(
            proj,
            pierce,
            aoe,
            Math.Clamp(cdr, 0f, 0.70f),
            converted,
            allocatedRanks,
            activeGemCount,
            mods);
    }

    public (SkillData MutatedSkill, SkillMutationSummary Mutation) ApplyMutationToSkill(
        SkillData baseSkill,
        IEnumerable<ItemComponentData>? socketedGemComponents = null)
    {
        var mutation = BuildSkillMutation(baseSkill.Id, socketedGemComponents);
        var mutated = baseSkill with
        {
            ProjectileCount = Math.Max(1, baseSkill.ProjectileCount + mutation.AddedProjectiles),
            PierceCount = Math.Max(0, baseSkill.PierceCount + mutation.AddedPierceCount),
            AreaOfEffect = MathF.Max(0.5f, baseSkill.AreaOfEffect + mutation.AreaRadiusBonus),
            Cooldown = MathF.Max(0.15f, baseSkill.Cooldown * (1f - mutation.CooldownReductionPercent)),
            DamageType = mutation.ConvertedDamageType ?? baseSkill.DamageType
        };
        return (mutated, mutation);
    }
}
