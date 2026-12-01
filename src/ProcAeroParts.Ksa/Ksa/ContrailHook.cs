using System.Runtime.CompilerServices;
using Brutal.Numerics;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Starts a jet's contrail a little way behind the nozzle, and narrower, so the engine's own plume shows at
/// the nozzle and the white trail forms behind it (owner, 2026-11-30: the contrail "instead of using an
/// engines respective nozzle exhaust effect it switches to an SRB's effect ... are we able to just keep the
/// contrails and add them to our effects that already exist on their respective engines?").
///
/// The fault. The engine's plume (VolumetricExhaust) was never swapped: the contrail is a second effect on
/// the same nozzle. But it is drawn by the game's only long-lived trail system, the one a solid booster's
/// smoke uses, and that system starts every trail at the nozzle's exit point (RocketNozzleState
/// FxExhaustLocationVehicleAsmb) at 1.65 times the nozzle's radius and full density. A dry jet's plume is a
/// faint shimmer, so a white column starting at the same point covered it and read as a booster's smoke.
/// A real contrail shows only some way behind the engine, once the exhaust's water has cooled and frozen.
/// The trail recipe (PlumeTrailTemplate) has only colour, density, end width and lifetime: nothing to move
/// its start or fade it in.
///
/// The fix. KSA 2026.11.16 hands every trail to PlumeTrailEmitterTracker.SubmitEmitter each frame, with the
/// emitter's offset in the craft's frame, the exhaust's velocity in that frame and the nozzle's radius. For
/// a trail this mod switched on (JetParts.Plumes registers each jet nozzle's emitter with <see cref="Mark"/>),
/// the offset is moved back along the exhaust by <see cref="GapRadii"/> nozzle radii (clamped to
/// <see cref="GapMinM"/> to <see cref="GapMaxM"/> metres), and the radius the trail starts from is cut to
/// <see cref="StartWidth"/> of the nozzle's. Booster and every other trail are untouched. The wrapper
/// VolumetricTrailRenderer.SubmitEmitter is a one-line pass-through the JIT may inline, so the tracker's own
/// method is patched.
/// </summary>
[HarmonyPatch(typeof(PlumeTrailEmitterTracker), nameof(PlumeTrailEmitterTracker.SubmitEmitter))]
internal static class ContrailHook
{
    /// <summary>The gap between the nozzle and the contrail's start, in nozzle radii, and its limits in metres.</summary>
    public const double GapRadii = 30.0, GapMinM = 8.0, GapMaxM = 50.0;
    /// <summary>The share of the nozzle's radius the trail starts from (the game's own start is 1.65 times this).</summary>
    public const float StartWidth = 0.5f;

    private static readonly ConditionalWeakTable<PlumeTrailEmitterState, object> Ours = new();

    /// <summary>Marks a nozzle's trail emitter as one of this mod's contrails.</summary>
    public static void Mark(PlumeTrailEmitterState? emitter)
    {
        if (emitter is not null) Ours.AddOrUpdate(emitter, Ours);
    }

    private static void Prefix(PlumeTrailEmitterState emitter, ref double3 emitterOffsetBody, double3 exhaustVelocityBody, ref float nozzleRadius)
    {
        if (emitter is null || !Ours.TryGetValue(emitter, out _)) return;
        double3 back = exhaustVelocityBody.NormalizeOrZero();
        // with the engine stopped the game keeps the last exhaust velocity for the tail; with none at all, leave it
        if (back.Length() < 0.5) return;
        double gap = Math.Clamp(GapRadii * nozzleRadius, GapMinM, GapMaxM);
        emitterOffsetBody += back * gap;
        nozzleRadius *= StartWidth;
    }

    /// <summary>
    /// The contrail's colour (ProcAero_Contrail in ProcAeroPartsExhaustAssets.xml): white with blue a hair under 1, a
    /// tag no other trail has and no eye can see. The trail's pieces (PlumeVertex) do not know their emitter, so
    /// <see cref="ContrailCold"/> knows ours by it.
    /// </summary>
    /// (The XML says 0.998; the game may turn that into linear light, about 0.9955, so a band is matched.)
    public static bool IsOurs(float3 c) => c.X > 0.9999f && c.Y > 0.9999f && c.Z > 0.99f && c.Z < 0.9995f;
}

/// <summary>
/// Keeps a contrail cold. The game's trail system gives every new piece of trail a heat of 1 (PlumeVertex.SetMotion)
/// that falls as the jet spreads (AdvanceTravel), and draws it as an orange glow: a booster's hot exhaust. Started
/// behind the engine (ContrailHook), that glow hung in the air at each trail's head, like two rockets following the
/// plane (the in-game picture of 2026-11-30, exports/screenshots/ksa_20261130_123021_1920x1080.png). A contrail is
/// ice: its pieces are given no heat.
/// </summary>
[HarmonyPatch]
internal static class ContrailCold
{
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(PlumeVertex), nameof(PlumeVertex.SetMotion));
        yield return AccessTools.Method(typeof(PlumeVertex), nameof(PlumeVertex.AdvanceTravel));
    }

    private static void Postfix(PlumeVertex __instance)
    {
        if (ContrailHook.IsOurs(__instance.Color)) __instance.Heat = 0f;
    }
}
