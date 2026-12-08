using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.CompilerServices;
using Brutal.Numerics;
using HarmonyLib;
using KSA;
using ProcAeroParts.Geometry;
using ProcAeroParts.Physics;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The wings in flight (SPEC 6): the mod's own lift, drag and pitching moment for every procedural
/// wing aboard, and control surfaces that move and steer.
///
/// Two stages, as for the gear (GearHooks). Before each vehicle's worker copy is made (main thread)
/// every wing is read: where it is in the craft, which way its chord, span and upper side point, its
/// section's numbers, and where its control surface stands, which follows the pilot's pitch, roll and
/// yaw. On the worker threads, in the postfix of PhysicsStates.ComputeDerivatives, each wing's force
/// is worked out from the air it meets there (the craft's velocity through the air plus its own
/// turning) and added.
///
/// KSA's own aerodynamics leaves these wings out (WingAero in WingAeroHook.cs), so nothing is counted
/// twice: KSA flies the fuselage, the mod flies the wings.
///
/// Which way a surface goes for a command is worked out from where it sits, not from a setting: the
/// game's pitch, roll and yaw are torques about the craft's Y, X and Z (ThrusterController: pitch up
/// is +Y, roll right +X, yaw right +Z), and a surface turns the way that makes its own lift, acting
/// at its own place, push the craft that way. A surface that can hardly turn the craft about an axis
/// (under a third of its leverage) ignores that axis. So an aileron answers roll, a tailplane's
/// elevator pitch, a fin's rudder yaw, and a mirrored pair needs nothing told to it.
/// </summary>
internal static class WingFlight
{
    /// <summary>One wing, as the worker threads need it: craft axes, metres.</summary>
    public sealed class Wing
    {
        public required WingSection Section;
        public double3 Point, SurfacePoint, Normal, Chord;
        /// <summary>The quarter-chord point at the root and at the tip, craft frame: how Loads finds the panels that make one wing.</summary>
        public double3 Root, Tip;
        public float Deflection;                       // rad, positive trailing edge down: the built-in surface's. 0 for an all-moving wing, whose Normal and Chord are turned instead.
        /// <summary>Whether the wing steers (a built-in surface, or all-moving), and how far it stands turned, rad, for the log and the menu.</summary>
        public bool Steers;
        public float Angle;
        /// <summary>The craft's own sum, the same object on every wing of a craft: the workers leave the wings' load there.</summary>
        public Sum? Total;
        /// <summary>
        /// The wing cut along its span (Slices across): each slice meets the air at its own place, with its own twist, and
        /// stalls on its own. Apply flies these; Point, Normal and Chord above stay the whole panel's, for the assist's sums.
        /// </summary>
        public Slice[]? Slices;
    }

    /// <summary>One spanwise slice of a wing, in the craft's frame like the Wing it belongs to.</summary>
    public sealed class Slice
    {
        public required WingSection Section;
        public double3 Point, SurfacePoint, Normal, Chord;
        /// <summary>Last step's angle of attack (deg) and lift coefficient, for the bridge's `wings` readout.</summary>
        public float AlphaDeg, Lift;
    }

    /// <summary>The controlled craft's wings as Prepare last built them, with the part each is (for the bridge's `wings` readout).</summary>
    public static (int Ordinal, Part Part, Wing Wing)[] ControlledWings = Array.Empty<(int, Part, Wing)>();

    /// <summary>
    /// How many slices a wing is flown as. One point for a whole panel made each half-wing stall all at once: Rhen's
    /// SimplePassenger_005 snapped over at 120 degrees a second the moment one side passed its stall (2026-12-01: "a very
    /// strong roll force spontaneously when i pull up"). With slices the stall spreads from wherever the wing meets the
    /// air steepest, twist counts, and a rolling wing damps the roll along its whole span, as a real one does.
    ///
    /// <para>24 since 2026-12-04, with the lift's fall toward the tip (Loads, WingLoad.Schrenk; Rhen: "make the schrenk's
    /// rule with 24 strips"). It was 6. Timed for a craft of seven wings: every strip's force costs 1 microsecond in all
    /// at 6 and 5 at 24, each time the game asks. The fall toward the tip is steep over the last tenth of the span, which
    /// 6 strips gave one strip to.</para>
    /// </summary>
    private const int Slices = 24;

    /// <summary>What a craft's wings push with together, for the G limiter and the flight menu.</summary>
    public sealed class Sum
    {
        /// <summary>The craft's own upward direction, craft axes (Axes: the way its gear legs point, or the game's -Z).</summary>
        public double3 Up;
        /// <summary>The wings' force along Up at the last derivative the workers took, N.</summary>
        public double Normal;
        /// <summary>The craft's own sideways direction (the axis it pitches about), and the wings' force along it, N: the side load.</summary>
        public double3 Side;
        public double Lateral;
        /// <summary>The axis the craft rolls about (its nose), and the wings' moment about it at the last derivative, N m, roll right +: all of it, and the control surfaces' part (FlightRecorder).</summary>
        public double3 Roll;
        public double RollMoment, SurfaceRollMoment;
        /// <summary>
        /// The share of the wings' own damping kept this step (WarpEase): 1 at ordinary steps, less when a step is too long
        /// for the game's integrator to follow the craft's damping without overshooting (a time warp of 30x).
        /// </summary>
        public double TurnEase = 1.0;
    }

    /// <summary>One control surface as the flight menu shows it.</summary>
    /// <param name="Ordinal">The wing's place among the craft's wing parts, from 0: its key in FlightStore.</param>
    /// <param name="Group">Wings alike and in mirrored places share a group: a pair is set as one.</param>
    public sealed record Row(int Ordinal, string Group, double SpanM, double TravelDeg, bool Pitch, bool Roll, bool Yaw, double NowDeg);

    /// <summary>A craft's flight figures, written on the main thread once a physics step (Prepare).</summary>
    public sealed class Flight
    {
        public readonly Sum Total = new();
        public readonly List<Row> Rows = new();
        /// <summary>The craft's key in FlightStore: its wings, counted and marked by part and shape (Prepare).</summary>
        public string StoreKey = "";
        public int WingCount;
        /// <summary>Through the air, m/s, its Mach number, and the air's pressure on the craft, half density times speed squared, Pa.</summary>
        public double Speed, Mach, Q;
        /// <summary>The limiter's two loads: up and down through the craft (the pitch stick's), and side to side (the yaw stick's).</summary>
        public readonly Load Pitch = new() { Base = 1.0 }, Yaw = new();
        /// <summary>The load the wings carry now, and the most they could at this speed (every wing at its stall), in g.</summary>
        public double GNow { get => Pitch.Now; set => Pitch.Now = value; }
        public double GAvailable { get => Pitch.Available; set => Pitch.Available = value; }
        /// <summary>The share of their travel the limiter leaves the surfaces for pitch, 0 to 1 (1 with the limiter off).</summary>
        public double Authority => Pitch.Authority;
        /// <summary>The pitch command as the limiter left it, -1 to 1.</summary>
        public double PitchCommand { get => Pitch.Command; set => Pitch.Command = value; }
        /// <summary>What a full stick would pull here, in g, worked out from the craft's wings and surfaces at this speed.</summary>
        public double GFull => Pitch.Full;
        /// <summary>The load a full stick adds here, in g, worked out from the craft's wings and surfaces (Prepare).</summary>
        public double GPerStick { get => Pitch.PerStick; set => Pitch.PerStick = value; }
        /// <summary>For the test log: the load carried with the stick centred, and how much livelier than its wings say the craft has shown itself.</summary>
        public double GBase => Pitch.Base;
        public double Trim => Pitch.Trim;
        /// <summary>How fast a full roll stick would roll the craft here, rad/s, worked out from its surfaces and its wings' resistance to rolling (Prepare), and the share of the stick the roll limiter lets through.</summary>
        /// <summary>The angle of attack, deg, at which the craft's biggest lifting wing stalls at its root (HeadingHold's take-off rotates to under it).</summary>
        public double StallAlphaDeg = 12.0;
        /// <summary>
        /// The angle-of-attack limiter (AlphaGuard has the reasoning; Rhen, 2026-12-05, of the roll at the stall).
        /// Its Up and Down are how near its stall the main wing's worst strip stood at the last step, as a share of
        /// that strip's stall angle (1 is the stall), toward the craft's top and toward its underside. ShareKnown: the
        /// wings have flown a step, so those are real. StallRad: the least stall angle among those strips, from zero lift.
        /// </summary>
        public readonly AlphaGuard Alpha = new() { Seen = 1 };     // the wing is read before the step its stick acts in (AlphaGuard.Seen)
        /// <summary>The sideslip limiter: the same working on the yaw stick, the share being the sideslip over SlipLimitDeg (Prepare).</summary>
        public readonly AlphaGuard Slip = new() { Hold = SlipHold, Seen = 1 };
        /// <summary>How much of the engine gimbals' swing the sideslip limiter leaves: 1, and down to 0 while it is cutting the rudder (GimbalCalmHook.SetHold).</summary>
        public double GimbalFree = 1.0;
        /// <summary>The sideslip limiter is at work at this step (Prepare), and how much of the roll command it leaves (1, down to 0: see there).</summary>
        public bool SlipGuarding;
        public double RollForSlip = 1.0;
        public bool ShareKnown;
        public double StallRad = 0.2;
        /// <summary>The wings as Prepare built them at the last step, with the angle of attack each slice then met the air at (Apply).</summary>
        public Wing[]? Flown;
        public double RollFull, RollAuthority = 1.0;
        /// <summary>How much faster than its wings say the craft has shown itself to roll (the roll limiter's own correction), and its spin about its pitch, roll and yaw axes at the last step, rad/s.</summary>
        public double RollTrim = 1.0;
        public double3 Rates;
        /// <summary>How hard the stability assist works each axis's surfaces (pitch, roll, yaw), 0 to 1, and the engine gimbals: turned down where a wobble is found (Calm).</summary>
        public double3 AssistGain = new(1.0, 1.0, 1.0);
        public double GimbalGain = 1.0;
        /// <summary>
        /// What the surfaces can do about each axis (pitch, roll, yaw) in this air: the turning they give the craft at
        /// full travel, rad/s2, and how fast they cross that travel, in travels a second.
        /// </summary>
        public double3 Control, Slew;
        /// <summary>For the tests: the share of the wings' damping kept at the last step (Sum.TurnEase), 1 outside a long warp.</summary>
        public double WarpEase = 1.0;
        /// <summary>
        /// The flaps and the airbrake, each 0 (in) to 1 (all the way out): set by the flight window, the autolander
        /// (AutoLand) and, for the airbrake, the brake key. Which surfaces go out with them is each wing's own
        /// setting (SurfaceRoles.Flap, SurfaceRoles.Brake).
        /// </summary>
        public double Flap, Airbrake;
    }

    private static readonly ConditionalWeakTable<Vehicle, Flight> Flights = new();

    /// <summary>A craft's flight figures, if it has flown a step with wings aboard.</summary>
    public static Flight? FlightOf(Vehicle v) => Flights.TryGetValue(v, out Flight? f) ? f : null;

    /// <summary>
    /// What the editor's CRAFT tab says of a craft being built (WingPanelUi): its mass, its lifting wings' area, the
    /// speed it stalls at in level flight in air of a given density, how far its centre of mass stands ahead of its
    /// neutral point, and whether a surface answers each axis.
    ///
    /// <para>The stall speed is the flight panel's own figure worked out ahead of time: in flight the craft can carry
    /// GAvailable = q x liftArea / weight, and it stalls in level flight where that is 1 (Prepare, HeadingHold). So
    /// liftArea is summed the same way here, each wing's area times its greatest lift times how square it stands to
    /// the craft's top.</para>
    ///
    /// <para>The craft's top is the main wing's upper side (the biggest wing) and its nose the way the wings' leading
    /// edges point, both by area. The neutral point is the lift slope's centre: each wing's quarter chord weighted
    /// by its area, its lift slope and how square it stands to the top. That leaves out the body's own lift and the
    /// main wing's downwash on the tail, so it is a first look, not a stability analysis.</para>
    /// </summary>
    public sealed record Figures(double MassKg, double WingArea, double LiftArea, double MarginM, double MeanChord, bool Pitch, bool Roll, bool Yaw)
    {
        /// <summary>The level-flight stall speed in air of this density (kg/m3), m/s.</summary>
        public double Stall(double density) => WingLift.StallSpeed(MassKg, density, LiftArea);
    }

