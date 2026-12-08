using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;
using NVec = System.Numerics.Vector3;
using NQuat = System.Numerics.Quaternion;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The jet engines in the game: parts "ProcAeroParts_Jet_&lt;kind&gt;" (tools/gen_jet_xml.py), built in
/// Blender by blender/build_jet_engine.py and exported with their rig by blender/export_jet_engine.py.
///
/// KSA's mesh files hold no animation, so every piece of a nozzle that moves is its own sub-part, and
/// this moves them. jets.json carries each engine's rig as a tree of nodes (see the export script's
/// header for the fields): a node sits in its parent's frame, and may also turn about its own Y or
/// slide along its parent's X by a + b u + c u u for one of three controls, swivel with the gimbal,
/// or be a strut that points at another node. Each physics step, on the main thread:
///
///   - the engine's throttle is read from its nozzle (the game's own, so its spool-up is the game's);
///   - the air it is in is read for the thrust model (JetModel), and kept where the worker threads'
///     hook (JetNozzleHook) can read it;
///   - the controls are moved toward what the engine is doing: "open" with the afterburner,
///     "supersonic" past Mach 1 (the large engine's ejector), "rocket" when the dual-mode engine has
///     gone over to its oxygen;
///   - the gimbal's angles are read from the game's own gimbal, which steers the thrust but turns
///     only meshes of the PartModelDynamic kind, which these are not;
///   - the tree is worked down and every sub-part given its place, as the gear's pieces are
///     (Part.PositionParentAsmb, Part.Asmb2ParentAsmb);
///   - each nozzle is given the plume for what it is doing.
///
/// The generator's frame (X forward, Z up, metres, the casing's front face at x = 0) is the part's.
/// </summary>
internal static class JetParts
{
    public const string Prefix = "ProcAeroParts_Jet_";
    private static readonly Dictionary<string, string> KindOf = new()
    {
        ["ProcAeroParts_Jet_Turbojet"] = "turbojet", ["ProcAeroParts_Jet_Turbofan"] = "turbofan",
        ["ProcAeroParts_Jet_Combined"] = "combined", ["ProcAeroParts_Jet_Large"] = "bigjet",
        ["ProcAeroParts_Jet_CombinedSmall"] = "combined_small", ["ProcAeroParts_Jet_CombinedLarge"] = "combined_large",
        ["ProcAeroParts_Jet_Hybrid"] = "hybrid", ["ProcAeroParts_Jet_HybridSmall"] = "hybrid_small", ["ProcAeroParts_Jet_HybridLarge"] = "hybrid_large",
        ["ProcAeroParts_Jet_HybridHuge"] = "hybrid_huge", ["ProcAeroParts_Jet_CombinedHuge"] = "combined_huge", ["ProcAeroParts_Jet_Large3m"] = "bigjet_huge",
        // every family at every size (blender/export_jet_engine.py, SIZED)
        ["ProcAeroParts_Jet_TurbojetSmall"] = "turbojet_small", ["ProcAeroParts_Jet_TurbojetLarge"] = "turbojet_large", ["ProcAeroParts_Jet_TurbojetHuge"] = "turbojet_huge",
        ["ProcAeroParts_Jet_TurbofanSmall"] = "turbofan_small", ["ProcAeroParts_Jet_TurbofanLarge"] = "turbofan_large", ["ProcAeroParts_Jet_TurbofanHuge"] = "turbofan_huge",
        ["ProcAeroParts_Jet_Large05m"] = "bigjet_small", ["ProcAeroParts_Jet_Large1m"] = "bigjet_mid",
    };
    /// <summary>The id of every jet engine part, for the test that looks each up in the game's library.</summary>
    public static IEnumerable<string> PartIds => KindOf.Keys;
    /// <summary>How fast the hybrid's flaps open and shut, per second: as quick as its motor.</summary>
    private const double QuickRate = 6.0;
    private static readonly string[] Controls = { "open", "supersonic", "rocket" };
    /// <summary>How fast each control may move, per second: the nozzle, the ejector, the shutters.</summary>
    private static readonly double[] ControlRate = { 1.6, 0.5, 0.9 };

    public sealed class Node
    {
        public string Key = "";
        public string? Sub;
        public int Parent = -1;
        public NVec Pos;
        public NQuat Rot = NQuat.Identity;
        /// <summary>0 none, 1 turns about its own Y, 2 slides along its parent's X.</summary>
        public int Drive;
        public int Control;
        public double A, B, C;
        /// <summary>0 none, 1 yaw (about its own Z), 2 pitch (about its own Y).</summary>
        public int Swivel;
        public int AimAt = -1;
        public bool Slide;
        public float Rest;
    }

    /// <param name="Dual">A dual-mode engine: air, and its own oxygen where there is none.</param>
    /// <param name="Bells">How many nozzles share its thrust.</param>
    /// <param name="Electric">The electric side of an engine that has one (the hybrid), or null.</param>
    /// <param name="Variants">For an electric engine: its spec with no power, with power, and with power and boost (index 0, 1, 3), and for its motor alone in any gas (4: JetModel.MotorAlone).</param>
    /// <param name="Face">The engine's face area, m2: the air intake it wants at full thrust (JetModel.AirDemand).</param>
    public sealed record Type(string Kind, Node[] Nodes, JetModel.Spec Spec, Dictionary<string, int> BySub, bool Dual, int Bells, JetModel.Electric? Electric, JetModel.Spec[] Variants, double Face);

