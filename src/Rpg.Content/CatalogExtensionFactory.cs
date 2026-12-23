using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Content;

/// <summary>
/// Populates original catalog extensions for socketable gem Components, Monster Infrequents (MI),
/// and Currency Crafting Orbs without any external third-party database dependency.
/// </summary>
public static class CatalogExtensionFactory
{
    public static void PopulateCatalogExtensions(ContentRegistry reg)
    {
        string[] coreSkillTargets = ["SKL001", "SKL004", "SKL006"];

        if (reg.Components.Count == 0)
        {
            reg.Components["CMP001"] = new ItemComponentData(
                "CMP001", "Cinder Flint", [ItemSlot.MainHand, ItemSlot.OffHand],
                [
                    new Modifier { Id = "CMP001_FIRE", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Fire", Value = 0.25f },
                    new Modifier { Id = "CMP001_FLAT", Type = ModifierType.DamageAdded, Mode = ModifierMode.Added, AppliesTo = "Fire", Value = 5f }
                ],
                "Adds Fire damage & +1 Projectile (Gem Socket -> Core Skills).",
                coreSkillTargets, 1, 0, 0f, 0f, DamageType.Fire, Tier: 1, DropWeight: 75, MinAreaLevel: 1, ForgeCostDust: 5);

            reg.Components["CMP002"] = new ItemComponentData(
                "CMP002", "Slagplate Carapace", [ItemSlot.Helm, ItemSlot.Chest, ItemSlot.Gloves, ItemSlot.Boots],
                [
                    new Modifier { Id = "CMP002_FRES", Type = ModifierType.FireResistance, Mode = ModifierMode.Added, AppliesTo = "Fire", Value = 20f },
                    new Modifier { Id = "CMP002_PRES", Type = ModifierType.PhysicalResistance, Mode = ModifierMode.Added, AppliesTo = "Physical", Value = 8f }
                ],
                "Hardens armor & +0.8m AoE / +8% CDR (Gem Socket -> Core Skills).",
                coreSkillTargets, 0, 0, 0.8f, 0.08f, null, Tier: 1, DropWeight: 75, MinAreaLevel: 1, ForgeCostDust: 5);

            reg.Components["CMP003"] = new ItemComponentData(
                "CMP003", "Hallowed Marrow", [ItemSlot.Helm, ItemSlot.Chest],
                [
                    new Modifier { Id = "CMP003_CRES", Type = ModifierType.ChaosResistance, Mode = ModifierMode.Added, AppliesTo = "Chaos", Value = 18f },
                    new Modifier { Id = "CMP003_HP", Type = ModifierType.Health, Mode = ModifierMode.Added, AppliesTo = "Health", Value = 36f }
                ],
                "Purified relic converting Core Skills to Chaos & +1 Pierce.",
                coreSkillTargets, 0, 1, 0f, 0f, DamageType.Chaos, Tier: 1, DropWeight: 75, MinAreaLevel: 1, ForgeCostDust: 8);

            reg.Components["CMP004"] = new ItemComponentData(
                "CMP004", "Fallglass Residue", [ItemSlot.Helm, ItemSlot.RingLeft, ItemSlot.RingRight, ItemSlot.Amulet],
                [
                    new Modifier { Id = "CMP004_MP", Type = ModifierType.Mana, Mode = ModifierMode.Added, AppliesTo = "Mana", Value = 25f },
                    new Modifier { Id = "CMP004_ES", Type = ModifierType.EnergyShield, Mode = ModifierMode.Added, AppliesTo = "EnergyShield", Value = 24f }
                ],
                "Spectral residue granting +12% Cooldown Reduction & +1 Projectile.",
                coreSkillTargets, 1, 0, 0f, 0.12f, null, Tier: 1, DropWeight: 75, MinAreaLevel: 1, ForgeCostDust: 5);

            reg.Components["CMP005"] = new ItemComponentData(
                "CMP005", "Serrated Fang", [ItemSlot.MainHand],
                [
                    new Modifier { Id = "CMP005_PHYS", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Physical", Value = 0.20f },
                    new Modifier { Id = "CMP005_AS", Type = ModifierType.AttackSpeed, Mode = ModifierMode.Increased, AppliesTo = "Attack", Value = 0.08f }
                ],
                "Jagged trophy adding +2 Pierce across Core Skills.",
                coreSkillTargets, 0, 2, 0f, 0f, null, Tier: 2, DropWeight: 20, MinAreaLevel: 6, ForgeCostDust: 25);

            reg.Components["CMP006"] = new ItemComponentData(
                "CMP006", "Resonance Prism", [ItemSlot.Amulet, ItemSlot.RingLeft, ItemSlot.RingRight, ItemSlot.MainHand],
                [
                    new Modifier { Id = "CMP006_CAST", Type = ModifierType.SpellSpeed, Mode = ModifierMode.Increased, AppliesTo = "Spell", Value = 0.12f },
                    new Modifier { Id = "CMP006_ALL", Type = ModifierType.AllElementalResistance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 8f }
                ],
                "Resonant shard granting +1.0m AoE & +10% CDR to Core Skills.",
                coreSkillTargets, 0, 0, 1.0f, 0.10f, null, Tier: 2, DropWeight: 20, MinAreaLevel: 6, ForgeCostDust: 25);

            reg.Components["CMP007"] = new ItemComponentData(
                "CMP007", "Ashwarden's Core", [ItemSlot.MainHand],
                [
                    new Modifier { Id = "CMP007_DMG", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.18f },
                    new Modifier { Id = "CMP007_CRIT", Type = ModifierType.CriticalChance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 6f }
                ],
                "Mythic weapon gem granting +2 Projectiles & +1 Pierce to Core Skills.",
                coreSkillTargets, 2, 1, 0f, 0f, null, Tier: 4, DropWeight: 5, MinAreaLevel: 12, ForgeCostDust: 500);

            reg.Components["CMP008"] = new ItemComponentData(
                "CMP008", "Cinderbound Heart", [ItemSlot.Chest],
                [
                    new Modifier { Id = "CMP008_HP", Type = ModifierType.Health, Mode = ModifierMode.Increased, AppliesTo = "Health", Value = 0.10f },
                    new Modifier { Id = "CMP008_VIT", Type = ModifierType.DamageOverTime, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.22f }
                ],
                "Empowered chest gem granting +1.2m AoE & +10% CDR to Core Skills.",
                coreSkillTargets, 0, 0, 1.2f, 0.10f, null, Tier: 4, DropWeight: 5, MinAreaLevel: 12, ForgeCostDust: 500);
        }

        if (reg.MonsterInfrequents.Count == 0)
        {
        reg.MonsterInfrequents["MI001"] = new MonsterInfrequentData(
            "MI001",
            "Warlord's Cleaver",
            "BASE003",
            ["B01", "MON004"],
            0.06f,
            [
                new Modifier { Id = "MI001_PHYS", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Physical", Value = 0.32f },
                new Modifier { Id = "MI001_AS", Type = ModifierType.AttackSpeed, Mode = ModifierMode.Increased, AppliesTo = "Attack", Value = 0.14f }
            ],
            "Carved from obsidian iron carried by The Warlord's personal guard.");

        reg.MonsterInfrequents["MI002"] = new MonsterInfrequentData(
            "MI002",
            "High Cantor's Cinderbrand",
            "BASE001",
            ["B02", "MON002"],
            0.06f,
            [
                new Modifier { Id = "MI002_FIRE", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Fire", Value = 0.38f },
                new Modifier { Id = "MI002_CAST", Type = ModifierType.SpellSpeed, Mode = ModifierMode.Increased, AppliesTo = "Spell", Value = 0.12f }
            ],
            "An ember-channeled scepter wrested from Cinderwatch.");

        reg.MonsterInfrequents["MI003"] = new MonsterInfrequentData(
            "MI003",
            "Ossuary Bulwark",
            "BASE029",
            ["B03", "MON004"],
            0.06f,
            [
                new Modifier { Id = "MI003_BLK", Type = ModifierType.BlockChance, Mode = ModifierMode.Added, AppliesTo = "Shield", Value = 8f },
                new Modifier { Id = "MI003_HP", Type = ModifierType.Health, Mode = ModifierMode.Added, AppliesTo = "Health", Value = 65f }
            ],
            "Bone-fused bulwark torn from the Drowned Ossuary.");

        reg.MonsterInfrequents["MI004"] = new MonsterInfrequentData(
            "MI004",
            "Outlaw's Whisper Signet",
            "BASE023",
            ["SB01", "MON005"],
            0.05f,
            [
                new Modifier { Id = "MI004_CRIT", Type = ModifierType.CriticalChance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 5f },
                new Modifier { Id = "MI004_ALLR", Type = ModifierType.AllElementalResistance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 12f }
            ],
            "Stolen bandit-lord ring etched with Ward glyphs.");

        reg.MonsterInfrequents["MI005"] = new MonsterInfrequentData(
            "MI005",
            "Ilvara's Fang Kris",
            "BASE004",
            ["SB02", "MON003"],
            0.05f,
            [
                new Modifier { Id = "MI005_DOT", Type = ModifierType.DamageOverTime, Mode = ModifierMode.Increased, AppliesTo = "Chaos", Value = 0.35f },
                new Modifier { Id = "MI005_ACID", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Acid", Value = 0.25f }
            ],
            "Venom-kissed blade prized by Void-touched assassins.");

        reg.MonsterInfrequents["MI006"] = new MonsterInfrequentData(
            "MI006",
            "Caldera Bastion Plate",
            "BASE012",
            ["B04", "B05", "B06"],
            0.40f,
            [
                new Modifier { Id = "MI006_HP", Type = ModifierType.Health, Mode = ModifierMode.Added, AppliesTo = "Health", Value = 85f },
                new Modifier { Id = "MI006_PRES", Type = ModifierType.PhysicalResistance, Mode = ModifierMode.Added, AppliesTo = "Physical", Value = 10f }
            ],
            "Living carapace plate tempered in the Resonance Calderas.");

        reg.MonsterInfrequents["MI007"] = new MonsterInfrequentData(
            "MI007",
            "Rimeglass Scepter",
            "BASE002",
            ["MON014", "MON015", "B05"],
            0.06f,
            [
                new Modifier { Id = "MI007_COLD", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Cold", Value = 0.36f },
                new Modifier { Id = "MI007_CRES", Type = ModifierType.ColdResistance, Mode = ModifierMode.Added, AppliesTo = "Cold", Value = 12f }
            ],
            "Fractured Stillmere glass that holds winter inside its iron spine.");

        reg.MonsterInfrequents["MI008"] = new MonsterInfrequentData(
            "MI008",
            "Mire-Etched Grips",
            "BASE014",
            ["MON016", "MON017", "MON011"],
            0.06f,
            [
                new Modifier { Id = "MI008_ACID", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Acid", Value = 0.30f },
                new Modifier { Id = "MI008_DOT", Type = ModifierType.DamageOverTime, Mode = ModifierMode.Increased, AppliesTo = "All", Value = 0.22f }
            ],
            "Tanned hide gauntlets soaked in Weeping Fen seepage until their seams turned green.");

        reg.MonsterInfrequents["MI009"] = new MonsterInfrequentData(
            "MI009",
            "Phalanx Iron Greaves",
            "BASE017",
            ["MON012", "B01"],
            0.06f,
            [
                new Modifier { Id = "MI009_HP", Type = ModifierType.Health, Mode = ModifierMode.Added, AppliesTo = "Health", Value = 60f },
                new Modifier { Id = "MI009_PRES", Type = ModifierType.PhysicalResistance, Mode = ModifierMode.Added, AppliesTo = "Physical", Value = 12f }
            ],
            "Heavy lockstep boots salvaged from the Pass of Spears garrison.");

        reg.MonsterInfrequents["MI010"] = new MonsterInfrequentData(
            "MI010",
            "Conduit Resonance Pendant",
            "BASE020",
            ["MON013", "MON005"],
            0.05f,
            [
                new Modifier { Id = "MI010_LIGHT", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Lightning", Value = 0.34f },
                new Modifier { Id = "MI010_CAST", Type = ModifierType.SpellSpeed, Mode = ModifierMode.Increased, AppliesTo = "Spell", Value = 0.12f }
            ],
            "A copper relay coil that still hums with ungrounded Roarcliff arcs.");

        reg.MonsterInfrequents["MI011"] = new MonsterInfrequentData(
            "MI011",
            "Cantor's Ash-Cowl",
            "BASE008",
            ["MON009", "MON008", "B02"],
            0.06f,
            [
                new Modifier { Id = "MI011_FIRE", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Fire", Value = 0.28f },
                new Modifier { Id = "MI011_ALLR", Type = ModifierType.AllElementalResistance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 12f }
            ],
            "Brass-veiled hood worn by Choir singers beneath the crater ashfall.");

        reg.MonsterInfrequents["MI012"] = new MonsterInfrequentData(
            "MI012",
            "Glass-Fang Edge",
            "BASE005",
            ["MON007", "MON018", "B06"],
            0.05f,
            [
                new Modifier { Id = "MI012_PHYS", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Physical", Value = 0.30f },
                new Modifier { Id = "MI012_CRIT", Type = ModifierType.CriticalChance, Mode = ModifierMode.Added, AppliesTo = "All", Value = 6f }
            ],
            "A jagged fallglass blade honed on folded-road stone.");

        }

        if (reg.CraftingOrbs.Count == 0)
        {
            reg.CraftingOrbs["ORB_TRANS"] = new CurrencyOrbData("ORB_TRANS", CurrencyOrbType.Transmutation, "Kindling Mark", "Upgrades Common gear to Magic (1P + 1S affixes, T2-T4).");
            reg.CraftingOrbs["ORB_ALT"] = new CurrencyOrbData("ORB_ALT", CurrencyOrbType.Alteration, "Cinderwake Spark", "Reforges all affixes on a Magic item (1P + 1S, T2-T4).");
            reg.CraftingOrbs["ORB_REGAL"] = new CurrencyOrbData("ORB_REGAL", CurrencyOrbType.Regal, "Ashen Seal", "Upgrades Magic gear to Rare and adds 1 T1-T2 affix.");
            reg.CraftingOrbs["ORB_ALCH"] = new CurrencyOrbData("ORB_ALCH", CurrencyOrbType.Alchemy, "Furnace Bloom", "Upgrades Common gear directly to Rare (2P + 2S, T1-T3).");
            reg.CraftingOrbs["ORB_CHAOS"] = new CurrencyOrbData("ORB_CHAOS", CurrencyOrbType.Chaos, "Sundering Ember", "Reforges all Rare affixes (preserves Ashmarked Relic & Component).");
            reg.CraftingOrbs["ORB_EXALT"] = new CurrencyOrbData("ORB_EXALT", CurrencyOrbType.Exalted, "Sovereign Brand", "Augments a Rare item with an extra T1-T2 affix (up to 6).");
        }
    }
}
