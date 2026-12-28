using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Rpg.Api.Data;
using Rpg.Api.Hubs;
using Rpg.Api.Services.Economy;
using Rpg.Application.Contracts;
using Rpg.Content;

namespace Rpg.Api.Services;

public sealed record LeaderboardEntryDto(
    int Rank,
    Guid CharacterId,
    string CharacterName,
    string Archetype,
    int Level,
    int BossKillsCount,
    int HighestEndgameTier,
    string CurrentAreaId,
    string LastChannelId,
    double PlaytimeSeconds,
    int HighestSpireFloor = 0);

public sealed record StashItemDto(
    Guid Id,
    string BaseItemId,
    string? UniqueId,
    string DisplayName,
    string Slot,
    string Rarity,
    int ItemLevel,
    DateTimeOffset StoredAtUtc,
    string ItemClass = "",
    int RequiredLevel = 1,
    string? AttachedComponentId = null,
    string? MonsterInfrequentId = null,
    IReadOnlyList<TooltipLineDto>? AffixLines = null,
    ItemNamePartsDto? NameParts = null,
    string? StackMaterialId = null,
    int StackQuantity = 0);

public sealed record MarketListingDto(
    Guid Id,
    Guid SellerUserId,
    string SellerCharacterName,
    string BaseItemId,
    string? UniqueId,
    string DisplayName,
    string Slot,
    string Rarity,
    int ItemLevel,
    string PriceOrbType,
    int PriceAmount,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? SoldAtUtc,
    string ItemClass = "",
    int RequiredLevel = 1,
    string? AttachedComponentId = null,
    string? MonsterInfrequentId = null,
    IReadOnlyList<TooltipLineDto>? AffixLines = null,
    ItemNamePartsDto? NameParts = null,
    string? StackMaterialId = null,
    int StackQuantity = 0);

public sealed record PendingPayoutDto(
    Guid Id,
    string OrbType,
    int Amount,
    string SourceDescription,
    DateTimeOffset CreatedAtUtc,
    StatusToastDto? SourceStructured = null);

public sealed record EconomyActionResult(
    bool Success,
    string Message,
    int StatusCode,
    InventoryAndBuildSnapshot? Build = null,
    StatusToastDto? MessageStructured = null);

public sealed record EconomyCurrencyBreakdownDto(
    string CanonicalId,
    string DisplayName,
    int ListingCount,
    long VolumeUnits,
    long BurnedUnits,
    long VolumeFlameDust,
    long BurnedFlameDust);

public sealed record EconomySummaryDto(
    int ActiveListings,
    int SoldListings,
    int PendingPayouts,
    int BurnFeePercent,
    long TotalVolumeFlameDust,
    long TotalBurnedFlameDust,
    string TotalVolumeFormatted,
    string TotalBurnedFormatted,
    IReadOnlyList<EconomyCurrencyBreakdownDto> ByCurrency);

/// <summary>
/// Thin facade over focused economy services (<see cref="AccountStashService"/>, <see cref="MarketExchangeService"/>,
/// <see cref="PayoutSettlementService"/>, <see cref="EconomyAuditService"/>) sharing <see cref="CharacterWriteCoordinator"/>.
/// </summary>
public sealed class SocialEconomyService
{
    private readonly IDbContextFactory<RpgDbContext> _dbFactory;
    private readonly AccountStashService _stash;
    private readonly MarketExchangeService _market;
    private readonly PayoutSettlementService _payouts;
    private readonly EconomyAuditService _audit;

    public SocialEconomyService(
        IDbContextFactory<RpgDbContext> dbFactory,
        GameInstanceManager instances,
        CharacterWriteCoordinator? writeCoordinator = null,
        ContentRegistry? catalog = null,
        IHubContext<GameHub>? hubContext = null)
    {
        _dbFactory = dbFactory;
        var coordinator = writeCoordinator ?? new CharacterWriteCoordinator();
        _stash = new AccountStashService(dbFactory, instances, coordinator, catalog);
        _market = new MarketExchangeService(dbFactory, instances, coordinator, catalog, hubContext);
        _payouts = new PayoutSettlementService(dbFactory, instances, coordinator);
        _audit = new EconomyAuditService(dbFactory);
    }

