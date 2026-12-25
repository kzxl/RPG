using System.Numerics;
using Rpg.Content;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Events;
using Rpg.Core.Modifiers;
using Rpg.Core.Progression;
using Rpg.Core.Skills;
using Rpg.Core.Stats;
using Rpg.Core.Status;
using Xunit;

namespace Rpg.Tests;

/// <summary>
/// Regression coverage for Wave 2A buildcraft depth: trigger runtime, trigger supports, conditional modifiers,
/// rule-changing keystones, unique item identities, the Physical weapon channel, and ailment chance/effect.
/// </summary>
public sealed class Wave2BuildcraftDepthTests
{
    private static readonly StatusEffectDefinition TestIgnite = new()
    {
        Id = SkillExecutor.IgniteStatusId,
        Name = "Test Ignite",
        Category = StatusCategory.DamageOverTime,
        DamageType = DamageType.Fire,
        BaseDps = 10f,
        DurationSeconds = 4f,
        Stacking = StatusStackingRule.HighestOnly
    };

    private static readonly StatusEffectDefinition TestFreeze = new()
    {
        Id = SkillExecutor.FreezeStatusId,
        Name = "Test Freeze",
        Category = StatusCategory.CrowdControl,
        DamageType = DamageType.Cold,
        DurationSeconds = 4f,
        Stacking = StatusStackingRule.SingleRefresh
    };

    private static readonly StatusEffectDefinition TestSlow = new()
    {
        Id = "TST_SLOW",
        Name = "Test Slow",
        Category = StatusCategory.CrowdControl,
        DamageType = DamageType.Cold,
        DurationSeconds = 2f,
        Stacking = StatusStackingRule.SingleRefresh
    };

    private static readonly StatusEffectDefinition TestPoison = new()
    {
        Id = "STE002",
        Name = "Test Poison",
        Category = StatusCategory.DamageOverTime,
        DamageType = DamageType.Chaos,
        BaseDps = 5f,
        DurationSeconds = 10f,
        Stacking = StatusStackingRule.Independent,
        MaxStacks = 20
    };

    private static Dictionary<string, StatusEffectDefinition> TestStatusCatalog() => new(StringComparer.Ordinal)
    {
        [TestIgnite.Id] = TestIgnite,
        [TestFreeze.Id] = TestFreeze,
        [TestSlow.Id] = TestSlow,
        [TestPoison.Id] = TestPoison
    };

    private static Combatant NewPlayer(int level = 1)
    {
        var c = new Combatant("Hero", CombatantKind.Player, level) { BaseCritChance = 0f, Attributes = new AttributeSet(0, 0, 0) };
        c.RecomputeStats();
        return c;
    }

    private static Combatant NewMonster(CombatantKind kind = CombatantKind.NormalMonster) => new("Target", kind, 1);

    // ---------------------------------------------------------------- 1. TriggerRuntime

    private sealed record TriggerRig(GameClock Clock, EventBus Bus, DoTManager Dots, TriggerRuntime Runtime);

    private static TriggerRig CreateTriggerRig(ulong seed = 7UL)
    {
        var clock = new GameClock();
        var bus = new EventBus(clock);
        var dots = new DoTManager();
        var runtime = new TriggerRuntime(bus, clock, new SeededRng(seed), dots, TestStatusCatalog());
        return new TriggerRig(clock, bus, dots, runtime);
    }

