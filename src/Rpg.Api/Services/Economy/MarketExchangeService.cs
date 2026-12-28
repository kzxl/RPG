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
                x.Status, x.CreatedAtUtc, x.SoldAtUtc, x.StackMaterialId, x.StackQuantity
            })
            .ToListAsync(ct);

        return rows.Select(x =>
        {
            var meta = x.StackQuantity > 0
                ? (ItemClass: "Material", RequiredLevel: 1, AttachedComponentId: (string?)null, MonsterInfrequentId: (string?)null, AffixLines: (IReadOnlyList<TooltipLineDto>?)null, NameParts: (ItemNamePartsDto?)null)
                : EconomyPersistenceHelper.HydrateItemPreview(x.SavedItemJson, _catalog);
            return new MarketListingDto(
                x.Id, x.SellerUserId, x.SellerCharacterName, x.BaseItemId, x.UniqueId,
                x.DisplayName, x.Slot, x.Rarity, x.ItemLevel, x.PriceOrbType, x.PriceAmount,
                x.Status, UtcTime.ToOffset(x.CreatedAtUtc), UtcTime.ToOffset(x.SoldAtUtc),
                meta.ItemClass, meta.RequiredLevel, meta.AttachedComponentId, meta.MonsterInfrequentId, meta.AffixLines, meta.NameParts,
                x.StackMaterialId, x.StackQuantity);
        }).ToList();
    }

    private static bool IsSupportedMarketCurrency(string currencyInput, out string canonicalId, out bool isFlameCrystal, out CurrencyOrbType orb)
    {
        orb = default;
        isFlameCrystal = false;
        if (!CurrencyAliasResolver.TryResolveCanonicalId(currencyInput, out canonicalId))
            return false;
        if (string.Equals(canonicalId, FlameCrystalEconomy.IdFlameCrystal, StringComparison.OrdinalIgnoreCase))
        {
            isFlameCrystal = true;
            return true;
        }
        return CurrencyAliasResolver.TryResolveLegacyOrb(canonicalId, out orb);
    }

    public async Task<EconomyActionResult> ListOnMarketAsync(
        Guid userId, Guid instanceId, Guid itemInstanceId, string orbType, int priceAmount, CancellationToken ct = default)
    {
        if (priceAmount <= 0 || priceAmount > 9999)
            return new(false, "Price must be between 1 and 9999 units.", 400, null, new StatusToastDto("err.economy.invalid_price"));
        if (!IsSupportedMarketCurrency(orbType, out string canonicalId, out _, out _))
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

    public async Task<EconomyActionResult> ListStackableOnMarketAsync(
        Guid userId, Guid instanceId, string materialId, int quantity, string currencyId, int priceAmount, CancellationToken ct = default)
    {
        if (!WorldMaterialIds.IsTradeableMaterial(materialId))
            return new(false, $"Unknown or non-tradeable material '{materialId}'.", 400, null, new StatusToastDto("err.economy.invalid_material", [new(materialId)]));
        if (quantity <= 0 || quantity > 500)
            return new(false, "Quantity must be between 1 and 500.", 400, null, new StatusToastDto("err.economy.invalid_quantity"));
        if (priceAmount <= 0 || priceAmount > 9999)
            return new(false, "Price must be between 1 and 9999 units.", 400, null, new StatusToastDto("err.economy.invalid_price"));
        if (!IsSupportedMarketCurrency(currencyId, out string canonicalId, out _, out _))
            return new(false, $"Invalid currency '{currencyId}'.", 400, null, new StatusToastDto("err.economy.invalid_currency", [new(currencyId)]));

        string matDisplay = WorldMaterialIds.GetDisplayName(materialId);
        string matKey = $"loc.mat.{materialId.ToLowerInvariant()}.name";
        string label = $"{quantity}x {matDisplay}";
        string currencyDisplay = CurrencyAliasResolver.GetDisplayName(canonicalId);
        string curKey = $"loc.cur.{canonicalId.ToLowerInvariant()}.name";

        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var userGate = await _writeCoordinator.AcquireResourceAsync(userId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        var removed = await actor.ExecuteAsync(s =>
        {
            if (!s.TryDebitComponent(materialId, quantity))
                return (Ok: false, Seller: string.Empty, Build: (InventoryAndBuildSnapshot?)null, Version: 0L);
            return (Ok: true, Seller: s.Player.Name, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        if (!removed.Ok)
            return new(false, $"Insufficient {matDisplay} in stash (need {quantity}).", 400, null,
                new StatusToastDto("err.economy.insufficient_material", [new(matDisplay, matKey), new(quantity.ToString())]));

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
                BaseItemId = materialId,
                DisplayName = label,
                Slot = "Material",
                Rarity = "Material",
                ItemLevel = 1,
                SavedItemJson = "{}",
                PriceOrbType = canonicalId,
                PriceAmount = priceAmount,
                Status = "Active",
                StackMaterialId = materialId,
                StackQuantity = quantity,
                CreatedAtUtc = DateTime.UtcNow
            });
            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "MarketListStack", userId, label,
                characterId: actor.CharacterId, orbType: canonicalId, referenceId: listingId));
            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(removed.Version);
        }
        catch
        {
            await actor.ExecuteAsync(s => { s.CreditComponent(materialId, quantity); return true; }, CancellationToken.None);
            throw;
        }

        return new(true, $"Listed {label} for {priceAmount} {currencyDisplay}.", 201, removed.Build,
            new StatusToastDto("toast.economy.market_listed_stack", [new(quantity.ToString()), new(matDisplay, matKey), new(priceAmount.ToString()), new(currencyDisplay, curKey)]));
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
        if (!IsSupportedMarketCurrency(listing.PriceOrbType, out string canonicalId, out bool isFlameCrystal, out var orb))
            return new(false, "Listing currency is invalid.", 500, null, new StatusToastDto("err.economy.invalid_listing_currency"));

        string currencyDisplay = CurrencyAliasResolver.GetDisplayName(canonicalId);
        string currencyKey = $"loc.cur.{canonicalId.ToLowerInvariant()}.name";
        int netPayout = (int)FlameCrystalEconomy.ComputeMarketNetPayout(listing.PriceAmount, FlameCrystalEconomy.DefaultMarketBurnFeePercent);
        int burnFee = Math.Max(0, listing.PriceAmount - netPayout);
        bool isStackable = !string.IsNullOrWhiteSpace(listing.StackMaterialId) && listing.StackQuantity > 0;
        long dustCost = listing.PriceAmount * FlameCrystalEconomy.CrystalSubunit;

        SavedItemDto? dto = isStackable
            ? null
            : JsonSerializer.Deserialize<SavedItemDto>(listing.SavedItemJson, EconomyPersistenceHelper.JsonOptions);
        if (!isStackable && dto == null) return new(false, "Corrupt listing item data.", 500, null, new StatusToastDto("err.economy.corrupt_payload"));

        var now = DateTime.UtcNow;
        var purchase = await actor.ExecuteAsync(s =>
        {
            if (isFlameCrystal)
            {
                if (s.FlameDustBalance < dustCost)
                    return (Ok: false, Msg: $"Need {listing.PriceAmount} {currencyDisplay} ({dustCost} Dust; have {s.FlameDustBalance}).", Structured: (StatusToastDto?)new StatusToastDto("err.economy.insufficient_flame_crystal", [new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey), new(dustCost.ToString()), new(s.FlameDustBalance.ToString())]), Build: (InventoryAndBuildSnapshot?)null, Item: (ItemInstance?)null, Version: 0L);
            }
            else
            {
                int balance = s.CurrencyStash.GetValueOrDefault(orb, 0);
                if (balance < listing.PriceAmount)
                    return (Ok: false, Msg: $"Need {listing.PriceAmount} {currencyDisplay} (have {balance}).", Structured: (StatusToastDto?)new StatusToastDto("err.economy.insufficient_currency", [new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey), new(balance.ToString())]), Build: (InventoryAndBuildSnapshot?)null, Item: (ItemInstance?)null, Version: 0L);
            }

            ItemInstance? inst = null;
            if (isStackable)
            {
                s.CreditComponent(listing.StackMaterialId!, listing.StackQuantity);
            }
            else
            {
                var warnings = new List<string>();
                inst = SaveManager.FromSavedItem(
                    dto!, s.Catalog.BaseItems, s.Catalog.Affixes, s.Catalog.UniqueItems,
                    s.Catalog.Components, s.Catalog.MonsterInfrequents, warnings);
                if (inst == null)
                    return (Ok: false, Msg: "Failed to construct purchased item.", Structured: (StatusToastDto?)new StatusToastDto("err.economy.reconstruct_failed"), Build: (InventoryAndBuildSnapshot?)null, Item: (ItemInstance?)null, Version: 0L);
                s.Inventory.TryAddItem(inst);
            }

            if (isFlameCrystal) s.TryDebitFlameDust(dustCost);
            else s.CurrencyStash[orb] = s.CurrencyStash.GetValueOrDefault(orb, 0) - listing.PriceAmount;

            actor.MarkDirty();
            string burnNote = burnFee > 0 ? $" (burn fee: {burnFee})" : string.Empty;
            StatusToastDto buyToast;
            if (isStackable)
            {
                string matDisplay = WorldMaterialIds.GetDisplayName(listing.StackMaterialId!);
                string matKey = $"loc.mat.{listing.StackMaterialId!.ToLowerInvariant()}.name";
                buyToast = burnFee > 0
                    ? new StatusToastDto("toast.economy.market_bought_stack_burn", [new(listing.StackQuantity.ToString()), new(matDisplay, matKey), new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey), new(burnFee.ToString())])
                    : new StatusToastDto("toast.economy.market_bought_stack", [new(listing.StackQuantity.ToString()), new(matDisplay, matKey), new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey)]);
            }
            else
            {
                var boughtParts = GameSnapshotMapper.BuildItemNameParts(inst!, s.Catalog);
                buyToast = burnFee > 0
                    ? new StatusToastDto("toast.economy.market_bought_burn", [new(listing.DisplayName, null, boughtParts), new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey), new(burnFee.ToString())])
                    : new StatusToastDto("toast.economy.market_bought", [new(listing.DisplayName, null, boughtParts), new(listing.PriceAmount.ToString()), new(currencyDisplay, currencyKey)]);
            }
            return (Ok: true, Msg: $"Purchased {listing.DisplayName} for {listing.PriceAmount} {currencyDisplay}{burnNote}.", Structured: (StatusToastDto?)buyToast, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Item: inst, Version: actor.MutationVersion);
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
                await RefundPurchaseAsync(actor, isFlameCrystal, dustCost, orb, listing.PriceAmount, isStackable, listing.StackMaterialId, listing.StackQuantity, purchase.Item?.InstanceId);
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
            await RefundPurchaseAsync(actor, isFlameCrystal, dustCost, orb, listing.PriceAmount, isStackable, listing.StackMaterialId, listing.StackQuantity, purchase.Item?.InstanceId);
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

        bool isStackable = !string.IsNullOrWhiteSpace(listing.StackMaterialId) && listing.StackQuantity > 0;
        SavedItemDto? dto = isStackable
            ? null
            : JsonSerializer.Deserialize<SavedItemDto>(listing.SavedItemJson, EconomyPersistenceHelper.JsonOptions);
        if (!isStackable && dto == null) return new(false, "Corrupt listing payload.", 500, null, new StatusToastDto("err.economy.corrupt_payload"));

        var res = await actor.ExecuteAsync(s =>
        {
            ItemInstance? inst = null;
            if (isStackable)
            {
                s.CreditComponent(listing.StackMaterialId!, listing.StackQuantity);
            }
            else
            {
                var warnings = new List<string>();
                inst = SaveManager.FromSavedItem(
                    dto!, s.Catalog.BaseItems, s.Catalog.Affixes, s.Catalog.UniqueItems,
                    s.Catalog.Components, s.Catalog.MonsterInfrequents, warnings);
                if (inst == null) return (Ok: false, Item: (ItemInstance?)null, Build: (InventoryAndBuildSnapshot?)null, Version: 0L);
                s.Inventory.TryAddItem(inst);
            }
            actor.MarkDirty();
            return (Ok: true, Item: inst, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        if (!res.Ok)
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
                if (isStackable) await actor.ExecuteAsync(s => { s.TryDebitComponent(listing.StackMaterialId!, listing.StackQuantity); return true; }, CancellationToken.None);
                else if (res.Item != null) await EconomyPersistenceHelper.RemoveActorItemAsync(actor, res.Item.InstanceId);
                return new(false, "Listing is no longer active.", 409, null, new StatusToastDto("err.economy.listing_inactive"));
            }

            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "MarketCancel", userId, listing.DisplayName,
                characterId: actor.CharacterId, itemInstanceId: res.Item?.InstanceId, referenceId: listingId));

            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(res.Version);
        }
        catch
        {
            if (isStackable) await actor.ExecuteAsync(s => { s.TryDebitComponent(listing.StackMaterialId!, listing.StackQuantity); return true; }, CancellationToken.None);
            else if (res.Item != null) await EconomyPersistenceHelper.RemoveActorItemAsync(actor, res.Item.InstanceId);
            throw;
        }

        StatusToastDto cancelToast;
        if (isStackable)
        {
            string matDisplay = WorldMaterialIds.GetDisplayName(listing.StackMaterialId!);
            string matKey = $"loc.mat.{listing.StackMaterialId!.ToLowerInvariant()}.name";
            cancelToast = new StatusToastDto("toast.economy.market_cancelled_stack", [new(listing.StackQuantity.ToString()), new(matDisplay, matKey)]);
        }
        else
        {
            var cancelParts = GameSnapshotMapper.BuildItemNameParts(res.Item!, _catalog);
            cancelToast = new StatusToastDto("toast.economy.market_cancelled", [new(listing.DisplayName, null, cancelParts)]);
        }
        return new(true, $"Cancelled listing for {listing.DisplayName}.", 200, res.Build, cancelToast);
    }

    private static Task RefundPurchaseAsync(
        GameInstanceActor actor, bool isFlameCrystal, long dustCost, CurrencyOrbType orb, int orbAmount,
        bool isStackable, string? stackMatId, int stackQty, Guid? itemInstanceId)
        => actor.ExecuteAsync(s =>
        {
            if (isFlameCrystal) s.CreditFlameDust(dustCost);
            else s.CurrencyStash[orb] = s.CurrencyStash.GetValueOrDefault(orb, 0) + orbAmount;

            if (isStackable && !string.IsNullOrWhiteSpace(stackMatId) && stackQty > 0)
            {
                s.TryDebitComponent(stackMatId, stackQty);
            }
            else if (itemInstanceId.HasValue && !s.Inventory.RemoveItem(itemInstanceId.Value))
            {
                foreach (var kv in s.Equipment.EquippedItems.Where(e => e.Value.InstanceId == itemInstanceId.Value).ToList())
                    s.Equipment.Unequip(kv.Key, s.Player);
            }
            actor.MarkDirty();
            return true;
        }, CancellationToken.None);
}
