using System.Runtime.CompilerServices;
using Rpg.Application.Contracts;
using Rpg.Content;
using Rpg.Core.Common;
using Rpg.Core.Items;
using Rpg.Core.Skills;
using Rpg.Core.World;

namespace Rpg.Api.Endpoints;

public static class CatalogEndpoints
{
    private static readonly ConditionalWeakTable<ContentRegistry, CatalogResponseDto> CatalogCache = new();

    private static readonly IReadOnlyDictionary<string, (float X, float Y)> AtlasPositions =
        new Dictionary<string, (float X, float Y)>(StringComparer.Ordinal)
        {
            ["AR01"] = (62, 100),
            ["AR02"] = (156, 100),
            ["AR03"] = (282, 118),
            ["AR04"] = (195, 215),
            ["AR05"] = (68, 290),
            ["AR06"] = (162, 350),
            ["AR07"] = (248, 326),
            ["AR08"] = (310, 236),
            ["AR09"] = (392, 88),
            ["AR10"] = (434, 174),
            ["AR11"] = (434, 266),
            ["AR12"] = (512, 134),
            ["AR13"] = (512, 304),
            ["AR14"] = (392, 352),
            ["AR15"] = (120, 174),
            ["AR16"] = (348, 166)
        };

    public static RouteGroupBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1")
            .WithTags("Catalog")
            .RequireRateLimiting("api");

        group.MapGet("/catalog", (ContentRegistry catalog, HttpRequest request, HttpResponse response) =>
        {
            if (ApplyRevalidationHeaders(catalog, request, response)) return Results.StatusCode(StatusCodes.Status304NotModified);
            return Results.Ok(GetOrBuildCatalog(catalog));
        })
        .Produces<CatalogResponseDto>(200)
        .Produces(StatusCodes.Status304NotModified);

