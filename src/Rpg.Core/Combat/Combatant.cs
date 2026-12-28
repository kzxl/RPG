using System.Numerics;
using Rpg.Core.Common;
using Rpg.Core.Modifiers;
using Rpg.Core.Stats;

namespace Rpg.Core.Combat;

/// <summary>
/// Concrete pure-C# combatant entity backing players, monsters, and bosses (`04` §2.1).
/// Derived stats are always recomputed via RecomputeStats(), never persisted independently.
/// </summary>
public class Combatant : ICombatant
{
    private readonly List<Modifier> _innateModifiers = [];
    private readonly List<Modifier> _equipmentModifiers = [];
    private readonly List<Modifier> _passiveModifiers = [];
    private readonly List<Modifier> _statusModifiers = [];
    private readonly List<Modifier> _tempModifiers = [];
    private readonly Dictionary<DamageType, float> _baseResistances = new();

    public Guid Id { get; init; } = Guid.NewGuid();
    public string ContentId { get; set; } = string.Empty;
    public string Name { get; set; }
    public CombatantKind Kind { get; set; }
    public int Level { get; set; } = 1;
    public Vector2 Position { get; set; }
    public bool IsImmuneToDamage { get; set; }
    public bool IsStunned { get; set; }
    public bool IsFrozen { get; set; }

    public AttributeSet Attributes { get; set; } = new(10, 10, 10);
    public int BaseArmour { get; set; }
    public float BaseHealthOverride { get; set; } = RuntimeConfig.BaseHealth;
    public float BaseManaOverride { get; set; } = RuntimeConfig.BaseMana;
    public float BaseCritChance { get; set; } = 5f;
    public float BaseCritAvoidance { get; set; }
    public float BaseMoveSpeed { get; set; } = RuntimeConfig.BasePlayerMoveSpeedMeters;

    public DerivedStats Derived { get; private set; }

    public float Health { get; set; }
    public float MaxHealth => Derived.MaxHealth;
    public float Mana { get; set; }
    public float MaxMana => Derived.MaxMana;
    public float Energy { get; set; }
    public float MaxEnergy => Derived.MaxEnergy;
    public float EnergyShield { get; set; }
    public float MaxEnergyShield => Derived.MaxEnergyShield;
    public bool IsAlive => Health > 0f;

    public float Accuracy => Derived.Accuracy;
    public float Evasion => Derived.Evasion;
    public float Armour => Derived.Armour;
    public float CritChance => Derived.CritChance;
    public float CritMultiplier => Derived.CritMultiplier;
    public float CritAvoidance => Derived.CritAvoidance;
    public float BlockChance => Derived.BlockChance;
    public float BlockEffectiveness => Derived.BlockEffectiveness;

    public double LastCombatActionAt { get; private set; } = -100.0;
    public double LastDamageTakenAt { get; private set; } = -100.0;
    public double CastLockoutUntil { get; set; }
    public bool InCombat(double now) => (now - LastCombatActionAt) < RuntimeConfig.CombatTimeoutSeconds;

    /// <summary>Window (seconds) for the <c>RecentlyCrit</c> conditional modifier.</summary>
    public const double RecentlyCritWindowSeconds = 4.0;

    /// <summary>Game-clock time of the last critical strike dealt by this combatant.</summary>
    public double LastCriticalHitAt { get; private set; } = -100.0;

    public void MarkCriticalHit(double gameClockSeconds) => LastCriticalHitAt = gameClockSeconds;

    public bool HasRecentlyCrit(double now) => (now - LastCriticalHitAt) <= RecentlyCritWindowSeconds;

    public float LifeRatio => MaxHealth > 0f ? Math.Clamp(Health / MaxHealth, 0f, 1f) : 0f;

    /// <summary>Explicit keystone flags (tests, scripted encounters).</summary>
    public KeystoneRule InnateKeystoneRules { get; set; }

    /// <summary>Keystone flags granted by allocated passive nodes (synced by <c>PassiveTree</c>).</summary>
    public KeystoneRule PassiveKeystoneRules { get; private set; }

    private KeystoneRule _modifierKeystoneRules;

    /// <summary>All active rule-changing keystones: innate | passive nodes | modifier-granted (unique items).</summary>
    public KeystoneRule ActiveKeystoneRules => InnateKeystoneRules | PassiveKeystoneRules | _modifierKeystoneRules;

    public bool HasKeystone(KeystoneRule rule) => rule != KeystoneRule.None && (ActiveKeystoneRules & rule) == rule;

    public void SetPassiveKeystoneRules(KeystoneRule rules) => PassiveKeystoneRules = rules;

