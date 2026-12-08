using System.Reflection;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The paint scheme's name beside the game's variant count in the vehicle editor's parts list: "3/7" becomes
/// "3/7 Harrier".
///
/// Why: the game tells a paint variant from its neighbours only by a count and the small picture. Rhen, 2026-12-07,
/// the day every fairing, engine and intake got its schemes, built a craft all in harrier with its gear in albatross
/// (4/7, the scheme with the near-black belly) and reported the gear as "a much darker black than the rest of the
/// grey theme". Nothing on screen had said which of the seven was harrier.
///
/// The text comes from VehicleEditor.PartWindow.VariantCountText (private; KSA 2026.11.16), which both the part's
/// tooltip ("Variant") and its label go through. A part that is not in a scheme keeps the game's text. If the game
/// renames the method, the hook is not applied and the mod's log says so (ProcAeroPartsMod patches class by class).
/// </summary>
[HarmonyPatch]
internal static class VariantNameHook
{
    private static MethodBase TargetMethod() =>
        AccessTools.Method(AccessTools.Inner(typeof(VehicleEditor), "PartWindow"), "VariantCountText", new[] { typeof(PartTemplate) });

    [HarmonyPostfix]
    private static void After(PartTemplate member, ref string __result)
    {
        if (member is null || __result is null) return;
        string scheme = PaintSchemes.Of(member.Id);
        if (scheme.Length == 0 || __result.EndsWith(scheme, StringComparison.OrdinalIgnoreCase)) return;
        __result = $"{__result} {char.ToUpperInvariant(scheme[0])}{scheme[1..]}";
    }
}
