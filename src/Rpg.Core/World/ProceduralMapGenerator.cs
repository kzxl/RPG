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
    AmbushBeacon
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
        foreach (var prop in Props)
        {
            if (!prop.BlocksMovement || prop.CollisionRadius <= 0f) continue;
            float r = PlayerCollisionRadiusMeters + prop.CollisionRadius;
            if (Vector2.DistanceSquared(center, prop.Position) < r * r) return true;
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

    /// <summary>Resolves movement with smooth axis sliding along walls and locked doors.</summary>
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

        var slideX = new Vector2(to.X, from.Y);
        if (IsFootprintWalkable(slideX, bossDoorLocked)) return slideX;

        var slideY = new Vector2(from.X, to.Y);
        if (IsFootprintWalkable(slideY, bossDoorLocked)) return slideY;

        return from;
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
           + (Scenes.Count * 48) + (Breakables.Count * 32);
}

/// <summary>
/// Deterministic procedural map generator with exploration hooks (Devotion Shrines, Treasure Troves, Secret Walls).
/// </summary>
public static class ProceduralMapGenerator
{
    public const int GridOriginX = -12;
    public const int GridOriginY = -26;
    public const int GridWidth = 100; // X in [-12 .. +87]
    public const int GridHeight = 52; // Y in [-26 .. +25]

    /// <summary>Hard cap on props per map so <see cref="GeneratedMapInstance.EstimateMemoryBytes"/> stays below the budget.</summary>
    public const int MaxPropsPerMap = 32;
    public const int MinPropsPerMap = 14;
    public const int MemoryBudgetBytes = 16384;
    public const int MaxScenesPerMap = 5;
    public const int MaxBreakablesPerMap = 12;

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
        var tiles = new MapTileType[GridWidth, GridHeight];
        var explored = new bool[GridWidth, GridHeight];

        Vector2 entry = map.Checkpoints.Count > 0 ? map.Checkpoints[0] : Vector2.Zero;
        Vector2 exit = map.SpawnPoints.Count > 0
            ? map.SpawnPoints[^1] + new Vector2(5f, 0f)
            : new Vector2(52f, 0f);

        var instance = new GeneratedMapInstance
        {
            AreaId = map.Id,
            Seed = areaSeed,
            Layout = map.Layout,
            OriginX = GridOriginX,
            OriginY = GridOriginY,
            Width = GridWidth,
            Height = GridHeight,
            Tiles = tiles,
            Explored = explored,
            EntryPortalPosition = entry,
            ExitPortalPosition = exit,
            BiomeProfile = MapBiomePropCatalog.ResolveBiomeProfile(map.Id, map.Tileset)
        };

        switch (map.Layout)
        {
            case MapLayoutKey.Hub:
                GenerateHub(instance, rng);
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

        if (map.Layout != MapLayoutKey.Hub)
        {
            PopulateSceneSetPieces(instance, map, rng);
            PopulateBiomeProps(instance, map, rng);
            PopulateScatteredBreakables(instance, map, rng);
        }

        ApplyPerimeterWalls(instance);
        instance.RevealAround(entry, 12f);
        return instance;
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

    private static void GenerateHub(GeneratedMapInstance inst, SeededRng rng)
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
    }