    public Combatant(string name, CombatantKind kind = CombatantKind.Player, int level = 1)
    {
        Name = name;
        Kind = kind;
        Level = level;
        Derived = StatCalculator.Compute(level, kind, Attributes, [], BaseHealthOverride, BaseManaOverride, BaseCritChance, BaseCritAvoidance, baseArmour: BaseArmour);
        Health = Derived.MaxHealth;
        Mana = Derived.MaxMana;
        EnergyShield = Derived.MaxEnergyShield;
        Energy = 0f;
    }

    public void SetBaseResistance(DamageType type, float value)
    {
        _baseResistances[type] = value;
        RecomputeStats();
    }

    public void SetBaseResistances(IReadOnlyDictionary<DamageType, float> resistances)
    {
        _baseResistances.Clear();
        foreach (var kv in resistances) _baseResistances[kv.Key] = kv.Value;
        RecomputeStats();
    }

    public void SetInnateModifiers(IEnumerable<Modifier> mods)
    {
        _innateModifiers.Clear();
        _innateModifiers.AddRange(mods);
        RecomputeStats();
    }

    public void SetEquipmentModifiers(IEnumerable<Modifier> mods)
    {
        _equipmentModifiers.Clear();
        _equipmentModifiers.AddRange(mods);
        RecomputeStats();
    }

    public void SetPassiveModifiers(IEnumerable<Modifier> mods)
    {
        _passiveModifiers.Clear();
        _passiveModifiers.AddRange(mods);
        RecomputeStats();
    }

    public void SetStatusModifiers(IEnumerable<Modifier> mods)
    {
        _statusModifiers.Clear();
        _statusModifiers.AddRange(mods);
        RecomputeStats();
    }

    public void AddTemporaryModifier(Modifier mod)
    {
        _tempModifiers.Add(mod);
        RecomputeStats();
    }

    public void ClearTemporaryModifiers()
    {
        _tempModifiers.Clear();
        RecomputeStats();
    }

    public void SetTemporaryModifiersByPrefix(string prefix, IEnumerable<Modifier> mods)
    {
        _tempModifiers.RemoveAll(m => m.Id.StartsWith(prefix, StringComparison.Ordinal));
        _tempModifiers.AddRange(mods);
        RecomputeStats(preserveRatios: true);
    }

    public void RecomputeStats(bool preserveRatios = false)
    {
        float prevMaxHp = Derived?.MaxHealth ?? 1f;
        float prevMaxMana = Derived?.MaxMana ?? 1f;
        float hpRatio = prevMaxHp > 0f ? Health / prevMaxHp : 1f;
        float manaRatio = prevMaxMana > 0f ? Mana / prevMaxMana : 1f;

        var allMods = GetActiveModifiers();
        _modifierKeystoneRules = ModifierEngine.ResolveKeystones(allMods);

        // Conditional modifiers are evaluated per hit (DamagePipeline), never baked into derived sheet stats.
        IReadOnlyList<Modifier> sheetMods = allMods;
        if (allMods.Any(ModifierEngine.IsConditional))
        {
            sheetMods = allMods.Where(m => !ModifierEngine.IsConditional(m)).ToList();
        }

        Derived = StatCalculator.Compute(
            Level, Kind, Attributes, sheetMods,
            BaseHealthOverride, BaseManaOverride, BaseCritChance, BaseCritAvoidance, _baseResistances, BaseArmour);

        if (preserveRatios)
        {
            Health = Math.Clamp(hpRatio * Derived.MaxHealth, 0f, Derived.MaxHealth);
            Mana = Math.Clamp(manaRatio * Derived.MaxMana, 0f, Derived.MaxMana);
        }
        else
        {
            Health = Math.Clamp(Health, 0f, Derived.MaxHealth);
            Mana = Math.Clamp(Mana, 0f, Derived.MaxMana);
        }
        EnergyShield = Math.Clamp(EnergyShield, 0f, Derived.MaxEnergyShield);
    }

    public void RestoreFullResources()
    {
        RecomputeStats();
        Health = Derived.MaxHealth;
        Mana = Derived.MaxMana;
        EnergyShield = Derived.MaxEnergyShield;
    }

    public float GetResistance(DamageType damageType)
        => Derived.Resistances.TryGetValue(damageType, out var val) ? val : 0f;

    public float GetPenetration(DamageType damageType)
        => Derived.Penetrations.TryGetValue(damageType, out var val) ? val : 0f;

