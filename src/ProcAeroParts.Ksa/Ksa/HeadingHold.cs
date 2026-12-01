using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// A heading and climb hold for winged craft (owner, 2026-11-29: "can you also add a 'heading' angle and pitch?
/// so i can set it and the aircraft will automatically point that way, it should also flatten out roll angle to
/// the surface. it would also be useful if it could switch the T modes to use heading instead of just rate. in
/// addition WASD would adjust the heading at an adjustable rate").
///
/// What it is. A second mode of the stability assist (the game's T key, the flight computer out of Manual). The
/// flight panel's HOLD switch picks it, and switching it to HEADING switches the assist on too: RATE is the assist as
/// it was (each axis stops its spin and holds where it stops); HEADING flies the craft to a compass heading and a
/// climb angle, wings level. While it flies:
///   - A and D turn the heading wanted, S and W raise and lower the climb wanted (the game's yaw and pitch keys,
///     whatever they are bound to), the heading at KeyRate degrees a second, which the panel sets, and the climb at a
///     third of that. Q and E still roll the
///     craft by hand while held; let go, the wings come back level.
///   - On the panel each number has arrows that step it (5 degrees of heading, 1 of climb) and can be dragged;
///     LEVEL holds the heading flown now and level flight.
/// It takes the heading and climb the craft has when it comes on (no steeper than 15 degrees, and near the ground at
/// least 5 up), so switching it on changes little at once.
///
/// When it has the craft. Two seconds after the wheels leave the ground, from MinOnM up, and 20 % over the stall: so
/// it can be switched on before the take-off and fly the climb-out (2026-12-01; it used to wait for 150 m and 15 s,
/// and the plain assist meanwhile let the owner's craft sink back onto the runway). Not while the autolander flies.
///
/// How it flies (rewritten 2026-12-01 against the in-game "hdghold" test, GearScenario.HoldTest: the Concordia, the
/// Viper, the Skylifter and a cabin flyer, each through a level hold, a 90 degree turn, a climb, a descent and a half
/// turn):
///   - Heading. The track, not the nose (with no wind they are the same, and the track does not swing with a
///     sideslip). Its error asks for a turn rate (0.3 per second of each radian off, at most 0.12 rad/s); the
///     turn asks for the bank of a clean turn at this speed, at most BankMostDeg and no more than leaves the speed
///     15 % over the stall at that bank's load. On the heading the bank asked for is nothing: wings level to the
///     ground under the craft.
///   - Climb. A flight path angle, -30 to +30 degrees (0 is level flight whatever the nose does), eased toward 3
///     degrees down as the speed nears the stall, and near the ground (under GroundM) kept from going much below
///     level. Its error asks for a pitch rate (PathRate), with the turn's own pitch rate added in a bank, and the
///     pitch rate is held by a loop sized from what this craft's elevators can do here and now (Flight.Control),
///     whose integral is the trim: it holds 0.1 degree in level flight on every craft tested.
///   - The rudder holds the sideslip at nothing and damps any yaw that is not the turn's own.
/// The engine gimbals are held at their trim while it flies (GimbalCalmHook): the game steers them for a rocket
/// from the same keys, which here change the heading wanted and not the craft.
///
/// North is the planet's +Z (Celestial.GetLatitudeFromCcf), east is north x up.
/// </summary>
internal static class HeadingHold
{
    /// <summary>HEADING (true) or RATE (false): what the stability assist does. The flight panel's HOLD switch.</summary>
    public static bool Heading;
    /// <summary>The heading wanted, degrees from north, east +; the climb wanted, degrees; how fast the keys turn them, degrees a second.</summary>
    public static double HeadingDeg, ClimbDeg;
    public static float KeyRate = 10f;
    /// <summary>The height over the ground (or a pad's deck) under which the hold does not take the craft, m.</summary>
    public const double MinOnM = 10.0;
    /// <summary>Under this height over the ground the climb flown is kept from going much below level (Ground has why), m.</summary>
    public const double GroundM = 150.0;
    /// <summary>For the panel and the tests: the height over the ground or deck under the craft, m.</summary>
    public static double AglM;
    /// <summary>Set by the in-game flight tests (GearScenario): RATE whatever the panel says, so a test flies the same for
    /// everyone. The owner's panel was on HEADING on 2026-11-30, and the hold took the test craft in its climb.</summary>
    public static bool TestOff;
    /// <summary>For the in-game test: a roll held as if by the pilot's Q or E (-1 to 1), or null.</summary>
    public static double? TestRoll;
    /// <summary>For the tests: the length of the last physics step the law ran on, s.</summary>
    public static double LastStepS;
    /// <summary>Seconds of flight after a wheel last touched before the hold takes the craft.</summary>
    public const double AfterTouchS = 2.0;
    private static double _lastTouch;
    private static Vehicle? _touchCraft;
    /// <summary>For the panel: whether it has the craft now, the heading and climb it has, and a line saying why not.</summary>
    public static bool Flying { get; private set; }
    public static double NowHeadingDeg, NowClimbDeg, NowBankDeg;
    public static string Why = "";

