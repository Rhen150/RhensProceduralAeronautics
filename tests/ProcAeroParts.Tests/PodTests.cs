using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>The streamlined gear pod (PodShell.cs, docs/parts/15_gear_pod.md).</summary>
public class PodTests
{
    public static IEnumerable<object[]> Gears() => new[]
    {
        new object[] { new GearAssemblySpec(GearStyle.NoseForward) },
        new object[] { new GearAssemblySpec(GearStyle.TwistAft) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.C5, Load: 190000, StrokeIn: 25, Pressure: 2500, WheelScale: 2.8) },
    };

    private static List<Vector3> Stowed(GearAssemblySpec s)
    {
        var pieces = GearAssembly.Build(s);
        var pose = GearAssembly.Pose(s, 1);
        return pieces.SelectMany(p => p.Positions.Select(v => pose[p.Name].Position + Vector3.Transform(v, pose[p.Name].Rotation))).ToList();
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void HoldsTheStowedGearWithItsClearance(GearAssemblySpec s)
    {
        var spec = new PodSpec();
        var pts = Stowed(s);
        var f = PodShell.Solve(pts, spec);
        float c = 0.9f * spec.Clearance, worst = 0f;
        foreach (var v in pts)
        {
            var (w, d) = f.At(v.X);
            Assert.True(w > 0f && d > 0f, $"point at x {v.X:F3} is outside the pod's length ({f.X0 - f.Len:F3} to {f.X0:F3})");
            float e = MathF.Pow((MathF.Abs(v.Y - f.Y0) + c) / w, f.Exponent) + MathF.Pow((f.ZTop - v.Z + c) / d, f.Exponent);
            worst = MathF.Max(worst, e);
        }
        Assert.True(worst <= 1.001f, $"worst point at {worst:F4} of the section (1 = on the skin)");
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void KeepsItsNoseAndTailRatios(GearAssemblySpec s)
    {
        var spec = new PodSpec();
        var f = PodShell.Solve(Stowed(s), spec);
        float size = MathF.Max(f.W, f.D);
        Assert.True(f.Nose >= spec.NoseRatio * size - 1e-4f);
        Assert.True(f.Tail >= spec.TailRatio * size - 1e-4f);
        Assert.True(f.Mid >= 0f);
    }

    [Fact]
    public void SkinFacesOutwardAndTheTopFacesUp()
    {
        var s = new GearAssemblySpec(GearStyle.NoseForward);
        var f = PodShell.Solve(Stowed(s), new PodSpec());
        var p = PodShell.Build(f, new PodSpec());
        int bad = 0, badWind = 0, badOut = 0, topBad = 0;
        for (int t = 0; t < p.Indices.Count; t += 3)
        {
            Vector3 a = p.Positions[p.Indices[t]], b = p.Positions[p.Indices[t + 1]], c = p.Positions[p.Indices[t + 2]];
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() < 1e-12f) continue;                      // the tips' collapsed triangles
            Vector3 vn = p.Normals[p.Indices[t]] + p.Normals[p.Indices[t + 1]] + p.Normals[p.Indices[t + 2]];
            if (Vector3.Dot(n, vn) <= 0f) { bad++; badWind++; }
            // Outward, judged in the cross-section (near the tips the faces point mostly fore or aft):
            // the skin's away from the line along the mounting face's middle, the top face up.
            Vector3 mid = (a + b + c) / 3f;
            bool onTop = MathF.Abs(mid.Z - f.ZTop) < 1e-4f && MathF.Abs(a.Z - b.Z) < 1e-5f && MathF.Abs(a.Z - c.Z) < 1e-5f;
            float outward = onTop ? n.Z : n.Y * (mid.Y - f.Y0) + n.Z * (mid.Z - f.ZTop);
            if (outward <= 0f) { bad++; badOut++; if (onTop) topBad++; }
        }
        Assert.True(bad == 0, $"{badWind} triangles wound against their normals, {badOut} facing inward ({topBad} on the top), of {p.Indices.Count / 3}");
    }

    [Fact]
    public void GameMeshIsLighterThanTheBakeMesh()
    {
        var f = PodShell.Solve(Stowed(new GearAssemblySpec(GearStyle.NoseForward)), new PodSpec());
        int bake, game;
        using (Lod.Use(Detail.Bake)) bake = PodShell.Build(f, new PodSpec()).VertexCount;
        using (Lod.Use(Detail.Game)) game = PodShell.Build(f, new PodSpec()).VertexCount;
        Assert.True(game < bake, $"game {game}, bake {bake}");
    }
}

/// <summary>The pod's doors (PodDoors.cs, docs/parts/16_pod_doors.md).</summary>
public class PodDoorTests
{
    private static (GearAssemblySpec S, List<Piece> Pieces, List<Dictionary<string, PiecePose>> Poses, PodShell.Fit Fit) Setup(GearAssemblySpec s)
    {
        var pieces = GearAssembly.Build(s);
        var stowed = GearAssembly.Pose(s, 1);
        var pts = pieces.SelectMany(p => p.Positions.Select(v => stowed[p.Name].Position + Vector3.Transform(v, stowed[p.Name].Rotation))).ToList();
        var fit = PodShell.Solve(pts, new PodSpec());
        var poses = Enumerable.Range(0, 41).Select(i => GearAssembly.Pose(s, i / 40.0)).ToList();
        return (s, pieces, poses, fit);
    }

