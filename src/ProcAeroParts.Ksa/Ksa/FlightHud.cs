using System.Globalization;
using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;
using ProcAeroParts.Geometry;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The mod's flight menu, drawn in the look of the SpatialHud mod (Rhen, 2026-11-28: "can you make
/// proc-aero parts have a similar style of UI for the in flight menu? it should still be part of our mod so
/// when someone doesn't have spatial UI they can still use that menu though"). It needs nothing from
/// SpatialHud: the drawing (HudPen) is copied, not shared.
///
/// <para>Rebuilt 2026-12-04 from the concepts Rhen passed (https://claude.ai/artifact/KC1mnNWzjF7iTThZERv8FK):
/// one menu with five tabs. FLY is what shows in flight and is kept as plain as it can be: who is flying
/// (MANUAL, RATE, HEADING, AUTOLAND), the switches, the limits and the jets' thrust. Everything
/// optional shows only under the pointer (Rhen: "details that are optional should only show up on hover"):
/// the heading's arrows, and a few words on what a row is. AUTOPILOT, SURFACES, WHEELS and JETS hold the setup
/// that is rarely touched, which had been the OPEN column and the old window.</para>
///
/// <para>Reworked 2026-12-04 (later the same day) from the mock-ups Rhen went through
/// (https://claude.ai/artifact/RnSRgf7rf6xcfi7Trg1Cpk). Three rules came out of that and hold for every tab.
/// (1) Few words: a label is one or two, and a sentence is the exception. (2) An explanation shows only while
/// the pointer is on the row's name, and only in room the row already has, so no panel changes size with the
/// pointer (Hint, LimitRow, Setting): "it shouldn't make the menu taller (you can put it between pitch and 1.2g
/// for example)". (3) The standard flight term, never a homemade description of it: "max bank", "g load",
/// "glide slope", "reciprocal", not "the most it may lean" (Rhen: "'the wings can carry 6.1g now' is a very odd
/// way to phrase it").</para>
///
/// <para>Any tab but FLY can be separated into a panel of its own (the button at the strip's right end) and
/// put back by the cross on its bar or by clicking its name in the strip, which stays there boxed. Each panel's
/// place, size and black are kept in My Games/Kitten Space Agency/ProcAeroParts/flight_panel.txt, where
/// <c>classic = true</c> brings back the old window in flight.</para>
///
/// <para>Since 2026-12-06 each panel has the top bar every panel of Rhen's mods has (Chrome.cs, a copy of
/// SpatialHud's: icon, title, and at the right opacity, scale, minimize, close), in place of the move cross, scale
/// corner and fade grip it had under its last row (Rhen: "remove all of the yellow move markers and add the scale
/// marker and the transparency marker to the bars"). A panel is moved by pulling its bar. Minimized, a panel is its
/// icon where the bar began. The main panel can be closed, and SpatialHud's panel bar brings it back
/// (PanelMenuLink); the cross on a separated tab's bar puts the tab back in the strip. Each tab has an icon of its
/// own on that bar (MenuState, SetMenuState).</para>
///
/// <para>A number that can be dragged can also be typed: a double-click opens a small box over it, Enter sets
/// it, Escape or a click away leaves it.</para>
/// </summary>
internal static class FlightHud
{
    /// <summary>The panel was drawn this frame: the old window's flight sections stand down.</summary>
    public static bool InUse { get; private set; }
    /// <summary>The old window is open for the two test sections, jets and plume.</summary>
    public static bool TestOpen;
    /// <summary>For the in-game test's picture: every row of FLY drawn, as if the pointer were on the panel, without the player's choices being changed or saved.</summary>
    public static bool ForceOpen;
    /// <summary>For the in-game check: every row's explanation drawn as if the pointer were on its name (Hint notes one that does not fit as a fault).</summary>
    public static bool ForceHints;

    /// <summary>For the in-game check: the tab the main panel shows whatever the player picked (-1: theirs), and every other tab out in a panel of its own. Nothing is saved.</summary>
    public static int TestTab = -1;
    public static bool TestAllOut;
    /// <summary>
    /// The check for words drawn over one another or past a panel's edge, while Checking is on: each fault once, as
    /// "TAB: 'this' over 'that'". Read and cleared by the bridge's `panel` command.
    /// </summary>
    public static bool Checking;
    public static readonly SortedSet<string> Faults = new();

    private enum Tab { Fly, Auto, Surf, Wheels, Jets }
    private static readonly string[] TabNames = { "FLY", "AUTOPILOT", "SURFACES", "WHEELS", "JETS" };
    private static readonly string[] TabKeys = { "fly", "auto", "surfaces", "wheels", "jets" };

    /// <summary>One panel's own place (a share of the screen, its top right corner), size and backing; a tab's, while it is out.</summary>
    private sealed class Pane
    {
        public Vector2? Place;
        public float Scale = 1f, Backing = 0.6f;
        public (Vector2 Min, Vector2 Max)? Box;
        public bool Out;
        /// <summary>0 open, 1 minimized (only its icon, where its bar began), 2 closed (the main panel only: nothing, and the panel menu brings it back).</summary>
        public int State;
    }
    /// <summary>The icon on each panel's bar, a name in Icons.cs: the main panel's, then each tab's when it is out.</summary>
    private static readonly string[] PaneIcons = { "fly", "autopilot", "surfaces", "wheels", "jets" };
    /// <summary>A short name for the bar control under the pointer, written beside the pointer at the end of the frame.</summary>
    private static string? _tip;

    /// <summary>Which tabs the craft flown has something for (FLY always; WHEELS only with gear, and so on), as of the last frame drawn. For <see cref="MenuState"/>.</summary>
    private static readonly bool[] TabThere = new bool[5];

    /// <summary>
    /// For SpatialHud's panel bar, which has an icon for each tab (Rhen, 2026-12-06: "the bar that shows all tabs for
    /// all UI"; the canvas's row begins FLY, AUTOPILOT, SURFACES, WHEELS, JETS). A tab's state is what the player
    /// sees of it: 0 while it is on the screen, 1 while the panel it is in is minimized, 2 while it is not shown at
    /// all, and -1 while the craft flown has nothing for it. A tab is on the screen when it is the one the main panel
    /// shows, or when it is out in a panel of its own.
    /// </summary>
    public static int MenuState(int tab)
    {
        if (!InUse || tab < 0 || tab >= Panes.Length || !TabThere[tab]) return -1;
        if (tab > 0 && Panes[tab].Out) return Math.Min(Panes[tab].State, 1);
        return (int)_tab == tab || (tab == 0 && MainShowsFly()) ? Panes[0].State : 2;
    }

    /// <summary>The main panel shows FLY although another tab is picked: the picked one is out in its own panel, or the craft has nothing for it.</summary>
    private static bool MainShowsFly() => _tab != Tab.Fly && (Panes[(int)_tab].Out || !TabThere[(int)_tab]);

    /// <summary>
    /// The panel bar's click on a tab's icon. Opening (0) a tab that is out opens its own panel; any other is picked in
    /// the main panel, which is opened. Closing (2) a tab that is out puts it back in the strip without picking it, so
    /// it is off the screen; closing the tab the main panel shows closes the main panel.
    /// </summary>
    public static void SetMenuState(int tab, int state)
    {
        if (tab < 0 || tab >= Panes.Length) return;
        if (state <= 0)
        {
            if (tab > 0 && Panes[tab].Out) Panes[tab].State = 0;
            else { _tab = (Tab)tab; Panes[0].State = 0; Panes[0].Box = null; }
        }
        else if (tab > 0 && Panes[tab].Out) { Panes[tab].Out = false; Panes[tab].State = 0; }
        else { Panes[0].State = 2; Panes[0].Box = null; }
        Save();
    }

    /// <summary>
    /// What a panel is drawn as now. The test switches show every panel open whatever the player chose. A closed main
    /// panel with no panel menu on the screen (SpatialHud off or not installed) is drawn minimized, so it can be opened.
    /// </summary>
    private static int StateNow(int index)
    {
        if (ForceOpen || ForceHints || Checking || TestAllOut || TestTab >= 0) return 0;
        int state = index == 0 ? Panes[0].State : Math.Min(Panes[index].State, 1);
        return state == 2 && !PanelMenuLink.Active ? 1 : state;
    }

    private static readonly Pane[] Panes = { new(), new(), new(), new(), new() };
    private static Tab _tab = Tab.Fly;

    private static bool _classic, _loaded, _landPick;
    private static int _gearPick;

    private static readonly HudPen P = new();
    private sealed record Typing(string Now, Action<double> Set);
    private sealed record Hit(string Id, Vector2 Min, Vector2 Max, Action? Click, Action<Vector2>? Drag, Typing? Type = null);
    private static readonly List<Hit> Hits = new();
    private static string? _dragId;
    private static Vector2 _mouse, _vpMin, _vpSize;
    private static float s = 1f;

    /// <summary>The row under the pointer (this frame, and the last: hover-only controls are drawn from the last).</summary>
    private static string _hotNow = "", _hotWas = "";
    /// <summary>When roll and yaw last had a real load on them (game seconds): their bars stay a while after.</summary>
    /// <summary>The autolander's last reason for stopping, and when it was first seen: it is shown on FLY for a while.</summary>
    private static string _whySeen = "";
    private static double _whyAt = -1e9;

    /// <summary>The turn rate flown now, degrees a second: the track's change between frames, smoothed over half a second.</summary>
    private static double _turnNow, _turnHdg = double.NaN, _turnAt;

    /// <summary>
    /// HEADING's three ready-made turn limits: the bank and the turn rate the hold may use. NORMAL is the hold's own
    /// defaults (HeadingHold.MaxBankDeg, TurnRateDeg), GENTLE half a standard rate turn, SHARP the most the two settings
    /// allow. Any other pair shows as CUSTOM.
    /// </summary>
    private static readonly (string Name, double BankDeg, double TurnDeg)[] TurnPresets = { ("GENTLE", 30.0, 1.5), ("NORMAL", 55.0, 3.0), ("SHARP", 60.0, 6.0) };

    /// <summary>The box a double-click opened over a number, or null.</summary>
    private static (Vector2 At, double Value, Action<double> Set, int Frames)? _typing;

    private static readonly Rgb Ink = new(0xff, 0xff, 0xff), Dim = new(0xc8, 0xcd, 0xd6), Amber = new(0xff, 0xc8, 0x57),
        Blue = new(0x5a, 0xa9, 0xff), Yellow = new(0xff, 0xd8, 0x4a), Warn = new(0xff, 0x5d, 0x4d);
    private const float DimA = 0.75f;

    private const float W = 330f, Gap = 36f;

    private static readonly string FilePath = Path.Combine(
        global::KSA.Constants.DocumentsFolderPath /* the profile; a Borea instance moves it */, "ProcAeroParts", "flight_panel.txt");

    private sealed record Ctx(Vehicle V, WingFlight.Flight? Fl, bool Wings, List<(Part Part, GearParts.Type Type, GearParts.Unit Unit)> Gear,
        List<(Part Part, JetParts.Type Type, JetParts.Unit Unit)> Jets);

    public static void Draw()
    {
        InUse = false;
        if (!_loaded) Load();
        PanelMenuLink.Try();
        PanelMenuLink.Sync();
        if (_classic || Program.Editor is not null || Program.EditorFlag) return;
        Vehicle? v = Program.ControlledVehicle;
        if (v is null || v.IsDisposed) return;
        WingFlight.Flight? fl = WingFlight.FlightOf(v);
        bool wings = fl is { WingCount: > 0 };
        var gear = GearParts.Gear(v).ToList();
        var jets = JetParts.Jets(v);
        if (!wings && gear.Count == 0 && jets.Count == 0) return;
        InUse = true;
        var c = new Ctx(v, fl, wings, gear, jets);

        // keep a gear that has just failed remembered as broken (the old window did this)
        foreach (var (_, _, unit) in gear)
            if (unit.Runtime.Broken != unit.StoredBroken) { unit.StoredBroken = unit.Runtime.Broken; GearStore.Remember(unit.StoreKey, unit); }

        Hits.Clear();
        _tip = null;
        _hotWas = _hotNow; _hotNow = "";
        float2 mp = ImGui.GetMousePos();
        _mouse = new Vector2(mp.X, mp.Y);

        Tab picked = TestTab >= 0 && TestTab < Panes.Length ? (Tab)TestTab : _tab;
        Tab main = Available(picked, c) && !IsOut((int)picked) ? picked : Tab.Fly;
        for (int k = 0; k < Panes.Length; k++) TabThere[k] = Available((Tab)k, c);
        DrawPane(0, main, c);
        // A tab that is out has its own icon on SpatialHud's panel bar, so it stays when the main panel is closed.
        // Without that bar a closed main panel is drawn minimized (StateNow), and the tabs that are out stay as well.
        for (int k = 1; k < Panes.Length; k++)
            if (IsOut(k) && Available((Tab)k, c)) DrawPane(k, (Tab)k, c);
        if (_tip is { } tip && _dragId is null)
        {
            float ts = Math.Clamp(_vpSize.Y / 1080f, 0.8f, 1.7f);
            P.Text(_mouse + new Vector2(14f, 20f) * ts, tip, Ink, 1f, 10f * ts);
        }

        Interact();
        DrawTyping();
        FlightStore.Flush();
        GearStore.Flush();
    }