    /// <summary>One engine on one craft. The fields under "for the workers" are written on the main thread and read on the physics workers.</summary>
    public sealed class Unit
    {
        public readonly double[] Value = new double[3];
        public readonly double[] Posed = { double.NaN, double.NaN, double.NaN };
        public float[] Yaw = Array.Empty<float>(), Pitch = Array.Empty<float>();
        public (NVec Pos, NQuat Rot)[] World = Array.Empty<(NVec, NQuat)>();
        public float PosedSwivel = float.NaN;
        public bool Complained;
        // for the workers
        public volatile float Density, Pressure, SpeedOfSound, Speed;
        /// <summary>The share of the air this engine wants that the craft's intakes give, 0 to 1 (JetParts.Step).</summary>
        public volatile float Supply = 1f;
        /// <summary>The dual-mode engine has gone over to its oxygen.</summary>
        public volatile bool RocketMode;
        /// <summary>The pilot's switch for a dual-mode engine (the flight window): on its own oxygen whatever the air, where it would otherwise breathe while it can.</summary>
        public bool ForceOxygen;
        /// <summary>An electric engine's spec as its electricity leaves it just now, or null for any other engine.</summary>
        public volatile JetModel.Spec? Spec;
        /// <summary>An electric engine's own throttle, 0 to 1: it follows the pilot's at the motor's rate, not the game's chamber.</summary>
        public volatile float Spool;
        // the electric side, for the panel and the test log
        public bool Powered, Boost, Flat;
        public float Command, Charge, DrawW, ChargeW;
        /// <summary>For the workers: the share of the fuel its thrust would cost that an electric engine burns just now (its core's share of the work, and any charging).</summary>
        public volatile float FuelShare = 1f;
        /// <summary>What the motor is pushing with by itself, N: thrust the game's nozzle is not giving, for want of fuel.</summary>
        public double Push;
        // for the panel and the test log
        public float Throttle;
        public JetModel.Output Now;
        /// <summary>What the game has this engine's nozzles giving, after the mod's hook: thrust N and flow kg/s, all nozzles together.</summary>
        public double Applied, AppliedFlow;
        /// <summary>The first gimbal's angles as the game has them, degrees.</summary>
        public float PitchDeg, YawDeg;
        /// <summary>Whether this engine's nozzle is leaving a contrail (only an engine whose plume has one can).</summary>
        public bool Trailing;
        /// <summary>Which plume its first nozzle shows: 0 its own, 1 the afterburner's, 2 none.</summary>
        public int Plume;
    }

    public static readonly Dictionary<string, Type> Types = new();

    /// <summary>
    /// For the in-game test's pictures: every jet engine's controls and gimbal held at these values
    /// (open, supersonic, rocket: 0 to 1; yaw, pitch: radians), whatever the engine is doing. Null in play.
    /// </summary>
    public static (double Open, double Supersonic, double Rocket, float Yaw, float Pitch)? Test;

    /// <summary>
    /// For the in-game test: the air every jet engine is told it is in, in place of the air the craft
    /// is really in (density kg/m3, pressure Pa, speed of sound m/s, speed m/s, temperature K). Only the
    /// reading is replaced: everything that follows from it is the code that runs in play, so a craft
    /// held on a runway can be taken through thin air, Mach 1.6 and the edge of space. Null in play.
    /// </summary>
    public static (float Density, float Pressure, float SpeedOfSound, float Speed, float Temperature)? TestAir;

    /// <summary>
    /// For the in-game test: the share of the air they want that the jets are given, in place of what the
    /// craft's intakes supply. The engine tests' craft carry no intakes, and are about the engines. Null in play.
    /// </summary>
    public static float? TestSupply;

    /// <summary>The air intakes' side of a craft, for the windows: intake area and the area its running jets want, m2, and the share given.</summary>
    public sealed class AirState { public double Intakes, Wanted, Supply = 1.0; }
    private static readonly ConditionalWeakTable<Vehicle, AirState> Airs = new();
    public static AirState AirOf(Vehicle vehicle) => Airs.GetValue(vehicle, _ => new AirState());

    private const string IntakePrefix = "ProcAeroParts_Intake_";
    private static readonly System.Text.RegularExpressions.Regex IntakeSize = new(@"_(\d+)p(\d+)m$");

