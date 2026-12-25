using System.Numerics;
using Rpg.Content;
using Rpg.Core.World;
using Xunit;

namespace Rpg.Tests;

public sealed class MapGenerationExpansionTests
{
    [Fact]
    public void GeneratedMapsMeetExpansionAndDeterminismContracts()
    {
        Assert.Equal(100, ProceduralMapGenerator.GridWidth);
        Assert.Equal(52, ProceduralMapGenerator.GridHeight);
        Assert.Equal(-12, ProceduralMapGenerator.GridOriginX);
        Assert.Equal(-26, ProceduralMapGenerator.GridOriginY);
        Assert.Equal(32, ProceduralMapGenerator.MaxPropsPerMap);
        Assert.Equal(14, ProceduralMapGenerator.MinPropsPerMap);
        var maps = SliceCatalogFactory.CreateSliceCatalog().Maps.Values.ToArray();
        Assert.Equal(16, maps.Length);
        foreach (var townId in new[] { "AR04", "AR15", "AR16" })
        {
            var town = Assert.Single(maps, m => m.Id == townId);
            Assert.True(town.IsTown);
            var generatedTown = ProceduralMapGenerator.Generate(town, 0x12345678UL);
            for (int x = 0; x < generatedTown.Width; x++) for (int y = 0; y < generatedTown.Height; y++)
                if (ProceduralMapGenerator.IsWalkableTile(generatedTown.Tiles[x, y]))
                {
                    var pos = generatedTown.GridToWorldCenter(x, y);
                    Assert.InRange(pos.X, -3f, 10.999f);
                    Assert.InRange(pos.Y, -7f, 7.999f);
                }
        }
        foreach (var data in maps)
        {
            var a = ProceduralMapGenerator.Generate(data, 0x12345678UL);
            var b = ProceduralMapGenerator.Generate(data, 0x12345678UL);
            Assert.InRange(a.EstimateMemoryBytes(), 1024, 49152);
            Assert.True(a.CountWalkableTiles() > (data.Layout == MapLayoutKey.Hub ? 100 : 150), data.Id);
            Assert.Equal(a.Tiles, b.Tiles);
            Assert.Equal(a.Props, b.Props);
            Assert.Equal(a.Scenes, b.Scenes);
            Assert.Equal(a.Breakables.Select(x => (x.Id, x.BreakableType, x.Position)), b.Breakables.Select(x => (x.Id, x.BreakableType, x.Position)));
            Assert.Equal(a.Interactives.Select(x => (x.Kind,x.Position)), b.Interactives.Select(x => (x.Kind,x.Position)));
            Assert.Equal(MapBiomePropCatalog.ResolveBiomeProfile(data.Id, data.Tileset), a.BiomeProfile);
            if (data.Layout == MapLayoutKey.Hub)
            {
                for (int x=0;x<a.Width;x++) for(int y=0;y<a.Height;y++) if(ProceduralMapGenerator.IsWalkableTile(a.Tiles[x,y]))
                {
                    var pos = a.GridToWorldCenter(x,y);
                    Assert.InRange(pos.X, -3f, 10.999f); Assert.InRange(pos.Y, -7f, 7.999f);
                }
            }
            else
            {
                AssertNonHubContracts(data, a);
            }
            if(data.Layout==MapLayoutKey.ArenaSingle)
            {
                Assert.Equal(MapTileType.BossDoor,a.GetTileAtWorld(new Vector2(10.5f,0f)));
                for (int x = 10; x <= 11; x++) for (int y = -4; y <= 4; y++)
                    Assert.Equal(MapTileType.BossDoor, a.GetTileAtWorld(new Vector2(x + 0.5f, y + 0.5f)));
            }
        }
    }

    [Theory]
    [InlineData(MapLayoutKey.CourtyardGrid)]
    [InlineData(MapLayoutKey.CanyonSplit)]
    [InlineData(MapLayoutKey.SpiralDescent)]
    public void NewLayoutsGenerateValidConnectedMaps(MapLayoutKey layout)
    {
        var catalog = SliceCatalogFactory.CreateSliceCatalog();
        foreach (var source in catalog.Maps.Values.Where(m => m.Layout != MapLayoutKey.Hub))
        {
            var data = source with { Layout = layout };
            foreach (ulong seed in new[] { 1UL, 0x12345678UL, 987654321UL })
            {
                var a = ProceduralMapGenerator.Generate(data, seed);
                var b = ProceduralMapGenerator.Generate(data, seed);
                Assert.Equal(layout, a.Layout);
                Assert.Equal(a.Tiles, b.Tiles);
                Assert.Equal(a.Props, b.Props);
                Assert.InRange(a.EstimateMemoryBytes(), 1024, 49152);
                Assert.True(a.CountWalkableTiles() > 150, $"{data.Id} {layout}");
                AssertNonHubContracts(data, a);
            }
        }
    }

