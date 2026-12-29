using System.Globalization;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.Items;

public sealed record TooltipSubMessage(
    string MessageKey,
    IReadOnlyList<TooltipMessageArg>? Args = null);

public sealed record TooltipMessageArg(
    string Value,
    string? Key = null,
    IReadOnlyList<TooltipSubMessage>? Items = null);

public sealed record TooltipLine(
    string Text,
    string ColorHex,
    string ModeLabel = "",
    string Section = "Explicit",
    string? AffixSlot = null,
    string? AffixName = null,
    int? Tier = null,
    string? Scope = null,
    string? RollRange = null,
    bool IsAugmented = false,
    string? MessageKey = null,
    IReadOnlyList<TooltipMessageArg>? MessageArgs = null);

public sealed record ItemTooltipModel
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string RarityTag { get; init; } = string.Empty;
    public IReadOnlyList<TooltipLine> Lines { get; init; } = [];
    public IReadOnlyList<TooltipLine> CompareDiffLines { get; init; } = [];
    public string FlavorText { get; init; } = string.Empty;
}

/// <summary>
/// Single authoritative tooltip formatter inside Core (`17` §7, Test U1).
/// Emits clean natural modifier strings plus structured metadata for advanced detail toggles.
/// </summary>
public static class TooltipBuilder
{
    public static ItemTooltipModel BuildItemTooltip(
        ItemInstance item,
        ItemInstance? currentlyEquippedInSlot = null,
        Combatant? character = null,
        IReadOnlyDictionary<string, AffixData>? affixCatalog = null)
    {
        var local = item.GetResolvedLocalStats();
        var lines = new List<TooltipLine>();

        if (item.BaseItem.MaxDamage > 0)
        {
            bool weaponAugmented =
                MathF.Abs(local.MinDmg - item.BaseItem.MinDamage) > 0.05f ||
                MathF.Abs(local.MaxDmg - item.BaseItem.MaxDamage) > 0.05f ||
                MathF.Abs(local.Aps - item.BaseItem.AttackSpeed) > 0.005f;
            string minStr = $"{local.MinDmg:F0}";
            string maxStr = $"{local.MaxDmg:F0}";
            string apsStr = $"{local.Aps:F2}";
            string critStr = $"{item.BaseItem.CritChance:F1}";
            lines.Add(new TooltipLine(
                $"Damage: {minStr}–{maxStr}  ·  APS: {apsStr}  ·  Crit: {critStr}%",
                weaponAugmented ? "#60a5fa" : "#e2e8f0",
                Section: "Base",
                IsAugmented: weaponAugmented,
                MessageKey: "tip.base.weapon",
                MessageArgs: [new(minStr), new(maxStr), new(apsStr), new(critStr)]));
        }

        if (local.Armour > 0 || local.Evasion > 0 || local.EnergyShield > 0)
        {
            var defenseParts = new List<string>(3);
            var defenseItems = new List<TooltipSubMessage>(3);
            if (local.Armour > 0)
            {
                defenseParts.Add($"Armour: {local.Armour}");
                defenseItems.Add(new TooltipSubMessage("tip.base.stat_pair", [new("Armour", "loc.stat.armour"), new(local.Armour.ToString())]));
            }
            if (local.Evasion > 0)
            {
                defenseParts.Add($"Evasion: {local.Evasion}");
                defenseItems.Add(new TooltipSubMessage("tip.base.stat_pair", [new("Evasion", "loc.stat.evasion"), new(local.Evasion.ToString())]));
            }
            if (local.EnergyShield > 0)
            {
                defenseParts.Add($"Energy Shield: {local.EnergyShield}");
                defenseItems.Add(new TooltipSubMessage("tip.base.stat_pair", [new("Energy Shield", "loc.stat.energy_shield"), new(local.EnergyShield.ToString())]));
            }
            bool defAugmented =
                local.Armour > item.BaseItem.Armour ||
                local.Evasion > item.BaseItem.Evasion ||
                local.EnergyShield > item.BaseItem.EnergyShield;
            string joinedDef = string.Join("  ·  ", defenseParts);
            lines.Add(new TooltipLine(
                joinedDef,
                defAugmented ? "#60a5fa" : "#cbd5e1",
                Section: "Base",
                IsAugmented: defAugmented,
                MessageKey: "tip.base.defense",
                MessageArgs: [new(joinedDef, Items: defenseItems)]));
        }

        foreach (var imp in item.BaseItem.ImplicitModifiers)
        {
            lines.Add(FormatModifierLine(imp, "Implicit", affixSlot: "Implicit"));
        }

        foreach (var miMod in item.MonsterInfrequentModifiers)
        {
            lines.Add(FormatModifierLine(miMod, "MI", affixSlot: "Relic"));
        }

        foreach (var afx in item.Prefixes.Concat(item.Suffixes))
        {
            string? rollRange = ResolveRollRange(afx, affixCatalog);
            lines.Add(FormatModifierLine(
                afx.Modifier,
                "Explicit",
                affixSlot: afx.Slot.ToString(),
                affixName: afx.DisplayName,
                tier: afx.TierNumber,
                scope: afx.Scope.ToString(),
                rollRange: rollRange));
        }

        foreach (var uniMod in item.UniqueModifiers)
        {
            lines.Add(FormatModifierLine(uniMod, "Unique", affixSlot: "Unique"));
        }

        if (!string.IsNullOrWhiteSpace(item.AttachedComponentId))
        {
            string compName = item.AttachedComponentName ?? item.AttachedComponentId;
            string compKey = $"loc.cmp.{item.AttachedComponentId.ToLowerInvariant()}.name";
            lines.Add(new TooltipLine(
                $"Component: {compName}",
                "#34d399",
                Section: "Component",
                AffixSlot: "Component",
                MessageKey: "tip.comp.header",
                MessageArgs: [new(compName, compKey)]));
            lines.Add(new TooltipLine(
                "[Gem Socket: Mutates Core Skills (SKL001/004/006)]",
                "#38bdf8",
                Section: "Component",
                AffixSlot: "Component",
                MessageKey: "tip.comp.gem_socket"));
            foreach (var cmpMod in item.ComponentModifiers)
            {
                lines.Add(FormatModifierLine(cmpMod, "Component", affixSlot: "Component"));
            }
        }

        var reqParts = new List<string>(4) { $"Lv. {item.BaseItem.RequiredLevel}" };
        var reqItems = new List<TooltipSubMessage>(4)
        {
            new("tip.req.level", [new(item.BaseItem.RequiredLevel.ToString())])
        };
        if (item.BaseItem.RequiredStrength > 0)
        {
            reqParts.Add($"{item.BaseItem.RequiredStrength} STR");
            reqItems.Add(new("tip.req.str", [new(item.BaseItem.RequiredStrength.ToString())]));
        }
        if (item.BaseItem.RequiredDexterity > 0)
        {
            reqParts.Add($"{item.BaseItem.RequiredDexterity} DEX");
            reqItems.Add(new("tip.req.dex", [new(item.BaseItem.RequiredDexterity.ToString())]));
        }
        if (item.BaseItem.RequiredIntelligence > 0)
        {
            reqParts.Add($"{item.BaseItem.RequiredIntelligence} INT");
            reqItems.Add(new("tip.req.int", [new(item.BaseItem.RequiredIntelligence.ToString())]));
        }
        string reqJoined = string.Join(", ", reqParts);
        lines.Add(new TooltipLine(
            $"Requires {reqJoined}",
            "#94a3b8",
            Section: "Requirement",
            MessageKey: "tip.req.line",
            MessageArgs: [new(reqJoined, Items: reqItems)]));

        string flavorText = (item.Rarity == ItemRarity.Unique || item.IsMonsterInfrequent) ? item.FlavorText : string.Empty;
        if (!string.IsNullOrWhiteSpace(flavorText))
        {
            lines.Add(new TooltipLine(flavorText, "#b2a89a", Section: "Flavor"));
        }

        var diffLines = new List<TooltipLine>();
        if (currentlyEquippedInSlot != null && character != null &&
            !ReferenceEquals(currentlyEquippedInSlot, item) &&
            currentlyEquippedInSlot.InstanceId != item.InstanceId)
        {
            var currentLocal = currentlyEquippedInSlot.GetResolvedLocalStats();
            float newFlatHp = item.GetCharacterModifiers().Where(m => m.Type == ModifierType.Health && m.Mode == ModifierMode.Added).Sum(m => m.Value);
            float oldFlatHp = currentlyEquippedInSlot.GetCharacterModifiers().Where(m => m.Type == ModifierType.Health && m.Mode == ModifierMode.Added).Sum(m => m.Value);
            float hpDelta = newFlatHp - oldFlatHp;
            if (MathF.Abs(hpDelta) >= 0.5f)
            {
                string deltaStr = $"{(hpDelta >= 0 ? "+" : "")}{hpDelta:F0}";
                diffLines.Add(new TooltipLine(
                    $"Health: {deltaStr}",
                    hpDelta >= 0 ? "#22c55e" : "#ef4444",
                    Section: "Compare",
                    MessageKey: "tip.compare.health",
                    MessageArgs: [new(deltaStr)]));
            }

            if (item.BaseItem.MaxDamage > 0 && currentlyEquippedInSlot.BaseItem.MaxDamage > 0)
            {
                float dmgDelta = ((local.MinDmg + local.MaxDmg) * 0.5f * local.Aps) - ((currentLocal.MinDmg + currentLocal.MaxDmg) * 0.5f * currentLocal.Aps);
                if (MathF.Abs(dmgDelta) >= 0.05f)
                {
                    string dpsStr = $"{(dmgDelta >= 0 ? "+" : "")}{dmgDelta:F1}";
                    diffLines.Add(new TooltipLine(
                        $"Weapon DPS: {dpsStr}",
                        dmgDelta >= 0 ? "#22c55e" : "#ef4444",
                        Section: "Compare",
                        MessageKey: "tip.compare.weapon_dps",
                        MessageArgs: [new(dpsStr)]));
                }
            }
        }

        string rarityTag = $"[{item.Rarity}]";
        if (item.IsMonsterInfrequent)
            rarityTag += " [MI]";
        if (!string.IsNullOrWhiteSpace(item.AttachedComponentId))
            rarityTag += " [+Component]";

        return new ItemTooltipModel
        {
            Title = item.DisplayName,
            Subtitle = $"{Loc.Key(item.BaseItem.Name)}  ·  ilvl {item.ItemLevel}",
            RarityTag = rarityTag,
            Lines = lines,
            CompareDiffLines = diffLines,
            FlavorText = flavorText
        };
    }

