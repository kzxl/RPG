using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Progression;
using Rpg.Core.Stats;

namespace Rpg.Content;

internal static partial class SliceCatalogSkillsAndPassives
{
    public static void PopulatePassiveTree(ContentRegistry reg)
    {
        // Branch 1: Attributes (PNS001-PNS010) — Gateway PNS001, Alt pairs (004/005, 008/009), Keystone PNS010
        AddNode(reg, "PNS001", "Gate of Vigor", "+10 Strength", "Attributes", PassivePrerequisiteKind.None, "", [],
            [Mod("PNS001", ModifierType.Strength, ModifierMode.Added, "Strength", 10f)], false, 160, 120);
        AddNode(reg, "PNS002", "Nimble Footwork", "+10 Dexterity", "Attributes", PassivePrerequisiteKind.Linked, "PNS001", [],
            [Mod("PNS002", ModifierType.Dexterity, ModifierMode.Added, "Dexterity", 10f)], false, 240, 120);
        AddNode(reg, "PNS003", "Keen Mind", "+10 Intelligence", "Attributes", PassivePrerequisiteKind.Linked, "PNS002", [],
            [Mod("PNS003", ModifierType.Intelligence, ModifierMode.Added, "Intelligence", 10f)], false, 320, 120);
        AddNode(reg, "PNS004", "Path of Iron", "+15 Strength, +40 Health", "Attributes", PassivePrerequisiteKind.Alternative, "PNS003", ["PNS005"],
            [Mod("PNS004A", ModifierType.Strength, ModifierMode.Added, "Strength", 15f), Mod("PNS004B", ModifierType.Health, ModifierMode.Added, "Health", 40f)], false, 400, 80);
        AddNode(reg, "PNS005", "Path of Grace", "+15 Dexterity, +50 Evasion", "Attributes", PassivePrerequisiteKind.Alternative, "PNS003", ["PNS004"],
            [Mod("PNS005A", ModifierType.Dexterity, ModifierMode.Added, "Dexterity", 15f), Mod("PNS005B", ModifierType.Evasion, ModifierMode.Added, "Evasion", 50f)], false, 400, 160);
        AddNode(reg, "PNS006", "Mind Well", "+12 Intelligence, +25 Mana", "Attributes", PassivePrerequisiteKind.Linked, "PNS003", [],
            [Mod("PNS006A", ModifierType.Intelligence, ModifierMode.Added, "Intelligence", 12f), Mod("PNS006B", ModifierType.Mana, ModifierMode.Added, "Mana", 25f)], false, 480, 120);
        AddNode(reg, "PNS007", "Balanced Soul", "+8 STR / DEX / INT", "Attributes", PassivePrerequisiteKind.Linked, "PNS006", [],
            [Mod("PNS007A", ModifierType.Strength, ModifierMode.Added, "Strength", 8f), Mod("PNS007B", ModifierType.Dexterity, ModifierMode.Added, "Dexterity", 8f), Mod("PNS007C", ModifierType.Intelligence, ModifierMode.Added, "Intelligence", 8f)], false, 560, 120);
        AddNode(reg, "PNS008", "Scholar's Reservoir", "+20% Increased Mana", "Attributes", PassivePrerequisiteKind.Alternative, "PNS007", ["PNS009"],
            [Mod("PNS008", ModifierType.Mana, ModifierMode.Increased, "Mana", 0.20f)], false, 640, 80);
        AddNode(reg, "PNS009", "Titan's Frame", "+18% Increased Health", "Attributes", PassivePrerequisiteKind.Alternative, "PNS007", ["PNS008"],
            [Mod("PNS009", ModifierType.Health, ModifierMode.Increased, "Health", 0.18f)], false, 640, 160);
        AddNode(reg, "PNS010", "Omni-Stat Ascension", "+15% All Attributes & +20 Accuracy", "Attributes", PassivePrerequisiteKind.Linked, "PNS007", [],
            [Mod("PNS010A", ModifierType.Strength, ModifierMode.Increased, "Strength", 0.15f), Mod("PNS010B", ModifierType.Dexterity, ModifierMode.Increased, "Dexterity", 0.15f), Mod("PNS010C", ModifierType.Intelligence, ModifierMode.Increased, "Intelligence", 0.15f), Mod("PNS010D", ModifierType.Accuracy, ModifierMode.Added, "Accuracy", 20f)], true, 740, 120);

        // Branch 2: Combat & Crit (PNS011-PNS020) — Gateway PNS011, Alt pairs (014/015, 018/019), Keystone PNS020
        AddNode(reg, "PNS011", "Gate of Force", "+12% Damage", "Combat", PassivePrerequisiteKind.None, "", [],
            [Mod("PNS011", ModifierType.DamageMultiplier, ModifierMode.Increased, "All", 0.12f)], false, 160, 260);
        AddNode(reg, "PNS012", "Precision Aim", "+30 Accuracy, +2% Crit Chance", "Combat", PassivePrerequisiteKind.Linked, "PNS011", [],
            [Mod("PNS012A", ModifierType.Accuracy, ModifierMode.Added, "Accuracy", 30f), Mod("PNS012B", ModifierType.CriticalChance, ModifierMode.Added, "All", 2f)], false, 240, 260);
        AddNode(reg, "PNS013", "Keen Edges", "+15% Damage, +4% Attack & Spell Speed", "Combat", PassivePrerequisiteKind.Linked, "PNS012", [],
            [Mod("PNS013A", ModifierType.DamageMultiplier, ModifierMode.Increased, "All", 0.15f), Mod("PNS013B", ModifierType.AttackSpeed, ModifierMode.Increased, "Attack", 0.04f), Mod("PNS013C", ModifierType.SpellSpeed, ModifierMode.Increased, "Spell", 0.04f)], false, 320, 260);
        AddNode(reg, "PNS014", "Pyre & Storm", "+25% Elemental Damage", "Combat", PassivePrerequisiteKind.Alternative, "PNS013", ["PNS015"],
            [Mod("PNS014A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Fire", 0.25f), Mod("PNS014B", ModifierType.DamageMultiplier, ModifierMode.Increased, "Cold", 0.25f), Mod("PNS014C", ModifierType.DamageMultiplier, ModifierMode.Increased, "Lightning", 0.25f)], false, 400, 220);
        AddNode(reg, "PNS015", "Shadow Brutality", "+25% Physical & Acid Damage", "Combat", PassivePrerequisiteKind.Alternative, "PNS013", ["PNS014"],
            [Mod("PNS015A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Physical", 0.25f), Mod("PNS015B", ModifierType.DamageMultiplier, ModifierMode.Increased, "Acid", 0.25f)], false, 400, 300);
        AddNode(reg, "PNS016", "Ruthless Strikes", "+25% Critical Multiplier", "Combat", PassivePrerequisiteKind.Linked, "PNS013", [],
            [Mod("PNS016", ModifierType.CriticalMultiplier, ModifierMode.Added, "All", 0.25f)], false, 480, 260);
        AddNode(reg, "PNS017", "Arcane Tempo", "+8% Attack Speed & +8% Spell Speed", "Combat", PassivePrerequisiteKind.Linked, "PNS016", [],
            [Mod("PNS017A", ModifierType.AttackSpeed, ModifierMode.Increased, "Attack", 0.08f), Mod("PNS017B", ModifierType.SpellSpeed, ModifierMode.Increased, "Spell", 0.08f)], false, 560, 260);
        AddNode(reg, "PNS018", "Piercing Focus", "+10% Resistance Penetration", "Combat", PassivePrerequisiteKind.Alternative, "PNS017", ["PNS019"],
            [Mod("PNS018", ModifierType.ResistancePenetration, ModifierMode.Added, "All", 10f)], false, 640, 220);
        AddNode(reg, "PNS019", "Executioner's Eye", "+8% Critical Chance", "Combat", PassivePrerequisiteKind.Alternative, "PNS017", ["PNS018"],
            [Mod("PNS019", ModifierType.CriticalChance, ModifierMode.Added, "All", 8f)], false, 640, 300);
        AddNode(reg, "PNS020", "Glass Shard Savant", "+20% More Hit Damage", "Combat", PassivePrerequisiteKind.Linked, "PNS017", [],
            [Mod("PNS020", ModifierType.DamageMultiplier, ModifierMode.More, "All", 0.20f)], true, 740, 260);

        // Branch 3: DoT & Ailments (PNS021-PNS030) — Gateway PNS021, Alt pair (025/026), Keystone PNS030
        AddNode(reg, "PNS021", "Gate of Decay", "+15% Damage over Time", "DoT", PassivePrerequisiteKind.None, "", [],
            [Mod("PNS021", ModifierType.DamageOverTime, ModifierMode.Increased, "All", 0.15f)], false, 160, 400);
        AddNode(reg, "PNS022", "Venomous Coating", "+18% Poison & Acid Damage", "DoT", PassivePrerequisiteKind.Linked, "PNS021", [],
            [Mod("PNS022A", ModifierType.DamageOverTime, ModifierMode.Increased, "Chaos", 0.18f), Mod("PNS022B", ModifierType.DamageMultiplier, ModifierMode.Increased, "Acid", 0.18f)], false, 240, 400);
        AddNode(reg, "PNS023", "Kindled Embers", "+20% Fire DoT & Ignite Damage", "DoT", PassivePrerequisiteKind.Linked, "PNS022", [],
            [Mod("PNS023", ModifierType.DamageOverTime, ModifierMode.Increased, "Fire", 0.20f)], false, 320, 400);
        AddNode(reg, "PNS024", "Serrated Steel", "+20% Physical & Bleed DoT", "DoT", PassivePrerequisiteKind.Linked, "PNS023", [],
            [Mod("PNS024", ModifierType.DamageOverTime, ModifierMode.Increased, "Physical", 0.20f)], false, 400, 400);
        AddNode(reg, "PNS025", "Lingering Rot", "+20% Increased Chaos Damage over Time", "DoT", PassivePrerequisiteKind.Alternative, "PNS024", ["PNS026"],
            [Mod("PNS025", ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "Chaos", 0.20f)], false, 480, 360);
        AddNode(reg, "PNS026", "Flash Ignition", "+20% Fire Damage over Time Multiplier", "DoT", PassivePrerequisiteKind.Alternative, "PNS024", ["PNS025"],
            [Mod("PNS026", ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "Fire", 0.20f)], false, 480, 440);
        AddNode(reg, "PNS027", "Corrosive Blood", "+15% Physical DoT Multiplier", "DoT", PassivePrerequisiteKind.Linked, "PNS024", [],
            [Mod("PNS027", ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "Physical", 0.15f)], false, 560, 400);
        AddNode(reg, "PNS028", "Wretched Plague", "+20% DoT Damage & +5% Resistance Penetration", "DoT", PassivePrerequisiteKind.Linked, "PNS027", [],
            [Mod("PNS028A", ModifierType.DamageOverTime, ModifierMode.Increased, "All", 0.20f), Mod("PNS028B", ModifierType.ResistancePenetration, ModifierMode.Added, "Chaos", 5f)], false, 640, 400);
        AddNode(reg, "PNS029", "Entropic Resonance", "+20% Increased Chaos & Acid Damage", "DoT", PassivePrerequisiteKind.Linked, "PNS028", [],
            [Mod("PNS029A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Chaos", 0.20f), Mod("PNS029B", ModifierType.DamageMultiplier, ModifierMode.Increased, "Acid", 0.20f)], false, 700, 400);
        AddNode(reg, "PNS030", "Rotkeeper's Pact", "+25% More Damage over Time", "DoT", PassivePrerequisiteKind.Linked, "PNS029", [],
            [Mod("PNS030", ModifierType.DamageOverTime, ModifierMode.More, "All", 0.25f)], true, 780, 400);

        // Branch 4: Defense & Utility (PNS031-PNS040) — Gateway PNS031, Alt pair (034/035), Keystone PNS040
        AddNode(reg, "PNS031", "Gate of Shelter", "+35 Health & +5% All Elemental Resistance", "Utility", PassivePrerequisiteKind.None, "", [],
            [Mod("PNS031A", ModifierType.Health, ModifierMode.Added, "Health", 35f), Mod("PNS031B", ModifierType.AllElementalResistance, ModifierMode.Added, "All", 5f)], false, 160, 540);
        AddNode(reg, "PNS032", "Warden's Plating", "+60 Evasion & +20 Energy Shield", "Utility", PassivePrerequisiteKind.Linked, "PNS031", [],
            [Mod("PNS032A", ModifierType.Evasion, ModifierMode.Added, "Evasion", 60f), Mod("PNS032B", ModifierType.EnergyShield, ModifierMode.Added, "EnergyShield", 20f)], false, 240, 540);
        AddNode(reg, "PNS033", "Bastion Stance", "+8% Block Chance & +8% Block Effectiveness", "Utility", PassivePrerequisiteKind.Linked, "PNS032", [],
            [Mod("PNS033A", ModifierType.BlockChance, ModifierMode.Added, "Shield", 8f), Mod("PNS033B", ModifierType.BlockEffectiveness, ModifierMode.Added, "Shield", 8f)], false, 320, 540);
        AddNode(reg, "PNS034", "Spellward", "+10% All Elemental Resistance", "Utility", PassivePrerequisiteKind.Alternative, "PNS033", ["PNS035"],
            [Mod("PNS034", ModifierType.AllElementalResistance, ModifierMode.Added, "All", 10f)], false, 400, 500);
        AddNode(reg, "PNS035", "Voidward", "+15% Chaos & Acid Resistance", "Utility", PassivePrerequisiteKind.Alternative, "PNS033", ["PNS034"],
            [Mod("PNS035A", ModifierType.ChaosResistance, ModifierMode.Added, "Chaos", 15f), Mod("PNS035B", ModifierType.AcidResistance, ModifierMode.Added, "Acid", 15f)], false, 400, 580);
        AddNode(reg, "PNS036", "Fleet Step", "+10% Cooldown Reduction", "Utility", PassivePrerequisiteKind.Linked, "PNS033", [],
            [Mod("PNS036", ModifierType.CooldownReduction, ModifierMode.Reduced, "All", 0.10f)], false, 480, 540);
        AddNode(reg, "PNS037", "Crit Deflection", "+25% Block Effectiveness", "Utility", PassivePrerequisiteKind.Linked, "PNS036", [],
            [Mod("PNS037", ModifierType.BlockEffectiveness, ModifierMode.Added, "Shield", 25f)], false, 560, 540);
        AddNode(reg, "PNS038", "Efficiency Lens", "-12% Resource Cost", "Utility", PassivePrerequisiteKind.Linked, "PNS037", [],
            [Mod("PNS038", ModifierType.ResourceCost, ModifierMode.Reduced, "Mana", 0.12f)], false, 640, 540);
        AddNode(reg, "PNS039", "Vigilant Heart", "+15% Health & +80 Energy Shield", "Utility", PassivePrerequisiteKind.Linked, "PNS038", [],
            [Mod("PNS039A", ModifierType.Health, ModifierMode.Increased, "Health", 0.15f), Mod("PNS039B", ModifierType.EnergyShield, ModifierMode.Added, "EnergyShield", 80f)], false, 700, 540);
        AddNode(reg, "PNS040", "Aegis of Hearthfall", "+15% Block Chance & +10% All Elemental Res", "Utility", PassivePrerequisiteKind.Linked, "PNS039", [],
            [Mod("PNS040A", ModifierType.BlockChance, ModifierMode.Added, "Shield", 15f), Mod("PNS040B", ModifierType.AllElementalResistance, ModifierMode.Added, "All", 10f)], true, 780, 540);

        // ---------------------------------------------------------------------------
        // Deep Constellation Expansion (PNS041-PNS076): 4 Sub-Cluster Wheels + 4 Cardinal Hybrid Bridges
        // ---------------------------------------------------------------------------

        // Sub-Cluster 1: Attributes Specialization (PNS041-PNS046) branching off PNS002
        AddNode(reg, "PNS041", "Aether Attunement", "+14 Intelligence, +35 Energy Shield", "Attributes", PassivePrerequisiteKind.Linked, "PNS002", [],
            [Mod("PNS041A", ModifierType.Intelligence, ModifierMode.Added, "Intelligence", 14f), Mod("PNS041B", ModifierType.EnergyShield, ModifierMode.Added, "EnergyShield", 35f)], false, 240, 40);
        AddNode(reg, "PNS042", "Primal Fortitude", "+14 Strength, +50 Health", "Attributes", PassivePrerequisiteKind.Linked, "PNS041", [],
            [Mod("PNS042A", ModifierType.Strength, ModifierMode.Added, "Strength", 14f), Mod("PNS042B", ModifierType.Health, ModifierMode.Added, "Health", 50f)], false, 320, 40);
        AddNode(reg, "PNS043", "Mind Over Matter", "+25% Increased Mana, +20% Increased Energy Shield", "Attributes", PassivePrerequisiteKind.Alternative, "PNS042", ["PNS044"],
            [Mod("PNS043A", ModifierType.Mana, ModifierMode.Increased, "Mana", 0.25f), Mod("PNS043B", ModifierType.EnergyShield, ModifierMode.Increased, "EnergyShield", 0.20f)], false, 400, 10);
        AddNode(reg, "PNS044", "Feral Reflexes", "+22 Dexterity, +120 Evasion, +40 Accuracy", "Attributes", PassivePrerequisiteKind.Alternative, "PNS042", ["PNS043"],
            [Mod("PNS044A", ModifierType.Dexterity, ModifierMode.Added, "Dexterity", 22f), Mod("PNS044B", ModifierType.Evasion, ModifierMode.Added, "Evasion", 120f), Mod("PNS044C", ModifierType.Accuracy, ModifierMode.Added, "Accuracy", 40f)], false, 400, 70);
        AddNode(reg, "PNS045", "Triune Harmony", "+12 STR / DEX / INT, +6% All Elemental Resistance", "Attributes", PassivePrerequisiteKind.Linked, "PNS042", [],
            [Mod("PNS045A", ModifierType.Strength, ModifierMode.Added, "Strength", 12f), Mod("PNS045B", ModifierType.Dexterity, ModifierMode.Added, "Dexterity", 12f), Mod("PNS045C", ModifierType.Intelligence, ModifierMode.Added, "Intelligence", 12f), Mod("PNS045D", ModifierType.AllElementalResistance, ModifierMode.Added, "All", 6f)], false, 480, 40);
        AddNode(reg, "PNS046", "Ascendant Vessel", "+22% More Mana & Energy Shield, -10% Physical Resistance", "Attributes", PassivePrerequisiteKind.Linked, "PNS045", [],
            [Mod("PNS046A", ModifierType.Mana, ModifierMode.More, "Mana", 0.22f), Mod("PNS046B", ModifierType.EnergyShield, ModifierMode.More, "EnergyShield", 0.22f), Mod("PNS046C", ModifierType.PhysicalResistance, ModifierMode.Added, "Physical", -10f)], true, 560, 40);

        // Sub-Cluster 2: Combat Specialization (PNS047-PNS052) branching off PNS012
        AddNode(reg, "PNS047", "Elemental Focus", "+18% Fire, Cold & Lightning Damage", "Combat", PassivePrerequisiteKind.Linked, "PNS012", [],
            [Mod("PNS047A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Fire", 0.18f), Mod("PNS047B", ModifierType.DamageMultiplier, ModifierMode.Increased, "Cold", 0.18f), Mod("PNS047C", ModifierType.DamageMultiplier, ModifierMode.Increased, "Lightning", 0.18f)], false, 240, 180);
        AddNode(reg, "PNS048", "Shattering Strikes", "+10% Elemental Resistance Penetration, +15% Critical Multiplier", "Combat", PassivePrerequisiteKind.Linked, "PNS047", [],
            [Mod("PNS048A", ModifierType.ResistancePenetration, ModifierMode.Added, "Fire", 10f), Mod("PNS048B", ModifierType.ResistancePenetration, ModifierMode.Added, "Cold", 10f), Mod("PNS048C", ModifierType.ResistancePenetration, ModifierMode.Added, "Lightning", 10f), Mod("PNS048D", ModifierType.CriticalMultiplier, ModifierMode.Added, "All", 0.15f)], false, 320, 180);
        AddNode(reg, "PNS049", "Cryomancer's Edge", "+32% Cold Damage, +12% Cold Penetration", "Combat", PassivePrerequisiteKind.Alternative, "PNS048", ["PNS050"],
            [Mod("PNS049A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Cold", 0.32f), Mod("PNS049B", ModifierType.ResistancePenetration, ModifierMode.Added, "Cold", 12f)], false, 400, 150);
        AddNode(reg, "PNS050", "Stormcaller's Arc", "+32% Lightning Damage, +10% Attack & Spell Speed", "Combat", PassivePrerequisiteKind.Alternative, "PNS048", ["PNS049"],
            [Mod("PNS050A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Lightning", 0.32f), Mod("PNS050B", ModifierType.AttackSpeed, ModifierMode.Increased, "Attack", 0.10f), Mod("PNS050C", ModifierType.SpellSpeed, ModifierMode.Increased, "Spell", 0.10f)], false, 400, 210);
        AddNode(reg, "PNS051", "Overcharged Conduit", "+6% Critical Chance, +20% Critical Multiplier", "Combat", PassivePrerequisiteKind.Linked, "PNS048", [],
            [Mod("PNS051A", ModifierType.CriticalChance, ModifierMode.Added, "All", 6f), Mod("PNS051B", ModifierType.CriticalMultiplier, ModifierMode.Added, "All", 0.20f)], false, 480, 180);
        AddNode(reg, "PNS052", "Cataclysmic Focus", "+45% Critical Multiplier, +12% Resistance Penetration, -15% Attack & Spell Speed", "Combat", PassivePrerequisiteKind.Linked, "PNS051", [],
            [Mod("PNS052A", ModifierType.CriticalMultiplier, ModifierMode.Added, "All", 0.45f), Mod("PNS052B", ModifierType.ResistancePenetration, ModifierMode.Added, "All", 12f), Mod("PNS052C", ModifierType.AttackSpeed, ModifierMode.Reduced, "Attack", 0.15f), Mod("PNS052D", ModifierType.SpellSpeed, ModifierMode.Reduced, "Spell", 0.15f)], true, 560, 180);

        // Sub-Cluster 3: DoT Specialization (PNS053-PNS058) branching off PNS022
        AddNode(reg, "PNS053", "Seeping Toxins", "+22% Chaos & Acid Damage over Time", "DoT", PassivePrerequisiteKind.Linked, "PNS022", [],
            [Mod("PNS053A", ModifierType.DamageOverTime, ModifierMode.Increased, "Chaos", 0.22f), Mod("PNS053B", ModifierType.DamageOverTime, ModifierMode.Increased, "Acid", 0.22f)], false, 240, 320);
        AddNode(reg, "PNS054", "Cinder Scar", "+24% Fire & Physical Damage over Time", "DoT", PassivePrerequisiteKind.Linked, "PNS053", [],
            [Mod("PNS054A", ModifierType.DamageOverTime, ModifierMode.Increased, "Fire", 0.24f), Mod("PNS054B", ModifierType.DamageOverTime, ModifierMode.Increased, "Physical", 0.24f)], false, 320, 320);
        AddNode(reg, "PNS055", "Plague Alchemist", "+28% Acid Damage, +18% Chaos DoT Multiplier, +8% Acid Penetration", "DoT", PassivePrerequisiteKind.Alternative, "PNS054", ["PNS056"],
            [Mod("PNS055A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Acid", 0.28f), Mod("PNS055B", ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "Chaos", 0.18f), Mod("PNS055C", ModifierType.ResistancePenetration, ModifierMode.Added, "Acid", 8f)], false, 400, 290);
        AddNode(reg, "PNS056", "Pyre Conflagration", "+28% Fire Damage, +18% Fire DoT Multiplier, +8% Fire Penetration", "DoT", PassivePrerequisiteKind.Alternative, "PNS054", ["PNS055"],
            [Mod("PNS056A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Fire", 0.28f), Mod("PNS056B", ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "Fire", 0.18f), Mod("PNS056C", ModifierType.ResistancePenetration, ModifierMode.Added, "Fire", 8f)], false, 400, 350);
        AddNode(reg, "PNS057", "Festering Ruin", "+20% Damage over Time, +12% DoT Multiplier", "DoT", PassivePrerequisiteKind.Linked, "PNS054", [],
            [Mod("PNS057A", ModifierType.DamageOverTime, ModifierMode.Increased, "All", 0.20f), Mod("PNS057B", ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "All", 0.12f)], false, 480, 320);
        AddNode(reg, "PNS058", "Entropy Incarnate", "+32% More Damage over Time, -25% Less Hit Damage", "DoT", PassivePrerequisiteKind.Linked, "PNS057", [],
            [Mod("PNS058A", ModifierType.DamageOverTime, ModifierMode.More, "All", 0.32f), Mod("PNS058B", ModifierType.DamageMultiplier, ModifierMode.Less, "All", 0.25f)], true, 560, 320);

        // Sub-Cluster 4: Utility Specialization (PNS059-PNS064) branching off PNS032
        AddNode(reg, "PNS059", "Arcane Resilience", "+55 Energy Shield, +8% Fire, Cold & Lightning Resistance", "Utility", PassivePrerequisiteKind.Linked, "PNS032", [],
            [Mod("PNS059A", ModifierType.EnergyShield, ModifierMode.Added, "EnergyShield", 55f), Mod("PNS059B", ModifierType.FireResistance, ModifierMode.Added, "Fire", 8f), Mod("PNS059C", ModifierType.ColdResistance, ModifierMode.Added, "Cold", 8f), Mod("PNS059D", ModifierType.LightningResistance, ModifierMode.Added, "Lightning", 8f)], false, 240, 460);
        AddNode(reg, "PNS060", "Tactical Cadence", "+10% Cooldown Reduction, -10% Resource Cost", "Utility", PassivePrerequisiteKind.Linked, "PNS059", [],
            [Mod("PNS060A", ModifierType.CooldownReduction, ModifierMode.Reduced, "All", 0.10f), Mod("PNS060B", ModifierType.ResourceCost, ModifierMode.Reduced, "Mana", 0.10f)], false, 320, 460);
        AddNode(reg, "PNS061", "Phantom Stride", "+140 Evasion, +20% Increased Evasion, +8% Attack Speed", "Utility", PassivePrerequisiteKind.Alternative, "PNS060", ["PNS062"],
            [Mod("PNS061A", ModifierType.Evasion, ModifierMode.Added, "Evasion", 140f), Mod("PNS061B", ModifierType.Evasion, ModifierMode.Increased, "Evasion", 0.20f), Mod("PNS061C", ModifierType.AttackSpeed, ModifierMode.Increased, "Attack", 0.08f)], false, 400, 430);
        AddNode(reg, "PNS062", "Iron Sentinel", "+12% Block Chance, +15% Block Effectiveness, +8% Physical Resistance", "Utility", PassivePrerequisiteKind.Alternative, "PNS060", ["PNS061"],
            [Mod("PNS062A", ModifierType.BlockChance, ModifierMode.Added, "Shield", 12f), Mod("PNS062B", ModifierType.BlockEffectiveness, ModifierMode.Added, "Shield", 15f), Mod("PNS062C", ModifierType.PhysicalResistance, ModifierMode.Added, "Physical", 8f)], false, 400, 490);
        AddNode(reg, "PNS063", "Sanctuary Aura", "+10% All Elemental Resistance, +10% Increased Health", "Utility", PassivePrerequisiteKind.Linked, "PNS060", [],
            [Mod("PNS063A", ModifierType.AllElementalResistance, ModifierMode.Added, "All", 10f), Mod("PNS063B", ModifierType.Health, ModifierMode.Increased, "Health", 0.10f)], false, 480, 460);
        AddNode(reg, "PNS064", "Timeless Bastion", "+18% Cooldown Reduction, -20% Resource Cost, +12% All Elemental Res, -10% Less Damage", "Utility", PassivePrerequisiteKind.Linked, "PNS063", [],
            [Mod("PNS064A", ModifierType.CooldownReduction, ModifierMode.Reduced, "All", 0.18f), Mod("PNS064B", ModifierType.ResourceCost, ModifierMode.Reduced, "Mana", 0.20f), Mod("PNS064C", ModifierType.AllElementalResistance, ModifierMode.Added, "All", 12f), Mod("PNS064D", ModifierType.DamageMultiplier, ModifierMode.Less, "All", 0.10f)], true, 560, 460);

        // Cardinal Hybrid Mastery Bridge 1: North (Attributes x Combat, PNS065-PNS067)
        AddNode(reg, "PNS065", "Arcane Edge", "+12% Attack & Spell Speed", "Attributes", PassivePrerequisiteKind.Linked, "PNS041", [],
            [Mod("PNS065A", ModifierType.AttackSpeed, ModifierMode.Increased, "Attack", 0.12f), Mod("PNS065B", ModifierType.SpellSpeed, ModifierMode.Increased, "Spell", 0.12f)], false, 640, 120);
        AddNode(reg, "PNS066", "Battle Trance", "+18% Elemental Damage, +35 Mana, +25 Accuracy", "Attributes", PassivePrerequisiteKind.Linked, "PNS065", [],
            [Mod("PNS066A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Fire", 0.18f), Mod("PNS066B", ModifierType.DamageMultiplier, ModifierMode.Increased, "Cold", 0.18f), Mod("PNS066C", ModifierType.DamageMultiplier, ModifierMode.Increased, "Lightning", 0.18f), Mod("PNS066D", ModifierType.Mana, ModifierMode.Added, "Mana", 35f), Mod("PNS066E", ModifierType.Accuracy, ModifierMode.Added, "Accuracy", 25f)], false, 720, 120);
        AddNode(reg, "PNS067", "Sovereign Conduit", "+25% More Critical Chance, +16% Attack & Spell Speed, +18% Resource Cost", "Attributes", PassivePrerequisiteKind.Linked, "PNS066", [],
            [Mod("PNS067A", ModifierType.CriticalChance, ModifierMode.More, "All", 0.25f), Mod("PNS067B", ModifierType.AttackSpeed, ModifierMode.Increased, "Attack", 0.16f), Mod("PNS067C", ModifierType.SpellSpeed, ModifierMode.Increased, "Spell", 0.16f), Mod("PNS067D", ModifierType.ResourceCost, ModifierMode.Increased, "Mana", 0.18f)], true, 800, 120);

        // Cardinal Hybrid Mastery Bridge 2: East (Combat x DoT, PNS068-PNS070)
        AddNode(reg, "PNS068", "Vicious Wounds", "+18% Physical & Acid Damage, +15% Damage over Time", "Combat", PassivePrerequisiteKind.Linked, "PNS016", [],
            [Mod("PNS068A", ModifierType.DamageMultiplier, ModifierMode.Increased, "Physical", 0.18f), Mod("PNS068B", ModifierType.DamageMultiplier, ModifierMode.Increased, "Acid", 0.18f), Mod("PNS068C", ModifierType.DamageOverTime, ModifierMode.Increased, "All", 0.15f)], false, 640, 260);
        AddNode(reg, "PNS069", "Venomous Precision", "+4% Critical Chance, +18% Chaos & Physical DoT Multiplier", "Combat", PassivePrerequisiteKind.Linked, "PNS068", [],
            [Mod("PNS069A", ModifierType.CriticalChance, ModifierMode.Added, "All", 4f), Mod("PNS069B", ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "Chaos", 0.18f), Mod("PNS069C", ModifierType.DamageOverTimeMultiplier, ModifierMode.Added, "Physical", 0.18f)], false, 720, 260);
        AddNode(reg, "PNS070", "Crimson Harvest", "Damage over Time can Critically Strike. +22% More Damage over Time, +30% Critical Multiplier, -15% Less Health", "Combat", PassivePrerequisiteKind.Linked, "PNS069", [],
            [Mod("PNS070A", ModifierType.DamageOverTime, ModifierMode.More, "All", 0.22f), Mod("PNS070B", ModifierType.CriticalMultiplier, ModifierMode.Added, "All", 0.30f), Mod("PNS070C", ModifierType.Health, ModifierMode.Less, "Health", 0.15f)], true, 800, 260,
            KeystoneRule.DoTCanCrit);

        // Cardinal Hybrid Mastery Bridge 3: South (DoT x Utility, PNS071-PNS073)
        AddNode(reg, "PNS071", "Blighted Carapace", "+12% Chaos & Acid Resistance, +45 Energy Shield", "DoT", PassivePrerequisiteKind.Linked, "PNS053", [],
            [Mod("PNS071A", ModifierType.ChaosResistance, ModifierMode.Added, "Chaos", 12f), Mod("PNS071B", ModifierType.AcidResistance, ModifierMode.Added, "Acid", 12f), Mod("PNS071C", ModifierType.EnergyShield, ModifierMode.Added, "EnergyShield", 45f)], false, 640, 400);
        AddNode(reg, "PNS072", "Miasma Ward", "+16% Damage over Time, +8% Cooldown Reduction, +30 Health", "DoT", PassivePrerequisiteKind.Linked, "PNS071", [],
            [Mod("PNS072A", ModifierType.DamageOverTime, ModifierMode.Increased, "All", 0.16f), Mod("PNS072B", ModifierType.CooldownReduction, ModifierMode.Reduced, "All", 0.08f), Mod("PNS072C", ModifierType.Health, ModifierMode.Added, "Health", 30f)], false, 720, 400);
        AddNode(reg, "PNS073", "Hollow Covenant", "+45% More Energy Shield, +18% Chaos Resistance, -25% Less Health", "DoT", PassivePrerequisiteKind.Linked, "PNS072", [],
            [Mod("PNS073A", ModifierType.EnergyShield, ModifierMode.More, "EnergyShield", 0.45f), Mod("PNS073B", ModifierType.ChaosResistance, ModifierMode.Added, "Chaos", 18f), Mod("PNS073C", ModifierType.Health, ModifierMode.Less, "Health", 0.25f)], true, 800, 400);

        // Cardinal Hybrid Mastery Bridge 4: West (Utility x Attributes, PNS074-PNS076)
        AddNode(reg, "PNS074", "Tempered Sinew", "+18 Strength, +55 Health, +6% Physical Resistance", "Utility", PassivePrerequisiteKind.Linked, "PNS036", [],
            [Mod("PNS074A", ModifierType.Strength, ModifierMode.Added, "Strength", 18f), Mod("PNS074B", ModifierType.Health, ModifierMode.Added, "Health", 55f), Mod("PNS074C", ModifierType.PhysicalResistance, ModifierMode.Added, "Physical", 6f)], false, 640, 540);
        AddNode(reg, "PNS075", "Unyielding Bulwark", "+10% Block Chance, +15% Increased Health", "Utility", PassivePrerequisiteKind.Linked, "PNS074", [],
            [Mod("PNS075A", ModifierType.BlockChance, ModifierMode.Added, "Shield", 10f), Mod("PNS075B", ModifierType.Health, ModifierMode.Increased, "Health", 0.15f)], false, 720, 540);
        AddNode(reg, "PNS076", "Colossus Oath", "+30% More Health, +15% Physical Resistance, -30% Less Evasion", "Utility", PassivePrerequisiteKind.Linked, "PNS075", [],
            [Mod("PNS076A", ModifierType.Health, ModifierMode.More, "Health", 0.30f), Mod("PNS076B", ModifierType.PhysicalResistance, ModifierMode.Added, "Physical", 15f), Mod("PNS076C", ModifierType.Evasion, ModifierMode.Less, "Evasion", 0.30f)], true, 800, 540);
    }

    private static void AddNode(
        ContentRegistry reg, string id, string enName, string enDesc, string branch,
        PassivePrerequisiteKind prereq, string prereqId, IReadOnlyList<string> alts,
        IReadOnlyList<Modifier> mods, bool isKeystone, float x, float y,
        KeystoneRule keystoneRule = KeystoneRule.None)
    {
        string nKey = $"loc.passive.{id.ToLowerInvariant()}.name";
        string dKey = $"loc.passive.{id.ToLowerInvariant()}.desc";
        Loc.Register(nKey, enName);
        Loc.Register(dKey, enDesc);

        reg.PassiveNodes[id] = new PassiveNodeData
        {
            Id = id, Name = nKey, Description = dKey, Branch = branch,
            Prerequisite = prereq, PrerequisiteNodeId = prereqId, AlternativeNodes = alts,
            Modifiers = mods, IsKeystone = isKeystone, KeystoneRule = keystoneRule, UiX = x, UiY = y
        };
    }
}
