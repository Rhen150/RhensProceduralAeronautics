using System.Globalization;
using System.Text;
using Brutal.Numerics;
using KSA;
using ProcAeroParts.Physics;

namespace ProcAeroParts.Ksa;

/// <summary>
/// A flight recorder for the controlled craft: the last two and a half minutes of its flying, one row a physics
/// step, kept in memory and written out as a CSV when asked (the bridge's `record` command) or when the craft
/// rolls without being told to.
///
/// Why (Rhen, 2026-12-05): "the wings seem to cause a spontaneous roll, likely due to stall characteristics. it's
/// possible it's just my airplane designs though but it seems to be a consistant problem that the roll just
/// spontaneously increases substantially for no appareant reason", and then: "investigate the roll issue, whether
/// it be control surfaces or assists getting confused or an aerodynamic bug". Those three causes cannot be told
/// apart from outside the craft. They can from these columns:
///
///   - the wings' own rolling moment (`wing_roll_Nm`, all strips, and `surf_roll_Nm`, the surfaces' part of it),
///     against the roll's acceleration: is it the air or the ailerons that turns the craft;
///   - how near each side's strips are to their stall (`stall_margin_l`, `_r`: the least margin on that side, deg,
///     negative once a strip is past it; `stalled_l`, `_r`: how many strips are past);
///   - what the pilot asked, what the assist made of it and what reached the surfaces after the limiters, with
///     the assist's own held error, its learned trim and whether it has taken the attitude yet;
///   - the angle-of-attack limiter (AlphaGuard): the main wing's worst share of its stall angle up and down
///     (`share_up`, `share_down`; 1 is the stall), how far the limiter lets the stick go (`ceiling`, `floor`),
///     the shares a full stick is worked out to add (`per_stick`) and whether it is cutting (`limiting`).
///     The sideslip limiter the same on the yaw stick: `slip_ceiling`, `slip_floor`, `slip_per`, `slip_limiting`
///     (its share is `beta` over WingFlight.SlipLimitDeg, nose right of the flight path positive).
///
/// An uncommanded roll (Watch) writes logs/procaeroparts_roll_&lt;time&gt;.csv without being asked, so Rhen's own
/// flights are caught as they happen: the roll stick centred for 1.5 s, and the craft then rolling faster than
/// 20 degrees a second for 0.4 s, in the air. The file is written 8 s later, so it holds what came of it too.
/// </summary>
internal static class FlightRecorder
{
    private const int Capacity = 9000;
    private const double Deg = 180.0 / Math.PI;

    private struct Row
    {
        public double T;
        public float Dt, Speed, Mach, Q, Alpha, Beta, Bank, NoseUp, RatePitch, RateRoll, RateYaw;
        public float PilotP, PilotR, PilotY, AssistP, AssistR, AssistY, CmdP, CmdR, CmdY;
        public float ErrP, ErrR, ErrY, TrimP, TrimR, TrimY, GainP, GainR, GainY, RollAuthority, PitchAuthority;
        public float GNow, GAvail, WingRoll, SurfRoll, InertiaRoll, MarginL, MarginR, Height;
        public float ShareUp, ShareDown, Ceiling, Floor, PerStick, GuardTrim;
        public sbyte Limiting, SlipLimiting;
        public float SlipCeiling, SlipFloor, SlipPer;
        public byte Mode, Captured, StalledL, StalledR, Touching;
        public string Surfaces;
    }

    private static readonly Row[] Ring = new Row[Capacity];
    private static int _next, _count;
    private static Vehicle? _craft;
    private static (int Ordinal, Part Part, WingFlight.Wing Wing)[] _flown = Array.Empty<(int, Part, WingFlight.Wing)>();
    private static double _centredSince = double.NaN, _rollingSince = double.NaN, _dumpAt = double.NaN, _lastEvent = -1e9;
    private static string _eventNote = "";
    public static int Events;
    public static string LastFile = "";

