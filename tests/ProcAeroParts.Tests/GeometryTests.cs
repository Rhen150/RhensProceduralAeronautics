using System.Numerics;
using ProcAeroParts.Geometry;
using Xunit;

namespace ProcAeroParts.Tests;

public class GeometryTests
{
    private static IEnumerable<WingPanelShape> WingExtremes()
    {
        foreach (double span in new[] { WingPanelShape.MinSpan, WingPanelShape.MaxSpan })
        foreach (double tip in new[] { WingPanelShape.MinTipShare, 1.0 })
        foreach (double sweep in new[] { WingPanelShape.MinSweepDeg, WingPanelShape.MaxSweepDeg })
        foreach (double t in new[] { WingPanelShape.MinThickness, WingPanelShape.MaxThickness })
        foreach ((double a, double b) in new[] { (0.0, 0.0), (0.0, 1.0), (0.3, 0.7), (0.0, 0.5), (0.5, 1.0) })
        foreach (bool mirrored in new[] { false, true })
            yield return new WingPanelShape(span, 2.0, tip, sweep, t, 15, -20, mirrored, a, b, 0.45);
    }

    private static void AssertFits(IEnumerable<Piece> pieces, string what)
    {
        foreach (Piece p in pieces)
        {
            Assert.True(p.VertexCount <= Pools.Capacity(p.Pool), $"{what} {p.Name}: {p.VertexCount} vertices over {p.Pool} ({Pools.Capacity(p.Pool)})");
            Assert.True(p.Indices.Count * 2 <= Pools.IndexCapacity(p.Pool), $"{what} {p.Name}: {p.Indices.Count} indices, doubled, over {Pools.IndexCapacity(p.Pool)}");
            Assert.True(p.Indices.Count >= 3, $"{what} {p.Name}: no triangles");
            foreach (Vector3 v in p.Positions) Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z), $"{what} {p.Name}: non-finite vertex");
        }
    }

    [Fact]
    public void EveryWingFitsItsPools()
    {
        foreach (WingPanelShape s in WingExtremes()) AssertFits(WingPanel.Build(s), s.ToString());
    }

    [Fact]
    public void EverySurfaceGearAndLegFitsItsPools()
    {
        foreach (bool allMoving in new[] { false, true })
        foreach (double span in new[] { ControlSurfaceShape.MinSpan, ControlSurfaceShape.MaxSpan })
            AssertFits(ControlSurface.Build(new ControlSurfaceShape(span, 0.05, 0.05, 70, 0.24, AllMoving: allMoving)), "surface");
        foreach (int wheels in new[] { 1, 2 })
        foreach (Retract r in Enum.GetValues<Retract>())
        foreach (double len in new[] { 0.3, 6.0 })
        foreach (double d in new[] { 0.2, 2.0 })
            AssertFits(WheelGear.Build(new WheelGearShape(len, d, 0.8, wheels, 0.4, r)), $"gear {wheels} {r} {len} {d}");
        foreach (double len in new[] { 0.3, 8.0 })
        foreach (double dia in new[] { 0.03, 0.6 })
        foreach (double foot in new[] { 0.1, 2.0 })
            AssertFits(PogoLeg.Build(new PogoLegShape(len, dia, foot)), $"leg {len} {dia} {foot}");
    }

    [Fact]
    public void DefaultShapesAreTheDocumentedOnes()
    {
        // A record struct's new() would have been all zeros; these are classes so defaults apply.
        Assert.Equal(6.0, new WingPanelShape().Span);
        Assert.Equal(2.4, new PogoLegShape().Length);
        Assert.Equal(1.4, new WheelGearShape().StrutLength);
        Assert.Equal(2.0, new ControlSurfaceShape().Span);
    }

    /// <summary>KSA's 2-fold symmetry turns the copy 180 degrees about the fuselage axis (part X).</summary>
    private static Vector3 SymmetryCopy(Vector3 v) => Vector3.Transform(v, Rot.AboutX(MathF.PI));

    [Fact]
    public void AMirroredPanelTurnedBySymmetryIsTheTrueMirrorImage()
    {
        var right = new WingPanelShape(Span: 6, RootChord: 2.4, TipShare: 0.45, SweepDeg: 8, TwistDeg: 3, DihedralDeg: 5, SurfaceInner: 0.5, SurfaceOuter: 0.9);
        var left = right with { Mirrored = true };
        var r = WingPanel.Build(right).Single(p => p.Name == "Panel");
        var l = WingPanel.Build(left).Single(p => p.Name == "Panel");
        Assert.Equal(r.VertexCount, l.VertexCount);
        for (int i = 0; i < r.VertexCount; i++)
        {
            // The left copy, as placed, must be the right panel reflected across the XZ plane.
            Vector3 placed = SymmetryCopy(l.Positions[i]);
            Vector3 reflected = r.Positions[i] * new Vector3(1, -1, 1);
            Assert.True(Vector3.Distance(placed, reflected) < 1e-4f, $"vertex {i}: {placed} vs {reflected}");
        }
        // Dihedral survives: both tips are above their roots once placed.
        Assert.True(r.Bounds().Max.Z > 0.4f);
        Assert.True(l.Positions.Select(SymmetryCopy).Max(p => p.Z) > 0.4f);
    }

    [Fact]
    public void PositiveDeflectionMovesTheTrailingEdgeDownOnBothSides()
    {
        foreach (bool mirrored in new[] { false, true })
        {
            var s = new WingPanelShape(SurfaceInner: 0.4, SurfaceOuter: 0.9, Mirrored: mirrored);
            var pieces = WingPanel.Build(s);
            Piece flap = pieces.Single(p => p.Name == "Surface");
            PiecePose pose = WingPanel.Pose(s, pieces, 20)["Surface"];
            // The trailing-edge-most vertex, before and after, in the part frame then placed.
            int te = Enumerable.Range(0, flap.VertexCount).OrderBy(i => flap.Positions[i].X).First();
            Vector3 rest = flap.Origin + flap.Positions[te];
            Vector3 moved = pose.Position + Vector3.Transform(flap.Positions[te], pose.Rotation);
            if (mirrored) { rest = SymmetryCopy(rest); moved = SymmetryCopy(moved); }
            Assert.True(moved.Z < rest.Z - 0.05f, $"mirrored={mirrored}: trailing edge {rest.Z} -> {moved.Z}");
        }
    }

    [Fact]
    public void SeparateSurfaceDeflectsTrailingEdgeDownAndRespectsLimits()
    {
        var s = new ControlSurfaceShape(MaxUpDeg: 10, MaxDownDeg: 30);
        var pieces = ControlSurface.Build(s);
        Piece surf = pieces.Single(p => p.Name == "Surface");
        int te = Enumerable.Range(0, surf.VertexCount).OrderBy(i => surf.Positions[i].X).First();
        float Z(double deg)
        {
            PiecePose p = ControlSurface.Pose(s, pieces, deg)["Surface"];
            return (p.Position + Vector3.Transform(surf.Positions[te], p.Rotation)).Z;
        }
        Assert.True(Z(30) < Z(0));
        Assert.True(Z(-90) > Z(0));
        Assert.Equal(Z(-10), Z(-90), 4);
    }

    [Theory]
    [InlineData(Retract.Forward, 1, 0)]
    [InlineData(Retract.Backward, -1, 0)]
    [InlineData(Retract.SidePlusY, 0, 1)]
    [InlineData(Retract.SideMinusY, 0, -1)]
    public void GearRetractsTheWayItSays(Retract mode, int sx, int sy)
    {
        var s = new WheelGearShape(Retract: mode, FoldDeg: 90);
        var pieces = WheelGear.Build(s);
        Vector3 wheel = WheelGear.Pose(s, pieces, retract: 1.0)["Wheel"].Position;
        Vector3 down = WheelGear.Pose(s, pieces)["Wheel"].Position;
        Assert.True(down.Z < -1.0f);
        Assert.True(wheel.Z > down.Z + 1.0f, "stowed wheel is up");
        if (sx != 0) Assert.Equal(sx, Math.Sign(wheel.X));
        if (sy != 0) Assert.Equal(sy, Math.Sign(wheel.Y));
        // A mirrored unit swings to the other side.
        var m = s with { Mirrored = true };
        Vector3 mw = WheelGear.Pose(m, WheelGear.Build(m), retract: 1.0)["Wheel"].Position;
        Assert.True(Vector3.Distance(mw, wheel * new Vector3(1, -1, 1)) < 1e-4f);
    }

    [Fact]
    public void CompressionPushesTheWheelUpAndStopsAtTheTravel()
    {
        var s = new WheelGearShape();
        var pieces = WheelGear.Build(s);
        float z0 = WheelGear.Pose(s, pieces)["Wheel"].Position.Z;
        float z1 = WheelGear.Pose(s, pieces, compression: 99)["Wheel"].Position.Z;
        Assert.Equal(s.Travel, z1 - z0, 4);
        Assert.True(s.Travel > 0.1f);
    }

    [Fact]
    public void PogoLegDeploysDownAndOutAndStowsUpAlongTheWall()
    {
        var s = new PogoLegShape(Length: 2.4, SplayDeg: 20, FoldDeg: 150);
        var pieces = PogoLeg.Build(s);
        Vector3 deployed = PogoLeg.Pose(s, pieces)["Foot"].Position;
        Vector3 stowed = PogoLeg.Pose(s, pieces, fold: 1.0)["Foot"].Position;
        Assert.True(deployed.X < -1.5f, "foot below the hinge (toward -X, the ground)");
        Assert.True(deployed.Z < s.Hinge.Z - 0.5f, "splayed out, away from the wall (-Z)");
        Assert.True(stowed.X > 1.5f, "stowed foot points up the craft");
        Assert.True(MathF.Abs(stowed.Z - s.Hinge.Z) < 0.5f, "stowed leg lies along the wall");
    }

    [Fact]
    public void SnappedSurfaceSitsBehindTheTrailingEdge()
    {
        var wing = new WingPanelShape(Span: 2, RootChord: 1.2, TipShare: 0.6, SweepDeg: 18, Thickness: 0.1);
        var (shape, at, _) = ControlSurface.SnapToTrailingEdge(wing, 0.0, 1.0);
        Vector3 te = wing.Place(0.0, 1.0, 0.0);
        Assert.True(at.X < te.X, "surface hinge behind the trailing edge");
        Assert.True(te.X - at.X < 0.1f, "but close to it");
        Assert.Equal(2.0, shape.Span, 2);
    }
}
