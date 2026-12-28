using Microsoft.EntityFrameworkCore;
using Rpg.Api.Data;
using Rpg.Application.Contracts;
using Rpg.Core.Items;

namespace Rpg.Api.Services.Economy;

public sealed record CommissionOrderDto(
    Guid Id,
    Guid PosterUserId,
    string PosterCharacterName,
    string TownAreaId,
    string MaterialId,
    string MaterialDisplayName,
    int Quantity,
    long EscrowDustAmount,
    string Status,
    string? FulfillerCharacterName,
    bool DeliveryClaimed,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? CompletedAtUtc);

public sealed record TownTradeBoardDto(
    string TownAreaId,
    long CycleBucket,
    IReadOnlyList<TownTradeQuote> Quotes);

public sealed class CommissionAndTradeService
{
    private readonly IDbContextFactory<RpgDbContext> _dbFactory;
    private readonly GameInstanceManager _instances;
    private readonly CharacterWriteCoordinator _writeCoordinator;

    public CommissionAndTradeService(
        IDbContextFactory<RpgDbContext> dbFactory,
        GameInstanceManager instances,
        CharacterWriteCoordinator? writeCoordinator = null)
    {
        _dbFactory = dbFactory;
        _instances = instances;
        _writeCoordinator = writeCoordinator ?? new CharacterWriteCoordinator();
    }

    public TownTradeBoardDto GetTownTradeBoard(string townAreaId)
    {
        long bucket = TownTradeEngine.CurrentCycleBucket(DateTimeOffset.UtcNow);
        var quotes = TownTradeEngine.GetQuotesForTown(townAreaId, bucket);
        return new TownTradeBoardDto(townAreaId.ToUpperInvariant(), bucket, quotes);
    }

