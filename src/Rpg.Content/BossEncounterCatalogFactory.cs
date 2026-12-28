using Rpg.Core.AI;

namespace Rpg.Content;

/// <summary>
/// Seeds canonical data-driven boss phase choreography and on-kill progression effects
/// aligned with docs/27_Canonical_Ash_Lore_and_Flame_Crystal_Economy.md.
/// Every encounter uses a distinct Phase 3 arena hazard (different from its Phase 2 hazard) and grants a
/// bonus drop table on kill.
/// </summary>
public static class BossEncounterCatalogFactory
{
    private static readonly string[] CampaignThroughCalderaAreas =
    [
        "AR01", "AR02", "AR03", "AR04", "AR05", "AR06", "AR07", "AR08", "AR09"
    ];

    public static void PopulateBossEncounters(ContentRegistry reg)
    {
        if (reg.BossEncounters.Count > 0) return;

        Add(reg, new BossEncounterData(
            "ENC_B01", "B01", "AR03", 180f,
            [
                new(2, 0.66f, 1.5f, "HZ_03", "MON004", 2, 8.0f, 4.0f),
                new(3, 0.33f, 2.0f, "HZ_01", "MON002", 3, 10.0f, 5.0f)
            ],
            [
                new(BossOnKillEffectKind.CompleteAct, RefId: "ACT03"),
                new(BossOnKillEffectKind.UnlockEndgameTiers, Value: 4),
                new(BossOnKillEffectKind.UnlockWaypoints, RefIds: CampaignThroughCalderaAreas),
                new(BossOnKillEffectKind.SetStoryFlag, RefId: "B01_DEFEATED")
            ],
            DropTableCatalogFactory.IdCurrencyPool));

        Add(reg, new BossEncounterData(
            "ENC_B02", "B02", "AR06", 150f,
            [
                new(2, 0.50f, 1.5f, "HZ_01", "MON002", 2, 8.0f, 4.0f),
                new(3, 0.25f, 1.8f, "HZ_06", "MON001", 3, 8.0f, 4.0f)
            ],
            [
                new(BossOnKillEffectKind.CompleteAct, RefId: "ACT01"),
                new(BossOnKillEffectKind.UnlockWaypoints, RefIds: ["AR02"]),
                new(BossOnKillEffectKind.SetStoryFlag, RefId: "B02_DEFEATED")
            ],
            DropTableCatalogFactory.IdCurrencyPool));

        Add(reg, new BossEncounterData(
            "ENC_B03", "B03", "AR07", 165f,
            [
                new(2, 0.50f, 1.6f, "HZ_02", "MON004", 2, 8.0f, 4.0f),
                new(3, 0.25f, 1.8f, "HZ_05", "MON003", 2, 8.5f, 4.0f)
            ],
            [
                new(BossOnKillEffectKind.CompleteAct, RefId: "ACT02"),
                new(BossOnKillEffectKind.UnlockWaypoints, RefIds: ["AR08"]),
                new(BossOnKillEffectKind.SetStoryFlag, RefId: "B03_DEFEATED")
            ],
            DropTableCatalogFactory.IdCurrencyPool));

        Add(reg, new BossEncounterData(
            "ENC_B04", "B04", "AR09", 180f,
            [
                new(2, 0.66f, 1.5f, "HZ_01", "MON002", 2, 8.0f, 4.0f),
                new(3, 0.33f, 2.0f, "HZ_03", "MON005", 2, 9.0f, 4.5f)
            ],
            [
                new(BossOnKillEffectKind.UnlockWaypoints, RefIds: ["AR10", "AR11", "AR12", "AR13"]),
                new(BossOnKillEffectKind.SetStoryFlag, RefId: "B04_DEFEATED")
            ],
            DropTableCatalogFactory.IdCurrencyPool));

        Add(reg, new BossEncounterData(
            "ENC_B05", "B05", "AR10", 180f,
            [
                new(2, 0.66f, 1.5f, "HZ_04", "MON005", 2, 8.0f, 4.0f),
                new(3, 0.33f, 2.0f, "HZ_02", "MON003", 3, 9.0f, 4.5f)
            ],
            [
                new(BossOnKillEffectKind.UnlockWaypoints, RefIds: ["AR14"]),
                new(BossOnKillEffectKind.SetStoryFlag, RefId: "B05_DEFEATED")
            ],
            DropTableCatalogFactory.IdCurrencyPool));

        Add(reg, new BossEncounterData(
            "ENC_B06", "B06", "AR14", 180f,
            [
                new(2, 0.66f, 1.5f, "HZ_06", "MON004", 2, 8.0f, 4.0f),
                new(3, 0.33f, 2.0f, "HZ_04", "MON005", 2, 9.0f, 4.5f)
            ],
            [
                new(BossOnKillEffectKind.SetStoryFlag, RefId: "B06_DEFEATED"),
                new(BossOnKillEffectKind.GrantDropTable, RefId: DropTableCatalogFactory.IdComponentPool)
            ],
            DropTableCatalogFactory.IdCurrencyPool));

        Add(reg, new BossEncounterData(
            "ENC_SB01", "SB01", "AR05", 150f,
            [
                new(2, 0.66f, 1.2f, "HZ_01", "MON001", 2, 6.0f, 3.5f),
                new(3, 0.33f, 1.5f, "HZ_05", "MON002", 2, 7.0f, 4.0f)
            ],
            [new(BossOnKillEffectKind.SetStoryFlag, RefId: "SB01_DEFEATED")],
            DropTableCatalogFactory.IdComponentPool));

        Add(reg, new BossEncounterData(
            "ENC_SB02", "SB02", "AR02", 150f,
            [
                new(2, 0.66f, 1.2f, "HZ_02", "MON003", 2, 6.0f, 3.5f),
                new(3, 0.33f, 1.5f, "HZ_06", "MON003", 3, 7.0f, 4.0f)
            ],
            [new(BossOnKillEffectKind.SetStoryFlag, RefId: "SB02_DEFEATED")],
            DropTableCatalogFactory.IdComponentPool));
    }

    private static void Add(ContentRegistry reg, BossEncounterData enc)
        => reg.BossEncounters[enc.Id] = enc;
}
