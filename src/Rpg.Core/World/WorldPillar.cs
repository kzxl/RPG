namespace Rpg.Core.World;

/// <summary>
/// High-level gameplay pillar partitioning the world while preserving a single shared character state.
/// </summary>
public enum WorldPillar
{
    Frontline = 0,
    WorldEconomy = 1
}

public sealed record AreaPillarProfile(
    WorldPillar PrimaryPillar,
    bool SupportsInstanceRenew,
    bool HasTownTrade,
    bool HasGatheringNodes,
    bool HasRareResourceGuardian);

/// <summary>
/// Pure classifier assigning every area to either Frontline (renewable combat/endgame) or WorldEconomy (trade towns/outskirts).
/// </summary>
public static class WorldPillarClassifier
{
    private static readonly HashSet<string> OutskirtEconomyAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "AR01", "AR05", "AR08"
    };

    private static readonly HashSet<string> DungeonGuardianAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "AR02", "AR07"
    };

    public static AreaPillarProfile Classify(MapData map)
    {
        ArgumentNullException.ThrowIfNull(map);

        if (map.IsTown || map.Layout == MapLayoutKey.Hub)
        {
            return new AreaPillarProfile(
                PrimaryPillar: WorldPillar.WorldEconomy,
                SupportsInstanceRenew: false,
                HasTownTrade: true,
                HasGatheringNodes: false,
                HasRareResourceGuardian: false);
        }

        if (OutskirtEconomyAreas.Contains(map.Id))
        {
            return new AreaPillarProfile(
                PrimaryPillar: WorldPillar.WorldEconomy,
                SupportsInstanceRenew: true,
                HasTownTrade: false,
                HasGatheringNodes: true,
                HasRareResourceGuardian: true);
        }

        bool hasGuardian = map.Kind == MapKind.EndgameMap || DungeonGuardianAreas.Contains(map.Id);
        return new AreaPillarProfile(
            PrimaryPillar: WorldPillar.Frontline,
            SupportsInstanceRenew: true,
            HasTownTrade: false,
            HasGatheringNodes: true,
            HasRareResourceGuardian: hasGuardian);
    }
}
