using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Content;

internal static partial class SliceCatalogItemsAndWorld
{
    public static void PopulateItems(ContentRegistry reg)
    {
        // 6 Weapon Bases (BASE001-BASE006 per D-I04 & 08 A.4)
        AddBase(reg, "BASE001", "Apprentice Wand", ItemSlot.MainHand, ItemClass.Wand, WeaponHands.OneHand, 8, 16, 1.35f, 7.0f, 12.0f, 0, 0, 12, 1, 0, 0, 0, 1, 3,
            [Mod("IMP_BASE001", ModifierType.SpellSpeed, ModifierMode.Increased, "Spell", 0.08f)], ["Weapon", "Wand", "Spell", "Caster"]);
        AddBase(reg, "BASE002", "Ashwood Staff", ItemSlot.MainHand, ItemClass.Staff, WeaponHands.TwoHand, 18, 34, 1.10f, 6.5f, 3.0f, 0, 0, 24, 1, 0, 0, 18, 2, 4,
            [Mod("IMP_BASE002", ModifierType.DamageMultiplier, ModifierMode.Increased, "All", 0.15f)], ["Weapon", "Staff", "Spell", "TwoHand"]);
        AddBase(reg, "BASE003", "Warden Shortsword", ItemSlot.MainHand, ItemClass.Sword, WeaponHands.OneHand, 14, 24, 1.30f, 5.5f, 2.5f, 0, 0, 0, 1, 12, 10, 0, 1, 3,
            [Mod("IMP_BASE003", ModifierType.Accuracy, ModifierMode.Added, "Accuracy", 25f)], ["Weapon", "Sword", "Attack", "Physical"]);
        AddBase(reg, "BASE004", "Fang Dagger", ItemSlot.MainHand, ItemClass.Dagger, WeaponHands.OneHand, 10, 20, 1.50f, 8.0f, 2.0f, 0, 0, 0, 1, 0, 14, 0, 1, 3,
            [Mod("IMP_BASE004", ModifierType.CriticalChance, ModifierMode.Added, "All", 4f)], ["Weapon", "Dagger", "Attack", "Acid", "Chaos"]);
        AddBase(reg, "BASE005", "Ashwood Longbow", ItemSlot.MainHand, ItemClass.Bow, WeaponHands.TwoHand, 16, 30, 1.25f, 6.0f, 14.0f, 0, 0, 0, 5, 0, 20, 0, 2, 4,
            [Mod("IMP_BASE005", ModifierType.Accuracy, ModifierMode.Added, "Accuracy", 40f)], ["Weapon", "Bow", "Attack", "Ranged"]);
        AddBase(reg, "BASE006", "Kite Shield", ItemSlot.OffHand, ItemClass.Shield, WeaponHands.OneHand, 0, 0, 1.0f, 0f, 0f, 60, 20, 20, 1, 14, 0, 0, 2, 3,
            [Mod("IMP_BASE006", ModifierType.BlockChance, ModifierMode.Added, "Shield", 20f), Mod("IMP_BASE006_BE", ModifierType.BlockEffectiveness, ModifierMode.Added, "Shield", 25f)], ["OffHand", "Shield", "Armour", "Defensive"]);

        // 12 Armor Bases (BASE007-BASE018: Helm, Chest, Gloves, Boots)
        AddBase(reg, "BASE007", "Ashen Cap", ItemSlot.Helm, ItemClass.Helm, WeaponHands.OneHand, 0, 0, 1, 0, 0, 18, 12, 8, 1, 0, 0, 0, 2, 2, [], ["Armour", "Helm", "Defensive"]);
        AddBase(reg, "BASE008", "Warden Greathelm", ItemSlot.Helm, ItemClass.Helm, WeaponHands.OneHand, 0, 0, 1, 0, 0, 52, 0, 16, 12, 26, 0, 0, 2, 2, [], ["Armour", "Helm", "Strength", "Defensive"]);
        AddBase(reg, "BASE009", "Cinder Circlet", ItemSlot.Helm, ItemClass.Helm, WeaponHands.OneHand, 0, 0, 1, 0, 0, 8, 18, 34, 15, 0, 0, 28, 2, 2, [], ["Armour", "Helm", "Caster", "Defensive"]);
        AddBase(reg, "BASE010", "Tattered Gambeson", ItemSlot.Chest, ItemClass.Chest, WeaponHands.OneHand, 0, 0, 1, 0, 0, 30, 28, 12, 1, 0, 0, 0, 2, 3, [], ["Armour", "Chest", "Defensive"]);
        AddBase(reg, "BASE011", "Rapt Vestment", ItemSlot.Chest, ItemClass.Chest, WeaponHands.OneHand, 0, 0, 1, 0, 0, 42, 35, 64, 18, 0, 0, 32, 2, 3, [], ["Armour", "Chest", "Caster", "Defensive"]);
        AddBase(reg, "BASE012", "Keep Brigandine", ItemSlot.Chest, ItemClass.Chest, WeaponHands.OneHand, 0, 0, 1, 0, 0, 110, 65, 22, 26, 36, 20, 0, 2, 3, [], ["Armour", "Chest", "Strength", "Defensive"]);
        AddBase(reg, "BASE013", "Leather Wraps", ItemSlot.Gloves, ItemClass.Gloves, WeaponHands.OneHand, 0, 0, 1, 0, 0, 12, 24, 6, 1, 0, 0, 0, 2, 2, [], ["Armour", "Gloves", "Attack", "Defensive"]);
        AddBase(reg, "BASE014", "Miasma Mitts", ItemSlot.Gloves, ItemClass.Gloves, WeaponHands.OneHand, 0, 0, 1, 0, 0, 18, 42, 22, 16, 0, 24, 18, 2, 2, [], ["Armour", "Gloves", "Acid", "Defensive"]);
        AddBase(reg, "BASE015", "Garrison Gauntlets", ItemSlot.Gloves, ItemClass.Gloves, WeaponHands.OneHand, 0, 0, 1, 0, 0, 44, 14, 10, 22, 28, 0, 0, 2, 2, [], ["Armour", "Gloves", "Strength", "Defensive"]);
        AddBase(reg, "BASE016", "Furrow Boots", ItemSlot.Boots, ItemClass.Boots, WeaponHands.OneHand, 0, 0, 1, 0, 0, 14, 24, 6, 1, 0, 0, 0, 2, 2, [], ["Armour", "Boots", "Defensive"]);
        AddBase(reg, "BASE017", "Stalker Greaves", ItemSlot.Boots, ItemClass.Boots, WeaponHands.OneHand, 0, 0, 1, 0, 0, 24, 55, 10, 14, 0, 24, 0, 2, 2, [], ["Armour", "Boots", "Evasion", "Defensive"]);
        AddBase(reg, "BASE018", "Synod Slippers", ItemSlot.Boots, ItemClass.Boots, WeaponHands.OneHand, 0, 0, 1, 0, 0, 12, 28, 38, 20, 0, 0, 28, 2, 2, [], ["Armour", "Boots", "Caster", "Defensive"]);

        // 12 Jewelry & OffHand/Quiver Bases (BASE019-BASE030)
        AddBase(reg, "BASE019", "Ashglass Charm", ItemSlot.Amulet, ItemClass.Amulet, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 10, 1, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE019", ModifierType.AllElementalResistance, ModifierMode.Added, "All", 4f)], ["Jewelry", "Amulet", "Defensive", "Caster"]);
        AddBase(reg, "BASE020", "Warden Talisman", ItemSlot.Amulet, ItemClass.Amulet, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 10, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE020", ModifierType.Health, ModifierMode.Added, "Health", 20f)], ["Jewelry", "Amulet", "Strength", "Attack"]);
        AddBase(reg, "BASE021", "Cinder Locket", ItemSlot.Amulet, ItemClass.Amulet, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 18, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE021", ModifierType.DamageMultiplier, ModifierMode.Increased, "Fire", 0.12f)], ["Jewelry", "Amulet", "Spell", "Caster"]);
        AddBase(reg, "BASE022", "Crypt Pendant", ItemSlot.Amulet, ItemClass.Amulet, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 25, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE022", ModifierType.DamageOverTime, ModifierMode.Increased, "Chaos", 0.12f)], ["Jewelry", "Amulet", "Chaos", "Acid"]);
        AddBase(reg, "BASE023", "Iron Band", ItemSlot.RingLeft, ItemClass.Ring, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE023", ModifierType.DamageAdded, ModifierMode.Added, "Physical", 2f)], ["Jewelry", "Ring", "Attack"]);
        AddBase(reg, "BASE024", "Siren Loop", ItemSlot.RingLeft, ItemClass.Ring, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 8, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE024", ModifierType.LightningResistance, ModifierMode.Added, "Lightning", 10f)], ["Jewelry", "Ring", "Defensive"]);
        AddBase(reg, "BASE025", "Soot Signet", ItemSlot.RingLeft, ItemClass.Ring, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 14, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE025", ModifierType.FireResistance, ModifierMode.Added, "Fire", 10f)], ["Jewelry", "Ring", "Fire"]);
        AddBase(reg, "BASE026", "Veilstone Ring", ItemSlot.RingLeft, ItemClass.Ring, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 22, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE026", ModifierType.EnergyShield, ModifierMode.Added, "EnergyShield", 16f)], ["Jewelry", "Ring", "Caster"]);
        AddBase(reg, "BASE027", "Rime Ring", ItemSlot.RingLeft, ItemClass.Ring, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 16, 0, 0, 0, 1, 1,
            [Mod("IMP_BASE027", ModifierType.ColdResistance, ModifierMode.Added, "Cold", 10f)], ["Jewelry", "Ring", "Cold"]);
        AddBase(reg, "BASE028", "Ranger Quiver", ItemSlot.Quiver, ItemClass.Quiver, WeaponHands.OneHand, 0, 0, 1, 0, 0, 0, 0, 0, 5, 0, 14, 0, 2, 3,
            [Mod("IMP_BASE028", ModifierType.DamageMultiplier, ModifierMode.Increased, "Attack", 0.10f)], ["Quiver", "Attack", "Ranged"]);
        AddBase(reg, "BASE029", "Bonehead Shield", ItemSlot.OffHand, ItemClass.Shield, WeaponHands.OneHand, 0, 0, 1, 0, 0, 85, 30, 25, 16, 20, 0, 0, 2, 3,
            [Mod("IMP_BASE029", ModifierType.BlockChance, ModifierMode.Added, "Shield", 24f), Mod("IMP_BASE029_BE", ModifierType.BlockEffectiveness, ModifierMode.Added, "Shield", 35f)], ["OffHand", "Shield", "Defensive"]);
        AddBase(reg, "BASE030", "Focus Grimoire", ItemSlot.OffHand, ItemClass.Shield, WeaponHands.OneHand, 0, 0, 1, 0, 0, 10, 15, 55, 18, 0, 0, 24, 2, 2,
            [Mod("IMP_BASE030", ModifierType.Mana, ModifierMode.Added, "Mana", 35f)], ["OffHand", "Caster", "Spell"]);

        // 20 Core Affixes (`14` §7: 10 Prefixes + 10 Suffixes with distinct statGroup and Local vs Global scopes)
        AddAffix(reg, "AFX_FLAT_PHYS", AffixSlotKind.Prefix, "Jagged", AffixScope.Local, ModifierType.DamageAdded, ModifierMode.Added, "Physical", "FlatPhysical", 450, ["Weapon"],
            Tiers((1, 2, 4), (15, 5, 8), (35, 9, 13), (60, 14, 20)));
        AddAffix(reg, "AFX_PCT_PHYS", AffixSlotKind.Prefix, "Heavy", AffixScope.Local, ModifierType.DamageMultiplier, ModifierMode.Increased, "Physical", "PctPhysical", 420, ["Weapon"],
            Tiers((1, 0.10f, 0.18f), (15, 0.20f, 0.30f), (35, 0.32f, 0.45f), (60, 0.48f, 0.65f)));
        AddAffix(reg, "AFX_FLAT_HEALTH", AffixSlotKind.Prefix, "Stalwart", AffixScope.Global, ModifierType.Health, ModifierMode.Added, "Health", "FlatHealth", 500, ["Armour", "Jewelry", "OffHand"],
            Tiers((1, 15, 25), (15, 28, 42), (35, 45, 65), (60, 70, 95)));
        AddAffix(reg, "AFX_FLAT_MANA", AffixSlotKind.Prefix, "Luminous", AffixScope.Global, ModifierType.Mana, ModifierMode.Added, "Mana", "FlatMana", 450, ["Caster", "Jewelry", "OffHand", "Weapon"],
            Tiers((1, 10, 18), (15, 20, 32), (35, 34, 48), (60, 50, 70)));
        AddAffix(reg, "AFX_FLAT_ES", AffixSlotKind.Prefix, "Warded", AffixScope.Local, ModifierType.EnergyShield, ModifierMode.Added, "EnergyShield", "LocalES", 400, ["Armour", "OffHand"],
            Tiers((1, 8, 14), (15, 16, 26), (35, 28, 42), (60, 44, 64)));
        AddAffix(reg, "AFX_FLAT_EVA", AffixSlotKind.Prefix, "Fleet", AffixScope.Local, ModifierType.Evasion, ModifierMode.Added, "Evasion", "LocalEvasion", 400, ["Armour", "OffHand"],
            Tiers((1, 12, 22), (15, 25, 40), (35, 44, 68), (60, 72, 100)));
        AddAffix(reg, "AFX_SPELL_DMG", AffixSlotKind.Prefix, "Runed", AffixScope.Global, ModifierType.DamageMultiplier, ModifierMode.Increased, "Spell", "SpellDamage", 420, ["Caster", "Wand", "Staff", "Jewelry"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.24f), (35, 0.25f, 0.36f), (60, 0.38f, 0.52f)));
        AddAffix(reg, "AFX_FIRE_DMG", AffixSlotKind.Prefix, "Cindered", AffixScope.Global, ModifierType.DamageAdded, ModifierMode.Added, "Fire", "AddedFire", 380, ["Weapon", "Jewelry", "Gloves"],
            Tiers((1, 3, 6), (15, 7, 11), (35, 12, 18), (60, 19, 26)));
        AddAffix(reg, "AFX_DOT_DMG", AffixSlotKind.Prefix, "Blighted", AffixScope.Global, ModifierType.DamageOverTime, ModifierMode.Increased, "All", "DoTIncrease", 360, ["Weapon", "Jewelry", "Gloves"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.22f), (35, 0.24f, 0.34f), (60, 0.36f, 0.48f)));
        AddAffix(reg, "AFX_BLOCK", AffixSlotKind.Prefix, "Bulwark", AffixScope.Global, ModifierType.BlockChance, ModifierMode.Added, "Shield", "BlockChance", 320, ["Shield", "OffHand"],
            Tiers((1, 3, 5), (15, 6, 8), (35, 9, 12), (60, 13, 16)));

        AddAffix(reg, "AFX_COLD_DMG", AffixSlotKind.Prefix, "Rime-Forged", AffixScope.Global, ModifierType.DamageAdded, ModifierMode.Added, "Cold", "AddedCold", 380, ["Weapon", "Jewelry", "Gloves"],
            Tiers((1, 3, 6), (15, 7, 11), (35, 12, 18), (60, 19, 26)));
        AddAffix(reg, "AFX_LIGHT_DMG", AffixSlotKind.Prefix, "Storm-Arced", AffixScope.Global, ModifierType.DamageAdded, ModifierMode.Added, "Lightning", "AddedLightning", 380, ["Weapon", "Jewelry", "Gloves"],
            Tiers((1, 3, 7), (15, 8, 12), (35, 13, 20), (60, 21, 29)));
        AddAffix(reg, "AFX_ACID_DMG", AffixSlotKind.Prefix, "Caustic", AffixScope.Global, ModifierType.DamageAdded, ModifierMode.Added, "Acid", "AddedAcid", 360, ["Weapon", "Jewelry", "Gloves"],
            Tiers((1, 3, 6), (15, 7, 11), (35, 12, 18), (60, 19, 26)));
        AddAffix(reg, "AFX_CHAOS_DMG", AffixSlotKind.Prefix, "Rift-Etched", AffixScope.Global, ModifierType.DamageAdded, ModifierMode.Added, "Chaos", "AddedChaos", 320, ["Weapon", "Jewelry", "Gloves"],
            Tiers((1, 3, 6), (15, 7, 11), (35, 12, 18), (60, 19, 26)));
        AddAffix(reg, "AFX_PCT_FIRE", AffixSlotKind.Prefix, "Cinder-Born", AffixScope.Global, ModifierType.DamageMultiplier, ModifierMode.Increased, "Fire", "PctFire", 360, ["Weapon", "Caster", "Jewelry"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.24f), (35, 0.25f, 0.36f), (60, 0.38f, 0.52f)));
        AddAffix(reg, "AFX_PCT_COLD", AffixSlotKind.Prefix, "Stillmere", AffixScope.Global, ModifierType.DamageMultiplier, ModifierMode.Increased, "Cold", "PctCold", 360, ["Weapon", "Caster", "Jewelry"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.24f), (35, 0.25f, 0.36f), (60, 0.38f, 0.52f)));
        AddAffix(reg, "AFX_PCT_LIGHT", AffixSlotKind.Prefix, "Roarcliff", AffixScope.Global, ModifierType.DamageMultiplier, ModifierMode.Increased, "Lightning", "PctLightning", 360, ["Weapon", "Caster", "Jewelry"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.24f), (35, 0.25f, 0.36f), (60, 0.38f, 0.52f)));
        AddAffix(reg, "AFX_PCT_ACID", AffixSlotKind.Prefix, "Fen-Soaked", AffixScope.Global, ModifierType.DamageMultiplier, ModifierMode.Increased, "Acid", "PctAcid", 340, ["Weapon", "Acid", "Jewelry"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.24f), (35, 0.25f, 0.36f), (60, 0.38f, 0.52f)));
        AddAffix(reg, "AFX_PCT_CHAOS", AffixSlotKind.Prefix, "Veil-Torn", AffixScope.Global, ModifierType.DamageMultiplier, ModifierMode.Increased, "Chaos", "PctChaos", 320, ["Weapon", "Chaos", "Jewelry"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.24f), (35, 0.25f, 0.36f), (60, 0.38f, 0.52f)));
        AddAffix(reg, "AFX_PCT_HEALTH", AffixSlotKind.Prefix, "Vigorous", AffixScope.Global, ModifierType.Health, ModifierMode.Increased, "Health", "PctHealth", 360, ["Chest", "Helm", "Amulet", "Shield"],
            Tiers((1, 0.04f, 0.07f), (15, 0.08f, 0.11f), (35, 0.12f, 0.16f), (60, 0.17f, 0.22f)));
        AddAffix(reg, "AFX_PCT_ES", AffixSlotKind.Prefix, "Aegis-Woven", AffixScope.Global, ModifierType.EnergyShield, ModifierMode.Increased, "EnergyShield", "PctES", 360, ["Caster", "Armour", "OffHand", "Amulet"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.22f), (35, 0.24f, 0.34f), (60, 0.36f, 0.48f)));
        AddAffix(reg, "AFX_PCT_EVA", AffixSlotKind.Prefix, "Wind-Stepped", AffixScope.Global, ModifierType.Evasion, ModifierMode.Increased, "Evasion", "PctEvasion", 360, ["Armour", "Boots", "OffHand"],
            Tiers((1, 0.08f, 0.14f), (15, 0.15f, 0.22f), (35, 0.24f, 0.34f), (60, 0.36f, 0.48f)));

        // 10 Suffixes
        AddAffix(reg, "AFX_STR", AffixSlotKind.Suffix, "of Brawn", AffixScope.Global, ModifierType.Strength, ModifierMode.Added, "Strength", "StrengthStat", 440, ["Strength", "Weapon", "Armour", "Jewelry"],
            Tiers((1, 5, 9), (15, 10, 16), (35, 17, 25), (60, 26, 36)));
        AddAffix(reg, "AFX_DEX", AffixSlotKind.Suffix, "of Agility", AffixScope.Global, ModifierType.Dexterity, ModifierMode.Added, "Dexterity", "DexterityStat", 440, ["Attack", "Armour", "Jewelry", "Weapon"],
            Tiers((1, 5, 9), (15, 10, 16), (35, 17, 25), (60, 26, 36)));
        AddAffix(reg, "AFX_INT", AffixSlotKind.Suffix, "of Insight", AffixScope.Global, ModifierType.Intelligence, ModifierMode.Added, "Intelligence", "IntStat", 440, ["Caster", "Armour", "Jewelry", "Weapon"],
            Tiers((1, 5, 9), (15, 10, 16), (35, 17, 25), (60, 26, 36)));
        AddAffix(reg, "AFX_FIRE_RES", AffixSlotKind.Suffix, "of the Hearth", AffixScope.Global, ModifierType.FireResistance, ModifierMode.Added, "Fire", "FireResist", 460, ["Defensive", "Armour", "Jewelry"],
            Tiers((1, 6, 10), (15, 11, 16), (35, 17, 23), (60, 24, 30)));
        AddAffix(reg, "AFX_COLD_RES", AffixSlotKind.Suffix, "of Frost", AffixScope.Global, ModifierType.ColdResistance, ModifierMode.Added, "Cold", "ColdResist", 460, ["Defensive", "Armour", "Jewelry"],
            Tiers((1, 6, 10), (15, 11, 16), (35, 17, 23), (60, 24, 30)));
        AddAffix(reg, "AFX_LIGHT_RES", AffixSlotKind.Suffix, "of Storms", AffixScope.Global, ModifierType.LightningResistance, ModifierMode.Added, "Lightning", "LightningResist", 460, ["Defensive", "Armour", "Jewelry"],
            Tiers((1, 6, 10), (15, 11, 16), (35, 17, 23), (60, 24, 30)));
        AddAffix(reg, "AFX_CHAOS_RES", AffixSlotKind.Suffix, "of Cleansing", AffixScope.Global, ModifierType.ChaosResistance, ModifierMode.Added, "Chaos", "ChaosResist", 360, ["Defensive", "Armour", "Jewelry"],
            Tiers((1, 5, 8), (15, 9, 13), (35, 14, 19), (60, 20, 26)));
        AddAffix(reg, "AFX_ATK_SPD", AffixSlotKind.Suffix, "of Alacrity", AffixScope.Local, ModifierType.AttackSpeed, ModifierMode.Increased, "Attack", "AttackSpeed", 380, ["Weapon", "Gloves"],
            Tiers((1, 0.05f, 0.08f), (15, 0.09f, 0.13f), (35, 0.14f, 0.19f), (60, 0.20f, 0.26f)));
        AddAffix(reg, "AFX_CRIT_CHANCE", AffixSlotKind.Suffix, "of Precision", AffixScope.Global, ModifierType.CriticalChance, ModifierMode.Added, "All", "CritChance", 380, ["Weapon", "Jewelry", "Gloves"],
            Tiers((1, 2, 4), (15, 4, 6), (35, 6, 9), (60, 10, 14)));
        AddAffix(reg, "AFX_CRIT_MULT", AffixSlotKind.Suffix, "of Destruction", AffixScope.Global, ModifierType.CriticalMultiplier, ModifierMode.Added, "All", "CritMult", 340, ["Weapon", "Jewelry"],
            Tiers((1, 0.10f, 0.18f), (15, 0.20f, 0.30f), (35, 0.32f, 0.45f), (60, 0.48f, 0.65f)));
        AddAffix(reg, "AFX_SPELL_SPD", AffixSlotKind.Suffix, "of Casting", AffixScope.Global, ModifierType.SpellSpeed, ModifierMode.Increased, "Spell", "SpellSpeed", 380, ["Wand", "Staff", "Caster", "Jewelry", "Gloves"],
            Tiers((1, 0.05f, 0.08f), (15, 0.09f, 0.13f), (35, 0.14f, 0.19f), (60, 0.20f, 0.26f)));
        AddAffix(reg, "AFX_ALL_RES", AffixSlotKind.Suffix, "of the Bastion", AffixScope.Global, ModifierType.AllElementalResistance, ModifierMode.Added, "All", "AllElemResist", 300, ["Defensive", "Armour", "Jewelry", "Shield"],
            Tiers((1, 4, 6), (15, 7, 10), (35, 11, 14), (60, 15, 18)));
        AddAffix(reg, "AFX_PHYS_RES", AffixSlotKind.Suffix, "of Ironplate", AffixScope.Global, ModifierType.PhysicalResistance, ModifierMode.Added, "Physical", "PhysResist", 340, ["Defensive", "Armour", "Shield"],
            Tiers((1, 3, 5), (15, 6, 9), (35, 10, 14), (60, 15, 20)));
        AddAffix(reg, "AFX_ACID_RES", AffixSlotKind.Suffix, "of Antidote", AffixScope.Global, ModifierType.AcidResistance, ModifierMode.Added, "Acid", "AcidResist", 400, ["Defensive", "Armour", "Jewelry"],
            Tiers((1, 6, 10), (15, 11, 16), (35, 17, 23), (60, 24, 30)));
        AddAffix(reg, "AFX_CDR", AffixSlotKind.Suffix, "of Tempo", AffixScope.Global, ModifierType.CooldownReduction, ModifierMode.Reduced, "All", "CooldownReduction", 300, ["Boots", "Helm", "Amulet", "Caster"],
            Tiers((1, 0.03f, 0.05f), (15, 0.06f, 0.08f), (35, 0.09f, 0.12f), (60, 0.13f, 0.16f)));
        AddAffix(reg, "AFX_RES_PEN", AffixSlotKind.Suffix, "of Sundering", AffixScope.Global, ModifierType.ResistancePenetration, ModifierMode.Added, "All", "ResPenetration", 280, ["Weapon", "Amulet", "Gloves"],
            Tiers((1, 2, 4), (15, 5, 7), (35, 8, 11), (60, 12, 16)));
        AddAffix(reg, "AFX_ACCURACY", AffixSlotKind.Suffix, "of True-Sight", AffixScope.Global, ModifierType.Accuracy, ModifierMode.Added, "Accuracy", "AccuracyFlat", 400, ["Weapon", "Gloves", "Helm", "Ring", "Quiver"],
            Tiers((1, 20, 38), (15, 42, 70), (35, 75, 115), (60, 125, 180)));
        AddAffix(reg, "AFX_DOT_MULT", AffixSlotKind.Suffix, "of Decay", AffixScope.Global, ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "All", "DotMult", 320, ["Weapon", "Amulet", "Gloves", "Acid", "Chaos"],
            Tiers((1, 0.06f, 0.10f), (15, 0.11f, 0.16f), (35, 0.17f, 0.24f), (60, 0.25f, 0.34f)));
        AddAffix(reg, "AFX_BLOCK_EFF", AffixSlotKind.Suffix, "of Deflection", AffixScope.Global, ModifierType.BlockEffectiveness, ModifierMode.Added, "Shield", "BlockEffect", 320, ["Shield", "OffHand"],
            Tiers((1, 5, 9), (15, 10, 16), (35, 17, 24), (60, 25, 35)));
        AddAffix(reg, "AFX_RES_COST", AffixSlotKind.Suffix, "of Thrift", AffixScope.Global, ModifierType.ResourceCost, ModifierMode.Reduced, "All", "ResourceCostRed", 340, ["Caster", "Helm", "Boots", "Jewelry"],
            Tiers((1, 0.04f, 0.06f), (15, 0.07f, 0.10f), (35, 0.11f, 0.14f), (60, 0.15f, 0.18f)));
        AddAffix(reg, "AFX_PCT_MANA", AffixSlotKind.Suffix, "of the Wellspring", AffixScope.Global, ModifierType.Mana, ModifierMode.Increased, "Mana", "PctMana", 360, ["Caster", "Jewelry", "OffHand", "Helm"],
            Tiers((1, 0.06f, 0.10f), (15, 0.11f, 0.16f), (35, 0.17f, 0.24f), (60, 0.25f, 0.34f)));
        AddAffix(reg, "AFX_DMG_CONV_FIRE", AffixSlotKind.Suffix, "of the Furnace", AffixScope.Global, ModifierType.DamageConversion, ModifierMode.Added, "PhysicalToFire", "ConvPhysFire", 220, ["Weapon", "Gloves", "Amulet"],
            Tiers((1, 0.08f, 0.12f), (15, 0.14f, 0.20f), (35, 0.22f, 0.30f), (60, 0.32f, 0.45f)));

        // 6 Uniques (`UNI001-UNI006` matching `21` §8.9 exact names, bases & lore!)
        AddUnique(reg, "UNI001", "The Long Vigil", "BASE006", 20, "Boss", "B01",
            [
                Mod("UNI001_HP", ModifierType.Health, ModifierMode.Added, "Health", 80f),
                Mod("UNI001_BLK", ModifierType.BlockChance, ModifierMode.Added, "Shield", 18f),
                Mod("UNI001_RES", ModifierType.AllElementalResistance, ModifierMode.Added, "All", 15f),
                // Build enabler (low-life): +30% More Damage while on Low Life (< 35%).
                Mod("UNI001_VIGIL", ModifierType.DamageMultiplier, ModifierMode.More, "All", 0.30f) with { Condition = "WhileLowLife" }
            ],
            "He has not set it down in nineteen years. It still holds a gate that no one is coming to — and it would rather you did.");

        AddUnique(reg, "UNI002", "Vestment of the Rapt", "BASE011", 18, "WorldDrop", "MON002",
            [
                Mod("UNI002_ES", ModifierType.EnergyShield, ModifierMode.Added, "EnergyShield", 65f),
                // Rule changer: Ignites inherit the (converted) damage type of the skill that applied them.
                Mod("UNI002_FIRE", ModifierType.DamageMultiplier, ModifierMode.More, "Fire", 0.22f) with { Keystone = KeystoneRule.IgniteInheritsSkillDamageType },
                Mod("UNI002_MANA", ModifierType.Mana, ModifierMode.Added, "Mana", 45f)
            ],
            "Stitched from the rapt's first shroud and washed in ash that will not settle. The Choir says it will be worn once more — and not by the dead.");

        AddUnique(reg, "UNI003", "Oathbound Greathelm", "BASE008", 16, "WorldDrop", "MON004",
            [
                // Rule changer: Mana-costed skills spend Life instead.
                Mod("UNI003_HP", ModifierType.Health, ModifierMode.Added, "Health", 70f) with { Keystone = KeystoneRule.LifeAsResourceCost },
                Mod("UNI003_EVA", ModifierType.Evasion, ModifierMode.Added, "Evasion", 120f)
            ],
            "The visor still locks. Inside, the plates have grown together where a face used to be — and the roster of the guard continues without him.");

        AddUnique(reg, "UNI004", "Hound-Tooth Dirk", "BASE004", 12, "WorldDrop", "MON003",
            [
                Mod("UNI004_DOT", ModifierType.DamageOverTime, ModifierMode.More, "Chaos", 0.25f),
                Mod("UNI004_ACID", ModifierType.DamageMultiplier, ModifierMode.Increased, "Acid", 0.35f),
                // Rule changer: critical strikes apply ailments with double magnitude.
                Mod("UNI004_CRIT", ModifierType.CriticalChance, ModifierMode.Added, "All", 8f) with { Keystone = KeystoneRule.CritsDoubleAilments }
            ],
            "Cut from a fang that kept growing after its owner died in the ash. It still wants to close on something; the wrist it lives on is the compromise.");

        AddUnique(reg, "UNI005", "Siren's Circuit", "BASE024", 15, "WorldDrop", "MON005",
            [
                // Rule changer: skills have no cooldown but double cast time.
                Mod("UNI005_LIT", ModifierType.DamageMultiplier, ModifierMode.Increased, "Lightning", 0.30f) with { Keystone = KeystoneRule.NoCooldownDoubleCastTime },
                Mod("UNI005_CDR", ModifierType.CooldownReduction, ModifierMode.Reduced, "All", 0.12f),
                // Conditional: +20% More Lightning Damage against Shocked targets.
                Mod("UNI005_SHOCKED", ModifierType.DamageMultiplier, ModifierMode.More, "Lightning", 0.20f) with { Condition = "TargetHasStatus:STE006" }
            ],
            "Lifted from a battlement where the air never stopped shouting. It hums before storms, before blades, and once before a word you were about to say.");

        AddUnique(reg, "UNI006", "Signet of the Unremembered", "BASE023", 10, "WorldDrop", "MON001",
            [
                Mod("UNI006_ALL", ModifierType.DamageMultiplier, ModifierMode.Increased, "All", 0.20f),
                Mod("UNI006_STR", ModifierType.Strength, ModifierMode.Added, "Strength", 15f),
                Mod("UNI006_DEX", ModifierType.Dexterity, ModifierMode.Added, "Dexterity", 15f),
                // Conditionals: +4% increased Damage per Poison stack on the target; +15% increased Damage if you crit recently.
                Mod("UNI006_VENOM", ModifierType.DamageMultiplier, ModifierMode.Increased, "All", 0.04f) with { Condition = "PerStack:STE002" },
                Mod("UNI006_RECENT", ModifierType.DamageMultiplier, ModifierMode.Increased, "All", 0.15f) with { Condition = "RecentlyCrit" }
            ],
            "Pried from a hand that kept working after the man stopped. On the finger it fits, small tasks become the only tasks that matter — old orders, worn smooth.");
    }

