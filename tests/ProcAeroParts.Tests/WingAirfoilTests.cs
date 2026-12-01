using ProcAeroParts.Geometry;
using Xunit;

namespace ProcAeroParts.Tests;

public class WingAirfoilTests
{
    [Fact]
    public void Naca2412MeanLineMatchesTheReport()
    {
        var cam = new Airfoil.Camber(0.02, 0.4);
        Assert.Equal(0.02, cam.Z(0.4), 9);          // greatest camber, at 40% chord
        Assert.Equal(0.0, cam.Z(0.0), 9);
        Assert.Equal(0.0, cam.Z(1.0), 9);
        Assert.Equal(0.0, cam.Slope(0.4), 9);
        var (zero, moment) = cam.ThinAirfoil();
        // Thin-airfoil theory for NACA 2412: zero lift at -2.08 deg, cm about the quarter chord -0.053.
        Assert.InRange(zero * 180.0 / Math.PI, -2.12, -2.04);
        Assert.InRange(moment, -0.055, -0.051);
    }

    [Fact]
    public void NoCamberIsTheSymmetricSectionAsBefore()
    {
        var plain = Airfoil.Full(0.12, 20);
        var same = Airfoil.Full(0.12, 20, new Airfoil.Camber(0.0, 0.4));
        Assert.Equal(plain, same);
        Assert.Equal((0.0, 0.0), default(Airfoil.Camber).ThinAirfoil());
    }

    [Fact]
    public void ACamberedSectionIsTheSymmetricOneLiftedByTheMeanLine()
    {
        var cam = new Airfoil.Camber(0.04, 0.4);
        var plain = Airfoil.Full(0.15, 20);
        var bent = Airfoil.Full(0.15, 20, cam);
        for (int i = 0; i < plain.Length; i++)
        {
            Assert.Equal(plain[i].X, bent[i].X, 12);
            Assert.Equal(plain[i].Z + cam.Z(plain[i].X), bent[i].Z, 12);
        }
    }

    [Fact]
    public void TheMovingNoseStaysRoundAboutTheHingeOnACamberedSection()
    {
        var cam = new Airfoil.Camber(0.06, 0.3);
        var h = Airfoil.HingeAt(0.25, 0.12, cam);
        Assert.Equal(cam.Z(0.75), h.Z, 12);
        // Every cove arc point is the cove radius from the hinge; the moving nose's are the nose radius.
        var cove = Airfoil.FixedWithCove(0.12, h, WingPanel.CovePoints, WingPanel.CoveArc, cam);
        for (int k = 0; k < WingPanel.CoveArc; k++)
        {
            var p = cove[WingPanel.CovePoints + 1 + k];
            Assert.Equal(h.CoveRadius, Math.Sqrt((p.X - h.X) * (p.X - h.X) + (p.Z - h.Z) * (p.Z - h.Z)), 9);
        }
        var moving = Airfoil.Moving(0.12, h, WingPanel.MovingPoints, WingPanel.MovingNose, cam);
        Assert.Equal(h.NoseRadius, Math.Sqrt((moving[0].X - h.X) * (moving[0].X - h.X) + (moving[0].Z - h.Z) * (moving[0].Z - h.Z)), 9);
    }

    [Theory]
    [InlineData("2412", 0.02, 0.4, 0.12)]
    [InlineData("NACA 4415", 0.04, 0.4, 0.15)]
    [InlineData("0009", 0.0, 0.4, 0.09)]
    [InlineData("6321", 0.06, 0.3, 0.21)]
    public void ANacaNameSetsTheSectionAndReadsBack(string code, double camber, double pos, double t)
    {
        var s = new WingPanelShape().WithNaca(code);
        Assert.NotNull(s);
        Assert.Equal(camber, s!.Camber, 9);
        Assert.Equal(pos, s.CamberPos, 9);
        Assert.Equal(t, s.Thickness, 9);
        Assert.Equal(code.Replace("NACA ", ""), s.Naca);
        Assert.Null(new WingPanelShape().WithNaca("abcd"));
    }

    [Fact]
    public void TheCodecFitsItsBitsAndKeepsAnUnshapedPartAtTheDefault()
    {
        Assert.True(WingCodec.BitsUsed <= 99, $"{WingCodec.BitsUsed} bits");
        var (shape, _, shaped) = WingCodec.Decode(1.0, 1.0, 1.0);
        Assert.False(shaped);
        Assert.Equal(new WingPanelShape(), shape);
    }

