using System.Numerics;
using Rpg.Application.Runtime;
using Rpg.Application.Session;
using Rpg.Core.AI;
using Xunit;

namespace Rpg.Tests;

public sealed class PauseGameplayTests
{
    [Fact]
    public void SetPaused_FreezesSimulationAndPreventsMonsterDamage()
    {
        var session = new GameSessionController(seed: 12345UL);
        session.EnterArea("AR01", tier: 1);
        session.ClearRespawnGrace();
        session.ActiveMonsters.Clear();

        var tmpl = session.Catalog.Monsters["MON001"];
        var mob = MonsterEntity.CreateScaled(tmpl, 1, session.Player.Position + new Vector2(1.0f, 0f), 101);
        mob.State = MonsterAiState.Chase;
        session.ActiveMonsters.Add(mob);

        session.MoveTargetWorld = session.Player.Position + new Vector2(5f, 0f);
        float startHp = session.Player.Health;
        var startMobPos = mob.Combatant.Position;
        double startClock = session.Clock.ElapsedSeconds;

        session.SetPaused(true);
        Assert.True(session.IsPaused);
        Assert.Null(session.MoveTargetWorld);

        session.StepSimulationTicks(180);

        Assert.Equal(startClock, session.Clock.ElapsedSeconds);
        Assert.Equal(startHp, session.Player.Health);
        Assert.Equal(startMobPos, mob.Combatant.Position);

        session.SetPaused(false);
        Assert.False(session.IsPaused);

        session.StepSimulationTicks(60);
        Assert.True(session.Clock.ElapsedSeconds > startClock);
    }

    [Fact]
    public void SetPaused_StillAllowsCharacterProgressionAllocation()
    {
        var session = new GameSessionController(seed: 54321UL);
        session.Progression.GrantExperience(1000, session.Player, session.Events);
        int strBefore = session.Player.Derived.Strength;
        double clockBefore = session.Clock.ElapsedSeconds;

        session.SetPaused(true);
        bool ok = session.AllocateAttribute("str", 1);

        Assert.True(ok);
        Assert.Equal(strBefore + 1, session.Player.Derived.Strength);
        Assert.Equal(clockBefore, session.Clock.ElapsedSeconds);
    }

    [Fact]
    public async Task SharedFieldZoneActor_SoloPauseFreezesTicksAndResumesWhenSecondOccupantJoins()
    {
        var zone = new SharedFieldZoneActor("owner:1", null, Guid.NewGuid(), "ch-01", "AR01", 1, 777UL);
        await using var _ = zone;

        var c1 = Guid.NewGuid();
        var c2 = Guid.NewGuid();

        zone.JoinOccupant(c1, Vector2.Zero);
        Assert.True(zone.CanPauseSolo(c1));
        Assert.True(zone.SetCharacterPaused(c1, true));
        Assert.True(zone.IsSoloPaused);

        zone.JoinOccupant(c2, new Vector2(2f, 0f));
        Assert.False(zone.IsSoloPaused);
        Assert.False(zone.CanPauseSolo(c2));
        Assert.False(zone.SetCharacterPaused(c2, true));

        zone.LeaveOccupant(c2);
        Assert.True(zone.CanPauseSolo(c1));
        Assert.True(zone.IsSoloPaused);

        zone.LeaveOccupant(c1);
        Assert.False(zone.IsSoloPaused);
        Assert.True(zone.IsDormant);
    }
}