        group.MapGet("/npcs", (ContentRegistry catalog, string? areaId, HttpRequest request, HttpResponse response) =>
        {
            if (ApplyRevalidationHeaders(catalog, request, response)) return Results.StatusCode(StatusCodes.Status304NotModified);
            IReadOnlyList<NpcDefinition> sorted = catalog.SortedNpcs;
            IReadOnlyList<NpcDefinition> source = (sorted.Count > 0 ? sorted : NpcCatalog.DefaultNpcs)
                .Select(EnrichNpcLocKeys)
                .ToArray();
            if (string.IsNullOrWhiteSpace(areaId)) return Results.Ok(source);
            return Results.Ok(source.Where(n => n.AreaId.Equals(areaId.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray());
        })
        .Produces<IReadOnlyList<NpcDefinition>>(200)
        .Produces(StatusCodes.Status304NotModified);

        group.MapGet("/locale/{lang}", (string lang, HttpResponse response) =>
        {
            string normalized = (lang ?? "en").Trim().ToLowerInvariant();
            if (normalized is not ("en" or "vi")) normalized = "en";
            response.Headers.CacheControl = "public, max-age=300";
            return Results.Ok(new LocaleResponseDto(normalized, Loc.SnapshotLocale(normalized)));
        })
        .Produces<LocaleResponseDto>(200);

        return group;
    }

    /// <summary>
    /// Stamps the content-hash ETag and revalidation Cache-Control; returns true when the client's
    /// If-None-Match (strong, weak, or <c>*</c>) already matches, so the caller can answer 304.
    /// </summary>
    private static bool ApplyRevalidationHeaders(ContentRegistry catalog, HttpRequest request, HttpResponse response)
    {
        string hash = string.IsNullOrEmpty(catalog.ContentHash) ? catalog.ComputeContentHash() : catalog.ContentHash;
        string etag = $"\"{hash}\"";
        response.Headers.ETag = etag;
        response.Headers.CacheControl = "public, max-age=0, must-revalidate";
        return IfNoneMatchContains(request.Headers.IfNoneMatch, etag);
    }

    private static bool IfNoneMatchContains(Microsoft.Extensions.Primitives.StringValues headerValues, string etag)
    {
        foreach (string? header in headerValues)
        {
            if (string.IsNullOrEmpty(header)) continue;
            foreach (string raw in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string candidate = raw.StartsWith("W/", StringComparison.Ordinal) ? raw[2..] : raw;
                if (candidate == "*" || string.Equals(candidate, etag, StringComparison.Ordinal)) return true;
            }
        }
        return false;
    }

    private static CatalogResponseDto GetOrBuildCatalog(ContentRegistry catalog)
        => CatalogCache.GetValue(catalog, BuildCatalogProjection);

    private static CatalogResponseDto BuildCatalogProjection(ContentRegistry catalog)
    {
        int burnFee = catalog.EconomyRules.MarketBurnFeePercent;

        var maps = catalog.Maps.Values
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .Select((m, idx) =>
            {
                bool hasPos = AtlasPositions.TryGetValue(m.Id, out var pos);
                float ax = hasPos ? pos.X : 62f + (idx % 5) * 112f;
                float ay = hasPos ? pos.Y : 408f - (idx / 5) * 46f;
                bool isHub = m.Layout == MapLayoutKey.Hub || m.Id == "AR04";
                bool isPinnacle = m.Id == "AR14";
                return new CatalogMapDto(
                    m.Id,
                    Loc.Key(m.Name),
                    m.Name,
                    m.Kind.ToString(),
                    m.RecommendedLevel,
                    m.Tileset,
                    m.Layout.ToString(),
                    m.BossId,
                    m.Exits.Select(e => e.ToAreaId).ToList(),
                    isHub,
                    isPinnacle,
                    ax,
                    ay);
            })
            .ToList();

        var skills = catalog.Skills.Values
            .OrderBy(s => s.Id, StringComparer.Ordinal)
            .Select(s => new CatalogSkillDto(
                s.Id,
                Loc.Key(s.Name),
                Loc.Key(s.Description),
                s.DamageType.ToString(),
                s.ResourceCost,
                s.Cooldown,
                s.AreaOfEffect,
                SkillExecutor.ResolveCastRangeMeters(s),
                s.Tags,
                s.RequiredLevel,
                s.Name,
                s.Description))
            .ToList();

        var supports = catalog.Supports.Values
            .OrderBy(s => s.Id, StringComparer.Ordinal)
            .Select(s => new CatalogSupportDto(s.Id, Loc.Key(s.Name), s.RequiredTags, s.ExcludedTags, s.Name, s.Description))
            .ToList();

        var passives = catalog.PassiveNodes.Values
            .OrderBy(p => p.Id, StringComparer.Ordinal)
            .Select(p => new CatalogPassiveNodeDto(
                p.Id,
                Loc.Key(p.Name),
                Loc.Key(p.Description),
                p.Branch,
                p.Prerequisite.ToString(),
                p.PrerequisiteNodeId,
                p.AlternativeNodes,
                p.IsKeystone,
                p.UiX,
                p.UiY,
                p.Name,
                p.Description))
            .ToList();

        var fishbone = catalog.FishboneNodes.Values
            .OrderBy(f => f.CoreSkillId, StringComparer.Ordinal)
            .ThenBy(f => f.ColumnIndex)
            .Select(f => new CatalogFishboneNodeDto(
                f.Id,
                f.CoreSkillId,
                Loc.Key(f.Name),
                Loc.Key(f.Description),
                f.Lane.ToString(),
                f.ColumnIndex,
                f.ParentNodeId,
                f.ExclusiveWithNodeId,
                f.MaxRank,
                f.AddedProjectilesPerRank,
                f.AddedPiercePerRank,
                f.AreaRadiusBonusPerRank,
                f.CooldownReductionPerRank,
                f.ConvertedDamageType?.ToString(),
                $"loc.fb.{f.Id.ToLowerInvariant()}.name",
                $"loc.fb.{f.Id.ToLowerInvariant()}.desc"))
            .ToList();

        var components = catalog.Components.Values
            .OrderBy(c => c.Id, StringComparer.Ordinal)
            .Select(c => new CatalogComponentDto(
                c.Id,
                Loc.Key(c.Name),
                c.ApplicableSlots.Select(s => s.ToString()).ToList(),
                c.Description,
                c.TargetCoreSkillIds,
                $"loc.cmp.{c.Id.ToLowerInvariant()}.name",
                $"loc.cmp.{c.Id.ToLowerInvariant()}.desc"))
            .ToList();

        var canonicalDefs = catalog.Currencies.Count > 0
            ? catalog.Currencies.Values.OrderBy(c => c.SubunitValue).ThenBy(c => c.Id, StringComparer.Ordinal).ToList()
            : FlameCrystalEconomy.All.ToList();

        var canonicalCurrencies = canonicalDefs
            .Select(c => new CatalogCanonicalCurrencyDto(
                c.Id,
                c.DisplayName,
                ResolveCurrencyIconId(c),
                c.LegacyOrbType?.ToString(),
                c.LegacyOrbType.HasValue,
                burnFee,
                c.SubunitValue,
                c.IsPrimaryTradeUnit,
                $"loc.cur.{c.Id.ToLowerInvariant()}.name",
                $"loc.cur.{c.Id.ToLowerInvariant()}.desc"))
            .ToList();

        IReadOnlyList<NpcDefinition> npcs = (catalog.Npcs.Count > 0
            ? catalog.SortedNpcs
            : NpcCatalog.DefaultNpcs)
            .Select(EnrichNpcLocKeys)
            .ToList();

        var quests = catalog.Quests.Values
            .OrderBy(q => q.Id, StringComparer.Ordinal)
            .Select(q => new CatalogQuestDto(q.Id, q.ActId, q.Category.ToString(), Loc.Key(q.TitleKey), q.GiverNpcId, q.TurnInNpcId, q.TitleKey))
            .ToList();

        var loreEntries = catalog.LoreEntries.Values
            .OrderBy(l => l.Id, StringComparer.Ordinal)
            .Select(l => new CatalogLoreEntryDto(
                l.Id, l.Kind.ToString(), Loc.Key(l.Name), l.Name, l.BodyKey, l.IntroKey, l.UnlockEvent, l.UnlockRefId, l.Hidden))
            .ToList();

        var achievements = catalog.Achievements.Values
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .Select(a => new CatalogAchievementDto(
                a.Id, Loc.Key(a.NameKey), a.NameKey, Loc.Key(a.DescriptionKey), a.DescriptionKey, a.Category.ToString(), a.Hidden, Loc.Key(a.RewardTextKey), a.RewardTextKey))
            .ToList();

        var acts = catalog.Acts.Values
            .OrderBy(a => a.Order)
            .Select(a => new CatalogActDto(
                a.Id, a.Order, Loc.Key(a.TitleKey), a.TitleKey, Loc.Key(a.FlavorKey), a.FlavorKey, a.AreaIds))
            .ToList();

        var monsters = catalog.GetCombinedMonsters().Values
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .Select(m => new CatalogMonsterDto(
                m.Id,
                Loc.Key(m.Name),
                m.Name,
                m.Kind.ToString(),
                m.MaxHealth,
                m.BaseDamage,
                m.BaseResistances.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value)))
            .ToList();

        var crucibleRecipes = CrucibleRecipeCatalog.AllRecipes
            .Select(r => new CatalogCrucibleRecipeDto(
                r.BlueprintId,
                r.ResultComponentId,
                r.RequiredMaterials,
                r.RequiredMasteryRank,
                CrucibleRecipeCatalog.GetPrimaryFamily(r).ToString()))
            .ToList();

        return new CatalogResponseDto(
            catalog.SchemaVersion,
            catalog.ContentVersion,
            skills,
            supports,
            passives,
            fishbone,
            maps,
            components,
            Enum.GetNames<CurrencyOrbType>(),
            canonicalCurrencies,
            npcs,
            quests,
            loreEntries,
            achievements,
            monsters,
            crucibleRecipes,
            ContentHash: string.IsNullOrEmpty(catalog.ContentHash) ? catalog.ComputeContentHash() : catalog.ContentHash,
            Acts: acts);
    }