    public static Figures? Check(PartTree tree)
    {
        static double3 Vec(Vector3 v) => new(v.X, v.Y, v.Z);
        var wings = new List<(State St, int Roles, double3 Point, double3 Normal, double3 Forward)>();
        ReadOnlySpan<Part> parts = tree.Parts;
        for (int i = 0; i < parts.Length; i++)
        {
            Part p = parts[i];
            if (!WingParts.Is(p)) continue;
            State st = Read(p);
            if (st.Section is null) continue;
            doubleQuat q = p.Asmb2VehicleAsmb;
            wings.Add((st, st.Roles, Vec(st.QuarterChord).Transform(q) + p.PositionVehicleAsmb, Vec(st.Up).Transform(q), Vec(st.Forward).Transform(q)));
        }
        if (wings.Count == 0) return null;
        var main = wings.MaxBy(w => w.St.Section!.Area);
        double3 top = double3.Zero, nose = double3.Zero;
        foreach (var w in wings) top += w.St.Section!.Area * (double3.Dot(w.Normal, main.Normal) >= 0.0 ? w.Normal : -w.Normal);
        top = top.Length() > 1e-9 ? top.Normalized() : main.Normal;
        foreach (var w in wings) nose += w.St.Section!.Area * Math.Abs(double3.Dot(w.Normal, top)) * w.Forward;
        nose -= double3.Dot(nose, top) * top;
        nose = nose.Length() > 1e-9 ? nose.Normalized() : main.Forward;

        double area = 0.0, liftArea = 0.0, slopeSum = 0.0;
        double3 np = double3.Zero;
        foreach (var w in wings)
        {
            WingSection sec = w.St.Section!;
            double square = Math.Abs(double3.Dot(w.Normal, top));
            liftArea += sec.Area * sec.MaxLift * square;
            if (square > 0.5) area += sec.Area;
            double k = sec.Area * WingLift.Slope(sec, 0f) * square;
            slopeSum += k;
            np += k * w.Point;
        }
        np = slopeSum > 0.0 ? np / slopeSum : main.Point;

        OffsetMassProperties inert = tree.ComputeInertMassPropertiesAsmb(), fuel = tree.ComputePropellantMassPropertiesAsmb();
        double m = inert.Props.Mass + fuel.Props.Mass;
        double3 com = m > 0.0
            ? (inert.Props.Mass * new double3(inert.Offset.X, inert.Offset.Y, inert.Offset.Z) + fuel.Props.Mass * new double3(fuel.Offset.X, fuel.Offset.Y, fuel.Offset.Z)) / m
            : double3.Zero;

        // Which axes a surface answers: as the editor's roles say, or, where they say Automatic, by where the surface
        // stands (SurfaceRoles.AutoShare's rule in words: a level surface well ahead or behind pitches, one well out to
        // the side rolls, one standing up yaws).
        bool pitch = false, roll = false, yaw = false;
        double3 side = double3.Cross(nose, top);
        foreach (var w in wings)
        {
            if (!w.St.Shape!.HasSurface && !w.St.Moving) continue;
            double3 arm = w.Point - com;
            double square = Math.Abs(double3.Dot(w.Normal, top));
            bool Answers(int axis, bool auto)
            {
                int r = SurfaceRoles.Of(w.Roles, axis);
                return r is SurfaceRoles.Yes or SurfaceRoles.Reversed || (r == SurfaceRoles.Auto && auto);
            }
            pitch |= Answers(SurfaceRoles.Pitch, square > 0.5 && Math.Abs(double3.Dot(arm, nose)) > 0.25 * main.St.Section!.MeanChord);
            roll |= Answers(SurfaceRoles.Roll, square > 0.5 && Math.Abs(double3.Dot(arm, side)) > 0.5);
            yaw |= Answers(SurfaceRoles.Yaw, square < 0.5);
        }
        return new Figures(m, area, liftArea, double3.Dot(com - np, nose), main.St.Section!.MeanChord, pitch, roll, yaw);
    }

    /// <summary>
    /// The G limiter (Rhen, 2026-11-25: "an option that allows me to adjust max G load for wings, so it
    /// makes it harder to destroy my aircraft and limits pitch authority with the control surfaces when
    /// activated (it should have some context on air pressure and air speed i imagine)").
    ///
    /// The game breaks a craft whose acceleration passes its limit (VehicleStructuralLimits: 50 g for a
    /// craft inside a 5 m sphere, less in proportion for a wider one, never under 5), and wings at speed
    /// can pull far more than that: Rhen's 27 t craft with 130 m2 of wing could pull 30 g at 300 m/s.
    ///
    /// This is the third. The first scaled the stick by a fixed rule and pushed back in proportion to the
    /// load: it held, but sat at three quarters of the limit, and Rhen asked for better ("i think it
    /// needs to be smarter about potential max gs the craft can pull, and once it gets close to those gs
    /// it should start to smoothly prevent it from continuing"). The second learned the craft's answer
    /// from the load over the command and took the stick's travel back fast once the load was on its
    /// way over. Both halves of that were wrong, and the test flight showed it the same hour: the
    /// learning counted the 1 g of level flight as the stick's doing and so thought the craft a fifth
    /// as lively as it is, and the taking back went as far as full travel the other way, quicker than
    /// the surfaces could follow, which swung the craft from 4 g up to 6 g down and back, growing.
    ///
    /// So now nothing is learned that can be worked out, and the limiter never pushes the other way.
    ///
    ///   - What a stick does to THIS craft is worked out from its wings (Prepare, Flight.GPerStick). Every
    ///     wing's lift for a degree more nose-up, and where that lift acts, gives how hard the craft
    ///     resists being pitched. Every pitch surface's lift for its travel, and its leverage, gives how
    ///     hard a full stick pitches it. The two balance at one angle, and the lift there, over the
    ///     craft's weight, is the load a full stick adds. It goes with the air's pressure on the craft,
    ///     so with speed and height, and with how far each surface is allowed to turn. A craft whose
    ///     wings would not bring it back (lift ahead of its centre of mass) is taken to reach its stall.
    ///   - The stick is then let go only as far as the limit is worth: the limit, less the load the
    ///     craft carries with the stick centred (GBase: 1 g flying level), less the load that is still
    ///     on its way (its rate over the next three tenths of a second, LimitLead), over that figure.
    ///     Below that the stick is the pilot's and nothing is touched; at it, the stick stops. So a
    ///     quick pull is eased off while the load is still climbing and given back as it steadies, and
    ///     the load comes up to the limit in a curve. The load on its way was left out at first, and a
    ///     half-second pull at 250 m/s went to 5.2 g on a limit of 4: the nose was still coming up
    ///     when the stick was let go. The stick is never moved the other way.
    ///   - The working-out leaves the body out (the game flies that, and its lift ahead of the centre of
    ///     mass makes a craft livelier than its wings say). One number mends that as it flies (Trim):
    ///     whenever the load, smoothed over a quarter of a second, is past the limit, the craft is taken
    ///     to be that much livelier, and stays so; when the stick has been on its stop for a second and
    ///     a half, the load is steady and still short of nine tenths of the limit, a little less
    ///     lively, slowly. (That waiting was left out at first too: every quick pull, in its first
    ///     moments, looked like a craft too sluggish, and the limit crept open.)
    ///
    /// Roll and yaw are not touched. Off, it only measures.
    /// </summary>
    private const double LimitLead = 0.3;

    /// <summary>
    /// One direction of load for the limiter: up and down through the craft (the pitch stick's), or side to
    /// side (the yaw stick's; Rhen, 2026-11-25: "can you have the max Gs apply to yaw as well?"). What
    /// Prepare works out for it each step, what the limiter keeps between steps, and what it hands back.
    /// </summary>
    public sealed class Load
    {
        /// <summary>Each step: the load the wings carry this way now, the most they could, and what a full stick adds, all in g; and the stick as the limiter last let it through.</summary>
        public double Now, Available, PerStick, Command;
        /// <summary>Kept: the load smoothed, the stick as it stood a moment ago, the load carried with the stick centred, how much livelier than its wings say the craft has shown itself, the load's rate and its last value, and how long the stick has been on its stop.</summary>
        public double Smooth, StickLag, Base, Trim = 1.0, Rate, Prev, OnStop;
        /// <summary>Handed back: what a full stick would pull here, g, and the share of the stick's travel let through.</summary>
        public double Full, Authority = 1.0;
    }

    /// <summary>
    /// The limiter's working for one direction of load (the summary above has the reasoning). `upright` is
    /// the pitch case: the craft carries a load with the stick centred (1 g flying level), so the room left
    /// to the limit is not the same upward and downward. The yaw case is even-handed: a craft flying
    /// straight carries no side load, and the same room is left either way, by the size of the load alone.
    /// </summary>
    private static double Limit(Load a, bool on, double most, double stick, double dt, bool upright)
    {
        double step = Math.Clamp(dt, 1e-3, 0.1);
        a.Rate += ((a.Now - a.Prev) / step - a.Rate) * Math.Min(1.0, step / 0.12);
        a.Prev = a.Now;
        a.Smooth += (a.Now - a.Smooth) * Math.Min(1.0, step / 0.25);
        // The load that is not the stick's doing: what is carried, less what the stick as it stood a moment ago is worth.
        a.StickLag += (a.Command - a.StickLag) * Math.Min(1.0, step / 0.4);
        double per = Math.Max(a.PerStick * a.Trim, 1e-3);
        a.Base += (Math.Clamp(a.Now - per * a.StickLag, -2.0, 3.0) - a.Base) * Math.Min(1.0, step / 2.0);
        a.Full = Math.Min(a.Available, upright ? Math.Abs(a.Base + per) : Math.Abs(a.Base) + per);
        a.Authority = 1.0;
        if (!on || a.PerStick <= 1e-3) return stick;
        double max = Math.Max(1.0, most);
        double coming = a.Rate * LimitLead, size = Math.Abs(a.Smooth);
        double up, down;
        if (upright)
        {
            up = Math.Clamp((max - a.Base - Math.Max(coming, 0.0)) / (1.05 * per), 0.0, 1.0);
            down = Math.Clamp((-max - a.Base - Math.Min(coming, 0.0)) / (1.05 * per), -1.0, 0.0);
        }
        else
        {
            // the load's size and how fast that is growing, whichever side it is on
            double growing = Math.Max(coming * Math.Sign(a.Now), 0.0);
            // Twice the worked-out figure. That figure is the side load once the nose has settled at its new angle;
            // a nose kicked sideways swings well past that first, and a craft's swing in yaw is hardly damped (one
            // that is not damped at all goes exactly twice as far). Measured on Rhen's craft, 2026-11-25: a
            // full rudder worked out at 0.9 g gave 1.7 g at the top of the swing, and with the plain figure a
            // limit of 1 g let all of it through.
            up = Math.Clamp((max - Math.Abs(a.Base) - growing) / (2.0 * per), 0.0, 1.0);
            down = -up;
        }
        bool onStop = upright
            ? stick >= up - 1e-3 && stick > 0.0 && a.Smooth > 0.0 || stick <= down + 1e-3 && stick < 0.0 && a.Smooth < 0.0
            : Math.Abs(stick) >= up - 1e-3 && stick != 0.0;
        a.OnStop = onStop && Math.Abs(coming) < 0.1 * max ? a.OnStop + step : 0.0;
        if (size > max) a.Trim = Math.Min(4.0, a.Trim + 2.0 * (size / max - 1.0) * step);
        else if (a.OnStop > 1.5 && size < 0.9 * max) a.Trim = Math.Max(0.5, a.Trim - 0.1 * step);
        a.Authority = Math.Max(up, -down);
        return Math.Clamp(stick, down, up);
    }

    private sealed class State
    {
        public WingPanelShape? Shape;
        /// <summary>What Rhen lets this wing's surface answer (SurfaceRoles): 0 is the automatic rule for every axis.</summary>
        public int Roles;
        public double3 Scale;
        public WingSection? Section;
        public Vector3 QuarterChord, SurfaceAt, HingeOrigin, HingeAxis, Up, Forward;
        /// <summary>The slices in the part's frame (Slice's vectors as Vector3), worked out with the shape.</summary>
        public (WingSection Section, Vector3 Point, Vector3 SurfaceAt, Vector3 Up, Vector3 Forward)[]? Cut;
        /// <summary>The quarter-chord point at the root and at the tip, part frame.</summary>
        public Vector3 RootAt, TipAt;
        /// <summary>
        /// The slices' sections as they are flown: Cut's, each with its share of the load along the span and the aspect
        /// ratio of the whole wing the panel is part of (Loads). Worked out for the craft's set of wings marked LoadKey.
        /// </summary>
        public WingSection[]? Flown;
        public ulong LoadKey;
        public float Deflection, Posed = float.NaN;
        public bool MassChanged;
        /// <summary>An all-moving wing (WingParts.IsMoving): the whole panel turns about HingeAxis through HingeOrigin. And how far whatever steers on this wing travels each way, rad.</summary>
        public bool Moving;
        public float Travel;
    }

    public static readonly ConcurrentDictionary<int, Wing[]> Wings = new();
    private static readonly ConditionalWeakTable<Part, State> States = new();
    private static readonly AccessTools.FieldRef<Vehicle, ManualControlInputs> Inputs =
        AccessTools.FieldRefAccess<Vehicle, ManualControlInputs>("_manualControlInputs");

