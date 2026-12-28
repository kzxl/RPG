using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rpg.Api.Data;
using Rpg.Application.Contracts;
using Rpg.Content;
using Rpg.Core.Items;
using Rpg.Core.Save;

namespace Rpg.Api.Services.Economy;

internal sealed class AccountStashService
{
    private readonly IDbContextFactory<RpgDbContext> _dbFactory;
    private readonly GameInstanceManager _instances;
    private readonly CharacterWriteCoordinator _writeCoordinator;
    private readonly ContentRegistry? _catalog;

    public AccountStashService(IDbContextFactory<RpgDbContext> dbFactory, GameInstanceManager instances, CharacterWriteCoordinator writeCoordinator, ContentRegistry? catalog = null)
    {
        _dbFactory = dbFactory;
        _instances = instances;
        _writeCoordinator = writeCoordinator;
        _catalog = catalog;
    }

    public async Task<IReadOnlyList<StashItemDto>> ListStashAsync(Guid userId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.AccountStashItems
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.StoredAtUtc)
            .Select(x => new { x.Id, x.BaseItemId, x.UniqueId, x.DisplayName, x.Slot, x.Rarity, x.ItemLevel, x.SavedItemJson, x.StoredAtUtc })
            .ToListAsync(ct);
        return rows.Select(x =>
        {
            var meta = EconomyPersistenceHelper.HydrateItemPreview(x.SavedItemJson, _catalog);
            return new StashItemDto(
                x.Id, x.BaseItemId, x.UniqueId, x.DisplayName, x.Slot, x.Rarity, x.ItemLevel, UtcTime.ToOffset(x.StoredAtUtc),
                meta.ItemClass, meta.RequiredLevel, meta.AttachedComponentId, meta.MonsterInfrequentId, meta.AffixLines, meta.NameParts);
        }).ToList();
    }

    public async Task<EconomyActionResult> DepositToStashAsync(Guid userId, Guid instanceId, Guid itemInstanceId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var userGate = await _writeCoordinator.AcquireResourceAsync(userId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        var removed = await actor.ExecuteAsync<(ItemInstance? Item, SavedItemDto? Dto, InventoryAndBuildSnapshot? Build, long Version)>(s =>
        {
            var item = s.Inventory.Items.FirstOrDefault(p => p.Item.InstanceId == itemInstanceId)?.Item
                ?? s.Inventory.OverflowItems.FirstOrDefault(o => o.InstanceId == itemInstanceId);
            if (item == null) return (null, null, null, 0L);

            s.Inventory.RemoveItem(itemInstanceId);
            var dto = SaveManager.ToSavedItem(item);
            actor.MarkDirty();
            return (item, dto, GameSnapshotMapper.BuildInventoryAndBuild(s, actor.CharacterId), actor.MutationVersion);
        }, ct);

        if (removed.Item == null || removed.Dto == null)
            return new(false, "Item not found in satchel.", 404, null, new StatusToastDto("toast.item.not_in_satchel"));

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            Guid stashId = Guid.NewGuid();
            db.AccountStashItems.Add(new AccountStashItemEntity
            {
                Id = stashId,
                UserId = userId,
                BaseItemId = removed.Item.BaseItem.Id,
                UniqueId = removed.Item.UniqueId,
                DisplayName = removed.Item.DisplayName,
                Slot = removed.Item.BaseItem.Slot.ToString(),
                Rarity = removed.Item.Rarity.ToString(),
                ItemLevel = removed.Item.ItemLevel,
                SavedItemJson = JsonSerializer.Serialize(removed.Dto, EconomyPersistenceHelper.JsonOptions),
                StoredAtUtc = DateTime.UtcNow
            });
            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "StashDeposit", userId, removed.Item.DisplayName,
                characterId: actor.CharacterId, itemInstanceId: itemInstanceId, referenceId: stashId));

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

        var depParts = GameSnapshotMapper.BuildItemNameParts(removed.Item, _catalog);
        return new(true, $"Deposited {removed.Item.DisplayName} to shared stash.", 200, removed.Build,
            new StatusToastDto("toast.economy.stash_deposited", [new(removed.Item.DisplayName, null, depParts)]));
    }

    public async Task<EconomyActionResult> WithdrawFromStashAsync(Guid userId, Guid instanceId, Guid stashItemId, CancellationToken ct = default)
    {
        var owned = _instances.GetOwnedActor(userId, instanceId);
        if (!owned.Success || owned.Value == null)
            return new(false, owned.ErrorMessage, owned.StatusCode, null, owned.ErrorKey != null ? new StatusToastDto(owned.ErrorKey, owned.ErrorArgs) : null);

        var actor = owned.Value;
        await using var gate = await _writeCoordinator.AcquireResourceAsync(stashItemId, ct);
        await using var charGate = await _writeCoordinator.AcquireCharacterAsync(actor.CharacterId, ct);

        AccountStashItemEntity? row;
        await using (var readDb = await _dbFactory.CreateDbContextAsync(ct))
        {
            row = await readDb.AccountStashItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == stashItemId, ct);
        }
        if (row == null) return new(false, "Stash item not found.", 404, null, new StatusToastDto("err.economy.stash_not_found"));
        if (row.UserId != userId) return new(false, "You do not own this stash item.", 403, null, new StatusToastDto("err.economy.stash_not_owner"));
        var dto = JsonSerializer.Deserialize<SavedItemDto>(row.SavedItemJson, EconomyPersistenceHelper.JsonOptions);
        if (dto == null) return new(false, "Corrupt stash item payload.", 500, null, new StatusToastDto("err.economy.corrupt_payload"));

        var added = await actor.ExecuteAsync(s =>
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

        if (added.Item == null)
            return new(false, "Failed to reconstruct item from stash.", 400, null, new StatusToastDto("err.economy.reconstruct_failed"));

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            int deleted = await db.AccountStashItems
                .Where(x => x.Id == stashItemId && x.UserId == userId)
                .ExecuteDeleteAsync(ct);
            if (deleted != 1)
            {
                await tx.RollbackAsync(ct);
                await EconomyPersistenceHelper.RemoveActorItemAsync(actor, added.Item.InstanceId);
                return new(false, "Stash item was already withdrawn.", 409, null, new StatusToastDto("err.economy.stash_already_withdrawn"));
            }

            db.EconomyAuditLogs.Add(EconomyPersistenceHelper.NewAuditLog(
                "StashWithdraw", userId, row.DisplayName,
                characterId: actor.CharacterId, itemInstanceId: added.Item.InstanceId, referenceId: stashItemId));

            int nextVer = await EconomyPersistenceHelper.PersistActorCharacterInTransactionAsync(db, actor, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (nextVer > 0) actor.PersistedRowVersion = nextVer;
            actor.MarkSaved(added.Version);
        }
        catch
        {
            await EconomyPersistenceHelper.RemoveActorItemAsync(actor, added.Item.InstanceId);
            throw;
        }

        var wdParts = GameSnapshotMapper.BuildItemNameParts(added.Item, _catalog);
        return new(true, $"Withdrew {row.DisplayName} from shared stash.", 200, added.Build,
            new StatusToastDto("toast.economy.stash_withdrew", [new(row.DisplayName, null, wdParts)]));
    }
}
