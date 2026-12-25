using Rpg.Content;
using Rpg.Content.Assets;
using Rpg.Simulator;

static int PrintHelp()
{
    Console.WriteLine("Rpg.Simulator CLI — Deterministic Content Exporter, L1-L4 Validator, Balance Sim & UI Layout Exporter");
    Console.WriteLine("Flags:");
    Console.WriteLine("  --export-data         Export JSON schemas (`schemas/`) and loaded data (`data/`)");
    Console.WriteLine("  --seed-data           Force-seed `data/` from C# SliceCatalogFactory (overwrites JSON)");
    Console.WriteLine("  --validate            Run L1 Schema, L2 CrossRef, L3 Semantic, L4 Lint & Pack/Locale validation");
    Console.WriteLine("  --sim                 Run 60Hz deterministic balance benchmarks (`report.json`)");
    Console.WriteLine("  --perf-probe          Run deterministic SHA-256 logic fingerprint & tick latency probe");
    Console.WriteLine("  --record              Save perf-probe baseline (`tests/perf-baseline.json`)");
    Console.WriteLine("  --compare             Compare perf-probe run against saved baseline");
    Console.WriteLine("  --export-ui-layouts   Export all 10 UI layout manifests (`screenshots/layouts/`)");
    Console.WriteLine("  --export-godot-layouts Write the Godot capture guide (`screenshots/README_UI_CAPTURE.md`)");
    Console.WriteLine("  --sim-extended        Run extended Wave 2 balance matrix (B02-B06, SB01-SB02, Spire, Crucible)");
    return 0;
}

if (args.Contains("--help") || args.Contains("-h")) return PrintHelp();

bool runAll = args.Length == 0;
bool doSeedData = args.Contains("--seed-data");
bool doExportData = runAll || args.Contains("--export-data") || doSeedData;
bool doValidate = runAll || args.Contains("--validate");
bool doSim = runAll || args.Contains("--sim");
bool doPerfProbe = args.Contains("--perf-probe");
bool doRecord = args.Contains("--record");
bool doCompare = args.Contains("--compare");
bool doExportUi = runAll || args.Contains("--export-ui-layouts");
bool doExportGodot = args.Contains("--export-godot-layouts");
bool doSimExtended = args.Contains("--sim-extended");

string repoRoot = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(repoRoot, "Rpg.sln")))
{
    string? dir = AppContext.BaseDirectory;
    while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "Rpg.sln")))
    {
        dir = Path.GetDirectoryName(dir);
    }
    if (!string.IsNullOrEmpty(dir)) repoRoot = dir;
}

string dataDirRoot = Path.Combine(repoRoot, "data");
var catalog = doSeedData
    ? SliceCatalogFactory.CreateSliceCatalog()
    : ContentCatalogLoader.LoadRuntimeCatalog(dataDirRoot, validate: false, freeze: false);
int exitCode = 0;

if (doExportData)
{
    string schemasDir = Path.Combine(repoRoot, "schemas");
    string dataDir = dataDirRoot;
    string assetsDir = Path.Combine(repoRoot, "assets");
    ContentJsonSerializer.ExportSchemasToDirectory(schemasDir);
    if (doSeedData)
    {
        ContentJsonSerializer.ExportCatalogToDirectory(catalog, dataDir);
        Console.WriteLine($"[SeedData] Wrote seeded catalog -> {dataDir}");
    }
    AssetManifestBuilder.ExportManifestToDirectory(catalog, assetsDir);
    Console.WriteLine($"[ExportData] Wrote schemas -> {schemasDir}");
    Console.WriteLine($"[ExportData] Wrote asset manifest -> {assetsDir}");
}

if (doValidate)
{
    string dataDir = dataDirRoot;
    var toValidate = Directory.Exists(dataDir) ? ContentJsonSerializer.LoadFromDirectory(dataDir) : catalog;
    var report = ContentValidator.Validate(toValidate, strictSliceCounts: false);
    Console.WriteLine($"[Validate] L1={report.L1SchemaPassed} L2={report.L2CrossRefPassed} L3={report.L3SemanticPassed} L4={report.L4LintPassed} Passed={report.Passed}");
    var packsDir = Path.Combine(dataDir, "packs");
    if (Directory.Exists(packsDir))
    {
        var packRes = ContentPackValidator.ValidatePacks(ContentPackLoader.LoadFromDirectory(packsDir), packsDir);
        if (!packRes.Passed)
        {
            foreach (var e in packRes.Errors) Console.WriteLine($"  PACK ERR: {e}");
            exitCode = 1;
        }
    }
    var enPath = Path.Combine(dataDir, "locales", "en.json");
    var viPath = Path.Combine(dataDir, "locales", "vi.json");
    if (File.Exists(enPath) && File.Exists(viPath))
    {
        var enDict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(enPath)) ?? new();
        var viDict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(viPath)) ?? new();
        var locRes = ContentPackValidator.ValidateLocaleParity(enDict, viDict);
        if (!locRes.Passed)
        {
            foreach (var e in locRes.Errors) Console.WriteLine($"  LOCALE ERR: {e}");
            exitCode = 1;
        }
    }
    foreach (var w in report.Warnings) Console.WriteLine($"  WARN: {w}");
    foreach (var e in report.Errors) Console.WriteLine($"  ERR : {e}");
    if (!report.Passed) exitCode = 1;
}