    /// <summary>For the in-game test: pitch, roll and yaw (each -1 to 1) in place of the pilot's keys.</summary>
    public static double3? TestCommand;
    /// <summary>For the in-game test: the stability assist's gain on each axis's surfaces, and on the engine gimbals, in place of the craft's own. Null in play.</summary>
    public static double3? TestAssistGain;
    public static float? TestGimbalGain;
    /// <summary>For the in-game test: the smooth assist (true) or the first one (false), whatever the craft is set to. Null in play.</summary>
    public static bool? TestSmooth;
    /// <summary>For the test log: the controlled craft's spin about its own pitch, roll and yaw axes at the last step, rad/s.</summary>
    public static double3 LastRates;

    /// <summary>
    /// For the in-game test: how the craft stands to the ground. Lean is how far the ground's up leans toward the
    /// side a roll-right stick turns the craft's top to (its sine): a stick of that sign levels the wings. Upright is
    /// whether the craft's top is toward the sky at all.
    /// </summary>
    public static (double Lean, bool Upright) Bank(Vehicle v)
    {
        if (v.Orbit.Parent is not Celestial body) return (0.0, true);
        doubleQuat toCci = doubleQuat.Concatenate(v.Body2Cce, body.GetCci2Cce().Inverse());
        double3 up = v.Orbit.StateVectors.PositionCci.Normalized().Transform(toCci.Inverse());
        var (pitchAxis, _, yawAxis) = Axes(v);
        return (double3.Dot(up, pitchAxis), double3.Dot(up, -yawAxis) > 0.0);
    }

    /// <summary>
    /// How the air meets the craft, rad: the angle of attack (+ with the nose above the way it flies) and the
    /// sideslip (+ with the air coming from the right, the nose left of the way it flies). For the autolander's rudder.
    /// </summary>
    public static (double Alpha, double Beta) Incidence(Vehicle v)
    {
        if (v.Orbit.Parent is not Celestial body) return (0.0, 0.0);
        doubleQuat toCci = doubleQuat.Concatenate(v.Body2Cce, body.GetCci2Cce().Inverse());
        double3 air = v.GetSurfaceVelocityCci().Transform(toCci.Inverse());
        double speed = air.Length();
        if (speed < 5.0) return (0.0, 0.0);
        var (pitchAxis, rollAxis, yawAxis) = Axes(v);
        return (Math.Atan2(double3.Dot(air, yawAxis), double3.Dot(air, rollAxis)), Math.Asin(Math.Clamp(double3.Dot(air, pitchAxis) / speed, -1.0, 1.0)));
    }

    /// <summary>The way the craft's nose points, planet-fixed (for the autolander's remembered strip).</summary>
    public static double3 NoseCcf(Vehicle v)
    {
        if (v.Orbit.Parent is not Celestial body) return double3.Zero;
        doubleQuat toCci = doubleQuat.Concatenate(v.Body2Cce, body.GetCci2Cce().Inverse());
        var (_, rollAxis, _) = Axes(v);
        return rollAxis.Transform(toCci).Transform(body.GetCci2Ccf());
    }

    /// <summary>For the in-game test: how far the craft's nose points above the horizon, rad.</summary>
    public static double NoseUp(Vehicle v)
    {
        if (v.Orbit.Parent is not Celestial body) return 0.0;
        doubleQuat toCci = doubleQuat.Concatenate(v.Body2Cce, body.GetCci2Cce().Inverse());
        var (_, rollAxis, _) = Axes(v);
        return Math.Asin(Math.Clamp(double3.Dot(rollAxis.Transform(toCci), v.Orbit.StateVectors.PositionCci.Normalized()), -1.0, 1.0));
    }

    /// <summary>For the in-game test: the G limiter on at this limit, g, in place of the craft's own settings (which it leaves alone). Null in play.</summary>
    public static float? TestLimit;
    /// <summary>For the test log and the panel: the wings' lift and drag at the last physics step, N, the first wing's angle of attack, degrees, and the surfaces' angles.</summary>
    public static double LastLift, LastDrag, LastAlphaDeg;
    public static string LastSurfaces = "";

    /// <summary>For the in-game test: the engines lit and the throttle set, as the pilot's keys would.</summary>
    /// <summary>The pilot's own engine switch and throttle, as the keys last left them.</summary>
    public static (bool On, float Throttle) EngineInputs(Vehicle v)
    {
        ref ManualControlInputs input = ref Inputs(v);
        return (input.EngineOn, input.EngineThrottle);
    }

    public static void Engines(Vehicle v, bool on, float throttle)
    {
        ref ManualControlInputs input = ref Inputs(v);
        input.EngineOn = on;
        input.EngineThrottle = throttle;
    }

    /// <summary>
    /// For the in-game test: the pilot's attitude keys held, as flags (ThrusterMapFlags.PitchUp, YawLeft...).
    /// The flight computer turns these into torque asked of the engines' gimbals (FlightComputer, where it
    /// reads ThrusterCommandFlags), so this is how a test steers a gimbal the way a player does.
    /// </summary>
    public static void Attitude(Vehicle v, ThrusterMapFlags flags) => Inputs(v).ThrusterCommandFlags = flags;

    private sealed class Hold
    {
        public double3 Error;
        /// <summary>What was last asked of each axis's surfaces, -1 to 1.</summary>
        public readonly double[] Last = new double[3];
        /// <summary>Per axis: whether the attitude is being held yet (it is taken only once the spin has died down), and how long since the stick was let go, s.</summary>
        public readonly bool[] Captured = new bool[3];
        public readonly double[] Since = new double[3], Quiet = new double[3];
        /// <summary>The wobble watch, per axis: the spin's slow mean, the biggest swing since it last changed sign and the one before, when it changed sign, which way it is now, and how many swings in a row have not died away.</summary>
        public readonly double[] Mean = new double[3], Peak = new double[3], PrevPeak = new double[3], CrossAt = new double[3], Ceiling = { 1.0, 1.0, 1.0 };
        public readonly int[] Sign = new int[3], Swings = new int[3];
        /// <summary>Per axis: the steady stick that holds the attitude, learned while it holds (TrimRate has why).</summary>
        public readonly double[] Trim = new double[3];
        public double Time;
    }
    private static readonly ConditionalWeakTable<Vehicle, Hold> Holds = new();

    /// <summary>The steady pitch stick the stability assist has learned for a craft (its trim), or 0 with none: where the
    /// heading hold starts from, so it takes over without a jolt and without the assist's passing correction.</summary>
    public static double PitchTrimOf(Vehicle v) => Holds.TryGetValue(v, out Hold? h) ? h.Trim[0] : 0.0;

    /// <summary>For the test log: whether the stability assist had the surfaces at the last step, and what it asked of them.</summary>
    /// <summary>For the in-game test: the angle-of-attack limiter forced on or off for the controlled craft, whatever its setting (the bridge's `alphalimit`).</summary>
    public static bool? TestAlphaLimit;
    /// <summary>
    /// The sideslip limiter's measure: the sideslip that counts as a share of 1, in degrees, and the share held to
    /// (so 8 degrees). Set by the bridge's `alphalimit` for tuning. See Prepare.
    /// </summary>
    public static double SlipLimitDeg = 10.0, SlipHold = 0.8;
    public static bool? TestSlipLimit;

    /// <summary>
    /// Whether the two limiters have any business with this craft now: its wings could carry a third of its weight
    /// here, and it is under Mach 2. A rocket lifting off with wings on it, or a spaceplane coming back in at 40
    /// degrees to the air, is not an aeroplane about to drop a wing: the first is steered by its engines and the
    /// second holds that angle on purpose, for the drag. (The Shuttle came down through about 15 degrees at Mach 2.5.)
    /// </summary>
    internal static bool WingBorne(Flight fl) => fl.GAvailable > 0.3 && fl.Mach < 2.0;

    /// <summary>
    /// How near its stall the craft's main wing is, for a display: the worst strip's angle of attack over its stall
    /// angle (1 is the stall), whichever way the wing is loaded. Not a number when there is nothing to say: no wings
    /// aboard, a wheel on the ground, under 10 m/s through the air, Mach 2 or more, or air so thin that every wing at
    /// its stall could not carry a twentieth of the craft's weight (a rocket's fins high up).
    ///
    /// Asked for by Rhen, 2026-12-05, for SpatialHud's top strip: "ideally the speedometer would show an adaptive
    /// readout for anything with horizontal wings whether or not it's about to stall (yellow for close, red for
    /// stall)". SpatialHud finds this method by name (its HudGlance.cs), so neither mod needs the other: keep the
    /// name, the one Vehicle argument and the double it gives back.
    ///
    /// The gate is wider than the limiters' own (WingBorne) on purpose. A craft hanging at 20 m/s with its wings
    /// able to carry a tenth of its weight is past anything the limiter can do, and is exactly what the pilot
    /// should be told has stalled.
    /// </summary>
    public static double StallShare(Vehicle v)
    {
        if (FlightOf(v) is not { } fl || !fl.ShareKnown || !(fl.Speed > 10.0) || !(fl.Mach < 2.0) || !(fl.GAvailable > 0.05)) return double.NaN;
        if (GearParts.Gear(v).Any(g => g.Unit.Touching)) return double.NaN;
        return Math.Max(fl.Alpha.Up, -fl.Alpha.Down);
    }
    public static bool AssistOn;
    public static double3 AssistCommand;
    /// <summary>For the flight recorder: which law had the surfaces at the last step (0 none, 1 the rate assist, 2 the heading hold), the assist's held error (rad) and learned trim per axis, and which axes it has taken the attitude of (bits 0 to 2).</summary>
    public static int AssistMode, HoldCaptured;
    public static double3 HoldError, HoldTrim;

    /// <summary>The first assist's law: full surface for this much spin, rad/s, and for this much drift off the held attitude, rad, at AssistSpeed.</summary>
    private const double AssistRate = 0.5, AssistAngle = 0.25, AssistSpeed = 70.0;

    /// <summary>
    /// How fast each axis learns its trim: the share of the attitude term added to the trim each second. Without it
    /// the attitude was held by a push in proportion to the drift alone, eased by the square of the speed: a craft
    /// that wants steady up-elevator as it gathers speed after take-off (the Concordia and Rhen's
    /// SimplePassenger, 2026-12-01) sank its nose a degree a second under the assist, the push growing too slowly,
    /// and flew into the ground six seconds after the wheels left it. With the trim the drift's push is taken over by
    /// a steady stick in about 2.5 s, and the drift itself comes back to nothing. The trim is kept while the pilot
    /// flies the axis (it is the stick that holds the craft, not an error), learned only in the air, and at most
    /// TrimMost of the stick.
    /// </summary>
    private const double TrimRate = 0.4, TrimMost = 0.6;

    /// <summary>The most the wings' damping rate times the physics step may be (Sum.TurnEase): under the game integrator's limit of about 2.8.</summary>
    private const double WarpDampStep = 1.5;

    /// <summary>The pitch hold's least firmness: its return to the held attitude, rad/s, and its damping (PitchFloor).</summary>
    private const double PitchHoldW = 1.5, PitchHoldZeta = 0.8;

    /// <summary>
    /// The smooth assist's numbers: the spin under which the attitude is taken to be held, rad/s (2 degrees a
    /// second), and the longest it waits for that, s.
    /// </summary>
    private const double CaptureRate = 0.035, CaptureWait = 2.5, CaptureQuiet = 0.4;

    /// <summary>The least spin-stopping the smooth assist gives any axis, where the surfaces can give it: the spin dies to a third in this many seconds' inverse (3: a third of a second).</summary>
    private const double LeastDamping = 3.0;

    private static double Get(double3 v, int k) => k == 0 ? v.X : k == 1 ? v.Y : v.Z;
    private static double3 With(double3 v, int k, double x) => k == 0 ? new double3(x, v.Y, v.Z) : k == 1 ? new double3(v.X, x, v.Z) : new double3(v.X, v.Y, x);

