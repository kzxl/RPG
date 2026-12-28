using System.Numerics;
using Rpg.Core.Common;

namespace Rpg.Core.World;

public enum MapTileType : byte
{
    Void = 0,
    Floor = 1,
    Wall = 2,
    HazardWater = 3,
    Bridge = 4,
    BossDoor = 5,
    SecretWall = 6,
    Road = 7,
    SanctumFloor = 8,
    ShallowWater = 9
}

public enum MapInteractiveKind
{
    DevotionShrine,
    TreasureTrove,
    SecretBarrier,
    FlameVein,
    HealingWell,
    AmbushBeacon,
    ResourceNode,
    RareResourceVein
}

public sealed class MapInteractiveObject
{
    public string Id { get; init; } = string.Empty;
    public MapInteractiveKind Kind { get; init; }
    public Vector2 Position { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public bool IsActivated { get; set; }
    public bool IsCorruptedShrine { get; init; }
    public bool GuardingWaveSpawned { get; set; }
    public string ResourceCategory { get; init; } = string.Empty;
    public int ResourceTier { get; init; } = 1;
    public bool IsRareNode { get; init; }
    public string? GuardianDisplayName { get; init; }
    public string? GuardianTemplateId { get; init; }
}

public sealed record MapRoomNode(
    int Index,
    Vector2 Center,
    Vector2 HalfExtents,
    string RoomTag);

/// <summary>
/// Runtime deterministic procedural map instance built from area seed (`~8 KB` RAM vs static GB-scale maps).
/// Supports 5 layout algorithms, walkability collision with wall-sliding, Boss Arena locks, Devotion Shrines, and secret rooms.
/// </summary>
public sealed class GeneratedMapInstance
{
    public const float PlayerCollisionRadiusMeters = RuntimeConfig.PlayerCollisionRadiusMeters;