    private static void AddBase(
        ContentRegistry reg, string id, string enName, ItemSlot slot, ItemClass itemClass, WeaponHands hands,
        float minDmg, float maxDmg, float aps, float crit, float range, int armour, int evasion, int es,
        int reqLvl, int reqStr, int reqDex, int reqInt, int w, int h,
        IReadOnlyList<Modifier> implicits, IReadOnlyList<string> tags)
    {
        string key = $"loc.base.{id.ToLowerInvariant()}.name";
        Loc.Register(key, enName);
        reg.BaseItems[id] = new BaseItemData
        {
            Id = id, Name = key, Slot = slot, ItemClass = itemClass, Hands = hands,
            MinDamage = minDmg, MaxDamage = maxDmg, AttackSpeed = aps, CritChance = crit, RangeMeters = range,
            Armour = armour, Evasion = evasion, EnergyShield = es,
            RequiredLevel = reqLvl, RequiredStrength = reqStr, RequiredDexterity = reqDex, RequiredIntelligence = reqInt,
            Width = w, Height = h, ImplicitModifiers = implicits, AffixTags = tags
        };
    }

    private static AffixTierData[] Tiers(
        (int ilvl, float min, float max) t4,
        (int ilvl, float min, float max) t3,
        (int ilvl, float min, float max) t2,
        (int ilvl, float min, float max) t1)
        => [new(t4.ilvl, t4.min, t4.max, 4), new(t3.ilvl, t3.min, t3.max, 3), new(t2.ilvl, t2.min, t2.max, 2), new(t1.ilvl, t1.min, t1.max, 1)];

