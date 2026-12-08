namespace ProcAeroParts.Ksa;

/// <summary>
/// The flight panel's entries in the SpatialHud mod's panel bar (SpatialHud/src/HudChrome.cs, PanelMenu), made by
/// reflection so this mod needs SpatialHud neither to build nor to run (Rhen, 2026-11-28: "it should still be
/// part of our mod so when someone doesn't have spatial UI they can still use that menu"). There is one entry for
/// each tab, FLY, AUTOPILOT, SURFACES, WHEELS and JETS, each with its own icon (Rhen, 2026-12-06: "the bar that
/// shows all tabs for all UI"; one FLIGHT entry stood for the whole panel until then). A tab's icon shows that tab,
/// in the main panel or in its own if it is out, and a second click takes it off the screen (FlightHud.MenuState).
/// With the bar there a closed panel leaves nothing on the screen. Without it a closed panel leaves its icon, as a
/// minimized one does, or there would be no way back (FlightHud.StateNow).
/// </summary>
internal static class PanelMenuLink
{
    private static Func<bool>? _active;
    /// <summary>SpatialHud's switch for the bars' white outline (PanelMenu.BarOutline), if this SpatialHud has one.</summary>
    private static Func<bool>? _outline;

    /// <summary>This mod's bars follow SpatialHud's BARS setting, outline or plain. Without SpatialHud they keep the outline.</summary>
    public static void Sync()
    {
        if (_outline is null) return;
        try { Chrome.Outline = _outline(); }
        catch { _outline = null; }
    }
    private static int _tries;

    /// <summary>SpatialHud's panel menu is on the screen now, so a closed panel can be brought back from it.</summary>
    public static bool Active
    {
        get
        {
            try { return _active?.Invoke() ?? false; }
            catch { return false; }
        }
    }

    /// <summary>Looks for SpatialHud, for the first frames of a flight: the order mods load in is not this mod's to say.</summary>
    public static void Try()
    {
        if (_active is not null || _tries > 120) return;
        _tries++;
        try
        {
            Type? menu = null;
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if ((menu = a.GetType("SpatialHud.PanelMenu", false)) is not null) break;
            if (menu?.GetMethod("Register") is not { } register || menu.GetProperty("Active")?.GetGetMethod() is not { } active) return;
            string[] names = { "FLY", "AUTOPILOT", "SURFACES", "WHEELS", "JETS" }, icons = { "fly", "autopilot", "surfaces", "wheels", "jets" };
            for (int k = 0; k < names.Length; k++)
            {
                int tab = k;
                register.Invoke(null, new object[]
                {
                    "procaero:" + icons[k], names[k], icons[k],
                    (Func<int>)(() => FlightHud.MenuState(tab)),
                    (Action<int>)(state => FlightHud.SetMenuState(tab, state)),
                    (Func<int>)(() => 0),
                });
            }
            _active = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), active);
            if (menu.GetProperty("BarOutline")?.GetGetMethod() is { } outline) _outline = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), outline);
            Log.Info("flight panel: its five tabs are in SpatialHud's panel bar");
        }
        catch (Exception e) { _tries = 1000; Log.Error($"flight panel, panel menu: {e.Message}"); }
    }
}
