using HarmonyLib;
using StarMap.API;

namespace ProcAeroParts.Ksa;

/// <summary>
/// StarMap's entry (docs/parts/19_ksa_mod.md). Patches one class at a time (Airships' finding on the
/// KSA 2026.11 update: PatchAll stops at the first missing target and silently drops every later hook),
/// draws the panel, reads the keys.
/// </summary>
[StarMapMod]
public sealed class ProcAeroPartsMod
{
    private Harmony? _harmony;
    private bool _jetFailed;

    [StarMapAllModsLoaded]
    public void OnAllModsLoaded()
    {
        Log.Info($"ProcAeroParts {typeof(ProcAeroPartsMod).Assembly.GetName().Version} loading");
        try
        {
            GearParts.Load();
            try { JetParts.Load(); }
            catch (Exception e) { Log.Error($"jets: {e}"); }
            _harmony = new Harmony("procaeroparts");
            int failed = 0;
            foreach (Type t in AccessTools.GetTypesFromAssembly(typeof(ProcAeroPartsMod).Assembly))
            {
                if (!t.GetCustomAttributes(typeof(HarmonyPatch), true).Any()) continue;
                try { _harmony.CreateClassProcessor(t).Patch(); }
                catch (Exception e) { failed++; Log.Error($"patch {t.FullName} failed: {(e.InnerException ?? e).Message}"); }
            }
            foreach (var m in _harmony.GetPatchedMethods()) Log.Info($"patched {m.DeclaringType?.Name}.{m.Name}");
            if (failed > 0) Log.Error($"{failed} patch classes failed; the mod is only partly working");
            GearScenario.Load();
            // the KsaBridge commands (hold, gear, stick, scenario), if KsaBridge is installed; found by name, no hard dependency
            BridgeCommands.TryRegister();
            try { SampleAircraft.Install(); }
            catch (Exception e) { Log.Error($"sample aircraft: {e}"); }
        }
        catch (Exception e)
        {
            Log.Error($"loading failed: {e}");
        }
    }

    private static bool _landDrawFailed, _hudFailed;

    [StarMapAfterGui]
    public void OnAfterGui(double dt)
    {
        Perf.OnMainThread();
        using var perfZone = Perf.Zone(Perf.Gui);
        ShapeGuard.Mark();
        Panel.NextFrame();
        try { FlightHud.Draw(); }
        catch (Exception e) { if (!_hudFailed) { _hudFailed = true; Log.Error($"flight hud: {e}"); } }
        try { GearPanel.Draw(); }
        catch (Exception e) { Log.Error($"panel: {e.Message}"); }
        try { WingPanelUi.Draw(); }
        catch (Exception e) { Log.Error($"wing panel: {e.Message}"); }
        WingHandles.Draw();
        MirrorWidget.Draw();
        try { WingFlightPanel.Draw(); }
        catch (Exception e) { Log.Error($"flight panel: {e.Message}"); }
        try { DuctPanelUi.Draw(); }
        catch (Exception e) { DuctPanelUi.LastError = e.Message; Log.Error($"duct panel: {e.Message}"); }
        try { JetParts.Draw(); }
        catch (Exception e) { if (!_jetFailed) { _jetFailed = true; Log.Error($"jet panel: {e}"); } }
        try { AutoLand.Draw(); }
        catch (Exception e) { if (!_landDrawFailed) { _landDrawFailed = true; Log.Error($"autoland path: {e}"); } }
        try { IconSheet.Draw(); }
        catch (Exception e) { IconSheet.Show = false; Log.Error($"icon sheet: {e}"); }
    }

    [StarMapAfterOnFrame]
    public void OnAfterFrame(double t, double dt)
    {
        using var perfZone = Perf.Zone(Perf.AfterFrame);
        ShapeGuard.Mark();
        try { BridgeCommands.TryRegister(); }
        catch (Exception e) { Log.Error($"bridge: {e.Message}"); }
        try { GearKeys.Tick(); GearScenario.Tick(); }
        catch (Exception e) { Log.Error($"keys: {e.Message}"); }
        try { HelmHook.Tick(); }
        catch (Exception e) { Log.Error($"helm: {e.Message}"); }
        try { HeadingHold.Tick(dt); }
        catch (Exception e) { Log.Error($"heading hold: {e}"); }
        try { AutoLand.Tick(dt); }
        catch (Exception e) { AutoLand.Disengage($"it failed: {e.Message}"); Log.Error($"autoland: {e}"); }
        WingParts.AfterFrame();
        DuctParts.AfterFrame();
        try { TextureOnDemand.Tick(); }
        catch (Exception e) { Log.Error($"textures: {e.Message}"); }
    }

    [StarMapUnload]
    public void OnUnload()
    {
        GearStore.Flush(force: true);
        FlightStore.Flush(force: true);
        _harmony?.UnpatchAll("procaeroparts");
    }
}
