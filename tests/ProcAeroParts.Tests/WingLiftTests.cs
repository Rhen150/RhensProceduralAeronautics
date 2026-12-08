using ProcAeroParts.Geometry;
using ProcAeroParts.Physics;
using Xunit;

namespace ProcAeroParts.Tests;

public class WingLiftTests
{
    private const float Deg = MathF.PI / 180f;

    private static WingSection Plain(string naca = "0012", double span = 6, double chord = 1.5, double tip = 1.0) =>
        WingSection.From(new WingPanelShape(Span: span, RootChord: chord, TipShare: tip, SweepDeg: 0).WithNaca(naca)!);

    [Fact]
    public void AnAspectRatioEightWingLiftsAboutFivePerRadian()
    {
        WingSection w = Plain();                       // 6 m x 1.5 m panel: the pair is 12 m span, aspect ratio 8
        Assert.Equal(8f, w.AspectRatio, 3);
        Assert.InRange(WingLift.Slope(w, 0.1f), 4.7f, 5.1f);      // Helmbold: 2 pi 8 / (2 + sqrt(68)) = 4.90
        // A stubby wing lifts less for the same angle.
        Assert.True(WingLift.Slope(Plain(span: 2, chord: 2), 0.1f) < 3.2f);
    }

    [Fact]
    public void ASymmetricSectionMakesNoLiftAtZeroAngleAndACamberedOneDoes()
    {
        Assert.Equal(0f, WingLift.At(Plain("0012"), 0f, 0f, 0.2f).Lift, 5);
        var c = WingLift.At(Plain("2412"), 0f, 0f, 0.2f);
        Assert.InRange(c.Lift, 0.12f, 0.22f);          // 2.08 deg of zero-lift angle times the slope
        Assert.True(c.Moment < -0.04f);                // nose down
        Assert.True(WingLift.At(Plain("4412"), 0f, 0f, 0.2f).Lift > 1.8f * c.Lift);
    }

    [Fact]
    public void LiftRisesWithAngleThenStallsAndDragJumps()
    {
        WingSection w = Plain();
        float last = 0f;
        for (int deg = 1; deg <= 12; deg++)
        {
            float cl = WingLift.At(w, deg * Deg, 0f, 0.2f).Lift;
            Assert.True(cl > last, $"lift fell at {deg} deg");
            last = cl;
        }
        float peak = Enumerable.Range(0, 40).Max(d => WingLift.At(w, d * Deg, 0f, 0.2f).Lift);
        Assert.InRange(peak, 1.1f, 1.3f);
        Assert.True(WingLift.At(w, 30 * Deg, 0f, 0.2f).Lift < 0.9f * peak);
        Assert.True(WingLift.At(w, 30 * Deg, 0f, 0.2f).Drag > 10f * WingLift.At(w, 4 * Deg, 0f, 0.2f).Drag);
        // The same downward, mirrored, for a symmetric section.
        Assert.Equal(-WingLift.At(w, 6 * Deg, 0f, 0.2f).Lift, WingLift.At(w, -6 * Deg, 0f, 0.2f).Lift, 4);
    }

    [Fact]
    public void ASurfaceDownAddsLiftWhereTheSurfaceIsAndUpTakesItAway()
    {
        var wing = WingSection.From(new WingPanelShape(Span: 6, RootChord: 1.5, TipShare: 1, SweepDeg: 0, SurfaceInner: 0.5, SurfaceOuter: 1.0, SurfaceChordShare: 0.25));
        Assert.InRange(wing.SurfaceShare, 0.49f, 0.51f);
        Assert.InRange(wing.SurfaceEffect, 0.55f, 0.65f);       // tau for a quarter-chord flap is about 0.6
        var down = WingLift.At(wing, 2 * Deg, 20 * Deg, 0.2f);
        var none = WingLift.At(wing, 2 * Deg, 0f, 0.2f);
        var up = WingLift.At(wing, 2 * Deg, -20 * Deg, 0.2f);
        Assert.True(down.SurfaceLift > 0.3f && up.SurfaceLift < -0.3f, $"{down.SurfaceLift} {up.SurfaceLift}");
        Assert.Equal(none.Lift, down.Lift, 3);                  // the rest of the wing's lift is unchanged before the stall
        Assert.True(down.Drag > none.Drag);
        // A wing with no surface ignores the command.
        Assert.Equal(0f, WingLift.At(Plain(), 2 * Deg, 20 * Deg, 0.2f).SurfaceLift);
    }