    /// <summary>
    /// The stability assist for the surfaces (Rhen, 2026-11-23: "there is no stability assist with the
    /// wings"). The game's own stabilisation (its key, the flight computer out of Manual) only works
    /// thrusters and engine gimbals, so while it is on the surfaces get their own, the way KSP's does:
    /// on every axis the pilot is not commanding, the surfaces oppose the craft's spin and hold its
    /// attitude. An axis the pilot commands is the pilot's alone. Full surface for half a radian a
    /// second of spin or a quarter of a radian off the held attitude, eased by the square of the speed
    /// above 70 m/s, because the surfaces bite with the square of the speed.
    ///
    /// Two laws, the same in strength. The first (Plain) takes the attitude to hold at the instant the
    /// stick is let go. The second (Smooth) is Rhen's request of 2026-11-25: "for the stabilizer do
    /// you think it's possible to adaptively reduce resonant issues from the slower reaction from the
    /// engine gimbal and control surfaces? basically reduce the wobble. don't fix it by making the
    /// control surfaces or gimbal instant though", and "i dont want the fix to be specific to this
    /// aircraft, but something that can apply to all aircraft".
    ///
    /// What the wobble was, measured on Rhen's craft with the stick pushed for half a second on
    /// each axis and let go (the "pulse" test, 2026-11-25, at 250 to 280 m/s). Under the first law the
    /// craft turned on 17 to 20 degrees in roll and came back 14 to 17 of them; in yaw it turned on 20
    /// and came back 11, its spin changing sign four times. The first law had taken its attitude with
    /// the craft still turning at full rate, the surfaces and the craft took time to stop it, and the
    /// law then hauled the craft back to where the stick had been let go. Left alone in steady flight
    /// the same craft did not swing at all.
    ///
    /// So the smooth law changes what causes that, and nothing in it is a number for one craft:
    ///
    ///   - Where to hold. The attitude about an axis is taken only once the spin about it has died down
    ///     and stayed down (under CaptureRate for CaptureQuiet), or after CaptureWait at the latest. Until
    ///     then the surfaces only stop the spin. The craft ends where it stops, which is where a pilot
    ///     who has let go expects it.
    ///   - How hard the spin is stopped. The plain rule gives the same share of surface for the same spin
    ///     on every axis of every craft, and what that does depends on the craft: on Rhen's it
    ///     stopped a roll forty times as hard as a yaw, and after a kick of rudder the nose swung
    ///     side to side six times at up to 35 degrees a second. So each axis is given at least
    ///     LeastDamping of spin-stopping where the craft's own surfaces can give it, worked out each
    ///     step from their lift, their leverage and the craft's moment of inertia (Flight.Control), and
    ///     never more surface for a given spin than the plain rule's strongest.
    ///   - A watch for a wobble that is there all the same (Watch): three swings in a row about an axis
    ///     that are not dying away, and that axis's gain is cut by a fifth, and again for each further
    ///     swing, down to a tenth. That is the adapting: a craft whose surfaces are too strong for the
    ///     one rule above, or too slow for it, has its own gain found for it in flight. It comes back
    ///     slowly once the craft is quiet, and not past where the wobble was found for a couple of
    ///     minutes.
    ///   - The engine gimbals. The game stabilises with those by a law of its own, made for rockets.
    ///     A wobble found in pitch or yaw cuts the gimbals' swing with the surfaces' gain
    ///     (GimbalCalmHook). How fast a gimbal or a surface moves is never touched.
    ///
    /// A first try at the smooth law set BOTH its gains from Flight.Control alone, for the same pace of
    /// return on every craft. In roll that gave gains a tenth of the first law's: after a yaw pulse the
    /// craft rolled at 10 degrees a second for as long as it was watched, and pulled 7 g on the way. So
    /// Flight.Control only ever raises the spin-stopping, never lowers anything.
    /// </summary>
    private static double3 Assist(Vehicle v, Flight fl, bool smooth, double3 pilot, double3 pitchAxis, double3 rollAxis, double3 yawAxis, double dt)
    {
        bool mine = ReferenceEquals(v, Program.ControlledVehicle);
        // The craft's turning about its three axes, kept whether or not anything is stabilised: the autolander damps
        // with it, and flies with the game's stabilisation off. (It was only kept with the stabilisation on. The
        // autolander's first landings were flown on a figure that never changed, and the spaceplane, 2026-11-26,
        // swung between 3 g down and 5 g up all the way round its circuit.)
        double3 spin = v.BodyRates;
        double3 rate = new(double3.Dot(spin, pitchAxis), double3.Dot(spin, rollAxis), double3.Dot(spin, yawAxis));
        fl.Rates = rate;
        if (v.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual)
        {
            GimbalCalmHook.Set(v.FlightComputer, 1f);
            Holds.Remove(v);
            if (mine) { AssistOn = false; AssistCommand = default; LastRates = rate; AssistMode = 0; HoldCaptured = 0; HoldError = HoldTrim = default; }
            return pilot;
        }
        // The assist's HEADING mode (HeadingHold, the flight panel's HOLD switch): the craft is flown to a heading and
        // a climb, wings level, and the pilot's keys turn those. The gimbals stay at their trim meanwhile: the game
        // would steer them from the same keys, as a rocket's.
        if (HeadingHold.Fly(v, fl, dt) is { } held)
        {
            GimbalCalmHook.Set(v.FlightComputer, 0f);
            Holds.Remove(v);
            if (mine) { AssistOn = true; AssistCommand = held; LastRates = rate; AssistMode = 2; HoldCaptured = 0; HoldError = HoldTrim = default; }
            return held;
        }
        Hold hold = Holds.GetValue(v, _ => new Hold());
        // RATE for a craft flying on its wings: the heading hold's loops with the keys in place of its targets (RateLaw
        // has why: Rhen, 2026-12-06, "it feels like the aircraft doesn't listen to any of my inputs"). The law below
        // still flies everything else: the take-off roll, a rocket, the edge of the air. Its hold is kept empty
        // meanwhile and its pitch trim in step, so that the change back (a landing) and the heading hold's start
        // (PitchTrimOf) find the elevator where it is.
        if (RateLaw.Fly(v, fl, pilot, dt, mine, mine && AssistOn ? AssistCommand.X : hold.Trim[0]) is { } flown)
        {
            GimbalCalmHook.Set(v.FlightComputer, 0f);
            hold.Error = default; hold.Time += Math.Clamp(dt, 0.0, 0.1);
            Array.Clear(hold.Captured); Array.Clear(hold.Since); Array.Clear(hold.Quiet); Array.Clear(hold.Swings);
            hold.Trim[0] = Math.Clamp(RateLaw.TrimOf(v) ?? 0.0, -TrimMost, TrimMost); hold.Trim[1] = hold.Trim[2] = 0.0;
            hold.Last[0] = flown.X; hold.Last[1] = flown.Y; hold.Last[2] = flown.Z;
            if (mine) { AssistOn = true; AssistCommand = flown; LastRates = rate; AssistMode = 1; HoldCaptured = RateLaw.Captured; HoldError = default; HoldTrim = new double3(RateLaw.TrimNow, 0.0, 0.0); }
            return flown;
        }
        double speed = v.GetSurfaceVelocityCci().Length();
        double step = Math.Clamp(dt, 0.0, 0.1);
        // Too slow for the surfaces to do anything: nothing is held, so nothing winds up on the ground.
        if (speed < 15.0) hold.Error = default;
        // the trim is learned only in the air: on the ground the craft cannot turn, and it would wind up
        bool learn = speed >= 25.0 && !GearParts.Gear(v).Any(g => g.Unit.Touching);
        if (speed < 15.0) Array.Clear(hold.Trim);
        double ease = Math.Clamp(AssistSpeed * AssistSpeed / Math.Max(speed * speed, 1.0), 0.05, 1.0);
        hold.Time += step;
        double3 gains = mine && TestAssistGain is { } tg ? tg : fl.AssistGain;
        // Pitch is held at least as firmly as this craft's elevators can hold it here and now (Flight.Control: the
        // pitch the surfaces give at a full stick, rad/s2): a return to the held attitude at PitchHoldW rad/s, damped
        // to PitchHoldZeta, and never more than the plain rule gives at its slowest speed. The speed-squared easing
        // alone left the Concordia's and Rhen's SimplePassenger's elevators at 1 to 3 degrees just after take-off,
        // with the nose sinking a degree a second (2026-12-01); a craft with strong elevators keeps the old gains.
        (double Kd, double Kp) PitchFloor(int k, double kd0, double kp0)
        {
            double c = Get(fl.Control, k);
            if (k != 0 || c <= 1e-3) return (kd0, kp0);
            return (Math.Max(kd0, Math.Min(2.0 * PitchHoldZeta * PitchHoldW / c, 1.0 / AssistRate)),
                    Math.Max(kp0, Math.Min(PitchHoldW * PitchHoldW / c, 1.0 / AssistAngle)));
        }
        // The held attitude gives way to the angle-of-attack limiter: while that is cutting the pitch command and the
        // nose goes the way it lets it, the nose's going is not counted as an error to be won back. Otherwise the hold
        // would wind up against the limiter as the craft slows, and haul the nose back up to the old attitude (and to
        // the limit again) the moment there was speed for it. The craft is held where the limiter leaves it.
        bool Yielding(int k, double r) => k == 0 && (fl.Alpha.Limiting > 0 && r < 0.0 || fl.Alpha.Limiting < 0 && r > 0.0);
        double Plain(int k, double stick, double r, ref double error, double gain)
        {
            if (stick != 0.0) { error = 0.0; return stick; }
            if (speed >= 15.0 && !Yielding(k, r)) error = Math.Clamp(error + r * step, -0.5, 0.5);
            var (pd, pp) = PitchFloor(k, ease / AssistRate, ease / AssistAngle);
            double hold1 = error * pp * gain;
            if (learn && !(k == 0 && fl.Alpha.Limiting != 0)) hold.Trim[k] = Math.Clamp(hold.Trim[k] - TrimRate * hold1 * step, -TrimMost, TrimMost);
            return Math.Clamp(-r * pd * gain - hold1 + hold.Trim[k], -1.0, 1.0);
        }
        double Smooth(int k, double stick, double r, ref double error)
        {
            if (stick != 0.0)
            {
                error = 0.0; hold.Captured[k] = false; hold.Since[k] = 0.0; hold.Quiet[k] = 0.0; hold.Swings[k] = 0; hold.Sign[k] = 0; hold.Peak[k] = hold.PrevPeak[k] = 0.0; hold.Last[k] = stick;
                return stick;
            }
            // Too slow for the surfaces to do anything: nothing asked, nothing wound up.
            if (speed < 15.0) { error = 0.0; hold.Last[k] = 0.0; return 0.0; }
            // The spin-stopping is the plain rule's, and at least LeastDamping where this craft's surfaces can give it
            // (Flight.Control: what they can do about this axis here and now), never more than the plain rule's strongest.
            double control = Get(fl.Control, k);
            double kd = ease / AssistRate, kp = ease / AssistAngle;
            if (control > 1e-3) kd = Math.Max(kd, Math.Min(LeastDamping / control, 1.0 / AssistRate));
            (kd, kp) = PitchFloor(k, kd, kp);
            if (!hold.Captured[k])
            {
                hold.Since[k] += step;
                error = 0.0;
                // quiet for CaptureQuiet on end, not just passing through nothing on its way from one side to the other
                hold.Quiet[k] = Math.Abs(r) < CaptureRate ? hold.Quiet[k] + step : 0.0;
                if (hold.Quiet[k] > CaptureQuiet || hold.Since[k] > CaptureWait) hold.Captured[k] = true;
            }
            else if (!Yielding(k, r)) error = Math.Clamp(error + r * step, -0.5, 0.5);
            if (!(mine && TestAssistGain is not null)) Watch(hold, fl, k, r, step);
            double g = Get(gains, k);
            if (learn && hold.Captured[k] && !(k == 0 && fl.Alpha.Limiting != 0)) hold.Trim[k] = Math.Clamp(hold.Trim[k] - TrimRate * kp * error * g * step, -TrimMost, TrimMost);
            double asked = Math.Clamp(-(kd * r + kp * error) * g + hold.Trim[k], -1.0, 1.0);
            hold.Last[k] += (asked - hold.Last[k]) * Math.Min(1.0, step / 0.3);
            return asked;
        }
        double3 e = hold.Error;
        double3 cmd = smooth
            ? new double3(Smooth(0, pilot.X, rate.X, ref e.X), Smooth(1, pilot.Y, rate.Y, ref e.Y), Smooth(2, pilot.Z, rate.Z, ref e.Z))
            : new double3(Plain(0, pilot.X, rate.X, ref e.X, gains.X), Plain(1, pilot.Y, rate.Y, ref e.Y, gains.Y), Plain(2, pilot.Z, rate.Z, ref e.Z, gains.Z));
        hold.Error = e;
        // The gimbals' share of the stabilising: all of it under the first law, as it always was.
        fl.GimbalGain = smooth ? Math.Min(fl.AssistGain.X, fl.AssistGain.Z) : 1.0;
        GimbalCalmHook.Set(v.FlightComputer, mine && TestGimbalGain is { } gg ? gg : (float)fl.GimbalGain);
        fl.Rates = rate;
        if (mine)
        {
            AssistOn = true; AssistCommand = cmd; LastRates = rate; AssistMode = 1;
            HoldCaptured = (hold.Captured[0] ? 1 : 0) | (hold.Captured[1] ? 2 : 0) | (hold.Captured[2] ? 4 : 0);
            HoldError = hold.Error; HoldTrim = new double3(hold.Trim[0], hold.Trim[1], hold.Trim[2]);
        }
        return cmd;
    }

