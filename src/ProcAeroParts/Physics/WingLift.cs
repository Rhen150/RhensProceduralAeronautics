using ProcAeroParts.Geometry;

namespace ProcAeroParts.Physics;

/// <summary>
/// What a wing panel's shape gives the flight model (SPEC 6): its area and proportions, the section's
/// own numbers from its NACA digits, and how much of it the built-in control surface covers.
/// </summary>
/// <param name="Area">Planform area of the panel, m2.</param>
/// <param name="MeanChord">Mean aerodynamic chord, m.</param>
/// <param name="MeanStation">Span share where the mean chord sits.</param>
/// <param name="AspectRatio">Of the pair this panel is half of: 2 span2 / area.</param>
/// <param name="ZeroLiftRad">Angle of zero lift from the camber, radians (negative for positive camber).</param>
/// <param name="MomentCoeff">Pitching moment coefficient about the quarter chord from the camber.</param>
/// <param name="MaxLift">Greatest lift coefficient before the stall.</param>
/// <param name="SurfaceShare">Share of the panel's area the control surface spans (0 with none).</param>
/// <param name="SurfaceEffect">Thin-airfoil flap effectiveness tau for the surface's chord share.</param>
public sealed record WingSection(float Area, float MeanChord, float MeanStation, float AspectRatio, float SweepRad, float Thickness,
    float ZeroLiftRad, float MomentCoeff, float MaxLift, float SurfaceShare, float SurfaceEffect, float SurfaceStation, float SurfaceMaxRad)
{
    /// <summary>
    /// For one strip of a wing: how much of the wing's lift slope the strip has, by where it is along the span
    /// (WingLoad.Schrenk). 1 for a whole panel and for a strip flown without the rule. Under Mach 0.85 only.
    /// </summary>
    public float Load { get; init; } = 1f;

    public static WingSection From(WingPanelShape shape)
    {
        WingPanelShape s = shape.Clamped();
        double taper = s.TipShare;
        double area = 0.5 * (s.RootChord + s.TipChord) * s.Span;
        double mac = 2.0 / 3.0 * s.RootChord * (1.0 + taper + taper * taper) / (1.0 + taper);
        double station = (1.0 + 2.0 * taper) / (3.0 * (1.0 + taper));
        var (zero, moment) = s.MeanLine.ThinAirfoil();
        double share = 0.0, tau = 0.0, mid = 0.5;
        if (s.HasSurface)
        {
            mid = 0.5 * (s.SurfaceInner + s.SurfaceOuter);
            share = s.ChordAt(mid) * (s.SurfaceOuter - s.SurfaceInner) * s.Span / area;
            // Thin-airfoil flap effectiveness: tau = 1 - (theta - sin theta) / pi, cos theta = 2 cf/c - 1.
            double theta = Math.Acos(Math.Clamp(2.0 * s.SurfaceChordShare - 1.0, -1.0, 1.0));
            tau = 1.0 - (theta - Math.Sin(theta)) / Math.PI;
        }
        // A 12 % section stalls near CL 1.2; thin ones sooner, camber later.
        double maxLift = 0.6 + 5.0 * s.Thickness + 8.0 * s.Camber;
        return new WingSection((float)area, (float)mac, (float)station, (float)(2.0 * s.Span * s.Span / area), (float)(s.SweepDeg * Math.PI / 180.0),
            (float)s.Thickness, (float)zero, (float)moment, (float)maxLift, (float)share, (float)tau, (float)mid,
            (float)(s.SurfaceMaxDeflectionDeg * Math.PI / 180.0));
    }
}

