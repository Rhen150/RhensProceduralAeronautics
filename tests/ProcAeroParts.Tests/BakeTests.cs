using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>Phase 5: the game level of the generators, its unwrap and the atlas the bake lands on.</summary>
public class BakeTests
{
    private static List<Piece> Game(Func<List<Piece>> build)
    {
        using (Lod.Use(Detail.Game)) return build();
    }

    [Fact]
    public void DetailLevelIsScopedAndRestored()
    {
        Assert.True(Lod.Bake);
        using (Lod.Use(Detail.Game))
        {
            Assert.True(Lod.Game);
            Assert.Equal(16, Lod.Seg(48));
            Assert.Equal(32, Lod.Seg(64));
            Assert.Equal(6, Lod.Seg(6));
            Assert.Equal(8, Lod.Seg(12));
        }
        Assert.True(Lod.Bake);
        Assert.Equal(48, Lod.Seg(48));
    }

    [Fact]
    public void GameMeshIsLighterAndCarriesNoBakeOnlyDetail()
    {
        var spec = new OleoSpec();
        var bake = OleoStrut.Build(spec);
        var game = Game(() => OleoStrut.Build(spec));
        Assert.Equal(bake.Select(p => p.Name), game.Select(p => p.Name));
        for (int i = 0; i < bake.Count; i++) Assert.True(game[i].VertexCount < bake[i].VertexCount, bake[i].Name);
    }

    [Fact]
    public void GameMeshKeepsItsVertexOrderAcrossSizes()
    {
        // Two oleos in the same hardware class (AN-bolt pins): one bake must fit both.
        var a = Game(() => OleoStrut.Build(new OleoSpec(900, 5, 300)));
        var b = Game(() => OleoStrut.Build(new OleoSpec(12000, 12, 1500)));
        Assert.Equal(a.Select(p => p.VertexCount), b.Select(p => p.VertexCount));
        Assert.Equal(a.Select(p => p.ChartCount), b.Select(p => p.ChartCount));
        for (int i = 0; i < a.Count; i++) Assert.Equal(a[i].Charts, b[i].Charts);
    }

    [Fact]
    public void EveryGameChartHasArea()
    {
        foreach (Piece p in Game(() => OleoStrut.Build(new OleoSpec())))
            for (int c = 0; c < p.ChartCount; c++)
            {
                var uv = Enumerable.Range(0, p.VertexCount).Where(i => p.Charts[i] == c).Select(i => p.Uv2[i]).ToList();
                if (uv.Count == 0) continue;
                Vector2 lo = uv.Aggregate(Vector2.Min), hi = uv.Aggregate(Vector2.Max);
                Assert.True(hi.X - lo.X > 1e-5f && hi.Y - lo.Y > 1e-5f, $"{p.Name} chart {c} collapsed");
            }
    }