    public IReadOnlyList<Modifier> GetActiveModifiers()
    {
        var list = new List<Modifier>(_innateModifiers.Count + _equipmentModifiers.Count + _passiveModifiers.Count + _statusModifiers.Count + _tempModifiers.Count + 2);
        list.AddRange(_innateModifiers);
        list.AddRange(_equipmentModifiers);
        list.AddRange(_passiveModifiers);
        list.AddRange(_statusModifiers);
        list.AddRange(_tempModifiers);

        // `12` §3.2: Strength (+0.5% Physical per 10 pts) & Intelligence (+0.5% Elemental per 10 pts)
        if (Kind == CombatantKind.Player)
        {
            int strBonusTens = Derived?.Strength / 10 ?? Attributes.Strength / 10;
            if (strBonusTens > 0)
            {
                list.Add(new Modifier
                {
                    Id = "ATTR_STR_PHYS",
                    Type = ModifierType.DamageMultiplier,
                    Mode = ModifierMode.Increased,
                    AppliesTo = "Physical",
                    Value = strBonusTens * 0.005f
                });
            }

            int intBonusTens = Derived?.Intelligence / 10 ?? Attributes.Intelligence / 10;
            if (intBonusTens > 0)
            {
                float elemVal = intBonusTens * 0.005f;
                list.Add(new Modifier { Id = "ATTR_INT_FIRE", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Fire", Value = elemVal });
                list.Add(new Modifier { Id = "ATTR_INT_COLD", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Cold", Value = elemVal });
                list.Add(new Modifier { Id = "ATTR_INT_LIGHT", Type = ModifierType.DamageMultiplier, Mode = ModifierMode.Increased, AppliesTo = "Lightning", Value = elemVal });
            }
        }

        return list;
    }

    public Combatant CreateCombatSnapshot()
    {
        var snapshot = new Combatant(Name, Kind, Level)
        {
            Id = Id,
            ContentId = ContentId,
            Position = Position,
            Attributes = Attributes,
            BaseArmour = BaseArmour,
            BaseHealthOverride = BaseHealthOverride,
            BaseManaOverride = BaseManaOverride,
            BaseCritChance = BaseCritChance,
            BaseCritAvoidance = BaseCritAvoidance,
            BaseMoveSpeed = BaseMoveSpeed,
            InnateKeystoneRules = InnateKeystoneRules
        };
        snapshot.SetPassiveKeystoneRules(PassiveKeystoneRules);
        if (_baseResistances.Count > 0)
        {
            snapshot.SetBaseResistances(_baseResistances);
        }
        snapshot.SetInnateModifiers(GetActiveModifiers());
        snapshot.RestoreFullResources();
        return snapshot;
    }

    public void ApplyDamage(float amount)
    {
        if (amount <= 0f || !IsAlive || IsImmuneToDamage) return;

        float remaining = amount;
        if (EnergyShield > 0f)
        {
            float absorbed = MathF.Min(EnergyShield, remaining);
            EnergyShield -= absorbed;
            remaining -= absorbed;
        }

        if (remaining > 0f)
        {
            Health = MathF.Max(0f, Health - remaining);
        }
    }

    public void Heal(float amount)
    {
        if (amount <= 0f || !IsAlive) return;
        Health = MathF.Min(MaxHealth, Health + amount);
    }

    public void MarkCombatAction(double gameClockSeconds)
    {
        LastCombatActionAt = gameClockSeconds;
    }

    public void MarkDamageTaken(double gameClockSeconds)
    {
        LastCombatActionAt = gameClockSeconds;
        LastDamageTakenAt = gameClockSeconds;
    }

    /// <summary>
    /// 60 Hz deterministic health/mana/ES regeneration (`11` §4.6, `[D-C21]`).
    /// </summary>
    public void TickRegeneration(double gameClockSeconds, double deltaSeconds)
    {
        if (!IsAlive || deltaSeconds <= 0.0) return;
        float dt = (float)deltaSeconds;

        bool outOfCombat = !InCombat(gameClockSeconds);
        float hpRate = outOfCombat ? RuntimeConfig.OutOfCombatHealthRegenFraction : RuntimeConfig.InCombatHealthRegenFraction;
        float manaRate = outOfCombat ? RuntimeConfig.OutOfCombatManaRegenFraction : RuntimeConfig.InCombatManaRegenFraction;

        Heal(MaxHealth * hpRate * dt);
        Mana = MathF.Min(MaxMana, Mana + MaxMana * manaRate * dt);

        if (outOfCombat && MaxEnergyShield > 0f && (gameClockSeconds - LastDamageTakenAt) >= RuntimeConfig.OutOfCombatEnergyShieldDelaySeconds)
        {
            EnergyShield = MathF.Min(MaxEnergyShield, EnergyShield + MaxEnergyShield * RuntimeConfig.OutOfCombatEnergyShieldRechargeFraction * dt);
        }
    }
}
