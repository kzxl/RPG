using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Skills;
using Rpg.Core.Stats;
using Rpg.Core.Status;

namespace Rpg.Content;

internal static partial class SliceCatalogSkillsAndPassives
{
    public static void PopulateStatusesAndTriggers(ContentRegistry reg)
    {
        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE001", Name = "loc.ste.ste001.name", Category = StatusCategory.DamageOverTime,
            DamageType = DamageType.Fire, BaseDps = 0f, AilmentShare = 0.30f, DurationSeconds = 5.0f,
            Stacking = StatusStackingRule.HighestOnly, MaxStacks = 1
        }, "Ignite");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE002", Name = "loc.ste.ste002.name", Category = StatusCategory.DamageOverTime,
            DamageType = DamageType.Chaos, BaseDps = 0f, AilmentShare = 0.25f, DurationSeconds = 5.0f,
            Stacking = StatusStackingRule.Independent, MaxStacks = 20
        }, "Poison");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE003", Name = "loc.ste.ste003.name", Category = StatusCategory.DamageOverTime,
            DamageType = DamageType.Fire, BaseDps = 15.0f, AilmentShare = 0.20f, DurationSeconds = 6.0f,
            Stacking = StatusStackingRule.Independent, MaxStacks = 20
        }, "Burn");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE004", Name = "loc.ste.ste004.name", Category = StatusCategory.DamageOverTime,
            DamageType = DamageType.Physical, BaseDps = 0f, AilmentShare = 0.40f, DurationSeconds = 8.0f,
            Stacking = StatusStackingRule.Independent, MaxStacks = 20
        }, "Bleed");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE005", Name = "loc.ste.ste005.name", Category = StatusCategory.CrowdControl,
            DamageType = DamageType.Cold, BaseDps = 0f, AilmentShare = 0f, DurationSeconds = 3.0f,
            Stacking = StatusStackingRule.SingleRefresh, MaxStacks = 1
        }, "Freeze");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE006", Name = "loc.ste.ste006.name", Category = StatusCategory.Debuff,
            DamageType = DamageType.Lightning, BaseDps = 0f, AilmentShare = 0f, DurationSeconds = 4.0f,
            Stacking = StatusStackingRule.SingleRefresh, MaxStacks = 1,
            Modifiers =
            [
                new Modifier { Id = "MOD_STE006_SHOCK", Type = ModifierType.AllElementalResistance, Mode = ModifierMode.Added, AppliesTo = "All", Value = -15f }
            ]
        }, "Shock");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE007", Name = "loc.ste.ste007.name", Category = StatusCategory.CrowdControl,
            DamageType = DamageType.Physical, BaseDps = 0f, AilmentShare = 0f, DurationSeconds = 2.0f,
            Stacking = StatusStackingRule.SingleRefresh, MaxStacks = 1
        }, "Stun");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE008", Name = "loc.ste.ste008.name", Category = StatusCategory.Debuff,
            DamageType = DamageType.Cold, BaseDps = 0f, AilmentShare = 0f, DurationSeconds = 5.0f,
            Stacking = StatusStackingRule.SingleRefresh, MaxStacks = 1,
            Modifiers =
            [
                new Modifier { Id = "MOD_STE008_AS", Type = ModifierType.AttackSpeed, Mode = ModifierMode.Reduced, AppliesTo = "Attack", Value = 0.20f },
                new Modifier { Id = "MOD_STE008_SS", Type = ModifierType.SpellSpeed, Mode = ModifierMode.Reduced, AppliesTo = "Spell", Value = 0.20f }
            ]
        }, "Slow");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE009", Name = "loc.ste.ste009.name", Category = StatusCategory.Buff,
            DamageType = DamageType.Physical, BaseDps = 0f, AilmentShare = 0f, DurationSeconds = 8.0f,
            Stacking = StatusStackingRule.SingleRefresh, MaxStacks = 1,
            Modifiers =
            [
                new Modifier { Id = "MOD_STE009_DMG", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.25f },
                new Modifier { Id = "MOD_STE009_SPD", Type = ModifierType.AttackSpeed, Mode = ModifierMode.Increased, AppliesTo = "Attack", Value = 0.15f }
            ]
        }, "Warlord's Might");

        AddStatus(reg, new StatusEffectDefinition
        {
            Id = "STE010", Name = "loc.ste.ste010.name", Category = StatusCategory.Buff,
            DamageType = DamageType.Physical, BaseDps = 0f, AilmentShare = 0f, DurationSeconds = 6.0f,
            Stacking = StatusStackingRule.SingleRefresh, MaxStacks = 1,
            Modifiers =
            [
                new Modifier { Id = "MOD_STE010_RES", Type = ModifierType.AllElementalResistance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 15f },
                new Modifier { Id = "MOD_STE010_BLK", Type = ModifierType.BlockChance, Mode = ModifierMode.Added, AppliesTo = "Shield", Value = 15f }
            ]
        }, "Aegis Shield");

        // Canonical Triggers (`18` §3.1)
        reg.Triggers["TRG001"] = new TriggerData
        {
            Id = "TRG001", Event = TriggerEventType.OnCritical, Chance = 0.25f, Priority = 10, MinIntervalSeconds = 0.5f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE001", DurationSeconds = 3.0f }]
        };
        reg.Triggers["TRG002"] = new TriggerData
        {
            Id = "TRG002", Event = TriggerEventType.OnHit, Chance = 0.20f, Priority = 20, MinIntervalSeconds = 0.2f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE002", DurationSeconds = 5.0f }]
        };
        reg.Triggers["TRG003"] = new TriggerData
        {
            Id = "TRG003", Event = TriggerEventType.OnKill, Chance = 1.0f, Priority = 30, MinIntervalSeconds = 0.1f,
            Effects = [new SkillEffectDef { Kind = EffectKind.GrantResource, Target = EffectTarget.Self, Amount = 10f }]
        };
        reg.Triggers["TRG004"] = new TriggerData
        {
            Id = "TRG004", Event = TriggerEventType.OnDamageTaken, Chance = 0.35f, Priority = 40, MinIntervalSeconds = 1.0f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Self, StatusId = "STE010", DurationSeconds = 4.0f }]
        };
    }

    public static void PopulateSkillsAndSupports(ContentRegistry reg)
    {
        AddSkill(reg, new SkillData
        {
            Id = "SKL001", Name = "loc.skill.skl001.name", Description = "loc.skill.skl001.desc",
            Tags = ["Fire", "Spell", "Single Target", "Projectile"], RequiredLevel = 1,
            BaseDamage = 50f, WeaponDamageMultiplier = 0f, DamageType = DamageType.Fire,
            ResourceCost = 10f, ResourceType = ResourceType.Mana, Cooldown = 2.0f, CastTime = 0.5f,
            Targeting = SkillTargeting.Projectile, ProjectileSpeed = 18.0f, ProjectileCount = 1,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE001", DurationSeconds = 5.0f }],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "SpellSpeed"]
        }, "Fireball", "Launches a condensed ember orb that explodes on impact and ignites enemies.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL002", Name = "loc.skill.skl002.name", Description = "loc.skill.skl002.desc",
            Tags = ["Cold", "Spell", "Area"], RequiredLevel = 1,
            BaseDamage = 40f, WeaponDamageMultiplier = 0f, DamageType = DamageType.Cold,
            ResourceCost = 15f, ResourceType = ResourceType.Mana, Cooldown = 3.0f, CastTime = 0.4f,
            Targeting = SkillTargeting.Area, AreaOfEffect = 4.5f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Area, StatusId = "STE005", DurationSeconds = 3.0f }],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "SpellSpeed"]
        }, "Ice Nova", "Unleashes an expanding ring of frost that damages and freezes nearby foes.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL003", Name = "loc.skill.skl003.name", Description = "loc.skill.skl003.desc",
            Tags = ["Lightning", "Spell", "Single Target", "Projectile"], RequiredLevel = 1,
            BaseDamage = 40f, WeaponDamageMultiplier = 0f, DamageType = DamageType.Lightning,
            ResourceCost = 12f, ResourceType = ResourceType.Mana, Cooldown = 1.5f, CastTime = 0.3f,
            Targeting = SkillTargeting.Projectile, ProjectileSpeed = 22.0f, MultihitCount = 3, MultihitInterval = 0.3f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE006", DurationSeconds = 4.0f }],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "SpellSpeed"]
        }, "Lightning Bolt", "Fires three surging arcs of stormglass lightning in rapid succession.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL004", Name = "loc.skill.skl004.name", Description = "loc.skill.skl004.desc",
            Tags = ["Chaos", "Spell", "Area", "DoT"], RequiredLevel = 1,
            BaseDamage = 15f, WeaponDamageMultiplier = 0f, DamageType = DamageType.Chaos,
            ResourceCost = 18f, ResourceType = ResourceType.Mana, Cooldown = 4.0f, CastTime = 0.5f,
            Targeting = SkillTargeting.AoECircle, AreaOfEffect = 4.0f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Area, StatusId = "STE002", DurationSeconds = 5.0f }],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "SpellSpeed"]
        }, "Poison Cloud", "Blankets the target zone in corrupt miasma that stacks virulent poison.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL005", Name = "loc.skill.skl005.name", Description = "loc.skill.skl005.desc",
            Tags = ["Fire", "Spell", "Area", "DoT"], RequiredLevel = 4,
            BaseDamage = 20f, WeaponDamageMultiplier = 0f, DamageType = DamageType.Fire,
            ResourceCost = 22f, ResourceType = ResourceType.Mana, Cooldown = 5.0f, CastTime = 0.6f,
            Targeting = SkillTargeting.AoECircle, AreaOfEffect = 3.0f,
            Effects =
            [
                new SkillEffectDef { Kind = EffectKind.Damage, Target = EffectTarget.Area, DamageType = DamageType.Fire, Amount = 20f },
                new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Area, StatusId = "STE001", DurationSeconds = 5.0f },
                new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Area, StatusId = "STE003", DurationSeconds = 6.0f }
            ],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "SpellSpeed"]
        }, "Emberfall", "Calls down burning shards that ignite targets and leave scorched earth.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL006", Name = "loc.skill.skl006.name", Description = "loc.skill.skl006.desc",
            Tags = ["Lightning", "Attack", "Spell", "Single Target"], RequiredLevel = 1,
            BaseDamage = 30f, WeaponDamageMultiplier = 1.25f, DamageType = DamageType.Lightning,
            ResourceCost = 8f, ResourceType = ResourceType.Mana, Cooldown = 1.0f, CastTime = 0.2f,
            Targeting = SkillTargeting.SingleTarget, AreaOfEffect = 2.5f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE006", DurationSeconds = 4.0f }],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "AttackSpeed", "SpellSpeed"]
        }, "Arcane Lash", "Sweeps your equipped weapon through charged air, scaling from weapon damage and shocking foes.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL007", Name = "loc.skill.skl007.name", Description = "loc.skill.skl007.desc",
            Tags = ["Cold", "Spell", "Single Target"], RequiredLevel = 6,
            BaseDamage = 65f, WeaponDamageMultiplier = 0f, DamageType = DamageType.Cold,
            ResourceCost = 16f, ResourceType = ResourceType.Mana, Cooldown = 4.0f, CastTime = 0.4f,
            Targeting = SkillTargeting.SingleTarget, AreaOfEffect = 1.0f,
            Effects =
            [
                new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE005", DurationSeconds = 3.0f },
                new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE007", DurationSeconds = 2.0f }
            ],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "SpellSpeed"]
        }, "Cold Snap", "Instantaneously crystallizes the moisture around a foe, freezing and stunning them.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL008", Name = "loc.skill.skl008.name", Description = "loc.skill.skl008.desc",
            Tags = ["Acid", "Attack", "Area", "DoT"], RequiredLevel = 2,
            BaseDamage = 25f, WeaponDamageMultiplier = 1.10f, DamageType = DamageType.Acid,
            ResourceCost = 14f, ResourceType = ResourceType.Mana, Cooldown = 2.5f, CastTime = 0.3f,
            Targeting = SkillTargeting.Cone, AreaOfEffect = 6.0f, ConeAngleDegrees = 60.0f,
            Effects =
            [
                new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Area, StatusId = "STE002", DurationSeconds = 5.0f },
                new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Area, StatusId = "STE004", DurationSeconds = 8.0f }
            ],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "AttackSpeed"]
        }, "Acid Spray", "Strikes in a caustic arc scaled by weapon power, inflicting stacking Poison and Bleed.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL009", Name = "loc.skill.skl009.name", Description = "loc.skill.skl009.desc",
            Tags = ["Chaos", "Spell", "Area"], RequiredLevel = 8,
            BaseDamage = 75f, WeaponDamageMultiplier = 0f, DamageType = DamageType.Chaos,
            ResourceCost = 24f, ResourceType = ResourceType.Mana, Cooldown = 5.0f, CastTime = 0.6f,
            Targeting = SkillTargeting.Line, AreaOfEffect = 8.0f, LineWidth = 2.0f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Area, StatusId = "STE008", DurationSeconds = 5.0f }],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "SpellSpeed"]
        }, "Chaos Wave", "Projects a rift beam along a corridor that slows and ravages enemies with Chaos damage.");

        AddSkill(reg, new SkillData
        {
            Id = "SKL010", Name = "loc.skill.skl010.name", Description = "loc.skill.skl010.desc",
            Tags = ["Chaos", "Spell", "Area", "Summon"], RequiredLevel = 10,
            BaseDamage = 0f, WeaponDamageMultiplier = 0f, DamageType = DamageType.Chaos,
            ResourceCost = 30f, ResourceType = ResourceType.Mana, Cooldown = 10.0f, CastTime = 0.8f,
            Targeting = SkillTargeting.AoECircle, AreaOfEffect = 4.0f, SummonId = "MON005", SummonDuration = 30.0f,
            Effects = [new SkillEffectDef { Kind = EffectKind.Summon, Target = EffectTarget.Area, MonsterId = "MON005", Count = 1, DurationSeconds = 30.0f }],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "SpellSpeed"]
        }, "Energy Vortex", "Binds an echoing Veil fracture that conjures an allied Storm Siren sentinel.");

        // 12 Supports (`SUP001–SUP012`)
        AddSupport(reg, new SupportData
        {
            Id = "SUP001", Name = "loc.support.sup001.name", Description = "loc.support.sup001.desc",
            RequiredTags = ["All"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP001_01", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.20f }]
        }, "Increased Damage", "+20% increased Damage on any linked skill.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP002", Name = "loc.support.sup002.name", Description = "loc.support.sup002.desc",
            RequiredTags = ["Fire"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP002_01", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Fire", Value = 0.50f }]
        }, "Increased Fire Damage", "+50% increased Fire Damage for Fire skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP003", Name = "loc.support.sup003.name", Description = "loc.support.sup003.desc",
            RequiredTags = ["Cold"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP003_01", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Cold", Value = 0.50f }]
        }, "Increased Cold Damage", "+50% increased Cold Damage for Cold skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP004", Name = "loc.support.sup004.name", Description = "loc.support.sup004.desc",
            RequiredTags = ["Lightning"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP004_01", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Lightning", Value = 0.50f }]
        }, "Increased Lightning Damage", "+50% increased Lightning Damage for Lightning skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP005", Name = "loc.support.sup005.name", Description = "loc.support.sup005.desc",
            RequiredTags = ["Acid"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP005_01", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Acid", Value = 0.50f }]
        }, "Increased Acid Damage", "+50% increased Acid Damage for Acid skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP006", Name = "loc.support.sup006.name", Description = "loc.support.sup006.desc",
            RequiredTags = ["Chaos"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP006_01", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Chaos", Value = 0.50f }]
        }, "Increased Chaos Damage", "+50% increased Chaos Damage for Chaos skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP007", Name = "loc.support.sup007.name", Description = "loc.support.sup007.desc",
            RequiredTags = ["All"], ExcludedTags = ["Summon"],
            Modifiers = [new Modifier { Id = "MOD_SUP007_01", Type = ModifierType.CriticalMultiplier, Mode = ModifierMode.Added, AppliesTo = "All", Value = 0.25f }]
        }, "Critical Multiplier", "+25% Critical Strike Multiplier for non-summon skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP008", Name = "loc.support.sup008.name", Description = "loc.support.sup008.desc",
            RequiredTags = ["All"], ExcludedTags = ["Summon"],
            Modifiers = [new Modifier { Id = "MOD_SUP008_01", Type = ModifierType.CriticalChance, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.05f }]
        }, "Critical Chance", "+5% Critical Strike Chance for non-summon skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP009", Name = "loc.support.sup009.name", Description = "loc.support.sup009.desc",
            RequiredTags = ["All"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP009_01", Type = ModifierType.CooldownReduction, Mode = ModifierMode.Reduced, AppliesTo = "All", Value = 0.10f }]
        }, "Cooldown Reduction", "10% Cooldown Reduction on linked skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP010", Name = "loc.support.sup010.name", Description = "loc.support.sup010.desc",
            RequiredTags = ["All"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP010_01", Type = ModifierType.ResourceCost, Mode = ModifierMode.Reduced, AppliesTo = "Mana", Value = 0.10f }]
        }, "Reduced Resource Cost", "10% Reduced Mana Cost on linked skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP011", Name = "loc.support.sup011.name", Description = "loc.support.sup011.desc",
            RequiredTags = ["Area"], ExcludedTags = [],
            Modifiers = [new Modifier { Id = "MOD_SUP011_01", Type = ModifierType.AreaOfEffect, Mode = ModifierMode.Increased, AppliesTo = "Area", Value = 0.30f }]
        }, "Increased Area of Effect", "+30% Area Radius on linked Area skills.");

        AddSupport(reg, new SupportData
        {
            Id = "SUP012", Name = "loc.support.sup012.name", Description = "loc.support.sup012.desc",
            RequiredTags = ["All"], ExcludedTags = [], ExecutionBehavior = "OnHit",
            Modifiers = [new Modifier { Id = "MOD_SUP012_01", Type = ModifierType.ResistancePenetration, Mode = ModifierMode.Added, AppliesTo = "All", Value = 10.0f }]
        }, "Reduced Enemy Resistance", "Hits penetrate 10% of enemy resistance across all damage types.");
    }

    private static void AddStatus(ContentRegistry reg, StatusEffectDefinition def, string enName)
    {
        reg.StatusEffects[def.Id] = def;
        Loc.Register(def.Name, enName);
    }

    private static void AddSkill(ContentRegistry reg, SkillData s, string enName, string enDesc)
    {
        reg.Skills[s.Id] = s;
        Loc.Register(s.Name, enName);
        Loc.Register(s.Description, enDesc);
    }

    private static void AddSupport(ContentRegistry reg, SupportData s, string enName, string enDesc)
    {
        reg.Supports[s.Id] = s;
        Loc.Register(s.Name, enName);
        Loc.Register(s.Description, enDesc);
    }

    private static Modifier Mod(string id, ModifierType type, ModifierMode mode, string appliesTo, float value)
        => new() { Id = $"MOD_{id}", Type = type, Mode = mode, AppliesTo = appliesTo, Value = value };
}