    /// <summary>
    /// The air intake a part is, as face area in m2, or 0 for a part that is none. The simple intake parts
    /// go by their outlet (its size is in the part's id: "..._1p0m"), a procedural duct by its intakes'
    /// outlets together (DuctShape.IntakeArea: the engine's face, unless a size was chosen for them). A duct that
    /// is not on a jet engine's front is a pipe to nowhere, and none (DuctParts.EngineOf).
    /// </summary>
    public static double IntakeArea(Part? p)
    {
        if (p is not { IsSubPart: false }) return 0.0;
        if (DuctParts.Is(p))
        {
            if (DuctParts.EngineOf(p) is null) return 0.0;
            return DuctParts.Read(p).Shape.IntakeArea;
        }
        if (!p.Id.StartsWith(IntakePrefix, StringComparison.Ordinal)) return 0.0;
        var m = IntakeSize.Match(PaintSchemes.Head(p.Id));
        if (!m.Success) return 0.0;
        double d = double.Parse(m.Groups[1].Value + "." + m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        return Math.PI * d * d / 4.0;
    }

    /// <summary>For the in-game test: attitude keys held for the flown craft (JetPrepareHook puts them in). Null in play.</summary>
    public static ThrusterMapFlags? TestAttitude;
    private static readonly ConditionalWeakTable<Part, Unit> Units = new();

    public static bool Is(Part? p) => p is { IsSubPart: false } && p.Id.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>A jet engine's face area by its part's name, m2, or null for a part that is no jet engine of this mod.</summary>
    public static double? FaceOf(string partId) => Types.TryGetValue(PaintSchemes.Head(partId), out var t) ? t.Face : null;
    public static Type? TypeOf(Part p) => Is(p) && Types.TryGetValue(PaintSchemes.Head(p.Id), out var t) ? t : null;
    public static Unit UnitOf(Part p) => Units.GetValue(p, _ => new Unit());

    public static void Load()
    {
        foreach (string bad in JetModel.SelfCheck()) Log.Error("jet model: " + bad);
        string path = Path.Combine(Path.GetDirectoryName(typeof(JetParts).Assembly.Location)!, "jets.json");
        if (!File.Exists(path)) { Log.Error("jets.json is missing: the jet engines will not move or make jet thrust"); return; }
        var engines = JsonNode.Parse(File.ReadAllText(path))!["engines"]!.AsObject();
        foreach (var (id, kind) in KindOf)
        {
            if (engines[kind] is not JsonObject e || !JetModel.Specs.TryGetValue(kind, out var spec)) { Log.Error($"jet {kind}: not in jets.json or without a thrust spec"); continue; }
            var raw = e["nodes"]!.AsArray();
            var index = new Dictionary<string, int>();
            for (int i = 0; i < raw.Count; i++) index[(string)raw[i]!["key"]!] = i;
            var nodes = new Node[raw.Count];
            var bySub = new Dictionary<string, int>();
            for (int i = 0; i < raw.Count; i++)
            {
                JsonNode n = raw[i]!;
                var node = new Node { Key = (string)n["key"]!, Sub = (string?)n["sub"] };
                if ((string?)n["parent"] is { } parent) node.Parent = index[parent];      // parents come first in the file
                node.Pos = new NVec((float)n["pos"]![0]!, (float)n["pos"]![1]!, (float)n["pos"]![2]!);
                node.Rot = new NQuat((float)n["rot"]![0]!, (float)n["rot"]![1]!, (float)n["rot"]![2]!, (float)n["rot"]![3]!);
                if (n["drive"] is { } d)
                {
                    node.Drive = (string)d["channel"]! == "ry" ? 1 : 2;
                    node.Control = Array.IndexOf(Controls, (string)d["control"]!);
                    (node.A, node.B, node.C) = ((double)d["a"]!, (double)d["b"]!, (double)d["c"]!);
                }
                if ((string?)n["swivel"] is { } s) node.Swivel = s == "yaw" ? 1 : 2;
                if (n["aim"] is { } aim)
                {
                    node.AimAt = index[(string)aim["target"]!];
                    node.Slide = (bool)aim["slide"]!;
                    node.Rest = (float)aim["rest"]!;
                }
                if (node.Sub is not null) bySub[node.Sub] = i;
                nodes[i] = node;
            }
            JetModel.Electrics.TryGetValue(kind, out var electric);
            var variants = electric is null ? Array.Empty<JetModel.Spec>()
                : new[] { JetModel.With(spec, electric, false, false), JetModel.With(spec, electric, true, false), JetModel.With(spec, electric, false, false), JetModel.With(spec, electric, true, true), JetModel.MotorAlone(spec, electric) };
            int bells = e["nodes"]!.AsArray().Count(n => System.Text.RegularExpressions.Regex.IsMatch((string)n!["key"]!, @"^bell \d+$"));
            // its face: the casing's own width, from the mesh's bounds
            double face = 0.0;
            if (e["nodes"]!.AsArray().FirstOrDefault(n => (string)n!["key"]! == "casing")?["mesh"] is { } casingMesh
                && e["meshes"]!.AsArray().FirstOrDefault(m => (string)m!["id"]! == (string)casingMesh!) is { } cm)
            {
                double width = (double)cm["hi"]![1]! - (double)cm["lo"]![1]!;
                // The casing's skin stands 5 % proud of the size the engine is sold as (2.104 m across on the
                // "2 m" engine), and the intakes go by that size (a 2 m duct is 3.14 m2). Taken as measured, every
                // engine wanted 3.48 m2 for a matching intake's 3.14 and ran at 90 % of its thrust for ever
                // (found 2026-11-25, when Rhen's 2 m turbojet "seemed to be a bit underpowered"). So the face
                // is the nearest size engines and intakes are made in.
                double nominal = DuctShape.EngineDiameters.MinBy(d => Math.Abs(d - width));
                if (Math.Abs(nominal - width) <= 0.1 * nominal) width = nominal;
                face = Math.PI * width * width / 4.0;
            }
            if (face <= 0.0) Log.Error($"jet {kind}: no casing to take its face area from; it will want no air intake");
            Types[id] = new Type(kind, nodes, spec, bySub, kind.StartsWith("combined", StringComparison.Ordinal), Math.Max(bells, 1), electric, variants, face);
            Log.Info($"jet {kind}: {nodes.Length} nodes, {bySub.Count} pieces, {nodes.Count(n => n.Drive != 0)} driven, {nodes.Count(n => n.AimAt >= 0)} struts");
        }
    }

    /// <summary>Every jet engine aboard.</summary>
    public static List<(Part Part, Type Type, Unit Unit)> Jets(Vehicle vehicle)
    {
        var list = new List<(Part, Type, Unit)>();
        ReadOnlySpan<Part> parts = vehicle.Parts.Parts;
        for (int i = 0; i < parts.Length; i++)
            if (TypeOf(parts[i]) is { } t) list.Add((parts[i], t, UnitOf(parts[i])));
        return list;
    }

    /// <summary>Which of an engine's ways of burning a nozzle belongs to: its oxygen (true) or its air.</summary>
    public static bool IsRocketNozzle(RocketNozzle nozzle) => nozzle.TemplateId.Contains("RocketNozzle", StringComparison.Ordinal);

    /// <summary>One physics step for every jet engine on a craft. Main thread.</summary>
    public static void Step(Vehicle vehicle, double dt)
    {
        var jets = Jets(vehicle);
        var pushes = Pushes.GetValue(vehicle, _ => new List<(double3, double3)>());
        pushes.Clear();
        if (jets.Count == 0) return;
        ref readonly PhysicsEnvironment real = ref vehicle.PhysicsEnvironment;
        var env = (Density: real.AtmosphericDensity, Pressure: real.AtmosphericPressure, SpeedOfSound: real.SpeedOfSound,
                   Speed: real.AtmosphericDensity > 0f ? (float)vehicle.GetSurfaceSpeed() : 0f, Temperature: real.AtmosphericTemperature);
        if (TestAir is { } told) env = told;
        float speed = env.Speed;
        var air = new JetModel.Air(env.Density, env.Pressure, env.SpeedOfSound, speed);

        // each engine's throttle, as its nozzles have it, and what the game has those nozzles giving
        foreach (var (_, _, unit) in jets) { unit.Throttle = 0f; unit.Applied = 0.0; unit.AppliedFlow = 0.0; }
        var nozzles = vehicle.Parts.RocketNozzles.ModulesAndAllStates.GetEnumerator();
        while (nozzles.MoveNext())
        {
            var cur = nozzles.Current;
            Part full = cur.Module.Parent.FullPart;
            if (!Is(full)) continue;
            Unit u = UnitOf(full);
            u.Throttle = Math.Max(u.Throttle, cur.State.ThrustFraction);
            u.Applied += cur.State.Performance.TotalThrust;
            u.AppliedFlow += cur.State.Performance.MassFlowRate;
        }

        // The air intakes: what the craft's intakes supply against what its running jets want
        // (JetModel.AirSupply has the rule). The dual mode's choice between air and oxygen is made on the
        // supply as it would be with every engine on air, itself included, or an engine short of air
        // would go over to oxygen, stop wanting air, find plenty, and come back, for ever.
        AirState airs = AirOf(vehicle);
        airs.Intakes = 0.0;
        ReadOnlySpan<Part> all = vehicle.Parts.Parts;
        for (int i = 0; i < all.Length; i++) airs.Intakes += IntakeArea(all[i]);
        double wanted = 0.0, wantedOnAir = 0.0;
        foreach (var (_, type, unit) in jets)
        {
            double throttle = type.Electric is null ? unit.Throttle : unit.Throttle > 1e-3f ? unit.Spool : 0.0;
            double want = JetModel.AirDemand(type.Spec, type.Face, throttle);
            wanted += want;
            if (!unit.RocketMode) wantedOnAir += want;
        }
        airs.Wanted = wantedOnAir;
        airs.Supply = TestSupply ?? JetModel.AirSupply(airs.Intakes, wantedOnAir);
        double supplyAll = TestSupply ?? JetModel.AirSupply(airs.Intakes, wanted);
        air = air with { Supply = airs.Supply };

        foreach (var (part, type, unit) in jets)
        {
            (unit.Density, unit.Pressure, unit.SpeedOfSound, unit.Speed) = (env.Density, env.Pressure, env.SpeedOfSound, speed);
            unit.Supply = (float)airs.Supply;
            // The dual-mode engine goes over to its oxygen where it can no longer breathe, and back
            // where it can again, with some room between the two so it does not flutter.
            if (type.Dual)
            {
                double breathing = JetModel.Breathing(type.Spec, air with { Supply = supplyAll });
                // Or the pilot has it on its oxygen for good (ForceOxygen): a craft too heavy to fly on the engine's
                // air-breathing thrust burns its oxygen from the start.
                if (TestForceOxygen ?? unit.ForceOxygen) unit.RocketMode = true;
                else if (unit.RocketMode ? breathing > 0.6 : breathing < 0.25) unit.RocketMode = !unit.RocketMode;
            }
            if (type.Electric is { } electric) Electricity(vehicle, part, type, unit, electric, air, dt, pushes);
            else unit.Now = unit.RocketMode ? default : JetModel.Compute(type.Spec, unit.Throttle, air);
            double[] want =
            {
                // the hybrid's flaps: shut when it is off, open when it runs
                type.Electric is not null ? (unit.Spool > 0.02f ? 1.0 : 0.0) : unit.Now.Afterburner,
                Math.Clamp((air.Mach - 0.9) / 0.4, 0.0, 1.0),
                unit.RocketMode ? 1.0 : 0.0,
            };
            for (int i = 0; i < 3; i++)
            {
                double step = (i == 0 && type.Electric is not null ? QuickRate : ControlRate[i]) * Math.Min(dt, 0.1);
                unit.Value[i] += Math.Clamp(want[i] - unit.Value[i], -step, step);
            }
            if (Test is { } held) (unit.Value[0], unit.Value[1], unit.Value[2]) = (held.Open, held.Supersonic, held.Rocket);
            Pose(part, type, unit);
        }
        Plumes(vehicle, env.Temperature);
    }

    private static readonly ConditionalWeakTable<Vehicle, List<(double3 Point, double3 Force)>> Pushes = new();

    /// <summary>
    /// What the craft's electric engines are pushing with apart from the game's nozzles, as (where, force)
    /// in the craft's own axes, newtons: for GearPrepareHook, which hands such forces to the physics workers.
    /// </summary>
    public static IReadOnlyList<(double3 Point, double3 Force)> PushesOf(Vehicle vehicle) =>
        Pushes.TryGetValue(vehicle, out var list) ? list : Array.Empty<(double3, double3)>();

    /// <summary>
    /// One step of an electric engine (the hybrid). Main thread.
    ///
    ///   - Its throttle is its own: Spool follows the pilot's throttle at the motor's rate, a fifth of
    ///     a second from nothing to full, and drops as fast. The game's chamber only says whether fuel
    ///     is reaching the burner (JetNozzleHook uses Spool for the thrust).
    ///   - Its electricity goes through stock modules on the part: a PowerConsumer (the motor) and a
    ///     Generator (the motor turned by the core), whose watts are set here, and a Battery. The
    ///     game moves the energy between them and the batteries on the engine's circuit.
    ///   - The powers and the rules are JetModel.Electric's: the core gives the whole thrust on fuel;
    ///     spare core power charges the battery, and costs fuel; over ExcessCharge at full throttle near
    ///     its top speed the motor boosts.
    ///   - With power and no fuel the motor turns the fan by itself: OnlyShare of the thrust, as long
    ///     as the batteries last. The game gives a nozzle no force without propellant, so this thrust
    ///     is a force of the mod's own (PushesOf), at the nozzle, along the vectored flaps.
    /// </summary>
    private static void Electricity(Vehicle vehicle, Part part, Type type, Unit unit, JetModel.Electric e, JetModel.Air air, double dt, List<(double3, double3)> pushes)
    {
        // the pilot's throttle for this engine, if it has been lit
        float command = 0f;
        bool lit = false;
        if (ModuleStateful<EngineController, EngineControllerState, EngineControllerGlobalState, EmptyStruct>.TryGetFrom(vehicle.Parts.States, out var controllers))
            foreach (EngineController c in part.SubtreeModules.Get<EngineController>())
                if (c.IsActive && (uint)c.StatesIdx < (uint)controllers.States.Length) { lit = true; command = Math.Max(command, controllers.States[c.StatesIdx].CommandThrottle); }
        // The game commands an engine nothing at all while it has no propellant (FlightComputer.
        // CommandEngineThrottles), which is exactly when this one runs on its motor: then the pilot's
        // own throttle is read (in-game test, 2026-11-24: out of fuel, the motor never started).
        float game = command;                            // what the game itself has commanded this engine: its generator goes by this
        if (lit && command <= 0f && WingFlight.EngineInputs(vehicle) is { On: true } pilot) command = pilot.Throttle;
        unit.Command = command;
        float rate = (float)(e.SpoolPerSecond * Math.Min(dt, 0.1));
        unit.Spool = Math.Clamp(unit.Spool + Math.Clamp(command - unit.Spool, -rate, rate), 0f, 1f);

        PowerConsumer? motor = null;
        foreach (PowerConsumer c in part.SubtreeModules.Get<PowerConsumer>()) { motor = c; break; }
        Generator? dynamo = null;
        foreach (Generator g in part.SubtreeModules.Get<Generator>()) { dynamo = g; break; }
        double have = 0.0, room = 0.0;
        if (motor is not null)
        {
            ReadOnlySpan<BatteryState> charge = vehicle.Parts.Batteries.States;
            foreach (Battery b in motor.PowerManager.Batteries)
                if ((uint)b.StatesIdx < (uint)charge.Length) { have += charge[b.StatesIdx].Charge.Value(); room += b.MaximumCapacity.Value(); }
        }
        unit.Charge = room > 0.0 ? (float)(have / room) : 0f;
        // run flat, the motor stays off until there is something in the batteries again, or it would cut in and out every step
        if (have <= 0.0) unit.Flat = true; else if (unit.Charge > e.RestartCharge) unit.Flat = false;
        unit.Powered = have > 0.0 && !unit.Flat;
        // A boost only where it does something, near and past the engine's own top speed: standing on the
        // runway at full throttle it boosted, and took a fifth of the batteries in seven seconds for nothing.
        unit.Boost = unit.Powered && unit.Charge > e.ExcessCharge && unit.Spool > 0.95f && air.Mach > type.Spec.MachLimit - 0.1;
        JetModel.Spec spec = type.Variants[(unit.Powered ? 1 : 0) + (unit.Boost ? 2 : 0)];
        unit.Spec = spec;

        bool burning = unit.Throttle > 1e-3f;            // the chamber has pressure: fuel is reaching the burner
        unit.Now = burning ? JetModel.Compute(spec, unit.Spool, air) : default;
        // What the motor gives by itself, in whatever gas this is. The fan needs no oxygen and has no
        // fire to lose (JetModel.MotorAlone; Rhen, 2026-11-25: "the hybrid shouldn't need air when on
        // battery. if it's on mars it should still work as if it was in a higher earth atmosphere").
        // Where that is more than the core can give, the core is shut and the motor has the fan: with
        // no fuel, as before, and now also where the core cannot burn, which is thin air high on Earth
        // and any air on Mars. Before this the motor obeyed the core's flame-out limit, and on Mars
        // (0.6 kPa against the limit's 11) the engine gave nothing at all, charged or not.
        double alone = unit.Spool > 0f && unit.Powered ? e.OnlyShare * JetModel.Compute(type.Variants[4], unit.Spool, air).Thrust : 0.0;
        if (burning && alone > unit.Now.Thrust) { burning = false; unit.Now = default; }
        unit.Push = 0.0;
        // how the powers fall with the air: as the thrust does with its density
        double thin = air.Density > 0.0 ? Math.Pow(air.Density / JetModel.SeaLevelDensity, type.Spec.DensityPower) : 0.0;
        double share = type.Spec.Idle + (1.0 - type.Spec.Idle) * unit.Spool;      // of the thrust this air allows, as JetModel.Compute has it
        double motorW = 0.0, chargeW = 0.0, fuel = 1.0;
        if (unit.Spool > 0f && burning)
        {
            // the shaft power the thrust being given takes; the core gives what it can of it, the motor the rest
            double asked = e.FanW * Math.Pow(share * (unit.Powered ? 1.0 : e.NoPowerShare), 1.5);
            double core = Math.Min(e.CoreW, asked);
            if (unit.Powered) motorW = asked - core + (unit.Boost ? e.BoostW : 0.0);
            if (asked < e.CoreW && room > 0.0 && have < 0.999 * room) chargeW = Math.Min(e.ChargeW, (e.CoreW - asked) * e.ChargeEfficiency);
            fuel = asked > 1.0 ? (core + chargeW / e.ChargeEfficiency) / asked : 1.0;
        }
        else if (unit.Spool > 0f && unit.Powered)
        {
            // no fuel, or no air the core can burn in: the motor by itself
            unit.Push = Math.Max(0.0, alone - unit.Applied);
            if (alone > 1.0) motorW = e.MotorW * Math.Pow(share, 1.5) * unit.Push / alone;
            if (unit.Push > 1.0)
            {
                doubleQuat q = part.Asmb2VehicleAsmb;
                double a = unit.PitchDeg * Math.PI / 180.0;   // the game turns the thrust about the gimbal's Y by this
                pushes.Add((new double3(e.PushX, 0.0, 0.0).Transform(q) + part.PositionVehicleAsmb, new double3(Math.Cos(a), 0.0, -Math.Sin(a)).Transform(q) * unit.Push));
            }
        }
        unit.FuelShare = (float)fuel;
        unit.DrawW = (float)(motorW * thin);
        unit.ChargeW = (float)(chargeW * thin);
        if (motor is not null)
        {
            motor.Consumed = new Watts(unit.DrawW);
            motor.LightIsActive = unit.DrawW > 0f;
        }
        if (dynamo is not null)
        {
            // The game's generator gives its rating times its engine's throttle while that engine burns
            // (Generator.UpdateModules), so the rating is set to what is wanted over that throttle. It finds
            // its engine by an id read when the part is built, before the controller may exist: set here.
            foreach (EngineController c in part.SubtreeModules.Get<EngineController>()) { dynamo.EngineInstanceId = c.InstanceId; break; }
            dynamo.Produced = new Watts(game > 0.01f ? unit.ChargeW / game : 0f);
        }
    }

    /// <summary>The gimbal's angles for every swivel node, from the game's own gimbals. Returns their sum, to tell whether anything moved.</summary>
    private static float ReadGimbals(Part part, Type type, Unit unit)
    {
        if (unit.Yaw.Length != type.Nodes.Length)
        {
            unit.Yaw = new float[type.Nodes.Length];
            unit.Pitch = new float[type.Nodes.Length];
            unit.World = new (NVec, NQuat)[type.Nodes.Length];
        }
        float sum = 0f;
        bool first = true;
        foreach (Part piece in part.SubParts)
        {
            Span<Gimbal> gimbals = piece.Modules.Get<Gimbal>();
            if (gimbals.IsEmpty || !type.BySub.TryGetValue(piece.Id, out int at)) continue;
            ref readonly GimbalState state = ref piece.Tree.Gimbals.GetState(gimbals[0]);
            if (first) { first = false; unit.PitchDeg = state.AngleY * 180f / MathF.PI; unit.YawDeg = state.AngleZ * 180f / MathF.PI; }
            // The piece rides on a pitch node, which rides on a yaw node. The game's angle about Y is pitch, about Z yaw.
            bool rides = false;
            for (int i = type.Nodes[at].Parent; i >= 0; i = type.Nodes[i].Parent)
            {
                if (type.Nodes[i].Swivel == 2) { unit.Pitch[i] = state.AngleY; rides = true; }
                if (type.Nodes[i].Swivel == 1) { unit.Yaw[i] = state.AngleZ; rides = true; }
            }
            // The hybrid's gimbal is on its fixed nozzle body, which rides on nothing; what swings is its
            // two flaps, each on a pitch node of its own. A gimballed piece on no swivel steers them all.
            if (!rides)
                for (int i = 0; i < type.Nodes.Length; i++)
                {
                    if (type.Nodes[i].Swivel == 2) unit.Pitch[i] = state.AngleY;
                    if (type.Nodes[i].Swivel == 1) unit.Yaw[i] = state.AngleZ;
                }
            sum += 3f * state.AngleY + state.AngleZ;
        }
        if (Test is { } held)
        {
            for (int i = 0; i < type.Nodes.Length; i++)
            {
                if (type.Nodes[i].Swivel == 2) unit.Pitch[i] = held.Pitch;
                if (type.Nodes[i].Swivel == 1) unit.Yaw[i] = held.Yaw;
            }
            sum = 3f * held.Pitch + held.Yaw + 100f;
        }
        return sum;
    }

    private static void Pose(Part part, Type type, Unit unit)
    {
        float swivel = ReadGimbals(part, type, unit);
        bool moved = !(Math.Abs(swivel - unit.PosedSwivel) < 2e-4f);
        for (int i = 0; i < 3; i++) moved |= !(Math.Abs(unit.Value[i] - unit.Posed[i]) < 2e-4);
        if (!moved) return;
        unit.PosedSwivel = swivel;
        for (int i = 0; i < 3; i++) unit.Posed[i] = unit.Value[i];

        Node[] nodes = type.Nodes;
        var world = unit.World;
        for (int i = 0; i < nodes.Length; i++)                         // parents come first
        {
            Node n = nodes[i];
            NVec pos = n.Pos;
            NQuat rot = n.Rot;
            if (n.Drive != 0)
            {
                double u = unit.Value[n.Control];
                double v = n.A + n.B * u + n.C * u * u;
                if (n.Drive == 1) rot *= NQuat.CreateFromAxisAngle(NVec.UnitY, (float)v);
                else pos.X += (float)v;
            }
            if (n.Swivel == 1) rot *= NQuat.CreateFromAxisAngle(NVec.UnitZ, unit.Yaw[i]);
            if (n.Swivel == 2) rot *= NQuat.CreateFromAxisAngle(NVec.UnitY, unit.Pitch[i]);
            if (n.Parent >= 0)
            {
                var (pp, pr) = world[n.Parent];
                pos = pp + NVec.Transform(pos, pr);
                rot = pr * rot;
            }
            world[i] = (pos, rot);
        }
        for (int i = 0; i < nodes.Length; i++)                         // struts: pointed at what they hold
        {
            Node n = nodes[i];
            if (n.AimAt < 0) continue;
            var (pos, rot) = world[i];
            NVec to = world[n.AimAt].Pos - pos;
            float length = to.Length();
            if (length < 1e-5f) continue;
            NVec dir = to / length;
            rot = Arc(NVec.Transform(NVec.UnitY, rot), dir) * rot;
            if (n.Slide) pos += dir * (length - n.Rest);            // a rod rides on its far end and slides in its barrel
            world[i] = (pos, rot);
        }
        int placed = 0;
        foreach (Part piece in part.SubParts)
        {
            if (!type.BySub.TryGetValue(piece.Id, out int at)) continue;
            var (pos, rot) = world[at];
            piece.PositionParentAsmb = new double3(pos.X, pos.Y, pos.Z);
            piece.Asmb2ParentAsmb = new doubleQuat(rot.X, rot.Y, rot.Z, rot.W);
            foreach (ColliderModule c in piece.Modules.Get<ColliderModule>()) c.NeedsColliderUpdate = true;
            placed++;
        }
        part.UpdateBounds();
        if (placed != type.BySub.Count && !unit.Complained)
        {
            unit.Complained = true;
            Log.Error($"jet {type.Kind}: {placed} of its {type.BySub.Count} pieces found on the part; jets.json and the part file are out of step");
        }
    }

    /// <summary>The shortest turn that takes direction a to direction b.</summary>
    private static NQuat Arc(NVec a, NVec b)
    {
        float d = NVec.Dot(a, b);
        if (d < -0.999999f) return NQuat.CreateFromAxisAngle(NVec.UnitX, MathF.PI);
        NVec c = NVec.Cross(a, b);
        return NQuat.Normalize(new NQuat(c.X, c.Y, c.Z, 1f + d));
    }

    private sealed class PlumeSet
    {
        public VolumetricExhaustInstance? Built, Other;
        public int Showing = -1;
        public PlumeTrailEmitterState? Trail;
        public bool Trailing = true;
    }

    /// <summary>For the panel and the test log: the air's made-up humidity where the flown craft is, and whether a contrail forms there.</summary>
    public static double Humidity;
    public static bool ContrailAir;
    /// <summary>For the in-game test: whether the last cold air the engines were in (under -40 C) was contrail air.</summary>
    public static bool JetContrailWas;
    /// <summary>For the in-game test: every dual-mode engine on its oxygen (true) whatever the air. Null in play.</summary>
    public static bool? TestForceOxygen;
    /// <summary>For the in-game test: every burning jet trails (true) or none does (false), whatever the air. Null in play.</summary>
    public static bool? TestContrail;
    private static readonly Dictionary<Celestial, List<(double, double)>> CloudBands = new();

    /// <summary>Whether a jet leaves a contrail where this craft is now (JetContrail).</summary>
    private static bool Contrail(Vehicle vehicle, float temperature)
    {
        if (vehicle.Orbit.Parent is not Celestial body) return false;
        if (!CloudBands.TryGetValue(body, out var bands))
        {
            bands = new();
            if (body.BodyTemplate.CloudsReference is { } clouds)
                foreach (CloudLayerReference layer in clouds.Layers)
                    if (!layer.BottomAltitude.IsNaN() && !layer.TopAltitude.IsNaN()) bands.Add((layer.BottomAltitude.InMeters(), layer.TopAltitude.InMeters()));
            CloudBands[body] = bands;
            Log.Info($"contrails: {bands.Count} cloud layers on {body.Id}: {string.Join(", ", bands.Select(b => $"{b.Item1 / 1000:F1} to {b.Item2 / 1000:F1} km"))}");
        }
        double3 p = vehicle.Orbit.StateVectors.PositionCci.Transform(body.GetCci2Ccf());
        Humidity = JetContrail.Humidity(p.X, p.Y, p.Z, Universe.GetElapsedSeconds(), p.Length() - body.MeanRadius, bands);
        ContrailAir = JetContrail.Forms(temperature, Humidity);
        if (temperature < JetContrail.ColdK) JetContrailWas = ContrailAir;
        return ContrailAir;
    }
    private static readonly ConditionalWeakTable<RocketNozzle, PlumeSet> PlumeSets = new();

    /// <summary>
    /// Each nozzle shows the plume for what its engine is doing. A turbojet's changes to the
    /// afterburner's when that comes in. The dual-mode engine has two nozzles in each bell, one for
    /// air and one for oxygen (two reactions): the one not burning shows nothing.
    /// </summary>
    private static void Plumes(Vehicle vehicle, float temperature)
    {
        bool contrail = Contrail(vehicle, temperature);
        var e = vehicle.Parts.RocketNozzles.ModulesAndAllStates.GetEnumerator();
        while (e.MoveNext())
        {
            var cur = e.Current;
            Part full = cur.Module.Parent.FullPart;
            if (TypeOf(full) is not { } type) continue;
            Unit unit = UnitOf(full);
            PlumeSet set = PlumeSets.GetValue(cur.Module, _ => new PlumeSet());
            if (set.Showing < 0)
            {
                set.Trail = cur.FxState.PlumeTrailEmitter;
                ContrailHook.Mark(set.Trail);   // starts behind the nozzle, narrower (ContrailHook)
                set.Built = cur.FxState.VolumetricExhaust;
                set.Showing = 0;
                if (type.Spec.WetThrust > type.Spec.DryThrust && PlumePreview.Ours().FirstOrDefault(t => t.Id == "ProcAero_JetAfterburner") is { } hot)
                    set.Other = new VolumetricExhaustInstance(hot);
            }
            // 0 as built, 1 the afterburner's, 2 nothing
            int want = type.Dual ? (IsRocketNozzle(cur.Module) == unit.RocketMode ? 0 : 2)
                     : unit.Now.Breathing <= 0.0 ? 2
                     : set.Other is not null && unit.Value[0] > 0.15 ? 1 : 0;
            // A nozzle whose plume recipe has a trail (every jet's air nozzle) leaves it only in contrail air, and only while
            // it burns fuel: the air cold enough for what this engine burns (JetContrail.ColdFor) and damp enough.
            _ = contrail;
            bool trail = (TestContrail ?? JetContrail.Forms(temperature, Humidity, JetContrail.ColdFor(type.Kind))) && unit.Now.Thrust > 0.0;
            if (set.Trail is not null) unit.Trailing = trail;
            if (set.Trail is not null && trail != set.Trailing)
            {
                set.Trailing = trail;
                cur.FxState.PlumeTrailEmitter = trail ? set.Trail : null;
            }
            if (!IsRocketNozzle(cur.Module)) unit.Plume = want;
            if (want == set.Showing) continue;
            set.Showing = want;
            cur.FxState.VolumetricExhaust = want == 0 ? set.Built : want == 1 ? set.Other : null;
            if (cur.FxState.VolumetricExhaust is not null) cur.Module.RecomputeVolumetricExhaustLimits(in cur.FxState.VolumetricExhaust);
        }
    }

    /// <summary>A section of the mod's window (Panel) in flight: what each jet engine on the flown craft is doing. For tuning, and for the in-game test.</summary>
    public static void Draw()
    {
        Vehicle? v = Program.ControlledVehicle;
        if (v is null || Program.EditorFlag) return;
        if (FlightHud.InUse && !FlightHud.TestOpen) return;     // opened from the flight panel's JETS AND PLUME chip
        var jets = Jets(v);
        if (jets.Count == 0) return;
        if (Panel.Begin() && Panel.Section("Jet engines", false))
        {
            var (_, _, first) = jets[0];
            float mach = first.SpeedOfSound > 1f ? first.Speed / first.SpeedOfSound : 0f;
            ImGui.Text($"Mach {mach:F2}, air {first.Density:F3} kg/m3, {first.Pressure / 1000f:F1} kPa, {v.PhysicsEnvironment.AtmosphericTemperature - 273.15f:F0} C");
            ImGui.Text($"Contrail air: {(ContrailAir ? "yes" : "no")} (dampness {Humidity:F2}, needs over {JetContrail.Threshold:F2}, and air under -40 C:");
            ImGui.Text("  on Earth about 8.5 km up; methane and hydrogen engines trail a little lower)");
            AirState airs = AirOf(v);
            ImGui.Text(airs.Intakes <= 0.0 ? "Air intakes: none. Jets burning fuel in air give nothing."
                : $"Air intakes: {airs.Intakes:F2} m2, the engines want {airs.Wanted:F2} m2: {100 * airs.Supply:F0} % of their air");
            foreach (var (_, type, unit) in jets)
            {
                string mode = unit.RocketMode ? "on oxygen (the game's rocket thrust)"
                            : unit.Now.Breathing <= 0.0 && unit.Throttle > 0f ? (unit.Supply <= 0f ? "no air: the craft has no air intake" : "flamed out: air too thin or too fast")
                            : $"{unit.Now.Thrust / 1000.0:F1} kN, fuel {unit.Now.Flow:F3} kg/s" + (unit.Now.Afterburner > 0.0 ? $", afterburner {100 * unit.Now.Afterburner:F0} %" : "");
                ImGui.Text($"{JetModel.Title(type.Kind)}: throttle {100 * unit.Throttle:F0} %, {mode}");
                if (type.Dual)
                {
                    ImGui.PushID(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit));
                    ImGui.Checkbox("   Burn its own oxygen now (off: only where it cannot breathe)", ref unit.ForceOxygen);
                    ImGui.PopID();
                }
                if (type.Electric is not null)
                    ImGui.Text($"   electric: {(unit.Powered ? $"batteries {100 * unit.Charge:F0} %, motor {unit.DrawW / 1e6:F2} MW" : $"batteries {100 * unit.Charge:F0} %, motor off: the core alone")}" + (unit.ChargeW > 0f ? $", charging {unit.ChargeW / 1e6:F2} MW" : "")
                               + (unit.Boost ? ", boosting" : "") + (unit.Push > 1.0 ? $", motor alone {unit.Push / 1000.0:F1} kN" : ""));
            }
        }
        Panel.End();
    }

