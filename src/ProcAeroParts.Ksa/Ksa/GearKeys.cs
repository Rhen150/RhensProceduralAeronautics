using Brutal.ImGuiApi;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Keys for the controlled craft (when the game has the keyboard): G toggles every gear aboard up or
/// down (as in LTAK), B holds the brakes, KSA's yaw keys steer the steerable gear (full travel below
/// 5 m/s, falling to 15% at 40 m/s, SPEC 7.2, so a fast landing is not twitchy).
///
/// <para>With TAXI on (the WHEELS tab's button; Rhen, 2026-12-05: "can we make the gears driven with a taxi
/// button on the wheel tab?") the game's pitch keys drive the wheels' motors, as W and S drive a KSP rover: pitch
/// down (stick forward) ahead, pitch up astern. Only under TaxiCutOut m/s over the ground, so a flare held after
/// touchdown at landing speed does not ask the motors for anything.</para>
/// </summary>
internal static class GearKeys
{
    public static bool Brake { get; private set; }
    /// <summary>The brake key itself, held: it also holds the airbrake out (WingFlight), which the parking brake does not.</summary>
    public static bool BrakeKey { get; private set; }
    public static float SteerDeg { get; private set; }
    /// <summary>The taxi motors are switched on (the WHEELS tab's TAXI button). Not kept across sessions.</summary>
    public static bool Taxi;
    /// <summary>The taxi motors' command for the controlled craft now: -1 astern to 1 ahead.</summary>
    public static float Drive { get; private set; }
    /// <summary>A command held by the bridge's `taxi` command in place of the keys (for a test), or null.</summary>
    public static float? DriveOverride;
    public const double TaxiCutOut = 1.25 * ProcAeroParts.Physics.GearRuntime.TaxiSpeed;
    private static bool _gWasDown;

    private static readonly AccessTools.FieldRef<Vehicle, ManualControlInputs> Inputs =
        AccessTools.FieldRefAccess<Vehicle, ManualControlInputs>("_manualControlInputs");

    public static void Tick()
    {
        Vehicle? v = Program.ControlledVehicle;
        if (v is null || !Program.IsControlledVehicleActive || ImGui.GetIO().WantCaptureKeyboard)
        {
            Brake = false;
            BrakeKey = false;
            SteerDeg = 0f;
            Drive = v is not null && Taxi && DriveOverride is { } held ? held : 0f;
            return;
        }
        bool g = ImGui.IsKeyDown(ImGuiKey.G);
        if (g && !_gWasDown) GearParts.Set(v, !GearParts.AnyUp(v));
        _gWasDown = g;
        BrakeKey = ImGui.IsKeyDown(ImGuiKey.B);
        Brake = BrakeKey || GearPanel.BrakesOn;
        var flags = Inputs(v).ThrusterCommandFlags;
        float yaw = ((flags & ThrusterMapFlags.YawRight) != 0 ? 1f : 0f) - ((flags & ThrusterMapFlags.YawLeft) != 0 ? 1f : 0f);
        double speed = v.GetSurfaceVelocityCci().Length();
        double share = speed <= 5.0 ? 1.0 : speed >= 40.0 ? 0.15 : 1.0 - 0.85 * (speed - 5.0) / 35.0;
        // The gear's steering angle is positive to the left (toward the part's +Y), as the in-game test
        // confirmed (+30 deg turned the craft left); yaw right steers right.
        SteerDeg = (float)(-yaw * 90.0 * share);             // clamped to each gear's own travel by its runtime
        float pitch = ((flags & ThrusterMapFlags.PitchDown) != 0 ? 1f : 0f) - ((flags & ThrusterMapFlags.PitchUp) != 0 ? 1f : 0f);
        Drive = !Taxi || speed > TaxiCutOut ? 0f : DriveOverride ?? pitch;
    }
}
