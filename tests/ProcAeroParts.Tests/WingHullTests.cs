using System.Numerics;
using ProcAeroParts.Geometry;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>
/// WingHull, the wing's collider. Checked here with the hull's own face planes; that the game's physics library
/// takes the same faces and keeps every mesh point inside was checked against KSA's BepuPhysics.dll over 6428
/// wings (6000 random, 428 from Rhen's saved craft) on 2026-12-07: none refused, worst point 1.8 mm out.
/// </summary>
public class WingHullTests
{
    private static IEnumerable<WingPanelShape> Shapes(int count, int seed)
    {
        var rng = new Random(seed);
        double R(double a, double b) => a + (b - a) * rng.NextDouble();
        // The fin that the physics library's own hull builder refused, in four saved craft (2026-12-07).
        yield return new WingPanelShape() with { Span = 2.7, RootChord = 1.52, TipShare = 0.48, SweepDeg = 21.5, Thickness = 0.075, DihedralDeg = -12, SurfaceInner = 0.08, SurfaceOuter = 0.96, SurfaceChordShare = 0.37 };
        yield return new WingPanelShape() with { Span = 2.7, RootChord = 1.52, TipShare = 0.48, SweepDeg = 21.5, Thickness = 0.075, DihedralDeg = -12, SurfaceInner = 0.08, SurfaceOuter = 0.96, SurfaceChordShare = 0.37, Mirrored = true };
        for (int i = 0; i < count; i++)
            yield return new WingPanelShape() with
            {
                Span = R(WingPanelShape.MinSpan, 20.0), RootChord = R(WingPanelShape.MinChord, 8.0),
                TipShare = R(WingPanelShape.MinTipShare, WingPanelShape.MaxTipShare), SweepDeg = R(WingPanelShape.MinSweepDeg, WingPanelShape.MaxSweepDeg),
                Thickness = R(WingPanelShape.MinThickness, WingPanelShape.MaxThickness),
                TwistDeg = rng.Next(3) == 0 ? R(WingPanelShape.MinTwistDeg, WingPanelShape.MaxTwistDeg) : 0.0,
                DihedralDeg = rng.Next(2) == 0 ? R(WingPanelShape.MinDihedralDeg, WingPanelShape.MaxDihedralDeg) : 0.0,
                Mirrored = rng.Next(2) == 0, SurfaceInner = rng.Next(3) == 0 ? 0.0 : 0.08, SurfaceOuter = rng.Next(3) == 0 ? 0.0 : 0.96,
                Camber = rng.Next(2) == 0 ? R(0.0, WingPanelShape.MaxCamber) : 0.0,
            };
    }

    /// <summary>Each face's unit outward normal and its plane's distance from the origin.</summary>
    private static List<(Vector3 N, float D)> Planes(List<Vector3> points, List<int[]> faces) =>
        faces.Select(f => { Vector3 n = Vector3.Normalize(WingHull.Normal(points, f)); return (n, Vector3.Dot(n, points[f[0]])); }).ToList();

    [Fact]
    public void EveryPointOfTheWingIsInsideItsHull()
    {
        foreach (WingPanelShape s in Shapes(150, 3))
        {
            var (points, faces) = WingHull.Build(s);
            var planes = Planes(points, faces);
            // A collider's budget: 1 mm and 0.3 % of the root chord, for corners merged in the outline (WingHull.Outline)
            // and for single-precision faces at the far end of a long swept wing. Twist bends the middle sections out of
            // the loft between the ends besides, as the square of the twist: 2.2 % of the root chord at 13.5 degrees.
            float allow = 0.001f + 0.003f * (float)s.Clamped().RootChord + 0.03f * (float)(s.Clamped().RootChord * Math.Pow(s.Clamped().TwistDeg / 15.0, 2));
            foreach (Piece piece in WingPanel.Build(s))
                foreach (Vector3 p0 in piece.Positions)
                {
                    Vector3 p = p0 + piece.Origin;
                    foreach (var (n, d) in planes) Assert.True(Vector3.Dot(n, p) - d <= allow, $"{s}: point {p} out by {Vector3.Dot(n, p) - d} m");
                }
        }
    }

    [Fact]
    public void TheHullIsConvexAndFacesOutward()
    {
        foreach (WingPanelShape s in Shapes(150, 5))
        {
            var (points, faces) = WingHull.Build(s);
            Assert.True(faces.Count >= 6, $"{s}: {faces.Count} faces");
            Vector3 mid = Vector3.Zero;
            foreach (Vector3 p in points) mid += p;
            mid /= points.Count;
            foreach (var (n, d) in Planes(points, faces))
            {
                Assert.True(Vector3.Dot(n, mid) - d < 0f, $"{s}: the middle is outside a face");
                // every corner on or inside every face: a convex body. Up to 1e-4 of the wing's size for single precision
                // (the physics library's, and this test's): a face's tilt comes from edges a few millimetres long, 20 m out.
                foreach (Vector3 p in points) Assert.True(Vector3.Dot(n, p) - d <= 1e-4f * (float)(s.Clamped().Span + s.Clamped().RootChord) + 1e-5f, $"{s}: corner {p} outside a face by {Vector3.Dot(n, p) - d}");
            }
            // every edge is shared by exactly two faces, run opposite ways: a closed surface
            var edges = new Dictionary<(int, int), int>();
            foreach (int[] f in faces)
                for (int k = 0; k < f.Length; k++) edges[(f[k], f[(k + 1) % f.Length])] = edges.GetValueOrDefault((f[k], f[(k + 1) % f.Length])) + 1;
            foreach (var ((a, b), c) in edges)
            {
                Assert.Equal(1, c);
                Assert.True(edges.ContainsKey((b, a)), $"{s}: edge {a}-{b} has no neighbour");
            }
        }
    }

    [Fact]
    public void TheHullIsAsBigAsTheWing()
    {
        // Not a sliver: the hull's extent matches the mesh's along every axis.
        foreach (WingPanelShape s in Shapes(200, 9))
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue), hlo = lo, hhi = hi;
            foreach (Piece piece in WingPanel.Build(s))
                foreach (Vector3 p in piece.Positions) { lo = Vector3.Min(lo, p + piece.Origin); hi = Vector3.Max(hi, p + piece.Origin); }
            foreach (Vector3 p in WingHull.Build(s).Points) { hlo = Vector3.Min(hlo, p); hhi = Vector3.Max(hhi, p); }
            // The hull may be a little bigger. With a built-in surface from the root, the mesh has no trailing edge in the
            // surface's side gap there, and the hull does: 4 cm on a 7.6 m chord, 0.72 m span, 21 degrees forward sweep.
            float allow = 0.002f + 0.02f * (float)s.Clamped().RootChord + 0.03f * (float)(s.Clamped().RootChord * Math.Pow(s.Clamped().TwistDeg / 15.0, 2));
            Assert.True(Vector3.Distance(lo, hlo) < allow && Vector3.Distance(hi, hhi) < allow, $"{s}: mesh {lo}..{hi}, hull {hlo}..{hhi}");
        }
    }
}
