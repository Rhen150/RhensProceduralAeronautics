using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Brutal.Numerics;
using KSA;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using ProcAeroParts.Physics;
using NVec = System.Numerics.Vector3;
using NQuat = System.Numerics.Quaternion;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The gear parts in the game (docs/parts/19_ksa_mod.md, physics phase 4). Each part
/// "ProcAeroParts_Gear_&lt;gear&gt;" is one gear and its pod; its sub-parts are the gear's pieces and the
/// pod's (parts.json, written by tools/export_ksa.py). Per part a GearRuntime (Physics/GearRuntime.cs)
/// carries the strut, tyres, brakes, steering and the door/gear sequencing; every physics step this:
///
/// - reads the ground under the gear's wheels from KSA's terrain height map (as Rhen's Airships
///   gear does: launch pads and buildings are not seen by the springs; the tyre colliders, a little
///   smaller than the tyres, meet them rigidly), the contact's velocity and the craft's up;
/// - steps the runtime and keeps the force for the forces hook (GearHooks);
/// - poses every piece: the gear from GearAssembly.Pose (retraction, the stroke as compression, wheel
///   spin, steering), the pod's door leaves about their hinges (pods.json), the shell, frame and
///   hinges fixed.
///
/// The generator's frame (X forward, Y left, Z up, metres) is the part's assembly frame.
/// Long steps (physics warp, over 0.05 s) hold the strut and leave the craft on the colliders, as
/// Airships does: a spring force held for seconds would throw it.
/// </summary>
internal static class GearParts
{
    public const string Prefix = "ProcAeroParts_Gear_";

    /// <summary>
    /// Whether a gear can fail under a blow and then carry nothing. Off (Rhen, 2026-11-25: "lets not make
    /// the gear breakable for now, we don't have a visual way to indicate that, they either get destroyed
    /// like any other part or they work just fine"). His craft's three gear had all failed in the instant it
    /// was launched at the Kilimanjaro runway, and with nothing to show it the wheels simply sank through
    /// the floor. The failure itself is still in the physics (GearRuntime, and its tests); this turns it
    /// off for every gear in the game, mends any that a stored state says was broken, and takes its
    /// check box and its Repair button out of the gear's settings (GearPanel).
    /// </summary>
    public static readonly bool CanBreak = false;
    private const double MaxSpringStepS = 0.05;

    /// <summary>A gear type: its spec, its pieces and leaves, where its wheels' axles are when it is down.</summary>
    public sealed record Type(string Short, GearAssemblySpec Spec, List<(string Key, string Piece, bool Pod)> Pieces,
        List<PodDoors.Leaf> Leaves, NVec Axle)
    {
        /// <summary>The physics in place of the one the spec gives (a gear half's twist gear, its tyre the half's size).</summary>
        public GearModel? Model { get; init; }
        /// <summary>For one of the two gear in a gear half (ModuleGear): how its pieces are posed. Null for a gear part.</summary>
        public ModuleGear.Side? Module { get; init; }
    }

    public sealed class Unit
    {
        public required GearRuntime Runtime;
        public double SpinAngle;
        public bool WantUp;
        /// <summary>Where this gear's state is kept across sessions (GearStore); empty until the gear is first seen on its craft.</summary>
        public string StoreKey = "";
        /// <summary>Whether the store holds this gear as broken (GearPanel writes it when that changes).</summary>
        public bool StoredBroken;
        /// <summary>The runtime's last output, for posing the gear on a step that does not run it in full.</summary>
        public GearRuntime.Output LastOut;
        public double3 ForceAsmb, PointAsmb;
        /// <summary>
        /// What the gear last carried along the ground's normal, N, and how far it was pressed in, m, at the
        /// last step short enough for its spring: what it goes on holding through a time warp (GearParts.Hold).
        /// </summary>
        public double HeldLoad, HeldSqueeze;
        /// <summary>Whether the last step was too long for the spring and the gear was held instead.</summary>
        public bool Holding;
        /// <summary>How far ahead of the craft's centre of mass this gear sits, along the way the gear rolls, m; and the sign its steering takes from that (+1 ahead, -1 behind, 0 level with it).</summary>
        public double Ahead;
        /// <summary>The angle this gear was last told to steer to, degrees.</summary>
        public float SteerCmdDeg;
        public float SteerSign = 1f;
        public bool Touching;
        public float LastGear = -1f, LastDoors = -1f, LastStroke = -1f, LastSteer = 99f;
        /// <summary>The same four as they were when the part's bounding box was last worked out (Pose).</summary>
        public float BoundsGear = -1f, BoundsDoors = -1f, BoundsStroke = -1f, BoundsSteer = 99f;
        /// <summary>
        /// The part's moving pieces with what places each: a piece of the gear by its name in GearAssembly.Pose, or a
        /// door leaf. Worked out once for a part (Pieces), not looked up by name for every piece on every step.
        /// </summary>
        public (Part Piece, string? Name, PodDoors.Leaf? Leaf)[]? Map;
        public Part? MapPart;
        public int MapCount;
        /// <summary>The last step's reading, for the test log: tyre bottom over the height map (m), the leg's up component, the squeeze (m).</summary>
        public double Clearance = double.NaN, LegUp = double.NaN, Squeeze = double.NaN;
    }