    /// <summary>For the in-game test's log.</summary>
    /// <summary>
    /// For the test log: each jet's fuel lines as the game has them. Its feed connectors and what each is joined to,
    /// and how many tanks its propellant manager reaches (PlumbedCore.ResourceManager.Entries). An engine that
    /// reaches no tank burns nothing, whatever its throttle (2026-12-01, Rhen's SimplePassenger_001).
    /// </summary>
    public static string Feeds(Vehicle vehicle)
    {
        var parts = new List<string>();
        foreach (var (part, _, _) in Jets(vehicle))
        {
            foreach (RocketCore rc in part.SubtreeModules.Get<RocketCore>())
            {
                if (rc is not PlumbedCore core) { parts.Add($"{part.Id}#{part.InstanceId}: a {rc.GetType().Name}, not plumbed"); continue; }
                var joined = core.FeedConnectors.Where(c => c.Connection is not null)
                    .Select(c => $"{c.Id}->{c.Connection!.OtherPart(part).FullPart.Id}");
                int tanks = core.ResourceManager?.Entries?.Length ?? -1;
                parts.Add($"{part.Id}#{part.InstanceId}: joined {string.Join(",", joined.DefaultIfEmpty("by no connector"))}, " +
                          $"{part.Connections.Count} joints, reaches {tanks} tanks, kerosene in reach {core.ResourceManager?.Entries?.Where(t => t is not null).Sum(t => t!.Moles.Sum(m => (double)vehicle.Parts.Moles.GetModuleAndAllMutableStatesForInitialization(m).State.Mass)) ?? -1:F0} kg");
            }
            foreach (EngineController ec in part.SubtreeModules.Get<EngineController>())
                parts.Add($"{part.Id}#{part.InstanceId}: controller active {ec.IsActive}, sequence {ec.Sequence}");
        }
        var pilot = WingFlight.EngineInputs(vehicle);
        AirState air = AirOf(vehicle);
        parts.Add($"pilot engines {(pilot.On ? "on" : "off")} throttle {pilot.Throttle:F2}; intakes {air.Intakes:F2} m2, wanted {air.Wanted:F2} m2, supply {air.Supply:F2}");
        return string.Join("; ", parts);
    }