    public string AreaId { get; init; } = string.Empty;
    public ulong Seed { get; init; }
    public MapLayoutKey Layout { get; init; }
    public int OriginX { get; init; }
    public int OriginY { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public required MapTileType[,] Tiles { get; init; }
    public required bool[,] Explored { get; init; }
    public byte[,]? Elevation { get; set; }
    public int ExploredRevision { get; private set; }
    public Vector2 EntryPortalPosition { get; init; }
    public Vector2 ExitPortalPosition { get; set; }
    public List<MapRoomNode> Rooms { get; } = [];
    public List<Vector2> SpawnAnchors { get; } = [];
    public List<MapInteractiveObject> Interactives { get; } = [];
    public List<MapPropObject> Props { get; } = [];
    public string BiomeProfile { get; init; } = "fields";
    public List<MapSceneStamp> Scenes { get; } = [];
    public List<MapBreakableObject> Breakables { get; } = [];

    /// <summary>Size preset the grid was keyed to (Hub layouts always use the Small 100x52 grid).</summary>
    public MapSizePreset SizePreset { get; init; } = MapSizePreset.Small;

    /// <summary>Horizontal layout scale relative to the Small 100-wide grid (1.0 for Small/Hub).</summary>
    public float LayoutScaleX { get; init; } = 1f;

    /// <summary>Vertical layout scale relative to the Small 52-tall grid (1.0 for Small/Hub).</summary>
    public float LayoutScaleY { get; init; } = 1f;

    /// <summary>
    /// Distinct walkable portal positions keyed by destination area id for multi-exit hubs (AR04, AR15, AR16).
    /// Empty for single-exit combat maps, which use <see cref="ExitPortalPosition"/>.
    /// </summary>
    public Dictionary<string, Vector2> ExitPortalPositions { get; } = new(StringComparer.Ordinal);

    public (int Gx, int Gy) WorldToGrid(Vector2 worldPos)
    {
        int gx = (int)MathF.Floor(worldPos.X) - OriginX;
        int gy = (int)MathF.Floor(worldPos.Y) - OriginY;
        return (gx, gy);
    }

    public Vector2 GridToWorldCenter(int gx, int gy)
        => new(OriginX + gx + 0.5f, OriginY + gy + 0.5f);

    public bool InBounds(int gx, int gy)
        => gx >= 0 && gx < Width && gy >= 0 && gy < Height;

    public MapTileType GetTileGrid(int gx, int gy)
        => InBounds(gx, gy) ? Tiles[gx, gy] : MapTileType.Void;

    public void SetTileGrid(int gx, int gy, MapTileType tile)
    {
        if (InBounds(gx, gy)) Tiles[gx, gy] = tile;
    }

    public MapTileType GetTileAtWorld(Vector2 worldPos)
    {
        var (gx, gy) = WorldToGrid(worldPos);
        return GetTileGrid(gx, gy);
    }

    public bool IsPointWalkable(Vector2 pos, bool bossDoorLocked = false)
        => ProceduralMapGenerator.IsWalkableTile(GetTileAtWorld(pos), bossDoorLocked);

    public bool IsFootprintWalkable(Vector2 center, bool bossDoorLocked = false)
        => IsFootprintTilesWalkable(center, bossDoorLocked) && !OverlapsBlockingProp(center);

    private bool IsFootprintTilesWalkable(Vector2 center, bool bossDoorLocked)
    {
        if (!IsPointWalkable(center, bossDoorLocked)) return false;
        float r = PlayerCollisionRadiusMeters;
        return IsPointWalkable(center + new Vector2(r, 0f), bossDoorLocked)
            && IsPointWalkable(center + new Vector2(-r, 0f), bossDoorLocked)
            && IsPointWalkable(center + new Vector2(0f, r), bossDoorLocked)
            && IsPointWalkable(center + new Vector2(0f, -r), bossDoorLocked);
    }

    /// <summary>True when an actor footprint at <paramref name="center"/> overlaps any blocking prop.</summary>
    public bool OverlapsBlockingProp(Vector2 center)
    {
        for (int i = 0; i < Props.Count; i++)
        {
            var prop = Props[i];
            if (!prop.BlocksMovement || prop.CollisionRadius <= 0f) continue;
            float r = PlayerCollisionRadiusMeters + prop.CollisionRadius;
            if (Vector2.DistanceSquared(center, prop.Position) < r * r) return true;
        }
        return false;
    }

    /// <summary>Largest blocking prop collision radius on this map (0 when no blocking props exist).</summary>
    public float GetMaxBlockingPropCollisionRadius()
    {
        float maxRadius = 0f;
        for (int i = 0; i < Props.Count; i++)
        {
            var prop = Props[i];
            if (prop.BlocksMovement && prop.CollisionRadius > maxRadius)
                maxRadius = prop.CollisionRadius;
        }
        return maxRadius;
    }

    /// <summary>
    /// When <paramref name="target"/> is unwalkable because it falls inside a blocking prop's collision circle,
    /// resolves the nearest footprint-walkable edge point on that prop facing <paramref name="from"/>.
    /// Zero allocations.
    /// </summary>
    public bool TryResolveBlockedPropStopPoint(Vector2 from, Vector2 target, bool bossDoorLocked, out Vector2 stopPoint)
    {
        stopPoint = target;
        if (IsFootprintWalkable(target, bossDoorLocked)) return false;

        MapPropObject? blocker = null;
        float deepestPenetration = -1f;
        for (int i = 0; i < Props.Count; i++)
        {
            var prop = Props[i];
            if (!prop.BlocksMovement || prop.CollisionRadius <= 0f) continue;
            float r = PlayerCollisionRadiusMeters + prop.CollisionRadius;
            float distSq = Vector2.DistanceSquared(target, prop.Position);
            if (distSq >= r * r) continue;
            float penetration = r - MathF.Sqrt(distSq);
            if (penetration > deepestPenetration)
            {
                deepestPenetration = penetration;
                blocker = prop;
            }
        }
        if (blocker == null) return false;

        const float edgeMarginMeters = 0.02f;
        float stopRadius = PlayerCollisionRadiusMeters + blocker.CollisionRadius + edgeMarginMeters;
        var radial = from - blocker.Position;
        float radialLenSq = radial.LengthSquared();
        var dir = radialLenSq > 1e-8f ? radial / MathF.Sqrt(radialLenSq) : new Vector2(1f, 0f);

        var direct = blocker.Position + dir * stopRadius;
        if (IsFootprintWalkable(direct, bossDoorLocked))
        {
            stopPoint = direct;
            return true;
        }

        const int halfArcSteps = 36; // 5-degree steps across +/-180 degrees
        const float angleStep = MathF.PI / halfArcSteps;
        for (int k = 1; k <= halfArcSteps; k++)
        {
            float angle = k * angleStep;
            float cos = MathF.Cos(angle);
            float sin = MathF.Sin(angle);

            var dirPos = new Vector2(dir.X * cos - dir.Y * sin, dir.X * sin + dir.Y * cos);
            var candPos = blocker.Position + dirPos * stopRadius;
            bool posOk = IsFootprintWalkable(candPos, bossDoorLocked);

            var dirNeg = new Vector2(dir.X * cos + dir.Y * sin, -dir.X * sin + dir.Y * cos);
            var candNeg = blocker.Position + dirNeg * stopRadius;
            bool negOk = IsFootprintWalkable(candNeg, bossDoorLocked);

            if (posOk && negOk)
            {
                stopPoint = Vector2.DistanceSquared(candPos, target) <= Vector2.DistanceSquared(candNeg, target)
                    ? candPos
                    : candNeg;
                return true;
            }
            if (posOk)
            {
                stopPoint = candPos;
                return true;
            }
            if (negOk)
            {
                stopPoint = candNeg;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Deterministic square-ring grid search (0.5 m step) for the closest footprint-walkable position to <paramref name="target"/>.
    /// Returns <paramref name="target"/> unchanged when it is already walkable or nothing walkable lies within <paramref name="maxSearchRadius"/>.
    /// </summary>
    public Vector2 FindNearestWalkablePosition(Vector2 target, float maxSearchRadius = 6f, bool bossDoorLocked = false)
    {
        if (IsFootprintWalkable(target, bossDoorLocked)) return target;

        const float step = 0.5f;
        float maxRadius = MathF.Max(0f, maxSearchRadius);
        float maxSq = maxRadius * maxRadius;
        int maxRing = (int)MathF.Ceiling(maxRadius / step);
        bool found = false;
        Vector2 best = target;
        float bestSq = float.MaxValue;

        for (int ring = 1; ring <= maxRing; ring++)
        {
            // Every point on this ring is at least ring*step away; stop once that exceeds the best hit.
            float ringMin = ring * step;
            if (found && ringMin * ringMin > bestSq) break;

            for (int dx = -ring; dx <= ring; dx++)
            {
                for (int dy = -ring; dy <= ring; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring) continue;
                    var offset = new Vector2(dx * step, dy * step);
                    float dSq = offset.LengthSquared();
                    if (dSq > maxSq || dSq >= bestSq) continue;
                    var candidate = target + offset;
                    if (!IsFootprintWalkable(candidate, bossDoorLocked)) continue;
                    best = candidate;
                    bestSq = dSq;
                    found = true;
                }
            }
        }

        return found ? best : target;
    }

    /// <summary>Resolves movement with prop-tangent sliding and smooth axis sliding along walls and locked doors.</summary>
    public Vector2 ResolveMovement(Vector2 from, Vector2 to, bool bossDoorLocked = false)
    {
        if (!IsPointWalkable(from, bossDoorLocked))
        {
            // Fallback clamp if an actor was teleported onto a boundary tile
            return IsPointWalkable(to, bossDoorLocked) ? to : from;
        }

        if (IsFootprintWalkable(to, bossDoorLocked)) return to;

        // Let actors that were placed inside a blocking prop step outward instead of freezing in place
        if (OverlapsBlockingProp(from) && IsFootprintTilesWalkable(to, bossDoorLocked) && IsEscapingProps(from, to))
            return to;

        if (TrySlideAroundBlockingProp(from, to, bossDoorLocked, out var propSlide))
            return propSlide;

        var slideX = new Vector2(to.X, from.Y);
        if (IsFootprintWalkable(slideX, bossDoorLocked)) return slideX;

        var slideY = new Vector2(from.X, to.Y);
        if (IsFootprintWalkable(slideY, bossDoorLocked)) return slideY;

        return from;
    }

    private bool TrySlideAroundBlockingProp(Vector2 from, Vector2 to, bool bossDoorLocked, out Vector2 resolved)
    {
        resolved = from;
        var delta = to - from;
        float stepLenSq = delta.LengthSquared();
        if (stepLenSq <= 1e-10f) return false;

        MapPropObject? blocker = null;
        float deepestPenetration = -1f;
        for (int i = 0; i < Props.Count; i++)
        {
            var prop = Props[i];
            if (!prop.BlocksMovement || prop.CollisionRadius <= 0f) continue;
            float r = PlayerCollisionRadiusMeters + prop.CollisionRadius;
            float distSq = Vector2.DistanceSquared(to, prop.Position);
            if (distSq >= r * r) continue;
            float penetration = r - MathF.Sqrt(distSq);
            if (penetration > deepestPenetration)
            {
                deepestPenetration = penetration;
                blocker = prop;
            }
        }
        if (blocker == null) return false;

        var radial = from - blocker.Position;
        float radialLenSq = radial.LengthSquared();
        if (radialLenSq <= 1e-10f) return false;

        float stepLen = MathF.Sqrt(stepLenSq);
        var wantedDir = delta / stepLen;
        var normal = radial / MathF.Sqrt(radialLenSq);

        var tangentA = new Vector2(-normal.Y, normal.X);
        var tangentB = new Vector2(normal.Y, -normal.X);
        float dotA = Vector2.Dot(wantedDir, tangentA);
        const float tieEps = 1e-4f;
        bool isHeadOn = MathF.Abs(dotA) <= tieEps;
        Vector2 primary = (isHeadOn || dotA > 0f) ? tangentA : tangentB;
        Vector2 secondary = (isHeadOn || dotA > 0f) ? tangentB : tangentA;

        var candidate = from + primary * stepLen;
        if (IsFootprintWalkable(candidate, bossDoorLocked))
        {
            resolved = candidate;
            return true;
        }
        var halfCandidate = from + primary * (stepLen * 0.5f);
        if (IsFootprintWalkable(halfCandidate, bossDoorLocked))
        {
            resolved = halfCandidate;
            return true;
        }

        if (isHeadOn)
        {
            var altCandidate = from + secondary * stepLen;
            if (IsFootprintWalkable(altCandidate, bossDoorLocked))
            {
                resolved = altCandidate;
                return true;
            }
            var altHalf = from + secondary * (stepLen * 0.5f);
            if (IsFootprintWalkable(altHalf, bossDoorLocked))
            {
                resolved = altHalf;
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks unobstructed line of sight between two world coordinates against solid walls and locked boss doors.</summary>
    public bool HasLineOfSight(Vector2 from, Vector2 to, bool bossDoorLocked = false)
    {
        var delta = to - from;
        float dist = delta.Length();
        if (dist <= 0.5f) return true;

        var dir = delta / dist;
        for (float t = 0.5f; t < dist; t += 0.5f)
        {
            var sample = from + dir * t;
            var tile = GetTileAtWorld(sample);
            if (tile is MapTileType.Wall or MapTileType.SecretWall) return false;
            if (bossDoorLocked && tile == MapTileType.BossDoor) return false;
        }
        return true;
    }

    private bool IsEscapingProps(Vector2 from, Vector2 to)
    {
        foreach (var prop in Props)
        {
            if (!prop.BlocksMovement || prop.CollisionRadius <= 0f) continue;
            float r = PlayerCollisionRadiusMeters + prop.CollisionRadius;
            float toSq = Vector2.DistanceSquared(to, prop.Position);
            if (toSq >= r * r) continue;
            if (toSq < Vector2.DistanceSquared(from, prop.Position)) return false;
        }
        return true;
    }

    /// <summary>Stable room ids (<c>"{AreaId}:ROOM_{Index:D2}"</c>) whose center cell has been revealed at least once.</summary>
    public HashSet<string> DiscoveredRoomIds { get; } = new(StringComparer.Ordinal);

    /// <summary>Centroid of all BossDoor tiles, or null when the layout has no boss gate.</summary>
    public Vector2? BossDoorPosition
    {
        get
        {
            float sumX = 0f, sumY = 0f;
            int count = 0;
            for (int gx = 0; gx < Width; gx++)
            {
                for (int gy = 0; gy < Height; gy++)
                {
                    if (Tiles[gx, gy] != MapTileType.BossDoor) continue;
                    var c = GridToWorldCenter(gx, gy);
                    sumX += c.X;
                    sumY += c.Y;
                    count++;
                }
            }
            return count == 0 ? null : new Vector2(sumX / count, sumY / count);
        }
    }

    public string GetRoomId(MapRoomNode room) => $"{AreaId}:ROOM_{room.Index:D2}";

    /// <summary>
    /// Reveals fog via <see cref="RevealAround"/> and returns rooms tagged <c>"Secret"</c> whose center cell became
    /// explored for the first time, in room-index order (deterministic). Every newly revealed room is recorded in
    /// <see cref="DiscoveredRoomIds"/> so each room is reported at most once.
    /// </summary>
    public IReadOnlyList<MapRoomNode> RevealAroundAndGetNewSecretRooms(Vector2 worldPos, float radiusMeters = 13f)
    {
        RevealAround(worldPos, radiusMeters);
        var newlyFoundSecrets = new List<MapRoomNode>();
        foreach (var room in Rooms)
        {
            if (!IsRoomCenterExplored(room)) continue;
            if (!DiscoveredRoomIds.Add(GetRoomId(room))) continue;
            if (string.Equals(room.RoomTag, "Secret", StringComparison.Ordinal)) newlyFoundSecrets.Add(room);
        }
        return newlyFoundSecrets;
    }

    /// <summary>Enumerates explored grid cells in stable X-then-Y order.</summary>
    public List<(int X, int Y)> GetExploredCells()
    {
        var cells = new List<(int X, int Y)>();
        for (int gx = 0; gx < Width; gx++)
            for (int gy = 0; gy < Height; gy++)
                if (Explored[gx, gy]) cells.Add((gx, gy));
        return cells;
    }

    /// <summary>
    /// Marks persisted grid cells as explored (out-of-bounds cells are ignored) and silently records rooms whose
    /// centers are now explored as discovered, so a reload does not re-announce them. Returns the newly revealed count.
    /// </summary>
    public int RestoreExploredCells(IEnumerable<(int X, int Y)> cells)
    {
        int restored = 0;
        foreach (var (gx, gy) in cells)
        {
            if (!InBounds(gx, gy) || Explored[gx, gy]) continue;
            Explored[gx, gy] = true;
            restored++;
        }
        if (restored > 0) ExploredRevision++;
        foreach (var room in Rooms)
        {
            if (IsRoomCenterExplored(room)) DiscoveredRoomIds.Add(GetRoomId(room));
        }
        return restored;
    }

    private bool IsRoomCenterExplored(MapRoomNode room)
    {
        var (gx, gy) = WorldToGrid(room.Center);
        return InBounds(gx, gy) && Explored[gx, gy];
    }

    public void RevealAround(Vector2 worldPos, float radiusMeters = 13f)
    {
        var (cgx, cgy) = WorldToGrid(worldPos);
        int rCells = (int)MathF.Ceiling(radiusMeters);
        float rSq = radiusMeters * radiusMeters;

        int minX = Math.Max(0, cgx - rCells);
        int maxX = Math.Min(Width - 1, cgx + rCells);
        int minY = Math.Max(0, cgy - rCells);
        int maxY = Math.Min(Height - 1, cgy + rCells);

        for (int gx = minX; gx <= maxX; gx++)
        {
            for (int gy = minY; gy <= maxY; gy++)
            {
                if (Explored[gx, gy]) continue;
                if (Vector2.DistanceSquared(GridToWorldCenter(gx, gy), worldPos) <= rSq)
                {
                    Explored[gx, gy] = true;
                    ExploredRevision++;
                }
            }
        }
    }

    public bool TryBreakSecretWallAt(Vector2 worldPos, float radiusMeters = 3.2f)
    {
        var barrier = Interactives.FirstOrDefault(o =>
            o.Kind == MapInteractiveKind.SecretBarrier &&
            !o.IsActivated &&
            Vector2.DistanceSquared(o.Position, worldPos) <= radiusMeters * radiusMeters);
        if (barrier == null) return false;

        barrier.IsActivated = true;
        var (bgx, bgy) = WorldToGrid(barrier.Position);
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                if (GetTileGrid(bgx + dx, bgy + dy) == MapTileType.SecretWall)
                {
                    SetTileGrid(bgx + dx, bgy + dy, MapTileType.Floor);
                }
            }
        }
        return true;
    }

    public int CountWalkableTiles()
    {
        int count = 0;
        for (int gx = 0; gx < Width; gx++)
        {
            for (int gy = 0; gy < Height; gy++)
            {
                if (ProceduralMapGenerator.IsWalkableTile(Tiles[gx, gy]))
                    count++;
            }
        }
        return count;
    }

    public int EstimateMemoryBytes()
        => (Width * Height * 2) + (Rooms.Count * 48) + (SpawnAnchors.Count * 8) + (Interactives.Count * 96) + (Props.Count * 48) + 256
           + (Scenes.Count * 48) + (Breakables.Count * 32) + (ExitPortalPositions.Count * 24);

    /// <summary>Encodes <see cref="Elevation"/> row-major (gy * Width + gx) to Base64, or null when flat.</summary>
    public string? GetElevationBase64()
    {
        if (Elevation == null) return null;
        var bytes = new byte[Width * Height];
        for (int gy = 0; gy < Height; gy++)
        {
            int rowOffset = gy * Width;
            for (int gx = 0; gx < Width; gx++)
            {
                bytes[rowOffset + gx] = Elevation[gx, gy];
            }
        }
        return Convert.ToBase64String(bytes);
    }
}

/// <summary>
/// Deterministic procedural map generator with exploration hooks (Devotion Shrines, Treasure Troves, Secret Walls).
/// </summary>
public static class ProceduralMapGenerator
{
    // Small / Hub grid (legacy 100x52 contract; hub bounds stay 100% compatible)
    public const int GridOriginX = -12;
    public const int GridOriginY = -26;
    public const int GridWidth = 100; // X in [-12 .. +87]
    public const int GridHeight = 52; // Y in [-26 .. +25]

    // Medium grid: X in [-12 .. +127], Y in [-36 .. +35]
    public const int MediumGridWidth = 140;
    public const int MediumGridHeight = 72;

    // Large grid: X in [-12 .. +167], Y in [-48 .. +47]
    public const int LargeGridWidth = 180;
    public const int LargeGridHeight = 96;

    /// <summary>Hard cap on props per Small map (see <see cref="GetMaxPropsPerMap"/> for the size-keyed cap).</summary>
    public const int MaxPropsPerMap = 32;
    public const int MinPropsPerMap = 14;
    public const int MemoryBudgetBytes = 16384;
    public const int MaxScenesPerMap = 5;
    public const int MaxBreakablesPerMap = 12;

    /// <summary>Grid dimensions and origin keyed to a size preset. Hub layouts always use the Small 100x52 grid.</summary>
    public readonly record struct MapGridDimensions(int Width, int Height, int OriginX, int OriginY);

    public static MapGridDimensions GetGridDimensions(MapSizePreset preset, MapLayoutKey layout = MapLayoutKey.Linear)
    {
        if (layout == MapLayoutKey.Hub) return new MapGridDimensions(GridWidth, GridHeight, GridOriginX, GridOriginY);
        return preset switch
        {
            MapSizePreset.Medium => new MapGridDimensions(MediumGridWidth, MediumGridHeight, GridOriginX, -MediumGridHeight / 2),
            MapSizePreset.Large => new MapGridDimensions(LargeGridWidth, LargeGridHeight, GridOriginX, -LargeGridHeight / 2),
            _ => new MapGridDimensions(GridWidth, GridHeight, GridOriginX, GridOriginY)
        };
    }

    /// <summary>Size-keyed prop cap: Small 32, Medium 48, Large 64.</summary>
    public static int GetMaxPropsPerMap(MapSizePreset preset) => preset switch
    {
        MapSizePreset.Medium => 48,
        MapSizePreset.Large => 64,
        _ => MaxPropsPerMap
    };

    /// <summary>Size-keyed minimum prop target: Small 14, Medium 21, Large 28.</summary>
    public static int GetMinPropsPerMap(MapSizePreset preset) => preset switch
    {
        MapSizePreset.Medium => 21,
        MapSizePreset.Large => 28,
        _ => MinPropsPerMap
    };

    /// <summary>Size-keyed breakable cap: Small 12, Medium 20, Large 28.</summary>
    public static int GetMaxBreakablesPerMap(MapSizePreset preset) => preset switch
    {
        MapSizePreset.Medium => 20,
        MapSizePreset.Large => 28,
        _ => MaxBreakablesPerMap
    };

    /// <summary>Size-keyed scene stamp cap: Small 5, Medium 7, Large 9.</summary>
    public static int GetMaxScenesPerMap(MapSizePreset preset) => preset switch
    {
        MapSizePreset.Medium => 7,
        MapSizePreset.Large => 9,
        _ => MaxScenesPerMap
    };

    private static int SX(GeneratedMapInstance inst, float v) => (int)MathF.Round(v * inst.LayoutScaleX);
    private static int SY(GeneratedMapInstance inst, float v) => (int)MathF.Round(v * inst.LayoutScaleY);

    public const string AmbushBeaconDisplayName = "Ambush Beacon [Click]";

    /// <summary>Single source of truth for tile walkability (actors, connectivity, walls, prop clearance).</summary>
    public static bool IsWalkableTile(MapTileType tile, bool bossDoorLocked = false)
        => tile is MapTileType.Floor or MapTileType.Bridge or MapTileType.Road or MapTileType.SanctumFloor or MapTileType.ShallowWater
           || (tile == MapTileType.BossDoor && !bossDoorLocked);

    /// <summary>ArenaSingle Boss Sanctum center; blocking props never spawn within <see cref="ArenaPillarFreeRadius"/> of it.</summary>
    public static readonly Vector2 ArenaCenter = new(42f, 0f);
    public const float ArenaPillarFreeRadius = 14f;

    public const string FlameVeinDisplayName = "Fallglass Flame Vein";
    public const string HealingWellDisplayName = "Ashward Wellspring";

    // Boss Gate tile rectangle for ArenaSingle (inclusive world tile coordinates)
    private const int BossDoorMinX = 10;
    private const int BossDoorMaxX = 11;
    private const int BossDoorMinY = -4;
    private const int BossDoorMaxY = 4;

    private const float BlockingPropClearance = 4.0f;
    private const float BlockingPropInteractiveClearance = 4.5f;
    private const float DecorPropClearance = 3.2f;
    private const float PropSpacing = 2.8f;
    private const float BlockingPropSpacing = 4.8f;

    public static GeneratedMapInstance Generate(MapData map, ulong areaSeed)
    {
        var rng = new SeededRng(areaSeed == 0 ? 1UL : areaSeed);
        var dims = GetGridDimensions(map.SizePreset, map.Layout);
        var tiles = new MapTileType[dims.Width, dims.Height];
        var explored = new bool[dims.Width, dims.Height];

        Vector2 entry = map.Checkpoints.Count > 0 ? map.Checkpoints[0] : Vector2.Zero;
        Vector2 exit = map.SpawnPoints.Count > 0
            ? map.SpawnPoints[^1] + new Vector2(5f, 0f)
            : new Vector2(52f, 0f);

        var instance = new GeneratedMapInstance
        {
            AreaId = map.Id,
            Seed = areaSeed,
            Layout = map.Layout,
            OriginX = dims.OriginX,
            OriginY = dims.OriginY,
            Width = dims.Width,
            Height = dims.Height,
            Tiles = tiles,
            Explored = explored,
            EntryPortalPosition = entry,
            ExitPortalPosition = exit,
            BiomeProfile = MapBiomePropCatalog.ResolveBiomeProfile(map.Id, map.Tileset),
            SizePreset = map.Layout == MapLayoutKey.Hub ? MapSizePreset.Small : map.SizePreset,
            LayoutScaleX = dims.Width / (float)GridWidth,
            LayoutScaleY = dims.Height / (float)GridHeight
        };

        switch (map.Layout)
        {
            case MapLayoutKey.Hub:
                GenerateHub(instance, map, rng);
                break;
            case MapLayoutKey.Linear:
                GenerateLinearPath(instance, map, rng);
                break;
            case MapLayoutKey.Rooms:
                GenerateRoomChain(instance, map, rng);
                break;
            case MapLayoutKey.Crossroads:
                GenerateCrossroads(instance, map, rng);
                break;
            case MapLayoutKey.ArenaSingle:
                GenerateArenaSingle(instance, map, rng);
                break;
            case MapLayoutKey.CourtyardGrid:
                GenerateCourtyardGrid(instance, map, rng);
                break;
            case MapLayoutKey.CanyonSplit:
                GenerateCanyonSplit(instance, map, rng);
                break;
            case MapLayoutKey.SpiralDescent:
                GenerateSpiralDescent(instance, map, rng);
                break;
            default:
                GenerateLinearPath(instance, map, rng);
                break;
        }

        // Guarantee authored Checkpoints & Exit Portal are safely carved & reachable for deterministic tests
        if (map.Layout != MapLayoutKey.Hub)
        {
            foreach (var cp in map.Checkpoints)
            {
                CarveCircle(instance, cp, 3.2f, MapTileType.Floor);
            }
            CarveCircle(instance, instance.ExitPortalPosition, 3.0f, MapTileType.Floor);
            foreach (var sp in map.SpawnPoints)
            {
                CarveCircle(instance, sp, 2.8f, MapTileType.Floor);
                if (!instance.SpawnAnchors.Contains(sp)) instance.SpawnAnchors.Add(sp);
            }
            AddExplorationSecrets(instance, map, rng);
            PaintSanctumPockets(instance);
            PaintShallowFringes(instance, rng);
            PlaceSceneStamps(instance, map, rng);
            EnsureConnectivity(instance, map);
        }

        if (map.Layout == MapLayoutKey.ArenaSingle)
        {
            // Keep Boss Gate strictly sealed at X=10..11 (clear of preamble X<=9 and SpawnPoints X>=14)
            CarveRectWorld(instance, BossDoorMinX, BossDoorMinY, BossDoorMaxX, BossDoorMaxY, MapTileType.BossDoor);
        }

        PopulateElevationTerraces(instance, map);

        if (map.Layout != MapLayoutKey.Hub)
        {
            PopulateSceneSetPieces(instance, map, rng);
            PopulateBiomeProps(instance, map, rng);
            PopulateScatteredBreakables(instance, map, rng);
        }

        ApplyPerimeterWalls(instance);
        if (map.Layout != MapLayoutKey.Hub)
        {
            // Isolated derived RNG keeps base terrain, spawns, and PerfProbe fingerprints bit-for-bit identical.
            AddWorldEconomyResourceNodes(instance, map);
        }
        instance.RevealAround(entry, 12f);
        return instance;
    }

    private static void AddWorldEconomyResourceNodes(GeneratedMapInstance inst, MapData map)
    {
        var profile = WorldPillarClassifier.Classify(map);
        if (!profile.HasGatheringNodes) return;

        var resRng = new SeededRng(inst.Seed ^ 0x5245534F55524345UL);
        int tier = map.RecommendedLevel >= 25 ? 3 : map.RecommendedLevel >= 12 ? 2 : 1;
        string[] categories = ["Mining", "Herbalism", "Relic"];
        int targetCount = profile.PrimaryPillar == WorldPillar.WorldEconomy ? 3 : 2;

        var candidates = new List<Vector2>();
        candidates.AddRange(inst.SpawnAnchors);
        candidates.AddRange(inst.Rooms
            .Where(r => !string.Equals(r.RoomTag, "Entry", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.RoomTag, "Boss", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(r.RoomTag, "Hub", StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Center));

        var startGrid = inst.WorldToGrid(inst.EntryPortalPosition);
        var reachable = new HashSet<(int X, int Y)>();
        var bfsQueue = new Queue<(int X, int Y)>();
        if (inst.InBounds(startGrid.Gx, startGrid.Gy))
        {
            reachable.Add((startGrid.Gx, startGrid.Gy));
            bfsQueue.Enqueue((startGrid.Gx, startGrid.Gy));
        }
        ReadOnlySpan<(int Dx, int Dy)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        while (bfsQueue.Count > 0)
        {
            var cur = bfsQueue.Dequeue();
            foreach (var (dx, dy) in dirs)
            {
                int nx = cur.X + dx;
                int ny = cur.Y + dy;
                if (!inst.InBounds(nx, ny) || !IsWalkableTile(inst.GetTileGrid(nx, ny))) continue;
                if (reachable.Add((nx, ny))) bfsQueue.Enqueue((nx, ny));
            }
        }

        bool IsReachable(Vector2 p)
        {
            var (gx, gy) = inst.WorldToGrid(p);
            return reachable.Contains((gx, gy));
        }

        static bool HasPropClearance(GeneratedMapInstance mapInst, Vector2 candidatePos) =>
            mapInst.Props.All(p => Vector2.Distance(p.Position, candidatePos) >= (p.BlocksMovement ? 4.0f : 2.5f));

        var placed = inst.Interactives.Select(i => i.Position).ToList();
        int spawned = 0;

        for (int attempt = 0; attempt < candidates.Count * 6 && spawned < targetCount; attempt++)
        {
            var basePos = candidates[(attempt + resRng.NextInt(0, Math.Max(1, candidates.Count))) % Math.Max(1, candidates.Count)];
            var offset = new Vector2(resRng.NextRange(-4.5f, 4.5f), resRng.NextRange(-4.5f, 4.5f));
            var pos = inst.FindNearestWalkablePosition(basePos + offset, 5f);
            if (!inst.IsPointWalkable(pos)) continue;
            if (!IsReachable(pos)) continue;
            if (Vector2.Distance(pos, inst.EntryPortalPosition) < 10f) continue;
            if (Vector2.Distance(pos, inst.ExitPortalPosition) < 6f) continue;
            if (placed.Any(p => Vector2.Distance(p, pos) < 5f)) continue;
            if (!HasPropClearance(inst, pos)) continue;

            string category = categories[(spawned + resRng.NextInt(0, categories.Length)) % categories.Length];
            string displayName = category switch
            {
                "Herbalism" => $"Ember Herb Cluster (T{tier})",
                "Relic" => $"Fallglass Relic Seam (T{tier})",
                _ => $"Ash Iron Vein (T{tier})"
            };

            inst.Interactives.Add(new MapInteractiveObject
            {
                Id = $"{map.Id}_RES_{spawned + 1}",
                Kind = MapInteractiveKind.ResourceNode,
                Position = pos,
                DisplayName = displayName,
                ResourceCategory = category,
                ResourceTier = tier,
                IsRareNode = false
            });
            placed.Add(pos);
            spawned++;
        }

        if (!profile.HasRareResourceGuardian) return;

        var bossRoom = inst.Rooms.LastOrDefault(r => string.Equals(r.RoomTag, "Boss", StringComparison.OrdinalIgnoreCase));
        var rareCandidates = candidates
            .Where(c => Vector2.Distance(c, inst.EntryPortalPosition) >= 16f &&
                        (bossRoom == null || Vector2.Distance(c, bossRoom.Center) >= 8f))
            .OrderByDescending(c => Vector2.Distance(c, inst.EntryPortalPosition))
            .ToList();
        if (rareCandidates.Count == 0)
        {
            rareCandidates = candidates
                .OrderByDescending(c => Vector2.Distance(c, inst.EntryPortalPosition))
                .ToList();
        }
        if (rareCandidates.Count == 0) return;

        Vector2[] rareOffsets =
        [
            Vector2.Zero,
            new Vector2(3.5f, 2.5f),
            new Vector2(-3.5f, 2.5f),
            new Vector2(3.5f, -2.5f),
            new Vector2(-3.5f, -2.5f),
            new Vector2(5.0f, 0f),
            new Vector2(-5.0f, 0f),
            new Vector2(0f, 5.0f),
            new Vector2(0f, -5.0f)
        ];

        Vector2? chosenRarePos = null;
        foreach (var candidate in rareCandidates.Concat(candidates))
        {
            foreach (var off in rareOffsets)
            {
                var testPos = inst.FindNearestWalkablePosition(candidate + off, 6f);
                if (!inst.IsPointWalkable(testPos)) continue;
                if (!IsReachable(testPos)) continue;
                if (Vector2.Distance(testPos, inst.EntryPortalPosition) < 10f) continue;
                if (Vector2.Distance(testPos, inst.ExitPortalPosition) < 6f) continue;
                if (placed.Any(p => Vector2.Distance(p, testPos) < 3f)) continue;
                if (!HasPropClearance(inst, testPos)) continue;
                chosenRarePos = testPos;
                break;
            }
            if (chosenRarePos.HasValue) break;
        }
        if (!chosenRarePos.HasValue) return;
        var rarePos = chosenRarePos.Value;

        string biome = map.Tileset ?? string.Empty;
        var (guardianTemplate, guardianName, rareCategory, veinName) = biome.Contains("frost", StringComparison.OrdinalIgnoreCase)
            ? ("MON013", "Rimevein Sentinel", "Relic", "Heartstone Frost Seam")
            : biome.Contains("caldera", StringComparison.OrdinalIgnoreCase) || biome.Contains("fire", StringComparison.OrdinalIgnoreCase)
                ? ("MON005", "Cinderhoard Ravager", "Mining", "Molten Heartstone Vein")
                : ("MON004", "Veinwarden Colossus", "Mining", "Sovereign Heartstone Vein");

        inst.Interactives.Add(new MapInteractiveObject
        {
            Id = $"{map.Id}_RARE_VEIN",
            Kind = MapInteractiveKind.RareResourceVein,
            Position = rarePos,
            DisplayName = $"{veinName} (T{tier})",
            ResourceCategory = rareCategory,
            ResourceTier = tier,
            IsRareNode = true,
            GuardianDisplayName = guardianName,
            GuardianTemplateId = guardianTemplate
        });
    }

    // Perimeter hub prop slots kept >= 2 m from hub stations (0,0), (9,0), (-2.2,3.8), (-0.8,-5.2), (2.4,-5.4),
    // (5.4,-2.4), (5.2,3.2), (7.5,-4.5) and from every hub NPC.
    private static readonly (float X, float Y, string PropType)[] HubPropSlots =
    [
        (-2.4f, -6.4f, MapBiomePropCatalog.PropSanctuaryLantern),
        (10.3f, -6.4f, MapBiomePropCatalog.PropSanctuaryLantern),
        (10.3f, 7.2f, MapBiomePropCatalog.PropSanctuaryLantern),
        (-2.4f, 7.2f, MapBiomePropCatalog.PropSanctuaryLantern),
        (4.5f, -6.6f, MapBiomePropCatalog.PropSupplyCrates),
        (2.0f, 7.2f, MapBiomePropCatalog.PropSupplyCrates),
        (10.3f, 3.0f, MapBiomePropCatalog.PropWarBanner),
        (10.3f, -3.0f, MapBiomePropCatalog.PropWarBanner)
    ];

    private static string ResolveHubPropType(string areaId, int index, string defaultPropType)
    {
        if (string.Equals(areaId, "AR15", StringComparison.OrdinalIgnoreCase))
        {
            return index switch
            {
                0 or 2 or 4 or 5 => MapBiomePropCatalog.PropSupplyCrates,
                6 or 7 => MapBiomePropCatalog.PropWarBanner,
                _ => MapBiomePropCatalog.PropSanctuaryLantern
            };
        }

        if (string.Equals(areaId, "AR16", StringComparison.OrdinalIgnoreCase))
        {
            return index switch
            {
                4 => MapBiomePropCatalog.PropSanctuaryLantern,
                5 => MapBiomePropCatalog.PropWarBanner,
                _ => defaultPropType
            };
        }

        return defaultPropType;
    }

    // Multi-exit hub portal slots around the safe-haven perimeter (X in [-3..10], Y in [-7..7]); slot 0 is the legacy
    // primary exit at (9,0). Every slot keeps >= 1.5 m from hub stations and decorative prop slots.
    private static readonly Vector2[] HubExitPortalSlots =
    [
        new(9.0f, 0.0f),
        new(8.5f, 5.8f),
        new(8.0f, -6.3f),
        new(-2.5f, -1.5f),
        new(0.0f, 6.3f),
        new(0.5f, -6.3f),
        new(4.0f, 6.3f),
        new(6.5f, -6.4f)
    ];

    /// <summary>Assigns a distinct, footprint-walkable portal slot to every hub exit (destination area id keyed).</summary>
    private static void AssignHubExitPortals(GeneratedMapInstance inst, MapData map)
    {
        int slot = 0;
        foreach (var exitDef in map.Exits)
        {
            if (string.IsNullOrEmpty(exitDef.ToAreaId) || inst.ExitPortalPositions.ContainsKey(exitDef.ToAreaId)) continue;
            if (slot >= HubExitPortalSlots.Length) break;
            var pos = HubExitPortalSlots[slot++];
            if (!inst.IsFootprintWalkable(pos)) pos = inst.FindNearestWalkablePosition(pos, 2.5f);
            inst.ExitPortalPositions[exitDef.ToAreaId] = pos;
        }
    }

    private static void GenerateHub(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // Fixed Safe Haven strictly within X in [-3..10], Y in [-7..7] so tests clamping [-3.5..64, -8.2..8.2] never fail
        CarveRectWorld(inst, -3, -7, 10, 7, MapTileType.Floor);

        string shrineName;
        if (string.Equals(inst.AreaId, "AR15", StringComparison.OrdinalIgnoreCase))
        {
            // Ironwatch Camp: timber-and-iron staging yard with wide east-west supply road
            CarveRectWorld(inst, -3, -1, 9, 1, MapTileType.Road);
            CarveRectWorld(inst, 1, -2, 5, 2, MapTileType.SanctumFloor);
            shrineName = "Ironwatch Field Shrine (Inspect)";
        }
        else if (string.Equals(inst.AreaId, "AR16", StringComparison.OrdinalIgnoreCase))
        {
            // Frosthollow Haven: north-south courier road bisecting a wide brass-lantern sanctum plaza
            CarveRectWorld(inst, 3, -6, 4, 6, MapTileType.Road);
            CarveRectWorld(inst, 1, -4, 6, 4, MapTileType.SanctumFloor);
            shrineName = "Frosthollow Wayfarer Shrine (Inspect)";
        }
        else
        {
            // Hearthfall Sanctuary (AR04): east-west entry road into the central sanctum square
            CarveRectWorld(inst, -3, 0, 9, 0, MapTileType.Road);
            CarveRectWorld(inst, 1, -3, 6, 3, MapTileType.SanctumFloor);
            shrineName = "Hearthfall Sanctuary Shrine (Inspect)";
        }

        inst.ExitPortalPosition = new Vector2(9.0f, 0.0f);
        inst.Rooms.Add(new MapRoomNode(0, new Vector2(3.5f, 0f), new Vector2(6.5f, 7f), "Hub"));
        inst.Interactives.Add(new MapInteractiveObject
        {
            Id = "SHRINE_HUB_BLESSING",
            Kind = MapInteractiveKind.DevotionShrine,
            Position = new Vector2(7.5f, -4.5f),
            DisplayName = shrineName,
            IsCorruptedShrine = false
        });

        int count = rng.NextInt(6, HubPropSlots.Length + 1);
        for (int i = 0; i < count; i++)
        {
            var slot = HubPropSlots[i];
            string propType = ResolveHubPropType(inst.AreaId, i, slot.PropType);
            var desc = MapBiomePropCatalog.FindDescriptor("hub", propType)
                ?? MapBiomePropCatalog.FindDescriptor("hub", slot.PropType)!;
            float scale = rng.NextRange(desc.MinScale, desc.MaxScale);
            int variant = rng.NextInt(0, 3);
            inst.Props.Add(new MapPropObject(
                $"{inst.AreaId}_PROP_{i:D2}",
                desc.PropType,
                new Vector2(slot.X, slot.Y),
                scale,
                desc.BlocksMovement,
                desc.BlocksMovement ? desc.CollisionRadius : 0f,
                $"v{variant}"));
        }

        if (map.Exits.Count > 1) AssignHubExitPortals(inst, map);
    }

    private static void GenerateLinearPath(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        int corridorHalfW = map.SizePreset switch
        {
            MapSizePreset.Small => 5,
            MapSizePreset.Medium => 6,
            _ => 7
        };
        int endX = SX(inst, map.SizePreset switch
        {
            MapSizePreset.Small => 56,
            MapSizePreset.Medium => 68,
            _ => 76
        });
        float waveAmp = rng.NextRange(5.5f, 11.0f) * inst.LayoutScaleY;
        float waveFreq = rng.NextRange(0.07f, 0.13f) / inst.LayoutScaleX;
        float phase = rng.NextRange(0f, MathF.Tau);
        // Clamp the centerline so the carved band (centerline +- corridorHalfW) stays within Y in [-band..+band]
        int band = SY(inst, 16);
        int bandLimit = band - corridorHalfW;

        int CenterY(int x)
        {
            float ramp = MathF.Min(1f, MathF.Max(0f, x) / 18f); // ease in from the entry clearing
            float cy = MathF.Sin(x * waveFreq + phase) * waveAmp * ramp;
            return Math.Clamp((int)MathF.Round(cy), -bandLimit, bandLimit);
        }

        CarveRectWorld(inst, -4, -6, 5, 6, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, Vector2.Zero, new Vector2(4.5f, 6f), "Entry"));

        int prevX = 2;
        int prevY = 0;
        for (int x = 4; x <= endX; x += 3)
        {
            int iy = CenterY(x);
            CarveCorridorL(inst, prevX, prevY, x, iy, corridorHalfW);
            prevX = x;
            prevY = iy;
        }

        // 4-6 widened clearings spread evenly along the path; the final one hosts the exit portal
        int minClearings = SX(inst, 4);
        int clearingCount = rng.NextInt(minClearings, minClearings + 3);
        int firstX = 14;
        int lastX = endX - 4;
        var clearings = new List<(int X, int Y, int W, int H)>(clearingCount);
        for (int i = 0; i < clearingCount; i++)
        {
            int cx = firstX + (int)MathF.Round(i * (lastX - firstX) / (float)(clearingCount - 1));
            int roomW = rng.NextInt(6, 9);
            int roomH = rng.NextInt(6, 9);
            int cy = Math.Clamp(CenterY(cx), -band + roomH, band - roomH);
            CarveRectWorld(inst, cx - roomW, cy - roomH, cx + roomW, cy + roomH, MapTileType.Floor);
            CarveCorridorL(inst, cx, CenterY(cx), cx, cy, 3);

            bool isLast = i == clearingCount - 1;
            string tag = isLast
                ? (string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss")
                : i == 1 ? "Breather" : "Combat";
            inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(cx, cy), new Vector2(roomW, roomH), tag));
            inst.SpawnAnchors.Add(new Vector2(cx, cy));
            if (!isLast && tag == "Combat")
            {
                inst.SpawnAnchors.Add(new Vector2(cx - roomW / 2, cy + roomH / 2));
            }
            clearings.Add((cx, cy, roomW, roomH));

            // Flanking side alcove off combat clearings (alternating sides, clamped to the playable band)
            if (!isLast && i > 0 && tag == "Combat")
            {
                int side = i % 2 == 0 ? 1 : -1;
                int yInner = cy + side * roomH;
                int yOuter = Math.Clamp(cy + side * (roomH + 4), -band, band);
                if (Math.Abs(yOuter - yInner) >= 2)
                {
                    int ayMin = Math.Min(yInner, yOuter);
                    int ayMax = Math.Max(yInner, yOuter);
                    CarveRectWorld(inst, cx - 3, ayMin, cx + 3, ayMax, MapTileType.Floor);
                    var alcoveCenter = new Vector2(cx, (ayMin + ayMax) / 2);
                    inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, alcoveCenter, new Vector2(3, (ayMax - ayMin) / 2f), "SideAlcove"));
                    inst.SpawnAnchors.Add(alcoveCenter);
                }
            }
        }

        // Biome details: a water channel with a bridge for wet biomes, rubble side pockets otherwise
        bool wetBiome = map.Tileset is "fields" or "crypt";
        for (int i = 1; i < clearings.Count - 1; i++)
        {
            var a = clearings[i];
            var b = clearings[i + 1];
            int midX = (a.X + a.W + b.X - b.W) / 2;
            if (wetBiome)
            {
                if (midX <= a.X + a.W || midX + 1 >= b.X - b.W) continue;
                if (IsNearAuthoredPoint(map, midX + 1f, 4.5f)) continue;
                CarveWaterChannel(inst, midX, CenterY(midX), band);
                break;
            }

            int side = i % 2 == 0 ? -1 : 1;
            int py = CenterY(midX) + side * corridorHalfW;
            int pOuter = Math.Clamp(py + side * 4, -band, band);
            if (Math.Abs(pOuter - py) >= 2)
            {
                CarveRectWorld(inst, midX - 2, Math.Min(py, pOuter), midX + 2, Math.Max(py, pOuter), MapTileType.Floor);
            }
        }

        // Progression road (3 tiles wide) following the corridor centerline; painted last so water channels stay intact
        for (int x = 2; x <= endX; x++)
        {
            int cy = CenterY(x);
            for (int y = cy - 1; y <= cy + 1; y++) PaintTile(inst, x, y, MapTileType.Road);
        }

        var final = clearings[^1];
        inst.ExitPortalPosition = new Vector2(final.X + 2, final.Y);
    }

    private static bool IsNearAuthoredPoint(MapData map, float worldX, float minDx)
    {
        foreach (var p in map.SpawnPoints)
        {
            if (MathF.Abs(p.X - worldX) < minDx) return true;
        }
        foreach (var p in map.Checkpoints)
        {
            if (MathF.Abs(p.X - worldX) < minDx) return true;
        }
        return false;
    }

    /// <summary>Converts a 2-tile wide vertical strip of floor at <paramref name="x"/> into water with a 5-tile Bridge centered on <paramref name="bridgeY"/>.</summary>
    private static void CarveWaterChannel(GeneratedMapInstance inst, int x, int bridgeY, int band)
    {
        for (int wx = x; wx <= x + 1; wx++)
        {
            for (int wy = -band; wy <= band; wy++)
            {
                if (GetWorldTile(inst, wx, wy) == MapTileType.Floor)
                {
                    SetWorldTile(inst, wx, wy, MapTileType.HazardWater);
                }
            }
            for (int wy = bridgeY - 2; wy <= bridgeY + 2; wy++)
            {
                if (GetWorldTile(inst, wx, wy) == MapTileType.HazardWater)
                {
                    SetWorldTile(inst, wx, wy, MapTileType.Bridge);
                }
            }
        }
    }

    private static void GenerateRoomChain(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // 5-7 wide rooms spanning X = 0..72 within Y in [-16..+16] on Small (count and spans scale with the grid)
        int band = SY(inst, 16);
        int spanX = SX(inst, 72);
        int count = rng.NextInt(SX(inst, 5), SX(inst, 8));
        var nodes = new List<(int X, int Y, int W, int H, string Tag)>(count);
        for (int i = 0; i < count; i++)
        {
            int x = (int)MathF.Round(i * (float)spanX / (count - 1));
            int w = i == 0 ? 7 : rng.NextInt(7, 11);
            int h = i == 0 ? 6 : rng.NextInt(6, 10);
            int y = i == 0 ? 0 : rng.NextInt(-(band - h), band - h + 1);
            string tag = i == 0
                ? "Entry"
                : i == count - 1
                    ? (string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss")
                    : i % 2 == 0 ? "Breather" : "Combat";
            nodes.Add((x, y, w, h, tag));
        }

        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            CarveRectWorld(inst, n.X - n.W, n.Y - n.H, n.X + n.W, n.Y + n.H, MapTileType.Floor);
            inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(n.X, n.Y), new Vector2(n.W, n.H), n.Tag));
            if (i > 0)
            {
                var prev = nodes[i - 1];
                CarveCorridorL(inst, prev.X, prev.Y, n.X, n.Y, 4);
                inst.SpawnAnchors.Add(new Vector2(n.X, n.Y));
                if (i < nodes.Count - 1)
                {
                    inst.SpawnAnchors.Add(new Vector2(n.X - n.W / 2, n.Y + n.H / 2));
                }
            }
        }

        // Two branching side-wing chambers (north & south) at Y = +-15..18
        int wingA = 1 + rng.NextInt(0, 2);
        int wingB = count - 2;
        int wingSide = rng.NextInt(0, 2) == 0 ? -1 : 1;
        foreach (var (index, side) in new[] { (wingA, wingSide), (wingB, -wingSide) })
        {
            var host = nodes[index];
            int wingInner = SY(inst, 15);
            int wingOuter = wingInner + 3;
            int yMin = side > 0 ? wingInner : -wingOuter;
            int yMax = side > 0 ? wingOuter : -wingInner;
            int wingY = side > 0 ? wingInner + 1 : -(wingInner + 1);
            CarveCorridorL(inst, host.X, host.Y, host.X, wingY, 2);
            CarveRectWorld(inst, host.X - 4, yMin, host.X + 4, yMax, MapTileType.Floor);
            inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(host.X, wingY), new Vector2(4, 2), "SideWing"));
            inst.SpawnAnchors.Add(new Vector2(host.X, wingY));
            inst.SpawnAnchors.Add(new Vector2(host.X + 2, wingY));
        }