/// <summary>
/// Wave 2 original Physical Attack skills (`SKL011` Iron Cleave, `SKL012` Shatter Thrust).
/// Shipped through the runtime `data/Skills` catalog; kept out of the strict 10-skill Vertical Slice ledger (`D-N01`).
/// </summary>
public static class PhysicalAttackSkillCatalog
{
    public const string IronCleaveId = "SKL011";
    public const string ShatterThrustId = "SKL012";

    public static IReadOnlyList<SkillData> Create() =>
    [
        new SkillData
        {
            Id = IronCleaveId, Name = "loc.skill.skl011.name", Description = "loc.skill.skl011.desc",
            Tags = ["Physical", "Attack", "Melee", "Area"], RequiredLevel = 3,
            BaseDamage = 12f, WeaponDamageMultiplier = 1.40f, DamageType = DamageType.Physical,
            ResourceCost = 8f, ResourceType = ResourceType.Mana, Cooldown = 1.2f, CastTime = 0.35f,
            Targeting = SkillTargeting.Cone, CastRangeMeters = 3.5f, AreaOfEffect = 3.0f, ConeAngleDegrees = 100f,
            Effects = [new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.Area, StatusId = "STE004", DamageType = DamageType.Physical, DurationSeconds = 6.0f, ApplyChance = 0.35f }],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "AttackSpeed"]
        },
        new SkillData
        {
            Id = ShatterThrustId, Name = "loc.skill.skl012.name", Description = "loc.skill.skl012.desc",
            Tags = ["Physical", "Attack", "Melee", "Single Target"], RequiredLevel = 5,
            BaseDamage = 18f, WeaponDamageMultiplier = 1.75f, DamageType = DamageType.Physical,
            ResourceCost = 10f, ResourceType = ResourceType.Mana, Cooldown = 2.0f, CastTime = 0.3f,
            Targeting = SkillTargeting.SingleTarget, CastRangeMeters = 4.0f, AreaOfEffect = 1.5f,
            Effects =
            [
                new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE007", DamageType = DamageType.Physical, DurationSeconds = 1.0f, ApplyChance = 0.25f },
                new SkillEffectDef { Kind = EffectKind.ApplyStatus, Target = EffectTarget.EventTarget, StatusId = "STE004", DamageType = DamageType.Physical, DurationSeconds = 5.0f, ApplyChance = 0.50f }
            ],
            SupportedModifiers = ["Damage", "ResourceCost", "Cooldown", "AttackSpeed"]
        }
    ];

    /// <summary>Registers SKL011/SKL012 plus English fallback strings (Vietnamese lives in `data/locales/vi.json`).</summary>
    public static void Populate(ContentRegistry reg)
    {
        foreach (var skill in Create())
        {
            reg.Skills[skill.Id] = skill;
        }

        Loc.Register("loc.skill.skl011.name", "Iron Cleave");
        Loc.Register("loc.skill.skl011.desc", "Heaves your weapon through a wide arc of raw physical force, scaling from weapon damage and opening bleeding wounds.");
        Loc.Register("loc.skill.skl012.name", "Shatter Thrust");
        Loc.Register("loc.skill.skl012.desc", "Drives a single crushing thrust that converts weapon weight into physical damage, staggering and bleeding the target.");
    }
}