    public static string Describe(Vehicle vehicle) => string.Join("; ", Jets(vehicle).Select(j =>
        $"{j.Type.Kind} throttle {j.Unit.Throttle:F2} thrust {j.Unit.Now.Thrust / 1000.0:F1} kN flow {j.Unit.Now.Flow:F3} kg/s open {j.Unit.Value[0]:F2} supersonic {j.Unit.Value[1]:F2} rocket {j.Unit.Value[2]:F2}" +
        $", the game applies {j.Unit.Applied / 1000.0:F1} kN and {j.Unit.AppliedFlow:F3} kg/s, gimbal pitch {j.Unit.PitchDeg:+0.0;-0.0} yaw {j.Unit.YawDeg:+0.0;-0.0} deg, {(j.Unit.RocketMode ? "on oxygen" : "on air")}, plume {j.Unit.Plume}" +
        (j.Type.Electric is null ? "" : $", electric: command {j.Unit.Command:F2} spool {j.Unit.Spool:F2} {(j.Unit.Powered ? "powered" : "no power")} charge {100 * j.Unit.Charge:F0} % draw {j.Unit.DrawW / 1e6:F2} MW charging {j.Unit.ChargeW / 1e6:F2} MW fuel share {j.Unit.FuelShare:F2}{(j.Unit.Boost ? " boost" : "")} motor alone {j.Unit.Push / 1000.0:F1} kN")));
}
