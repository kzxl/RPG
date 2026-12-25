using System.Globalization;
using Rpg.Core.Common;

namespace Rpg.Core.World;

/// <summary>
/// Deterministic floor descriptor for the Endless Spire (`W2-G5`). Rewards are pure components:
/// no gold/shard entry fee or payout channel exists on this surface (`D-N05`).
/// </summary>
public sealed record SpireFloorConfig(
    int FloorNumber,
    ulong FloorSeed,
    int EffectiveMonsterLevel,
    float HpMultiplier,
    float DamageMultiplier,
    int MapModifierCount,
    bool IsBossMilestone,
    string? MilestoneBossId,
    int RewardComponentCount,
    MapLayoutKey? LayoutOverride = null,
    string? BiomeOverride = null);

/// <summary>
/// Pure floor-scaling engine for the Endless Spire. All values derive from <c>(runSeed, floorNumber)</c>
/// through the seeded RNG (`D-T03`, `11` §8.4); there is no real-world season gate and no currency entry fee (`D-N05`).
/// </summary>
public static class EndlessSpireEngine
{
    public static readonly IReadOnlyList<string> DefaultBossPool = ["B01", "B02", "B03"];
    public static readonly IReadOnlyList<MapLayoutKey> SpireLayoutPool =
    [
        MapLayoutKey.Rooms,
        MapLayoutKey.CourtyardGrid,
        MapLayoutKey.CanyonSplit,
        MapLayoutKey.SpiralDescent,
        MapLayoutKey.Crossroads,
        MapLayoutKey.ArenaSingle
    ];
    public static readonly IReadOnlyList<string> SpireBiomePool =
    [
        "caldera", "frost", "fen", "chasm", "spear_pass", "glass_march", "crypt", "keep"
    ];

    private const ulong SeedStride = 0x9E3779B97F4A7C15UL;

    public static SpireFloorConfig GenerateFloor(ulong runSeed, int floorNumber, IReadOnlyList<string>? bossPool = null)
    {
        floorNumber = Math.Max(1, floorNumber);

        // Bijective mix: distinct (runSeed, floorNumber) pairs cannot alias, so replays reproduce floor for floor.
        ulong floorSeed = Mix64(runSeed + (ulong)floorNumber * SeedStride);

        bool isBossMilestone = floorNumber % 5 == 0;
        string? milestoneBossId = null;
        if (isBossMilestone)
        {
            IReadOnlyList<string> pool = bossPool is { Count: > 0 } ? bossPool : DefaultBossPool;
            milestoneBossId = pool[new SeededRng(floorSeed).NextInt(0, pool.Count)];
        }

        var overrideRng = new SeededRng(floorSeed ^ 0xA5A5A5A5UL);
        var layoutOverride = SpireLayoutPool[(overrideRng.NextInt(0, SpireLayoutPool.Count) + (floorNumber - 1)) % SpireLayoutPool.Count];
        string biomeOverride = SpireBiomePool[(overrideRng.NextInt(0, SpireBiomePool.Count) + (floorNumber - 1)) % SpireBiomePool.Count];

        return new SpireFloorConfig(
            FloorNumber: floorNumber,
            FloorSeed: floorSeed,
            EffectiveMonsterLevel: Math.Min(100, 20 + (floorNumber - 1) * 2),
            HpMultiplier: MathF.Min(12.0f, 1.0f + (floorNumber - 1) * 0.12f),
            DamageMultiplier: MathF.Min(4.0f, 1.0f + (floorNumber - 1) * 0.04f),
            MapModifierCount: Math.Clamp(1 + (floorNumber - 1) / 10, 1, 4),
            IsBossMilestone: isBossMilestone,
            MilestoneBossId: milestoneBossId,
            RewardComponentCount: 1 + (floorNumber / 5) + (isBossMilestone ? 2 : 0),
            LayoutOverride: layoutOverride,
            BiomeOverride: biomeOverride);
    }