    private static Vehicle? _craft;
    private static double3? _cmd;
    private static double _trim, _stick, _stall = double.NaN;
    /// <summary>The pitch law's numbers: how fast the path is turned toward the climb wanted (per second, per radian
    /// off), and how firmly the pitch rate is held (its natural rate, rad/s, and its damping).</summary>
    private const double PathRate = 0.5, PitchW = 2.5, PitchZeta = 0.8;
    /// <summary>How fast the climb aimed at follows the one wanted, degrees a second; how much the path's rate of change is damped.</summary>
    private const double RefRate = 3.0, GammaDamp = 0.6;
    private static double _ref = double.NaN, _lastGamma = double.NaN, _gammaDot;
    /// <summary>The most bank a turn is flown with, degrees, where the speed allows it.</summary>
    private const double BankMostDeg = 55.0;
    /// <summary>The fastest the heading is turned, rad/s: a standard rate turn (3 degrees a second), whatever the speed.</summary>
    private const double TurnRateMost = 3.0 * Math.PI / 180.0;
    /// <summary>The hold comes on only this far over the stall speed.</summary>
    private const double OnOverStall = 1.2;
    /// <summary>The quickest loop a physics step of dt seconds can follow is StepFloor / dt rad/s.</summary>
    private const double StepFloor = 0.5;
    /// <summary>For the panel and the tests: the climb flown just now, degrees (the one wanted, eased for speed and the ground).</summary>
    public static double ClimbFlownDeg;
    /// <summary>For the panel: why the climb flown is not the one wanted ("" when it is).</summary>
    public static string Easing = "";


