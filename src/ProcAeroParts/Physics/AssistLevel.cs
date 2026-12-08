using System;

namespace ProcAeroParts.Physics;

/// <summary>
/// The stability assist's two settings and what each governs (the flight panel's PITCH and STALL rows).
///
/// Until 2026-12-08 RATE had one strength setting, 0 to 1, that moved the pitch rate and the stall protection
/// together (Rhen, 2026-12-06: "a slider that adjusts the strength of rate in reference to degrees per second and
/// stall protection. where 0% would basically be manual and 100% would be your super strict 3 deg/s"). Rhen,
/// 2026-12-08, split it: "one slider to control rate (3deg/s - 10deg/s) and one to control stall protection (0% =
/// nothing 100% = strict protection)", then "lets do 25 deg/s and also have a readout for what deg/s on the actual
/// rate slider. ideally if there are units that we can use for the assist that would make it somewhat intuitive".
/// Later the same day: "can we change rate to max out at 100deg/s? and default to 30deg/s".
///
/// <see cref="RateDeg"/>: the pitch rate a full pitch key asks for in RATE, degrees a second, at any speed, from
/// <see cref="RateMinDeg"/> to <see cref="RateMaxDeg"/>. Nothing is sized to the wing any more: the G limiter and the
/// stall protection keep a pull inside what the craft can carry. The keys straight to the surfaces is MANUAL.
///
/// <see cref="Protection"/>: the stall protection, 0 to 1, one setting for RATE and HEADING.
///
///   1.0   strict: the angle-of-attack limiter holds the wing to AlphaGuard.Most of its stall angle; the heading hold
///         flies the climb asked in full only from 35 % over the stall speed and eases to a glide by 15 % over it.
///   0.5   the default: the limiter holds the wing at its stall angle itself; the heading hold's margins are half.
///   0.0   none: no limiter, and the heading hold flies the climb asked whatever the speed.
///
/// Between 1.0 and 0.5 the limit moves in a line. Under 0.5 the limiter's cut is let through by degrees
/// (<see cref="Limiter"/>), so a held pull can go past it, more of it the lower the setting.
/// </summary>
public static class AssistLevel
{
    public const double Default = 0.5;
    public const double RateMinDeg = 3.0, RateMaxDeg = 100.0, RateDefaultDeg = 30.0;

    /// <summary>The pitch rate a full pitch key asks for in RATE, degrees a second (the PITCH row, key `rate_deg`).</summary>
    public static double RateDeg = RateDefaultDeg;
    /// <summary>The stall protection, 0 to 1 (the STALL row, key `stall_protection`), RATE's and HEADING's alike.</summary>
    public static double Protection = Default;

    /// <summary>How much of the limiter's cut is applied: 1 from 0.5 up, 0 at 0.</summary>
    public static double Limiter(double level) => Math.Clamp(level * 2.0, 0.0, 1.0);

    /// <summary>The share of its stall the limiter holds the wing to: `strict` (AlphaGuard.Most) at 1, the stall itself from 0.5 down.</summary>
    public static double Most(double level, double strict) => 1.0 + (Math.Min(strict, 1.0) - 1.0) * Math.Clamp(level * 2.0 - 1.0, 0.0, 1.0);

    /// <summary>
    /// The heading hold's stall protection (Rhen, 2026-12-07, on the K15 at 21.6 km and Mach 1.09 with 30 degrees
    /// asked and the climb held at -0.2: "i think the heading should get an assist slider too ... it's stubbornly stuck
    /// at -0.2 degrees when it could easily keep climbing"). As shares over the stall speed: the climb asked is flown
    /// in full from 1 + Full, eased toward a glide below that, and the glide is 6 degrees down at 1 + Glide. At 1.0 it
    /// is the hold's old margins, 35 % and 15 %; at 0.5, the default, half of them; at 0 none.
    /// </summary>
    public static (double Full, double Glide) HoldMargins(double level)
    {
        double m = Math.Clamp(level, 0.0, 1.0);
        return (0.35 * m, 0.15 * m);
    }
}
