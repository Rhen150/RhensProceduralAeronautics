using System.Reflection;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The hover preview of a wing in the editor, stood outward like the placed wing.
///
/// While a part is in the hand over something it can go on, the editor works out a seat for it and
/// writes that onto the part every frame (VehicleEditor.WriteSeat, from its preview target). For a
/// wing that seat can have the span pointing into the craft; the click then put it right
/// (WingPanelUi.PointOutward) and the preview did not. This runs straight after the editor's write
/// and applies the same rule against the part under the cursor (the preview target's ParentPart;
/// the target's type is internal to the game, so it is read by reflection).
/// </summary>
[HarmonyPatch]
internal static class WingPreviewHook
{
    private static readonly FieldInfo? Target = AccessTools.Field(typeof(VehicleEditor), "_previewTarget");
    private static PropertyInfo? _parentPart;
    private static bool _complained;

    private static MethodBase TargetMethod() => AccessTools.Method(typeof(VehicleEditor), "WriteSeat");

    [HarmonyPostfix]
    private static void Postfix(VehicleEditor __instance, Part grabbed)
    {
        try
        {
            if (grabbed is null || !grabbed.Grabbed || !WingParts.Is(grabbed) || Target?.GetValue(__instance) is not { } target) return;
            _parentPart ??= target.GetType().GetProperty("ParentPart");
            if (_parentPart?.GetValue(target) is Part under) WingPanelUi.PreviewOutward(grabbed, under);
        }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"wing hover preview: {e}"); }
        }
    }
}