    [Fact]
    public void EveryShapeComesBackFromItsScaleOnItsStep()
    {
        var rng = new Random(7);
        double R(double a, double b) => a + (b - a) * rng.NextDouble();
        for (int i = 0; i < 2000; i++)
        {
            var s = new WingPanelShape(
                R(0.5, 60), R(0.2, 30), R(0.02, 1), R(-30, 70), R(0.04, 0.24), R(-15, 15), R(-20, 20), rng.Next(2) == 1,
                R(0, 1), R(0, 1), R(0.10, 0.45), R(0, 37.5), R(0, 0.09), R(0.1, 0.8));
            int roles = rng.Next(256);
            var (x, y, z) = WingCodec.Encode(s, roles);
            // Each axis within 1% of 1, so the part renders at its true size.
            Assert.InRange(x, 1.0, 1.01); Assert.InRange(y, 1.0, 1.01); Assert.InRange(z, 1.0, 1.01);
            // Through text, as a craft file would carry it.
            double Text(double v) => double.Parse(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
            var (back, rolesBack, shaped) = WingCodec.Decode(Text(x), Text(y), Text(z));
            Assert.True(shaped);
            Assert.Equal(roles, rolesBack);
            WingPanelShape c = s.Clamped();
            Assert.Equal(c.Mirrored, back.Mirrored);
            Assert.InRange(Math.Abs(back.Span - c.Span), 0, 0.0101);
            Assert.InRange(Math.Abs(back.RootChord - c.RootChord), 0, 0.0101);
            Assert.InRange(Math.Abs(back.TipShare - c.TipShare), 0, 0.00501);
            Assert.InRange(Math.Abs(back.SweepDeg - c.SweepDeg), 0, 0.2501);
            Assert.InRange(Math.Abs(back.Thickness - c.Thickness), 0, 0.00251);
            Assert.InRange(Math.Abs(back.TwistDeg - c.TwistDeg), 0, 0.2501);
            Assert.InRange(Math.Abs(back.DihedralDeg - c.DihedralDeg), 0, 0.2501);
            Assert.InRange(Math.Abs(back.SurfaceInner - c.SurfaceInner), 0, 0.0101);
            Assert.InRange(Math.Abs(back.SurfaceOuter - c.SurfaceOuter), 0, 0.0101);
            Assert.InRange(Math.Abs(back.SurfaceChordShare - c.SurfaceChordShare), 0, 0.00501);
            Assert.InRange(Math.Abs(back.SurfaceMaxDeflectionDeg - c.SurfaceMaxDeflectionDeg), 0, 1.2501);
            Assert.InRange(Math.Abs(back.Camber - c.Camber), 0, 0.00501);
            Assert.InRange(Math.Abs(back.CamberPos - c.CamberPos), 0, 0.0501);
            // Snapped once, a shape is a fixed point: saving and loading never drifts it.
            var again = WingCodec.Decode(WingCodec.Encode(back, roles).X, WingCodec.Encode(back, roles).Y, WingCodec.Encode(back, roles).Z).Shape;
            Assert.Equal(WingCodec.Snap(back), WingCodec.Snap(again));
        }
    }

    [Fact]
    public void AScaleRoundedToFourDecimalsReadsAsALostShapeNotAsNoise()
    {
        // What KSA 5901's save writer did to a shaped wing in the owner's autosave of 2026-11-23.
        var (shape, _, shaped) = WingCodec.Decode(1.0015, 1.0, 1.0008);
        Assert.False(shaped);
        Assert.Equal(new WingPanelShape(), shape);
        Assert.True(WingCodec.LooksRounded(1.0015, 1.0001, 1.0008));
        // A real shape is in the band the save hook lets through, and is not taken for a rounded one.
        var (x, y, z) = WingCodec.Encode(new WingPanelShape(Span: 7.3, DihedralDeg: 4).WithNaca("2412")!);
        Assert.False(WingCodec.LooksRounded(x, y, z));
        Assert.True(WingCodec.InBand(x));
        Assert.False(WingCodec.InBand(1.0));
        Assert.False(WingCodec.InBand(1.02));
        Assert.False(WingCodec.InBand(0.7687));
    }

    [Fact]
    public void ACamberedPanelWithASurfaceBuildsAndItsHingeIsOnTheMeanLine()
    {
        var s = new WingPanelShape(SurfaceInner: 0.5, SurfaceOuter: 0.9).WithNaca("4412")!;
        var pieces = WingPanel.Build(s);
        Assert.Equal(2, pieces.Count);
        var flap = pieces.Single(p => p.Name == "Surface");
        // The hinge is above the chord line by the mean line's height there (positive camber, z up).
        Assert.True(flap.Origin.Z > 0f, $"hinge z {flap.Origin.Z}");
    }
}
