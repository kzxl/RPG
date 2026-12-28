using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Rpg.Api.Data;
using Rpg.Api.Hubs;
using Rpg.Application.Contracts;
using Rpg.Application.Runtime;
using Rpg.Content;
using Rpg.Core.Items;
using Rpg.Core.Save;

namespace Rpg.Api.Services.Economy;

internal sealed class MarketExchangeService
{
    private readonly IDbContextFactory<RpgDbContext> _dbFactory;
    private readonly GameInstanceManager _instances;
    private readonly CharacterWriteCoordinator _writeCoordinator;
    private readonly ContentRegistry? _catalog;
    private readonly IHubContext<GameHub>? _hubContext;

    public MarketExchangeService(
        IDbContextFactory<RpgDbContext> dbFactory,
        GameInstanceManager instances,
        CharacterWriteCoordinator writeCoordinator,
        ContentRegistry? catalog = null,
        IHubContext<GameHub>? hubContext = null)
    {
        _dbFactory = dbFactory;
        _instances = instances;
        _writeCoordinator = writeCoordinator;
        _catalog = catalog;
        _hubContext = hubContext;
    }

    public async Task<IReadOnlyList<MarketListingDto>> BrowseMarketAsync(
        string? rarity, string? slot, string? query, string? status = "Active", CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        IQueryable<MarketListingEntity> q = db.MarketListings.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("All", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(rarity) && !rarity.Equals("All", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.Rarity == rarity);
        if (!string.IsNullOrWhiteSpace(slot) && !slot.Equals("All", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.Slot == slot);
        if (!string.IsNullOrWhiteSpace(query))
        {
            string pattern = $"%{query.Trim()}%";
            q = q.Where(x => EF.Functions.Like(x.DisplayName, pattern) || EF.Functions.Like(x.SellerCharacterName, pattern));
        }

        var rows = await q
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(100)
            .Select(x => new
            {
                x.Id, x.SellerUserId, x.SellerCharacterName, x.BaseItemId, x.UniqueId,
                x.DisplayName, x.Slot, x.Rarity, x.ItemLevel, x.SavedItemJson, x.PriceOrbType, x.PriceAmount,
                x.Status, x.CreatedAtUtc, x.SoldAtUtc
            })
            .ToListAsync(ct);

        return rows.Select(x =>
        {
            var meta = EconomyPersistenceHelper.HydrateItemPreview(x.SavedItemJson, _catalog);
            return new MarketListingDto(
                x.Id, x.SellerUserId, x.SellerCharacterName, x.BaseItemId, x.UniqueId,
                x.DisplayName, x.Slot, x.Rarity, x.ItemLevel, x.PriceOrbType, x.PriceAmount,
                x.Status, UtcTime.ToOffset(x.CreatedAtUtc), UtcTime.ToOffset(x.SoldAtUtc),
                meta.ItemClass, meta.RequiredLevel, meta.AttachedComponentId, meta.MonsterInfrequentId, meta.AffixLines, meta.NameParts);
        }).ToList();
    }

    public async Task<EconomyActionResult> ListOnMarketAsync(
        Guid userId, Guid instanceId, Guid itemInstanceId, string orbType, int priceAmount, CancellationToken ct = default)
    {
        if (priceAmount <= 0 || priceAmount > 9999)
            return new(false, "Price must be between 1 and 9999 units.", 400, null, new StatusToastDto("err.economy.invalid_price"));
        if (!CurrencyAliasResolver.TryResolveCanonicalId(orbType, out string canonicalId) ||
            !CurrencyAliasResolver.TryResolveLegacyOrb(canonicalId, out _))
            return new(false, $"Invalid currency '{orbType}'.", 400, null, new StatusToastDto("err.economy.invalid_currency", [new(orbType)]));
        string displayName = CurrencyAliasResolver.GetDisplayName(canonicalId);
        string curKey = $"loc.cur.{canonicalId.ToLowerInvariant()}.name";

        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var userGate = await _writeCoordinator.AcquireResourceAsync(userId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        var removed = await actor.ExecuteAsync<(ItemInstance? Item, SavedItemDto? Dto, string Seller, InventoryAndBuildSnapshot? Build, long Version)>(s =>
        {
            var item = s.Inventory.Items.FirstOrDefault(p => p.Item.InstanceId == itemInstanceId)?.Item
                ?? s.Inventory.OverflowItems.FirstOrDefault(o => o.InstanceId == itemInstanceId);
            if (item == null) return (null, null, string.Empty, null, 0L);

            s.Inventory.RemoveItem(itemInstanceId);
            var dto = SaveManager.ToSavedItem(item);
            actor.MarkDirty();
            return (item, dto, s.Player.Name, GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), actor.MutationVersion);
        }, ct);

        if (removed.Item == null || removed.Dto == null)
            return new(false, "Item not found in satchel.", 404, null, new StatusToastDto("toast.item.not_in_satchel"));

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            Guid listingId = Guid.NewGuid();
            db.MarketListings.Add(new MarketListingEntity
            {
                Id = listingId,
                SellerUserId = userId,
                SellerCharacterName = removed.Seller,
                BaseItemId = removed.Item.BaseItem.Id,
                UniqueId = removed.Item.UniqueId,
                DisplayName = removed.Item.DisplayName,
                Slot = removed.Item.BaseItem.Slot.ToString(),
                Rarity = removed.Item.Rarity.ToString(),
                ItemLevel = removed.Item.ItemLevel,
                SavedItemJson = JsonSerializer.Serialize(removed.Dto, EconomyPersistenceHelper.JsonOptions),
                PriceOrbType = canonicalId,
                PriceAmount = priceAmount,
                Status = "Active",
                CreatedAtUtc = DateTime.UtcNow
            });
            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "MarketList", userId, removed.Item.DisplayName,
                characterId: actor.CharacterId, itemInstanceId: itemInstanceId,
                orbType: canonicalId, referenceId: listingId));

            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(removed.Version);
        }
        catch
        {
            await EconomyPersistenceHelper.RestoreActorItemAsync(actor, removed.Item);
            throw;
        }

