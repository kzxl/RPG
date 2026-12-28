using System.Numerics;
using System.Text.Json;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Save;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class Brief15LocalizationTests
{
    private static Dictionary<string, string> ReadLocaleJson(string path)
        => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))
           ?? throw new InvalidOperationException($"Failed to parse locale JSON: {path}");

    private static string ComposeFromParts(ItemNamePartsDto parts, IReadOnlyDictionary<string, string> table, string lang, string fallback)
    {
        if (!string.IsNullOrEmpty(parts.UniqueNameKey))
        {
            return table.TryGetValue(parts.UniqueNameKey, out var uVal) && !string.IsNullOrEmpty(uVal)
                ? uVal
                : fallback;
        }

        if (string.IsNullOrEmpty(parts.BaseNameKey) || !table.TryGetValue(parts.BaseNameKey, out var baseVal) || string.IsNullOrEmpty(baseVal))
            return fallback;

        string prefixVal = string.Empty;
        if (!string.IsNullOrEmpty(parts.TopPrefixNameKey))
        {
            if (!table.TryGetValue(parts.TopPrefixNameKey, out var p) || string.IsNullOrEmpty(p))
                return fallback;
            prefixVal = p;
        }

        string suffixVal = string.Empty;
        if (!string.IsNullOrEmpty(parts.TopSuffixNameKey))
        {
            if (!table.TryGetValue(parts.TopSuffixNameKey, out var s) || string.IsNullOrEmpty(s))
                return fallback;
            suffixVal = s;
        }

        string[] ordered = lang == "vi"
            ? [baseVal, prefixVal, suffixVal]
            : [prefixVal, baseVal, suffixVal];
        string generated = string.Join(' ', ordered.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrWhiteSpace(generated)) return fallback;

        if (parts.HasMiPrefix)
        {
            if (!string.IsNullOrEmpty(parts.MiNameKey))
            {
                string miName = table.TryGetValue(parts.MiNameKey, out var mv) && !string.IsNullOrEmpty(mv)
                    ? mv
                    : (parts.MiNameFallback ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(miName))
                    return $"[MI] {miName} ({generated})";
            }
            return $"[MI] {generated}";
        }

        return generated;
    }

    [Fact]
    public void CatalogEntities_HaveEnAndViText_AndUniqueViNamesPerKind()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var en = ReadLocaleJson(Path.Combine(dataDir, "locales", "en.json"));
        var vi = ReadLocaleJson(Path.Combine(dataDir, "locales", "vi.json"));
        var enMirror = ReadLocaleJson(Path.Combine(dataDir, "locale_en.json"));
        var viMirror = ReadLocaleJson(Path.Combine(dataDir, "locale_vi.json"));

        Assert.Equal(en, enMirror);
        Assert.Equal(vi, viMirror);
        Assert.Equal(en.Keys.OrderBy(k => k, StringComparer.Ordinal), vi.Keys.OrderBy(k => k, StringComparer.Ordinal));

        static void AssertAllPresentAndUniqueVi(
            string kind,
            IEnumerable<(string Id, string Key)> entries,
            IReadOnlyDictionary<string, string> enMap,
            IReadOnlyDictionary<string, string> viMap)
        {
            var seenVi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;
            foreach (var (id, key) in entries)
            {
                count++;
                Assert.True(enMap.TryGetValue(key, out string? enVal) && !string.IsNullOrWhiteSpace(enVal),
                    $"[{kind}] Missing EN key '{key}' for '{id}'.");
                Assert.True(viMap.TryGetValue(key, out string? viVal) && !string.IsNullOrWhiteSpace(viVal),
                    $"[{kind}] Missing VI key '{key}' for '{id}'.");
                string norm = viVal!.Trim();
                Assert.False(seenVi.TryGetValue(norm, out var prev),
                    $"[{kind}] Duplicate VI name '{norm}' shared by '{prev}' and '{id}'.");
                seenVi[norm] = id;
            }
            Assert.True(count > 0, $"[{kind}] Expected non-empty entries.");
        }

        AssertAllPresentAndUniqueVi("BaseItems", catalog.BaseItems.Values.Select(b => (b.Id, b.Name)), en, vi);
        AssertAllPresentAndUniqueVi("Affixes", catalog.Affixes.Values.Select(a => (a.Id, a.DisplayName)), en, vi);
        AssertAllPresentAndUniqueVi("Uniques", catalog.UniqueItems.Values.Select(u => (u.Id, u.Name)), en, vi);
        AssertAllPresentAndUniqueVi("UniqueFlavors", catalog.UniqueItems.Values.Select(u => (u.Id, u.FlavorText)), en, vi);
        AssertAllPresentAndUniqueVi("Monsters", catalog.GetCombinedMonsters().Values.Select(m => (m.Id, m.Name)), en, vi);
        AssertAllPresentAndUniqueVi("Maps", catalog.Maps.Values.Select(m => (m.Id, m.Name)), en, vi);
        AssertAllPresentAndUniqueVi("MapModifiers", catalog.MapModifiers.Values.Select(m => (m.Id, m.NameKey)), en, vi);
        AssertAllPresentAndUniqueVi("MonsterMods", catalog.MonsterMods.Values.Select(m => (m.Id, m.Name)), en, vi);
        AssertAllPresentAndUniqueVi("RarePacks", RareAffixPackCatalog.DefaultPacks.Select(p => (p.PackId, p.NameKey)), en, vi);
        AssertAllPresentAndUniqueVi("RareCounterplays", RareAffixPackCatalog.DefaultPacks.Select(p => (p.PackId, p.CounterplayHintKey)), en, vi);
        AssertAllPresentAndUniqueVi("StatusEffects", catalog.StatusEffects.Values.Select(s => (s.Id, s.Name)), en, vi);

        var currencyDefs = catalog.Currencies.Count > 0 ? catalog.Currencies.Values.ToList() : FlameCrystalEconomy.All.ToList();
        AssertAllPresentAndUniqueVi("Currencies", currencyDefs.Select(c => (c.Id, $"loc.cur.{c.Id.ToLowerInvariant()}.name")), en, vi);
        AssertAllPresentAndUniqueVi("Components", catalog.Components.Values.Select(c => (c.Id, $"loc.cmp.{c.Id.ToLowerInvariant()}.name")), en, vi);
        AssertAllPresentAndUniqueVi("MonsterInfrequents", catalog.MonsterInfrequents.Values.Select(mi => (mi.Id, $"loc.mi.{mi.Id.ToLowerInvariant()}.name")), en, vi);
        AssertAllPresentAndUniqueVi("MonsterInfrequentFlavors", catalog.MonsterInfrequents.Values.Select(mi => (mi.Id, $"loc.mi.{mi.Id.ToLowerInvariant()}.flavor")), en, vi);

        string[] materialIds = ["MAT_IRONSHARD", "MAT_ASHHIDE", "MAT_FALLGLASSDUST", "MAT_VOIDESSENCE", "MAT_ASH_SLAG"];
        AssertAllPresentAndUniqueVi("Materials", materialIds.Select(id => (id, $"loc.mat.{id.ToLowerInvariant()}.name")), en, vi);

        // Every suffix in VI reads cleanly in "base + prefix + suffix" order with "của "
        foreach (var afx in catalog.Affixes.Values.Where(a => a.Slot == AffixSlotKind.Suffix))
        {
            string viSuffix = vi[afx.DisplayName];
            Assert.StartsWith("của ", viSuffix, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Snapshots_CarryMonsterMapStatusItemParts_AndStructuredToasts()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var session = new GameSessionController(seed: 1501UL, initializeStarterLoadout: true, catalog);

        // Enter AR01 (has monsters, map modifiers, exit portal)
        session.EnterArea("AR01", tier: 2);
        Assert.Equal("en", Loc.CurrentLocale);
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.map.entered", session.LastStatusToastStructured!.MessageKey);
        Assert.Equal("loc.map.ar01.name", session.LastStatusToastStructured.Args![0].Key);

        var terrain = GameSnapshotMapper.BuildMapTerrain(session);
        Assert.Equal("loc.map.ar01.name", terrain.AreaNameKey);
        if (terrain.ActiveMapModifiers.Count > 0)
        {
            Assert.NotNull(terrain.ActiveMapModifierKeys);
            Assert.Equal(terrain.ActiveMapModifiers.Count, terrain.ActiveMapModifierKeys!.Count);
            Assert.All(terrain.ActiveMapModifierKeys, k => Assert.StartsWith("loc.mpd.", k));
        }

        // Apply a status effect and ensure monster has mods
        var monster = session.ActiveMonsters.First(m => m.Combatant.IsAlive);
        monster.AppliedModIds.Add("MM01");
        session.DoTs.ApplyStatus(catalog.StatusEffects["STE001"], session.Player, monster.Combatant, 10f, 0.0);

        // Add ground loot item
        var lootItem = AffixAndLootGenerator.GenerateItem(
            catalog.BaseItems["BASE004"],
            ItemRarity.Rare,
            20,
            catalog.AffixPool,
            new SeededRng(42UL));
        session.GroundLoot.Add(new GroundLootEntry(lootItem, session.Player.Position));

        var tick = GameSnapshotMapper.BuildWorldTick(session, Guid.NewGuid(), Guid.NewGuid(), includeExplored: false);
        var mappedMonster = tick.Monsters.First(m => m.Id == monster.Combatant.Id);
        Assert.Equal(monster.Template.Name, mappedMonster.NameKey);
        Assert.NotNull(mappedMonster.AffixNameKeys);
        Assert.Contains("loc.mm.mm01.name", mappedMonster.AffixNameKeys!);
        Assert.NotNull(mappedMonster.ActiveStatuses);
        Assert.Contains(mappedMonster.ActiveStatuses!, s => s.StatusId == "STE001" && s.NameKey == "loc.ste.ste001.name");

        var mappedLoot = tick.GroundLoot.First(g => g.ItemInstanceId == lootItem.InstanceId);
        Assert.NotNull(mappedLoot.NameParts);
        Assert.Equal("loc.base.base004.name", mappedLoot.NameParts!.BaseNameKey);
        Assert.False(string.IsNullOrWhiteSpace(mappedLoot.NameParts.TopPrefixNameKey));
        Assert.False(string.IsNullOrWhiteSpace(mappedLoot.NameParts.TopSuffixNameKey));

        // Pickup structured toast
        Assert.True(session.TryPickupGroundLootById(lootItem.InstanceId));
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.loot.picked_up", session.LastStatusToastStructured!.MessageKey);
        Assert.NotNull(session.LastStatusToastStructured.Args![0].ItemNameParts);
        Assert.Equal("loc.base.base004.name", session.LastStatusToastStructured.Args[0].ItemNameParts!.BaseNameKey);

        // Craft & socket structured toasts
        session.SeedStarterCraftingResources();
        var craftRes = session.CraftItemWithOrb(lootItem.InstanceId, CurrencyOrbType.Chaos);
        Assert.True(craftRes.Success);
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.craft.applied_orb", session.LastStatusToastStructured!.MessageKey);
        Assert.Equal("loc.cur.cur_sundering_ember.name", session.LastStatusToastStructured.Args![0].Key);
        Assert.NotNull(session.LastStatusToastStructured.Args[1].ItemNameParts);

        var socketRes = session.AttachComponentToItem(lootItem.InstanceId, "CMP001");
        Assert.True(socketRes.Success);
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.craft.socketed", session.LastStatusToastStructured!.MessageKey);
        Assert.Equal("loc.cmp.cmp001.name", session.LastStatusToastStructured.Args![0].Key);
        Assert.NotNull(session.LastStatusToastStructured.Args[1].ItemNameParts);

        // Build snapshot carries NameParts on bag & equipment
        var build = GameSnapshotMapper.BuildInventoryAndBuild(session, Guid.NewGuid());
        Assert.All(build.Equipment.Values, eq => Assert.NotNull(eq.NameParts));
        Assert.All(build.BagItems, b => Assert.NotNull(b.NameParts));
        Assert.Equal("en", Loc.CurrentLocale);
    }

    [Fact]
    public void ItemNameParts_EnglishComposition_EqualsDisplayName_AcrossRandomSeedsCraftingAndSaveLoad()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var en = ReadLocaleJson(Path.Combine(dataDir, "locales", "en.json"));
        var vi = ReadLocaleJson(Path.Combine(dataDir, "locales", "vi.json"));

        var bases = catalog.BaseItems.Values.OrderBy(b => b.Id, StringComparer.Ordinal).ToList();
        var uniques = catalog.UniqueItems.Values.OrderBy(u => u.Id, StringComparer.Ordinal).ToList();
        var mis = catalog.MonsterInfrequents.Values.OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
        var affixes = catalog.AffixPool;
        var rules = catalog.ItemRules.CraftingRules;

        void AssertItemPartsAndSaveRoundTrip(ItemInstance item)
        {
            var parts = GameSnapshotMapper.BuildItemNameParts(item, catalog);
            string composedEn = ComposeFromParts(parts, en, "en", "__FALLBACK__");
            string composedVi = ComposeFromParts(parts, vi, "vi", "__FALLBACK__");

            Assert.Equal(item.DisplayName, composedEn);
            Assert.NotEqual("__FALLBACK__", composedVi);
            Assert.False(string.IsNullOrWhiteSpace(composedVi));

            // Save/load round trip without changing DisplayName or save schema
            var saved = SaveManager.ToSavedItem(item, catalog.ContentVersion);
            string json = JsonSerializer.Serialize(saved);
            var restoredDto = JsonSerializer.Deserialize<SavedItemDto>(json)!;
            var warnings = new List<string>();
            var loaded = SaveManager.FromSavedItem(
                restoredDto,
                catalog.BaseItems,
                catalog.Affixes,
                catalog.UniqueItems,
                catalog.Components,
                catalog.MonsterInfrequents,
                warnings);
            Assert.NotNull(loaded);
            Assert.Empty(warnings);
            Assert.Equal(item.DisplayName, loaded!.DisplayName);

            var loadedParts = GameSnapshotMapper.BuildItemNameParts(loaded, catalog);
            Assert.Equal(loaded.DisplayName, ComposeFromParts(loadedParts, en, "en", "__FALLBACK__"));
            Assert.Equal(composedVi, ComposeFromParts(loadedParts, vi, "vi", "__FALLBACK__"));
        }

        // 1. Many random seeds across Common, Magic, Rare
        ItemRarity[] nonUniqueRarities = [ItemRarity.Common, ItemRarity.Magic, ItemRarity.Rare];
        for (int seedIdx = 0; seedIdx < 60; seedIdx++)
        {
            var rng = new SeededRng((ulong)(9000 + seedIdx * 37));
            var baseDef = bases[seedIdx % bases.Count];
            foreach (var rarity in nonUniqueRarities)
            {
                var item = AffixAndLootGenerator.GenerateItem(baseDef, rarity, 24, affixes, rng);
                AssertItemPartsAndSaveRoundTrip(item);
            }
        }

        // 2. All Uniques
        var uniRng = new SeededRng(7777UL);
        foreach (var uni in uniques)
        {
            var uBase = catalog.BaseItems[uni.BaseItemId];
            var item = AffixAndLootGenerator.GenerateItem(uBase, ItemRarity.Unique, uni.RequiredItemLevel, affixes, uniRng, uni);
            AssertItemPartsAndSaveRoundTrip(item);
        }

        // 3. Crafting progression across all 6 orbs on Common -> Magic -> Rare
        var craftRng = new SeededRng(5555UL);
        for (int i = 0; i < 10; i++)
        {
            var item = AffixAndLootGenerator.GenerateItem(bases[i], ItemRarity.Common, 24, affixes, craftRng);
            Assert.True(HybridCraftingAndComponentSystem.ApplyCurrencyOrb(item, CurrencyOrbType.Transmutation, affixes, craftRng, rules).Success);
            AssertItemPartsAndSaveRoundTrip(item);
            Assert.True(HybridCraftingAndComponentSystem.ApplyCurrencyOrb(item, CurrencyOrbType.Alteration, affixes, craftRng, rules).Success);
            AssertItemPartsAndSaveRoundTrip(item);
            Assert.True(HybridCraftingAndComponentSystem.ApplyCurrencyOrb(item, CurrencyOrbType.Regal, affixes, craftRng, rules).Success);
            AssertItemPartsAndSaveRoundTrip(item);
            Assert.True(HybridCraftingAndComponentSystem.ApplyCurrencyOrb(item, CurrencyOrbType.Chaos, affixes, craftRng, rules).Success);
            AssertItemPartsAndSaveRoundTrip(item);
            HybridCraftingAndComponentSystem.ApplyCurrencyOrb(item, CurrencyOrbType.Exalted, affixes, craftRng, rules);
            AssertItemPartsAndSaveRoundTrip(item);

            var commonForAlch = AffixAndLootGenerator.GenerateItem(bases[(i + 5) % bases.Count], ItemRarity.Common, 24, affixes, craftRng);
            Assert.True(HybridCraftingAndComponentSystem.ApplyCurrencyOrb(commonForAlch, CurrencyOrbType.Alchemy, affixes, craftRng, rules).Success);
            AssertItemPartsAndSaveRoundTrip(commonForAlch);
        }

        // 4. All 12 Monster Infrequents: freshly dropped AND after Chaos orb crafting
        var miRng = new SeededRng(8888UL);
        foreach (var mi in mis)
        {
            var miBase = catalog.BaseItems[mi.BaseItemId];
            var miItem = HybridCraftingAndComponentSystem.CreateMonsterInfrequentItem(mi, miBase, 24, affixes, miRng);
            Assert.StartsWith($"[MI] {mi.Name} (", miItem.DisplayName, StringComparison.Ordinal);
            AssertItemPartsAndSaveRoundTrip(miItem);

            Assert.True(HybridCraftingAndComponentSystem.ApplyCurrencyOrb(miItem, CurrencyOrbType.Chaos, affixes, miRng, rules).Success);
            Assert.StartsWith("[MI] ", miItem.DisplayName, StringComparison.Ordinal);
            AssertItemPartsAndSaveRoundTrip(miItem);
        }
    }
}
