using Microsoft.EntityFrameworkCore;
using Rpg.Api.Data;
using Rpg.Application.Contracts;
using Rpg.Application.Runtime;
using Rpg.Core.Items;

namespace Rpg.Api.Services.Economy;

internal sealed class PayoutSettlementService
{
    private readonly IDbContextFactory<RpgDbContext> _dbFactory;
    private readonly GameInstanceManager _instances;
    private readonly CharacterWriteCoordinator _writeCoordinator;

    public PayoutSettlementService(IDbContextFactory<RpgDbContext> dbFactory, GameInstanceManager instances, CharacterWriteCoordinator writeCoordinator)
    {
        _dbFactory = dbFactory;
        _instances = instances;
        _writeCoordinator = writeCoordinator;
    }

    public async Task<IReadOnlyList<PendingPayoutDto>> ListPendingPayoutsAsync(Guid userId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.PendingCurrencyPayouts
            .AsNoTracking()
            .Where(x => x.UserId == userId && x.ClaimedAtUtc == null)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Select(x => new { x.Id, x.OrbType, x.Amount, x.SourceDescription, x.CreatedAtUtc })
            .ToListAsync(ct);
        return rows.Select(x => new PendingPayoutDto(
            x.Id, x.OrbType, x.Amount, x.SourceDescription, UtcTime.ToOffset(x.CreatedAtUtc))).ToList();
    }

    public async Task<EconomyActionResult> ClaimPayoutsAsync(Guid userId, Guid instanceId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var gate = await _writeCoordinator.AcquireResourceAsync(userId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        List<PendingCurrencyPayoutEntity> pending;
        await using (var readDb = await _dbFactory.CreateDbContextAsync(ct))
        {
            pending = await readDb.PendingCurrencyPayouts
                .AsNoTracking()
                .Where(x => x.UserId == userId && x.ClaimedAtUtc == null)
                .ToListAsync(ct);
        }

        if (pending.Count == 0)
            return new(true, "No pending sales payouts.", 200, null, new StatusToastDto("toast.economy.no_payouts"));

        var ids = pending.Select(x => x.Id).ToList();
        var now = DateTime.UtcNow;

        var credit = await actor.ExecuteAsync(s =>
        {
            foreach (var p in pending)
            {
                if (string.Equals(p.OrbType, FlameCrystalEconomy.IdFlameCrystal, StringComparison.OrdinalIgnoreCase))
                    s.CreditFlameDust(p.Amount * FlameCrystalEconomy.CrystalSubunit);
                else if (CurrencyAliasResolver.TryResolveLegacyOrb(p.OrbType, out var orb))
                    s.CurrencyStash[orb] = s.CurrencyStash.GetValueOrDefault(orb, 0) + p.Amount;
            }
            actor.MarkDirty();
            return (Build: GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), Version: actor.MutationVersion);
        }, ct);

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            int updated = await db.PendingCurrencyPayouts
                .Where(x => ids.Contains(x.Id) && x.UserId == userId && x.ClaimedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ClaimedAtUtc, (DateTime?)now), ct);
            if (updated != ids.Count)
            {
                await tx.RollbackAsync(ct);
                await RevertPayoutCreditAsync(actor, pending);
                return new(false, "Payouts already claimed.", 409, null, new StatusToastDto("err.economy.payouts_already_claimed"));
            }

            foreach (var p in pending)
            {
                db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                    "PayoutClaim", userId, string.Empty,
                    characterId: actor.CharacterId, orbType: p.OrbType,
                    orbDelta: p.Amount, referenceId: p.Id));
            }

            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(credit.Version);
        }
        catch
        {
            await RevertPayoutCreditAsync(actor, pending);
            throw;
        }

        return new(true, $"Claimed {pending.Count} market payout(s).", 200, credit.Build,
            new StatusToastDto("toast.economy.payouts_claimed", [new(pending.Count.ToString())]));
    }

    private static Task RevertPayoutCreditAsync(GameInstanceActor actor, IReadOnlyList<PendingCurrencyPayoutEntity> payouts)
        => actor.ExecuteAsync(s =>
        {
            foreach (var p in payouts)
            {
                if (string.Equals(p.OrbType, FlameCrystalEconomy.IdFlameCrystal, StringComparison.OrdinalIgnoreCase))
                    s.TryDebitFlameDust(p.Amount * FlameCrystalEconomy.CrystalSubunit);
                else if (CurrencyAliasResolver.TryResolveLegacyOrb(p.OrbType, out var orb))
                    s.CurrencyStash[orb] = Math.Max(0, s.CurrencyStash.GetValueOrDefault(orb, 0) - p.Amount);
            }
            actor.MarkDirty();
            return true;
        }, CancellationToken.None);
}
