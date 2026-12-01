using System.Numerics;
using ProcAeroParts.Geometry;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>
/// The wing's unwrap onto its own sheet (WingSkin, tools/wing_skin.py). What the painter relies on:
/// where each chart lies, that no triangle is stretched from one chart into another, that the sheet
/// is not mirrored on either surface, and that the layout is the same at every size.
/// </summary>
public class WingSkinTests
{
    private enum Region { Panel, Surface, Edge, None }

    private static Region Of(Vector2 uv)
    {
        const float e = 1e-5f;
        if (uv.X < WingSkin.U0 - e || uv.X > WingSkin.U1 + e) return Region.None;
        if (uv.Y >= WingSkin.PanelV0 - e && uv.Y <= WingSkin.PanelV1 + e) return Region.Panel;
        if (uv.Y >= WingSkin.SurfaceV0 - e && uv.Y <= WingSkin.SurfaceV1 + e) return Region.Surface;
        if (uv.Y >= WingSkin.EdgeV0 - e && uv.Y <= WingSkin.EdgeV1 + e) return Region.Edge;
        return Region.None;
    }

    private static IEnumerable<WingPanelShape> Shapes()
    {
        yield return new WingPanelShape();
        yield return new WingPanelShape(Span: 6, RootChord: 2.4, TipShare: 0.45, SweepDeg: 8, DihedralDeg: 4, SurfaceInner: 0.55, SurfaceOuter: 0.95);
        yield return new WingPanelShape(Span: 7, RootChord: 2.8, TipShare: 0.4, SweepDeg: 4, TwistDeg: 3, DihedralDeg: 6, SurfaceInner: 0.0, SurfaceOuter: 0.45, SurfaceChordShare: 0.3);
        yield return new WingPanelShape(Span: 4.5, RootChord: 7.0, TipShare: 0.06, SweepDeg: 55, Thickness: 0.06, SurfaceInner: 0.1, SurfaceOuter: 0.8, SurfaceChordShare: 0.18);
        yield return new WingPanelShape(Span: 5, RootChord: 1.6, TipShare: 1.0, SweepDeg: 0, Thickness: 0.18, Camber: 0.04, SurfaceInner: 0.0, SurfaceOuter: 1.0);
        yield return new WingPanelShape(Span: 60, RootChord: 30, TipShare: 0.02, SweepDeg: 70, Thickness: 0.04, SurfaceInner: 0.3, SurfaceOuter: 0.7);
        yield return new WingPanelShape(Span: 0.5, RootChord: 0.2, TipShare: 1.0, SweepDeg: -30, Thickness: 0.24, Camber: 0.09, CamberPos: 0.8, SurfaceInner: 0.2, SurfaceOuter: 0.9, SurfaceChordShare: 0.45);
    }

    [Fact]
    public void TheSheetsLayoutIsWhatThePainterWasToldItIs()
    {
        // tools/wing_skin.py carries the same numbers.
        Assert.Equal(0.005f, WingSkin.U0); Assert.Equal(0.995f, WingSkin.U1);
        Assert.Equal(0.005f, WingSkin.PanelV0); Assert.Equal(0.685f, WingSkin.PanelV1);
        Assert.Equal(0.705f, WingSkin.SurfaceV0); Assert.Equal(0.955f, WingSkin.SurfaceV1);
        Assert.Equal(0.965f, WingSkin.EdgeV0); Assert.Equal(0.995f, WingSkin.EdgeV1);
    }

    [Fact]
    public void EveryVertexLiesInAChartAndNoTriangleIsStretchedFromOneIntoAnother()
    {
        foreach (WingPanelShape s in Shapes())
        foreach (Piece p in WingPanel.Build(s))
        {
            for (int i = 0; i < p.VertexCount; i++)
                Assert.True(Of(p.Uvs[i]) != Region.None, $"{s} {p.Name}: vertex {i} at {p.Uvs[i]} is in no chart");
            for (int i = 0; i < p.Indices.Count; i += 3)
            {
                Region a = Of(p.Uvs[p.Indices[i]]), b = Of(p.Uvs[p.Indices[i + 1]]), c = Of(p.Uvs[p.Indices[i + 2]]);
                Assert.True(a == b && b == c, $"{s} {p.Name}: a triangle runs from {a} to {b} to {c}");
                // The moving surface owns its chart; the panel never draws into it.
                Assert.True(a == Region.Edge || a == (p.Name == "Surface" ? Region.Surface : Region.Panel), $"{s} {p.Name}: a triangle in {a}");
            }
        }
    }

