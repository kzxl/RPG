using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Save;
using Xunit;

namespace Rpg.Tests;

public sealed class LoginAndRespawnTests
{
    [Fact]
    public void LastTownAreaId_TracksLatestVisitedTown_AndRoundTripsSave()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var session = new GameSessionController(seed: 4242, initializeStarterLoadout: false, catalog: catalog);
        session.StartNewCampaignCharacter("TownTracker", "VANGUARD", trueLevel1Starter: false);

        Assert.Null(session.LastTownAreaId);
        Assert.Equal("AR16", session.ResolveLastVisitedTownAreaId());

        session.EnterArea("AR04", tier: 1);
        Assert.Equal("AR04", session.LastTownAreaId);
        Assert.Equal("AR04", session.ResolveLastVisitedTownAreaId());

        session.EnterArea("AR15", tier: 1);
        Assert.Equal("AR15", session.LastTownAreaId);

        // Entering a field area must preserve the last visited town.
        session.EnterArea("AR02", tier: 1);
        Assert.Equal("AR15", session.LastTownAreaId);
        Assert.Equal("AR15", session.ResolveLastVisitedTownAreaId());

        var save = session.CaptureSaveModel();
        Assert.Equal("AR15", save.LastTownAreaId);
        Assert.Equal("AR02", save.CurrentAreaId);

        var reloaded = new GameSessionController(seed: 4242, initializeStarterLoadout: false, catalog: catalog);
        reloaded.LoadFromSaveModel(save, "VANGUARD");
        Assert.Equal("AR15", reloaded.LastTownAreaId);
        Assert.Equal("AR15", reloaded.ResolveLastVisitedTownAreaId());
    }

    [Fact]
    public void PrepareForWorldLogin_RevivesDeadPlayer_AndRoutesToLastTownAtFullResources()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var session = new GameSessionController(seed: 777, initializeStarterLoadout: false, catalog: catalog);
        session.StartNewCampaignCharacter("RelogHero", "ASSASSIN", trueLevel1Starter: false);
        session.EnterArea("AR15", tier: 1);
        session.EnterArea("AR02", tier: 1);

        session.Player.ApplyDamage(session.Player.MaxHealth + 999f);
        Assert.False(session.Player.IsAlive);

        var prep = session.PrepareForWorldLogin();
        Assert.True(prep.WasRevived);
        Assert.True(prep.MovedToTown);
        Assert.Equal("AR15", prep.TargetAreaId);
        Assert.True(session.Player.IsAlive);
        Assert.Equal(session.Player.MaxHealth, session.Player.Health);
        Assert.Equal(session.Player.MaxMana, session.Player.Mana);
        Assert.Equal(session.Player.MaxEnergyShield, session.Player.EnergyShield);
    }

    [Fact]
    public void PrepareForWorldLogin_TrueStarterWithoutTown_StaysInIntroAtFullResources()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var session = new GameSessionController(seed: 99, initializeStarterLoadout: false, catalog: catalog);
        session.StartNewCampaignCharacter("FreshHero", "ASHWALKER_MALE", trueLevel1Starter: true);

        Assert.Equal("AR01", session.WorldMap.CurrentArea?.Id);
        Assert.Null(session.ResolveLastVisitedTownAreaId());

        session.Player.ApplyDamage(session.Player.MaxHealth + 500f);
        Assert.False(session.Player.IsAlive);

        var prep = session.PrepareForWorldLogin();
        Assert.True(prep.WasRevived);
        Assert.False(prep.MovedToTown);
        Assert.Equal("AR01", prep.TargetAreaId);
        Assert.True(session.Player.IsAlive);
        Assert.Equal(session.Player.MaxHealth, session.Player.Health);
        Assert.Equal(session.Player.MaxMana, session.Player.Mana);
    }

    [Fact]
    public void RespawnInTown_RevivesInLastTown_AndRejectsBeforeAnyTownUnlocked()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var starter = new GameSessionController(seed: 101, initializeStarterLoadout: false, catalog: catalog);
        starter.StartNewCampaignCharacter("NoTownHero", "ARCANIST", trueLevel1Starter: true);
        starter.Player.ApplyDamage(starter.Player.MaxHealth + 500f);

        var rejected = starter.RespawnInTown();
        Assert.False(rejected.Success);
        Assert.False(starter.Player.IsAlive);

        var hero = new GameSessionController(seed: 202, initializeStarterLoadout: false, catalog: catalog);
        hero.StartNewCampaignCharacter("TownHero", "VANGUARD", trueLevel1Starter: false);
        hero.EnterArea("AR04", tier: 1);
        hero.EnterArea("AR01", tier: 1);
        hero.Player.ApplyDamage(hero.Player.MaxHealth + 500f);
        Assert.False(hero.Player.IsAlive);

        var revived = hero.RespawnInTown();
        Assert.True(revived.Success);
        Assert.Equal("AR04", revived.AreaId);
        Assert.Equal("AR04", hero.WorldMap.CurrentArea?.Id);
        Assert.True(hero.Player.IsAlive);
        Assert.Equal(hero.Player.MaxHealth, hero.Player.Health);
        Assert.Equal(hero.Player.MaxMana, hero.Player.Mana);
    }

    [Fact]
    public void LegacySaveModel_WithoutLastTownAreaId_FallsBackSafely()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var model = new SaveModel
        {
            CharacterName = "LegacyHero",
            Level = 12,
            CurrentAreaId = "AR02",
            LastTownAreaId = null,
            UnlockedWaypointIds = ["AR01", "AR04", "AR15", "AR02"]
        };

        var session = new GameSessionController(seed: 55, initializeStarterLoadout: false, catalog: catalog);
        session.LoadFromSaveModel(model, "ASSASSIN");

        Assert.Equal("AR15", session.ResolveLastVisitedTownAreaId());
        var prep = session.PrepareForWorldLogin();
        Assert.Equal("AR15", prep.TargetAreaId);
        Assert.True(prep.MovedToTown);
        Assert.True(session.Player.IsAlive);
    }
}
