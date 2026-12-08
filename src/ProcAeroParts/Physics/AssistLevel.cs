using System;

namespace ProcAeroParts.Physics;

/// <summary>
/// The RATE assist's one strength setting, 0 to 1 (the flight panel's ASSIST row, shown as a percentage), and what
/// each thing it governs is at a given setting.
///
/// Rhen, 2026-12-06, after a day of the angle-of-attack limiter and the RATE law holding his pulls back on
/// SimplePassenger_016 ("the stall limiter is much too strong and blocking user input when action needs to be
/// taken", then with the limiter off "something is limiting my pitch rate": that was RATE's own pitch key, sized to
/// the wing and 3 degrees a second at landing speed): "my suggestion would be to have a slider that adjusts the
/// strength of rate in reference to degrees per second and stall protection. where 0% would basically be manual and
/// 100% would be your super strict 3 deg/s."
///
///   1.0   as it was: a pitch key asks for the rate that loads the wing to four fifths of what it can carry (3 deg/s
///         at the least), and the limiter holds the wing to AlphaGuard.Most of its stall.
///   0.5   the default: a key asks for BriskDeg at any speed, and the limiter holds the wing to its stall angle itself.
///   0.0   the keys are the surfaces and nothing is limited, as MANUAL.
///
/// Between 1.0 and 0.5 the rate and the limit go from the one to the other in a line. Under 0.5 the limiter's cut is
/// let through by degrees (Limiter), a growing share of a held key goes straight to the elevator (Direct) and the rate
/// the rest asks for grows with it, so the setting never has a step in it.
/// </summary>
public static class AssistLevel
{
    public const double Default = 0.5;
    /// <summary>The pitch rate a full key asks for at 0.5, degrees a second.</summary>
    public static double BriskDeg = 10.0;

    /// <summary>How much of the limiter's cut is applied: 1 from 0.5 up, 0 at 0.</summary>
    public static double Limiter(double level) => Math.Clamp(level * 2.0, 0.0, 1.0);

    /// <summary>The share of a held pitch key that is the elevator itself: 0 from 0.5 up, 1 at 0.</summary>
    public static double Direct(double level) => Math.Clamp(1.0 - level * 2.0, 0.0, 1.0);

    /// <summary>The share of its stall the limiter holds the wing to: `strict` (AlphaGuard.Most) at 1, the stall itself from 0.5 down.</summary>
    public static double Most(double level, double strict) => 1.0 + (Math.Min(strict, 1.0) - 1.0) * Math.Clamp(level * 2.0 - 1.0, 0.0, 1.0);

    /// <summary>
    /// The pitch rate a full key asks for (the unit of `strict` and `brisk`): `strict`, the rate sized to the wing, at 1;
    /// `brisk` at 0.5; up to four times `brisk` at 0, where the key is the elevator anyway.
    /// </summary>
    public static double KeyRate(double level, double strict, double brisk)
    {
        double up = Math.Clamp(level * 2.0 - 1.0, 0.0, 1.0);
        return up > 0.0 ? brisk + (strict - brisk) * up : brisk * (1.0 + 3.0 * Direct(level));
    }

    /// <summary>
    /// The heading hold's stall protection at a strength (its own ASSIST row in HEADING; Rhen, 2026-12-07, on the K15 at
    /// 21.6 km and Mach 1.09 with 30 degrees asked and the climb held at -0.2: "i think the heading should get an
    /// assist slider too ... it's stubbornly stuck at -0.2 degrees when it could easily keep climbing"). As shares
    /// over the stall speed: the climb asked is flown in full from 1 + Full, eased toward a glide below that, and
    /// the glide is 6 degrees down at 1 + Glide. At 1.0 it is the hold's old margins, 35 % and 15 %; at 0.5, the
    /// default, half of them; at 0 none, and the climb asked is flown whatever the speed.
    /// </summary>
    public static (double Full, double Glide) HoldMargins(double level)
    {
        double m = Math.Clamp(level, 0.0, 1.0);
        return (0.35 * m, 0.15 * m);
    }
}