    private static string? ResolveRollRange(RolledAffixInstance afx, IReadOnlyDictionary<string, AffixData>? affixCatalog)
    {
        if (affixCatalog == null || string.IsNullOrWhiteSpace(afx.AffixId)) return null;
        if (!affixCatalog.TryGetValue(afx.AffixId, out var data)) return null;
        var tier = data.Tiers.FirstOrDefault(t => t.TierNumber == afx.TierNumber);
        if (tier == null) return null;

        bool isRatioPercent = IsRatioScaled(afx.Modifier.Type, afx.Modifier.Mode, tier.Max);
        bool isFlatPercent = !isRatioPercent && IsPercentPointStat(afx.Modifier.Type);
        float minVal = isRatioPercent ? tier.Min * 100f : tier.Min;
        float maxVal = isRatioPercent ? tier.Max * 100f : tier.Max;
        string suffix = (isRatioPercent || isFlatPercent) ? "%" : string.Empty;
        return $"{FormatNumber(minVal)}–{FormatNumber(maxVal)}{suffix}";
    }

    private static TooltipLine FormatModifierLine(
        Modifier mod,
        string section,
        string? affixSlot = null,
        string? affixName = null,
        int? tier = null,
        string? scope = null,
        string? rollRange = null)
    {
        if (string.IsNullOrWhiteSpace(mod.AppliesTo) && mod.Value == 0f)
        {
            return new TooltipLine("invalid modifier", "#6b7280", "Invalid", Section: section, AffixSlot: affixSlot, MessageKey: "tip.mod.invalid");
        }

        string color = mod.Mode switch
        {
            ModifierMode.Added => "#ede7db",
            ModifierMode.Increased => "#f97316",
            ModifierMode.More => "#22d3ee",
            ModifierMode.Reduced => "#f59e0b",
            ModifierMode.Less => "#c084fc",
            _ => "#e2e8f0"
        };

        string text = FormatNaturalModifierText(mod);
        var (msgKey, msgArgs) = BuildModifierMessage(mod);
        return new TooltipLine(
            text,
            color,
            mod.Mode.ToString(),
            Section: section,
            AffixSlot: affixSlot,
            AffixName: affixName,
            Tier: tier,
            Scope: scope,
            RollRange: rollRange,
            IsAugmented: string.Equals(scope, "Local", StringComparison.OrdinalIgnoreCase),
            MessageKey: msgKey,
            MessageArgs: msgArgs);
    }