    [Fact]
    public void PackedChartsStayInsideAndApart()
    {
        var pieces = Game(() => OleoStrut.Build(new OleoSpec()));
        var layout = Atlas.Pack(pieces);
        Atlas.Apply(pieces, layout);
        var boxes = new List<(Vector2 Lo, Vector2 Hi)>();
        foreach (Piece p in pieces)
            for (int c = 0; c < p.ChartCount; c++)
            {
                var uv = Enumerable.Range(0, p.VertexCount).Where(i => p.Charts[i] == c).Select(i => p.Uv2[i]).ToList();
                if (uv.Count == 0) continue;
                Vector2 lo = uv.Aggregate(Vector2.Min), hi = uv.Aggregate(Vector2.Max);
                Assert.True(lo.X >= 0f && lo.Y >= 0f && hi.X <= 1f && hi.Y <= 1f, $"{p.Name} chart {c} outside");
                boxes.Add((lo, hi));
            }
        float tol = 1f / layout.Resolution;
        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++)
            {
                bool apart = boxes[i].Hi.X <= boxes[j].Lo.X + tol || boxes[j].Hi.X <= boxes[i].Lo.X + tol
                    || boxes[i].Hi.Y <= boxes[j].Lo.Y + tol || boxes[j].Hi.Y <= boxes[i].Lo.Y + tol;
                Assert.True(apart, $"charts {i} and {j} overlap");
            }
    }

    [Fact]
    public void ReferenceLayoutCarriesToAnotherSize()
    {
        // The game packs the preset at its reference size and applies that layout to the player's size.
        // Both use AN-bolt pins (a 3/4 in pin and up is a hollow gear pin: another preset).
        var reference = Game(() => OleoStrut.Build(new OleoSpec(900, 5, 300)));
        var layout = Atlas.Pack(reference);
        var bigger = Game(() => OleoStrut.Build(new OleoSpec(2000, 7, 400)));
        Assert.Equal(reference.Select(p => p.VertexCount), bigger.Select(p => p.VertexCount));
        Atlas.Apply(bigger, layout);
        Atlas.Apply(reference, layout);
        for (int pi = 0; pi < reference.Count; pi++)
            for (int i = 0; i < reference[pi].VertexCount; i += 7)
                Assert.True(Vector2.Distance(reference[pi].Uv2[i], bigger[pi].Uv2[i]) < 0.05f, $"{reference[pi].Name} vertex {i}");
    }

    [Fact]
    public void FilletedLineKeepsItsEndsAndBendsWithinTheCorner()
    {
        var path = BakeDetail.Fillet(new[] { Vector3.Zero, new Vector3(0, 0, 10), new Vector3(5, 0, 10) }, 1f);
        Assert.Equal(Vector3.Zero, path[0]);
        Assert.Equal(new Vector3(5, 0, 10), path[^1]);
        foreach (Vector3 q in path) Assert.True(q.X >= -1e-4f && q.Z <= 10f + 1e-4f);
    }
}

/// <summary>The complete gears (docs/parts/14_gear_assemblies.md).</summary>
public class AssemblyTests
{
    private const float K = HydraulicSpec.InchF;

    public static IEnumerable<object[]> Gears() => new[]
    {
        new object[] { new GearAssemblySpec(GearStyle.NoseForward) },
        new object[] { new GearAssemblySpec(GearStyle.NoseForward, Size: 2.1, SteerDeg: 70) },
        new object[] { new GearAssemblySpec(GearStyle.TwistAft) },
        new object[] { new GearAssemblySpec(GearStyle.TrailingLink) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Size: 1.15, Axles: 3, Stow: BogieStow.Turn) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Sideways) },
    };

    [Theory]
    [MemberData(nameof(Gears))]
    public void EveryPieceHasAPoseAndNamesAreUnique(GearAssemblySpec s)
    {
        var pieces = GearAssembly.Build(s);
        Assert.Equal(pieces.Count, pieces.Select(p => p.Name).Distinct().Count());
        var pose = GearAssembly.Pose(s, 0.5);
        foreach (Piece p in pieces) Assert.True(pose.ContainsKey(p.Name), p.Name);
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void SwingsTheWholeWayWithTheActuatorInsideItsStroke(GearAssemblySpec s)
    {
        var g = GearAssembly.Plan(s);
        Assert.Equal(s.Swing, DragBrace.StrutSwing(g.Brace, g.Delta1) * 180 / Math.PI, 1);
        for (int i = 0; i <= 20; i++)
        {
            var p = GearAssembly.Pose(s, i / 20.0);
            float len = Vector3.Distance(p["ActuatorBarrel"].Position, p["ActuatorRod"].Position) / K;
            Assert.InRange(len, g.ActShort - 0.1f, g.ActLong + 0.1f);
        }
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void BraceStaysPinnedToTheStrut(GearAssemblySpec s)
    {
        // The brace's strut pin and the strut's own clevis point move together.
        var g = GearAssembly.Plan(s);
        var rest = GearAssembly.Pose(s, 0);
        float r0 = (rest["StrutPin"].Position).Length();
        for (int i = 1; i <= 10; i++)
            Assert.Equal(r0, GearAssembly.Pose(s, i / 10.0)["StrutPin"].Position.Length(), 4);
    }
}