    /// <summary>
    /// The hold's law, once a physics step (WingFlight.Assist asks, with the step's own length): the surfaces' command
    /// while it has the craft, or null. It used to run once a drawn frame, its step held to 0.25 s; in a time warp the
    /// game takes several physics steps a frame, and the surfaces were steered from a command up to half a simulated
    /// second old (owner, 2026-12-01: "can you test oscillations at higher warp speeds? 10x is the goal and 30x is
    /// ideal"). Run here it sees every step, and its loops are made no quicker than the step can follow (StepFloor).
    /// </summary>
    public static double3? Fly(Vehicle v, WingFlight.Flight fl, double dt)
    {
        if (!Flying || !ReferenceEquals(v, _craft) || v.Orbit.Parent is not Celestial body || dt <= 0.0) return null;
        dt = Math.Min(dt, 1.0);
        LastStepS = dt;
        doubleQuat toCcf = body.GetCci2Ccf();
        double3 pos = v.Orbit.StateVectors.PositionCci.Transform(toCcf), vel = v.GetSurfaceVelocityCci().Transform(toCcf);
        double3 up = pos.Normalized();
        double3 north = double3.UnitZ - double3.Dot(double3.UnitZ, up) * up;
        north = north.Length() > 1e-6 ? north.Normalized() : double3.Cross(up, double3.UnitX).Normalized();
        double3 east = double3.Cross(north, up);
        double speed = vel.Length(), vn = double3.Dot(vel, north), ve = double3.Dot(vel, east), vz = double3.Dot(vel, up);
        double ground = Math.Sqrt(vn * vn + ve * ve);
        double3 nose = WingFlight.NoseCcf(v);
        double track = ground > 2.0 ? Math.Atan2(ve, vn) : Math.Atan2(double3.Dot(nose, east), double3.Dot(nose, north));
        double gamma = Math.Asin(Math.Clamp(vz / Math.Max(speed, 1.0), -1.0, 1.0));
        var (lean, upright) = WingFlight.Bank(v);
        double phi = Math.Asin(Math.Clamp(lean, -1.0, 1.0));
        if (!upright) phi = (lean >= 0.0 ? Math.PI : -Math.PI) - phi;
        double agl = AglM;
        double3 pilot = WingFlight.PilotKeys(v);
        // How quick a loop this step can follow: a natural rate of at most StepFloor over the step's length (at 30x a
        // physics step can be a third of a second).
        double wMost = StepFloor / dt;
        // the stall speed, as the autolander finds it: lift goes with speed squared
        if (speed > 25.0 && fl.GAvailable > 0.05)
        {
            double stallNow = speed / Math.Sqrt(fl.GAvailable);
            _stall = double.IsNaN(_stall) ? stallNow : _stall + (stallNow - _stall) * Math.Min(1.0, dt / 3.0);
        }
        double stall = double.IsNaN(_stall) ? 60.0 : _stall;

        // Roll: the bank that turns the track toward the heading wanted (none on it: wings level), then the roll
        // rate that takes the craft to that bank. Q and E roll by hand while held.
        double room = Math.Min(1.0, 1.15 * stall / Math.Max(speed, 1.0));
        // (up to BankMostDeg: at 30, tried first, a craft at 165 m/s turned 2 degrees a second, and a half turn took 90 s)
        double bankMost = Math.Min(BankMostDeg, Math.Max(5.0, Math.Acos(Math.Min(1.0, room * room)) / D)) * D;
        // (A standard rate turn, 3 degrees a second, with the bank that takes: about 32 degrees at 120 m/s and up to
        // BankMostDeg at speed. With a fixed 40 degree limit and 7 degrees a second asked, the Viper at 370 m/s turned
        // 1.2 degrees a second and a slow craft was banked harder than it needed.)
        // The turn asked for each radian off is 0.3 a second, but no more than gives 6 degrees of bank for each degree off:
        // at 370 m/s 0.3 asked 11 degrees of bank a degree, and the Viper's wings rocked a degree either way on the
        // heading; 3 degrees, tried next, rolled it out of a turn over 20 s (in-game wobble tests, 2026-12-01).
        double headingGain = Math.Min(0.3, 6.0 * 9.81 / Math.Max(ground, 1.0));
        double turnLeft = Math.Clamp(headingGain * Wrap(track - HeadingDeg * D), -TurnRateMost, TurnRateMost);
        double bankWanted = Math.Clamp(Math.Atan(turnLeft * ground / 9.81), -bankMost, bankMost);
        double rollWanted = Math.Clamp(Math.Min(1.5, wMost) * (phi - bankWanted), -0.6, 0.6);        // to the right +
        if (TestRoll is { } tr) pilot = new double3(pilot.X, tr, pilot.Z);
        // The roll rate loop's correction each step is kept under StepFloor of what would overshoot: the craft answers the
        // stick over its roll's own time (its rate at a full stick over its turning-up at a full stick, RollFull over
        // Flight.Control), and a step longer than that (a 30x warp) made the wings rock 8 degrees either way.
        double rollTime = fl.Control.Y > 1e-3 ? Math.Max(fl.RollFull, 0.3) / fl.Control.Y : 1.0;
        double rollEase = Math.Min(1.0, StepFloor * rollTime / dt);
        double rollStick = pilot.Y != 0.0 ? pilot.Y : Math.Clamp(rollEase * (2.0 * rollWanted - fl.Rates.Y) / Math.Max(fl.RollFull, 0.3), -1.0, 1.0);

        // Pitch: the climb angle is steered through the pitch rate. Speed comes first: from 40 % over the stall down to 15 %
        // over it, the climb flown is eased from the one wanted to 3 degrees down, whatever the panel says (the number set
        // is kept and comes back as the speed does). And near the ground (under GroundM) it is not let down much below
        // level: at most 3 degrees down at GroundM, nothing at the ground.
        double spare = Math.Clamp((speed / stall - 1.15) / 0.25, 0.0, 1.0);
        double climbFlown = spare * ClimbDeg + (1.0 - spare) * Math.Min(ClimbDeg, -3.0);
        if (agl < GroundM) climbFlown = Math.Max(climbFlown, -3.0 * Math.Max(agl, 0.0) / GroundM);
        ClimbFlownDeg = climbFlown;
        Easing = Math.Abs(climbFlown - ClimbDeg) < 0.5 ? "" : spare < 1.0 ? "kept from the stall" : "near the ground";
        // The climb aimed at moves toward the one to fly at RefRate degrees a second, not in one step, and the path's own
        // rate of change is damped (GammaDamp, the rate filtered over half a second): stepped from an 8 degree climb to
        // level, the Viper and the Skylifter went 1.8 degrees past it and swung for twenty seconds on the first law
        // without these (in-game test, 2026-12-01).
        _ref = double.IsNaN(_ref) ? gamma / D : _ref + Math.Clamp(climbFlown - _ref, -RefRate * dt, RefRate * dt);
        double gammaRate = double.IsNaN(_lastGamma) ? 0.0 : (gamma - _lastGamma) / dt;
        _lastGamma = gamma;
        _gammaDot += (gammaRate - _gammaDot) * Math.Min(1.0, dt / 0.5);
        double pathError = _ref * D - gamma;
        // The pitch rate wanted: the path turned toward the climb at PathRate per second of each radian off (at most
        // 3.4 degrees a second), and the turn's own: in a bank the nose comes round the turn at (g/V) tan(bank) sin(bank).
        double turnPitch = 9.81 / Math.Max(speed, 20.0) * Math.Tan(Math.Clamp(phi, -1.2, 1.2)) * Math.Sin(phi);
        double qWanted = Math.Clamp(PathRate * pathError - GammaDamp * _gammaDot, -0.06, 0.06) + (upright ? turnPitch : 0.0);
        // The stick for it, from what this craft's elevators can do here and now (Flight.Control, pitch rad/s2 at a full
        // stick): a rate loop that settles at PitchW rad/s, damped to PitchZeta, whose integral is the trim. The first
        // law (until 2026-12-01) asked for a load from Flight.GPerStick and learned its trim only within 3 degrees of the
        // climb wanted: switched on in the climb-out of the owner's craft it could not hold the climb, and the craft sank.
        double c = Math.Max(fl.Control.X, 0.05);
        double w = Math.Min(PitchW, wMost);
        double kq = Math.Min(2.0 * PitchZeta * w / c, 3.0), ki = Math.Min(w * w / c, 6.0);
        // Upside down or banked past 60 degrees (switched on in a roll, or rolled there by hand with Q and E) a pull does
        // not raise the path, and upside down it lowers it: the climb waits, the nose is only held from swinging, and the
        // trim is not learned, until the roll law has the wings back within 65 degrees of level (the turns go to BankMostDeg, under that).
        bool steep = !upright || Math.Abs(phi) > 65.0 * D;
        if (steep) qWanted = 0.0;
        double qErr = qWanted - fl.Rates.X;
        double raw = _trim + kq * qErr;
        // the trim does not wind up against a stick that is already at its end
        if (!steep && !((raw >= 1.0 && qErr > 0.0) || (raw <= -1.0 && qErr < 0.0))) _trim = Math.Clamp(_trim + ki * qErr * dt, -1.0, 1.0);
        double stickWanted = Math.Clamp(_trim + kq * qErr, -1.0, 1.0);
        _stick += Math.Clamp(stickWanted - _stick, -4.0 * dt, 4.0 * dt);

        // The rudder: against the sideslip, against any yaw that is not the turn's own, a little with the roll.
        var (_, beta) = WingFlight.Incidence(v);
        double turnYaw = -9.81 * Math.Sin(phi) / Math.Max(speed, 20.0);
        double easeYaw = Math.Min(1.0, 8000.0 / Math.Max(fl.Q, 100.0));
        // (and, as the roll, no quicker than the step: the yaw rate loop's rate is 1.5 Flight.Control.Z a second)
        easeYaw = Math.Min(easeYaw, StepFloor / Math.Max(1.5 * Math.Max(fl.Control.Z, 1e-3) * dt, 1e-6));
        double yawStick = Math.Clamp((3.0 * beta - 1.5 * (fl.Rates.Z - turnYaw) + 0.3 * rollStick) * easeYaw, -1.0, 1.0);
        _cmd = new double3(_stick, rollStick, yawStick);
        return _cmd;
    }

