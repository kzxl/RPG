using System.Numerics;
using Rpg.Core.Common;
using Rpg.Core.World;

namespace Rpg.Content;

internal static partial class SliceCatalogItemsAndWorld
{
    public static void PopulateCoreMaps(ContentRegistry reg)
    {
        AddCoreMap(reg, "AR04", "Hearthfall Sanctuary", MapKind.Campaign, 1, "hub", MapLayoutKey.Hub,
            MapSizePreset.Small, 0, "LTT_AR01", "LOT_AR01", false, 0, false, null, 1,
            [new MapExitDef("AR05"), new MapExitDef("AR02"), new MapExitDef("AR08"), new MapExitDef("AR01"), new MapExitDef("AR09"), new MapExitDef("AR15"), new MapExitDef("AR16")],
            [], [new Vector2(0, 0)], "vig.ar04", "motif.lamps");

        AddCoreMap(reg, "AR15", "Ironwatch Camp", MapKind.Campaign, 10, "keep", MapLayoutKey.Hub,
            MapSizePreset.Small, 0, "LTT_AR02", "LOT_AR02", false, 0, false, null, 1,
            [new MapExitDef("AR02"), new MapExitDef("AR07"), new MapExitDef("AR08"), new MapExitDef("AR04")],
            [], [new Vector2(0, 0)], "vig.ar15", "motif.gates");

        AddCoreMap(reg, "AR16", "Frosthollow Haven", MapKind.Campaign, 22, "hub", MapLayoutKey.Hub,
            MapSizePreset.Small, 0, "LTT_AR03", "LOT_AR03", false, 0, false, null, 1,
            [new MapExitDef("AR08"), new MapExitDef("AR03"), new MapExitDef("AR09"), new MapExitDef("AR10"), new MapExitDef("AR04")],
            [], [new Vector2(0, 0)], "vig.ar16", "motif.lamps");

        AddCoreMap(reg, "AR05", "The Glass March", MapKind.Campaign, 4, "fields", MapLayoutKey.CanyonSplit,
            MapSizePreset.Medium, 52, "LTT_AR05", "LOT_AR01", false, 0, false, "SB01", 1,
            [new MapExitDef("AR06")],
            [new Vector2(14, 0), new Vector2(26, 6), new Vector2(38, -6), new Vector2(50, 5), new Vector2(60, 0)],
            [new Vector2(0, 0), new Vector2(24, 0)], "vig.ar05", "motif.ash");

        AddCoreMap(reg, "AR06", "Cinderwatch Bastion", MapKind.Campaign, 6, "caldera", MapLayoutKey.ArenaSingle,
            MapSizePreset.Medium, 58, "LTT_AR06", "LOT_AR02", false, 0, false, "B02", 1,
            [new MapExitDef("AR04", ExitGateType.BossAlive)],
            [new Vector2(16, 0), new Vector2(30, 8), new Vector2(44, -8), new Vector2(58, 0)],
            [new Vector2(0, 0), new Vector2(32, 0)], "vig.ar06", "motif.ash");

        AddCoreMap(reg, "AR07", "Drowned Ossuary", MapKind.Dungeon, 12, "crypt", MapLayoutKey.Rooms,
            MapSizePreset.Medium, 72, "LTT_AR07", "LOT_AR02", true, 5, false, "B03", 1,
            [new MapExitDef("AR08", ExitGateType.BossAlive)],
            [new Vector2(14, 3), new Vector2(28, -8), new Vector2(42, 8), new Vector2(54, -5), new Vector2(64, 0)],
            [new Vector2(0, 0), new Vector2(34, 0)], "vig.ar07", "motif.rosters");

        AddCoreMap(reg, "AR08", "Pass of Spears", MapKind.Campaign, 16, "keep", MapLayoutKey.CourtyardGrid,
            MapSizePreset.Medium, 76, "LTT_AR08", "LOT_AR03", true, 5, false, null, 1,
            [new MapExitDef("AR03")],
            [new Vector2(14, 0), new Vector2(28, 8), new Vector2(42, -8), new Vector2(54, 6), new Vector2(64, 0)],
            [new Vector2(0, 0), new Vector2(34, 0)], "vig.ar08", "motif.gates");

        AddCoreMap(reg, "AR09", "Ashglass Caldera", MapKind.EndgameMap, 25, "caldera", MapLayoutKey.ArenaSingle,
            MapSizePreset.Large, 92, "LTT_AR09", "LOT_AR03", true, 5, true, "B04", 25,
            [new MapExitDef("AR04", ExitGateType.BossAlive)],
            [new Vector2(16, 0), new Vector2(28, 10), new Vector2(42, -10), new Vector2(54, 8), new Vector2(64, 0)],
            [new Vector2(0, 0), new Vector2(32, 0)], "vig.ar09", "motif.ash");

        AddCoreMap(reg, "AR10", "Stillmere", MapKind.EndgameMap, 28, "crypt", MapLayoutKey.Rooms,
            MapSizePreset.Large, 94, "LTT_AR10", "LOT_AR03", true, 5, true, "B05", 28,
            [new MapExitDef("AR04", ExitGateType.BossAlive)],
            [new Vector2(16, 0), new Vector2(28, -10), new Vector2(42, 10), new Vector2(54, -8), new Vector2(64, 0)],
            [new Vector2(0, 0), new Vector2(32, 0)], "vig.ar10", "motif.rosters");

        AddCoreMap(reg, "AR11", "Roarcliff", MapKind.EndgameMap, 30, "keep", MapLayoutKey.CourtyardGrid,
            MapSizePreset.Large, 96, "LTT_AR11", "LOT_AR03", true, 5, true, "B05", 30,
            [new MapExitDef("AR04", ExitGateType.BossAlive)],
            [new Vector2(16, 0), new Vector2(28, 10), new Vector2(42, -10), new Vector2(54, 8), new Vector2(64, 0)],
            [new Vector2(0, 0), new Vector2(32, 0)], "vig.ar11", "motif.gates");

        AddCoreMap(reg, "AR12", "Weeping Fen", MapKind.EndgameMap, 32, "crypt", MapLayoutKey.Rooms,
            MapSizePreset.Large, 98, "LTT_AR12", "LOT_AR03", true, 5, true, "B05", 32,
            [new MapExitDef("AR04", ExitGateType.BossAlive)],
            [new Vector2(16, 0), new Vector2(28, 10), new Vector2(42, -10), new Vector2(54, 8), new Vector2(66, 0)],
            [new Vector2(0, 0), new Vector2(34, 0)], "vig.ar12", "motif.rosters");

        AddCoreMap(reg, "AR13", "Deepmouth", MapKind.EndgameMap, 35, "crypt", MapLayoutKey.SpiralDescent,
            MapSizePreset.Large, 100, "LTT_AR13", "LOT_AR03", true, 5, true, "B05", 35,
            [new MapExitDef("AR04", ExitGateType.BossAlive)],
            [new Vector2(16, 0), new Vector2(30, -10), new Vector2(42, 10), new Vector2(56, -8), new Vector2(66, 0)],
            [new Vector2(0, 0), new Vector2(34, 0)], "vig.ar13", "motif.rosters");

        AddCoreMap(reg, "AR14", "The Sundered Mile", MapKind.EndgameMap, 38, "fields", MapLayoutKey.CanyonSplit,
            MapSizePreset.Large, 104, "LTT_AR14", "LOT_AR03", true, 5, true, "B06", 38,
            [new MapExitDef("AR04", ExitGateType.BossAlive)],
            [new Vector2(16, 0), new Vector2(28, 12), new Vector2(42, -12), new Vector2(56, 8), new Vector2(66, 0)],
            [new Vector2(0, 0), new Vector2(34, 0)], "vig.ar14", "motif.ash");
    }

