using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Core.Common;
using Rpg.Core.Items;

namespace Rpg.Core.Save;

public sealed record SavedAffixDto(string AffixId, int TierNumber, float Value);

public sealed record SavedItemDto
{
    public string BaseItemId { get; init; } = string.Empty;
    public ItemRarity Rarity { get; init; }
    public int ItemLevel { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string? UniqueId { get; init; }
    public string? AttachedComponentId { get; init; }
    public string? MonsterInfrequentId { get; init; }
    public List<SavedAffixDto> Prefixes { get; init; } = [];
    public List<SavedAffixDto> Suffixes { get; init; } = [];

    /// <summary>Stable item identity; null on legacy saves (a fresh id is minted on load).</summary>
    public Guid? InstanceId { get; init; }

    /// <summary>Content catalog version the item was persisted against; null on legacy saves.</summary>
    public string? ContentVersion { get; init; }
}

public sealed record SavedSkillSlotDto(int SlotIndex, string SkillId, List<string> SupportIds);
public sealed record SavedQuestStateDto(string QuestId, string Status, int CurrentStepIndex, Dictionary<string, int> ObjectiveCounts);

public sealed record SaveRngStateDto(ulong Seed, ulong S0, ulong S1, ulong S2, ulong S3);

public sealed class SaveModel
{
    public int FormatVersion { get; set; } = (int)RuntimeConfig.CurrentSaveFormatVersion;
    public string CharacterName { get; set; } = "Ashwalker";
    public int Level { get; set; } = 1;
    public long ExperienceTotal { get; set; }
    public int UnspentAttributePoints { get; set; }
    public int Strength { get; set; } = 10;
    public int Dexterity { get; set; } = 10;
    public int Intelligence { get; set; } = 10;

    public List<string> PassiveNodeIds { get; set; } = [];
    public Dictionary<string, int> FishboneNodeRanks { get; set; } = new();
    public int BonusPassivePoints { get; set; }
    public List<string> UnlockedSkillIds { get; set; } = [];
    public List<string> UnlockedSupportIds { get; set; } = [];
    public List<SavedSkillSlotDto> SkillBar { get; set; } = [];
    public Dictionary<ItemSlot, SavedItemDto> Equipment { get; set; } = new();
    public List<SavedItemDto> Inventory { get; set; } = [];
    public List<SavedItemDto> OverflowInventory { get; set; } = [];
    public Dictionary<string, int> CurrencyCounts { get; set; } = new();
    public Dictionary<string, int> ComponentCounts { get; set; } = new();

    public string CurrentAreaId { get; set; } = "AR01";
    public string? LastTownAreaId { get; set; }
    public int HighestEndgameTierUnlocked { get; set; } = 4;
    public List<string> ClearedAreaIds { get; set; } = [];
    public List<string> CompletedActIds { get; set; } = [];
    public List<string> KilledBossIds { get; set; } = [];
    public List<string> UnlockedAchievementIds { get; set; } = [];
    public Dictionary<string, int> AchievementCounters { get; set; } = new();
    public List<string> UnlockedLoreIds { get; set; } = [];
    public List<string> UnlockedWaypointIds { get; set; } = [];

    public float UiScalePercent { get; set; } = 100f;
    public float MasterVolume { get; set; } = 0.8f;

    public SaveRngStateDto RngState { get; set; } = new(1, 1, 2, 3, 4);
    public double GameClockSeconds { get; set; }
    public long TickCount { get; set; }
    public double PlaytimeSeconds { get; set; }
    public string ContentHash { get; set; } = "v1.11-slice";
    public List<string> ActivePackIds { get; set; } = ["core"];
    public Dictionary<string, int> BestiaryKillCounts { get; set; } = new();
    public List<string> UnlockedBlueprintIds { get; set; } = [];
    public Dictionary<string, int> MaterialMasteryXp { get; set; } = new();
    public int Vigor { get; set; } = 200;
    public Dictionary<string, int> GatheringMasteryXp { get; set; } = new();
    public Dictionary<string, float> ActiveElixirs { get; set; } = new();
    public int HighestSpireFloor { get; set; }
    public Dictionary<string, List<string>> ExploredZoneFog { get; set; } = new();
    public List<string> StoryFlags { get; set; } = [];
    public List<SavedQuestStateDto> QuestStates { get; set; } = [];
}

public sealed record SaveSlotMeta(int Slot, string CharacterName, int Level, double PlaytimeSeconds, string AreaId, DateTimeOffset SavedAt);

public interface ISaveMigration
{
    int FromVersion { get; }
    int ToVersion { get; }
    JsonObject Apply(JsonObject payload);
}

public sealed class SaveV0ToV1Migration : ISaveMigration
{
    public int FromVersion => 0;
    public int ToVersion => 1;

