using System.Runtime.CompilerServices;
using Brutal.Numerics;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Before each craft's physics step (main thread): its jet engines read the air and their throttle,
/// move their nozzles and choose their plumes (JetParts.Step). A second prefix on the method the gear
/// already hooks; the two do not depend on each other.
/// </summary>
[HarmonyPatch(typeof(Vehicle), nameof(Vehicle.PrepareWorker))]
internal static class JetPrepareHook
{
    private static bool _complained;

    [HarmonyPrefix]
    private static void Before(Vehicle __instance, SimStep simStep)
    {
        if (!ModCraft.Carries(__instance)) return;
        using var perfZone = Perf.Zone(Perf.JetPrepare);
        try { JetParts.Step(__instance, simStep.DeltaTime); }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"jet prepare hook failed, further errors suppressed: {e}"); }
        }
    }
}

/// <summary>
/// Where a jet engine's thrust is made air-breathing (physics worker threads).
///
/// A jet engine part is, to KSA, a rocket burning a one-propellant reaction (tools/gen_jet_xml.py),
/// which gives it the game's throttle, fuel feed, gimbal and plume. RocketNozzle.UpdateState is where
/// the game works out what a nozzle is giving, as a mass flow and an exhaust velocity, from chamber
/// pressure and nozzle shape. Thrust (their product) and the fuel taken from the tanks (the mass
/// flow) both follow from those two numbers, so replacing them here replaces both, and everything
/// downstream (the force on the craft, the tanks draining, the delta-v readout) stays the game's own.
///
/// What they are replaced with is JetModel's thrust and fuel flow for the air the engine is in, which
/// JetParts.Step read on the main thread and left on the engine's Unit. The throttle is the game's
/// own figure for the nozzle (chamber pressure over its maximum), so spool-up is the game's too.
/// The dual-mode engine's oxygen nozzles are left as the game made them, and shut while it breathes air.
/// </summary>
[HarmonyPatch(typeof(RocketNozzle), nameof(RocketNozzle.UpdateState))]
internal static class JetNozzleHook
{
    /// <param name="Posed">The nozzle's sub-part rides on a swivel node of the rig: the mod's code turns it with the gimbal.</param>
    private sealed record Role(JetParts.Type Type, JetParts.Unit Unit, bool Rocket, int Share, bool Posed);
    private static readonly ConditionalWeakTable<RocketNozzle, object> Roles = new();
    private static readonly object NotOurs = new();
    private static bool _complained;

    [HarmonyPostfix]
    private static void After(RocketNozzle __instance, ref RocketNozzleState state)
    {
        try
        {
            if (Roles.GetValue(__instance, Find) is not Role role) return;
            // The gimbal, once. The game turns a nozzle's thrust and plume by the gimbal's angle about its pivot,
            // on top of where the nozzle's sub-part stands. But a bell or a nozzle carrier here is a sub-part
            // the mod's code has already turned by that same angle (JetParts.Pose: the game turns only meshes of
            // the PartModelDynamic kind), so the thrust and the plume swung twice as far as the nozzle they
            // came out of, and the plume left the bell's mouth: on the 2 m dual mode, 14 cm to the side at full
            // gimbal (Rhen, 2026-11-25: "the nozzle effect isn't in the right spot for the dual mode engine").
            // For such a nozzle the thrust and the plume are put back where the sub-part itself now points.
            // The hybrid's gimbal is on its fixed body, which nothing turns: left as the game has it.
            if (role.Posed)
            {
                float4x4 matrix = float4x4.Pack(__instance.Parent.MatrixAsmb2VehicleAsmb);
                floatQuat rotation = floatQuat.Pack(__instance.Parent.Asmb2VehicleAsmb);
                state.ThrustLocationVehicleAsmb = __instance.LocationAsmb.Transform(matrix);
                state.ThrustDirectionVehicleAsmb = (-__instance.ExhaustDirectionAsmb).Transform(rotation);
                state.FxExhaustLocationVehicleAsmb = state.FxRestExhaustLocationVehicleAsmb;
                state.FxExhaustDirectionVehicleAsmb = state.FxRestExhaustDirectionVehicleAsmb;
            }
            if (role.Rocket)
            {
                if (!role.Unit.RocketMode) state.Performance = RocketPerformance.Zero;
                return;
            }
            if (role.Unit.RocketMode) { state.Performance = RocketPerformance.Zero; return; }
            var air = new JetModel.Air(role.Unit.Density, role.Unit.Pressure, role.Unit.SpeedOfSound, role.Unit.Speed, role.Unit.Supply);
            // An electric engine's throttle is its own (JetParts.Electricity): the chamber only says whether fuel reaches the burner.
            double throttle = role.Type.Electric is null ? state.ThrustFraction : state.ThrustFraction > 1e-3f ? role.Unit.Spool : 0.0;
            JetModel.Output o = JetModel.Compute(role.Unit.Spec ?? role.Type.Spec, throttle, air);
            if (o.Flow <= 1e-9 || o.Thrust <= 0.0) { state.Performance = RocketPerformance.Zero; return; }
            double fuel = role.Type.Electric is null ? 1.0 : Math.Clamp(role.Unit.FuelShare, 0.05f, 4f);
            state.Performance = new RocketPerformance
            {
                // (an electric engine burns its core's share of what the thrust would cost: JetParts.Electricity)
                MassFlowRate = (float)(o.Flow * fuel / role.Share),
                EffectiveExhaustVelocity = (float)(o.Thrust / (o.Flow * fuel)),
            };
        }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"jet nozzle hook failed, further errors suppressed: {e}"); }
        }
    }

    private static object Find(RocketNozzle nozzle)
    {
        Part? full = nozzle.Parent?.FullPart;
        if (full is null || JetParts.TypeOf(full) is not { } type) return NotOurs;
        bool rocket = JetParts.IsRocketNozzle(nozzle);
        // An engine's thrust is shared between its nozzles of the same kind: the dual-mode engine has four bells.
        int share = type.Dual ? type.Bells : 1;
        bool posed = false;
        if (type.BySub.TryGetValue(nozzle.Parent!.Id, out int at))
            for (int i = type.Nodes[at].Parent; i >= 0; i = type.Nodes[i].Parent) posed |= type.Nodes[i].Swivel != 0;
        Log.Info($"jet nozzle found: {type.Kind} '{nozzle.TemplateId}' on {full.Id}, {(rocket ? "oxygen" : "air")}, 1/{share} of the engine, {(posed ? "its sub-part is turned by the mod with the gimbal" : "its sub-part stands still")}");
        return new Role(type, JetParts.UnitOf(full), rocket, share, posed);
    }
}