    public static readonly Dictionary<string, Type> Types = new();

    /// <summary>
    /// The editor's choice of which gear start retracted (KSP: a gear can be set up in the hangar), by
    /// the gear's ordinal among the craft's gear parts; set from GearPanel while the editor is open.
    /// The first craft whose gear is first seen after that takes it, over anything in the store.
    /// </summary>
    public static readonly List<bool> EditorStartUp = new();
    public static bool EditorPending;
    private static Vehicle? _editorCraft;

    /// <summary>The editor is open again: its choice goes to the next craft launched.</summary>
    public static void EditorOpened()
    {
        EditorPending = true;
        _editorCraft = null;
    }
    private static readonly ConditionalWeakTable<Part, Unit> Units = new();

    public static bool Is(Part? p) => p is { IsSubPart: false } && p.Id.StartsWith(Prefix, StringComparison.Ordinal);

    public static void Load()
    {
        string dir = Path.GetDirectoryName(typeof(GearParts).Assembly.Location)!;
        var parts = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "parts.json")))!.AsObject();
        var pods = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "pods.json")))!.AsObject();
        foreach (var (shortName, entries) in parts)
        {
            var cat = GearCatalog.Gears.FirstOrDefault(g => g.Id == "asm_" + shortName);
            if (cat.Id is null) { Log.Error($"gear {shortName}: not in the catalogue"); continue; }
            var pieces = entries!.AsArray().Select(e => ((string)e!["id"]! + "_1", (string)e["piece"]!, (bool)e["pod"]!)).ToList();
            var leaves = new List<PodDoors.Leaf>();
            if (pods[cat.Id] is JsonArray la)
                foreach (var l in la)
                {
                    NVec V(JsonNode n) => new((float)n[0]!, (float)n[1]!, (float)n[2]!);
                    leaves.Add(new PodDoors.Leaf((string)l!["name"]!, new(), V(l["a"]!), V(l["b"]!), (float)l["open_deg"]!, (float)l["sign"]!));
                }
            // The axles: the tyres' middles with the gear down and the strut fully out.
            var down = GearAssembly.Pose(cat.Spec, 0);
            var tyres = down.Where(kv => kv.Key.EndsWith("Tyre", StringComparison.Ordinal)).Select(kv => kv.Value.Position).ToList();
            var axle = tyres.Count > 0 ? tyres.Aggregate(NVec.Zero, (a, b) => a + b) / tyres.Count : NVec.Zero;
            Types[shortName] = new Type(shortName, cat.Spec, pieces, leaves, axle);
            Log.Info($"gear {shortName}: {pieces.Count} pieces, {leaves.Count} door leaves, axle at {axle}");
        }
    }

    public static Type? TypeOf(Part p) => Is(p) && Types.TryGetValue(PaintSchemes.Head(p.Id)[Prefix.Length..], out var t) ? t : null;

    public static Unit UnitOf(Part p, Type t) => Units.GetValue(p, _ => new Unit { Runtime = new GearRuntime(t.Model ?? GearModel.For(t.Spec)) });

    /// <summary>A gear half's two gear: a unit each, on the one part.</summary>
    private static readonly ConditionalWeakTable<Part, Unit[]> HalfUnits = new();

    /// <summary>
    /// Every gear a part carries, in order: one for a gear part, two for a gear half (ModuleGear), none for anything
    /// else. The order is the one the store and the editor's "start retracted" list go by.
    /// </summary>
    public static IEnumerable<(Type Type, Unit Unit)> GearOn(Part p)
    {
        if (TypeOf(p) is { } t) { yield return (t, UnitOf(p, t)); yield break; }
        if (ModuleGear.SidesOf(p) is not { } sides) yield break;
        Unit[] units = HalfUnits.GetValue(p, _ => sides.Select(s => new Unit { Runtime = new GearRuntime(s.Model ?? GearModel.For(s.Spec)) }).ToArray());
        for (int k = 0; k < sides.Length; k++) yield return (sides[k], units[k]);
    }

    /// <summary>
    /// A craft's gear as last worked out, with the parts and the craft's name it was worked out from. Gear() is asked
    /// about ten times in every physics step (the gear's own step, the wings, the holds, the drag, the panels), and
    /// each time it walked every part of the craft, made a small object for each and a text key for each gear. A mod
    /// aircraft in flight handed out 60 kB of memory a frame in this step (measured 2026-12-07 with the bridge's
    /// "profile" command; Rhen: "i need to make sure nothing in my mods will cause problems for other people's
    /// potato computers"). A gear's kind hangs on its part's id alone, so the answer holds for as long as the craft
    /// has the same parts under the same name. The entry is never changed once made, only replaced, so a reader on
    /// another thread sees a whole one.
    /// </summary>
    private sealed record Known(string VehicleId, Part[] Parts, List<(Part, Type, Unit)> Gear);
    private static readonly ConditionalWeakTable<Vehicle, Known> KnownGear = new();

    public static IEnumerable<(Part Part, Type Type, Unit Unit)> Gear(Vehicle vehicle)
    {
        ReadOnlySpan<Part> parts = vehicle.Parts.Parts;
        // Not while the editor's "start retracted" choice waits for its craft: that is settled below, on a full pass.
        if (!EditorPending && KnownGear.TryGetValue(vehicle, out Known? known) && known.VehicleId == vehicle.Id && known.Parts.Length == parts.Length)
        {
            bool same = true;
            for (int i = 0; i < parts.Length && same; i++) same = ReferenceEquals(known.Parts[i], parts[i]);
            if (same) return known.Gear;
        }
        var list = new List<(Part, Type, Unit)>();
        for (int i = 0; i < parts.Length; i++)
            foreach (var (t, unit) in GearOn(parts[i]))
            {
                // First sight of this gear on its craft: its saved state, if any (the in-game test
                // starts every gear down at design values, whatever was saved).
                string key = GearStore.Key(vehicle.Id, list.Count);
                if (unit.StoreKey != key)
                {
                    bool fresh = unit.StoreKey.Length == 0;
                    unit.StoreKey = key;
                    if (fresh && !GearScenario.Running)
                    {
                        if (EditorPending && (_editorCraft is null || ReferenceEquals(_editorCraft, vehicle)))
                        {
                            _editorCraft = vehicle;
                            bool up = list.Count < EditorStartUp.Count && EditorStartUp[list.Count];
                            unit.WantUp = up;
                            unit.Runtime.Sequencer.Snap(up);
                            GearStore.Remember(key, unit);
                        }
                        else GearStore.Restore(key, unit);
                    }
                }
                list.Add((parts[i], t, unit));
            }
        // The editor's choice is spent once its craft has been through here: a craft loaded from a
        // save later in the session takes its stored state, not the editor's.
        if (EditorPending && ReferenceEquals(_editorCraft, vehicle)) EditorPending = false;
        KnownGear.AddOrUpdate(vehicle, new Known(vehicle.Id, parts.ToArray(), list));
        return list;
    }

    /// <summary>
    /// The way the craft's gear rolls (its nose) and the way their legs point (its top), summed over the gear, not
    /// made unit: what WingFlight takes the plane's axes from and the steering its fore and aft from.
    ///
    /// A gear half (ModuleGear) is left out of the nose when the craft has any other gear. A half slots into its frame
    /// either way round, and Rhen's SimplePassenger_001 had its half facing aft: its two wheels outvoted the nose
    /// gear, the mod took the tail for the nose, and pitch and roll worked backwards ("i think the controls are
    /// flipped", 2026-12-01). With only halves aboard, each counts the way that agrees with the craft's control part
    /// (whose +X is its nose, HelmHook), or with the first half when there is none.
    /// </summary>
    public static (double3 Nose, double3 Top) NoseAndTop(Vehicle vehicle)
    {
        double3 nose = double3.Zero, halves = double3.Zero, top = double3.Zero;
        double3? lead = vehicle.ControlPart is { } cp ? double3.UnitX.Transform(cp.Asmb2VehicleAsmb) : null;
        foreach (var (part, type, _) in Gear(vehicle))
        {
            double3 x = double3.UnitX.Transform(part.Asmb2VehicleAsmb);
            top += double3.UnitZ.Transform(part.Asmb2VehicleAsmb);
            if (type.Module is null) { nose += x; continue; }
            lead ??= x;
            halves += double3.Dot(x, lead.Value) < 0.0 ? -x : x;
        }
        return (nose.Length() > 1e-3 ? nose : halves, top);
    }

    /// <summary>One physics step for every gear part aboard: forces kept on each unit, pieces posed.</summary>
    /// <param name="drive">The taxi motors' command, -1 (astern) to 1 (toward the craft's nose), for every gear down (GearRuntime.TaxiPull).</param>
    public static List<(double3 PointAsmb, double3 ForceAsmb)> Step(Vehicle vehicle, double dt, bool brake, float steerCmdDeg, float drive = 0f)
    {
        using var perfZone = Perf.Zone(Perf.GearStep);
        var contacts = new List<(double3, double3)>();
        bool springs = dt > 0.0 && dt <= MaxSpringStepS;
        var gear = (List<(Part Part, Type Type, Unit Unit)>)Gear(vehicle);
        // Each gear down carries an even share of the craft (for the runtime's per-step limit and damping).
        int down = 0;
        foreach (var g in gear) if (g.Unit.Runtime.Sequencer.Gear <= 0f) down++;
        down = Math.Max(1, down);
        float share = (float)(vehicle.TotalMass / down);
        // Steering by where a gear sits (Rhen, 2026-11-23: "the back gear should have inverted
        // steering"): a gear ahead of the centre of mass turns with the command, one behind it turns
        // the other way by the same amount, so both swing the craft the same way; one level with it
        // (within 5 % of the gear's fore and aft spread) does not steer. The two gear of a mirrored
        // pair sit the same distance fore or aft, so they always get the same angle and stay parallel.
        //
        // KSP's own rule was tried first (ModuleWheelSteering.findTurnCenter: every wheel's axle aimed
        // at one turn centre). It gives the inner wheel of a pair a larger angle than the outer, 44
        // against 25 degrees on Rhen's craft at a 30 degree command, and he rejected it the same
        // day: "turning around the common center causes the wheels to splay apart where they can't
        // roll forward".
        double3 roll = NoseAndTop(vehicle).Nose;
        roll = roll.Length() > 1e-3 ? roll.Normalized() : double3.UnitX;
        double span = 0.0;
        foreach (var (part, _, unit) in gear)
        {
            unit.Ahead = double3.Dot(part.PositionVehicleAsmb - vehicle.CenterOfMassAsmb, roll);
            span = Math.Max(span, Math.Abs(unit.Ahead));
        }
        // Which gear brake. Every gear can (BrakeModel). The one left out is a gear drawn without brakes that is the
        // craft's foremost of three or more and ahead of its centre of mass: its steering nose wheel. The same kind of
        // gear used further back, as a craft's main gear, brakes like any other.
        double foremost = gear.Count > 0 ? double.MinValue : 0.0;
        foreach (var g in gear) foremost = Math.Max(foremost, g.Unit.Ahead);
        // Gear behind the centre of mass that can steer turns the other way to the nose wheel, for a tight turn on the
        // apron. Only at a crawl: in full under 10 m/s, not at all over 25. The spaceplane's main gear is the steering
        // kind; at its first automatic landing (2026-11-26, 129 m/s) the main wheels steered against the nose wheel
        // and the craft went round on the runway (owner: "something about the landing gear that caused it to veer").
        float rearSteer = (float)Math.Clamp((25.0 - vehicle.GetSurfaceSpeed()) / 15.0, 0.0, 1.0);
        foreach (var (part, type, unit) in gear)
        {
            bool noseWheel = unit.Runtime.Model.Brake is { Fitted: false } && gear.Count >= 3 && unit.Ahead > 0.0 && unit.Ahead >= foremost - 1e-6;
            bool brakeThis = brake && !noseWheel;
            unit.SteerSign = Math.Abs(unit.Ahead) < 0.05 * span ? 0f : unit.Ahead > 0.0 ? 1f : -rearSteer;
            unit.SteerCmdDeg = steerCmdDeg * unit.SteerSign;
            unit.Touching = false;
            unit.ForceAsmb = double3.Zero;
            if (!CanBreak)
            {
                unit.Runtime.Tuning.Breakable = false;
                if (unit.Runtime.Broken) { unit.Runtime.Repair(); unit.StoredBroken = false; }
            }
            var c = springs ? ContactOf(vehicle, part, type, unit) with { MassShare = share } : default;
            // A step too long for the spring, which is what a time warp of 4x and up gives: a gear down and on
            // the ground is held where it stands (Hold), not let go.
            if (!springs && dt > 0.0 && Hold(vehicle, part, type, unit, share, dt, brakeThis, contacts)) { Pose(part, type, unit, unit.LastOut); continue; }
            unit.Holding = false;
            // The taxi motors drive toward the craft's nose, whichever way this part's own forward points (a gear
            // fitted back to front must not pull against the others).
            float driveThis = drive == 0f || !springs ? 0f : drive * (c.Forward.X * roll.X + c.Forward.Y * roll.Y + c.Forward.Z * roll.Z >= 0.0 ? 1f : -1f);
            GearRuntime.Output o;
            using (Perf.Zone(Perf.GearSpring))
                o = unit.Runtime.Step((float)Math.Max(dt, 1e-4), c, unit.WantUp, brakeThis ? 1f : 0f, unit.SteerCmdDeg, driveThis);
            unit.LastOut = o;
            if (springs && o.Force != NVec.Zero)
            {
                unit.ForceAsmb = new double3(o.Force.X, o.Force.Y, o.Force.Z);
                unit.Touching = true;
                contacts.Add((unit.PointAsmb, unit.ForceAsmb));
                unit.HeldLoad = Math.Max(0.0, o.Force.X * c.Normal.X + o.Force.Y * c.Normal.Y + o.Force.Z * c.Normal.Z);
                unit.HeldSqueeze = c.Squeeze;
            }
            else if (springs) { unit.HeldLoad = 0.0; unit.HeldSqueeze = 0.0; }
            unit.SpinAngle = (unit.SpinAngle + o.Spin * dt) % (2.0 * Math.PI);
            Pose(part, type, unit, o);
        }
        return contacts;
    }

    /// <summary>What the runtime needs: the squeeze along the strut, directions and the contact's velocity, in vehicle assembly axes.</summary>
    /// <summary>Where along the rolling direction the ground is read under a tyre, as shares of its radius (the bottom itself besides).</summary>
    private static readonly double[] TyreSamples = { -0.8, -0.45, 0.45, 0.8 };

    /// <summary>
    /// A gear on the ground through a step too long for its spring. Returns false if the gear is not down
    /// and on the ground, and then nothing is done.
    ///
    /// The spring and damper are worked out step by step and go unstable when a step is long, so past
    /// MaxSpringStepS (0.05 s) they used to be switched off. A time warp of 4x at 60 frames a second is a
    /// step of 0.067 s, and 10x one of 0.17 s: at those the gear carried nothing, the craft sank through
    /// the runway, and when the warp came back down the springs found their wheels deep in the ground
    /// and hit back with everything they had. That broke all three gear of Rhen's craft (2026-11-25:
    /// "they broke beause it was night time and i had to use time warp, once moving through the 10x ->
    /// 4x speeds etc. it broken").
    ///
    /// Held, a gear pushes with what it last carried on a short step (HeldLoad; the craft's share of its
    /// weight if it never had one), corrected so that it stays pressed in as far as it then was
    /// (HeldSqueeze). The correction is made on speed, not on a spring: the push that would bring the
    /// wheel's up and down speed, over this one step, to the speed that takes a fifth of its error in
    /// height out, for half the craft's share of mass. That cannot run away however long the step is.
    /// Along the ground it resists slipping sideways, and rolling too with the brake on, within the
    /// tyre's grip. The strut's own state is kept as it was (the runtime is stepped a thousandth of a
    /// second on the ground it had), so the spring takes over again without a jolt when the warp ends.
    /// </summary>
    private static bool Hold(Vehicle vehicle, Part part, Type type, Unit unit, float share, double dt, bool brake, List<(double3, double3)> contacts)
    {
        if (unit.Runtime.Sequencer.Gear > 0f) return false;
        GearRuntime.Contact w = ContactOf(vehicle, part, type, unit);
        if (!(w.Squeeze > 0f)) return false;
        if (!unit.Holding || unit.HeldSqueeze <= 0.0) { if (unit.HeldSqueeze <= 0.0) unit.HeldSqueeze = w.Squeeze; unit.Holding = true; }
        var n = new double3(w.Normal.X, w.Normal.Y, w.Normal.Z);
        var v = new double3(w.ContactVelocity.X, w.ContactVelocity.Y, w.ContactVelocity.Z);
        var fwd = new double3(w.Forward.X, w.Forward.Y, w.Forward.Z);
        double vn = double3.Dot(v, n);
        double want = (w.Squeeze - unit.HeldSqueeze) * 0.2 / dt;          // the speed upward that takes a fifth of the error out in this step
        double weight = share * 9.81;
        double fn = Math.Clamp((unit.HeldLoad > 0.0 ? unit.HeldLoad : weight) + 0.5 * share * (want - vn) / dt, 0.0, 6.0 * weight);
        double3 slip = v - n * vn;
        if (!brake) slip -= fwd * double3.Dot(slip, fwd);                 // free to roll
        double3 ft = slip * (-0.3 * share / dt);
        double grip = 0.8 * fn;
        if (ft.Length() > grip && ft.Length() > 1e-9) ft *= grip / ft.Length();
        unit.ForceAsmb = n * fn + ft;
        unit.Touching = fn > 0.0;
        if (unit.Touching) contacts.Add((unit.PointAsmb, unit.ForceAsmb));
        // the strut as it stood: the same ground, at rest, for a thousandth of a second
        unit.LastOut = unit.Runtime.Step(1e-3f, w with { Squeeze = (float)unit.HeldSqueeze, ContactVelocity = NVec.Zero, MassShare = share }, unit.WantUp, brake ? 1f : 0f, unit.SteerCmdDeg);
        return true;
    }

    private static GearRuntime.Contact ContactOf(Vehicle vehicle, Part part, Type type, Unit unit)
    {
        using var perfZone = Perf.Zone(Perf.GearContact);
        if (vehicle.Orbit.Parent is not Celestial body) return default;
        float r = unit.Runtime.Model.Tyre.Radius;
        // The tyre's bottom with the strut fully out, in the part's frame, then the vehicle's.
        var bottomPart = new double3(type.Axle.X, type.Axle.Y, type.Axle.Z - r);
        double3 bottom = bottomPart.Transform(part.Asmb2VehicleAsmb) + part.PositionVehicleAsmb;
        unit.PointAsmb = bottom;
        doubleQuat toCci = doubleQuat.Concatenate(vehicle.Body2Cce, body.GetCci2Cce().Inverse());
        double3 cci = vehicle.Orbit.StateVectors.PositionCci + (bottom - vehicle.CenterOfMassAsmb).Transform(toCci);
        doubleQuat cci2Ccf = body.GetCci2Ccf();
        // How far a point is over the ground: the terrain, or over a launch pad its own collision
        // pieces where one is under the point (the only structures KSA gives collision are launch
        // pads). Not a flat deck across the pad's whole footprint: see PadSurface.
        // The ray starts as far over the tyre's bottom as this gear can be pressed in: its strut's
        // stroke and its tyre's radius. Under the bottom itself a ray that starts inside a piece means
        // the wheel is that deep in it; at the fore and aft points it means a wall ahead.
        double lift = Math.Max(0.6, unit.Runtime.Model.Oleo.Stroke + r);
        double Over(double3 p, bool bottom)
        {
            double c = p.Length() - (body.MeanRadius + body.GetTerrainHeightFromDirCci(p.Normalized()));
            double3 ccf = p.Transform(cci2Ccf);
            double? onPad = PadSurface.Clearance(body, ccf, lift, insideIsGround: bottom);
            // Nothing found under the tyre's bottom, yet a pad's surface a little way above it: the wheel
            // is under the deck, deeper than its own travel and through the slab's thickness (a hard
            // drop). It is fully pressed in, not standing on the ground 40 m below (Rhen, 2026-11-23:
            // "the wheels fell through the floor").
            if (bottom && onPad is null && PadSurface.Clearance(body, ccf, lift + 4.0, insideIsGround: true) is { } under && under < 0.0) onPad = -lift;
            return onPad is { } pad && pad < c ? pad : c;
        }
        // The tyre is round: a bump ahead of the axle touches the tyre's curve before the bottom
        // reaches it, and lifts the wheel a little at a time (Rhen, 2026-11-23: wheels stopped and
        // broken by tiny bumps on the launch pad). So the ground is read at five places along the
        // rolling direction, out to 0.8 of the radius either way, and each is compared with the
        // tyre's surface there, which is higher than the bottom by r - sqrt(r2 - x2). The closest
        // approach is the clearance. A step then comes on over the distance the wheel rolls onto it,
        // not in one physics step.
        double steerNow = unit.Runtime.SteerAngleDeg * Math.PI / 180.0;
        double3 rollCci = new double3(Math.Cos(steerNow), Math.Sin(steerNow), 0.0).Transform(part.Asmb2VehicleAsmb).Transform(toCci);
        double clearance = Over(cci, bottom: true);
        foreach (double share in TyreSamples)
        {
            double x = share * r;
            double there = Over(cci + rollCci * x, bottom: false) + (r - Math.Sqrt(r * r - x * x));
            if (there < clearance) clearance = there;
        }
        doubleQuat toBody = toCci.Inverse();
        double3 upBody = cci.Normalized().Transform(toBody);
        double3 legBody = double3.UnitZ.Transform(part.Asmb2VehicleAsmb);
        double legUp = double3.Dot(legBody, upBody);
        unit.Clearance = clearance;
        unit.LegUp = legUp;
        if (legUp < 0.2) { unit.Squeeze = double.NaN; return default; }   // the gear is not pointing at the ground
        double squeeze = -clearance / legUp;
        unit.Squeeze = squeeze;
        // Forward: the part's +X turned by the steering about its leg.
        double steer = unit.Runtime.SteerAngleDeg * Math.PI / 180.0;
        double3 fwdPart = new(Math.Cos(steer), Math.Sin(steer), 0.0);
        double3 fwd = fwdPart.Transform(part.Asmb2VehicleAsmb);
        double3 vel = vehicle.GetSurfaceVelocityCci().Transform(toBody) + double3.Cross(vehicle.BodyRates, bottom - vehicle.CenterOfMassAsmb);
        static NVec N(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
        return new GearRuntime.Contact((float)squeeze, N(fwd), N(upBody), N(vel));
    }

    private static readonly Dictionary<Celestial, List<(double3 DirCcf, double Footprint, double Deck)>> Pads = new();

    /// <summary>
    /// The launch pad deck's distance from the body's centre under a direction, or null away from any
    /// pad. KSA 2026.11: of everything standing on the ground only launch pads have collision
    /// (LandmarkReference.IsLaunchPad, a StaticObject placed GroundOffset over the terrain at its
    /// middle, ConstraintSim.UpdateStaticObjectCollider), and the game's own spawn code takes the deck
    /// as GroundOffset + SurfaceHeight anywhere inside FootprintRadius
    /// (Vehicle.GetLaunchPadHeightAtDirCcf). The same here, so a craft on a pad rides its springs.
    /// </summary>
    private static double? PadDeck(Celestial body, double3 dirCcf)
    {
        if (!Pads.TryGetValue(body, out var pads))
        {
            pads = new();
            if (body.BodyTemplate is { } template)
                foreach (LocationReference location in template.Locations)
                    if (location is LandmarkReference { IsLaunchPad: true } pad && pad.GetStaticObject() is { } obj)
                        pads.Add((pad.ForwardCcf, obj.FootprintRadius,
                            body.MeanRadius + body.GetTerrainHeightFromDirCcf(pad.ForwardCcf) + obj.GroundOffset + obj.SurfaceHeight));
            Pads[body] = pads;
            Log.Info($"{pads.Count} launch pads with a deck on {body.Id}");
        }
        foreach (var (dir, footprint, deck) in pads)
            if ((dir - dirCcf).Length() * body.MeanRadius < footprint) return deck;
        return null;
    }

    private static void Pose(Part part, Type type, Unit unit, GearRuntime.Output o)
    {
        // Only re-pose when something visible moved.
        float stroke = unit.Runtime.Compression;
        // A wheel turning slower than a fiftieth of a radian a second (8 mm/s at the tread of a 0.4 m tyre) is not
        // seen to turn. A craft standing still never reads exactly nought, and was posed again on every step.
        bool moved = Math.Abs(o.Gear - unit.LastGear) > 1e-4f || Math.Abs(o.Doors - unit.LastDoors) > 1e-4f ||
                     Math.Abs(stroke - unit.LastStroke) > 1e-3f || Math.Abs(o.SteerAngleDeg - unit.LastSteer) > 0.05f || Math.Abs(o.Spin) > 0.02f;
        if (!moved) return;
        using var perfZone = Perf.Zone(Perf.GearPose);
        unit.LastGear = o.Gear; unit.LastDoors = o.Doors; unit.LastStroke = stroke; unit.LastSteer = o.SteerAngleDeg;
        // The part's bounding box only when its outline changed: the gear or the doors moved at all, the strut by a
        // twentieth of its stroke, the steering by two degrees. Not for a turning wheel. The game works the box out
        // from every vertex of every piece (Part.ComputeSubPartBoundingBox), twice, and a gear has tens of thousands:
        // 0.47 ms a gear. With that on every step, a jet standing or rolling on three gear cost 1.4 ms of every
        // frame on a fast desktop (measured 2026-12-07; Rhen: "i need to make sure nothing in my mods will
        // cause problems for other people's potato computers"). The box is used for the editor, the crew portraits
        // and effects, none of which needs a rolling wheel's last centimetre.
        bool reshaped = Math.Abs(o.Gear - unit.BoundsGear) > 1e-4f || Math.Abs(o.Doors - unit.BoundsDoors) > 1e-4f ||
                        Math.Abs(stroke - unit.BoundsStroke) > 0.05f || Math.Abs(o.SteerAngleDeg - unit.BoundsSteer) > 2f;
        if (reshaped) { unit.BoundsGear = o.Gear; unit.BoundsDoors = o.Doors; unit.BoundsStroke = stroke; unit.BoundsSteer = o.SteerAngleDeg; }
        if (type.Module is { } half)
        {
            // A gear half's gear (ModuleGear): its pieces from the builder's fold, its door leaves about their hinges.
            // Only this side's pieces; the half's other gear poses its own.
            foreach (Part piece in part.SubParts)
            {
                PiecePose hp;
                if (half.Fold.TryGetValue(piece.Id, out var steps)) hp = ModuleGear.GearPose(steps, o.Gear);
                else if (half.Doors.TryGetValue(piece.Id, out var door)) hp = half.DoorPose(door, o.Doors);
                else continue;
                piece.PositionParentAsmb = new double3(hp.Position.X, hp.Position.Y, hp.Position.Z);
                piece.Asmb2ParentAsmb = new doubleQuat(hp.Rotation.X, hp.Rotation.Y, hp.Rotation.Z, hp.Rotation.W);
            }
            if (reshaped) part.UpdateBounds();
            return;
        }
        var gear = GearAssembly.Pose(type.Spec, o.Gear, stroke, unit.SpinAngle, o.SteerAngleDeg);
        foreach (var (piece, name, leaf) in Pieces(part, type, unit))
        {
            PiecePose pp;
            if (leaf is not null) pp = leaf.Pose(o.Doors);
            else if (!gear.TryGetValue(name!, out pp)) continue;
            piece.PositionParentAsmb = new double3(pp.Position.X, pp.Position.Y, pp.Position.Z);
            piece.Asmb2ParentAsmb = new doubleQuat(pp.Rotation.X, pp.Rotation.Y, pp.Rotation.Z, pp.Rotation.W);
            foreach (ColliderModule c in piece.Modules.Get<ColliderModule>()) c.NeedsColliderUpdate = true;
        }
        if (reshaped) part.UpdateBounds();
    }

    /// <summary>The part's pieces that move, each with what places it (Unit.Map). The fairing's shell, frame and hinges are fixed and left out.</summary>
    private static (Part Piece, string? Name, PodDoors.Leaf? Leaf)[] Pieces(Part part, Type type, Unit unit)
    {
        ReadOnlySpan<Part> subs = part.SubParts;
        if (unit.Map is { } known && ReferenceEquals(unit.MapPart, part) && unit.MapCount == subs.Length) return known;
        var map = new List<(Part, string?, PodDoors.Leaf?)>();
        foreach (Part piece in subs)
        {
            var info = type.Pieces.FirstOrDefault(q => q.Key == piece.Id);
            if (info.Key is null) continue;
            if (!info.Pod) { map.Add((piece, info.Piece, null)); continue; }
            // A fairing baked into two sheets has two meshes a door: "PodDoor0" and "PodDoor0_in".
            string leafName = info.Piece.EndsWith("_in", StringComparison.Ordinal) ? info.Piece[..^3] : info.Piece;
            if (type.Leaves.FirstOrDefault(l => l.Name == leafName) is { } leaf) map.Add((piece, null, leaf));
        }
        unit.MapPart = part; unit.MapCount = subs.Length;
        return unit.Map = map.ToArray();
    }

    /// <summary>Gear up or down for every gear part aboard.</summary>
    /// <summary>
    /// For the in-game test: the pad decks found on the craft's body. Good when there is at least one
    /// and the first pad's deck, asked for at the pad's own middle, is a sane height over the terrain.
    /// </summary>
    public static (bool Ok, string Text) PadCheck(Vehicle vehicle)
    {
        if (vehicle.Orbit.Parent is not Celestial body) return (false, "the craft has no body");
        double3 dir = vehicle.Orbit.StateVectors.PositionCci.Normalized().Transform(body.GetCci2Ccf());
        double? under = PadDeck(body, dir);
        var pads = Pads[body];
        if (pads.Count == 0) return (false, $"no launch pads found on {body.Id}");
        var first = pads[0];
        double terrain = body.MeanRadius + body.GetTerrainHeightFromDirCcf(first.DirCcf);
        double? deck = PadDeck(body, first.DirCcf);
        bool ok = deck is { } d && d - terrain > 0.0 && d - terrain < 200.0;
        string here = under is { } u
            ? $"the craft is over a pad, deck {u - (body.MeanRadius + body.GetTerrainHeightFromDirCcf(dir)):F2} m over the terrain"
            : "the craft is not over a pad";
        return (ok, $"{pads.Count} pads on {body.Id}; first pad's deck {(deck is { } dd ? $"{dd - terrain:F2}" : "none")} m over its terrain, footprint {first.Footprint:F1} m; {here}");
    }

    /// <summary>For the in-game test: every launch pad on a body: latitude and longitude in degrees, footprint radius and the deck's height over the terrain at its middle, m.</summary>
    public static List<(double Lat, double Lon, double Footprint, double DeckOverTerrain)> PadList(Celestial body)
    {
        PadDeck(body, double3.UnitX);
        var list = new List<(double, double, double, double)>();
        foreach (var (dir, footprint, deck) in Pads[body])
            list.Add((Math.Asin(dir.Z) * 180.0 / Math.PI, Math.Atan2(dir.Y, dir.X) * 180.0 / Math.PI, footprint,
                deck - (body.MeanRadius + body.GetTerrainHeightFromDirCcf(dir))));
        return list;
    }

    /// <summary>How far down from the craft's middle DeckUnder looks for a pad surface, m. Over this height the terrain decides, which is close enough for the heading hold's 150 m floor.</summary>
    private const double DeckLook = 600.0;

    /// <summary>
    /// The height over the terrain of the pad surface straight under the craft's middle, or null with none under it.
    /// Used by the heading hold's height floor and the in-game test's heights.
    ///
    /// The first version used PadDeck: one flat deck anywhere inside a circle of FootprintRadius round the pad's
    /// middle. The Kilimanjaro runway is a pad whose deck stands about 80 m over the valley, and it is far longer
    /// than that circle, so past the first few hundred metres of the take-off run the deck was "none", and a craft
    /// rolling on the runway read as 87 m up (2026-11-30). Now a ray is dropped from the craft's middle on the pad's
    /// real collision shape (PadSurface.Clearance, the same shape the wheels meet), so the whole runway counts, and
    /// open ground inside a pad's circle does not.
    /// </summary>
    public static double? DeckUnder(Vehicle vehicle)
    {
        if (vehicle.Orbit.Parent is not Celestial body) return null;
        double3 cci = vehicle.Orbit.StateVectors.PositionCci;
        double3 ccf = cci.Transform(body.GetCci2Ccf());
        double3 dir = ccf.Normalized();
        double overTerrain = ccf.Length() - (body.MeanRadius + body.GetTerrainHeightFromDirCcf(dir));
        // From 1 m over the middle, so a middle that sits low among the deck's pieces still finds the deck.
        if (PadSurface.Clearance(body, ccf, lift: 1.0, insideIsGround: false, depth: DeckLook) is not { } over) return null;
        double deck = overTerrain - over;
        return deck > 0.0 ? deck : null;
    }

    public static void Set(Vehicle vehicle, bool up)
    {
        foreach (var (_, _, unit) in Gear(vehicle))
        {
            unit.WantUp = up;
            if (!GearScenario.Running) GearStore.Remember(unit.StoreKey, unit);
        }
    }

    public static bool AnyUp(Vehicle vehicle) => Gear(vehicle).Any(g => g.Unit.WantUp);

    /// <summary>
    /// For other mods. Whether a craft has landing gear and every one is up and stowed. The LaunchCatapult mod
    /// reads this BY NAME (its Lie.cs) to seat a craft on its pods and body, not on wheels that are not down
    /// (Rhen, 2026-11-25: "can you make sure the closed landing gear put the vehicle as close as possible to the
    /// launch catapult"). Keep the name and the signature.
    /// </summary>
    public static bool AllStowed(Vehicle vehicle)
    {
        bool any = false;
        foreach (var (_, _, unit) in Gear(vehicle))
        {
            if (unit.Runtime.Sequencer.Gear < 1f) return false;
            any = true;
        }
        return any;
    }

    /// <summary>For other mods, as AllStowed: in the vehicle editor, whether the craft has gear and every one is set to start retracted.</summary>
    public static bool EditorAllStowed() => EditorStartUp.Count > 0 && EditorStartUp.All(up => up);
}
