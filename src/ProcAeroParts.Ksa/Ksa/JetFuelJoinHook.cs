using HarmonyLib;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Fuel through a jet engine's surface mount, however the game made the joint (owner, 2026-12-01: "i'm using 2x lynx
/// engines and it doesn't appear like im getting any thrust out of them").
///
/// KSA 2026.11.16 (decompiled Part.cs): a joint carries fuel when the capabilities of its two ends, intersected,
/// include BulkFluid (Connection.HasCapabilities). An end that is a connector has that connector's capabilities; an
/// end that is a part's surface has Part.EndpointCapabilities, which is null for an ordinary part. Two nulls
/// intersect to electricity and service fluid only: no fuel. A surface mount is made through the mounted part's
/// one free ToSurface connector (Part.UnambiguousSurfaceMount), and when it has more than one free, the part itself
/// is the end. The mod's jets have six mount points (top, left and right, front and back, gen_jet_xml.py), so a
/// mirrored copy, which the game mounts that way, was joined by its body: the owner's SimplePassenger_001 had its
/// right engine on a connector and its mirror image on nothing, with no fuel line, the save holding no connector
/// for that joint.
///
/// So a jet engine's own surface counts as carrying everything a fuel port does (the game's own rule for a part
/// with a fuel port and no tank: electricity, bulk fluid, service fluid), and such a joint carries fuel.
/// </summary>
/// <remarks>
/// That alone did not feed it (the take-off test of 2026-12-01: the mirrored engine "reaches 0 tanks"): an engine draws
/// only through its feed connectors (RocketCore.FeedConnectors, from FeedsFrom), and a joint made by the part's body is
/// on none of them. So JetSurfaceMountHook below makes the joint through a mount point in the first place.
/// </remarks>
[HarmonyPatch(typeof(Part), nameof(Part.EndpointCapabilities), MethodType.Getter)]
internal static class JetFuelJoinHook
{
    [HarmonyPostfix]
    private static void After(Part __instance, ref ConnectorCapability? __result)
    {
        if (__result is not null) return;
        Part p = __instance.FullPart;
        if (JetParts.TypeOf(p) is null) return;
        __result = ConnectorCapability.Electricity | ConnectorCapability.BulkFluid | ConnectorCapability.ServiceFluid;
    }
}

/// <summary>
/// A jet engine surface-mounted with more than one mount point free is joined through the free mount point nearest
/// the part it goes on, not by its body. KSA (Part.Connection.ConnectSurfaceMount) uses the mounted part's one free
/// ToSurface connector, and the part itself when there are several (Part.UnambiguousSurfaceMount returns null). The
/// mod's jets have six, so a mirrored engine, and any engine joined again when a craft is loaded (Part.cs: a part with
/// no joint to its tree parent is surface-mounted to it), was joined by its body: on no feed connector, it drew no
/// fuel (the owner's SimplePassenger_001, 2026-12-01: its left Lynx reached no tank and gave no thrust).
/// </summary>
[HarmonyPatch(typeof(Part.Connection), nameof(Part.Connection.ConnectSurfaceMount))]
internal static class JetSurfaceMountHook
{
    [HarmonyPrefix]
    private static bool Before(Part mounted, Part target, ref bool __result)
    {
        try
        {
            if (JetParts.TypeOf(mounted) is null || target is null || mounted.UnambiguousSurfaceMount() is not null) return true;
            Part.Connector? best = null;
            double bestD = double.MaxValue;
            double3 at = target.PositionVehicleAsmb;
            foreach (Part.Connector c in mounted.Connectors)
            {
                if ((c.Flags & Part.Connector.Flag.ToSurface) == 0 || c.Connection is not null) continue;
                double d = (c.PositionVehicleAsmb - at).Length();
                if (d < bestD) { bestD = d; best = c; }
            }
            if (best is null) return true;
            __result = Part.Connection.Connect(best, target);
            return false;
        }
        catch (Exception e)
        {
            Log.Error($"jet surface mount: {e.Message}");
            return true;
        }
    }
}
