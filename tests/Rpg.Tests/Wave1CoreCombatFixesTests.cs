using Rpg.Content;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Progression;
using Rpg.Core.Skills;
using Rpg.Core.Stats;
using Xunit;

namespace Rpg.Tests;

public sealed class Wave1CoreCombatFixesTests
{
    [Theory]
    [InlineData("PhysicalToFire")]
    [InlineData("Physical->Fire")]
    [InlineData("physicaltofire")]
    public void DamageConversion_ParsesArrowAndCompactForms(string appliesTo)
    {
        var attacker = new Combatant("Conv", CombatantKind.Player, 1) { BaseCritChance = 0f, Attributes = new AttributeSet(0, 0, 0) };
        attacker.RecomputeStats();
        attacker.SetInnateModifiers(
        [
            new Modifier { Id = "CONV_P_F", Type = ModifierType.DamageConversion, Mode = ModifierMode.Added, AppliesTo = appliesTo, Value = 0.50f }
        ]);
        var defender = new Combatant("Target", CombatantKind.NormalMonster, 1);

        var res = DamagePipeline.CalculateHit(attacker, defender, new HitRequest
        {
            BaseDamage = 100f,
            DamageType = DamageType.Physical,
            IsSpell = true
        }, new SeededRng(42));

        Assert.Equal(50f, res.ChannelBreakdown[DamageType.Physical], 1);
        Assert.Equal(50f, res.ChannelBreakdown[DamageType.Fire], 1);
    }

    [Fact]
    public void DamageConversion_CompactFormStillRejectsBackwardConversion()
    {
        var attacker = new Combatant("Conv", CombatantKind.Player, 1) { BaseCritChance = 0f, Attributes = new AttributeSet(0, 0, 0) };
        attacker.RecomputeStats();
        attacker.SetInnateModifiers(
        [
            new Modifier { Id = "CONV_F_P", Type = ModifierType.DamageConversion, Mode = ModifierMode.Added, AppliesTo = "FireToPhysical", Value = 1.0f }
        ]);
        var defender = new Combatant("Target", CombatantKind.NormalMonster, 1);

        var res = DamagePipeline.CalculateHit(attacker, defender, new HitRequest
        {
            BaseDamage = 100f,
            DamageType = DamageType.Fire,
            IsSpell = true
        }, new SeededRng(42));

        Assert.False(res.ChannelBreakdown.ContainsKey(DamageType.Physical));
    }

    [Fact]
    public void AreaDamageMultiplier_DoesNotInflateRadius_WhileAreaOfEffectModifierDoes()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var areaSkill = catalog.Skills["SKL002"];

        var damageSupport = new SupportData
        {
            Id = "TST_AREA_DMG", RequiredTags = ["Area"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "TST_AREA_DMG_01", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Area", Value = 0.50f }]
        };
        var radiusSupport = new SupportData
        {
            Id = "TST_AREA_RAD", RequiredTags = ["Area"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "TST_AREA_RAD_01", Type = ModifierType.AreaOfEffect, Mode = ModifierMode.Increased, AppliesTo = "Area", Value = 0.50f }]
        };

        var bare = SkillComposer.Compose(areaSkill, []);
        var withDamage = SkillComposer.Compose(areaSkill, [damageSupport]);
        var withRadius = SkillComposer.Compose(areaSkill, [radiusSupport]);

        Assert.Equal(bare.EffectiveAreaOfEffect, withDamage.EffectiveAreaOfEffect, 3);
        Assert.Equal(bare.EffectiveAreaOfEffect * 1.5f, withRadius.EffectiveAreaOfEffect, 2);
    }

    [Fact]
    public void ExtraProjectiles_DoNotInflateSingleTargetPreviewDps()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var projectileSkill = catalog.Skills["SKL001"];
        var caster = new Combatant("Mage", CombatantKind.Player, 20);
        var progression = new CharacterProgression();
        progression.GrantExperience(CharacterProgression.CumulativeXpForLevel(30), caster);

        var tree = new FishboneSkillTree(
        [
            new FishboneNodeData { Id = "TST_PROJ", CoreSkillId = projectileSkill.Id, MaxRank = 1, AddedProjectilesPerRank = 2 }
        ]);

        var before = SkillComposer.Compose(projectileSkill, [], caster, 0f, tree);
        Assert.True(tree.Allocate("TST_PROJ", progression).Success);
        var after = SkillComposer.Compose(projectileSkill, [], caster, 0f, tree);

        Assert.True(after.EffectiveProjectileCount > before.EffectiveProjectileCount);
        Assert.Equal(before.PreviewEstimatedDps, after.PreviewEstimatedDps, 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    [InlineData(80)]
    public void FishboneAvailablePoints_UsesTightenedBudget(int level)
    {
        var character = new Combatant("Hero", CombatantKind.Player, 1);
        var progression = new CharacterProgression();
        progression.GrantExperience(CharacterProgression.CumulativeXpForLevel(level), character);
        Assert.Equal(level, progression.Level);

        var tree = new FishboneSkillTree();
        int expected = progression.SpecializationPointsEarned + (level / 2) + 3 - tree.TotalAllocatedRanks;
        Assert.Equal(expected, tree.GetAvailablePoints(progression));

        Assert.True(tree.Allocate("FB_SKL001_M1", progression).Success);
        Assert.Equal(expected - 1, tree.GetAvailablePoints(progression));
    }
}