    /// <summary>Main thread, once a physics step, for the controlled craft (WingFlight.Prepare).</summary>
    public static void Step(Vehicle v, WingFlight.Flight fl, double3 pilot, double3 cmd, double dt, double3 com, double3 pitchAxis, double3 rollAxis, double3 top)
    {
        if (!ReferenceEquals(v, _craft)) { _craft = v; _next = _count = 0; _centredSince = _rollingSince = _dumpAt = _pullSince = double.NaN; }
        double t = Universe.GetElapsedSeconds();
        var (alpha, beta) = WingFlight.Incidence(v);
        var (lean, upright) = WingFlight.Bank(v);
        // Bank: right wing down +, as the roll rate's sign. (Lean is the stick that would level the wings, the other way.)
        double bank = -Math.Atan2(lean, upright ? Math.Sqrt(Math.Max(0.0, 1.0 - lean * lean)) : -Math.Sqrt(Math.Max(0.0, 1.0 - lean * lean)));
        float marginL = 99f, marginR = 99f;
        int stalledL = 0, stalledR = 0;
        // The wings as they were FLOWN at the last step: Prepare has just made this step's afresh, and no air has met them yet.
        var flown = _flown;
        _flown = WingFlight.ControlledWings;
        foreach (var (_, _, w) in flown)
        {
            if (w.Slices is not { } slices || Math.Abs(double3.Dot(w.Normal, top)) < 0.5) continue;
            bool right = double3.Dot(w.Point - com, pitchAxis) > 0.0;
            foreach (WingFlight.Slice sl in slices)
            {
                float slope = WingLift.Slope(sl.Section, (float)fl.Mach);
                float surface = sl.Section.SurfaceEffect * sl.Section.SurfaceShare * w.Deflection;
                float stallAt = (sl.Section.MaxLift + 0.5f * slope * MathF.Abs(surface)) / slope * (float)Deg;
                float effective = sl.AlphaDeg - (sl.Section.ZeroLiftRad - surface) * (float)Deg;
                float margin = stallAt - MathF.Abs(effective);
                if (right) { marginR = MathF.Min(marginR, margin); if (margin < 0f) stalledR++; }
                else { marginL = MathF.Min(marginL, margin); if (margin < 0f) stalledL++; }
            }
        }
        BepuUtilities.Symmetric3x3 inertia = v.GetPhysicsStatesMutable().Props.TotalMassPropsAsmb.Props.Inertia;
        double3 n = rollAxis;
        double about = inertia.XX * n.X * n.X + inertia.YY * n.Y * n.Y + inertia.ZZ * n.Z * n.Z + 2.0 * (inertia.YX * n.X * n.Y + inertia.ZX * n.X * n.Z + inertia.ZY * n.Y * n.Z);
        bool touching = GearParts.Gear(v).Any(g => g.Unit.Touching);
        ref Row r = ref Ring[_next];
        r = new Row
        {
            T = t, Dt = (float)dt, Speed = (float)fl.Speed, Mach = (float)fl.Mach, Q = (float)fl.Q, Alpha = (float)(alpha * Deg), Beta = (float)(beta * Deg),
            Bank = (float)(bank * Deg), NoseUp = (float)(WingFlight.NoseUp(v) * Deg),
            RatePitch = (float)(fl.Rates.X * Deg), RateRoll = (float)(fl.Rates.Y * Deg), RateYaw = (float)(fl.Rates.Z * Deg),
            PilotP = (float)pilot.X, PilotR = (float)pilot.Y, PilotY = (float)pilot.Z,
            AssistP = (float)WingFlight.AssistCommand.X, AssistR = (float)WingFlight.AssistCommand.Y, AssistY = (float)WingFlight.AssistCommand.Z,
            CmdP = (float)cmd.X, CmdR = (float)cmd.Y, CmdY = (float)cmd.Z,
            ErrP = (float)(WingFlight.HoldError.X * Deg), ErrR = (float)(WingFlight.HoldError.Y * Deg), ErrY = (float)(WingFlight.HoldError.Z * Deg),
            TrimP = (float)WingFlight.HoldTrim.X, TrimR = (float)WingFlight.HoldTrim.Y, TrimY = (float)WingFlight.HoldTrim.Z,
            GainP = (float)fl.AssistGain.X, GainR = (float)fl.AssistGain.Y, GainY = (float)fl.AssistGain.Z,
            RollAuthority = (float)fl.RollAuthority, PitchAuthority = (float)fl.Authority, GNow = (float)fl.GNow, GAvail = (float)fl.GAvailable,
            WingRoll = (float)fl.Total.RollMoment, SurfRoll = (float)fl.Total.SurfaceRollMoment, InertiaRoll = (float)about,
            MarginL = marginL, MarginR = marginR, Height = (float)v.GetRadarAltitude(),
            ShareUp = (float)fl.Alpha.Up, ShareDown = (float)fl.Alpha.Down, Ceiling = (float)fl.Alpha.Ceiling, Floor = (float)fl.Alpha.Floor,
            PerStick = (float)fl.Alpha.PerStick, GuardTrim = (float)fl.Alpha.Trim, Limiting = (sbyte)fl.Alpha.Limiting,
            SlipLimiting = (sbyte)fl.Slip.Limiting, SlipCeiling = (float)fl.Slip.Ceiling, SlipFloor = (float)fl.Slip.Floor, SlipPer = (float)fl.Slip.PerStick,
            Mode = (byte)WingFlight.AssistMode, Captured = (byte)WingFlight.HoldCaptured, StalledL = (byte)Math.Min(stalledL, 255), StalledR = (byte)Math.Min(stalledR, 255),
            Touching = (byte)(touching ? 1 : 0), Surfaces = WingFlight.LastSurfaces,
        };
        _next = (_next + 1) % Capacity;
        _count = Math.Min(_count + 1, Capacity);
        Watch(v, t, pilot.Y, fl.Rates.Y * Deg, fl.Speed, touching, in r);
        WatchPull(v, t, pilot.X, fl.Rates.X * Deg, fl.Speed, touching, in r);
    }

