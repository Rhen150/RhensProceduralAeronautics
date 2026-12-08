using System.Collections.Concurrent;
using Brutal.Numerics;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The two-stage physics hook (Rhen's Airships pattern, KSA 2026.11). Before each vehicle's worker
/// copy is made (a prefix on Vehicle.PrepareWorker, main thread), every gear part aboard is stepped and
/// its ground force kept; on the worker threads (a postfix on the static
/// PhysicsStates.ComputeDerivatives) the forces are added to the craft's derivatives.
///
/// ComputeDerivatives is not told which vehicle it is for. The craft is found by the bit pattern of its
/// properties' TotalVolume, as Airships does; this prefix runs after any other (Priority.Last), reads
/// the volume as the worker will see it, and nudges it by one unit in the last place only if another
/// craft with gear already holds the same pattern (two copies of one craft).
/// </summary>
[HarmonyPatch(typeof(Vehicle), nameof(Vehicle.PrepareWorker))]
internal static class GearPrepareHook
{
    public static readonly ConcurrentDictionary<int, (double3 Point, double3 Force)[]> Forces = new();
    private static readonly Dictionary<Vehicle, int> Keys = new();
    private static bool _complained;

    /// <summary>Whether another craft already goes by this key. A loop, not a lambda: this runs every step for every mod craft.</summary>
    private static bool KeyTaken(int key, Vehicle vehicle)
    {
        foreach (var kv in Keys)
            if (kv.Value == key && !ReferenceEquals(kv.Key, vehicle)) return true;
        return false;
    }

    [HarmonyPrefix, HarmonyPriority(Priority.Last)]
    private static void Before(Vehicle __instance, SimStep simStep)
    {
        // A craft with no part of the mod's: nothing to step, nothing kept for it (ModCraft).
        if (!ModCraft.Carries(__instance)) return;
        using var perfZone = Perf.Zone(Perf.GearPrepare);
        try
        {
            var vehicle = __instance;
            bool controlled = ReferenceEquals(Program.ControlledVehicle, vehicle);
            bool brake = GearScenario.BrakeOverride ?? AutoLand.BrakeFor(vehicle) ?? (controlled && GearKeys.Brake);
            float steer = GearScenario.SteerOverride ?? AutoLand.SteerFor(vehicle) ?? HeadingHold.SteerFor(vehicle) ?? (controlled ? GearKeys.SteerDeg : 0f);
            float drive = controlled && !brake ? GearKeys.Drive : 0f;
            var contacts = GearParts.Step(vehicle, simStep.DeltaTime, brake, steer, drive);
            // The in-game test's tow (a push at the centre of mass, body axes, N), for its braking check.
            if (GearScenario.TowFor(vehicle) is { } tow) contacts.Add((vehicle.CenterOfMassAsmb, tow));
            // What an electric jet engine's motor pushes with by itself (JetParts.Electricity): a force of the
            // mod's own, since the game gives a nozzle none without propellant. JetPrepareHook has run already.
            var motors = JetParts.PushesOf(vehicle);
            contacts.AddRange(motors);
            PhysicsStates ps = vehicle.GetPhysicsStatesMutable();
            // KSA freezes a craft that holds still ("on rails", Landed) and then ignores these forces: a
            // craft resting on its pods would never rise as its gear extends (the in-game test,
            // 2026-11-20). While any gear or door moves, or the gear pushes, keep it awake (as Airships).
            // Awake while any gear or door moves, or the gear pushes up harder than the craft weighs (an
            // extending gear lifting it off its pods); a craft simply parked on its gear may rest. The
            // motionless clock goes back to zero too, or KSA puts it straight back on rails.
            double push = 0.0;
            foreach (var (_, f) in contacts) push += f.Length();
            bool moving = false;
            foreach (var g in GearParts.Gear(vehicle))
                moving |= g.Unit.Runtime.Sequencer.Gear is > 0f and < 1f || g.Unit.Runtime.Sequencer.Doors is > 0f and < 1f;
            bool lifting = push > 1.2 * vehicle.TotalMass * 9.81;
            // The in-game test's tow stands in for thrust, which KSA wakes a craft for itself.
            bool towed = GearScenario.TowFor(vehicle) is not null;
            // The taxi motors, asked to drive, wake a parked craft as thrust does.
            if (moving || lifting || towed || motors.Count > 0 || drive != 0f)
            {
                if (ps.Props.Situation.IsOnRails()) ps.Props.SetOnRails(false);
                ps.Props.MotionlessTime = 0f;
            }
            int key = BitConverter.SingleToInt32Bits(ps.Props.TotalVolume);
            // Another craft with gear holds this pattern: nudge ours.
            while (KeyTaken(key, vehicle))
            {
                key++;
                ps.Props.TotalVolume = BitConverter.Int32BitsToSingle(key);
            }
            if (Keys.TryGetValue(vehicle, out int old) && old != key) { Forces.TryRemove(old, out _); GearDrag.Pods.TryRemove(old, out _); }
            Keys[vehicle] = key;
            // The wings aboard, read on this thread for the workers (WingFlight).
            var wings = WingFlight.Prepare(vehicle, simStep.DeltaTime);
            if (wings.Length > 0) WingFlight.Wings[key] = wings; else WingFlight.Wings.TryRemove(key, out _);
            if (Keys.TryGetValue(vehicle, out int was) && was != key) WingFlight.Wings.TryRemove(was, out _);
            // The gear's own drag, read on this thread for the workers (GearDrag).
            var pods = GearDrag.Prepare(vehicle);
            if (pods.Length > 0) GearDrag.Pods[key] = pods; else GearDrag.Pods.TryRemove(key, out _);
            if (contacts.Count == 0) { Forces.TryRemove(key, out _); return; }
            Forces[key] = contacts.ToArray();
            // A craft resting on its springs must not be put on rails by KSA's motionless check while
            // the gear still moves (as Airships wakes its craft).
        }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"gear prepare hook failed, further errors suppressed: {e}"); }
        }
    }
}