    private static TriggerRuntimeDefinition SlowOnHit(string id, float chance = 1f, float minInterval = 0.5f) => new()
    {
        Id = id,
        EventKind = CombatEventKind.OnHit,
        Chance = chance,
        MinIntervalSeconds = minInterval,
        Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = TestSlow.Id, DurationSeconds = 2f }]
    };

    [Fact]
    public void TriggerRuntime_FiresOnHit_AppliesEffect_AndEnforcesMinInterval()
    {
        var rig = CreateTriggerRig();
        rig.Runtime.Register(SlowOnHit("TST_TRG_SLOW"));
        var player = NewPlayer();
        var monster = NewMonster();

        rig.Bus.Publish(new CombatEvent(CombatEventKind.OnHit, player.Id, monster.Id, 20f), player, monster);
        Assert.Equal(1, rig.Runtime.FiredCount);
        Assert.Contains("TST_TRG_SLOW", rig.Runtime.FiredLog);
        Assert.Equal(1, rig.Dots.CountStacks(monster.Id, TestSlow.Id));

        // Same instant: blocked by MinIntervalSeconds.
        rig.Bus.Publish(new CombatEvent(CombatEventKind.OnHit, player.Id, monster.Id, 20f), player, monster);
        Assert.Equal(1, rig.Runtime.FiredCount);
        Assert.Equal(1, rig.Runtime.DroppedIntervalCount);

        rig.Clock.Advance(0.6);
        rig.Bus.Publish(new CombatEvent(CombatEventKind.OnHit, player.Id, monster.Id, 20f), player, monster);
        Assert.Equal(2, rig.Runtime.FiredCount);
    }

    [Fact]
    public void TriggerRuntime_ZeroChance_Drops_AndNonPlayerOwnerIsFiltered()
    {
        var rig = CreateTriggerRig();
        rig.Runtime.Register(SlowOnHit("TST_TRG_NEVER", chance: 0f));
        var player = NewPlayer();
        var monster = NewMonster();

        rig.Bus.Publish(new CombatEvent(CombatEventKind.OnHit, player.Id, monster.Id, 20f), player, monster);
        Assert.Equal(0, rig.Runtime.FiredCount);
        Assert.Equal(1, rig.Runtime.DroppedChanceCount);

        // Monster-owned events never fire under the default player-only OwnerFilter.
        var rig2 = CreateTriggerRig();
        rig2.Runtime.Register(SlowOnHit("TST_TRG_ALWAYS"));
        rig2.Bus.Publish(new CombatEvent(CombatEventKind.OnHit, monster.Id, player.Id, 20f), monster, player);
        Assert.Equal(0, rig2.Runtime.FiredCount);
        Assert.Equal(0, rig2.Dots.CountStacks(player.Id, TestSlow.Id));
    }

    [Fact]
    public void TriggerRuntime_PartialChance_IsDeterministicForSameSeed()
    {
        static (int Fired, int Dropped) Run(ulong seed)
        {
            var rig = CreateTriggerRig(seed);
            rig.Runtime.Register(SlowOnHit("TST_TRG_HALF", chance: 0.5f, minInterval: 0.1f));
            var player = NewPlayer();
            var monster = NewMonster();
            for (int i = 0; i < 40; i++)
            {
                rig.Bus.BeginTick();
                rig.Bus.Publish(new CombatEvent(CombatEventKind.OnHit, player.Id, monster.Id, 5f), player, monster);
                rig.Clock.Advance(0.5);
            }

            return (rig.Runtime.FiredCount, rig.Runtime.DroppedChanceCount);
        }

        var a = Run(1234UL);
        var b = Run(1234UL);
        Assert.Equal(a, b);
        Assert.Equal(40, a.Fired + a.Dropped);
        Assert.InRange(a.Fired, 1, 39);
    }

    [Fact]
    public void TriggerRuntime_RegisterAll_OrdersByPriorityThenId_AndMapsEventKind()
    {
        var rig = CreateTriggerRig();
        rig.Runtime.RegisterAll(
        [
            SlowOnHit("TST_B") with { Priority = 5 },
            SlowOnHit("TST_A") with { Priority = 5 },
            SlowOnHit("TST_C") with { Priority = 1 }
        ]);

        Assert.Equal(new[] { "TST_C", "TST_A", "TST_B" }, rig.Runtime.Definitions.Select(d => d.Id).ToArray());
        Assert.True(rig.Bus.HasHandler("TST_A"));
        Assert.Equal(CombatEventKind.OnCritical, TriggerRuntime.MapEventKind("oncritical"));
        Assert.Equal(CombatEventKind.OnHit, TriggerRuntime.MapEventKind("NotAnEvent"));
    }

    [Fact]
    public void GameSession_WiresCatalogTriggersAndLinkedSkillHandlers()
    {
        var session = new GameSessionController(seed: 20261225UL);

        Assert.NotNull(session.TriggerRuntime);
        Assert.Equal(session.Catalog.Triggers.Count, session.TriggerRuntime.Definitions.Count);
        Assert.True(session.Events.HasHandler("LINKED_ON_HIT"));
        Assert.True(session.Events.HasHandler("LINKED_ON_CRIT"));
        Assert.True(session.Events.HasHandler("LINKED_ON_KILL"));
    }

    // ---------------------------------------------------------------- 2. ExecutionBehavior

    [Theory]
    [InlineData("OnHit", true, SupportTriggerKind.OnHit)]
    [InlineData("OnCrit", true, SupportTriggerKind.OnCrit)]
    [InlineData("OnCritical", true, SupportTriggerKind.OnCrit)]
    [InlineData("OnKill", true, SupportTriggerKind.OnKill)]
    [InlineData(" OnKill ", true, SupportTriggerKind.OnKill)]
    [InlineData("OnCast", true, SupportTriggerKind.None)]
    [InlineData("OnHit", false, SupportTriggerKind.None)]
    public void ExecutionBehavior_ResolvesTriggerKindOnlyForTriggerSupports(string behavior, bool isTrigger, SupportTriggerKind expected)
    {
        var support = new SupportData { Id = "TST_SUP", ExecutionBehavior = behavior, IsTriggerSupport = isTrigger };
        Assert.Equal(expected, support.ResolveTriggerKind());
    }

    [Fact]
    public void ExecutionBehavior_Default_IsOnCast_AndNotATrigger()
    {
        var support = new SupportData { Id = "TST_SUP_DEFAULT" };
        Assert.Equal("OnCast", support.ExecutionBehavior);
        Assert.False(support.IsTriggerSupport);
        Assert.Equal(SupportTriggerKind.None, support.ResolveTriggerKind());
    }

    // ---------------------------------------------------------------- 3. Conditional modifiers

    private static Modifier IncDamage(string id, float value, string? condition) => new()
    {
        Id = id,
        Type = ModifierType.DamageMultiplier,
        Mode = ModifierMode.Increased,
        AppliesTo = "All",
        Value = value,
        Condition = condition
    };

    [Fact]
    public void Conditional_TargetHasStatus_ActiveOnlyWhenTargetHasStatus()
    {
        var mods = new[] { IncDamage("C_SHOCK", 0.5f, "TargetHasStatus:STE006") };
        var shocked = new ModifierEvalContext { TargetStatusIds = ["STE006"] };
        var clean = new ModifierEvalContext { TargetStatusIds = ["STE001"] };

        Assert.Equal(150f, ModifierEngine.Aggregate(100f, mods, ModifierType.DamageMultiplier, shocked, "All"), 3);
        Assert.Equal(100f, ModifierEngine.Aggregate(100f, mods, ModifierType.DamageMultiplier, clean, "All"), 3);
        // Null context keeps conditional modifiers inactive (legacy behaviour).
        Assert.Equal(100f, ModifierEngine.Aggregate(100f, mods, ModifierType.DamageMultiplier, "All"), 3);
    }

    [Fact]
    public void Conditional_WhileLowLife_UsesStrictThreshold()
    {
        var mod = IncDamage("C_LOW", 0.3f, "WhileLowLife");
        Assert.Equal(1f, ModifierEngine.ConditionScale(mod, new ModifierEvalContext { CasterLifeRatio = 0.34f }));
        Assert.Equal(0f, ModifierEngine.ConditionScale(mod, new ModifierEvalContext { CasterLifeRatio = ModifierEngine.LowLifeThreshold }));
        Assert.Equal(0f, ModifierEngine.ConditionScale(mod, new ModifierEvalContext { CasterLifeRatio = 1f }));
    }

    [Fact]
    public void Conditional_PerStack_ScalesWithLiveStacks()
    {
        var mod = IncDamage("C_VENOM", 0.04f, "PerStack:STE002");
        var ctx = new ModifierEvalContext { TargetStatusStacks = new Dictionary<string, int> { ["STE002"] = 5 } };

        Assert.Equal(5f, ModifierEngine.ConditionScale(mod, ctx));
        Assert.Equal(120f, ModifierEngine.Aggregate(100f, [mod], ModifierType.DamageMultiplier, ctx, "All"), 3);
        Assert.Equal(0f, ModifierEngine.ConditionScale(mod, ModifierEvalContext.Neutral));

        var resolved = ModifierEngine.ResolveConditional([mod], ctx);
        var single = Assert.Single(resolved);
        Assert.Null(single.Condition);
        Assert.Equal(0.20f, single.Value, 4);
    }

    [Fact]
    public void Conditional_PerStack_ReadsStacksFromDoTManager()
    {
        var dots = new DoTManager();
        var player = NewPlayer();
        var monster = NewMonster();
        for (int i = 0; i < 3; i++)
        {
            Assert.True(dots.ApplyStatus(TestPoison, player, monster, 5f, 0.0));
        }

        var ctx = SkillExecutor.BuildEvalContext(player, monster, dots, 0.0);
        Assert.Equal(3, dots.CountStacks(monster.Id, "STE002"));
        Assert.Equal(3f, ModifierEngine.ConditionScale(IncDamage("C_VENOM", 0.04f, "PerStack:STE002"), ctx));
        Assert.Equal(1f, ModifierEngine.ConditionScale(IncDamage("C_HAS", 0.1f, "TargetHasStatus:STE002"), ctx));
    }

    [Fact]
    public void Conditional_RecentlyCrit_UsesFourSecondWindow()
    {
        var player = NewPlayer();
        Assert.False(player.HasRecentlyCrit(0.0));

        player.MarkCriticalHit(10.0);
        Assert.True(player.HasRecentlyCrit(10.0 + Combatant.RecentlyCritWindowSeconds));
        Assert.False(player.HasRecentlyCrit(10.0 + Combatant.RecentlyCritWindowSeconds + 0.01));

        var dots = new DoTManager();
        var ctx = SkillExecutor.BuildEvalContext(player, NewMonster(), dots, 12.0);
        Assert.True(ctx.RecentlyCrit);
        Assert.Equal(1f, ModifierEngine.ConditionScale(IncDamage("C_RC", 0.15f, "RecentlyCrit"), ctx));
        Assert.Equal(0f, ModifierEngine.ConditionScale(IncDamage("C_RC", 0.15f, "RecentlyCrit"), ctx with { RecentlyCrit = false }));
    }

    [Fact]
    public void Conditional_UnknownCondition_IsInactive()
    {
        Assert.Equal(0f, ModifierEngine.ConditionScale(IncDamage("C_X", 1f, "SomethingElse"), ModifierEvalContext.Neutral));
        Assert.Equal(1f, ModifierEngine.ConditionScale(IncDamage("C_U", 1f, null), null));
    }

    [Fact]
    public void Conditional_ModifiersAreNotBakedIntoDerivedStats()
    {
        var baseline = NewPlayer();
        var withConditional = NewPlayer();
        withConditional.SetInnateModifiers(
        [
            new Modifier { Id = "C_HP", Type = ModifierType.Health, Mode = ModifierMode.Added, AppliesTo = "Health", Value = 500f, Condition = "WhileLowLife" }
        ]);

        Assert.Equal(baseline.MaxHealth, withConditional.MaxHealth, 3);
    }

    [Fact]
    public void Conditional_DamagePipeline_AppliesWhileLowLifeMoreOnlyWithContext()
    {
        var attacker = NewPlayer();
        attacker.SetInnateModifiers(
        [
            new Modifier { Id = "C_VIGIL", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.More, AppliesTo = "All", Value = 0.30f, Condition = "WhileLowLife" }
        ]);
        var defender = NewMonster();
        var req = new HitRequest { BaseDamage = 100f, DamageType = DamageType.Fire, IsSpell = true };

        var legacy = DamagePipeline.CalculateHit(attacker, defender, req, new SeededRng(42));
        var highLife = DamagePipeline.CalculateHit(attacker, defender, req, new SeededRng(42), new ModifierEvalContext { CasterLifeRatio = 0.9f });
        var lowLife = DamagePipeline.CalculateHit(attacker, defender, req, new SeededRng(42), new ModifierEvalContext { CasterLifeRatio = 0.2f });

        Assert.Equal(legacy.FinalDamage, highLife.FinalDamage, 3);
        Assert.True(legacy.FinalDamage > 0f);
        Assert.Equal(1.30f, lowLife.FinalDamage / legacy.FinalDamage, 3);
    }

    // ---------------------------------------------------------------- 4. KeystoneRule.DoTCanCrit via PNS070

    [Fact]
    public void Pns070_GrantsDoTCanCrit_InSliceAndRuntimeCatalogs()
    {
        var slice = SliceCatalogFactory.CreateSliceCatalog();
        var runtime = ContentCatalogLoader.LoadRuntimeCatalog(validate: true, freeze: false);

        Assert.Equal(KeystoneRule.DoTCanCrit, slice.PassiveNodes["PNS070"].KeystoneRule);
        Assert.Equal(KeystoneRule.DoTCanCrit, runtime.PassiveNodes["PNS070"].KeystoneRule);
        Assert.True(runtime.PassiveNodes["PNS070"].IsKeystone);
    }

    [Fact]
    public void Pns070_Allocated_MakesDoTsCritWithCritMultiplier()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var tree = new PassiveTree(catalog.PassiveNodes.Values);
        var player = NewPlayer();
        var defender = NewMonster();

        Assert.False(player.HasKeystone(KeystoneRule.DoTCanCrit));
        Assert.Equal(1f, DamagePipeline.ResolveDoTCritFactor(player, [], sourceHitWasCritical: true, critRng: null));

        tree.RestoreAllocated(["PNS070"], player);
        Assert.True(player.HasKeystone(KeystoneRule.DoTCanCrit));
        Assert.True(player.CritMultiplier > 1f);

        Assert.Equal(player.CritMultiplier, DamagePipeline.ResolveDoTCritFactor(player, [], sourceHitWasCritical: true, critRng: null), 4);
        Assert.Equal(1f, DamagePipeline.ResolveDoTCritFactor(player, [], sourceHitWasCritical: false, critRng: null));

        float nonCrit = DamagePipeline.CalculateDoTDps(10f, 0f, false, DamageType.Fire, player, defender);
        float crit = DamagePipeline.CalculateDoTDps(10f, 0f, false, DamageType.Fire, player, defender, sourceHitWasCritical: true);
        Assert.True(nonCrit > 0f);
        Assert.Equal(player.CritMultiplier, crit / nonCrit, 3);

        // Refunding the node removes the keystone.
        tree.RestoreAllocated([], player);
        Assert.False(player.HasKeystone(KeystoneRule.DoTCanCrit));
    }

    [Fact]
    public void DoTCanCrit_ExtraCritMultiplierModifiersAreAdded()
    {
        var player = NewPlayer();
        player.InnateKeystoneRules = KeystoneRule.DoTCanCrit;
        var extra = new[] { new Modifier { Id = "X_CM", Type = ModifierType.CriticalMultiplier, Mode = ModifierMode.Added, AppliesTo = "All", Value = 0.5f } };

        Assert.Equal(player.CritMultiplier + 0.5f, DamagePipeline.ResolveDoTCritFactor(player, extra, true, null), 4);
    }

    // ---------------------------------------------------------------- 5. IgniteInheritsSkillDamageType

    private static ActiveStatusInstance ApplyIgnite(Combatant caster, Combatant target, DamageType skillType)
    {
        var dots = new DoTManager();
        var ctx = new EffectApplicationContext { HitBaseDamage = 50f, SkillDamageType = skillType };
        var result = new SkillExecutionResult();
        SkillExecutor.ApplyEffects(
            caster, target,
            [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = SkillExecutor.IgniteStatusId, DurationSeconds = 3f }],
            ctx, new GameClock(), dots, TestStatusCatalog(), result, selfOnly: false);

        Assert.Contains(SkillExecutor.IgniteStatusId, result.AppliedStatusIds);
        return Assert.Single(dots.GetEffectsOnTarget(target.Id));
    }

    [Fact]
    public void IgniteInheritsSkillDamageType_ConvertsIgniteToSkillType()
    {
        var plain = NewPlayer();
        Assert.Equal(DamageType.Fire, ApplyIgnite(plain, NewMonster(), DamageType.Chaos).DamageType);

        var keystone = NewPlayer();
        keystone.InnateKeystoneRules = KeystoneRule.IgniteInheritsSkillDamageType;
        Assert.Equal(DamageType.Chaos, ApplyIgnite(keystone, NewMonster(), DamageType.Chaos).DamageType);
        Assert.Equal(DamageType.Fire, ApplyIgnite(keystone, NewMonster(), DamageType.Fire).DamageType);
    }

    // ---------------------------------------------------------------- 6. Unique item identities

    public static TheoryData<string> CatalogSources => new() { "slice", "runtime" };

    private static ContentRegistry LoadCatalog(string source) => source == "slice"
        ? SliceCatalogFactory.CreateSliceCatalog()
        : ContentCatalogLoader.LoadRuntimeCatalog(validate: true, freeze: false);

    [Theory]
    [MemberData(nameof(CatalogSources))]
    public void Uniques_CarryRuleChangingKeystones(string source)
    {
        var catalog = LoadCatalog(source);
        Assert.Equal(KeystoneRule.IgniteInheritsSkillDamageType, ModifierEngine.ResolveKeystones(catalog.UniqueItems["UNI002"].UniqueEffects));
        Assert.Equal(KeystoneRule.LifeAsResourceCost, ModifierEngine.ResolveKeystones(catalog.UniqueItems["UNI003"].UniqueEffects));
        Assert.Equal(KeystoneRule.CritsDoubleAilments, ModifierEngine.ResolveKeystones(catalog.UniqueItems["UNI004"].UniqueEffects));
        Assert.Equal(KeystoneRule.NoCooldownDoubleCastTime, ModifierEngine.ResolveKeystones(catalog.UniqueItems["UNI005"].UniqueEffects));
        Assert.Equal(KeystoneRule.None, ModifierEngine.ResolveKeystones(catalog.UniqueItems["UNI001"].UniqueEffects));
    }

    [Theory]
    [MemberData(nameof(CatalogSources))]
    public void Uniques_CarryConditionalModifiers(string source)
    {
        var catalog = LoadCatalog(source);
        string[] Conditions(string id) => catalog.UniqueItems[id].UniqueEffects
            .Where(ModifierEngine.IsConditional)
            .Select(m => m.Condition!)
            .ToArray();

        Assert.Contains("WhileLowLife", Conditions("UNI001"));
        Assert.Contains("TargetHasStatus:STE006", Conditions("UNI005"));
        var uni006 = Conditions("UNI006");
        Assert.Contains("PerStack:STE002", uni006);
        Assert.Contains("RecentlyCrit", uni006);
    }

    [Fact]
    public void Uniques_EquippedKeystones_ChangeResourceCooldownAndCastTime()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var skill = new SkillData
        {
            Id = "TST_KEYSTONE_SPELL", Name = "Test Spell", Tags = ["Spell"], BaseDamage = 10f, DamageType = DamageType.Fire,
            ResourceCost = 5f, ResourceType = ResourceType.Mana, Cooldown = 2f, CastTime = 0.5f
        };
        var composed = SkillComposer.Compose(skill, []);

        var player = NewPlayer();
        Assert.Equal(ResourceType.Mana, SkillExecutor.ResolveResourceType(player, skill));
        Assert.Equal(composed.EffectiveCooldown, SkillExecutor.ResolveCooldown(player, composed), 4);

        player.SetEquipmentModifiers(catalog.UniqueItems["UNI003"].UniqueEffects.Concat(catalog.UniqueItems["UNI005"].UniqueEffects));
        Assert.True(player.HasKeystone(KeystoneRule.LifeAsResourceCost));
        Assert.True(player.HasKeystone(KeystoneRule.NoCooldownDoubleCastTime));
        Assert.Equal(ResourceType.Life, SkillExecutor.ResolveResourceType(player, skill));
        Assert.Equal(0f, SkillExecutor.ResolveCooldown(player, composed));
        Assert.Equal(composed.EffectiveCastTime * 2f, SkillExecutor.ResolveCastTime(player, composed), 4);

        player.SetEquipmentModifiers([]);
        Assert.Equal(KeystoneRule.None, player.ActiveKeystoneRules);
    }

    [Fact]
    public void Uniques_EquippedUni002_GrantsIgniteInheritance()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var player = NewPlayer();
        player.SetEquipmentModifiers(catalog.UniqueItems["UNI002"].UniqueEffects);

        Assert.True(player.HasKeystone(KeystoneRule.IgniteInheritsSkillDamageType));
        Assert.Equal(DamageType.Chaos, ApplyIgnite(player, NewMonster(), DamageType.Chaos).DamageType);
    }

    // ---------------------------------------------------------------- 7. Physical weapon channel + SKL011/SKL012

    [Fact]
    public void PhysicalSkills_ArePresentInRuntimeCatalog_AndMatchCodeDefinitions()
    {
        var runtime = ContentCatalogLoader.LoadRuntimeCatalog(validate: true, freeze: false);
        foreach (var expected in PhysicalAttackSkillCatalog.Create())
        {
            Assert.True(runtime.Skills.TryGetValue(expected.Id, out var actual));
            Assert.Equal(DamageType.Physical, actual!.DamageType);
            Assert.Contains("Attack", actual.Tags);
            Assert.Contains("Physical", actual.Tags);
            Assert.Equal(expected.BaseDamage, actual.BaseDamage, 3);
            Assert.Equal(expected.WeaponDamageMultiplier, actual.WeaponDamageMultiplier, 3);
            Assert.Equal(expected.Targeting, actual.Targeting);
            Assert.Equal(expected.Effects.Select(e => (e.StatusId, e.ApplyChance)), actual.Effects.Select(e => (e.StatusId, e.ApplyChance)));
            Assert.All(actual.Effects, e => Assert.True(e.ApplyChance < 1f));
        }

        Assert.Equal("SKL011", PhysicalAttackSkillCatalog.IronCleaveId);
        Assert.Equal("SKL012", PhysicalAttackSkillCatalog.ShatterThrustId);
        Assert.Equal(1.40f, runtime.Skills["SKL011"].WeaponDamageMultiplier, 3);
        Assert.Equal(1.75f, runtime.Skills["SKL012"].WeaponDamageMultiplier, 3);
    }

    [Fact]
    public void WeaponPhysicalDamage_OnlyForAttacksWithPositiveMultiplierAndWeapon()
    {
        var skills = PhysicalAttackSkillCatalog.Create().ToDictionary(s => s.Id);
        Assert.Equal(28f, SkillExecutor.ResolveWeaponPhysicalDamage(skills["SKL011"], isAttack: true, 20f), 3);
        Assert.Equal(35f, SkillExecutor.ResolveWeaponPhysicalDamage(skills["SKL012"], isAttack: true, 20f), 3);
        Assert.Equal(0f, SkillExecutor.ResolveWeaponPhysicalDamage(skills["SKL012"], isAttack: false, 20f));
        Assert.Equal(0f, SkillExecutor.ResolveWeaponPhysicalDamage(skills["SKL012"], isAttack: true, 0f));
        Assert.Equal(0f, SkillExecutor.ResolveWeaponPhysicalDamage(skills["SKL012"] with { WeaponDamageMultiplier = 0f }, isAttack: true, 20f));
    }

    [Fact]
    public void ShatterThrust_WeaponDamageEntersPhysicalChannelBase()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(validate: true, freeze: false);
        var skill = catalog.Skills["SKL012"];
        var composed = SkillComposer.Compose(skill, []);
        const float weapon = 40f;
        float expectedBase = skill.BaseDamage + weapon * skill.WeaponDamageMultiplier;

        HitResult? confirmed = null;
        for (ulong seed = 1; seed <= 64 && confirmed == null; seed++)
        {
            var caster = NewPlayer(10);
            caster.Position = Vector2.Zero;
            var target = new Combatant("Dummy", CombatantKind.NormalMonster, 1) { Position = new Vector2(1f, 0f) };
            var clock = new GameClock();
            var result = new SkillExecutor().ExecuteComposedAgainstTargets(
                caster, skill, composed, [target], target.Position, clock, new SeededRng(seed), new DoTManager(),
                new EventBus(clock), catalog.StatusEffects, weapon);
            confirmed = result.Hits.FirstOrDefault(h => h.HitConfirmed && !h.Immune);
        }

        Assert.NotNull(confirmed);
        Assert.Equal(expectedBase, confirmed!.BaseDamage, 2);
        Assert.True(confirmed.ChannelBreakdown.ContainsKey(DamageType.Physical));
    }

    // ---------------------------------------------------------------- 8. AilmentChance / AilmentEffect + Freeze cap

    private static Modifier AilmentMod(ModifierType type, ModifierMode mode, float value, string appliesTo = "All") => new()
    {
        Id = $"AIL_{type}_{mode}_{value}",
        Type = type,
        Mode = mode,
        AppliesTo = appliesTo,
        Value = value
    };

    [Fact]
    public void AilmentChance_ScalesBaseChance_AddedAndIncreased()
    {
        var caster = NewPlayer();
        var eff = new SkillEffectDef { Kind = EffectKind.ApplyStatus, StatusId = TestSlow.Id, ApplyChance = 0.25f };

        Assert.Equal(0.25f, SkillExecutor.ResolveAilmentChance(caster, eff, TestSlow, new EffectApplicationContext()), 4);

        var inc = new EffectApplicationContext { ExtraModifiers = [AilmentMod(ModifierType.AilmentChance, ModifierMode.Increased, 1.0f)] };
        Assert.Equal(0.5f, SkillExecutor.ResolveAilmentChance(caster, eff, TestSlow, inc), 4);

        // Added values above 1 are treated as percentage points.
        var added = new EffectApplicationContext { ExtraModifiers = [AilmentMod(ModifierType.AilmentChance, ModifierMode.Added, 10f)] };
        Assert.Equal(0.35f, SkillExecutor.ResolveAilmentChance(caster, eff, TestSlow, added), 4);

        // Category filter: a modifier scoped to another status does not apply.
        var scoped = new EffectApplicationContext { ExtraModifiers = [AilmentMod(ModifierType.AilmentChance, ModifierMode.Increased, 1.0f, "STE999")] };
        Assert.Equal(0.25f, SkillExecutor.ResolveAilmentChance(caster, eff, TestSlow, scoped), 4);
    }

    [Fact]
    public void AilmentChance_RollApplication_GuaranteedCritAndThresholdRules()
    {
        var caster = NewPlayer();
        var guaranteed = new SkillEffectDef { Kind = EffectKind.ApplyStatus, StatusId = TestSlow.Id };
        var quarter = guaranteed with { ApplyChance = 0.25f };
        var zeroCtx = new EffectApplicationContext { ExtraModifiers = [AilmentMod(ModifierType.AilmentChance, ModifierMode.Reduced, 1.0f)] };

        Assert.True(SkillExecutor.RollApplication(caster, guaranteed, TestSlow, zeroCtx));
        Assert.False(SkillExecutor.RollApplication(caster, quarter, TestSlow, zeroCtx));
        Assert.True(SkillExecutor.RollApplication(caster, quarter, TestSlow, zeroCtx with { SourceHitWasCritical = true }));

        // No RNG: deterministic >= 50% threshold.
        Assert.False(SkillExecutor.RollApplication(caster, quarter, TestSlow, new EffectApplicationContext()));
        var doubled = new EffectApplicationContext { ExtraModifiers = [AilmentMod(ModifierType.AilmentChance, ModifierMode.Increased, 1.0f)] };
        Assert.True(SkillExecutor.RollApplication(caster, quarter, TestSlow, doubled));
    }

    [Fact]
    public void AilmentChance_SeededRolls_AreReproducible()
    {
        var caster = NewPlayer();
        var eff = new SkillEffectDef { Kind = EffectKind.ApplyStatus, StatusId = TestSlow.Id, ApplyChance = 0.4f };

        static int CountApplied(Combatant c, SkillEffectDef e, ulong seed)
        {
            var ctx = new EffectApplicationContext { Rng = new SeededRng(seed) };
            int n = 0;
            for (int i = 0; i < 200; i++)
            {
                if (SkillExecutor.RollApplication(c, e, TestSlow, ctx)) n++;
            }
            return n;
        }

        int a = CountApplied(caster, eff, 99UL);
        Assert.Equal(a, CountApplied(caster, eff, 99UL));
        Assert.InRange(a, 1, 199);
    }

    [Fact]
    public void AilmentEffect_Magnitude_IncreasedMoreAndCritsDoubleAilments()
    {
        var caster = NewPlayer();
        var ctx = new EffectApplicationContext
        {
            ExtraModifiers =
            [
                AilmentMod(ModifierType.AilmentEffect, ModifierMode.Increased, 0.5f),
                AilmentMod(ModifierType.AilmentEffect, ModifierMode.More, 0.2f)
            ]
        };

        Assert.Equal(1f, SkillExecutor.ResolveAilmentMagnitude(caster, TestSlow, new EffectApplicationContext()), 4);
        Assert.Equal(1.8f, SkillExecutor.ResolveAilmentMagnitude(caster, TestSlow, ctx), 4);
        Assert.Equal(1.8f, SkillExecutor.ResolveAilmentMagnitude(caster, TestSlow, ctx with { SourceHitWasCritical = true }), 4);

        caster.InnateKeystoneRules = KeystoneRule.CritsDoubleAilments;
        Assert.Equal(3.6f, SkillExecutor.ResolveAilmentMagnitude(caster, TestSlow, ctx with { SourceHitWasCritical = true }), 4);
        Assert.Equal(1.8f, SkillExecutor.ResolveAilmentMagnitude(caster, TestSlow, ctx), 4);
    }

    [Fact]
    public void AilmentEffect_ExtendsCrowdControlDuration_AndScalesDoTDps()
    {
        var caster = NewPlayer();
        var target = NewMonster();
        var dots = new DoTManager();
        var ctx = new EffectApplicationContext
        {
            HitBaseDamage = 50f,
            ExtraModifiers = [AilmentMod(ModifierType.AilmentEffect, ModifierMode.Increased, 0.5f)]
        };

        SkillExecutor.ApplyEffects(
            caster, target,
            [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = TestSlow.Id, DurationSeconds = 2f }],
            ctx, new GameClock(), dots, TestStatusCatalog(), null, selfOnly: null);
        Assert.Equal(3f, Assert.Single(dots.GetEffectsOnTarget(target.Id)).DurationSeconds, 3);

        var plainDots = new DoTManager();
        var plainTarget = NewMonster();
        var poisonEffect = new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = TestPoison.Id };
        SkillExecutor.ApplyEffects(caster, plainTarget, [poisonEffect], new EffectApplicationContext { HitBaseDamage = 50f }, new GameClock(), plainDots, TestStatusCatalog(), null, null);
        var boostedDots = new DoTManager();
        var boostedTarget = NewMonster();
        SkillExecutor.ApplyEffects(caster, boostedTarget, [poisonEffect], ctx, new GameClock(), boostedDots, TestStatusCatalog(), null, null);

        float plainDps = plainDots.GetTotalDoTDps(plainTarget.Id);
        Assert.True(plainDps > 0f);
        Assert.Equal(1.5f, boostedDots.GetTotalDoTDps(boostedTarget.Id) / plainDps, 3);
    }

    [Fact]
    public void FreezeDuration_ScalesWithHitAndIsCappedPerRarity()
    {
        Assert.Equal(DoTManager.FreezeCapNormalSeconds, DoTManager.ResolveFreezeDuration(3f, 1000f, 100f, CombatantKind.NormalMonster), 4);
        Assert.Equal(DoTManager.FreezeCapEliteSeconds, DoTManager.ResolveFreezeDuration(3f, 1000f, 100f, CombatantKind.EliteMonster), 4);
        Assert.Equal(DoTManager.FreezeCapBossSeconds, DoTManager.ResolveFreezeDuration(3f, 1000f, 100f, CombatantKind.Boss), 4);
        Assert.Equal(1.8f, DoTManager.FreezeCapNormalSeconds);
        Assert.Equal(1.2f, DoTManager.FreezeCapEliteSeconds);
        Assert.Equal(0.8f, DoTManager.FreezeCapBossSeconds);

        // Hit of 5% max life earns half of the authored duration (full duration at 10%).
        Assert.Equal(1.0f, DoTManager.ResolveFreezeDuration(2f, 5f, 100f, CombatantKind.NormalMonster), 4);
        // AilmentEffect magnitude scales duration before the cap.
        Assert.Equal(1.5f, DoTManager.ResolveFreezeDuration(2f, 5f, 100f, CombatantKind.NormalMonster, 1.5f), 4);
        // Tiny hits clamp to the minimum; no hit info keeps the base (then capped).
        Assert.Equal(DoTManager.FreezeMinDurationSeconds, DoTManager.ResolveFreezeDuration(2f, 0.001f, 100f, CombatantKind.NormalMonster), 4);
        Assert.Equal(1.0f, DoTManager.ResolveFreezeDuration(1f, 0f, 100f, CombatantKind.NormalMonster), 4);
    }

    [Fact]
    public void FreezeEffect_OnBoss_UsesBossCapWithoutExtraBossMultiplier()
    {
        var caster = NewPlayer();
        var boss = NewMonster(CombatantKind.Boss);
        var dots = new DoTManager();
        var ctx = new EffectApplicationContext { HitFinalDamage = boss.MaxHealth, SourceHitWasCritical = false };

        SkillExecutor.ApplyEffects(
            caster, boss,
            [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = TestFreeze.Id }],
            ctx, new GameClock(), dots, TestStatusCatalog(), null, selfOnly: false);

        var inst = Assert.Single(dots.GetEffectsOnTarget(boss.Id));
        Assert.Equal(DoTManager.FreezeCapBossSeconds, inst.DurationSeconds, 4);
        Assert.True(boss.IsFrozen);
    }
}
