using Rpg.Core.Events;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.Progression;

public enum BestiaryIntelLevel { None = 0, WeaknessesRevealed = 1, TacticsRevealed = 2, Mastered = 3 }

public enum MonsterFamily { Undead = 0, Cultist = 1, Beast = 2, Construct = 3, Abyssal = 4 }

public sealed record FamilyMasteryEntry(MonsterFamily Family, int TotalKills, int Tier, float DamageBonusPercent, int NextTierKills);

public sealed record BestiaryFamilyEntry(string MonsterId, int KillCount, BestiaryIntelLevel IntelLevel, bool WeaknessIntelUnlocked, bool TacticalIntelUnlocked);

public sealed class BestiaryMasteryTracker
{
    public const int Tier1Kills = 5;
    public const int Tier2Kills = 20;
    public const int Tier3Kills = 50;
    public const float Tier2DamageIncreased = 0.03f;
    public const float MaxDamageIncreased = 0.05f;
    public const float MaxMasteredMoreDamage = 0.02f;

    private readonly Dictionary<string, int> _killCounts = new(StringComparer.Ordinal);

    public bool RecordKill(string monsterId)
    {
        if (string.IsNullOrWhiteSpace(monsterId)) return false;
        var before = GetIntelLevel(_killCounts.GetValueOrDefault(monsterId));
        int count = _killCounts.GetValueOrDefault(monsterId);
        _killCounts[monsterId] = count == int.MaxValue ? count : count + 1;
        return GetIntelLevel(_killCounts[monsterId]) > before;
    }

    public BestiaryFamilyEntry GetEntry(string monsterId)
    {
        string id = monsterId ?? string.Empty;
        int kills = _killCounts.GetValueOrDefault(id);
        var level = GetIntelLevel(kills);
        return new BestiaryFamilyEntry(id, kills, level, level >= BestiaryIntelLevel.WeaknessesRevealed, level >= BestiaryIntelLevel.TacticsRevealed);
    }

    public IReadOnlyList<BestiaryFamilyEntry> GetAllEntries() => _killCounts.Keys
        .OrderBy(id => id, StringComparer.Ordinal).Select(GetEntry).ToArray();

    public IReadOnlyList<Modifier> GetModifiersAgainst(string monsterId)
    {
        var level = GetEntry(monsterId).IntelLevel;
        if (level < BestiaryIntelLevel.TacticsRevealed) return Array.Empty<Modifier>();
        if (level == BestiaryIntelLevel.TacticsRevealed)
            return [new Modifier { Id = "bestiary-tactics-damage", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = monsterId, Value = Tier2DamageIncreased }];
        return [
            new Modifier { Id = "bestiary-mastered-damage", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = monsterId, Value = MaxDamageIncreased },
            new Modifier { Id = "bestiary-mastered-more-damage", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.More, AppliesTo = monsterId, Value = MaxMasteredMoreDamage }
        ];
    }

    public void HandleEvent(CombatEvent ev)
    {
        if (ev.Kind == CombatEventKind.OnKill)
            RecordKill(!string.IsNullOrEmpty(ev.MonsterId) ? ev.MonsterId : ev.RefId);
    }

    public IDisposable AttachToEventBus(EventBus events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var subscription = new EventBusSubscription();
        events.RegisterHandler(new TriggerHandlerEntry("BESTIARY_MASTERY", CombatEventKind.OnKill, 0,
            (ev, _, _) => { if (subscription.IsActive) HandleEvent(ev); }));
        return subscription;
    }

    public Dictionary<string, int> ExportKillCounts() => new(_killCounts, StringComparer.Ordinal);

    public static MonsterFamily ResolveFamily(string monsterId)
    {
        if (string.IsNullOrWhiteSpace(monsterId)) return MonsterFamily.Undead;
        return monsterId.ToUpperInvariant() switch
        {
            "MON001" or "MON004" or "MON008" or "MON012" or "SB02" or "B03" => MonsterFamily.Undead,
            "MON002" or "MON009" or "MON015" or "B02" => MonsterFamily.Cultist,
            "MON003" or "MON006" or "MON011" or "MON014" or "B05" => MonsterFamily.Beast,
            "MON007" or "MON010" or "MON013" or "MON016" or "SB01" or "B01" => MonsterFamily.Construct,
            _ => MonsterFamily.Abyssal
        };
    }

    public IReadOnlyList<FamilyMasteryEntry> GetFamilyMasterySummary()
    {
        var totals = new Dictionary<MonsterFamily, int>();
        foreach (var fam in Enum.GetValues<MonsterFamily>()) totals[fam] = 0;
        foreach (var (id, count) in _killCounts)
        {
            var fam = ResolveFamily(id);
            totals[fam] = totals[fam] + Math.Max(0, count);
        }

        return Enum.GetValues<MonsterFamily>().Select(fam =>
        {
            int kills = totals[fam];
            int tier = kills >= 250 ? 3 : kills >= 100 ? 2 : kills >= 25 ? 1 : 0;
            float bonus = tier switch { 3 => 0.10f, 2 => 0.06f, 1 => 0.03f, _ => 0f };
            int next = tier switch { 0 => 25, 1 => 100, 2 => 250, _ => 250 };
            return new FamilyMasteryEntry(fam, kills, tier, bonus, next);
        }).ToArray();
    }

    public IReadOnlyList<Modifier> GetFamilyModifiersAgainst(string monsterId)
    {
        var fam = ResolveFamily(monsterId);
        var entry = GetFamilyMasterySummary().FirstOrDefault(e => e.Family == fam);
        if (entry == null || entry.DamageBonusPercent <= 0f) return Array.Empty<Modifier>();
        return [new Modifier
        {
            Id = $"family-mastery-{fam.ToString().ToLowerInvariant()}",
            Type = ModifierType.DamageMultiplier,
            Mode = ModifierMode.Increased,
            AppliesTo = monsterId,
            Value = entry.DamageBonusPercent
        }];
    }

    public void RestoreKillCounts(IReadOnlyDictionary<string, int>? counts)
    {
        _killCounts.Clear();
        if (counts is null) return;
        foreach (var (id, count) in counts)
            if (!string.IsNullOrWhiteSpace(id)) _killCounts[id] = Math.Max(0, count);
    }

    private static BestiaryIntelLevel GetIntelLevel(int kills) => kills >= Tier3Kills ? BestiaryIntelLevel.Mastered
        : kills >= Tier2Kills ? BestiaryIntelLevel.TacticsRevealed
        : kills >= Tier1Kills ? BestiaryIntelLevel.WeaknessesRevealed
        : BestiaryIntelLevel.None;

    private sealed class EventBusSubscription : IDisposable
    {
        public bool IsActive { get; private set; } = true;
        public void Dispose() => IsActive = false;
    }
}
