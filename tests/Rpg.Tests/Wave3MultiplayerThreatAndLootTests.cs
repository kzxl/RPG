using System.Numerics;
using Rpg.Application.Party;
using Rpg.Application.Runtime;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Stats;
using Xunit;

namespace Rpg.Tests;

public sealed class Wave3MultiplayerThreatAndLootTests
{
    [Fact]
    public void EnemyAiSystem_ThreatTable_SelectsHighestThreatAndPrunesDeadTargets()
    {
        var tank = new Combatant("Tank", CombatantKind.Player, 20) { Position = new Vector2(8f, 0f) };
        var ranger = new Combatant("Ranger", CombatantKind.Player, 20) { Position = new Vector2(2f, 0f) };
        var mob = new MonsterEntity
        {
            Template = new MonsterData { Id = "MON001", Name = "Skitter", Kind = CombatantKind.NormalMonster },
            Combatant = new Combatant("Mob", CombatantKind.NormalMonster, 20) { Position = new Vector2(0f, 0f) }
        };

        // Tie on 0 threat => picks closer ranger
        Assert.Same(ranger, EnemyAiSystem.SelectThreatTarget(mob, [tank, ranger], tank));

        // Tank builds higher threat => switches aggro even though farther
        EnemyAiSystem.RecordThreat(mob, tank.Id, 250f);
        EnemyAiSystem.RecordThreat(mob, ranger.Id, 50f);
        Assert.Same(tank, EnemyAiSystem.SelectThreatTarget(mob, [tank, ranger], ranger));

        // Tank dies => pruned from threat table, aggro snaps to ranger
        tank.ApplyDamage(tank.MaxHealth + tank.MaxEnergyShield + 1000f);
        Assert.Same(ranger, EnemyAiSystem.SelectThreatTarget(mob, [tank, ranger], ranger));
        Assert.False(mob.ThreatTable.ContainsKey(tank.Id));
    }

    [Fact]
    public void PartyDirectory_SetLootMode_EnforcesLeaderOnly()
    {
        var dir = new PartyDirectory();
        var leaderId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var leader = new PartyMemberDto(leaderId, Guid.NewGuid(), "Leader", "Arcanist", 20, "AR04", 100, 100, true, true);
        var member = new PartyMemberDto(memberId, Guid.NewGuid(), "Member", "Assassin", 20, "AR04", 100, 100, true, false);

        var created = dir.CreateParty(leader, "ch-01");
        Assert.True(created.Success);
        var partyId = created.Value!.PartyId;
        Assert.Equal(PartyLootMode.FreeForAll, created.Value.LootMode);

        var invite = dir.InvitePlayer(leader, memberId, "ch-01");
        Assert.True(invite.Success);
        Assert.True(dir.AcceptInvite(invite.Value!.InviteId, member).Success);

        var nonLeaderAttempt = dir.SetLootMode(partyId, memberId, PartyLootMode.Instanced);
        Assert.False(nonLeaderAttempt.Success);
        Assert.Equal(403, nonLeaderAttempt.StatusCode);

        var leaderAttempt = dir.SetLootMode(partyId, leaderId, PartyLootMode.RoundRobin);
        Assert.True(leaderAttempt.Success);
        Assert.Equal(PartyLootMode.RoundRobin, leaderAttempt.Value!.LootMode);
    }

    [Fact]
    public void SharedFieldZone_CanClaimLoot_RespectsAllThreeModes()
    {
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();

        Assert.True(SharedFieldZoneActor.CanClaimLoot(other, owner, PartyLootMode.FreeForAll));
        Assert.True(SharedFieldZoneActor.CanClaimLoot(owner, owner, PartyLootMode.RoundRobin));
        Assert.False(SharedFieldZoneActor.CanClaimLoot(other, owner, PartyLootMode.RoundRobin));
        Assert.True(SharedFieldZoneActor.CanClaimLoot(owner, owner, PartyLootMode.Instanced));
        Assert.False(SharedFieldZoneActor.CanClaimLoot(other, owner, PartyLootMode.Instanced));
        Assert.True(SharedFieldZoneActor.CanClaimLoot(other, null, PartyLootMode.Instanced));
    }
}