/// <summary>
/// How a wing's lift is spread along its span: Schrenk's rule (NACA TM 948, 1940). Game-free.
///
/// Without it every strip of a wing has the whole wing's lift slope, so a strip lifts by its area alone and the tip
/// strip lifts as hard for its size as the root. A real wing's lift falls to nothing at the tip, where the air under it
/// goes round the end to the top, and how it falls depends on the planform. Schrenk: the load along the span lies
/// halfway between the wing's own chord and the chord of an ellipse of the same area and span. So
///
///     a strip's share = 1/2 (1 + ellipse chord there / the wing's chord there),
///     ellipse chord = 4 S / (pi L) x sqrt(1 - eta^2),
///
/// with S the area and L the length from the root to the tip, and eta the strip's place between them. A rectangular
/// wing's root strips get 1.14 and its tip strips fall toward 0.5; a wing tapered to about 0.45 is within a few percent
/// of 1 nearly to the tip, which is why wings are tapered; a wing wider at the tip carries more of its lift outboard
/// though each square metre out there works less hard. The shares are scaled so that the whole wing lifts what it did:
/// the rule moves lift along the span and makes none.
///
/// What it changes in flight: a strip with a share over 1 reaches its greatest lift coefficient at a smaller angle, so
/// the stall starts where it does on a real wing of that shape (outboard on a sharply tapered wing, at the root on a
/// rectangular one); surfaces near the tip have a little less to work with; the roll damping is a little less.
///
/// The "wing" is a chain of panels, root to tip: a wing built of an inner and an outer panel is one wing, and its lift
/// must not fall off at the joint. The chain's root is taken as the middle of the craft (or the wall a fin stands on),
/// as WingSection.AspectRatio takes a panel's. Schrenk leaves half the chord's load at the very tip, where there is
/// none; with strips 1/24 of the span that is the last strip's matter only.
/// </summary>
public static class WingLoad
{
    /// <summary>The strips' shares for a chain of panels, root to tip: [panel][strip], each panel cut into `strips` equal parts of its span.</summary>
    /// <param name="aspectRatio">The chain's aspect ratio as a pair's: 2 L2 / S. A lone panel's own.</param>
    public static float[][] Schrenk(IReadOnlyList<WingPanelShape> chain, int strips, out float aspectRatio)
    {
        double length = 0.0, area = 0.0;
        foreach (WingPanelShape p in chain) { WingPanelShape s = p.Clamped(); length += s.Span; area += 0.5 * (s.RootChord + s.TipChord) * s.Span; }
        aspectRatio = (float)(2.0 * length * length / Math.Max(area, 1e-9));
        var load = new float[chain.Count][];
        double start = 0.0, sum = 0.0;
        for (int i = 0; i < chain.Count; i++)
        {
            WingPanelShape s = chain[i].Clamped();
            load[i] = new float[strips];
            for (int k = 0; k < strips; k++)
            {
                double e0 = (double)k / strips, e1 = (double)(k + 1) / strips, mid = 0.5 * (e0 + e1);
                double stripArea = 0.5 * (s.ChordAt(e0) + s.ChordAt(e1)) * (e1 - e0) * s.Span;
                double eta = Math.Min((start + mid * s.Span) / length, 1.0);
                double ellipse = 4.0 * area / (Math.PI * length) * Math.Sqrt(Math.Max(0.0, 1.0 - eta * eta));
                double share = 0.5 * (1.0 + ellipse / Math.Max(s.ChordAt(mid), 1e-6));
                load[i][k] = (float)share;
                sum += share * stripArea;
            }
            start += s.Span;
        }
        // the whole wing lifts what it did: the strips' areas times their shares come to the area
        float scale = (float)(area / Math.Max(sum, 1e-9));
        foreach (float[] panel in load) for (int k = 0; k < panel.Length; k++) panel[k] *= scale;
        return load;
    }
}

