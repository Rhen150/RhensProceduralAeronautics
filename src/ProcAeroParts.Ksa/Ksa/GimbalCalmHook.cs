using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Turns down how far the game's stabilisation swings a craft's engine gimbals, for the stability
/// assist's wobble damping (WingFlight; Rhen, 2026-11-25: "for the stabilizer do you think it's
/// possible to adaptively reduce resonant issues from the slower reaction from the engine gimbal and
/// control surfaces? basically reduce the wobble. don't fix it by making the control surfaces or gimbal
/// instant though").
///
/// The game steers gimbals itself (FlightComputer.ComputeTvcControl): out of Manual, its own control
/// law asks for a torque about each axis, shares it between the gimbals and writes each one's command,
/// -1 to 1 of its travel. That law is tuned for a rocket, from the engines' thrust and the craft's
/// inertia. It knows nothing of wings, nor of the mod's control surfaces working the same error at
/// the same moment, so on a winged craft the two can add up to more than the craft can take without
/// swinging.
///
/// Here each gimbal's command is drawn in toward its trim angle (where the thrust passes through the
/// centre of mass) by the craft's factor, 1 for untouched and 0 for held at trim. How fast a gimbal
/// moves is left exactly as the game has it. Manual flying is not touched: the pilot's own keys keep
/// all of the gimbal.
///
/// The factor is kept by the flight computer's VehicleConfig, which the game's worker copies of a
/// flight computer share with the craft's own (FlightComputer's copy constructor), so the factor set
/// on the main thread is the one a worker finds.
/// </summary>
[HarmonyPatch(typeof(FlightComputer), "ComputeTvcControl")]
internal static class GimbalCalmHook
{
    private static readonly ConditionalWeakTable<FlightComputer.VehicleConfigInfo, StrongBox<float>> Factors = new();
    /// <summary>
    /// A second factor, the sideslip limiter's (WingFlight.Prepare): 0 while it is cutting the rudder. This one holds in
    /// Manual as well. A limiter that held the rudder and left the nozzle free held nothing: the game swings the nozzle
    /// from the same yaw key, and at 65 m/s the Viper's nozzle outweighs its fin (2026-12-05).
    /// </summary>
    private static readonly ConditionalWeakTable<FlightComputer.VehicleConfigInfo, StrongBox<float>> Holds = new();
    private static bool _complained;

    /// <summary>Main thread: how much of the gimbals' swing the sideslip limiter leaves on this craft, 0 to 1, in every attitude mode.</summary>
    public static void SetHold(FlightComputer computer, float factor)
    {
        if (computer.VehicleConfig is not { } config) return;
        if (factor >= 0.999f && !Holds.TryGetValue(config, out _)) return;
        Holds.GetValue(config, _ => new StrongBox<float>(1f)).Value = Math.Clamp(factor, 0f, 1f);
    }

    /// <summary>Main thread: how much of the gimbals' swing the game's stabilisation keeps on this craft, 0 to 1.</summary>
    public static void Set(FlightComputer computer, float factor)
    {
        if (computer.VehicleConfig is not { } config) return;
        if (factor >= 0.999f && !Factors.TryGetValue(config, out _)) return;
        Factors.GetValue(config, _ => new StrongBox<float>(1f)).Value = Math.Clamp(factor, 0f, 1f);
    }

    [HarmonyPostfix]
    private static void After(FlightComputer __instance, ref FlightComputerOutput outputs)
    {
        try
        {
            if (__instance.VehicleConfig is not { } config) return;
            float factor = __instance.AttitudeMode != FlightComputerAttitudeMode.Manual && Factors.TryGetValue(config, out StrongBox<float>? box) ? box.Value : 1f;
            if (Holds.TryGetValue(config, out StrongBox<float>? held)) factor *= held.Value;
            if (factor >= 0.999f) return;
            Span<GimbalController> gimbals = CollectionsMarshal.AsSpan(config.Gimbals);
            float2[] trims = __instance.Tvcs.TrimAngles;
            float[] thrusts = __instance.Tvcs.Thrusts;
            for (int i = 0; i < gimbals.Length && i < trims.Length && i < thrusts.Length; i++)
            {
                if (thrusts[i] <= 0f) continue;
                var slot = outputs.Gimbals.GetModuleAndNewState(gimbals[i]);
                float maxY = gimbals[i].Gimbal.AxisY.MaxAngle, maxZ = gimbals[i].Gimbal.AxisZ.MaxAngle;
                float trimY = maxY > 0f ? trims[i].X / maxY : 0f, trimZ = maxZ > 0f ? trims[i].Y / maxZ : 0f;
                slot.State.CommandY = Math.Clamp(trimY + (slot.State.CommandY - trimY) * factor, -1f, 1f);
                slot.State.CommandZ = Math.Clamp(trimZ + (slot.State.CommandZ - trimZ) * factor, -1f, 1f);
            }
        }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"gimbal calm hook failed, further errors suppressed: {e}"); }
        }
    }
}