        // Crypt water channels cutting across 1-2 middle rooms with Bridge crossings on the room centerline
        if (map.Tileset == "crypt")
        {
            int channels = 0;
            for (int i = 1; i < nodes.Count - 1 && channels < 2; i++)
            {
                var n = nodes[i];
                if (IsNearAuthoredPoint(map, n.X - 0.5f, 2.5f)) continue;
                for (int wx = n.X - 2; wx <= n.X - 1; wx++)
                {
                    for (int wy = n.Y - n.H; wy <= n.Y + n.H; wy++)
                    {
                        if (GetWorldTile(inst, wx, wy) == MapTileType.Floor)
                        {
                            SetWorldTile(inst, wx, wy, MapTileType.HazardWater);
                        }
                    }
                    for (int wy = n.Y - 1; wy <= n.Y + 1; wy++)
                    {
                        if (GetWorldTile(inst, wx, wy) == MapTileType.HazardWater)
                        {
                            SetWorldTile(inst, wx, wy, MapTileType.Bridge);
                        }
                    }
                }
                channels++;
            }
        }

        // Progression road along the same L-shaped spine as the room corridors
        for (int i = 1; i < nodes.Count; i++)
        {
            PaintRoadL(inst, nodes[i - 1].X, nodes[i - 1].Y, nodes[i].X, nodes[i].Y, 1);
        }

