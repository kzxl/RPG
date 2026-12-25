namespace Rpg.Core.Stats;

/// <summary>Canonical damage channels in conversion order (`11` §2.3, `06A` §3.2).</summary>
public enum DamageType
{
    Physical = 0,
    Lightning = 1,
    Cold = 2,
    Fire = 3,
    Acid = 4,
    Chaos = 5
}

/// <summary>Canonical modifier stacking modes (`11` §1.1, D-C03).</summary>
public enum ModifierMode
{
    Added,
    Increased,
    Reduced,
    More,
    Less
}

/// <summary>
/// Unified 29-value ModifierType enum matching `05` §8.1 and `11` §1.2.
/// </summary>
public enum ModifierType
{
    DamageMultiplier,
    DamageAdded,
    DamageConversion,
    ResistancePenetration,
    CriticalMultiplier,
    CriticalChance,
    AttackSpeed,
    SpellSpeed,
    Health,
    Mana,
    EnergyShield,
    Strength,
    Dexterity,
    Intelligence,
    PhysicalResistance,
    FireResistance,
    ColdResistance,
    LightningResistance,
    AcidResistance,
    ChaosResistance,
    AllElementalResistance,
    Evasion,
    Accuracy,
    BlockChance,
    BlockEffectiveness,
    ResourceCost,
    CooldownReduction,
    DamageOverTime,
    DamageOverTimeMultiplier,
    AreaOfEffect,
    LootRarity,
    AilmentChance,
    AilmentEffect
}

public enum CombatantKind
{
    Player,
    NormalMonster,
    EliteMonster,
    Boss
}

public enum ResourceType
{
    Mana,
    Energy,
    Life,
    None
}
