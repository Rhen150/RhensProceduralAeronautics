using System.Runtime.CompilerServices;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The stability assist's RATE mode for a craft flying on its wings: the heading hold's own roll, pitch and rudder
/// loops, with the pilot's keys in place of a heading and a climb.
///
/// Why (Rhen, 2026-12-06, after flying SimplePassenger_012 by hand): "using rate mode it feels like the aircraft
/// doesn't listen to any of my inputs and almost has a mind of its own. i think it might need the same roll fix (and
/// pitch fix which is new) as the heading." The heading hold flies the same craft well. What differed:
///
///   - A pitch key in RATE was the whole elevator (WingFlight.Assist: "if (stick != 0.0) return stick"). On a craft
///     whose full elevator is worth eight times its stall angle that is all or nothing, and the angle-of-attack
///     limiter then cut it to a twentieth. The heading hold never asks for a stick: it asks for a pitch rate, and a
///     loop sized from what this craft's elevators can do (Flight.Control) finds the stick for it. Here a pitch key
///     asks for a pitch rate the same way (the flight panel's PITCH row, AssistLevel.RateDeg).
///   - With the keys let go RATE held the craft's attitude in space, about its own three axes, each by itself. An
///     aeroplane left in a bank turns; held in space while its path turns, it builds sideslip, the yaw hold fights the
///     turn, and the roll answers the sideslip. The heading hold holds a bank against the ground, lets the nose come
///     round with the turn (the turn's own pitch and yaw rate) and keeps the sideslip at nothing with the rudder. So
///     does this: the bank and the nose's height over the horizon are held where the craft was let go, and the
///     rudder flies the turn.
///
/// It flies only where the heading hold's loops are at home: off the ground for AirborneS, at flying speed, the wings
/// able to carry the craft, its surfaces able to turn it, the nose not near straight up or down. Anywhere else (the
/// take-off roll, a rocket going up, the edge of the air) WingFlight.Assist's own law flies as it always has.
/// The limiters come after it as they come after everything (WingFlight: the G, angle-of-attack, sideslip and roll
/// limiters), and it gives way to them: nothing winds up against a limiter, and the nose is held where the
/// limiter leaves it.
///
/// `ratelaw` on the bridge switches it off and on for a comparison in one flight.
/// </summary>
internal static class RateLaw
{
    /// <summary>The flight panel has no switch for this; the bridge's `ratelaw` has (off: the assist's own law everywhere).</summary>
    public static bool On = true;

    private const double D = Math.PI / 180.0;
    /// <summary>The heading hold's own (HeadingHold.PitchW, PitchZeta, StepFloor): the pitch rate loop's pace and damping, and how quick a loop a step can follow.</summary>
    private const double PitchW = 2.5, PitchZeta = 0.8, StepFloor = 0.5;
    /// <summary>The nose is brought back to the height held at this rate for each radian off (1/s), at most HoldRateMost rad/s.</summary>
    private const double HoldRate = 1.0, HoldRateMost = 0.1;
    /// <summary>As WingFlight's smooth law: an axis is held from where its turning has died down (under CaptureRate for CaptureQuiet), or CaptureWait after the key at the latest.</summary>
    private const double CaptureRate = 0.035, CaptureQuiet = 0.4, CaptureWait = 1.5;
    /// <summary>Seconds off the wheels before it takes the craft, the speeds it takes it at and lets it go at (m/s), and the nose angles likewise (degrees).</summary>
    private const double AirborneS = 1.0, OnSpeed = 25.0, OffSpeed = 20.0, OnNoseDeg = 70.0, OffNoseDeg = 80.0;

    private sealed class State
    {
        public bool Flying, PitchHeld, BankHeld;
        public double Trim, Stick, Nose, Bank, SincePitch, QuietPitch, SinceRoll, QuietRoll, LastTouch = double.NaN;
    }
    private static readonly ConditionalWeakTable<Vehicle, State> States = new();

    /// <summary>For the recorder and the bridge: whether it flew the controlled craft at the last step, what it holds (degrees) and its pitch trim.</summary>
    public static bool Flying;
    public static double HeldNoseDeg = double.NaN, HeldBankDeg = double.NaN, TrimNow;
    /// <summary>Bits as WingFlight.HoldCaptured: 1 the nose is held, 2 the bank.</summary>
    public static int Captured;

    /// <summary>The pitch trim it has learned for this craft, for whatever flies it next (0 if it has not flown it).</summary>
    public static double? TrimOf(Vehicle v) => States.TryGetValue(v, out State? s) && s.Flying ? s.Trim : null;

    private static double Wrap(double a) => Math.Atan2(Math.Sin(a), Math.Cos(a));

