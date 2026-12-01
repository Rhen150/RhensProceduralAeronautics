using System.Collections;
using System.Runtime.CompilerServices;
using Brutal.ImGuiApi;
using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Tries this mod's exhaust plumes (ProcAeroPartsExhaustAssets.xml) on whatever engines the flown craft
/// has, from a window in flight. Owner, 2026-11-24: "lets try making some". The jet engines are still
/// Blender models, not parts, so there is nothing of ours to hang a plume on yet; this puts each
/// recipe on a stock engine so its colour, length and shock diamonds can be judged and tuned.
///
/// KSA gives every nozzle a VolumetricExhaustInstance built from its recipe when the craft is made
/// (RocketNozzle's state set-up). Picking a recipe here swaps that instance for one built from ours;
/// "As built" puts the craft's own back. Nothing is saved, and the craft's parts are not changed.
/// </summary>
internal static class PlumePreview
{
    private const string Prefix = "ProcAero_";
    private static List<VolumetricExhaustTemplate>? _ours;
    private static string? _picked;
    private static readonly ConditionalWeakTable<Vehicle, List<VolumetricExhaustInstance?>> Built = new();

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

    public static void Draw()
    {
        Vehicle? v = Program.ControlledVehicle;
        if (v is null || Program.EditorFlag) return;
        if (FlightHud.InUse && !FlightHud.TestOpen) return;     // opened from the flight panel's JETS AND PLUME chip
        List<VolumetricExhaustTemplate> ours = Ours();
        if (ours.Count == 0) return;
        int nozzles = 0;
        var count = v.Parts.RocketNozzles.ModulesAndAllStates.GetEnumerator();
        while (count.MoveNext()) nozzles++;
        if (nozzles == 0) return;
        if (Panel.Begin() && Panel.Section("Plume preview", false))
        {
            ImGui.Text($"Try a plume on this craft's {nozzles} nozzle{(nozzles == 1 ? "" : "s")}. Nothing is saved.");
            if (ImGui.RadioButton("As built", _picked is null)) Apply(v, null);
            foreach (VolumetricExhaustTemplate t in ours)
                if (ImGui.RadioButton(t.Id[Prefix.Length..], _picked == t.Id)) Apply(v, t);
        }
        ImGui.End();
    }

    private static void Apply(Vehicle v, VolumetricExhaustTemplate? recipe)
    {
        List<VolumetricExhaustInstance?> built = Built.GetValue(v, _ => new List<VolumetricExhaustInstance?>());
        bool first = built.Count == 0;
        int i = 0;
        var e = v.Parts.RocketNozzles.ModulesAndAllStates.GetEnumerator();
        while (e.MoveNext())
        {
            var cur = e.Current;
            if (first) built.Add(cur.FxState.VolumetricExhaust);
            cur.FxState.VolumetricExhaust = recipe is null ? (i < built.Count ? built[i] : null) : new VolumetricExhaustInstance(recipe);
            cur.Module.RecomputeVolumetricExhaustLimits(in cur.FxState.VolumetricExhaust);
            i++;
        }
        _picked = recipe?.Id;
        Log.Info($"plume preview: {(recipe is null ? "as built" : recipe.Id)} on {i} nozzles");
    }
}