    /// <summary>Whether a tab is in a panel of its own (FLY never is).</summary>
    private static bool IsOut(int k) => k > 0 && (TestAllOut || Panes[k].Out);

    private static bool Available(Tab t, Ctx c) => t switch
    {
        Tab.Fly => true,
        Tab.Auto or Tab.Surf => c.Wings,
        Tab.Wheels => c.Gear.Count > 0,
        Tab.Jets => c.Jets.Count > 0,
        _ => false,
    };

    /// <summary>One panel: the main one (index 0, with the tab strip) or a tab that is out.</summary>
    private static void DrawPane(int index, Tab content, Ctx c)
    {
        Pane pane = Panes[index];
        ImGuiViewportPtr vp = ImGui.GetMainViewport();
        s = Math.Clamp(vp.Size.Y / 1080f, 0.8f, 1.7f) * pane.Scale;
        Vector2 vpMin = new(vp.Pos.X, vp.Pos.Y), vpSize = new(vp.Size.X, vp.Size.Y);
        _vpMin = vpMin; _vpSize = vpSize;
        Vector2 home = vpMin + new Vector2(vpSize.X - 40f * s, vpSize.Y * 0.56f);
        if (index > 0) home = vpMin + new Vector2(vpSize.X - 40f * s - (W + Gap) * s, vpSize.Y * 0.2f + (index - 1) * 40f * s);
        Vector2 a = pane.Place is { } pl ? vpMin + pl * vpSize : home;
        P.Begin(ImGui.GetBackgroundDrawList());
        int state = StateNow(index);
        if (state == 2) return;
        float bar = MathF.Round(Chrome.BarHeight * s);
        string title = index == 0 ? "FLIGHT" : TabNames[index];
        if (state == 1)
        {
            // minimized: the icon where the bar began (the bar of the frame before, or where a panel at this place would start)
            Vector2 at = pane.Box is { } mb ? mb.Min - new Vector2(0f, bar) : new Vector2(a.X - (W + 12f) * s, a.Y - 2f * s - bar);
            Chrome.Spot spot = Chrome.Mini(P, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), s, PaneIcons[index], 0, pane.Backing, _mouse);
            Hits.Add(new Hit($"open{index}", spot.Min, spot.Max, () => { pane.State = 0; Save(); }, null));
            if (spot.Has(_mouse)) _tip = title;
            return;
        }
        bool paneHot = ForceOpen;
        if (pane.Box is { } box)
        {
            P.RectFilled(box.Min, box.Max, new Rgb(0, 0, 0), pane.Backing);
            // The bar, on top of the black. The whole of it moves the panel; its controls, added after it, win the click
            // where they are (Interact takes the last hit under the pointer).
            Vector2 bmin = new(box.Min.X, box.Min.Y - bar);
            // Never above the game's view (it starts under the game's own menu bar): a panel left at the very top, a
            // place saved before there were bars, keeps a bar that can be reached, lying over its own top edge.
            if (Program.MainViewport is { } view) bmin.Y = MathF.Max(bmin.Y, MathF.Round(view.Position.Y));
            string? held = _dragId == $"fade{index}" ? "fade" : _dragId == $"scale{index}" ? "scale" : null;
            Chrome.BarSpots b = Chrome.Bar(P, bmin, box.Max.X - box.Min.X, s, PaneIcons[index], title, null, pane.Backing, _mouse, held);
            Hits.Add(new Hit($"move{index}", b.Bar.Min, b.Bar.Max, null, d =>
            {
                Vector2 now = (pane.Place is { } p ? vpMin + p * vpSize : a) + d;
                pane.Place = Vector2.Clamp((now - vpMin) / vpSize, Vector2.Zero, Vector2.One);
            }));
            Hits.Add(new Hit($"fade{index}", b.Fade.Min, b.Fade.Max, null, d => pane.Backing = Math.Clamp(pane.Backing + (d.X - d.Y) * 0.006f, 0f, 1f)));
            Hits.Add(new Hit($"scale{index}", b.Scale.Min, b.Scale.Max, null, d => pane.Scale = Math.Clamp(pane.Scale + (d.X + d.Y) * 0.004f, 0.6f, 2.2f)));
            Hits.Add(new Hit($"min{index}", b.Minimize.Min, b.Minimize.Max, () => { pane.State = 1; Save(); }, null));
            int k = index;
            // the cross: the main panel is closed; a separated tab goes back into the strip (its BACK button until 2026-12-06)
            Hits.Add(new Hit($"close{index}", b.Close.Min, b.Close.Max, () =>
            {
                if (k == 0) Panes[0].State = 2;
                else { Panes[k].Out = false; _tab = (Tab)k; }
                Save();
            }, null));
            if (Chrome.Tip(b, _mouse, pane.Backing, null) is { } tip) _tip = index > 0 && tip == "CLOSE" ? "DOCK" : tip;
            paneHot |= _mouse.X >= box.Min.X && _mouse.X <= box.Max.X && _mouse.Y >= bmin.Y && _mouse.Y <= box.Max.Y;
        }
        P.ResetBounds();   // the backing and the bar are not part of what the backing has to cover

        float x0 = a.X - W * s, y = a.Y + 8f * s;
        if (Checking) P.Seen = new();
        if (index == 0) y = TabStrip(c, content, x0, y, a.X);

        y = content switch
        {
            Tab.Fly => Fly(c, index, x0, y, a.X, paneHot),
            Tab.Auto => Autopilot(c, index, x0, y, a.X),
            Tab.Surf => Surfaces(c, index, x0, y, a.X),
            Tab.Wheels => Wheels(c, index, x0, y, a.X),
            Tab.Jets => JetsTab(c, index, x0, y, a.X),
            _ => y,
        };

        if (P.Seen is { } seen) { Check(TabNames[(int)content], seen, x0, a.X); P.Seen = null; }

