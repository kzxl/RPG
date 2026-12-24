using System.Numerics;
using Rpg.Application.Session;
using Rpg.Content;
using Rpg.Core.AI;
using Rpg.Core.Combat;
using Rpg.Core.Common;
using Rpg.Core.Stats;
using Xunit;

namespace Rpg.Tests;

public sealed class MonsterRosterExpansionTests
{
    [Fact]
    public void CatalogAndDataDirectoryContainAll26MonstersWithTagsAndZeroExpansionWarnings()
    {
        var sliceCatalog = SliceCatalogFactory.CreateSliceCatalog();
        Assert.Equal(26, sliceCatalog.Monsters.Count);
        Assert.Equal(30, sliceCatalog.MonsterMods.Count);
        Assert.Equal(12, sliceCatalog.MapModifiers.Count);
        Assert.Equal(12, sliceCatalog.MonsterInfrequents.Count);
        Assert.Equal(58, sliceCatalog.LoreEntries.Count);

        var sliceReport = ContentValidator.Validate(sliceCatalog, strictSliceCounts: true);
        Assert.True(sliceReport.Passed, string.Join(" | ", sliceReport.Errors));
        Assert.DoesNotContain(sliceReport.Warnings, w => w.Contains("MON0", StringComparison.Ordinal));

        string dataDir = ContentCatalogLoader.ResolveDataDirectory() ?? throw new DirectoryNotFoundException("data/ directory not found");
        var runtimeCatalog = ContentJsonSerializer.LoadFromDirectory(dataDir);
        Assert.Equal(26, runtimeCatalog.Monsters.Count);
        Assert.Equal(30, runtimeCatalog.MonsterMods.Count);
        Assert.Equal(12, runtimeCatalog.MapModifiers.Count);
        Assert.Equal(12, runtimeCatalog.MonsterInfrequents.Count);
        Assert.Equal(58, runtimeCatalog.LoreEntries.Count);
        Assert.Equal(16, runtimeCatalog.Quests.Count);
        Assert.Equal(15, runtimeCatalog.Npcs.Count);

        for (int i = 1; i <= 18; i++)
        {
            string id = $"MON{i:000}";
            Assert.True(runtimeCatalog.Monsters.TryGetValue(id, out var mon), $"Missing monster {id}");
            Assert.NotEmpty(mon.Tags);
        }

        var runtimeReport = ContentValidator.Validate(runtimeCatalog, strictSliceCounts: false);
        Assert.True(runtimeReport.Passed, string.Join(" | ", runtimeReport.Errors));
        Assert.DoesNotContain(runtimeReport.Warnings, w => w.Contains("MON0", StringComparison.Ordinal));
    }

    [Fact]
    public void SideBossesAndBiomeSpawnTablesMatchBalancedEcology()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(validate: true, freeze: false);

        Assert.Equal(1400f, catalog.Monsters["SB01"].MaxHealth);
        Assert.Equal(42f, catalog.Monsters["SB01"].BaseDamage);
        Assert.Equal(2000f, catalog.Monsters["SB02"].MaxHealth);
        Assert.Equal(56f, catalog.Monsters["SB02"].BaseDamage);
        Assert.Equal(DamageType.Acid, catalog.Monsters["MON003"].SkillEntries[0].DamageType);

