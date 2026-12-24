using Rpg.Core.Items;
using Rpg.Core.Stats;

namespace Rpg.Core.Skills;

/// <summary>
/// Free weapon-driven basic attack (`14` §1.3): cadence is the main hand's resolved APS and range is its base range.
/// Bows loose arrows, wands fire bolts, everything else (including unarmed) swings in melee.
/// Never part of the skill catalog, so it cannot drop as a gem or occupy a skill-bar slot.
/// </summary>
public static class BasicAttack
{
    public const int SlotIndex = 0;
    public const string MeleeId = "BASIC_MELEE";
    public const string ArrowId = "BASIC_ARROW";
    public const string BoltId = "BASIC_BOLT";

    private const float UnarmedAps = 1.2f;
    private const float UnarmedRangeMeters = 2.2f;
    private const float FlatDamage = 4f;

    public static bool IsBasicAttack(string skillId)
        => skillId is MeleeId or ArrowId or BoltId;

    public static SkillData For(ItemInstance? mainHand)
    {
        var baseItem = mainHand?.BaseItem;
        float aps = mainHand?.GetResolvedLocalStats().Aps ?? UnarmedAps;
        float cooldown = MathF.Round(1f / MathF.Max(0.25f, aps), 3);
        float range = baseItem is { RangeMeters: > 0f } ? baseItem.RangeMeters : UnarmedRangeMeters;

        return baseItem?.ItemClass switch
        {
            ItemClass.Bow => Ranged(ArrowId, range, cooldown, projectileSpeed: 26f),
            ItemClass.Wand => Ranged(BoltId, range, cooldown, projectileSpeed: 20f),
            _ => Melee(range, cooldown)
        };
    }

    private static SkillData Melee(float range, float cooldown) => new()
    {
        Id = MeleeId,
        Name = "loc.skill.basic_melee.name",
        Tags = ["Attack", "Melee", "Physical", "Single Target"],
        BaseDamage = FlatDamage,
        WeaponDamageMultiplier = 1f,
        DamageType = DamageType.Physical,
        Cooldown = cooldown,
        Targeting = SkillTargeting.SingleTarget,
        CastRangeMeters = range,
        AreaOfEffect = 1.2f
    };

    private static SkillData Ranged(string id, float range, float cooldown, float projectileSpeed) => new()
    {
        Id = id,
        Name = id == ArrowId ? "loc.skill.basic_arrow.name" : "loc.skill.basic_bolt.name",
        Tags = ["Attack", "Projectile", "Physical", "Single Target"],
        BaseDamage = FlatDamage,
        WeaponDamageMultiplier = 1f,
        DamageType = DamageType.Physical,
        Cooldown = cooldown,
        Targeting = SkillTargeting.Projectile,
        CastRangeMeters = range,
        ProjectileSpeed = projectileSpeed,
        AreaOfEffect = 1f
    };
}