    [Fact]
    public void InducedDragFollowsLiftSquaredOverAspectRatio()
    {
        WingSection w = Plain();
        var c = WingLift.At(w, 6 * Deg, 0f, 0.2f);
        float induced = c.Lift * c.Lift / (MathF.PI * WingLift.SpanEfficiency * w.AspectRatio);
        Assert.InRange(c.Drag - induced, 0.006f, 0.012f);       // what is left is profile drag
    }

    [Fact]
    public void TheSlopeHasNoStepThroughTheSpeedOfSound()
    {
        WingSection w = Plain();
        float last = WingLift.Slope(w, 0f);
        for (float m = 0.02f; m <= 3f; m += 0.02f)
        {
            float a = WingLift.Slope(w, m);
            Assert.True(MathF.Abs(a - last) < 0.25f, $"step of {a - last} at Mach {m}");
            last = a;
        }
        Assert.InRange(WingLift.Slope(w, 2f), 2.2f, 2.4f);      // 4 / sqrt(3)
        Assert.True(WingLift.At(w, 3 * Deg, 0f, 2f).Drag > WingLift.At(w, 3 * Deg, 0f, 0.5f).Drag);
    }

    /// <summary>
    /// The editor's CRAFT tab (WingPanelUi.Craft) gives the stall speed ahead of flight. SimplePassenger (docs/parts/19,
    /// 2026-12-01): 18.9 t on about 55 m2 of lifting wing, at the Kilimanjaro runway (air density about 0.82). With
    /// NACA 0005 wings (greatest lift 0.85) the stall was about 98 m/s, which is why it could not take off.
    /// </summary>
    [Fact]
    public void TheStallSpeedIsWhereTheWingsCarryTheWeight()
    {
        WingSection thin = Plain("0005"), cambered = Plain("2412");
        Assert.Equal(0.85f, thin.MaxLift, 2);
        Assert.Equal(1.36f, cambered.MaxLift, 2);
        double v0005 = WingLift.StallSpeed(18_900, 0.82, 55 * thin.MaxLift);
        Assert.InRange(v0005, 96.0, 100.0);
        // the same wings with a 2412 section stall a fifth slower: the square root of 0.85 / 1.36
        Assert.InRange(WingLift.StallSpeed(18_900, 0.82, 55 * cambered.MaxLift) / v0005, 0.78, 0.80);
        // thicker air at sea level, lower speed; no wing or no air, no figure
        Assert.True(WingLift.StallSpeed(18_900, 1.225, 55 * thin.MaxLift) < 0.85 * v0005);
        Assert.True(double.IsNaN(WingLift.StallSpeed(18_900, 0.82, 0)));
        Assert.True(double.IsNaN(WingLift.StallSpeed(18_900, 0.0, 55)));
    }

    // ---- the load along the span (WingLoad.Schrenk) ------------------------------------------------------------------

    private static WingPanelShape Shape(double span, double chord, double tip) => new(Span: span, RootChord: chord, TipShare: tip, SweepDeg: 0);