    private static double _pullSince = double.NaN;

    /// <summary>
    /// A pull that is not answered: the pitch stick held nose-up and the nose going down at more than 2 degrees a
    /// second, for 0.7 s, in the air. Written the same way as the uncommanded roll (Watch does the writing). The
    /// Rhen's nosedive of 2026-12-06 left nothing to read, because only a roll was watched for.
    /// </summary>
    private static void WatchPull(Vehicle v, double t, double stick, double pitchDps, double speed, bool touching, in Row now)
    {
        if (stick > 0.5 && !touching && speed > 30.0 && pitchDps < -2.0) { if (double.IsNaN(_pullSince)) _pullSince = t; }
        else _pullSince = double.NaN;
        if (double.IsNaN(_pullSince) || t - _pullSince < 0.7 || !double.IsNaN(_dumpAt) || t - _lastEvent < 20.0) return;
        _dumpAt = t + 8.0;
        _lastEvent = t;
        Events++;
        string mode = now.Mode == 0 ? "no assist" : now.Mode == 2 ? "HEADING hold" : "RATE assist";
        _eventNote = string.Create(CultureInfo.InvariantCulture,
            $"pull not answered on '{v.Id}': nose going {pitchDps:+0.0;-0.0} deg/s with the pitch stick held up, {mode}, {now.Speed:F0} m/s, alpha {now.Alpha:F1} deg, nose {now.NoseUp:F0} deg, bank {now.Bank:F0} deg, height {now.Height:F0} m, pitch command {now.CmdP:+0.00;-0.00} of {now.AssistP:+0.00;-0.00} asked, limiter {now.Limiting}, share {now.ShareUp:F2}, ceiling {now.Ceiling:F2}");
        Log.Info("flight recorder: " + _eventNote);
    }