    public static (string MessageKey, IReadOnlyList<TooltipMessageArg> Args) BuildModifierMessage(Modifier mod)
    {
        string target = NormalizeTargetLabel(mod.AppliesTo);
        string? targetKey = ResolveTargetDamageKey(target);
        bool ratioPct = IsRatioScaled(mod.Type, mod.Mode, mod.Value);
        string num = FormatNumber(ratioPct ? mod.Value * 100f : mod.Value);
        string signed = mod.Value >= 0f ? $"+{num}" : num;

        if (mod.Mode is ModifierMode.Increased or ModifierMode.Reduced or ModifierMode.More or ModifierMode.Less)
        {
            string absNum = FormatNumber(MathF.Abs(mod.Value) * 100f);
            string modeSlug = mod.Mode.ToString().ToLowerInvariant();
            if (mod.Type == ModifierType.DamageMultiplier)
            {
                return string.IsNullOrEmpty(target)
                    ? ($"tip.mod.{modeSlug}", [new(absNum), new("Damage", "loc.stat.damage")])
                    : ($"tip.mod.{modeSlug}_dmg_type", [new(absNum), new(target, targetKey)]);
            }
            var (statFallback, statKey) = ResolveStatLabelAndKey(mod.Type, isPercentMode: true);
            return ($"tip.mod.{modeSlug}", [new(absNum), new(statFallback, statKey)]);
        }

        if (ratioPct)
        {
            return mod.Type switch
            {
                ModifierType.CriticalMultiplier => ("tip.mod.added_pct_stat", [new(signed), new("Critical Strike Multiplier", "loc.stat.crit_mult")]),
                ModifierType.DamageConversion => string.IsNullOrEmpty(target)
                    ? ("tip.mod.convert_all", [new(num)])
                    : ("tip.mod.convert_type", [new(num), new(target, targetKey)]),
                ModifierType.CooldownReduction => ("tip.mod.cdr", [new(num)]),
                ModifierType.ResourceCost => ("tip.mod.added_pct_stat", [new(signed), new("Resource Cost", "loc.stat.resource_cost")]),
                _ => ("tip.mod.added_pct_plain", [new(signed), new(HumanizePascal(mod.Type.ToString()), ResolveStatLabelAndKey(mod.Type, false).Key)])
            };
        }

        if (mod.Type == ModifierType.ResistancePenetration)
        {
            return string.IsNullOrEmpty(target)
                ? ("tip.mod.pen_all", [new(signed)])
                : ("tip.mod.pen_type", [new(signed), new(target, targetKey)]);
        }

        if (mod.Type == ModifierType.DamageAdded)
        {
            return string.IsNullOrEmpty(target)
                ? ("tip.mod.added_stat", [new(signed), new("Damage", "loc.stat.damage")])
                : ("tip.mod.added_dmg_type", [new(signed), new(target, targetKey)]);
        }

        if (mod.Type == ModifierType.CooldownReduction)
            return ("tip.mod.cdr", [new(num)]);

        if (mod.Type is ModifierType.BlockChance or ModifierType.BlockEffectiveness or ModifierType.AttackSpeed or ModifierType.SpellSpeed)
        {
            var (stLabel, stKey) = ResolveStatLabelAndKey(mod.Type, isPercentMode: false);
            return ("tip.mod.added_pct_plain", [new(signed), new(stLabel, stKey)]);
        }

        if (mod.Type is ModifierType.CriticalChance or ModifierType.PhysicalResistance or ModifierType.FireResistance
            or ModifierType.ColdResistance or ModifierType.LightningResistance or ModifierType.AcidResistance
            or ModifierType.ChaosResistance or ModifierType.AllElementalResistance)
        {
            var (stLabel, stKey) = ResolveStatLabelAndKey(mod.Type, isPercentMode: false);
            return ("tip.mod.added_pct_stat", [new(signed), new(stLabel, stKey)]);
        }

        var (fallbackLabel, fallbackKey) = ResolveStatLabelAndKey(mod.Type, isPercentMode: false);
        return ("tip.mod.added_stat", [new(signed), new(fallbackLabel, fallbackKey)]);
    }

