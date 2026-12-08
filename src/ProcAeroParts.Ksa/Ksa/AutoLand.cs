using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// An automatic landing (Rhen, 2026-11-25: "can you try and make an autolander?", and then "keep running
/// until you're able to land an aircraft after takeoff, ideally on the runway").
///
/// What it flies. A craft with the mod's wings and landing gear, from wherever it is in the air to a stop on
/// a landing strip. It works the same controls the pilot has and no others: the stick (WingFlight.Command
/// asks here first), the throttle, the gear, the flaps and the airbrake (WingFlight.Flight), the wheel brakes
/// and the steering (GearHooks asks here), and the game's own drogue parachutes.
///
/// A strip is a straight line on the ground between two ends (Strip). Two kinds are known:
///   - where the craft last stood still on its wheels, taken as the start of a runway pointing the way the
///     craft pointed (so a craft can always come back to where it took off), and
///   - the airfield runway of the LaunchCatapult mod, when that mod is there (asked for by name, so this mod
///     builds without it).
///
/// The landing, in the strip's own frame (x along it from the end landed at, y to the left, h above it):
///   ToFix    to a point on the strip's line, out beyond its end: far enough for a straight run-in of about a
///            minute at the approach speed. Height is brought to the glide path's height there.
///   Final    down the line: the track is steered at the line the way a pilot closes on it (aimed at a point
///            on it some way ahead, so the closing angle shrinks as the line comes near), and the height
///            follows the glide path to an aim point a little way along the strip. Gear down, flaps down.
///   Flare    close to the ground the sink is held to a little over half a metre a second, engines idle.
///   Rollout  a wheel on the ground: brakes, airbrake, drogue parachutes, and the wheels and rudder steered
///            for the line, until the craft stands still. Then the parking brake goes on.
///
/// How the stick is worked. Nothing here is tuned to one craft:
///   - Pitch asks for a LOAD, as the catapult test's climb does (GearScenario has what the first try, steering
///     the stick straight from an angle, did to a lively craft). The climb or sink wanted gives a turn rate of
///     the flight path, that gives the load the wings must carry, and the stick for that load is read off what
///     the G limiter has worked out for this craft at this speed (Flight.GPerStick, GBase).
///   - Roll asks for a roll RATE, and the stick for that rate is read off what the roll limiter has worked out
///     (Flight.RollFull). The bank asked for is the one that turns the track at the rate wanted.
///   - The approach speed is 1.2 times the stall speed, and the stall speed is worked out from the most load
///     the wings could carry at the speed they have now (Flight.GAvailable).
///
/// The ground. The first landing flown (JetTest_001 at the Kilimanjaro airfield, 2026-11-25) turned back for
/// the runway's far end, came down to the run-in's height five kilometres out and was lost there: that end of
/// the runway looks at the mountain, and the ground five kilometres out stands some 300 m over the runway. So:
///   - Both ends of a strip are looked over when it is taken (Survey): the ground under the run-in line, every
///     250 m out to 25 km, gives the least glide angle that clears it. The end with the lower one is landed
///     at, and the glide path is made as steep as that end needs where the pilot's setting is flatter.
///   - In the air the ground ahead along the craft's track is looked at four times a second (Ahead): where the
///     craft would come within its clearance of it, the climb that clears it is flown, at full throttle.
///
/// The circuit. The second landing flown had the craft past the far end of the runway when it was handed over,
/// and the run-in point behind it. Flown straight at, that point was reached going the wrong way, the craft
/// turned back through half a circle that carried it kilometres off the line while it was already coming down
/// the glide path, met the ground ahead, climbed away at full throttle to 300 m/s, and went round like that
/// until the test's time ran out. So:
///   - A craft that is not yet out beyond the run-in point flies there down one side of the strip, parallel to
///     it and two turn-radii out (the downwind leg), and turns in from abeam the point, which brings it onto
///     the line at the end of that half circle. The side is the one with the lower ground (Pattern), and the
///     circuit's height is at least 250 m over the highest ground in it; the run-in is made longer where the
///     glide path needs it to come down from there.
///   - On the run-in the glide path is followed only once the craft is on the line and pointing along it.
///     Until then it holds the circuit's height, and the gear stays up.
///   - The game's stabilisation is switched off while the autolander flies and put back after: it held the
///     heading the craft had, and with it on a 40 degree bank turned the craft at half the rate it should.
///   - A climb for ground ahead is flown at full throttle only below the circuit's speed.
///
/// Coming in fast and high (the spaceplane, let go by the launch catapult at 650 m/s and 5 km, 2026-11-26):
///   - While the craft is far faster than its circuit speed it is not taken down: thicker air at that speed is
///     what breaks a craft. It flies level, or on up, with the engines idle until the air has slowed it.
///   - The load asked of the wings is held between 0.2 g and 3 g whatever the path asks for. A path's turn rate
///     that is a gentle push at 100 m/s is four g at 650.
///   - A craft that is still too high where the circuit would turn in flies the downwind leg on, a kilometre
///     more for every hundred metres it is too high, and turns in from there.
///   - The circuit's width is worked out again when the approach speed found for the craft has moved by more
///     than a sixth (the stall speed read 5 km up is a fifth more than the one read at the strip).
///
/// The engines. An idling jet still pushes: the spaceplane's gives 90 kN, a third of the craft's weight when it
/// comes home empty, and with it idling the craft would not slow under 131 m/s for an approach speed of 93. So
/// the engines are shut down when the throttle has been shut for two seconds and the craft is still too fast,
/// and lit again when it wants power. In the flare they are shut down outright.
///
/// The roll-out. The spaceplane's first touch-down (129 m/s, on the line, sinking half a metre a second) had
/// the brakes on with one main wheel on the ground and the stick pushed forward at once; ten seconds later it
/// was 200 m off the strip and a part was gone. So the nose is let down at two degrees a second, and the
/// brakes wait until every wheel is down.
///
/// Steering on the ground. The spaceplane's second roll-out (2026-11-27, being filmed) left the runway. Its
/// record: the craft leaned a few degrees onto one main wheel; the brakes, which hold as hard as the load on a
/// wheel lets them, pulled harder on that side and the craft began to turn, two degrees a second, with the
/// nose wheel asked for a third of a degree against it (a wheel angle worked out as if tyres never slipped,
/// which against a sideways pull is nothing); the swing back went 27 m the other side, the craft tipped onto
/// one main wheel with a wing tip down, all the braking went to that wheel and it went round and off the
/// edge. So:
///   - The steering asks for a turn rate (half the track's error a second, and never more than 0.2 g
///     sideways) and holds the craft to it: the wheel angle that rate has at this speed with the craft's own
///     wheelbase, three times the error in the turn rate on top, and a part that is added up for as long as
///     the craft turns at another rate than asked (that part finds the tyre slip a sideways pull needs).
///   - The rudder gets the same.
///   - The roll stick holds the wings level four times as hard, and while the craft leans more than 8 degrees
///     the brakes are let go.
///
/// The strip's real surface. A strip was taken as flat, at the height of its end. The airfield's runway is a
/// deck on piers whose pieces do not all stand at one height, and the spaceplane's fifth landing (2026-11-26)
/// flared for a surface that was not there: 366 m along the strip it was a metre under where the deck was
/// taken to be and had touched nothing. So once the craft is within 8 km the deck is looked for under the
/// strip's line every 100 m (Deck, with the gear's own surface finder), and where one is found:
///   - the glide path ends a little way along the deck, wherever along the strip that begins, and heights
///     are counted from the deck's level there;
///   - the flare counts its height from the deck under the craft and its sink against the deck's own slope.
/// A strip with no deck (open ground) is flat between its ends, as before.
/// The engines are kept idling through the flare and shut down 4 m up: shut down as the flare began, the
/// craft's sink grew from 8 to 11 m/s in the two seconds it most needed to shrink.
/// A steady few metres to one side of the line (7 m all the way down, that landing) is taken out slowly by
/// turning the track wanted a little (the line trim).
///
/// The rudder, and going round again. The spaceplane's fourth landing ended in the ground (Rhen: "the
/// autopilot took the craft into a nose dive when it didnt see a landing solution. the 'no landing solution'
/// alternative route needs more work too so it doesnt crash the vehicle"). What the flight's record showed: on
/// its run-in at 95 m/s, gear down, the craft began to slide sideways; the steering asked for bank to the
/// right; the wing surfaces' drag pulled the nose further the wrong way; with the air 30 degrees off the nose
/// the swept wing rolled the craft to the LEFT, to 67 degrees, against a right stick, and it went down in a
/// spiral with the pitch stick pulled right back. Nothing had touched the rudder: the autolander flew with it
/// centred, and with the game's stabilisation off nothing else damps a craft's yaw. So:
///   - The rudder holds the sideslip at nothing, damps the yaw against the rate a turn at this bank has, and
///     goes with the roll stick a little (a roll surface's drag pulls the nose the other way).
///   - The bank asked for is no more than leaves the speed 15 % over the stall at that bank's load.
///   - Banked past 50 degrees the pitch stick does not pull: the wings come level first.
///   - Going round again is a stage of its own: gear up, power on, straight along the strip and climbing,
///     until the craft is 250 m up (or at the circuit's height) and a quarter faster than its approach speed.
///     Only then does it turn for the circuit.
///
/// Closing on the line. The run-in's steering aimed the track at a point on the line ten seconds ahead, at up
/// to 50 degrees. The spaceplane (2026-11-26, fourth landing) came at the line at 50 degrees and 100 m/s, began
/// its turn a kilometre from it, and a turn of 50 degrees at 28 degrees of bank takes 700 m sideways at that
/// speed and more with the time the roll takes: it went 350 m through the line, came back through it again,
/// and went round. Now the angle the track may make with the line is the one a turn at the bank allowed can
/// still take out in the distance left (with four tenths to spare), and near the line the old aiming, eight
/// seconds ahead. Far off the line it flies almost square to it, which brings it onto the line out by the
/// run-in point and not half way down the run-in. It counts as lined up within 20 degrees and 100 m (or a
/// twentieth of the distance to go), and a craft that is not lined up holds its height or goes on down to
/// the run-in's height: it does not climb back up to it.
///
/// Game time. Everything here is counted in the game's seconds, not the clock's: with time sped up (owner,
/// 2026-11-26, during the spaceplane's third landing: "it may have something to do with my time warp") the
/// steering counted a fifth of the time the craft flew, turned in late and came to the threshold 60 m to one
/// side, where it flared beside the runway and sank past it. And so, whatever the cause: a craft that is not
/// over the strip and pointing along it 700 m before the threshold goes round again, and so does one in the
/// flare that finds itself off to the side or below the strip.
///
/// Not done yet: no wind (the game has none), no going round again from a bad approach except one that
/// overshoots the strip while still high, nothing for a craft with no power that is too low to reach the
/// strip, and the look ahead is along a straight line, so a turn inside a valley is not foreseen.
/// </summary>
internal static class AutoLand
{
    /// <summary>A landing strip: the two ends of its centre line, planet-fixed, and how high a craft's centre of mass stands over that line at rest (0 where the line was taken from a standing craft).</summary>
    public sealed record Strip(string Name, Celestial Body, double3 A, double3 B, double Lift);