    /// <summary>The uncommanded roll: the stick centred for 1.5 s, then more than 20 degrees a second for 0.4 s, in the air.</summary>
    private static void Watch(Vehicle v, double t, double stick, double rollDps, double speed, bool touching, in Row now)
    {
        if (stick != 0.0 || touching || speed < 30.0) { _centredSince = double.NaN; _rollingSince = double.NaN; }
        else if (double.IsNaN(_centredSince)) _centredSince = t;
        bool centred = !double.IsNaN(_centredSince) && t - _centredSince > 1.5;
        if (centred && Math.Abs(rollDps) > 20.0) { if (double.IsNaN(_rollingSince)) _rollingSince = t; }
        else _rollingSince = double.NaN;
        if (!double.IsNaN(_rollingSince) && t - _rollingSince > 0.4 && double.IsNaN(_dumpAt) && t - _lastEvent > 20.0)
        {
            _dumpAt = t + 8.0;
            _lastEvent = t;
            Events++;
            string mode = now.Mode == 0 ? "no assist" : now.Mode == 2 ? "HEADING hold" : "RATE assist";
            _eventNote = string.Create(CultureInfo.InvariantCulture,
                $"uncommanded roll on '{v.Id}': {rollDps:+0;-0} deg/s with the roll stick centred, {mode}, {now.Speed:F0} m/s, alpha {now.Alpha:F1} deg, bank {now.Bank:F0} deg, stall margin left {now.MarginL:F1} right {now.MarginR:F1} deg, roll command {now.CmdR:+0.00;-0.00}");
            Log.Info("flight recorder: " + _eventNote);
        }
        if (!double.IsNaN(_dumpAt) && t >= _dumpAt)
        {
            _dumpAt = double.NaN;
            string dir = Path.GetDirectoryName(Log.FilePath) ?? ".";
            try
            {
                string path = Path.Combine(dir, $"procaeroparts_roll_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                Write(path, _eventNote);
                Log.Info($"flight recorder: written {path}");
                // no more than thirty kept
                foreach (string old in Directory.GetFiles(dir, "procaeroparts_roll_*.csv").OrderByDescending(f => f).Skip(30)) File.Delete(old);
            }
            catch (Exception e) { Log.Error("flight recorder: " + e.Message); }
        }
    }

    /// <summary>Writes what the ring holds, oldest row first. Answers the number of rows.</summary>
    public static int Write(string path, string note = "")
    {
        var sb = new StringBuilder(_count * 260);
        if (note.Length > 0) sb.Append("# ").Append(note).Append('\n');
        sb.Append("t,dt,speed,mach,q,alpha,beta,bank,nose_up,rate_pitch,rate_roll,rate_yaw,pilot_pitch,pilot_roll,pilot_yaw,assist_pitch,assist_roll,assist_yaw,cmd_pitch,cmd_roll,cmd_yaw,")
          .Append("err_pitch,err_roll,err_yaw,trim_pitch,trim_roll,trim_yaw,gain_pitch,gain_roll,gain_yaw,roll_authority,pitch_authority,g_now,g_avail,wing_roll_Nm,surf_roll_Nm,inertia_roll,")
          .Append("stall_margin_l,stall_margin_r,stalled_l,stalled_r,height,mode,captured,touching,share_up,share_down,ceiling,floor,per_stick,guard_trim,limiting,slip_ceiling,slip_floor,slip_per,slip_limiting,surfaces\n");
        CultureInfo inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < _count; i++)
        {
            ref Row r = ref Ring[(_next - _count + i + Capacity) % Capacity];
            sb.Append(string.Create(inv, $"{r.T:F3},{r.Dt:F4},{r.Speed:F1},{r.Mach:F3},{r.Q:F0},{r.Alpha:F2},{r.Beta:F2},{r.Bank:F1},{r.NoseUp:F1},{r.RatePitch:F2},{r.RateRoll:F2},{r.RateYaw:F2},"));
            sb.Append(string.Create(inv, $"{r.PilotP:F2},{r.PilotR:F2},{r.PilotY:F2},{r.AssistP:F3},{r.AssistR:F3},{r.AssistY:F3},{r.CmdP:F3},{r.CmdR:F3},{r.CmdY:F3},"));
            sb.Append(string.Create(inv, $"{r.ErrP:F2},{r.ErrR:F2},{r.ErrY:F2},{r.TrimP:F3},{r.TrimR:F3},{r.TrimY:F3},{r.GainP:F2},{r.GainR:F2},{r.GainY:F2},{r.RollAuthority:F3},{r.PitchAuthority:F3},"));
            sb.Append(string.Create(inv, $"{r.GNow:F2},{r.GAvail:F2},{r.WingRoll:F0},{r.SurfRoll:F0},{r.InertiaRoll:F0},{r.MarginL:F1},{r.MarginR:F1},{r.StalledL},{r.StalledR},{r.Height:F0},{r.Mode},{r.Captured},{r.Touching},{r.ShareUp:F3},{r.ShareDown:F3},{r.Ceiling:F3},{r.Floor:F3},{r.PerStick:F2},{r.GuardTrim:F2},{r.Limiting},{r.SlipCeiling:F3},{r.SlipFloor:F3},{r.SlipPer:F2},{r.SlipLimiting},{r.Surfaces}\n"));
        }
        File.WriteAllText(path, sb.ToString());
        LastFile = path;
        return _count;
    }
}
