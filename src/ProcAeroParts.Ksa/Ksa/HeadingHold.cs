using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// A heading and climb hold for winged craft (Rhen, 2026-11-29: "can you also add a 'heading' angle and pitch?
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
///     third of that. The heading wanted stops 90 degrees ahead of the heading flown (LeadMostDeg). Q and E still roll the
///     craft by hand while held; let go, the wings come back level.
///   - On the panel each number has arrows that step it (5 degrees of heading, 1 of climb) and can be dragged;
///     LEVEL holds the heading flown now and level flight.
/// It takes the heading and climb the craft has when it comes on (no steeper than 15 degrees, and near the ground at
/// least 5 up), so switching it on changes little at once.
///
/// When it has the craft. Two seconds after the wheels leave the ground, from MinOnM up, and 20 % over the stall: so
/// it can be switched on before the take-off and fly the climb-out (2026-12-01; it used to wait for 150 m and 15 s,
/// and the plain assist meanwhile let Rhen's craft sink back onto the runway). Not while the autolander flies.
///
/// How it flies (rewritten 2026-12-01 against the in-game "hdghold" test, GearScenario.HoldTest: the Concordia, the
/// Viper, the Skylifter and a cabin flyer, each through a level hold, a 90 degree turn, a climb, a descent and a half
/// turn):
///   - Heading. The track, not the nose (with no wind they are the same, and the track does not swing with a
///     sideslip). Its error asks for a turn rate (0.3 per second of each radian off, at most 0.12 rad/s); the
///     turn asks for the bank of a clean turn at this speed, at most BankMostDeg and no more than leaves the speed
///     15 % over the stall at that bank's load. On the heading the bank asked for is nothing: wings level to the
///     ground under the craft.
///   - Climb. A flight path angle, -90 to +90 degrees (0 is level flight whatever the nose does; +-30 until Rhen
///     asked for 90, 2026-12-07), eased toward a glide as the speed nears the stall by as much as the hold's ASSIST
///     stall protection asks (AssistLevel.Protection), and near the ground (under GroundM) kept from going much below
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
    /// <summary>
    /// The most the heading wanted may lead the heading flown, degrees either way (Rhen, 2026-12-06: "can you make
    /// heading limted only to 90 degrees?"). The keys turn the heading wanted at KeyRate, which is faster than the
    /// craft turns, so a held key ran the heading wanted away from the craft. Past 180 degrees ahead the short way
    /// round is the other way, and the craft reversed its turn. Held to 90 degrees, a held key keeps the craft
    /// turning the way the key says, at the turn limits, for as long as it is held.
    /// </summary>
    public const double LeadMostDeg = 90.0;

    /// <summary>
    /// A heading wanted, brought to 0..360 and, while the hold flies, to within <see cref="LeadMostDeg"/> of the
    /// heading flown. For what turns the heading wanted step by step: the keys, and the panel's arrows and pull.
    /// A heading typed into the panel is taken as typed.
    /// </summary>
    public static double Limited(double wanted)
    {
        wanted = (wanted % 360.0 + 360.0) % 360.0;
        if (!Flying || !double.IsFinite(NowHeadingDeg)) return wanted;
        double lead = ((wanted - NowHeadingDeg + 540.0) % 360.0) - 180.0;
        return (NowHeadingDeg + Math.Clamp(lead, -LeadMostDeg, LeadMostDeg) + 360.0) % 360.0;
    }
    /// <summary>The height over the ground (or a pad's deck) under which the hold does not take the craft, m.</summary>
    public const double MinOnM = 10.0;
    /// <summary>Under this height over the ground the climb flown is kept from going much below level (Ground has why), m.</summary>
    public const double GroundM = 150.0;
    /// <summary>For the panel and the tests: the height over the ground or deck under the craft, m.</summary>
    public static double AglM;
    /// <summary>Set by the in-game flight tests (GearScenario): RATE whatever the panel says, so a test flies the same for
    /// everyone. Rhen's panel was on HEADING on 2026-11-30, and the hold took the test craft in its climb.</summary>
    public static bool TestOff;
    /// <summary>For the in-game tests: armed whatever craft is flown.</summary>
    public static bool TestArmed;
    private static Vehicle? _armedFor, _capturedFor;
    private static bool _assistWas;
    /// <summary>
    /// The heading and climb the craft has now become the ones wanted (the panel's TAKE CURRENT, and the T key): the way
    /// the nose points on the ground, and near the ground a climb of at least 5 degrees.
    /// </summary>
    public static void TakeCurrent()
    {
        HeadingDeg = Math.Round(NowHeadingDeg) % 360.0;
        ClimbDeg = CurrentClimb(AglM < GroundM);
    }

    /// <summary>
    /// The climb the craft flies now, as a climb wanted: rounded, and near the ground at least 5 degrees. Not held to 15
    /// degrees either way any more (it was from 2026-11-30, when a hold taken in a 30 degree climb-out flew 30 degrees
    /// down to the stall; the climb law has eased the climb to the stall protection's margins since 2026-12-01). Held
    /// to 15, a craft taken off the LaunchCatapult at Mach 1.9 in its 30 degree climb was pushed hard down to 15 (Rhen,
    /// 2026-12-09: "it seems to not realize it's going mach 2 and does full stick").
    /// </summary>
    private static double CurrentClimb(bool low)
    {
        double c = Math.Round(Math.Clamp(NowClimbDeg, -90.0, 90.0));
        return low ? Math.Max(c, 5.0) : c;
    }

    /// <summary>
    /// The flight panel's LOCK: T keeps the heading and climb wanted as they are, and does not take the craft's (Rhen,
    /// 2026-12-09: "there should be a checkbox to 'lock heading' which means the auto sync with T doesn't reset it").
    /// SYNC still takes them.
    /// </summary>
    public static bool Lock;
    /// <summary>T was pressed on the ground: the climb taken then (5 degrees) is no climb the craft flies.</summary>
    private static bool _capturedLow;

    /// <summary>The pilot switched HEADING on while flying this craft (the panel's HOLD switch): it may take this craft.</summary>
    public static void Arm(Vehicle? v) => _armedFor = v;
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
    /// <summary>
    /// The take-off, flown by the hold (Rhen's goal, 2026-12-01: "get the passenger aircraft to fly off the runway").
    /// With HEADING armed, the assist on (T) and the throttle at least half open on the ground, the hold has the craft from
    /// the brakes' release: wings level, the nose wheel and rudder on the heading taken at T, the stick neutral until the
    /// rotation speed (RotateOverStall times the stall), then the nose raised at RotateRate to TakeoffMarginDeg under the
    /// main wing's stall angle and held there until the craft can be handed to the climb law (the usual engagement rules:
    /// AfterTouchS off the ground, MinOnM up, OnOverStall over the stall). The trim it found goes on into the climb.
    /// SimplePassenger_006, its 5 % wing stalling at 8.5 degrees, rolled off the runway at the rotation every time it
    /// was flown by hand; held under the stall angle the craft cannot drop a wing.
    /// </summary>
    public static string Takeoff = "";
    private const double RotateOverStall = 1.15, RotateRate = 3.0, TakeoffMarginDeg = 3.0;
    private static bool _takeoff, _touchingNow;
    private static float _steerDeg;
    /// <summary>The nose wheel's steering while the hold flies the take-off roll, degrees left +, or null.</summary>
    public static float? SteerFor(Vehicle v) => Flying && _takeoff && _touchingNow && ReferenceEquals(v, _craft) ? _steerDeg : null;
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
    private static double _ref = double.NaN, _lastGamma = double.NaN, _gammaDot, _speedPrev = double.NaN, _vDot;
    /// <summary>The most bank a turn is flown with, degrees, where the speed allows it.</summary>
    /// <summary>The most bank a turn is flown with, degrees, where the speed allows it; set on the panel's SET GUIDANCE.</summary>
    public static double MaxBankDeg = 55.0;
    private static double BankMostDeg => MaxBankDeg;
    /// <summary>The fastest the heading is turned, rad/s: a standard rate turn (3 degrees a second), whatever the speed.</summary>
    /// <summary>How fast the heading is turned at most, degrees a second; set on the panel's SET GUIDANCE (3 is a standard rate turn).</summary>
    public static double TurnRateDeg = 3.0;
    private static double TurnRateMost => TurnRateDeg * Math.PI / 180.0;
    /// <summary>The hold comes on only this far over the stall speed.</summary>
    private const double OnOverStall = 1.2;
    /// <summary>The quickest loop a physics step of dt seconds can follow is StepFloor / dt rad/s.</summary>
    // (0.3, tried 2026-12-01 against the Viper's nose bobbing at 30x, made the roll too slow to finish a turn: the
    // SimplePassenger's wings rocked 5 degrees at 10x and 30x, where at 0.5 it passed every stage)
    private const double StepFloor = 0.5;
    /// <summary>For the panel and the tests: the climb flown just now, degrees (the one wanted, eased for speed and the ground).</summary>
    public static double ClimbFlownDeg;
    /// <summary>For the panel: why the climb flown is not the one wanted ("" when it is).</summary>
    public static string Easing = "";
    /// <summary>For the panel and the tests: the stall speed the hold reckons with, m/s.</summary>
    public static double StallMs = double.NaN;


    /// <summary>
    /// The hold's law, once a physics step (WingFlight.Assist asks, with the step's own length): the surfaces' command
    /// while it has the craft, or null. It used to run once a drawn frame, its step held to 0.25 s; in a time warp the
    /// game takes several physics steps a frame, and the surfaces were steered from a command up to half a simulated
    /// second old (Rhen, 2026-12-01: "can you test oscillations at higher warp speeds? 10x is the goal and 30x is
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
        StallMs = stall;

        // Roll: the bank that turns the track toward the heading wanted (none on it: wings level), then the roll
        // rate that takes the craft to that bank. Q and E roll by hand while held.
        var (fullMargin, glideMargin) = ProcAeroParts.Physics.AssistLevel.HoldMargins(ProcAeroParts.Physics.AssistLevel.Protection);
        double room = Math.Min(1.0, (1.0 + glideMargin) * stall / Math.Max(speed, 1.0));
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
        if (_takeoff) return TakeoffLaw(v, fl, dt, speed, ground, track, gamma, phi, stall, wMost, rollEase);

        // Pitch: the climb angle is steered through the pitch rate. Speed comes first: from 40 % over the stall down to 15 %
        // over it, the climb flown is eased from the one wanted to 3 degrees down, whatever the panel says (the number set
        // is kept and comes back as the speed does). And near the ground (under GroundM) it is not let down much below
        // level: at most 3 degrees down at GroundM, nothing at the ground.
        // The speed it goes by is the speed four seconds ahead at the rate it is falling (none taken for a rising speed),
        // and below 50 % over the stall the climb is eased toward a glide: 6 degrees down, 10 within 10 % of the stall.
        // The first rule eased only to 3 degrees down, from 40 % over: with its engines run dry at a 30x warp the
        // Concordia_005 held its height until it stalled (in-game test, 2026-12-01; a jet without thrust needs a steeper
        // path than 3 degrees to keep its speed).
        double vDotNow = double.IsNaN(_speedPrev) ? 0.0 : (speed - _speedPrev) / dt;
        _speedPrev = speed;
        _vDot += (vDotNow - _vDot) * Math.Min(1.0, dt / 1.0);
        double vAhead = speed + Math.Min(0.0, _vDot) * 4.0;
        // The climb asked is flown in full from 35 % over the stall (by the speed four seconds ahead, so an accelerating
        // craft is not held back), eased to a glide below that, 6 degrees down at 15 % over and 14 at 5 %. (From 50 % over,
        // tried first, held Rhen's SimplePassenger level after its take-off with 30 degrees asked: "it flew straight the
        // whole time", 2026-12-01.)
        // (The margins are the hold's ASSIST strength's, HoldMargins: 35 % and 15 % at full strength, as these comments
        // tell it, half that at the default, none at 0.)
        double band = fullMargin - glideMargin;
        double spare = band <= 1e-9 ? 1.0 : Math.Clamp((vAhead / stall - 1.0 - glideMargin) / band, 0.0, 1.0);
        double glide = Math.Min(ClimbDeg, -6.0 - 8.0 * Math.Clamp(((1.0 + glideMargin) * stall - vAhead) / (0.1 * stall), 0.0, 1.0));
        double climbFlown = spare * ClimbDeg + (1.0 - spare) * glide;
        if (agl < GroundM) climbFlown = Math.Max(climbFlown, -3.0 * Math.Max(agl, 0.0) / GroundM);
        ClimbFlownDeg = climbFlown;
        Easing = Math.Abs(climbFlown - ClimbDeg) < 0.5 ? "" : spare < 1.0 ? "stall protection" : "terrain clearance";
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
        // climb wanted: switched on in the climb-out of Rhen's craft it could not hold the climb, and the craft sank.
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

    /// <summary>
    /// The take-off (Takeoff has the rules). Roll: wings level. Yaw: the nose wheel and rudder turn the track onto the
    /// heading, as the autolander's roll-out steers (AutoLand, Stage.Rollout). Pitch: neutral on the roll; from the
    /// rotation speed a pitch rate of at most RotateRate toward the angle of attack wanted, and no steeper a climb than
    /// the one set, through the same rate loop and trim as the climb law.
    /// </summary>
    private static double3 TakeoffLaw(Vehicle v, WingFlight.Flight fl, double dt, double speed, double ground, double track, double gamma, double phi, double stall, double wMost, double rollEase)
    {
        // wings level (the pilot's Q and E still roll)
        double3 pilot = WingFlight.PilotKeys(v);
        double rollWanted = Math.Clamp(Math.Min(1.5, wMost) * phi, -0.6, 0.6);
        double rollStick = pilot.Y != 0.0 ? pilot.Y : Math.Clamp(rollEase * (2.0 * rollWanted - fl.Rates.Y) / Math.Max(fl.RollFull, 0.3), -1.0, 1.0);
        // the heading: everything here is to the right +, the nose wheel's angle is to the left +
        double off = Wrap(HeadingDeg * D - track);
        double pace = Math.Max(ground, 10.0);
        double turnRate = Math.Clamp(0.5 * off, -2.0 / pace, 2.0 / pace);
        double turnShort = turnRate - fl.Rates.Z;
        double wheelBase = 6.0;
        var gear = GearParts.Gear(v);
        if (gear.Count() >= 3)
        {
            var nose = gear.MaxBy(g => g.Unit.Ahead)!;
            wheelBase = Math.Max(2.0, nose.Unit.Ahead - gear.Where(g => !ReferenceEquals(g.Unit, nose.Unit)).Average(g => g.Unit.Ahead));
        }
        _steerDeg = (float)(Math.Clamp(-wheelBase / pace * (turnRate + 3.0 * turnShort), -0.35, 0.35) * 180.0 / Math.PI);
        var (alpha, beta) = WingFlight.Incidence(v);
        double yawStick = Math.Clamp(3.0 * off + 2.0 * turnShort + (_touchingNow ? 0.0 : 3.0 * beta), -0.6, 0.6);
        // pitch
        double rotate = RotateOverStall * stall;
        double alphaWanted = (fl.StallAlphaDeg - TakeoffMarginDeg) * D;
        string phase;
        double stickWanted;
        if (_touchingNow && speed < rotate)
        {
            phase = $"TAKEOFF ROLL, ROTATE AT {rotate:F0} M/S";
            _trim = 0.0;
            stickWanted = 0.0;
        }
        else
        {
            phase = _touchingNow ? $"ROTATING TO {alphaWanted / D:F0} DEG" : "CLIMBING OUT";
            double qWanted = Math.Clamp(1.0 * (alphaWanted - alpha), -RotateRate * D, RotateRate * D);
            // no steeper than the climb set (and at least 5 degrees of it near the ground, Tick)
            if (!_touchingNow) qWanted = Math.Min(qWanted, PathRate * (Math.Max(ClimbDeg, 3.0) * D - gamma));
            double c = Math.Max(fl.Control.X, 0.05);
            double w = Math.Min(PitchW, wMost);
            double kq = Math.Min(2.0 * PitchZeta * w / c, 3.0), ki = Math.Min(w * w / c, 6.0);
            double qErr = qWanted - fl.Rates.X;
            double raw = _trim + kq * qErr;
            if (!((raw >= 1.0 && qErr > 0.0) || (raw <= -1.0 && qErr < 0.0))) _trim = Math.Clamp(_trim + ki * qErr * dt, -1.0, 1.0);
            stickWanted = Math.Clamp(_trim + kq * qErr, -1.0, 1.0);
        }
        _stick += Math.Clamp(stickWanted - _stick, -4.0 * dt, 4.0 * dt);
        Takeoff = phase;
        _cmd = new double3(_stick, rollStick, yawStick);
        return _cmd.Value;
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
        // Pressing T (the assist coming on) takes the heading and climb the craft has as the ones wanted, on the runway too:
        // the way the nose points, and near the ground a climb-out of at least 5 degrees. The hold then flies those when it
        // takes the craft, not what it finds at lift-off (Rhen, 2026-12-01: "when T is pressed it should set a new
        // heading, not default to 000. so when pressing T on the runway it should be using that heading. same with climb").
        bool assistOn = v.FlightComputer.AttitudeMode != FlightComputerAttitudeMode.Manual;
        // Every press of T does it (Rhen, 2026-12-09: "every time the user presses T to activate it it should automatically
        // sync to its current heading"), unless the panel's LOCK is on.
        if (assistOn && (!_assistWas || !ReferenceEquals(v, _capturedFor)))
        {
            _capturedFor = v;
            _capturedLow = touching;
            // A press of T with HEADING chosen arms it for the craft flown (Rhen, 2026-12-09: "heading was activated but it
            // says 'not activated for this craft, click heading'"). The panel lit HEADING from the saved setting while the hold
            // waited for a click for each new craft. That rule (2026-12-01) kept a HEADING left on from an earlier craft from
            // taking a new one with that craft's old targets; T now takes this craft's own heading and climb, so the reason
            // is gone. Only a press: switching to another craft with the assist already on arms nothing.
            if (Heading && !_assistWas) _armedFor = v;
            if (!Lock)
            {
                HeadingDeg = Math.Round(NowHeadingDeg) % 360.0;
                ClimbDeg = CurrentClimb(agl < GroundM || touching);
            }
        }
        if (!assistOn) _capturedFor = null;
        _assistWas = assistOn;
        _touchingNow = touching;

        // The take-off (Takeoff has the rules): on the ground with the throttle open, and on from there until the climb
        // law may have the craft.
        bool armedHere = ReferenceEquals(_armedFor, v) || TestArmed;
        double stallHere = fl.GAvailable > 0.05 && speed > 25.0 ? speed / Math.Sqrt(fl.GAvailable) : double.NaN;
        bool climbMay = !touching && now - _lastTouch >= AfterTouchS && agl >= MinOnM && speed >= 25.0
                        && (double.IsNaN(stallHere) || speed >= OnOverStall * stallHere);
        bool takeoffNow = Heading && !TestOff && assistOn && armedHere && !AutoLand.Flying
                          && (touching ? WingFlight.EngineInputs(v).Throttle >= 0.5f : _takeoff && was && ReferenceEquals(v, _craft) && !climbMay);
        if (takeoffNow)
        {
            if (!_takeoff || !was || !ReferenceEquals(v, _craft))
            {
                _craft = v;
                _trim = 0.0; _stick = 0.0; _stall = double.NaN;
                // The parking brake off: the throttle opened with the hold armed is a take-off. The panel's brake is one
                // switch for every craft, and the autolander leaves it on when it has stopped one: the next craft spawned
                // on the runway crept along it braked and ran off the far end (in-game test, 2026-12-01).
                if (GearPanel.BrakesOn) { GearPanel.BrakesOn = false; Log.Info("heading hold: parking brake released for the take-off"); }
                Log.Info($"heading hold: flying the take-off, heading {HeadingDeg:F0}, climb {ClimbDeg:F0} deg");
            }
            _takeoff = true;
            Why = "";
            Flying = true;
            return;
        }
        bool fromTakeoff = _takeoff && was && ReferenceEquals(v, _craft);
        _takeoff = false;
        Takeoff = "";
        Why = !Heading || TestOff ? "RATE: the assist holds where the craft stops"
            : v.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual ? "HEADING armed: turn the assist on (T)"
            : AutoLand.Flying ? "autoland active"
            : touching ? (ReferenceEquals(_armedFor, v) || TestArmed ? "armed: throttle above 50% to start the takeoff roll" : "on the ground")
            : speed < 25.0 ? "too slow"
            // It comes on once the wheels have been off the ground AfterTouchS seconds and the craft is MinOnM up, so it can
            // be switched on for the climb-out (Rhen, 2026-12-01: "it wasn't working well for me"; it used to wait for
            // 150 m and 15 s, and on the plain assist meanwhile the craft sank back onto the runway). It lets go under
            // a third of that, sinking: that is a landing, and the pilot's.
            // Only a craft the pilot armed it for: clicking HOLD HEADING arms it for the craft flown then. A HEADING left on
            // from earlier, or from another craft, took Rhen's SimplePassenger two seconds after its take-off and felt like
            // "some other input controlling it" (2026-12-01).
            : !on && !ReferenceEquals(_armedFor, v) && !TestArmed ? "not armed for this craft: click HEADING"
            : now - _lastTouch < AfterTouchS && !on ? "just airborne"
            // Nor close to the stall: the CabinFlyer, held from 2 s after lift-off at 69 m/s, a few over its stall, fell
            // into a stall and a roll no pitch law could have caught (in-game test, 2026-12-01). The assist (RATE) has the
            // craft until it has 20 % in hand.
            : !on && fl.GAvailable > 0.05 && speed < OnOverStall * speed / Math.Sqrt(fl.GAvailable) ? $"below engage speed ({speed:F0} m/s, engages above {OnOverStall * speed / Math.Sqrt(fl.GAvailable):F0})"
            : agl < (on ? MinOnM / 3.0 : MinOnM) && (!on || vz < 0.0) ? $"too low ({agl:F0} m)"
            : "";
        if (Why.Length > 0) { _craft = null; return; }

        // coming on: take the heading and climb the craft has
        if (fromTakeoff && Why.Length == 0)
        {
            _ref = double.NaN; _lastGamma = double.NaN; _gammaDot = 0.0; _speedPrev = double.NaN; _vDot = 0.0;
            Log.Info($"heading hold: take-off done, climbing at {speed:F0} m/s, {agl:F0} m up, trim {_trim:F2}");
        }
        else if (!was || !ReferenceEquals(v, _craft))
        {
            _craft = v;
            // The heading and climb taken when T was pressed stand, and with LOCK on whatever was set stands. Otherwise
            // the ones the craft has now: also when T was pressed on the ground and the take-off was not the hold's (a
            // craft on the LaunchCatapult's sled with the assist on is taken in its climb-out, not at 5 degrees).
            if (!Lock && (!ReferenceEquals(_capturedFor, v) || _capturedLow))
            {
                HeadingDeg = Math.Round(NowHeadingDeg) % 360.0;
                // near the ground it climbs: switched on in the climb-out, at least 5 degrees
                ClimbDeg = CurrentClimb(agl < GroundM);
            }
            // From the assist's learned trim, the steady stick that held this craft. Not the stick it gave at that instant:
            // just after the rotation that was a hard push (the cabin flyer, -0.52), taken as the trim it dived the craft
            // into the ground two seconds after take-off (in-game test, 2026-12-01).
            _trim = Math.Clamp(WingFlight.PitchTrimOf(v), -1.0, 1.0); _stick = _trim; _stall = double.NaN;
            _ref = double.NaN; _lastGamma = double.NaN; _gammaDot = 0.0; _speedPrev = double.NaN; _vDot = 0.0;
            Log.Info($"heading hold on: heading {HeadingDeg:F0}, climb {ClimbDeg:F0} deg, {speed:F0} m/s");
        }
        Flying = true;

        // the keys turn what is wanted, not the craft (only while the game has the keyboard)
        double3 pilot = WingFlight.PilotKeys(v);
        if (!ImGui.GetIO().WantCaptureKeyboard)
        {
            // (no more than 90 degrees ahead of the heading flown: Limited)
            if (pilot.Z != 0.0) HeadingDeg = Limited(HeadingDeg + pilot.Z * KeyRate * dt);
            // the climb at a third of the key rate (at least 1 degree a second): at the full rate a tap of the key was 3 degrees
            ClimbDeg = Math.Clamp(ClimbDeg + pilot.X * Math.Max(1.0, KeyRate / 3.0) * dt, -90.0, 90.0);
        }

    }

}
