using Rpg.Content;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class NpcCanonTests
{
    private static readonly string[] AllowedVoices = ["V0", "V1", "V2", "V3", "V4", "V5"];
    private static readonly string[] BannedTerms = ["Wraeclast", "Exile", "Oriath", "Malakor", "Cairn", "Monolith", "Map Device", "Flame Elementium"];

    [Fact]
    public void DefaultNpcs_HaveUniqueIdsValidVoicesAndNoTrademarks()
    {
        var npcs = NpcCatalog.DefaultNpcs;
        Assert.Equal(15, npcs.Count);
        Assert.Equal(npcs.Count, npcs.Select(n => n.Id).Distinct(StringComparer.Ordinal).Count());

        foreach (var npc in npcs)
        {
            Assert.StartsWith("AR", npc.AreaId);
            Assert.NotEmpty(npc.Lines);
            foreach (var line in npc.Lines)
            {
                Assert.Contains(line.VoiceCode, AllowedVoices);
                foreach (string banned in BannedTerms)
                {
                    Assert.DoesNotContain(banned, line.Text, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Fact]
    public void RegionalTowns_HaveFourCivicNpcsEach_AndLoadFromDataDirectory()
    {
        var ironwatch = NpcCatalog.GetByArea("AR15");
        Assert.Equal(4, ironwatch.Count);
        Assert.Contains(ironwatch, n => n.Id == "NPC_BREN");
        Assert.Contains(ironwatch, n => n.Id == "NPC_VEYRA");
        Assert.Contains(ironwatch, n => n.Id == "NPC_KESTREL");
        Assert.Contains(ironwatch, n => n.Id == "NPC_ORIN");

        var frosthollow = NpcCatalog.GetByArea("AR16");
        Assert.Equal(4, frosthollow.Count);
        Assert.Contains(frosthollow, n => n.Id == "NPC_SOREN");
        Assert.Contains(frosthollow, n => n.Id == "NPC_MARA");
        Assert.Contains(frosthollow, n => n.Id == "NPC_TORVIK");
        Assert.Contains(frosthollow, n => n.Id == "NPC_SELA");

        string dataDir = ContentCatalogLoader.ResolveDataDirectory() ?? throw new DirectoryNotFoundException("data/ directory not found");
        var runtimeCatalog = ContentJsonSerializer.LoadFromDirectory(dataDir);
        Assert.Equal(15, runtimeCatalog.Npcs.Count);
        Assert.Equal(4, runtimeCatalog.Npcs.Values.Count(n => n.AreaId == "AR15"));
        Assert.Equal(4, runtimeCatalog.Npcs.Values.Count(n => n.AreaId == "AR16"));
    }

    [Fact]
    public void HearthfallHub_HasAllFiveCivicNpcs_AndIlvaraEndsMidSentence()
    {
        var hub = NpcCatalog.GetByArea("AR04");
        Assert.Equal(5, hub.Count);
        Assert.Contains(hub, n => n.Id == "NPC_ODVAR");
        Assert.Contains(hub, n => n.Id == "NPC_ROOK");
        Assert.Contains(hub, n => n.Id == "NPC_ASSAYER");
        Assert.Contains(hub, n => n.Id == "NPC_SMITH");
        Assert.Contains(hub, n => n.Id == "NPC_ELIRA");

        var ilvara = NpcCatalog.GetByArea("AR02").Single(n => n.Id == "NPC_ILVARA_LECTERN");
        Assert.EndsWith("—", ilvara.Lines[^1].Text);
    }
}