    /// <summary>For the tests: the surfaces' command it gave last, while it flies the craft, or null.</summary>
    public static double3? CommandFor(Vehicle v) => Flying && ReferenceEquals(v, _craft) ? _cmd : null;

    private static double Wrap(double a) => Math.Atan2(Math.Sin(a), Math.Cos(a));
    private const double D = Math.PI / 180.0;

    /// <summary>Once a frame, on the main thread.</summary>
    public static void Tick(double dt)
    {
        Vehicle? v = Program.ControlledVehicle;
        bool was = Flying;
        Flying = false;
        if (v is null || v.Orbit.Parent is not Celestial body) { Why = "no craft"; _craft = null; return; }
        if (WingFlight.FlightOf(v) is not { } fl) { Why = "the craft has no wings of this mod"; _craft = null; return; }
        dt *= Universe.GetSimulationSpeed();
        if (dt <= 0.0) { Flying = was && ReferenceEquals(v, _craft); return; }
        dt = Math.Clamp(dt, 1e-3, 0.25);

        // where the craft is and how it goes, planet-fixed
        doubleQuat toCcf = body.GetCci2Ccf();
        double3 pos = v.Orbit.StateVectors.PositionCci.Transform(toCcf), vel = v.GetSurfaceVelocityCci().Transform(toCcf);
        double3 up = pos.Normalized();
        double3 north = double3.UnitZ - double3.Dot(double3.UnitZ, up) * up;
        north = north.Length() > 1e-6 ? north.Normalized() : double3.Cross(up, double3.UnitX).Normalized();
        double3 east = double3.Cross(north, up);
        double speed = vel.Length(), vn = double3.Dot(vel, north), ve = double3.Dot(vel, east), vz = double3.Dot(vel, up);
        double ground = Math.Sqrt(vn * vn + ve * ve);
        double3 nose = WingFlight.NoseCcf(v);
        double track = ground > 2.0 ? Math.Atan2(ve, vn) : Math.Atan2(double3.Dot(nose, east), double3.Dot(nose, north));
        double gamma = Math.Asin(Math.Clamp(vz / Math.Max(speed, 1.0), -1.0, 1.0));
        var (lean, upright) = WingFlight.Bank(v);
        double phi = Math.Asin(Math.Clamp(lean, -1.0, 1.0));                       // bank, to the left +
        if (!upright) phi = (lean >= 0.0 ? Math.PI : -Math.PI) - phi;
        NowHeadingDeg = (track / D + 360.0) % 360.0;
        NowClimbDeg = gamma / D;
        NowBankDeg = -phi / D;

        bool touching = GearParts.Gear(v).Any(g => g.Unit.Touching);
        // Height over what is under the craft: the terrain, or a pad's deck (the runways are pads; the deck is found by
        // a ray on the pad's own shape, GearParts.DeckUnder, so the whole length of a runway counts).
        // (over the sea, its surface: the terrain height there is the seabed's)
        double groundR = Math.Max(body.MeanRadius + body.GetTerrainHeightFromDirCcf(up), v.PhysicsEnvironment.OceanRadius);
        double agl = pos.Length() - groundR - (GearParts.DeckUnder(v) ?? 0.0);
        AglM = agl;
        double now = Universe.GetElapsedSeconds();
        if (touching || !ReferenceEquals(v, _touchCraft)) { _lastTouch = now; _touchCraft = v; }
        bool on = was && ReferenceEquals(v, _craft);
        Why = !Heading || TestOff ? "RATE: the assist holds where the craft stops"
            : v.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual ? "HEADING is set: switch the assist on (T)"
            : AutoLand.Flying ? "the autolander has the craft"
            : touching ? "on the ground"
            : speed < 25.0 ? "too slow"
            // It comes on once the wheels have been off the ground AfterTouchS seconds and the craft is MinOnM up, so it can
            // be switched on for the climb-out (owner, 2026-12-01: "it wasn't working well for me"; it used to wait for
            // 150 m and 15 s, and on the plain assist meanwhile the craft sank back onto the runway). It lets go under
            // a third of that, sinking: that is a landing, and the pilot's.
            : now - _lastTouch < AfterTouchS && !on ? "just off the ground"
            // Nor close to the stall: the CabinFlyer, held from 2 s after lift-off at 69 m/s, a few over its stall, fell
            // into a stall and a roll no pitch law could have caught (in-game test, 2026-12-01). The assist (RATE) has the
            // craft until it has 20 % in hand.
            : !on && fl.GAvailable > 0.05 && speed < OnOverStall * speed / Math.Sqrt(fl.GAvailable) ? $"too slow for the hold ({speed:F0} m/s, on over {OnOverStall * speed / Math.Sqrt(fl.GAvailable):F0})"
            : agl < (on ? MinOnM / 3.0 : MinOnM) && (!on || vz < 0.0) ? $"too low ({agl:F0} m)"
            : "";
        if (Why.Length > 0) { _craft = null; return; }

        // coming on: take the heading and climb the craft has
        if (!was || !ReferenceEquals(v, _craft))
        {
            _craft = v;
            HeadingDeg = NowHeadingDeg;
            // the climb it has, but no steeper than 15 degrees either way: taken in a steep climb-out it held 30 degrees
            // until the craft was under its stall (in-game test, 2026-11-30: 128 m/s down to 68, stall 75)
            ClimbDeg = Math.Round(Math.Clamp(NowClimbDeg, -15.0, 15.0));
            // near the ground it climbs: switched on in the climb-out, at least 5 degrees
            if (agl < GroundM) ClimbDeg = Math.Max(ClimbDeg, 5.0);
            // From the assist's learned trim, the steady stick that held this craft. Not the stick it gave at that instant:
            // just after the rotation that was a hard push (the cabin flyer, -0.52), taken as the trim it dived the craft
            // into the ground two seconds after take-off (in-game test, 2026-12-01).
            _trim = Math.Clamp(WingFlight.PitchTrimOf(v), -1.0, 1.0); _stick = _trim; _stall = double.NaN;
            _ref = double.NaN; _lastGamma = double.NaN; _gammaDot = 0.0;
            Log.Info($"heading hold on: heading {HeadingDeg:F0}, climb {ClimbDeg:F0} deg, {speed:F0} m/s");
        }
        Flying = true;

        // the keys turn what is wanted, not the craft (only while the game has the keyboard)
        double3 pilot = WingFlight.PilotKeys(v);
        if (!ImGui.GetIO().WantCaptureKeyboard)
        {
            HeadingDeg = (HeadingDeg + pilot.Z * KeyRate * dt + 360.0) % 360.0;
            // the climb at a third of the key rate (at least 1 degree a second): at the full rate a tap of the key was 3 degrees
            ClimbDeg = Math.Clamp(ClimbDeg + pilot.X * Math.Max(1.0, KeyRate / 3.0) * dt, -30.0, 30.0);
        }

    }

}