    /// <summary>SplitMix64 finalizer (`11` §8.4): every step is invertible, so the mix never collapses inputs.</summary>
    private static ulong Mix64(ulong state)
    {
        ulong z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>
/// In-memory progression of one Spire run plus the lifetime floor ceiling used by save round-trips (`W2-G5`).
/// Entering a run costs nothing (`D-N05`); <see cref="HighestFloorCleared"/> only ever moves forward.
/// </summary>
public sealed class EndlessSpireRunState
{
    public ulong RunSeed { get; private set; }
    public int CurrentFloor { get; private set; }
    public int HighestFloorCleared { get; private set; }
    public bool IsActive { get; private set; }

    public void StartRun(ulong seed, int startFloor = 1)
    {
        RunSeed = seed;
        CurrentFloor = Math.Max(1, startFloor);
        IsActive = true;
    }

    public void CompleteCurrentFloor()
    {
        if (!IsActive) return;
        HighestFloorCleared = Math.Max(HighestFloorCleared, CurrentFloor);
        CurrentFloor++;
    }

    /// <summary>Leaves the run without crediting the floor in progress; cleared floors stay credited.</summary>
    public void AbandonRun() => IsActive = false;

    public void RestoreHighestFloor(int highestFloor)
        => HighestFloorCleared = Math.Max(HighestFloorCleared, Math.Max(0, highestFloor));

    public void Reset()
    {
        RunSeed = 0;
        CurrentFloor = 0;
        HighestFloorCleared = 0;
        IsActive = false;
    }
}

/// <summary>Serialized explored-cell list for one zone, ordered for stable save files (`W2-G5`).</summary>
public sealed record ZoneFogSnapshot(string ZoneId, bool IsTown, IReadOnlyList<string> ExploredCellKeys);

/// <summary>
/// Zone fog-of-war persistence: cell keys are culture-invariant <c>"x,y"</c> strings so a save survives
/// round-trips byte-for-byte. Towns ship pre-revealed instead of relying on a real-world season (`D-T03`, `D-N05`).
/// </summary>
public static class ZoneFogPersistence
{
    public static string FormatCellKey(int x, int y) => $"{x},{y}";

    public static ZoneFogSnapshot CaptureFog(string zoneId, bool isTown, IReadOnlyCollection<(int X, int Y)> exploredCells)
    {
        List<string> keys = exploredCells
            .Distinct()
            .OrderBy(cell => cell.X)
            .ThenBy(cell => cell.Y)
            .Select(cell => FormatCellKey(cell.X, cell.Y))
            .ToList();
        return new ZoneFogSnapshot(zoneId, isTown, keys);
    }

    public static bool ShouldRevealAll(ZoneFogSnapshot snapshot) => snapshot.IsTown;

    public static HashSet<(int X, int Y)> RestoreExploredCells(ZoneFogSnapshot snapshot) => RestoreFogCells(snapshot.ExploredCellKeys);

    public static Dictionary<string, List<string>> ExportFogMap(IReadOnlyDictionary<string, ZoneFogSnapshot> snapshots)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string zoneId in snapshots.Keys.OrderBy(zone => zone, StringComparer.Ordinal))
            map[zoneId] = [.. snapshots[zoneId].ExploredCellKeys];
        return map;
    }

    /// <summary>Repairs corrupt fog data by dropping unparseable keys rather than throwing during load.</summary>
    public static HashSet<(int X, int Y)> RestoreFogCells(IReadOnlyList<string>? cellKeys)
    {
        var cells = new HashSet<(int X, int Y)>();
        if (cellKeys is null) return cells;
        foreach (string key in cellKeys)
            if (TryParseCellKey(key, out (int X, int Y) cell)) cells.Add(cell);
        return cells;
    }

    private static bool TryParseCellKey(string? key, out (int X, int Y) cell)
    {
        cell = default;
        if (string.IsNullOrWhiteSpace(key)) return false;
        string[] parts = key.Split(',');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)) return false;
        if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y)) return false;
        cell = (x, y);
        return true;
    }
}