    public JsonObject Apply(JsonObject payload)
    {
        var copy = JsonNode.Parse(payload.ToJsonString())!.AsObject();
        copy["FormatVersion"] = 1;
        if (!copy.ContainsKey("UiScalePercent")) copy["UiScalePercent"] = 100f;
        if (!copy.ContainsKey("UnlockedLoreIds")) copy["UnlockedLoreIds"] = new JsonArray();
        if (!copy.ContainsKey("KilledBossIds")) copy["KilledBossIds"] = new JsonArray();
        return copy;
    }
}

public sealed record SaveLoadResult(bool Success, SaveModel? Model, IReadOnlyList<string> Warnings, string ErrorMessage = "");

/// <summary>
/// Binary crash-safe save serializer implementing `13` §2–§8 (`"ARPGSAVE"` header + uint32 version +
/// uint32 length + uint32 crc32 + GZip(UTF-8 JSON)), migration chain, atomic `.tmp`/`.bak` swap, and mod tolerance.
/// </summary>
public sealed partial class SaveManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    private static readonly uint[] Crc32Table = BuildCrc32Table();
    private readonly Dictionary<int, ISaveMigration> _migrations = new();
    private SaveModel? _pendingAutosave;

    public bool HasPendingCombatSave => _pendingAutosave != null;

    public SaveManager()
    {
        RegisterMigration(new SaveV0ToV1Migration());
    }

    public void RegisterMigration(ISaveMigration migration)
        => _migrations[migration.FromVersion] = migration;

    public byte[] SerializeToBytes(SaveModel model)
    {
        model.FormatVersion = (int)RuntimeConfig.CurrentSaveFormatVersion;
        string json = JsonSerializer.Serialize(model, JsonOptions);
        byte[] utf8 = Encoding.UTF8.GetBytes(json);

        byte[] gzBytes;
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            {
                gz.Write(utf8, 0, utf8.Length);
            }
            gzBytes = ms.ToArray();
        }

        uint crc = ComputeCrc32(gzBytes);

