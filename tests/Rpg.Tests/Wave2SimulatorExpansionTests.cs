using Rpg.Content;
using Rpg.Simulator;
using Xunit;

namespace Rpg.Tests;

/// <summary>
/// Wave 2D coverage: the extended balance matrix (`B02–B06`, `SB01–SB02`, Endless Spire milestone scaling,
/// Ash Crucible yield) runs deterministically, passes, and leaves the pinned <c>RunAll</c> report untouched.
/// </summary>
public sealed class Wave2SimulatorExpansionTests
{
    private static ContentRegistry LoadCatalog() => ContentCatalogLoader.LoadRuntimeCatalog(validate: false, freeze: false);

    [Fact]
    public void ExtendedScenarios_CoverAllWave2BossesSpireAndCrucible()
    {
        var report = BalanceBenchmarkRunner.RunExtendedScenarios(LoadCatalog(), seed: 42UL);
        var ids = report.Scenarios.Select(s => s.ScenarioId).ToList();

        foreach (string bossId in new[] { "B02", "B03", "B04", "B05", "B06", "SB01", "SB02" })
            Assert.Contains($"X_{bossId}", ids);
        Assert.Contains("X_SPIRE", ids);
        Assert.Contains("X_CRUCIBLE", ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void ExtendedScenarios_AllPass()
    {
        var report = BalanceBenchmarkRunner.RunExtendedScenarios(LoadCatalog(), seed: 42UL);
        var failures = report.Scenarios.Where(s => !s.Passed)
            .Select(s => $"{s.ScenarioId}: TTK={s.TtkSeconds} DPS={s.EffectiveDps} ({s.Notes})")
            .ToList();
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.True(report.AllBenchmarksPassed);
        Assert.All(report.Scenarios.Where(s => s.ScenarioId.StartsWith("X_B") || s.ScenarioId.StartsWith("X_SB")),
            s => Assert.True(s.TtkSeconds > 0f && s.TicksSimulated > 1, s.ScenarioId));
    }

    [Fact]
    public void ExtendedScenarios_AreByteIdenticalForPinnedSeed()
    {
        string a = BalanceBenchmarkRunner.RunExtendedScenarios(LoadCatalog(), seed: 42UL).ToDeterministicJson();
        string b = BalanceBenchmarkRunner.RunExtendedScenarios(LoadCatalog(), seed: 42UL).ToDeterministicJson();
        Assert.Equal(a, b);
    }

    [Fact]
    public void SpireAndCrucibleScenarios_ReportExpectedNotes()
    {
        var report = BalanceBenchmarkRunner.RunExtendedScenarios(LoadCatalog(), seed: 7UL);
        var spire = Assert.Single(report.Scenarios, s => s.ScenarioId == "X_SPIRE");
        Assert.True(spire.Passed, spire.Notes);
        Assert.StartsWith("F50:", spire.Notes);

        var crucible = Assert.Single(report.Scenarios, s => s.ScenarioId == "X_CRUCIBLE");
        Assert.True(crucible.Passed, crucible.Notes);
        Assert.Contains("Discovered=8/8", crucible.Notes);
    }

    [Fact]
    public void RunAll_IsUnaffectedByExtendedMatrix()
    {
        var report = BalanceBenchmarkRunner.RunAll(LoadCatalog(), seed: 42UL);
        Assert.DoesNotContain(report.Scenarios, s => s.ScenarioId.StartsWith("X_", StringComparison.Ordinal));
        Assert.Equal(6, report.Scenarios.Count);
    }
}
