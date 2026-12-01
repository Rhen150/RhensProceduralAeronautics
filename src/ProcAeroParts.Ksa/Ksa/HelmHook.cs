using Brutal.Numerics;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Turns the helm frame of this mod's cockpits half a turn about the nose, so the game reads a plane flown
/// from one the right way up (owner, 2026-11-30: the navball upside down off the craft, and the stock
/// navball "at some odd angle in surface mode"; then "can you do your own testing to see if you can fix the
/// navball issue properly?").
///
/// The fault. The helm frame is the control part's own frame (Vehicle.Helm2Body: the part's
/// Asmb2VehicleAsmb). The game reads it as an aircraft's: +X the nose, +Y the right wing, +Z the floor, so
/// -Z is the top. That is fixed by Vehicle.BODY2UPFRAME, which the surface frame (EnuBody) puts in front of
/// east-north-up: X to east, Y to south, Z to down. This mod's cockpits and inline cockpits are modelled
/// with +X the nose and +Z the canopy (every pilot seat's UpAxis is +Z). So a plane built canopy up had the
/// game's top pointing at its belly: the stock attitude readout said ROLL 179 in level flight, and the
/// navball, SpatialHud's off-craft ball and bank, the stock attitude holds and the manual control frame
/// (FlightComputer.Ctrl2Asmb, from Helm2Body) were all upside down.
///
/// The fix is here and not in the parts: turning the cockpits' models over would turn every saved craft's
/// cockpit upside down. A half turn about X keeps the nose and swaps top and bottom, left and right.
/// Only a control part of this mod is turned, and not one controlled from a docking port's connector (the
/// game's own frame for that is the port's). The mod's own flying (WingFlight) takes its axes from the
/// landing gear and the raw keys, never from the helm, so it is not changed by this.
///
/// The second half (Tick). A craft with no control part steers from its own assembly frame, whose +X is
/// the editor's vertical: right for a rocket, but for a plane built lying along the editor's floor it puts
/// the "nose" out of the canopy (the in-game test, 2026-11-30: the Concordia fresh from the vehicle library
/// had no control part, and the game read pitch 101 standing on the runway). The game only sets a control
/// part from a saved game or from the part menu's "Control From Here". So once for each craft flown that has
/// no control part, the mod picks one of its own cockpits the way that menu item does
/// (InputEvents.ChangeControlPartBuffer, which also shows the game's "Controlling from" note). After that the
/// player's choice stands, including choosing none.
/// </summary>
[HarmonyPatch(typeof(Vehicle), nameof(Vehicle.Helm2Body), MethodType.Getter)]
internal static class HelmHook
{
    private static readonly doubleQuat HalfTurn = doubleQuat.CreateFromAxisAngle(double3.UnitX, Math.PI);

    /// <summary>True for a part whose frame has its top on +Z: this mod's cockpits and inline cockpits.</summary>
    public static bool TopIsPlusZ(Part? p) => p is { IsSubPart: false }
        && (p.Id.StartsWith("ProcAeroParts_Cockpit_", StringComparison.Ordinal) || p.Id.StartsWith("ProcAeroParts_Module_", StringComparison.Ordinal));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Vehicle, object> Picked = new();

    /// <summary>Main thread, once a frame: give the flown craft one of the mod's cockpits to steer from, once.</summary>
    public static void Tick()
    {
        if (Off) return;
        Vehicle? v = Program.ControlledVehicle;
        if (v is null || v.IsDisposed || v.ControlPart is not null || Picked.TryGetValue(v, out _)) return;
        Picked.Add(v, new object());
        Part? best = null;
        foreach (Part p in v.Parts.Parts)
        {
            if (!TopIsPlusZ(p) || p.SubtreeModules.Get<Control>().Length == 0) continue;
            // a nose cockpit before an inline one
            if (best is null || (p.Id.StartsWith("ProcAeroParts_Cockpit_", StringComparison.Ordinal) && !best.Id.StartsWith("ProcAeroParts_Cockpit_", StringComparison.Ordinal))) best = p;
        }
        if (best is null) return;
        InputEvents.ChangeControlPartBuffer.Add(new InputEvents.ChangeControlPartData { Vehicle = v, ControlPart = best, ControlConnector = null });
        Log.Info($"controlling '{v.Id}' from its cockpit {best.Id}: it had no control part, so the game steered by the craft's own frame");
    }

    /// <summary>For a test only: the file logs/procaeroparts_nohelm.txt switches the turn and the cockpit pick off for
    /// the whole launch, to compare a flight with and without them.</summary>
    public static readonly bool Off = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Kitten Space Agency", "logs", "procaeroparts_nohelm.txt"));

    private static void Postfix(Vehicle __instance, ref doubleQuat __result)
    {
        if (Off) return;
        if (__instance.ControlConnector is null && TopIsPlusZ(__instance.ControlPart))
            __result = doubleQuat.Concatenate(HalfTurn, __result);
    }
}