    public async Task<IReadOnlyList<LeaderboardEntryDto>> GetLeaderboardAsync(string sort = "level", int limit = 25, CancellationToken ct = default)
    {
        int take = Math.Clamp(limit, 1, 100);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        IQueryable<CharacterEntity> ranked = (sort ?? "level").Trim().ToLowerInvariant() switch
        {
            "bosses" => db.Characters.OrderByDescending(c => c.BossKillsCount).ThenByDescending(c => c.Level),
            "tier" => db.Characters.OrderByDescending(c => c.HighestEndgameTier).ThenByDescending(c => c.Level),
            "spire" => db.Characters.OrderByDescending(c => c.HighestSpireFloor).ThenByDescending(c => c.Level),
            "playtime" => db.Characters.OrderByDescending(c => c.PlaytimeSeconds).ThenByDescending(c => c.Level),
            _ => db.Characters.OrderByDescending(c => c.Level).ThenByDescending(c => c.BossKillsCount)
        };

        var rows = await ranked
            .Take(take)
            .AsNoTracking()
            .Select(c => new
            {
                c.Id, c.Name, c.Archetype, c.Level, c.BossKillsCount,
                c.HighestEndgameTier, c.HighestSpireFloor, c.CurrentAreaId, c.LastChannelId, c.PlaytimeSeconds
            })
            .ToListAsync(ct);

        return rows.Select((r, idx) => new LeaderboardEntryDto(
            idx + 1, r.Id, r.Name, r.Archetype, r.Level, r.BossKillsCount,
            r.HighestEndgameTier, r.CurrentAreaId, r.LastChannelId, r.PlaytimeSeconds, r.HighestSpireFloor)).ToList();
    }

    public Task<IReadOnlyList<StashItemDto>> ListStashAsync(Guid userId, CancellationToken ct = default)
        => _stash.ListStashAsync(userId, ct);

    public Task<EconomyActionResult> DepositToStashAsync(Guid userId, Guid instanceId, Guid itemInstanceId, CancellationToken ct = default)
        => _stash.DepositToStashAsync(userId, instanceId, itemInstanceId, ct);

    public Task<EconomyActionResult> WithdrawFromStashAsync(Guid userId, Guid instanceId, Guid stashItemId, CancellationToken ct = default)
        => _stash.WithdrawFromStashAsync(userId, instanceId, stashItemId, ct);

    public Task<IReadOnlyList<MarketListingDto>> BrowseMarketAsync(string? rarity, string? slot, string? query, string? status = "Active", CancellationToken ct = default)
        => _market.BrowseMarketAsync(rarity, slot, query, status, ct);

    public Task<EconomyActionResult> ListOnMarketAsync(Guid userId, Guid instanceId, Guid itemInstanceId, string orbType, int priceAmount, CancellationToken ct = default)
        => _market.ListOnMarketAsync(userId, instanceId, itemInstanceId, orbType, priceAmount, ct);

    public Task<EconomyActionResult> ListStackableOnMarketAsync(Guid userId, Guid instanceId, string materialId, int quantity, string currencyId, int priceAmount, CancellationToken ct = default)
        => _market.ListStackableOnMarketAsync(userId, instanceId, materialId, quantity, currencyId, priceAmount, ct);

    public Task<EconomyActionResult> BuyMarketListingAsync(Guid userId, Guid instanceId, Guid listingId, CancellationToken ct = default)
        => _market.BuyMarketListingAsync(userId, instanceId, listingId, ct);

    public Task<EconomyActionResult> CancelMarketListingAsync(Guid userId, Guid instanceId, Guid listingId, CancellationToken ct = default)
        => _market.CancelMarketListingAsync(userId, instanceId, listingId, ct);

    public Task<IReadOnlyList<PendingPayoutDto>> ListPendingPayoutsAsync(Guid userId, CancellationToken ct = default)
        => _payouts.ListPendingPayoutsAsync(userId, ct);

    public Task<EconomyActionResult> ClaimPayoutsAsync(Guid userId, Guid instanceId, CancellationToken ct = default)
        => _payouts.ClaimPayoutsAsync(userId, instanceId, ct);

    public Task<EconomySummaryDto> GetEconomySummaryAsync(CancellationToken ct = default)
        => _audit.GetEconomySummaryAsync(ct);

    public Task<IReadOnlyList<EconomyAuditLogDto>> GetRecentAuditLogsAsync(int limit = 100, CancellationToken ct = default)
        => _audit.GetRecentAuditLogsAsync(limit, ct);
}