        using var outStream = new MemoryStream(20 + gzBytes.Length);
        using var writer = new BinaryWriter(outStream, Encoding.UTF8, leaveOpen: true);
        writer.Write(RuntimeConfig.SaveMagicHi);
        writer.Write(RuntimeConfig.SaveMagicLo);
        writer.Write((uint)model.FormatVersion);
        writer.Write((uint)gzBytes.Length);
        writer.Write(crc);
        writer.Write(gzBytes);
        writer.Flush();
        return outStream.ToArray();
    }

    public SaveLoadResult SaveToFile(string filePath, SaveModel model, bool isInCombat = false)
    {
        if (isInCombat)
        {
            _pendingAutosave = model;
            return new SaveLoadResult(true, model, ["Save deferred until outside active combat tick."]);
        }

        _pendingAutosave = null;
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        byte[] bytes = SerializeToBytes(model);
        string tmpPath = filePath + ".tmp";
        string bakPath = filePath + ".bak";

        using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }

        if (File.Exists(filePath))
        {
            File.Copy(filePath, bakPath, overwrite: true);
            File.Replace(tmpPath, filePath, bakPath, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tmpPath, filePath, overwrite: true);
        }

        return new SaveLoadResult(true, model, []);
    }

    public SaveLoadResult FlushDeferredSave(string filePath, bool isInCombat)
    {
        if (_pendingAutosave == null || isInCombat)
        {
            return new SaveLoadResult(false, null, [], "No flushable pending save.");
        }
        return SaveToFile(filePath, _pendingAutosave, isInCombat: false);
    }

    public SaveLoadResult LoadFromFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new SaveLoadResult(false, null, [], $"Save file not found: {filePath}");
        }

        byte[] raw = File.ReadAllBytes(filePath);
        if (raw.Length >= 12)
        {
            uint magicHi = BitConverter.ToUInt32(raw, 0);
            uint magicLo = BitConverter.ToUInt32(raw, 4);
            int fileVersion = (int)BitConverter.ToUInt32(raw, 8);
            if (magicHi == RuntimeConfig.SaveMagicHi &&
                magicLo == RuntimeConfig.SaveMagicLo &&
                fileVersion >= 0 &&
                fileVersion < RuntimeConfig.CurrentSaveFormatVersion)
            {
                SaveBackupPolicy.CreatePreMigrationBackup(filePath, fileVersion, tickCount: 0, maxBackups: 5);
            }
        }
        var result = DeserializeFromBytes(raw);
        if (result.Success) return result;

        // Auto-restore `.bak` on CRC/payload corruption (`13` §6, Test S5)
        string bakPath = filePath + ".bak";
        if (File.Exists(bakPath))
        {
            byte[] bakRaw = File.ReadAllBytes(bakPath);
            var bakRes = DeserializeFromBytes(bakRaw);
            if (bakRes.Success)
            {
                var warnings = bakRes.Warnings.ToList();
                warnings.Add($"Primary save corrupt ({result.ErrorMessage}); restored from .bak.");
                File.Copy(bakPath, filePath, overwrite: true);
                return new SaveLoadResult(true, bakRes.Model, warnings);
            }
        }

        return result;
    }

    public SaveLoadResult DeserializeFromBytes(byte[] raw)
    {
        if (raw.Length < 20) return new SaveLoadResult(false, null, [], "Not a valid save file (header too short).");

        using var ms = new MemoryStream(raw);
        using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        uint magicHi = reader.ReadUInt32();
        uint magicLo = reader.ReadUInt32();
        if (magicHi != RuntimeConfig.SaveMagicHi || magicLo != RuntimeConfig.SaveMagicLo)
        {
            return new SaveLoadResult(false, null, [], "Not a save file (invalid ARPGSAVE magic).");
        }

        int version = (int)reader.ReadUInt32();
        if (version > RuntimeConfig.CurrentSaveFormatVersion)
        {
            return new SaveLoadResult(false, null, [], $"Save is from a newer version ({version} > {RuntimeConfig.CurrentSaveFormatVersion}).");
        }

        uint payloadLength = reader.ReadUInt32();
        uint expectedCrc = reader.ReadUInt32();
        if (ms.Position + payloadLength > raw.Length)
        {
            return new SaveLoadResult(false, null, [], "Save payload length truncated.");
        }

        byte[] gzBytes = reader.ReadBytes((int)payloadLength);
        uint actualCrc = ComputeCrc32(gzBytes);
        if (actualCrc != expectedCrc)
        {
            return new SaveLoadResult(false, null, [], $"Save CRC mismatch (expected 0x{expectedCrc:X8}, got 0x{actualCrc:X8}).");
        }

        string json;
        try
        {
            using var gzStream = new GZipStream(new MemoryStream(gzBytes), CompressionMode.Decompress);
            using var sr = new StreamReader(gzStream, Encoding.UTF8);
            json = sr.ReadToEnd();
        }
        catch (Exception ex)
        {
            return new SaveLoadResult(false, null, [], $"Save decompression failed: {ex.Message}");
        }

        JsonObject? node;
        try
        {
            node = JsonNode.Parse(json)?.AsObject();
        }
        catch (Exception ex)
        {
            return new SaveLoadResult(false, null, [], $"Save JSON parse error: {ex.Message}");
        }
        if (node == null) return new SaveLoadResult(false, null, [], "Empty save payload.");

        while (version < RuntimeConfig.CurrentSaveFormatVersion)
        {
            if (!_migrations.TryGetValue(version, out var mig))
            {
                return new SaveLoadResult(false, null, [], $"Missing save migration from version {version}.");
            }
            node = mig.Apply(node);
            version = mig.ToVersion;
        }

        var model = node.Deserialize<SaveModel>(JsonOptions);
        if (model == null) return new SaveLoadResult(false, null, [], "Failed to deserialize SaveModel.");

        var warnings = ClampUnvalidatedFields(model);
        var invariantReport = SaveInvariantRunner.Run(model);
        if (invariantReport.HasHardErrors)
        {
            string hardErrors = string.Join("; ", invariantReport.Issues
                .Where(i => i.Severity == SaveInvariantSeverity.HardError)
                .Select(i => $"{i.Code}: {i.Message}"));
            return new SaveLoadResult(false, null, warnings, $"Save invariant check failed: {hardErrors}");
        }
        warnings.AddRange(invariantReport.Issues
            .Where(i => i.Severity == SaveInvariantSeverity.Warning)
            .Select(i => $"[{i.Code}] {i.Message}"));
        return new SaveLoadResult(true, model, warnings);
    }
}