[HarmonyPatch(typeof(PhysicsStates), nameof(PhysicsStates.ComputeDerivatives),
    new[] { typeof(BubbleOrigin), typeof(KinematicStates), typeof(VehicleProperties), typeof(PhysicsEnvironment),
            typeof(double), typeof(double), typeof(double3), typeof(double3),
            typeof(ReadOnlySpan<ActiveNozzle>), typeof(ReadOnlySpan<ActiveChute>), typeof(PartTree) },   // PartTree added in KSA 2026.11
    new[] { ArgumentType.Ref, ArgumentType.Ref, ArgumentType.Ref, ArgumentType.Ref,
            ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal,
            ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal })]
internal static class GearForcesHook
{
    private static bool _complained;

    [HarmonyPostfix]
    private static void After(ref BubbleOrigin origin, ref KinematicStates kinematic, ref VehicleProperties props, ref PhysicsEnvironment environment,
        double3 positionOriginBub, double3 velocityOriginBub, ref Disturbances __result)
    {
        try
        {
            int key = BitConverter.SingleToInt32Bits(props.TotalVolume);
            double3 com = double3.Unpack(props.CenterOfMassAsmb);
            if (GearPrepareHook.Forces.TryGetValue(key, out var forces))
                foreach (var (point, force) in forces) __result.AddForceBody(point - com, force);
            bool haveWings = WingFlight.Wings.TryGetValue(key, out var wings);
            bool havePods = GearDrag.Pods.TryGetValue(key, out var pods);
            if (environment.InPhysicsRadius && environment.AtmosphericDensity > 0f && (haveWings || havePods))
            {
                // Velocity through the air, in body axes, the way ComputeDerivatives derives it (as Airships).
                doubleQuat phys2Body = kinematic.Body2Phys.Inverse();
                double3 posBub = positionOriginBub + kinematic.PositionPhys;
                double3 velBub = velocityOriginBub + kinematic.VelocityPhys;
                if (origin.BubFrame.IsCci()) velBub -= double3.Cross(origin.Parent.GetAngularVelocityCci(), posBub);
                double3 airBody = velBub.Transform(phys2Body), turnBody = kinematic.AngularVelocityPhys.Transform(phys2Body);
                if (haveWings) WingFlight.Apply(wings!, ref __result, com, airBody, turnBody, environment.AtmosphericDensity, environment.SpeedOfSound);
                if (havePods) GearDrag.Apply(pods!, ref __result, com, airBody, turnBody, environment.AtmosphericDensity, environment.SpeedOfSound);
            }
        }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"gear forces hook failed, further errors suppressed: {e}"); }
        }
    }
}
