using System.Collections;
using System.Runtime.CompilerServices;
using Brutal.ImGuiApi;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// This mod's exhaust plume recipes (ProcAeroPartsExhaustAssets.xml), as the game's library holds them. The jets'
/// afterburner plume is built from one (JetParts). Until 2026-12-08 this was the plume preview, a window that put
/// each recipe on a stock engine for tuning (Rhen, 2026-11-24: "lets try making some"); Rhen had it taken out
/// before the release, 2026-12-08: "lets remove plume preview from the mods, that was just a test".
/// </summary>
internal static class ExhaustRecipes
{
    private const string Prefix = "ProcAero_";
    private static List<VolumetricExhaustTemplate>? _ours;

    /// <summary>This mod's recipes, read once from the game's library. Logged, so a file left out of mod.toml shows.</summary>
    public static List<VolumetricExhaustTemplate> Ours()
    {
        if (_ours != null) return _ours;
        _ours = new List<VolumetricExhaustTemplate>();
        object? all = AccessTools.Field(typeof(ModLibrary), "AllExhaustTemplates")?.GetValue(null);
        if (all?.GetType().GetMethod("GetList")?.Invoke(all, null) is IEnumerable list)
            foreach (object o in list)
                if (o is VolumetricExhaustTemplate t && t.Id.StartsWith(Prefix, StringComparison.Ordinal)) _ours.Add(t);
        if (_ours.Count == 0) Log.Error("no ProcAero_ exhaust recipes in the game's library: is ProcAeroPartsExhaustAssets.xml listed in mod.toml?");
        else Log.Info($"exhaust recipes loaded: {string.Join(", ", _ours.Select(t => t.Id))}");
        return _ours;
    }
}
