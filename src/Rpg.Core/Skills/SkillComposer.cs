using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.Skills;

/// <summary>
/// Validates skill-support tag compatibility (`07` §3.2, `17` §6.2, `00` D-T08)
/// and composes live tooltip/preview values (`17` §6.3, Test U7–U8).
/// </summary>
public static class SkillComposer
{
    public static SkillCompatibilityResult CheckCompatibility(SkillData skill, SupportData support)
    {
        foreach (var excluded in support.ExcludedTags)
        {
            if (skill.Tags.Contains(excluded, StringComparer.OrdinalIgnoreCase))
            {
                return new SkillCompatibilityResult(false, $"Incompatible: skill has excluded tag [{excluded}].", excluded);
            }
        }

        if (support.RequiredTags.Count == 0 ||
            support.RequiredTags.Contains("All", StringComparer.OrdinalIgnoreCase))
        {
            return new SkillCompatibilityResult(true);
        }

        foreach (var req in support.RequiredTags)
        {
            if (!skill.Tags.Contains(req, StringComparer.OrdinalIgnoreCase))
            {
                return new SkillCompatibilityResult(false, $"Incompatible: missing required tag [{req}].", req);
            }
        }

        return new SkillCompatibilityResult(true);
    }

    public static ComposedSkill Compose(
        SkillData skill,
        IReadOnlyList<SupportData> supports,
        ICombatant? caster = null,
        float weaponAverageDamage = 0f,
        FishboneSkillTree? fishboneTree = null,
        IReadOnlyList<ItemComponentData>? socketedGems = null)
    {
        var activeSupports = new List<SupportData>(Math.Min(RuntimeConfig.MaxSkillSockets, supports.Count));
        var combinedMods = new List<Modifier>();

        foreach (var sup in supports)
        {
            if (activeSupports.Count >= RuntimeConfig.MaxSkillSockets) break;
            if (!CheckCompatibility(skill, sup).IsCompatible) continue;
            activeSupports.Add(sup);
            combinedMods.AddRange(sup.Modifiers);
        }

        SkillMutationSummary? mutation = null;
        if (fishboneTree != null)
        {
            mutation = fishboneTree.BuildSkillMutation(skill.Id, socketedGems);
        }
        else if (socketedGems is { Count: > 0 })
        {
            mutation = FishboneSkillTree.BuildGemOnlyMutation(skill.Id, socketedGems);
        }

        if (mutation != null && mutation.Modifiers.Count > 0)
        {
            combinedMods.AddRange(mutation.Modifiers);
        }

        // Compute effective resource cost, cooldown, cast time, AoE, projectiles, pierce, & conversion.
        var allMods = new List<Modifier>(combinedMods.Count + (caster?.GetActiveModifiers().Count ?? 0));
        if (caster != null) allMods.AddRange(caster.GetActiveModifiers());
        allMods.AddRange(combinedMods);

        float costMult = MathF.Max(0.1f, ModifierEngine.Aggregate(1f, combinedMods, ModifierType.ResourceCost, "Mana", "ResourceCost", "All"));
        if (caster is Combatant cc)
        {
            costMult = MathF.Max(0.1f, ModifierEngine.Aggregate(1f, allMods, ModifierType.ResourceCost, "Mana", "ResourceCost", "All"));
        }
        float effectiveCost = MathF.Round(skill.ResourceCost * costMult, 2);

        float supCdr = mutation?.CooldownReductionPercent ?? 0f;
        foreach (var m in allMods)
        {
            if (m.Type != ModifierType.CooldownReduction) continue;
            if (!ModifierEngine.MatchesCategory(m.AppliesTo, ["Cooldown", "All", skill.Id])) continue;
            supCdr += m.Mode == ModifierMode.Less ? -MathF.Abs(m.Value) : MathF.Abs(m.Value);
        }
        float cdrFactor = Math.Clamp(1f - Math.Clamp(supCdr, 0f, 0.75f), 0.25f, 1.0f);
        float effectiveCooldown = MathF.Round(skill.Cooldown * cdrFactor, 3);

        bool isSpell = skill.Tags.Contains("Spell", StringComparer.OrdinalIgnoreCase);
        float speedMult = isSpell
            ? MathF.Max(0.1f, ModifierEngine.Aggregate(1f, allMods, ModifierType.SpellSpeed, "Spell", "All"))
            : MathF.Max(0.1f, ModifierEngine.Aggregate(1f, allMods, ModifierType.AttackSpeed, "Attack", "All"));
        float effectiveCastTime = skill.CastTime > 0f ? MathF.Round(skill.CastTime / speedMult, 3) : 0f;

        float aoeMult = 1f;
        foreach (var mod in combinedMods)
        {
            if (mod.Type != ModifierType.AreaOfEffect) continue;
            if (!mod.AppliesTo.Equals("Area", StringComparison.OrdinalIgnoreCase)) continue;
            if (mod.Mode == ModifierMode.Increased) aoeMult += mod.Value;
            else if (mod.Mode == ModifierMode.Reduced) aoeMult -= mod.Value;
        }
        aoeMult = MathF.Max(0f, aoeMult);
        float effectiveAoe = Math.Clamp((skill.AreaOfEffect + (mutation?.AreaRadiusBonus ?? 0f)) * aoeMult, 0.5f, RuntimeConfig.MaxEffectiveAoeMeters);
        int effectiveProj = Math.Clamp(skill.ProjectileCount + (mutation?.AddedProjectiles ?? 0), 1, RuntimeConfig.MaxEffectiveProjectileCount);
        int effectivePierce = Math.Clamp(skill.PierceCount + (mutation?.AddedPierceCount ?? 0), 0, RuntimeConfig.MaxEffectivePierceCount);
        DamageType effectiveDamageType = mutation?.ConvertedDamageType ?? skill.DamageType;

        // Live preview DPS (`17` §6.3, Test U8)
        float previewHitDamage = CalculatePreviewHitDamage(skill, combinedMods, caster, weaponAverageDamage, effectiveDamageType);
        float cycleTime = MathF.Max(0.25f, MathF.Max(effectiveCooldown, effectiveCastTime > 0f ? effectiveCastTime : 0.6f));
        // Extra projectiles expand the multi-target cap; they do not add single-target DPS.
        float previewDps = (previewHitDamage * Math.Max(1, skill.MultihitCount)) / cycleTime;

        return new ComposedSkill
        {
            BaseSkill = skill,
            Supports = activeSupports,
            CombinedModifiers = combinedMods,
            EffectiveResourceCost = effectiveCost,
            EffectiveCooldown = effectiveCooldown,
            EffectiveCastTime = effectiveCastTime,
            EffectiveAreaOfEffect = effectiveAoe,
            EffectiveProjectileCount = effectiveProj,
            EffectivePierceCount = effectivePierce,
            EffectiveDamageType = effectiveDamageType,
            AllocatedFishboneRanks = mutation?.AllocatedRanks ?? 0,
            ActiveGemSocketCount = mutation?.ActiveSocketedGemCount ?? 0,
            PreviewEstimatedDps = MathF.Round(previewDps, 2)
        };
    }

