using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rpg.Api.Data;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.Save;

namespace Rpg.Api.Services;

public sealed record CharacterSummaryDto(
    Guid Id,
    string Name,
    string Archetype,
    int Level,
    string CurrentAreaId,
    string LastChannelId,
    double PlaytimeSeconds,
    DateTimeOffset UpdatedAtUtc);

public sealed record CreateCharacterRequest(string Name, string Archetype, bool SandboxLevel24 = false);

public sealed record LoadedCharacterRecord(
    Guid Id,
    Guid UserId,
    string Name,
    string Archetype,
    string LastChannelId,
    SaveModel SaveModel,
    int RowVersion = 1);

public sealed record ServiceResult<T>(
    bool Success,
    T? Value,
    int StatusCode,
    string ErrorMessage = "",
    string? ErrorKey = null,
    IReadOnlyList<Rpg.Application.Contracts.StatusToastArgDto>? ErrorArgs = null);
public sealed record CharacterSaveAuditEntryDto(Guid CharacterId, string CharacterName, int HardErrors, int Warnings, IReadOnlyList<string> Codes);
public sealed record CharacterSaveAuditSummaryDto(int TotalScanned, int CleanCount, int HardErrorCount, int WarningCount, IReadOnlyList<CharacterSaveAuditEntryDto> Issues);