    private static (string Label, string Key) ResolveStatLabelAndKey(ModifierType type, bool isPercentMode) => type switch
    {
        ModifierType.DamageMultiplier or ModifierType.DamageAdded => ("Damage", "loc.stat.damage"),
        ModifierType.AttackSpeed => ("Attack Speed", "loc.stat.attack_speed"),
        ModifierType.SpellSpeed => ("Cast Speed", "loc.stat.cast_speed"),
        ModifierType.Health => ("Maximum Health", "loc.stat.health"),
        ModifierType.Mana => ("Maximum Mana", "loc.stat.mana"),
        ModifierType.EnergyShield => ("Energy Shield", "loc.stat.energy_shield"),
        ModifierType.Evasion => ("Evasion", "loc.stat.evasion"),
        ModifierType.Accuracy => ("Accuracy", "loc.stat.accuracy"),
        ModifierType.Strength => ("Strength", "loc.stat.strength"),
        ModifierType.Dexterity => ("Dexterity", "loc.stat.dexterity"),
        ModifierType.Intelligence => ("Intelligence", "loc.stat.intelligence"),
        ModifierType.BlockChance => ("Chance to Block", "loc.stat.block_chance"),
        ModifierType.BlockEffectiveness => ("Block Effectiveness", "loc.stat.block_effectiveness"),
        ModifierType.CriticalChance => ("Critical Strike Chance", "loc.stat.crit_chance"),
        ModifierType.CriticalMultiplier => ("Critical Strike Multiplier", "loc.stat.crit_mult"),
        ModifierType.DamageOverTime => ("Damage over Time", "loc.stat.dot_damage"),
        ModifierType.DamageOverTimeMultiplier => ("Damage over Time Multiplier", "loc.stat.dot_mult"),
        ModifierType.ResourceCost => ("Resource Cost", "loc.stat.resource_cost"),
        ModifierType.CooldownReduction => isPercentMode ? ("Cooldown Recovery", "loc.stat.cooldown_recovery") : ("Cooldown Reduction", "loc.stat.cooldown_reduction"),
        ModifierType.PhysicalResistance => ("Physical Resistance", "loc.stat.phys_res"),
        ModifierType.FireResistance => ("Fire Resistance", "loc.stat.fire_res"),
        ModifierType.ColdResistance => ("Cold Resistance", "loc.stat.cold_res"),
        ModifierType.LightningResistance => ("Lightning Resistance", "loc.stat.light_res"),
        ModifierType.AcidResistance => ("Acid Resistance", "loc.stat.acid_res"),
        ModifierType.ChaosResistance => ("Chaos Resistance", "loc.stat.chaos_res"),
        ModifierType.AllElementalResistance => ("All Elemental Resistances", "loc.stat.all_ele_res"),
        ModifierType.ResistancePenetration => ("Resistance Penetration", "loc.stat.res_pen"),
        _ => (HumanizePascal(type.ToString()), $"loc.stat.{type.ToString().ToLowerInvariant()}")
    };