    public enum Stage { Off, ToFix, Final, Flare, Rollout, Stopped }

    public static Stage Now { get; private set; }
    public static Strip? Target { get; private set; }
    /// <summary>Landed from the B end toward A (set when it is engaged, by which end the craft is nearer; the window can turn it round).</summary>
    public static bool Reverse;
    /// <summary>The glide path's angle, degrees.</summary>
    public static float SlopeDeg = 3f;
    /// <summary>A line for the window and the test log, and why it last stopped.</summary>
    public static string Status { get; private set; } = "";
    public static string Why { get; private set; } = "";
    /// <summary>For the test: where it touched down and where it stopped, in the strip's frame, m, and the sink at the touch, m/s.</summary>
    public static double TouchX = double.NaN, TouchY = double.NaN, TouchSink = double.NaN, StopX = double.NaN, StopY = double.NaN;
    public static double StripLength { get; private set; }
    /// <summary>For the test's film: how far along the strip the craft is (before its end, less than nothing) and how high over it, m.</summary>
    public static double Along { get; private set; } = double.NaN;
    public static double Over { get; private set; } = double.NaN;

    /// <summary>
    /// For the tests: a file the flying is written to, a line each frame (Rhen, 2026-11-26, watching the spaceplane
    /// porpoise round its circuit: "are you taking flight data to give you ideas of what's happening in data?").
    /// Null, as it is for the pilot, writes nothing.
    /// </summary>
    public static string? TraceTo;
    private static System.IO.StreamWriter? _trace;

    private static void Trace(string line)
    {
        if (TraceTo is null) { _trace?.Dispose(); _trace = null; return; }
        try
        {
            if (_trace is null)
            {
                _trace = new System.IO.StreamWriter(TraceTo, false);
                _trace.WriteLine("t,stage,x,y,h,speed,vz,gamma_deg,gamma_wanted_deg,alpha_deg,pitch_rate_dps,g_wings,g_more_asked,per_stick,g_per_stick,limiter_trim,trim,stick_wanted,stick,bank_deg,bank_wanted_deg,roll_rate_dps,roll_stick,roll_full,throttle,thrust_kn,lift_kn,drag_kn,mass_t,q_kpa,mach,aoa_deg,sideslip_deg,yaw_rate_dps,yaw_stick,track_deg,track_wanted_deg,surfaces");
            }
            _trace.WriteLine(line);
        }
        catch (Exception) { TraceTo = null; }
    }

    private static Vehicle? _craft;
    private static double3 _cmd;
    private static bool _brake, _chutes;
    private static float _steerDeg, _throttle;
    private static double _gammaPrev = double.NaN, _gammaDot;
    private static double _trim, _stick, _speedWas = double.NaN, _accel, _stall = double.NaN, _still, _airbrake, _onGround, _idle, _rolled, _noseHold;
    private static bool _engine = true, _goAround;
    /// <summary>The deck's level along the strip's line, as distances from the planet's centre every 100 m from the end landed at (null: none found, the strip is flat), where the deck begins, and when it was last looked for.</summary>
    private static double _steerHold;
    private static double[]? _levels;
    private static double _deckFrom, _deckAt = double.NaN, _lineTrim;
    private static bool _deckReverse;
    private static System.IO.StreamWriter? _rollTrace;
    /// <summary>The least glide angle that clears the ground under each end's run-in, as a slope (A's end, B's end), and what the look ahead last found.</summary>
    private static double _clearA, _clearB, _floorRate, _lookAt = double.NaN, _groundUnder, _clock;
    /// <summary>The circuit: which side of the strip it is flown on (+1 left, -1 right, as the strip is landed on), how far out, its least height over the strip, and what it was worked out for.</summary>
    private static double _side = 1.0, _wide = 4000.0, _patternFloor, _patternApproach;
    private static bool _patternDone, _patternReverse, _stabilised;
    private static Strip? _home;
    private static string _homeOf = "";
    private static readonly Dictionary<string, double> RestHeight = new();

    public static bool Flying => Now is Stage.ToFix or Stage.Final or Stage.Flare or Stage.Rollout;

    /// <summary>The stick the autolander holds for this craft (pitch up, roll right, yaw right), or null where it is not flying it.</summary>
    public static double3? CommandFor(Vehicle v) => Flying && ReferenceEquals(v, _craft) ? _cmd : null;
    /// <summary>The wheel brakes held on for this craft, or null to leave them to the pilot.</summary>
    public static bool? BrakeFor(Vehicle v) => Now == Stage.Rollout && ReferenceEquals(v, _craft) ? _brake : null;
    /// <summary>The steering asked of the gear, degrees (left +), or null to leave it to the pilot.</summary>
    public static float? SteerFor(Vehicle v) => Now == Stage.Rollout && ReferenceEquals(v, _craft) ? _steerDeg : null;

    /// <summary>The strips a craft can be landed on, the nearest first.</summary>
    public static List<Strip> Strips(Vehicle v)
    {
        var list = new List<Strip>();
        if (v.Orbit.Parent is not Celestial body) return list;
        if (_home is not null && _homeOf == v.Id && ReferenceEquals(_home.Body, body)) list.Add(_home);
        if (CatapultRunway() is { } ends && ReferenceEquals(ends.Body, body))
            list.Add(new Strip("Kilimanjaro airfield runway", ends.Body, ends.A, ends.B, RestHeight.TryGetValue(v.Id, out double rest) ? rest : 2.5));
        // The Cape airfield's three runways (Rhen, 2026-12-08: the autolander did not know them)
        foreach (var s in CatapultStrips())
            if (ReferenceEquals(s.Body, body))
                list.Add(new Strip($"{s.Name} runway", s.Body, s.A, s.B, RestHeight.TryGetValue(v.Id, out double rest2) ? rest2 : 2.5));
        double3 here = v.Orbit.StateVectors.PositionCci.Transform(body.GetCci2Ccf());
        list.Sort((p, q) => Near(p, here).CompareTo(Near(q, here)));
        return list;
    }