        var last = nodes[^1];
        inst.ExitPortalPosition = new Vector2(last.X + 3, last.Y);
    }

    private static void GenerateCrossroads(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // Spans scale with the grid; (0,0) stays inside the carved entry room on every preset.
        int hubX = SX(inst, 34);
        int eastX = SX(inst, 56);
        int sanctumX = SX(inst, 74);
        int wingY = SY(inst, 15);
        int spokeY = SY(inst, 9);
        int plazaHalfX = SX(inst, 9);
        int plazaHalfY = SY(inst, 8);
        int hubY = rng.NextInt(-2, 3);

        CarveRectWorld(inst, -4, -5, 4, 5, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, Vector2.Zero, new Vector2(4, 5), "Entry"));
        CarveCorridorL(inst, 0, 0, hubX, hubY, 3);

        // Central plaza
        CarveRectWorld(inst, hubX - plazaHalfX, hubY - plazaHalfY, hubX + plazaHalfX, hubY + plazaHalfY, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(hubX, hubY), new Vector2(plazaHalfX, plazaHalfY), "CrossroadsHub"));
        inst.SpawnAnchors.Add(new Vector2(hubX - 4, hubY));
        inst.SpawnAnchors.Add(new Vector2(hubX + 4, hubY));

        // Four wide spokes: north/south wings at Y=+-wingY and east spokes at X=eastX
        int northX = hubX + rng.NextInt(-2, 3);
        int southX = hubX + rng.NextInt(-2, 3);
        int eastNorthY = -spokeY + rng.NextInt(-1, 2);
        int eastSouthY = spokeY + rng.NextInt(-1, 2);
        (int X, int Y, int W, int H, string Tag)[] spokes =
        [
            (northX, -wingY, 6, 3, "SideWing"),
            (southX, wingY, 6, 3, "SideWing"),
            (eastX, eastNorthY, 6, 5, "Combat"),
            (eastX, eastSouthY, 6, 5, "Combat")
        ];
        foreach (var s in spokes)
        {
            CarveCorridorL(inst, hubX, hubY, s.X, s.Y, 3);
            CarveRectWorld(inst, s.X - s.W, s.Y - s.H, s.X + s.W, s.Y + s.H, MapTileType.Floor);
            inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(s.X, s.Y), new Vector2(s.W, s.H), s.Tag));
            inst.SpawnAnchors.Add(new Vector2(s.X, s.Y));
            inst.SpawnAnchors.Add(new Vector2(s.X + 3, s.Y));
        }

        // Outer loop corridors linking the N/S wings to the east spokes
        CarveCorridorL(inst, northX, -wingY, eastX, eastNorthY, 2);
        CarveCorridorL(inst, southX, wingY, eastX, eastSouthY, 2);
        int loopAnchorX = SX(inst, 46);
        inst.SpawnAnchors.Add(new Vector2(loopAnchorX, -wingY));
        inst.SpawnAnchors.Add(new Vector2(loopAnchorX, wingY));

        // Larger grids add a flanking combat chamber off each outer loop corridor
        if (inst.LayoutScaleX > 1.01f)
        {
            int flankY = wingY + 7;
            foreach (int side in new[] { -1, 1 })
            {
                int fx = loopAnchorX;
                int fy = side * flankY;
                CarveCorridorL(inst, fx, side * wingY, fx, fy, 2);
                CarveRectWorld(inst, fx - 5, fy - 3, fx + 5, fy + 3, MapTileType.Floor);
                inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(fx, fy), new Vector2(5, 3), "Combat"));
                inst.SpawnAnchors.Add(new Vector2(fx, fy));
            }
        }

        // Exit sanctum at X=sanctumX fed by both east spokes
        int sanctumY = hubY;
        CarveCorridorL(inst, eastX, eastNorthY, sanctumX, sanctumY, 3);
        CarveCorridorL(inst, eastX, eastSouthY, sanctumX, sanctumY, 3);
        CarveRectWorld(inst, sanctumX - 7, sanctumY - 6, sanctumX + 7, sanctumY + 6, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(sanctumX, sanctumY), new Vector2(7, 6),
            string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss"));
        inst.SpawnAnchors.Add(new Vector2(sanctumX - 2, sanctumY));

        // Progression roads: entry -> plaza -> both east spokes -> exit sanctum
        PaintRoadL(inst, 0, 0, hubX, hubY, 1);
        PaintRoadL(inst, hubX, hubY, eastX, eastNorthY, 1);
        PaintRoadL(inst, hubX, hubY, eastX, eastSouthY, 1);
        PaintRoadL(inst, eastX, eastNorthY, sanctumX, sanctumY, 1);
        PaintRoadL(inst, eastX, eastSouthY, sanctumX, sanctumY, 1);

        inst.ExitPortalPosition = new Vector2(sanctumX + 3, sanctumY);
    }

    private static void GenerateArenaSingle(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // Preamble & outside checkpoint (`23` §3.4: clear look before boss door lock): X in [-4..9], Y in [-7..7]
        CarveRectWorld(inst, -4, -7, 9, 7, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, new Vector2(2.5f, 0f), new Vector2(7f, 7f), "Preamble"));

        // Boss Gate threshold with BossDoor tiles at X=10..11, Y=-4..4
        CarveRectWorld(inst, BossDoorMinX, BossDoorMinY, BossDoorMaxX, BossDoorMaxY, MapTileType.BossDoor);

        // Grand open Boss Sanctum X in [12..72], Y in [-18..+18] on Small (far edge and height scale with the grid),
        // center kept pillar-free (`R-3`). The preamble and Boss Gate stay fixed at X <= 11.
        var sanctum = ArenaSanctumRect(inst);
        CarveRectWorld(inst, sanctum.MinX, sanctum.MinY, sanctum.MaxX, sanctum.MaxY, MapTileType.Floor);
        var arenaCenter = new Vector2((sanctum.MinX + sanctum.MaxX) * 0.5f, 0f);
        inst.Rooms.Add(new MapRoomNode(1, arenaCenter, new Vector2((sanctum.MaxX - sanctum.MinX) * 0.5f, sanctum.MaxY), "Boss"));

        foreach (var sp in map.SpawnPoints)
        {
            CarveCircle(inst, sp, 3.0f, MapTileType.Floor);
        }

        // Decorative north/south alcoves (Y = +-18..22 on Small)
        int alcoveDepth = 4;
        int northX = SX(inst, 26) + rng.NextInt(0, 7);
        int southX = SX(inst, 46) + rng.NextInt(0, 7);
        CarveRectWorld(inst, northX, sanctum.MinY - alcoveDepth, northX + 10, sanctum.MinY, MapTileType.Floor);
        CarveRectWorld(inst, southX, sanctum.MaxY, southX + 10, sanctum.MaxY + alcoveDepth, MapTileType.Floor);
        int northAlcoveY = sanctum.MinY - alcoveDepth / 2;
        int southAlcoveY = sanctum.MaxY + alcoveDepth / 2;
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(northX + 5, northAlcoveY), new Vector2(5, 2), "Alcove"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(southX + 5, southAlcoveY), new Vector2(5, 2), "Alcove"));

        // Vanguard & flank spawn anchors inside the sanctum (X >= 15)
        inst.SpawnAnchors.Add(new Vector2(SX(inst, 20), 0));
        inst.SpawnAnchors.Add(new Vector2(SX(inst, 28), -SY(inst, 10)));
        inst.SpawnAnchors.Add(new Vector2(SX(inst, 28), SY(inst, 10)));
        inst.SpawnAnchors.Add(new Vector2(SX(inst, 42), -SY(inst, 13)));
        inst.SpawnAnchors.Add(new Vector2(SX(inst, 42), SY(inst, 13)));
        inst.SpawnAnchors.Add(new Vector2(SX(inst, 56), -SY(inst, 10)));
        inst.SpawnAnchors.Add(new Vector2(SX(inst, 56), SY(inst, 10)));
        inst.SpawnAnchors.Add(new Vector2(northX + 5, northAlcoveY));
        inst.SpawnAnchors.Add(new Vector2(southX + 5, southAlcoveY));

        // Processional road from the preamble through the gate to the sanctum (BossDoor tiles are never repainted)
        int exitX = sanctum.MaxX - 4;
        PaintRoadL(inst, -3, 0, exitX, 0, 1);

        inst.ExitPortalPosition = new Vector2(exitX, 0f);
    }

    private static void GenerateCourtyardGrid(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // Entry plaza
        CarveRectWorld(inst, -4, -6, 5, 6, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, Vector2.Zero, new Vector2(4.5f, 6f), "Entry"));

        // Central east-west avenue and two north-south avenues (X=26, X=46 on Small; spans scale with the grid)
        int band = SY(inst, 16);
        int[] avenues = [SX(inst, 26), SX(inst, 46)];
        CarveRectWorld(inst, 0, -1, SX(inst, 72), 1, MapTileType.Road);
        foreach (int ax in avenues)
        {
            CarveRectWorld(inst, ax - 2, -band, ax + 2, band, MapTileType.Floor);
            CarveRectWorld(inst, ax - 1, -band, ax + 1, band, MapTileType.Road);
        }

        // 2x3 walled courtyards with gates onto the avenues
        int[] colX = [SX(inst, 16), SX(inst, 36), SX(inst, 56)];
        int courtHalfW = SX(inst, 6);
        int courtOuter = SY(inst, 14);
        int rowOffset = SY(inst, 8);
        int[] rowY = [-rowOffset, rowOffset];
        int courtIndex = 0;
        foreach (int cy in rowY)
        {
            for (int col = 0; col < colX.Length; col++)
            {
                int cx = colX[col];
                int yMin = cy < 0 ? -courtOuter : 3;
                int yMax = cy < 0 ? -3 : courtOuter;
                CarveRectWorld(inst, cx - courtHalfW, yMin, cx + courtHalfW, yMax, MapTileType.Floor);
                int gateY = cy < 0 ? -2 : 2;
                CarveRectWorld(inst, cx - 1, gateY, cx + 1, gateY, MapTileType.Floor);
                // Side doors span the wall gap to the neighbouring north-south avenue
                if (col > 0) CarveRectWorld(inst, avenues[col - 1] + 3, cy - 1, cx - courtHalfW - 1, cy + 1, MapTileType.Floor);
                if (col < avenues.Length) CarveRectWorld(inst, cx + courtHalfW + 1, cy - 1, avenues[col] - 3, cy + 1, MapTileType.Floor);

                // Columned niche on the outer wall
                int nicheY0 = cy < 0 ? -(courtOuter + 2) : courtOuter + 1;
                int nicheY1 = cy < 0 ? -(courtOuter + 1) : courtOuter + 2;
                int nicheOffset = rng.NextInt(-2, 3);
                CarveRectWorld(inst, cx + nicheOffset - 2, nicheY0, cx + nicheOffset + 2, nicheY1, MapTileType.Floor);

                string tag = courtIndex % 3 == 1 ? "Breather" : "Combat";
                inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(cx, cy), new Vector2(courtHalfW, (yMax - yMin) / 2f), tag));
                inst.SpawnAnchors.Add(new Vector2(cx, cy));
                inst.SpawnAnchors.Add(new Vector2(cx + 3, cy + (cy < 0 ? -3 : 3)));
                courtIndex++;
            }
        }

        // Central sanctum plaza on the avenue crossing
        int plazaX = SX(inst, 36);
        CarveRectWorld(inst, plazaX - 4, -3, plazaX + 4, 3, MapTileType.SanctumFloor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(plazaX, 0), new Vector2(4, 3), "CrossroadsHub"));

        // Exit hall at the east end
        int hallX = SX(inst, 69);
        CarveRectWorld(inst, hallX - 5, -6, hallX + 5, 6, MapTileType.Floor);
        CarveRectWorld(inst, hallX - 5, -1, hallX + 5, 1, MapTileType.Road);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(hallX, 0), new Vector2(5, 6),
            string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss"));
        inst.SpawnAnchors.Add(new Vector2(hallX - 3, 0));
        inst.ExitPortalPosition = new Vector2(hallX + 2, 0f);
    }

    private static void GenerateCanyonSplit(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // The entry canyon (X 0..12), fork chamber (X 8..15) and gorge start (X 16) stay fixed so the Wave 1B gorge
        // contract holds on every preset; the gorge, routes, and eastern pass stretch with the grid.
        var gorge = CanyonGorgeRect(inst);
        int routeInner = SY(inst, 8);
        int routeOuter = SY(inst, 16);
        int routeEndX = SX(inst, 66);
        int passMinX = SX(inst, 64);
        int passMaxX = SX(inst, 74);
        int roadY = SY(inst, 12);

        // Entry canyon X=0..12 and fork chamber joining both routes
        CarveRectWorld(inst, -4, -5, 12, 5, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, Vector2.Zero, new Vector2(4.5f, 5f), "Entry"));
        CarveRectWorld(inst, 8, -routeOuter, 15, routeOuter, MapTileType.Floor);

        // Upper (Y=-12) and lower (Y=+12) parallel routes
        int upperJitter = rng.NextInt(-1, 2);
        int lowerJitter = rng.NextInt(-1, 2);
        CarveRectWorld(inst, 12, -routeOuter + upperJitter, routeEndX, -routeInner, MapTileType.Floor);
        CarveRectWorld(inst, 12, routeInner, routeEndX, routeOuter + lowerJitter, MapTileType.Floor);

        // Central HazardWater gorge with Bridge spans (X=28 and X=46 always; extra spans every 18 tiles on larger grids)
        CarveRectWorld(inst, gorge.MinX, gorge.MinY, gorge.MaxX, gorge.MaxY, MapTileType.HazardWater);
        foreach (int bx in CanyonBridgeColumns(gorge))
        {
            CarveRectWorld(inst, bx - 1, -(routeInner - 1), bx + 1, gorge.MinY - 1, MapTileType.Floor);
            CarveRectWorld(inst, bx - 1, gorge.MaxY + 1, bx + 1, routeInner - 1, MapTileType.Floor);
            CarveRectWorld(inst, bx - 1, gorge.MinY, bx + 1, gorge.MaxY, MapTileType.Bridge);
        }

        // Eastern pass where both routes converge
        CarveRectWorld(inst, passMinX, -routeOuter, passMaxX, routeOuter, MapTileType.Floor);

        // Roads along both routes, the entry canyon, and the pass
        int passRoadX = SX(inst, 66);
        CarveRectWorld(inst, 0, -1, 11, 1, MapTileType.Road);
        CarveRectWorld(inst, 10, -(roadY + 1), 12, roadY + 1, MapTileType.Road);
        CarveRectWorld(inst, 10, -(roadY + 1), passRoadX + 2, -(roadY - 1), MapTileType.Road);
        CarveRectWorld(inst, 10, roadY - 1, passRoadX + 2, roadY + 1, MapTileType.Road);
        CarveRectWorld(inst, passRoadX, -(roadY + 1), passRoadX + 2, roadY + 1, MapTileType.Road);
        CarveRectWorld(inst, passRoadX, -1, passMaxX, 1, MapTileType.Road);

        int[] roomX = [SX(inst, 22), SX(inst, 37), SX(inst, 54)];
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(roomX[0], -roadY), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(roomX[0], roadY), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(roomX[1], -roadY), new Vector2(6, 4), "Breather"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(roomX[1], roadY), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(roomX[2], -roadY), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(roomX[2], roadY), new Vector2(6, 4), "Combat"));
        int exitRoomX = SX(inst, 70);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(exitRoomX, 0), new Vector2(4, routeInner),
            string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss"));

        foreach (int sx in new[] { SX(inst, 20), SX(inst, 36), SX(inst, 54) })
        {
            inst.SpawnAnchors.Add(new Vector2(sx, -roadY));
            inst.SpawnAnchors.Add(new Vector2(sx, roadY));
        }
        foreach (int bx in CanyonBridgeColumns(gorge))
        {
            inst.SpawnAnchors.Add(new Vector2(bx + 0.5f, 0f));
        }
        inst.SpawnAnchors.Add(new Vector2(SX(inst, 68), routeInner));
        inst.ExitPortalPosition = new Vector2(SX(inst, 71), 0f);
    }

    private static void GenerateSpiralDescent(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // Loop spans scale with the grid; lane thicknesses (outer 4, middle 3) and the core stay fixed.
        int coreX = SX(inst, 40);
        int outerMinX = SX(inst, 8);
        int outerMaxX = SX(inst, 72);
        int outerY = SY(inst, 18);
        int midMinX = SX(inst, 18);
        int midMaxX = SX(inst, 62);
        int midY = SY(inst, 11);

        CarveRectWorld(inst, -4, -5, 5, 5, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, Vector2.Zero, new Vector2(4.5f, 5f), "Entry"));
        CarveRectWorld(inst, 5, -2, outerMinX, 2, MapTileType.Road);

        // Outer perimeter loop (4 tiles wide): X=8..72, Y=-18..18 on Small
        CarveRectWorld(inst, outerMinX, -outerY, outerMaxX, -(outerY - 3), MapTileType.Floor);
        CarveRectWorld(inst, outerMinX, outerY - 3, outerMaxX, outerY, MapTileType.Floor);
        CarveRectWorld(inst, outerMinX, -outerY, outerMinX + 3, outerY, MapTileType.Floor);
        CarveRectWorld(inst, outerMaxX - 3, -outerY, outerMaxX, outerY, MapTileType.Floor);

        // Middle loop (3 tiles wide): X=18..62, Y=-11..11 on Small
        CarveRectWorld(inst, midMinX, -midY, midMaxX, -(midY - 2), MapTileType.Floor);
        CarveRectWorld(inst, midMinX, midY - 2, midMaxX, midY, MapTileType.Floor);
        CarveRectWorld(inst, midMinX, -midY, midMinX + 2, midY, MapTileType.Floor);
        CarveRectWorld(inst, midMaxX - 2, -midY, midMaxX, midY, MapTileType.Floor);

        // Wide step-in corridors: outer east -> middle east, middle west -> core
        int stepY = rng.NextInt(4, 8);
        CarveRectWorld(inst, midMaxX, stepY - 1, outerMaxX - 3, stepY + 1, MapTileType.Road);
        CarveRectWorld(inst, midMinX + 2, -2, coreX - 7, 2, MapTileType.Floor);
        CarveRectWorld(inst, midMinX + 2, -1, coreX - 7, 1, MapTileType.Road);

        // Central sanctum core
        CarveRectWorld(inst, coreX - 7, -5, coreX + 7, 5, MapTileType.SanctumFloor);

        // Radial shortcuts (narrow): outer north -> middle north, middle south -> core
        CarveRectWorld(inst, coreX - 1, -(outerY - 4), coreX + 1, -(midY + 1), MapTileType.Floor);
        CarveRectWorld(inst, coreX - 1, 6, coreX + 1, midY - 3, MapTileType.Floor);

        // Roads around the outer loop's inner lane
        CarveRectWorld(inst, outerMinX + 1, -(outerY - 1), outerMaxX - 1, -(outerY - 2), MapTileType.Road);
        CarveRectWorld(inst, outerMinX + 1, outerY - 2, outerMaxX - 1, outerY - 1, MapTileType.Road);
        CarveRectWorld(inst, outerMinX + 1, -(outerY - 1), outerMinX + 2, outerY - 1, MapTileType.Road);
        CarveRectWorld(inst, outerMaxX - 2, -(outerY - 1), outerMaxX - 1, outerY - 1, MapTileType.Road);

        // Shallow pools in loop corners and core corners
        float outerLaneY = outerY - 1.5f;
        float midLaneY = midY - 1f;
        foreach (var pool in new[]
                 {
                     new Vector2(outerMinX + 2f, -outerLaneY), new Vector2(outerMaxX - 2f, outerLaneY),
                     new Vector2(midMinX + 1.5f, midLaneY), new Vector2(midMaxX - 0.5f, -midLaneY)
                 })
        {
            PaintCircle(inst, pool, 1.8f, MapTileType.ShallowWater);
        }

        float loopCenterX = (outerMinX + outerMaxX) * 0.5f;
        float outerHalfX = (outerMaxX - outerMinX) * 0.5f - 2f;
        float eastLaneX = outerMaxX - 1.5f;
        float midHalfX = (midMaxX - midMinX) * 0.5f - 2f;
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(loopCenterX, -outerLaneY), new Vector2(outerHalfX, 2), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(eastLaneX, 0), new Vector2(2, outerY - 3), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(loopCenterX, outerLaneY), new Vector2(outerHalfX, 2), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(loopCenterX, -midLaneY), new Vector2(midHalfX, 1), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(loopCenterX, midLaneY), new Vector2(midHalfX, 1), "Breather"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(coreX, 0), new Vector2(7, 5),
            string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss"));

        int laneY = SY(inst, 8);
        foreach (var a in new[]
                 {
                     new Vector2(SX(inst, 24), -outerLaneY), new Vector2(SX(inst, 56), -outerLaneY),
                     new Vector2(eastLaneX, -laneY), new Vector2(eastLaneX, laneY),
                     new Vector2(SX(inst, 56), outerLaneY), new Vector2(SX(inst, 24), outerLaneY),
                     new Vector2(SX(inst, 30), -midLaneY), new Vector2(SX(inst, 50), midLaneY),
                     new Vector2(midMaxX - 1, 0), new Vector2(coreX - 4, 0)
                 })
        {
            inst.SpawnAnchors.Add(a);
        }
        inst.ExitPortalPosition = new Vector2(coreX + 4f, 0f);
    }

    private static readonly string[] ProgressionTags = ["Boss", "CrossroadsHub", "Exit", "Breather"];

    /// <summary>Paints SanctumFloor pads inside Boss/CrossroadsHub/Exit/Breather pockets (walkable tiles only).</summary>
    private static void PaintSanctumPockets(GeneratedMapInstance inst)
    {
        foreach (var room in inst.Rooms)
        {
            if (Array.IndexOf(ProgressionTags, room.RoomTag) < 0) continue;
            float radius = MathF.Max(1.5f, MathF.Min(5f, MathF.Min(room.HalfExtents.X, room.HalfExtents.Y) - 1f));
            PaintCircle(inst, room.Center + new Vector2(0.5f, 0.5f), radius, MapTileType.SanctumFloor);
        }
    }

    /// <summary>Paints thin, always-walkable ShallowWater fringes along one edge of up to 2 combat rooms in wet biomes.</summary>
    private static void PaintShallowFringes(GeneratedMapInstance inst, SeededRng rng)
    {
        if (inst.BiomeProfile is not ("crypt" or "frost" or "fen")) return;
        int painted = 0;
        foreach (var room in inst.Rooms)
        {
            if (painted >= 2) break;
            if (room.RoomTag is not ("Combat" or "SideWing")) continue;
            int side = rng.NextInt(0, 2) == 0 ? -1 : 1;
            int cx = (int)room.Center.X;
            int hx = Math.Max(1, (int)room.HalfExtents.X - 1);
            int edgeY = (int)(room.Center.Y + side * room.HalfExtents.Y);
            for (int x = cx - hx; x <= cx + hx; x++)
            {
                for (int d = 0; d < 2; d++) PaintTile(inst, x, edgeY - side * d, MapTileType.ShallowWater);
            }
            painted++;
        }
    }

    private static readonly string[] SceneKindsDefault = ["AmbushCaravan", "WardenOutpost", "ChoirRitualCircle", "SunkenReliquary"];
    private static readonly string[] SceneKindsCrypt = ["SunkenReliquary", "ChoirRitualCircle", "WardenOutpost", "AmbushCaravan"];
    private static readonly string[] SceneKindsFrost = ["FrozenRift", "WardenOutpost", "ChoirRitualCircle", "AmbushCaravan"];
    private static readonly string[] SceneKindsFen = ["BlightGrove", "SunkenReliquary", "ChoirRitualCircle", "AmbushCaravan"];
    private static readonly string[] SceneKindsChasm = ["ChasmAltar", "SunkenReliquary", "WardenOutpost", "AmbushCaravan"];
    private static readonly string[] SceneKindsMartial = ["WardenOutpost", "AmbushCaravan", "ChoirRitualCircle", "SunkenReliquary"];

    private const float SceneRadiusMeters = 4f;
    private const float ScenePadRadius = 2.5f;
    private const float SceneMinSpacing = 9f;

    /// <summary>
    /// Selects 3-4 curated scene set-piece centers in non-entry/non-secret rooms, stamps SanctumFloor pads, and places
    /// one AmbushBeacon on Medium/Large maps. Runs before connectivity so the beacon is guaranteed reachable.
    /// </summary>
    private static void PlaceSceneStamps(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        string[] kinds = inst.BiomeProfile switch
        {
            "crypt" => SceneKindsCrypt,
            "frost" => SceneKindsFrost,
            "fen" => SceneKindsFen,
            "chasm" => SceneKindsChasm,
            "keep" or "spear_pass" => SceneKindsMartial,
            _ => SceneKindsDefault
        };

        var candidates = new List<Vector2>();
        foreach (var room in inst.Rooms)
        {
            if (room.RoomTag is "Entry" or "Secret" or "Preamble" or "Hub") continue;
            candidates.Add(room.Center + new Vector2(0.5f, 0.5f));
        }
        foreach (var anchor in inst.SpawnAnchors) candidates.Add(anchor);

        int sceneBonus = inst.SizePreset switch { MapSizePreset.Medium => 1, MapSizePreset.Large => 2, _ => 0 };
        int target = Math.Min(GetMaxScenesPerMap(inst.SizePreset), rng.NextInt(3 + sceneBonus, 5 + sceneBonus * 2));
        int offset = rng.NextInt(0, kinds.Length);
        var centers = new List<Vector2>(target);
        foreach (var c in candidates)
        {
            if (centers.Count >= target) break;
            if (!IsSceneCenterValid(inst, map, c, centers)) continue;
            centers.Add(c);
        }

        bool wantsAmbush = map.SizePreset != MapSizePreset.Small && centers.Count > 0;
        int ambushIndex = wantsAmbush ? rng.NextInt(0, centers.Count) : -1;
        string flavor = !string.IsNullOrEmpty(map.VignetteKey) ? map.VignetteKey
            : !string.IsNullOrEmpty(map.MotifKey) ? map.MotifKey : inst.BiomeProfile;

        for (int i = 0; i < centers.Count; i++)
        {
            bool ambush = i == ambushIndex;
            string kind = ambush ? "AmbushCaravan" : kinds[(offset + i) % kinds.Length];
            if (!ambush && kind == "AmbushCaravan") kind = kinds[(offset + i + 1) % kinds.Length];
            var center = centers[i];
            PaintCircle(inst, center, ScenePadRadius, MapTileType.SanctumFloor);
            inst.Scenes.Add(new MapSceneStamp(
                $"{map.Id}_SCENE_{i:D2}", kind, center, SceneRadiusMeters, inst.BiomeProfile, $"{kind}:{flavor}", ambush));

            if (ambush)
            {
                inst.Interactives.Add(new MapInteractiveObject
                {
                    Id = $"{map.Id}_AMBUSH_BEACON",
                    Kind = MapInteractiveKind.AmbushBeacon,
                    Position = center,
                    DisplayName = AmbushBeaconDisplayName
                });
            }
        }
    }

    private static bool IsSceneCenterValid(GeneratedMapInstance inst, MapData map, Vector2 c, List<Vector2> chosen)
    {
        if (!IsWalkableTile(inst.GetTileAtWorld(c), bossDoorLocked: true)) return false;
        if (Vector2.Distance(c, inst.EntryPortalPosition) < 10f) return false;
        if (Vector2.Distance(c, inst.ExitPortalPosition) < 5f) return false;
        if (map.Layout == MapLayoutKey.ArenaSingle && c.X < 14f) return false;
        foreach (var o in inst.Interactives) if (Vector2.Distance(c, o.Position) < 5f) return false;
        foreach (var cp in map.Checkpoints) if (Vector2.Distance(c, cp) < 5f) return false;
        foreach (var s in chosen) if (Vector2.Distance(c, s) < SceneMinSpacing) return false;
        return true;
    }

    /// <summary>Dresses each scene stamp with 2-3 symmetric biome props and 2-3 breakables.</summary>
    private static void PopulateSceneSetPieces(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        var descriptors = MapBiomePropCatalog.GetDescriptorsForArea(map.Id, map.Tileset);
        int propCap = GetMaxPropsPerMap(inst.SizePreset);
        int breakableCap = GetMaxBreakablesPerMap(inst.SizePreset);
        foreach (var scene in inst.Scenes)
        {
            int propCount = rng.NextInt(2, 4);
            float angle0 = rng.NextRange(0f, MathF.Tau);
            for (int k = 0; k < propCount && inst.Props.Count < propCap; k++)
            {
                float a = angle0 + k * MathF.Tau / propCount;
                foreach (float radius in new[] { 3.4f, 3.0f, 3.8f })
                foreach (float nudge in new[] { 0f, 0.25f, -0.25f })
                {
                    var pos = scene.Center + new Vector2(MathF.Cos(a + nudge), MathF.Sin(a + nudge)) * radius;
                    var desc = PickWeightedDescriptor(descriptors, rng);
                    bool blocking = desc.BlocksMovement;
                    if (blocking ? !CanPlaceBlockingProp(inst, map, pos, desc.PropType) : !CanPlaceDecorProp(inst, map, pos, desc.PropType)) continue;
                    AddProp(inst, map, desc, pos, blocking, rng);
                    break;
                }
            }

            int breakCount = rng.NextInt(2, 4);
            float b0 = angle0 + MathF.PI / propCount;
            for (int k = 0; k < breakCount && inst.Breakables.Count < breakableCap; k++)
            {
                float a = b0 + k * MathF.Tau / breakCount;
                bool added = false;
                foreach (float radius in new[] { 2.5f, 2.2f, 2.9f })
                foreach (float nudge in new[] { 0f, 0.25f, -0.25f })
                    if (!added && TryAddBreakable(inst, map, scene.Center + new Vector2(MathF.Cos(a + nudge), MathF.Sin(a + nudge)) * radius)) added = true;
            }
        }
    }

    /// <summary>Fills breakables up to 8-12 (Small) / 13-20 (Medium) / 18-28 (Large) per map on walkable tiles away from portals and interactives.</summary>
    private static void PopulateScatteredBreakables(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        int cap = GetMaxBreakablesPerMap(inst.SizePreset);
        int minDesired = inst.SizePreset switch { MapSizePreset.Medium => 13, MapSizePreset.Large => 18, _ => 8 };
        int desired = Math.Min(cap, rng.NextInt(minDesired, cap + 1));
        var anchors = CandidatePositions(inst, rng).Where(p => IsPerimeterBand(inst, p) || IsRoadsideBand(inst, p)).ToList();
        foreach (var anchor in anchors)
        {
            if (inst.Breakables.Count >= desired) break;
            int cluster = rng.NextInt(2, 4);
            float start = rng.NextRange(0f, MathF.Tau);
            for (int i = 0; i < cluster && inst.Breakables.Count < desired; i++)
                TryAddBreakable(inst, map, anchor + new Vector2(MathF.Cos(start + i * 0.8f), MathF.Sin(start + i * 0.8f)) * rng.NextRange(1.6f, 2.4f));
        }
        float maxX = 2f + 78f * inst.LayoutScaleX;
        float maxY = 22f * inst.LayoutScaleY;
        for (int attempt = 0; inst.Breakables.Count < desired && attempt < 12000; attempt++)
        {
            var pos = new Vector2(rng.NextRange(2f, maxX), rng.NextRange(-maxY, maxY));
            TryAddBreakable(inst, map, pos);
        }
    }

    private static bool TryAddBreakable(GeneratedMapInstance inst, MapData map, Vector2 pos)
    {
        if (!IsBreakableAllowedTile(inst.GetTileAtWorld(pos)) || !HasWallInsetClearance(inst, pos)) return false;
        if (Vector2.Distance(pos, inst.EntryPortalPosition) < 3f || Vector2.Distance(pos, inst.ExitPortalPosition) < 3f) return false;
        foreach (var cp in map.Checkpoints) if (Vector2.Distance(pos, cp) < 3f) return false;
        if (map.Id == "AR01" && Vector2.Distance(pos, new Vector2(6f, 2f)) < 3f) return false;
        foreach (var o in inst.Interactives) if (Vector2.Distance(pos, o.Position) < 2.2f) return false;
        foreach (var b in inst.Breakables) if (Vector2.Distance(pos, b.Position) < 1.6f) return false;
        foreach (var p in inst.Props) if (Vector2.Distance(pos, p.Position) < 1.8f) return false;
        inst.Breakables.Add(new MapBreakableObject
        {
            Id = $"{map.Id}_BRK_{inst.Breakables.Count:D2}",
            BreakableType = MapBiomePropCatalog.PickBreakableType(inst.BiomeProfile, inst.Breakables.Count),
            Position = pos
        });
        return true;
    }

    /// <summary>
    /// Safe world-tile envelope for exploration pockets, derived from the scaled map instance so a perimeter wall ring
    /// always stays inside the grid (Small 100x52: X -10..85, Y -24..23).
    /// </summary>
    private static PocketRect PocketBounds(GeneratedMapInstance inst)
        => new(inst.OriginX + 2, inst.OriginY + 2, inst.OriginX + inst.Width - 3, inst.OriginY + inst.Height - 3);

    /// <summary>ArenaSingle Boss Sanctum (Small: X 12..72, Y -18..18); far edge and height scale with the grid.</summary>
    private static PocketRect ArenaSanctumRect(GeneratedMapInstance inst)
    {
        int halfY = SY(inst, 18);
        return new PocketRect(12, -halfY, SX(inst, 72), halfY);
    }

    /// <summary>ArenaSingle Boss Sanctum grown by one tile (Small: 11,-19..73,19): exploration pockets never touch it.</summary>
    private static PocketRect ArenaSanctumExclusion(GeneratedMapInstance inst) => ArenaSanctumRect(inst).Expand(1);

    /// <summary>CanyonSplit HazardWater gorge (Small: X 16..58, Y -4..4); the start column stays fixed, the rest scales.</summary>
    private static PocketRect CanyonGorgeRect(GeneratedMapInstance inst)
    {
        int halfY = SY(inst, 4);
        return new PocketRect(16, -halfY, SX(inst, 58), halfY);
    }

    /// <summary>CanyonSplit gorge plus a safety margin (Small: 14,-5..60,5): pockets never cut into it.</summary>
    private static PocketRect CanyonGorgeExclusion(GeneratedMapInstance inst)
    {
        var g = CanyonGorgeRect(inst);
        return new PocketRect(g.MinX - 2, g.MinY - 1, g.MaxX + 2, g.MaxY + 1);
    }

    /// <summary>Bridge columns across the gorge: X=28 and X=46 always, then every 18 tiles while clear of the far bank.</summary>
    private static IEnumerable<int> CanyonBridgeColumns(PocketRect gorge)
    {
        for (int bx = 28; bx + 1 <= gorge.MaxX - 4; bx += 18) yield return bx;
    }

    /// <summary>Boss Sanctum center for ArenaSingle (Small: <see cref="ArenaCenter"/>).</summary>
    private static Vector2 ResolveArenaCenter(GeneratedMapInstance inst)
    {
        var sanctum = ArenaSanctumRect(inst);
        return new Vector2((sanctum.MinX + sanctum.MaxX) * 0.5f, 0f);
    }

    private static readonly int[] PocketLateralOffsets = [0, -3, 3, -6, 6];
    private static readonly int[] PocketGaps = [1, 2, 4, 7];

    private readonly record struct PocketRect(int MinX, int MinY, int MaxX, int MaxY)
    {
        public PocketRect Expand(int margin) => new(MinX - margin, MinY - margin, MaxX + margin, MaxY + margin);

        public bool Intersects(PocketRect other)
            => MinX <= other.MaxX && other.MinX <= MaxX && MinY <= other.MaxY && other.MinY <= MaxY;
    }

    private sealed record PocketPlan(
        PocketRect Pocket,
        PocketRect OuterCorridor,
        PocketRect? StrictCorridorBand,
        PocketRect CarveCorridor,
        PocketRect? Seal,
        int CenterX,
        int CenterY,
        Vector2 HalfExtents);

    private enum PocketKind
    {
        SecretChamber,
        Shrine,
        FlameVein,
        HealingWell
    }

    /// <summary>
    /// Places the Devotion Shrine, sealed Secret Chamber (SecretWall + Treasure Trove), Flame Vein, and Healing Well in
    /// pockets carved outward from the outer boundary of valid anchor rooms (Combat / SideWing / SideAlcove, or for
    /// layouts without those tags non-boss, non-entry rooms clear of the boss sanctum). Pockets never cross the
    /// CanyonSplit gorge, never enter the ArenaSingle sanctum, and never touch water, bridges, boss gates, or other pockets.
    /// </summary>
    private static void AddExplorationSecrets(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        var anchors = SelectSecretAnchorRooms(inst, map, out int primaryCount);
        var placed = new List<PocketRect>();

        // 1. Hidden Secret Chamber sealed by a destructible SecretWall (most constrained, placed first)
        var secretPlan = FindPocketPlan(inst, map, rng, anchors, primaryCount, placed, PocketKind.SecretChamber);
        if (secretPlan != null)
        {
            CarvePocket(inst, secretPlan, placed);
            var seal = secretPlan.Seal!.Value;
            for (int x = seal.MinX; x <= seal.MaxX; x++)
                for (int y = seal.MinY; y <= seal.MaxY; y++)
                    SetWorldTile(inst, x, y, MapTileType.SecretWall);
            int sealX = (seal.MinX + seal.MaxX) / 2;
            int sealY = (seal.MinY + seal.MaxY) / 2;
            AddSecretChamberObjects(inst, map, new Vector2(sealX + 0.5f, sealY + 0.5f),
                secretPlan.CenterX, secretPlan.CenterY, secretPlan.HalfExtents);
        }
        else
        {
            // Degenerate fallback: a breakable SecretWall pillar inside the first anchor room with the trove beside it
            var host = ResolveFallbackRoomTile(inst, anchors);
            SetWorldTile(inst, host.X, host.Y, MapTileType.SecretWall);
            AddSecretChamberObjects(inst, map, new Vector2(host.X + 0.5f, host.Y + 0.5f), host.X + 2, host.Y, new Vector2(1f, 1f));
        }

        // 2. Desecrated Devotion Shrine in its own breather pocket
        var shrineCenter = PlaceOpenPocket(inst, map, rng, anchors, primaryCount, placed, PocketKind.Shrine, addBreatherRoom: true);
        inst.Interactives.Add(new MapInteractiveObject
        {
            Id = $"{map.Id}_SHRINE",
            Kind = MapInteractiveKind.DevotionShrine,
            Position = shrineCenter,
            DisplayName = "Desecrated Devotion Shrine",
            IsCorruptedShrine = true
        });

        // 3. Flame Vein pocket
        var veinCenter = PlaceOpenPocket(inst, map, rng, anchors, primaryCount, placed, PocketKind.FlameVein, addBreatherRoom: false);
        inst.Interactives.Add(new MapInteractiveObject
        {
            Id = $"{map.Id}_FLAME_VEIN", Kind = MapInteractiveKind.FlameVein,
            Position = veinCenter, DisplayName = FlameVeinDisplayName
        });

        // 4. Healing Well pocket (Medium / Large maps only)
        if (map.SizePreset != MapSizePreset.Small)
        {
            var wellCenter = PlaceOpenPocket(inst, map, rng, anchors, primaryCount, placed, PocketKind.HealingWell, addBreatherRoom: false);
            inst.Interactives.Add(new MapInteractiveObject
            {
                Id = $"{map.Id}_HEALING_WELL", Kind = MapInteractiveKind.HealingWell,
                Position = wellCenter, DisplayName = HealingWellDisplayName
            });
        }
    }

    private static void AddSecretChamberObjects(GeneratedMapInstance inst, MapData map, Vector2 barrierPos, int chamberX, int chamberY, Vector2 halfExtents)
    {
        inst.Interactives.Add(new MapInteractiveObject
        {
            Id = $"{map.Id}_SECRET_WALL",
            Kind = MapInteractiveKind.SecretBarrier,
            Position = barrierPos,
            DisplayName = "Cracked Ruin Wall [Click to Break]"
        });

        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(chamberX, chamberY), halfExtents, "Secret"));
        inst.Interactives.Add(new MapInteractiveObject
        {
            Id = $"{map.Id}_TROVE",
            Kind = MapInteractiveKind.TreasureTrove,
            Position = new Vector2(chamberX + 0.5f, chamberY + 0.5f),
            DisplayName = "Ancient Treasure Trove [Click]"
        });
    }

    private static Vector2 PlaceOpenPocket(
        GeneratedMapInstance inst, MapData map, SeededRng rng, List<MapRoomNode> anchors, int primaryCount,
        List<PocketRect> placed, PocketKind kind, bool addBreatherRoom)
    {
        var plan = FindPocketPlan(inst, map, rng, anchors, primaryCount, placed, kind);
        if (plan == null)
        {
            var host = ResolveFallbackRoomTile(inst, anchors);
            return new Vector2(host.X + 0.5f, host.Y + 0.5f);
        }

        CarvePocket(inst, plan, placed);
        if (addBreatherRoom)
        {
            inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(plan.CenterX, plan.CenterY), plan.HalfExtents, "Breather"));
        }
        return new Vector2(plan.CenterX + 0.5f, plan.CenterY + 0.5f);
    }

    private static void CarvePocket(GeneratedMapInstance inst, PocketPlan plan, List<PocketRect> placed)
    {
        CarveOpenRect(inst, plan.CarveCorridor);
        CarveOpenRect(inst, plan.Pocket);
        placed.Add(plan.Pocket);
        placed.Add(plan.OuterCorridor);
    }

    /// <summary>Converts only Void tiles inside <paramref name="r"/> to Floor (never repaints roads, water, gates, or seals).</summary>
    private static void CarveOpenRect(GeneratedMapInstance inst, PocketRect r)
    {
        for (int x = r.MinX; x <= r.MaxX; x++)
            for (int y = r.MinY; y <= r.MaxY; y++)
                if (GetWorldTile(inst, x, y) == MapTileType.Void)
                    SetWorldTile(inst, x, y, MapTileType.Floor);
    }

    private static (int X, int Y) ResolveFallbackRoomTile(GeneratedMapInstance inst, List<MapRoomNode> anchors)
    {
        var center = anchors.Count > 0 ? anchors[0].Center : inst.EntryPortalPosition + new Vector2(6f, 0f);
        var pos = inst.FindNearestWalkablePosition(center, 6f, bossDoorLocked: true);
        return ((int)MathF.Floor(pos.X), (int)MathF.Floor(pos.Y));
    }

    /// <summary>
    /// Anchor rooms for exploration pockets: Combat / SideWing / SideAlcove first (the primary block), followed by
    /// non-boss, non-entry rooms that stay clear of the boss sanctum, ordered farthest-from-boss-gate first.
    /// </summary>
    private static List<MapRoomNode> SelectSecretAnchorRooms(GeneratedMapInstance inst, MapData map, out int primaryCount)
    {
        var sanctumExclusion = ArenaSanctumExclusion(inst);
        bool TouchesSanctum(MapRoomNode r)
            => map.Layout == MapLayoutKey.ArenaSingle && RoomTileRect(r).Expand(1).Intersects(sanctumExclusion);

        var primary = inst.Rooms
            .Where(r => r.RoomTag is "Combat" or "SideWing" or "SideAlcove" && !TouchesSanctum(r))
            .ToList();
        primaryCount = primary.Count;

        var bossRef = map.Layout == MapLayoutKey.ArenaSingle
            ? new Vector2((BossDoorMinX + BossDoorMaxX + 1) * 0.5f, 0.5f)
            : inst.Rooms.LastOrDefault(r => r.RoomTag is "Boss" or "Exit")?.Center ?? inst.ExitPortalPosition;
        var fallback = inst.Rooms
            .Where(r => r.RoomTag is not ("Combat" or "SideWing" or "SideAlcove" or "Boss" or "Entry" or "Exit" or "Secret" or "Hub"))
            .Where(r => !TouchesSanctum(r))
            .OrderByDescending(r => Vector2.DistanceSquared(r.Center, bossRef))
            .ThenBy(r => r.Index)
            .ToList();

        var anchors = new List<MapRoomNode>(primary.Count + fallback.Count);
        anchors.AddRange(primary);
        anchors.AddRange(fallback);
        if (anchors.Count == 0)
        {
            anchors.AddRange(inst.Rooms.Where(r => r.RoomTag is not ("Boss" or "Secret") && !TouchesSanctum(r)));
            primaryCount = 0;
        }
        return anchors;
    }

    private static PocketPlan? FindPocketPlan(
        GeneratedMapInstance inst, MapData map, SeededRng rng, List<MapRoomNode> anchors, int primaryCount,
        List<PocketRect> placed, PocketKind kind)
    {
        if (anchors.Count == 0) return null;

        bool sealedChamber = kind == PocketKind.SecretChamber;
        int halfWidth = kind is PocketKind.FlameVein or PocketKind.HealingWell ? 4 : 3;
        const int depth = 5;

        int rotateBlock = primaryCount > 0 ? primaryCount : anchors.Count;
        int anchorStart = rng.NextInt(0, rotateBlock);
        int offsetStart = rng.NextInt(0, PocketLateralOffsets.Length);

        var ordered = new List<MapRoomNode>(anchors.Count);
        for (int i = 0; i < rotateBlock; i++) ordered.Add(anchors[(anchorStart + i) % rotateBlock]);
        for (int i = rotateBlock; i < anchors.Count; i++) ordered.Add(anchors[i]);

        foreach (bool strict in new[] { true, false })
        {
            foreach (var room in ordered)
            {
                foreach (var (dx, dy) in PocketDirections(room))
                {
                    foreach (int gap in PocketGaps)
                    {
                        for (int k = 0; k < PocketLateralOffsets.Length; k++)
                        {
                            int offset = PocketLateralOffsets[(offsetStart + k) % PocketLateralOffsets.Length];
                            var plan = BuildPocketPlan(inst, room, dx, dy, offset, gap, halfWidth, depth, sealedChamber);
                            if (plan != null && IsPocketPlanValid(inst, map, plan, placed, strict)) return plan;
                        }
                    }
                }
            }
        }
        return null;
    }

    /// <summary>Outward (away from the map centerline) vertical first, then west/east, then inward vertical.</summary>
    private static IEnumerable<(int Dx, int Dy)> PocketDirections(MapRoomNode room)
    {
        if (room.Center.Y < -0.01f)
        {
            yield return (0, -1);
            yield return (-1, 0);
            yield return (1, 0);
            yield return (0, 1);
        }
        else if (room.Center.Y > 0.01f)
        {
            yield return (0, 1);
            yield return (-1, 0);
            yield return (1, 0);
            yield return (0, -1);
        }
        else
        {
            yield return (0, -1);
            yield return (0, 1);
            yield return (-1, 0);
            yield return (1, 0);
        }
    }

    /// <summary>Inward-conservative inclusive tile bounds of a room node.</summary>
    private static PocketRect RoomTileRect(MapRoomNode room)
        => new(
            (int)MathF.Ceiling(room.Center.X - room.HalfExtents.X),
            (int)MathF.Ceiling(room.Center.Y - room.HalfExtents.Y),
            (int)MathF.Floor(room.Center.X + room.HalfExtents.X),
            (int)MathF.Floor(room.Center.Y + room.HalfExtents.Y));

    private static PocketPlan? BuildPocketPlan(
        GeneratedMapInstance inst, MapRoomNode room, int dirX, int dirY, int offset, int gap, int halfWidth, int depth, bool sealedChamber)
    {
        bool vertical = dirY != 0;
        int s = vertical ? dirY : dirX;
        var bounds = RoomTileRect(room);

        int lateralMin = vertical ? bounds.MinX + 1 : bounds.MinY + 1;
        int lateralMax = vertical ? bounds.MaxX - 1 : bounds.MaxY - 1;
        if (lateralMax < lateralMin) return null;
        int lateralCenter = (int)MathF.Floor(vertical ? room.Center.X : room.Center.Y);
        int lateral = Math.Clamp(lateralCenter + offset, lateralMin, lateralMax);
        if (offset != 0 && lateral == Math.Clamp(lateralCenter, lateralMin, lateralMax)) return null; // offset collapsed onto the center lane

        int edge = FindRoomEdge(inst, room, bounds, vertical, s, lateral);
        int corridorStart = edge - s;
        int corridorEnd = edge + s * gap;
        int pocketNear = edge + s * (gap + 1);
        int pocketFar = pocketNear + s * (depth - 1);
        int carveEnd = sealedChamber ? corridorEnd - s : pocketNear;

        PocketRect Make(int axis0, int axis1, int lat0, int lat1)
        {
            int aMin = Math.Min(axis0, axis1), aMax = Math.Max(axis0, axis1);
            int lMin = Math.Min(lat0, lat1), lMax = Math.Max(lat0, lat1);
            return vertical ? new PocketRect(lMin, aMin, lMax, aMax) : new PocketRect(aMin, lMin, aMax, lMax);
        }

        var pocket = Make(pocketNear, pocketFar, lateral - halfWidth, lateral + halfWidth);
        var outerCorridor = Make(edge + s, corridorEnd, lateral - 1, lateral + 1);
        PocketRect? strictBand = gap >= 2 ? Make(edge + 2 * s, corridorEnd, lateral - 2, lateral + 2) : null;
        var carveCorridor = Make(corridorStart, carveEnd, lateral - 1, lateral + 1);
        PocketRect? seal = sealedChamber ? Make(corridorEnd, corridorEnd, lateral - 1, lateral + 1) : null;

        int centerAxis = pocketNear + s * (depth / 2);
        var half = vertical ? new Vector2(halfWidth, depth / 2) : new Vector2(depth / 2, halfWidth);
        return vertical
            ? new PocketPlan(pocket, outerCorridor, strictBand, carveCorridor, seal, lateral, centerAxis, half)
            : new PocketPlan(pocket, outerCorridor, strictBand, carveCorridor, seal, centerAxis, lateral, half);
    }

    /// <summary>Walks from the room center along the lane until the last walkable tile inside the room's footprint.</summary>
    private static int FindRoomEdge(GeneratedMapInstance inst, MapRoomNode room, PocketRect bounds, bool vertical, int s, int lateral)
    {
        int conservative = vertical ? (s > 0 ? bounds.MaxY : bounds.MinY) : (s > 0 ? bounds.MaxX : bounds.MinX);
        int axis = (int)MathF.Floor(vertical ? room.Center.Y : room.Center.X);
        float centerAxis = vertical ? room.Center.Y : room.Center.X;
        float halfAxis = vertical ? room.HalfExtents.Y : room.HalfExtents.X;

        bool Walkable(int a) => IsWalkableTile(vertical ? GetWorldTile(inst, lateral, a) : GetWorldTile(inst, a, lateral), bossDoorLocked: true);

        if (!Walkable(axis)) return conservative;
        while (Walkable(axis + s) && MathF.Abs(axis + s - centerAxis) <= halfAxis + 1f) axis += s;
        return axis;
    }

    private static bool IsPocketPlanValid(GeneratedMapInstance inst, MapData map, PocketPlan plan, List<PocketRect> placed, bool strict)
    {
        var bounds = PocketBounds(inst);
        var sanctumExclusion = ArenaSanctumExclusion(inst);
        var gorgeExclusion = CanyonGorgeExclusion(inst);
        foreach (var r in new[] { plan.Pocket, plan.OuterCorridor })
        {
            if (r.MinX < bounds.MinX || r.MaxX > bounds.MaxX || r.MinY < bounds.MinY || r.MaxY > bounds.MaxY) return false;
            if (map.Layout == MapLayoutKey.ArenaSingle && r.Intersects(sanctumExclusion)) return false;
            if (map.Layout == MapLayoutKey.CanyonSplit && r.Intersects(gorgeExclusion)) return false;
            foreach (var other in placed) if (r.Expand(1).Intersects(other)) return false;
            foreach (var room in inst.Rooms)
            {
                if (room.RoomTag is "Boss" or "Exit" or "Secret" && r.Intersects(RoomTileRect(room).Expand(1))) return false;
            }
            if (!AreaFreeOfBlockingSpecials(inst, r.Expand(1))) return false;
        }

        if (plan.Seal is { } seal && !IsAreaVoid(inst, seal)) return false;

        if (strict)
        {
            if (!IsAreaVoid(inst, plan.Pocket.Expand(1))) return false;
            if (plan.StrictCorridorBand is { } band && !IsAreaVoid(inst, band)) return false;
        }
        return true;
    }

    private static bool AreaFreeOfBlockingSpecials(GeneratedMapInstance inst, PocketRect r)
    {
        for (int x = r.MinX; x <= r.MaxX; x++)
            for (int y = r.MinY; y <= r.MaxY; y++)
                if (GetWorldTile(inst, x, y) is MapTileType.HazardWater or MapTileType.Bridge or MapTileType.BossDoor or MapTileType.SecretWall)
                    return false;
        return true;
    }

    private static bool IsAreaVoid(GeneratedMapInstance inst, PocketRect r)
    {
        for (int x = r.MinX; x <= r.MaxX; x++)
            for (int y = r.MinY; y <= r.MaxY; y++)
                if (GetWorldTile(inst, x, y) != MapTileType.Void) return false;
        return true;
    }

    /// <summary>
    /// Guarantees every required target is reachable from the entry. Unreachable targets are linked to the NEAREST
    /// already-reachable tile with a non-destructive connector (Void becomes Floor, HazardWater becomes Bridge,
    /// everything else is left intact) so gorges are spanned locally instead of being bridged blindly from the entry.
    /// </summary>
    private static void EnsureConnectivity(GeneratedMapInstance inst, MapData map)
    {
        bool[,] ReachableSet()
        {
            var seen = new bool[inst.Width, inst.Height];
            var start = inst.WorldToGrid(inst.EntryPortalPosition);
            if (!inst.InBounds(start.Gx, start.Gy)) return seen;
            var queue = new Queue<(int X, int Y)>();
            queue.Enqueue(start); seen[start.Gx, start.Gy] = true;
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                foreach (var d in new[] { (1,0), (-1,0), (0,1), (0,-1) })
                {
                    int x = p.X + d.Item1, y = p.Y + d.Item2;
                    if (!inst.InBounds(x,y) || seen[x,y]) continue;
                    if (!IsWalkableTile(inst.GetTileGrid(x,y))) continue;
                    seen[x,y] = true; queue.Enqueue((x,y));
                }
            }
            return seen;
        }

        bool IsReached(bool[,] seen, Vector2 target)
        {
            var end = inst.WorldToGrid(target);
            return inst.InBounds(end.Gx, end.Gy) && seen[end.Gx, end.Gy];
        }

        var required = new List<Vector2> { inst.ExitPortalPosition };
        required.AddRange(map.Checkpoints);
        required.AddRange(inst.Interactives.Where(i => i.Kind is not (MapInteractiveKind.SecretBarrier or MapInteractiveKind.TreasureTrove)).Select(i => i.Position));
        required.AddRange(inst.SpawnAnchors);

        var reach = ReachableSet();
        foreach (var target in required)
        {
            if (IsReached(reach, target)) continue;
            var end = inst.WorldToGrid(target);
            if (!inst.InBounds(end.Gx, end.Gy)) continue;

            if (TryFindNearestReached(inst, reach, end.Gx, end.Gy, out int nx, out int ny))
            {
                PaintConnectorL(inst, nx + inst.OriginX, ny + inst.OriginY, end.Gx + inst.OriginX, end.Gy + inst.OriginY, 1);
                reach = ReachableSet();
                if (IsReached(reach, target)) continue;
            }

            // Last resort (legacy): destructive corridor from the entry
            CarveCorridorL(inst, (int)inst.EntryPortalPosition.X, (int)inst.EntryPortalPosition.Y, (int)target.X, (int)target.Y, 2);
            reach = ReachableSet();
        }
    }

    private static bool TryFindNearestReached(GeneratedMapInstance inst, bool[,] reach, int gx, int gy, out int bestX, out int bestY)
    {
        bestX = -1; bestY = -1;
        int bestSq = int.MaxValue;
        for (int x = 0; x < inst.Width; x++)
        {
            for (int y = 0; y < inst.Height; y++)
            {
                if (!reach[x, y]) continue;
                int dSq = (x - gx) * (x - gx) + (y - gy) * (y - gy);
                if (dSq >= bestSq) continue;
                bestSq = dSq; bestX = x; bestY = y;
            }
        }
        return bestSq != int.MaxValue;
    }

    /// <summary>L-shaped non-destructive connector: Void becomes Floor, HazardWater becomes Bridge, other tiles stay.</summary>
    private static void PaintConnectorL(GeneratedMapInstance inst, int x0, int y0, int x1, int y1, int halfWidth)
    {
        void Open(int wx, int wy)
        {
            var tile = GetWorldTile(inst, wx, wy);
            if (tile == MapTileType.Void) SetWorldTile(inst, wx, wy, MapTileType.Floor);
            else if (tile == MapTileType.HazardWater) SetWorldTile(inst, wx, wy, MapTileType.Bridge);
        }

        int stepX = x1 >= x0 ? 1 : -1;
        for (int x = x0; x != x1 + stepX; x += stepX)
            for (int d = -halfWidth; d <= halfWidth; d++) Open(x, y0 + d);
        int stepY = y1 >= y0 ? 1 : -1;
        for (int y = y0; y != y1 + stepY; y += stepY)
            for (int d = -halfWidth; d <= halfWidth; d++) Open(x1 + d, y);
    }


    private static void PopulateBiomeProps(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        var descriptors = MapBiomePropCatalog.GetDescriptorsForArea(map.Id, map.Tileset);
        int propCap = GetMaxPropsPerMap(inst.SizePreset);
        int desired = Math.Min(propCap, Math.Max(inst.Props.Count, rng.NextInt(GetMinPropsPerMap(inst.SizePreset) + 4, propCap + 1)));
        var candidates = CandidatePositions(inst, rng).ToList();
        foreach (bool roadside in new[] { true, false })
        {
            int target = roadside ? Math.Max(1, (int)MathF.Ceiling((desired - inst.Props.Count) * .35f)) : Math.Max(1, (int)MathF.Ceiling((desired - inst.Props.Count) * .45f));
            int added = 0;
            foreach (var pos in candidates)
            {
                if (inst.Props.Count >= desired || added >= target) break;
                if (roadside ? !IsRoadsideBand(inst, pos) : !IsPerimeterBand(inst, pos)) continue;
                if (roadside && inst.Props.Any(p => IsRoadsideBand(inst, p.Position) && Vector2.Distance(p.Position, pos) < 4.5f)) continue;
                var desc = PickWeightedDescriptor(descriptors, rng, roadside ? false : true);
                bool blocking = desc.BlocksMovement;
                if (blocking ? !CanPlaceBlockingProp(inst, map, pos, desc.PropType) : !CanPlaceDecorProp(inst, map, pos, desc.PropType)) continue;
                AddProp(inst, map, desc, pos, blocking, rng); added++;
            }
        }
        for (int attempt = 0; inst.Props.Count < desired && attempt < 30000; attempt++)
        {
            var pos = candidates[rng.NextInt(0, candidates.Count)];
            var desc = PickWeightedDescriptor(descriptors, rng);
            if (desc.BlocksMovement ? !CanPlaceBlockingProp(inst, map, pos, desc.PropType) : !CanPlaceDecorProp(inst, map, pos, desc.PropType)) continue;
            AddProp(inst, map, desc, pos, desc.BlocksMovement, rng);
        }
    }

    private static bool CanPlaceDecorProp(GeneratedMapInstance inst, MapData map, Vector2 pos, string propType)
    {
        if (!IsPropAllowedTile(inst.GetTileAtWorld(pos), propType) || !HasWallInsetClearance(inst, pos) || IsNearSecretTrove(inst, pos)) return false;
        if (Vector2.Distance(pos, inst.EntryPortalPosition) < DecorPropClearance || Vector2.Distance(pos, inst.ExitPortalPosition) < DecorPropClearance) return false;
        foreach (var cp in map.Checkpoints) if (Vector2.Distance(pos, cp) < 3f) return false;
        if (map.Id == "AR01" && Vector2.Distance(pos, new Vector2(6f, 2f)) < 3f) return false;
        foreach (var o in inst.Interactives) if (Vector2.Distance(pos, o.Position) < 2.6f) return false;
        foreach (var sp in inst.SpawnAnchors) if (Vector2.Distance(pos, sp) < 1.6f) return false;
        foreach (var p in inst.Props) if (Vector2.Distance(p.Position, pos) < PropSpacing) return false;
        foreach (var b in inst.Breakables) if (Vector2.Distance(pos, b.Position) < 1.8f) return false;
        return true;
    }

    private static bool CanPlaceBlockingProp(GeneratedMapInstance inst, MapData map, Vector2 pos, string propType)
    {
        if (!CanPlaceDecorProp(inst, map, pos, propType)) return false;
        for (int dx = -2; dx <= 2; dx++)
            for (int dy = -2; dy <= 2; dy++)
                if (!IsWalkableTile(inst.GetTileAtWorld(pos + new Vector2(dx, dy)), bossDoorLocked: true)) return false;
        if (map.Layout == MapLayoutKey.ArenaSingle)
        {
            if (Vector2.Distance(pos, ResolveArenaCenter(inst)) < ArenaPillarFreeRadius * MathF.Max(1f, inst.LayoutScaleY)) return false;
            if (MathF.Abs(pos.X - 10.5f) < 2f && MathF.Abs(pos.Y) < 5f) return false;
        }
        if (Vector2.Distance(pos, inst.EntryPortalPosition) < BlockingPropClearance) return false;
        if (Vector2.Distance(pos, inst.ExitPortalPosition) < BlockingPropClearance) return false;
        foreach (var p in map.Checkpoints) if (Vector2.Distance(pos, p) < 3.8f) return false;
        foreach (var p in inst.SpawnAnchors) if (Vector2.Distance(pos, p) < 3.5f) return false;
        foreach (var o in inst.Interactives) if (Vector2.Distance(pos, o.Position) < BlockingPropInteractiveClearance) return false;
        foreach (var other in inst.Props.Where(p => p.BlocksMovement)) if (Vector2.Distance(pos, other.Position) < BlockingPropSpacing) return false;
        return true;
    }

    private static bool IsPropAllowedTile(MapTileType tile, string propType)
        => tile == MapTileType.ShallowWater
            ? propType is "PROP_REED_CLUSTER" or "PROP_FLOODED_STATUE" or "PROP_ACID_VENT"
            : tile is MapTileType.Floor or MapTileType.SanctumFloor;

    private static bool IsBreakableAllowedTile(MapTileType tile)
        => tile is MapTileType.Floor or MapTileType.SanctumFloor;

    private static bool HasWallInsetClearance(GeneratedMapInstance inst, Vector2 pos, float inset = 0.85f)
    {
        for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++)
        {
            if (x == 0 && y == 0) continue;
            if (!IsWalkableTile(inst.GetTileAtWorld(pos + new Vector2(x * inset, y * inset)), bossDoorLocked: true)) return false;
        }
        return true;
    }

    private static bool IsNearSecretTrove(GeneratedMapInstance inst, Vector2 pos, float radius = 4f)
        => inst.Interactives.Any(i => i.Kind == MapInteractiveKind.TreasureTrove && Vector2.Distance(pos, i.Position) < radius);

    private static BiomePropDescriptor PickWeightedDescriptor(IReadOnlyList<BiomePropDescriptor> descriptors, SeededRng rng, bool? preferPerimeter = null)
    {
        var pool = preferPerimeter.HasValue ? descriptors.Where(d => d.PreferPerimeter == preferPerimeter.Value).ToArray() : descriptors.ToArray();
        if (pool.Length == 0) pool = descriptors.ToArray();
        float total = pool.Sum(d => MathF.Max(0f, d.Weight));
        float roll = rng.NextRange(0f, total);
        foreach (var d in pool) { roll -= MathF.Max(0f, d.Weight); if (roll <= 0f) return d; }
        return pool[^1];
    }

    private static bool IsPerimeterBand(GeneratedMapInstance inst, Vector2 pos)
        => IsBand(inst, pos, new[] { 1.4f, 2.2f }, MapTileType.Wall, MapTileType.Void, MapTileType.HazardWater);

    private static bool IsRoadsideBand(GeneratedMapInstance inst, Vector2 pos)
        => IsBand(inst, pos, new[] { 1.2f, 1.8f, 2.6f }, MapTileType.Road);

    private static bool IsBand(GeneratedMapInstance inst, Vector2 pos, float[] radii, params MapTileType[] target)
    {
        if (inst.GetTileAtWorld(pos) is not (MapTileType.Floor or MapTileType.SanctumFloor)) return false;
        foreach (float radius in radii) for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.Tau / 8f;
            if (target.Contains(inst.GetTileAtWorld(pos + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius))) return true;
        }
        return false;
    }

    private static IEnumerable<Vector2> CandidatePositions(GeneratedMapInstance inst, SeededRng rng)
    {
        float maxX = 2f + 80f * inst.LayoutScaleX;
        float maxY = 23f * inst.LayoutScaleY;
        for (int i = 0; i < 24000; i++)
            yield return new Vector2(rng.NextRange(2f, maxX), rng.NextRange(-maxY, maxY));
    }

    private static void AddProp(GeneratedMapInstance inst, MapData map, BiomePropDescriptor desc, Vector2 pos, bool blocking, SeededRng rng)
    {
        float scale = rng.NextRange(desc.MinScale, desc.MaxScale);
        inst.Props.Add(new MapPropObject($"{map.Id}_PROP_{inst.Props.Count:D2}", desc.PropType, pos, scale,
            blocking, blocking ? desc.CollisionRadius : 0f, $"v{rng.NextInt(0, 3)}"));
    }

    /// <summary>Repaints a single walkable (non-BossDoor) tile; never carves Void/Wall/Water/SecretWall.</summary>
    private static void PaintTile(GeneratedMapInstance inst, int wx, int wy, MapTileType tile)
    {
        if (IsWalkableTile(GetWorldTile(inst, wx, wy), bossDoorLocked: true) && GetWorldTile(inst, wx, wy) != MapTileType.Bridge)
            SetWorldTile(inst, wx, wy, tile);
    }

    private static void PaintCircle(GeneratedMapInstance inst, Vector2 center, float radius, MapTileType tile)
    {
        int minX = (int)MathF.Floor(center.X - radius);
        int maxX = (int)MathF.Ceiling(center.X + radius);
        int minY = (int)MathF.Floor(center.Y - radius);
        int maxY = (int)MathF.Ceiling(center.Y + radius);
        float rSq = radius * radius;
        for (int x = minX; x <= maxX; x++)
            for (int y = minY; y <= maxY; y++)
                if (Vector2.DistanceSquared(new Vector2(x + 0.5f, y + 0.5f), center) <= rSq)
                    PaintTile(inst, x, y, tile);
    }

    /// <summary>Paints an L-shaped Road (horizontal at <paramref name="y0"/>, then vertical at <paramref name="x1"/>) over walkable tiles only.</summary>
    private static void PaintRoadL(GeneratedMapInstance inst, int x0, int y0, int x1, int y1, int halfWidth)
    {
        int stepX = x1 >= x0 ? 1 : -1;
        for (int x = x0; x != x1 + stepX; x += stepX)
            for (int d = -halfWidth; d <= halfWidth; d++) PaintTile(inst, x, y0 + d, MapTileType.Road);
        int stepY = y1 >= y0 ? 1 : -1;
        for (int y = y0; y != y1 + stepY; y += stepY)
            for (int d = -halfWidth; d <= halfWidth; d++) PaintTile(inst, x1 + d, y, MapTileType.Road);
    }

    private static void ApplyPerimeterWalls(GeneratedMapInstance inst)
    {
        for (int gx = 0; gx < inst.Width; gx++)
        {
            for (int gy = 0; gy < inst.Height; gy++)
            {
                if (inst.Tiles[gx, gy] != MapTileType.Void) continue;
                bool touchesWalkable = false;
                for (int dx = -1; dx <= 1 && !touchesWalkable; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        var nb = inst.GetTileGrid(gx + dx, gy + dy);
                        if (IsWalkableTile(nb) || nb == MapTileType.SecretWall)
                        {
                            touchesWalkable = true;
                            break;
                        }
                    }
                }
                if (touchesWalkable)
                {
                    inst.Tiles[gx, gy] = MapTileType.Wall;
                }
            }
        }
    }

    private static MapTileType GetWorldTile(GeneratedMapInstance inst, int wx, int wy)
        => inst.GetTileGrid(wx - inst.OriginX, wy - inst.OriginY);

    private static void SetWorldTile(GeneratedMapInstance inst, int wx, int wy, MapTileType tile)
    {
        int gx = wx - inst.OriginX;
        int gy = wy - inst.OriginY;
        inst.SetTileGrid(gx, gy, tile);
    }

    private static void CarveRectWorld(GeneratedMapInstance inst, int minX, int minY, int maxX, int maxY, MapTileType tile)
    {
        for (int x = Math.Min(minX, maxX); x <= Math.Max(minX, maxX); x++)
        {
            for (int y = Math.Min(minY, maxY); y <= Math.Max(minY, maxY); y++)
            {
                SetWorldTile(inst, x, y, tile);
            }
        }
    }

    private static void CarveCircle(GeneratedMapInstance inst, Vector2 center, float radius, MapTileType tile)
    {
        int minX = (int)MathF.Floor(center.X - radius);
        int maxX = (int)MathF.Ceiling(center.X + radius);
        int minY = (int)MathF.Floor(center.Y - radius);
        int maxY = (int)MathF.Ceiling(center.Y + radius);
        float rSq = radius * radius;
        for (int x = minX; x <= maxX; x++)
        {
            for (int y = minY; y <= maxY; y++)
            {
                if (Vector2.DistanceSquared(new Vector2(x + 0.5f, y + 0.5f), center) <= rSq)
                {
                    SetWorldTile(inst, x, y, tile);
                }
            }
        }
    }

    private static void CarveCorridorL(GeneratedMapInstance inst, int x0, int y0, int x1, int y1, int halfWidth)
    {
        int stepX = x1 >= x0 ? 1 : -1;
        for (int x = x0; x != x1 + stepX; x += stepX)
        {
            CarveRectWorld(inst, x - halfWidth, y0 - halfWidth, x + halfWidth, y0 + halfWidth, MapTileType.Floor);
        }
        int stepY = y1 >= y0 ? 1 : -1;
        for (int y = y0; y != y1 + stepY; y += stepY)
        {
            CarveRectWorld(inst, x1 - halfWidth, y - halfWidth, x1 + halfWidth, y + halfWidth, MapTileType.Floor);
        }
    }

    /// <summary>
    /// Populates deterministic 2-tier visual elevation (<c>0</c>=low, <c>1</c>=high terrace, <c>2</c>=ramp)
    /// for terraced layouts (CanyonSplit, SpiralDescent, CourtyardGrid). Movement remains strictly 2D.
    /// </summary>
    private static void PopulateElevationTerraces(GeneratedMapInstance inst, MapData map)
    {
        if (map.Layout is not (MapLayoutKey.CanyonSplit or MapLayoutKey.SpiralDescent or MapLayoutKey.CourtyardGrid))
            return;

        var elev = new byte[inst.Width, inst.Height];
        int midY = inst.Height / 2;
        int midX = inst.Width / 2;

        for (int gx = 0; gx < inst.Width; gx++)
        {
            for (int gy = 0; gy < inst.Height; gy++)
            {
                if (!IsWalkableTile(inst.Tiles[gx, gy])) continue;
                int wx = inst.OriginX + gx;
                int wy = inst.OriginY + gy;
                if (map.Layout == MapLayoutKey.CanyonSplit)
                {
                    if (wy < -5) elev[gx, gy] = 1;
                    else if (wy >= -5 && wy <= -3 && inst.Tiles[gx, gy] is MapTileType.Bridge or MapTileType.Road) elev[gx, gy] = 2;
                }
                else if (map.Layout == MapLayoutKey.SpiralDescent)
                {
                    float dist = MathF.Sqrt((gx - midX) * (gx - midX) + (gy - midY) * (gy - midY));
                    if (dist >= 16f) elev[gx, gy] = 1;
                    else if (dist >= 14f && dist < 16f) elev[gx, gy] = 2;
                }
                else if (map.Layout == MapLayoutKey.CourtyardGrid)
                {
                    bool highBand = Math.Abs(wx - (midX + inst.OriginX)) >= 14 || Math.Abs(wy) >= 10;
                    if (highBand)
                    {
                        elev[gx, gy] = inst.Tiles[gx, gy] == MapTileType.Road ? (byte)2 : (byte)1;
                    }
                }
            }
        }

        // Convert high tiles bordering low walkable tiles (without ramp) cleanly when roads intersect
        for (int gx = 1; gx < inst.Width - 1; gx++)
        {
            for (int gy = 1; gy < inst.Height - 1; gy++)
            {
                if (elev[gx, gy] == 1 && inst.Tiles[gx, gy] == MapTileType.Road)
                {
                    if (elev[gx - 1, gy] == 0 || elev[gx + 1, gy] == 0 || elev[gx, gy - 1] == 0 || elev[gx, gy + 1] == 0)
                        elev[gx, gy] = 2;
                }
            }
        }

        inst.Elevation = elev;
    }
}