    private static void GenerateLinearPath(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        int corridorHalfW = map.SizePreset switch
        {
            MapSizePreset.Small => 5,
            MapSizePreset.Medium => 6,
            _ => 7
        };
        int endX = map.SizePreset switch
        {
            MapSizePreset.Small => 56,
            MapSizePreset.Medium => 68,
            _ => 76
        };
        float waveAmp = rng.NextRange(5.5f, 11.0f);
        float waveFreq = rng.NextRange(0.07f, 0.13f);
        float phase = rng.NextRange(0f, MathF.Tau);
        // Clamp the centerline so the carved band (centerline +- corridorHalfW) stays within Y in [-16..+16]
        int bandLimit = 16 - corridorHalfW;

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
        int clearingCount = rng.NextInt(4, 7);
        int firstX = 14;
        int lastX = endX - 4;
        var clearings = new List<(int X, int Y, int W, int H)>(clearingCount);
        for (int i = 0; i < clearingCount; i++)
        {
            int cx = firstX + (int)MathF.Round(i * (lastX - firstX) / (float)(clearingCount - 1));
            int roomW = rng.NextInt(6, 9);
            int roomH = rng.NextInt(6, 9);
            int cy = Math.Clamp(CenterY(cx), -16 + roomH, 16 - roomH);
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
                int yOuter = Math.Clamp(cy + side * (roomH + 4), -16, 16);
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
                CarveWaterChannel(inst, midX, CenterY(midX));
                break;
            }

            int side = i % 2 == 0 ? -1 : 1;
            int py = CenterY(midX) + side * corridorHalfW;
            int pOuter = Math.Clamp(py + side * 4, -16, 16);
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
    private static void CarveWaterChannel(GeneratedMapInstance inst, int x, int bridgeY)
    {
        for (int wx = x; wx <= x + 1; wx++)
        {
            for (int wy = -16; wy <= 16; wy++)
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
        // 5-7 wide rooms spanning X = 0..72 within Y in [-16..+16]
        int count = rng.NextInt(5, 8);
        var nodes = new List<(int X, int Y, int W, int H, string Tag)>(count);
        for (int i = 0; i < count; i++)
        {
            int x = (int)MathF.Round(i * 72f / (count - 1));
            int w = i == 0 ? 7 : rng.NextInt(7, 11);
            int h = i == 0 ? 6 : rng.NextInt(6, 10);
            int y = i == 0 ? 0 : rng.NextInt(-(16 - h), 16 - h + 1);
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
            int yMin = side > 0 ? 15 : -18;
            int yMax = side > 0 ? 18 : -15;
            int wingY = side > 0 ? 16 : -16;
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
        const int hubX = 34;
        int hubY = rng.NextInt(-2, 3);

        CarveRectWorld(inst, -4, -5, 4, 5, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, Vector2.Zero, new Vector2(4, 5), "Entry"));
        CarveCorridorL(inst, 0, 0, hubX, hubY, 3);

        // Central plaza
        CarveRectWorld(inst, hubX - 9, hubY - 8, hubX + 9, hubY + 8, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(hubX, hubY), new Vector2(9, 8), "CrossroadsHub"));
        inst.SpawnAnchors.Add(new Vector2(hubX - 4, hubY));
        inst.SpawnAnchors.Add(new Vector2(hubX + 4, hubY));

        // Four wide spokes: north/south wings at Y=+-15 and east spokes at X=56
        int northX = hubX + rng.NextInt(-2, 3);
        int southX = hubX + rng.NextInt(-2, 3);
        int eastNorthY = -9 + rng.NextInt(-1, 2);
        int eastSouthY = 9 + rng.NextInt(-1, 2);
        (int X, int Y, int W, int H, string Tag)[] spokes =
        [
            (northX, -15, 6, 3, "SideWing"),
            (southX, 15, 6, 3, "SideWing"),
            (56, eastNorthY, 6, 5, "Combat"),
            (56, eastSouthY, 6, 5, "Combat")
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
        CarveCorridorL(inst, northX, -15, 56, eastNorthY, 2);
        CarveCorridorL(inst, southX, 15, 56, eastSouthY, 2);
        inst.SpawnAnchors.Add(new Vector2(46, -15));
        inst.SpawnAnchors.Add(new Vector2(46, 15));

        // Exit sanctum at X=74 fed by both east spokes
        int sanctumY = hubY;
        CarveCorridorL(inst, 56, eastNorthY, 74, sanctumY, 3);
        CarveCorridorL(inst, 56, eastSouthY, 74, sanctumY, 3);
        CarveRectWorld(inst, 74 - 7, sanctumY - 6, 74 + 7, sanctumY + 6, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(74, sanctumY), new Vector2(7, 6),
            string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss"));
        inst.SpawnAnchors.Add(new Vector2(72, sanctumY));

        // Progression roads: entry -> plaza -> both east spokes -> exit sanctum
        PaintRoadL(inst, 0, 0, hubX, hubY, 1);
        PaintRoadL(inst, hubX, hubY, 56, eastNorthY, 1);
        PaintRoadL(inst, hubX, hubY, 56, eastSouthY, 1);
        PaintRoadL(inst, 56, eastNorthY, 74, sanctumY, 1);
        PaintRoadL(inst, 56, eastSouthY, 74, sanctumY, 1);

        inst.ExitPortalPosition = new Vector2(77, sanctumY);
    }

    private static void GenerateArenaSingle(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // Preamble & outside checkpoint (`23` §3.4: clear look before boss door lock): X in [-4..9], Y in [-7..7]
        CarveRectWorld(inst, -4, -7, 9, 7, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, new Vector2(2.5f, 0f), new Vector2(7f, 7f), "Preamble"));

        // Boss Gate threshold with BossDoor tiles at X=10..11, Y=-4..4
        CarveRectWorld(inst, BossDoorMinX, BossDoorMinY, BossDoorMaxX, BossDoorMaxY, MapTileType.BossDoor);

        // Grand open Boss Sanctum X in [12..72], Y in [-18..+18], center kept pillar-free (`R-3`)
        CarveRectWorld(inst, 12, -18, 72, 18, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(1, ArenaCenter, new Vector2(30f, 18f), "Boss"));

        foreach (var sp in map.SpawnPoints)
        {
            CarveCircle(inst, sp, 3.0f, MapTileType.Floor);
        }

        // Decorative north/south alcoves (Y = +-18..22)
        int northX = 26 + rng.NextInt(0, 7);
        int southX = 46 + rng.NextInt(0, 7);
        CarveRectWorld(inst, northX, -22, northX + 10, -18, MapTileType.Floor);
        CarveRectWorld(inst, southX, 18, southX + 10, 22, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(northX + 5, -20), new Vector2(5, 2), "Alcove"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(southX + 5, 20), new Vector2(5, 2), "Alcove"));

        // Vanguard & flank spawn anchors inside the sanctum (X >= 15)
        inst.SpawnAnchors.Add(new Vector2(20, 0));
        inst.SpawnAnchors.Add(new Vector2(28, -10));
        inst.SpawnAnchors.Add(new Vector2(28, 10));
        inst.SpawnAnchors.Add(new Vector2(42, -13));
        inst.SpawnAnchors.Add(new Vector2(42, 13));
        inst.SpawnAnchors.Add(new Vector2(56, -10));
        inst.SpawnAnchors.Add(new Vector2(56, 10));
        inst.SpawnAnchors.Add(new Vector2(northX + 5, -20));
        inst.SpawnAnchors.Add(new Vector2(southX + 5, 20));

        // Processional road from the preamble through the gate to the sanctum (BossDoor tiles are never repainted)
        PaintRoadL(inst, -3, 0, 68, 0, 1);

        inst.ExitPortalPosition = new Vector2(68f, 0f);
    }

    private static void GenerateCourtyardGrid(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // Entry plaza
        CarveRectWorld(inst, -4, -6, 5, 6, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, Vector2.Zero, new Vector2(4.5f, 6f), "Entry"));

        // Central east-west avenue and two north-south avenues (X=26, X=46)
        CarveRectWorld(inst, 0, -1, 72, 1, MapTileType.Road);
        foreach (int ax in new[] { 26, 46 })
        {
            CarveRectWorld(inst, ax - 2, -16, ax + 2, 16, MapTileType.Floor);
            CarveRectWorld(inst, ax - 1, -16, ax + 1, 16, MapTileType.Road);
        }

        // 2x3 walled courtyards with gates onto the avenues
        int[] colX = [16, 36, 56];
        int[] rowY = [-8, 8];
        int courtIndex = 0;
        foreach (int cy in rowY)
        {
            foreach (int cx in colX)
            {
                int yMin = cy < 0 ? -14 : 3;
                int yMax = cy < 0 ? -3 : 14;
                CarveRectWorld(inst, cx - 6, yMin, cx + 6, yMax, MapTileType.Floor);
                int gateY = cy < 0 ? -2 : 2;
                CarveRectWorld(inst, cx - 1, gateY, cx + 1, gateY, MapTileType.Floor);
                if (cx > 20) CarveRectWorld(inst, cx - 7, cy - 1, cx - 7, cy + 1, MapTileType.Floor);
                if (cx < 52) CarveRectWorld(inst, cx + 7, cy - 1, cx + 7, cy + 1, MapTileType.Floor);

                // Columned niche on the outer wall
                int nicheY0 = cy < 0 ? -16 : 15;
                int nicheY1 = cy < 0 ? -15 : 16;
                int nicheOffset = rng.NextInt(-2, 3);
                CarveRectWorld(inst, cx + nicheOffset - 2, nicheY0, cx + nicheOffset + 2, nicheY1, MapTileType.Floor);

                string tag = courtIndex % 3 == 1 ? "Breather" : "Combat";
                inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(cx, cy), new Vector2(6, (yMax - yMin) / 2f), tag));
                inst.SpawnAnchors.Add(new Vector2(cx, cy));
                inst.SpawnAnchors.Add(new Vector2(cx + 3, cy + (cy < 0 ? -3 : 3)));
                courtIndex++;
            }
        }

        // Central sanctum plaza on the avenue crossing
        CarveRectWorld(inst, 32, -3, 40, 3, MapTileType.SanctumFloor);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(36, 0), new Vector2(4, 3), "CrossroadsHub"));

        // Exit hall at the east end
        CarveRectWorld(inst, 64, -6, 74, 6, MapTileType.Floor);
        CarveRectWorld(inst, 64, -1, 74, 1, MapTileType.Road);
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(69, 0), new Vector2(5, 6),
            string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss"));
        inst.SpawnAnchors.Add(new Vector2(66, 0));
        inst.ExitPortalPosition = new Vector2(71f, 0f);
    }

    private static void GenerateCanyonSplit(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        // Entry canyon X=0..12 and fork chamber joining both routes
        CarveRectWorld(inst, -4, -5, 12, 5, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, Vector2.Zero, new Vector2(4.5f, 5f), "Entry"));
        CarveRectWorld(inst, 8, -16, 15, 16, MapTileType.Floor);

        // Upper (Y=-12) and lower (Y=+12) parallel routes
        int upperJitter = rng.NextInt(-1, 2);
        int lowerJitter = rng.NextInt(-1, 2);
        CarveRectWorld(inst, 12, -16 + upperJitter, 66, -8, MapTileType.Floor);
        CarveRectWorld(inst, 12, 8, 66, 16 + lowerJitter, MapTileType.Floor);

        // Central HazardWater gorge with two Bridge spans
        CarveRectWorld(inst, 16, -4, 58, 4, MapTileType.HazardWater);
        foreach (int bx in new[] { 28, 46 })
        {
            CarveRectWorld(inst, bx - 1, -7, bx + 1, -5, MapTileType.Floor);
            CarveRectWorld(inst, bx - 1, 5, bx + 1, 7, MapTileType.Floor);
            CarveRectWorld(inst, bx - 1, -4, bx + 1, 4, MapTileType.Bridge);
        }

        // Eastern pass where both routes converge
        CarveRectWorld(inst, 64, -16, 74, 16, MapTileType.Floor);

        // Roads along both routes, the entry canyon, and the pass
        CarveRectWorld(inst, 0, -1, 11, 1, MapTileType.Road);
        CarveRectWorld(inst, 10, -13, 12, 13, MapTileType.Road);
        CarveRectWorld(inst, 10, -13, 68, -11, MapTileType.Road);
        CarveRectWorld(inst, 10, 11, 68, 13, MapTileType.Road);
        CarveRectWorld(inst, 66, -13, 68, 13, MapTileType.Road);
        CarveRectWorld(inst, 66, -1, 74, 1, MapTileType.Road);

        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(22, -12), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(22, 12), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(37, -12), new Vector2(6, 4), "Breather"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(37, 12), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(54, -12), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(54, 12), new Vector2(6, 4), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(70, 0), new Vector2(4, 8),
            string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss"));

        foreach (int sx in new[] { 20, 36, 54 })
        {
            inst.SpawnAnchors.Add(new Vector2(sx, -12));
            inst.SpawnAnchors.Add(new Vector2(sx, 12));
        }
        inst.SpawnAnchors.Add(new Vector2(28.5f, 0f));
        inst.SpawnAnchors.Add(new Vector2(46.5f, 0f));
        inst.SpawnAnchors.Add(new Vector2(68, 8));
        inst.ExitPortalPosition = new Vector2(71f, 0f);
    }

    private static void GenerateSpiralDescent(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        const int coreX = 40;

        CarveRectWorld(inst, -4, -5, 5, 5, MapTileType.Floor);
        inst.Rooms.Add(new MapRoomNode(0, Vector2.Zero, new Vector2(4.5f, 5f), "Entry"));
        CarveRectWorld(inst, 5, -2, 8, 2, MapTileType.Road);

        // Outer perimeter loop (4 tiles wide): X=8..72, Y=-18..18
        CarveRectWorld(inst, 8, -18, 72, -15, MapTileType.Floor);
        CarveRectWorld(inst, 8, 15, 72, 18, MapTileType.Floor);
        CarveRectWorld(inst, 8, -18, 11, 18, MapTileType.Floor);
        CarveRectWorld(inst, 69, -18, 72, 18, MapTileType.Floor);

        // Middle loop (3 tiles wide): X=18..62, Y=-11..11
        CarveRectWorld(inst, 18, -11, 62, -9, MapTileType.Floor);
        CarveRectWorld(inst, 18, 9, 62, 11, MapTileType.Floor);
        CarveRectWorld(inst, 18, -11, 20, 11, MapTileType.Floor);
        CarveRectWorld(inst, 60, -11, 62, 11, MapTileType.Floor);

        // Wide step-in corridors: outer east -> middle east, middle west -> core
        int stepY = rng.NextInt(4, 8);
        CarveRectWorld(inst, 62, stepY - 1, 69, stepY + 1, MapTileType.Road);
        CarveRectWorld(inst, 20, -2, 33, 2, MapTileType.Floor);
        CarveRectWorld(inst, 20, -1, 33, 1, MapTileType.Road);

        // Central sanctum core
        CarveRectWorld(inst, coreX - 7, -5, coreX + 7, 5, MapTileType.SanctumFloor);

        // Radial shortcuts (narrow): outer north -> middle north, middle south -> core
        CarveRectWorld(inst, coreX - 1, -14, coreX + 1, -12, MapTileType.Floor);
        CarveRectWorld(inst, coreX - 1, 6, coreX + 1, 8, MapTileType.Floor);

        // Roads around the outer loop's inner lane
        CarveRectWorld(inst, 9, -17, 71, -16, MapTileType.Road);
        CarveRectWorld(inst, 9, 16, 71, 17, MapTileType.Road);
        CarveRectWorld(inst, 9, -17, 10, 17, MapTileType.Road);
        CarveRectWorld(inst, 70, -17, 71, 17, MapTileType.Road);

        // Shallow pools in loop corners and core corners
        foreach (var pool in new[] { new Vector2(10f, -16.5f), new Vector2(70f, 16.5f), new Vector2(19.5f, 10f), new Vector2(61.5f, -10f) })
        {
            PaintCircle(inst, pool, 1.8f, MapTileType.ShallowWater);
        }

        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(40, -16.5f), new Vector2(30, 2), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(70.5f, 0), new Vector2(2, 15), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(40, 16.5f), new Vector2(30, 2), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(40, -10), new Vector2(20, 1), "Combat"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(40, 10), new Vector2(20, 1), "Breather"));
        inst.Rooms.Add(new MapRoomNode(inst.Rooms.Count, new Vector2(coreX, 0), new Vector2(7, 5),
            string.IsNullOrEmpty(map.BossId) ? "Exit" : "Boss"));

        foreach (var a in new[]
                 {
                     new Vector2(24, -16.5f), new Vector2(56, -16.5f), new Vector2(70.5f, -8), new Vector2(70.5f, 8),
                     new Vector2(56, 16.5f), new Vector2(24, 16.5f), new Vector2(30, -10), new Vector2(50, 10),
                     new Vector2(61, 0), new Vector2(36, 0)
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

        int target = Math.Min(MaxScenesPerMap, rng.NextInt(3, 5));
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
        foreach (var scene in inst.Scenes)
        {
            int propCount = rng.NextInt(2, 4);
            float angle0 = rng.NextRange(0f, MathF.Tau);
            for (int k = 0; k < propCount && inst.Props.Count < MaxPropsPerMap; k++)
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
            for (int k = 0; k < breakCount && inst.Breakables.Count < MaxBreakablesPerMap; k++)
            {
                float a = b0 + k * MathF.Tau / breakCount;
                bool added = false;
                foreach (float radius in new[] { 2.5f, 2.2f, 2.9f })
                foreach (float nudge in new[] { 0f, 0.25f, -0.25f })
                    if (!added && TryAddBreakable(inst, map, scene.Center + new Vector2(MathF.Cos(a + nudge), MathF.Sin(a + nudge)) * radius)) added = true;
            }
        }
    }

    /// <summary>Fills breakables up to 8-12 per map on walkable tiles away from portals and interactives.</summary>
    private static void PopulateScatteredBreakables(GeneratedMapInstance inst, MapData map, SeededRng rng)
    {
        int desired = Math.Min(MaxBreakablesPerMap, rng.NextInt(8, MaxBreakablesPerMap + 1));
        var anchors = CandidatePositions(inst, rng).Where(p => IsPerimeterBand(inst, p) || IsRoadsideBand(inst, p)).ToList();
        foreach (var anchor in anchors)
        {
            if (inst.Breakables.Count >= desired) break;
            int cluster = rng.NextInt(2, 4);
            float start = rng.NextRange(0f, MathF.Tau);
            for (int i = 0; i < cluster && inst.Breakables.Count < desired; i++)
                TryAddBreakable(inst, map, anchor + new Vector2(MathF.Cos(start + i * 0.8f), MathF.Sin(start + i * 0.8f)) * rng.NextRange(1.6f, 2.4f));
        }
        for (int attempt = 0; inst.Breakables.Count < desired && attempt < 12000; attempt++)
        {
            var pos = new Vector2(rng.NextRange(2f, 80f), rng.NextRange(-22f, 22f));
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

    // Safe world-tile envelope for exploration pockets (keeps a perimeter wall ring inside the 100x52 grid).
    private const int PocketMinWorldX = -10;
    private const int PocketMaxWorldX = 85;
    private const int PocketMinWorldY = -24;
    private const int PocketMaxWorldY = 23;

    /// <summary>ArenaSingle Boss Sanctum (X 12..72, Y -18..18) grown by one tile: exploration pockets never touch it.</summary>
    private static readonly PocketRect ArenaSanctumExclusion = new(11, -19, 73, 19);

    /// <summary>CanyonSplit HazardWater gorge (X 16..58, Y -4..4) plus a safety margin: pockets never cut into it.</summary>
    private static readonly PocketRect CanyonGorgeExclusion = new(14, -5, 60, 5);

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
        bool TouchesSanctum(MapRoomNode r)
            => map.Layout == MapLayoutKey.ArenaSingle && RoomTileRect(r).Expand(1).Intersects(ArenaSanctumExclusion);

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
        foreach (var r in new[] { plan.Pocket, plan.OuterCorridor })
        {
            if (r.MinX < PocketMinWorldX || r.MaxX > PocketMaxWorldX || r.MinY < PocketMinWorldY || r.MaxY > PocketMaxWorldY) return false;
            if (map.Layout == MapLayoutKey.ArenaSingle && r.Intersects(ArenaSanctumExclusion)) return false;
            if (map.Layout == MapLayoutKey.CanyonSplit && r.Intersects(CanyonGorgeExclusion)) return false;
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
        int desired = Math.Min(32, Math.Max(inst.Props.Count, rng.NextInt(MinPropsPerMap + 4, MaxPropsPerMap + 1)));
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
            if (Vector2.Distance(pos, ArenaCenter) < ArenaPillarFreeRadius) return false;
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
        for (int i = 0; i < 24000; i++)
            yield return new Vector2(rng.NextRange(2f, 82f), rng.NextRange(-23f, 23f));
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
}