    private static string? ResolveTargetDamageKey(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        return target.Trim().ToLowerInvariant() switch
        {
            "physical" => "loc.dmg.physical",
            "fire" => "loc.dmg.fire",
            "cold" => "loc.dmg.cold",
            "lightning" => "loc.dmg.lightning",
            "acid" => "loc.dmg.acid",
            "chaos" => "loc.dmg.chaos",
            "elemental" => "loc.dmg.elemental",
            "bleed" => "loc.dmg.bleed",
            "poison" => "loc.dmg.poison",
            "burn" => "loc.dmg.burn",
            _ => null
        };
    }

    private static string FormatNaturalModifierText(Modifier mod)
    {
        string target = NormalizeTargetLabel(mod.AppliesTo);
        bool ratioPct = IsRatioScaled(mod.Type, mod.Mode, mod.Value);
        string num = FormatNumber(ratioPct ? mod.Value * 100f : mod.Value);
        string signed = mod.Value >= 0f ? $"+{num}" : num;

        if (mod.Mode is ModifierMode.Increased or ModifierMode.Reduced or ModifierMode.More or ModifierMode.Less)
        {
            string absNum = FormatNumber(MathF.Abs(mod.Value) * 100f);
            string verb = mod.Mode.ToString();
            return mod.Type switch
            {
                ModifierType.DamageMultiplier => string.IsNullOrEmpty(target)
                    ? $"{absNum}% {verb} Damage"
                    : $"{absNum}% {verb} {target} Damage",
                ModifierType.AttackSpeed => $"{absNum}% {verb} Attack Speed",
                ModifierType.SpellSpeed => $"{absNum}% {verb} Cast Speed",
                ModifierType.Health => $"{absNum}% {verb} Maximum Health",
                ModifierType.Mana => $"{absNum}% {verb} Maximum Mana",
                ModifierType.EnergyShield => $"{absNum}% {verb} Energy Shield",
                ModifierType.Evasion => $"{absNum}% {verb} Evasion",
                ModifierType.CriticalChance => $"{absNum}% {verb} Critical Strike Chance",
                ModifierType.CriticalMultiplier => $"{absNum}% {verb} Critical Strike Multiplier",
                ModifierType.DamageOverTime => $"{absNum}% {verb} Damage over Time",
                ModifierType.DamageOverTimeMultiplier => $"{absNum}% {verb} Damage over Time Multiplier",
                ModifierType.ResourceCost => $"{absNum}% {verb} Resource Cost",
                ModifierType.CooldownReduction => $"{absNum}% {verb} Cooldown Recovery",
                _ => $"{absNum}% {verb} {HumanizePascal(mod.Type.ToString())}"
            };
        }

        if (ratioPct)
        {
            return mod.Type switch
            {
                ModifierType.CriticalMultiplier => $"{signed}% to Critical Strike Multiplier",
                ModifierType.DamageConversion => string.IsNullOrEmpty(target)
                    ? $"{num}% Damage Converted"
                    : $"{num}% Damage Converted to {target}",
                ModifierType.CooldownReduction => $"{num}% Cooldown Reduction",
                ModifierType.ResourceCost => $"{signed}% to Resource Cost",
                _ => $"{signed}% {HumanizePascal(mod.Type.ToString())}"
            };
        }

        return mod.Type switch
        {
            ModifierType.Health => $"{signed} to Maximum Health",
            ModifierType.Mana => $"{signed} to Maximum Mana",
            ModifierType.EnergyShield => $"{signed} to Energy Shield",
            ModifierType.Evasion => $"{signed} to Evasion",
            ModifierType.Accuracy => $"{signed} to Accuracy",
            ModifierType.Strength => $"{signed} to Strength",
            ModifierType.Dexterity => $"{signed} to Dexterity",
            ModifierType.Intelligence => $"{signed} to Intelligence",
            ModifierType.BlockChance => $"{signed}% Chance to Block",
            ModifierType.BlockEffectiveness => $"{signed}% Block Effectiveness",
            ModifierType.CriticalChance => $"{signed}% to Critical Strike Chance",
            ModifierType.PhysicalResistance => $"{signed}% to Physical Resistance",
            ModifierType.FireResistance => $"{signed}% to Fire Resistance",
            ModifierType.ColdResistance => $"{signed}% to Cold Resistance",
            ModifierType.LightningResistance => $"{signed}% to Lightning Resistance",
            ModifierType.AcidResistance => $"{signed}% to Acid Resistance",
            ModifierType.ChaosResistance => $"{signed}% to Chaos Resistance",
            ModifierType.AllElementalResistance => $"{signed}% to All Elemental Resistances",
            ModifierType.ResistancePenetration => string.IsNullOrEmpty(target)
                ? $"{signed}% Resistance Penetration"
                : $"{signed}% {target} Resistance Penetration",
            ModifierType.DamageAdded => string.IsNullOrEmpty(target)
                ? $"{signed} to Damage"
                : $"{signed} to {target} Damage",
            ModifierType.AttackSpeed => $"{signed}% Attack Speed",
            ModifierType.SpellSpeed => $"{signed}% Cast Speed",
            ModifierType.CooldownReduction => $"{num}% Cooldown Reduction",
            _ => $"{signed} {HumanizePascal(mod.Type.ToString())}"
        };
    }