        var listParts = GameSnapshotMapper.BuildItemNameParts(removed.Item, _catalog);
        return new(true, $"Listed {removed.Item.DisplayName} for {priceAmount} {displayName}.", 201, removed.Build,
            new StatusToastDto("toast.economy.market_listed", [new(removed.Item.DisplayName, null, listParts), new(priceAmount.ToString()), new(displayName, curKey)]));
    }

    public async Task<EconomyActionResult> BuyMarketListingAsync(Guid userId, Guid instanceId, Guid listingId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var gate = await _writeCoordinator.AcquireResourceAsync(listingId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        MarketListingEntity? listing;
        await using (var readDb = await _dbFactory.CreateDbContextAsync(ct))
        {
            listing = await readDb.MarketListings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == listingId, ct);
        }
        if (listing == null) return new(false, "Listing not found.", 404, null, new StatusToastDto("err.economy.listing_not_found"));
        if (listing.Status != "Active") return new(false, "Listing is no longer active.", 409, null, new StatusToastDto("err.economy.listing_inactive"));
        if (listing.SellerUserId == userId) return new(false, "You cannot buy your own listing.", 400, null, new StatusToastDto("err.economy.cannot_buy_own"));
        if (!CurrencyAliasResolver.TryResolveCanonicalId(listing.PriceOrbType, out string canonicalId) ||
            !CurrencyAliasResolver.TryResolveLegacyOrb(canonicalId, out var orb))
            return new(false, "Listing currency is invalid.", 500, null, new StatusToastDto("err.economy.invalid_listing_currency"));

        string currencyDisplay = CurrencyAliasResolver.GetDisplayName(canonicalId);
        string currencyKey = $"loc.cur.{canonicalId.ToLowerInvariant()}.name";
        int netPayout = (int)FlameCrystalEconomy.ComputeMarketNetPayout(listing.PriceAmount, FlameCrystalEconomy.DefaultMarketBurnFeePercent);
        int burnFee = Math.Max(0, listing.PriceAmount - netPayout);

        var dto = JsonSerializer.Deserialize<SavedItemDto>(listing.SavedItemJson, EconomyPersistenceHelper.JsonOptions);
        if (dto == null) return new(false, "Corrupt listing item data.", 500, null, new StatusToastDto("err.economy.corrupt_payload"));

        var now = DateTime.UtcNow;
        var purchase = await actor.ExecuteAsync(s =>
        {
            int balance = s.CurrencyStash.GetValueOrDefault(orb, 0);
            if (balance < listing.PriceAmount)
                return (Ok: false, Msg: $"Need {listing.PriceAmount} {currencyDisplay} (have {balance}).", Structured: (StatusToastDto?)new StatusToastDto("err.economy.insufficient_currency", [new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey), new(balance.ToString())]), Build: (InventoryAndBuildSnapshot?)null, Item: (ItemInstance?)null, Version: 0L);

            var warnings = new List<string>();
            var inst = SaveManager.FromSavedItem(
                dto, s.Catalog.BaseItems, s.Catalog.Affixes, s.Catalog.UniqueItems,
                s.Catalog.Components, s.Catalog.MonsterInfrequents, warnings);
            if (inst == null)
                return (Ok: false, Msg: "Failed to construct purchased item.", Structured: (StatusToastDto?)new StatusToastDto("err.economy.reconstruct_failed"), Build: (InventoryAndBuildSnapshot?)null, Item: (ItemInstance?)null, Version: 0L);

            s.CurrencyStash[orb] = balance - listing.PriceAmount;
            s.Inventory.TryAddItem(inst);
            actor.MarkDirty();
            var boughtParts = GameSnapshotMapper.BuildItemNameParts(inst, s.Catalog);
            string burnNote = burnFee > 0 ? $" (burn fee: {burnFee})" : string.Empty;
            StatusToastDto buyToast = burnFee > 0
                ? new StatusToastDto("toast.economy.market_bought_burn", [new(listing.DisplayName, null, boughtParts), new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey), new(burnFee.ToString())])
                : new StatusToastDto("toast.economy.market_bought", [new(listing.DisplayName, null, boughtParts), new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey)]);
            return (Ok: true, Msg: $"Purchased {listing.DisplayName} for {listing.PriceAmount} {currencyDisplay}{burnNote}.", Structured: (StatusToastDto?)buyToast, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Item: (ItemInstance?)inst, Version: actor.MutationVersion);
        }, ct);

        if (!purchase.Ok) return new(false, purchase.Msg, 400, null, purchase.Structured);

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            int updated = await db.MarketListings
                .Where(x => x.Id == listingId && x.Status == "Active" && x.SellerUserId != userId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, "Sold")
                    .SetProperty(x => x.BuyerUserId, (Guid?)userId)
                    .SetProperty(x => x.SoldAtUtc, (DateTime?)now), ct);
            if (updated != 1)
            {
                await tx.RollbackAsync(ct);
                if (purchase.Item != null)
                    await RefundOrbsAndRemoveItemAsync(actor, orb, listing.PriceAmount, purchase.Item.InstanceId);
                return new(false, "Listing is no longer active.", 409, null, new StatusToastDto("err.economy.listing_inactive"));
            }

            var payoutEntity = new PendingCurrencyPayoutEntity
            {
                Id = Guid.NewGuid(),
                UserId = listing.SellerUserId,
                OrbType = canonicalId,
                Amount = netPayout,
                SourceDescription = burnFee > 0
                    ? $"Sold {listing.DisplayName} (net after {burnFee} burn)"
                    : $"Sold {listing.DisplayName}",
                CreatedAtUtc = now
            };
            db.PendingCurrencyPayouts.Add(payoutEntity);
            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "MarketBuy", userId, listing.DisplayName,
                characterId: actor.CharacterId, itemInstanceId: purchase.Item?.InstanceId,
                counterpartyUserId: listing.SellerUserId, orbType: canonicalId,
                orbDelta: -listing.PriceAmount, referenceId: listingId));
            if (burnFee > 0)
            {
                db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                    "MarketBurn", userId, $"3% Market Burn ({listing.DisplayName})",
                    characterId: actor.CharacterId, counterpartyUserId: listing.SellerUserId,
                    orbType: canonicalId, orbDelta: -burnFee, referenceId: listingId));
            }

            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(purchase.Version);

            if (_hubContext != null)
            {
                var soldParts = purchase.Item != null ? GameSnapshotMapper.BuildItemNameParts(purchase.Item, _catalog) : null;
                var sourceStructured = burnFee > 0
                    ? new StatusToastDto("toast.economy.payout_sold_burn", [new(listing.DisplayName, null, soldParts), new(burnFee.ToString())])
                    : new StatusToastDto("toast.economy.payout_sold", [new(listing.DisplayName, null, soldParts)]);
                var payoutDto = new PendingPayoutDto(
                    payoutEntity.Id, payoutEntity.OrbType, payoutEntity.Amount,
                    payoutEntity.SourceDescription, UtcTime.ToOffset(payoutEntity.CreatedAtUtc), sourceStructured);
                try
                {
                    await _hubContext.Clients.Group(GameHub.UserGroupName(listing.SellerUserId))
                        .SendAsync("PayoutReceived", payoutDto, ct);
                }
                catch (Exception)
                {
                    // Best-effort real-time notice; seller can still claim from DB.
                }
            }
        }
        catch
        {
            if (purchase.Item != null)
                await RefundOrbsAndRemoveItemAsync(actor, orb, listing.PriceAmount, purchase.Item.InstanceId);
            throw;
        }

        return new(true, purchase.Msg, 200, purchase.Build, purchase.Structured);
    }

    public async Task<EconomyActionResult> CancelMarketListingAsync(Guid userId, Guid instanceId, Guid listingId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var gate = await _writeCoordinator.AcquireResourceAsync(listingId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        MarketListingEntity? listing;
        await using (var readDb = await _dbFactory.CreateDbContextAsync(ct))
        {
            listing = await readDb.MarketListings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == listingId, ct);
        }
        if (listing == null) return new(false, "Listing not found.", 404, null, new StatusToastDto("err.economy.listing_not_found"));
        if (listing.SellerUserId != userId) return new(false, "You do not own this listing.", 403, null, new StatusToastDto("err.economy.listing_not_owner"));
        if (listing.Status != "Active") return new(false, "Listing is no longer active.", 409, null, new StatusToastDto("err.economy.listing_inactive"));

        var dto = JsonSerializer.Deserialize<SavedItemDto>(listing.SavedItemJson, EconomyPersistenceHelper.JsonOptions);
        if (dto == null) return new(false, "Corrupt listing payload.", 500, null, new StatusToastDto("err.economy.corrupt_payload"));

        var res = await actor.ExecuteAsync(s =>
        {
            var warnings = new List<string>();
            var inst = SaveManager.FromSavedItem(
                dto, s.Catalog.BaseItems, s.Catalog.Affixes, s.Catalog.UniqueItems,
                s.Catalog.Components, s.Catalog.MonsterInfrequents, warnings);
            if (inst == null) return (Item: (ItemInstance?)null, Build: (InventoryAndBuildSnapshot?)null, Version: 0L);
            s.Inventory.TryAddItem(inst);
            actor.MarkDirty();
            return (Item: (ItemInstance?)inst, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        if (res.Item == null)
            return new(false, "Failed to reconstruct listed item.", 500, null, new StatusToastDto("err.economy.reconstruct_failed"));

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            int updated = await db.MarketListings
                .Where(x => x.Id == listingId && x.SellerUserId == userId && x.Status == "Active")
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled"), ct);
            if (updated != 1)
            {
                await tx.RollbackAsync(ct);
                await EconomyPersistenceHelper.RemoveActorItemAsync(actor, res.Item.InstanceId);
                return new(false, "Listing is no longer active.", 409, null, new StatusToastDto("err.economy.listing_inactive"));
            }

            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "MarketCancel", userId, listing.DisplayName,
                characterId: actor.CharacterId, itemInstanceId: res.Item.InstanceId, referenceId: listingId));

            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(res.Version);
        }
        catch
        {
            await EconomyPersistenceHelper.RemoveActorItemAsync(actor, res.Item.InstanceId);
            throw;
        }

        var cancelParts = GameSnapshotMapper.BuildItemNameParts(res.Item, _catalog);
        return new(true, $"Cancelled listing for {listing.DisplayName}.", 200, res.Build,
            new StatusToastDto("toast.economy.market_cancelled", [new(listing.DisplayName, null, cancelParts)]));
    }

    private static Task RefundOrbsAndRemoveItemAsync(GameInstanceActor actor, CurrencyOrbType orb, int amount, Guid itemInstanceId)
        => actor.ExecuteAsync(s =>
        {
            s.CurrencyStash[orb] = s.CurrencyStash.GetValueOrDefault(orb, 0) + amount;
            if (!s.Inventory.RemoveItem(itemInstanceId))
            {
                foreach (var kv in s.Equipment.EquippedItems.Where(e => e.Value.InstanceId == itemInstanceId).ToList())
                    s.Equipment.Unequip(kv.Key, s.Player);
            }
            actor.MarkDirty();
            return true;
        }, CancellationToken.None);
}