    private static void AddCoreMap(
        ContentRegistry reg,
        string id,
        string enName,
        MapKind kind,
        int recLevel,
        string tileset,
        MapLayoutKey layout,
        MapSizePreset sizePreset,
        int spawnBudget,
        string spawnTableId,
        string lootTableId,
        bool mapModsAllowed,
        int maxMapMods,
        bool modsApplyToBoss,
        string? bossId,
        int endgameBase,
        IReadOnlyList<MapExitDef> exits,
        IReadOnlyList<Vector2> spawnPoints,
        IReadOnlyList<Vector2> checkpoints,
        string vignetteKey,
        string motifKey)
    {
        string key = $"loc.map.{id.ToLowerInvariant()}.name";
        Loc.Register(key, enName);
        reg.Maps[id] = new MapData
        {
            Id = id,
            Name = key,
            Kind = kind,
            RecommendedLevel = recLevel,
            Tileset = tileset,
            Layout = layout,
            SizePreset = sizePreset,
            SpawnBudget = spawnBudget,
            SpawnTableId = spawnTableId,
            LootTableId = lootTableId,
            MapModifiersAllowed = mapModsAllowed,
            MaxMapModifiers = maxMapMods,
            MapModifiersApplyToBoss = modsApplyToBoss,
            BossId = bossId,
            EndgameTierBase = endgameBase,
            Exits = exits,
            SpawnPoints = spawnPoints,
            Checkpoints = checkpoints,
            VignetteKey = vignetteKey,
            MotifKey = motifKey
        };
    }
}