    private static double Lifted(WingPanelShape s, float[] load)
    {
        double sum = 0;
        for (int k = 0; k < load.Length; k++)
            sum += load[k] * 0.5 * (s.ChordAt((double)k / load.Length) + s.ChordAt((k + 1.0) / load.Length)) * s.Span / load.Length;
        return sum;
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.45)]
    [InlineData(0.1)]
    public void TheLoadAlongTheSpanMovesLiftAndMakesNone(double tip)
    {
        WingPanelShape s = Shape(8, 2, tip).Clamped();
        float[] load = WingLoad.Schrenk(new[] { s }, 24, out float aspect)[0];
        double area = 0.5 * (s.RootChord + s.TipChord) * s.Span;
        Assert.Equal(area, Lifted(s, load), 3);
        Assert.Equal(WingSection.From(s).AspectRatio, aspect, 3);
    }

    [Fact]
    public void ARectangularWingsLiftFallsFromTheRootToTheTip()
    {
        float[] load = WingLoad.Schrenk(new[] { Shape(8, 2, 1.0) }, 24, out _)[0];
        Assert.InRange(load[0], 1.10f, 1.16f);         // 1/2 (1 + 4 / pi) = 1.137 at the root
        Assert.InRange(load[^1], 0.5f, 0.66f);         // toward a half at the tip
        for (int k = 1; k < load.Length; k++) Assert.True(load[k] < load[k - 1]);
    }

    [Fact]
    public void AWingTaperedToNearAHalfIsLoadedNearlyEvenlyAndASharpOneHardestOutboard()
    {
        float[] even = WingLoad.Schrenk(new[] { Shape(8, 2, 0.45) }, 24, out _)[0];
        for (int k = 0; k < 20; k++) Assert.InRange(even[k], 0.93f, 1.08f);        // within a few percent to 5/6 of the span
        // Tapered to a fifth, each square metre works hardest well out along the span: where such a wing stalls first.
        float[] sharp = WingLoad.Schrenk(new[] { Shape(8, 2, 0.2) }, 24, out _)[0];
        int most = Array.IndexOf(sharp, sharp.Max());
        Assert.InRange(most, 14, 22);
        Assert.True(sharp[most] > 1.12f && sharp[0] < 0.95f);
    }

    [Fact]
    public void ALessTaperedWingCarriesMoreOfItsLiftOutboard()
    {
        // the lift on the outer third of the span, as a share of the whole wing's
        static double Outer(WingPanelShape s)
        {
            s = s.Clamped();
            float[] load = WingLoad.Schrenk(new[] { s }, 24, out _)[0];
            double outer = 0, all = 0;
            for (int k = 0; k < 24; k++)
            {
                double lift = load[k] * 0.5 * (s.ChordAt(k / 24.0) + s.ChordAt((k + 1) / 24.0));
                all += lift;
                if (k >= 16) outer += lift;
            }
            return outer / all;
        }
        // (a tip wider than the root, which would carry more still, is not a shape the panel has: WingPanelShape.MaxTipShare is 1)
        double sharp = Outer(Shape(8, 2, 0.2)), tapered = Outer(Shape(8, 2, 0.45)), rectangular = Outer(Shape(8, 2, 1.0));
        Assert.True(sharp < tapered && tapered < rectangular);
        Assert.InRange(tapered, 0.18, 0.26);
        Assert.InRange(rectangular, 0.24, 0.31);
    }

    [Fact]
    public void TwoPanelsEndToEndAreLoadedAsTheOneWingTheyMake()
    {
        // a rectangular 8 m wing, and the same wing built of two 4 m panels: the same load at the same places, and no
        // fall at the joint
        float[] one = WingLoad.Schrenk(new[] { Shape(8, 2, 1.0) }, 24, out float aspectOne)[0];
        float[][] two = WingLoad.Schrenk(new[] { Shape(4, 2, 1.0), Shape(4, 2, 1.0) }, 12, out float aspectTwo);
        Assert.Equal(aspectOne, aspectTwo, 3);
        for (int k = 0; k < 12; k++) { Assert.Equal(one[k], two[0][k], 3); Assert.Equal(one[12 + k], two[1][k], 3); }
        Assert.True(two[0][^1] > 0.95f);               // the inner panel's last strip, at the joint: no tip there
        // a lone 4 m panel would have its own tip there
        Assert.True(WingLoad.Schrenk(new[] { Shape(4, 2, 1.0) }, 12, out float alone)[0][^1] < 0.7f);
        Assert.Equal(aspectOne / 2f, alone, 3);
    }

    [Fact]
    public void AHeavilyLoadedStripStallsAtASmallerAngleAndTheLoadGoesOutWithTheSpeedOfSound()
    {
        WingSection whole = Plain(), strip = whole with { Load = 1.137f }, tip = whole with { Load = 0.6f };
        Assert.Equal(1.137f * WingLift.Slope(whole, 0.3f), WingLift.Slope(strip, 0.3f), 3);
        float at = 12f * Deg;
        Assert.True(WingLift.At(strip, at, 0f, 0.3f).Lift > WingLift.At(tip, at, 0f, 0.3f).Lift);
        // the root strip reaches its greatest lift 1.137 times sooner
        float stallWhole = whole.MaxLift / WingLift.Slope(whole, 0.3f), stallStrip = strip.MaxLift / WingLift.Slope(strip, 0.3f);
        Assert.Equal(stallWhole / 1.137f, stallStrip, 3);
        // supersonic, a wing's lift goes with its chord: no spread
        Assert.Equal(WingLift.Slope(whole, 1.5f), WingLift.Slope(tip, 1.5f), 4);
    }
}
