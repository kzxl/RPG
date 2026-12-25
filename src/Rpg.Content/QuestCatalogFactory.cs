using System.Text.Json;
using Rpg.Core.Common;
using Rpg.Core.World;

namespace Rpg.Content;

/// <summary>
/// Seeds canonical data-driven NPCs (aligned with docs/27) and the Act I-III + Endgame quest DAG.
/// </summary>
public static class QuestCatalogFactory
{
    /// <summary>
    /// Conditional story dialogue appended to town NPCs as the campaign advances.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<NpcDialogueLine>> StoryLines =
        new Dictionary<string, IReadOnlyList<NpcDialogueLine>>(StringComparer.Ordinal)
        {
            ["NPC_BREN"] =
            [
                new("BRN_3", "V2", "Word came down the ramp that the Bastion fell quiet. Stock up on wicks; the waterline will not wait for your thanks.", UnlockCondition: "flag:ACT1_COMPLETE"),
                new("BRN_4", "V2", "The crypt crews came back with full packs and fewer names. Whatever you did below, the ledger finally balances.", UnlockCondition: "flag:ACT2_COMPLETE")
            ],
            ["NPC_VEYRA"] =
            [
                new("VEY_3", "V0", "Steel from the drowned halls arrives pitted and cold. Leave it with me overnight and it will remember its edge.", UnlockCondition: "flag:ACT1_COMPLETE"),
                new("VEY_4", "V0", "The Ossuary King's guard wore iron older than this camp. I kept one buckle to study the temper.", UnlockCondition: "flag:ACT2_COMPLETE")
            ],
            ["NPC_SOREN"] =
            [
                new("SOR_3", "V3", "The high road is open now. Every lamp along the pass burns for those who climbed it before you.", UnlockCondition: "flag:ACT2_COMPLETE"),
                new("SOR_4", "V3", "The Keep is silent, and the snow falls softer for it. Rest; the north will still be broken tomorrow.", UnlockCondition: "flag:ACT3_COMPLETE")
            ],
            ["NPC_MARA"] =
            [
                new("MAR_3", "V2", "Your name now sits beside the Warlord's seal in my records. I filed it under survivors, not heroes.", UnlockCondition: "flag:ACT3_COMPLETE"),
                new("MAR_4", "V2", "Four breach reports arrived in one night, each in a different hand. I am matching them seal by seal.", UnlockCondition: "flag:ENDGAME_INITIATED")
            ],
            ["NPC_ELIRA"] =
            [
                new("ELI_3", "V3", "You crossed the Ashen Fields with your name intact. I wrote it on a fresh page, in ink that does not fade.", UnlockCondition: "flag:PROLOGUE_DONE"),
                new("ELI_4", "V2", "The Answering Flame has fallen. I am recording the hymn's last verse before anyone learns to sing it again.", UnlockCondition: "flag:ACT1_COMPLETE"),
                new("ELI_5", "V2", "The breaches are sealed. For the first time since the Fall, the codex has an ending worth copying twice.", UnlockCondition: "flag:ENDGAME_BREACHES_SEALED")
            ],
            ["NPC_KESTREL"] =
            [
                new("KES_3", "V2", "Recon update: the waterline is holding below the third step. Your work in the crypt bought us a dry season.", UnlockCondition: "flag:ACT2_COMPLETE"),
                new("KES_4", "V2", "Northern patrols report four fractures awake. I am rotating my best scouts to Frosthollow.", UnlockCondition: "flag:ENDGAME_INITIATED")
            ],
            ["NPC_ORIN"] =
            [
                new("ORN_3", "V3", "The fog lifted from the ramp the night the Ossuary King fell. My lamps burn steadier for it.", UnlockCondition: "flag:ACT2_COMPLETE"),
                new("ORN_4", "V3", "Even sealed wounds leak cold. Take an extra tonic before you walk the folded mile again.", UnlockCondition: "flag:ENDGAME_BREACHES_SEALED")
            ],
            ["NPC_TORVIK"] =
            [
                new("TOR_3", "V2", "With the Keep broken, my chains finally agree with the road for three full leagues. Then they stop.", UnlockCondition: "flag:ACT3_COMPLETE"),
                new("TOR_4", "V2", "Stillmere, Roarcliff, Weeping Fen, Deepmouth — all four are charted and awake. Choose your first wound carefully.", UnlockCondition: "flag:ENDGAME_INITIATED"),
                new("TOR_5", "V2", "The breaches have closed their edges. I will redraw the north, and this time the map will hold.", UnlockCondition: "flag:ENDGAME_BREACHES_SEALED")
            ],
            ["NPC_SELA"] =
            [
                new("SEL_3", "V0", "Relics from the Warlord's Keep are flooding the market. Sell now, before every courier carries one.", UnlockCondition: "flag:ACT3_COMPLETE"),
                new("SEL_4", "V3", "Breach-touched relics hum when you hold them close. I pay double for any that still hum by morning.", UnlockCondition: "flag:ENDGAME_INITIATED")
            ]
        };