        Assert.Contains(catalog.LootTables[catalog.Maps["AR01"].SpawnTableId].Entries, e => e.RefId == "MON006");
        Assert.Contains(catalog.LootTables[catalog.Maps["AR10"].SpawnTableId].Entries, e => e.RefId == "MON014");
        Assert.Contains(catalog.LootTables[catalog.Maps["AR10"].SpawnTableId].Entries, e => e.RefId == "MON015");
        Assert.Contains(catalog.LootTables[catalog.Maps["AR12"].SpawnTableId].Entries, e => e.RefId == "MON016");
        Assert.Contains(catalog.LootTables[catalog.Maps["AR12"].SpawnTableId].Entries, e => e.RefId == "MON017");
        Assert.Contains(catalog.LootTables[catalog.Maps["AR13"].SpawnTableId].Entries, e => e.RefId == "MON018");
        Assert.Contains(catalog.LootTables[catalog.Maps["AR14"].SpawnTableId].Entries, e => e.RefId == "MON018");
    }

    [Fact]
    public void MonsterModRollerRespectsAllowedTagsForNewAffixes()
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        var packFrenzyOnly = new[] { catalog.MonsterMods["MM11"] };
        var controlMod = catalog.MonsterMods["MM01"];
        var pool = new[] { packFrenzyOnly[0], controlMod };

        var skitterer = catalog.Monsters["MON006"];
        var conduit = catalog.Monsters["MON013"];

        int skittererGotFrenzy = 0;
        int conduitGotFrenzy = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var r1 = MonsterModRoller.RollForElite(pool, new SeededRng(seed), count: 1, monsterTags: skitterer.Tags, areaLevel: 10);
            if (r1.Any(m => m.Id == "MM11")) skittererGotFrenzy++;

            var r2 = MonsterModRoller.RollForElite(pool, new SeededRng(seed), count: 1, monsterTags: conduit.Tags, areaLevel: 30);
            if (r2.Any(m => m.Id == "MM11")) conduitGotFrenzy++;
        }

        Assert.True(skittererGotFrenzy > 0, "Swarm/Beast MON006 should be eligible for MM11 Pack Frenzy.");
        Assert.Equal(0, conduitGotFrenzy);
    }

    [Fact]
    public void Wave2AiHooks_SupportBuff_SummonCap_LeechHeal_And_VolatileDeathBurst()
    {
        var session = new GameSessionController(seed: 20261223UL);
        session.IsRealTimeMode = true;
        session.EnterArea("AR01");
        session.ActiveMonsters.Clear();
        session.FloatingNumbers.Clear();
        session.VisualPings.Clear();
        session.Player.RestoreFullResources();
        session.Player.Position = new Vector2(8f, 0f);

        // 1. MON009 Choir Cantor buffs nearby ally once without stacking duplicates.
        var cantor = MonsterEntity.CreateScaled(session.Catalog.Monsters["MON009"], 10, new Vector2(0f, 0f), 1);
        var ally = MonsterEntity.CreateScaled(session.Catalog.Monsters["MON001"], 10, new Vector2(2f, 0f), 2);
        cantor.RegisterThreat(session.Player.Id, 20f, session.Clock.ElapsedSeconds);
        cantor.PutSkillOnCooldown("SKL001", 30f, session.Clock.ElapsedSeconds);
        session.ActiveMonsters.Add(cantor);
        session.ActiveMonsters.Add(ally);
        float baseFireRes = ally.Combatant.Derived.Resistances[DamageType.Fire];
        for (int t = 0; t < 60; t++) session.TickRealTime(1f / 60f);
        float buffedFireRes = ally.Combatant.Derived.Resistances[DamageType.Fire];
        Assert.True(buffedFireRes >= baseFireRes + 14.9f, $"Expected ally Fire resistance +15 from Choir Hymn, got {baseFireRes} -> {buffedFireRes}");
        Assert.Contains(session.VisualPings, p => p.SkillId == "MS_CHOIR_HYMN");

        // 2. MON010 Ossuary Weaver raises weakened MON001 thrall with strict cap.
        session.ActiveMonsters.Clear();
        var weaver = MonsterEntity.CreateScaled(session.Catalog.Monsters["MON010"], 12, new Vector2(0f, 0f), 3);
        weaver.RegisterThreat(session.Player.Id, 20f, session.Clock.ElapsedSeconds);
        weaver.PutSkillOnCooldown("SKL004", 30f, session.Clock.ElapsedSeconds);
        session.ActiveMonsters.Add(weaver);
        for (int t = 0; t < 70; t++) session.TickRealTime(1f / 60f);
        Assert.Contains(session.ActiveMonsters, m => m.Template.Id == "MON001" && m.RewardLootMultiplier == 0f);

        // 3. MON011 Grave Leech heals itself on confirmed hit.
        session.ActiveMonsters.Clear();
        session.Player.Position = new Vector2(1.2f, 0f);
        var leech = MonsterEntity.CreateScaled(session.Catalog.Monsters["MON011"], 10, new Vector2(0f, 0f), 4);
        leech.Combatant.Health = leech.Combatant.MaxHealth * 0.4f;
        float beforeLeechHp = leech.Combatant.Health;
        leech.RegisterThreat(session.Player.Id, 20f, session.Clock.ElapsedSeconds);
        session.ActiveMonsters.Add(leech);
        for (int t = 0; t < 60; t++) session.TickRealTime(1f / 60f);
        Assert.True(leech.Combatant.Health > beforeLeechHp, "Grave Leech should recover HP on confirmed bite.");

        // 4. MON017 Mire Hulk schedules 0.9s Volatile Acid burst: hurts close player, misses far player.
        session.ActiveMonsters.Clear();
        session.Player.Position = new Vector2(1.5f, 0f);
        var hulk = MonsterEntity.CreateScaled(session.Catalog.Monsters["MON017"], 20, new Vector2(0f, 0f), 5);
        hulk.Combatant.Health = 0f;
        session.ActiveMonsters.Add(hulk);
        session.TickRealTime(1f / 60f);
        session.Player.RestoreFullResources();
        float hpBeforeBurst = session.Player.Health;
        Assert.Contains(session.VisualPings, p => p.SkillId == "VOLATILE_DEATH");
        for (int t = 0; t < 30; t++) session.TickRealTime(1f / 60f);
        Assert.Equal(hpBeforeBurst, session.Player.Health);
        for (int t = 0; t < 30; t++) session.TickRealTime(1f / 60f);
        Assert.True(session.Player.Health < hpBeforeBurst, "Volatile burst should damage player remaining inside 3.6m.");

        session.Player.Position = new Vector2(10f, 0f);
        var hulk2 = MonsterEntity.CreateScaled(session.Catalog.Monsters["MON017"], 20, new Vector2(0f, 0f), 6);
        hulk2.Combatant.Health = 0f;
        session.ActiveMonsters.Add(hulk2);
        session.TickRealTime(1f / 60f);
        session.Player.RestoreFullResources();
        float hpSafe = session.Player.Health;
        for (int t = 0; t < 65; t++) session.TickRealTime(1f / 60f);
        Assert.Equal(hpSafe, session.Player.Health);
    }

    [Fact]
    public void AllExpansionMonsterSpritesAndPortraitsExistAsValidPngs()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(ContentCatalogLoader.ResolveDataDirectory()!, ".."));
        byte[] pngSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        for (int i = 6; i <= 18; i++)
        {
            string id = $"MON{i:000}";
            foreach (string rel in new[]
            {
                Path.Combine("assets", "sprites", "combatants", $"{id}.png"),
                Path.Combine("assets", "sprites", "portraits", $"{id}.png")
            })
            {
                string full = Path.Combine(repoRoot, rel);
                Assert.True(File.Exists(full), $"Missing monster art asset: {full}");
                byte[] header = new byte[8];
                using var fs = File.OpenRead(full);
                Assert.Equal(8, fs.Read(header, 0, 8));
                Assert.Equal(pngSig, header);
            }
        }
    }

    [Fact]
    public void MonsterAttackRanges_StayBalancedAndEnforceWindupDodgeAndLineOfSight()
    {
        var catalog = ContentCatalogLoader.LoadRuntimeCatalog(validate: true, freeze: false);

        // 1. Every non-boss monster stays strictly inside viewport & below player's 11.5m ranged reach.
        foreach (var mon in catalog.Monsters.Values.Where(m => m.Kind != CombatantKind.Boss))
        {
            Assert.True(mon.AggroRadiusMeters <= 12.5f, $"{mon.Id} aggro {mon.AggroRadiusMeters}m exceeds 12.5m cap.");
            foreach (var se in mon.SkillEntries)
            {
                if (se.DamageScale <= 0f) continue;
                bool isMeleeMonster = mon.Tags.Contains("Melee", StringComparer.OrdinalIgnoreCase);
                bool isGapCloser = se.SkillId is "MS_HOUND_LUNGE" or "MS_SHARD_EXECUTE" or "MS_PHALANX_CHARGE";
                bool isRangedSkill = se.MinRangeMeters > 0f && !isGapCloser;
                float maxAllowed = isMeleeMonster && !isRangedSkill ? (isGapCloser ? 5.0f : 3.0f) : 9.5f;
                Assert.True(se.MaxRangeMeters <= maxAllowed, $"{mon.Id}/{se.SkillId} range {se.MaxRangeMeters}m exceeds {maxAllowed}m.");
            }
        }

        // 2. Windup dodge: stepping out of reach before windup finishes produces 0 CastIntents.
        var ai = new EnemyAiSystem();
        var clock = new GameClock();
        var bus = new Rpg.Core.Events.EventBus(clock);
        var rng = new SeededRng(42);
        var player = new Combatant("Hero", CombatantKind.Player, 20) { Position = new Vector2(1.4f, 0f) };
        var thrall = MonsterEntity.CreateScaled(catalog.Monsters["MON001"], 5, Vector2.Zero, 1);
        thrall.RegisterThreat(player.Id, 10f, 0);

        int casts = 0;
        for (int i = 0; i < 6; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            casts += ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [thrall], rng, bus).Count(x => x.Kind == AiIntentKind.CastIntent);
        }
        Assert.Equal(MonsterAiState.Windup, thrall.State);

        player.Position = new Vector2(6.0f, 0f);
        for (int i = 0; i < 40; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            casts += ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [thrall], rng, bus).Count(x => x.Kind == AiIntentKind.CastIntent);
        }
        Assert.Equal(0, casts);

        // 3. LOS wall block prevents ranged CastIntent completion through solid walls.
        var acolyte = MonsterEntity.CreateScaled(catalog.Monsters["MON002"], 5, Vector2.Zero, 2);
        player.Position = new Vector2(5.5f, 0f);
        acolyte.RegisterThreat(player.Id, 10f, clock.ElapsedSeconds);
        int losBlockedCasts = 0;
        for (int i = 0; i < 5; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [acolyte], rng, bus, hasLineOfSight: (_, _) => true);
        }
        Assert.Equal(MonsterAiState.Windup, acolyte.State);
        for (int i = 0; i < 40; i++)
        {
            clock.Advance(RuntimeConfig.FixedTickDelta);
            losBlockedCasts += ai.Tick((float)RuntimeConfig.FixedTickDelta, clock, player, [acolyte], rng, bus, hasLineOfSight: (_, _) => false)
                .Count(x => x.Kind == AiIntentKind.CastIntent);
        }
        Assert.Equal(0, losBlockedCasts);

        // 4. Ranged enemy cast in GameSessionController emits a VisualPing originating at attacker position.
        var session = new GameSessionController(seed: 12345UL);
        session.IsRealTimeMode = true;
        session.EnterArea("AR01");
        session.ActiveMonsters.Clear();
        session.VisualPings.Clear();
        session.Player.RestoreFullResources();
        session.Player.Position = new Vector2(5.5f, 0f);
        var caster = MonsterEntity.CreateScaled(session.Catalog.Monsters["MON002"], 5, Vector2.Zero, 10);
        caster.RegisterThreat(session.Player.Id, 20f, session.Clock.ElapsedSeconds);
        session.ActiveMonsters.Add(caster);
        for (int t = 0; t < 45; t++) session.TickRealTime(1f / 60f);
        Assert.Contains(session.VisualPings, p => p.SkillId == "SKL001" && p.OriginMeters == caster.Combatant.Position);
    }
}
