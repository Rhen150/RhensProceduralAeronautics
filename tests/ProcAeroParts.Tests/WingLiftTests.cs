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
}
