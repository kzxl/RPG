namespace Rpg.Core.World;

public enum NpcRole
{
    HubGuide,
    WardenArchivist,
    CrystalAssayer,
    CrucibleSmith,
    ChoirCommander,
    LoreFragment
}

public sealed record NpcDialogueLine(
    string Id,
    string VoiceCode,
    string Text,
    string? UnlockCondition = null,
    string? TextKey = null);

public sealed record NpcDefinition(
    string Id,
    string Name,
    string Title,
    string Faction,
    string AreaId,
    float WorldX,
    float WorldY,
    NpcRole Role,
    string? QuickActionScreen,
    string SpriteId,
    IReadOnlyList<NpcDialogueLine> Lines,
    string? NameKey = null,
    string? TitleKey = null,
    string? FactionKey = null);

/// <summary>
/// Canonical NPC roster aligned to docs/21_Narrative_Bible.md and docs/27_Canonical_Ash_Lore_and_Flame_Crystal_Economy.md.
/// All NPC lines use registered voices (V0-V5) and zero third-party trademarks.
/// </summary>
public static class NpcCatalog
{
    public static IReadOnlyList<NpcDefinition> DefaultNpcs { get; } =
    [
        new(
            Id: "NPC_BREN",
            Name: "Quartermaster Bren",
            Title: "Camp Quartermaster",
            Faction: "Wardens",
            AreaId: "AR15",
            WorldX: -2.5f,
            WorldY: 0.8f,
            Role: NpcRole.CrystalAssayer,
            QuickActionScreen: "Market",
            SpriteId: "NPC_ASSAYER",
            Lines:
            [
                new("BRN_1", "V2", "Keep your crystal receipts dry; the camp ledger dislikes smudges."),
                new("BRN_2", "V2", "Trade fairly, and the watch will remember your name.")
            ]),
        new(
            Id: "NPC_VEYRA",
            Name: "Forge-Warden Veyra",
            Title: "Keeper of the Camp Forge",
            Faction: "Wardens",
            AreaId: "AR15",
            WorldX: 2.0f,
            WorldY: -2.4f,
            Role: NpcRole.CrucibleSmith,
            QuickActionScreen: "Inventory",
            SpriteId: "NPC_SMITH",
            Lines:
            [
                new("VEY_1", "V0", "Set the cracked pieces aside; I will sort them by the morning bell."),
                new("VEY_2", "V0", "A steady heat saves more steel than a hurried hand.")
            ]),
        new(
            Id: "NPC_SOREN",
            Name: "Sanctum Keeper Soren",
            Title: "Keeper of the Hearth Lamps",
            Faction: "Hearthfall",
            AreaId: "AR16",
            WorldX: -2.5f,
            WorldY: 0.8f,
            Role: NpcRole.HubGuide,
            QuickActionScreen: "Map",
            SpriteId: "NPC_ODVAR",
            Lines:
            [
                new("SOR_1", "V3", "The lamps mark a clear path through the snow."),
                new("SOR_2", "V3", "Rest here before taking the high road east.")
            ]),
        new(
            Id: "NPC_MARA",
            Name: "Archivist Mara",
            Title: "Sanctum Record Keeper",
            Faction: "Wardens",
            AreaId: "AR16",
            WorldX: 2.8f,
            WorldY: 0.6f,
            Role: NpcRole.WardenArchivist,
            QuickActionScreen: "Lore",
            SpriteId: "NPC_ROOK",
            Lines:
            [
                new("MAR_1", "V2", "I keep each travel record beside its matching seal."),
                new("MAR_2", "V2", "Bring me a name, and I will find the page.")
            ]),
        new(
            Id: "NPC_ODVAR",
            Name: "Reeve Odvar Stenn",
            Title: "Keeper of Bells & Doors",
            Faction: "Hearthfall",
            AreaId: "AR04",
            WorldX: -2.5f,
            WorldY: 0.8f,
            Role: NpcRole.HubGuide,
            QuickActionScreen: "Map",
            SpriteId: "NPC_ODVAR",
            Lines:
            [
                new("ODV_1", "V3", "One Flame Crystal pays the wick till dawn, two patch the frame — bar your bolt before the bell and never shout a vanished name."),
                new("ODV_2", "V3", "Hearthfall counts doors, never heroes. Step east along the Glass March when the ash settles low enough to see the wagons.")
            ]),
        new(
            Id: "NPC_ROOK",
            Name: "Captain Ilyen Rook",
            Title: "Keeper of Accounts",
            Faction: "Wardens",
            AreaId: "AR04",
            WorldX: 2.8f,
            WorldY: 0.6f,
            Role: NpcRole.WardenArchivist,
            QuickActionScreen: "Lore",
            SpriteId: "NPC_ROOK",
            Lines:
            [
                new("ROK_1", "V2", "After-action summary stands unchanged: gate shut at the fourth bell. Columns inside were counted. Those beyond the bend were not."),
                new("ROK_2", "V2", "The Emberwake shard bound inside the Keep was never meant to survive in a pack. Report whatever resonates at the dial.")
            ]),
        new(
            Id: "NPC_ASSAYER",
            Name: "Master Assayer Halv",
            Title: "Lantern-Weighing Guild",
            Faction: "Hearthfall",
            AreaId: "AR04",
            WorldX: -0.4f,
            WorldY: -2.5f,
            Role: NpcRole.CrystalAssayer,
            QuickActionScreen: "Market",
            SpriteId: "NPC_ASSAYER",
            Lines:
            [
                new("ASY_1", "V3", "Drops like rain, cools the skin, swallows tallow, rings like pin. Bring pure Flame Crystal — dead Old Kingdom gold buys nothing here."),
                new("ASY_2", "V0", "Every escrow trade and Shared Stash deposit is stamped twice in chalk and iron. One hundred Flame Dust equal one Flame Crystal.")
            ]),
        new(
            Id: "NPC_SMITH",
            Name: "Cinder-Smith Tarek",
            Title: "Ash Crucible Keeper",
            Faction: "Hearthfall",
            AreaId: "AR04",
            WorldX: 2.0f,
            WorldY: -2.4f,
            Role: NpcRole.CrucibleSmith,
            QuickActionScreen: "Inventory",
            SpriteId: "NPC_SMITH",
            Lines:
            [
                new("SMT_1", "V0", "Feed broken gear into the Ash Crucible. Metal remembers its grain when warmed by Flame Crystal, yielding dust, sand, and lost blueprints."),
                new("SMT_2", "V0", "Ashmarked Relics keep their carrier-bound traits through reforging. Unique relics will not soften — they are fixed memories of AF 0.")
            ]),
        new(
            Id: "NPC_CORVIN",
            Name: "High Cantor Corvin",
            Title: "Voice of the Second Baptism",
            Faction: "Ashen Choir",
            AreaId: "AR06",
            WorldX: 4.0f,
            WorldY: -2.0f,
            Role: NpcRole.ChoirCommander,
            QuickActionScreen: null,
            SpriteId: "NPC_CORVIN",
            Lines:
            [
                new("CRV_1", "V1", "Do not close your shutter against the warm sky. The eastbound wagons have already left; sing louder, Rapt, until the last unbeliever is warm."),
                new("CRV_2", "V1", "I stood at the outer lamp and listened to nothing answering me — no, hold the stair, while the Hymn crosses the water.")
            ]),
        new(
            Id: "NPC_ILVARA_LECTERN",
            Name: "Ilvara's Marginalia",
            Title: "Torn Synod Folio",
            Faction: "Argent Synod",
            AreaId: "AR02",
            WorldX: 6.5f,
            WorldY: -1.5f,
            Role: NpcRole.LoreFragment,
            QuickActionScreen: null,
            SpriteId: "PROP_RESONANCE_DIAL",
            Lines:
            [
                new("ILV_1", "V4", "The lower boundary no longer answers the plumb. The Deep leans beneath the bone-house, and twice the figures tell me the ridge must fuse."),
                new("ILV_2", "V4", "Tell the motherhouse across the water that the binding holds only while the bearer forgets he has a choice, and if the shard ever leaves his chest—")
            ]),
        new(
            Id: "NPC_ELIRA",
            Name: "Chronicler Elira",
            Title: "Hearthfall Lorekeeper",
            Faction: "Hearthfall",
            AreaId: "AR04",
            WorldX: 2.2f,
            WorldY: 2.8f,
            Role: NpcRole.WardenArchivist,
            QuickActionScreen: "Lore",
            SpriteId: "NPC_ROOK",
            Lines:
            [
                new("ELI_1", "V2", "Every lamp in Hearthfall has a ledger line. When one gutters out unrecorded, I walk the street until I learn whose door went dark."),
                new("ELI_2", "V3", "Bring me torn pages, warm ash rubbings, or a name the bells forgot. The codex grows one careful line at a time.")
            ]),
        new(
            Id: "NPC_KESTREL",
            Name: "Scout-Captain Kestrel",
            Title: "Waterline Recon Officer",
            Faction: "Wardens",
            AreaId: "AR15",
            WorldX: 2.8f,
            WorldY: 1.2f,
            Role: NpcRole.WardenArchivist,
            QuickActionScreen: "Map",
            SpriteId: "NPC_ROOK",
            Lines:
            [
                new("KES_1", "V2", "Scouting report: the crypt stairs flood two steps higher each night. Mark your route before the black water marks it for you."),
                new("KES_2", "V2", "Count what crawls out of the drains and report the tally. Numbers keep this camp alive longer than courage.")
            ]),
        new(
            Id: "NPC_ORIN",
            Name: "Lamp-Binder Orin",
            Title: "Wellspring Apothecary",
            Faction: "Hearthfall",
            AreaId: "AR15",
            WorldX: -0.2f,
            WorldY: 2.6f,
            Role: NpcRole.HubGuide,
            QuickActionScreen: "Inventory",
            SpriteId: "NPC_ODVAR",
            Lines:
            [
                new("ORN_1", "V3", "Tallow, salt, and a pinch of Flame Dust — bind the wick tight and the lamp will outlast the fog on the ramp."),
                new("ORN_2", "V3", "Drink slowly and keep your flask corked. The wellspring tonic remembers warmth better than the water below.")
            ]),
        new(
            Id: "NPC_TORVIK",
            Name: "Rift-Surveyor Torvik",
            Title: "Northern Breaches Guide",
            Faction: "Wardens",
            AreaId: "AR16",
            WorldX: -0.4f,
            WorldY: -2.5f,
            Role: NpcRole.WardenArchivist,
            QuickActionScreen: "Map",
            SpriteId: "NPC_ASSAYER",
            Lines:
            [
                new("TOR_1", "V2", "Survey note: the northern roads disagree with my chains by a full league. Trust the lanterns, not the milestones."),
                new("TOR_2", "V2", "Four wounds lie north of this haven. I chart their edges so the next courier knows where the ground stops listening.")
            ]),
        new(
            Id: "NPC_SELA",
            Name: "Relic-Broker Sela",
            Title: "Ashmarked Factor",
            Faction: "Hearthfall",
            AreaId: "AR16",
            WorldX: 2.2f,
            WorldY: -2.4f,
            Role: NpcRole.CrystalAssayer,
            QuickActionScreen: "Market",
            SpriteId: "NPC_SMITH",
            Lines:
            [
                new("SEL_1", "V0", "Ashmarked Relics travel far in sealed crates. Show me the carrier mark and I will name a fair price in Flame Crystal."),
                new("SEL_2", "V3", "Couriers trade rumors with their ledgers here. Mine are cheaper, and most of them are even true.")
            ])
    ];

    public static IReadOnlyList<NpcDefinition> GetByArea(string? areaId)
    {
        if (string.IsNullOrWhiteSpace(areaId)) return DefaultNpcs;
        return DefaultNpcs
            .Where(n => n.AreaId.Equals(areaId.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}