    [Fact]
    public void ResolveBiomeProfileMapsDedicatedAreas()
    {
        Assert.Equal("frost", MapBiomePropCatalog.ResolveBiomeProfile("AR10", "crypt"));
        Assert.Equal("fen", MapBiomePropCatalog.ResolveBiomeProfile("AR12", "crypt"));
        Assert.Equal("chasm", MapBiomePropCatalog.ResolveBiomeProfile("AR13", "crypt"));
        Assert.Equal("glass_march", MapBiomePropCatalog.ResolveBiomeProfile("AR05", "fields"));
        Assert.Equal("glass_march", MapBiomePropCatalog.ResolveBiomeProfile("AR14", "fields"));
        Assert.Equal("spear_pass", MapBiomePropCatalog.ResolveBiomeProfile("AR08", "keep"));
        Assert.Equal("spear_pass", MapBiomePropCatalog.ResolveBiomeProfile("AR11", "keep"));
        Assert.Equal("crypt", MapBiomePropCatalog.ResolveBiomeProfile("AR07", "crypt"));
        Assert.Equal("hub", MapBiomePropCatalog.ResolveBiomeProfile("AR04", "hub"));
        Assert.Equal("fields", MapBiomePropCatalog.ResolveBiomeProfile(null, "unknown"));
        Assert.Same(MapBiomePropCatalog.GetDescriptors("crypt"), MapBiomePropCatalog.GetDescriptorsForArea("AR07", "crypt"));
        foreach (var profile in new[] { "fields", "crypt", "keep", "caldera", "frost", "fen", "chasm", "glass_march", "spear_pass" })
            Assert.StartsWith("BREAK_", MapBiomePropCatalog.PickBreakableType(profile, 5), StringComparison.Ordinal);
    }