    /// <summary>
    /// The wobble watch for one axis (Assist has the why). A swing is the spin about the axis going from
    /// one side of its slow mean to the other. It counts while it is more than a third of a degree a
    /// second, quicker than twelve seconds a full swing, and at least three quarters the size of the
    /// swing before it: a craft settling after a knock swings smaller each time and is left alone.
    /// </summary>
    private static void Watch(Hold hold, Flight fl, int k, double r, double step)
    {
        hold.Mean[k] += (r - hold.Mean[k]) * Math.Min(1.0, step / 4.0);
        double off = r - hold.Mean[k];
        hold.Peak[k] = Math.Max(hold.Peak[k], Math.Abs(off));
        int sign = off > 0.003 ? 1 : off < -0.003 ? -1 : hold.Sign[k];
        double gain = Get(fl.AssistGain, k);
        if (sign != hold.Sign[k] && hold.Sign[k] != 0)
        {
            double half = hold.Time - hold.CrossAt[k];
            bool lasting = half > 0.05 && half < 6.0 && hold.Peak[k] > 0.006 && hold.Peak[k] >= 0.75 * hold.PrevPeak[k];
            hold.Swings[k] = lasting ? hold.Swings[k] + 1 : 0;
            if (hold.Swings[k] >= 3) { gain = Math.Max(0.1, 0.8 * gain); hold.Ceiling[k] = gain; }
            hold.PrevPeak[k] = hold.Peak[k];
            hold.Peak[k] = 0.0;
            hold.CrossAt[k] = hold.Time;
        }
        if (sign != 0 && hold.Sign[k] == 0) hold.CrossAt[k] = hold.Time;
        hold.Sign[k] = sign;
        // Quiet for a while: the gain comes back, as far as where the last wobble was found, and that mark itself lets go over two minutes.
        if (hold.Time - hold.CrossAt[k] > 8.0)
        {
            hold.Swings[k] = 0; hold.PrevPeak[k] = 0.0;
            hold.Ceiling[k] += (1.0 - hold.Ceiling[k]) * Math.Min(1.0, step / 120.0);
            gain += (hold.Ceiling[k] - gain) * Math.Min(1.0, step / 10.0);
        }
        fl.AssistGain = With(fl.AssistGain, k, gain);
    }

    /// <summary>How fast a surface moves, rad/s.</summary>
    private const float SurfaceRate = 60f * MathF.PI / 180f;

    /// <summary>The pilot's pitch (up +), roll (right +) and yaw (right +).</summary>
    public static double3 Command(Vehicle v)
    {
        if (TestCommand is { } t && ReferenceEquals(v, Program.ControlledVehicle)) return t;
        if (AutoLand.CommandFor(v) is { } auto) return auto;
        return PilotKeys(v);
    }

    /// <summary>The pilot's attitude keys alone, -1, 0 or 1 an axis: pitch (up +), roll (right +), yaw (right +). HeadingHold turns its targets with them.</summary>
    public static double3 PilotKeys(Vehicle v)
    {
        ThrusterMapFlags f = Inputs(v).ThrusterCommandFlags;
        double Axis(ThrusterMapFlags plus, ThrusterMapFlags minus) => (f.HasFlag(plus) ? 1.0 : 0.0) - (f.HasFlag(minus) ? 1.0 : 0.0);
        return new double3(Axis(ThrusterMapFlags.PitchUp, ThrusterMapFlags.PitchDown), Axis(ThrusterMapFlags.RollRight, ThrusterMapFlags.RollLeft),
            Axis(ThrusterMapFlags.YawRight, ThrusterMapFlags.YawLeft));
    }

    /// <summary>
    /// The torque directions, in craft axes, that pitch up, roll right and yaw right ask for.
    ///
    /// For the game these are fixed in the craft's own frame, a rocket's: its nose is +X, pitch up is a
    /// torque about +Y, roll right about +X, yaw right about +Z (ThrusterController). A plane built
    /// lying down in the editor has its nose along some other axis (Rhen's FlyerTest_001: nose
    /// +Z, top +X), and by the rocket's frame its roll key would work the rudder and its yaw key the
    /// ailerons. So where the craft has landing gear the plane's own frame is taken from it: the way
    /// the gear rolls is the nose and the way its legs point is up. Pitch up then turns the nose
    /// toward the top (about nose x up), roll right is about the nose, yaw right about down. With no
    /// gear aboard the game's frame stands (nose +X, top -Z gives exactly its three axes).
    /// </summary>
    private static (double3 Pitch, double3 Roll, double3 Yaw) Axes(Vehicle vehicle)
    {
        var (nose, top) = GearParts.NoseAndTop(vehicle);
        if (top.Length() > 0.5 && nose.Length() > 0.5)
        {
            top = top.Normalized();
            nose -= double3.Dot(nose, top) * top;
        }
        if (top.Length() <= 0.5 || nose.Length() <= 0.5) { nose = double3.UnitX; top = -double3.UnitZ; }
        nose = nose.Normalized();
        return (double3.Cross(nose, top), nose, -top);
    }