    public static IEnumerable<object[]> Gears() => new[]
    {
        new object[] { new GearAssemblySpec(GearStyle.NoseForward) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn) },
    };

    [Theory]
    [MemberData(nameof(Gears))]
    public void CutHoldsTheOpeningWithOnlySquareAnd45DegreeEdges(GearAssemblySpec s)
    {
        var (_, pieces, poses, fit) = Setup(s);
        var g = PodDoors.Opening(pieces, poses, fit);
        var (poly, _, edges) = PodDoors.Cut(g);
        Assert.InRange(edges, 4, 24);
        for (int k = 0; k < poly.Count; k++)
        {
            var d = poly[(k + 1) % poly.Count] - poly[k];
            float ax = MathF.Abs(d.X), ay = MathF.Abs(d.Y);
            Assert.True(ax < 1e-4f || ay < 1e-4f || MathF.Abs(ax - ay) < 1e-3f * MathF.Max(ax, ay), $"edge {k} runs {d}");
        }
        int outside = 0;
        for (int i = 0; i < g.Nx; i++)
            for (int j = 0; j < g.Ns; j++)
                if (g.On[i, j] && !PodDoors.PointIn(poly, new Vector2(g.X0 + (i + 0.5f) * g.Cell, g.S0 + (j + 0.5f) * g.Cell))) outside++;
        Assert.Equal(0, outside);
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void LeavesTileTheCut(GearAssemblySpec s)
    {
        var (_, pieces, poses, fit) = Setup(s);
        var g = PodDoors.Opening(pieces, poses, fit);
        var (poly, area, _) = PodDoors.Cut(g);
        var leaves = PodDoors.Leaves(poly, fit, pieces, poses);
        float Area(List<Vector2> q) => 0.5f * MathF.Abs(Enumerable.Range(0, q.Count).Sum(k => q[k].X * q[(k + 1) % q.Count].Y - q[(k + 1) % q.Count].X * q[k].Y));
        float leafArea = leaves.Sum(l => l.Pieces.Sum(Area));
        Assert.Equal(Area(poly), leafArea, 2);
        Assert.True(leaves.Count >= 2);
    }

    [Fact]
    public void ShutLeafPoseIsTheIdentityAndOpenTurnsAboutTheHinge()
    {
        var leaf = new PodDoors.Leaf("L", new(), new Vector3(0, 1, 0), new Vector3(2, 1, 0), 100f, 1f);
        var shut = leaf.Pose(0f);
        Assert.True((shut.Position).Length() < 1e-5f);
        var open = leaf.Pose(1f);
        // Points on the hinge axis stay put.
        var onAxis = new Vector3(1, 1, 0);
        Assert.True((open.Position + Vector3.Transform(onAxis, open.Rotation) - onAxis).Length() < 1e-5f);
    }
}

/// <summary>The pod's frame (PodFrame.cs, docs/parts/18_pod_frame.md).</summary>
public class PodFrameTests
{
    public static IEnumerable<object[]> Gears() => new[]
    {
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn) },
        new object[] { new GearAssemblySpec(GearStyle.NoseForward, Size: 2.1, SteerDeg: 70) },
    };

    private static (Piece Frame, PodFrame.Report Report, PodShell.Fit Fit, PodDoors.Cells Cells, List<Piece> Pieces, List<Dictionary<string, PiecePose>> Poses) Build(GearAssemblySpec s)
    {
        var pieces = GearAssembly.Build(s);
        var stowed = GearAssembly.Pose(s, 1);
        var pts = pieces.SelectMany(p => p.Positions.Select(v => stowed[p.Name].Position + Vector3.Transform(v, stowed[p.Name].Rotation))).ToList();
        var fit = PodShell.Solve(pts, new PodSpec());
        var poses = Enumerable.Range(0, 41).Select(i => GearAssembly.Pose(s, i / 40.0)).ToList();
        var g = PodDoors.Opening(pieces, poses, fit);
        var (cut, _, _) = PodDoors.Cut(g);
        var cells = PodDoors.SweepCells(pieces, poses, 0.02f);
        var rest = GearAssembly.Pose(s, 0);
        var faces = GearAssembly.MountFaces(s).Select(mf =>
        {
            var q = rest[mf.Piece];
            return (q.Position + Vector3.Transform(mf.Centre, q.Rotation), Vector3.Normalize(Vector3.Transform(mf.Normal, q.Rotation)), Vector3.Normalize(Vector3.Transform(mf.U, q.Rotation)), mf.HalfU, mf.HalfV);
        }).ToList();
        var (frame, rep) = PodFrame.Build(fit, cut, cells, faces);
        return (frame, rep, fit, cells, pieces, poses);
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void FrameStaysInsideThePod(GearAssemblySpec s)
    {
        var (frame, _, fit, _, _, _) = Build(s);
        var un = new PodDoors.Unroll(fit);
        var outs = frame.Positions.Where(v => un.E(v) > 1.001f || v.Z > fit.ZTop + 1e-4f).ToList();
        int outside = outs.Count;
        var byZ = outs.Count(v => v.Z > fit.ZTop + 1e-4f);
        var sample = string.Join("; ", outs.Take(6).Select(v => $"({v.X:F2},{v.Y:F2},{v.Z - fit.ZTop:F3}) E {un.E(v):F3}"));
        Assert.True(outside <= frame.VertexCount / 100, $"{outside} of {frame.VertexCount} vertices outside the skin ({byZ} above the face): {sample}");

    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void EveryFittingIsCarriedOnTheLargerGears(GearAssemblySpec s)
    {
        var (_, rep, _, _, _, _) = Build(s);
        Assert.Equal(0, rep.PostsSkipped);
        Assert.True(rep.Rings >= 5);
    }
}