    public static float CalculatePreviewHitDamage(
        SkillData skill,
        IReadOnlyList<Modifier> supportModifiers,
        ICombatant? caster = null,
        float weaponAverageDamage = 0f,
        DamageType? overrideDamageType = null)
    {
        bool isAttack = skill.Tags.Contains("Attack", StringComparer.OrdinalIgnoreCase);
        float baseHit = skill.BaseDamage + (isAttack ? weaponAverageDamage * skill.WeaponDamageMultiplier : 0f);
        if (baseHit <= 0f) return 0f;

        var dummyAttacker = caster as Combatant ?? new Combatant("Preview", CombatantKind.Player);
        var dummyDefender = new Combatant("TargetDummy", CombatantKind.NormalMonster);
        var req = new HitRequest
        {
            BaseDamage = baseHit,
            DamageType = overrideDamageType ?? skill.DamageType,
            IsAttack = false, // deterministic expected value without miss variance for tooltip preview
            IsSpell = skill.Tags.Contains("Spell", StringComparer.OrdinalIgnoreCase),
            IsArea = skill.Tags.Contains("Area", StringComparer.OrdinalIgnoreCase),
            Tags = skill.Tags,
            ExtraModifiers = supportModifiers
        };

        var previewAttacker = new Combatant("PreviewEval", dummyAttacker.Kind, dummyAttacker.Level)
        {
            Attributes = dummyAttacker.Attributes,
            BaseCritChance = 0f
        };
        var extra = new List<Modifier>(dummyAttacker.GetActiveModifiers().Count + supportModifiers.Count);
        extra.AddRange(dummyAttacker.GetActiveModifiers());
        extra.AddRange(supportModifiers);
        previewAttacker.SetInnateModifiers(extra);

        float avgCritFactor = 1f + (dummyAttacker.CritChance / 100f) * MathF.Max(0f, dummyAttacker.CritMultiplier - 1f);
        var res = DamagePipeline.CalculateHit(previewAttacker, dummyDefender, req with { ExtraModifiers = [] }, new SeededRng(1));
        return res.FinalDamage * avgCritFactor;
    }
}
