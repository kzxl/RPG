using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Items;
using Rpg.Core.Progression;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class DualPillarWorldEconomyTests
{
    [Fact]
    public void WorldPillarClassifier_SeparatesTownsOutskirtsAndFrontlineCleanly()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog();
        Assert.Equal(WorldPillar.WorldEconomy, WorldPillarClassifier.Classify(catalog.Maps["AR04"]).PrimaryPillar);
        Assert.True(WorldPillarClassifier.Classify(catalog.Maps["AR15"]).HasTownTrade);
        Assert.False(WorldPillarClassifier.Classify(catalog.Maps["AR16"]).SupportsInstanceRenew);

        var outskirt = WorldPillarClassifier.Classify(catalog.Maps["AR05"]);
        Assert.Equal(WorldPillar.WorldEconomy, outskirt.PrimaryPillar);
        Assert.True(outskirt.SupportsInstanceRenew);
        Assert.True(outskirt.HasRareResourceGuardian);

        var endgame = WorldPillarClassifier.Classify(catalog.Maps["AR09"]);
        Assert.Equal(WorldPillar.Frontline, endgame.PrimaryPillar);
        Assert.True(endgame.SupportsInstanceRenew);
        Assert.True(endgame.HasRareResourceGuardian);
    }

    [Fact]
    public void ProceduralMapGenerator_PlacesResourceNodesAndRareGuardianVeinDeterministically()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog();
        var map = catalog.Maps["AR05"];
        var a = ProceduralMapGenerator.Generate(map, 123456UL);
        var b = ProceduralMapGenerator.Generate(map, 123456UL);

        var nodesA = a.Interactives.Where(i => i.Kind is MapInteractiveKind.ResourceNode or MapInteractiveKind.RareResourceVein).ToList();
        var nodesB = b.Interactives.Where(i => i.Kind is MapInteractiveKind.ResourceNode or MapInteractiveKind.RareResourceVein).ToList();

        Assert.Contains(nodesA, n => n.Kind == MapInteractiveKind.ResourceNode);
        Assert.Single(nodesA, n => n.Kind == MapInteractiveKind.RareResourceVein);
        Assert.Equal(nodesA.Select(n => (n.Id, n.Position)), nodesB.Select(n => (n.Id, n.Position)));
    }

    [Fact]
    public void RareResourceVein_AwakensGuardianBoss_BlocksHarvestUntilSlain_ThenAwardsHeartstone()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog();
        var session = new GameSessionController(seed: 4242UL, initializeStarterLoadout: true, catalog);
        session.EnterArea("AR05", tier: 1, forcePrivateInstance: false);

        var vein = session.WorldMap.CurrentMapInstance!.Interactives.First(i => i.Kind == MapInteractiveKind.RareResourceVein);
        int monstersBefore = session.ActiveMonsters.Count;
        session.Player.Position = vein.Position;

        // First interact awakens guardian boss
        Assert.True(session.TryInteractById(vein.Id, out _));
        Assert.True(vein.GuardingWaveSpawned);
        Assert.True(session.IsRareVeinGuardianActive(vein.Id));
        Assert.Equal(monstersBefore + 1, session.ActiveMonsters.Count);

        // Second interact while guardian alive is rejected
        Assert.False(session.TryInteractById(vein.Id, out _));
        Assert.False(vein.IsActivated);

        // Slay guardian boss
        var guardian = session.ActiveMonsters.Last();
        guardian.Combatant.ApplyDamage(guardian.Combatant.Derived.MaxHealth * 10f);
        session.StepSimulationTicks(1);
        Assert.False(session.IsRareVeinGuardianActive(vein.Id));

        // Harvest vein consumes 25 Vigor and grants rare Heartstone Core + raw materials
        int vigorBefore = session.Vigor;
        Assert.True(session.TryInteractById(vein.Id, out _));
        Assert.True(vein.IsActivated);
        Assert.Equal(vigorBefore - VigorConstants.RareVeinGatherCost, session.Vigor);
        Assert.True(session.ComponentStash.GetValueOrDefault(WorldMaterialIds.RareHeartstone) >= 1);
    }

    [Fact]
    public void SmeltingAlchemyElixirs_And_TownTradeAntiArbitrage_WorkEndToEnd()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog();
        var session = new GameSessionController(seed: 777UL, initializeStarterLoadout: true, catalog);
        session.EnterArea("AR04", tier: 1, forcePrivateInstance: false);
        session.CreditFlameDust(500);
        session.CreditComponent(WorldMaterialIds.AshOre, 2);
        session.CreditComponent(WorldMaterialIds.EmberHerb, 2);

        // Smelt Ash Iron Ingot & brew Ember Fury Elixir
        Assert.True(session.TryCraftWorldRecipe("RCP_SMELT_ASH_INGOT").Success);
        Assert.Equal(1, session.ComponentStash.GetValueOrDefault(WorldMaterialIds.AshIngot));

        session.CreditComponent(WorldMaterialIds.AshOre, 1);
        Assert.True(session.TryCraftWorldRecipe("RCP_BREW_EMBER_FURY").Success);
        Assert.Equal(1, session.ComponentStash.GetValueOrDefault(WorldMaterialIds.ElixirEmberFury));

        // Activating elixir buffs active modifiers & persists in SaveModel
        float critBefore = session.Player.Derived.CritChance;
        Assert.True(session.TryUseElixir(WorldMaterialIds.ElixirEmberFury).Success);
        Assert.True(session.Player.Derived.CritChance > critBefore);
        var saved = session.CaptureSaveModel();
        Assert.True(saved.ActiveElixirs.TryGetValue(WorldMaterialIds.ElixirEmberFury, out float rem) && rem > 0f);

        // Town trade anti-same-town arbitrage check across all 3 trade towns
        long bucket = TownTradeEngine.CurrentCycleBucket(DateTimeOffset.UtcNow);
        foreach (string town in new[] { "AR04", "AR15", "AR16" })
        {
            var quotes = TownTradeEngine.GetQuotesForTown(town, bucket);
            Assert.NotEmpty(quotes);
            Assert.All(quotes, q => Assert.True(q.BuyPriceDust > q.SellPriceDust));
        }

        // Cross-town trade allowed in AR04, blocked for AR15 while standing in AR04
        Assert.True(session.TryTownTrade("AR04", WorldMaterialIds.EmberHerb, 1, isBuy: true, bucket).Success);
        Assert.False(session.TryTownTrade("AR15", WorldMaterialIds.AshOre, 1, isBuy: true, bucket).Success);
    }

    [Fact]
    public void BestiaryFamilyMastery_AggregatesKillsAndGrantsDamageModifier()
    {
        var tracker = new BestiaryMasteryTracker();
        for (int i = 0; i < 25; i++) tracker.RecordKill("MON001");
        var summary = tracker.GetFamilyMasterySummary();
        var undead = summary.First(f => f.Family == MonsterFamily.Undead);
        Assert.Equal(25, undead.TotalKills);
        Assert.Equal(1, undead.Tier);
        Assert.Single(tracker.GetFamilyModifiersAgainst("MON004"));
    }
}