public sealed class CharacterPersistenceService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly IDbContextFactory<RpgDbContext> _dbFactory;
    private readonly CharacterWriteCoordinator _writeCoordinator;
    private readonly ContentRegistry? _catalog;

    public CharacterPersistenceService(
        IDbContextFactory<RpgDbContext> dbFactory,
        CharacterWriteCoordinator? writeCoordinator = null,
        Rpg.Content.ContentRegistry? catalog = null)
    {
        _dbFactory = dbFactory;
        _writeCoordinator = writeCoordinator ?? new CharacterWriteCoordinator();
        _catalog = catalog;
    }

    public async Task<IReadOnlyList<CharacterSummaryDto>> ListCharactersAsync(Guid userId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Characters
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.UpdatedAtUtc)
            .Select(c => new
            {
                c.Id, c.Name, c.Archetype, c.Level, c.CurrentAreaId, c.LastChannelId, c.PlaytimeSeconds, c.UpdatedAtUtc
            })
            .ToListAsync(ct);
        return rows.Select(c => new CharacterSummaryDto(
            c.Id, c.Name, c.Archetype, c.Level, c.CurrentAreaId, c.LastChannelId, c.PlaytimeSeconds, UtcTime.ToOffset(c.UpdatedAtUtc))).ToList();
    }

    public async Task<ServiceResult<CharacterSummaryDto>> CreateCharacterAsync(
        Guid userId,
        CreateCharacterRequest req,
        CancellationToken ct = default)
    {
        string name = (req.Name ?? string.Empty).Trim();
        if (name.Length < 2 || name.Length > 24)
            return new(false, null, 400, "Character name must be between 2 and 24 characters.", "err.char.name_length");

        string archetype = (req.Archetype ?? "ASHWALKER_MALE").Trim().ToUpperInvariant() switch
        {
            "ASHWALKER_MALE" or "MALE" or "ASHWALKER" => "ASHWALKER_MALE",
            "ASHWALKER_FEMALE" or "FEMALE" => "ASHWALKER_FEMALE",
            "ARCANIST" => "ARCANIST",
            "VANGUARD" => "VANGUARD",
            "ASSASSIN" => "ASSASSIN",
            _ => string.Empty
        };
        if (string.IsNullOrEmpty(archetype))
            return new(false, null, 400, "Archetype must be ASHWALKER_MALE, ASHWALKER_FEMALE, ASSASSIN, VANGUARD, or ARCANIST.", "err.char.invalid_archetype");

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        string normalizedName = name.ToUpperInvariant();
        if (await db.Characters.AnyAsync(c => c.UserId == userId && c.NormalizedName == normalizedName, ct))
            return new(false, null, 409, $"You already have a character named '{name}'.", "err.char.duplicate_name", [new(name)]);

        ulong seed = (ulong)Random.Shared.NextInt64(1, long.MaxValue);
        var tempSession = new GameSessionController(seed, initializeStarterLoadout: false, catalog: _catalog);
        tempSession.StartNewCampaignCharacter(name, archetype, trueLevel1Starter: !req.SandboxLevel24);
        var saveModel = tempSession.CaptureSaveModel();
        string json = JsonSerializer.Serialize(saveModel, JsonOptions);

        var now = DateTime.UtcNow;
        var entity = new CharacterEntity
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            NormalizedName = normalizedName,
            Archetype = archetype,
            Level = saveModel.Level,
            CurrentAreaId = saveModel.CurrentAreaId,
            LastChannelId = "ch-01",
            BossKillsCount = saveModel.KilledBossIds.Count,
            HighestEndgameTier = Math.Max(1, saveModel.HighestEndgameTierUnlocked),
            HighestSpireFloor = Math.Max(0, saveModel.HighestSpireFloor),
            SavePayloadJson = json,
            RowVersion = 1,
            PlaytimeSeconds = saveModel.PlaytimeSeconds,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Characters.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return new(false, null, 409, $"You already have a character named '{name}'.", "err.char.duplicate_name", [new(name)]);
        }

        var dto = new CharacterSummaryDto(
            entity.Id, entity.Name, entity.Archetype, entity.Level, entity.CurrentAreaId, entity.LastChannelId, entity.PlaytimeSeconds, UtcTime.ToOffset(entity.UpdatedAtUtc));
        return new(true, dto, 201);
    }

    public async Task<ServiceResult<bool>> VerifyOwnershipAsync(Guid userId, Guid characterId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var ownerId = await db.Characters.AsNoTracking()
            .Where(c => c.Id == characterId)
            .Select(c => (Guid?)c.UserId)
            .FirstOrDefaultAsync(ct);
        if (ownerId == null) return new(false, false, 404, "Character not found.", "err.char.not_found");
        if (ownerId.Value != userId) return new(false, false, 403, "You do not own this character.", "err.char.not_owner");
        return new(true, true, 200);
    }

    public async Task<ServiceResult<bool>> DeleteCharacterAsync(Guid userId, Guid characterId, CancellationToken ct = default)
    {
        await using var gate = await _writeCoordinator.AcquireCharacterAsync(characterId, ct);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.Characters.FirstOrDefaultAsync(c => c.Id == characterId, ct);
        if (entity == null) return new(false, false, 404, "Character not found.", "err.char.not_found");
        if (entity.UserId != userId) return new(false, false, 403, "You do not own this character.", "err.char.not_owner");

        db.Characters.Remove(entity);
        await db.SaveChangesAsync(ct);
        return new(true, true, 200);
    }

    public async Task<ServiceResult<LoadedCharacterRecord>> LoadCharacterAsync(Guid userId, Guid characterId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.Characters.AsNoTracking().FirstOrDefaultAsync(c => c.Id == characterId, ct);
        if (entity == null) return new(false, null, 404, "Character not found.", "err.char.not_found");
        if (entity.UserId != userId) return new(false, null, 403, "You do not own this character.", "err.char.not_owner");

        var model = JsonSerializer.Deserialize<SaveModel>(entity.SavePayloadJson, JsonOptions);
        if (model == null) return new(false, null, 500, "Failed to deserialize character save payload.", "err.char.corrupt_save");

        var report = SaveInvariantRunner.Run(model, autoRepair: true);
        if (report.HasHardErrors)
        {
            var issueSummary = new CharacterSaveAuditEntryDto(entity.Id, entity.Name,
                report.Issues.Count(i => i.Severity == SaveInvariantSeverity.HardError),
                report.Issues.Count(i => i.Severity == SaveInvariantSeverity.Warning),
                report.Issues.Select(i => i.Code).Distinct().ToArray());
            return new(false, null, 500, $"Character save invariant errors: {JsonSerializer.Serialize(issueSummary, JsonOptions)}");
        }

        return new(true, new LoadedCharacterRecord(entity.Id, entity.UserId, entity.Name, entity.Archetype, entity.LastChannelId, model, entity.RowVersion), 200);
    }

    public async Task<bool> SaveCharacterStateAsync(
        Guid characterId,
        SaveModel saveModel,
        string archetype,
        string? lastChannelId = null,
        CancellationToken ct = default,
        int? expectedRowVersion = null,
        Action<int>? onSavedRowVersion = null)
    {
        var report = SaveInvariantRunner.Run(saveModel, autoRepair: true);
        if (report.HasHardErrors) return false;

        await using var gate = await _writeCoordinator.AcquireCharacterAsync(characterId, ct);
        return await SaveCharacterStateCoreAsync(characterId, saveModel, archetype, lastChannelId, ct, expectedRowVersion, onSavedRowVersion);
    }

    internal async Task<bool> SaveCharacterStateCoreAsync(
        Guid characterId,
        SaveModel saveModel,
        string archetype,
        string? lastChannelId,
        CancellationToken ct,
        int? expectedRowVersion,
        Action<int>? onSavedRowVersion)
    {
        for (int attempt = 0; attempt < (expectedRowVersion.HasValue ? 1 : 2); attempt++)
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            var entity = await db.Characters.FirstOrDefaultAsync(c => c.Id == characterId, ct);
            if (entity == null) return false;

            if (expectedRowVersion.HasValue && entity.RowVersion != expectedRowVersion.Value)
                return false;

            entity.Level = saveModel.Level;
            entity.Archetype = archetype;
            entity.CurrentAreaId = saveModel.CurrentAreaId;
            if (!string.IsNullOrWhiteSpace(lastChannelId))
                entity.LastChannelId = lastChannelId.Trim().ToLowerInvariant();
            entity.BossKillsCount = saveModel.KilledBossIds.Count;
            entity.HighestEndgameTier = Math.Max(1, saveModel.HighestEndgameTierUnlocked);
            entity.HighestSpireFloor = Math.Max(entity.HighestSpireFloor, Math.Max(0, saveModel.HighestSpireFloor));
            entity.PlaytimeSeconds = saveModel.PlaytimeSeconds;
            entity.SavePayloadJson = JsonSerializer.Serialize(saveModel, JsonOptions);
            entity.RowVersion += 1;
            entity.UpdatedAtUtc = DateTime.UtcNow;

            try
            {
                await db.SaveChangesAsync(ct);
                onSavedRowVersion?.Invoke(entity.RowVersion);
                return true;
            }
            catch (DbUpdateConcurrencyException) when (!expectedRowVersion.HasValue && attempt == 0)
            {
                // Unversioned caller retries once against latest row.
            }
            catch (DbUpdateConcurrencyException)
            {
                return false;
            }
        }
        return false;
    }

    public async Task<CharacterSaveAuditSummaryDto> AuditAllCharacterSavesAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.Characters.AsNoTracking().Select(c => new { c.Id, c.Name, c.SavePayloadJson }).ToListAsync(ct);
        var issues = new List<CharacterSaveAuditEntryDto>();
        int hardErrors = 0, warnings = 0;
        foreach (var row in rows)
        {
            SaveModel? model;
            try { model = JsonSerializer.Deserialize<SaveModel>(row.SavePayloadJson, JsonOptions); }
            catch (JsonException) { model = null; }
            if (model == null)
            {
                hardErrors++;
                issues.Add(new(row.Id, row.Name, 1, 0, new[] { "deserialize_failed" }));
                continue;
            }
            var report = SaveInvariantRunner.Run(model);
            int rowHard = report.Issues.Count(i => i.Severity == SaveInvariantSeverity.HardError);
            int rowWarnings = report.Issues.Count(i => i.Severity == SaveInvariantSeverity.Warning);
            hardErrors += rowHard;
            warnings += rowWarnings;
            if (rowHard > 0 || rowWarnings > 0)
                issues.Add(new(row.Id, row.Name, rowHard, rowWarnings, report.Issues.Select(i => i.Code).Distinct().ToArray()));
        }
        return new(rows.Count, rows.Count - issues.Count(i => i.HardErrors > 0 || i.Warnings > 0), hardErrors, warnings, issues);
    }
}
