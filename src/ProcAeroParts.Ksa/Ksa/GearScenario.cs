using System.Diagnostics;
using System.Globalization;
using Brutal.Numerics;
using KSA;
using ProcAeroParts.Physics;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The unattended in-game test (physics phase 5; tools/scenario_ksa.sh, after Rhen's Airships
/// scenario). The script writes logs/procaeroparts_scenario.txt ("craft lat,lon"), launches KSA and
/// reads SCENARIO lines from logs/ProcAeroParts.log. The run:
///
/// 1. drop: the craft from the vehicle library is set about half a metre above the ground, gear down, and falls onto
///    it; after 10 s every gear must be touching, the craft still (under 0.3 m/s);
/// 2. retract: the gear goes up; within its retract and door times (plus 3 s) every unit must report
///    the gear up and the doors shut, and the craft must be down on its pods;
/// 3. extend: the gear comes down; within the same time every gear must be down, and after 10 s more
///    every gear touching and the craft still again.
/// Each step logs every gear's stroke, load, doors and the craft's height and speed.
/// </summary>
internal static class GearScenario
{
    private static int _units;
    private enum Phase { Off, WaitWorld, Spawned, Drop, Retract, Extend, Settle, Tow, Coast, Brake, SteerTow, Steer, OneUp, OneDown, Wing, Seam, Fly, Look, Jets, Ducts, EditLook, Warp, Catapult, AirHold, Done }

    /// <summary>The test's steering command, degrees (null: the player's keys).</summary>
    public static float? SteerOverride { get; private set; }

    private static double _heading0;

    /// <summary>The test's brake command (null: the player's keys).</summary>
    public static bool? BrakeOverride { get; private set; }

    private static Vehicle? _towed;
    private static double3 _tow;
    private static double _v0, _coastV0, _maxSpeed;

    /// <summary>The tow force on the test craft this step, body axes, N (null: none).</summary>
    public static double3? TowFor(Vehicle v) => ReferenceEquals(v, _towed) && _phase is Phase.Tow or Phase.SteerTow or Phase.Steer or Phase.Seam or Phase.Fly or Phase.Jets ? _tow : null;

    /// <summary>The craft's heading over the ground (its forward, body -Z, laid flat), degrees.</summary>
    private static double Heading(Vehicle v)
    {
        if (v.Orbit.Parent is not Celestial body) return double.NaN;
        doubleQuat toCci = doubleQuat.Concatenate(v.Body2Cce, body.GetCci2Cce().Inverse());
        double3 up = v.Orbit.StateVectors.PositionCci.Normalized();
        double3 fwd = (-double3.UnitZ).Transform(toCci);
        fwd = (fwd - double3.Dot(fwd, up) * up).NormalizeOrZero();
        double3 north = (double3.UnitZ - double3.Dot(double3.UnitZ, up) * up).NormalizeOrZero();
        double3 east = double3.Cross(north, up);
        return Math.Atan2(double3.Dot(fwd, east), double3.Dot(fwd, north)) * 180.0 / Math.PI;
    }

    private static Phase _phase = Phase.Off;
    /// <summary>The in-game test is running: gear state is neither restored from nor written to the store.</summary>
    public static bool Running => _phase is not (Phase.Off or Phase.Done);
    private static string _craft = "", _location = "", _mode = "full";
    private static readonly Stopwatch Clock = new();
    private static double _phaseStart;
    private static double _limit;

    private static string RequestPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Kitten Space Agency", "logs", "procaeroparts_scenario.txt");

    private static void Report(string line) => Log.Info("SCENARIO " + line);

    /// <summary>The look mode's pictures: where the orbit camera stands, and how the jet engines are posed for it.</summary>
    private static readonly (double Azimuth, double Elevation, double Distance, double Open, double SwivelDeg)[] Looks =
    {
        // Distance is in craft radii (OrbitController: the view's DistancePower times the followed thing's mean radius).
        // Elevation: positive looks up from below. On Rhen's flyer the engine at the tail shows from azimuth 0.8
        // (its left side) and 5.5 (behind); a gear pod hides it from the right.
        (0.5, 0.1, 0.5, 0, 0), (0.8, 0.1, 0.5, 0, 0), (1.1, 0.1, 0.5, 0, 0), (0.8, -0.4, 0.5, 0, 0), (0.8, 0.45, 0.5, 0, 0), (5.5, 0.0, 0.5, 0, 0),
        (0.8, 0.1, 0.5, 1, 0), (5.5, 0.0, 0.5, 1, 0), (0.8, 0.1, 0.5, 1, 8), (5.5, 0.0, 0.5, 1, 8), (0.8, -0.4, 0.5, 1, 8), (0.8, 0.1, 0.5, 0, -8),
    };
    private static int _lookShot;

    /// <summary>The flight mode: how long the craft is flown after its take-off, s.</summary>
    private const double FlightSeconds = 150.0;
    private static int _flightStick;
    private static double _flyAssist;
    private static double _flightLift, _flightFuel0, _flightAlt0, _flightMaxAlt, _flightMaxSpeed, _flightMaxMach, _flightNext, _flightThrust;
    /// <summary>For the flight log's drag figure: the speed and the time at the last line.</summary>
    private static double _flightPrevSpeed, _flightPrevTime = double.NaN;
    /// <summary>
    /// The "glimit" mode's pull: when it began (NaN before), the most the wings carried during it and the most the
    /// game measured, in g, what the wings could have pulled when it began, and the least authority the limiter left.
    /// </summary>
    private static double _pullStart = double.NaN, _pullPeak, _pullGame, _pullAvail, _pullAuthority;
    private const float PullLimitG = 3f;
    /// <summary>
    /// The "wobble" mode: the craft held by the stability assist while the assist's gain on the surfaces and the
    /// game's swing of the engine gimbals are each set in turn (Wobbles), ten seconds a setting, and how much the
    /// craft swings about each of its axes is measured over the last eight. It says which of the two loops a
    /// wobble comes from and which way its gain has to go.
    /// </summary>
    private static readonly (string Name, double Surfaces, float Gimbal)[] Wobbles =
    {
        ("as flown", 1.0, 1f), ("surfaces at 0.3", 0.3, 1f), ("surfaces at 3", 3.0, 1f), ("gimbal at 0.3", 1.0, 0.3f), ("gimbal at trim", 1.0, 0f), ("surfaces at 0.3, gimbal at trim", 0.3, 0f),
    };
    private const double WobbleSeconds = 10.0;
    /// <summary>
    /// The "pulse" mode: the stick pushed all the way on one axis for half a second and let go, and what the craft
    /// does next watched for six and a half seconds, under the first stability assist and under the smooth one in
    /// turn (WingFlight.Assist). Each axis twice with each, the second time in the other order, because the craft is
    /// gaining speed all the while. What is counted after the stick is let go: how far the craft turns on, how much
    /// of that it comes back (the bounce), how many times its spin changes sign, and how long until it is still.
    /// </summary>
    private static readonly (int Axis, bool Smooth)[] Pulses =
    {
        (0, false), (0, true), (1, false), (1, true), (2, false), (2, true), (0, true), (0, false), (1, true), (1, false), (2, true), (2, false),
    };
    private const double PulseSeconds = 7.0, PulseHold = 0.5;
    private static double _pulStart = double.NaN, _pulPeak, _pulAngle, _pulAngleMax, _pulSettle, _pulG, _pulSide, _pulLet = 1.0, _pulPrev, _pulTrace;
    private static int _pulCase = -1, _pulSign, _pulTurns;
    private static readonly List<string> _pulLines = new();

    /// <summary>
    /// Height for the flying tests (Rhen, 2026-11-25, watching a test craft fly its stick pulses 200 m up and into
    /// the ground: "you should gain some altitude before doing the tests (or have something that detects a collision
    /// course and correct it)"). Holds the stick for a climb of 50 m/s until the craft is `floor` metres up, then
    /// for level flight until it climbs or sinks under 12 m/s. True once it is both: the stick is then the test's.
    /// </summary>

    // ---------- "hdghold": the heading hold (HeadingHold) flown through a set of headings and climbs ----------
    // Rhen, 2026-12-01: "can you do some work refining the hold flight assist feature? it wasn't working well for
    // me. keep working until it is robust and easy to use." Level 1500 m up, the hold is switched on (HEADING, the
    // assist on) and given each stage's heading (from the one it came on with) and climb in turn, as the panel's
    // numbers would be. Every second is logged; at each stage's end: how long the heading and climb took to come
    // within 5 and 1 degrees, how far the heading overshot, the most bank, and over the stage's last ten seconds the
    // mean heading error, how much the climb angle wandered (its spread), and the slowest speed. A stage passes when
    // the hold had the craft throughout, the heading settled within 3 degrees, the climb within 1 with a spread
    // under 0.5, the overshoot stayed under 10 degrees, and it was calm: the pitch rate's spread under 0.3 deg/s, the
    // bank's under 1 degree, and the stick moving less than half its travel a second, pitch and roll together.
    private static readonly (string Name, double Seconds, double Heading, double Climb, double Warp)[] HoldStages =
    {
        // At 30x from the start (Rhen, 2026-12-01: "can we just start with 30x and skip the 1x?"; the 1x set took five
        // minutes a craft and passed on every craft tried). The seconds are the test's own (real) ones: at 30x a 90 degree
        // turn at 3 degrees a second is a real second, and the last ten seconds scored are five simulated minutes.
        // the engines at idle for forty seconds of ordinary time: the hold has to give height for speed and stay over the
        // stall (scored on that alone: the climb asked is not what it should fly)
        ("engines idle", 40, 0, 0, 1),
        // (the descent at 10x: at 30x its 15 real seconds were 7.5 simulated minutes, and with the idle glide before it the
        // Concordia_005 lost 5 km and reached the sea)
        ("30x level", 15, 0, 0, 30), ("30x turn right 90", 15, 90, 0, 30), ("30x climb 5", 15, 90, 5, 30),
        ("10x descend 3", 15, 90, -3, 10), ("30x turn left 180", 15, -90, 0, 30),
        ("10x level", 15, -90, 0, 10), ("10x turn right 90", 15, 0, 0, 10),
    };
    private static int _hhStage = -1;
    private static double _hhStart, _hhH0, _hhNext, _hhHdgAt, _hhClimbAt, _hhOver, _hhBank, _hhMinSpeed, _hhAlt0;
    private static int _hhSamples, _hhOff;
    private static readonly List<(double HdgErr, double Climb, double Q, double Bank, double Stick, double Roll, double Flown)> _hhTail = new();
    private static readonly List<string> _hhResults = new();
    private static int _hhFails;
    private static bool _hhWasHeading, _hhClimbed;
    private static float _hhThrottle = -1f;

    private static void HoldTest(Vehicle v, double t)
    {
        if (_hhStage < 0)
        {
            _hhWasHeading = HeadingHold.Heading;
            HeadingHold.TestOff = false;
            HeadingHold.Heading = true;
            HeadingHold.TestArmed = true;
            if (v.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual)
                InputEvents.VehicleInputBuffer.Add(new InputEvents.VehicleInputData { Vehicle = v, Action = InputAction.ToggleStabilization, KeyAction = Brutal.GlfwApi.GlfwKeyAction.Press });
            _hhStage = 0; _hhStart = t; _hhH0 = double.NaN; _hhResults.Clear(); _hhFails = 0; _hhNext = t; _hhClimbed = false;
            Report($"HOLD: HEADING set just after take-off, {Height(v):F0} m, {Speed(v):F0} m/s; the assist holds the climb-out; why not yet: '{HeadingHold.Why}'");
            return;
        }
        if (double.IsNaN(_hhH0))
        {
            if (t >= _hhNext) { _hhNext = t + 1.0; Report($"TRACE climb-out +{t - _hhStart:F0} s: {Height(v):F0} m, {Speed(v):F0} m/s, climb {HeadingHold.NowClimbDeg:+0.0;-0.0} deg, bank {HeadingHold.NowBankDeg:+0;-0;0}, assist asks {WingFlight.AssistCommand}, surfaces {WingFlight.LastSurfaces}, control {WingFlight.FlightOf(v)?.Control}, {(HeadingHold.Flying ? "HOLD FLYING" : HeadingHold.Why)}"); }
            if (Height(v) < 15.0 && t - _hhStart > 5.0) { HoldEnd(false, $"sank back to {Height(v):F0} m in the climb-out on the assist"); return; }
            if (!HeadingHold.Flying) { if (t - _hhStart > 60.0) HoldEnd(false, $"the hold never took the craft: {HeadingHold.Why}"); return; }
            // up to 1500 m on the hold's own climb (8 degrees), then the stages (900 m, tried first, left the cabin flyer level
            // under 200 m over the mountain's rising slopes in its first turn)
            if (!_hhClimbed) { HeadingHold.ClimbDeg = 8.0; if (Height(v) < 1500.0) { if (t - _hhStart > 200.0) HoldEnd(false, $"never climbed to 1500 m on the hold: {Height(v):F0} m"); return; } _hhClimbed = true; Report($"HOLD: took the craft and climbed it to {Height(v):F0} m at {Speed(v):F0} m/s, {t - _hhStart:F0} s after take-off"); }
            _hhH0 = HeadingHold.HeadingDeg; _hhAlt0 = Height(v);
            HoldStageStart(v, t);
        }
        var st = HoldStages[_hhStage];
        double want = (_hhH0 + st.Heading + 360.0) % 360.0;
        HeadingHold.HeadingDeg = want; HeadingHold.ClimbDeg = st.Climb;
        double el = t - _hhStageT0;
        HeadingHold.TestRoll = st.Name == "roll upset" && el < 2.5 ? 1.0 : null;
        double err = ((HeadingHold.NowHeadingDeg - want + 540.0) % 360.0) - 180.0;
        double climbErr = HeadingHold.NowClimbDeg - st.Climb;
        _hhSamples++;
        if (!HeadingHold.Flying) _hhOff++;
        if (double.IsNaN(_hhHdgAt) && Math.Abs(err) < 5.0) _hhHdgAt = el;
        if (double.IsNaN(_hhClimbAt) && Math.Abs(climbErr) < 1.0) _hhClimbAt = el;
        // overshoot: past the heading on the far side from where the turn began
        if (!double.IsNaN(_hhHdgAt) && Math.Sign(err) == _hhTurnSign) _hhOver = Math.Max(_hhOver, Math.Abs(err));
        _hhBank = Math.Max(_hhBank, Math.Abs(HeadingHold.NowBankDeg));
        _hhMinSpeed = Math.Min(_hhMinSpeed, Speed(v));
        if (el > st.Seconds - 10.0)
        {
            var flt = WingFlight.FlightOf(v);
            double3 cmdNow = HeadingHold.CommandFor(v) ?? default;
            _hhTail.Add((Math.Abs(err), HeadingHold.NowClimbDeg, (flt?.Rates.X ?? 0.0) * 180.0 / Math.PI, HeadingHold.NowBankDeg, cmdNow.X, cmdNow.Y, HeadingHold.ClimbFlownDeg));
        }
        if (t >= _hhNext)
        {
            _hhNext = t + 1.0;
            var fl = WingFlight.FlightOf(v);
            Report($"TRACE hold {st.Name} +{el:F0} s: heading {HeadingHold.NowHeadingDeg:000} (want {want:000}, off {err:+0.0;-0.0}), climb {HeadingHold.NowClimbDeg:+0.0;-0.0} (want {st.Climb:+0;-0;0}), " +
                   $"bank {HeadingHold.NowBankDeg:+0;-0;0}, {Speed(v):F0} m/s, {Height(v):F0} m, {(HeadingHold.Flying ? "flying" : "NOT: " + HeadingHold.Why)}, step {HeadingHold.LastStepS * 1000:F0} ms, damping kept {WingFlight.FlightOf(v)?.WarpEase ?? 1.0:F2}, jets {string.Join(" ", JetParts.Jets(v).Select(j => $"{j.Unit.Throttle:F2}/{j.Unit.Applied / 1000:F0}kN/{j.Unit.Supply:F2}"))} active {v.IsAnyEngineActive()} pilot {WingFlight.EngineInputs(v).Throttle:F2}, cmd {HeadingHold.CommandFor(v)?.ToString() ?? "-"}, rates {fl?.Rates.ToString() ?? "-"}");
        }
        if (v.Parts.Parts.Length < _seamParts) { HoldEnd(false, $"something came off in '{st.Name}'"); return; }
        if (Height(v) < 120.0) { HoldEnd(false, $"down to {Height(v):F0} m in '{st.Name}'"); return; }
        if (el < st.Seconds) return;

        // the stage's figures
        double meanErr = _hhTail.Count > 0 ? _hhTail.Average(x => x.HdgErr) : double.NaN;
        double meanClimb = _hhTail.Count > 0 ? _hhTail.Average(x => x.Climb) : double.NaN;
        double spread = _hhTail.Count > 1 ? Math.Sqrt(_hhTail.Average(x => (x.Climb - meanClimb) * (x.Climb - meanClimb))) : double.NaN;
        // The wobble (Rhen, 2026-12-01: "can you also test for oscillations? ... it is not pleasant to watch and makes the
        // craft less efficient"), over the same last ten seconds, when the craft should be steady: how much the nose bobs
        // (the pitch rate's spread, deg/s), how much the wings rock (the bank's spread, deg), and how busy the stick is
        // (its movement each second, pitch and roll, in shares of full travel).
        static double Sd(IEnumerable<double> xs) { var l = xs.ToList(); if (l.Count < 2) return 0.0; double m = l.Average(); return Math.Sqrt(l.Average(x => (x - m) * (x - m))); }
        double qSd = Sd(_hhTail.Select(x => x.Q)), bankSd = Sd(_hhTail.Select(x => x.Bank));
        double tailSeconds = Math.Min(10.0, st.Seconds);
        double busy = 0.0;
        for (int i = 1; i < _hhTail.Count; i++) busy += Math.Abs(_hhTail[i].Stick - _hhTail[i - 1].Stick) + Math.Abs(_hhTail[i].Roll - _hhTail[i - 1].Roll);
        busy /= tailSeconds * Math.Max(1.0, Universe.GetSimulationSpeed());     // per simulated second
        bool calm = qSd < 0.3 && bankSd < 1.0 && busy < 0.5;
        // The climb is scored against the one the hold chose to fly: where the speed or the ground made it fly less than
        // the stage asks (HeadingHold.Easing), that is the hold doing its job (Concordia_005 at 60 % throttle, 2026-12-01).
        double flownMean = _hhTail.Count > 0 ? _hhTail.Average(x => x.Flown) : st.Climb;
        bool ok = _hhOff <= 0.05 * _hhSamples && meanErr < 3.0 && Math.Abs(meanClimb - flownMean) < 1.0 && spread < 0.5 && _hhOver < 10.0 && calm;
        if (st.Name == "engines idle")
            ok = _hhOff <= 0.05 * _hhSamples && _hhMinSpeed > 1.05 * HeadingHold.StallMs && qSd < 1.0 && bankSd < 1.0;
        if (!ok) _hhFails++;
        string line = $"{st.Name}: {(ok ? "good" : "POOR")}, heading within 5 deg after {(double.IsNaN(_hhHdgAt) ? "never" : $"{_hhHdgAt:F0} s")}, climb within 1 deg after {(double.IsNaN(_hhClimbAt) ? "never" : $"{_hhClimbAt:F0} s")}, " +
                      $"overshoot {_hhOver:F1} deg, bank up to {_hhBank:F0}, last 10 s: heading off {meanErr:F1}, climb {meanClimb:+0.0;-0.0} (flying {flownMean:+0.0;-0.0}, spread {spread:F2}), slowest {_hhMinSpeed:F0} m/s (stall {HeadingHold.StallMs:F0}), hold off {_hhOff} of {_hhSamples} frames, height {Height(v):F0} m, warp {Universe.GetSimulationSpeed():F0}x, fuel {v.PropellantMass:F0} kg; wobble: nose {qSd:F2} deg/s, wings {bankSd:F2} deg, stick {busy:F2}/s{(calm ? "" : " TOO MUCH")}";
        _hhResults.Add(line);
        Report("HOLD " + line);
        _hhStage++;
        // a picture of the flight panel's hold row as the last stage starts (exports/screenshots, with the windows)
        if (_hhStage < HoldStages.Length && HoldStages[_hhStage].Name == "roll upset") { FlightHud.ForceOpen = false; HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "ui" }); }
        // Warp stages above GEAR_WARP_MAX (10 unless set) are left out: at 30x the physics step is a quarter of a second, the
        // craft's own fastest motions are integrated past what the step can follow, and it breaks apart (2026-12-01).
        double warpMost = double.TryParse(Environment.GetEnvironmentVariable("GEAR_WARP_MAX"), NumberStyles.Float, CultureInfo.InvariantCulture, out double wm) ? wm : 10.0;
        while (_hhStage < HoldStages.Length && HoldStages[_hhStage].Warp > warpMost) _hhStage++;
        int counted = HoldStages.Count(x => x.Warp <= warpMost);
        if (_hhStage >= HoldStages.Length) { HoldEnd(_hhFails == 0, $"heading hold: {counted - _hhFails} of {counted} stages good"); return; }
        HoldStageStart(v, t);
    }

    private static double _hhStageT0;
    private static int _hhTurnSign;

    private static void HoldStageStart(Vehicle v, double t)
    {
        var st = HoldStages[_hhStage];
        double want = (_hhH0 + st.Heading + 360.0) % 360.0;
        double err0 = ((HeadingHold.NowHeadingDeg - want + 540.0) % 360.0) - 180.0;
        _hhTurnSign = st.Name == "roll upset" ? 0 : err0 < 0.0 ? 1 : -1;            // a turn from below the heading overshoots above it (none for the upset)
        if (Math.Abs(Universe.GetSimulationSpeed() - st.Warp) > 1e-3) Universe.SetSimulationSpeed(st.Warp, alert: false);
        if (st.Name == "engines idle") { _hhThrottle = WingFlight.EngineInputs(v).Throttle; WingFlight.Engines(v, true, 0f); }
        else if (_hhThrottle >= 0f) { WingFlight.Engines(v, true, _hhThrottle); _hhThrottle = -1f; }
        _hhStageT0 = t; _hhNext = t; _hhHdgAt = double.NaN; _hhClimbAt = double.NaN; _hhOver = 0.0; _hhBank = 0.0;
        _hhMinSpeed = double.MaxValue; _hhSamples = 0; _hhOff = 0; _hhTail.Clear();
    }

    private static void HoldEnd(bool pass, string why)
    {
        HeadingHold.Heading = _hhWasHeading;
        HeadingHold.TestOff = true;
        HeadingHold.TestRoll = null;
        HeadingHold.TestArmed = false;
        if (Universe.GetSimulationSpeed() != 1.0) Universe.SetSimulationSpeed(1.0, alert: false);
        _hhStage = -1;
        _towed = null;
        Finish(pass, why);
    }

    private static bool TestAloft(Vehicle v, double climb, double floor)
    {
        // Wings level first: a pull with the craft on its side or its back does not take it up. (The first try had no
        // such step. A roll pulse left the craft upside down, the climb's pull took it down, and it flew into the ground.)
        var (lean, upright) = WingFlight.Bank(v);
        double roll = !upright ? (lean >= 0.0 ? 0.3 : -0.3) : Math.Clamp(1.5 * lean, -0.3, 0.3);
        if (!upright || Math.Abs(lean) > 0.12) { WingFlight.TestCommand = new double3(0.0, roll, 0.0); return false; }
        if (Height(v) < floor) { WingFlight.TestCommand = new double3(Math.Clamp(0.015 * (50.0 - climb), -0.2, 0.35), roll, 0.0); return false; }
        if (Math.Abs(climb) > 12.0) { WingFlight.TestCommand = new double3(Math.Clamp(-0.02 * climb, -0.3, 0.3), roll, 0.0); return false; }
        return true;
    }

    /// <summary>The "trail" mode: when the forced contrail began, and whether its picture has been asked for.</summary>
    private static double _trailStart = double.NaN;
    private static bool _trailShot;

    /// <summary>The "catapult" mode: its stage (0 on the sled, 1 the run, 2 the climb), when that began, and the climb's own figures.</summary>
    private static int _catStage;
    private static double _catMark, _catNext, _catRocketAt = double.NaN, _catMaxAlt, _catMaxSpeed, _catPrevGamma = double.NaN, _catGammaRate, _catFrame;
    private static double _catWant = double.NaN, _catTrim, _catStick;
    private static bool _catCut;
    private static int _catBurn;                       // 0 the burn up, 1 the coast, 2 the burn that rounds the orbit off
    private static float _catThrottle = 1f;
    private static double _catFull;                    // the engines' thrust at full throttle, N, as measured
    /// <summary>
    /// The timelapse (Rhen, 2026-11-25: "can you record a timelapse of the spaceplane reaching orbit once it's
    /// ready?"): with GEAR_FILM=1 the catapult test takes a picture a second from the sled to the orbit, the camera
    /// swinging slowly round the craft, for tools/scenario_ksa.sh to join into a film afterwards.
    /// </summary>
    private static readonly bool _catFilm = Environment.GetEnvironmentVariable("GEAR_FILM") == "1";
    private static readonly System.Diagnostics.Stopwatch _catClock = System.Diagnostics.Stopwatch.StartNew();
    private static double _catShot;
    private static int _catShots;

    /// <summary>
    /// How often the film takes a picture, s, and where they go. The game names a picture by the second it was saved
    /// in, so two in one second would be one file; each is moved, once it is written, into a folder of the film's own
    /// under a running number, which frees the name. That is what lets the film have more than a picture a second
    /// (Rhen, 2026-11-25: "make it ~15% longer with more frames").
    /// </summary>
    private const double FilmEvery = 1.0 / 1.15;
    private static readonly string _filmFrom = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Kitten Space Agency", "exports", "screenshots");
    private static readonly string _filmTo = System.IO.Path.Combine(_filmFrom, "film");
    private static DateTime _filmBegan = DateTime.MaxValue;
    private static double _filmSwept;
    private static int _filmKept;

    /// <summary>Moves the film's finished pictures into its folder, in the order they were taken.</summary>
    private static void FilmSweep(double settledS)
    {
        try
        {
            System.IO.Directory.CreateDirectory(_filmTo);
            foreach (string f in System.IO.Directory.GetFiles(_filmFrom, "ksa_*.png").OrderBy(x => x, StringComparer.Ordinal))
            {
                DateTime written = System.IO.File.GetLastWriteTime(f);
                if (written < _filmBegan || (DateTime.Now - written).TotalSeconds < settledS) continue;
                try { System.IO.File.Move(f, System.IO.Path.Combine(_filmTo, $"f_{_filmKept + 1:D5}.png"), true); _filmKept++; }
                catch (System.IO.IOException) { break; }               // still being written: next time, and none after it out of turn
            }
        }
        catch (Exception e) { Log.Error($"film: {e.Message}"); }
    }

    private static void CatapultFilm(double since, bool onSled)
    {
        if (!_catFilm) return;
        // Nothing of the interface in the film (Rhen, 2026-11-25: "have the UI completly removed"). The game's own
        // switch, off for the whole flight and not only for the frame a picture is taken in: taken off for one frame,
        // the places where windows had been came out as smeared patches (the clouds there are built up over many
        // frames, and had been hidden). CatapultOver puts it back.
        Program.DrawUI = false;
        if (_filmBegan == DateTime.MaxValue) _filmBegan = DateTime.Now;
        if (Program.GetOrbitController().View is { } view)
        {
            // behind and to one side at first, to see the sled; then a slow swing round the craft, from a little above
            view.Azimuth = 2.5 + 0.006 * Math.Max(since, 0.0);
            view.Elevation = -0.18;
            view.DistancePower = onSled ? 2.4 : 3.2;
        }
        double now = _catClock.Elapsed.TotalSeconds;
        if (now - _filmSwept > 0.2) { _filmSwept = now; FilmSweep(0.3); }
        if (now - _catShot < FilmEvery || Program.Instance.IsScreenshotCaptureActive) return;
        _catShot = now;
        _catShots++;
        HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "" });
    }
    /// <summary>
    /// The film of an automatic landing (Rhen, 2026-11-27: "can you record a timelapse video of an autopilot landing
    /// for both aircraft?"). With GEAR_FILM=1 the "autoland" and "catland" modes take pictures as the catapult film
    /// does, with nothing of the interface in them:
    ///   - the camera follows from behind and a little to one side, looking the way the craft flies (the game's own
    ///     follow camera in its Surface frame, where the angle round the craft is counted from east toward north),
    ///     closes in down the run-in, and swings round to the side for the touch-down and the roll;
    ///   - a picture every 1.7 s round the circuit and every 0.9 s down the run-in;
    ///   - from 1500 m before the strip to the stop the GAME is run at a quarter speed, so that the same picture
    ///     every 0.9 s is one every 0.2 s of the landing. (A test may change the game's clock; the mod itself never
    ///     does. Finish puts it back.)
    /// </summary>
    private static double _filmAz = double.NaN, _filmSide = 0.55, _filmElev = -0.2, _filmDist = 3.4, _filmWas = double.NaN, _filmHeading;
    private static bool _filmSlow;

    private static void LandFilm(Vehicle v)
    {
        if (!_catFilm || v.Orbit.Parent is not Celestial body) return;
        Program.DrawUI = false;
        if (_filmBegan == DateTime.MaxValue) _filmBegan = DateTime.Now;
        double now = _catClock.Elapsed.TotalSeconds;
        double step = double.IsNaN(_filmWas) ? 0.0 : Math.Clamp(now - _filmWas, 0.0, 0.2);
        _filmWas = now;
        AutoLand.Stage stage = AutoLand.Now;
        bool landing = stage is AutoLand.Stage.Flare or AutoLand.Stage.Rollout or AutoLand.Stage.Stopped
                       || (stage == AutoLand.Stage.Final && AutoLand.Along > -1500.0 && AutoLand.Over < 150.0);
        if (Program.GetOrbitController().View is { } view)
        {
            doubleQuat toCcf = body.GetCci2Ccf();
            double3 pos = v.Orbit.StateVectors.PositionCci.Transform(toCcf), vel = v.GetSurfaceVelocityCci().Transform(toCcf);
            double3 up = pos.Normalized(), east = double3.Cross(double3.UnitZ, up).Normalized(), north = double3.Cross(up, east);
            double ve = double3.Dot(vel, east), vn = double3.Dot(vel, north);
            if (ve * ve + vn * vn > 9.0) _filmHeading = Math.Atan2(vn, ve);
            else { double3 nose = WingFlight.NoseCcf(v); _filmHeading = Math.Atan2(double3.Dot(nose, north), double3.Dot(nose, east)); }
            var (side, elev, dist) = stage switch
            {
                AutoLand.Stage.Final => landing ? (0.75, -0.09, 2.8) : (0.3, -0.14, 3.0),
                AutoLand.Stage.Flare => (1.05, -0.06, 2.5),
                AutoLand.Stage.Rollout or AutoLand.Stage.Stopped => (1.3, -0.06, 2.4),
                _ => (0.55, -0.2, 3.4),
            };
            double ease = Math.Min(1.0, step / 2.5);
            _filmSide += (side - _filmSide) * ease; _filmElev += (elev - _filmElev) * ease; _filmDist += (dist - _filmDist) * ease;
            double want = _filmHeading + _filmSide;
            _filmAz = double.IsNaN(_filmAz) ? want : _filmAz + Math.Atan2(Math.Sin(want - _filmAz), Math.Cos(want - _filmAz)) * Math.Min(1.0, step / 0.6);
            view.ReferenceFrame = CameraReferenceFrame.Surface;
            view.Azimuth = _filmAz; view.Elevation = _filmElev; view.DistancePower = _filmDist;
        }
        if (landing != _filmSlow) { _filmSlow = landing; Universe.SetSimulationSpeed(landing ? 0.25 : 1.0, alert: false); }
        if (now - _filmSwept > 0.2) { _filmSwept = now; FilmSweep(0.3); }
        bool circuit = stage is AutoLand.Stage.Off or AutoLand.Stage.ToFix;
        if (now - _catShot < (circuit ? 2.0 : 1.0) * FilmEvery || Program.Instance.IsScreenshotCaptureActive) return;
        _catShot = now;
        _catShots++;
        HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "" });
    }

    /// <summary>The film's end: the last pictures swept up, the interface and the game's speed put back.</summary>
    private static void FilmOver()
    {
        if (!_catFilm || _filmBegan == DateTime.MaxValue) return;
        System.Threading.Thread.Sleep(1200);
        FilmSweep(0.0);
        Program.DrawUI = true;
        if (_filmSlow) { _filmSlow = false; Universe.SetSimulationSpeed(1.0, alert: false); }
        Report($"FILM: {_catShots} pictures taken, {_filmKept} kept in {_filmTo}");
    }
    private static double _landStopped = double.NaN;
    private static double _catDryAt = double.NaN, _catCutAfter;
    /// <summary>The orbit the catapult test flies for: the path's highest point, m, and the lowest it counts as an orbit, m (above the air).</summary>
    private const double CatapultApoM = 140000.0, CatapultOrbitM = 95000.0;
    private const double CatapultSeconds = 900.0;

    /// <summary>
    /// The LaunchCatapult mod's sled, by name (its Sled class: the craft it holds, and its Launch button). Null if
    /// that mod is not there or the member is not found.
    /// </summary>
    private static object? CatapultSled(string member)
    {
        try
        {
            System.Type? sled = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "LaunchCatapult")?.GetType("LaunchCatapult.Sled");
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            if (sled?.GetProperty(member, any) is { } property) return property.GetValue(null);
            return sled?.GetMethod(member, any, System.Type.EmptyTypes)?.Invoke(null, null);
        }
        catch (Exception) { return null; }
    }

    /// <summary>The catapult test burns the dual-mode engine's oxygen from the release (GEAR_CATAPULT_AIR=1 leaves it to breathe while it can).</summary>
    private static readonly bool _catOxygen = Environment.GetEnvironmentVariable("GEAR_CATAPULT_AIR") != "1";

    private static void CatapultOver()
    {
        WingFlight.TestCommand = null; WingFlight.TestLimit = null; JetParts.TestAttitude = null; JetParts.TestForceOxygen = null;
        if (_catFilm && _filmBegan != DateTime.MaxValue) { System.Threading.Thread.Sleep(1200); FilmSweep(0.0); Program.DrawUI = true; }
    }

    /// <summary>The first climb of a flying test is done (TestAloft), and when the pulse test last found itself level and high, for its two seconds of quiet before a case.</summary>
    private static bool _aloft;
    /// <summary>The "autoland" mode: when the craft was handed to the autolander (NaN before), and how long it is given.</summary>
    private static double _landBegan = double.NaN;
    private static double _landShot;
    private const double LandSeconds = 1500.0;
    private static double _pulReady = double.NaN, _pulT0 = double.NaN;

    private static void PulseClose(Vehicle v, double speed)
    {
        if (_pulCase < 0 || _pulCase >= Pulses.Length) return;
        var (axis, smooth) = Pulses[_pulCase];
        string[] names = { "pitch", "roll", "yaw" };
        var fl = WingFlight.FlightOf(v);
        double control = fl is null ? 0.0 : axis == 0 ? fl.Control.X : axis == 1 ? fl.Control.Y : fl.Control.Z;
        double deg = 180.0 / Math.PI;
        string line = $"{names[axis]}, {(smooth ? "smooth" : "first ")} assist: spin {_pulPeak * deg:F1} deg/s in the pulse; let go, it turned on {_pulAngleMax * deg:F1} deg and ended {_pulAngle * deg:+0.0;-0.0} deg from there " +
                      $"(came back {(_pulAngleMax - Math.Abs(_pulAngle)) * deg:F1}), spin changed sign {_pulTurns} times, still after {_pulSettle:F1} s, {_pulG:F1} g at most and {_pulSide:F1} g sideways (a full rudder was worked out at {(fl?.Yaw.PerStick ?? 0.0):F1} g x {(fl?.Yaw.Trim ?? 0.0):F2}, the yaw stick held to {100 * _pulLet:F0} % at the least), {speed:F0} m/s, surfaces can turn it {control:F1} rad/s2";
        _pulLines.Add(line);
        Report("PULSE " + line);
    }
    private static double _wobStart = double.NaN, _wobTrace, _wobGimbalSum, _wobGimbalSq;
    private static int _wobPhase = -1, _wobN;
    private static readonly double[] _wobSum = new double[3], _wobSq = new double[3], _wobMean = new double[3];
    private static readonly int[] _wobSign = new int[3], _wobCross = new int[3];
    private static readonly List<string> _wobLines = new();

    private static void WobbleClose(Vehicle v, double speed)
    {
        if (_wobPhase < 0 || _wobPhase >= Wobbles.Length || _wobN < 10) return;
        var (name, _, _) = Wobbles[_wobPhase];
        string[] axis = { "pitch", "roll", "yaw" };
        var parts = new List<string>();
        for (int k = 0; k < 3; k++)
        {
            double mean = _wobSum[k] / _wobN, rms = Math.Sqrt(Math.Max(0.0, _wobSq[k] / _wobN - mean * mean)) * 180.0 / Math.PI;
            double period = _wobCross[k] >= 2 ? 2.0 * (WobbleSeconds - 2.0) / _wobCross[k] : 0.0;
            parts.Add($"{axis[k]} {rms:F2} deg/s rms{(period > 0.0 ? $", {period:F1} s a swing" : "")}");
        }
        double gm = _wobGimbalSum / _wobN, gimbal = Math.Sqrt(Math.Max(0.0, _wobGimbalSq / _wobN - gm * gm));
        string line = $"{name}: {string.Join("; ", parts)}; gimbal swings {gimbal:F2} deg rms; {speed:F0} m/s";
        _wobLines.Add(line);
        Report("WOBBLE " + line);
    }

    /// <summary>The ducts mode's shapes: each intake, each engine size, straight, offset, rolled, single and pair, short and long.</summary>
    private static readonly DuctShape[] DuctShapes =
    {
        new(Length: 2.0, Intake: 0),
        new(Length: 4.0, Up: 0.6, Intake: 3),
        new(Length: 3.0, Side: 0.8, Up: 0.2, RollDeg: 90, Intake: 2),
        new(Length: 3.5, Side: 0.9, RollDeg: 20, Intake: 2, Twin: true, Joined: 0.3),
        new(Length: 3.0, Side: 0.7, Intake: 1, Twin: true),
        new(Length: 1.5, Size: 0, Intake: 0),
        new(Length: 6.0, Up: -1.0, Size: 2, Intake: 3),
        new(Length: 8.0, Side: 1.5, Up: 0.5, Size: 3, Intake: 2, Twin: true, Joined: 0.3),      // for a 3 m engine
        new(Length: 12.0, Side: -2.0, Up: 1.5, RollDeg: -45, Intake: 1),
        // more than one intake the other ways: a pair top and bottom, and three and four round the engine
        new(Length: 3.5, Up: 0.9, Intake: 2, Joined: 0.3, Symmetry: DuctShape.MirrorTopBottom),
        new(Length: 4.0, Side: 0.9, Up: 0.3, Intake: 1, Joined: 0.2, Symmetry: 3),
        new(Length: 4.0, Side: 1.0, Intake: 3, Symmetry: 4),
    };
    private static int _ductStep;
    private static bool _editShot;
    /// <summary>The warp mode's plan: until when (seconds into the phase, by the clock on the wall) the game runs at which speed.</summary>
    private static readonly (double Until, double Speed)[] GroundWarp = { (6.0, 4.0), (12.0, 10.0), (16.0, 4.0), (22.0, 1.0) };
    private static int _gwStage, _gwParts;
    private static double _gwLo, _gwHi;
    private static (bool Ok, string Text)? _editAttach;
    private static bool _editMirrorDone, _editMirrorOk = true;
    private static (bool Ok, string Text)? _editNested;
    /// <summary>The ducts the attach check made: looked at again some seconds on, for the meshes the game then draws for them.</summary>
    private static readonly List<Part> _editMade = new();

    /// <summary>
    /// The attach mode's check, in the editor: a turbojet is taken from the parts list and put down loose,
    /// and an intake and duct is put on its front node the way the engine's section of the mod's window
    /// does it (WingPanelUi.AttachDuct). Passed if the duct is joined to that engine, its engine end is on
    /// the engine's front node, it points the way the engine does, and it counts as an air intake; and if
    /// the craft's own ducts, which stand on its fuselage and on no engine, count as none.
    /// </summary>
    private static (bool Ok, string Text) AttachCheck(PartTree craft)
    {
        if (Program.Editor is not { } ed) return (false, "no editor");
        try
        {
            IGameViewport view = Program.MainViewport;
            var toEgo = ed.EditingSpace.GetMatrixAsmb2Ego(view.GetCamera());
            ed.SpawnPart(ModLibrary.Get<PartTemplate>("ProcAeroParts_Jet_Turbojet"), in toEgo, view);
            if (ed.Highlighted is not { Grabbed: true } engine || JetParts.TypeOf(engine) is null) return (false, "no engine came to hand");
            HarmonyLib.AccessTools.Method(typeof(VehicleEditor), "DropGrabbedPart")!.Invoke(ed, null);       // put down, joined to nothing
            if (WingPanelUi.TestAttachDuct(ed, engine) is not { } duct) return (false, "the duct was not put on the engine (the mod's log has why)");
            Part.Connector front = DuctParts.ConnectorOf(engine, DuctParts.EngineFrontKey)!, outlet = DuctParts.ConnectorOf(duct, DuctParts.OutletKey)!;
            double gap = (front.PositionVehicleAsmb - outlet.PositionVehicleAsmb).Length();
            double3 a = double3.UnitX.Transform(duct.Asmb2ParentAsmb), b = double3.UnitX.Transform(engine.Asmb2ParentAsmb);
            double along = a.X * b.X + a.Y * b.Y + a.Z * b.Z;
            bool joined = ReferenceEquals(DuctParts.EngineOf(duct), engine) && ReferenceEquals(duct.Tree, engine.Tree) && !duct.Grabbed;
            double loose = 0.0;
            int looseN = 0;
            ReadOnlySpan<Part> all = craft.Parts;
            for (int i = 0; i < all.Length; i++)
                if (DuctParts.Is(all[i]) && DuctParts.EngineOf(all[i]) is null) { looseN++; loose += JetParts.IntakeArea(all[i]); }
            double3 az = double3.UnitZ.Transform(duct.Asmb2ParentAsmb), bz = double3.UnitZ.Transform(engine.Asmb2ParentAsmb);
            double upright = az.X * bz.X + az.Y * bz.Y + az.Z * bz.Z;
            bool ok = joined && gap < 1e-3 && along > 0.999 && upright > 0.999 && JetParts.IntakeArea(duct) > 0.5 && loose == 0.0;
            string text = $"a duct put on a loose turbojet's front: {(joined ? "joined to it" : "NOT joined to it")}, {gap * 1000:F1} mm between the two nodes, pointing {along:F3} along the engine and {upright:F3} upright with it, " +
                          $"set for a {2 * DuctParts.Read(duct).Shape.EngineRadius:g} m engine, {JetParts.IntakeArea(duct):F2} m2 of intake; the craft's {looseN} ducts on no engine give {loose:F2} m2";
            // and on an engine in a stack, its front node taken: the craft's own first jet engine
            Part? stacked = null;
            for (int i = 0; i < all.Length; i++)
                if (JetParts.TypeOf(all[i]) is not null && DuctParts.ConnectorOf(all[i], DuctParts.EngineFrontKey)?.Connection is not null && DuctParts.On(all[i]) is null) { stacked = all[i]; break; }
            if (stacked is null) return (ok, text + "; no engine with its front taken on this craft to try");
            if (WingPanelUi.TestAttachDuct(ed, stacked) is not { } second) return (false, text + "; on the craft's stacked engine the duct was NOT put on (the mod's log has why)");
            Part.Connector taken = DuctParts.ConnectorOf(stacked, DuctParts.EngineFrontKey)!;
            double gap2 = (taken.PositionVehicleAsmb - second.PositionParentAsmb).Length();
            double3 cx = double3.UnitX.Transform(second.Asmb2ParentAsmb), dx = double3.UnitX.Transform(stacked.Asmb2ParentAsmb);
            double3 cz = double3.UnitZ.Transform(second.Asmb2ParentAsmb), dz = double3.UnitZ.Transform(stacked.Asmb2ParentAsmb);
            double along2 = cx.X * dx.X + cx.Y * dx.Y + cx.Z * dx.Z, upright2 = cz.X * dz.X + cz.Y * dz.Y + cz.Z * dz.Z;
            DuctShape shape2 = DuctParts.Read(second).Shape;
            bool ok2 = ReferenceEquals(DuctParts.EngineOf(second), stacked) && ReferenceEquals(second.Tree, stacked.Tree) && !second.Grabbed && gap2 < 1e-3 && along2 > 0.999 && upright2 > 0.999
                       && JetParts.IntakeArea(second) > 0.0 && taken.Connection is not null && shape2.Count == 2;
            _editMade.Add(duct);
            _editMade.Add(second);
            return (ok && ok2, text + $"; on the craft's {stacked.Template.Id}, whose front is joined to {taken.Connection!.OtherPart(stacked).Template.Id}: {(ok2 ? "hung on it" : "NOT right")}, {gap2 * 1000:F1} mm from its front node, " +
                               $"pointing {along2:F3} along it and {upright2:F3} upright, {shape2.Count} intakes {shape2.Side:F2} m either side, {JetParts.IntakeArea(second):F2} m2 of intake");
        }
        catch (Exception e) { return (false, $"it threw: {e.GetBaseException().Message}"); }
    }
    private static readonly List<int> _ductBad = new();

    /// <summary>
    /// The jets mode's stages: its name, when it ends (seconds into the phase), the air the engines are told they
    /// are in (null: the real air) as density, pressure, speed of sound, speed, temperature, and an attitude key held down.
    /// </summary>
    private static readonly (string Name, double Until, (float, float, float, float, float)? Air, ThrusterMapFlags? Key)[] JetStages =
    {
        ("start", 1.5, null, null),
        ("ground", 7.0, null, null),
        ("pitch", 10.0, null, ThrusterMapFlags.PitchUp),
        ("yaw", 13.0, null, ThrusterMapFlags.YawLeft),
        ("cruise", 17.0, (0.364f, 22632f, 295.1f, 250.8f, 216.6f), null),          // 11 km, Mach 0.85
        ("transonic", 20.0, (0.364f, 22632f, 295.1f, 339.4f, 216.6f), null),       // 11 km, Mach 1.15: past the hybrid's own top speed, inside its boost
        ("supersonic", 25.0, (0.312f, 19399f, 295.1f, 472.2f, 216.6f), null),      // 12 km, Mach 1.6
        ("mach4", 28.0, (0.040f, 2549f, 298.4f, 1193.6f, 221.6f), null),           // 25 km, Mach 4
        ("space", 33.0, (0.002f, 149.1f, 329.8f, 2143.7f, 270.6f), null),          // 45 km, Mach 6.5
        ("back", 38.0, null, null),
        ("starved", 42.0, null, null),            // real air, and no air intake at all (JetParts.TestSupply 0): the intakes' rule
    };
    /// <summary>The jets mode, for an electric engine: at the end of each stage, the batteries' charge (0 to 1), the motor's draw (W), whether it was boosting, and what the motor pushed with by itself (N).</summary>
    private static readonly Dictionary<string, (float Charge, float Draw, bool Boost, double Push)> _jetElectric = new();
    private static readonly Dictionary<string, (double Applied, double Flow, double Model, double Open, double Supersonic, double Rocket, bool RocketMode, int Plume, bool Trailing, float Pitch, float Yaw, double Propellant)> _jetNotes = new();
    private static int _jetStage, _jetShot;
    private static double _jetT0 = double.NaN;
    private static float _jetAsked;
    private static readonly Dictionary<string, float> _jetAskedIn = new();
    /// <summary>The jets mode's pictures: when (seconds into the phase), and the camera's azimuth and elevation (see Looks).</summary>
    private static readonly (double At, double Azimuth, double Elevation)[] JetShots = { (4.6, 0.8, 0.1), (6.4, 5.5, 0.0), (9.4, 0.8, 0.1), (12.4, 0.8, -0.5), (30.4, 0.8, 0.1), (32.2, 5.5, 0.0) };   // the third and fourth with the gimbal hard over: pitch, then yaw
    private static float _jetPitch, _jetYaw;


    public static void Load()
    {
        try
        {
            if (!File.Exists(RequestPath)) return;
            // One test a line: craft, location, mode. More than one line is a batch, run one after another in
            // this one launch (Rhen, 2026-11-24: "try and do multiple tests in one game launch it's
            // interupting me a lot"; each launch takes the screen and slows the PC).
            Queue.Clear();
            foreach (string line in File.ReadAllLines(RequestPath))
                if (line.Trim().Length > 0) Queue.Enqueue(line.Trim());
            File.Delete(RequestPath);
            if (Queue.Count == 0) return;
            _batch = Queue.Count;
            string[] f = Queue.Dequeue().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            _craft = f[0];
            _location = f[1];
            // full: drop, retract, extend, tow, coast, brake (steer if it can); roll: drop, then straight to
            // the tow (a craft whose pods hang at different heights must not retract on the ground).
            _mode = f.Length > 2 ? f[2] : "full";
            // The tests' craft carry no air intakes and are about the engines: the jets are given all the air
            // they want (JetParts.TestSupply). Not where the craft is handed to Rhen, in the editor or on
            // the runway: there the intakes rule as they do in play.
            JetParts.TestSupply = _mode == "edit" || _mode == "spawn" ? null : 1f;
            // The flight tests fly on the plain stability assist whatever Rhen's panel says (HeadingHold.TestOff).
            HeadingHold.TestOff = !(_mode == "edit" || _mode == "spawn");
            // a heading-hold test cut short (a craft lost) gives the panel's HOLD back here, before the next test flies
            if (_hhStage >= 0) { HeadingHold.Heading = _hhWasHeading; _hhStage = -1; }
            _phase = Phase.WaitWorld;
            Clock.Restart();
            Report($"REQUEST craft={_craft} location={_location} mode={_mode}" + (_batch > 1 ? $" (test 1 of {_batch})" : ""));
        }
        catch (Exception e)
        {
            Finish(false, $"bad request: {e.Message}");
        }
    }

    public static void Tick()
    {
        if (_phase is Phase.Off or Phase.Done) return;
        double t = Clock.Elapsed.TotalSeconds;
        try
        {
            Vehicle? v = _phase >= Phase.Spawned ? Find() : null;
            // The ride, every frame: how fast the craft moves up and down, and how high it gets.
            if (v is not null && _phase is Phase.Extend or Phase.Settle or Phase.Coast)
            {
                double vs = double3.Dot(v.GetSurfaceVelocityCci(), v.Orbit.StateVectors.PositionCci.Normalized());
                _vsMax = Math.Max(_vsMax, vs);
                _vsSq += vs * vs;
                _vsN++;
                _hMax = Math.Max(_hMax, Height(v));
            }
            switch (_phase)
            {
                case Phase.WaitWorld:
                    if (Universe.CurrentSystem is null || t < 8.0) return;
                    // "icons": the parts-list picture of every part of this mod and the cockpit mod, on IconSheet's
                    // window over the vehicle editor, one screenshot a page (with the windows: flag "ui").
                    // (Not over the editor: the game's screenshot command is "not available in the editor". The pictures are
                    // made while the game loads, so the flight scene shows the same ones.)
                    if (_mode == "icons")
                    {
                        if (double.IsNaN(_iconsAt)) { _iconsAt = t; IconSheet.Page = 0; IconSheet.Show = true; return; }
                        // each page: 3 s up, then its picture, then 2 s for the game to write the file before the next
                        // page or the end (the first run closed the game before its one picture was written)
                        if (t - _iconsAt < 3.0) return;
                        if (!_iconsShot)
                        {
                            _iconsShot = true;
                            HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "ui" });
                            Report($"ICONS page {IconSheet.Page + 1} of {IconSheet.Pages} photographed");
                            return;
                        }
                        if (t - _iconsAt < 5.0) return;
                        _iconsAt = t; _iconsShot = false;
                        if (++IconSheet.Page < IconSheet.Pages) return;
                        IconSheet.Show = false;
                        var all = IconSheet.Ours();
                        var none = all.Where(p => p.Thumbnail is null).Select(p => p.Id).ToList();
                        // The paint schemes (tools/paint_variants.py): every head lists its variants, and every variant
                        // has the head's name and as many components (crew, control, tanks: inherited through Parent).
                        int heads = 0, members = 0;
                        var bad = new List<string>();
                        foreach (PartTemplate p in all.Where(p => p.HasVariants && !p.IsHiddenVariant))
                        {
                            heads++;
                            foreach (PartTemplate m in p.Variants.Where(m => m != p))
                            {
                                members++;
                                if (m.Components.Count != p.Components.Count || m.DisplayName != p.DisplayName)
                                    bad.Add($"{m.Id} ({m.Components.Count} components, '{m.DisplayName}'; head {p.Components.Count}, '{p.DisplayName}')");
                            }
                        }
                        Report($"PAINT {heads} parts with paint variants, {members} variants{(bad.Count > 0 ? "; differ from their head: " + string.Join("; ", bad.Take(8)) : ", each like its head")}");
                        if (bad.Count > 0) none.Add("paint variants that differ from their head");
                        Finish(none.Count == 0, $"{all.Count} parts, {all.Count - none.Count} with a picture{(none.Count > 0 ? "; none for " + string.Join(", ", none) : "")}");
                        return;
                    }
                    if (_mode == "edit" || _mode == "attach")
                    {
                        // Only open the vehicle editor with the craft loaded, for Rhen to work on it.
                        // "edit" opens it the way the game's own Open in Editor does (VehicleLaunchMenu.OpenInEditor): as a
                        // new vehicle. With the flag alone the game makes the editor for the craft being flown
                        // (Program.OnFrameEditor, newVehicle: false), and an editor for an existing craft has no LAUNCH window
                        // and no crew assignment (VehicleEditor.DrawLaunchUi returns at once). Rhen, 2026-12-06: "when you
                        // launched it last time i had no access to the launch button or crew assignment."
                        if (_mode == "edit" && Program.Editor is null)
                        {
                            Program.LaunchMenuFlag = false;
                            Program.Editor = new VehicleEditor(Program.ControlledVehicle, newVehicle: true);
                            Program.ControlledVehicle = null;
                        }
                        Program.EditorFlag = true;
                        if (Program.Editor is not { } ed) { if (t > 60.0) Finish(false, "the vehicle editor never opened"); return; }
                        VehicleSaves.Refresh();
                        VehicleSave? wanted = null;
                        foreach (VehicleSave sv in VehicleSaves.AsSpan())
                            if (sv.Id == _craft) wanted = sv;
                        if (wanted?.Load(Program.MainViewport) is not { } loaded) { Finish(false, $"no craft '{_craft}' to open in the editor"); return; }
                        ed.LoadVehicle(loaded);
                        // A craft with a procedural duct: its editor window is put up for the duct and watched for a
                        // few seconds before the verdict (the window had never been drawn in a test).
                        Part? duct = null;
                        { ReadOnlySpan<Part> all = loaded.Parts; for (int i = 0; i < all.Length; i++) if (DuctParts.Is(all[i])) { duct = all[i]; break; } }
                        // a jet engine's row clicked, then the duct's: the outliner shows one part's settings at a time (WingPanelUi.Focus),
                        // so the engine's section is drawn for a frame and the duct's for the rest
                        {
                            ReadOnlySpan<Part> all = loaded.Parts;
                            for (int i = 0; i < all.Length; i++)
                                if (JetParts.TypeOf(all[i]) is not null) { WingPanelUi.EngineDrawn = 0; WingPanelUi.SelectEngine(all[i]); break; }
                        }
                        if (duct is not null)
                        {
                            DuctPanelUi.Drawn = 0;
                            DuctPanelUi.LastError = null;
                            DuctPanelUi.Select(duct);
                        }
                        if (duct is not null)
                        {
                            _editShot = false;
                            _editAttach = null;
                            _editMirrorDone = false;
                            _editMirrorOk = true;
                            _editNested = null;
                            _editMade.Clear();
                            Report($"EDIT: editor open with {_craft}, {loaded.Parts.Length} parts; the duct's window asked for");
                            Next(Phase.EditLook, t);
                            return;
                        }
                        Finish(true, $"editor open with {_craft}, {loaded.Parts.Length} parts");
                        return;
                    }
                    // Daylight for the test (Rhen, 2026-11-23: "so when you run your automated tests
                    // there is light"; a new game starts with Kilimanjaro in the dark). If the Sun is
                    // down where the craft will stand, the game's own warp runs the clock on 12 hours
                    // first. Only here, in the test: the mods themselves never touch the clock.
                    if (!Daylit(t)) return;
                    // "pad" or "pad3": onto a launch pad's deck (the game's own spawn code adds the deck's height).
                    if (_location.StartsWith("pad", StringComparison.Ordinal))
                    {
                        var pads = GearParts.PadList((Celestial)Universe.CurrentSystem.HomeBody!);
                        for (int k = 0; k < pads.Count; k++)
                            if (k < 12 || pads[k].DeckOverTerrain < 20.0)
                                Report($"PAD {k}: lat {pads[k].Lat:F4} lon {pads[k].Lon:F4}, footprint {pads[k].Footprint:F0} m, deck {pads[k].DeckOverTerrain:F2} m over its terrain");
                        int pick = _location.Length > 3 && int.TryParse(_location[3..], out int n2) ? n2 : 0;
                        if (pick < 0 || pick >= pads.Count) { Finish(false, $"no launch pad {pick} (there are {pads.Count})"); return; }
                        _onPad = true;
                        var (north, east) = PadSurface.Profile((Celestial)Universe.CurrentSystem.HomeBody!, pick);
                        Report($"PAD {pick} surface over its origin, every 10 m from -120 to +120 m, north line: {north}");
                        Report($"PAD {pick} surface over its origin, every 10 m from -120 to +120 m, east line:  {east}");
                        _location = string.Create(CultureInfo.InvariantCulture, $"{pads[pick].Lat:F6},{pads[pick].Lon:F6}");
                    }
                    // "site:Name": at a launch site of that name, by the site's own latitude and longitude.
                    if (_location.StartsWith("site:", StringComparison.Ordinal))
                    {
                        string siteKey = _location[5..].Replace('_', ' ');
                        var homeBody = (Celestial)Universe.CurrentSystem.HomeBody!;
                        if (homeBody.GetLocation(siteKey) is not { } site) { Finish(false, $"no launch site '{siteKey}'"); return; }
                        _location = string.Create(CultureInfo.InvariantCulture, $"{site.Latitude.ToDegrees():F6},{site.Longitude.ToDegrees():F6}");
                        Report($"SITE '{siteKey}' is at {_location}");
                    }
                    string[] ll = _location.Split(',');
                    double spawnUp = 0.3;
                    // "lat,lon,deck": onto whatever pad surface is there (a runway on piers, where the
                    // game's own spawn rule puts the craft on the ground under it).
                    if (ll.Length > 2 && ll[2] == "deck")
                    {
                        var home = (Celestial)Universe.CurrentSystem.HomeBody!;
                        double? top = PadSurface.TopOver(home, home.GetDirCcfFromLatLon(double.Parse(ll[0], CultureInfo.InvariantCulture), double.Parse(ll[1], CultureInfo.InvariantCulture)));
                        Report($"DECK at {ll[0]},{ll[1]}: {(top is { } tp ? $"{tp:F2} m over the terrain" : "no pad surface found")}");
                        if (top is null) { Finish(false, "no pad surface at that place to spawn on"); return; }
                        spawnUp = top.Value + 0.5;
                    }
                    // "airhold": the craft put down AirStartM over the ground at AirStartSpeed, flying level, gear up: for a
                    // craft whose take-off the test pilot cannot fly (Rhen's SimplePassenger, 2026-12-01), so the heading
                    // hold can still be flown on it.
                    double startSpeed = 0.0;
                    if (_mode == "airhold") { spawnUp = AirStartM; startSpeed = AirStartSpeed; }
                    SpawnCraft(_craft, double.Parse(ll[0], CultureInfo.InvariantCulture), double.Parse(ll[1], CultureInfo.InvariantCulture), spawnUp, startSpeed);
                    // Low: a heavy pod far out on one joint broke off a 2 m drop (GearPodTest2's wide-body nose).
                    Report($"SPAWN requested at {_location}, {spawnUp:F1} m up");
                    Next(Phase.Spawned, t);
                    return;
                case Phase.Spawned:
                    if (v is null) { if (t - _phaseStart > 60.0) Finish(false, "craft never appeared"); return; }
                    Program.ControlledVehicle = v;
                    if (_mode == "airhold")
                    {
                        GearParts.Set(v, up: true);
                        foreach (var (_, _, gu) in GearParts.Gear(v)) gu.Runtime.Sequencer.Snap(true);
                        TestFill(v);
                        // Full power, unless GEAR_THROTTLE names this craft ("Showcase_Viper=0.7,..."): at full power the Viper ran
                        // dry in ten minutes and stalled in the half turn, and at 0.7 the 80 t Concordia_005 could not hold its
                        // speed level and the hold traded height for it down to the sea (2026-12-01).
                        float airThrottle = 1f;
                        foreach (string pair in (Environment.GetEnvironmentVariable("GEAR_THROTTLE") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            string[] kv = pair.Split('=');
                            if (kv.Length == 2 && kv[0].Trim() == _craft && float.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float th)) airThrottle = Math.Clamp(th, 0.1f, 1f);
                        }
                        WingFlight.Engines(v, true, airThrottle);
                        v.Parts.SequenceList.ActivateNextSequence(v);
                        _seamParts = v.Parts.Parts.Length;
                        Report($"SPAWNED in the air: {Height(v):F0} m up at {Speed(v):F0} m/s, {_seamParts} parts, engines lit at {100 * airThrottle:F0} %");
                        Next(Phase.AirHold, t);
                        return;
                    }
                    GearParts.Set(v, up: false);
                    int n = GearParts.Gear(v).Count();
                    Report($"SPAWNED with {n} gear units");
                    if (n == 0) { Finish(false, "no gear parts on the craft (did the parts load?)"); return; }
                    if (WingScenario.Has(v) && _mode == "full" && _craft.StartsWith("WingTest", StringComparison.Ordinal)) { WingScenario.Begin(v); Next(Phase.Wing, t); return; }
                    _units = n;
                    Next(Phase.Drop, t);
                    return;
                case Phase.Drop:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    // The first second, every frame: how many parts are still aboard and what each gear carries.
                    if (t - _phaseStart < 1.0)
                    {
                        string first = string.Join(" ", GearParts.Gear(v).Select(g => $"{g.Unit.ForceAsmb.Length() / 1000:F0}kN/{g.Unit.Clearance:F2}m"));
                        Report($"FIRST +{t - _phaseStart:F3} s: {v.Parts.Parts.Length} parts, {GearParts.Gear(v).Count()} gear, speed {Speed(v):F2} m/s, height {Height(v):F2} m, deck {GearParts.DeckUnder(v)?.ToString("F2") ?? "none"}, gear {first}");
                    }
                    // Every second of the drop, each gear's reading and the craft's attitude.
                    if (t - _lastTrace >= (_onPad && t - _phaseStart < 4.0 ? 0.25 : 1.0)) { _lastTrace = t; Trace(v, $"drop +{t - _phaseStart:F2} s, {GearParts.Gear(v).Count()} of {_units} gear pods aboard, {v.Parts.Parts.Length} parts{(_onPad ? $", deck under it {GearParts.DeckUnder(v)?.ToString("F2") ?? "none"} m over the terrain" : "")}"); }
                    if (t - _phaseStart < (_mode is "fly" or "flight" or "glimit" or "wobble" or "pulse" or "trail" or "autoland" or "hdghold" or "catapult" or "catland" or "spawn" or "belly" or "look" or "jets" or "ducts" ? 6.0 : 15.0)) return;
                    TestFill(v);
                    if (_mode == "belly")
                    {
                        // Gear up on the ground: the craft comes down on its belly and wings. What the wings'
                        // own colliders and strength make of a gentle knock (WingBody, CrashTolerance).
                        if (double.IsNaN(_bellyAt))
                        {
                            _bellyAt = t; _seamParts = v.Parts.Parts.Length; _bellyHigh = Height(v);
                            GearParts.Set(v, up: true);
                            Report($"BELLY: gear coming up under {_seamParts} parts, {v.TotalMass:F0} kg, centre of mass {_bellyHigh:F2} m up");
                            return;
                        }
                        if (t - _lastTrace >= 1.0) { _lastTrace = t; Report($"TRACE belly +{t - _bellyAt:F0} s: {v.Parts.Parts.Length} parts, centre of mass {Height(v):F2} m up, speed {Speed(v):F2} m/s"); }
                        if (t - _bellyAt < 12.0) return;
                        int left = v.Parts.Parts.Length;
                        double sank = _bellyHigh - Height(v);
                        Finish(left == _seamParts && sank > 0.3 && sank < 6.0 && Speed(v) < 0.5,
                            $"gear up on the runway: {left} of {_seamParts} parts aboard, came down {sank:F2} m and lies at {Speed(v):F2} m/s");
                        return;
                    }
                    if (_mode == "ducts")
                    {
                        _ductStep = -1;
                        _ductBad.Clear();
                        Report($"DUCTS: {v.Parts.Parts.Length} parts, {DuctParts.ReadySlots} duct meshes built as the craft was loaded");
                        Next(Phase.Ducts, t);
                        return;
                    }
                    if (_mode == "jets")
                    {
                        _seamParts = v.Parts.Parts.Length;
                        _flyStaged = false; _flyPresses = 0;
                        _jetNotes.Clear();
                        _jetStage = -1;
                        _jetT0 = double.NaN;
                        _jetPitch = _jetYaw = 0f;
                        Report($"JETS: {_seamParts} parts, {JetParts.Jets(v).Count} jet engines, mass {v.TotalMass:F0} kg; held on the runway, engines on");
                        Next(Phase.Jets, t);
                        return;
                    }
                    if (_mode == "look")
                    {
                        // Pictures for checking how a part looks and moves in the game, which no number here can
                        // tell (docs/parts/19_ksa_mod.md: a pod drawn rolled 90 degrees passed every measured test).
                        _lookShot = -1;
                        Report($"LOOK: {v.Parts.Parts.Length} parts; {Looks.Length} pictures into Documents/My Games/Kitten Space Agency/exports/screenshots");
                        Next(Phase.Look, t);
                        return;
                    }
                    if (_mode is "catapult" or "catland")
                    {
                        _landBegan = double.NaN;
                        _catStage = 0; _catMark = t; _catNext = 0.0; _catRocketAt = double.NaN; _catMaxAlt = _catMaxSpeed = 0.0; _catPrevGamma = double.NaN; _catGammaRate = 0.0; _catWant = double.NaN; _catTrim = 0.0; _catStick = 0.0; _catCut = false; _catDryAt = double.NaN; _catCutAfter = 0.0; _catBurn = 0; _catThrottle = 1f; _catFull = 0.0; _catShots = 0;
                        Next(Phase.Catapult, t);
                        return;
                    }
                    if (_mode == "spawn")
                    {
                        // Only put the craft there and let it settle: Rhen flies it (2026-11-23).
                        SeatPilot(v);
                        State(v, "settled, handed to the pilot");
                        HelmCheck(v);
                        Finish(true, $"spawned and settled: {v.Parts.Parts.Length} parts, {GearParts.Gear(v).Count()} of {_units} gear, speed {Speed(v):F2} m/s");
                        return;
                    }
                    if (_mode is "fly" or "flight" or "glimit" or "wobble" or "pulse" or "trail" or "autoland" or "hdghold")
                    {
                        _landBegan = double.NaN;
                        _flightFuel0 = double.NaN;
                        _flightPrevTime = double.NaN;
                        _pullStart = double.NaN;
                        _wobStart = double.NaN; _wobPhase = -1; _wobLines.Clear();
                        _pulStart = double.NaN; _pulCase = -1; _pulLines.Clear();
                        _aloft = false; _pulReady = double.NaN; _pulT0 = double.NaN;
                        _trailStart = double.NaN; _trailShot = false;
                        // A take-off (Rhen, 2026-11-23: "ignite the engine and hold S to pull up after some
                        // speed"): engines lit at full throttle, then the pitch-up command once it is fast
                        // enough, watched until every wheel is well clear of the ground or the runway is gone.
                        _seamStart = v.Orbit.StateVectors.PositionCci.Transform(((Celestial)v.Orbit.Parent).GetCci2Ccf());
                        _seamParts = v.Parts.Parts.Length;
                        _flyAir = double.NaN;
                        _flyPulled = false;
                        _flyHold = double.NaN;
                        _flyStaged = false; _flyPresses = 0;
                        State(v, "before the take-off");
                        Report($"FLY: {_seamParts} parts, {_units} gear, mass {v.TotalMass:F0} kg, speed {Speed(v):F2} m/s; engines on");
                        Next(Phase.Fly, t);
                        return;
                    }
                    State(v, "after drop");
                    // (A gear pod that came off leaves the craft: then there is nothing to stand on.)
                    if (GearParts.Gear(v).Count() < _units) { Finish(false, $"{_units - GearParts.Gear(v).Count()} of {_units} gear pods came off the craft during the drop"); return; }
                    if (_onPad)
                    {
                        // On a launch pad: every tyre must be carrying on the deck, the craft upright and still.
                        double? deck = GearParts.DeckUnder(v);
                        double h = Height(v);
                        bool good = deck is not null && AllTouching(v) && Speed(v) < 0.3 && Upright(v) > 0.9;
                        // Height() is already over the deck where there is one
                        string padLine = $"on a launch pad: deck {deck?.ToString("F2") ?? "none"} m over the terrain, centre of mass {(deck is not null ? $"{h:F2} m over the deck" : "no deck")}, every gear carrying {AllTouching(v)}, speed {Speed(v):F2} m/s, upright {Upright(v):F2}, on rails {v.Situation.IsOnRails()}";
                        if (!good) { Finish(false, padLine); return; }
                        Report("PASS " + padLine);
                        // Then the whole routine on the deck: retract, extend, taxi, brake, steer.
                    }
                    else if (!AllTouching(v) || Speed(v) > 0.3) { Finish(false, "did not settle on its gear after the drop"); return; }
                    _restHeight = Height(v);
                    Report($"PASS drop: settled on every gear, centre of mass {_restHeight:F2} m over the height map");
                    if (_mode == "warp")
                    {
                        _gwStage = -1;
                        _gwLo = _gwHi = _restHeight;
                        _gwParts = v.Parts.Parts.Length;
                        Next(Phase.Warp, t);
                        return;
                    }
                    if (_mode == "seam")
                    {
                        // A long straight run along the way the gear rolls, as an engine would push it
                        // (Rhen, 2026-11-23: the gear snags crossing a seam between runway pieces and
                        // the craft is destroyed). Watched four times a second for anything coming off.
                        double3 ahead = double3.Zero;
                        ahead += GearParts.NoseAndTop(v).Nose;
                        ahead = ahead.Length() > 1e-3 ? ahead.Normalized() : new double3(0.0, 0.0, -1.0);
                        _towed = v;
                        _tow = ahead * (SeamAccel * v.TotalMass);
                        _seamStart = v.Orbit.StateVectors.PositionCci.Transform(((Celestial)v.Orbit.Parent).GetCci2Ccf());
                        _seamParts = v.Parts.Parts.Length;
                        _seamWorst = 0.0;
                        // The surface ahead, every 10 cm for the length of the run: every step and every hole in it.
                        try
                        {
                            var bodyNow = (Celestial)v.Orbit.Parent;
                            doubleQuat toCcf = doubleQuat.Concatenate(doubleQuat.Concatenate(v.Body2Cce, bodyNow.GetCci2Cce().Inverse()), bodyNow.GetCci2Ccf());
                            double3 fwdCcf = ahead.Transform(toCcf).Normalized(), upCcf = _seamStart.Normalized();
                            fwdCcf = (fwdCcf - double3.Dot(fwdCcf, upCcf) * upCcf).Normalized();
                            double? last = null;
                            int holes = 0, steps = 0;
                            double worstStep = 0.0;
                            for (double along = -20.0; along <= SeamLength; along += 0.1)
                            {
                                double3 at = _seamStart + fwdCcf * along + upCcf * 1.0;
                                double? c = PadSurface.Clearance(bodyNow, at, 4.0);
                                if (c is null) { if (holes++ < 12) Report($"SCAN hole in the surface {along:F1} m ahead"); last = null; continue; }
                                double h = 1.0 - c.Value;
                                if (last is { } l && Math.Abs(h - l) > 0.02)
                                {
                                    worstStep = Math.Max(worstStep, Math.Abs(h - l));
                                    if (steps++ < 30) Report($"SCAN step of {(h - l) * 100:+0.0;-0.0} cm in the surface {along:F1} m ahead");
                                }
                                last = h;
                            }
                            Report($"SCAN done: {steps} steps over 2 cm (largest {worstStep * 100:F1} cm) and {holes} holes in {SeamLength:F0} m, sampled every 10 cm along the craft's line");
                        }
                        catch (Exception e) { Report($"SCAN failed: {e.Message}"); }
                        Report($"SEAM run: tow {SeamAccel:F1} m/s/s along vehicle {ahead.X:F2} {ahead.Y:F2} {ahead.Z:F2}, {_seamParts} parts, {_units} gear, mass {v.TotalMass:F0} kg");
                        Next(Phase.Seam, t);
                        return;
                    }
                    if (_mode == "roll")
                    {
                        _towed = v;
                        _tow = new double3(0.0, 0.0, -1.5 * v.TotalMass);
                        Next(Phase.Tow, t);
                        return;
                    }
                    GearParts.Set(v, up: true);
                    _limit = Limit(v);
                    Next(Phase.Retract, t);
                    return;
                case Phase.Retract:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (GearParts.Gear(v).All(g => g.Unit.Runtime.Sequencer.Gear >= 1f && g.Unit.Runtime.Sequencer.Doors <= 0f))
                    {
                        State(v, "retracted");
                        Report($"PASS retract in {t - _phaseStart:F1} s: gear up, doors shut");
                        GearParts.Set(v, up: false);
                        Next(Phase.Extend, t);
                    }
                    else if (t - _phaseStart > _limit) { State(v, "retract timed out"); Finish(false, "gear did not retract in time"); }
                    return;
                case Phase.Extend:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (t - _lastTrace >= 1.0) { _lastTrace = t; Trace(v, $"extend +{t - _phaseStart:F0} s"); }
                    if (GearParts.Gear(v).All(g => g.Unit.Runtime.Sequencer.Gear <= 0f && g.Unit.Runtime.Sequencer.Doors >= 1f))
                    {
                        State(v, "extended");
                        Report($"PASS extend in {t - _phaseStart:F1} s: gear down, doors open");
                        Next(Phase.Settle, t);
                    }
                    else if (t - _phaseStart > _limit) { State(v, "extend timed out"); Finish(false, "gear did not extend in time"); }
                    return;
                case Phase.Settle:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (t - _lastTrace >= 2.0) { _lastTrace = t; Trace(v, $"settle +{t - _phaseStart:F0} s, on rails {v.Situation.IsOnRails()}"); }
                    if (t - _phaseStart < 10.0) return;
                    State(v, "after extending");
                    double hNow = Height(v);
                    bool bottomed = GearParts.Gear(v).Any(g => g.Unit.Runtime.Stroke >= 0.98f * g.Unit.Runtime.Model.Oleo.Stroke);
                    bool ok = AllTouching(v) && Speed(v) < 0.3 && !bottomed && Math.Abs(hNow - _restHeight) < 0.15;
                    if (!ok)
                    {
                        Finish(false, $"not back on its gear after extending: centre of mass {hNow:F2} m (was {_restHeight:F2}), bottomed {bottomed}, on rails {v.Situation.IsOnRails()}");
                        return;
                    }
                    Report($"PASS standing on every gear again, centre of mass {hNow:F2} m (was {_restHeight:F2})");
                    Report($"RIDE extending under the craft: fastest rise {_vsMax:F2} m/s, highest {(_hMax - _restHeight) * 100:F1} cm over where it rests");
                    // Tow it forward (vehicle -Z, the gear parts' +X) at 1.5 m/s/s to 4 m/s.
                    _towed = v;
                    _tow = new double3(0.0, 0.0, -1.5 * v.TotalMass);
                    _maxSpeed = 0.0;
                    Next(Phase.Tow, t);
                    return;
                case Phase.Warp:
                {
                    // Standing on its gear through a time warp, as a player waiting for daylight has it (Rhen,
                    // 2026-11-25: the gear "broke beause it was night time and i had to use time warp, once moving
                    // through the 10x -> 4x speeds"): 4x, 10x, back to 4x, then normal speed. At 4x and up a physics
                    // step is too long for the gear's spring, and the gear is held (GearParts.Hold). Passed if the
                    // craft neither sinks nor jumps more than 10 cm at any time, ends within 5 cm of where it
                    // stood, on every gear, with every part it had.
                    if (v is null) { Universe.SetSimulationSpeed(1.0); Finish(false, "craft lost during the time warp"); return; }
                    double into = t - _phaseStart;
                    int stage = GroundWarp.Length;
                    for (int i = 0; i < GroundWarp.Length; i++) if (into < GroundWarp[i].Until) { stage = i; break; }
                    double h = Height(v);
                    if (stage != _gwStage)
                    {
                        if (_gwStage >= 0)
                            Report($"WARP {GroundWarp[_gwStage].Speed:g}x over: centre of mass {h:F2} m (stood at {_restHeight:F2}), lowest so far {_gwLo:F2}, highest {_gwHi:F2}, speed {Speed(v):F2} m/s, " +
                                   $"gear {string.Join(" ", GearParts.Gear(v).Select(g => $"{g.Unit.ForceAsmb.Length() / 1000:F0}kN{(g.Unit.Holding ? " held" : "")}"))}, on rails {v.GetPhysicsStatesMutable().Props.Situation.IsOnRails()}");
                        _gwStage = stage;
                        Universe.SetSimulationSpeed(stage < GroundWarp.Length ? GroundWarp[stage].Speed : 1.0);
                    }
                    _gwLo = Math.Min(_gwLo, h);
                    _gwHi = Math.Max(_gwHi, h);
                    if (stage < GroundWarp.Length) return;
                    bool whole = v.Parts.Parts.Length == _gwParts;
                    bool stood = whole && AllTouching(v) && _restHeight - _gwLo < 0.10 && _gwHi - _restHeight < 0.10 && Math.Abs(h - _restHeight) < 0.05;
                    Finish(stood, $"time warp on the ground: stood at {_restHeight:F2} m, went as low as {_gwLo:F2} and as high as {_gwHi:F2}, ended at {h:F2}; " +
                               $"{(AllTouching(v) ? "on every gear" : "NOT on every gear")}, {v.Parts.Parts.Length} of {_gwParts} parts");
                    return;
                }
                case Phase.EditLook:
                {
                    // the duct's window in the editor: drawn every frame without an error, and a picture with the windows on it
                    if (!_editShot && t - _phaseStart > 3.0)
                    {
                        _editShot = true;
                        HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "ui" });
                    }
                    // The craft's mirrored pairs of wings and gear, as they came out of the file: not one may be moved by the
                    // mod's mirroring when it first looks at them (the mirror plane is read from where the pair stands).
                    // Not in "edit": that mode opens the editor for Rhen to work in, and this check is not a look. It puts
                    // every pair through MirrorPair, so when it fails it has moved the copies of the craft he is about to
                    // edit (2026-12-06, SimplePassenger_012: 5 pairs, one copy moved 7.4 m in Rhen's session). It still
                    // runs in "attach", which is a test.
                    if (_mode == "edit") _editMirrorDone = true;
                    if (!_editMirrorDone && t - _phaseStart > 1.0 && Program.Editor?.EditingSpace.Parts is { } loadedCraft)
                    {
                        _editMirrorDone = true;
                        var (moved, pairs) = WingPanelUi.TestMirrorOnLoad(loadedCraft);
                        _editMirrorOk = moved < 0.01;
                        Report($"{(_editMirrorOk ? "PASS" : "FAIL")} mirrored pairs on a loaded craft stay where they were saved: {pairs} pairs, the furthest copy moved {moved * 100:F1} cm");
                    }
                    if (_mode == "attach" && _editAttach is null && t - _phaseStart > 1.5 && Program.Editor?.EditingSpace.Parts is { } craft)
                    {
                        _editAttach = AttachCheck(craft);
                        Report($"{(_editAttach.Value.Ok ? "PASS" : "FAIL")} {_editAttach.Value.Text}");
                    }
                    // a wing hung with symmetry on a wing that is one of a mirrored pair: four parts, none stacked (2026-12-07)
                    if (_mode == "attach" && _editAttach is not null && _editNested is null && t - _phaseStart > 2.5 && Program.Editor is { } nestEd && nestEd.EditingSpace.Parts is { } nestCraft)
                    {
                        try { _editNested = WingPanelUi.TestNestedMirror(nestEd, nestCraft); }
                        catch (Exception e) { _editNested = (false, $"nested mirror: {e.GetType().Name}: {e.Message}"); }
                        Report($"{(_editNested.Value.Ok ? "PASS" : "FAIL")} {_editNested.Value.Text}");
                    }
                    if (t - _phaseStart < 6.0) return;
                    // every part this mod's jet work added, looked up in the game's library by its id
                    // (every engine at every size, the duct, and the four intakes at the four sizes: 37 parts)
                    var ids = JetParts.PartIds.Append("ProcAeroParts_Duct");
                    var wanted = ids.Concat(from k in new[] { "Pitot", "Cone", "Ramp", "Chin" } from z in new[] { "0p5m", "1p0m", "2p0m", "3p0m" } select $"ProcAeroParts_Intake_{k}_{z}").ToList();
                    var absent = wanted.Where(id => { try { return ModLibrary.Get<PartTemplate>(id) is null; } catch { return true; } }).ToList();
                    // The editor is left only for a test that follows in the same launch. Alone, this is also how the
                    // editor is opened for Rhen (--keep), and closing it under them is not wanted.
                    // the ducts the attach check put on: each has its mesh by now, in the shape it was given (a duct is drawn a frame or two after it is shaped)
                    if (_editMade.Count > 0)
                    {
                        bool drawn = _editMade.All(d => DuctParts.MeshOf(d) is not null && DuctParts.Shown(d) == DuctParts.Read(d).Shape);
                        Report($"{(drawn ? "PASS" : "FAIL")} the {_editMade.Count} ducts put on engines are drawn: {string.Join("; ", _editMade.Select(d => DuctParts.MeshOf(d) is { } m ? $"{m.Indices.Count / 3} triangles, reaching {m.Max.X:F2} m ahead" : "no mesh"))}");
                        if (!drawn) _editAttach = (false, "a duct put on an engine was not drawn");
                    }
                    if (Queue.Count > 0) Program.EditorFlag = false;
                    Finish(DuctPanelUi.Drawn > 30 && DuctPanelUi.LastError is null && absent.Count == 0 && (_editAttach?.Ok ?? true) && (_editNested?.Ok ?? true) && _editMirrorOk,
                        $"editor: the duct's window drew {DuctPanelUi.Drawn} frames{(DuctPanelUi.LastError is null ? " without an error" : ", error: " + DuctPanelUi.LastError)}, a jet engine's section {WingPanelUi.EngineDrawn}; " +
                        $"{wanted.Count - absent.Count} of {wanted.Count} new parts are in the game's library{(absent.Count > 0 ? ", missing " + string.Join(", ", absent) : "")}");
                    return;
                }
                case Phase.Ducts:
                {
                    // The procedural duct reshaped in place, as the editor's window does it (DuctPanelUi: the shape
                    // snapped to its saved steps, written into the part's Scale, the mesh rebuilt in its slot). One
                    // duct of the craft is taken through DuctShapes, three seconds each: the mesh on show must
                    // become the new shape's, with a sane number of triangles and a section that does not vanish,
                    // and the game's screenshot records it.
                    if (v is null) { Finish(false, "craft lost during the duct test"); return; }
                    Part? duct = null;
                    { ReadOnlySpan<Part> all = v.Parts.Parts; int seen = 0; for (int i = 0; i < all.Length; i++) if (DuctParts.Is(all[i]) && seen++ == 1) { duct = all[i]; break; } }
                    if (duct is null) { Finish(false, "no second duct on this craft"); return; }
                    if (Program.GetOrbitController().View is { } view) { view.Azimuth = 0.8; view.Elevation = -0.25; view.DistancePower = 0.6; view.OffsetPart = duct; }
                    int step = (int)((t - _phaseStart) / 3.0);
                    if (step != _ductStep)
                    {
                        // what the shape just shown came to
                        if (_ductStep >= 0)
                        {
                            DuctShape asked = DuctCodec.Snap(DuctShapes[_ductStep]);
                            DuctShape? shown = DuctParts.Shown(duct);
                            DuctMesh? mesh = DuctParts.MeshOf(duct);
                            int tris = mesh is null ? 0 : mesh.Indices.Count / 3;
                            bool good = shown == asked && DuctParts.Read(duct).Shape == asked && tris > 1500 && tris < 20000 && mesh!.AreaMin > 0.2 && mesh.AreaMax < 3.0
                                        && mesh.Max.X > (float)asked.Length - 0.01f;
                            if (!good) _ductBad.Add(_ductStep);
                            Report($"DUCTS {_ductStep} {(good ? "ok" : "WRONG")}: asked {asked.Kind} {asked.Length:F2} m, side {asked.Side:F2}, up {asked.Up:F2}, roll {asked.RollDeg:F0}, {(asked.Count == 1 ? "single" : asked.Twin ? "pair" : asked.Symmetry == DuctShape.MirrorTopBottom ? "pair top and bottom" : $"{asked.Count} round")}, engine {2 * asked.EngineRadius:g} m; " +
                                   $"shown {(shown is null ? "its stock mesh" : shown == asked ? "that shape" : "another shape")}, {tris} triangles, section {100 * (mesh?.AreaMin ?? 0):F0} to {100 * (mesh?.AreaMax ?? 0):F0} % of the engine's face, reaches {mesh?.Max.X ?? 0:F2} m ahead");
                            HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "" });
                        }
                        _ductStep = step;
                        if (step >= DuctShapes.Length)
                        {
                            Finish(_ductBad.Count == 0 && v.Parts.Parts.Length >= 3, $"duct reshaped in place: {DuctShapes.Length - _ductBad.Count} of {DuctShapes.Length} shapes came out right");
                            return;
                        }
                        DuctParts.SetShape(duct, DuctCodec.Snap(DuctShapes[step]));
                    }
                    return;
                }
                case Phase.Jets:
                {
                    // The jet engines taken through what a short flight off a runway cannot reach, without leaving
                    // the runway. The craft is held (brakes, and a pull at its centre of mass equal to the thrust
                    // the game is applying) with its engines at full throttle, and the engines are told, stage
                    // by stage, that the air around them is something else (JetParts.TestAir). Only the air
                    // reading is replaced; throttle, thrust, fuel, nozzle, plume and mode are the code that runs
                    // in play, and the thrust and fuel flow checked are the ones the game itself applies.
                    void Stop() { JetParts.TestAir = null; _towed = null; BrakeOverride = null; WingFlight.Engines(v!, false, 0f); JetParts.TestAttitude = null; WingFlight.Attitude(v!, ThrusterMapFlags.None); }
                    if (v is null) { JetParts.TestAir = null; JetParts.TestAttitude = null; _towed = null; BrakeOverride = null; Finish(false, "craft lost during the jet engine test"); return; }
                    var jets = JetParts.Jets(v);
                    if (jets.Count == 0) { Stop(); Finish(false, "no jet engine on this craft"); return; }
                    var (_, type, unit) = jets[0];
                    WingFlight.Engines(v, true, 1f);
                    if (!_flyStaged && t - _phaseStart > 0.5 && !v.IsAnyEngineActive()) { _flyStaged = true; v.Parts.SequenceList.ActivateNextSequence(v); }
                    BrakeOverride = true;
                    double3 ahead = double3.Zero;
                    ahead += GearParts.NoseAndTop(v).Nose;
                    _towed = v;
                    _tow = (ahead.Length() > 1e-3 ? ahead.Normalized() : double3.UnitX) * -jets.Sum(j => j.Unit.Applied + j.Unit.Push);
                    // By the game's clock, not the wall's. With the graphics card full the game ran at a quarter of its
                    // speed: a three second stage was 0.7 s of flying, the gimbal had not moved when its stage ended and
                    // the tanks had hardly drained, and two engines failed checks they pass (2026-11-25).
                    double gameNow = Universe.GetElapsedSeconds();
                    if (double.IsNaN(_jetT0)) _jetT0 = gameNow;
                    double into = gameNow - _jetT0;
                    int stage = JetStages.Length;
                    for (int i = 0; i < JetStages.Length; i++) if (into < JetStages[i].Until) { stage = i; break; }
                    if (stage != _jetStage)
                    {
                        // what the stage that just ended came to, then the next one's air and keys
                        if (_jetStage >= 0)
                        {
                            var done = JetStages[_jetStage];
                            _jetElectric[done.Name] = (unit.Charge, unit.DrawW, unit.Boost, unit.Push);
                            _jetAskedIn[done.Name] = _jetAsked;
                            // each gimbal as the game's controller has it: the nozzles it knows, its thrust, what it is commanded and where it stands
                            if (ModuleStateful<GimbalController, GimbalControllerState, EmptyStruct, EmptyStruct>.TryGetFrom(v.Parts.States, out var gimbalStates))
                                foreach (GimbalController gc in v.Parts.Modules.Get<GimbalController>())
                                    if ((uint)gc.StatesIdx < (uint)gimbalStates.States.Length)
                                    {
                                        GimbalControllerState gs = gimbalStates.States[gc.StatesIdx];
                                        Report($"JETS {done.Name} gimbal on {gc.Gimbal.Parent.Id}: {gc.Data.Nozzles.Count} nozzles, the game's own full thrust {gc.Data.MaximumThrust / 1000:F2} kN, thrust now {gs.TotalThrust / 1000:F1} kN, " +
                                               $"commanded {gs.CommandY:F2} {gs.CommandZ:F2}, stands at {gs.Angles.X * 57.3:F1} {gs.Angles.Y * 57.3:F1} deg, limits {gc.Gimbal.AxisY.MaxAngle * 57.3:F0} {gc.Gimbal.AxisZ.MaxAngle * 57.3:F0}");
                                    }
                            // what the game's flight computer makes of the gimbals: it steers an axis with them only if they give a tenth of what the craft's thrusters do
                            var fc = v.FlightComputer;
                            Report($"JETS {done.Name} flight computer: gimbal authority {fc.TvcTorqueAuthority.X:G3} {fc.TvcTorqueAuthority.Y:G3} {fc.TvcTorqueAuthority.Z:G3}, thrusters' {fc.RcsTorqueAuthority.X:G3} {fc.RcsTorqueAuthority.Y:G3} {fc.RcsTorqueAuthority.Z:G3}, " +
                                   $"steering with {fc.ActiveControlSystem.X} {fc.ActiveControlSystem.Y} {fc.ActiveControlSystem.Z}, gimballed thrust {fc.Tvcs.ThrustCurrent / 1000:F1} kN, " +
                                   $"torque range + {fc.Tvcs.TorqueRangePositive.X:G3} {fc.Tvcs.TorqueRangePositive.Y:G3} {fc.Tvcs.TorqueRangePositive.Z:G3} - {fc.Tvcs.TorqueRangeNegative.X:G3} {fc.Tvcs.TorqueRangeNegative.Y:G3} {fc.Tvcs.TorqueRangeNegative.Z:G3}; most gimbal pitch {_jetPitch:F1} yaw {_jetYaw:F1}; trim {string.Join(" ", fc.Tvcs.TrimAngles.AsSpan().ToArray().Select(q => $"{q.X * 57.3:F1}/{q.Y * 57.3:F1}"))} deg, can thrust {fc.Tvcs.CanThrust}, thrust max {fc.Tvcs.ThrustMax / 1000:F1} kN, mode {fc.AttitudeMode}");
                            _jetNotes[done.Name] = (unit.Applied, unit.AppliedFlow, unit.Now.Thrust, unit.Value[0], unit.Value[1], unit.Value[2], unit.RocketMode, unit.Plume, unit.Trailing, _jetPitch, _jetYaw, v.PropellantMass);
                            Report($"JETS {done.Name}: {JetParts.Describe(v)}; most gimbal this stage pitch {_jetPitch:F1} yaw {_jetYaw:F1} deg; contrail air {(JetParts.ContrailAir ? "yes" : "no")} (humidity {JetParts.Humidity:F2}), trailing {unit.Trailing}; propellant {v.PropellantMass:F1} kg; {v.Parts.Parts.Length} parts, {Speed(v):F1} m/s");
                        }
                        _jetStage = stage;
                        _jetAsked = 0f;
                        _jetPitch = _jetYaw = 0f;
                        if (stage < JetStages.Length) JetParts.TestAir = JetStages[stage].Air;
                        JetParts.TestSupply = stage < JetStages.Length && JetStages[stage].Name == "starved" ? 0f : 1f;
                    }
                    // Pictures of the engine running, two on air at full thrust and two at the edge of space (a dual-mode
                    // engine is on its oxygen there): where the plume stands against the nozzle is something only a
                    // picture shows (Rhen, 2026-11-25: "the nozzle effect isn't in the right spot for the dual mode engine").
                    if (into < 1.0) _jetShot = 0;
                    for (int i = 0; i < JetShots.Length; i++)
                    {
                        if (into > JetShots[i].At - 1.5 && into < JetShots[i].At + 0.3 && Program.GetOrbitController().View is { } view)
                        {
                            view.Azimuth = JetShots[i].Azimuth;
                            view.Elevation = JetShots[i].Elevation;
                            view.DistancePower = 0.5;
                            view.OffsetPart = jets[0].Part;
                        }
                        if (_jetShot == i && into >= JetShots[i].At)
                        {
                            _jetShot++;
                            // the first picture has the game's windows on it, the mod's among them: the only look at them a test gets
                            HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, i <= 1 ? "ui" : "" });
                            FlightHud.ForceOpen = i == 0;     // the second picture has the flight panel opened
                            Report($"JETS picture {i}: {type.Kind}, azimuth {JetShots[i].Azimuth:F1}, {(unit.RocketMode ? "on oxygen" : "on air")}, the game applies {unit.Applied / 1000:F1} kN");
                        }
                    }
                    // the attitude key for this stage, set every tick as the pilot's held key is
                    JetParts.TestAttitude = stage < JetStages.Length && JetStages[stage].Key is { } held ? held : null;
                    // whether the game's flight computer asks anything of this craft's gimbals at all, this stage
                    if (ModuleStateful<GimbalController, GimbalControllerState, EmptyStruct, EmptyStruct>.TryGetFrom(v.Parts.States, out var asked))
                        foreach (GimbalController gc in v.Parts.Modules.Get<GimbalController>())
                            if ((uint)gc.StatesIdx < (uint)asked.States.Length)
                                _jetAsked = Math.Max(_jetAsked, Math.Max(Math.Abs(asked.States[gc.StatesIdx].CommandY), Math.Abs(asked.States[gc.StatesIdx].CommandZ)));
                    if (stage < JetStages.Length && JetStages[stage].Key is not null && t - _lastTrace >= 0.3)
                    {
                        _lastTrace = t;
                        var fcNow = v.FlightComputer;
                        var props = v.GetPhysicsStatesMutable().Props;
                        Report($"TRACE gimbal {JetStages[stage].Name} +{into:F2} s: asked so far {_jetAsked:F2}, stands at {unit.PitchDeg:F1}/{unit.YawDeg:F1} deg, situation {props.Situation}, motionless {props.MotionlessTime:F1} s, " +
                               $"spin {v.BodyRates.Length() * 57.3:F2} deg/s, mode {fcNow.AttitudeMode}, steering {fcNow.ActiveControlSystem.X} {fcNow.ActiveControlSystem.Y} {fcNow.ActiveControlSystem.Z}, authority {fcNow.TvcTorqueAuthority.Y:G3}, keys {WingFlight.EngineInputs(v).On}");
                    }
                    _jetPitch = Math.Max(_jetPitch, Math.Abs(unit.PitchDeg));
                    _jetYaw = Math.Max(_jetYaw, Math.Abs(unit.YawDeg));
                    if (v.Parts.Parts.Length < _seamParts) { Stop(); Finish(false, $"something came off during the jet engine test: {v.Parts.Parts.Length} of {_seamParts} parts"); return; }
                    if (stage < JetStages.Length) return;
                    Stop();
                    // the verdicts, engine kind by engine kind
                    var note = _jetNotes;
                    bool afterburner = type.Spec.WetThrust > type.Spec.DryThrust, gimbal = type.Nodes.Any(q => q.Swivel != 0);
                    // An electric engine on a craft with next to no fuel: what is tested is the motor running the fan by itself.
                    bool dry = type.Electric is not null && note["ground"].Applied < 500.0 && note["ground"].Flow < 1e-3;
                    var el = _jetElectric;
                    var checks = dry ? new List<(string What, bool Ok, string Text)>
                    {
                        ("out of fuel, the motor alone pushes", el["ground"].Push > 0.3 * type.Spec.DryThrust && note["ground"].Applied < 500.0,
                            $"the motor pushes with {el["ground"].Push / 1000:F1} kN and draws {el["ground"].Draw / 1e6:F2} MW; the game's nozzle gives {note["ground"].Applied / 1000:F1} kN on {note["ground"].Propellant:F2} kg of fuel"),
                        ("the batteries are what it runs on", el["ground"].Charge < el["start"].Charge || el["ground"].Charge <= 0f,
                            $"charge {100 * el["start"].Charge:F0} % at the start, {100 * el["ground"].Charge:F0} % after the ground run, {100 * el["back"].Charge:F0} % at the end"),
                        ("no push where there is no air", el["space"].Push < 1.0, $"{el["space"].Push:F0} N at the edge of space"),
                        ("the flaps are open while it runs", note["ground"].Open > 0.95, $"open {note["ground"].Open:F2}"),
                    }
                    : new List<(string What, bool Ok, string Text)>
                    {
                        ("thrust on the ground", note["ground"].Applied > 5e3 && Math.Abs(note["ground"].Applied - note["ground"].Model) < 0.05 * note["ground"].Model + 500.0,
                            $"the game applies {note["ground"].Applied / 1000:F1} kN, the model asks {note["ground"].Model / 1000:F1} kN"),
                        ("fuel is burned", note["ground"].Flow > 0.01 && note["start"].Propellant - note["yaw"].Propellant > 0.5,
                            $"{note["ground"].Flow:F3} kg/s; the tanks went from {note["start"].Propellant:F1} to {note["yaw"].Propellant:F1} kg"),
                        ("thinner air, less thrust", note["cruise"].Applied > 500.0 && note["cruise"].Applied < 0.7 * note["ground"].Applied,
                            $"{note["cruise"].Applied / 1000:F1} kN at 11 km and Mach 0.85 against {note["ground"].Applied / 1000:F1} kN on the ground"),
                        ("no thrust and no fuel at the edge of space", type.Dual || (note["space"].Applied < 1.0 && note["space"].Flow < 1e-4 && note["space"].Plume == 2),
                            type.Dual ? "(it goes over to oxygen there: next line)" : $"{note["space"].Applied:F0} N, {note["space"].Flow:F4} kg/s, plume {(note["space"].Plume == 2 ? "off" : "ON")}"),
                        ("alight again in real air", note["back"].Applied > 5e3 && !note["back"].RocketMode, $"{note["back"].Applied / 1000:F1} kN, {(note["back"].RocketMode ? "still on oxygen" : "on air")}"),
                    };
                    if (dry) { foreach (var (what, good, text) in checks) Report($"{(good ? "PASS" : "FAIL")} jet {type.Kind}, out of fuel: {what}: {text}"); Finish(checks.All(c => c.Ok), $"jet engine test, {type.Kind} on electricity alone: {checks.Count(c => c.Ok)} of {checks.Count} checks"); return; }
                    if (afterburner) checks.Add(("the nozzle opens with the afterburner", note["ground"].Open > 0.95 && note["ground"].Plume == 1, $"open {note["ground"].Open:F2}, afterburner plume {(note["ground"].Plume == 1 ? "on" : "OFF")}"));
                    bool flat = type.Nodes.Any(q => q.Swivel == 2) && !type.Nodes.Any(q => q.Swivel == 1);      // a flat nozzle steers up and down only
                    // A gimbal the game's flight computer asks nothing of is not the engine's to answer for, and is said so.
                    // (That happened to the hybrids while their gimbal had no yaw at all: KSA's allocator will not use a
                    // one-axis gimbal on a craft whose centre of mass is a little to one side. tools/gen_jet_xml.py has it.)
                    bool gimbalAsked = _jetAskedIn.GetValueOrDefault("pitch") > 0.01f || _jetAskedIn.GetValueOrDefault("yaw") > 0.01f;
                    if (gimbal && !gimbalAsked) Report($"NOTE jet {type.Kind}: the game's flight computer asked nothing of this craft's gimbals for the pitch or the yaw key (cause not known): the gimbal is not checked");
                    if (gimbal && gimbalAsked) checks.Add(("the gimbal follows the stick", note["pitch"].Pitch > 1.0 && (flat ? note["yaw"].Yaw < 2.5 : note["yaw"].Yaw > 1.0), $"pitch key: {note["pitch"].Pitch:F1} deg; yaw key: {note["yaw"].Yaw:F1} deg"));
                    if (type.Kind.StartsWith("bigjet", StringComparison.Ordinal)) checks.Add(("the ejector goes to its supersonic shape past Mach 1.3", note["ground"].Supersonic < 0.05 && note["supersonic"].Supersonic > 0.95,
                        $"supersonic control {note["ground"].Supersonic:F2} on the ground, {note["supersonic"].Supersonic:F2} at Mach 1.6"));
                    if (type.Electric is not null)
                    {
                        checks.Add(("the flaps open when it runs", note["ground"].Open > 0.95, $"open {note["ground"].Open:F2}"));
                        checks.Add(("on fuel it runs on its core, and keeps its battery", el["ground"].Draw < 1.0 && el["ground"].Charge > 0.9, $"the motor draws {el["ground"].Draw / 1e6:F2} MW on the ground, battery {100 * el["ground"].Charge:F0} %"));
                        bool spare = el["transonic"].Boost;
                        checks.Add(("past Mach 0.9 it gives thrust only on a boost", spare ? note["transonic"].Applied > 500.0 : note["transonic"].Applied < 1.0,
                            $"at Mach 1.15 with the batteries at {100 * el["transonic"].Charge:F0} %: {(spare ? "boosting" : "no boost")}, {note["transonic"].Applied / 1000:F1} kN, drawing {el["transonic"].Draw / 1e6:F2} MW"));
                    }
                    if (type.Kind.StartsWith("turbofan", StringComparison.Ordinal) || type.Electric is not null) checks.Add(("flamed out at Mach 1.6", note["supersonic"].Applied < 1.0 && note["supersonic"].Plume == 2, $"{note["supersonic"].Applied:F0} N at Mach 1.6, plume {(note["supersonic"].Plume == 2 ? "off" : "ON")}"));
                    if (type.Kind.StartsWith("turbofan", StringComparison.Ordinal)) checks.Add(("a contrail only in contrail air", note["cruise"].Trailing == JetParts.JetContrailWas && !note["ground"].Trailing,
                        $"trailing {note["cruise"].Trailing} in cold air where the made-up humidity {(JetParts.JetContrailWas ? "is over" : "is under")} the threshold; not trailing on the warm ground"));
                    if (type.Dual)
                    {
                        checks.Add(("still breathing at Mach 4", !note["mach4"].RocketMode && note["mach4"].Applied > 500.0, $"{note["mach4"].Applied / 1000:F1} kN, {(note["mach4"].RocketMode ? "on oxygen" : "on air")}"));
                        checks.Add(("over to oxygen at the edge of space", note["space"].RocketMode && note["space"].Rocket > 0.95 && note["space"].Applied > 2e4 && note["space"].Model == 0.0,
                            $"{(note["space"].RocketMode ? "on oxygen" : "still on air")}, shutters {note["space"].Rocket:F2}, the game's rocket gives {note["space"].Applied / 1000:F1} kN and burns {note["space"].Flow:F2} kg/s"));
                        checks.Add(("back to air, shutters open", note["back"].Rocket < 0.05, $"shutters {note["back"].Rocket:F2}"));
                    }
                    // the air intakes' rule (JetModel.AirSupply), with the craft's intakes taken away: nothing on fuel in air,
                    // the dual mode over to its oxygen, the hybrid on its motor
                    if (!dry && note.ContainsKey("starved"))
                    {
                        var starved = note["starved"];
                        if (type.Dual) checks.Add(("with no air intake it goes over to its oxygen", starved.RocketMode && starved.Applied > 2e4, $"{(starved.RocketMode ? "on oxygen" : "still on air")}, {starved.Applied / 1000:F1} kN"));
                        else if (type.Electric is not null) checks.Add(("with no air intake its motor has the fan", el["starved"].Push > 0.3 * type.Spec.DryThrust && starved.Applied < 500.0,
                            $"the motor pushes with {el["starved"].Push / 1000:F1} kN, the game's nozzle gives {starved.Applied / 1000:F1} kN, battery {100 * el["starved"].Charge:F0} %"));
                        else checks.Add(("with no air intake it gives nothing", starved.Applied < 1.0 && starved.Flow < 1e-4, $"{starved.Applied:F0} N, {starved.Flow:F4} kg/s"));
                    }
                    foreach (var (what, good, text) in checks) Report($"{(good ? "PASS" : "FAIL")} jet {type.Kind}: {what}: {text}");
                    Finish(checks.All(c => c.Ok), $"jet engine test, {type.Kind}: {checks.Count(c => c.Ok)} of {checks.Count} checks");
                    return;
                }
                case Phase.AirHold:
                    if (v is null) { HoldEnd(false, "craft lost in the air start"); return; }
                    // (The stage is fired once, at the spawn. Pressed again while the engines spooled, up to five times, it fired
                    // whatever else Concordia_005's stages hold and the craft was lost, 2026-12-01.)
                    if (t - _phaseStart < 0.5) return;
                    HoldTest(v, t);
                    return;
                case Phase.Look:
                {
                    if (v is null) { JetParts.Test = null; Finish(false, "craft lost while its pictures were being taken"); return; }
                    // Each picture: the view and the engines' pose are set, a second and a half goes by for
                    // the camera and the parts to get there, then the game's own screenshot is asked for.
                    int shot = (int)((t - _phaseStart) / 2.0);
                    if (shot >= Looks.Length) { JetParts.Test = null; Finish(true, $"pictures taken: {Looks.Length}"); return; }
                    var look = Looks[shot];
                    JetParts.Test = (look.Open, look.Open, look.Open, (float)(look.SwivelDeg * Math.PI / 180.0), (float)(look.SwivelDeg * Math.PI / 180.0));
                    if (Program.GetOrbitController().View is { } view)
                    {
                        view.Azimuth = look.Azimuth;
                        view.Elevation = look.Elevation;
                        view.DistancePower = look.Distance;
                        // about the first jet engine or duct aboard, not the craft's middle: that is what the pictures are of
                        // the middle duct if the craft has ducts (the duct test craft), else its first jet engine
                        // a gear half first, if the craft has one (its doors and fold, 2026-12-01)
                        Part? subject = null;
                        { ReadOnlySpan<Part> all = v.Parts.Parts; for (int i = 0; i < all.Length; i++) if (ModuleGear.SidesOf(all[i]) is not null) { subject = all[i]; break; } }
                        if (subject is null) { ReadOnlySpan<Part> all = v.Parts.Parts; int seen = 0; for (int i = 0; i < all.Length; i++) if (DuctParts.Is(all[i]) && seen++ == 1) { subject = all[i]; break; } }
                        subject ??= JetParts.Jets(v).Select(j => j.Part).FirstOrDefault();
                        if (subject is not null) view.OffsetPart = subject;
                    }
                    if (shot != _lookShot && t - _phaseStart - 2.0 * shot > 1.5)
                    {
                        _lookShot = shot;
                        HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "" });
                        if (shot == 0) Report($"LOOK: {DuctParts.ReadySlots} duct meshes built");
                        Report($"LOOK {shot}: azimuth {look.Azimuth:F2}, elevation {look.Elevation:F2}, distance setting {look.Distance:F1}, nozzle {look.Open:F0}, swivel {look.SwivelDeg:F0} deg");
                    }
                    return;
                }
                case Phase.Catapult:
                {
                    // A ride off the launch catapult and a climb under power (Rhen, 2026-11-25: "can you design a
                    // spaceplane that launches from the catapult?"). The craft is put down at the catapult's own launch
                    // site (GEAR_LOCATION="site:Kilimanjaro_Catapult"), where the LaunchCatapult mod's sled picks it
                    // up; that mod is spoken to by name (CatapultSled), so this one does not need it to build.
                    //   0  on the sled: gear up; once it is stowed and the sled holds the craft, the launch is asked for
                    //   1  the run: nothing is touched (a craft with an engine lit drops off the sled's rails)
                    //   2  let go: engines lit at full, stabilisation on, load held to 3 g, and the climb flown:
                    //      the pitch stick holds a climb angle that is steeper the harder the air presses (to get out
                    //      of thick air before the game's 200 kPa breaks the craft, then flatter to gain speed),
                    //      the roll stick keeps the wings level
                    // Logged every two seconds. It ends CatapultSeconds after the release, or when the craft is lost.
                    if (v is null) { CatapultOver(); Finish(false, $"craft lost, stage {_catStage}, {t - _catMark:F0} s into it; it had reached {_catMaxAlt / 1000:F1} km and {_catMaxSpeed:F0} m/s"); return; }
                    double cAlt = v.Orbit.StateVectors.PositionCci.Length() - ((Celestial)v.Orbit.Parent).MeanRadius, cSpeed = Speed(v);
                    double cUp = double3.Dot(v.GetSurfaceVelocityCci(), v.Orbit.StateVectors.PositionCci.Normalized());
                    var cJets = JetParts.Jets(v);
                    WingFlight.Flight? cf = WingFlight.FlightOf(v);
                    if (_catStage == 0)
                    {
                        GearParts.Set(v, true);
                        if (t - _catMark > 3.0 && GearParts.AllStowed(v) && ReferenceEquals(CatapultSled("Held"), v))
                        {
                            CatapultSled("RequestLaunch");
                            _catStage = 1; _catMark = t;
                            Report($"CATAPULT: gear stowed, on the sled, launch asked for: {v.TotalMass / 1000:F1} t, {v.PropellantMass / 1000:F1} t of it propellant, {v.Parts.Parts.Length} parts");
                        }
                        else if (t - _catMark > 90.0) { CatapultOver(); Finish(false, $"the catapult never had the craft ready: sled holds {(CatapultSled("Held") is Vehicle h ? h.Id : "nothing")}, gear stowed {GearParts.AllStowed(v)}"); }
                        return;
                    }
                    if (_catStage == 1)
                    {
                        CatapultFilm(t - _catMark - 17.0, onSled: true);
                        if (CatapultSled("Held") is null && _mode == "catland")
                        {
                            // "catland": the spaceplane brought back (Rhen, 2026-11-26: "keep working until you're able to get
                            // the spaceplane to land"). Let go by the catapult at the weight it lands at (GEAR_FUEL,
                            // GEAR_OXYGEN), its engine lit and left idling on air, it is handed to the autolander at once:
                            // twice the speed of sound, 5 km up, climbing at 30 degrees and flying away from the runway.
                            _catStage = 3; _catMark = t; _seamParts = v.Parts.Parts.Length;
                            WingFlight.Engines(v, true, 0f);
                            if (!v.IsAnyEngineActive()) v.Parts.SequenceList.ActivateNextSequence(v);
                            JetParts.TestForceOxygen = false;
                            _flightNext = t;
                            Report($"CATAPULT: let go at {cSpeed:F0} m/s, {cAlt / 1000:F2} km up, climbing {cUp:F0} m/s; {v.TotalMass / 1000:F1} t, {v.PropellantMass / 1000:F1} t of it propellant; engine lit and idling");
                        }
                        else if (CatapultSled("Held") is null)
                        {
                            _catStage = 2; _catMark = t; _seamParts = v.Parts.Parts.Length;
                            WingFlight.Engines(v, true, 1f);
                            if (!v.IsAnyEngineActive()) v.Parts.SequenceList.ActivateNextSequence(v);
                            if (v.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual)
                                InputEvents.VehicleInputBuffer.Add(new InputEvents.VehicleInputData { Vehicle = v, Action = InputAction.ToggleStabilization, KeyAction = Brutal.GlfwApi.GlfwKeyAction.Press });
                            WingFlight.TestLimit = 3f;
                            JetParts.TestForceOxygen = _catOxygen;
                            Report($"CATAPULT: let go at {cSpeed:F0} m/s, {cAlt / 1000:F2} km up, climbing {cUp:F0} m/s; engines lit");
                        }
                        else if (t - _catMark > 90.0) { CatapultOver(); Finish(false, "the sled never let the craft go"); }
                        return;
                    }
                    if (_catStage == 3) { LandFilm(v); LandWatch(v, t, cSpeed); return; }
                    double since = t - _catMark;
                    CatapultFilm(since, onSled: false);
                    _catMaxAlt = Math.Max(_catMaxAlt, cAlt); _catMaxSpeed = Math.Max(_catMaxSpeed, cSpeed);
                    bool onOxygen = cJets.Count > 0 && cJets.All(j => j.Unit.RocketMode);
                    if (onOxygen && double.IsNaN(_catRocketAt)) { _catRocketAt = since; Report($"CATAPULT +{since:F0} s: the engine is on its oxygen at {cAlt / 1000:F1} km, {cSpeed:F0} m/s"); }
                    double gamma = Math.Asin(Math.Clamp(cUp / Math.Max(cSpeed, 1.0), -1.0, 1.0));
                    double frameS = Math.Clamp(t - _catFrame, 1e-3, 0.2);
                    _catFrame = t;
                    double pressure = (cf?.Q ?? 0.0) / 1000.0;
                    bool wingsStill = pressure > 4.0;
                    // The orbit the craft is on now, from where it is and how fast it goes round the planet's centre.
                    double3 rCci = v.Orbit.StateVectors.PositionCci, vCci = v.Orbit.StateVectors.VelocityCci;
                    Celestial home = (Celestial)v.Orbit.Parent;
                    double mu = home.Mass * 6.6743e-11, rNow = rCci.Length();
                    double energy = 0.5 * vCci.LengthSquared() - mu / rNow, swing = double3.Cross(rCci, vCci).Length();
                    double semi = -mu / (2.0 * energy), ecc = Math.Sqrt(Math.Max(0.0, 1.0 + 2.0 * energy * swing * swing / (mu * mu)));
                    double apo = energy < 0.0 ? semi * (1.0 + ecc) - home.MeanRadius : double.PositiveInfinity, peri = semi * (1.0 - ecc) - home.MeanRadius;
                    bool cutoff = _catCut;
                    // In orbit: the lowest point of its path is above the air. The engine is shut down and the run ends.
                    if (!cutoff && peri > CatapultOrbitM) { _catCut = cutoff = true; WingFlight.Engines(v, false, 0f); Report($"CATAPULT +{since:F0} s: IN ORBIT. Engine shut down: {peri / 1000:F0} km by {apo / 1000:F0} km, {v.PropellantMass / 1000:F1} t of propellant left"); }
                    // The burn, in three parts (the first try burned at full thrust to the last drop with its nose a few
                    // degrees up: 7.9 g at the end, and a path of 70 by 3168 km with 700 m/s more than an orbit needs).
                    //   up:     full thrust, eased so the craft never pulls more than 3 g, until the path's highest point
                    //           is CatapultApoM up
                    //   coast:  engine off, up to that highest point
                    //   round:  the engine again as the climb dies away (under 100 m/s, half a minute short of the top, so the
                    //           top comes in the middle of the burn), at no more than 2 g, the nose
                    //           held where the climb stays at nothing, until the lowest point is above the air
                    if (_catBurn == 0 && apo >= CatapultApoM && !wingsStill) { _catBurn = 1; Report($"CATAPULT +{since:F0} s: the path tops out at {apo / 1000:F0} km: engine off, coasting up from {cAlt / 1000:F0} km at {vCci.Length():F0} m/s, {v.PropellantMass / 1000:F1} t of propellant left"); }
                    if (_catBurn == 1 && cUp < 100.0) { _catBurn = 2; Report($"CATAPULT +{since:F0} s: at the top, {cAlt / 1000:F0} km: engine on to round the orbit off, {Math.Sqrt(mu / rNow) - vCci.Length():F0} m/s to find"); }
                    // the engines' full thrust, taken only while they are at full throttle and have had time to come up to it
                    // (taken as thrust over throttle at any moment, a throttle just pulled back made it three times too big,
                    // and the second burn of the first orbit ran at a tenth of its thrust)
                    if (_catThrottle >= 0.99f && since > 3.0) _catFull = Math.Max(_catFull, cJets.Sum(j => j.Unit.Applied));
                    double most = (_catBurn == 2 ? 2.0 : 3.0) * 9.80665 * v.TotalMass;
                    _catThrottle = cutoff || _catBurn == 1 ? 0f : (float)Math.Clamp(_catFull > 1.0 ? most / _catFull : 1.0, 0.1, 1.0);
                    WingFlight.Engines(v, !cutoff && _catBurn != 1, _catThrottle);

                    // Steering. While the air still presses (over 4 kPa) the wings steer: a climb angle is asked for, 30
                    // degrees at the release easing to 14 by 40 km, and flown as a load on the wings (the note below).
                    // Above the air the engine's gimbal steers: the nose is held above the craft's path by as much as it
                    // takes to keep climbing toward 130 km, by the game's own attitude keys, which swing the gimbal.
                    var (cLean, cUpright) = WingFlight.Bank(v);
                    double rollStick = !cUpright ? (cLean >= 0.0 ? 0.3 : -0.3) : Math.Clamp(1.5 * cLean, -0.3, 0.3);
                    double wantDeg, loadWanted = 0.0, perStick = 0.0, stick = 0.0;
                    double noseDeg = WingFlight.NoseUp(v) * 180.0 / Math.PI;
                    bool wingsSteer = wingsStill;
                    if (wingsSteer)
                    {
                        double wantNow = Math.Clamp(30.0 - 16.0 * (cAlt - 5300.0) / 34700.0, 14.0, 30.0);
                        if (double.IsNaN(_catWant)) _catWant = gamma * 180.0 / Math.PI;
                        _catWant += (wantNow - _catWant) * Math.Min(1.0, frameS / 3.0);
                        wantDeg = _catWant;
                        // The stick asks for a LOAD, not for an angle. The climb angle wanted gives a turn rate (at most 2
                        // degrees a second), that gives the load the wings have to carry, and the stick for that load is read
                        // off what the G limiter has worked out for this craft (WingFlight.Flight: the load a full stick adds,
                        // and the load it carries with the stick centred), with a slow correction for what that leaves out,
                        // and against the craft's own swinging in pitch: 4 g of opposing load for a radian a second of it
                        // (the stability assist damps only an axis the stick is not on, and this stick is always on).
                        // The first law steered the stick straight from the angle's error: on a craft that answers quickly it
                        // swung the load from -2 g to +4 g in four seconds and broke the craft up.
                        double turn = Math.Clamp(0.5 * (wantDeg * Math.PI / 180.0 - gamma), -0.035, 0.035);
                        loadWanted = Math.Clamp(Math.Cos(gamma) + cSpeed * turn / 9.81, -0.5, 2.5);
                        perStick = Math.Max((cf?.GPerStick ?? 0.0) * (cf?.Trim ?? 1.0), 0.5);
                        _catTrim = Math.Clamp(_catTrim + 0.03 * (loadWanted - (cf?.GNow ?? loadWanted)) * frameS, -0.3, 0.3);
                        double stickWanted = Math.Clamp((loadWanted - (cf?.GBase ?? 1.0) - 4.0 * WingFlight.LastRates.X) / perStick + _catTrim, -1.0, 1.0);
                        _catStick += Math.Clamp(stickWanted - _catStick, -4.0 * frameS, 4.0 * frameS);
                        stick = _catStick;
                        WingFlight.TestCommand = new double3(stick, rollStick, 0.0);
                        JetParts.TestAttitude = null;
                    }
                    else
                    {
                        // climb rate wanted: what closes the height still to gain in 40 s, no more than 600 m/s; once the
                        // path's highest point is at 130 km, none: the push goes into speed
                        double climbWanted = _catBurn == 2 || apo > CatapultApoM ? 0.0 : Math.Clamp((CatapultApoM - cAlt) / 40.0, 0.0, 600.0);
                        wantDeg = gamma * 180.0 / Math.PI + Math.Clamp(0.03 * (climbWanted - cUp), -8.0, 20.0);
                        double off = wantDeg - noseDeg, rate = WingFlight.LastRates.X * 180.0 / Math.PI;
                        // a key is held while the nose is over a degree and a half off and not already swinging the right way fast
                        ThrusterMapFlags keys = off - 1.5 * rate > 1.5 ? ThrusterMapFlags.PitchUp : off - 1.5 * rate < -1.5 ? ThrusterMapFlags.PitchDown : 0;
                        JetParts.TestAttitude = cutoff || _catBurn == 1 ? null : keys;
                        WingFlight.TestCommand = new double3(0.0, rollStick, 0.0);
                    }
                    if (t >= _catNext)
                    {
                        _catNext = t + (since < 20.0 ? 2.0 : 5.0);
                        double thrustNow = v.Parts.RocketNozzles.States.Length > 0 ? 0.0 : 0.0;
                        var nozzles = v.Parts.RocketNozzles.ModulesAndAllStates.GetEnumerator();
                        double flow = 0.0;
                        while (nozzles.MoveNext()) { thrustNow += nozzles.Current.State.Performance.TotalThrust; flow += nozzles.Current.State.Performance.MassFlowRate; }
                        Report($"ASCENT +{since:F0} s: {cAlt / 1000:F1} km, {cSpeed:F0} m/s over the ground, {vCci.Length():F0} m/s round the planet, path {gamma * 180 / Math.PI:F1} deg up, nose {noseDeg:F1} (wanted {wantDeg:F0}, {(wingsSteer ? "wings" : "gimbal")}), " +
                               $"air {pressure:F0} kPa, {(cf?.GNow ?? 0.0):F1} g on the wings, the game reads {v.StructuralLoad.PeakGLoad:F1} g of {v.StructuralLoad.MaxGLoad:F0}, thrust {thrustNow / 1000:F0} kN at {(flow > 0 ? thrustNow / flow / 9.80665 : 0.0):F0} s {(onOxygen ? "on oxygen" : "on air")}, throttle {100 * _catThrottle:F0} % ({(_catBurn == 0 ? "up" : _catBurn == 1 ? "coast" : "round")}), " +
                               $"{v.PropellantMass / 1000:F1} t of propellant, {v.TotalMass / 1000:F1} t in all, orbit {peri / 1000:F0} by {(double.IsInfinity(apo) ? "escape" : $"{apo / 1000:F0}")} km, {(cUpright ? "upright" : "ON ITS BACK")}, {v.Parts.Parts.Length} parts");
                    }
                    if (v.Parts.Parts.Length < _seamParts) { CatapultOver(); Finish(false, $"something came off {since:F0} s after the release: {v.Parts.Parts.Length} of {_seamParts} parts, {cAlt / 1000:F1} km, {cSpeed:F0} m/s"); return; }
                    // How long the run goes on once in orbit. Set BEFORE it is tested below: set after, the test found it at
                    // nothing and ended the run in the frame the engine was shut down, and the film had no orbit in it.
                    // 125 s for the film: six seconds of it at 1.15 pictures a second and 24 a second played.
                    if (cutoff && _catCutAfter == 0.0) _catCutAfter = since + (_catFilm ? 125.0 : 4.0);
                    bool dry = v.PropellantMass < 200.0;
                    if (dry && double.IsNaN(_catDryAt)) _catDryAt = since;
                    if (since > CatapultSeconds || (cutoff && since > _catCutAfter) || (dry && since - _catDryAt > 5.0))
                    {
                        CatapultOver();
                        Finish(cutoff, $"catapult launch and {since:F0} s of flight: {(cutoff ? "IN ORBIT" : "not in orbit")}, {peri / 1000:F0} by {(double.IsInfinity(apo) ? "escape" : $"{apo / 1000:F0}")} km, {vCci.Length():F0} m/s round the planet " +
                                       $"({Math.Sqrt(mu / rNow) - vCci.Length():F0} m/s short of a round orbit at this height), {cAlt / 1000:F1} km up, {v.PropellantMass / 1000:F1} t of propellant left, {v.Parts.Parts.Length} of {_seamParts} parts{(_catFilm ? $", {_catShots} pictures taken, {_filmKept} kept in {_filmTo}" : "")}");
                    }
                    return;
                }
                case Phase.Fly:
                {
                    if (v is null) { WingFlight.TestCommand = null; Finish(false, $"craft lost {_seamRun:F0} m into the take-off"); return; }
                    if (_mode == "autoland") LandFilm(v);
                    // Full throttle, unless that is far more thrust than the craft weighs: then as much as gives 1.2 times
                    // its weight. The 2 m dual-mode engine has 1.7 times the flyer's weight in thrust: at full throttle it
                    // stood the craft on its tail five seconds after it left the ground and it came down (2026-11-24).
                    double jetThrust = JetParts.Jets(v).Sum(j => j.Type.Spec.WetThrust), weightN = v.TotalMass * 9.81;
                    float flyThrottle = jetThrust > 1.2 * weightN ? (float)(1.2 * weightN / jetThrust) : 1f;
                    if (flyThrottle < 1f && !_flyStaged) Report($"FLY: throttle held at {100 * flyThrottle:F0} %: full thrust is {jetThrust / weightN:F1} times the craft's weight");
                    WingFlight.Engines(v, true, flyThrottle);
                    // An assisted flight, for an engine too small to fly this craft by itself: the half-size hybrid's
                    // 12 kN is a fifth of the empty flyer's weight, and the flyer needs about a third to stay up. The
                    // test adds a steady push along the craft, as a second engine would, to bring the two to 0.4 of
                    // the weight. What is tested is the small engine working in moving air for the length of a flight:
                    // its thrust as the speed and height change, its fuel, its battery. The result says "assisted".
                    _flyAssist = jetThrust > 0.0 && jetThrust < 0.3 * weightN ? 0.4 * weightN - jetThrust : 0.0;
                    if (_flyAssist > 0.0)
                    {
                        double3 along = double3.Zero;
                        along += GearParts.NoseAndTop(v).Nose;
                        _towed = v;
                        _tow = (along.Length() > 1e-3 ? along.Normalized() : double3.UnitX) * _flyAssist;
                        if (!_flyStaged) Report($"FLY: assisted: the jets' {jetThrust / 1000:F1} kN is {jetThrust / weightN:F2} of the craft's weight; the test pushes with {_flyAssist / 1000:F1} kN more");
                    }
                    // The engine switch alone lights nothing: the engine's stage has to be fired first, as the pilot does.
                    // The game fires the first stage that has parts in it (SequenceList.ActivateNextSequence), and on a
                    // craft built in the editor that need not be the engines' (Rhen's SimplePassenger_001: one
                    // press, engines still dark): pressed again each second, up to five times, until one is lit.
                    if (t - _phaseStart > 0.5 + _flyPresses && _flyPresses < 5 && !v.IsAnyEngineActive())
                    {
                        _flyStaged = true;
                        _flyPresses++;
                        v.Parts.SequenceList.ActivateNextSequence(v);
                        Report($"FLY: fired the next stage to light the engines (press {_flyPresses})");
                        Report($"FEEDS {JetParts.Feeds(v)}");
                    }
                    // Airborne: the stick let go and the stability assist switched on, watched for ten seconds.
                    if (!double.IsNaN(_flyHold))
                    {
                        double spin = v.BodyRates.Length();
                        if (t - _flyHold > 5.0) _flyWorstRate = Math.Max(_flyWorstRate, spin);
                        if (t - _lastTrace >= 0.5)
                        {
                            _lastTrace = t;
                            Report($"TRACE hold +{t - _flyHold:F1} s: spin {spin * 180 / Math.PI:F1} deg/s, {Speed(v):F1} m/s, climb {double3.Dot(v.GetSurfaceVelocityCci(), v.Orbit.StateVectors.PositionCci.Normalized()):+0.0;-0.0} m/s, " +
                                   $"assist {(WingFlight.AssistOn ? "on" : "OFF")} asks {WingFlight.AssistCommand.X:+0.00;-0.00} {WingFlight.AssistCommand.Y:+0.00;-0.00} {WingFlight.AssistCommand.Z:+0.00;-0.00}, surfaces {WingFlight.LastSurfaces}, {v.Parts.Parts.Length} parts");
                        }
                        if (v.Parts.Parts.Length < _seamParts) { _towed = null; Finish(false, $"something came off under the stability assist: {v.Parts.Parts.Length} of {_seamParts} parts"); return; }
                        if (_mode is "flight" or "glimit" or "wobble" or "pulse" or "trail" or "autoland" or "hdghold")
                        {
                            // The automated test flight (Rhen, 2026-11-24: "do your own automated test flights"): after
                            // the take-off the craft is left climbing at the attitude it left the ground with, held by
                            // the stability assist, for FlightSeconds. All the flying it is given is the nose let down
                            // when the speed falls toward the stall, and given back above it. Logged every five seconds:
                            // height, speed, Mach, climb, what each jet engine gives and burns, how its nozzle stands.
                            var js = JetParts.Jets(v);
                            double alt = v.Orbit.StateVectors.PositionCci.Length() - ((Celestial)v.Orbit.Parent).MeanRadius;
                            double sp = Speed(v);
                            double mach = js.Count > 0 && js[0].Unit.SpeedOfSound > 1f ? js[0].Unit.Speed / js[0].Unit.SpeedOfSound : 0.0;
                            double up = double3.Dot(v.GetSurfaceVelocityCci(), v.Orbit.StateVectors.PositionCci.Normalized());
                            // The gear goes up once the craft is away, as a pilot would have it: left down, the three pods of the
                            // Rhen's craft took 100 kN of its 260 kN at 218 m/s (GearDrag, test flight of 2026-11-25).
                            if (double.IsNaN(_flightFuel0)) GearParts.Set(v, true);
                            if (double.IsNaN(_flightFuel0)) { _flightFuel0 = v.PropellantMass; _flightAlt0 = alt; _flightMaxAlt = alt; _flightMaxSpeed = sp; _flightMaxMach = mach; _flightNext = t; _flightThrust = 0.0; _flightLift = sp; _flightStick = 0; }
                            _flightMaxAlt = Math.Max(_flightMaxAlt, alt);
                            _flightMaxSpeed = Math.Max(_flightMaxSpeed, sp);
                            _flightMaxMach = Math.Max(_flightMaxMach, mach);
                            _flightThrust = Math.Max(_flightThrust, js.Sum(j => j.Unit.Applied));
                            // "hdghold": flown as Rhen flies, hands off from the take-off on: the assist (T) holds the climb-out
                            // and the heading hold takes the craft when it may (HoldTest).
                            if (_mode == "hdghold") { WingFlight.TestCommand = null; HoldTest(v, t); return; }
                            // The tests that fly the craft about first take it up to 1500 m, on the first stability assist and
                            // with the load held to 3 g (TestAloft has why).
                            // "trail": a contrail seen. Level at 1500 m every burning jet is made to trail whatever the air (the
                            // real rule wants air about 8.5 km up), and after fifteen seconds of it a picture is taken from behind
                            // and to one side, far enough back to show the trail's length. Whether a trail is there is for whoever
                            // reads the picture; what is checked here is that every jet says it is trailing and none is lost.
                            // "autoland": the automatic landing (AutoLand; Rhen, 2026-11-25: "keep running until you're able to
                            // land an aircraft after takeoff, ideally on the runway"). Level at 1500 m the craft is handed to
                            // the autolander for the nearest strip it knows, which is the runway it took off from when the
                            // LaunchCatapult mod's airfield is there, and otherwise the place it last stood. From then on the
                            // test only watches. It passes when the craft stands still on the strip, whole, within 30 m of the
                            // strip's centre line and between its two ends.
                            if (_mode == "autoland" && _aloft)
                            {
                                LandWatch(v, t, sp);
                                return;
                            }
                            if (_mode == "trail" && _aloft)
                            {
                                if (double.IsNaN(_trailStart)) { _trailStart = t; JetParts.TestContrail = true; WingFlight.TestCommand = null; Report($"TRAIL: every jet made to trail, {Height(v):F0} m up at {sp:F0} m/s"); }
                                if (Program.GetOrbitController().View is { } trailView && t - _trailStart > 12.0)
                                {
                                    trailView.Azimuth = 2.5; trailView.Elevation = -0.15; trailView.DistancePower = 6.0;
                                }
                                if (!_trailShot && t - _trailStart > 15.0)
                                {
                                    _trailShot = true;
                                    HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "" });
                                }
                                if (t - _trailStart > 17.0)
                                {
                                    int trailing = js.Count(j => j.Unit.Trailing), burning = js.Count(j => j.Unit.Now.Thrust > 0.0);
                                    JetParts.TestContrail = null; _towed = null;
                                    Finish(burning > 0 && trailing == burning && v.Parts.Parts.Length == _seamParts, $"contrail forced for 17 s: {trailing} of {burning} burning jets say they trail, picture taken, {v.Parts.Parts.Length} of {_seamParts} parts");
                                }
                                return;
                            }
                            // (from the hand-off on: the six seconds it used to wait were flown on the flight test's own fixed +0.25 of stick,
                            // too little for the Concordia, which sank back onto the ground from 30 m up, 2026-11-28 to 12-01)
                            if (_mode is "pulse" or "wobble" or "glimit" or "trail" or "autoland" && !_aloft && t - _flyHold > 0.0)
                            {
                                WingFlight.TestLimit = 3f; WingFlight.TestSmooth = false;
                                if (v.Parts.Parts.Length < _seamParts) { WingFlight.TestCommand = null; _towed = null; Finish(false, $"something came off in the climb: {v.Parts.Parts.Length} of {_seamParts} parts"); return; }
                                // (the landing test is handed over 700 m up: by the Kilimanjaro runway the ground rises under the
                                // climb, and 1500 m over it was not always reached in the two minutes given)
                                if (!TestAloft(v, up, _mode == "autoland" ? 700.0 : 1500.0))
                                {
                                    if (t >= _flightNext) { _flightNext = t + 5.0; Report($"CLIMB +{t - _flyHold:F0} s: {Height(v):F0} m up, {sp:F0} m/s, climb {up:+0.0;-0.0} m/s, {(WingFlight.FlightOf(v)?.GNow ?? 0.0):F1} g, stick {WingFlight.TestCommand?.X ?? 0.0:+0.00;-0.00}"); }
                                    if (t - _flyHold > 120.0) { WingFlight.TestCommand = null; _towed = null; Finish(false, $"never reached 1500 m: {Height(v):F0} m up after two minutes"); }
                                    return;
                                }
                                _aloft = true;
                                WingFlight.TestCommand = null; WingFlight.TestLimit = null; WingFlight.TestSmooth = null;
                                Report($"ALOFT +{t - _flyHold:F0} s: {Height(v):F0} m up and level at {sp:F0} m/s; surfaces can turn it pitch {(WingFlight.FlightOf(v)?.Control.X ?? 0.0):F1} roll {(WingFlight.FlightOf(v)?.Control.Y ?? 0.0):F1} yaw {(WingFlight.FlightOf(v)?.Control.Z ?? 0.0):F1} rad/s2");
                            }
                            // "pulse": see Pulses. Each case in turn, the G limiter at 4 g throughout. Before each the craft is
                            // brought level and at least 1000 m up, and left alone for two seconds; a case that finds itself
                            // under 500 m is cut short.
                            if (_mode == "pulse" && _aloft)
                            {
                                if (_pulCase < 0) _pulCase = 0;
                                if (_pulCase >= Pulses.Length)
                                {
                                    WingFlight.TestCommand = null; WingFlight.TestSmooth = null; WingFlight.TestLimit = null; _towed = null;
                                    Finish(true, $"stick pulses measured in {_pulLines.Count} cases, {v.Parts.Parts.Length} of {_seamParts} parts");
                                    return;
                                }
                                if (v.Parts.Parts.Length < _seamParts) { WingFlight.TestCommand = null; WingFlight.TestSmooth = null; WingFlight.TestLimit = null; _towed = null; Finish(false, $"something came off in the pulse run, case {_pulCase}"); return; }
                                if (double.IsNaN(_pulT0))
                                {
                                    WingFlight.TestLimit = 3f; WingFlight.TestSmooth = false;
                                    if (!TestAloft(v, up, 1000.0)) { _pulReady = double.NaN; return; }
                                    WingFlight.TestCommand = null;
                                    if (double.IsNaN(_pulReady)) _pulReady = t;
                                    if (t - _pulReady < 2.0) return;
                                    _pulT0 = t; _pulReady = double.NaN;
                                    _pulPeak = _pulAngle = _pulAngleMax = _pulSettle = _pulG = _pulSide = 0.0; _pulLet = 1.0; _pulSign = 0; _pulTurns = 0; _pulPrev = t;
                                    WingFlight.TestSmooth = Pulses[_pulCase].Smooth;
                                    // 4 g, and 1 g for the yaw cases: a full rudder on Rhen's craft pulls under 2 g sideways at
                                    // these speeds, so only a limit under that shows the sideways limit at work
                                    WingFlight.TestLimit = Pulses[_pulCase].Axis == 2 ? 1f : 4f;
                                }
                                int c = _pulCase, ax = Pulses[c].Axis;
                                double tc = t - _pulT0;
                                double3 spin3 = WingFlight.LastRates;
                                double r = ax == 0 ? spin3.X : ax == 1 ? spin3.Y : spin3.Z;
                                double frame = Math.Clamp(t - _pulPrev, 0.0, 0.1);
                                _pulPrev = t;
                                if (tc < PulseHold)
                                {
                                    WingFlight.TestCommand = ax == 0 ? new double3(1.0, 0.0, 0.0) : ax == 1 ? new double3(0.0, 1.0, 0.0) : new double3(0.0, 0.0, 1.0);
                                    _pulPeak = Math.Max(_pulPeak, Math.Abs(r));
                                }
                                else
                                {
                                    WingFlight.TestCommand = null;
                                    _pulAngle += r * frame;
                                    _pulAngleMax = Math.Max(_pulAngleMax, Math.Abs(_pulAngle));
                                    int sign = r > 0.005 ? 1 : r < -0.005 ? -1 : _pulSign;
                                    if (sign != _pulSign && _pulSign != 0) _pulTurns++;
                                    _pulSign = sign;
                                    if (Math.Abs(r) > 0.0087) _pulSettle = tc - PulseHold;
                                }
                                var pf = WingFlight.FlightOf(v);
                                if (pf is not null) { _pulG = Math.Max(_pulG, Math.Abs(pf.GNow)); _pulSide = Math.Max(_pulSide, Math.Abs(pf.Yaw.Now)); if (tc < PulseHold) _pulLet = Math.Min(_pulLet, pf.Yaw.Authority); }
                                if (t - _pulTrace >= 0.1)
                                {
                                    _pulTrace = t;
                                    Report($"PUL {c} +{tc:F1} s: spin pitch {spin3.X * 180 / Math.PI:+0.00;-0.00} roll {spin3.Y * 180 / Math.PI:+0.00;-0.00} yaw {spin3.Z * 180 / Math.PI:+0.00;-0.00} deg/s, asks {WingFlight.AssistCommand.X:+0.000;-0.000} {WingFlight.AssistCommand.Y:+0.000;-0.000} {WingFlight.AssistCommand.Z:+0.000;-0.000}, stick let through {(pf?.PitchCommand ?? 0.0):+0.000;-0.000}, surfaces {WingFlight.LastSurfaces}, gimbal {(js.Count > 0 ? js[0].Unit.PitchDeg : 0f):+0.00;-0.00} {(js.Count > 0 ? js[0].Unit.YawDeg : 0f):+0.00;-0.00} deg, {(pf?.GNow ?? 0.0):F2} g of {(pf?.GPerStick ?? 0.0):F1} a stick x {(pf?.Trim ?? 0.0):F2}, base {(pf?.GBase ?? 0.0):F2}, a full roll stick {(pf?.RollFull ?? 0.0) * 180 / Math.PI:F0} deg/s, let {100 * (pf?.RollAuthority ?? 0.0):F0} %, {Height(v):F0} m, {sp:F0} m/s");
                                }
                                bool tooLow = Height(v) < 500.0;
                                if (tc >= PulseSeconds || tooLow)
                                {
                                    PulseClose(v, sp);
                                    if (tooLow) Report($"PULSE case {c} cut short {tc:F1} s in: {Height(v):F0} m up");
                                    _pulCase++; _pulT0 = double.NaN;
                                }
                                return;
                            }
                            // "wobble": see Wobbles. Thirty-five seconds into the flight, each setting in turn.
                            if (_mode == "wobble")
                            {
                                if (double.IsNaN(_wobStart) && _aloft) { _wobStart = t; _wobPhase = -1; }
                                if (!double.IsNaN(_wobStart))
                                {
                                    WingFlight.TestCommand = null;
                                    int phase = (int)((t - _wobStart) / WobbleSeconds);
                                    if (phase != _wobPhase)
                                    {
                                        WobbleClose(v, sp);
                                        if (phase >= Wobbles.Length)
                                        {
                                            WingFlight.TestAssistGain = null; WingFlight.TestGimbalGain = null; _towed = null;
                                            Finish(true, $"wobble measured in {_wobLines.Count} settings, {v.Parts.Parts.Length} of {_seamParts} parts");
                                            return;
                                        }
                                        _wobPhase = phase; _wobN = 0; _wobGimbalSum = _wobGimbalSq = 0.0;
                                        Array.Clear(_wobSum); Array.Clear(_wobSq); Array.Clear(_wobCross); Array.Clear(_wobSign);
                                        double sg = Wobbles[phase].Surfaces;
                                        WingFlight.TestAssistGain = new double3(sg, sg, sg);
                                        WingFlight.TestGimbalGain = Wobbles[phase].Gimbal;
                                    }
                                    double3 spin3 = WingFlight.LastRates;
                                    double[] now = { spin3.X, spin3.Y, spin3.Z };
                                    double gimbalNow = js.Count > 0 ? js[0].Unit.PitchDeg : 0.0;
                                    for (int k = 0; k < 3; k++) _wobMean[k] += (now[k] - _wobMean[k]) * 0.01;
                                    if (t - _wobStart - phase * WobbleSeconds > 2.0)
                                    {
                                        _wobN++; _wobGimbalSum += gimbalNow; _wobGimbalSq += gimbalNow * gimbalNow;
                                        for (int k = 0; k < 3; k++)
                                        {
                                            _wobSum[k] += now[k]; _wobSq[k] += now[k] * now[k];
                                            double off = now[k] - _wobMean[k];
                                            int sign = off > 0.0009 ? 1 : off < -0.0009 ? -1 : _wobSign[k];
                                            if (sign != 0 && _wobSign[k] != 0 && sign != _wobSign[k]) _wobCross[k]++;
                                            _wobSign[k] = sign;
                                        }
                                    }
                                    if (t - _wobTrace >= 0.2 && (phase == 0 || phase == 4))
                                    {
                                        _wobTrace = t;
                                        Report($"WOB {Wobbles[phase].Name} +{t - _wobStart - phase * WobbleSeconds:F1} s: spin pitch {spin3.X * 180 / Math.PI:+0.00;-0.00} roll {spin3.Y * 180 / Math.PI:+0.00;-0.00} yaw {spin3.Z * 180 / Math.PI:+0.00;-0.00} deg/s, gimbal pitch {gimbalNow:+0.00;-0.00} deg, assist asks {WingFlight.AssistCommand.X:+0.000;-0.000} {WingFlight.AssistCommand.Y:+0.000;-0.000} {WingFlight.AssistCommand.Z:+0.000;-0.000}, surfaces {WingFlight.LastSurfaces}, {sp:F0} m/s");
                                    }
                                    if (v.Parts.Parts.Length < _seamParts) { WingFlight.TestAssistGain = null; WingFlight.TestGimbalGain = null; _towed = null; Finish(false, $"something came off in the wobble run, setting '{Wobbles[phase].Name}'"); }
                                    return;
                                }
                            }
                            // "glimit": the G limiter (WingFlight.Limit). Twenty seconds into the climb and clear of the
                            // ground, the limiter is set to PullLimitG and the stick is pulled all the way back and held
                            // for six seconds. The wings must not carry more than a quarter over the limit, the craft
                            // must stay whole, and the pull must have meant something: the wings able to pull half as
                            // much again as the limit when it began, and at least half the limit reached.
                            if (_mode == "glimit" && WingFlight.FlightOf(v) is { } fl)
                            {
                                if (double.IsNaN(_pullStart) && _aloft)
                                {
                                    _pullStart = t; _pullPeak = 0.0; _pullGame = 0.0; _pullAvail = fl.GAvailable; _pullAuthority = 1.0;
                                    WingFlight.TestLimit = PullLimitG;
                                    Report($"PULL: the stick held all the way back with the load limited to {PullLimitG:F0} g, at {sp:F0} m/s and {fl.Q / 1000:F1} kPa, where the wings could pull {fl.GAvailable:F1} g");
                                }
                                if (!double.IsNaN(_pullStart))
                                {
                                    WingFlight.TestCommand = new double3(1.0, 0.0, 0.0);
                                    _pullPeak = Math.Max(_pullPeak, fl.GNow);
                                    _pullGame = Math.Max(_pullGame, v.StructuralLoad.PeakGLoad);
                                    _pullAuthority = Math.Min(_pullAuthority, fl.Authority);
                                    if (t >= _flightNext)
                                    {
                                        _flightNext = t + 0.5;
                                        Report($"PULL +{t - _pullStart:F1} s: {sp:F0} m/s, {fl.Q / 1000:F1} kPa, wings {fl.GNow:F2} g of {fl.GAvailable:F1} g to be had, the game reads {v.StructuralLoad.PeakGLoad:F2} g of {v.StructuralLoad.MaxGLoad:F0}, pitch {100 * fl.Authority:F0} % of travel, command {fl.PitchCommand:+0.00;-0.00}, surfaces {WingFlight.LastSurfaces}");
                                    }
                                    string pull = $"G limiter at {PullLimitG:F0} g, stick held back for {t - _pullStart:F0} s from {_pullAvail:F1} g to be had: the wings carried {_pullPeak:F2} g at most, the game read {_pullGame:F2} g, pitch was held to {100 * _pullAuthority:F0} % of travel, {v.Parts.Parts.Length} of {_seamParts} parts";
                                    if (v.Parts.Parts.Length < _seamParts) { WingFlight.TestCommand = null; WingFlight.TestLimit = null; _towed = null; Finish(false, "something came off: " + pull); return; }
                                    if (t - _pullStart > 6.0)
                                    {
                                        WingFlight.TestCommand = null; WingFlight.TestLimit = null; _towed = null;
                                        bool meant = _pullAvail > 1.5 * PullLimitG && _pullPeak >= 0.5 * PullLimitG;
                                        Finish(meant && _pullPeak <= 1.25 * PullLimitG, (meant ? "" : "the pull proved nothing: ") + pull);
                                    }
                                    return;
                                }
                            }
                            // (The first try pushed the nose down under a fixed 55 m/s whatever the height: three of
                            // four craft, just off the ground and slower than that, were flown straight back into it.)
                            // The nose is let down only well clear of the ground, while still climbing, and only once the
                            // craft is slower than nine tenths of the speed it lifted off at.
                            // And the other way: a craft that has its speed back and is sinking gets a little of the stick until
                            // it climbs again. Left to hold whatever attitude the nose was let down to, the large turbojet flew
                            // down into the ground at 115 m/s with its engine at full power, and the dual mode did the same after
                            // 87 s (2026-11-25). The speed that counts as "slow" is never taken under 50 m/s: a craft that leaves
                            // the ground standing on its tail starts this at 30 m/s, and that is not a flying speed to keep.
                            double v0 = Math.Max(_flightLift, 50.0);
                            bool slow = sp < 0.9 * v0 && up > 2.0 && Height(v) > 150.0;
                            bool sinking = up < -1.0 && sp > 1.15 * v0;
                            if (slow) { WingFlight.TestCommand = new double3(-0.2, 0.0, 0.0); _flightStick = -1; }
                            else if (sinking) { WingFlight.TestCommand = new double3(0.25, 0.0, 0.0); _flightStick = 1; }
                            else if (_flightStick < 0 && (sp > v0 || up < 0.5)) { WingFlight.TestCommand = null; _flightStick = 0; }
                            else if (_flightStick > 0 && up > 3.0) { WingFlight.TestCommand = null; _flightStick = 0; }
                            if (t >= _flightNext)
                            {
                                _flightNext = t + 5.0;
                                Report($"FLIGHT +{t - _flyHold:F0} s: {alt:F0} m, {sp:F1} m/s, Mach {mach:F2}, climb {up:+0.0;-0.0} m/s, {JetParts.Describe(v)}, propellant {v.PropellantMass:F1} kg");
                                // Where the thrust goes: what the mod's wings and gear take, and what is left for the game's own
                                // drag on the body once the craft's gain in speed and in height are paid for (a figure over the
                                // five seconds since the last line, so a rough one).
                                if (!double.IsNaN(_flightPrevTime) && t > _flightPrevTime && sp > 1.0)
                                {
                                    double thrustNow = js.Sum(j => j.Unit.Applied), massNow = v.TotalMass;
                                    double gain = massNow * (sp - _flightPrevSpeed) / (t - _flightPrevTime), lifting = massNow * 9.81 * up / sp;
                                    Report($"DRAG +{t - _flyHold:F0} s: thrust {thrustNow / 1000:F0} kN, to speed {gain / 1000:F0} kN, to height {lifting / 1000:F0} kN, wings {WingFlight.LastDrag / 1000:F0} kN, gear {GearDrag.LastDrag / 1000:F1} kN, " +
                                           $"left for the game's drag on the body {(thrustNow - gain - lifting - WingFlight.LastDrag - GearDrag.LastDrag) / 1000:F0} kN, at {(WingFlight.FlightOf(v)?.Q ?? 0.0) / 1000:F1} kPa, {massNow / 1000:F1} t");
                                }
                                _flightPrevSpeed = sp; _flightPrevTime = t;
                            }
                            string kind = js.Count > 0 ? js[0].Type.Kind : "no jet";
                            string sum = $"test flight, {kind}{(_flyAssist > 0.0 ? $" (ASSISTED by a push of {_flyAssist / 1000:F1} kN)" : "")}: {t - _flyHold:F0} s in the air, climbed {_flightMaxAlt - _flightAlt0:F0} m to {_flightMaxAlt:F0} m, fastest {_flightMaxSpeed:F1} m/s (Mach {_flightMaxMach:F2}), " +
                                         $"most thrust {_flightThrust / 1000:F1} kN, burned {_flightFuel0 - v.PropellantMass:F1} kg of {_flightFuel0:F0} kg, {v.Parts.Parts.Length} of {_seamParts} parts";
                            if (v.Parts.Parts.Length < _seamParts) { WingFlight.TestCommand = null; _towed = null; Finish(false, "something came off: " + sum); return; }
                            if (t - _flyHold > 10.0 && Height(v) < 3.0) { WingFlight.TestCommand = null; _towed = null; Finish(false, "came back down: " + sum); return; }
                            if (t - _flyHold > FlightSeconds) { WingFlight.TestCommand = null; _towed = null; Finish(_mode == "flight" && _flightMaxAlt - _flightAlt0 > 300.0, (_mode == "glimit" ? "the pull never began: " : "") + sum); }
                            return;
                        }
                        if (t - _flyHold > 10.0)
                        {
                            _towed = null;
                            double worst = _flyWorstRate * 180 / Math.PI;
                            Finish(WingFlight.AssistOn && worst < 6.0, $"stability assist {(WingFlight.AssistOn ? "on" : "never came on")}: worst spin over its last five seconds {worst:F1} deg/s (6 allowed), {Speed(v):F1} m/s");
                        }
                        return;
                    }
                    double3 here = v.Orbit.StateVectors.PositionCci.Transform(((Celestial)v.Orbit.Parent).GetCci2Ccf());
                    _seamRun = (here - _seamStart).Length();
                    double speed = Speed(v);
                    double climb = double3.Dot(v.GetSurfaceVelocityCci(), v.Orbit.StateVectors.PositionCci.Normalized());
                    double low = GearParts.Gear(v).Select(g => g.Unit.Clearance).DefaultIfEmpty(double.NaN).Min();
                    // A wheel's clearance finds a pad only within its own short ray (its stroke and tyre, and 3 m); higher than
                    // that over the runway it is over the terrain, ~80 m below the deck at Kilimanjaro ("wheels 87 m up" just
                    // after lift-off, 2026-11-30). Then the deck under the craft is taken off.
                    if (low > 5.0 && GearParts.DeckUnder(v) is { } deckNow && deckNow < low) low -= deckNow;
                    int partsNow = v.Parts.Parts.Length;
                    // No thrust after three seconds: the test's own push stands in, so the wings are still tried.
                    // (Not while a jet engine aboard is giving thrust or still spooling up: a turbofan takes over three
                    // seconds to come up, and the push came in on top of it and spoiled the run, 2026-11-24.)
                    // (Never for a craft with a jet engine at all. The test's clock is the wall clock, and in a long batch
                    // the game ran slower than it: a turbofan was "still not moving" at ten seconds, got the push on
                    // top of its own thrust, and flew a whole test flight on 88 kN that was not its own, 2026-11-24.)
                    bool jetsWorking = JetParts.Jets(v).Count > 0;
                    if (jetsWorking && t - _phaseStart > 45.0 && speed < 1.0 && _seamRun < 20.0) { WingFlight.TestCommand = null; Finish(false, "its jet engines gave no thrust in 45 s"); return; }
                    if (jetsWorking && t - _phaseStart > 20.0 && speed < 3.0 && _seamRun > 100.0) { WingFlight.TestCommand = null; Finish(false, $"came to a stop on the runway {_seamRun:F0} m from the start, without leaving it"); return; }
                    if (t - _phaseStart > 3.0 && speed < 1.0 && _towed is null && !jetsWorking)
                    {
                        double3 ahead = double3.Zero;
                        ahead += GearParts.NoseAndTop(v).Nose;
                        _towed = v;
                        _tow = (ahead.Length() > 1e-3 ? ahead.Normalized() : double3.UnitX) * (6.0 * v.TotalMass);
                        Report("FLY: the engines gave no thrust; pushing at 6 m/s/s in their place");
                    }
                    // A craft whose only engines are jets with a fixed nozzle has nothing but its surfaces to hold its
                    // nose on the run. Rhen's flyer, built round a swivelling rocket, runs straight to 50 m/s on
                    // a turbofan and then drops its nose and spins out (in-game test, 2026-11-24, at 7.6 and 14.6
                    // tonnes alike); with a swivelling engine the game's own thrust steering holds it. So such a
                    // craft gets what a pilot would give it: a third of the stick back from 30 m/s, and the pull
                    // at 45 m/s, not 60.
                    var jetsAboard = JetParts.Jets(v);
                    // (And the hybrid, though its nozzle swivels: it is half the other engines' weight at the tail, the
                    // flyer's nose is that much heavier, and it went down at 46 m/s and round on the runway at 50, 2026-11-24.)
                    // (And any craft with under half its weight in thrust: the half-size dual mode never reached 60 m/s on
                    // the flyer, and ran the whole runway with its nose down.)
                    bool fixedNozzles = jetsAboard.Count > 0 && (jetThrust < 0.5 * weightN || jetsAboard.All(j => !j.Type.Nodes.Any(q => q.Swivel != 0) || j.Type.Electric is not null));
                    if (fixedNozzles && !_flyPulled && speed >= 30.0 && WingFlight.TestCommand is null)
                    {
                        WingFlight.TestCommand = new double3(0.33, 0.0, 0.0);
                        Report($"FLY: no swivelling nozzle aboard: a third of the stick back at {speed:F1} m/s, {_seamRun:F0} m down the runway");
                    }
                    if (!_flyPulled && speed >= (fixedNozzles ? 45.0 : FlyRotateSpeed))
                    {
                        _flyPulled = true;
                        // A craft with thrust to spare (its throttle is being held back, above) needs no hauling off the
                        // runway, and a full pull stands it on its tail: it gets 0.4 of the stick.
                        double pull = flyThrottle < 1f ? 0.4 : 1.0;
                        WingFlight.TestCommand = new double3(pull, 0.0, 0.0);
                        Report($"FLY: pitch up at {speed:F1} m/s, {_seamRun:F0} m down the runway{(pull < 1.0 ? ", 0.4 of the stick" : "")}");
                    }
                    if (t - _lastTrace >= 0.5)
                    {
                        _lastTrace = t;
                        Report($"TRACE fly {_seamRun:F0} m, {speed:F1} m/s, climb {climb:+0.0;-0.0} m/s, wheels {low:F2} m up, lift {WingFlight.LastLift / 1000:F0} kN of {v.TotalMass * 9.81 / 1000:F0} kN weight, " +
                               $"drag {WingFlight.LastDrag / 1000:F0} kN, angle {WingFlight.LastAlphaDeg:F1} deg, surfaces {WingFlight.LastSurfaces}, {partsNow} parts");
                        // The jet engines aboard, if any: what each gives and how its nozzle stands (JetParts).
                        if (JetParts.Jets(v).Count > 0) Report($"TRACE jets: {JetParts.Describe(v)}, propellant {v.PropellantMass:F1} kg; feeds {JetParts.Feeds(v)}");
                    }
                    if (partsNow < _seamParts) { WingFlight.TestCommand = null; _towed = null; Finish(false, $"something came off {_seamRun:F0} m into the take-off at {speed:F1} m/s: {partsNow} of {_seamParts} parts"); return; }
                    if (low > 3.0) { if (double.IsNaN(_flyAir)) _flyAir = t; } else _flyAir = double.NaN;
                    // Off the ground the pull is eased, and let go once it climbs well. Held in full for the three seconds
                    // to "airborne", the large turbojet (thrust near its weight) stood on its tail: 75 m up at 35 m/s, from
                    // which it fell and was lost (2026-11-25).
                    if (!double.IsNaN(_flyAir) && _flyPulled) WingFlight.TestCommand = new double3(climb > 12.0 ? 0.0 : 0.3, 0.0, 0.0);
                    if (!double.IsNaN(_flyAir) && t - _flyAir > 3.0)
                    {
                        WingFlight.TestCommand = null;
                        // Through the game's own key queue: the flight computer is copied out to the physics step and
                        // back each frame, and a mode set on the craft directly in between is overwritten.
                        InputEvents.VehicleInputBuffer.Add(new InputEvents.VehicleInputData { Vehicle = v, Action = InputAction.ToggleStabilization, KeyAction = Brutal.GlfwApi.GlfwKeyAction.Press });
                        _flyHold = t; _flyWorstRate = 0.0;
                        Report($"PASS airborne: wheels {low:F1} m up and climbing {climb:+0.0;-0.0} m/s at {speed:F1} m/s, {_seamRun:F0} m from the start, {t - _phaseStart:F0} s after the engines were lit");
                        return;
                    }
                    if (_seamRun > 3300.0 || t - _phaseStart > 120.0)
                    {
                        WingFlight.TestCommand = null; _towed = null;
                        Finish(false, $"did not take off: {_seamRun:F0} m and {t - _phaseStart:F0} s in, {speed:F1} m/s, lift {WingFlight.LastLift / 1000:F0} kN of {v.TotalMass * 9.81 / 1000:F0} kN weight, wheels {low:F2} m up");
                    }
                    return;
                }
                case Phase.Seam:
                {
                    if (v is null) { Finish(false, $"craft lost {_seamRun:F0} m into the run"); return; }
                    double3 here = v.Orbit.StateVectors.PositionCci.Transform(((Celestial)v.Orbit.Parent).GetCci2Ccf());
                    _seamRun = (here - _seamStart).Length();
                    int partsNow = v.Parts.Parts.Length, gearNow = GearParts.Gear(v).Count();
                    double vs = double3.Dot(v.GetSurfaceVelocityCci(), v.Orbit.StateVectors.PositionCci.Normalized());
                    _seamWorst = Math.Max(_seamWorst, Math.Abs(vs));
                    if (t - _lastTrace >= 0.25)
                    {
                        _lastTrace = t;
                        string loads = string.Join(" ", GearParts.Gear(v).Select(g => $"{g.Unit.ForceAsmb.Length() / 1000:F0}kN/{g.Unit.Clearance:F2}m{(g.Unit.Runtime.Broken ? "/BROKEN" : "")}"));
                        Report($"TRACE seam {_seamRun:F0} m, {Speed(v):F1} m/s, up/down {vs:+0.00;-0.00} m/s, height {Height(v):F2} m, upright {Upright(v):F2}, {partsNow} parts, gear {loads}");
                    }
                    if (partsNow < _seamParts || gearNow < _units || GearParts.Gear(v).Any(g => g.Unit.Runtime.Broken))
                    {
                        Finish(false, $"something came off or broke {_seamRun:F0} m into the run at {Speed(v):F1} m/s: {partsNow} of {_seamParts} parts, {gearNow} of {_units} gear pods, " +
                                      $"broken gear {GearParts.Gear(v).Count(g => g.Unit.Runtime.Broken)}");
                        return;
                    }
                    if (_seamRun >= SeamLength || t - _phaseStart > 120.0)
                    {
                        _towed = null;
                        Finish(_seamRun >= SeamLength && Upright(v) > 0.8, $"rolled {_seamRun:F0} m in {t - _phaseStart:F0} s to {Speed(v):F1} m/s with every part aboard; largest up and down speed {_seamWorst:F2} m/s, upright {Upright(v):F2}");
                    }
                    return;
                }
                case Phase.Tow:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (t - _lastTrace >= 1.0) { _lastTrace = t; Trace(v, $"tow +{t - _phaseStart:F0} s"); }
                    if (Speed(v) >= 4.0 || t - _phaseStart > 20.0)
                    {
                        _coastV0 = Speed(v);
                        Report($"TOW reached {_coastV0:F2} m/s in {t - _phaseStart:F1} s");
                        if (_coastV0 < 2.5) { Finish(false, "the tow did not get it rolling (gear holding it, or it ran into something)"); return; }
                        _vsMax = 0.0; _vsSq = 0.0; _vsN = 0; _hMax = double.MinValue;
                        Next(Phase.Coast, t);
                    }
                    return;
                case Phase.Coast:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (t - _phaseStart < 3.0) return;
                    double coastDecel = (_coastV0 - Speed(v)) / 3.0;
                    Report($"COAST 3 s: {_coastV0:F2} to {Speed(v):F2} m/s, {coastDecel:F2} m/s/s (rolling resistance and drag)");
                    Report($"RIDE rolling: up and down speed {Math.Sqrt(_vsSq / Math.Max(1, _vsN)) * 100:F1} cm/s on average (RMS), {_vsMax * 100:F1} cm/s at most, over {_vsN} frames");
                    _v0 = Speed(v);
                    BrakeOverride = true;
                    Next(Phase.Brake, t);
                    return;
                case Phase.Brake:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (t - _lastTrace >= 1.0) { _lastTrace = t; Trace(v, $"brake +{t - _phaseStart:F0} s"); }
                    if (Speed(v) < 0.3)
                    {
                        double dtb = t - _phaseStart;
                        double decel = _v0 / Math.Max(dtb, 1e-3);
                        BrakeOverride = null;
                        // Upright, not every wheel down at this one instant: a light, tall test craft pitches
                        // as it stops and may lift a wheel for a moment.
                        bool braked = decel > 0.8 && Upright(v) > 0.9;
                        string msg = $"brakes stopped it from {_v0:F2} m/s in {dtb:F1} s ({decel:F2} m/s/s, {decel / 9.81:F2} g), upright {Upright(v):F2}";
                        if (!braked) { Finish(false, msg); return; }
                        if (!GearParts.Gear(v).Any(g => g.Unit.Runtime.Model.SteerMaxDeg > 0f)) { Finish(true, msg + " (no steerable gear: steering not checked)"); return; }
                        Report("PASS " + msg);
                        // On a launch pad the deck is some 40 m across: the steering run would take the craft off its edge.
                        if (_onPad) { Checks(v); return; }
                        Next(Phase.SteerTow, t);
                    }
                    else if (t - _phaseStart > 30.0) { BrakeOverride = null; Finish(false, $"brakes did not stop it: {Speed(v):F2} m/s after 30 s"); }
                    return;
                case Phase.SteerTow:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (Speed(v) >= 3.0)
                    {
                        _heading0 = Heading(v);
                        SteerOverride = 30f;
                        Report($"STEER 30 deg at {Speed(v):F2} m/s, heading {_heading0:F1} deg");
                        Next(Phase.Steer, t);
                    }
                    else if (t - _phaseStart > 20.0) Finish(false, "the second tow did not get it rolling");
                    return;
                case Phase.Steer:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (t - _lastTrace >= 1.0)
                    {
                        _lastTrace = t;
                        var steer = string.Join(", ", GearParts.Gear(v).Where(g => g.Unit.Runtime.Model.SteerMaxDeg > 0f).Select(g => $"{g.Type.Short} {g.Unit.Runtime.SteerAngleDeg:F0} deg"));
                        Report($"TRACE steer +{t - _phaseStart:F0} s: speed {Speed(v):F2} m/s, heading {Heading(v):F1} deg, wheels {steer}");
                    }
                    if (t - _phaseStart < 5.0) return;
                    SteerOverride = null;
                    double turned = ((Heading(v) - _heading0 + 540.0) % 360.0) - 180.0;
                    // +30 deg is to the left: the heading (east of north) must fall. Upright throughout the
                    // turn (a light, tall test craft may lift a wheel for a moment under the tow).
                    bool upright = Upright(v) > 0.9;
                    string steerLine = $"steering 30 deg left for 5 s turned it {turned:F1} deg at {Speed(v):F2} m/s, upright {Upright(v):F2}";
                    if (!(turned < -10.0 && upright)) { Finish(false, steerLine); return; }
                    Report("PASS " + steerLine);
                    // One gear on its own (KSP: each gear has its own up and down): the last one up, the rest stay down.
                    GearParts.Gear(v).Last().Unit.WantUp = true;
                    Next(Phase.OneUp, t);
                    return;
                case Phase.Wing:
                    if (v is null) { Finish(false, "craft lost"); return; }
                    if (t - _phaseStart < 3.0) return;
                    var (wingOk, wingText) = WingScenario.Check(v);
                    Finish(wingOk, wingText);
                    return;
                case Phase.OneUp:
                {
                    if (v is null) { Finish(false, "craft lost"); return; }
                    var gear = GearParts.Gear(v).ToList();
                    var one = gear[^1].Unit.Runtime.Sequencer;
                    bool restDown = gear.Take(gear.Count - 1).All(g => g.Unit.Runtime.Sequencer.Gear <= 0f && g.Unit.Runtime.Sequencer.Doors >= 1f);
                    if (!restDown) { State(v, "one gear up"); Finish(false, "another gear moved when only one was sent up"); return; }
                    if (one.Gear >= 1f && one.Doors <= 0f)
                    {
                        Report($"PASS one gear up on its own in {t - _phaseStart:F1} s, the other {gear.Count - 1} stayed down");
                        gear[^1].Unit.WantUp = false;
                        Next(Phase.OneDown, t);
                    }
                    else if (t - _phaseStart > _limit) { State(v, "one gear up timed out"); Finish(false, "the single gear did not retract in time"); }
                    return;
                }
                case Phase.OneDown:
                {
                    if (v is null) { Finish(false, "craft lost"); return; }
                    var one = GearParts.Gear(v).Last().Unit.Runtime.Sequencer;
                    if (one.Gear <= 0f && one.Doors >= 1f)
                    {
                        Report($"PASS that gear down again in {t - _phaseStart:F1} s");
                        Checks(v);
                    }
                    else if (t - _phaseStart > _limit) { State(v, "one gear down timed out"); Finish(false, "the single gear did not extend in time"); }
                    return;
                }
                    return;
            }
        }
        catch (Exception e)
        {
            Finish(false, $"exception: {e}");
        }
    }

    private static double _warpAsked = double.NaN, _warpDone = double.NaN;
    private static UniverseTime _warpTo;

    /// <summary>True once it is day at the test's place: at once if it already is, otherwise after a 12 hour warp (or 90 s of waiting for one).</summary>
    private static bool Daylit(double t)
    {
        try
        {
            if (!double.IsNaN(_warpAsked))
            {
                if (double.IsNaN(_warpDone))
                {
                    if (Universe.GetElapsedTime().Seconds() < _warpTo.Seconds() - 60.0 && t - _warpAsked <= 90.0) return false;
                    _warpDone = t;
                    Universe.SetSimulationSpeed(1.0);
                    Report($"DAYLIGHT warp over after {t - _warpAsked:F0} s; back to normal speed, waiting 4 s before the craft is spawned");
                    return false;
                }
                // The craft must not appear while the game is still coming out of the warp: with long
                // steps a craft with weak joints was shaken apart on its first frames.
                return t - _warpDone >= 4.0;
            }
            var home = (Celestial)Universe.CurrentSystem!.HomeBody!;
            double3 dir;
            string[] ll = _location.Split(',');
            if (_location.StartsWith("site:", StringComparison.Ordinal))
            {
                if (home.GetLocation(_location[5..].Replace('_', ' ')) is not { } site) return true;
                dir = home.GetDirCcfFromLatLon(site.Latitude.ToDegrees(), site.Longitude.ToDegrees());
            }
            else if (_location.StartsWith("pad", StringComparison.Ordinal))
            {
                var pads = GearParts.PadList(home);
                int pick = _location.Length > 3 && int.TryParse(_location[3..], out int n) ? n : 0;
                if (pick < 0 || pick >= pads.Count) return true;
                dir = home.GetDirCcfFromLatLon(pads[pick].Lat, pads[pick].Lon);
            }
            else dir = home.GetDirCcfFromLatLon(double.Parse(ll[0], CultureInfo.InvariantCulture), double.Parse(ll[1], CultureInfo.InvariantCulture));
            // The Sun is at the middle of the system's frame: from the home body it lies opposite the body's own place.
            double height = double3.Dot(dir.Transform(home.GetCcf2Cce()), -home.GetPositionEcl().Normalized());
            double deg = Math.Asin(Math.Clamp(height, -1.0, 1.0)) * 180.0 / Math.PI;
            if (deg >= 6.0) { Report($"DAYLIGHT the Sun is {deg:F0} deg up at the test's place"); return true; }
            _warpTo = Universe.GetElapsedTime() + 12.0 * 3600.0;
            _warpAsked = t;
            Universe.AutoWarpTo(_warpTo);
            Report($"DAYLIGHT the Sun is {deg:F0} deg up at the test's place: warping 12 hours on before the craft is spawned");
            return false;
        }
        catch (Exception e)
        {
            Report($"DAYLIGHT check failed, carrying on in whatever light there is: {e.Message}");
            return true;
        }
    }

    private const double SeamAccel = 3.0, SeamLength = 700.0, FlyRotateSpeed = 60.0;
    private static double _flyAir, _flyHold, _flyWorstRate;
    /// <summary>The "icons" mode: when the page on show went up (NaN before the first).</summary>
    private static double _iconsAt = double.NaN;
    private static bool _iconsShot;
    private static double _bellyAt = double.NaN, _bellyHigh;
    private static bool _flyStaged;
    private static int _flyPresses;
    private static bool _flyPulled;
    private static double3 _seamStart;
    private static double _seamRun, _seamWorst;
    private static int _seamParts;
    private static double _lastTrace, _restHeight;
    private static bool _onPad;
    private static double _vsMax, _vsSq, _hMax = double.MinValue;
    private static int _vsN;

    /// <summary>How upright the craft stands: its +X against the local vertical (1 upright).</summary>
    private static double Upright(Vehicle v)
    {
        if (v.Orbit.Parent is not Celestial body) return double.NaN;
        doubleQuat toCci = doubleQuat.Concatenate(v.Body2Cce, body.GetCci2Cce().Inverse());
        return double3.Dot(double3.UnitX.Transform(toCci), v.Orbit.StateVectors.PositionCci.Normalized());
    }

    private static double Height(Vehicle v)
    {
        if (v.Orbit.Parent is not Celestial body) return double.NaN;
        double3 cci = v.Orbit.StateVectors.PositionCci;
        // over a pad's deck (the runways are pads), not the terrain under it: at Kilimanjaro the deck is ~80 m up,
        // and a craft a few metres over the runway was reported "87 m up" (2026-11-30)
        // over the sea, over its surface: the terrain height there is the seabed's (2026-12-01: an air start "1500 m up" over
        // the sea off Kenya stood about 100 m over the water, and Concordia_005 flew into it)
        double ground = Math.Max(body.MeanRadius + body.GetTerrainHeightFromDirCci(cci.Normalized()), v.PhysicsEnvironment.OceanRadius);
        return cci.Length() - ground - (GearParts.DeckUnder(v) ?? 0.0);
    }

    private static void Next(Phase p, double t) { _phase = p; _phaseStart = t; }

    /// <summary>The craft's up (its body +X) against the local vertical, its height and speed; each gear's clearance, leg angle, squeeze and load.</summary>
    private static void Trace(Vehicle v, string when)
    {
        string attitude = "";
        if (v.Orbit.Parent is Celestial body)
        {
            doubleQuat toCci = doubleQuat.Concatenate(v.Body2Cce, body.GetCci2Cce().Inverse());
            double3 cci = v.Orbit.StateVectors.PositionCci;
            double3 up = cci.Normalized();
            double3 bodyX = double3.UnitX.Transform(toCci), bodyZ = double3.UnitZ.Transform(toCci);
            double agl = cci.Length() - body.MeanRadius - body.GetTerrainHeightFromDirCci(up);
            attitude = $"craft +X.up {double3.Dot(bodyX, up):F2}, +Z.up {double3.Dot(bodyZ, up):F2}, centre of mass {agl:F2} m over the height map";
        }
        Report($"TRACE {when}: speed {Speed(v):F2} m/s, {attitude}, on rails {v.Situation.IsOnRails()}");
        // Every sub-part with a collider: its middle's height over the height map (what the craft may rest on).
        if (v.Orbit.Parent is Celestial b2 && when.EndsWith("+14 s"))
        {
            doubleQuat toCci2 = doubleQuat.Concatenate(v.Body2Cce, b2.GetCci2Cce().Inverse());
            var low = new List<(double H, string Name)>();
            foreach (Part part in v.Parts.Parts)
                foreach (Part sp in part.SubParts)
                {
                    bool hasCollider = false;
                    foreach (ColliderModule _ in sp.Modules.Get<ColliderModule>()) { hasCollider = true; break; }
                    if (!hasCollider) continue;
                    double3 cci = v.Orbit.StateVectors.PositionCci + (sp.PositionVehicleAsmb - v.CenterOfMassAsmb).Transform(toCci2);
                    low.Add((cci.Length() - b2.MeanRadius - b2.GetTerrainHeightFromDirCci(cci.Normalized()), sp.Id));
                }
            foreach (var (h, n) in low.OrderBy(x => x.H).Take(8)) Report($"  collider {n}: middle {h:F3} m over the height map");
        }
        foreach (var (_, type, unit) in GearParts.Gear(v))
            Report($"  {type.Short}: clearance {unit.Clearance:F3} m, leg.up {unit.LegUp:F2}, squeeze {unit.Squeeze:F3} m, stroke {unit.Runtime.Stroke * 100:F1} cm, " +
                   $"load {unit.ForceAsmb.Length() / 1000:F2} kN, touching {unit.Touching}");
    }

    private static double Limit(Vehicle v) => GearParts.Gear(v).Max(g => g.Unit.Runtime.Model.RetractSeconds + 2.0 * g.Unit.Runtime.Model.DoorSeconds) + 3.0;

    private static bool AllTouching(Vehicle v) => GearParts.Gear(v).All(g => g.Unit.Touching);

    private static double Speed(Vehicle v) => v.GetSurfaceVelocityCci().Length();

    /// <summary>
    /// The helm frame against the ground, for HelmHook (2026-11-30): with a craft standing on its wheels, the
    /// helm's top (-Z) should point up and its nose (+X) be level, and the game's own attitude readout should
    /// say roll 0, not 180. Logged as "SCENARIO HELM".
    /// </summary>
    private static void HelmCheck(Vehicle v)
    {
        try
        {
            doubleQuat helm2Cci = v.GetHelm2Cci();
            double3 up = v.Orbit.StateVectors.PositionCci.Normalized();
            double topUp = double3.Dot((-double3.UnitZ).Transform(helm2Cci), up);
            double noseUp = Math.Asin(Math.Clamp(double3.Dot(double3.UnitX.Transform(helm2Cci), up), -1.0, 1.0)) * 180.0 / Math.PI;
            double rightUp = double3.Dot(double3.UnitY.Transform(helm2Cci), up);
            double bank = Math.Atan2(-rightUp, topUp) * 180.0 / Math.PI;
            // the part's own frame, as the game had it before HelmHook
            double rawTopUp = v.ControlPart is { } cp ? double3.Dot((-double3.UnitZ).Transform(doubleQuat.Concatenate(cp.Asmb2VehicleAsmb, v.GetBody2Cci())), up) : double.NaN;
            Log.Info(string.Create(CultureInfo.InvariantCulture, $"SCENARIO HELM without the turn the control part's top.up would be {rawTopUp:F3}"));
            // the game's own surface-frame angles worked out now, as Vehicle.UpdateNavBall does, against the stored readout
            if (VehicleReferenceFrameEx.GetEnuBody2Cci(v.Orbit.StateVectors.PositionCci) is { } enu)
            {
                double3 e = VehicleReferenceFrame.EnuBody.QuaternionToEulerAngles(doubleQuat.Concatenate(enu, helm2Cci.Inverse())) * (180.0 / Math.PI);
                Log.Info(string.Create(CultureInfo.InvariantCulture, $"SCENARIO HELM worked out now: roll/pitch/yaw {e.X:F1} {e.Y:F1} {e.Z:F1} deg"));
            }
            Log.Info(string.Create(CultureInfo.InvariantCulture,
                $"SCENARIO HELM control part {v.ControlPart?.Id ?? "none"}, turned by the mod {HelmHook.TopIsPlusZ(v.ControlPart)}: top.up {topUp:F3} (1 is upright), nose {noseUp:F1} deg above level, bank {bank:F1} deg; the game's own readout {v.NavBallData.Frame} roll/pitch/yaw {v.NavBallData.AttitudeAngles.X} {v.NavBallData.AttitudeAngles.Y} {v.NavBallData.AttitudeAngles.Z}"));
        }
        catch (Exception e) { Log.Error($"helm check: {e.Message}"); }
    }

    private static void State(Vehicle v, string when)
    {
        Report($"STATE {when}: speed {Speed(v):F2} m/s, mass {v.TotalMass:F0} kg");
        foreach (var (part, type, unit) in GearParts.Gear(v))
        {
            var rt = unit.Runtime;
            Report($"  {type.Short}: gear {rt.Sequencer.Gear:F2}, doors {rt.Sequencer.Doors:F2}, stroke {rt.Stroke * 100:F1} cm " +
                   $"(static at design load {rt.Model.Oleo.StaticStroke(rt.Model.StaticLoad) * 100:F1}), load {unit.ForceAsmb.Length() / 1000:F2} kN, touching {unit.Touching}");
        }
    }

    /// <summary>The checks that need no time: the saved state's round trip through its file, the pad decks, and the stress over the whole run.</summary>
    private static void Checks(Vehicle v)
    {
        var gear = GearParts.Gear(v).ToList();
        // Saved state: odd values on a spare unit, written to the file, read back from the file onto another.
        const string key = "__selftest#0";
        var a = new GearParts.Unit { Runtime = new GearRuntime(GearModel.For(gear[0].Type.Spec)) };
        var ta = a.Runtime.Tuning;
        a.WantUp = true;
        ta.Brakes = false; ta.BrakeGain = 1.7f; ta.Steering = false; ta.SteerInvert = true; ta.SteerLimit = 0.4f;
        ta.Spring = 2.1f; ta.Damper = 0.6f; ta.Friction = 0.3f; ta.Breakable = false;
        GearStore.Remember(key, a);
        GearStore.Flush(force: true);
        GearStore.Reload();
        var b = new GearParts.Unit { Runtime = new GearRuntime(GearModel.For(gear[0].Type.Spec)) };
        bool found = GearStore.Restore(key, b);
        var tb = b.Runtime.Tuning;
        bool same = found && b.WantUp && b.Runtime.Sequencer.Gear >= 1f && !tb.Brakes && tb.BrakeGain == 1.7f && !tb.Steering && tb.SteerInvert
                    && tb.SteerLimit == 0.4f && tb.Spring == 2.1f && tb.Damper == 0.6f && tb.Friction == 0.3f && !tb.Breakable;
        GearStore.Forget(key);
        GearStore.Flush(force: true);
        if (!same) { Finish(false, $"saved gear state did not come back from its file (found {found})"); return; }
        Report("PASS saved gear state came back from its file: up, and all nine settings");

        var (padOk, padText) = GearParts.PadCheck(v);
        if (!padOk) { Finish(false, "launch pad decks: " + padText); return; }
        Report("PASS launch pad decks: " + padText);

        // Breaking is on throughout: an ordinary drop, taxi, braking and a turn must not break a gear.
        float peak = gear.Max(g => g.Unit.Runtime.PeakStress);
        bool broken = gear.Any(g => g.Unit.Runtime.Broken);
        Finish(!broken, $"stress over the whole run peaked at {peak * 100:F0}% of breaking, {(broken ? "a gear BROKE" : "no gear broke")}");
    }

    private static readonly Queue<string> Queue = new();
    private static int _batch;

    /// <summary>
    /// The automatic landing, watched: the craft is handed to the autolander the first time this is called, and
    /// from then on the test only looks on, logs a line every five seconds, and ends when the craft stands still,
    /// is lost, or runs out of time. For the "autoland" mode (after a take-off) and the "catland" mode (after a
    /// ride off the catapult).
    /// </summary>
    private static void LandWatch(Vehicle v, double t, double sp)
    {
        if (double.IsNaN(_landBegan))
        {
            _landBegan = t;
            _landStopped = double.NaN;
            _landShot = t + 20.0;
            WingFlight.TestCommand = null; WingFlight.TestLimit = null; WingFlight.TestSmooth = null; _towed = null;
            var strips = AutoLand.Strips(v);
            if (strips.Count == 0) { Finish(false, "the autolander knows no landing strip here"); return; }
            AutoLand.Strip strip = strips.FirstOrDefault(x => x.Lift > 0.0) ?? strips[0];
            // GEAR_SLOPE: the glide path's angle for this test, degrees (a steeper path makes a shorter circuit)
            if (float.TryParse(Environment.GetEnvironmentVariable("GEAR_SLOPE"), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out float slope)) AutoLand.SlopeDeg = slope;
            // every frame of the flying, for whoever reads the test afterwards (logs/procaeroparts_autoland.csv)
            AutoLand.TraceTo = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Log.FilePath) ?? ".", "procaeroparts_autoland.csv");
            AutoLand.Engage(v, strip);
            Report($"LAND: handed to the autolander for '{strip.Name}', {strips.Count} strip(s) known, {Height(v):F0} m up at {sp:F0} m/s");
        }
        if (t >= _flightNext) { _flightNext = t + 5.0; Report($"LAND +{t - _landBegan:F0} s: {AutoLand.Now}: {AutoLand.Status}"); }
        // A picture with the windows and the path drawn on the screen in it, every 45 s: the path is for the
        // eye, and this is how the test's author sees it (exports/screenshots).
        if (!_catFilm && t >= _landShot) { _landShot = t + 45.0; HarmonyLib.AccessTools.Method(typeof(Program), "Screenshot")?.Invoke(null, new object[] { 1, "ui" }); }
        if (v.Parts.Parts.Length < _seamParts) { AutoLand.Disengage("the test ended"); Finish(false, $"something came off {t - _landBegan:F0} s into the landing: {v.Parts.Parts.Length} of {_seamParts} parts; last: {AutoLand.Status}"); return; }
        if (AutoLand.Now == AutoLand.Stage.Stopped)
        {
            if (_catFilm) { if (double.IsNaN(_landStopped)) _landStopped = t; if (t - _landStopped < 6.0) return; }
            bool onStrip = Math.Abs(AutoLand.StopY) < 30.0 && AutoLand.StopX > 0.0 && AutoLand.StopX < AutoLand.StripLength && AutoLand.TouchX > 0.0;
            Finish(onStrip && Upright(v) > 0.9, $"automatic landing {(onStrip ? "on the strip" : "OFF the strip")}: touched down {AutoLand.TouchX:F0} m along it and {AutoLand.TouchY:+0.0;-0.0} m off its line, sinking {AutoLand.TouchSink:F1} m/s, " +
                $"stopped {AutoLand.StopX:F0} m along it and {AutoLand.StopY:+0.0;-0.0} m off its line after a roll of {AutoLand.StopX - AutoLand.TouchX:F0} m (the strip is {AutoLand.StripLength:F0} m), " +
                $"{t - _landBegan:F0} s after it was handed over, upright {Upright(v):F2}, {v.Parts.Parts.Length} of {_seamParts} parts");
            return;
        }
        if (AutoLand.Now == AutoLand.Stage.Off) { Finish(false, $"the autolander stopped {t - _landBegan:F0} s in: {AutoLand.Why}; last: {AutoLand.Status}"); return; }
        if (t - _landBegan > LandSeconds) { AutoLand.Disengage("the test ended"); Finish(false, $"no landing in {LandSeconds:F0} s; last: {AutoLand.Status}"); }
    }

    /// <summary>
    /// The tanks for a test (GEAR_FUEL, GEAR_OXYGEN: 0 to 1): every engine tank's liquid oxygen is brought to the
    /// one share of what the craft was saved with, and everything else in those tanks to the other. For a craft
    /// tested at the weight it lands at: the spaceplane comes back from orbit with its oxygen gone, and
    /// takes off with 114 t of it.
    /// </summary>
    private static Vehicle? _filled;
    private static void TestFill(Vehicle v)
    {
        if (ReferenceEquals(_filled, v)) return;
        _filled = v;
        static double? Share(string name) => double.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double f) ? Math.Clamp(f, 0.0, 1.0) : null;
        double? fuel = Share("GEAR_FUEL"), oxygen = Share("GEAR_OXYGEN");
        if (fuel is null && oxygen is null) return;
        try
        {
            double before = v.TotalMass, propellantBefore = v.PropellantMass;
            foreach (Tank tank in v.Parts.Modules.Get<Tank>())
            {
                if (tank.RoleAffinity != ConsumerRole.Engine) continue;
                foreach (Mole mole in tank.Moles)
                {
                    double? share = mole.SubstancePhase.Id.StartsWith("O2", StringComparison.Ordinal) ? oxygen : fuel;
                    if (share is { } f) v.Parts.Moles.GetModuleAndAllMutableStatesForInitialization(mole).State.Mass *= (float)f;
                }
            }
            HarmonyLib.AccessTools.Method(typeof(ResourceManager), "OnContentsReplaced")?.Invoke(null, new object[] { v.Parts });
            Report($"FILL: fuel to {(fuel ?? 1.0) * 100:F0} % and oxygen to {(oxygen ?? 1.0) * 100:F0} % of what it was saved with: propellant {propellantBefore / 1000:F1} t before (craft {before / 1000:F1} t)");
        }
        catch (Exception e) { Report($"FILL failed: {e.Message}"); }
    }

    private static void Finish(bool pass, string why)
    {
        FilmOver();
        Report((pass ? "PASS " : "FAIL ") + why);
        if (Queue.Count == 0)
        {
            Report($"SHAPES guarded: the main thread waited for the physics step {ShapeGuard.Waits} times before taking the shapes");
            Report("END");
            WingFlight.TestLimit = null;
            WingFlight.TestAssistGain = null;
            WingFlight.TestGimbalGain = null;
            WingFlight.TestSmooth = null;
            JetParts.TestContrail = null;
            JetParts.TestSupply = null;
            JetParts.TestForceOxygen = null;
            AutoLand.TraceTo = null;
            _phase = Phase.Done;
            return;
        }
        // The next test of the batch, in the same launch: everything this one held is let go, its craft is
        // taken out of the world (the next one is put down on the same spot), and the wait starts again.
        try
        {
            JetParts.Test = null; JetParts.TestAir = null; JetParts.TestAttitude = null;
            WingFlight.TestCommand = null;
            _towed = null; BrakeOverride = null; SteerOverride = null;
            if (Find() is { } old) Universe.DestroyVehicle(old);
            string[] f = Queue.Dequeue().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            _craft = f[0];
            _location = f[1];
            _mode = f.Length > 2 ? f[2] : "full";
            JetParts.TestSupply = _mode == "edit" || _mode == "spawn" ? null : 1f;
            // The flight tests fly on the plain stability assist whatever Rhen's panel says (HeadingHold.TestOff).
            HeadingHold.TestOff = !(_mode == "edit" || _mode == "spawn");
            // a heading-hold test cut short (a craft lost) gives the panel's HOLD back here, before the next test flies
            if (_hhStage >= 0) { HeadingHold.Heading = _hhWasHeading; _hhStage = -1; }
            _phase = Phase.WaitWorld;
            Clock.Restart();
            Report($"NEXT craft={_craft} location={_location} mode={_mode} (test {_batch - Queue.Count} of {_batch})");
        }
        catch (Exception e)
        {
            Queue.Clear();
            Report($"FAIL the next test of the batch could not be started: {e.Message}");
            Report("END");
            _phase = Phase.Done;
        }
    }

    private static Vehicle? Find() =>
        Universe.CurrentSystem?.All.TryGet(_craft, out Astronomical? a) == true ? a as Vehicle : null;

    /// <summary>
    /// Seats one free kitten in a craft put down for Rhen to fly, the way the game seats its starting
    /// crews (Universe.SeatCrew). A craft made by SpawnCraft comes with every seat empty, and the game lets
    /// nobody fly a craft with no crew: the first craft handed over on the launch pad could not be flown
    /// (Rhen, 2026-11-25: "there is no pilot so i can't fly").
    /// </summary>
    private static void SeatPilot(Vehicle v)
    {
        try
        {
            foreach (KittenRosterEntryData kitten in Universe.KittenRoster.Kittens)
            {
                if (kitten.AssignedToVehicle || kitten.Retired || kitten.Kia) continue;
                v.MarkLaunched();
                CrewSeatResult seated = v.AddCrewToFirstAvailableSeat(kitten.NameHash);
                if (seated == CrewSeatResult.Seated) { kitten.StartMission(v.Id); Report($"PILOT {kitten.Name} seated in {v.Id}"); return; }
                Report($"PILOT not seated: {seated}");
                return;
            }
            Report("PILOT not seated: no free kitten in the roster");
        }
        catch (Exception e) { Report($"PILOT not seated: {e.Message}"); }
    }

    /// <summary>Puts a craft from the vehicle library on the home body's ground at a latitude and longitude, aglM above it (Airships' SpawnCraft).</summary>
    /// <summary>The "airhold" mode's start: height over the ground, m, and speed along the nose, m/s.</summary>
    // (5000 m: at 30x a 3 degree descent of 15 real seconds is 7.5 simulated minutes, 7 km at 300 m/s, and from 1500 m
    // Concordia_005 reached the sea, 2026-12-01)
    private const double AirStartM = 5000.0, AirStartSpeed = 120.0;

    private static void SpawnCraft(string craft, double lat, double lon, double aglM, double speedAlongNose = 0.0)
    {
        VehicleSaves.Refresh();
        VehicleSave? save = null;
        foreach (VehicleSave s in VehicleSaves.AsSpan())
            if (s.Id == craft) save = s;
        if (save is null) throw new InvalidOperationException($"no craft '{craft}' in the vehicle library");
        PartTree tree = save.Load(Program.MainViewport) ?? throw new InvalidOperationException("craft failed to load");
        Celestial earth = (Celestial)Universe.CurrentSystem!.HomeBody!;
        OffsetMassProperties mp = tree.ComputeInertMassPropertiesAsmb() + tree.ComputePropellantMassPropertiesAsmb();
        (double3 min, double3 max) = tree.ComputeBoundingBoxAsmb();
        // Vehicle +X is up: lower the box's bottom by the height to spawn at.
        // over the sea the game puts the craft over the seabed: the air start is lifted by the water's depth (sea level is
        // taken as the mean radius here, before there is a craft to ask for the ocean's radius)
        double seabed = earth.GetTerrainHeightFromDirCcf(earth.GetDirCcfFromLatLon(lat, lon));
        if (aglM > 5.0 && seabed < 0.0) aglM -= seabed;
        min = new double3(min.X - aglM - 0.3, min.Y, min.Z);
        Vehicle.InitialKinematicState ks = Vehicle.GetInitialKinematicStateForLocation(
            earth, Universe.GetNextSimStep().NextTime, lat, lon, min, max, double3.Unpack(in mp.Offset), new byte4(255, 200, 0, 255));
        Orbit orbit = ks.Orbit;
        if (speedAlongNose > 0.0)
        {
            // flying: the root part's +X is the nose (the mod's cockpits, HelmHook), level since the craft stands +X up
            double3 noseAsmb = double3.UnitX.Transform(tree.Root.Asmb2VehicleAsmb);
            double3 noseCci = noseAsmb.Transform(ks.Body2Cce).Transform(earth.GetCci2Cce().Inverse());
            var sv = ks.Orbit.StateVectors;
            orbit = Orbit.CreateFromStateCci(earth, Universe.GetNextSimStep().NextTime, sv.PositionCci, sv.VelocityCci + noseCci.Normalized() * speedAlongNose, new byte4(255, 200, 0, 255));
        }
        InputEvents.CreateVehicleBuffer.Add(new InputEvents.CreateVehicleData
        {
            System = Universe.CurrentSystem,
            Parent = ks.Orbit.Parent,
            Id = craft,
            Body2Cce = ks.Body2Cce,
            BodyRates = ks.BodyRates,
            Orbit = orbit,
            Root = tree.Root,
        });
    }
}