    internal static string ResolveCurrencyIconId(CanonicalCurrencyDef currency)
    {
        if (currency.LegacyOrbType.HasValue)
            return currency.LegacyOrbType.Value.ToString();
        return currency.Id switch
        {
            FlameCrystalEconomy.IdFlameDust => "FlameDust",
            FlameCrystalEconomy.IdFlameSand => "FlameSand",
            FlameCrystalEconomy.IdFlameCrystal => "FlameCrystal",
            FlameCrystalEconomy.IdSovereignCore => "SovereignFlameCore",
            _ => currency.Id
        };
    }

    internal static NpcDefinition EnrichNpcLocKeys(NpcDefinition npc)
    {
        string idSlug = npc.Id.ToLowerInvariant();
        string factionSlug = (npc.Faction ?? string.Empty).Trim().ToLowerInvariant().Replace(' ', '_');
        return npc with
        {
            NameKey = npc.NameKey ?? $"loc.npc.{idSlug}.name",
            TitleKey = npc.TitleKey ?? $"loc.npc.{idSlug}.title",
            FactionKey = npc.FactionKey ?? (string.IsNullOrEmpty(factionSlug) ? null : $"loc.faction.{factionSlug}.name"),
            Lines = npc.Lines
                .Select(l => l.TextKey != null ? l : l with { TextKey = $"loc.npc.{idSlug}.line.{l.Id.ToLowerInvariant()}" })
                .ToList()
        };
    }
}
