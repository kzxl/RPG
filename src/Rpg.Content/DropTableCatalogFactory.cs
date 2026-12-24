using Rpg.Core.Items;

namespace Rpg.Content;

/// <summary>
/// Seeds canonical data-driven DropTables v2 and Flame Crystal Currencies matching the existing combat balance.
/// Used for initial catalog construction, JSON export, and fallback when JSON directories are absent.
/// </summary>
public static class DropTableCatalogFactory
{
    public const string IdCurrencyPool = "DRP_CURRENCY_POOL";
    public const string IdComponentPool = "DRP_COMPONENT_POOL";
    public const string IdMonsterNormal = "DRP_MONSTER_NORMAL";
    public const string IdMonsterElite = "DRP_MONSTER_ELITE";
    public const string IdMonsterMiniBoss = "DRP_MONSTER_MINIBOSS";
    public const string IdMonsterBoss = "DRP_MONSTER_BOSS";

    public static void PopulateDropTablesAndCurrencies(ContentRegistry reg)
    {
        if (reg.Currencies.Count == 0)
        {
            foreach (var cur in FlameCrystalEconomy.All.OrderBy(c => c.Id, StringComparer.Ordinal))
            {
                reg.Currencies[cur.Id] = cur;
            }
        }

        if (reg.DropTables.Count > 0) return;

        Register(reg, new DropTableV2(
            Id: IdCurrencyPool,
            Description: "Weighted crafting currency pool scaling high-tier embers by endgame tier.",
            CommonWeight: 0, MagicWeight: 0, RareWeight: 0, UniqueWeight: 0,
            Pools:
            [
                new DropPoolDef(
                    Id: "POOL_CURRENCY_WEIGHTED",
                    Mode: DropPoolMode.WeightedPickOne,
                    Chance: 1.0f,
                    MinRolls: 1,
                    MaxRolls: 1,
                    Entries:
                    [
                        new(DropEntryKind.Currency, FlameCrystalEconomy.IdKindlingMark, Weight: 36),
                        new(DropEntryKind.Currency, FlameCrystalEconomy.IdCinderwakeSpark, Weight: 28),
                        new(DropEntryKind.Currency, FlameCrystalEconomy.IdFurnaceBloom, Weight: 16),
                        new(DropEntryKind.Currency, FlameCrystalEconomy.IdAshenSeal, Weight: 10),
                        new(DropEntryKind.Currency, FlameCrystalEconomy.IdSunderingEmber, Weight: 8, TierWeightBonus: 2),
                        new(DropEntryKind.Currency, FlameCrystalEconomy.IdSovereignBrand, Weight: 2, TierWeightBonus: 1)
                    ])
            ]));

        Register(reg, new DropTableV2(
            Id: IdComponentPool,
            Description: "Weighted socketable component pool with mythic gate at areaLevel >= 12.",
            CommonWeight: 0, MagicWeight: 0, RareWeight: 0, UniqueWeight: 0,
            Pools:
            [
                new DropPoolDef(
                    Id: "POOL_COMPONENT_WEIGHTED",
                    Mode: DropPoolMode.WeightedPickOne,
                    Chance: 1.0f,
                    MinRolls: 1,
                    MaxRolls: 1,
                    Entries:
                    [
                        new(DropEntryKind.Component, "CMP001", Weight: 75),
                        new(DropEntryKind.Component, "CMP002", Weight: 75),
                        new(DropEntryKind.Component, "CMP003", Weight: 75),
                        new(DropEntryKind.Component, "CMP004", Weight: 75),
                        new(DropEntryKind.Component, "CMP005", Weight: 20),
                        new(DropEntryKind.Component, "CMP006", Weight: 20),
                        new(DropEntryKind.Component, "CMP007", Weight: 5, MinAreaLevel: 12, RequiresMythicAccess: true),
                        new(DropEntryKind.Component, "CMP008", Weight: 5, MinAreaLevel: 12, RequiresMythicAccess: true)
                    ])
            ]));

        Register(reg, new DropTableV2(
            Id: IdMonsterNormal,
            Description: "Standard drop table for normal monsters.",
            CommonWeight: 600, MagicWeight: 300, RareWeight: 95, UniqueWeight: 5,
            Pools:
            [
                new DropPoolDef("POOL_NORM_RELIC", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.AshmarkedRelic, "MATCH_MONSTER")]),
                new DropPoolDef("POOL_NORM_ITEM", DropPoolMode.GuaranteedAll, Chance: 0.16f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.BaseItem, "LEVEL_APPROPRIATE")]),
                new DropPoolDef("POOL_NORM_CURRENCY", DropPoolMode.GuaranteedAll, Chance: 0.08f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.TableRef, IdCurrencyPool)]),
                new DropPoolDef("POOL_NORM_COMPONENT", DropPoolMode.GuaranteedAll, Chance: 0.02f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.TableRef, IdComponentPool)])
            ]));

        Register(reg, new DropTableV2(
            Id: IdMonsterElite,
            Description: "Drop table for elite monsters with boosted rare/unique and component rates.",
            CommonWeight: 600, MagicWeight: 600, RareWeight: 285, UniqueWeight: 4,
            Pools:
            [
                new DropPoolDef("POOL_ELITE_RELIC", DropPoolMode.GuaranteedAll, Chance: 0.14f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.AshmarkedRelic, "MATCH_MONSTER")]),
                new DropPoolDef("POOL_ELITE_ITEM", DropPoolMode.GuaranteedAll, Chance: 0.45f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.BaseItem, "LEVEL_APPROPRIATE")]),
                new DropPoolDef("POOL_ELITE_CURRENCY", DropPoolMode.GuaranteedAll, Chance: 0.25f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.TableRef, IdCurrencyPool)]),
                new DropPoolDef("POOL_ELITE_COMPONENT", DropPoolMode.GuaranteedAll, Chance: 0.10f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.TableRef, IdComponentPool)])
            ]));

        Register(reg, new DropTableV2(
            Id: IdMonsterMiniBoss,
            Description: "Drop table for side bosses / mini-bosses (SB*).",
            CommonWeight: 0, MagicWeight: 0, RareWeight: 880, UniqueWeight: 120,
            Pools:
            [
                new DropPoolDef("POOL_SB_RARE", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.BaseItem, "RARE_LEVEL_APPROPRIATE")]),
                new DropPoolDef("POOL_SB_UNIQUE", DropPoolMode.GuaranteedAll, Chance: 0.12f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.Unique, "RANDOM_UNIQUE")]),
                new DropPoolDef("POOL_SB_RELIC", DropPoolMode.GuaranteedAll, Chance: 0.30f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.AshmarkedRelic, "MATCH_MONSTER")]),
                new DropPoolDef("POOL_SB_CURRENCY", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 1, MaxRolls: 2,
                    Entries: [new(DropEntryKind.TableRef, IdCurrencyPool)]),
                new DropPoolDef("POOL_SB_COMPONENT", DropPoolMode.GuaranteedAll, Chance: 0.35f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.TableRef, IdComponentPool)])
            ]));

        Register(reg, new DropTableV2(
            Id: IdMonsterBoss,
            Description: "Canonical boss drop table (1 Unique, 3 Rare, 1 Gem, 2 Currency, 1 Component, First-kill/45% Relic).",
            CommonWeight: 0, MagicWeight: 0, RareWeight: 0, UniqueWeight: 1000,
            Pools:
            [
                new DropPoolDef("POOL_BOSS_UNIQUE", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.Unique, "BOSS_RESTRICTED")]),
                new DropPoolDef("POOL_BOSS_RARE", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 3, MaxRolls: 3,
                    Entries: [new(DropEntryKind.BaseItem, "RARE_BOSS")]),
                new DropPoolDef("POOL_BOSS_GEM", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.Gem, "RANDOM_GEM")]),
                new DropPoolDef("POOL_BOSS_RELIC_FIRST", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 1, MaxRolls: 1,
                    Condition: new DropCondition(FirstKillOnly: true),
                    Entries: [new(DropEntryKind.AshmarkedRelic, "MATCH_MONSTER")]),
                new DropPoolDef("POOL_BOSS_RELIC_REPEAT", DropPoolMode.GuaranteedAll, Chance: 0.45f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.AshmarkedRelic, "MATCH_MONSTER")]),
                new DropPoolDef("POOL_BOSS_CURRENCY", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 2, MaxRolls: 2,
                    Entries: [new(DropEntryKind.TableRef, IdCurrencyPool)]),
                new DropPoolDef("POOL_BOSS_COMPONENT", DropPoolMode.GuaranteedAll, Chance: 1.0f, MinRolls: 1, MaxRolls: 1,
                    Entries: [new(DropEntryKind.TableRef, IdComponentPool)])
            ]));
    }

    private static void Register(ContentRegistry reg, DropTableV2 table)
        => reg.DropTables[table.Id] = table;
}