/// <summary>
/// For the in-game test only: attitude keys held for the flown craft (JetParts.TestAttitude), so a test
/// can steer an engine's gimbal the way a player does. Does nothing in play.
///
/// They are put in here, on the copy of the pilot's inputs handed to the craft's physics step, and
/// nowhere earlier: Vehicle.PrepareWorker wipes held keys whenever the game's window is not the one in
/// front (ClearHeldPlayerInput), which is always so in an unattended test, and it does that after any
/// prefix of its own has run. Keys set on the craft, or sent through the game's key queue, never
/// reached the flight computer (in-game test, 2026-11-24: the gimbal sat at its trim).
/// </summary>
[HarmonyPatch(typeof(VehicleUpdateState), nameof(VehicleUpdateState.PrepareFromVehicle))]
internal static class JetTestKeysHook
{
    [HarmonyPrefix]
    private static void Before(VehicleUpdateState __instance, ref ManualControlInputs manualControlInputs)
    {
        if (JetParts.TestAttitude is { } keys && ReferenceEquals(__instance.ReadOnlyVehicle, Program.ControlledVehicle))
            manualControlInputs.ThrusterCommandFlags |= keys;
    }
}

/// <summary>
/// Keeps KSA's G-load throttle limiter off craft whose only lit engines are the mod's jets.
///
/// FlightComputer.SolveGLoadThrottleCap caps the pilot's throttle so the engines can never push the craft past
/// 0.9 of its structural G limit (VehicleStructuralLimits.EffectiveMaxGLoad: 5 g for anything over 5 m across).
/// It estimates the engines' thrust from their rocket data at the air pressure outside (EngineController.
/// ComputeActivePerformance). A jet is a stand-in rocket to the game (tools/gen_jet_xml.py), and its real
/// thrust is set later in RocketNozzle.UpdateState (JetNozzleHook), so that estimate is not the jet's thrust.
/// On the K15_003 (12.5 t, two turbojets) it held the throttle at the jet's 5% minimum (Rhen, 2026-12-07:
/// "throttle is limited to 5% for some reason"). A jet's push is limited by its own model, and the wings'
/// G is the flight assist's job (the G limiter in WingFlight), so the cap is lifted where every lit engine is
/// a jet. A craft that also has a rocket lit keeps the game's cap.
/// </summary>
[HarmonyPatch(typeof(FlightComputer), "SolveGLoadThrottleCap")]
internal static class JetGLoadCapHook
{
    private static bool _told;

    [HarmonyPostfix]
    private static void After(FlightComputer __instance, ref FlightComputerOutput outputs, ref float __result)
    {
        if (__result >= 1f) return;
        bool jets = false;
        var engines = outputs.Engines.ModulesAndReadOnlyStates.GetEnumerator();
        while (engines.MoveNext())
        {
            EngineController c = engines.Current.Module;
            if (!c.IsActive) continue;
            if (!JetParts.Is(c.Parent)) return;
            jets = true;
        }
        if (!jets) return;
        if (!_told)
        {
            _told = true;
            Log.Info($"G-load throttle cap lifted for jets: the game would have capped the throttle at {__result:P0} " +
                     $"(its thrust estimate {__instance.ActiveEnginePerformanceMax.Thrust / 1000f:F0} kN, {__instance.TotalMassPropsBody.Mass:F0} kg, " +
                     $"limit {__instance.MaxGLoad:F1} g, air {__instance.AmbientPressure:F0} Pa)");
        }
        __result = 1f;
    }
}
