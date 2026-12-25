namespace Rpg.Core.World;

public enum AtlasPassiveBranch
{
    Cartography,
    Spire,
    RelicHunter
}

public sealed record AtlasPassiveNode(
    string Id,
    string DisplayName,
    AtlasPassiveBranch Branch,
    string? PrerequisiteNodeId,
    float MapModQuantityBonus = 0f,
    int ExtraMapModifierCap = 0,
    float SpireDustBonus = 0f,
    int SpireComponentBonus = 0,
    float BossRelicDropBonus = 0f,
    float ShrineDurationBonus = 0f);

public sealed record AtlasPassiveBonuses(
    float MapModQuantityBonus,
    int ExtraMapModifierCap,
    float SpireDustBonusMultiplier,
    int SpireComponentBonus,
    float BossRelicDropBonusMultiplier,
    float ShrineDurationMultiplier);

/// <summary>
/// Deterministic endgame Atlas mastery tree unlocking map modifier rewards,
/// Endless Spire payouts, boss relic drop scaling, and shrine duration bonuses.
/// </summary>
public sealed class AtlasPassiveTree
{
    private readonly Dictionary<string, AtlasPassiveNode> _catalog = new(StringComparer.Ordinal);
    private readonly HashSet<string> _allocated = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, AtlasPassiveNode> Catalog => _catalog;
    public IReadOnlyCollection<string> AllocatedNodeIds => _allocated;

    public static IReadOnlyList<AtlasPassiveNode> CreateCanonicalNodes() =>
    [
        // Cartography branch
        new("ATL_CART_1", "Wayfarer Bearings", AtlasPassiveBranch.Cartography, null, MapModQuantityBonus: 0.10f),
        new("ATL_CART_2", "Fracture Resonance", AtlasPassiveBranch.Cartography, "ATL_CART_1", MapModQuantityBonus: 0.15f),
        new("ATL_CART_3", "Keystone Charting", AtlasPassiveBranch.Cartography, "ATL_CART_2", MapModQuantityBonus: 0.20f, ExtraMapModifierCap: 1),
        // Spire branch
        new("ATL_SPR_1", "Ashen Ascent", AtlasPassiveBranch.Spire, null, SpireDustBonus: 0.15f),
        new("ATL_SPR_2", "Shattered Tithe", AtlasPassiveBranch.Spire, "ATL_SPR_1", SpireDustBonus: 0.20f, SpireComponentBonus: 1),
        new("ATL_SPR_3", "Crown of Echoes", AtlasPassiveBranch.Spire, "ATL_SPR_2", SpireDustBonus: 0.30f, SpireComponentBonus: 1),
        // Relic Hunter branch
        new("ATL_REL_1", "Ember Instinct", AtlasPassiveBranch.RelicHunter, null, BossRelicDropBonus: 0.15f),
        new("ATL_REL_2", "Consecrated Vigil", AtlasPassiveBranch.RelicHunter, "ATL_REL_1", ShrineDurationBonus: 0.35f),
        new("ATL_REL_3", "Warden's Hoard", AtlasPassiveBranch.RelicHunter, "ATL_REL_2", BossRelicDropBonus: 0.30f, ShrineDurationBonus: 0.25f)
    ];

    public AtlasPassiveTree(IEnumerable<AtlasPassiveNode>? nodes = null)
    {
        foreach (var node in nodes ?? CreateCanonicalNodes())
        {
            _catalog[node.Id] = node;
        }
    }

    public bool CanAllocate(string nodeId, out string reason)
    {
        if (!_catalog.TryGetValue(nodeId, out var node))
        {
            reason = $"Unknown atlas node: {nodeId}.";
            return false;
        }
        if (_allocated.Contains(nodeId))
        {
            reason = $"Atlas node {nodeId} is already allocated.";
            return false;
        }
        if (!string.IsNullOrEmpty(node.PrerequisiteNodeId) && !_allocated.Contains(node.PrerequisiteNodeId))
        {
            reason = $"Requires prerequisite atlas node {node.PrerequisiteNodeId}.";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    public bool Allocate(string nodeId, out string reason)
    {
        if (!CanAllocate(nodeId, out reason)) return false;
        _allocated.Add(nodeId);
        return true;
    }

    public bool Refund(string nodeId, out string reason)
    {
        if (!_allocated.Contains(nodeId))
        {
            reason = $"Atlas node {nodeId} is not allocated.";
            return false;
        }
        bool hasAllocatedDependent = _catalog.Values.Any(n =>
            _allocated.Contains(n.Id) &&
            string.Equals(n.PrerequisiteNodeId, nodeId, StringComparison.Ordinal));
        if (hasAllocatedDependent)
        {
            reason = $"Cannot refund {nodeId} while a dependent node is allocated.";
            return false;
        }
        _allocated.Remove(nodeId);
        reason = string.Empty;
        return true;
    }

    public AtlasPassiveBonuses ComputeBonuses()
    {
        float mapQty = 0f;
        int extraCap = 0;
        float spireDust = 0f;
        int spireComps = 0;
        float bossRelic = 0f;
        float shrineDur = 0f;

        foreach (string id in _allocated)
        {
            if (!_catalog.TryGetValue(id, out var n)) continue;
            mapQty += n.MapModQuantityBonus;
            extraCap += n.ExtraMapModifierCap;
            spireDust += n.SpireDustBonus;
            spireComps += n.SpireComponentBonus;
            bossRelic += n.BossRelicDropBonus;
            shrineDur += n.ShrineDurationBonus;
        }

        return new AtlasPassiveBonuses(
            MapModQuantityBonus: mapQty,
            ExtraMapModifierCap: extraCap,
            SpireDustBonusMultiplier: 1f + spireDust,
            SpireComponentBonus: spireComps,
            BossRelicDropBonusMultiplier: 1f + bossRelic,
            ShrineDurationMultiplier: 1f + shrineDur);
    }

    public List<string> ExportAllocated() => _allocated.OrderBy(x => x, StringComparer.Ordinal).ToList();

    public void RestoreAllocated(IEnumerable<string>? ids)
    {
        _allocated.Clear();
        if (ids == null) return;
        foreach (string id in ids)
        {
            if (_catalog.ContainsKey(id)) _allocated.Add(id);
        }
    }
}
