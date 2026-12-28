using System.Numerics;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Core.AI;
using Rpg.Core.Items;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class SceneAndBreakableTests
{
    [Fact]
    public void BreakableById_RequiresPlayerRange_AndBreaksOnlyTheRequestedObject()
    {
        var session = new GameSessionController(seed: 1037UL);
        session.EnterArea("AR02", tier: 1);
        var br = session.WorldMap.CurrentMapInstance!.Breakables.First();
        session.Player.Position = br.Position + new Vector2(20, 0);
        Assert.False(session.TryInteractById(br.Id, out _));
        Assert.False(br.IsBroken);
        session.Player.Position = br.Position + new Vector2(2, 0);
        Assert.True(session.TryInteractById(br.Id, out _));
        Assert.True(br.IsBroken);
    }

    [Theory]
    [InlineData("AR10", "frost")]
    [InlineData("AR12", "fen")]
    [InlineData("AR13", "chasm")]
    [InlineData("AR05", "glass_march")]
    [InlineData("AR14", "glass_march")]
    [InlineData("AR08", "spear_pass")]
    [InlineData("AR11", "spear_pass")]
    public void BuildMapTerrain_ExportsScenesAndBiome(string areaId, string biome)
    {
        var session = new GameSessionController(seed: 937UL);
        session.EnterArea(areaId, tier: 1);
        var snapshot = GameSnapshotMapper.BuildMapTerrain(session);
        Assert.Equal(biome, snapshot.BiomeProfile);
        Assert.NotNull(snapshot.Scenes);
        Assert.NotEmpty(snapshot.Scenes!);
        Assert.All(snapshot.Scenes!, s => Assert.Equal(biome, s.BiomeProfile));
    }

    [Fact]
    public void BuildWorldTick_ExportsBreakablesAndClickingShattersNearbyOne()
    {
        var session = new GameSessionController(seed: 1037UL);
        session.EnterArea("AR02", tier: 1);
        var br = session.WorldMap.CurrentMapInstance!.Breakables.First();
        var tick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), false);
        Assert.Contains(tick.Breakables!, b => b.Id == br.Id && !b.IsBroken);
        long dust = session.FlameDustBalance;
        Assert.True(session.TryInteractWorldObjectAt(br.Position, out _, radiusMeters: 1.5f));
        Assert.True(br.IsBroken);
        Assert.InRange(session.FlameDustBalance - dust, 4, 12);
    }

    [Fact]
    public void ImpactShattersBreakableAndAwardsDust()
    {
        var session = new GameSessionController(seed: 2037UL);
        session.EnterArea("AR02", tier: 1);
        session.UseCastWindup = false;
        var br = session.WorldMap.CurrentMapInstance!.Breakables.First();
        session.Player.Position = br.Position - new Vector2(1.5f, 0f);
        long dust = session.FlameDustBalance;
        var slot = session.SkillBar.Keys.First();
        var res = session.CastSlotSkillAtTarget(slot, br.Position, standStill: true);
        Assert.True(res.Success);
        Assert.True(br.IsBroken);
        Assert.True(session.FlameDustBalance - dust >= 4);
    }

    [Fact]
    public void AmbushBeacon_SpawnsRarePack_BlocksUntilCleared_AndAwardsOnce()
    {
        var session = new GameSessionController(seed: 3037UL);
        MapInteractiveObject? beacon = null;
        for (int i = 2; i <= 14 && beacon == null; i++)
        {
            if (i == 4) continue;
            session.EnterArea($"AR{i:00}", tier: 1);
            beacon = session.WorldMap.CurrentMapInstance?.Interactives.FirstOrDefault(o => o.Kind == MapInteractiveKind.AmbushBeacon);
        }

        Assert.NotNull(beacon);
        int countBefore = session.ActiveMonsters.Count;
        Assert.True(session.TryInteractWorldObjectAt(beacon!.Position, out _, radiusMeters: 1.5f));
        Assert.True(beacon.GuardingWaveSpawned);
        Assert.False(beacon.IsActivated);

        var spawned = session.ActiveMonsters.Skip(countBefore).ToList();
        Assert.NotEmpty(spawned);
        var rareLeader = spawned.FirstOrDefault(m => m.Rarity == MonsterRarity.Rare);
        Assert.NotNull(rareLeader);
        Assert.Contains(rareLeader!.Combatant.Id, session.ActiveRarePacks.Keys);

        // Blocked while any guardian spawned by this beacon remains alive.
        Assert.False(session.TryInteractWorldObjectAt(beacon.Position, out _, radiusMeters: 1.5f));
        Assert.False(beacon.IsActivated);

        // Place an unrelated alive monster near the beacon and kill ONLY the beacon's spawned guardians.
        var stray = session.ActiveMonsters.Take(countBefore).FirstOrDefault(m => m.Combatant.IsAlive);
        if (stray != null) stray.Combatant.Position = beacon.Position + new Vector2(2f, 0f);
        foreach (var monster in spawned)
        {
            monster.Combatant.ApplyDamage(monster.Combatant.MaxHealth + 10000f);
        }

        long dustBefore = session.FlameDustBalance;
        int lootBefore = session.GroundLoot.Count;
        Assert.True(session.TryInteractWorldObjectAt(beacon.Position, out _, radiusMeters: 1.5f));
        Assert.True(beacon.IsActivated);
        Assert.InRange(session.FlameDustBalance - dustBefore, 45, 75);
        Assert.True(session.GroundLoot.Count > lootBefore);
        Assert.Equal(ItemRarity.Rare, session.GroundLoot.Last().Item.Rarity);

        // No double-claim on already activated beacon.
        Assert.False(session.TryInteractWorldObjectAt(beacon.Position, out _, radiusMeters: 1.5f));
    }
}


