using System.Numerics;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Core.Items;
using Rpg.Core.Skills;
using Xunit;

namespace Rpg.Tests;

public sealed class BasicAttackTests
{
    [Fact]
    public void Unarmed_SwingsInMeleeAtBaseCadence()
    {
        var skill = BasicAttack.For(null);
        Assert.Equal(BasicAttack.MeleeId, skill.Id);
        Assert.Contains("Melee", skill.Tags);
        Assert.Equal(2.2f, skill.CastRangeMeters);
        Assert.Equal(0f, skill.ResourceCost);
        Assert.InRange(skill.Cooldown, 0.83f, 0.84f);
    }

    [Theory]
    [InlineData("BASE001", BasicAttack.BoltId)]
    [InlineData("BASE002", BasicAttack.MeleeId)]
    [InlineData("BASE003", BasicAttack.MeleeId)]
    [InlineData("BASE004", BasicAttack.MeleeId)]
    [InlineData("BASE005", BasicAttack.ArrowId)]
    public void WeaponClass_DrivesAttackKindRangeAndCadence(string baseItemId, string expectedId)
    {
        var session = new GameSessionController(seed: 4101UL);
        var baseItem = session.Catalog.BaseItems[baseItemId];
        var skill = BasicAttack.For(new ItemInstance { BaseItem = baseItem });

        Assert.Equal(expectedId, skill.Id);
        Assert.Equal(baseItem.RangeMeters, skill.CastRangeMeters);
        Assert.Equal(MathF.Round(1f / baseItem.AttackSpeed, 3), skill.Cooldown);
        Assert.Contains("Attack", skill.Tags);
    }

    [Fact]
    public void BasicAttack_IsNotACatalogSkill()
    {
        var session = new GameSessionController(seed: 4102UL);
        Assert.DoesNotContain(session.Catalog.Skills.Keys, BasicAttack.IsBasicAttack);
        Assert.DoesNotContain(BasicAttack.SlotIndex, session.SkillBar.Keys);
    }

    [Fact]
    public void SlotZero_HitsTargetWithoutManaThenWaitsForCadence()
    {
        var session = new GameSessionController(seed: 4103UL);
        session.UseCastWindup = false;
        var target = session.ActiveMonsters.First(m => m.Combatant.IsAlive);
        session.Player.Position = target.Combatant.Position + new Vector2(-1f, 0f);
        float hp = target.Combatant.Health;
        float mana = session.Player.Mana;

        var first = session.CastSlotSkillOnTarget(BasicAttack.SlotIndex, target.Combatant.Id);
        Assert.True(first.Success);
        Assert.Contains(target.Combatant.Id, first.AffectedTargetIds);
        Assert.True(target.Combatant.Health < hp || !target.Combatant.IsAlive);
        Assert.Equal(mana, session.Player.Mana);
        Assert.Contains(session.VisualPings, p => BasicAttack.IsBasicAttack(p.SkillId));

        var second = session.CastSlotSkillOnTarget(BasicAttack.SlotIndex, target.Combatant.Id);
        Assert.False(second.Success);

        var tick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), false);
        Assert.True(tick.Player.SkillCooldowns.ContainsKey(BasicAttack.SlotIndex));
        Assert.Equal(SkillExecutor.ResolveCastRangeMeters(session.BasicAttackSkill), tick.Player.BasicAttackRangeMeters);
    }

    [Fact]
    public void SlotZero_OutOfRange_DoesNothing()
    {
        var session = new GameSessionController(seed: 4104UL);
        var target = session.ActiveMonsters.First(m => m.Combatant.IsAlive);
        float range = SkillExecutor.ResolveCastRangeMeters(session.BasicAttackSkill);
        session.Player.Position = target.Combatant.Position + new Vector2(-(range + 3f), 0f);
        float hp = target.Combatant.Health;

        var res = session.CastSlotSkillOnTarget(BasicAttack.SlotIndex, target.Combatant.Id);
        Assert.False(res.Success);
        Assert.Equal(hp, target.Combatant.Health);
        Assert.Null(session.MoveTargetWorld);
    }

    [Fact]
    public void MirroredBasicAttack_PreparesOnlyWithinReachAndCadence()
    {
        var session = new GameSessionController(seed: 4105UL);
        var aim = session.Player.Position + new Vector2(1f, 0f);
        var far = session.Player.Position + new Vector2(40f, 0f);

        var outOfReach = session.PrepareAndConsumeMirroredSkillCast(BasicAttack.SlotIndex, far, targetIsMonster: true);
        Assert.False(outOfReach.Success);
        Assert.Null(session.MoveTargetWorld);

        var prep = session.PrepareAndConsumeMirroredSkillCast(BasicAttack.SlotIndex, aim, targetIsMonster: true);
        Assert.True(prep.Success);
        Assert.True(BasicAttack.IsBasicAttack(prep.Skill!.Id));

        Assert.False(session.PrepareAndConsumeMirroredSkillCast(BasicAttack.SlotIndex, aim, targetIsMonster: true).Success);
    }

    [Fact]
    public void ZoneExecution_BasicAttackHitsOnlyTheTarget()
    {
        var player = new GameSessionController(seed: 4106UL);
        var zone = new GameSessionController(seed: 4106UL);
        var target = zone.ActiveMonsters.First(m => m.Combatant.IsAlive);
        player.Player.Position = target.Combatant.Position + new Vector2(-1f, 0f);

        var prep = player.PrepareAndConsumeMirroredSkillCast(BasicAttack.SlotIndex, target.Combatant.Position, targetIsMonster: true);
        Assert.True(prep.Success);
        var res = zone.ExecuteExternalSkillCast(prep.CasterSnapshot!, prep.Skill!, prep.Composed!, prep.AimPosition, prep.WeaponAverageDamage, target.Combatant.Id);

        Assert.Equal([target.Combatant.Id], res.AffectedTargetIds);
    }
}