/// <summary>
/// A wing panel's lift, drag and pitching moment (SPEC 6.3), game-free.
///
/// Below Mach 0.85: the finite wing's lift slope (Helmbold with sweep and Prandtl-Glauert), the
/// camber's zero-lift angle, a rounded stall (below), induced drag at span efficiency 0.8, profile drag from
/// thickness. Above Mach 1.25: the thin supersonic wing,
/// 4 / sqrt(M2 - 1), with wave drag from thickness and lift. A straight blend between.
/// The control surface is a change in the angle of zero lift, tau times its deflection over the share
/// of the panel it spans; its lift is reported apart so it can be put where the surface is.
/// A strip of a wing has a share of the wing's lift slope by its place along the span (WingSection.Load, WingLoad).
/// Not modelled: leading-edge suction, vortex lift on slender deltas, hinge moments.
/// </summary>
///
/// The stall (reworked 2026-12-08; Rhen: "do you think our smoothing between stable flow and stall is too strict?",
/// then "please fix the stall, i think it's what has been causing my control issues"). Before, lift ran straight up
/// to the greatest lift, turned a sharp corner there, fell to a flat plate's lift over a fixed 8 degrees whatever the
/// planform, and a stalled strip's control surface did nothing. Real wings are softer in all three:
///
///   - The knee. A real lift curve bends over before its peak, from about three quarters of the greatest lift, and
///     peaks later than the straight line reaches that lift: NACA 0012 near Re 3 million lifts about 0.11 per degree,
///     whose line reaches its CL 1.4 at about 12.7 degrees, and peaks near 16 (Abbott and von Doenhoff), a quarter
///     later. Here: straight to Knee of the greatest lift, then a parabola that meets the line's slope there and
///     tops out at the greatest lift at PeakShare (1.25) times the angle at which the line reaches it. The stall
///     angle every limiter and readout uses (StallAngle) is that peak.
///   - The fall past the peak, smooth (no corner at the peak) and over a width set by the planform (StallEase): 8
///     degrees for a thin straight wing of aspect ratio 6 or more, which does stall that sharply, widening with sweep
///     and with low aspect ratio, whose tip vortices and spanwise flow keep a swept fighter wing's lift up long past
///     its first stall.
///   - A stalled strip's control surface keeps ResidualSurface (0.4) of its effect, as a flap in separated flow
///     still turns the flow behind it, on the flat plate's angle.
/// </summary>
public static class WingLift
{
    public readonly record struct Coefficients(float Lift, float SurfaceLift, float Drag, float Moment);

    public const float SpanEfficiency = 0.8f;
    /// <summary>The share of the greatest lift where the lift curve starts to bend over.</summary>
    public const float Knee = 0.75f;
    /// <summary>Where the lift peaks, over the angle at which the straight line reaches the greatest lift.</summary>
    public const float PeakShare = 2f - Knee;
    /// <summary>The share of a control surface's effect left when its strip has stalled.</summary>
    public const float ResidualSurface = 0.4f;
    private const float Deg = MathF.PI / 180f;

    /// <summary>
    /// The angle from zero lift (radians) at which a strip's lift peaks: its stall. `surface` is the control surface's
    /// shift of the zero-lift angle (SurfaceEffect x SurfaceShare x deflection, radians), which raises the lift it can
    /// reach by half of what it adds.
    /// </summary>
    public static float StallAngle(WingSection w, float slope, float surface) =>
        PeakShare * (w.MaxLift + 0.5f * slope * MathF.Abs(surface)) / MathF.Max(slope, 1e-3f);

    /// <summary>
    /// How far past the peak (radians) the lift takes to fall to a flat plate's: 8 degrees for a straight wing of
    /// aspect ratio 6 or more, wider with sweep (to 1.8 times at 45 degrees) and with low aspect ratio (to 2 times at
    /// 3 or less), at most 30 degrees.
    /// </summary>
    public static float StallEase(WingSection w)
    {
        float sweep = 1f + 1.1f * MathF.Sin(MathF.Min(MathF.Abs(w.SweepRad), 45f * Deg));
        float stubby = Math.Clamp(6f / MathF.Max(w.AspectRatio, 0.1f), 1f, 2f);
        return MathF.Min(8f * Deg * sweep * stubby, 30f * Deg);
    }

    /// <summary>The lift of a strip on its attached-flow curve, as a share of its greatest lift: x is its angle from
    /// zero lift over the angle at which the straight line reaches the greatest lift. Straight to Knee, then a
    /// parabola to 1 at PeakShare with no corner at either end.</summary>
    public static float Curve(float x)
    {
        float ax = MathF.Abs(x);
        if (ax <= Knee) return x;
        if (ax >= PeakShare) return MathF.Sign(x);
        float d = ax - Knee;
        return MathF.Sign(x) * (ax - d * d / (2f * (PeakShare - Knee)));
    }

    /// <summary>
    /// The level-flight stall speed, m/s, of a craft of this mass (kg) in air of this density (kg/m3), whose wings
    /// together can lift `liftArea`: the sum of each wing's area times its greatest lift coefficient times how square
    /// it stands to the craft's top (m2). Where q x liftArea equals the weight. NaN with no lift or no air.
    /// The flight panel's figure is the same: speed / sqrt(GAvailable), GAvailable = q x liftArea / weight.
    /// </summary>
    public static double StallSpeed(double massKg, double density, double liftArea) =>
        liftArea > 0.0 && density > 0.0 ? Math.Sqrt(massKg * 9.80665 / (0.5 * density * liftArea)) : double.NaN;

