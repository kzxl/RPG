using System.Text.Json;
using System.Text.RegularExpressions;
using Rpg.Application.Contracts;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Modifiers;
using Rpg.Core.Progression;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed partial class Brief16LocalizationTests
{
    private static string ResolveRepoRoot()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        return Directory.GetParent(dataDir)?.FullName
            ?? throw new InvalidOperationException("Could not resolve repo root from data/.");
    }

    private static Dictionary<string, string> ReadLocaleJson(string path)
        => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))
           ?? throw new InvalidOperationException($"Failed to parse locale JSON: {path}");

    [GeneratedRegex(@"\{[0-9]+\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"\b(?:MAT_[A-Z0-9_]+|SKL\d{3}|MON\d{3}|ITM\d{3}|CMP\d{3}|CUR_[A-Z0-9_]+|BP_CMP\d{3}|LRE\d{3}|PNS\d{3}|FB_SKL\d{3}_[A-Z0-9]+|B0[1-6])\b|\(AR\d{2}\)", RegexOptions.Compiled)]
    private static partial Regex RawCatalogIdRegex();

    // Small explicit allow-list of locale entries where EN and VI intentionally share the same string:
    // proper nouns, universal gamer abbreviations, or format-only placeholders.
    private static readonly HashSet<string> IdenticalEnViAllowList = new(StringComparer.Ordinal)
    {
        "loc.faction.hearthfall.name",
        "loc.lore.lre017.name",
        "loc.flask.mana.name",
        "loc.passive.pns007.desc",
        "loc.npc.npc_halv.name",
        "loc.npc.npc_maren.name",
        "loc.npc.npc_soren.name",
        "loc.npc.npc_tova.name",
        "loc.npc.npc_vesper.name",
        "loc.stat.mana",
        "loc.stat.dps",
        "loc.stat.str",
        "loc.stat.dex",
        "loc.stat.int",
        "tip.base.defense",
        "tip.base.stat_pair",
        "tip.req.level",
        "tip.req.str",
        "tip.req.dex",
        "tip.req.int",
        "tip.mod.added_stat",
        "tip.mod.added_pct_stat",
        "tip.mod.added_pct_plain",
        "toast.common.literal",
        "toast.loot.grant_entry",
        "float.loot_grant",
    };

    private static string ResolveTooltipLine(TooltipLine line, IReadOnlyDictionary<string, string> table)
    {
        if (string.IsNullOrEmpty(line.MessageKey)) return line.Text;
        return FormatStructured(line.MessageKey, line.MessageArgs, table, line.Text);
    }

    private static string FormatStructured(
        string messageKey,
        IReadOnlyList<TooltipMessageArg>? args,
        IReadOnlyDictionary<string, string> table,
        string fallback)
    {
        if (!table.TryGetValue(messageKey, out string? template) || string.IsNullOrEmpty(template))
            return fallback;
        if (args is null || args.Count == 0) return template;

        string joiner = messageKey == "tip.base.defense" ? "  ·  " : ", ";
        var resolved = new string[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg.Items is { Count: > 0 })
            {
                resolved[i] = string.Join(joiner, arg.Items.Select(sub => FormatStructured(sub.MessageKey, sub.Args, table, sub.Args?.FirstOrDefault()?.Value ?? string.Empty)));
            }
            else if (!string.IsNullOrEmpty(arg.Key) && table.TryGetValue(arg.Key, out string? keyVal))
            {
                resolved[i] = keyVal;
            }
            else
            {
                resolved[i] = arg.Value;
            }
        }

        return PlaceholderRegex().Replace(template, m =>
        {
            int idx = int.Parse(m.Value[1..^1]);
            return idx >= 0 && idx < resolved.Length ? resolved[idx] : m.Value;
        });
    }

    [Fact]
    public void Guard_NoUnstructuredLastStatusToastOrPlainSetStatusToastInServerSource()
    {
        string root = ResolveRepoRoot();
        var dirs = new[]
        {
            Path.Combine(root, "src", "Rpg.Application"),
            Path.Combine(root, "src", "Rpg.Api"),
        };

        var violations = new List<string>();
        var assignRegex = new Regex(@"\bLastStatusToast\s*=", RegexOptions.Compiled);
        var setExplicitNullRegex = new Regex(@"\bSetStatusToast\s*\([^;]+,\s*null\s*\)", RegexOptions.Compiled);

        // Compile-time API guard: GameSessionController must not expose a 1-arg SetStatusToast(string) overload
        // or a public setter on LastStatusToast.
        var toastProp = typeof(GameSessionController).GetProperty(nameof(GameSessionController.LastStatusToast));
        Assert.NotNull(toastProp);
        Assert.True(toastProp!.SetMethod is null || !toastProp.SetMethod.IsPublic, "LastStatusToast setter must not be public.");
        var setMethods = typeof(GameSessionController).GetMethods().Where(m => m.Name == nameof(GameSessionController.SetStatusToast)).ToList();
        Assert.NotEmpty(setMethods);
        Assert.All(setMethods, m => Assert.True(m.GetParameters().Length >= 2, "SetStatusToast must require structured StatusToastDto parameter."));

        foreach (string dir in dirs)
        {
            foreach (string file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                    file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                    continue;

                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    string trimmed = line.Trim();
                    if (trimmed.StartsWith("//")) continue;

                    if (assignRegex.IsMatch(line))
                    {
                        bool isControllerBackingField =
                            rel.EndsWith("src/Rpg.Application/Session/GameSessionController.cs", StringComparison.Ordinal) &&
                            (trimmed.Contains("public string LastStatusToast") ||
                             trimmed.StartsWith("LastStatusToast = message") ||
                             trimmed.StartsWith("LastStatusToast = \"Ready\"") ||
                             trimmed.StartsWith("LastStatusToast = save.LastStatusToast"));
                        bool isDtoPropertyInit =
                            trimmed.StartsWith("LastStatusToast =") &&
                            (rel.EndsWith("GameSnapshotMapper.cs", StringComparison.Ordinal) ||
                             rel.EndsWith("SaveFileManager.cs", StringComparison.Ordinal) ||
                             rel.EndsWith("CharacterPersistenceService.cs", StringComparison.Ordinal));
                        if (!isControllerBackingField && !isDtoPropertyInit)
                        {
                            violations.Add($"{rel}:{i + 1}: direct LastStatusToast assignment -> {trimmed}");
                        }
                    }

                    if (setExplicitNullRegex.IsMatch(line))
                    {
                        violations.Add($"{rel}:{i + 1}: SetStatusToast with null structured payload -> {trimmed}");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, "Unstructured status toast sites found:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void Guard_NoGlobalLocSetLocaleInParallelTests()
    {
        string root = ResolveRepoRoot();
        string testsDir = Path.Combine(root, "tests");
        var violations = new List<string>();

        foreach (string file in Directory.GetFiles(testsDir, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                continue;
            if (Path.GetFileName(file) == "Brief16LocalizationTests.cs")
                continue;

            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("Loc.SetLocale(", StringComparison.Ordinal))
                    violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
            }
        }

        Assert.True(violations.Count == 0, "Tests must not mutate global Loc.SetLocale:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void LocaleFiles_AreSymmetric_SamePlaceholders_AndViDiffersFromEnExceptAllowList()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");

        string enPrimary = Path.Combine(dataDir, "locales", "en.json");
        string viPrimary = Path.Combine(dataDir, "locales", "vi.json");
        string enMirror = Path.Combine(dataDir, "locale_en.json");
        string viMirror = Path.Combine(dataDir, "locale_vi.json");

        Assert.Equal(File.ReadAllText(enPrimary), File.ReadAllText(enMirror));
        Assert.Equal(File.ReadAllText(viPrimary), File.ReadAllText(viMirror));

        var en = ReadLocaleJson(enPrimary);
        var vi = ReadLocaleJson(viPrimary);

        Assert.Empty(en.Keys.Except(vi.Keys));
        Assert.Empty(vi.Keys.Except(en.Keys));

        var placeholderMismatches = new List<string>();
        var identicalViolations = new List<string>();
        var rawIdViolations = new List<string>();

        foreach (var (key, enVal) in en)
        {
            string viVal = vi[key];
            Assert.False(string.IsNullOrWhiteSpace(enVal), $"Empty EN value for {key}");
            Assert.False(string.IsNullOrWhiteSpace(viVal), $"Empty VI value for {key}");

            var enPh = PlaceholderRegex().Matches(enVal).Select(m => m.Value).Distinct().OrderBy(x => x).ToList();
            var viPh = PlaceholderRegex().Matches(viVal).Select(m => m.Value).Distinct().OrderBy(x => x).ToList();
            if (!enPh.SequenceEqual(viPh))
                placeholderMismatches.Add($"{key}: EN=[{string.Join(',', enPh)}] VI=[{string.Join(',', viPh)}]");

            if (string.Equals(enVal.Trim(), viVal.Trim(), StringComparison.Ordinal) &&
                !IdenticalEnViAllowList.Contains(key))
            {
                identicalViolations.Add($"{key}: \"{enVal}\"");
            }

            if (RawCatalogIdRegex().IsMatch(enVal))
                rawIdViolations.Add($"EN {key}: {enVal}");
            if (RawCatalogIdRegex().IsMatch(viVal))
                rawIdViolations.Add($"VI {key}: {viVal}");
        }

        Assert.True(placeholderMismatches.Count == 0, "Placeholder mismatches:\n" + string.Join('\n', placeholderMismatches));
        Assert.True(identicalViolations.Count == 0, "Untranslated VI keys (identical to EN outside allow-list):\n" + string.Join('\n', identicalViolations));
        Assert.True(rawIdViolations.Count == 0, "Raw catalog IDs leaked into locale text:\n" + string.Join('\n', rawIdViolations));
    }

    [Fact]
    public void Tooltips_CoverEveryBaseItemAffixUniqueComponentAndMI_InEnAndVi_WithNoRawIds()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var en = ReadLocaleJson(Path.Combine(dataDir, "locales", "en.json"));
        var vi = ReadLocaleJson(Path.Combine(dataDir, "locales", "vi.json"));

        Assert.Equal("en", Loc.CurrentLocale);
        Assert.True(catalog.BaseItems.Count >= 30);
        Assert.True(catalog.Affixes.Count >= 22);
        Assert.True(catalog.UniqueItems.Count >= 6);
        Assert.True(catalog.Components.Count >= 8);
        Assert.True(catalog.MonsterInfrequents.Count >= 12);

        void VerifyTooltip(ItemInstance item, string label, ItemInstance? equipped = null)
        {
            var model = TooltipBuilder.BuildItemTooltip(item, equipped, null, catalog.Affixes);
            Assert.NotEmpty(model.Lines);
            foreach (var line in model.Lines.Concat(model.CompareDiffLines))
            {
                if (line.Section == "Flavor") continue;
                Assert.False(string.IsNullOrWhiteSpace(line.MessageKey), $"{label}: missing MessageKey on '{line.Text}'");
                string enText = ResolveTooltipLine(line, en);
                string viText = ResolveTooltipLine(line, vi);
                Assert.False(string.IsNullOrWhiteSpace(enText), $"{label}: empty EN tooltip for {line.MessageKey}");
                Assert.False(string.IsNullOrWhiteSpace(viText), $"{label}: empty VI tooltip for {line.MessageKey}");
                Assert.DoesNotMatch(RawCatalogIdRegex(), enText);
                Assert.DoesNotMatch(RawCatalogIdRegex(), viText);
            }
        }

        // Every Base Item
        BaseItemData? prevWeapon = null;
        foreach (var baseItem in catalog.BaseItems.Values)
        {
            var inst = new ItemInstance
            {
                BaseItem = baseItem,
                Rarity = ItemRarity.Common,
                ItemLevel = Math.Max(1, baseItem.RequiredLevel),
                DisplayName = baseItem.Name,
            };
            ItemInstance? eq = baseItem.Slot == ItemSlot.MainHand && prevWeapon is not null
                ? new ItemInstance { BaseItem = prevWeapon, DisplayName = prevWeapon.Name }
                : null;
            VerifyTooltip(inst, $"BaseItem {baseItem.Id}", eq);
            if (baseItem.Slot == ItemSlot.MainHand) prevWeapon = baseItem;
        }

        // Every Affix (using first tier)
        var anyWeapon = catalog.BaseItems.Values.First(b => b.Slot == ItemSlot.MainHand);
        foreach (var affix in catalog.Affixes.Values)
        {
            var tier = affix.Tiers[0];
            var mod = affix.ModifierTemplate with { Value = tier.Max };
            var inst = new ItemInstance
            {
                BaseItem = anyWeapon,
                Rarity = ItemRarity.Magic,
                ItemLevel = Math.Max(1, tier.ItemLevel),
                DisplayName = anyWeapon.Name,
            };
            var rolled = new RolledAffixInstance(affix.Id, affix.DisplayName, affix.Slot, affix.Scope, tier.TierNumber, mod);
            if (affix.Slot == AffixSlotKind.Prefix) inst.Prefixes.Add(rolled);
            else inst.Suffixes.Add(rolled);
            VerifyTooltip(inst, $"Affix {affix.Id}");
        }

        // Every Unique
        foreach (var uniq in catalog.UniqueItems.Values)
        {
            var baseItem = catalog.BaseItems[uniq.BaseItemId];
            var inst = new ItemInstance
            {
                BaseItem = baseItem,
                UniqueId = uniq.Id,
                Rarity = ItemRarity.Unique,
                ItemLevel = 20,
                DisplayName = uniq.Name,
                FlavorText = uniq.FlavorText,
            };
            inst.UniqueModifiers.AddRange(uniq.UniqueEffects);
            VerifyTooltip(inst, $"Unique {uniq.Id}");
        }

        // Every Component
        foreach (var comp in catalog.Components.Values)
        {
            var slot = comp.ApplicableSlots[0];
            var baseItem = catalog.BaseItems.Values.First(b => b.Slot == slot);
            var inst = new ItemInstance
            {
                BaseItem = baseItem,
                Rarity = ItemRarity.Rare,
                ItemLevel = 20,
                DisplayName = baseItem.Name,
                AttachedComponentId = comp.Id,
                AttachedComponentName = comp.Name,
            };
            inst.ComponentModifiers.AddRange(comp.Modifiers);
            VerifyTooltip(inst, $"Component {comp.Id}");
        }

        // Every Monster Infrequent
        foreach (var mi in catalog.MonsterInfrequents.Values)
        {
            var baseItem = catalog.BaseItems[mi.BaseItemId];
            var inst = new ItemInstance
            {
                BaseItem = baseItem,
                IsMonsterInfrequent = true,
                MonsterInfrequentId = mi.Id,
                Rarity = ItemRarity.Rare,
                ItemLevel = 20,
                DisplayName = mi.Name,
                FlavorText = mi.FlavorText,
            };
            inst.MonsterInfrequentModifiers.AddRange(mi.ImplicitModifiers);
            VerifyTooltip(inst, $"MI {mi.Id}");
        }
    }

    [Fact]
    public void FullCatalogCoverage_NpcsLoreAchievementsPassivesFishboneHazardsCurrencies()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var en = ReadLocaleJson(Path.Combine(dataDir, "locales", "en.json"));
        var vi = ReadLocaleJson(Path.Combine(dataDir, "locales", "vi.json"));

        // 15 NPCs: name, title, faction, all dialogue lines
        Assert.Equal(15, catalog.Npcs.Count);
        foreach (var npc in catalog.Npcs.Values)
        {
            Assert.False(string.IsNullOrWhiteSpace(npc.NameKey));
            Assert.False(string.IsNullOrWhiteSpace(npc.TitleKey));
            Assert.False(string.IsNullOrWhiteSpace(npc.FactionKey));
            Assert.True(en.ContainsKey(npc.NameKey!) && vi.ContainsKey(npc.NameKey!), $"Missing NPC nameKey {npc.NameKey}");
            Assert.True(en.ContainsKey(npc.TitleKey!) && vi.ContainsKey(npc.TitleKey!), $"Missing NPC titleKey {npc.TitleKey}");
            Assert.True(en.ContainsKey(npc.FactionKey!) && vi.ContainsKey(npc.FactionKey!), $"Missing NPC factionKey {npc.FactionKey}");
            Assert.NotEmpty(npc.Lines);
            foreach (var line in npc.Lines)
            {
                Assert.False(string.IsNullOrWhiteSpace(line.TextKey));
                Assert.True(en.ContainsKey(line.TextKey!) && vi.ContainsKey(line.TextKey!), $"Missing NPC line key {line.TextKey}");
            }
        }

        // 58 Lore entries
        Assert.True(catalog.LoreEntries.Count >= 58);
        foreach (var lore in catalog.LoreEntries.Values)
        {
            Assert.True(en.ContainsKey(lore.Name) && vi.ContainsKey(lore.Name), $"Missing lore nameKey {lore.Name}");
            Assert.True(en.ContainsKey(lore.BodyKey) && vi.ContainsKey(lore.BodyKey), $"Missing lore bodyKey {lore.BodyKey}");
        }

        // 12 Achievements (name, desc, reward)
        Assert.True(catalog.Achievements.Count >= 12);
        foreach (var ach in catalog.Achievements.Values)
        {
            Assert.True(en.ContainsKey(ach.NameKey) && vi.ContainsKey(ach.NameKey), $"Missing ach nameKey {ach.NameKey}");
            Assert.True(en.ContainsKey(ach.DescriptionKey) && vi.ContainsKey(ach.DescriptionKey), $"Missing ach descKey {ach.DescriptionKey}");
            Assert.True(en.ContainsKey(ach.RewardTextKey) && vi.ContainsKey(ach.RewardTextKey), $"Missing ach rewardKey {ach.RewardTextKey}");
        }

        // 76 Passives (name, desc)
        Assert.Equal(76, catalog.PassiveNodes.Count);
        foreach (var p in catalog.PassiveNodes.Values)
        {
            string nk = $"loc.passive.{p.Id.ToLowerInvariant()}.name";
            string dk = $"loc.passive.{p.Id.ToLowerInvariant()}.desc";
            Assert.True(en.ContainsKey(nk) && vi.ContainsKey(nk), $"Missing passive name {nk}");
            Assert.True(en.ContainsKey(dk) && vi.ContainsKey(dk), $"Missing passive desc {dk}");
        }

        // 30 Fishbone nodes (name, desc)
        Assert.Equal(30, catalog.FishboneNodes.Count);
        foreach (var fb in catalog.FishboneNodes.Values)
        {
            string nk = $"loc.fb.{fb.Id.ToLowerInvariant()}.name";
            string dk = $"loc.fb.{fb.Id.ToLowerInvariant()}.desc";
            Assert.True(en.ContainsKey(nk) && vi.ContainsKey(nk), $"Missing fishbone name {nk}");
            Assert.True(en.ContainsKey(dk) && vi.ContainsKey(dk), $"Missing fishbone desc {dk}");
        }

        // 6 Hazards
        Assert.Equal(6, catalog.Hazards.Count);
        foreach (var hz in catalog.Hazards.Values)
        {
            string nk = $"loc.hz.{hz.Id.ToLowerInvariant()}.name";
            Assert.True(en.ContainsKey(nk) && vi.ContainsKey(nk), $"Missing hazard name {nk}");
        }

        // 8 Components (name & desc)
        Assert.Equal(8, catalog.Components.Count);
        foreach (var cmp in catalog.Components.Values)
        {
            string nk = $"loc.cmp.{cmp.Id.ToLowerInvariant()}.name";
            string dk = $"loc.cmp.{cmp.Id.ToLowerInvariant()}.desc";
            Assert.True(en.ContainsKey(nk) && vi.ContainsKey(nk), $"Missing component name {nk}");
            Assert.True(en.ContainsKey(dk) && vi.ContainsKey(dk), $"Missing component desc {dk}");
        }

        // 10 Canonical Currencies (name & desc)
        var currencies = catalog.Currencies.Count > 0 ? catalog.Currencies.Values.ToList() : FlameCrystalEconomy.All.ToList();
        Assert.Equal(10, currencies.Count);
        foreach (var cur in currencies)
        {
            string nk = $"loc.cur.{cur.Id.ToLowerInvariant()}.name";
            string dk = $"loc.cur.{cur.Id.ToLowerInvariant()}.desc";
            Assert.True(en.ContainsKey(nk) && vi.ContainsKey(nk), $"Missing currency name {nk}");
            Assert.True(en.ContainsKey(dk) && vi.ContainsKey(dk), $"Missing currency desc {dk}");
        }

        // Quests: no internal area/boss codes in player-facing text
        foreach (var q in catalog.Quests.Values)
        {
            Assert.DoesNotMatch(RawCatalogIdRegex(), Loc.Get(q.TitleKey, "en"));
            Assert.DoesNotMatch(RawCatalogIdRegex(), Loc.Get(q.TitleKey, "vi"));
            Assert.DoesNotMatch(RawCatalogIdRegex(), Loc.Get(q.SummaryKey, "en"));
            Assert.DoesNotMatch(RawCatalogIdRegex(), Loc.Get(q.SummaryKey, "vi"));
            foreach (var step in q.Steps)
            {
                foreach (var obj in step.Objectives)
                {
                    if (!string.IsNullOrEmpty(obj.DescriptionKey))
                    {
                        Assert.DoesNotMatch(RawCatalogIdRegex(), Loc.Get(obj.DescriptionKey, "en"));
                        Assert.DoesNotMatch(RawCatalogIdRegex(), Loc.Get(obj.DescriptionKey, "vi"));
                    }
                }
            }
        }

        // Damage type label stays "Axit", and skill SKL008 uses the Brief 18 name
        Assert.Equal("Axit", vi["loc.dmg.acid"]);
        Assert.Equal("Thực Cốt Toan", vi["loc.skill.skl008.name"]);
    }

    [Fact]
    public void SalvageAndFlameVein_EmitLocalizedMaterialNameNotRawMatId()
    {
        string dataDir = ContentCatalogLoader.ResolveDataDirectory()
            ?? throw new InvalidOperationException("Could not resolve data/ directory.");
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(dataDir, validate: true, freeze: true);
        Assert.True(ContentCatalogLoader.TryLoadLocalesFromDataDirectory(dataDir));

        var session = new GameSessionController(seed: 12345UL, initializeStarterLoadout: true, catalog: catalog);

        var wandBase = catalog.BaseItems.Values.First(b => b.ItemClass == ItemClass.Wand);
        var wand = new ItemInstance { BaseItem = wandBase, Rarity = ItemRarity.Magic, ItemLevel = 5, DisplayName = wandBase.Name };
        session.Inventory.TryAddItem(wand);

        var result = session.SalvageInventoryItem(wand.InstanceId);
        Assert.NotNull(result);
        Assert.DoesNotContain("MAT_", result!.Summary);
        Assert.NotNull(session.LastStatusToastStructured);
        Assert.Equal("toast.crucible.salvaged", session.LastStatusToastStructured!.MessageKey);
        Assert.DoesNotContain("MAT_", session.LastStatusToast);
    }
}