    public static double Near(Strip s, double3 here) => Math.Min((here - s.A).Length(), (here - s.B).Length());

    /// <summary>The LaunchCatapult mod's runway: the two ends of its deck's centre line. Null without that mod, or before it has found its runway.</summary>
    private static (Celestial Body, double3 A, double3 B)? CatapultRunway()
    {
        try
        {
            System.Type? runway = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "LaunchCatapult")?.GetType("LaunchCatapult.Runway");
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            return runway?.GetProperty("Ends", any)?.GetValue(null) as (Celestial, double3, double3)?;
        }
        catch (Exception) { return null; }
    }

    /// <summary>The LaunchCatapult mod's other runways (Runway.Strips: the Cape airfield's), or none.</summary>
    private static List<(string Name, Celestial Body, double3 A, double3 B)> CatapultStrips()
    {
        try
        {
            System.Type? runway = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "LaunchCatapult")?.GetType("LaunchCatapult.Runway");
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            return runway?.GetProperty("Strips", any)?.GetValue(null) as List<(string, Celestial, double3, double3)> ?? new();
        }
        catch (Exception) { return new(); }
    }

    public static void Engage(Vehicle v, Strip strip)
    {
        if (v.Orbit.Parent is not Celestial body || !ReferenceEquals(body, strip.Body)) { Why = "the craft is not at that strip's planet"; return; }
        double3 here = v.Orbit.StateVectors.PositionCci.Transform(body.GetCci2Ccf());
        // Landed from the end whose run-in clears the ground at the lower angle; where the two are within half a degree
        // of each other, from the end the craft is on the side of, which has the strip ahead of it once it is on the line.
        _clearA = Survey(strip, false); _clearB = Survey(strip, true);
        Reverse = Math.Abs(Math.Atan(_clearA) - Math.Atan(_clearB)) > 0.5 * Math.PI / 180.0 ? _clearB < _clearA
                                                                                            : double3.Dot(here - 0.5 * (strip.A + strip.B), strip.B - strip.A) > 0.0;
        _floorRate = 0.0; _lookAt = double.NaN; _patternDone = false; _pathAt = double.NaN;
        // The game's stabilisation off while this flies (the summary has why), and back on afterwards if it was on.
        _stabilised = v.FlightComputer.AttitudeMode != FlightComputerAttitudeMode.Manual;
        if (_stabilised) Stabilisation(v);
        _craft = v; Target = strip;
        _trim = WingFlight.PitchTrimOf(v); _stick = _trim; _gammaPrev = double.NaN; _gammaDot = 0.0; _speedWas = double.NaN; _accel = 0.0; _still = 0.0; _airbrake = 0.0; _onGround = 0.0; _brake = false; _chutes = false; _steerDeg = 0f; _idle = 0.0; _rolled = 0.0; _noseHold = 0.0; _engine = true; _goAround = false; _levels = null; _deckFrom = 0.0; _deckAt = double.NaN; _lineTrim = 0.0; _steerHold = 0.0;
        _throttle = WingFlight.EngineInputs(v).Throttle;
        TouchX = TouchY = TouchSink = StopX = StopY = double.NaN;
        Why = "";
        Now = Stage.ToFix;
        Log.Info($"autoland: engaged for '{strip.Name}', from its {(Reverse ? "far" : "near")} end, {Near(strip, here) / 1000.0:F1} km away; " +
                 $"the ground under the run-in asks for {Math.Atan(_clearA) * 180 / Math.PI:F1} deg at the near end and {Math.Atan(_clearB) * 180 / Math.PI:F1} deg at the far end");
    }

    public static void Disengage(string why)
    {
        if (Now == Stage.Off) return;
        Log.Info($"autoland: off ({why})");
        if (_craft is not null && WingFlight.FlightOf(_craft) is { } fl && Now != Stage.Stopped) { fl.Flap = 0.0; fl.Airbrake = 0.0; }
        if (_craft is not null && _stabilised && _craft.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual) Stabilisation(_craft);
        Why = why;
        _trace?.Dispose(); _trace = null; _rollTrace?.Dispose(); _rollTrace = null;
        Now = Stage.Off;
        _craft = null;
    }

    private static double Wrap(double a) => Math.Atan2(Math.Sin(a), Math.Cos(a));

    /// <summary>The flare: the sink is the height left over this many seconds.</summary>
    private const double FlareSeconds = 4.0;
    /// <summary>The distance between a craft's nose wheel and its main wheels taken for the steering on the ground, m. A guess that errs long, which steers gently.</summary>
    private const double WheelBase = 8.0;
    /// <summary>How far to either side of a strip's line its surface is taken to reach, m.</summary>
    private const double HalfWidth = 25.0;

    /// <summary>The game's stabilisation key, pressed for this craft.</summary>
    private static void Stabilisation(Vehicle v)
        => InputEvents.VehicleInputBuffer.Add(new InputEvents.VehicleInputData { Vehicle = v, Action = InputAction.ToggleStabilization, KeyAction = Brutal.GlfwApi.GlfwKeyAction.Press });

    /// <summary>
    /// The circuit for the end being landed at: the side with the lower ground under it, and the height that
    /// clears the highest ground on that side by 250 m. The ground is read every 500 m over the strip's length and
    /// the run-in beyond it, out to one and a third times the circuit's width.
    /// </summary>
    private static void Pattern(Strip strip, double3 near, double3 along, double3 left, double length, double runIn, double wide, double ySign, bool keepSide)
    {
        double level = near.Length();
        double High(double side)
        {
            double top = double.NegativeInfinity;
            for (double px = -runIn - 1.5 * wide; px <= length + 1000.0; px += 500.0)
                for (double py = 0.0; py <= 1.34 * wide; py += 500.0)
                    top = Math.Max(top, Ground(strip.Body, near + along * px + left * (side * py)) - level);
            return top;
        }
        double onLeft = High(1.0), onRight = High(-1.0);
        // the lower side; where there is little in it, the side the craft is already on
        if (!keepSide) _side = Math.Abs(onLeft - onRight) > 100.0 ? (onLeft < onRight ? 1.0 : -1.0) : ySign >= 0.0 ? 1.0 : -1.0;
        _patternFloor = (_side > 0.0 ? onLeft : onRight) + 250.0;
        _patternDone = true; _patternReverse = Reverse;
        Log.Info($"autoland: circuit on the {(_side > 0 ? "left" : "right")}, {wide / 1000.0:F1} km out; the highest ground stands {onLeft:F0} m over the strip on the left and {onRight:F0} m on the right, so no lower than {_patternFloor:F0} m over it");
    }

    /// <summary>
    /// The steering for the two stages flown to a path, in the strip's frame: the track angle and the climb wanted,
    /// the most bank, and the stage to go on with. One place for it, because it is used twice: to fly the craft
    /// (Tick), and to work out where that flying will take it, for the path drawn on the screen (Predict).
    /// </summary>
    private const double HoldPace = 0.05, PathPace = 0.1;

    private static (double Chi, double Sink, double Bank, Stage Next) Law(Stage stage, double x, double y, double h, double chi, double ground, double speed, double vz,
        double runIn, double fixHeight, double tanSlope, double aim, double length, double over, double closing)
    {
        double vx = ground * Math.Cos(chi);
        // To the circuit's height, and held there; and below, the glide path's height. Each metre off asks for HeightPace
        // m/s of climb or sink. At 0.1 and 0.25 (until 2026-12-01) Rhen's SimplePassenger_007, whose climb follows the
        // one asked about 6 s late, swung from the top of its range to the bottom every 30 s down the whole approach,
        // 6 degrees up to 11.5 down, and met the runway sinking at 13 m/s.
        double hold = Math.Clamp(HoldPace * (fixHeight - h), -0.12 * speed, 0.1 * speed);
        if (stage == Stage.ToFix)
        {
            // Not yet out beyond the run-in point: down the side of the strip to a point abeam it, then the turn in
            // (which the run-in's own steering makes, from there). Already beyond it: straight to it.
            // Too high to turn in: 300 m over the run-in's height, and a hundred metres more for each kilometre the
            // craft is out beyond the run-in point. It then flies the downwind leg on (to 40 km at the most).
            bool tooHigh = h - fixHeight > 300.0 + 0.10 * Math.Max(0.0, -runIn - x) && x > -runIn - 40000.0;
            bool downwind = x > -runIn - 200.0 || (tooHigh && vx < 0.0);
            double chiWanted = downwind ? Math.Atan2(_side * _wide - y, Math.Min(-runIn - 300.0 - x, -2000.0)) : Math.Atan2(-y, -runIn - x);
            double sink = hold;
            // while it is still turning round, no more than a gentle descent: the wings' lift goes into the turn
            if (Math.Abs(Wrap(chiWanted - chi)) > 1.0) sink = Math.Max(sink, -0.03 * speed);
            double toFix = Math.Sqrt((x + runIn) * (x + runIn) + y * y);
            bool onLine = x < -0.3 * runIn && Math.Abs(y) < 0.3 * -x && vx > 0.0;
            bool turnIn = downwind ? x < -runIn && !tooHigh : toFix < Math.Max(1500.0, 12.0 * ground) || onLine;
            return (chiWanted, sink, 35.0, turnIn ? Stage.Final : Stage.ToFix);
        }
        double radius = 1.4 * ground * ground / (9.81 * Math.Tan((h > 150.0 ? 28.0 : 15.0) * Math.PI / 180.0)), offLine = Math.Abs(y);
        double wanted = -Math.Sign(y) * Math.Min(Math.Atan2(offLine, Math.Max(800.0, 8.0 * ground)), Math.Min(Math.Acos(1.0 - Math.Min(offLine / Math.Max(radius, 1.0), 1.0)), 1.4));
        double pathHeight = Math.Max(0.0, (aim - x) * tanSlope);
        // down the glide path only once on the line and pointing along it
        bool established = Established(x, y, chi);
        double sinkWanted = !established ? Math.Min(hold, 0.0) : x < -runIn - 500.0 ? hold : Math.Clamp(-vx * tanSlope + PathPace * (pathHeight - h), -0.2 * speed, 0.1 * speed);
        bool overIt = Math.Abs(y) < HalfWidth - 5.0 && Math.Abs(chi) < 0.12;
        Stage next = over < Math.Clamp(closing * FlareSeconds, 8.0, 40.0) && x > -1500.0 && established && overIt ? Stage.Flare
                   : x > -700.0 && !overIt ? Stage.ToFix                     // at the threshold and not over the strip: round again
                   : x > aim + 0.25 * length && h > 40.0 ? Stage.ToFix        // past the aim point and still high: round again
                   : x > -0.25 * runIn && !established ? Stage.ToFix           // a quarter of the run-in left and not lined up: round again
                   : Stage.Final;
        return (wanted, sinkWanted, h > 150.0 ? 28.0 : 15.0, next);
    }

    /// <summary>On the strip's line and pointing along it: within 100 m of it, or a twentieth of the distance still to run, and within 20 degrees of its direction.</summary>
    private static bool Established(double x, double y, double chi) => Math.Abs(y) < Math.Max(100.0, 0.05 * -x) && Math.Abs(chi) < 0.35;

    /// <summary>
    /// The path drawn on the screen (Rhen, 2026-11-25, while the first landings were being flown: "it would be
    /// ideal to have a rendered 'on glass' preview of where the vehicle is headed, like a traced path of intent").
    /// Where the steering above will take the craft from where it is, worked out a second at a time for up to five
    /// minutes with the craft taken to turn and to climb or sink as asked, at the speed it has now easing to its
    /// approach speed. Planet-fixed points; worked out twice a second (Tick) and drawn every frame (Draw).
    /// </summary>
    private static readonly List<double3> Path = new();
    private static double3 _fixAt, _aimAt, _nearAt, _farAt;
    private static double _pathAt = double.NaN;

    private static void Predict(Strip strip, double3 near, double3 along, double3 left, double level, double x, double y, double h, double chi, double ground, double vz,
        double approach, double runIn, double fixHeight, double tanSlope, double aim, double length)
    {
        Path.Clear();
        double3 At(double px, double py, double ph) => (near + along * px + left * py).Normalized() * (level + strip.Lift + ph);
        _fixAt = At(-runIn, 0.0, fixHeight); _aimAt = At(aim, 0.0, 0.0); _nearAt = At(0.0, 0.0, 0.0); _farAt = At(length, 0.0, 0.0);
        if (Now is not (Stage.ToFix or Stage.Final or Stage.Flare)) return;
        Stage stage = Now == Stage.Flare ? Stage.Final : Now;
        double speed = Math.Max(ground, 20.0);
        Path.Add(At(x, y, h));
        for (int step = 0; step < 300 && stage != Stage.Flare; step++)
        {
            var law = Law(stage, x, y, h, chi, speed, speed, vz, runIn, fixHeight, tanSlope, aim, length, h, -vz);
            double most = 9.81 * Math.Tan(law.Bank * Math.PI / 180.0) / speed;
            chi = Wrap(chi + Math.Clamp(Math.Clamp(0.3 * Wrap(law.Chi - chi), -0.12, 0.12), -most, most));
            vz += Math.Clamp(law.Sink - vz, -3.0, 3.0);
            x += speed * Math.Cos(chi); y += speed * Math.Sin(chi); h = Math.Max(0.0, h + vz);
            speed += Math.Clamp((stage == Stage.Final ? approach : 1.5 * approach) - speed, -2.0, 2.0);
            stage = law.Next;
            Path.Add(At(x, y, h));
            if (h <= 0.0) break;
        }
    }

    /// <summary>
    /// Draws the landing on the screen, over the game's own picture: the strip's centre line, the glide path down
    /// to its aim point, the run-in point, and the path the craft is expected to fly to get there, with a thin
    /// line down to the strip's level every ten seconds of it so its height can be read. ProcAeroPartsMod calls
    /// this with the windows.
    /// </summary>
    public static void Draw()
    {
        if (!Flying || Target is not { } strip || Now == Stage.Rollout || Program.Editor is not null) return;
        // Nothing to draw until the landing has been laid out. The autolander is engaged from a window, in the same
        // frame's drawing, and its points (Lay, on the next physics step) are still all nought when this runs. The
        // game's Normalized() throws DivideByZeroException for a nought vector, and that was the "autoland path:
        // System.DivideByZeroException ... at AutoLand.Draw()" logged a millisecond after every "autoland: engaged"
        // (2026-12-06 15:15, 2026-12-07 12:50). The first reading of it, below, was wrong: screen points near the
        // camera's plane are worth leaving out, but they never threw. It cost one frame of the drawing each time.
        if (_fixAt.LengthSquared() == 0.0 || _nearAt.LengthSquared() == 0.0) return;
        Camera camera = Program.GetMainCamera();
        float2 origin = ImGui.GetMainViewport().Pos;
        ImDrawListPtr list = ImGuiHelper.GetMainOverlayDrawList();
        Celestial body = strip.Body;
        doubleQuat ccf2Cce = body.GetCcf2Cce();
        float2 Screen(double3 ccf) => origin + camera.EgoToScreen(camera.EclToEgo(body.GetPositionEclFromCce(ccf.Transform(ccf2Cce))));
        // A point behind the camera comes back NaN; one almost level with the camera's plane comes back infinite or
        // huge (the projection divides by a depth near zero). Both are left out. Only NaN was, and the infinite ones
        // went to ImGui. (Taken on 2026-11-29 for the cause of "autoland path: System.DivideByZeroException"; it
        // was not, see the top of this function.)
        static bool Ok(float2 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && Math.Abs(p.X) < 1e5f && Math.Abs(p.Y) < 1e5f;
        void Line(double3 a, double3 b, uint color, float width)
        {
            float2 p = Screen(a), q = Screen(b);
            if (Ok(p) && Ok(q)) list.AddLine(in p, in q, color, width);
        }
        const uint strip_ = 0xC8FFFFFF;      // colours are alpha, blue, green, red
        const uint glide = 0xC878E65A;
        const uint intent = 0xE6FFC850;
        const uint pole = 0x5AFFC850;
        Line(_nearAt, _farAt, strip_, 3f);
        Line(_fixAt, _aimAt, glide, 1.5f);
        double level = _nearAt.Length();
        Line(_fixAt, _fixAt.Normalized() * level, glide, 1f);
        for (int k = 1; k < Path.Count; k++)
        {
            Line(Path[k - 1], Path[k], intent, 2.5f);
            if (k % 10 == 0) Line(Path[k], Path[k].Normalized() * level, pole, 1f);
        }
        float2 at = Screen(_fixAt);
        if (Ok(at)) list.AddText(at + new float2(6f, -6f), glide, "run-in");
        at = Screen(_aimAt);
        if (Ok(at)) list.AddText(at + new float2(6f, -6f), strip_, "touch-down");
    }

    /// <summary>
    /// The deck under the strip's line, every 100 m from the end landed at (the summary has why). Null where under
    /// three of the places looked at have a deck. A place with none between two that have one is given its
    /// neighbour's level.
    /// </summary>
    private static void Deck(Strip strip, double3 near, double3 along, double length)
    {
        int n = (int)(length / 100.0) + 1, found = 0, first = -1;
        var levels = new double[n];
        for (int i = 0; i < n; i++)
        {
            double3 at = near + along * (i * 100.0);
            levels[i] = PadSurface.TopOver(strip.Body, at.Normalized()) is { } top ? Ground(strip.Body, at) + top : double.NaN;
            if (!double.IsNaN(levels[i])) { found++; if (first < 0) first = i; }
        }
        _deckReverse = Reverse;
        if (found < 3) { _levels = null; _deckFrom = 0.0; return; }
        for (int i = first + 1; i < n; i++) if (double.IsNaN(levels[i])) levels[i] = levels[i - 1];
        for (int i = first - 1; i >= 0; i--) levels[i] = levels[i + 1];
        bool news = _levels is null;
        _levels = levels; _deckFrom = first * 100.0;
        if (news)
            Log.Info($"autoland: a deck under {found} of {n} places along the strip, from {_deckFrom:F0} m along it; its level against the strip's end, every 300 m: " +
                     string.Join(" ", Enumerable.Range(0, n).Where(i => i % 3 == 0).Select(i => (levels[i] - near.Length()).ToString("+0.0;-0.0", System.Globalization.CultureInfo.InvariantCulture))));
    }

    /// <summary>The surface's distance from the planet's centre at a place along the strip's line.</summary>
    private static double LevelAt(double x, double flat)
    {
        if (_levels is not { } levels) return flat;
        double k = Math.Clamp(x / 100.0, 0.0, levels.Length - 1.0);
        int i = Math.Min((int)k, levels.Length - 2);
        return levels[i] + (levels[i + 1] - levels[i]) * (k - i);
    }

    /// <summary>The ground's distance from the planet's centre under a point, m.</summary>
    private static double Ground(Celestial body, double3 at) => body.MeanRadius + body.GetTerrainHeightFromDirCcf(at.Normalized());

    /// <summary>
    /// The least glide slope (rise over run) that clears the ground under the run-in to one end of a strip: the
    /// ground every 250 m out to 25 km, with 60 m to spare and a hundredth of the distance more, seen from the
    /// aim point. 0 over flat ground or water.
    /// </summary>
    private static double Survey(Strip strip, bool reverse)
    {
        double3 near = reverse ? strip.B : strip.A, far = reverse ? strip.A : strip.B;
        double3 up0 = near.Normalized(), along = far - near;
        double aim = Math.Min(300.0, 0.15 * along.Length()), level = near.Length(), worst = 0.0;
        along = (along - double3.Dot(along, up0) * up0).Normalized();
        for (double out_ = 500.0; out_ <= 25000.0; out_ += 250.0)
        {
            double rise = Ground(strip.Body, near - along * out_) - level;
            worst = Math.Max(worst, (rise + 60.0 + 0.01 * out_) / (out_ + aim));
        }
        return worst;
    }

    /// <summary>
    /// The climb the ground ahead asks for, m/s (0 or less where it asks for none): the ground under the craft's
    /// track 4, 8, 14, 20 and 28 seconds on, against the craft's height now, with `clearance` to spare.
    /// </summary>
    private static double Ahead(Celestial body, double3 pos, double3 vel, double clearance)
    {
        double3 up = pos.Normalized(), flat = vel - double3.Dot(vel, up) * up;
        double height = pos.Length(), need = double.NegativeInfinity;
        foreach (double after in new[] { 4.0, 8.0, 14.0, 20.0, 28.0 })
            need = Math.Max(need, (Ground(body, pos + flat * after) + clearance - height) / after);
        return need;
    }

    /// <summary>Every frame (ProcAeroPartsMod.OnAfterFrame).</summary>
    public static void Tick(double dt)
    {
        Vehicle? v = Program.ControlledVehicle;
        if (v is null) { if (Flying) Disengage("no craft is being flown"); return; }
        if (Flying && !ReferenceEquals(v, _craft)) { Disengage("another craft was taken over"); return; }
        if (v.Orbit.Parent is not Celestial body) return;
        // the game's seconds (the summary has why); nothing is done while it stands still
        dt *= Universe.GetSimulationSpeed();
        if (dt <= 0.0) return;
        dt = Math.Clamp(dt, 1e-3, 0.25);
        doubleQuat toCcf = body.GetCci2Ccf();
        double3 pos = v.Orbit.StateVectors.PositionCci.Transform(toCcf), vel = v.GetSurfaceVelocityCci().Transform(toCcf);
        double speed = vel.Length();
        var gear = GearParts.Gear(v).ToList();
        bool touching = gear.Any(g => g.Unit.Touching), allDown = gear.Count > 0 && gear.All(g => g.Unit.Touching);

        // Where the craft stands still on its wheels is remembered as a strip pointing the way it points, and how
        // high its centre of mass stands over the ground there is remembered for the other strips.
        if (!Flying && allDown && speed < 0.3 && gear.Count >= 3)
        {
            double3 nose = WingFlight.NoseCcf(v), up = pos.Normalized();
            nose = nose - double3.Dot(nose, up) * up;
            if (nose.Length() > 0.5)
            {
                nose = nose.Normalized();
                _home = new Strip("Where it last stood (taken as a runway ahead of it)", body, pos - nose * 300.0, pos + nose * 3000.0, 0.0);
                _homeOf = v.Id;
            }
            if (CatapultRunway() is { } ends && ReferenceEquals(ends.Body, body) && (pos - ends.A).Length() + (pos - ends.B).Length() < (ends.B - ends.A).Length() + 60.0)
                RestHeight[v.Id] = pos.Length() - ends.A.Length();
        }
        if (!Flying || Target is not { } strip) return;
        if (WingFlight.FlightOf(v) is not { } fl) { Disengage("the craft has no wings of this mod"); return; }

        // ---- the strip's frame
        double3 near = Reverse ? strip.B : strip.A, far = Reverse ? strip.A : strip.B;
        double3 up0 = near.Normalized(), along = far - near;
        double length = along.Length();
        StripLength = length;
        along = (along - double3.Dot(along, up0) * up0).Normalized();
        double3 left = double3.Cross(up0, along), d = pos - near;
        double x = double3.Dot(d, along), y = double3.Dot(d, left);
        // The deck under the strip's line, looked for once the craft is near (again every ten seconds until one is
        // found, and when the strip is turned round). The aim point is a little way along it.
        _clock += dt;
        if ((_levels is null || _deckReverse != Reverse) && d.Length() < 8000.0 + length && (double.IsNaN(_deckAt) || _clock - _deckAt > 10.0)) { _deckAt = _clock; Deck(strip, near, along, length); }
        double aim = _deckFrom + Math.Min(300.0, 0.15 * (length - _deckFrom));
        double h = pos.Length() - LevelAt(aim, near.Length()) - strip.Lift;                 // over the aim point's level
        double3 upC = pos.Normalized(), alongC = (along - double3.Dot(along, upC) * upC).Normalized(), leftC = double3.Cross(upC, alongC);
        double vx = double3.Dot(vel, alongC), vy = double3.Dot(vel, leftC), vz = double3.Dot(vel, upC), ground = Math.Sqrt(vx * vx + vy * vy);
        double chi = ground > 2.0 ? Math.Atan2(vy, vx) : 0.0;                      // the track's angle off the strip's line, to the left +
        double gamma = Math.Asin(Math.Clamp(vz / Math.Max(speed, 1.0), -1.0, 1.0));
        var (lean, upright) = WingFlight.Bank(v);
        double phi = Math.Asin(Math.Clamp(lean, -1.0, 1.0));                       // bank, to the left +
        if (!upright) phi = (lean >= 0.0 ? Math.PI : -Math.PI) - phi;

        // ---- speeds. The stall speed from the most load the wings could carry now: lift goes with speed squared.
        if (!touching && speed > 25.0 && fl.GAvailable > 0.05)
        {
            double stallNow = speed / Math.Sqrt(fl.GAvailable);
            _stall = double.IsNaN(_stall) ? stallNow : _stall + (stallNow - _stall) * Math.Min(1.0, dt / 3.0);
        }
        double stall = double.IsNaN(_stall) ? 60.0 : _stall, approach = Math.Max(1.2 * stall, 35.0);
        if (!double.IsNaN(_speedWas)) _accel += ((speed - _speedWas) / dt - _accel) * Math.Min(1.0, dt / 0.7);
        _speedWas = speed;

        // The glide path: the pilot's angle, or the angle this end's ground asks for where that is steeper.
        double tanSlope = Math.Max(Math.Tan(Math.Clamp(SlopeDeg, 1.5f, 20f) * Math.PI / 180.0), Math.Min(Reverse ? _clearB : _clearA, Math.Tan(15.0 * Math.PI / 180.0)));
        double runIn = Math.Clamp(60.0 * approach, 4000.0, 15000.0);
        // The circuit, two turn-radii out at its speed and 28 degrees of bank, with a fifth to spare. Worked out once
        // for the end landed at: its side and its least height. The run-in is as long as the glide path needs to
        // come down from that height.
        double circuitSpeed = 1.5 * approach;
        // (in the thinner air up high the same craft stalls faster: the speed is brought down to the strip's air,
        // which is taken to thin by half every 5.9 km)
        double approachLow = approach * Math.Exp(-Math.Max(h, 0.0) / 17000.0), circuitLow = 1.5 * approachLow;
        bool again = _patternDone && _patternReverse == Reverse && Now == Stage.ToFix && Math.Abs(approachLow - _patternApproach) > _patternApproach / 8.0;
        if (!_patternDone || _patternReverse != Reverse || again)
        {
            _wide = Math.Clamp(2.4 * circuitLow * circuitLow / (9.81 * Math.Tan(28.0 * Math.PI / 180.0)), 2500.0, 12000.0);
            _patternApproach = approachLow;
            Pattern(strip, near, along, left, length, runIn, _wide, y, again);
        }
        runIn = Math.Clamp(Math.Max(runIn, _patternFloor / tanSlope - aim), 4000.0, 30000.0);
        double fixHeight = Math.Max((runIn + aim) * tanSlope, _patternFloor);
        // Over the strip's own surface under the craft, and closing on it (the deck may slope).
        double under = Math.Clamp(x, _deckFrom, length);
        double over = pos.Length() - LevelAt(under, near.Length()) - strip.Lift;
        Along = x; Over = over;
        double rise = _levels is null ? 0.0 : (LevelAt(under + 50.0, 0.0) - LevelAt(under - 50.0, 0.0)) / 100.0 * vx;      // the surface coming up under it, m/s
        double closing = rise - vz;
        // The ground: under the craft, and ahead along its track (four times a second: the game's height map is not free).
        if (double.IsNaN(_lookAt) || _clock - _lookAt > 0.25)
        {
            _lookAt = _clock;
            _groundUnder = pos.Length() - Ground(body, pos);
            // Not once it is lined up on the run-in: the ground under the glide path was looked over when the strip was
            // taken (Survey), and a look ahead from the craft's own height finds the strip itself in the way as soon as
            // the craft is lower than the clearance. The fourth landing flown came down the path to 78 m over the
            // threshold, on the line, and climbed away from the runway it was about to land on.
            bool linedUp = Now == Stage.Final && Established(x, y, chi) && x > -runIn - 500.0;
            _floorRate = Now is Stage.ToFix or Stage.Final && !linedUp ? Ahead(body, pos, vel, 200.0) : double.NegativeInfinity;
        }
        double chiWanted, sinkWanted, speedWanted, bankMost;
        double flap = 0.0;
        bool gearDown = false;

        switch (Now)
        {
            case Stage.ToFix:
            case Stage.Final:
            {
                var law = Law(Now, x, y, h, chi, ground, speed, vz, runIn, fixHeight, tanSlope, aim, length, over, closing);
                chiWanted = law.Chi; sinkWanted = law.Sink; bankMost = law.Bank;
                bool final = Now == Stage.Final;
                speedWanted = final ? approach : 1.5 * approach;
                // Far faster than the circuit: not down into thicker air until it has slowed.
                if (!final && speed > 1.6 * speedWanted) sinkWanted = Math.Max(sinkWanted, -0.03 * speed);
                flap = final ? 1.0 : speed < 2.0 * approach ? 0.5 : 0.0;
                gearDown = final && Established(x, y, chi) && x > -runIn - 500.0;
                if (final && law.Next == Stage.ToFix)
                {
                    _goAround = true;
                    Log.Info($"autoland: round again: {h:F0} m up at {x:F0} m along the strip, {y:+0;-0} m off its line, track {chi * 180 / Math.PI:+0.0;-0.0} deg");
                }
                Now = law.Next;
                if (_goAround)
                {
                    // straight along the strip and up, power on (below), before any turn
                    Now = Stage.ToFix;
                    chiWanted = 0.0; sinkWanted = Math.Max(0.05 * speed, 3.0); bankMost = 10.0; gearDown = false; flap = 0.5;
                    speedWanted = 1.5 * approach;
                    if ((h > Math.Min(fixHeight, 250.0) && speed > 1.25 * approach) || x > length + 4000.0) { _goAround = false; Log.Info($"autoland: {h:F0} m up at {speed:F0} m/s: turning for the circuit"); }
                }
                break;
            }
            case Stage.Flare:
            {
                chiWanted = Math.Clamp(Math.Atan2(-y, 600.0), -0.09, 0.09);
                // The sink eased off with the height left (a quarter of it a second: the flare begins where the sink the
                // craft arrives with is just that), down to a little over half a metre a second at the ground. The first
                // flare flown asked for that last sink at once from 4.4 m/s: the craft ballooned from 11 m to 48 m.
                sinkWanted = rise - Math.Max(0.9, over / FlareSeconds);
                speedWanted = 0.0;
                bankMost = 6.0;
                flap = 1.0;
                gearDown = true;
                if (touching) _onGround += dt; else _onGround = 0.0;
                if (_onGround > 0.15)
                {
                    Now = Stage.Rollout;
                    TouchX = x; TouchY = y; TouchSink = closing;
                    Log.Info($"autoland: touched down {x:F0} m along the runway, {y:+0.0;-0.0} m off centerline, at {ground:F0} m/s, sinking {closing:F1} m/s, {over:F1} m over the surface as it was taken to be");
                }
                else if (over > 60.0) Now = Stage.Final;
                else if (!touching && (Math.Abs(y) > HalfWidth || over < -3.0))
                {
                    Log.Info($"autoland: round again from the flare: {x:F0} m along the strip, {y:+0;-0} m off its line, {over:F1} m over it");
                    Now = Stage.ToFix; _goAround = true;
                }
                break;
            }
            default:        // Rollout
            {
                chiWanted = 0.0; sinkWanted = 0.0; speedWanted = 0.0; bankMost = 0.0;
                flap = 1.0;
                gearDown = true;
                break;
            }
        }

        if (Now is Stage.Final or Stage.Flare && Math.Abs(y) < 40.0 && Math.Abs(chi) < 0.1) _lineTrim = Math.Clamp(_lineTrim - 6e-5 * y * dt, -0.03, 0.03);
        else if (Now == Stage.ToFix) _lineTrim = 0.0;
        if (Now is Stage.Final or Stage.Flare) chiWanted += _lineTrim;
        GearParts.Set(v, !gearDown);
        fl.Flap = flap;
        if (double.IsNaN(_pathAt) || _clock - _pathAt > 0.5 || Path.Count == 0)
        {
            _pathAt = _clock;
            Predict(strip, near, along, left, near.Length(), x, y, h, chi, ground, vz, approach, runIn, fixHeight, tanSlope, aim, length);
        }

        if (Now == Stage.Rollout)
        {
            // On the ground. What the first roll-out flown did (JetTest_001, 2026-11-26): it touched down at 91 m/s on
            // the line, lost 4 m/s in twenty seconds with the brakes on, began to weave, and a kilometre on swung 46 m
            // off the strip and lost a part. So:
            //   - the engines are shut down (an idling jet still pushes), the flaps come in and the stick goes forward,
            //     to put the craft's weight on its wheels, where the brakes can use it;
            //   - the steering asks for a turn RATE, and a wheel angle for that rate at the speed the craft has (a
            //     wheel angle turns a craft faster the faster it rolls): half a degree of track a second for each degree
            //     the track is off, with the track aimed at the line three seconds ahead. The law before gave three
            //     times that at 85 m/s, and more for the distance off the line on top;
            //   - the rudder is given the same, gently.
            _throttle = 0f;
            // The nose wheel is the foremost gear of three or more. The brakes wait for every wheel (or eight seconds).
            _rolled += dt;
            var noseGear = gear.Count >= 3 ? gear.MaxBy(g => g.Unit.Ahead) : default;
            bool noseDown = gear.Count < 3 || noseGear.Unit.Touching;
            _brake = (allDown || _rolled > 8.0) && Math.Abs(lean) < 0.14;
            fl.Airbrake = 1.0;
            fl.Flap = 0.0;
            double chiLine = Math.Clamp(Math.Atan2(-y, Math.Max(60.0, 3.0 * ground)), -0.12, 0.12);     // the track wanted, to the left +
            double off = Wrap(chiLine - chi);                                                         // turn left for +
            // (the summary has the why of all this)
            double wheelBase = gear.Count >= 3 ? Math.Max(2.0, noseGear.Unit.Ahead - gear.Where(g => !ReferenceEquals(g.Unit, noseGear.Unit)).Average(g => g.Unit.Ahead)) : WheelBase;
            double pace = Math.Max(ground, 10.0);
            double turnRate = Math.Clamp(0.5 * off, -2.0 / pace, 2.0 / pace);                       // rad/s, to the left +
            double turnShort = turnRate + fl.Rates.Z;                                               // what the craft turns short of that (its own rate is to the right +)
            _steerHold = noseDown && ground > 3.0 ? Math.Clamp(_steerHold + 0.6 * turnShort * dt, -0.1, 0.1) : 0.0;
            double wheel = Math.Clamp(wheelBase / pace * (turnRate + 3.0 * turnShort) + _steerHold, -0.35, 0.35);    // the nose wheel's angle, rad, left +
            _steerDeg = (float)(wheel * 180.0 / Math.PI);
            double yaw = Math.Clamp(-(3.0 * off + 2.0 * turnShort), -0.6, 0.6);                       // rudder, right +
            // The nose let down at two degrees a second: the stick is moved until the craft pitches at that rate, with a
            // share straight from the rate to steady it. Once the nose wheel is on the ground, the stick forward.
            double pitchStick;
            if (!noseDown && _rolled < 8.0)
            {
                _noseHold = Math.Clamp(_noseHold + 3.0 * (-0.035 - fl.Rates.X) * dt, -0.3 - _stick, 1.0 - _stick);
                pitchStick = Math.Clamp(_stick + _noseHold - 1.5 * (fl.Rates.X + 0.035), -0.4, 1.0);
            }
            else
            {
                _stick += _noseHold; _noseHold = 0.0;
                _stick += Math.Clamp(-0.2 - _stick, -1.0 * dt, 1.0 * dt);
                pitchStick = _stick;
            }
            _cmd = new double3(pitchStick, Math.Clamp(4.0 * lean, -0.6, 0.6), yaw);
            if (TraceTo is not null)
            {
                try
                {
                    if (_rollTrace is null)
                    {
                        _rollTrace = new System.IO.StreamWriter(System.IO.Path.ChangeExtension(TraceTo, null) + "_rollout.csv", false);
                        _rollTrace.WriteLine("t,x,y,speed,vz,track_deg,track_wanted_deg,nose_deg,yaw_rate_dps,pitch_rate_dps,lean,wheel_deg,rudder,stick,brake,g_wings,gear(ahead:kN:steer)");
                    }
                    double3 noseC = WingFlight.NoseCcf(v);
                    double noseDeg = Math.Atan2(double3.Dot(noseC, leftC), double3.Dot(noseC, alongC)) * 180 / Math.PI;
                    string legs = string.Join(" ", gear.OrderByDescending(g => g.Unit.Ahead).Select(g => string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"{g.Unit.Ahead:F1}:{(g.Unit.Touching ? g.Unit.ForceAsmb.Length() / 1000 : 0.0):F0}:{g.Unit.SteerCmdDeg:F1}{(g.Unit.Runtime.Broken ? ":BROKEN" : "")}")));
                    _rollTrace.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"{_clock:F3},{x:F1},{y:F2},{ground:F2},{vz:F2},{chi * 180 / Math.PI:F2},{chiLine * 180 / Math.PI:F2},{noseDeg:F2},{fl.Rates.Z * 180 / Math.PI:F2},{fl.Rates.X * 180 / Math.PI:F2},{lean:F3},{_steerDeg:F2},{yaw:F2},{pitchStick:F2},{(_brake ? 1 : 0)},{fl.GNow:F2},{legs}"));
                }
                catch (Exception) { }
            }
            // The game's own drogue parachutes, out at the touch-down if it is fast, and let go when it is slow.
            if (!_chutes && ground > 30.0) { _chutes = true; Chutes(v, true); }
            if (_chutes && ground < 5.0) { _chutes = false; Chutes(v, false); }
            // what the wheels carry, as a share of the craft's weight, and how many of them are on the ground
            double carried = gear.Sum(g => g.Unit.ForceAsmb.Length()) / Math.Max(v.TotalMass * 9.81, 1.0);
            _still = ground < 0.5 ? _still + dt : 0.0;
            if (_still > 1.0)
            {
                StopX = x; StopY = y;
                GearPanel.BrakesOn = true;
                fl.Airbrake = 0.0; fl.Flap = 0.0;
                Log.Info($"autoland: stopped {x:F0} m along the runway, {y:+0.0;-0.0} m off centerline, {x - TouchX:F0} m after the touch-down");
                Now = Stage.Stopped;
                _trace?.Dispose(); _trace = null; _rollTrace?.Dispose(); _rollTrace = null;
                if (_stabilised && v.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual) Stabilisation(v);
                _craft = null;
                Status = $"Landed: stopped {x:F0} m along the runway, {Math.Abs(y):F1} m {(y >= 0 ? "left" : "right")} of centerline, after a roll of {x - TouchX:F0} m. Parking brake on.";
                return;
            }
            WingFlight.Engines(v, false, 0f);
            Status = $"Rolling out: {ground:F0} m/s (slowing {-_accel:F1} m/s2), {x:F0} m along the runway, {y:+0.0;-0.0} m off centerline, track {chi * 180 / Math.PI:+0.0;-0.0} deg (wanted {chiLine * 180 / Math.PI:+0.0;-0.0}), " +
                     $"wheel {_steerDeg:+0.0;-0.0} deg, the wheels carry {100 * carried:F0} % of the weight on {gear.Count(g => g.Unit.Touching)} of {gear.Count} gear, {fl.GNow:F1} g on the wings, stick {_stick:+0.00;-0.00}";
            return;
        }

        // ---- in the air
        // Roll: the bank that turns the track at the rate wanted, then the roll rate that takes the craft to that bank.
        // (the bank is no more than leaves the speed 15 % over the stall at that bank's load)
        double room = Math.Min(1.0, 1.15 * (double.IsNaN(_stall) ? 60.0 : _stall) / Math.Max(speed, 1.0));
        bankMost = Math.Min(bankMost, Math.Max(5.0, Math.Acos(Math.Min(1.0, room * room)) * 180.0 / Math.PI));
        double turnWanted = Math.Clamp(0.3 * Wrap(chiWanted - chi), -0.12, 0.12);
        double bankWanted = Math.Clamp(Math.Atan(turnWanted * ground / 9.81), -bankMost * Math.PI / 180.0, bankMost * Math.PI / 180.0);
        double rollWanted = Math.Clamp(1.5 * (phi - bankWanted), -0.6, 0.6);            // to the right +
        double rollStick = Math.Clamp((2.0 * rollWanted - fl.Rates.Y) / Math.Max(fl.RollFull, 0.3), -1.0, 1.0);

        // Ground ahead: the climb that clears it, whatever the path asks, at full throttle (below).
        bool ground_ = _floorRate > sinkWanted && Now != Stage.Flare;
        if (ground_) sinkWanted = Math.Min(_floorRate, 0.15 * speed);
        // Too slow: the nose goes down and the engines to full, whatever the path asks.
        bool slow = speed < 1.1 * stall && Now != Stage.Flare;
        if (slow) sinkWanted = Math.Min(sinkWanted, -0.05 * speed);

        // Pitch: the load that turns the flight path toward the climb or sink wanted.
        // Pitch. The climb or sink wanted is a flight path angle; the error in it asks for a turn of the path, and
        // that for a change of load, which is a share of the stick (Flight.GPerStick: what a full stick adds here).
        // What the stick has to be for the path to hold steady is not worked out but found: the error is added up
        // (_trim), slowly, and only while the craft is near what is asked.
        //
        // The first law here took the whole stick from the load the limiter's figures gave (GBase, GNow), with a slow
        // correction. Those figures are the wings' share of the load, which on a craft whose body lifts is four
        // fifths of it; the correction ran to its stop and stayed there (stick +0.56 down the whole glide path), and
        // in the flare the stick did not come back when the craft began to climb.
        double gammaWanted = Math.Asin(Math.Clamp(sinkWanted / Math.Max(speed, 1.0), -0.5, 0.5));
        double pathError = gammaWanted - gamma;
        // Falling well under the path (over 6 degrees): wings toward level first, so the whole lift pulls up. The
        // in-game test of 2026-11-30 (the Concordia handed over under its stall) held 35 degrees of bank for its
        // turn while its sink grew from 27 to 136 m/s, and was lost.
        if (pathError > 0.1 && Now != Stage.Flare)
        {
            bankWanted = Math.Clamp(bankWanted, -0.17, 0.17);
            rollWanted = Math.Clamp(1.5 * (phi - bankWanted), -0.6, 0.6);
            rollStick = Math.Clamp((2.0 * rollWanted - fl.Rates.Y) / Math.Max(fl.RollFull, 0.3), -1.0, 1.0);
        }
        // The pitch law is the heading hold's (2026-12-01, HeadingHold): the path's error asks for a pitch rate, and the
        // pitch rate is held by a loop sized from what this craft's elevators can do here and now (Flight.Control), whose
        // integral is the trim. The law before it asked for a load from Flight.GPerStick and learned its trim only within
        // 3 degrees of the path: handed the Concordia 770 m up, it let it sink at 42 m/s with the stick at +0.22 and lost
        // it (in-game test, 2026-12-01). The flare keeps a gentler pace on the path.
        double perStick = Math.Max(fl.GPerStick * fl.Trim, 0.3);      // (for the trace only)
        double more = 0.0;                                             // (for the trace only)
        double gammaRate = double.IsNaN(_gammaPrev) ? 0.0 : (gamma - _gammaPrev) / dt;
        _gammaPrev = gamma;
        _gammaDot += (gammaRate - _gammaDot) * Math.Min(1.0, dt / 0.5);
        double turnPitch = 9.81 / Math.Max(speed, 20.0) * Math.Tan(Math.Clamp(phi, -1.2, 1.2)) * Math.Sin(phi);
        double pathPace = Now == Stage.Flare ? 0.8 : 0.5;
        double qWanted = Math.Clamp(pathPace * pathError - 0.6 * _gammaDot, -0.06, 0.06) + turnPitch;
        double c = Math.Max(fl.Control.X, 0.05);
        double kq = Math.Min(2.0 * 0.8 * 1.5 / c, 3.0), ki = Math.Min(1.5 * 1.5 / c, 6.0);
        double qErr = qWanted - fl.Rates.X;
        double raw = _trim + kq * qErr;
        if (!((raw >= 1.0 && qErr > 0.0) || (raw <= -1.0 && qErr < 0.0))) _trim = Math.Clamp(_trim + ki * qErr * dt, -1.0, 1.0);
        double stickWanted = Math.Clamp(_trim + kq * qErr, -1.0, 1.0);
        _stick += Math.Clamp(stickWanted - _stick, -4.0 * dt, 4.0 * dt);
        // The rudder (the summary has why): against the sideslip, against any yaw that is not the turn's own, and a
        // little with the roll stick.
        var (alphaNow, beta) = WingFlight.Incidence(v);
        double turnYaw = -9.81 * Math.Sin(phi) / Math.Max(speed, 20.0);                 // the yaw rate of a clean turn at this bank, to the right +
        // (eased off as the air presses harder: the rudder that is right at 95 m/s is ten times too much at 300)
        double easeYaw = Math.Min(1.0, 8000.0 / Math.Max(fl.Q, 100.0));
        double yawStick = Math.Clamp((3.0 * beta - 1.5 * (fl.Rates.Z - turnYaw) + 0.3 * rollStick) * easeYaw, -1.0, 1.0);
        _cmd = new double3(_stick, rollStick, yawStick);

        // Throttle for the speed wanted, and the airbrake where idle engines are not enough.
        if (Now == Stage.Flare) _throttle = Math.Max(0f, _throttle - (float)(1.0 * dt));
        else _throttle = (float)Math.Clamp(_throttle + dt * Math.Clamp(0.03 * (speedWanted - speed) - 0.08 * _accel, -0.5, 0.5), 0.0, 1.0);
        if (slow || (ground_ && speed < 1.2 * circuitSpeed)) _throttle = 1f;
        if (_goAround && speed < 1.3 * approach) _throttle = Math.Max(_throttle, 0.3f);
        // Shut down where idling is still too much push, lit again where power is wanted (the summary has why).
        bool power = _throttle > 0.02f;
        if (Now == Stage.Flare) _engine = over > 4.0;
        else if (_engine)
        {
            _idle = !power && speed > speedWanted + 4.0 && _accel > -0.3 ? _idle + dt : 0.0;
            if (_idle > 2.0) { _engine = false; _idle = 0.0; }
        }
        else if (power || speed < speedWanted + 1.0) _engine = true;
        WingFlight.Engines(v, _engine, _throttle);
        if (speed > speedWanted + 15.0 && _throttle <= 0.02f) _airbrake = 1.0;
        else if (speed < speedWanted + 5.0) _airbrake = 0.0;
        fl.Airbrake = Now == Stage.Flare ? 0.0 : _airbrake;

        if (TraceTo is not null)
            Trace(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{_clock:F3},{Now},{x:F0},{y:F0},{h:F1},{speed:F2},{vz:F2},{gamma * 180 / Math.PI:F2},{gammaWanted * 180 / Math.PI:F2},{WingFlight.LastAlphaDeg:F2},{fl.Rates.X * 180 / Math.PI:F2},{fl.GNow:F3},{more:F3},{perStick:F3},{fl.GPerStick:F3},{fl.Trim:F3},{_trim:F3},{stickWanted:F3},{_stick:F3}," +
                $"{phi * 180 / Math.PI:F1},{bankWanted * 180 / Math.PI:F1},{fl.Rates.Y * 180 / Math.PI:F2},{rollStick:F3},{fl.RollFull:F3},{(_engine ? _throttle : -1f):F2},{JetParts.Jets(v).Sum(j => j.Unit.Applied) / 1000:F1},{WingFlight.LastLift / 1000:F1},{WingFlight.LastDrag / 1000:F1},{v.TotalMass / 1000:F2},{fl.Q / 1000:F2},{fl.Mach:F3},{alphaNow * 180 / Math.PI:F2},{beta * 180 / Math.PI:F2},{fl.Rates.Z * 180 / Math.PI:F2},{yawStick:F3},{chi * 180 / Math.PI:F1},{chiWanted * 180 / Math.PI:F1},{WingFlight.LastSurfaces}"));
        Status = $"{(Now == Stage.ToFix ? (_goAround ? "Go-around" : "To final") : Now == Stage.Final ? "Final" : "Flare")}: {-x / 1000.0:F1} km out, {y:+0;-0} m off centerline, {(Now == Stage.Flare ? over : h):F0} m up, {speed:F0} m/s (approach {approach:F0}, stall {stall:F0}), " +
                 $"sink {-vz:F1} m/s (wanted {-sinkWanted:F1}), bank {phi * 180 / Math.PI:+0;-0} (wanted {bankWanted * 180 / Math.PI:+0;-0}), track {chi * 180 / Math.PI:+0;-0} (wanted {chiWanted * 180 / Math.PI:+0;-0}), " +
                 $"stick {_stick:+0.00;-0.00}, {(_engine ? $"throttle {100 * _throttle:F0} %" : "engines off")}, {fl.GNow:F1} g, {_groundUnder:F0} m over the ground, path {Math.Atan(tanSlope) * 180 / Math.PI:F1} deg" +
                 $"{(ground_ ? ", CLIMBING FOR GROUND AHEAD" : "")}{(fl.Airbrake > 0 ? ", airbrake" : "")}{(gearDown ? ", gear down" : "")}";
    }

    /// <summary>The game's drogue parachutes aboard, let out or cut away.</summary>
    private static void Chutes(Vehicle v, bool letOut)
    {
        try
        {
            Span<Parachute> all = v.Parts.Modules.Get<Parachute>();
            int n = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (!all[i].IsDrogue) continue;
                if (letOut) { all[i].Arm(); all[i].Deploy(); } else all[i].CutAway();
                n++;
            }
            if (n > 0) Log.Info($"autoland: {n} drogue parachute(s) {(letOut ? "let out" : "cut away")}");
        }
        catch (Exception e) { Log.Error($"autoland: parachutes: {e.Message}"); }
    }
}
