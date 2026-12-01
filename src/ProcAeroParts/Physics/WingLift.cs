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
/// A wing panel's lift, drag and pitching moment (SPEC 6.3), game-free.
///
/// Below Mach 0.85: the finite wing's lift slope (Helmbold with sweep and Prandtl-Glauert), the
/// camber's zero-lift angle, a stall that eases over 8 degrees into a flat plate's lift, induced drag
/// at span efficiency 0.8, profile drag from thickness. Above Mach 1.25: the thin supersonic wing,
/// 4 / sqrt(M2 - 1), with wave drag from thickness and lift. A straight blend between.
/// The control surface is a change in the angle of zero lift, tau times its deflection over the share
/// of the panel it spans; its lift is reported apart so it can be put where the surface is.
/// Not modelled: leading-edge suction, vortex lift on slender deltas, hinge moments.
/// </summary>
public static class WingLift
{
    public readonly record struct Coefficients(float Lift, float SurfaceLift, float Drag, float Moment);

    public const float SpanEfficiency = 0.8f;
    private const float StallEase = 8f * MathF.PI / 180f;

    /// <summary>Lift slope per radian at a Mach number.</summary>
    public static float Slope(WingSection w, float mach)
    {
        float Subsonic(float m)
        {
            float beta2 = 1f - m * m, tan = MathF.Tan(w.SweepRad);
            return 2f * MathF.PI * w.AspectRatio / (2f + MathF.Sqrt(4f + w.AspectRatio * w.AspectRatio * (beta2 + tan * tan)));
        }
        static float Supersonic(float m) => 4f / MathF.Sqrt(m * m - 1f);
        if (mach <= 0.85f) return Subsonic(MathF.Max(mach, 0f));
        if (mach >= 1.25f) return MathF.Min(Supersonic(mach), Subsonic(0.85f) * 1.2f);
        float t = (mach - 0.85f) / 0.4f;
        return Subsonic(0.85f) + (MathF.Min(Supersonic(1.25f), Subsonic(0.85f) * 1.2f) - Subsonic(0.85f)) * t;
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
        float stallAt = maxLift / a;
        float linear = a * effective;
        float lift, attached;
        if (MathF.Abs(effective) <= stallAt) { lift = linear; attached = 1f; }
        else
        {
            // Past the stall: ease from the peak into a flat plate's lift, 2 sin a cos a.
            float past = Math.Clamp((MathF.Abs(effective) - stallAt) / StallEase, 0f, 1f);
            float plate = 0.9f * 2f * MathF.Sin(alphaRad) * MathF.Cos(alphaRad);
            lift = (1f - past) * MathF.Sign(effective) * maxLift + past * plate;
            attached = 1f - past;
        }
        // The surface's part of the lift, so it can act where the surface is.
        float surfaceLift = attached * a * surface;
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