    private static void AddAffix(
        ContentRegistry reg, string id, AffixSlotKind slot, string enDisplay, AffixScope scope,
        ModifierType modType, ModifierMode modMode, string appliesTo, string statGroup, int weight,
        IReadOnlyList<string> tags, AffixTierData[] tiers)
    {
        string key = $"loc.afx.{id.ToLowerInvariant()}.name";
        Loc.Register(key, enDisplay);
        reg.Affixes[id] = new AffixData
        {
            Id = id, Slot = slot, DisplayName = key, Scope = scope,
            ModifierTemplate = new Modifier { Id = id, Type = modType, Mode = modMode, AppliesTo = appliesTo },
            Tiers = tiers, Weight = weight, Tags = tags, StatGroup = statGroup
        };
    }

    private static void AddUnique(
        ContentRegistry reg, string id, string enName, string baseItemId, int reqIlvl,
        string dropKind, string dropRefId, IReadOnlyList<Modifier> effects, string enFlavor)
    {
        string nKey = $"loc.uni.{id.ToLowerInvariant()}.name";
        string fKey = $"loc.uni.{id.ToLowerInvariant()}.flavor";
        Loc.Register(nKey, enName);
        Loc.Register(fKey, enFlavor);
        reg.UniqueItems[id] = new UniqueItemData
        {
            Id = id, Name = nKey, BaseItemId = baseItemId, RequiredItemLevel = reqIlvl,
            DropRestrictionKind = dropKind, DropRestrictionRefId = dropRefId,
            UniqueEffects = effects, FlavorText = fKey
        };
    }

    private static Modifier Mod(string id, ModifierType type, ModifierMode mode, string appliesTo, float value)
        => new() { Id = id, Type = type, Mode = mode, AppliesTo = appliesTo, Value = value };
}