    private static void AssertNonHubContracts(MapData data, GeneratedMapInstance a)
    {
        string ctx = $"{data.Id}/{data.Layout}";
        Assert.Equal(1, a.Interactives.Count(x=>x.Kind==MapInteractiveKind.DevotionShrine));
        Assert.Equal(1, a.Interactives.Count(x=>x.Kind==MapInteractiveKind.SecretBarrier));
        Assert.Equal(1, a.Interactives.Count(x=>x.Kind==MapInteractiveKind.TreasureTrove));
        Assert.Contains(a.Interactives, x=>x.Kind==MapInteractiveKind.FlameVein);
        if(data.SizePreset != MapSizePreset.Small) Assert.Contains(a.Interactives,x=>x.Kind==MapInteractiveKind.HealingWell);
        int maxProps = data.SizePreset switch { MapSizePreset.Large => 64, MapSizePreset.Medium => 48, _ => 32 };
        int maxBreakables = data.SizePreset switch { MapSizePreset.Large => 28, MapSizePreset.Medium => 20, _ => 12 };
        Assert.InRange(a.Props.Count, 14, maxProps);
        var descriptors = MapBiomePropCatalog.GetDescriptorsForArea(data.Id, data.Tileset);
        Assert.All(a.Props,p=>Assert.Contains(descriptors,d=>d.PropType==p.PropType));
        var forbidden = new[] { MapTileType.Road, MapTileType.Bridge, MapTileType.BossDoor, MapTileType.HazardWater, MapTileType.Wall, MapTileType.SecretWall, MapTileType.Void };
        Assert.DoesNotContain(a.Props, p => forbidden.Contains(a.GetTileAtWorld(p.Position)));
        Assert.DoesNotContain(a.Breakables, b => forbidden.Contains(a.GetTileAtWorld(b.Position)));
        foreach (var p in a.Props)
        {
            Assert.True(Vector2.Distance(p.Position, a.EntryPortalPosition) >= 3f - .001f, ctx);
            Assert.True(Vector2.Distance(p.Position, a.ExitPortalPosition) >= 3f - .001f, ctx);
            foreach (var interactive in a.Interactives)
                Assert.True(Vector2.Distance(p.Position, interactive.Position) >= (p.BlocksMovement ? 4f : 2.5f) - .001f, ctx);
        }
        for (int i = 0; i < a.Props.Count; i++) for (int j = i + 1; j < a.Props.Count; j++)
        {
            float distance = Vector2.Distance(a.Props[i].Position, a.Props[j].Position);
            Assert.True(distance >= 2.5f - .001f, ctx);
            if (a.Props[i].BlocksMovement && a.Props[j].BlocksMovement) Assert.True(distance >= 4.5f - .001f, ctx);
        }
        foreach (var b in a.Breakables)
        foreach (var p in a.Props) Assert.True(Vector2.Distance(b.Position, p.Position) >= 1.6f - .001f, ctx);
        for (int i = 0; i < a.Breakables.Count; i++) for (int j = i + 1; j < a.Breakables.Count; j++)
            Assert.True(Vector2.Distance(a.Breakables[i].Position, a.Breakables[j].Position) >= 1.5f - .001f, ctx);

        Assert.True(ContainsTile(a, MapTileType.Road), $"{ctx} missing Road");
        Assert.True(ContainsTile(a, MapTileType.SanctumFloor), $"{ctx} missing SanctumFloor");
        int maxScenes = data.SizePreset switch { MapSizePreset.Large => 10, MapSizePreset.Medium => 7, _ => 5 };
        Assert.InRange(a.Scenes.Count, 2, maxScenes);
        Assert.InRange(a.Breakables.Count, 6, maxBreakables);
        Assert.All(a.Breakables, br =>
        {
            Assert.StartsWith("BREAK_", br.BreakableType, StringComparison.Ordinal);
            Assert.True(ProceduralMapGenerator.IsWalkableTile(a.GetTileAtWorld(br.Position)), $"{ctx} breakable off floor");
            Assert.True(Vector2.Distance(br.Position, a.EntryPortalPosition) >= 2f);
            Assert.True(Vector2.Distance(br.Position, a.ExitPortalPosition) >= 2f);
        });
        int beacons = a.Interactives.Count(x => x.Kind == MapInteractiveKind.AmbushBeacon);
        if (data.SizePreset != MapSizePreset.Small)
        {
            Assert.Equal(1, beacons);
            var beacon = a.Interactives.Single(x => x.Kind == MapInteractiveKind.AmbushBeacon);
            Assert.Equal($"{data.Id}_AMBUSH_BEACON", beacon.Id);
            Assert.Contains(a.Scenes, s => s.HasAmbush && s.Center == beacon.Position);
            Assert.DoesNotContain(a.Props, p => p.BlocksMovement && Vector2.Distance(p.Position, beacon.Position) < 4f);
        }
        else
        {
            Assert.Equal(0, beacons);
        }

        AssertReachable(a,a.ExitPortalPosition);
        foreach(var cp in data.Checkpoints) AssertReachable(a,cp);
        foreach(var i in a.Interactives.Where(x=>x.Kind is not (MapInteractiveKind.SecretBarrier or MapInteractiveKind.TreasureTrove))) AssertReachable(a,i.Position);
        var secretBarrier = a.Interactives.Single(x => x.Kind == MapInteractiveKind.SecretBarrier);
        foreach(var sp in a.SpawnAnchors) AssertReachable(a,sp);
        foreach(var p in a.Props.Where(x=>x.BlocksMovement))
        {
            Assert.True(a.IsFootprintWalkable(p.Position + new Vector2(p.CollisionRadius + GeneratedMapInstance.PlayerCollisionRadiusMeters + .1f,0)) || ProceduralMapGenerator.IsWalkableTile(a.GetTileAtWorld(p.Position)));
            Assert.DoesNotContain(data.Checkpoints,pnt=>Vector2.Distance(p.Position,pnt)<3.5f);
            Assert.DoesNotContain(a.SpawnAnchors,pnt=>Vector2.Distance(p.Position,pnt)<3.5f);
        }
        a.TryBreakSecretWallAt(secretBarrier.Position);
        AssertReachable(a, a.Interactives.Single(x => x.Kind == MapInteractiveKind.TreasureTrove).Position);
    }

    private static bool ContainsTile(GeneratedMapInstance map, MapTileType tile)
    {
        for (int x = 0; x < map.Width; x++) for (int y = 0; y < map.Height; y++) if (map.Tiles[x, y] == tile) return true;
        return false;
    }

    private static void AssertReachable(GeneratedMapInstance map, Vector2 target)
    {
        var start=map.WorldToGrid(map.EntryPortalPosition); var end=map.WorldToGrid(target);
        var q=new Queue<(int X,int Y)>(); var seen=new HashSet<(int,int)>(); q.Enqueue(start); seen.Add(start);
        while(q.Count>0){var p=q.Dequeue(); foreach(var d in new[]{(1,0),(-1,0),(0,1),(0,-1)}){var n=(p.X+d.Item1,p.Y+d.Item2); if(!map.InBounds(n.Item1,n.Item2)||!seen.Add(n))continue; if(ProceduralMapGenerator.IsWalkableTile(map.GetTileGrid(n.Item1,n.Item2)))q.Enqueue(n);}}
        Assert.Contains((end.Gx,end.Gy),seen);
    }
}