if (doSim)
{
    var simReport = BalanceBenchmarkRunner.RunAll(catalog, seed: 42UL);
    string reportPath = Path.Combine(repoRoot, "report.json");
    File.WriteAllText(reportPath, simReport.ToDeterministicJson());
    Console.WriteLine($"[Sim] {simReport.SummaryText}");
    foreach (var s in simReport.Scenarios)
    {
        Console.WriteLine($"  - [{(s.Passed ? "PASS" : "FAIL")}] {s.ScenarioId} ({s.Archetype}): TTK={s.TtkSeconds}s DPS={s.EffectiveDps} DoT%={s.DotSharePercent}% Peaks={s.PeakConcurrentDots} EHP={s.PlayerEhp} ({s.Notes})");
    }
    if (!simReport.AllBenchmarksPassed) exitCode = 1;
}

if (doPerfProbe)
{
    var probeReport = PerfProbeRunner.Run(catalog, seed: 42UL, iterations: 3, maxTickMsBudget: 1.0);
    string baselinePath = Path.Combine(repoRoot, "tests", "perf-baseline.json");
    Console.WriteLine($"[PerfProbe] SHA256={probeReport.OverallLogicSha256} P95TickMs={probeReport.OverallP95TickMs:F4}ms LatencyPassed={probeReport.LatencyPassed}");
    if (!probeReport.LatencyPassed) exitCode = 1;
    if (doRecord)
    {
        PerfProbeRunner.SaveBaseline(baselinePath, probeReport);
        Console.WriteLine($"[PerfProbe] Recorded baseline -> {baselinePath}");
    }
    if (doCompare)
    {
        var (passed, diffs) = PerfProbeRunner.CompareBaseline(baselinePath, probeReport);
        Console.WriteLine($"[PerfProbe] Compare Passed={passed}");
        foreach (var d in diffs) Console.WriteLine($"  DIFF: {d}");
        if (!passed) exitCode = 1;
    }
}

if (doExportUi)
{
    string uiOutDir = Path.Combine(repoRoot, "screenshots", "layouts");
    UiLayoutCatalog.ExportAllLayoutsToDirectory(uiOutDir, 100f);
    UiLayoutCatalog.ExportAllLayoutsToDirectory(Path.Combine(uiOutDir, "scale_80"), 80f);
    UiLayoutCatalog.ExportAllLayoutsToDirectory(Path.Combine(uiOutDir, "scale_120"), 120f);

    Console.WriteLine($"[ExportUiLayouts] Exported 10 canonical layout manifests (100% / 80% / 120%) -> {uiOutDir}");
}

if (doExportGodot)
{
    // Godot capture guide is opt-in only: the web client is the primary surface, so plain runs do not touch it.
    string guidePath = Path.Combine(repoRoot, "screenshots", "README_UI_CAPTURE.md");
    Directory.CreateDirectory(Path.GetDirectoryName(guidePath)!);
    File.WriteAllText(guidePath,
        "# UI Screenshot & Alignment Inspector Guide\n\n" +
        "Every `.tscn` scene in `src/Rpg.Godot/UI/` has a pre-embedded `ScreenshotHelper` overlay (`UiScreenshotHelper.cs` + `ui_screenshot_helper.gd`).\n\n" +
        "## Hotkeys (Runtime or Godot Editor `F6` Single Screen)\n" +
        "- `F11`: Toggle 8/32/64px grid overlay + 24px safe-margin border + hovered Control `Rect` inspector.\n" +
        "- `F12`: Auto-hide dev toolbar and save clean `1920x1080` PNG screenshot into `res://screenshots/`.\n" +
        "- `Shift + F12`: Capture clean PNG + cropped panel PNGs + live `.layout.json` node rect tree.\n" +
        "- `Ctrl + Shift + F12`: In `ScreenPreviewGallery.tscn`, batch-capture all 10 screens across 80% / 100% / 120% UI scales.\n");
    Console.WriteLine($"[ExportGodotLayouts] Wrote Godot capture guide -> {guidePath}");
}

if (doSimExtended)
{
    var extReport = BalanceBenchmarkRunner.RunExtendedScenarios(catalog, seed: 42UL);
    Console.WriteLine($"[SimExtended] {extReport.SummaryText}");
    foreach (var s in extReport.Scenarios)
    {
        Console.WriteLine($"  - [{(s.Passed ? "PASS" : "FAIL")}] {s.ScenarioId} ({s.Archetype}): TTK={s.TtkSeconds}s DPS={s.EffectiveDps} ({s.Notes})");
    }
    if (!extReport.AllBenchmarksPassed) exitCode = 1;
}

return exitCode;