    public async Task<EconomyActionResult> ExecuteTownTradeAsync(
        Guid userId, Guid instanceId, string townAreaId, string materialId, int quantity, bool isBuy, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        long bucket = TownTradeEngine.CurrentCycleBucket(DateTimeOffset.UtcNow);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        var res = await actor.ExecuteAsync(s =>
        {
            var (ok, msg, dustDelta, structured) = s.TryTownTradeDetailed(townAreaId, materialId, quantity, isBuy, bucket);
            if (!ok) return (Ok: false, Msg: msg, Structured: (StatusToastDto?)structured, DustDelta: 0L, Build: (InventoryAndBuildSnapshot?)null, Version: 0L);
            return (Ok: true, Msg: msg, Structured: (StatusToastDto?)structured, DustDelta: dustDelta, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        if (!res.Ok) return new(false, res.Msg, 400, null, res.Structured);

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
            isBuy ? "TownBuy" : "TownSell", userId, $"{quantity}x {materialId} @ {townAreaId.ToUpperInvariant()}",
            characterId: actor.CharacterId, orbType: FlameCrystalEconomy.IdFlameDust, orbDelta: (int)Math.Clamp(res.DustDelta, int.MinValue, int.MaxValue)));
        int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (nextVer > 0) actor.PersistedRowVersion = nextVer;
        actor.MarkSaved(res.Version);

        return new(true, res.Msg, 200, res.Build, res.Structured);
    }

    public async Task<EconomyActionResult> CraftWorldRecipeAsync(
        Guid userId, Guid instanceId, string recipeId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);
        var res = await actor.ExecuteAsync(s =>
        {
            var (ok, msg, structured) = s.TryCraftWorldRecipeDetailed(recipeId);
            if (!ok) return (Ok: false, Msg: msg, Structured: (StatusToastDto?)structured, Build: (InventoryAndBuildSnapshot?)null, Version: 0L);
            return (Ok: true, Msg: msg, Structured: (StatusToastDto?)structured, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        if (!res.Ok) return new(false, res.Msg, 400, null, res.Structured);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
        await db.SaveChangesAsync(ct);
        if (nextVer > 0) actor.PersistedRowVersion = nextVer;
        actor.MarkSaved(res.Version);
        return new(true, res.Msg, 200, res.Build, res.Structured);
    }

    public async Task<EconomyActionResult> UseElixirAsync(
        Guid userId, Guid instanceId, string elixirId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);
        var res = await actor.ExecuteAsync(s =>
        {
            var (ok, msg, structured) = s.TryUseElixirDetailed(elixirId);
            if (!ok) return (Ok: false, Msg: msg, Structured: (StatusToastDto?)structured, Build: (InventoryAndBuildSnapshot?)null, Version: 0L);
            return (Ok: true, Msg: msg, Structured: (StatusToastDto?)structured, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        if (!res.Ok) return new(false, res.Msg, 400, null, res.Structured);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
        await db.SaveChangesAsync(ct);
        if (nextVer > 0) actor.PersistedRowVersion = nextVer;
        actor.MarkSaved(res.Version);
        return new(true, res.Msg, 200, res.Build, res.Structured);
    }

    public async Task<IReadOnlyList<CommissionOrderDto>> ListCommissionsAsync(
        string? townAreaId = null, string? status = "Open", CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        IQueryable<CommissionOrderEntity> q = db.CommissionOrders.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("All", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(townAreaId) && !townAreaId.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            string norm = townAreaId.Trim().ToUpperInvariant();
            q = q.Where(x => x.TownAreaId == norm);
        }

        var rows = await q.OrderByDescending(x => x.CreatedAtUtc).Take(100).ToListAsync(ct);
        return rows.Select(x => new CommissionOrderDto(
            x.Id, x.PosterUserId, x.PosterCharacterName, x.TownAreaId, x.MaterialId,
            WorldMaterialIds.GetDisplayName(x.MaterialId), x.Quantity, x.EscrowDustAmount,
            x.Status, x.FulfillerCharacterName, x.DeliveryClaimed,
            UtcTime.ToOffset(x.CreatedAtUtc), UtcTime.ToOffset(x.CompletedAtUtc))).ToList();
    }

    public async Task<EconomyActionResult> PostCommissionAsync(
        Guid userId, Guid instanceId, string townAreaId, string materialId, int quantity, long rewardDust, CancellationToken ct = default)
    {
        string normTown = (townAreaId ?? "AR04").Trim().ToUpperInvariant();
        if (!TownTradeEngine.IsTradeTown(normTown))
            return new(false, $"Invalid trade town '{townAreaId}'. Use AR04, AR15, or AR16.", 400, null,
                new StatusToastDto("err.commission.invalid_town", [new(townAreaId ?? string.Empty)]));
        if (!WorldMaterialIds.IsTradeableMaterial(materialId))
            return new(false, $"Unknown material '{materialId}'.", 400, null,
                new StatusToastDto("err.economy.invalid_material", [new(materialId)]));
        if (quantity <= 0 || quantity > 500)
            return new(false, "Quantity must be between 1 and 500.", 400, null,
                new StatusToastDto("err.economy.invalid_quantity"));
        if (rewardDust < 10 || rewardDust > 100_000)
            return new(false, "Escrow reward must be between 10 and 100,000 Flame Dust.", 400, null,
                new StatusToastDto("err.commission.invalid_reward"));

        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        var debit = await actor.ExecuteAsync(s =>
        {
            if (!s.TryDebitFlameDust(rewardDust))
                return (Ok: false, Poster: string.Empty, Have: s.FlameDustBalance, Build: (InventoryAndBuildSnapshot?)null, Version: 0L);
            return (Ok: true, Poster: s.Player.Name, Have: s.FlameDustBalance, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        if (!debit.Ok)
            return new(false, $"Need {rewardDust} Flame Dust for escrow (have {debit.Have}).", 400, null,
                new StatusToastDto("err.commission.insufficient_escrow", [new(rewardDust.ToString()), new(debit.Have.ToString())]));

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            Guid orderId = Guid.NewGuid();
            db.CommissionOrders.Add(new CommissionOrderEntity
            {
                Id = orderId,
                PosterUserId = userId,
                PosterCharacterName = debit.Poster,
                TownAreaId = normTown,
                MaterialId = materialId,
                Quantity = quantity,
                EscrowDustAmount = rewardDust,
                Status = "Open",
                DeliveryClaimed = false,
                CreatedAtUtc = DateTime.UtcNow
            });
            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "CommissionPost", userId, $"{quantity}x {materialId} @ {normTown}",
                characterId: actor.CharacterId, orbType: FlameCrystalEconomy.IdFlameDust,
                orbDelta: -(int)Math.Clamp(rewardDust, int.MinValue, int.MaxValue), referenceId: orderId));
            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(debit.Version);
        }
        catch
        {
            await actor.ExecuteAsync(s => { s.CreditFlameDust(rewardDust); return true; }, CancellationToken.None);
            throw;
        }

        string matDisplay = WorldMaterialIds.GetDisplayName(materialId);
        string matKey = $"loc.mat.{materialId.ToLowerInvariant()}.name";
        return new(true, $"Posted commission: {quantity}x {matDisplay} for {rewardDust} Flame Dust escrow.", 201, debit.Build,
            new StatusToastDto("toast.commission.posted", [new(quantity.ToString()), new(matDisplay, matKey), new(rewardDust.ToString())]));
    }

    public async Task<EconomyActionResult> FulfillCommissionAsync(
        Guid userId, Guid instanceId, Guid commissionId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var gate = await _writeCoordinator.AcquireResourceAsync(commissionId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        CommissionOrderEntity? order;
        await using (var readDb = await _dbFactory.CreateDbContextAsync(ct))
        {
            order = await readDb.CommissionOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == commissionId, ct);
        }
        if (order == null) return new(false, "Commission not found.", 404, null, new StatusToastDto("err.commission.not_found"));
        if (order.Status != "Open") return new(false, "Commission is no longer open.", 409, null, new StatusToastDto("err.commission.not_open"));
        if (order.PosterUserId == userId) return new(false, "You cannot fulfill your own commission.", 400, null, new StatusToastDto("err.commission.cannot_fulfill_own"));

        long netDust = FlameCrystalEconomy.ComputeMarketNetPayout(order.EscrowDustAmount, FlameCrystalEconomy.DefaultMarketBurnFeePercent);
        long burnFee = Math.Max(0, order.EscrowDustAmount - netDust);

        var swap = await actor.ExecuteAsync(s =>
        {
            if (!s.TryDebitComponent(order.MaterialId, order.Quantity))
                return (Ok: false, Name: string.Empty, Build: (InventoryAndBuildSnapshot?)null, Version: 0L);
            s.CreditFlameDust(netDust);
            return (Ok: true, Name: s.Player.Name, Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        string orderMatDisplay = WorldMaterialIds.GetDisplayName(order.MaterialId);
        string orderMatKey = $"loc.mat.{order.MaterialId.ToLowerInvariant()}.name";
        if (!swap.Ok)
            return new(false, $"Need {order.Quantity}x {orderMatDisplay} to fulfill.", 400, null,
                new StatusToastDto("err.commission.insufficient_material", [new(order.Quantity.ToString()), new(orderMatDisplay, orderMatKey)]));

        var now = DateTime.UtcNow;
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            int updated = await db.CommissionOrders
                .Where(x => x.Id == commissionId && x.Status == "Open" && x.PosterUserId != userId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, "Fulfilled")
                    .SetProperty(x => x.FulfillerUserId, (Guid?)userId)
                    .SetProperty(x => x.FulfillerCharacterName, swap.Name)
                    .SetProperty(x => x.CompletedAtUtc, (DateTime?)now), ct);
            if (updated != 1)
            {
                await tx.RollbackAsync(ct);
                await actor.ExecuteAsync(s =>
                {
                    s.TryDebitFlameDust(netDust);
                    s.CreditComponent(order.MaterialId, order.Quantity);
                    return true;
                }, CancellationToken.None);
                return new(false, "Commission is no longer open.", 409, null, new StatusToastDto("err.commission.not_open"));
            }

            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "CommissionFulfill", userId, $"{order.Quantity}x {order.MaterialId} (burn: {burnFee})",
                characterId: actor.CharacterId, counterpartyUserId: order.PosterUserId,
                orbType: FlameCrystalEconomy.IdFlameDust,
                orbDelta: (int)Math.Clamp(netDust, int.MinValue, int.MaxValue), referenceId: commissionId));
            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(swap.Version);
        }
        catch
        {
            await actor.ExecuteAsync(s =>
            {
                s.TryDebitFlameDust(netDust);
                s.CreditComponent(order.MaterialId, order.Quantity);
                return true;
            }, CancellationToken.None);
            throw;
        }

        return new(true, $"Fulfilled commission! Received {netDust} Flame Dust (burn fee: {burnFee}).", 200, swap.Build,
            new StatusToastDto("toast.commission.fulfilled", [new(netDust.ToString()), new(burnFee.ToString())]));
    }

    public async Task<EconomyActionResult> CancelCommissionAsync(
        Guid userId, Guid instanceId, Guid commissionId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var gate = await _writeCoordinator.AcquireResourceAsync(commissionId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        CommissionOrderEntity? order;
        await using (var readDb = await _dbFactory.CreateDbContextAsync(ct))
        {
            order = await readDb.CommissionOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == commissionId, ct);
        }
        if (order == null) return new(false, "Commission not found.", 404, null, new StatusToastDto("err.commission.not_found"));
        if (order.PosterUserId != userId) return new(false, "You do not own this commission.", 403, null, new StatusToastDto("err.commission.not_owner"));
        if (order.Status != "Open") return new(false, "Only open commissions can be cancelled.", 409, null, new StatusToastDto("err.commission.only_open_cancel"));

        var refund = await actor.ExecuteAsync(s =>
        {
            s.CreditFlameDust(order.EscrowDustAmount);
            return (Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            int updated = await db.CommissionOrders
                .Where(x => x.Id == commissionId && x.PosterUserId == userId && x.Status == "Open")
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Status, "Cancelled")
                    .SetProperty(x => x.CompletedAtUtc, (DateTime?)DateTime.UtcNow), ct);
            if (updated != 1)
            {
                await tx.RollbackAsync(ct);
                await actor.ExecuteAsync(s => { s.TryDebitFlameDust(order.EscrowDustAmount); return true; }, CancellationToken.None);
                return new(false, "Commission is no longer open.", 409, null, new StatusToastDto("err.commission.not_open"));
            }

            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "CommissionCancel", userId, $"{order.Quantity}x {order.MaterialId}",
                characterId: actor.CharacterId, orbType: FlameCrystalEconomy.IdFlameDust,
                orbDelta: (int)Math.Clamp(order.EscrowDustAmount, int.MinValue, int.MaxValue), referenceId: commissionId));
            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(refund.Version);
        }
        catch
        {
            await actor.ExecuteAsync(s => { s.TryDebitFlameDust(order.EscrowDustAmount); return true; }, CancellationToken.None);
            throw;
        }

        return new(true, $"Cancelled commission and refunded {order.EscrowDustAmount} Flame Dust.", 200, refund.Build,
            new StatusToastDto("toast.commission.cancelled", [new(order.EscrowDustAmount.ToString())]));
    }

    public async Task<EconomyActionResult> ClaimCommissionDeliveriesAsync(
        Guid userId, Guid instanceId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var userGate = await _writeCoordinator.AcquireResourceAsync(userId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        List<CommissionOrderEntity> pending;
        await using (var readDb = await _dbFactory.CreateDbContextAsync(ct))
        {
            pending = await readDb.CommissionOrders
                .AsNoTracking()
                .Where(x => x.PosterUserId == userId && x.Status == "Fulfilled" && !x.DeliveryClaimed)
                .ToListAsync(ct);
        }
        if (pending.Count == 0) return new(true, "No fulfilled commission deliveries waiting.", 200, null,
            new StatusToastDto("toast.commission.no_deliveries"));

        var ids = pending.Select(x => x.Id).ToList();
        var claim = await actor.ExecuteAsync(s =>
        {
            foreach (var p in pending) s.CreditComponent(p.MaterialId, p.Quantity);
            return (Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            int updated = await db.CommissionOrders
                .Where(x => ids.Contains(x.Id) && x.PosterUserId == userId && !x.DeliveryClaimed)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.DeliveryClaimed, true), ct);
            if (updated != ids.Count)
            {
                await tx.RollbackAsync(ct);
                await actor.ExecuteAsync(s =>
                {
                    foreach (var p in pending) s.TryDebitComponent(p.MaterialId, p.Quantity);
                    return true;
                }, CancellationToken.None);
                return new(false, "Deliveries already claimed.", 409, null, new StatusToastDto("err.commission.already_claimed"));
            }
            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(claim.Version);
        }
        catch
        {
            await actor.ExecuteAsync(s =>
            {
                foreach (var p in pending) s.TryDebitComponent(p.MaterialId, p.Quantity);
                return true;
            }, CancellationToken.None);
            throw;
        }

        return new(true, $"Claimed {pending.Count} commission delivery(s).", 200, claim.Build,
            new StatusToastDto("toast.commission.claimed_deliveries", [new(pending.Count.ToString())]));
    }
}
