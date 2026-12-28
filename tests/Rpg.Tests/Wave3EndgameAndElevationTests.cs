using System.Numerics;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class Wave3EndgameAndElevationTests
{
    [Fact]
    public void EndgameTier_DefaultsTo4_AndAdvancesUpTo20OnEndgameMaps()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var world = new WorldMapManager();
        Assert.Equal(4, world.HighestTierUnlocked);
        Assert.Equal(20, WorldMapManager.MaxEndgameTier);

        var player = new Combatant("Tester", CombatantKind.Player, 50);
        var events = new EventBus(new GameClock());
        var spawner = new SpawnSystem();
        var rng = new SeededRng(42UL);

        var map = catalog.Maps["AR09"] with { Kind = MapKind.EndgameMap, MaxMapModifiers = 5 };
        for (int tier = 4; tier < WorldMapManager.MaxEndgameTier; tier++)
        {
            world.EnterArea(map, player, catalog.LootTables, catalog.Monsters, catalog.MapModifierPool, catalog.MonsterModPool, spawner, rng, events, endgameTier: tier);
            world.OnBossKilled(map.BossId ?? "B04", player);
            Assert.Equal(tier + 1, world.HighestTierUnlocked);
        }

        // Clamped at MaxEndgameTier = 20
        world.EnterArea(map, player, catalog.LootTables, catalog.Monsters, catalog.MapModifierPool, catalog.MonsterModPool, spawner, rng, events, endgameTier: 20);
        world.OnBossKilled(map.BossId ?? "B04", player);
        Assert.Equal(20, world.HighestTierUnlocked);
    }

    [Fact]
    public void EndgameMapMods_ExposeReflectDoTAndTriggerDepth_AndScaleLootMultiplier()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var world = new WorldMapManager();
        world.UnlockEndgameTiers(10);
        var player = new Combatant("Tester", CombatantKind.Player, 50);
        var map = catalog.Maps["AR09"] with { Kind = MapKind.EndgameMap, MaxMapModifiers = 5 };
        var reflectMod = new MapModifierData
        {
            Id = "MPD_REFLECT_DOT",
            NameKey = "loc.mpd.reflect",
            Scope = MapModifierScope.Monster,
            Modifier = new Modifier { Id = "M_REF", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Added, AppliesTo = "ReflectDoT", Value = 0.10f },
            Weight = 100
        };
        var triggerMod = new MapModifierData
        {
            Id = "MPD_TRIGGER_DEPTH",
            NameKey = "loc.mpd.trig",
            Scope = MapModifierScope.Monster,
            Modifier = new Modifier { Id = "M_TRG", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Added, AppliesTo = "TriggerDepth", Value = 1f },
            Weight = 100
        };

        world.EnterArea(map, player, catalog.LootTables, catalog.Monsters, [reflectMod, triggerMod], catalog.MonsterModPool,
            new SpawnSystem(), new SeededRng(9UL), new EventBus(new GameClock()), endgameTier: 6,
            explicitModifiers: [reflectMod, triggerMod]);

        Assert.True(world.HasReflectDoTModifier);
        Assert.Equal(1, world.ExtraTriggerDepthBonus);
        // Tier 6 => 1 + 0.10 * 5 = 1.5x loot multiplier
        Assert.Equal(1.5f, world.RareAndUniqueWeightMultiplier, 2);
    }

    [Fact]
    public void AtlasPassiveTree_EnforcesPrereqs_AggregatesBonuses_AndGuardsRefund()
    {
        var tree = new AtlasPassiveTree();
        Assert.False(tree.Allocate("ATL_CART_2", out _));
        Assert.True(tree.Allocate("ATL_CART_1", out _));
        Assert.True(tree.Allocate("ATL_CART_2", out _));
        Assert.True(tree.Allocate("ATL_CART_3", out _));
        Assert.False(tree.Refund("ATL_CART_1", out _));

        Assert.True(tree.Allocate("ATL_SPR_1", out _));
        Assert.True(tree.Allocate("ATL_SPR_2", out _));
        Assert.True(tree.Allocate("ATL_REL_1", out _));

        var bonuses = tree.ComputeBonuses();
        Assert.Equal(0.45f, bonuses.MapModQuantityBonus, 2);
        Assert.Equal(1, bonuses.ExtraMapModifierCap);
        Assert.Equal(1.35f, bonuses.SpireDustBonusMultiplier, 2);
        Assert.Equal(1, bonuses.SpireComponentBonus);
        Assert.Equal(1.15f, bonuses.BossRelicDropBonusMultiplier, 2);

        Assert.True(tree.Refund("ATL_CART_3", out _));
        Assert.Equal(0, tree.ComputeBonuses().ExtraMapModifierCap);
    }

    [Fact]
    public void FlameCrystalEconomy_SovereignCoreAndRelicImplicitSinks_UseExactIntegerMath()
    {
        long dust = 1500L;
        Assert.Equal(500L, FlameCrystalEconomy.ComputeRelicImplicitUpgradeCostDust(0));
        Assert.True(FlameCrystalEconomy.TryUpgradeRelicImplicit(ref dust, 0, out int newRank, out long paid));
        Assert.Equal(1, newRank);
        Assert.Equal(500L, paid);
        Assert.Equal(1000L, dust);

        // Next rank costs 1000 => succeeds
        Assert.True(FlameCrystalEconomy.TryUpgradeRelicImplicit(ref dust, newRank, out newRank, out paid));
        Assert.Equal(2, newRank);
        Assert.Equal(1000L, paid);
        Assert.Equal(0L, dust);

        // Insufficient dust leaves rank/balance untouched
        Assert.False(FlameCrystalEconomy.TryUpgradeRelicImplicit(ref dust, newRank, out int unchangedRank, out long unpaid));
        Assert.Equal(2, unchangedRank);
        Assert.Equal(0L, unpaid);

        long cores = 2L;
        Assert.Equal(1L, FlameCrystalEconomy.ComputeAtlasNodeUnlockCostCores(0));
        Assert.Equal(2L, FlameCrystalEconomy.ComputeAtlasNodeUnlockCostCores(3));
        Assert.True(FlameCrystalEconomy.TryUnlockAtlasNodeWithCores(ref cores, 3, out long coresPaid));
        Assert.Equal(2L, coresPaid);
        Assert.Equal(0L, cores);
        Assert.False(FlameCrystalEconomy.TryUnlockAtlasNodeWithCores(ref cores, 4, out _));
    }

    [Theory]
    [InlineData(MapLayoutKey.CanyonSplit)]
    [InlineData(MapLayoutKey.SpiralDescent)]
    [InlineData(MapLayoutKey.CourtyardGrid)]
    public void ProceduralMapGenerator_PopulatesTwoTierElevationAndBase64(MapLayoutKey layout)
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var map = catalog.Maps["AR08"] with { Layout = layout };
        var inst = ProceduralMapGenerator.Generate(map, 12345UL);

        Assert.NotNull(inst.Elevation);
        bool hasLow = false, hasHigh = false;
        for (int gx = 0; gx < inst.Width; gx++)
        {
            for (int gy = 0; gy < inst.Height; gy++)
            {
                byte v = inst.Elevation![gx, gy];
                if (v == 0 && ProceduralMapGenerator.IsWalkableTile(inst.Tiles[gx, gy])) hasLow = true;
                if (v == 1) hasHigh = true;
            }
        }
        Assert.True(hasLow, $"{layout} should have low walkable tiles.");
        Assert.True(hasHigh, $"{layout} should have high terrace tiles.");

        string? b64 = inst.GetElevationBase64();
        Assert.False(string.IsNullOrEmpty(b64));
        byte[] decoded = Convert.FromBase64String(b64!);
        Assert.Equal(inst.Width * inst.Height, decoded.Length);
    }

    [Fact]
    public void MapLayoutSnapshot_IncludesElevationBase64_AndSpireRotatesLayoutAndBiome()
    {
        var session = new GameSessionController(seed: 9191UL);
        session.EnterArea("AR05", 1); // CanyonSplit
        var terrain = GameSnapshotMapper.BuildMapTerrain(session);
        Assert.False(string.IsNullOrEmpty(terrain.ElevationBase64));

        var layouts = new HashSet<MapLayoutKey>();
        var biomes = new HashSet<string>(StringComparer.Ordinal);
        for (int floor = 1; floor <= 6; floor++)
        {
            var cfg = EndlessSpireEngine.GenerateFloor(0xCAFEBABEUL, floor);
            Assert.NotNull(cfg.LayoutOverride);
            Assert.False(string.IsNullOrEmpty(cfg.BiomeOverride));
            layouts.Add(cfg.LayoutOverride!.Value);
            biomes.Add(cfg.BiomeOverride!);
        }
        Assert.True(layouts.Count >= 3);
        Assert.True(biomes.Count >= 3);
    }
}
