using Rpg.Core.Combat;
using Rpg.Core.Modifiers;

namespace Rpg.Core.Progression;

public enum PassivePrerequisiteKind
{
    None,
    Linked,
    Alternative
}

public sealed record PassiveNodeData
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Branch { get; init; } = string.Empty;
    public PassivePrerequisiteKind Prerequisite { get; init; } = PassivePrerequisiteKind.None;
    public string PrerequisiteNodeId { get; init; } = string.Empty;
    public IReadOnlyList<string> AlternativeNodes { get; init; } = [];
    public IReadOnlyList<Modifier> Modifiers { get; init; } = [];
    public bool IsKeystone { get; init; }

    /// <summary>Rule-changing keystone flags granted while this node is allocated.</summary>
    public KeystoneRule KeystoneRule { get; init; }
    public float UiX { get; init; }
    public float UiY { get; init; }
}

public sealed record PassiveAllocationResult(bool Success, string Message, IReadOnlyList<string>? RefundedNodes = null);

/// <summary>
/// Passive skill tree engine (`12` §4–§6, `17` §5, Tests P4–P9, U5–U6):
/// enforces None/Linked/Alternative exclusion, BFS connectivity, cascade respec, and single Undo.
/// </summary>
public sealed class PassiveTree
{
    private readonly Dictionary<string, PassiveNodeData> _catalog = new(StringComparer.Ordinal);
    private readonly HashSet<string> _allocated = new(StringComparer.Ordinal);
    private string? _lastAllocatedForUndo;

    public IReadOnlyDictionary<string, PassiveNodeData> Catalog => _catalog;
    public IReadOnlyCollection<string> AllocatedNodeIds => _allocated;
    public bool CanUndoLast => !string.IsNullOrEmpty(_lastAllocatedForUndo) && _allocated.Contains(_lastAllocatedForUndo);

    public PassiveTree(IEnumerable<PassiveNodeData> nodes)
    {
        foreach (var node in nodes)
        {
            _catalog[node.Id] = node;
        }
    }

    public int GetAvailablePoints(CharacterProgression progression)
        => Math.Max(0, progression.TotalPassivePointsEarned - _allocated.Count);

    public PassiveAllocationResult CanAllocate(string nodeId, CharacterProgression progression)
    {
        if (!_catalog.TryGetValue(nodeId, out var node))
            return new PassiveAllocationResult(false, $"Unknown passive node {nodeId}.");

        if (_allocated.Contains(nodeId))
            return new PassiveAllocationResult(false, $"{node.Name} is already allocated.");

        if (GetAvailablePoints(progression) <= 0)
            return new PassiveAllocationResult(false, "No PassivePointsAvailable.");

        if (node.Prerequisite != PassivePrerequisiteKind.None &&
            !_allocated.Contains(node.PrerequisiteNodeId))
        {
            string reqName = _catalog.TryGetValue(node.PrerequisiteNodeId, out var reqNode) ? reqNode.Name : node.PrerequisiteNodeId;
            return new PassiveAllocationResult(false, $"Requires allocated prerequisite node: {reqName}.");
        }

        // Check mutual exclusivity (`Alternative` pair lock per `12` §4.2, `17` §5, Test U5)
        foreach (var altId in node.AlternativeNodes)
        {
            if (_allocated.Contains(altId))
            {
                string blockingName = _catalog.TryGetValue(altId, out var altNode) ? altNode.Name : altId;
                return new PassiveAllocationResult(false, $"Locked by mutually exclusive Alternative choice: {blockingName}.");
            }
        }

        return new PassiveAllocationResult(true, "Allocatable");
    }

    public PassiveAllocationResult Allocate(string nodeId, CharacterProgression progression, Combatant character)
    {
        var check = CanAllocate(nodeId, progression);
        if (!check.Success) return check;

        _allocated.Add(nodeId);
        _lastAllocatedForUndo = nodeId;
        SyncToCharacter(character);
        return new PassiveAllocationResult(true, $"Allocated {_catalog[nodeId].Name}.");
    }

    public PassiveAllocationResult UndoLast(Combatant character)
    {
        if (!CanUndoLast || _lastAllocatedForUndo == null)
            return new PassiveAllocationResult(false, "Nothing to undo.");

        string target = _lastAllocatedForUndo;
        _lastAllocatedForUndo = null;
        return RefundWithCascade(target, character);
    }

    public void ClearSessionUndo() => _lastAllocatedForUndo = null;

    /// <summary>
    /// Refunds a node and cascades removal to any nodes disconnected from root (`Prerequisite == None`),
    /// enforcing tree connectivity (`12` §6, Test U6).
    /// </summary>
    public PassiveAllocationResult RefundWithCascade(string nodeId, Combatant character)
    {
        if (!_allocated.Contains(nodeId))
            return new PassiveAllocationResult(false, $"Node {nodeId} is not allocated.");

        _allocated.Remove(nodeId);
        var refunded = new List<string> { nodeId };

        // BFS from all still-allocated root gateways (`Prerequisite == None`)
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();

        foreach (var id in _allocated)
        {
            if (_catalog.TryGetValue(id, out var n) && n.Prerequisite == PassivePrerequisiteKind.None)
            {
                reachable.Add(id);
                queue.Enqueue(id);
            }
        }

        while (queue.Count > 0)
        {
            string curr = queue.Dequeue();
            foreach (var id in _allocated)
            {
                if (reachable.Contains(id)) continue;
                if (_catalog.TryGetValue(id, out var candidate) && candidate.PrerequisiteNodeId == curr)
                {
                    reachable.Add(id);
                    queue.Enqueue(id);
                }
            }
        }

        var orphaned = _allocated.Where(id => !reachable.Contains(id)).ToList();
        foreach (var orphan in orphaned)
        {
            _allocated.Remove(orphan);
            refunded.Add(orphan);
        }

        SyncToCharacter(character);
        return new PassiveAllocationResult(true, $"Refunded {refunded.Count} node(s).", refunded);
    }

    public void RestoreAllocated(IEnumerable<string> nodeIds, Combatant character)
    {
        _allocated.Clear();
        foreach (var id in nodeIds)
        {
            if (_catalog.ContainsKey(id)) _allocated.Add(id);
        }
        _lastAllocatedForUndo = null;
        SyncToCharacter(character);
    }

    public void SyncToCharacter(Combatant character)
    {
        var mods = new List<Modifier>();
        var keystones = KeystoneRule.None;
        foreach (var id in _allocated)
        {
            if (_catalog.TryGetValue(id, out var node))
            {
                mods.AddRange(node.Modifiers);
                keystones |= node.KeystoneRule;
            }
        }
        character.SetPassiveKeystoneRules(keystones);
        character.SetPassiveModifiers(mods);
    }
}