    /// <summary>Lift slope per radian at a Mach number.</summary>
    public static float Slope(WingSection w, float mach)
    {
        float Subsonic(float m)
        {
            float beta2 = 1f - m * m, tan = MathF.Tan(w.SweepRad);
            return 2f * MathF.PI * w.AspectRatio / (2f + MathF.Sqrt(4f + w.AspectRatio * w.AspectRatio * (beta2 + tan * tan)));
        }
        static float Supersonic(float m) => 4f / MathF.Sqrt(m * m - 1f);
        // The strip's share of the load along the span (Load) is a subsonic thing, the tip's air going round the tip:
        // a supersonic wing's lift goes with its chord. So it goes out with the blend.
        if (mach <= 0.85f) return Subsonic(MathF.Max(mach, 0f)) * w.Load;
        if (mach >= 1.25f) return MathF.Min(Supersonic(mach), Subsonic(0.85f) * 1.2f);
        float t = (mach - 0.85f) / 0.4f, low = Subsonic(0.85f) * w.Load;
        return low + (MathF.Min(Supersonic(1.25f), Subsonic(0.85f) * 1.2f) - low) * t;
    }

    /// <param name="alphaRad">Angle of attack of the chord line, radians.</param>
    /// <param name="deflectionRad">Control surface, radians, positive trailing edge down.</param>
    public static Coefficients At(WingSection w, float alphaRad, float deflectionRad, float mach)
    {
        float a = Slope(w, mach);
        float surface = w.SurfaceEffect * w.SurfaceShare * deflectionRad;
        float effective = alphaRad - w.ZeroLiftRad + surface;
        // The surface down raises the lift the section can reach, by about half of what it adds.
        float maxLift = w.MaxLift + 0.5f * a * MathF.Abs(surface);
        float reach = maxLift / MathF.Max(a, 1e-3f);          // where the straight line reaches the greatest lift
        float peakAt = PeakShare * reach;
        float lift, attached;
        if (MathF.Abs(effective) <= peakAt) { lift = maxLift * Curve(effective / reach); attached = 1f; }
        else
        {
            // Past the peak: ease from the greatest lift into a flat plate's, 2 sin a cos a, smoothly (smoothstep), so
            // there is no corner at the peak. The plate's angle carries part of the surface (ResidualSurface).
            float past = Math.Clamp((MathF.Abs(effective) - peakAt) / StallEase(w), 0f, 1f);
            past = past * past * (3f - 2f * past);
            float plateAngle = alphaRad + ResidualSurface * surface;
            float plate = 0.9f * 2f * MathF.Sin(plateAngle) * MathF.Cos(plateAngle);
            lift = (1f - past) * MathF.Sign(effective) * maxLift + past * plate;
            attached = 1f - past;
        }
        // The surface's part of the lift, so it can act where the surface is.
        // Attached, what the surface adds on the straight line; stalled, what it turns the plate by (the plate's slope,
        // 1.8 cos 2a, times the share of the surface's angle the plate carries).
        float surfaceLift = attached * a * surface + (1f - attached) * 1.8f * ResidualSurface * surface * MathF.Cos(2f * alphaRad);
        float profile = 0.006f + 0.02f * w.Thickness + 0.3f * w.SurfaceShare * deflectionRad * deflectionRad;
        float drag = profile + attached * lift * lift / (MathF.PI * SpanEfficiency * w.AspectRatio)
                   + (1f - attached) * 2f * MathF.Sin(alphaRad) * MathF.Sin(alphaRad);
        if (mach > 0.85f)
        {
            // Wave drag: thickness and lift, 4 (t2 + a2) / sqrt(M2 - 1) in full above Mach 1.25, coming in from 0.85.
            float full = 4f * (w.Thickness * w.Thickness + effective * effective) / MathF.Sqrt(MathF.Max(mach * mach, 1.5625f) - 1f);
            drag += full * Math.Clamp((mach - 0.85f) / 0.4f, 0f, 1f);
        }
        return new Coefficients(lift - surfaceLift, surfaceLift, drag, attached * w.MomentCoeff);
    }
}