    [Fact]
    public void NoTriangleIsFoldedToALineOnTheSheet()
    {
        // KSA's shader builds the surface frame from the UVs' slopes: a collapsed triangle speckles.
        foreach (WingPanelShape s in Shapes())
        foreach (Piece p in WingPanel.Build(s))
            for (int i = 0; i < p.Indices.Count; i += 3)
            {
                Vector2 a = p.Uvs[p.Indices[i]], b = p.Uvs[p.Indices[i + 1]], c = p.Uvs[p.Indices[i + 2]];
                float area = MathF.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X));
                Assert.True(area > 1e-9f, $"{s} {p.Name}: triangle {i / 3} has no area on the sheet ({a}, {b}, {c})");
            }
    }

    [Fact]
    public void TheUpperSurfaceIsTheChartsTopHalfAndTheLowerItsBottomHalf()
    {
        var s = new WingPanelShape(Span: 6, RootChord: 2.4, TipShare: 0.45, SweepDeg: 8, SurfaceInner: 0.5, SurfaceOuter: 0.9);
        foreach (Piece p in WingPanel.Build(s))
        {
            (float v0, float v1) = p.Name == "Surface" ? (WingSkin.SurfaceV0, WingSkin.SurfaceV1) : (WingSkin.PanelV0, WingSkin.PanelV1);
            float mid = (v0 + v1) / 2f;
            int seen = 0;
            for (int i = 0; i < p.VertexCount; i++)
            {
                if (Of(p.Uvs[i]) == Region.Edge || MathF.Abs(p.Normals[i].Z) < 0.5f) continue;
                seen++;
                if (p.Normals[i].Z > 0) Assert.True(p.Uvs[i].Y <= mid + 1e-5f, $"{p.Name}: an upper vertex at v {p.Uvs[i].Y}");
                else Assert.True(p.Uvs[i].Y >= mid - 1e-5f, $"{p.Name}: a lower vertex at v {p.Uvs[i].Y}");
            }
            Assert.True(seen > 20, $"{p.Name}: only {seen} vertices looked at");
        }
    }

    [Fact]
    public void SeenFromOutsideTheSheetIsNotMirroredOnEitherSurface()
    {
        // A triangle wound counter-clockwise seen from outside must be counter-clockwise on the sheet
        // too, with the sheet held the way a picture is (v up is the image's up). Baked parts are so.
        var s = new WingPanelShape(Span: 6, RootChord: 2.4, TipShare: 0.45, SweepDeg: 8, SurfaceInner: 0.5, SurfaceOuter: 0.9);
        foreach (Piece p in WingPanel.Build(s))
        {
            int right = 0, wrong = 0;
            for (int i = 0; i < p.Indices.Count; i += 3)
            {
                Vector2 a = p.Uvs[p.Indices[i]], b = p.Uvs[p.Indices[i + 1]], c = p.Uvs[p.Indices[i + 2]];
                if (Of(a) == Region.Edge) continue;
                float area = (b.X - a.X) * -(c.Y - a.Y) - -(b.Y - a.Y) * (c.X - a.X);
                if (area > 0) right++; else wrong++;
            }
            Assert.True(right > 20 && wrong == 0, $"{p.Name}: {right} triangles the right way round on the sheet, {wrong} mirrored");
        }
    }

    [Fact]
    public void TheLayoutIsTheSameAtEverySize()
    {
        var small = new WingPanelShape(Span: 2, RootChord: 1, SurfaceInner: 0.3, SurfaceOuter: 0.8);
        var big = small with { Span = 40, RootChord = 12 };
        var a = WingPanel.Build(small);
        var b = WingPanel.Build(big);
        for (int k = 0; k < a.Count; k++)
        {
            Assert.Equal(a[k].VertexCount, b[k].VertexCount);
            Assert.Equal(a[k].Indices.Count, b[k].Indices.Count);
            for (int i = 0; i < a[k].VertexCount; i++)
                Assert.True(Vector2.Distance(a[k].Uvs[i], b[k].Uvs[i]) < 1e-5f, $"{a[k].Name} vertex {i}: {a[k].Uvs[i]} against {b[k].Uvs[i]}");
        }
    }

    [Fact]
    public void ALineAtAChordShareStaysAtThatShareAlongTheSpan()
    {
        // The reason for an unwrap in shares: on a tapered, swept panel the leading edge is one row of the sheet.
        var s = new WingPanelShape(Span: 8, RootChord: 4, TipShare: 0.2, SweepDeg: 40);
        Piece p = WingPanel.Build(s).Single(x => x.Name == "Panel");
        float lead = (WingSkin.PanelV0 + WingSkin.PanelV1) / 2f;
        for (int i = 0; i < p.VertexCount; i++)
        {
            if (Of(p.Uvs[i]) != Region.Panel || MathF.Abs(p.Uvs[i].Y - lead) > 1e-5f) continue;
            double eta = p.Positions[i].Y / s.Span;
            Assert.True(Math.Abs(p.Positions[i].X - s.LeadingEdgeAt(eta)) < 1e-4, $"vertex {i} on the leading-edge row is not on the leading edge");
        }
    }
}