    private static State Read(Part wing)
    {
        State st = States.GetValue(wing, _ => new State());
        double3 scale = wing.Scale;
        if (st.Shape is not null && st.Scale.Equals(scale)) return st;
        WingPanelShape s = WingParts.Shape(wing).Clamped();
        st.Shape = s;
        st.Roles = WingParts.Read(wing).Roles;
        st.Scale = scale;
        st.Section = WingSection.From(s);
        Matrix4x4 finish = s.Finish();
        st.QuarterChord = Vector3.Transform(s.Place(st.Section.MeanStation, 0.25, 0.0), finish);
        // The part's own axes for the section: +X the leading edge's way, +Z its upper side. The mirror
        // (a reflection of Z) turns the upper side over with the mesh.
        st.Up = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, finish));
        st.Forward = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, finish));
        st.SurfaceAt = st.QuarterChord;
        st.HingeAxis = Vector3.Zero;
        if (s.HasSurface)
        {
            st.SurfaceAt = Vector3.Transform(s.Place(st.Section.SurfaceStation, 1.0 - 0.5 * s.SurfaceChordShare, 0.0), finish);
            Piece? flap = WingPanel.Build(s).FirstOrDefault(p => p.Name == "Surface");
            if (flap?.HingeAxis is { } axis) { st.HingeOrigin = flap.Origin; st.HingeAxis = axis; }
        }
        st.Cut = Cut(s, st.Section, finish);
        st.RootAt = Vector3.Transform(s.Place(0.0, 0.25, 0.0), finish);
        st.TipAt = Vector3.Transform(s.Place(1.0, 0.25, 0.0), finish);
        st.Flown = null;
        st.LoadKey = 0;
        st.Moving = WingParts.IsMoving(wing);
        st.Travel = st.Moving ? (float)(WingParts.MovingTravelDeg(s) * Math.PI / 180.0) : st.Section.SurfaceMaxRad;
        if (st.Moving)
        {
            // It turns about its span's own line through the root, where the lift acts (the quarter chord of its mean
            // chord), so turning it does not move its lift. A turn about Forward x Up takes the leading edge toward
            // the upper side, which is more lift: the same sense as a built-in surface's trailing edge going down.
            st.HingeAxis = Vector3.Normalize(Vector3.Cross(st.Forward, st.Up));
            st.HingeOrigin = new Vector3(st.QuarterChord.X, 0f, 0f);
        }
        st.Posed = float.NaN;
        // A wing whose shape has just been read (a craft fresh from its file) gets its own mass.
        st.MassChanged = WingBody.ApplyMass(wing);
        return st;
    }

    /// <summary>
    /// The panel cut into Slices strips along its span. Each strip has its own area and chord, its quarter-chord point, its
    /// twist (WingPanelShape.Place: nose down by TwistDeg x span share, about the quarter chord), and the part of the
    /// built-in surface that lies in it. The lift slope stays the whole wing's (its aspect ratio and sweep), so a strip
    /// is a share of the wing, not a little wing of its own.
    /// </summary>
    private static (WingSection, Vector3, Vector3, Vector3, Vector3)[] Cut(WingPanelShape s, WingSection whole, Matrix4x4 finish)
    {
        var cut = new (WingSection, Vector3, Vector3, Vector3, Vector3)[Slices];
        for (int k = 0; k < Slices; k++)
        {
            double e0 = (double)k / Slices, e1 = (double)(k + 1) / Slices, mid = 0.5 * (e0 + e1);
            double area = 0.5 * (s.ChordAt(e0) + s.ChordAt(e1)) * (e1 - e0) * s.Span;
            double share = 0.0, at = mid;
            if (s.HasSurface)
            {
                double o0 = Math.Max(e0, s.SurfaceInner), o1 = Math.Min(e1, s.SurfaceOuter);
                if (o1 > o0)
                {
                    share = 0.5 * (s.ChordAt(o0) + s.ChordAt(o1)) * (o1 - o0) * s.Span / area;
                    at = 0.5 * (o0 + o1);
                }
            }
            double th = s.TwistDeg * mid * Math.PI / 180.0;
            var forward = new Vector3((float)Math.Cos(th), 0f, (float)-Math.Sin(th));
            var up = new Vector3((float)Math.Sin(th), 0f, (float)Math.Cos(th));
            WingSection sec = whole with { Area = (float)area, MeanChord = (float)s.ChordAt(mid), SurfaceShare = (float)share };
            cut[k] = (sec, Vector3.Transform(s.Place(mid, 0.25, 0.0), finish),
                      Vector3.Transform(s.Place(at, 1.0 - 0.5 * s.SurfaceChordShare, 0.0), finish),
                      Vector3.Normalize(Vector3.TransformNormal(up, finish)), Vector3.Normalize(Vector3.TransformNormal(forward, finish)));
        }
        return cut;
    }

    /// <summary>
    /// Gives every slice its share of the load along the span (WingLoad.Schrenk), so that a wing's lift falls off toward
    /// its tip as a real one's does, by its planform (Rhen, 2026-12-04: "is there a way to make lift fall off towards the
    /// wing tip? I assume that also depends on the taper of the wing").
    ///
    /// The fall belongs at a wing's true tip and nowhere else, and a wing may be built of several panels end to end. So
    /// the panels are first joined into chains: a panel carries on from another when its root's quarter-chord point
    /// lies at that one's tip (within 0.2 m and a third of its own root chord) and the two run the same way (within
    /// about 35 degrees, so a bent wing is one wing and a winglet is not). A chain is then one wing from its first
    /// panel's root to its last panel's tip, and every slice in it also takes the chain's aspect ratio: two 5 m panels
    /// end to end are a 10 m wing, not two stubby ones. A panel by itself is a chain of one, with its own aspect ratio
    /// as before.
    ///
    /// Kept on each wing's State under `key`, a mark of the craft's set of wings: it is worked out again when a wing is
    /// reshaped, added or lost.
    /// </summary>
    private static void Loads(List<(Part Part, State St, Wing W, int Ordinal)> read, ulong key)
    {
        int n = read.Count;
        int[] before = new int[n], after = new int[n];
        Array.Fill(before, -1);
        Array.Fill(after, -1);
        for (int b = 0; b < n; b++)
        {
            double3 rootB = read[b].W.Root, runB = (read[b].W.Tip - rootB).NormalizeOrZero();
            double best = 0.2 + 0.35 * read[b].St.Shape!.RootChord;
            for (int a = 0; a < n; a++)
            {
                if (a == b || after[a] >= 0 || before[a] == b) continue;
                if (double3.Dot((read[a].W.Tip - read[a].W.Root).NormalizeOrZero(), runB) < 0.8) continue;
                double d = (read[a].W.Tip - rootB).Length();
                if (d < best) { best = d; before[b] = a; }
            }
            if (before[b] >= 0) after[before[b]] = b;
        }
        var chain = new List<int>();
        var shapes = new List<WingPanelShape>();
        for (int first = 0; first < n; first++)
        {
            if (before[first] >= 0) continue;
            chain.Clear(); shapes.Clear();
            for (int i = first; i >= 0 && chain.Count < n; i = after[i]) { chain.Add(i); shapes.Add(read[i].St.Shape!); }
            float[][] load = WingLoad.Schrenk(shapes, Slices, out float aspect);
            for (int j = 0; j < chain.Count; j++)
            {
                State st = read[chain[j]].St;
                st.LoadKey = key;
                if (st.Cut is not { } cut) { st.Flown = null; continue; }
                var flown = new WingSection[cut.Length];
                for (int k = 0; k < cut.Length; k++)
                    flown[k] = cut[k].Section with { Load = load[j][Math.Min(k, load[j].Length - 1)], AspectRatio = chain.Count > 1 ? aspect : cut[k].Section.AspectRatio };
                st.Flown = flown;
            }
        }
        // a ring of panels, each at the next one's tip, has no first panel: flown as they were
        foreach (var (_, st, _, _) in read) if (st.LoadKey != key) { st.LoadKey = key; st.Flown = null; }
    }

    /// <summary>Main thread, once a physics step: every wing aboard read, its surface moved toward the command and posed.</summary>
    public static Wing[] Prepare(Vehicle vehicle, double dt)
    {
        using var perfZone = Perf.Zone(Perf.WingPrepare);
        ReadOnlySpan<Part> parts = vehicle.Parts.Parts;
        List<Wing>? list = null;
        List<(Part Part, State St, Wing W, int Ordinal)>? read = null;
        bool massChanged = false;
        double3 com = vehicle.CenterOfMassAsmb;
        int ordinal = -1;
        // The craft's own mark for its flight settings (FlightStore): its wings, each by what part it is and by its shape.
        // The game's name for a craft in flight will not do. One launched from the editor is "NewRocket_1", then
        // "NewRocket_2" at the next launch, so settings kept under that name were never found again (seen in Rhen's
        // file, 2026-11-25). The same design has the same wings every time it flies.
        // (Summed by hand, FNV-1a: .NET's own HashCode is seeded afresh every time the game starts.)
        ulong mark = 14695981039346656037UL;
        void Mark(long x) { for (int b = 0; b < 8; b++) { mark ^= (ulong)(x >> (8 * b)) & 0xFF; mark *= 1099511628211UL; } }
        // First every wing is read, so that the G limiter knows what they can all lift before any surface is told to move.
        for (int i = 0; i < parts.Length; i++)
        {
            Part part = parts[i];
            if (!WingParts.Is(part)) continue;
            ordinal++;
            // a wing's shape is whole numbers of a million-millionth in its Scale (WingCodec): those numbers, not the doubles' last bits
            Mark(part.Template.Id.Length); Mark((long)Math.Round((part.Scale.X - 1.0) * 1e12)); Mark((long)Math.Round((part.Scale.Y - 1.0) * 1e12)); Mark((long)Math.Round((part.Scale.Z - 1.0) * 1e12));
            State st = Read(part);
            if (st.MassChanged) { st.MassChanged = false; massChanged = true; }
            if (st.Section is null) continue;
            doubleQuat q = part.Asmb2VehicleAsmb;
            double3 at = part.PositionVehicleAsmb;
            double3 P(Vector3 v) => new double3(v.X, v.Y, v.Z).Transform(q) + at;
            double3 D(Vector3 v) => new double3(v.X, v.Y, v.Z).Transform(q);
            var w = new Wing { Section = st.Section, Point = P(st.QuarterChord), SurfacePoint = P(st.SurfaceAt), Normal = D(st.Up), Chord = D(st.Forward),
                               Root = P(st.RootAt), Tip = P(st.TipAt) };
            if (st.Cut is { } cut)
            {
                w.Slices = new Slice[cut.Length];
                for (int k = 0; k < cut.Length; k++)
                    w.Slices[k] = new Slice { Section = cut[k].Section, Point = P(cut[k].Point), SurfacePoint = P(cut[k].SurfaceAt), Normal = D(cut[k].Up), Chord = D(cut[k].Forward) };
            }
            (read ??= new()).Add((part, st, w, ordinal));
        }
        if (massChanged) vehicle.Parts.RefreshStaticMass();
        if (read is not null && ReferenceEquals(vehicle, Program.ControlledVehicle))
            ControlledWings = read.Select(r => (r.Ordinal, r.Part, r.W)).ToArray();
        if (read is null) { Flights.Remove(vehicle); return Array.Empty<Wing>(); }

        Flight fl = Flights.GetValue(vehicle, _ => new Flight());
        fl.StoreKey = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ordinal + 1} wings {mark:X16}");
        // Each slice's share of the load along the span, worked out once for this set of wings (Loads).
        {
            ulong loadKey = (mark ^ (ulong)(ordinal + 1) * 0x9E3779B97F4A7C15UL) | 1UL;
            bool stale = false;
            foreach (var (_, st, _, _) in read) stale |= st.LoadKey != loadKey;
            if (stale) Loads(read, loadKey);
            foreach (var (_, st, w, _) in read)
                if (st.Flown is { } flown && w.Slices is { } sl && sl.Length == flown.Length)
                    for (int k = 0; k < sl.Length; k++) sl[k].Section = flown[k];
        }
        FlightStore.Craft set = TestLimit is { } testLimit && ReferenceEquals(vehicle, Program.ControlledVehicle)
            ? new FlightStore.Craft { LimitG = true, LimitYaw = true, MaxG = testLimit, LimitRoll = true, MaxRoll = 200f, LimitAlpha = false, LimitSlip = false } : FlightStore.For(fl.StoreKey);
        var (pitchAxis, rollAxis, yawAxis) = Axes(vehicle);
        double3 top = -yawAxis;
        // The air, and what the wings could lift in it with every one at its stall.
        ref readonly PhysicsEnvironment env = ref vehicle.PhysicsEnvironment;
        double density = env.AtmosphericDensity, mass = vehicle.TotalMass, weight = Math.Max(mass, 1.0) * 9.80665;
        fl.Speed = density > 0.0 ? vehicle.GetSurfaceSpeed() : 0.0;
        fl.Mach = env.SpeedOfSound > 1f ? fl.Speed / env.SpeedOfSound : 0.0;
        fl.Q = 0.5 * density * fl.Speed * fl.Speed;
        double liftArea = 0.0;
        foreach (var (_, _, w, _) in read) liftArea += w.Section.Area * w.Section.MaxLift * Math.Abs(double3.Dot(w.Normal, top));
        fl.GAvailable = fl.Q * liftArea / weight;
        {
            double biggest = 0.0;
            foreach (var (_, _, w, _) in read)
            {
                double size = w.Section.Area * Math.Abs(double3.Dot(w.Normal, top));
                if (size <= biggest) continue;
                biggest = size;
                // the slice that stalls first: with the load's spread along the span (Loads) that is not every slice at once
                double first = w.Section.ZeroLiftRad + WingLift.StallAngle(w.Section, WingLift.Slope(w.Section, (float)fl.Mach), 0f);
                if (w.Slices is { } sl)
                    foreach (Slice one in sl) first = Math.Min(first, one.Section.ZeroLiftRad + WingLift.StallAngle(one.Section, WingLift.Slope(one.Section, (float)fl.Mach), 0f));
                fl.StallAlphaDeg = first * 180.0 / Math.PI;
            }
        }
        // How near its stall the main wing stood at the last step, for the angle-of-attack limiter and the panel's STALL:
        // every slice's own angle of attack (twist, the craft's turning and the surface on it all counted, as Apply flew
        // it) over the angle that slice stalls at. The main wing is every wing at least half the size of the biggest;
        // a tailplane or a canard at its stop is not a wing drop.
        {
            // Up is the highest share among the strips and Down the lowest, wherever they stand: not cut off at nothing.
            // (They were at first. With every strip loaded from below, Down stood at 0 and did not move, so a full push
            // from a pull was seen coming only once the wing was already loaded the other way: the Viper went from 8
            // degrees to 20 degrees the wrong way up and stalled inverted, 2026-12-05.)
            double up = double.MinValue, down = double.MaxValue, stallRad = double.MaxValue;
            bool known = false;
            if (fl.Flown is { } flown)
            {
                double big = 0.0;
                foreach (Wing w in flown) big = Math.Max(big, w.Section.Area * Math.Abs(double3.Dot(w.Normal, top)));
                foreach (Wing w in flown)
                {
                    double along = double3.Dot(w.Normal, top);
                    if (w.Slices is not { } sl || w.Section.Area * Math.Abs(along) < 0.5 * big) continue;
                    double sense = along >= 0.0 ? 1.0 : -1.0;
                    foreach (Slice one in sl)
                    {
                        double slope = WingLift.Slope(one.Section, (float)fl.Mach);
                        if (slope <= 1e-3) continue;
                        double surface = one.Section.SurfaceEffect * one.Section.SurfaceShare * w.Deflection;
                        double stallAt = WingLift.StallAngle(one.Section, (float)slope, (float)surface);
                        double share = sense * (one.AlphaDeg * Math.PI / 180.0 - one.Section.ZeroLiftRad + surface) / stallAt;
                        up = Math.Max(up, share); down = Math.Min(down, share); stallRad = Math.Min(stallRad, stallAt); known = true;
                    }
                }
            }
            fl.Alpha.Up = known ? up : 0.0; fl.Alpha.Down = known ? down : 0.0; fl.ShareKnown = known; fl.StallRad = known ? stallRad : 0.2;
        }
        fl.Total.Up = top;
        fl.GNow = fl.Total.Normal / weight;
        fl.GAvailable = Math.Max(fl.GAvailable, 0.0);
        // The same sideways: the fin and anything else standing up. The craft's side is the axis it pitches about.
        fl.Total.Side = pitchAxis;
        fl.Total.Roll = rollAxis;
        double sideArea = 0.0;
        foreach (var (_, _, w, _) in read) sideArea += w.Section.Area * w.Section.MaxLift * Math.Abs(double3.Dot(w.Normal, pitchAxis));
        fl.Yaw.Available = fl.Q * sideArea / weight;
        fl.Yaw.Now = fl.Total.Lateral / weight;
        // What the surfaces can do about each axis, here and now, for the stability assist: every surface's lift for its
        // travel, times its leverage about the axis, over the craft's moment of inertia about it.
        {
            BepuUtilities.Symmetric3x3 inertia = vehicle.GetPhysicsStatesMutable().Props.TotalMassPropsAsmb.Props.Inertia;
            double About(double3 n) => Math.Max(1.0, inertia.XX * n.X * n.X + inertia.YY * n.Y * n.Y + inertia.ZZ * n.Z * n.Z
                                                     + 2.0 * (inertia.YX * n.X * n.Y + inertia.ZX * n.X * n.Z + inertia.ZY * n.Y * n.Z));
            double3 torque = double3.Zero, weighted = double3.Zero;
            // For the G limiter (Limit): the wings' lift along the craft's up for a radian more nose-up and the pitching
            // moment that lift gives, and the pitch surfaces' lift along up and pitching moment at a full stick.
            double liftPerRad = 0.0, momentPerRad = 0.0, liftPerStick = 0.0, momentPerStick = 0.0;
            // And the same sideways, for the yaw stick: the side force for a radian of the nose swung to the side and
            // the yawing moment that gives, and the yaw surfaces' side force and yawing moment at a full stick.
            double sidePerRad = 0.0, yawPerRad = 0.0, sidePerStick = 0.0, yawPerStick = 0.0;
            // For the roll limiter: the moment the wings oppose a roll of one radian a second with. A wing out to the side
            // meets the air a little from above or below as the craft rolls, and its lift changes by that; so does every
            // part of its own span, which is the span squared over 12.
            double rollDamping = 0.0, pitchDamping = 0.0, yawDamping = 0.0;
            foreach (var (_, st, w, ord) in read)
            {
                WingSection sec = st.Section!;
                double slope = WingLift.Slope(sec, (float)fl.Mach), along = double3.Dot(w.Normal, top);
                double perRad = fl.Q * sec.Area * slope * along * along;
                liftPerRad += perRad;
                momentPerRad += perRad * double3.Dot(double3.Cross(w.Point - com, top), pitchAxis);
                double across = double3.Dot(w.Normal, pitchAxis), perRadSide = fl.Q * sec.Area * slope * across * across;
                sidePerRad += perRadSide;
                yawPerRad += perRadSide * double3.Dot(double3.Cross(w.Point - com, pitchAxis), yawAxis);
                double lever = double3.Dot(double3.Cross(w.Point - com, w.Normal), rollAxis), span = st.Shape!.Span;
                rollDamping += fl.Q * sec.Area * slope * (lever * lever + span * span / 12.0) / Math.Max(fl.Speed, 20.0);
                // the same for pitch and yaw: a wing fore or aft of the centre of mass meets the air from above or the side as
                // the craft pitches or yaws, by the rate times its distance (WarpEase uses these)
                double fore = double3.Dot(w.Point - com, rollAxis);
                pitchDamping += perRad * fore * fore / Math.Max(fl.Speed, 20.0);
                yawDamping += perRadSide * fore * fore / Math.Max(fl.Speed, 20.0);
                if (!st.Moving && sec.SurfaceShare <= 0f) continue;
                double3 turn = double3.Cross(w.SurfacePoint - com, w.Normal);
                double size = turn.Length();
                if (size <= 1e-6) continue;
                double travel = st.Travel, travelDeg = travel * 180.0 / Math.PI;
                // N at full travel: a built-in surface changes the lift by its share and its effect; an all-moving wing is all of it
                double perTravel = fl.Q * sec.Area * WingLift.Slope(sec, (float)fl.Mach) * (st.Moving ? 1.0 : sec.SurfaceEffect * sec.SurfaceShare) * travel;
                double p = Math.Abs(double3.Dot(turn, pitchAxis)), r = Math.Abs(double3.Dot(turn, rollAxis)), y = Math.Abs(double3.Dot(turn, yawAxis));
                // which axes it answers: Rhen's choice for this surface, or the automatic rule (SurfaceRoles)
                var mine = new double3(SurfaceRoles.Answers(st.Roles, SurfaceRoles.Pitch, p, size) * perTravel * p * FlightStore.Share(set, ord, 0, travelDeg),
                                       SurfaceRoles.Answers(st.Roles, SurfaceRoles.Roll, r, size) * perTravel * r * FlightStore.Share(set, ord, 1, travelDeg),
                                       SurfaceRoles.Answers(st.Roles, SurfaceRoles.Yaw, y, size) * perTravel * y * FlightStore.Share(set, ord, 2, travelDeg));
                torque += mine;
                weighted += mine * (SurfaceRate / Math.Max(travel, 0.02));
                // a full stick turns this surface the way that pitches the craft up, as far as it is allowed for pitch
                double signedP = double3.Dot(turn, pitchAxis);
                double forP = SurfaceRoles.Answers(st.Roles, SurfaceRoles.Pitch, signedP, size);
                if (forP != 0.0)
                {
                    double force = perTravel * FlightStore.Share(set, ord, 0, travelDeg) * Math.Sign(signedP) * forP;       // N along the wing's own upper side
                    liftPerStick += force * along;
                    momentPerStick += force * signedP;
                }
                double signedY = double3.Dot(turn, yawAxis);
                double forY = SurfaceRoles.Answers(st.Roles, SurfaceRoles.Yaw, signedY, size);
                if (forY != 0.0)
                {
                    double force = perTravel * FlightStore.Share(set, ord, 2, travelDeg) * Math.Sign(signedY) * forY;
                    sidePerStick += force * across;
                    yawPerStick += force * signedY;
                }
            }
            // Balance: the craft pitches until its wings' restoring moment meets the surfaces'. Wings that would not
            // restore it (the moment grows with the angle): a full stick takes it to the stall.
            double weightN = Math.Max(mass, 1.0) * 9.80665;
            fl.GPerStick = momentPerStick <= 0.0 ? 0.0
                : momentPerRad < -1e-6 * Math.Max(liftPerRad, 1.0) ? Math.Clamp((liftPerStick - liftPerRad * momentPerStick / momentPerRad) / weightN, 0.0, Math.Max(fl.GAvailable, 0.0))
                : fl.GAvailable;
            // For the angle-of-attack limiter: the same balance as an angle. A full stick pitches the craft until its
            // wings' restoring moment meets the surfaces'; that angle, over the angle the main wing stalls at, is the
            // share of the stall a full stick adds. Wings that would not restore it: taken as four times the stall.
            //
            // What resists the stick in a pull is not the wings' restoring moment alone. A craft pulling up is turning
            // (its path bends at the lift over mass times speed), and the turning itself is resisted by its pitch
            // damping. The two together are the stiffness a pull meets (the manoeuvre margin, where the restoring
            // moment alone is the static margin). SimplePassenger_016 has next to no restoring moment, so the limiter
            // was told a full stick is worth eight stall angles (the cap), and it let through a tenth of the stick with
            // the wing at half its stall and the craft at 0.7 g with the pull key held (Rhen, 2026-12-06: "it
            // reads as if the limiter was stopping me from doing something that needed to be done which was to nose
            // up"; logs, procaeroparts_flight_takeoff_7.csv from 23.3 s). The swing is the same stiffness over the
            // inertia: the craft's short swing in pitch, which it has even with no restoring moment at all.
            double stiffness = -momentPerRad + pitchDamping * liftPerRad / (Math.Max(mass, 1.0) * Math.Max(fl.Speed, 20.0));
            fl.Alpha.PerStick = momentPerStick <= 0.0 ? 0.0
                : stiffness > 1e-6 * Math.Max(liftPerRad, 1.0) ? Math.Min(momentPerStick / stiffness / Math.Max(fl.StallRad, 0.02), 8.0)
                : 4.0;
            // For the sideslip limiter: the sideslip at which the fin's restoring moment meets the rudder's at a full
            // stick, in shares of SlipLimitDeg. A craft with nothing to straighten it: taken as four shares.
            fl.Alpha.Swing = stiffness > 0.0 ? Math.Sqrt(stiffness / About(pitchAxis)) : 0.0;
            fl.Slip.Swing = yawPerRad < 0.0 ? Math.Sqrt(-yawPerRad / About(yawAxis)) : 0.0;
            fl.Slip.PerStick = yawPerStick <= 0.0 ? 0.0
                : yawPerRad < -1e-6 * Math.Max(sidePerRad, 1.0) ? Math.Min(-yawPerStick / yawPerRad / (SlipLimitDeg * Math.PI / 180.0), 8.0)
                : 4.0;
            fl.Yaw.PerStick = yawPerStick <= 0.0 ? 0.0
                : yawPerRad < -1e-6 * Math.Max(sidePerRad, 1.0) ? Math.Clamp(Math.Abs(sidePerStick - sidePerRad * yawPerStick / yawPerRad) / weightN, 0.0, Math.Max(fl.Yaw.Available, 0.0))
                : fl.Yaw.Available;
            fl.RollFull = rollDamping > 1e-6 ? fl.RollTrim * torque.Y / rollDamping : 0.0;
            fl.Control = new double3(torque.X / About(pitchAxis), torque.Y / About(rollAxis), torque.Z / About(yawAxis));
            // WarpEase: how fast the wings' damping alone would stop each axis's turning (per second), the fastest of the three,
            // against the length of this step. The game's integrator overshoots once that rate times the step passes about
            // 2.8: at a 30x warp (steps of about a quarter of a second) Rhen's SimplePassenger rocked, broke apart and
            // left the game with NaN for its orbit (2026-12-01). Then only as much of the damping is kept as the step can
            // follow (WarpDampStep). An ordinary step keeps all of it.
            double fastest = Math.Max(rollDamping / About(rollAxis), Math.Max(pitchDamping / About(pitchAxis), yawDamping / About(yawAxis)));
            if (read.Count > 0 && read[0].Item3.Total is { } sum)
                sum.TurnEase = dt > 0.0 && fastest * dt > WarpDampStep ? WarpDampStep / (fastest * dt) : 1.0;
            fl.WarpEase = read.Count > 0 && read[0].Item3.Total is { } sum2 ? sum2.TurnEase : 1.0;
            fl.Slew = new double3(torque.X > 0.0 ? weighted.X / torque.X : 0.0, torque.Y > 0.0 ? weighted.Y / torque.Y : 0.0, torque.Z > 0.0 ? weighted.Z / torque.Z : 0.0);
        }
        bool smooth = ReferenceEquals(vehicle, Program.ControlledVehicle) && TestSmooth is { } told ? told : set.Smooth;
        double3 pilot = Command(vehicle);
        double3 cmd = Assist(vehicle, fl, smooth, pilot, pitchAxis, rollAxis, yawAxis, dt);
        cmd.X = Limit(fl.Pitch, set.LimitG, set.MaxG, cmd.X, dt, upright: true);
        // The angle-of-attack limiter (AlphaGuard): on unless Rhen switches it off for this craft. Not on the
        // ground (a craft rotating for take-off or sitting on its tail wheel is not stalling), not too slow for the
        // surfaces to matter, and not while the heading hold or the autolander flies: both keep their own margin from
        // the stall (HeadingHold's stall protection, the take-off's rotation, the flare) and were tuned without this.
        {
            bool mineNow = ReferenceEquals(vehicle, Program.ControlledVehicle);
            // How much of it, and where it holds the wing, is the assist's strength (AssistLevel; Rhen, 2026-12-06: "i
            // think im going to want stall protection off by default, possibly even removed. it takes way too much
            // control away from the aircraft"; since 2026-12-08 the STALL row, AssistLevel.Protection). In MANUAL there is
            // none: that is the mode with nothing between the keys and the surfaces. A test that forces it on
            // (TestAlphaLimit) has all of it at AlphaGuard.Most, as before.
            bool forcedFull = mineNow && TestAlphaLimit == true;
            double assistLevel = vehicle.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual ? 0.0 : Math.Clamp(ProcAeroParts.Physics.AssistLevel.Protection, 0.0, 1.0);
            double strength = forcedFull ? 1.0 : ProcAeroParts.Physics.AssistLevel.Limiter(assistLevel);
            fl.Alpha.Hold = forcedFull ? null : ProcAeroParts.Physics.AssistLevel.Most(assistLevel, ProcAeroParts.Physics.AlphaGuard.Most);
            bool guard = strength > 0.0 && (mineNow && TestAlphaLimit is { } forced ? forced : set.LimitAlpha) && fl.ShareKnown && fl.Speed > 20.0 && fl.Alpha.PerStick > 1e-3
                         && WingBorne(fl)
                         && !(mineNow && (HeadingHold.Flying || AutoLand.Flying)) && !GearParts.Gear(vehicle).Any(g => g.Unit.Touching);
            bool wheels = GearParts.Gear(vehicle).Any(g => g.Unit.Touching);
            // on the take-off roll a pull is cut by the measured share alone, so that the whole elevator does not rotate
            // the craft through its stall before the wheels have left (AlphaGuard.Ground; Rhen's take-off of
            // 2026-12-06 is at AlphaGuard.Power)
            bool rolling = strength > 0.0 && wheels && fl.Speed > 20.0 && (mineNow && TestAlphaLimit is { } forcedOn ? forcedOn : set.LimitAlpha) && fl.ShareKnown
                           && fl.Alpha.PerStick > 1e-3 && !(mineNow && (HeadingHold.Flying || AutoLand.Flying));
            fl.Alpha.Power = fl.Control.X / Math.Max(fl.StallRad, 0.02);
            if (guard) cmd.X += (fl.Alpha.Limit(cmd.X, dt) - cmd.X) * strength;
            else if (rolling) cmd.X += (fl.Alpha.Ground(cmd.X, dt) - cmd.X) * strength;
            // on its wheels or too slow to fly, the stick has not moved the wing's share (AlphaGuard.Rest has the flight)
            else fl.Alpha.Rest(cmd.X, held: fl.Speed <= 20.0 || wheels);
        }
        // The same limit sideways (Rhen, 2026-11-25: "can you have the max Gs apply to yaw as well?"): a kick of
        // rudder at speed swings the nose out and the fin and body then carry the craft sideways, as hard as its wings
        // carry it upward in a pull. Worked out the same way, from the fin's lift for a swing of the nose and the
        // rudder's for its travel.
        cmd.Z = Limit(fl.Yaw, set.LimitYaw, set.MaxG, cmd.Z, dt, upright: false);
        // The sideslip limiter: the rudder is held so the sideslip stays under SlipHold of SlipLimitDeg (0.8 of 10 degrees),
        // by the angle-of-attack limiter's own working (AlphaGuard) with the sideslip in place of the wing's share.
        // Why (2026-12-05, the flights after the angle-of-attack limiter went in): with the wing held under its stall
        // the one way left into the roll was the rudder. A yaw key is a full rudder; on the Viper at 222 m/s that
        // swung the nose 37 degrees out, the swept wing rolled the craft at 130 degrees a second, and a craft rolling
        // with its nose out to the side turns that sideslip into angle of attack (26 degrees within a tenth of a
        // second, faster than any elevator), so the wing stalled and the roll fed itself at 330 degrees a second. It
        // is how a snap roll is flown. Under about 10 degrees of sideslip there is not enough to turn into a stall.
        // Off on the ground and under the heading hold and the autolander, as the other is.
        {
            bool mineNow = ReferenceEquals(vehicle, Program.ControlledVehicle);
            bool guard = (mineNow && TestSlipLimit is { } forced ? forced : set.LimitSlip) && fl.Speed > 20.0 && fl.Slip.PerStick > 1e-3
                         && WingBorne(fl)
                         && !(mineNow && (HeadingHold.Flying || AutoLand.Flying)) && !GearParts.Gear(vehicle).Any(g => g.Unit.Touching);
            // a yaw stick to the right swings the nose right of the way the craft is going, which Incidence counts as negative
            double slip = -Incidence(vehicle).Beta / (SlipLimitDeg * Math.PI / 180.0);
            fl.Slip.Hold = SlipHold; fl.Slip.Up = fl.Slip.Down = slip;
            fl.SlipGuarding = guard;
            if (guard) cmd.Z = fl.Slip.Limit(cmd.Z, dt);
            // the same for the rudder: a yaw key held to steer the take-off roll has not swung the nose out
            else fl.Slip.Rest(cmd.Z, held: fl.Speed <= 20.0 || GearParts.Gear(vehicle).Any(g => g.Unit.Touching));
            // The engine gimbals with it. The game swings them from the same yaw key by a law of its own, which knows
            // nothing of this limit, and at low speed a nozzle outweighs a fin: with the rudder held and the nozzle
            // free the Viper at 65 m/s and a tenth of its thrust went on to 33 degrees of sideslip, and with its
            // engine off it stopped at 9 (2026-12-05). Which way a gimbal's own axes lie on the craft is not known
            // here, so they are not cut one way only: while the limiter is cutting, every gimbal is drawn in to its
            // trim angle, quickly, and let out again slowly after.
            double freeTo = guard && fl.Slip.Limiting != 0 ? 0.0 : 1.0, stepNow = Math.Clamp(dt, 0.0, 0.1);
            fl.GimbalFree = freeTo < fl.GimbalFree ? Math.Max(freeTo, fl.GimbalFree - stepNow / 0.15) : Math.Min(freeTo, fl.GimbalFree + stepNow / 0.6);
            GimbalCalmHook.SetHold(vehicle.FlightComputer, (float)fl.GimbalFree);
        }
        fl.Yaw.Command = cmd.Z;
        // The roll limiter: a full stick asks for no more than the roll rate set. What a full stick WOULD give is
        // worked out above (Flight.RollFull): at speed, big ailerons on a light craft give far more than any craft
        // can take (Rhen's: 1145 degrees a second at 277 m/s in the test flight of 2026-11-25, and it broke up).
        fl.RollAuthority = 1.0;
        if (set.LimitRoll && fl.RollFull > 1e-3)
        {
            // The working-out is from the wings alone and came out a third slow on Rhen's craft (290 degrees a
            // second let through for a limit of 200). So it is corrected as it flies: rolling faster than the limit
            // with the limiter on means the craft rolls that much more readily than worked out, and that is kept.
            double most = Math.Max(10.0, set.MaxRoll) * Math.PI / 180.0, rolling = Math.Abs(fl.Rates.Y);
            if (rolling > 1.05 * most) fl.RollTrim = Math.Min(4.0, fl.RollTrim + 2.0 * (rolling / most - 1.0) * Math.Clamp(dt, 0.0, 0.1));
            fl.RollAuthority = Math.Clamp(Math.Max(10.0, set.MaxRoll) * Math.PI / 180.0 / fl.RollFull, 0.02, 1.0);
            cmd.Y = Math.Clamp(cmd.Y, -fl.RollAuthority, fl.RollAuthority);
        }
        // Roll and sideslip. A craft rolls about its own nose, not about the way it is going. With the nose up or down
        // from that way, a roll carries it out to the side: sideslip grows by the roll rate times the sine of the angle
        // of attack. At 120 degrees a second and 9 degrees that is 18 degrees of sideslip a second, more than the Viper's
        // whole rudder could hold at 97 m/s; it reached 35 degrees in two seconds, the roll then turned that sideslip
        // back into 30 degrees of angle of attack, and the wing stalled (2026-12-05, a full push, roll and yaw together).
        // So while the craft is rolling the way that swings the nose further out, and the sideslip is past what the
        // limiter holds (or will be in a third of a second), the roll command that way is cut: to nothing by 4 degrees
        // past. A roll the other way, and the stability assist's holding against a roll, are never cut.
        fl.RollForSlip = 1.0;
        if (fl.SlipGuarding)
        {
            double slip = fl.Slip.Up + fl.Slip.RateUp * 0.3, over = Math.Abs(slip) - SlipHold;
            if (over > 0.0 && cmd.Y * fl.Rates.Y > 0.0 && -fl.Rates.Y * Math.Sin(Incidence(vehicle).Alpha) * slip > 0.0)
            {
                fl.RollForSlip = Math.Clamp(1.0 - over / 0.4, 0.0, 1.0);
                cmd.Y *= fl.RollForSlip;
            }
        }
        fl.PitchCommand = cmd.X;
        fl.WingCount = ordinal + 1;
        fl.Rows.Clear();
        foreach (var (part, st, w, ord) in read)
        {
            w.Total = fl.Total;
            if (st.Moving || st.Section!.SurfaceShare > 0f)
            {
                // The torque this surface's lift gives the craft when it goes down, and which commands that serves.
                // How far it goes for each is the player's to set (FlightStore), up to the surface's own travel.
                double3 turn = double3.Cross(w.SurfacePoint - com, w.Normal);
                double size = turn.Length(), want = 0.0, travelDeg = st.Travel * 180.0 / Math.PI;
                bool forPitch = false, forRoll = false, forYaw = false;
                if (size > 1e-6)
                {
                    double p = double3.Dot(turn, pitchAxis), r = double3.Dot(turn, rollAxis), y = double3.Dot(turn, yawAxis);
                    double ap = SurfaceRoles.Answers(st.Roles, SurfaceRoles.Pitch, p, size), ar = SurfaceRoles.Answers(st.Roles, SurfaceRoles.Roll, r, size),
                           ay = SurfaceRoles.Answers(st.Roles, SurfaceRoles.Yaw, y, size);
                    forPitch = ap != 0.0; forRoll = ar != 0.0; forYaw = ay != 0.0;
                    want += cmd.X * Math.Sign(p) * ap * FlightStore.Share(set, ord, 0, travelDeg);
                    want += cmd.Y * Math.Sign(r) * ar * FlightStore.Share(set, ord, 1, travelDeg);
                    want += cmd.Z * Math.Sign(y) * ay * FlightStore.Share(set, ord, 2, travelDeg);
                }
                // Flaps and airbrake, on the wings told to be one (SurfaceRoles.Deploys): a flap the way that adds lift
                // toward the craft's top, an airbrake toward the wing's own upper side. The brake key holds the airbrake
                // out too, as it holds the wheel brakes on.
                double high = double3.Dot(w.Normal, top) >= 0.0 ? 1.0 : -1.0;
                double airbrake = Math.Max(fl.Airbrake, ReferenceEquals(vehicle, Program.ControlledVehicle) && GearKeys.BrakeKey ? 1.0 : 0.0);
                want += fl.Flap * SurfaceRoles.Deploys(st.Roles, SurfaceRoles.Flap) * high + airbrake * SurfaceRoles.Deploys(st.Roles, SurfaceRoles.Brake);
                float target = (float)Math.Clamp(want, -1.0, 1.0) * st.Travel;
                float step = SurfaceRate * (float)Math.Clamp(dt, 0.0, 0.1);
                st.Deflection += Math.Clamp(target - st.Deflection, -step, step);
                w.Steers = true;
                w.Angle = st.Deflection;
                if (st.Moving)
                {
                    // The whole wing turns: its chord line and its upper side go round the hinge with it, and the lift is
                    // worked out from where they now point. Nothing is told to WingLift about a surface.
                    double3 hinge = new double3(st.HingeAxis.X, st.HingeAxis.Y, st.HingeAxis.Z).Transform(part.Asmb2VehicleAsmb);
                    double cos = Math.Cos(st.Deflection), sin = Math.Sin(st.Deflection);
                    double3 Turned(double3 x) => x * cos + double3.Cross(hinge, x) * sin + hinge * (double3.Dot(hinge, x) * (1.0 - cos));
                    w.Normal = Turned(w.Normal);
                    w.Chord = Turned(w.Chord);
                    if (w.Slices is { } turning)
                        foreach (Slice sl in turning) { sl.Normal = Turned(sl.Normal); sl.Chord = Turned(sl.Chord); }
                    w.Deflection = 0f;
                }
                else w.Deflection = st.Deflection;
                Pose(part, st);
                // Wings of one shape (a mirror twin is the same shape turned over) standing as far along the craft and
                // as far out to its side are a pair, and set as one.
                double3 arm = w.Point - com;
                WingPanelShape plain = st.Shape! with { Mirrored = false };
                string group = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{plain.GetHashCode():X8} {double3.Dot(arm, rollAxis):F1} {Math.Abs(double3.Dot(arm, pitchAxis)):F1} {Math.Abs(double3.Dot(w.Normal, top)):F1}");
                fl.Rows.Add(new Row(ord, group, st.Shape!.Span, travelDeg, forPitch, forRoll, forYaw, st.Deflection * 180.0 / Math.PI));
            }
            (list ??= new List<Wing>()).Add(w);
        }
        if (list is not null && ReferenceEquals(vehicle, Program.ControlledVehicle))
        {
            LastSurfaces = string.Join(" ", list.Where(w => w.Steers).Select(w => $"{w.Angle * 180f / MathF.PI:+0;-0}"));
            FlightRecorder.Step(vehicle, fl, pilot, cmd, dt, com, pitchAxis, rollAxis, top);
        }
        Wing[] built = list?.ToArray() ?? Array.Empty<Wing>();
        fl.Flown = built;
        return built;
    }

    /// <summary>
    /// Turns the surface's sub-part about its hinge. The sub-part's mesh is in the part's frame (the
    /// piece's own origin was added back when it was uploaded), so a turn R about the hinge point h is
    /// the sub-part turned by R and moved by h - R h. Trailing edge down is a negative turn about the
    /// hinge axis for a plain panel and a positive one for a mirrored panel (WingPanel.Pose).
    /// </summary>
    private static void Pose(Part wing, State st)
    {
        if (st.HingeAxis == Vector3.Zero || st.Shape is null) return;
        if (!float.IsNaN(st.Posed) && MathF.Abs(st.Posed - st.Deflection) < 0.001f) return;
        st.Posed = st.Deflection;
        // An all-moving wing's whole panel turns, leading edge toward its upper side (its hinge axis is made for that sense).
        Quaternion r = Quaternion.CreateFromAxisAngle(st.HingeAxis, st.Moving ? st.Deflection : st.Shape.Mirrored ? st.Deflection : -st.Deflection);
        Vector3 move = st.HingeOrigin - Vector3.Transform(st.HingeOrigin, r);
        string piece = st.Moving ? "_Panel" : "_Surface";
        foreach (Part sub in wing.SubParts)
        {
            if (!sub.Template.Id.EndsWith(piece, StringComparison.Ordinal)) continue;
            sub.PositionParentAsmb = new double3(move.X, move.Y, move.Z);
            sub.Asmb2ParentAsmb = new doubleQuat(r.X, r.Y, r.Z, r.W);
        }
    }

    /// <summary>Worker threads, every derivative: each wing's force from the air it meets.</summary>
    public static void Apply(Wing[] wings, ref Disturbances result, double3 com, double3 airBody, double3 turnBody, double density, double soundSpeed)
    {
        double liftSum = 0.0, dragSum = 0.0, rollSum = 0.0, rollSurfaces = 0.0;
        double3 force = double3.Zero;
        double3 rollAxis = wings.Length > 0 && wings[0].Total is { } axes ? axes.Roll : double3.Zero;
        bool first = true;
        foreach (Wing w in wings)
        {
            Slice[]? slices = w.Slices;
            int count = slices?.Length ?? 1;
            for (int k = 0; k < count; k++)
            {
                WingSection section = slices is null ? w.Section : slices[k].Section;
                double3 point = slices is null ? w.Point : slices[k].Point, surfacePoint = slices is null ? w.SurfacePoint : slices[k].SurfacePoint;
                double3 normal = slices is null ? w.Normal : slices[k].Normal, chord = slices is null ? w.Chord : slices[k].Chord;
                bool report = first && k == count / 2;
                double3 arm = point - com;
                double3 v = airBody + double3.Cross(turnBody, arm) * (w.Total?.TurnEase ?? 1.0);
                // Only the flow in the section's own plane (chord and upper side) makes lift; the flow along the span does not.
                double along = double3.Dot(v, chord), up = double3.Dot(v, normal);
                double speed2 = along * along + up * up;
                if (speed2 < 1.0) continue;
                double speed = Math.Sqrt(speed2);
                float alpha = (float)Math.Atan2(-up, along);
                float mach = soundSpeed > 1.0 ? (float)(speed / soundSpeed) : 0f;
                WingLift.Coefficients c = WingLift.At(section, alpha, w.Deflection, mach);
                double q = 0.5 * density * speed2 * section.Area;
                // Drag against the flow, lift square to it toward the upper side, both in the section's plane.
                double3 flow = (chord * along + normal * up) / speed;
                double3 lift = normal * (along / speed) - chord * (up / speed);
                double3 pushed = q * (c.Lift * lift - c.Drag * flow);
                result.AddForceBody(arm, pushed);
                rollSum += double3.Dot(double3.Cross(arm, pushed), rollAxis);
                force += q * ((c.Lift + c.SurfaceLift) * lift - c.Drag * flow);
                liftSum += q * (c.Lift + c.SurfaceLift);
                dragSum += q * c.Drag;
                if (report) LastAlphaDeg = alpha * 180.0 / Math.PI;
                if (slices is not null) { slices[k].AlphaDeg = alpha * 180f / MathF.PI; slices[k].Lift = c.Lift + c.SurfaceLift; }
                if (c.SurfaceLift != 0f)
                {
                    double3 surfaceForce = q * c.SurfaceLift * lift;
                    result.AddForceBody(surfacePoint - com, surfaceForce);
                    rollSurfaces += double3.Dot(double3.Cross(surfacePoint - com, surfaceForce), rollAxis);
                }
                // The camber's pitching moment: about the span, nose down when negative.
                if (c.Moment != 0f) result.AddPureTorqueBody(double3.Cross(chord, normal) * (q * section.MeanChord * c.Moment));
            }
            first = false;
        }
        LastLift = liftSum;
        LastDrag = dragSum;
        if (wings.Length > 0 && wings[0].Total is { } total)
        {
            total.Normal = double3.Dot(force, total.Up); total.Lateral = double3.Dot(force, total.Side);
            total.RollMoment = rollSum + rollSurfaces; total.SurfaceRollMoment = rollSurfaces;
        }
    }
}