    /// <summary>
    /// The command for this step (pitch up +, roll right +, yaw right +), or null where it does not fly.
    /// `pilot` is the stick as WingFlight.Command gives it: the keys, or the bridge's.
    /// </summary>
    public static double3? Fly(Vehicle v, WingFlight.Flight fl, double3 pilot, double dt, bool mine, double startStick)
    {
        State st = States.GetValue(v, _ => new State());
        bool touching = GearParts.Gear(v).Any(g => g.Unit.Touching);
        double now = Universe.GetElapsedSeconds();
        // a craft first met in the air (put there by a test, or switched to) has been off its wheels long enough
        if (double.IsNaN(st.LastTouch)) st.LastTouch = now - AirborneS;
        if (touching) st.LastTouch = now;
        double3? Leave() { st.Flying = false; if (mine) { Flying = false; Captured = 0; HeldNoseDeg = HeldBankDeg = double.NaN; } return null; }
        if (!On || dt <= 0.0 || v.Orbit.Parent is not Celestial body || (mine && AutoLand.Flying)) return Leave();
        double speed = v.GetSurfaceVelocityCci().Length();
        double3 up = v.Orbit.StateVectors.PositionCci.Transform(body.GetCci2Ccf()).Normalized();
        double nose = Math.Asin(Math.Clamp(double3.Dot(WingFlight.NoseCcf(v), up), -1.0, 1.0));
        if (touching || now - st.LastTouch < AirborneS || speed < (st.Flying ? OffSpeed : OnSpeed) || !WingFlight.WingBorne(fl)
            || fl.Control.X < 0.05 || fl.RollFull < 1e-3 || Math.Abs(nose) > (st.Flying ? OffNoseDeg : OnNoseDeg) * D) return Leave();
        dt = Math.Min(dt, 1.0);
        if (!st.Flying)
        {
            // from where the assist's own law had the elevator, so that nothing jumps
            st.Flying = true; st.Trim = Math.Clamp(WingFlight.PitchTrimOf(v), -1.0, 1.0); st.Stick = Math.Clamp(startStick, -1.0, 1.0);
            st.PitchHeld = st.BankHeld = false; st.SincePitch = st.QuietPitch = st.SinceRoll = st.QuietRoll = 0.0;
            // Just off the wheels the bank to hold is wings level, not whatever the craft has at this moment. The
            // take-off of 2026-12-06 flown through the bridge (AlphaGuard.Power has it) dropped a wing as it left
            // the ground, and this law took the 32 degrees it found a second later as the bank the pilot wanted and
            // held it, 10 m up, until the wing tip met the runway. A roll key lets go of it as of any held bank.
            if (now - st.LastTouch < AirborneS + 1.0) { st.BankHeld = true; st.Bank = 0.0; }
        }
        var (lean, upright) = WingFlight.Bank(v);
        double phi = Math.Asin(Math.Clamp(lean, -1.0, 1.0));
        if (!upright) phi = (lean >= 0.0 ? Math.PI : -Math.PI) - phi;
        double wMost = StepFloor / dt;

        // Roll. A key is the stick, as it was (the roll limiter makes a rate of it: WingFlight, Flight.RollAuthority).
        // Let go, the roll is stopped, and the bank the craft stops at is held against the ground.
        double rollTime = fl.Control.Y > 1e-3 ? Math.Max(fl.RollFull, 0.3) / fl.Control.Y : 1.0;
        double rollEase = Math.Min(1.0, StepFloor * rollTime / dt);
        double rollStick;
        if (pilot.Y != 0.0) { rollStick = pilot.Y; st.BankHeld = false; st.SinceRoll = st.QuietRoll = 0.0; }
        else
        {
            double rollWanted = 0.0;
            if (!st.BankHeld)
            {
                st.SinceRoll += dt;
                st.QuietRoll = Math.Abs(fl.Rates.Y) < CaptureRate ? st.QuietRoll + dt : 0.0;
                if (st.QuietRoll > CaptureQuiet || st.SinceRoll > CaptureWait) { st.BankHeld = true; st.Bank = phi; }
            }
            else rollWanted = Math.Clamp(Math.Min(1.5, wMost) * Wrap(phi - st.Bank), -0.6, 0.6);
            rollStick = Math.Clamp(rollEase * (2.0 * rollWanted - fl.Rates.Y) / Math.Max(fl.RollFull, 0.3), -1.0, 1.0);
        }

        // Pitch. What a key asks for is a pitch rate: the flight panel's PITCH row (AssistLevel.RateDeg, 3 to 100 degrees
        // a second), the same at any speed. Until 2026-12-08 it was sized to the wing at the strictest setting (four
        // fifths of the load the wings can carry), which came to 3 degrees a second at the speeds SimplePassenger_016
        // lands at, and Rhen read it as the craft not being his to fly (2026-12-06: "when i try to pull up it pulls up
        // very slowly"); now he picks the rate, and the wing's limit is the G limiter's and the stall protection's.
        // In a bank the nose has to come round with the turn, and that rate ((g/V) tan(bank) sin(bank), the heading
        // hold's) is asked for besides, up to what a key would ask. Banked past 65 degrees or upside down a pull does
        // not hold the nose up, so nothing is held there but the rate.
        bool steep = !upright || Math.Abs(phi) > 65.0 * D;
        double keyRate = Math.Clamp(ProcAeroParts.Physics.AssistLevel.RateDeg, ProcAeroParts.Physics.AssistLevel.RateMinDeg, ProcAeroParts.Physics.AssistLevel.RateMaxDeg) * D;
        double turnPitch = steep ? 0.0 : Math.Min(keyRate, 9.81 / Math.Max(speed, 20.0) * Math.Tan(Math.Clamp(phi, -1.2, 1.2)) * Math.Sin(phi));
        double qWanted;
        if (pilot.X != 0.0) { qWanted = pilot.X * keyRate + turnPitch; st.PitchHeld = false; st.SincePitch = st.QuietPitch = 0.0; }
        else if (!st.PitchHeld)
        {
            qWanted = turnPitch;
            st.SincePitch += dt;
            st.QuietPitch = Math.Abs(fl.Rates.X - turnPitch) < CaptureRate ? st.QuietPitch + dt : 0.0;
            if (st.QuietPitch > CaptureQuiet || st.SincePitch > CaptureWait) { st.PitchHeld = true; st.Nose = nose; }
        }
        else
        {
            // Held where the angle-of-attack limiter leaves it: while that cuts a pull and the nose sinks (the craft is
            // slowing), or pushes and the nose goes down, the going is not an error to be won back (as WingFlight.Assist's
            // Yielding). Nor is anything held while the bank is too steep for a pull to hold it.
            if (steep || fl.Alpha.Limiting > 0 && nose < st.Nose || fl.Alpha.Limiting < 0 && nose > st.Nose) st.Nose = nose;
            qWanted = Math.Clamp(HoldRate * (st.Nose - nose), -HoldRateMost, HoldRateMost) + turnPitch;
        }
        // The stick for that rate: the heading hold's loop (HeadingHold.Fly, "The stick for it"), its integral the trim.
        double c = Math.Max(fl.Control.X, 0.05), w = Math.Min(PitchW, wMost);
        double kq = Math.Min(2.0 * PitchZeta * w / c, 3.0), ki = Math.Min(w * w / c, 6.0);
        double qErr = qWanted - fl.Rates.X, raw = st.Trim + kq * qErr;
        // the trim does not wind up against a stick at its end, nor against a limiter that is cutting it that way
        bool stopped = raw >= 1.0 && qErr > 0.0 || raw <= -1.0 && qErr < 0.0 || fl.Alpha.Limiting > 0 && qErr > 0.0 || fl.Alpha.Limiting < 0 && qErr < 0.0;
        if (!stopped) st.Trim = Math.Clamp(st.Trim + ki * qErr * dt, -1.0, 1.0);
        double stickWanted = Math.Clamp(st.Trim + kq * qErr, -1.0, 1.0);
        st.Stick += Math.Clamp(stickWanted - st.Stick, -4.0 * dt, 4.0 * dt);

        // The rudder. A key is the stick. Let go: against the sideslip, against any yaw that is not the turn's own, a
        // little with the roll (the heading hold's, to the letter).
        double yawStick;
        if (pilot.Z != 0.0) yawStick = pilot.Z;
        else
        {
            var (_, beta) = WingFlight.Incidence(v);
            double turnYaw = -9.81 * Math.Sin(phi) / Math.Max(speed, 20.0);
            double easeYaw = Math.Min(1.0, 8000.0 / Math.Max(fl.Q, 100.0));
            easeYaw = Math.Min(easeYaw, StepFloor / Math.Max(1.5 * Math.Max(fl.Control.Z, 1e-3) * dt, 1e-6));
            yawStick = Math.Clamp((3.0 * beta - 1.5 * (fl.Rates.Z - turnYaw) + 0.3 * rollStick) * easeYaw, -1.0, 1.0);
        }
        if (mine)
        {
            Flying = true; TrimNow = st.Trim; Captured = (st.PitchHeld ? 1 : 0) | (st.BankHeld ? 2 : 0);
            HeldNoseDeg = st.PitchHeld ? st.Nose / D : double.NaN; HeldBankDeg = st.BankHeld ? st.Bank / D : double.NaN;
        }
        return new double3(st.Stick, rollStick, yawStick);
    }
}