        // where the black goes next frame: round everything drawn this frame (HudPen's bounds), with a margin; square
        // corners (Rhen, 2026-12-04: "i prefer sharp corners for the black background UI")
        if (P.HasBounds)
        {
            Vector2 bn = P.BoundsMin - new Vector2(12f, 10f) * s, bx = P.BoundsMax + new Vector2(12f, 8f) * s;
            // whole pixels, so the bar on top of it meets it with no seam
            pane.Box = (new Vector2(MathF.Floor(bn.X), MathF.Floor(bn.Y)), new Vector2(MathF.Ceiling(bx.X), MathF.Ceiling(bx.Y)));
        }
    }

    // ---------- the tab strip ----------
    private static float TabStrip(Ctx c, Tab shown, float x0, float y, float right)
    {
        float x = x0;
        for (int k = 0; k < TabNames.Length; k++)
        {
            Tab t = (Tab)k;
            if (!Available(t, c)) continue;
            bool lit = t == shown, isOut = IsOut(k);
            int kk = k;
            float w = P.Text(new Vector2(x, y), TabNames[k], lit ? Ink : Dim, lit ? 1f : DimA, 11f * s);
            Vector2 min = new(x - 3f * s, y - 8f * s), max = new(x + w + 3f * s, y + 8f * s);
            if (lit) P.Line(new Vector2(x, y + 9f * s), new Vector2(x + w, y + 9f * s), Ink, 1f);
            if (isOut) P.Rect(min, max, Dim, 0.6f);
            Hits.Add(new Hit("tab" + k, min, max, () =>
            {
                if (Panes[kk].Out) Panes[kk].Out = false;
                _tab = (Tab)kk;
                Save();
            }, null));
            x += w + 16f * s;
        }
        // separate the tab shown into a panel of its own (FLY stays: the main panel always has something in it)
        if (shown != Tab.Fly)
        {
            Vector2 c0 = new(right - 9f * s, y - 4.5f * s), c1 = c0 + new Vector2(9f, 9f) * s;
            P.Rect(c0, c1, Dim, 0.8f);
            P.Line(c0 + new Vector2(4f, 5f) * s, c1 + new Vector2(2f, -11f) * s, Ink, 0.9f);
            P.Line(c1 + new Vector2(-2f, -11f) * s, c1 + new Vector2(2f, -11f) * s, Ink, 0.9f);
            P.Line(c1 + new Vector2(2f, -11f) * s, c1 + new Vector2(2f, -7f) * s, Ink, 0.9f);
            int k = (int)shown;
            Hits.Add(new Hit("separate", c0 - new Vector2(4f, 6f) * s, c1 + new Vector2(4f, 4f) * s, () =>
            {
                PutOut(k);
                _tab = Tab.Fly;
                Save();
            }, null));
        }
        P.Line(new Vector2(x0, y + 9f * s), new Vector2(right, y + 9f * s), Ink, 0.22f);
        return y + 26f * s;
    }

    /// <summary>
    /// Separates a tab into a panel of its own. The first time, the panel goes beside the main one, clear of it and of the
    /// panels already out, at the main panel's size and backing: left of them, or under the main panel where there is no
    /// room at the left. It had a fixed place near the screen's right edge, and came out on top of a main panel that had
    /// been moved or made bigger, its words through the main panel's (Rhen, 2026-12-04: "there's overlapping text").
    /// A panel the player has placed keeps its place.
    /// </summary>
    private static void PutOut(int k)
    {
        Pane pane = Panes[k], main = Panes[0];
        pane.Out = true;
        if (pane.Place is not null || main.Box is not { } mb || _vpSize.X < 1f || _vpSize.Y < 1f) return;
        pane.Scale = main.Scale;
        pane.Backing = main.Backing;
        float sn = Math.Clamp(_vpSize.Y / 1080f, 0.8f, 1.7f) * pane.Scale, gap = 14f * sn;
        float left = mb.Min.X, low = mb.Max.Y;
        for (int j = 1; j < Panes.Length; j++)
            if (j != k && Panes[j].Out && Panes[j].Box is { } ob) { left = MathF.Min(left, ob.Min.X); low = MathF.Max(low, ob.Max.Y); }
        // a panel's place is its top right corner; its black reaches 12 past that to the right and 10 over it (DrawPane)
        Vector2 a = new(left - gap - 12f * sn, mb.Min.Y + 10f * sn);
        if (a.X - (W + 12f) * sn < _vpMin.X + 8f) a = new Vector2(mb.Max.X - 12f * sn, low + gap + (10f + Chrome.BarHeight) * sn);
        pane.State = 0;
        pane.Place = Vector2.Clamp((a - _vpMin) / _vpSize, Vector2.Zero, Vector2.One);
    }

    /// <summary>A name cut to fit a width, with two dots where it was cut.</summary>
    private static string Fit(string text, float size, float width)
    {
        if (P.TextWidth(text, size) <= width) return text;
        int n = text.Length;
        while (n > 1 && P.TextWidth(text[..n] + "..", size) > width) n--;
        return text[..n] + "..";
    }

    // ---------- FLY ----------
    private static float Fly(Ctx c, int pane, float x0, float y, float right, bool paneHot)
    {
        Vehicle v = c.V;
        FlightStore.Craft? set = c.Wings ? FlightStore.For(c.Fl!.StoreKey) : null;
        double now = Universe.GetElapsedSeconds();

        // who is flying: MANUAL (nothing helps; the T key's off), RATE (the game's assist), HEADING (HeadingHold),
        // AUTOLAND. The lit one is the one that flies the craft now. With no wing of this mod aboard there is no mode.
        bool assistOn = v.FlightComputer.AttitudeMode != FlightComputerAttitudeMode.Manual;
        string mode = !c.Wings ? "" : AutoLand.Flying ? "AUTOLAND" : !assistOn ? "MANUAL" : HeadingHold.Heading ? "HEADING" : "RATE";

        if (c.Wings)
        {
            void ToggleAssist() => InputEvents.VehicleInputBuffer.Add(new InputEvents.VehicleInputData { Vehicle = v, Action = InputAction.ToggleStabilization, KeyAction = Brutal.GlfwApi.GlfwKeyAction.Press });
            void StopLanding() { if (AutoLand.Flying) AutoLand.Disengage("stopped by the pilot"); }
            float x = x0;
            x += P.Text(new Vector2(x, y), "MODE", Dim, DimA, 11f * s) + 14f * s;
            float under = x;          // what belongs to the lit mode starts under the first mode's name
            x += Pick("m-manual", x, y, "MANUAL", mode == "MANUAL", () => { StopLanding(); if (assistOn) ToggleAssist(); }) + 12f * s;
            x += Pick("m-rate", x, y, "RATE", mode == "RATE", () => { StopLanding(); HeadingHold.Heading = false; if (!assistOn) ToggleAssist(); Save(); }) + 12f * s;
            x += Pick("m-heading", x, y, "HEADING", mode == "HEADING", () =>
            {
                StopLanding();
                HeadingHold.Heading = true;
                HeadingHold.Arm(v);
                if (!assistOn) ToggleAssist();
                Save();
            }) + 12f * s;
            Pick("m-autoland", x, y, "AUTOLAND", mode == "AUTOLAND" || _landPick, () =>
            {
                if (AutoLand.Flying) return;
                var strips = AutoLand.Strips(v);
                if (strips.Count == 1) { _landPick = false; AutoLand.Engage(v, strips[0]); }
                else _landPick = !_landPick;
            });
            y += 20f * s;

            if (_landPick && !AutoLand.Flying)
            {
                y = StripList(v, pane, x0 + 14f * s, y, right, 3);
                if (AutoLand.Strips(v).Count == 0) _landPick = false;
            }

            if (mode == "HEADING")
            {
                // Two lines, and never a third with the pointer. The first names the two targets. The second has each
                // target in white (its arrows show under the pointer) and beside it, in grey, what the craft flies now,
                // as a bare number. It was "hdg 127 climb +5" over a line "now 130, climbing +0.0 deg, +0.0 m/s", with
                // CURRENT and LEVEL under the pointer (Rhen, 2026-12-04: "'use what it flies now' and 'level off' is a bit
                // too wordy and doesn't really clearly explain what it does", "the heading 'now 130' only should say '130'
                // same with climb"). LEVEL is gone: it set the climb to 0, which the climb's own arrows do. CURRENT is
                // SYNC and is always there. What each thing is shows on the first line, under the pointer only.
                bool hot = _hotWas == "heading" || ForceOpen;
                float cx = x0 + 160f * s, top = y - 9f * s;
                float lw1 = P.Text(new Vector2(x0, y), "HEADING", Dim, DimA, 10.5f * s);
                float lw2 = P.Text(new Vector2(cx, y), "CLIMB", Dim, DimA, 10.5f * s);
                float labels = y;
                y += 18f * s;
                float sw = Chip("take", new Vector2(right, y), "SYNC", Ink, true, HeadingHold.TakeCurrent, 1f);
                bool onSync = Over(new Vector2(right - sw, y - 8f * s), new Vector2(right, y + 8f * s));
                // LOCK, above SYNC: T leaves the targets as set (HeadingHold.Lock)
                float kw = Check("hold-lock", new Vector2(right, labels), "LOCK", HeadingHold.Lock, () => { HeadingHold.Lock = !HeadingHold.Lock; Save(); });
                Hint(hot, x0 + lw1 + 8f * s, cx - 8f * s, labels, "grey: current");
                Hint(hot, cx + lw2 + 8f * s, right - kw - 8f * s, labels, onSync ? "match current" : "flight path angle");
                float hx = x0;
                hx += Number("hdg", hx, y, "", string.Create(CultureInfo.InvariantCulture, $"{HeadingHold.HeadingDeg:000}"), "", hot,
                    d => HeadingHold.HeadingDeg = HeadingHold.Limited(Math.Round(HeadingHold.HeadingDeg / 5.0) * 5.0 + d * 5.0),
                    d => HeadingHold.HeadingDeg = HeadingHold.Limited(HeadingHold.HeadingDeg + d * 0.5),
                    HeadingHold.HeadingDeg, val => HeadingHold.HeadingDeg = ((val % 360.0) + 360.0) % 360.0, true, size: 14f) + 6f * s;
                P.Text(new Vector2(hx, y), string.Create(CultureInfo.InvariantCulture, $"{HeadingHold.NowHeadingDeg:000}"), Dim, DimA, 12f * s);
                double nowDeg = HeadingHold.Flying ? HeadingHold.NowClimbDeg : 0.0;
                hx = cx;
                hx += Number("climb", hx, y, "", string.Create(CultureInfo.InvariantCulture, $"{HeadingHold.ClimbDeg:+0;-0;0}"), "", hot,
                    d => HeadingHold.ClimbDeg = Math.Clamp(Math.Round(HeadingHold.ClimbDeg) + d, -90.0, 90.0),
                    d => HeadingHold.ClimbDeg = Math.Clamp(HeadingHold.ClimbDeg + d * 0.05, -90.0, 90.0),
                    HeadingHold.ClimbDeg, val => HeadingHold.ClimbDeg = Math.Clamp(val, -90.0, 90.0), true, "-90", 14f) + 6f * s;
                P.Text(new Vector2(hx, y), string.Create(CultureInfo.InvariantCulture, $"{nowDeg:+0.0;-0.0;0.0}"), Dim, DimA, 12f * s);
                Hot("heading", top, y + 9f * s, x0, right);
                y += 20f * s;
                // what the hold is doing, when that is not simply what was asked
                string line = HeadingHold.Flying && HeadingHold.Takeoff.Length > 0 ? HeadingHold.Takeoff
                    : HeadingHold.Flying && HeadingHold.Easing.Length > 0 ? string.Create(CultureInfo.InvariantCulture, $"CLIMB {HeadingHold.ClimbFlownDeg:+0;-0;0} OF {HeadingHold.ClimbDeg:+0;-0;0}: {HeadingHold.Easing}")
                    : !HeadingHold.Flying ? HeadingHold.Why : "";
                if (line.Length > 0) y = Wrapped(x0, y, line, right - x0, HeadingHold.Takeoff.Length > 0 ? Ink : Amber, 1f);
            }

            // The assist's two settings (AssistLevel has what they govern and Rhen's words; 2026-12-08): RATE's pitch
            // rate, and the stall protection RATE and HEADING share. Its readout says what it means in this mode: the
            // angle of attack the limiter holds the wing to in RATE (hard from 50 %, soft under it, where a held pull goes
            // through), the speed over the stall the climb is flown in full from in HEADING.
            if (mode is "RATE" or "HEADING")
            {
                double prot = Math.Clamp(ProcAeroParts.Physics.AssistLevel.Protection, 0.0, 1.0);
                string readout;
                if (prot < 0.005) readout = "OFF";
                else if (mode == "RATE")
                {
                    double stallDeg = c.Fl?.StallAlphaDeg ?? double.NaN;
                    double most = ProcAeroParts.Physics.AssistLevel.Most(prot, ProcAeroParts.Physics.AlphaGuard.Most);
                    string kind = prot < 0.5 ? "SOFT" : "HARD";
                    readout = double.IsFinite(stallDeg) ? string.Create(CultureInfo.InvariantCulture, $"{kind}, AOA {most * stallDeg:0.0} deg") : kind;
                }
                else readout = string.Create(CultureInfo.InvariantCulture, $"{1.0 + ProcAeroParts.Physics.AssistLevel.HoldMargins(prot).Full:0.00} Vs");
                if (mode == "RATE")
                    y = SliderRow(x0, y, right, "prate", "PITCH", "pitch rate a full pitch key asks for", ProcAeroParts.Physics.AssistLevel.RateMinDeg,
                        ProcAeroParts.Physics.AssistLevel.RateMaxDeg, ProcAeroParts.Physics.AssistLevel.RateDefaultDeg,
                        () => ProcAeroParts.Physics.AssistLevel.RateDeg, to => ProcAeroParts.Physics.AssistLevel.RateDeg = to, "deg/s", "");
                y = SliderRow(x0, y, right, "stall", "STALL", mode == "RATE" ? "stall protection: max AOA; under 50 a pull goes past it" : "stall protection: speed over the stall for the full climb",
                    0.0, 100.0, ProcAeroParts.Physics.AssistLevel.Default * 100.0,
                    () => ProcAeroParts.Physics.AssistLevel.Protection * 100.0, to => ProcAeroParts.Physics.AssistLevel.Protection = to / 100.0, "%", readout);
            }

            if (AutoLand.Flying)
            {
                y = Wrapped(under, y, AutoLand.Status, right - under, Ink, 1f);
                Chip("stop", new Vector2(under, y), "CANCEL AUTOLAND", Warn, true, () => AutoLand.Disengage("stopped by the pilot"));
                y += 22f * s;
            }
            else if (AutoLand.Why.Length > 0)
            {
                if (AutoLand.Why != _whySeen) { _whySeen = AutoLand.Why; _whyAt = now; }
                if (now - _whyAt < 15.0) y = Wrapped(under, y, "Autoland off: " + AutoLand.Why, right - under, Amber, 1f);
            }
            y += 4f * s;
        }

        // the switches: gear and parking brake whenever the craft has gear, flaps and airbrake when it has surfaces that
        // answer them. The gear's row used to come and go (shown near the ground, with the gear down, or under the
        // pointer) and the roll and yaw bars below likewise, so the panel grew as the pointer came onto it and its
        // controls moved from under the pointer (Rhen, 2026-12-04: "there is still some menus that change the window
        // height on hover"). Nothing in a panel depends on where the pointer is now but the small arrows and chips
        // drawn inside a row that is already there.
        {
            bool gearUp = c.Gear.Count > 0 && GearParts.AnyUp(v);
            bool low = c.Gear.Count > 0;
            var (flaps, brakes) = c.Wings ? Answers(v) : (false, false);
            flaps |= c.Wings && c.Fl!.Flap > 0.01;
            brakes |= c.Wings && c.Fl!.Airbrake > 0.01;
            if (low || flaps || brakes)
            {
                float x = x0;
                void Next(float w) { x += w + 18f * s; if (x > right - 60f * s) { x = x0; y += 20f * s; } }
                if (low)
                {
                    Next(Pick("gear", x, y, "GEAR", !gearUp, () => GearParts.Set(v, !gearUp)));
                    Next(Pick("brake", x, y, "BRAKE", GearPanel.BrakesOn, () => GearPanel.BrakesOn = !GearPanel.BrakesOn));
                }
                if (flaps)
                {
                    WingFlight.Flight f = c.Fl!;
                    float fw = P.Text(new Vector2(x, y), "FLAPS", Ink, 1f, 12f * s) + 6f * s;
                    int notch = (int)Math.Round(f.Flap * 3.0);
                    for (int k = 1; k <= 3; k++)
                    {
                        Vector2 b0 = new(x + fw + (k - 1) * 13f * s, y - 4.5f * s), b1 = b0 + new Vector2(9f, 9f) * s;
                        if (k <= notch) P.RectFilled(b0, b1, Ink, 1f);
                        P.Rect(b0, b1, Ink, 1f);
                        int kk = k;
                        Hits.Add(new Hit($"flap{k}", b0 - new Vector2(2f, 4f) * s, b1 + new Vector2(2f, 4f) * s, () => f.Flap = (notch == kk ? kk - 1 : kk) / 3.0, null));
                    }
                    Next(fw + 39f * s);
                }
                if (brakes)
                {
                    bool out_ = c.Fl!.Airbrake > 0.5;
                    Next(Pick("airbrake", x, y, "AIRBRAKE", out_, () => c.Fl!.Airbrake = out_ ? 0.0 : 1.0));
                }
                if (x > x0) y += 20f * s;
            }
        }

        // The limits, always three rows (see the switches above). In HEADING the hold flies, and what bounds a turn is
        // the hold's own bank and turn rate, so those are what is shown and set here: one of three presets, or a drag on
        // a limit. In the other modes the stick flies and the three axes' limiters show. They were three bars whose name
        // was an unmarked switch, with unlabelled ticks and one number each, and in HEADING they were not the hold's
        // limits at all: those were on the AUTOPILOT tab (Rhen, 2026-12-04: "for the heading flight assist the
        // pitch/roll/yaw sliders are very unintuitive as to what they do").
        if (c.Wings)
        {
            WingFlight.Flight f = c.Fl!;
            FlightStore.Craft cs = set!;
            y += 2f * s;
            double gNow = Math.Abs(f.GNow);
            // near the stall: the load now against the most available, and the angle of attack against the stall angle
            double alphaDeg = f.Speed > 20.0 ? Math.Abs(WingFlight.Incidence(v).Alpha) * 180.0 / Math.PI : 0.0;
            double share = f.GAvailable > 0.05 ? gNow / f.GAvailable : 0.0;
            // The angle against the stall angle is every slice's own where the wings have flown a step (Flight.Alpha: twist
            // and the surfaces counted). The one figure for the whole craft (StallAlphaDeg) said STALL two degrees early on
            // Rhen's SimplePassenger_009, whose wing is twisted, and would say it all the while the angle-of-attack
            // limiter held the craft at its limit. NEAR is above the limiter's own figure, so flying on the limit is not amber.
            double worst = Math.Max(f.Alpha.Up, -f.Alpha.Down);
            bool stall = f.Speed > 20.0 && ((f.ShareKnown ? worst >= 1.0 : alphaDeg > f.StallAlphaDeg) || share >= 1.0);
            bool near = !stall && f.Speed > 20.0 && ((f.ShareKnown ? worst > ProcAeroParts.Physics.AlphaGuard.Most + 0.04 : alphaDeg > f.StallAlphaDeg - 3.0) || share > 0.92);
            string gText = stall ? "STALL" : string.Create(CultureInfo.InvariantCulture, $"{gNow:0.0}");
            Rgb gCol = stall ? Warn : near ? Amber : Ink;
            if (mode == "HEADING")
            {
                TrackTurn(now);
                y = TurnPresetRow(x0, y, right);
                const float nameW = 74f;
                double bankNow = Math.Abs(HeadingHold.NowBankDeg);
                y = LimitRow("bank", x0, y, right, nameW, "BANK", "current / max bank angle", bankNow, 66.0, HeadingHold.MaxBankDeg, true, double.NaN, double.NaN,
                    string.Create(CultureInfo.InvariantCulture, $"{bankNow:0}"), string.Create(CultureInfo.InvariantCulture, $"{HeadingHold.MaxBankDeg:0}"), "deg", Ink, null,
                    d => HeadingHold.MaxBankDeg = Math.Clamp(HeadingHold.MaxBankDeg + d, 10.0, 60.0), HeadingHold.MaxBankDeg, val => HeadingHold.MaxBankDeg = Math.Clamp(val, 10.0, 60.0));
                y = LimitRow("turn", x0, y, right, nameW, "TURN RATE", "3 deg/s is a standard rate turn", _turnNow, 6.6, HeadingHold.TurnRateDeg, true, double.NaN, double.NaN,
                    string.Create(CultureInfo.InvariantCulture, $"{_turnNow:0.0}"), string.Create(CultureInfo.InvariantCulture, $"{HeadingHold.TurnRateDeg:0.0}"), "deg/s", Ink, null,
                    d => HeadingHold.TurnRateDeg = Math.Clamp(HeadingHold.TurnRateDeg + d, 1.0, 6.0), HeadingHold.TurnRateDeg, val => HeadingHold.TurnRateDeg = Math.Clamp(val, 1.0, 6.0));
                // The hold has no g limit of its own. What bounds the load is the bank: a level turn at the most bank
                // pulls 1 / cos(bank). That figure is shown as the limit and follows the bank's; it cannot be set here.
                double gLimit = 1.0 / Math.Cos(HeadingHold.MaxBankDeg * Math.PI / 180.0);
                double gMax = Math.Max(1.0, Math.Max(Math.Max(f.GAvailable, gLimit), gNow)) * 1.1;
                y = LimitRow("gload", x0, y, right, nameW, "G LOAD", "load at max bank; tick: max available", gNow, gMax, gLimit, true, double.NaN, f.GAvailable,
                    gText, string.Create(CultureInfo.InvariantCulture, $"{gLimit:0.0}"), "g", gCol, null, null);
            }
            else
            {
                const float nameW = 50f;
                double pitchMax = Math.Max(1.0, Math.Max(Math.Max(f.GAvailable, cs.MaxG), Math.Max(f.GFull, gNow))) * 1.1;
                y = LimitRow("pitch", x0, y, right, nameW, "PITCH", "g limit; ticks: max available, full stick", gNow, pitchMax, cs.MaxG, cs.LimitG, f.GFull, f.GAvailable,
                    gText, string.Create(CultureInfo.InvariantCulture, $"{cs.MaxG:0.0}"), "g", gCol,
                    () => { cs.LimitG = !cs.LimitG; FlightStore.Touch(); }, d => { cs.MaxG = (float)Math.Clamp(cs.MaxG + d, FlightStore.Craft.MinG, FlightStore.Craft.TopG); FlightStore.Touch(); },
                    cs.MaxG, val => { cs.MaxG = (float)Math.Clamp(val, FlightStore.Craft.MinG, FlightStore.Craft.TopG); FlightStore.Touch(); });

                double rollNow = Math.Abs(f.Rates.Y) * 180.0 / Math.PI, rollFull = f.RollFull * 180.0 / Math.PI;
                double rollMax = Math.Max(30.0, Math.Max(cs.MaxRoll, Math.Max(rollFull, rollNow))) * 1.1;
                y = LimitRow("roll", x0, y, right, nameW, "ROLL", "roll rate limit; tick: full stick", rollNow, rollMax, cs.MaxRoll, cs.LimitRoll, rollFull, double.NaN,
                    string.Create(CultureInfo.InvariantCulture, $"{rollNow:0}"), string.Create(CultureInfo.InvariantCulture, $"{cs.MaxRoll:0}"), "deg/s", Ink,
                    () => { cs.LimitRoll = !cs.LimitRoll; FlightStore.Touch(); }, d => { cs.MaxRoll = (float)Math.Clamp(cs.MaxRoll + d, 30.0, 720.0); FlightStore.Touch(); },
                    cs.MaxRoll, val => { cs.MaxRoll = (float)Math.Clamp(val, 30.0, 720.0); FlightStore.Touch(); });

                // (yaw has no limit of its own: it shares the pitch's g)
                double yawNow = Math.Abs(f.Yaw.Now), yawMax = Math.Max(1.0, Math.Max(cs.MaxG, Math.Max(f.Yaw.Full, yawNow))) * 1.1;
                y = LimitRow("yaw", x0, y, right, nameW, "YAW", "lateral g limit, shared with pitch", yawNow, yawMax, cs.MaxG, cs.LimitYaw, f.Yaw.Full, double.NaN,
                    string.Create(CultureInfo.InvariantCulture, $"{yawNow:0.0}"), string.Create(CultureInfo.InvariantCulture, $"{cs.MaxG:0.0}"), "g", Ink,
                    () => { cs.LimitYaw = !cs.LimitYaw; FlightStore.Touch(); }, d => { cs.MaxG = (float)Math.Clamp(cs.MaxG + d, FlightStore.Craft.MinG, FlightStore.Craft.TopG); FlightStore.Touch(); },
                    cs.MaxG, val => { cs.MaxG = (float)Math.Clamp(val, FlightStore.Craft.MinG, FlightStore.Craft.TopG); FlightStore.Touch(); });
            }
            y += 2f * s;
        }

        // the jets in one line: the thrust all of them give now; the air only when it falls short, and NO FUEL in red
        // when an engine is throttled up and would push but the game gives its nozzle nothing (Rhen, 2026-12-01, of
        // SimplePassenger_001, whose engines stood on the frame's side with no fuel joint)
        if (c.Jets.Count > 0)
        {
            double thrust = 0.0, flow = 0.0;
            bool starved = false;
            foreach (var (_, _, u) in c.Jets)
            {
                thrust += u.Applied + u.Push;
                flow += u.AppliedFlow;
                if (u.Throttle > 0.05f && u.Now.Thrust > 500.0 && u.Applied + u.Push < 0.02 * u.Now.Thrust) starved = true;
            }
            double air = JetParts.AirOf(v).Supply;
            float x = x0;
            x += P.Text(new Vector2(x, y), "JETS", Dim, DimA, 11f * s) + 22f * s;
            x += Num(x, y, string.Create(CultureInfo.InvariantCulture, $"{thrust / 1000.0:0.0}"), "kN", Ink) + 18f * s;
            if (air < 0.95) x += Num(x, y, string.Create(CultureInfo.InvariantCulture, $"{100.0 * air:0}"), "% air", Amber) + 18f * s;
            if (starved) P.Text(new Vector2(x, y), "NO FUEL", Warn, 1f, 12f * s);
            y += 20f * s;
        }
        // A bug report in one zip: the craft, the flight recorder, the logs (DebugReport; Rhen, 2026-12-08)
        float rx = x0 + Pick("report", x0, y, "SAVE REPORT", false, () => DebugReport.Save(v)) + 12f * s;
        if (now - DebugReport.LastAt < 8.0)
            P.Text(new Vector2(rx, y + 2f * s), DebugReport.Last.Length > 0 ? "saved to exports/ProcAeroParts/reports" : "report failed: see ProcAeroParts.log",
                DebugReport.Last.Length > 0 ? Dim : Warn, DebugReport.Last.Length > 0 ? DimA : 1f, 10f * s);
        y += 20f * s;
        return y;
    }

    /// <summary>
    /// The check for words over one another: every pair of texts in one panel whose boxes share more than a sliver, and
    /// every text that runs past the panel's left or right edge. Figures are in the panel's own unscaled pixels.
    /// </summary>
    private static void Check(string tab, List<(Vector2 Min, Vector2 Max, string Text)> seen, float left, float right)
    {
        for (int i = 0; i < seen.Count && Faults.Count < 300; i++)
        {
            var p = seen[i];
            if (p.Max.X > right + 2f * s) Faults.Add(string.Create(CultureInfo.InvariantCulture, $"{tab}: '{p.Text}' runs {(p.Max.X - right) / s:0} px past the right edge"));
            if (p.Min.X < left - 2f * s) Faults.Add(string.Create(CultureInfo.InvariantCulture, $"{tab}: '{p.Text}' runs {(left - p.Min.X) / s:0} px past the left edge"));
            for (int j = i + 1; j < seen.Count; j++)
            {
                var q = seen[j];
                float ox = MathF.Min(p.Max.X, q.Max.X) - MathF.Max(p.Min.X, q.Min.X), oy = MathF.Min(p.Max.Y, q.Max.Y) - MathF.Max(p.Min.Y, q.Min.Y);
                if (ox > 1f && oy > 2f * s) Faults.Add(string.Create(CultureInfo.InvariantCulture, $"{tab}: '{p.Text}' over '{q.Text}' by {ox / s:0} px"));
            }
        }
    }

    /// <summary>Whether any wing aboard goes out with the flaps, and with the airbrake (SurfaceRoles, set in the editor).</summary>
    private static (bool Flaps, bool Brakes) Answers(Vehicle v)
    {
        bool flaps = false, brakes = false;
        ReadOnlySpan<Part> parts = v.Parts.Parts;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!WingParts.Is(parts[i])) continue;
            int roles = WingParts.Read(parts[i]).Roles;
            int fr = SurfaceRoles.Of(roles, SurfaceRoles.Flap), br = SurfaceRoles.Of(roles, SurfaceRoles.Brake);
            flaps |= fr is SurfaceRoles.Yes or SurfaceRoles.Reversed;
            brakes |= br is SurfaceRoles.Yes or SurfaceRoles.Reversed;
        }
        return (flaps, brakes);
    }

    /// <summary>Height over the ground, or over a pad's deck, m (as HeadingHold works it out).</summary>
    private static double AglOf(Vehicle v)
    {
        try
        {
            if (v.Orbit.Parent is not Celestial body) return double.PositiveInfinity;
            double3 pos = v.Orbit.StateVectors.PositionCci.Transform(body.GetCci2Ccf());
            double groundR = Math.Max(body.MeanRadius + body.GetTerrainHeightFromDirCcf(pos.Normalized()), v.PhysicsEnvironment.OceanRadius);
            return pos.Length() - groundR - (GearParts.DeckUnder(v) ?? 0.0);
        }
        catch (Exception) { return double.PositiveInfinity; }
    }

    /// <summary>How long the fuel aboard lasts at the flow now, as "1 h 20 min" or "4 min 10 s"; "" with no flow.</summary>
    private static string Endurance(Vehicle v, double flow)
    {
        double fuel = v.PropellantMass;
        if (flow <= 1e-4) return "";
        double t = fuel / flow;
        if (!double.IsFinite(t)) return "";
        return t >= 3600.0 ? string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(t / 3600.0):0} h {Math.Floor(t % 3600.0 / 60.0):0} min")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(t / 60.0):0} min {Math.Floor(t % 60.0):0} s");
    }

    /// <summary>The turn rate flown now, from the track the hold reads each step (HeadingHold.NowHeadingDeg).</summary>
    private static void TrackTurn(double now)
    {
        double h = HeadingHold.NowHeadingDeg, dt = now - _turnAt;
        if (!double.IsFinite(_turnHdg) || dt < 0.0 || dt > 2.0) { _turnHdg = h; _turnAt = now; _turnNow = 0.0; return; }
        if (dt < 0.05) return;
        double d = ((h - _turnHdg + 540.0) % 360.0) - 180.0;
        _turnNow += (Math.Abs(d) / dt - _turnNow) * Math.Min(1.0, dt / 0.5);
        _turnHdg = h; _turnAt = now;
    }

    /// <summary>HEADING's turn limits as three words to click, the one in force underlined; CUSTOM while the bank and turn rate match none of them.</summary>
    private static float TurnPresetRow(float x0, float y, float right)
    {
        int lit = Array.FindIndex(TurnPresets, t => Math.Abs(t.BankDeg - HeadingHold.MaxBankDeg) < 0.05 && Math.Abs(t.TurnDeg - HeadingHold.TurnRateDeg) < 0.005);
        // the longer label where the four words leave it room at this font
        float picks = P.TextWidth("CUSTOM", 12f * s);
        foreach (var p in TurnPresets) picks += P.TextWidth(p.Name, 12f * s) + 12f * s;
        string label = P.TextWidth("TURN LIMITS", 11f * s) + 14f * s + picks <= right - x0 ? "TURN LIMITS" : "LIMITS";
        float x = x0 + P.Text(new Vector2(x0, y), label, Dim, DimA, 11f * s) + 14f * s;
        for (int i = 0; i < TurnPresets.Length; i++)
        {
            var p = TurnPresets[i];
            x += Pick("turns" + i, x, y, p.Name, i == lit, () => { HeadingHold.MaxBankDeg = p.BankDeg; HeadingHold.TurnRateDeg = p.TurnDeg; Save(); }) + 12f * s;
        }
        if (lit < 0)
        {
            float w = P.Text(new Vector2(x, y), "CUSTOM", Ink, 1f, 12f * s);
            P.Line(new Vector2(x, y + 8f * s), new Vector2(x + w, y + 8f * s), Ink, 1f);
        }
        return y + 20f * s;
    }

    // ---------- AUTOPILOT ----------
    private static float Autopilot(Ctx c, int pane, float x0, float y, float right)
    {
        Vehicle v = c.V;
        P.Text(new Vector2(x0, y), "HEADING HOLD", Dim, DimA, 11f * s);
        y += 20f * s;
        // One setting a row, its name at the left and its number at the right. They were three on one line as "bank",
        // "turn" and "keys". (The keys are the game's yaw and pitch keys: they move the heading and climb wanted.)
        y = Setting("bank", x0, y, right, "MAX BANK", "bank angle limit in a turn", string.Create(CultureInfo.InvariantCulture, $"{HeadingHold.MaxBankDeg:0}"), "deg",
            d => { HeadingHold.MaxBankDeg = Math.Clamp(Math.Round(HeadingHold.MaxBankDeg / 5.0) * 5.0 + 5.0 * d, 10.0, 60.0); Save(); },
            d => { HeadingHold.MaxBankDeg = Math.Clamp(HeadingHold.MaxBankDeg + d * 0.1, 10.0, 60.0); Save(); },
            HeadingHold.MaxBankDeg, val => { HeadingHold.MaxBankDeg = Math.Clamp(val, 10.0, 60.0); Save(); });
        y = Setting("turnrate", x0, y, right, "MAX TURN RATE", "3 deg/s is a standard rate turn", string.Create(CultureInfo.InvariantCulture, $"{HeadingHold.TurnRateDeg:0.0}"), "deg/s",
            d => { HeadingHold.TurnRateDeg = Math.Clamp(Math.Round(HeadingHold.TurnRateDeg * 2.0) / 2.0 + 0.5 * d, 1.0, 6.0); Save(); },
            d => { HeadingHold.TurnRateDeg = Math.Clamp(HeadingHold.TurnRateDeg + d * 0.01, 1.0, 6.0); Save(); },
            HeadingHold.TurnRateDeg, val => { HeadingHold.TurnRateDeg = Math.Clamp(val, 1.0, 6.0); Save(); });
        y = Setting("keyrate", x0, y, right, "SLEW RATE", "target change rate, yaw + pitch keys", string.Create(CultureInfo.InvariantCulture, $"{HeadingHold.KeyRate:0}"), "deg/s",
            d => { HeadingHold.KeyRate = (float)Math.Clamp(Math.Round(HeadingHold.KeyRate) + d, 1.0, 45.0); Save(); },
            d => { HeadingHold.KeyRate = (float)Math.Clamp(HeadingHold.KeyRate + d * 0.05, 1.0, 45.0); Save(); },
            HeadingHold.KeyRate, val => { HeadingHold.KeyRate = (float)Math.Clamp(val, 1.0, 45.0); Save(); });
        y += 2f * s;

        P.Line(new Vector2(x0, y - 6f * s), new Vector2(right, y - 6f * s), Ink, 0.22f);
        P.Text(new Vector2(x0, y + 6f * s), "TAKEOFF", Dim, DimA, 11f * s);
        y += 24f * s;
        double rotate = double.IsFinite(HeadingHold.StallMs) ? 1.15 * HeadingHold.StallMs : double.NaN;
        y = Wrapped(x0, y, "Arm HEADING on the runway, throttle above 50%." +
            (double.IsFinite(rotate) ? string.Create(CultureInfo.InvariantCulture, $" Rotation speed {rotate:0} m/s.") : ""), right - x0, Ink, 1f);
        y += 4f * s;

        P.Line(new Vector2(x0, y - 6f * s), new Vector2(right, y - 6f * s), Ink, 0.22f);
        P.Text(new Vector2(x0, y + 6f * s), "AUTOLAND", Dim, DimA, 11f * s);
        y += 24f * s;
        y = Setting("glide", x0, y, right, "GLIDE SLOPE", "approach path angle", string.Create(CultureInfo.InvariantCulture, $"{AutoLand.SlopeDeg:0.0}"), "deg",
            d => AutoLand.SlopeDeg = Math.Clamp(MathF.Round(AutoLand.SlopeDeg * 2f) / 2f + 0.5f * d, 2f, 12f),
            d => AutoLand.SlopeDeg = Math.Clamp(AutoLand.SlopeDeg + (float)d * 0.02f, 2f, 12f),
            AutoLand.SlopeDeg, val => AutoLand.SlopeDeg = (float)Math.Clamp(val, 2.0, 12.0));      // kept by Save: when a drag ends, on a typed value, on any click
        {
            float rw = Pick("reverse", x0, y, "RECIPROCAL", AutoLand.Reverse, () => AutoLand.Reverse = !AutoLand.Reverse);
            Hint(Over(new Vector2(x0 - 2f * s, y - 8f * s), new Vector2(x0 + rw + 2f * s, y + 9f * s)), x0 + rw + 12f * s, right, y, "land from the opposite runway end");
        }
        y += 22f * s;
        if (AutoLand.Flying)
        {
            y = Wrapped(x0, y, AutoLand.Status, right - x0, Ink, 1f);
            Chip("stop2", new Vector2(x0, y), "CANCEL AUTOLAND", Warn, true, () => AutoLand.Disengage("stopped by the pilot"));
            return y + 22f * s;
        }
        if (AutoLand.Status.Length > 0 && AutoLand.Now == AutoLand.Stage.Stopped) y = Wrapped(x0, y, AutoLand.Status, right - x0, Dim, DimA);
        if (AutoLand.Why.Length > 0) y = Wrapped(x0, y, "Autoland off: " + AutoLand.Why, right - x0, Amber, 1f);
        return StripList(v, pane, x0, y, right, 5);
    }

    /// <summary>The known strips, nearest first, each with LAND, how far and which way.</summary>
    private static float StripList(Vehicle v, int pane, float x0, float y, float right, int most)
    {
        var strips = AutoLand.Strips(v);
        if (strips.Count == 0) return Wrapped(x0, y, "No runway known. A craft parked on its wheels marks one.", right - x0, Dim, DimA);
        double3 here = double3.Zero, north = double3.UnitZ, east = double3.UnitX;
        bool placed = false;
        if (v.Orbit.Parent is Celestial body)
        {
            here = v.Orbit.StateVectors.PositionCci.Transform(body.GetCci2Ccf());
            double3 up = here.Normalized();
            north = double3.UnitZ - double3.Dot(double3.UnitZ, up) * up;
            north = north.Length() > 1e-6 ? north.Normalized() : double3.Cross(up, double3.UnitX).Normalized();
            east = double3.Cross(north, up);
            placed = true;
        }
        for (int i = 0; i < strips.Count && i < most; i++)
        {
            var strip = strips[i];
            float lw = Chip($"land{pane}-{i}", new Vector2(x0, y), "LAND", Ink, true, () => { _landPick = false; AutoLand.Engage(v, strip); });
            // (the name is cut to what is left before the distance: a long one ran through it)
            P.Text(new Vector2(x0 + lw + 10f * s, y), Fit(strip.Name, 11f * s, right - (placed ? 112f * s : 0f) - x0 - lw - 18f * s), Ink, 1f, 11f * s);
            if (placed)
            {
                double3 to = 0.5 * (strip.A + strip.B) - here;
                double km = AutoLand.Near(strip, here) / 1000.0;
                double brg = (Math.Atan2(double3.Dot(to, east), double3.Dot(to, north)) * 180.0 / Math.PI + 360.0) % 360.0;
                NumRight(right, y, string.Create(CultureInfo.InvariantCulture, $"{brg:000}"), "deg");
                NumRight(right - 64f * s, y, (km < 10 ? km.ToString("0.0", CultureInfo.InvariantCulture) : km.ToString("0", CultureInfo.InvariantCulture)), "km");
            }
            y += 20f * s;
        }
        return y + 2f * s;
    }

    // ---------- SURFACES ----------
    private static float Surfaces(Ctx c, int pane, float x0, float y, float right)
    {
        WingFlight.Flight fl = c.Fl!;
        FlightStore.Craft set = FlightStore.For(fl.StoreKey);
        P.Text(new Vector2(x0, y), "MAX DEFLECTION", Dim, DimA, 11f * s);
        y += 20f * s;
        if (fl.Rows.Count == 0) { P.Text(new Vector2(x0, y), "No wing aboard has a control surface.", Dim, DimA, 11f * s); y += 18f * s; }
        var done = new HashSet<string>();
        bool anyCut = false;
        foreach (WingFlight.Row row in fl.Rows)
        {
            if (!done.Add(row.Group)) continue;
            var members = fl.Rows.Where(r => r.Group == row.Group).ToList();
            string numbers = string.Join("+", members.Select(m => (m.Ordinal + 1).ToString(CultureInfo.InvariantCulture)));
            string what = string.Join(" ", new[] { row.Pitch ? "pitch" : null, row.Roll ? "roll" : null, row.Yaw ? "yaw" : null }.Where(t => t is not null));
            // The entry's name, what it is, and where each surface stands. With many wings in one entry the three no
            // longer fit one line: the description gives way first, then the name is cut.
            string stands = string.Join(" / ", members.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.NowDeg:+0;-0;0}")));
            float standsAt = right - P.TextWidth(stands, 12f * s) - P.TextWidth("deg", 10.5f * s) - 4f * s;
            float nw = P.Text(new Vector2(x0, y), Fit($"{(members.Count > 1 ? "WINGS" : "WING")} {numbers}", 12f * s, standsAt - x0 - 10f * s), Ink, 1f, 12f * s);
            string about = string.Create(CultureInfo.InvariantCulture, $"{row.SpanM:0.0} m, {(what.Length > 0 ? what : "no authority")}");
            float aboutAt = x0 + MathF.Max(104f * s, nw + 10f * s);
            if (aboutAt + P.TextWidth(about, 10f * s) + 10f * s <= standsAt) P.Text(new Vector2(aboutAt, y), about, Dim, DimA, 10f * s);
            NumRight(right, y, stands, "deg");
            y += 17f * s;
            if (row.Pitch) y = Travel(x0, y, right, "PITCH", 0, row.TravelDeg, set, members);
            if (row.Roll) y = Travel(x0, y, right, "ROLL", 1, row.TravelDeg, set, members);
            if (row.Yaw) y = Travel(x0, y, right, "YAW", 2, row.TravelDeg, set, members);
            if (members.Any(m => set.Wings.ContainsKey(FlightStore.Key(m.Ordinal))))
            {
                anyCut = true;
                Chip($"full{row.Ordinal}", new Vector2(x0 + 18f * s, y), "RESET", Dim, false, () =>
                {
                    foreach (WingFlight.Row m in members) set.Wings.Remove(FlightStore.Key(m.Ordinal));
                    FlightStore.Touch();
                });
                y += 16f * s;
            }
            y += 4f * s;
        }
        P.Line(new Vector2(x0, y), new Vector2(right, y), Ink, 0.22f);
        y += 14f * s;
        {
            // (the explanation takes RESET ALL's place while the pointer is on SMOOTH ASSIST: the line has room for one of them)
            float aw = Pick("assist", x0, y, "SMOOTH ASSIST", set.Smooth, () => { set.Smooth = !set.Smooth; FlightStore.Touch(); });
            bool onAssist = ForceHints || Over(new Vector2(x0 - 2f * s, y - 8f * s), new Vector2(x0 + aw + 2f * s, y + 9f * s));
            if (onAssist) Hint(true, x0 + aw + 12f * s, right, y, "less deflection at high speed");
            else if (anyCut) Chip("allfull", new Vector2(right, y), "RESET ALL", Dim, false, () => { set.Wings.Clear(); FlightStore.Touch(); }, 1f);
        }
        y += 18f * s;
        if (set.Smooth)
        {
            P.Text(new Vector2(x0, y), string.Create(CultureInfo.InvariantCulture,
                $"gain: pitch {100.0 * fl.AssistGain.X:0}%, roll {100.0 * fl.AssistGain.Y:0}%, yaw {100.0 * fl.AssistGain.Z:0}%, gimbals {100.0 * fl.GimbalGain:0}%"), Dim, DimA, 10f * s);
            y += 16f * s;
        }
        P.Text(new Vector2(x0, y), string.Create(CultureInfo.InvariantCulture, $"{fl.Speed:0} m/s   Mach {fl.Mach:0.00}   Q {fl.Q / 1000.0:0.0} of {c.V.StructuralLoad.MaxDynamicPressure / 1000.0:0} kPa"), Dim, DimA, 10f * s);
        return y + 16f * s;
    }

    // ---------- WHEELS ----------
    private static float Wheels(Ctx c, int pane, float x0, float y, float right)
    {
        var gear = c.Gear;
        _gearPick = Math.Clamp(_gearPick, 0, gear.Count - 1);
        y = TaxiButton(c, x0, y, right);
        float top = y;
        for (int i = 0; i < gear.Count; i++)
        {
            var (_, type, unit) = gear[i];
            var rt = unit.Runtime;
            string state = rt.Broken ? "BROKEN" : rt.Sequencer.Gear >= 1f ? "UP" : rt.Sequencer.Gear <= 0f ? "DOWN" : "MOVING";
            int ii = i;
            float w = Pick($"gearrow{i}", x0, y, $"{i + 1} {type.Short.ToUpperInvariant()}", i == _gearPick, () => _gearPick = ii);
            P.Text(new Vector2(x0 + MathF.Max(w + 12f * s, 150f * s), y), state, rt.Broken ? Warn : Ink, rt.Broken ? 1f : 0.85f, 11f * s);
            if (rt.Broken && GearParts.CanBreak)
                Chip($"repair{i}", new Vector2(right, y), "REPAIR", Amber, true, () => { rt.Repair(); unit.StoredBroken = false; GearStore.Remember(unit.StoreKey, unit); }, 1f);
            else NumRight(right, y, string.Create(CultureInfo.InvariantCulture, $"{unit.ForceAsmb.Length() / 1000:0.0}"), "kN");
            y += 19f * s;
        }
        P.Line(new Vector2(x0, y - 4f * s), new Vector2(right, y - 4f * s), Ink, 0.22f);
        y += 10f * s;

        var (_, ptype, pu) = gear[_gearPick];
        var prt = pu.Runtime;
        var t = prt.Tuning;
        // The picked leg's state on two lines, always two: as one sentence it wrapped onto as many lines as its numbers
        // needed, so the panel's height changed with them.
        P.Text(new Vector2(x0, y), string.Create(CultureInfo.InvariantCulture,
            $"load {prt.CarriedMass / 1000:0.0} t    stress {prt.PeakStress * 100:0}%    doors {prt.Sequencer.Doors * 100:0}%"), Dim, DimA, 10.5f * s);
        y += 15f * s;
        P.Text(new Vector2(x0, y), string.Create(CultureInfo.InvariantCulture,
            $"stroke {prt.Stroke * 100:0.0} cm    steering {prt.SteerAngleDeg:0} deg"), Dim, DimA, 10.5f * s);
        y += 19f * s;
        float tuneTop = y;
        void Changed() => GearStore.Remember(pu.StoreKey, pu);
        y = Tune(x0, y, right, "SPRING RATE", t.Spring * 100f, 30f, 300f, val => { t.Spring = val / 100f; Changed(); });
        y = Tune(x0, y, right, "DAMPING", t.Damper * 100f, 30f, 300f, val => { t.Damper = val / 100f; Changed(); });
        y = Tune(x0, y, right, "FRICTION", t.Friction * 100f, 10f, 300f, val => { t.Friction = val / 100f; Changed(); });
        if (prt.Model.Brake is not null) y = Tune(x0, y, right, "BRAKE FORCE", t.BrakeGain * 100f, 0f, 200f, val => { t.BrakeGain = val / 100f; Changed(); });
        if (prt.Steering is not null) y = Tune(x0, y, right, "STEER LIMIT", t.SteerLimit * 100f, 0f, 100f, val => { t.SteerLimit = val / 100f; Changed(); });
        y += 2f * s;
        float x = x0;
        void Sw(string id, string label, bool on, Action flip)
        {
            float w = Pick(id, x, y, label, on, () => { flip(); Changed(); });
            x += w + 16f * s;
            if (x > right - 80f * s) { x = x0; y += 18f * s; }
        }
        Sw("gdown", "GEAR DOWN", !pu.WantUp, () => pu.WantUp = !pu.WantUp);
        if (prt.Model.Brake is not null) Sw("gbrakes", "BRAKES", t.Brakes, () => t.Brakes = !t.Brakes);
        if (prt.Steering is not null)
        {
            Sw("gsteer", "STEERING", t.Steering, () => t.Steering = !t.Steering);
            Sw("grev", "REVERSED", t.SteerInvert, () => t.SteerInvert = !t.SteerInvert);
        }
        if (GearParts.CanBreak) Sw("gbreak", "CAN BREAK", t.Breakable, () => t.Breakable = !t.Breakable);
        Chip("gdesign", new Vector2(x, y), "RESET", Dim, false, () =>
        {
            t.Brakes = true; t.BrakeGain = 1f; t.Steering = true; t.SteerInvert = false; t.SteerLimit = 1f;
            t.Spring = 1f; t.Damper = 1f; t.Friction = 1f; t.Breakable = GearParts.CanBreak;
            Changed();
        });
        return y + 20f * s;
    }

    /// <summary>
    /// TAXI, the switch for the wheels' motors (GearKeys.Taxi, GearRuntime.TaxiPull). Rhen, 2026-12-05: "make it
    /// yellow and slightly larger and prominant". So it is the one filled button of the panel: a yellow box with
    /// larger letters, an outline while off and solid yellow with dark letters while on. Beside it, with the pointer
    /// on it, what it does; otherwise, while on, the speed over the ground.
    /// </summary>
    private static float TaxiButton(Ctx c, float x0, float y, float right)
    {
        const string word = "TAXI";
        float size = 15f * s, padX = 12f * s, half = 12f * s;
        y += 5f * s;
        Vector2 min = new(x0, y - half), max = new(x0 + P.TextWidth(word, size) + 2f * padX, y + half);
        bool on = GearKeys.Taxi, hot = Over(min, max);
        if (on) P.RectFilled(min, max, Yellow, hot ? 1f : 0.92f, 3f * s);
        else
        {
            if (hot) P.RectFilled(min, max, Yellow, 0.2f, 3f * s);
            P.Rect(min, max, Yellow, 1f, 1.8f);
        }
        P.Text(new Vector2(min.X + padX, y), word, on ? HudPen.Shadow : Yellow, 1f, size);
        Hits.Add(new Hit("taxi", min, max, () => GearKeys.Taxi = !GearKeys.Taxi, null));
        if (hot || ForceHints) Hint(true, max.X + 12f * s, right, y, "pitch keys drive the wheels");
        else if (on) NumRight(right, y, string.Create(CultureInfo.InvariantCulture, $"{c.V.GetSurfaceSpeed():0.0}"), "m/s", Yellow);
        return y + half + 14f * s;
    }

    // ---------- JETS ----------
    private static float JetsTab(Ctx c, int pane, float x0, float y, float right)
    {
        float cThrust = right - 150f * s, cFuel = right - 64f * s;
        P.Text(new Vector2(x0, y), "ENGINE", Dim, DimA, 10f * s);
        P.Text(new Vector2(cThrust, y), "THRUST", Dim, DimA, 10f * s, 1f);
        P.Text(new Vector2(cFuel, y), "FUEL FLOW", Dim, DimA, 10f * s, 1f);
        P.Text(new Vector2(right, y), "INTAKE", Dim, DimA, 10f * s, 1f);
        y += 18f * s;
        double flow = 0.0, thrust = 0.0;
        for (int i = 0; i < c.Jets.Count; i++)
        {
            var (_, type, u) = c.Jets[i];
            flow += u.AppliedFlow;
            thrust += u.Applied + u.Push;
            P.Text(new Vector2(x0, y), Fit($"{i + 1} {JetModel.Title(type.Kind)}", 11f * s, cThrust - 62f * s - x0), Ink, 1f, 11f * s);
            NumRight(cThrust, y, string.Create(CultureInfo.InvariantCulture, $"{(u.Applied + u.Push) / 1000.0:0.0}"), "kN");
            NumRight(cFuel, y, string.Create(CultureInfo.InvariantCulture, $"{u.AppliedFlow:0.00}"), "kg/s");
            NumRight(right, y, string.Create(CultureInfo.InvariantCulture, $"{100.0 * u.Supply:0}"), "%", u.Supply < 0.95f ? Amber : Ink);
            y += 18f * s;
        }
        // the sum of the rows above, and how long the fuel lasts at this flow. Both rows are always there.
        P.Line(new Vector2(x0, y - 8f * s), new Vector2(right, y - 8f * s), Ink, 0.22f);
        y += 2f * s;
        P.Text(new Vector2(x0, y), "TOTAL", Dim, DimA, 10f * s);
        NumRight(cThrust, y, string.Create(CultureInfo.InvariantCulture, $"{thrust / 1000.0:0.0}"), "kN");
        NumRight(cFuel, y, string.Create(CultureInfo.InvariantCulture, $"{flow:0.00}"), "kg/s");
        y += 18f * s;
        P.Text(new Vector2(x0, y), "ENDURANCE", Dim, DimA, 10f * s);
        string lasts = Endurance(c.V, flow);
        P.Text(new Vector2(right, y), lasts.Length > 0 ? lasts : "no fuel flow", lasts.Length > 0 ? Ink : Dim, lasts.Length > 0 ? 1f : DimA, 12f * s, 1f);
        y += 22f * s;
        Pick("test", x0, y, "TEST WINDOW", TestOpen, () => TestOpen = !TestOpen);
        return y + 20f * s;
    }

    // ---------- pieces ----------

    /// <summary>Marks a row's box: under the pointer, the row draws its hover-only controls next frame (_hotWas).</summary>
    private static void Hot(string id, float top, float bottom, float left, float right)
    {
        if (_mouse.X < left - 6f * s || _mouse.X > right + 6f * s || _mouse.Y < top || _mouse.Y > bottom) return;
        _hotNow = id;
    }

    /// <summary>A choice: bright and underlined while it is on, dim while it is off. Returns its width.</summary>
    private static float Pick(string id, float x, float y, string text, bool on, Action click)
    {
        float size = 12f * s;
        float w = P.Text(new Vector2(x, y), text, on ? Ink : Dim, on ? 1f : DimA, size);
        if (on) P.Line(new Vector2(x, y + 8f * s), new Vector2(x + w, y + 8f * s), Ink, 1f);
        Vector2 min = new(x - 2f * s, y - 8f * s), max = new(x + w + 2f * s, y + 9f * s);
        bool hot = _mouse.X >= min.X && _mouse.X <= max.X && _mouse.Y >= min.Y && _mouse.Y <= max.Y;
        if (hot && !on) P.Line(new Vector2(x, y + 8f * s), new Vector2(x + w, y + 8f * s), Dim, 0.5f);
        Hits.Add(new Hit(id, min, max, click, null));
        return w;
    }

    /// <summary>A number in white with its unit dim after it. Returns its width.</summary>
    private static float Num(float x, float y, string number, string unit, Rgb col, float size = 13f)
    {
        float w = P.Text(new Vector2(x, y), number, col, 1f, size * s);
        if (unit.Length > 0) w += 4f * s + P.Text(new Vector2(x + w + 4f * s, y), unit, Dim, DimA, 10.5f * s);
        return w;
    }

    /// <summary>The same, its right edge at <paramref name="right"/>.</summary>
    private static void NumRight(float right, float y, string number, string unit, Rgb? col = null)
    {
        float uw = unit.Length > 0 ? P.Text(new Vector2(right, y), unit, Dim, DimA, 10.5f * s, 1f) + 4f * s : 0f;
        P.Text(new Vector2(right - uw, y), number, col ?? Ink, 1f, 12f * s, 1f);
    }

    /// <summary>
    /// A number with its label and unit: dragged sideways it slides (drag: pixels), double-clicked it can be typed,
    /// and with <paramref name="arrows"/> a click arrow either side steps it (step: -1 or +1). Returns its width.
    /// With <paramref name="room"/> the arrows' room is kept while they are hidden.
    /// </summary>
    private static float Number(string id, float x, float y, string label, string text, string unit, bool arrows,
        Action<int> step, Action<double> drag, double now, Action<double> type, bool room = false, string widest = "", float size = 12f)
    {
        // widest: the longest the number gets. Its place is kept that wide and the number stands at the right of it, so
        // what follows (the unit, the arrow that raises it) stays where it is when the number gains or loses a digit
        // (Rhen, 2026-12-04: "when going from single digit to multi digit the arrow that you click to increase climb
        // changes position").
        float x1 = x;
        // room: the arrows' place is kept while they are not shown, so the number does not jump when they come
        float arrow = P.TextWidth("<", 12f * s) + 5f * s;
        if (arrows) x1 += Chip(id + "-", new Vector2(x1, y), "<", Dim, false, () => step(-1)) + 5f * s;
        else if (room) x1 += arrow;
        if (label.Length > 0) x1 += P.Text(new Vector2(x1, y), label, Dim, DimA, 10.5f * s) + 5f * s;
        float w = MathF.Max(P.TextWidth(text, size * s), widest.Length > 0 ? P.TextWidth(widest, size * s) : 0f);
        P.Text(new Vector2(x1 + w, y), text, Ink, 1f, size * s, 1f);
        Hits.Add(new Hit(id, new Vector2(x1 - 2f * s, y - 8f * s), new Vector2(x1 + w + 2f * s, y + 8f * s), null, d => drag(d.X),
            new Typing(now.ToString("0.##", CultureInfo.InvariantCulture), type)));
        x1 += w;
        if (unit.Length > 0) x1 += 4f * s + P.Text(new Vector2(x1 + 4f * s, y), unit, Dim, DimA, 10.5f * s);
        if (arrows) x1 += 5f * s + Chip(id + "+", new Vector2(x1 + 5f * s, y), ">", Dim, false, () => step(1));
        else if (room) x1 += arrow;
        return x1 - x;
    }

    /// <summary>Whether the pointer is in a box this frame.</summary>
    private static bool Over(Vector2 min, Vector2 max) => _mouse.X >= min.X && _mouse.X <= max.X && _mouse.Y >= min.Y && _mouse.Y <= max.Y;

    /// <summary>
    /// A few words on what a row is, between <paramref name="left"/> and <paramref name="right"/> on the row's own
    /// line, drawn only while <paramref name="show"/> (the pointer is on the row's name) or the check asks for all of
    /// them. It is never cut and never wrapped: one that does not fit is left out, and noted as a fault while checking,
    /// so a panel never changes size with the pointer.
    /// </summary>
    private static void Hint(bool show, float left, float right, float y, string text)
    {
        if (!show && !ForceHints) return;
        float w = P.TextWidth(text, 9.5f * s);
        if (w > right - left)
        {
            if (Checking && Faults.Count < 300) Faults.Add(string.Create(CultureInfo.InvariantCulture, $"hint '{text}' needs {w / s:0} px and has {(right - left) / s:0}"));
            return;
        }
        P.Text(new Vector2(left, y), text, Dim, DimA, 9.5f * s);
    }

    /// <summary>
    /// One limit as a row: its name, a bar, the value now, a stroke, the limit and its unit, and LIMIT where the limit
    /// can be switched off. On the bar the fill is the value now, the amber tick is the limit (grey while it is off), a
    /// tick above the line is the most available now and a tick below it is what full stick gives. A drag on the bar
    /// or on the limit's number moves the limit; a double-click on the number types it. With the pointer on the name,
    /// the rest of the row gives way to a line saying what the row is: the row has no other room for it, and nothing may
    /// grow under the pointer. <paramref name="nameW"/> is the name's column, unscaled.
    /// </summary>
    private static float LimitRow(string id, float x0, float y, float right, float nameW, string name, string hint,
        double now, double max, double limit, bool on, double full, double available, string nowText, string limitText, string unit, Rgb fill,
        Action? toggle, Action<double>? moveLimit, double limitNow = double.NaN, Action<double>? typeLimit = null)
    {
        float size = 12f * s, b0 = x0 + nameW * s;
        float nw = P.Text(new Vector2(x0, y), name, Dim, DimA, 11f * s);
        if (ForceHints || Over(new Vector2(x0 - 2f * s, y - 9f * s), new Vector2(x0 + nw + 4f * s, y + 9f * s)))
        {
            Hint(true, b0, right, y, hint);
            return y + 18f * s;
        }
        // from the right, each in a column as wide as the widest thing it holds, so the three rows line up
        float xr = right;
        if (toggle is not null)
        {
            float tw = P.TextWidth("LIMIT", size);
            Pick(id + ":on", right - tw, y, "LIMIT", on, toggle);
            xr -= tw + 8f * s;
        }
        float uw = P.TextWidth("deg/s", 10.5f * s);
        P.Text(new Vector2(xr - uw, y), unit, Dim, DimA, 10.5f * s);
        xr -= uw + 4f * s;
        float lw = P.TextWidth("00.0", size), numMax = xr;
        P.Text(new Vector2(xr, y), limitText, on ? Amber : Dim, on ? 1f : DimA, size, 1f);
        xr -= lw + 4f * s;
        P.Text(new Vector2(xr, y), "/", Dim, DimA, size, 1f);
        xr -= P.TextWidth("/", size) + 4f * s;
        P.Text(new Vector2(xr, y), nowText, fill, 1f, size, 1f);
        xr -= P.TextWidth("STALL", size) + 8f * s;       // the widest the value now reads

        float len = MathF.Max(20f * s, xr - b0);
        float X(double val) => b0 + len * (float)Math.Clamp(val / max, 0.0, 1.0);
        P.Line(new Vector2(b0, y), new Vector2(b0 + len, y), Ink, 0.45f);
        P.Line(new Vector2(b0, y), new Vector2(X(now), y), fill, 1f, 3f);
        if (double.IsFinite(available)) P.Line(new Vector2(X(available), y - 6f * s), new Vector2(X(available), y - 1f * s), Ink, 0.9f);
        if (double.IsFinite(full) && full > 0) P.Line(new Vector2(X(full), y + 1f * s), new Vector2(X(full), y + 6f * s), Ink, 0.9f);
        P.Line(new Vector2(X(limit), y - 6f * s), new Vector2(X(limit), y + 6f * s), on ? Amber : Dim, 1f, 1.6f);
        if (moveLimit is { } move)
        {
            Hits.Add(new Hit(id + ":bar", new Vector2(b0 - 4f * s, y - 8f * s), new Vector2(b0 + len + 4f * s, y + 8f * s), null, d => move(d.X / len * max)));
            Hits.Add(new Hit(id + ":num", new Vector2(numMax - lw - 2f * s, y - 8f * s), new Vector2(numMax + 2f * s, y + 8f * s), null, d => move(d.X / len * max),
                typeLimit is null ? null : new Typing(limitNow.ToString("0.##", CultureInfo.InvariantCulture), typeLimit)));
        }
        return y + 18f * s;
    }

    /// <summary>
    /// One of the assist's settings as a row: its name, a bar from `lo` to `hi` pulled left and right with a mark where it
    /// stands and a short tick at the default, then its number and unit, which can be pulled too and typed by a
    /// double-click, and at the right a dim readout of what the setting means now (room kept for the widest, so the bar
    /// does not change length as it changes). With the pointer on the name the bar gives way to a line saying what it
    /// sets (as LimitRow does).
    /// </summary>
    private static float SliderRow(float x0, float y, float right, string id, string name, string hint, double lo, double hi, double def,
        Func<double> get, Action<double> put, string unit, string readout)
    {
        float size = 12f * s, small = 10.5f * s, b0 = x0 + 50f * s;
        float nw = P.Text(new Vector2(x0, y), name, Dim, DimA, 11f * s);
        if (ForceHints || Over(new Vector2(x0 - 2f * s, y - 9f * s), new Vector2(x0 + nw + 4f * s, y + 9f * s)))
        {
            Hint(true, b0, right, y, hint);
            return y + 20f * s;
        }
        double span = Math.Max(hi - lo, 1e-9), val = Math.Clamp(get(), lo, hi);
        void Set(double to) { put(Math.Clamp(to, lo, hi)); Save(); }
        float xr = right;
        if (readout.Length > 0)
        {
            float rw = MathF.Max(P.TextWidth("HARD, AOA 00.0 deg", small), P.TextWidth(readout, small));
            P.Text(new Vector2(xr - rw, y), readout, Dim, DimA, small);
            xr -= rw + 8f * s;
        }
        float uw = P.TextWidth("deg/s", small);
        P.Text(new Vector2(xr - uw, y), unit, Dim, DimA, small);
        xr -= uw + 4f * s;
        float lw = P.TextWidth("100", size), numMax = xr;
        P.Text(new Vector2(xr, y), string.Create(CultureInfo.InvariantCulture, $"{val:0}"), Ink, 1f, size, 1f);
        xr -= lw + 10f * s;
        float len = MathF.Max(20f * s, xr - b0);
        float X(double at) => b0 + len * (float)Math.Clamp((at - lo) / span, 0.0, 1.0);
        P.Line(new Vector2(b0, y), new Vector2(b0 + len, y), Ink, 0.45f);
        P.Line(new Vector2(b0, y), new Vector2(X(val), y), Ink, 1f, 3f);
        P.Line(new Vector2(X(def), y + 1f * s), new Vector2(X(def), y + 6f * s), Ink, 0.9f);
        P.Line(new Vector2(X(val), y - 6f * s), new Vector2(X(val), y + 6f * s), Amber, 1f, 1.6f);
        Hits.Add(new Hit(id + ":bar", new Vector2(b0 - 4f * s, y - 8f * s), new Vector2(b0 + len + 4f * s, y + 8f * s), null, d => Set(get() + d.X / len * span)));
        Hits.Add(new Hit(id + ":num", new Vector2(numMax - lw - 2f * s, y - 8f * s), new Vector2(numMax + 2f * s, y + 8f * s), null, d => Set(get() + d.X / len * span),
            new Typing(val.ToString("0", CultureInfo.InvariantCulture), typed => Set(typed))));
        return y + 20f * s;
    }

    /// <summary>
    /// One setting as a row: its name at the left; at the right its number between two arrows that step it, then its unit.
    /// The number can be dragged and, by a double-click, typed. With the pointer on the name, the number gives way to a
    /// line saying what the setting is (as LimitRow does).
    /// </summary>
    private static float Setting(string id, float x0, float y, float right, string name, string hint, string text, string unit,
        Action<int> step, Action<double> drag, double now, Action<double> type)
    {
        float nw = P.Text(new Vector2(x0, y), name, Dim, DimA, 11f * s);
        if (ForceHints || Over(new Vector2(x0 - 2f * s, y - 9f * s), new Vector2(x0 + nw + 4f * s, y + 9f * s)))
        {
            Hint(true, x0 + nw + 12f * s, right, y, hint);
            return y + 20f * s;
        }
        float x = right - P.TextWidth("deg/s", 10.5f * s);
        P.Text(new Vector2(x, y), unit, Dim, DimA, 10.5f * s);
        x -= 5f * s;
        x -= Chip(id + "+", new Vector2(x, y), ">", Dim, false, () => step(1), 1f) + 5f * s;
        float w = MathF.Max(P.TextWidth(text, 12f * s), P.TextWidth("00.0", 12f * s));
        P.Text(new Vector2(x, y), text, Ink, 1f, 12f * s, 1f);
        Hits.Add(new Hit(id, new Vector2(x - w - 2f * s, y - 8f * s), new Vector2(x + 2f * s, y + 8f * s), null, d => drag(d.X),
            new Typing(now.ToString("0.##", CultureInfo.InvariantCulture), type)));
        x -= w + 5f * s;
        Chip(id + "-", new Vector2(x, y), "<", Dim, false, () => step(-1), 1f);
        return y + 20f * s;
    }

    /// <summary>One axis of one surface entry: the share of its travel it may use, written to every wing of the entry.</summary>
    private static float Travel(float x0, float y, float right, string name, int axis, double travelDeg, FlightStore.Craft set, List<WingFlight.Row> members)
    {
        float travel = (float)travelDeg;
        float now = set.Wings.TryGetValue(FlightStore.Key(members[0].Ordinal), out float[]? a) && a is not null && axis < a.Length && a[axis] >= 0f ? Math.Min(a[axis], travel) : travel;
        return Tune(x0 + 18f * s, y, right, name, now, 0f, travel, val =>
        {
            foreach (WingFlight.Row m in members)
            {
                string key = FlightStore.Key(m.Ordinal);
                if (!set.Wings.TryGetValue(key, out float[]? mine) || mine is null || mine.Length < 3) set.Wings[key] = mine = new[] { -1f, -1f, -1f };
                mine[axis] = Math.Clamp(val, 0f, travel);
            }
            FlightStore.Touch();
        }, string.Create(CultureInfo.InvariantCulture, $"{now:0} of {travel:0}"), "deg");
    }

    /// <summary>A value on a bar from <paramref name="lo"/> to <paramref name="hi"/>, set by dragging the bar.</summary>
    private static float Tune(float x0, float y, float right, string name, float val, float lo, float hi, Action<float> set, string? number = null, string unit = "%")
    {
        P.Text(new Vector2(x0, y), name, Dim, DimA, 10f * s);
        float b0 = x0 + 104f * s, b1 = right - 92f * s, len = MathF.Max(20f, b1 - b0);
        float f = hi > lo ? Math.Clamp((val - lo) / (hi - lo), 0f, 1f) : 0f;
        P.Line(new Vector2(b0, y), new Vector2(b0 + len, y), Ink, 0.45f);
        P.Line(new Vector2(b0 + len * f, y - 5f * s), new Vector2(b0 + len * f, y + 5f * s), Ink, 1f, 1.4f);
        if (lo <= 100f && hi >= 100f && number is null)
        {
            float d = b0 + len * (100f - lo) / (hi - lo);
            P.Line(new Vector2(d, y + 3f * s), new Vector2(d, y + 6f * s), Dim, 0.8f);         // the design value
        }
        string id = "tune:" + name + ":" + MathF.Round(x0).ToString(CultureInfo.InvariantCulture) + ":" + MathF.Round(y).ToString(CultureInfo.InvariantCulture);
        Hits.Add(new Hit(id, new Vector2(b0 - 4f * s, y - 8f * s), new Vector2(b0 + len + 4f * s, y + 8f * s), null,
            d => set(Math.Clamp(val + d.X / len * (hi - lo), lo, hi))));
        NumRight(right, y, number ?? string.Create(CultureInfo.InvariantCulture, $"{val:0}"), unit);
        return y + 17f * s;
    }

    /// <summary>A word that does something when clicked; boxed when it is a button rather than a switch. Returns its width.</summary>
    /// <summary>A checkbox and its name, right-aligned at <paramref name="at"/>: a square, filled when on. Its width.</summary>
    private static float Check(string id, Vector2 at, string text, bool on, Action click)
    {
        float size = 10.5f * s, box = MathF.Round(9f * s), gap = 5f * s;
        float w = P.TextWidth(text, size) + box + gap, left = at.X - w;
        Vector2 bMin = new(left, MathF.Round(at.Y - box * 0.5f)), bMax = bMin + new Vector2(box, box);
        Vector2 min = new(left - 2f * s, at.Y - 8f * s), max = new(at.X, at.Y + 8f * s);
        bool hot = _mouse.X >= min.X && _mouse.X <= max.X && _mouse.Y >= min.Y && _mouse.Y <= max.Y;
        P.Rect(bMin, bMax, on || hot ? Ink : Dim, on || hot ? 1f : DimA);
        if (on) P.RectFilled(bMin + new Vector2(2f * s), bMax - new Vector2(2f * s), Ink, 1f);
        P.Text(new Vector2(left + box + gap, at.Y), text, on || hot ? Ink : Dim, on || hot ? 1f : DimA, size);
        Hits.Add(new Hit(id, min, max, click, null));
        return w;
    }

    private static float Chip(string id, Vector2 at, string text, Rgb col, bool boxed, Action click, float align = 0f)
    {
        float size = (boxed ? 11f : 12f) * s;
        float w = P.TextWidth(text, size), pad = boxed ? 6f * s : 0f;
        float left = at.X - (w + pad * 2f) * align;
        float alpha = col.R == Dim.R && col.G == Dim.G && col.B == Dim.B ? DimA : 1f;
        P.Text(new Vector2(left + pad, at.Y), text, col, alpha, size);
        Vector2 min = new(left, at.Y - 8f * s), max = new(left + w + pad * 2f, at.Y + 8f * s);
        bool hot = _mouse.X >= min.X && _mouse.X <= max.X && _mouse.Y >= min.Y && _mouse.Y <= max.Y;
        if (boxed || hot) P.Rect(min, max, col, boxed ? 0.9f : 0.35f);
        Hits.Add(new Hit(id, min, max, click, null));
        return w + pad * 2f;
    }

    /// <summary>Text cut into lines no wider than <paramref name="width"/>, as written (not upper-cased).</summary>
    private static float Wrapped(float x0, float y, string text, float width, Rgb col, float alpha)
    {
        string line = "";
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string tryLine = line.Length == 0 ? word : line + " " + word;
            if (P.TextWidth(tryLine, 10.5f * s) > width && line.Length > 0)
            {
                P.Text(new Vector2(x0, y), line, col, alpha, 10.5f * s);
                y += 14f * s;
                line = word;
            }
            else line = tryLine;
        }
        if (line.Length > 0) { P.Text(new Vector2(x0, y), line, col, alpha, 10.5f * s); y += 18f * s; }
        return y;
    }

    /// <summary>The clicks and pulls: a small window with no look of its own under the pointer, over the one area it is on (as SpatialHud does).</summary>
    private static void Interact()
    {
        if (_typing is not null) return;     // the typing box has the pointer's attention
        bool down = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        Hit? over = null;
        if (_dragId is not null)
        {
            if (!down) { _dragId = null; Save(); }
            else foreach (Hit h in Hits) if (h.Id == _dragId) over = h;
            if (down && over is null) _dragId = null;
        }
        if (over is null)
            foreach (Hit h in Hits)
                if (_mouse.X >= h.Min.X && _mouse.X <= h.Max.X && _mouse.Y >= h.Min.Y && _mouse.Y <= h.Max.Y) over = h;
        if (over is not { } hit) return;
        bool pulling = _dragId is not null;
        Vector2 min = pulling ? _mouse - new Vector2(28f, 28f) : hit.Min;
        Vector2 size = pulling ? new Vector2(56f, 56f) : Vector2.Max(hit.Max - hit.Min, new Vector2(4f, 4f));
        ImGui.SetNextWindowPos(new float2(min.X, min.Y), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new float2(size.X, size.Y), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(0f, 0f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, new float2(1f, 1f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin("##ProcAeroPartsFlightHit", flags))
        {
            bool clicked = ImGui.InvisibleButton("##hit", new float2(size.X, size.Y));
            if (hit.Type is { } ty && ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                double.TryParse(ty.Now, NumberStyles.Float, CultureInfo.InvariantCulture, out double val);
                _typing = (hit.Min, val, ty.Set, 0);
                _dragId = null;
            }
            else if (hit.Drag is null) { if (clicked) hit.Click?.Invoke(); }
            else if (ImGui.IsItemActive())
            {
                _dragId = hit.Id;
                float2 d = ImGui.GetIO().MouseDelta;
                if (d.X != 0f || d.Y != 0f) hit.Drag(new Vector2(d.X, d.Y));
            }
            if (ImGui.IsItemHovered() || pulling) ImGui.SetMouseCursor(hit.Drag is null ? ImGuiMouseCursor.Hand : ImGuiMouseCursor.ResizeAll);
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
    }

    /// <summary>The box a double-click on a number opened: Enter sets the number, Escape or a click elsewhere leaves it.</summary>
    private static void DrawTyping()
    {
        if (_typing is not { } t) return;
        ImGui.SetNextWindowPos(new float2(t.At.X, t.At.Y - 4f), ImGuiCond.Always);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoDocking;
        bool close = false;
        if (ImGui.Begin("##ProcAeroPartsType", flags))
        {
            if (t.Frames == 0) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth(90f * s);
            double val = t.Value;
            if (ImGui.InputDouble("##value", ref val, 0.0, 0.0, default(ImString), ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CharsDecimal))
            {
                t.Set(val);
                close = true;
                Save();
            }
            t = t with { Value = val, Frames = t.Frames + 1 };
            if (ImGui.IsKeyPressed(ImGuiKey.Escape)) close = true;
            if (t.Frames > 2 && !ImGui.IsWindowFocused() ) close = true;
        }
        ImGui.End();
        _typing = close ? null : t;
    }

    // ---------- the panel's own settings ----------
    private static void Load()
    {
        _loaded = true;
        try
        {
            if (!File.Exists(FilePath)) { Save(); return; }
            var places = new float[Panes.Length, 2];
            for (int k = 0; k < Panes.Length; k++) { places[k, 0] = float.NaN; places[k, 1] = float.NaN; }
            bool sawProtection = false;
            foreach (string line in File.ReadAllLines(FilePath))
            {
                string[] kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                string k = kv[0].Trim(), val = kv[1].Trim();
                bool yes = val.Equals("true", StringComparison.OrdinalIgnoreCase);
                bool F(out float f) => float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out f);
                switch (k)
                {
                    case "classic": _classic = yes; break;
                    case "tab": int ti = Array.IndexOf(TabKeys, val); if (ti >= 0) _tab = (Tab)ti; break;
                    case "scale": if (F(out float sc)) Panes[0].Scale = Math.Clamp(sc, 0.6f, 2.2f); break;
                    case "x": F(out places[0, 0]); break;
                    case "y": F(out places[0, 1]); break;
                    case "backing": if (F(out float bk)) Panes[0].Backing = Math.Clamp(bk, 0f, 1f); break;
                    case "panel": Panes[0].State = val == "minimized" ? 1 : val == "closed" ? 2 : 0; break;
                    case "hold": HeadingHold.Heading = val.Equals("heading", StringComparison.OrdinalIgnoreCase); break;
                    case "hold_lock": HeadingHold.Lock = yes; break;
                    case "key_rate": if (F(out float kr)) HeadingHold.KeyRate = Math.Clamp(kr, 1f, 45f); break;
                    case "rate_deg": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double rd)) ProcAeroParts.Physics.AssistLevel.RateDeg = Math.Clamp(rd, ProcAeroParts.Physics.AssistLevel.RateMinDeg, ProcAeroParts.Physics.AssistLevel.RateMaxDeg); break;
                    case "stall_protection": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double sp)) { ProcAeroParts.Physics.AssistLevel.Protection = Math.Clamp(sp / 100.0, 0.0, 1.0); sawProtection = true; } break;
                    // before 2026-12-08: RATE's one strength, whose stall part the STALL row now is (taken only if the file has no stall_protection)
                    case "assist": if (!sawProtection && double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double al)) ProcAeroParts.Physics.AssistLevel.Protection = Math.Clamp(al / 100.0, 0.0, 1.0); break;
                    case "max_bank": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double mb)) HeadingHold.MaxBankDeg = Math.Clamp(mb, 10.0, 60.0); break;
                    case "turn_rate": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double tr)) HeadingHold.TurnRateDeg = Math.Clamp(tr, 1.0, 6.0); break;
                    case "glide": if (F(out float gl)) AutoLand.SlopeDeg = Math.Clamp(gl, 2f, 12f); break;
                    default:
                        // a tab's own panel: <tab>_out, <tab>_x, <tab>_y, <tab>_scale, <tab>_backing
                        int us = k.LastIndexOf('_');
                        if (us <= 0) break;
                        int p = Array.IndexOf(TabKeys, k[..us]);
                        if (p <= 0) break;
                        switch (k[(us + 1)..])
                        {
                            case "out": Panes[p].Out = yes; break;
                            case "min": Panes[p].State = yes ? 1 : 0; break;
                            case "x": F(out places[p, 0]); break;
                            case "y": F(out places[p, 1]); break;
                            case "scale": if (F(out float ps)) Panes[p].Scale = Math.Clamp(ps, 0.6f, 2.2f); break;
                            case "backing": if (F(out float pb)) Panes[p].Backing = Math.Clamp(pb, 0f, 1f); break;
                        }
                        break;
                }
            }
            for (int p = 0; p < Panes.Length; p++)
                if (float.IsFinite(places[p, 0]) && float.IsFinite(places[p, 1])) Panes[p].Place = new Vector2(places[p, 0], places[p, 1]);
        }
        catch (Exception e) { Log.Error($"flight panel settings: {e.Message}"); }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var lines = new List<string>
            {
                "# ProcAeroParts flight panel. classic = true brings back the old window in flight.",
                $"classic = {(_classic ? "true" : "false")}",
                $"tab = {TabKeys[(int)_tab]}",
                string.Create(CultureInfo.InvariantCulture, $"scale = {Panes[0].Scale:0.###}"),
                "# panel: open, minimized (only its icon) or closed (the SpatialHud mod's panel menu brings it back)",
                $"panel = {(Panes[0].State switch { 1 => "minimized", 2 => "closed", _ => "open" })}",
                "# backing: how dark the black behind a panel is, 0 (clear) to 1 (solid); the opacity control on the panel's bar sets it",
                string.Create(CultureInfo.InvariantCulture, $"backing = {Panes[0].Backing:0.##}"),
                "# hold: what the assist (T) holds, rate or heading (HeadingHold); key_rate: degrees a second the keys turn the heading and climb",
                $"hold = {(HeadingHold.Heading ? "heading" : "rate")}",
                "# hold_lock: the HEADING lock; true keeps the heading and climb set when T is pressed, false takes the craft's",
                $"hold_lock = {(HeadingHold.Lock ? "true" : "false")}",
                string.Create(CultureInfo.InvariantCulture, $"key_rate = {HeadingHold.KeyRate:0.#}"),
                "# rate_deg: the pitch rate a full pitch key asks for in RATE, 3 to 100 degrees a second",
                string.Create(CultureInfo.InvariantCulture, $"rate_deg = {ProcAeroParts.Physics.AssistLevel.RateDeg:0.#}"),
                "# stall_protection: percent, RATE's and HEADING's. 100 strict, 50 the default (the limiter at the stall angle), 0 none",
                string.Create(CultureInfo.InvariantCulture, $"stall_protection = {ProcAeroParts.Physics.AssistLevel.Protection * 100.0:0.#}"),
                string.Create(CultureInfo.InvariantCulture, $"max_bank = {HeadingHold.MaxBankDeg:0.#}"),
                string.Create(CultureInfo.InvariantCulture, $"turn_rate = {HeadingHold.TurnRateDeg:0.#}"),
                "# glide: the autolander's approach angle, degrees (it went back to 3 with every start of the game until 2026-12-04)",
                string.Create(CultureInfo.InvariantCulture, $"glide = {AutoLand.SlopeDeg:0.##}"),
            };
            if (Panes[0].Place is { } p0)
            {
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"x = {p0.X:0.####}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"y = {p0.Y:0.####}"));
            }
            lines.Add("# a tab separated into a panel of its own: <tab>_out, <tab>_min (minimized), and that panel's place, size and backing");
            for (int k = 1; k < Panes.Length; k++)
            {
                Pane pane = Panes[k];
                string n = TabKeys[k];
                lines.Add($"{n}_out = {(pane.Out ? "true" : "false")}");
                lines.Add($"{n}_min = {(pane.State == 1 ? "true" : "false")}");
                if (pane.Place is { } pp)
                {
                    lines.Add(string.Create(CultureInfo.InvariantCulture, $"{n}_x = {pp.X:0.####}"));
                    lines.Add(string.Create(CultureInfo.InvariantCulture, $"{n}_y = {pp.Y:0.####}"));
                }
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{n}_scale = {pane.Scale:0.###}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{n}_backing = {pane.Backing:0.##}"));
            }
            File.WriteAllLines(FilePath, lines);
        }
        catch (Exception e) { Log.Error($"flight panel settings: {e.Message}"); }
    }
}