    public static void PopulateNpcsAndQuests(ContentRegistry reg)
    {
        if (reg.Npcs.Count == 0)
        {
            foreach (var npc in NpcCatalog.DefaultNpcs)
            {
                if (npc.Id == "NPC_ODVAR")
                {
                    var lines = npc.Lines.ToList();
                    lines.Add(new NpcDialogueLine(
                        "ODV_3",
                        "V3",
                        "The Watch bells stopped ringing after the Warlord's shard shattered. Whatever Draeven held back, the dial on the north square now remembers six more doors.",
                        UnlockCondition: "flag:B01_DEFEATED"));
                    reg.Npcs[npc.Id] = npc with { Lines = lines };
                }
                else if (npc.Id == "NPC_CORVIN")
                {
                    var lines = npc.Lines.ToList();
                    lines.Add(new NpcDialogueLine(
                        "CRV_3",
                        "V1",
                        "Break the brazier if you must — the ember-tithe wagons already cleared the eastern bend, and the Hymn carries farther than fire.",
                        UnlockCondition: "flag:B02_DEFEATED"));
                    reg.Npcs[npc.Id] = npc with { Lines = lines };
                }
                else if (npc.Id == "NPC_ROOK")
                {
                    var lines = npc.Lines.ToList();
                    lines.Add(new NpcDialogueLine(
                        "ROK_3",
                        "V2",
                        "The Answering Flame fell mid-hymn. Proceed beneath the waterline — the Sunken Crypt and Drowned Ossuary answer no gate seal.",
                        UnlockCondition: "flag:B02_DEFEATED"));
                    lines.Add(new NpcDialogueLine(
                        "ROK_5",
                        "V2",
                        "Before you take the Pass of Spears, read my Account: my pen skipped an hour at the fourth bell. Check the gate iron — you will find two closure times.",
                        UnlockCondition: "flag:ACT2_COMPLETE"));
                    lines.Add(new NpcDialogueLine(
                        "ROK_4",
                        "V2",
                        "Log entry appended: past the Keep's gate, a vertical echo repeats itself without closing. We call it the Endless Spire. Entry costs nothing; every fifth floor holds a keeper. Report floor five.",
                        UnlockCondition: "flag:B01_DEFEATED"));
                    reg.Npcs[npc.Id] = npc with { Lines = lines };
                }
                else if (npc.Id == "NPC_ASSAYER")
                {
                    var lines = npc.Lines.ToList();
                    lines.Add(new NpcDialogueLine(
                        "ASY_3",
                        "V3",
                        "The Keep's shard rings against six distant wounds now. Set the Resonance Dial to Ashglass first — weigh what comes back before waking the northern four.",
                        UnlockCondition: "flag:B01_DEFEATED"));
                    lines.Add(new NpcDialogueLine(
                        "ASY_4",
                        "V3",
                        "The caldera shard answered clean. Four breaches wake together now — Stillmere, Roarcliff, Weeping Fen, Deepmouth — and beyond them the folded mile awaits.",
                        UnlockCondition: "flag:ENDGAME_INITIATED"));
                    reg.Npcs[npc.Id] = npc with { Lines = lines };
                }
                else if (npc.Id == "NPC_SMITH")
                {
                    var lines = npc.Lines.ToList();
                    lines.Add(new NpcDialogueLine(
                        "SMT_3",
                        "V0",
                        "With the Warlord's shard unchained, the Ash Crucible wakes to four families: Iron Shard, Ash Hide, Fallglass Dust, and Void Essence. Test pairings in the basin to recover CMP blueprints; mastery sharpens every salvage.",
                        UnlockCondition: "flag:B01_DEFEATED"));
                    reg.Npcs[npc.Id] = npc with { Lines = lines };
                }
                else if (StoryLines.TryGetValue(npc.Id, out var storyLines))
                {
                    var lines = npc.Lines.ToList();
                    lines.AddRange(storyLines);
                    reg.Npcs[npc.Id] = npc with { Lines = lines };
                }
                else
                {
                    reg.Npcs[npc.Id] = npc;
                }
            }
        }

        if (reg.Quests.Count > 0) return;

        AddQuest(reg, "QST_PROLOGUE_01", "ACT01", QuestCategory.Main,
            "Prologue: Ashen Fields",
            "Cross the smoldering Ashen Fields and reach Hearthfall Sanctuary.",
            minLevel: 1, prereqs: [], reqFlags: [],
            giverNpc: null, turnInNpc: "NPC_ODVAR", autoAccept: true,
            steps:
            [
                new QuestStepDef("STP_PRO_1", "loc.qst.pro01.step1", "AR01",
                [
                    RegObj("OBJ_PRO_CACHE", QuestObjectiveKind.InteractProp, "SUPPLY_CACHE", 1, optional: true, "Open the Wayfarer Supply Cache"),
                    RegObj("OBJ_PRO_HUB", QuestObjectiveKind.EnterArea, "AR04", 1, optional: false, "Reach Hearthfall Sanctuary (AR04)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 120, FlameDust: 50, UnlockWaypointIds: ["AR04", "AR05"], SetFlags: ["PROLOGUE_DONE"]));

        AddQuest(reg, "QST_ACT1_01", "ACT01", QuestCategory.Main,
            "The Glass March",
            "Intercept Furnace-Speaker Vael along the eastbound ember-tithe road and reach Cinderwatch Bastion.",
            minLevel: 1, prereqs: ["QST_PROLOGUE_01"], reqFlags: [],
            giverNpc: "NPC_ODVAR", turnInNpc: "NPC_ODVAR", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_A1_01", "loc.qst.a1_01.step1", "AR05",
                [
                    RegObj("OBJ_A1_SB01", QuestObjectiveKind.KillBoss, "SB01", 1, false, "Defeat Furnace-Speaker Vael (AR05)"),
                    RegObj("OBJ_A1_AR06", QuestObjectiveKind.EnterArea, "AR06", 1, false, "Reach Cinderwatch Bastion (AR06)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 260, FlameDust: 100, UnlockWaypointIds: ["AR06"], SetFlags: ["ACT1_ROAD_CLEARED"]));

        AddQuest(reg, "QST_ACT1_02", "ACT01", QuestCategory.Main,
            "The Answering Flame",
            "Confront B02 The Answering Flame inside Cinderwatch Bastion as Corvin withdraws east, then report to Captain Ilyen Rook.",
            minLevel: 1, prereqs: ["QST_ACT1_01"], reqFlags: [],
            giverNpc: "NPC_ODVAR", turnInNpc: "NPC_ROOK", autoAccept: true,
            steps:
            [
                new QuestStepDef("STP_A1_02", "loc.qst.a1_02.step1", "AR06",
                [
                    RegObj("OBJ_A1_B02", QuestObjectiveKind.KillBoss, "B02", 1, false, "Slay B02 The Answering Flame (AR06)", ["B02_DEFEATED"])
                ])
            ],
            rewards: new QuestRewardDef(Xp: 500, FlameDust: 150, PassivePoints: 1, UnlockActId: "ACT01", UnlockWaypointIds: ["AR15", "AR02"], SetFlags: ["ACT1_COMPLETE"]));

        AddQuest(reg, "QST_ACT2_01", "ACT02", QuestCategory.Main,
            "Beneath the Waterline",
            "Recover Ilvara's marginalia, clear Kennel-Master Vorn in AR02, defeat B03 The Ossuary King in AR07, and hear Rook's Account of the skipped hour.",
            minLevel: 1, prereqs: ["QST_ACT1_02"], reqFlags: [],
            giverNpc: "NPC_ROOK", turnInNpc: "NPC_ROOK", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_A2_01", "loc.qst.a2_01.step1", "AR02",
                [
                    RegObj("OBJ_A2_ILVARA", QuestObjectiveKind.TalkNpc, "NPC_ILVARA_LECTERN", 1, false, "Inspect Ilvara's Marginalia (AR02)"),
                    RegObj("OBJ_A2_SB02", QuestObjectiveKind.KillBoss, "SB02", 1, false, "Slay Kennel-Master Vorn (AR02)")
                ]),
                new QuestStepDef("STP_A2_02", "loc.qst.a2_01.step2", "AR07",
                [
                    RegObj("OBJ_A2_B03", QuestObjectiveKind.KillBoss, "B03", 1, false, "Slay B03 The Ossuary King (AR07) and return for Rook's Account", ["B03_DEFEATED"])
                ])
            ],
            rewards: new QuestRewardDef(Xp: 900, FlameDust: 250, PassivePoints: 1, UnlockActId: "ACT02", UnlockWaypointIds: ["AR16", "AR08"], SetFlags: ["ACT2_COMPLETE"]));

        AddQuest(reg, "QST_ACT3_01", "ACT03", QuestCategory.Main,
            "The Bound Gate",
            "Cross the Pass of Spears (AR08) to inspect the gate's two closure times, then shatter the shard binding Draeven, The Warlord (B01), inside Warlord's Keep (AR03).",
            minLevel: 1, prereqs: ["QST_ACT2_01"], reqFlags: [],
            giverNpc: "NPC_ROOK", turnInNpc: "NPC_ODVAR", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_A3_01", "loc.qst.a3_01.step1", "AR08",
                [
                    RegObj("OBJ_A3_AR08", QuestObjectiveKind.EnterArea, "AR08", 1, false, "Cross the Pass of Spears (AR08) and inspect the double-scratched gate")
                ]),
                new QuestStepDef("STP_A3_02", "loc.qst.a3_01.step2", "AR03",
                [
                    RegObj("OBJ_A3_B01", QuestObjectiveKind.KillBoss, "B01", 1, false, "Break the shard binding B01 The Warlord (AR03)", ["B01_DEFEATED"])
                ])
            ],
            rewards: new QuestRewardDef(Xp: 1500, FlameDust: 400, PassivePoints: 2, UnlockActId: "ACT03", UnlockWaypointIds: ["AR09"], SetFlags: ["ACT3_COMPLETE"]));

        AddQuest(reg, "QST_ENDGAME_01", "ACT03", QuestCategory.Main,
            "Resonance Sites",
            "Enter Ashglass Caldera (AR09) via the Resonance Dial and defeat B04 The Cinder-Stuck to unseal the northern four breaches.",
            minLevel: 1, prereqs: ["QST_ACT3_01"], reqFlags: [],
            giverNpc: "NPC_ASSAYER", turnInNpc: "NPC_ASSAYER", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_END_01", "loc.qst.end01.step1", "AR09",
                [
                    RegObj("OBJ_END_B04", QuestObjectiveKind.KillBoss, "B04", 1, false, "Defeat B04 The Cinder-Stuck (AR09)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 2000, FlameDust: 600, DropTableId: DropTableCatalogFactory.IdCurrencyPool, UnlockWaypointIds: ["AR10", "AR11", "AR12", "AR13"], SetFlags: ["ENDGAME_INITIATED"]));

        AddQuest(reg, "QST_ENDGAME_02", "ACT03", QuestCategory.Main,
            "Chorus of the Breaches",
            "Silence B05 The Plane-Bound Chorus across AR10-AR13, then cross The Sundered Mile (AR14) to defeat B06 The Mile-Warden.",
            minLevel: 1, prereqs: ["QST_ENDGAME_01"], reqFlags: [],
            giverNpc: "NPC_ASSAYER", turnInNpc: "NPC_ASSAYER", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_END_02A", "loc.qst.end02.step1", "AR10",
                [
                    RegObj("OBJ_END_B05", QuestObjectiveKind.KillBoss, "B05", 1, false, "Silence B05 The Plane-Bound Chorus (AR10-AR13)")
                ]),
                new QuestStepDef("STP_END_02B", "loc.qst.end02.step2", "AR14",
                [
                    RegObj("OBJ_END_B06", QuestObjectiveKind.KillBoss, "B06", 1, false, "Defeat B06 The Mile-Warden (AR14)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 3000, FlameDust: 900, DropTableId: DropTableCatalogFactory.IdComponentPool, SetFlags: ["ENDGAME_BREACHES_SEALED"]));

        AddQuest(reg, "QST_ENDGAME_03", "ACT03", QuestCategory.Main,
            "Ascent of the Endless Spire",
            "Enter the Endless Spire from Hearthfall Sanctuary and defeat the milestone keeper on floor 5 for Captain Ilyen Rook.",
            minLevel: 1, prereqs: ["QST_ACT3_01"], reqFlags: [],
            giverNpc: "NPC_ROOK", turnInNpc: "NPC_ROOK", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_END_03", "loc.qst.end03.step1", "AR04",
                [
                    RegObj("OBJ_END_SPIRE5", QuestObjectiveKind.InteractProp, "SPIRE_FLOOR_5", 1, false, "Clear floor 5 of the Endless Spire")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 2500, FlameDust: 750, DropTableId: DropTableCatalogFactory.IdComponentPool, PassivePoints: 1, SetFlags: ["SPIRE_MILESTONE_5"]));

        AddQuest(reg, "QST_SIDE_CRUCIBLE", "ACT01", QuestCategory.Side,
            "Ash Crucible Trial",
            "Reforge or upgrade any piece of gear using a crafting currency for Cinder-Smith Tarek.",
            minLevel: 1, prereqs: [], reqFlags: [],
            giverNpc: "NPC_SMITH", turnInNpc: "NPC_SMITH", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_SIDE_01", "loc.qst.side01.step1", "AR04",
                [
                    RegObj("OBJ_SIDE_CRAFT", QuestObjectiveKind.CraftItem, "ANY", 1, false, "Craft or reforge an item")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 150, FlameDust: 50, DropTableId: DropTableCatalogFactory.IdComponentPool));

        AddQuest(reg, "QST_SIDE_HEARTH_LAMPS", "ACT01", QuestCategory.Side,
            "Lamps of Hearthfall",
            "Chronicler Elira's lamp ledger lists dark doors along the Glass March. Clear the skitterers and stalkers snuffing the roadside wicks, then report to Reeve Odvar.",
            minLevel: 1, prereqs: ["QST_PROLOGUE_01"], reqFlags: [],
            giverNpc: "NPC_ELIRA", turnInNpc: "NPC_ODVAR", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_SIDE_HL_1", "loc.qst.side_hl.step1", "AR05",
                [
                    RegObj("OBJ_SIDE_HL_MON006", QuestObjectiveKind.KillMonster, "MON006", 6, false, "Slay 6 Ash Skitterers (AR05)"),
                    RegObj("OBJ_SIDE_HL_MON007", QuestObjectiveKind.KillMonster, "MON007", 4, false, "Slay 4 Glass-Shard Stalkers (AR05)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 240, FlameDust: 80, SetFlags: ["SIDE_HEARTH_LAMPS_DONE"]));

        AddQuest(reg, "QST_SIDE_IRONWATCH_TALLY", "ACT02", QuestCategory.Side,
            "The Ironwatch Tally",
            "Scout-Captain Kestrel needs an honest count of what crawls from the crypt drains. Thin the leeches and weavers below the waterline.",
            minLevel: 6, prereqs: ["QST_ACT1_02"], reqFlags: [],
            giverNpc: "NPC_KESTREL", turnInNpc: "NPC_KESTREL", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_SIDE_IW_1", "loc.qst.side_iw.step1", "AR02",
                [
                    RegObj("OBJ_SIDE_IW_MON011", QuestObjectiveKind.KillMonster, "MON011", 6, false, "Slay 6 Grave Leeches (AR02)"),
                    RegObj("OBJ_SIDE_IW_MON010", QuestObjectiveKind.KillMonster, "MON010", 2, false, "Slay 2 Ossuary Weavers (AR02)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 420, FlameDust: 140, DropTableId: DropTableCatalogFactory.IdCurrencyPool, SetFlags: ["SIDE_IRONWATCH_TALLY_DONE"]));

        AddQuest(reg, "QST_SIDE_WATERLINE_ALEMBIC", "ACT02", QuestCategory.Side,
            "The Waterline Alembic",
            "Lamp-Binder Orin's alembic was lost in the Drowned Ossuary. Descend, drive off the guardians, and deliver the recovered fittings to Forge-Warden Veyra.",
            minLevel: 8, prereqs: ["QST_ACT1_02"], reqFlags: [],
            giverNpc: "NPC_ORIN", turnInNpc: "NPC_VEYRA", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_SIDE_WA_1", "loc.qst.side_wa.step1", "AR07",
                [
                    RegObj("OBJ_SIDE_WA_AR07", QuestObjectiveKind.EnterArea, "AR07", 1, false, "Descend into the Drowned Ossuary (AR07)"),
                    RegObj("OBJ_SIDE_WA_MON004", QuestObjectiveKind.KillMonster, "MON004", 4, false, "Slay 4 alembic guardians (AR07)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 520, FlameDust: 180, DropTableId: DropTableCatalogFactory.IdComponentPool, SetFlags: ["SIDE_WATERLINE_ALEMBIC_DONE"]));

        AddQuest(reg, "QST_SIDE_PASS_BANNERS", "ACT03", QuestCategory.Side,
            "Banners of the Pass",
            "Sanctum Keeper Soren asks you to clear the Pass of Spears so the fallen garrison banners can be recovered for Archivist Mara's records.",
            minLevel: 14, prereqs: ["QST_ACT2_01"], reqFlags: [],
            giverNpc: "NPC_SOREN", turnInNpc: "NPC_MARA", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_SIDE_PB_1", "loc.qst.side_pb.step1", "AR08",
                [
                    RegObj("OBJ_SIDE_PB_MON012", QuestObjectiveKind.KillMonster, "MON012", 4, false, "Slay 4 Ward Phalanxes (AR08)"),
                    RegObj("OBJ_SIDE_PB_MON007", QuestObjectiveKind.KillMonster, "MON007", 6, false, "Slay 6 Glass-Shard Stalkers (AR08)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 820, FlameDust: 260, PassivePoints: 1, SetFlags: ["SIDE_PASS_BANNERS_DONE"]));

        AddQuest(reg, "QST_SIDE_STILLMERE_FROST", "ACT03", QuestCategory.Side,
            "Frost of Stillmere",
            "Rift-Surveyor Torvik cannot chart Stillmere's edge while its frozen dead drift across the ice. Clear the wraiths and brutes guarding the fracture.",
            minLevel: 20, prereqs: ["QST_ENDGAME_01"], reqFlags: [],
            giverNpc: "NPC_TORVIK", turnInNpc: "NPC_TORVIK", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_SIDE_SF_1", "loc.qst.side_sf.step1", "AR10",
                [
                    RegObj("OBJ_SIDE_SF_MON014", QuestObjectiveKind.KillMonster, "MON014", 6, false, "Slay 6 Rime Wraiths (AR10)"),
                    RegObj("OBJ_SIDE_SF_MON015", QuestObjectiveKind.KillMonster, "MON015", 2, false, "Slay 2 Glacier Brutes (AR10)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 1200, FlameDust: 350, DropTableId: DropTableCatalogFactory.IdCurrencyPool, SetFlags: ["SIDE_STILLMERE_FROST_DONE"]));

        AddQuest(reg, "QST_SIDE_FEN_SEEPAGE", "ACT03", QuestCategory.Side,
            "Seepage of the Fen",
            "Relic-Broker Sela's couriers vanish on the Weeping Fen causeways. Burn out the spitters and hulks so the relic crates can move again.",
            minLevel: 20, prereqs: ["QST_ENDGAME_01"], reqFlags: [],
            giverNpc: "NPC_SELA", turnInNpc: "NPC_SELA", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_SIDE_FS_1", "loc.qst.side_fs.step1", "AR12",
                [
                    RegObj("OBJ_SIDE_FS_MON016", QuestObjectiveKind.KillMonster, "MON016", 6, false, "Slay 6 Blight Spitters (AR12)"),
                    RegObj("OBJ_SIDE_FS_MON017", QuestObjectiveKind.KillMonster, "MON017", 2, false, "Slay 2 Mire Hulks (AR12)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 1200, FlameDust: 350, DropTableId: DropTableCatalogFactory.IdComponentPool, SetFlags: ["SIDE_FEN_SEEPAGE_DONE"]));

        AddQuest(reg, "QST_SIDE_RIFT_ECHOES", "ACT03", QuestCategory.Side,
            "Echoes of the Rift",
            "Archivist Mara found records of travelers who never finished crossing the Sundered Mile. Walk the folded road, silence the shades, and bring the echoes to Captain Ilyen Rook.",
            minLevel: 22, prereqs: ["QST_ENDGAME_01"], reqFlags: [],
            giverNpc: "NPC_MARA", turnInNpc: "NPC_ROOK", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_SIDE_RE_1", "loc.qst.side_re.step1", "AR14",
                [
                    RegObj("OBJ_SIDE_RE_AR14", QuestObjectiveKind.EnterArea, "AR14", 1, false, "Cross into the Sundered Mile (AR14)"),
                    RegObj("OBJ_SIDE_RE_MON018", QuestObjectiveKind.KillMonster, "MON018", 4, false, "Slay 4 Rift Shades (AR14)")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 1500, FlameDust: 450, DropTableId: DropTableCatalogFactory.IdComponentPool, SetFlags: ["SIDE_RIFT_ECHOES_DONE"]));

        PopulateRepeatableBounties(reg);
    }

    /// <summary>Choice group shared by the two daily hunt bounties: accepting one locks the other until the daily reset.</summary>
    public const string DailyHuntChoiceGroupId = "BNT_DAILY_HUNT";

    /// <summary>Repeatable Daily/Weekly bounties (Wave 2C2). EN strings are registered here; VI lives in data/locales/vi.json.</summary>
    private static void PopulateRepeatableBounties(ContentRegistry reg)
    {
        AddQuest(reg, "QST_BNT_01", "ACT01", QuestCategory.Bounty,
            "Daily Bounty: Restless Dead",
            "Scout-Captain Kestrel posts a daily writ against the restless dead. Choose this hunt or the beast cull; the board only pays one per day.",
            minLevel: 1, prereqs: [], reqFlags: [],
            giverNpc: "NPC_KESTREL", turnInNpc: "NPC_KESTREL", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_BNT_01_1", "loc.qst.bnt01.step1", null,
                [
                    RegObj("OBJ_BNT_01_UNDEAD", QuestObjectiveKind.KillByTag, "Undead", 8, false, "Slay 8 Undead foes")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 400, FlameDust: 120));
        MakeRepeatable(reg, "QST_BNT_01", RepeatablePolicy.Daily, DailyHuntChoiceGroupId, "UNDEAD");

        AddQuest(reg, "QST_BNT_02", "ACT01", QuestCategory.Bounty,
            "Daily Bounty: Beast Cull",
            "Scout-Captain Kestrel wants the roads thinned of prowling beasts. Choose this hunt or the restless dead; the board only pays one per day.",
            minLevel: 1, prereqs: [], reqFlags: [],
            giverNpc: "NPC_KESTREL", turnInNpc: "NPC_KESTREL", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_BNT_02_1", "loc.qst.bnt02.step1", null,
                [
                    RegObj("OBJ_BNT_02_BEAST", QuestObjectiveKind.KillByTag, "Beast", 10, false, "Slay 10 Beasts")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 400, FlameDust: 120));
        MakeRepeatable(reg, "QST_BNT_02", RepeatablePolicy.Daily, DailyHuntChoiceGroupId, "BEAST");

        AddQuest(reg, "QST_BNT_03", "ACT01", QuestCategory.Bounty,
            "Weekly Bounty: Assayer's Tithe",
            "The Assayer pays a weekly tithe for raw Iron Shards recovered from the field or the Endless Spire.",
            minLevel: 1, prereqs: [], reqFlags: [],
            giverNpc: "NPC_ASSAYER", turnInNpc: "NPC_ASSAYER", autoAccept: false,
            steps:
            [
                new QuestStepDef("STP_BNT_03_1", "loc.qst.bnt03.step1", null,
                [
                    RegObj("OBJ_BNT_03_IRONSHARD", QuestObjectiveKind.CollectItem, "MAT_IRONSHARD", 5, false, "Collect 5 Iron Shards")
                ])
            ],
            rewards: new QuestRewardDef(Xp: 1200, FlameDust: 400, DropTableId: DropTableCatalogFactory.IdComponentPool));
        MakeRepeatable(reg, "QST_BNT_03", RepeatablePolicy.Weekly, choiceGroupId: null, choiceOptionId: null);
    }

    private static void MakeRepeatable(ContentRegistry reg, string questId, RepeatablePolicy policy, string? choiceGroupId, string? choiceOptionId)
    {
        reg.Quests[questId] = reg.Quests[questId] with
        {
            RepeatablePolicy = policy.ToString(),
            ChoiceGroupId = choiceGroupId,
            ChoiceOptionId = choiceOptionId
        };
    }

    private static QuestObjectiveDef RegObj(
        string id,
        QuestObjectiveKind kind,
        string refId,
        int count,
        bool optional,
        string enDesc,
        IReadOnlyList<string>? onCompleteFlags = null)
    {
        string key = $"loc.qst.obj.{id.ToLowerInvariant()}";
        Loc.Register(key, enDesc);
        return new QuestObjectiveDef(id, kind, refId, count, optional, key, onCompleteFlags);
    }

    private static void AddQuest(
        ContentRegistry reg,
        string id,
        string actId,
        QuestCategory category,
        string enTitle,
        string enSummary,
        int minLevel,
        IReadOnlyList<string> prereqs,
        IReadOnlyList<string> reqFlags,
        string? giverNpc,
        string? turnInNpc,
        bool autoAccept,
        IReadOnlyList<QuestStepDef> steps,
        QuestRewardDef rewards)
    {
        string tKey = $"loc.qst.{id.ToLowerInvariant()}.title";
        string sKey = $"loc.qst.{id.ToLowerInvariant()}.summary";
        Loc.Register(tKey, enTitle);
        Loc.Register(sKey, enSummary);
        reg.Quests[id] = new QuestDefinition(
            id, actId, category, tKey, sKey, minLevel, prereqs, reqFlags,
            giverNpc, turnInNpc, autoAccept, steps, rewards);
    }
}