    private static bool IsRatioScaled(ModifierType type, ModifierMode mode, float value)
    {
        if (mode is ModifierMode.Increased or ModifierMode.Reduced or ModifierMode.More or ModifierMode.Less)
            return true;
        return type is ModifierType.CriticalMultiplier or ModifierType.DamageConversion or ModifierType.CooldownReduction or ModifierType.ResourceCost
            && MathF.Abs(value) <= 2.5f;
    }

    private static bool IsPercentPointStat(ModifierType type) => type is
        ModifierType.BlockChance or
        ModifierType.BlockEffectiveness or
        ModifierType.CriticalChance or
        ModifierType.PhysicalResistance or
        ModifierType.FireResistance or
        ModifierType.ColdResistance or
        ModifierType.LightningResistance or
        ModifierType.AcidResistance or
        ModifierType.ChaosResistance or
        ModifierType.AllElementalResistance or
        ModifierType.ResistancePenetration;

    private static string NormalizeTargetLabel(string? appliesTo)
    {
        if (string.IsNullOrWhiteSpace(appliesTo)) return string.Empty;
        string trimmed = appliesTo.Trim();
        if (trimmed.Equals("All", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Attack", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Spell", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Shield", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Global", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Local", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        return HumanizePascal(trimmed);
    }

    private static string HumanizePascal(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var chars = new List<char>(value.Length + 4) { value[0] };
        for (int i = 1; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsUpper(c) && !char.IsUpper(value[i - 1]) && value[i - 1] != ' ')
                chars.Add(' ');
            chars.Add(c);
        }
        return new string(chars.ToArray());
    }

    private static string FormatNumber(float value)
    {
        float rounded = MathF.Round(value);
        if (MathF.Abs(value - rounded) < 0.05f)
            return rounded.ToString("0", CultureInfo.InvariantCulture);
        return value.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
