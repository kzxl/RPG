using System.Text.Json;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Items;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class Brief17FixesTests
{
    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Rpg.sln")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate Rpg.sln");
    }

    private static ContentRegistry LoadCatalog()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));
        return catalog;
    }

    [Fact]
    public void Item1_MapTerrainSnapshot_DoesNotCarryTrackedQuest_AndLiveTickClearsAfterTurnIn()
    {
        Assert.Null(typeof(MapTerrainSnapshot).GetProperty("TrackedQuest"));

        var catalog = LoadCatalog();
        var session = new GameSessionController(seed: 1701UL, initializeStarterLoadout: true, catalog);

        var qst = catalog.Quests.Values.First(q => q.Category == QuestCategory.Main);
        session.Quests.AcceptQuest(qst.Id, session.Progression.Level);
        var tickWithQuest = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        Assert.NotNull(tickWithQuest.TrackedQuest);

        // Mark all quests completed so none are active/ready
        foreach (var st in session.Quests.States.Values)
        {
            st.Status = QuestStatus.Completed;
        }

        var tickAfter = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        Assert.Null(tickAfter.TrackedQuest);
    }

    [Fact]
    public void Item2_LastStatusToastSequence_IncrementsForIdenticalEvents_AndMapsToSnapshots()
    {
        var catalog = LoadCatalog();
        var session = new GameSessionController(seed: 1702UL, initializeStarterLoadout: true, catalog);

        long seq0 = session.LastStatusToastSequence;
        var dto = new StatusToastDto("toast.npc.spoke", [new("Reeve Odvar Stenn", "loc.npc.npc_odvar.name")]);
        session.SetStatusToast("Spoke with Reeve Odvar Stenn.", dto);
        long seq1 = session.LastStatusToastSequence;
        Assert.True(seq1 > seq0);

        var build1 = GameSnapshotMapper.BuildInventoryAndBuild(session, Guid.NewGuid());
        var tick1 = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        Assert.Equal(seq1, build1.LastStatusToastSequence);
        Assert.Equal(seq1, tick1.LastStatusToastSequence);

        // A second real identical event must advance the sequence so the client shows it again
        session.SetStatusToast("Spoke with Reeve Odvar Stenn.", dto);
        long seq2 = session.LastStatusToastSequence;
        Assert.Equal(seq1 + 1, seq2);

        var tick2 = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        Assert.Equal(seq2, tick2.LastStatusToastSequence);
    }

    [Fact]
    public void Item3_VietnameseLocales_UseConsistentProperNames_AndUnifiedSupplyCacheName()
    {
        string root = FindRepoRoot();
        string viPrimary = File.ReadAllText(Path.Combine(root, "data", "locales", "vi.json"));
        string viMirror = File.ReadAllText(Path.Combine(root, "data", "locale_vi.json"));
        Assert.Equal(viPrimary, viMirror);

        var vi = JsonSerializer.Deserialize<Dictionary<string, string>>(viPrimary)!;
        Assert.Equal("Rương Tiếp Tế Lữ Hành", vi["loc.world.supply_cache"]);
        Assert.Contains("Rương Tiếp Tế Lữ Hành", vi["toast.world.supply_cache_opened"]);
        Assert.Contains("Rương Tiếp Tế Lữ Hành", vi["loc.qst.obj.obj_pro_cache"]);
        Assert.DoesNotContain(vi.Values, v => v.Contains("Hòm Tiếp Tế Lữ Khách", StringComparison.Ordinal));

        // Verify key unified maps/factions/NPCs/currencies stay consistent with their canonical loc keys
        Assert.Contains(vi["loc.map.ar10.name"], vi["loc.lore.lre026.body"]);
        Assert.Contains(vi["loc.map.ar11.name"], vi["loc.lore.lre026.body"]);
        Assert.Contains(vi["loc.map.ar12.name"], vi["loc.lore.lre026.body"]);
        Assert.Contains(vi["loc.map.ar13.name"], vi["loc.lore.lre026.body"]);
        Assert.Contains(vi["loc.cur.cur_flame_crystal.name"], vi["loc.lore.lre053.body"]);
        Assert.Contains(vi["loc.faction.wardens.name"], vi["loc.lore.lre053.body"]);
        Assert.Contains(vi["loc.faction.ashen_choir.name"], vi["loc.lore.lre053.body"]);
        Assert.Equal(vi["loc.faction.ashen_choir.name"], vi["loc.lore.lre010.name"]);
        Assert.Equal(vi["loc.faction.wardens.name"], vi["loc.lore.lre011.name"]);
    }

    [Fact]
    public void Item7_TooltipBuilder_DoesNotCompareItemWithItself_AndSuppressesZeroDeltas()
    {
        var catalog = LoadCatalog();
        var session = new GameSessionController(seed: 1707UL, initializeStarterLoadout: true, catalog);

        var equippedWeapon = session.Equipment.EquippedItems[ItemSlot.MainHand];
        Assert.True(equippedWeapon.BaseItem.MaxDamage > 0);

        // Comparing equipped item with itself via GameSessionController.BuildTooltip => no compare lines
        var selfTooltip = session.BuildTooltip(equippedWeapon);
        Assert.Empty(selfTooltip.CompareDiffLines);

        // Direct TooltipBuilder call with same instance or same InstanceId => no compare lines
        var directSelf = TooltipBuilder.BuildItemTooltip(equippedWeapon, equippedWeapon, session.Player, catalog.Affixes);
        Assert.Empty(directSelf.CompareDiffLines);

        // Different weapon instance with identical stats => zero DPS delta is suppressed (no +0.0)
        var identicalCopy = new ItemInstance
        {
            InstanceId = Guid.NewGuid(),
            BaseItem = equippedWeapon.BaseItem,
            Rarity = ItemRarity.Common,
            ItemLevel = equippedWeapon.ItemLevel,
            DisplayName = equippedWeapon.DisplayName
        };
        var zeroDiffTooltip = TooltipBuilder.BuildItemTooltip(identicalCopy, equippedWeapon, session.Player, catalog.Affixes);
        Assert.Empty(zeroDiffTooltip.CompareDiffLines);

        // Different weapon with higher damage => non-zero DPS delta is emitted once
        var strongerWeapon = new ItemInstance
        {
            InstanceId = Guid.NewGuid(),
            BaseItem = equippedWeapon.BaseItem with
            {
                MinDamage = equippedWeapon.BaseItem.MinDamage + 15f,
                MaxDamage = equippedWeapon.BaseItem.MaxDamage + 25f
            },
            Rarity = ItemRarity.Rare,
            ItemLevel = 5,
            DisplayName = equippedWeapon.DisplayName
        };
        var upgradeTooltip = TooltipBuilder.BuildItemTooltip(strongerWeapon, equippedWeapon, session.Player, catalog.Affixes);
        var dpsLine = Assert.Single(upgradeTooltip.CompareDiffLines, l => l.MessageKey == "tip.compare.weapon_dps");
        Assert.DoesNotContain("+0.0", dpsLine.Text);
    }

    [Fact]
    public void Item9_AllCanonicalCurrencies_HaveExistingIconFiles()
    {
        string root = FindRepoRoot();
        string iconsDir = Path.Combine(root, "assets", "icons", "currencies");
        Assert.True(Directory.Exists(iconsDir));

        foreach (var cur in FlameCrystalEconomy.All)
        {
            string expectedIcon = cur.LegacyOrbType?.ToString() ?? cur.Id switch
            {
                FlameCrystalEconomy.IdFlameDust => "FlameDust",
                FlameCrystalEconomy.IdFlameSand => "FlameSand",
                FlameCrystalEconomy.IdFlameCrystal => "FlameCrystal",
                FlameCrystalEconomy.IdSovereignCore => "SovereignFlameCore",
                _ => cur.Id
            };
            Assert.True(
                File.Exists(Path.Combine(iconsDir, $"{expectedIcon}.png")),
                $"Missing icon file {expectedIcon}.png for canonical currency {cur.Id}");
        }
    }

    [Fact]
    public void Brief19_TryReturnToHub_EmitsTownLockedToastWhenNoTownUnlocked_AndRepeatsOnRetry()
    {
        var catalog = LoadCatalog();
        var session = new GameSessionController(seed: 1901UL, initializeStarterLoadout: false, catalog);
        session.StartNewCampaignCharacter("Ashwalker", "ASHWALKER_MALE", trueLevel1Starter: true);

        Assert.Equal("AR01", session.WorldMap.CurrentArea?.Id);
        Assert.DoesNotContain("AR04", session.UnlockedWaypointIds);

        long seqBefore = session.LastStatusToastSequence;
        Assert.False(session.TryReturnToHub());
        Assert.Equal("AR01", session.WorldMap.CurrentArea?.Id);
        Assert.Equal(seqBefore + 1, session.LastStatusToastSequence);
        Assert.Equal("Reach Hearthfall Sanctuary on foot first to unlock the way back.", session.LastStatusToast);
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.portal.town_locked", session.LastStatusToastStructured!.MessageKey);
        var townArg = Assert.Single(session.LastStatusToastStructured.Args!);
        Assert.Equal("Hearthfall Sanctuary", townArg.Value);
        Assert.Equal("loc.map.ar04.name", townArg.Key);

        // Pressing T again advances the sequence so the client re-displays the toast
        Assert.False(session.TryReturnToHub());
        Assert.Equal(seqBefore + 2, session.LastStatusToastSequence);

        // Verify all four locale files have matching en/vi entries for toast.portal.town_locked
        string root = FindRepoRoot();
        string enPrimary = File.ReadAllText(Path.Combine(root, "data", "locales", "en.json"));
        string enMirror = File.ReadAllText(Path.Combine(root, "data", "locale_en.json"));
        string viPrimary = File.ReadAllText(Path.Combine(root, "data", "locales", "vi.json"));
        string viMirror = File.ReadAllText(Path.Combine(root, "data", "locale_vi.json"));
        Assert.Equal(enPrimary, enMirror);
        Assert.Equal(viPrimary, viMirror);

        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(enPrimary)!;
        var vi = JsonSerializer.Deserialize<Dictionary<string, string>>(viPrimary)!;
        Assert.Equal("Reach {0} on foot first to unlock the way back.", en["toast.portal.town_locked"]);
        Assert.Equal("Hãy tự đi tới {0} một lần để mở đường về làng.", vi["toast.portal.town_locked"]);
    }
}
