using System.Globalization;
using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The mod's flight menu, drawn in the look of the SpatialHud mod (Rhen, 2026-11-28: "can you make
/// proc-aero parts have a similar style of UI for the in flight menu? it should still be part of our mod so
/// when someone doesn't have spatial UI they can still use that menu though"). It needs nothing from
/// SpatialHud: the drawing (HudPen) is copied, not shared.
///
/// <para>It takes over the flight sections of the old window: "Wings and controls" (WingFlightPanel) and the
/// flight half of "Landing gear" (GearPanel). The editor keeps the old window. The two test sections, "Jet
/// engines" and "Plume preview", stay in the old window, which opens from the panel's JETS AND PLUME chip.</para>
///
/// <para>Closed (the mockup Rhen passed, https://claude.ai/artifact/3WWXRxK4FKuXtsiT8Ti16N): one line
/// of switches (gear, parking brake, flaps, airbrake), the three limiter bars with one number each, the
/// assist and autoland switches, and one number per wheel. OPEN adds every figure, the autoland's strips,
/// the control surfaces' travel and each wheel's tuning, in a second column to the left. It opens and
/// closes only by its button (Rhen: "lets have a button that expands it and closes it instead of
/// expanding on mouse over").</para>
///
/// <para>Each limiter bar shows the load now (the white fill), the limit (the amber mark: drag the bar to
/// move it, click the axis's name to switch the limit on or off), what a full stick would pull here (blue)
/// and, for pitch, the most the wings could carry (grey). The panel moves with its yellow cross and scales
/// with its blue corner, as SpatialHud's do; its place, size and open state are kept in
/// My Games/Kitten Space Agency/ProcAeroParts/flight_panel.txt, where <c>classic = true</c> brings back the
/// old window in flight.</para>
/// </summary>
internal static class FlightHud
{
    /// <summary>The panel was drawn this frame: the old window's flight sections stand down.</summary>
    public static bool InUse { get; private set; }
    /// <summary>The old window is open for the two test sections, jets and plume.</summary>
    public static bool TestOpen;

    private static bool _classic, _open, _loaded, _guidance;
    /// <summary>For the in-game test's picture: the panel drawn open without the player's choice being changed or saved.</summary>
    public static bool ForceOpen;
    private static bool Open => _open || ForceOpen;
    private static float _scale = 1f;
    /// <summary>
    /// How dark the black behind the panel is, 0 (clear) to 1 (solid), set by the fade grip left of the move
    /// button (Rhen, 2026-11-30: "give the proc-aero spatial UI a subtle black background ... a transparency
    /// slider like the navball UI"). The panel's size is only known once it is drawn, so the black is laid
    /// under it from the size it had the frame before.
    /// </summary>
    private static float _backing = 0.35f;
    private static (Vector2 Min, Vector2 Max)? _box;
    private static Vector2? _place;
    private static int _gearPick;

    private static readonly HudPen P = new();
    private sealed record Hit(string Id, Vector2 Min, Vector2 Max, Action? Click, Action<Vector2>? Drag);
    private static readonly List<Hit> Hits = new();
    private static string? _dragId;
    private static Vector2 _mouse;
    private static float s = 1f;

    private static readonly Rgb Ink = new(0xe6, 0xeb, 0xf2), Dim = new(0x8e, 0x9b, 0xb0), Amber = new(0xff, 0xc8, 0x57),
        Blue = new(0x5a, 0xa9, 0xff), Yellow = new(0xff, 0xd8, 0x4a), Teal = new(0x5f, 0xe0, 0xc8), Leaf = new(0x4d, 0xf0, 0x7a),
        Warn = new(0xff, 0x5d, 0x4d);

    private const float W = 330f, D = 400f, Gap = 36f;

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Kitten Space Agency", "ProcAeroParts", "flight_panel.txt");

    public static void Draw()
    {
        InUse = false;
        if (!_loaded) Load();
        if (_classic || Program.Editor is not null || Program.EditorFlag) return;
        Vehicle? v = Program.ControlledVehicle;
        if (v is null || v.IsDisposed) return;
        WingFlight.Flight? fl = WingFlight.FlightOf(v);
        bool wings = fl is { WingCount: > 0 };
        var gear = GearParts.Gear(v).ToList();
        if (!wings && gear.Count == 0 && JetParts.Jets(v).Count == 0) return;
        InUse = true;

        Hits.Clear();
        ImGuiViewportPtr vp = ImGui.GetMainViewport();
        s = Math.Clamp(vp.Size.Y / 1080f, 0.8f, 1.7f) * _scale;
        float2 mp = ImGui.GetMousePos();
        _mouse = new Vector2(mp.X, mp.Y);
        Vector2 vpMin = new(vp.Pos.X, vp.Pos.Y), vpSize = new(vp.Size.X, vp.Size.Y);
        Vector2 a = _place is { } pl ? vpMin + pl * vpSize : vpMin + new Vector2(vpSize.X - 40f * s, vpSize.Y * 0.56f);
        P.Begin(ImGui.GetBackgroundDrawList());
        if (_box is { } box) P.RectFilled(box.Min, box.Max, new Rgb(0, 0, 0), _backing, 6f * s);
        P.ResetBounds();   // the backing itself is not part of what it has to cover

        // keep a gear that has just failed remembered as broken (the old window did this)
        foreach (var (_, _, unit) in gear)
            if (unit.Runtime.Broken != unit.StoredBroken) { unit.StoredBroken = unit.Runtime.Broken; GearStore.Remember(unit.StoreKey, unit); }

        float bottom = Controls(v, fl, wings, gear, a);
        if (Open) bottom = MathF.Max(bottom, Details(v, fl, wings, gear, a - new Vector2((W + Gap) * s, 0f)));

        // move and scale, at the bottom right of the panel, in SpatialHud's colours
        Vector2 mv = new(a.X - 30f * s, bottom + 10f * s), sc = new(a.X - 8f * s, bottom + 10f * s);
        P.Line(mv - new Vector2(6f * s, 0f), mv + new Vector2(6f * s, 0f), Yellow, 0.9f, 1.3f);
        P.Line(mv - new Vector2(0f, 6f * s), mv + new Vector2(0f, 6f * s), Yellow, 0.9f, 1.3f);
        P.Triangle(sc + new Vector2(6f, -6f) * s, sc + new Vector2(6f, 6f) * s, sc + new Vector2(-6f, 6f) * s, Blue, 0.9f, true);
        Hits.Add(new Hit("move", mv - new Vector2(9f, 9f) * s, mv + new Vector2(9f, 9f) * s, null, d =>
        {
            Vector2 now = (_place is { } p ? vpMin + p * vpSize : a) + d;
            _place = Vector2.Clamp((now - vpMin) / vpSize, Vector2.Zero, Vector2.One);
        }));
        Hits.Add(new Hit("scale", sc - new Vector2(9f, 9f) * s, sc + new Vector2(9f, 9f) * s, null, d => _scale = Math.Clamp(_scale + (d.X + d.Y) * 0.004f, 0.6f, 2.2f)));

        // the fade grip, as SpatialHud's navball has: a small circle filled from the bottom as far as the black
        // is dark; pull right or up for darker
        Vector2 fg = new(a.X - 52f * s, bottom + 10f * s);
        bool fhot = _dragId == "fade" || Vector2.Distance(fg, _mouse) < 10f * s;
        Rgb fcol = fhot ? Ink : Dim;
        float fa = fhot ? 1f : 0.6f, fr = 5.5f * s;
        for (float yy = fr - 1f; yy > fr - 2f * fr * _backing; yy -= 1f)
        {
            float hw = MathF.Sqrt(MathF.Max(0f, fr * fr - yy * yy));
            P.Line(fg + new Vector2(-hw, yy), fg + new Vector2(hw, yy), fcol, fa * 0.8f);
        }
        for (int k = 0; k < 24; k++)
        {
            float t0 = k * MathF.Tau / 24f, t1 = (k + 1) * MathF.Tau / 24f;
            P.Line(fg + new Vector2(MathF.Cos(t0), MathF.Sin(t0)) * fr, fg + new Vector2(MathF.Cos(t1), MathF.Sin(t1)) * fr, fcol, fa);
        }
        if (fhot) P.Text(fg + new Vector2(0f, -fr - 11f * s), string.Create(CultureInfo.InvariantCulture, $"BACKING {MathF.Round(_backing * 100f):0}%"), Ink, 1f, 10f * s, 0.5f);
        Hits.Add(new Hit("fade", fg - new Vector2(10f, 11f) * s, fg + new Vector2(10f, 11f) * s, null, d => _backing = Math.Clamp(_backing + (d.X - d.Y) * 0.006f, 0f, 1f)));

        // where the black goes next frame: round everything drawn this frame (HudPen's bounds), with a margin
        if (P.HasBounds) _box = (P.BoundsMin - new Vector2(10f, 8f) * s, P.BoundsMax + new Vector2(10f, 8f) * s);

        Interact();
        FlightStore.Flush();
        GearStore.Flush();
    }

    // ---------- the controls column (always) ----------
    private static float Controls(Vehicle v, WingFlight.Flight? fl, bool wings, List<(Part Part, GearParts.Type Type, GearParts.Unit Unit)> gear, Vector2 a)
    {
        float x0 = a.X - W * s, y = a.Y + 8f * s;
        P.Text(new Vector2(x0, y), "AERO", Dim, 1f, 11f * s);
        Chip("open", new Vector2(a.X, y), Open ? "CLOSE" : "OPEN", Ink, true, () => { _open = !_open; Save(); }, 1f);
        y += 22f * s;

        FlightStore.Craft? set = wings ? FlightStore.For(fl!.StoreKey) : null;
        if (Open && wings)
        {
            StructuralLoad load = v.StructuralLoad;
            P.Text(new Vector2(x0, y), Up($"{fl!.Speed:0} m/s  Mach {fl.Mach:0.00}  air load {fl.Q / 1000.0:0.0} of {load.MaxDynamicPressure / 1000.0:0} kPa"), Dim, 1f, 10f * s);
            y += 20f * s;
        }

        // switches: gear, parking brake, flaps, airbrake
        float x = x0;
        void Next(float w) { x += w + 16f * s; if (x > a.X - 60f * s) { x = x0; y += 20f * s; } }
        if (gear.Count > 0)
        {
            bool up = GearParts.AnyUp(v);
            Next(Chip("gear", new Vector2(x, y), Open ? (up ? "GEAR UP" : "GEAR DOWN") : "GEAR", up ? Dim : Leaf, false, () => GearParts.Set(v, !up)));
            Next(Chip("brake", new Vector2(x, y), Open ? "PARKING BRAKE" : "BRAKE", GearPanel.BrakesOn ? Ink : Dim, false, () => GearPanel.BrakesOn = !GearPanel.BrakesOn));
        }
        if (wings)
        {
            float fw = P.Text(new Vector2(x, y), "FLAPS", Ink, 1f, 12f * s) + 6f * s;
            int notch = (int)Math.Round(fl!.Flap * 3.0);
            for (int k = 1; k <= 3; k++)
            {
                Vector2 b0 = new(x + fw + (k - 1) * 13f * s, y - 4.5f * s), b1 = b0 + new Vector2(9f, 9f) * s;
                if (k <= notch) P.RectFilled(b0, b1, Ink, 1f);
                P.Rect(b0, b1, Ink, 1f);
                int kk = k;
                Hits.Add(new Hit($"flap{k}", b0 - new Vector2(2f, 4f) * s, b1 + new Vector2(2f, 4f) * s, () => fl.Flap = (notch == kk ? kk - 1 : kk) / 3.0, null));
            }
            Next(fw + 39f * s);
            bool brake = fl.Airbrake > 0.5;
            Next(Chip("airbrake", new Vector2(x, y), Open ? (brake ? "AIRBRAKE OUT" : "AIRBRAKE IN") : "AIRBRAKE", brake ? Ink : Dim, false, () => fl.Airbrake = brake ? 0.0 : 1.0));
        }
        if (x > x0) y += 20f * s;
        y += 6f * s;

        // the three limiter bars
        if (wings)
        {
            WingFlight.Flight f = fl!;
            FlightStore.Craft c = set!;
            double pitchMax = Math.Max(1.0, Math.Max(Math.Max(f.GAvailable, c.MaxG), Math.Max(f.GFull, Math.Abs(f.GNow)))) * 1.1;
            y = Limiter("pitch", x0, y, "PITCH", Math.Abs(f.GNow), pitchMax, c.MaxG, c.LimitG, f.GFull, f.GAvailable, $"{Math.Abs(f.GNow):0.0} G",
                () => { c.LimitG = !c.LimitG; FlightStore.Touch(); }, d => { c.MaxG = (float)Math.Clamp(c.MaxG + d, 1.0, 20.0); FlightStore.Touch(); },
                $"limit {c.MaxG:0.0}  full stick {f.GFull:0.0}  wings can {f.GAvailable:0.0}{(c.LimitG ? "" : "  limit off")}");
            double yawMax = Math.Max(1.0, Math.Max(c.MaxG, Math.Max(f.Yaw.Full, Math.Abs(f.Yaw.Now)))) * 1.1;
            y = Limiter("yaw", x0, y, "YAW", Math.Abs(f.Yaw.Now), yawMax, c.MaxG, c.LimitYaw, f.Yaw.Full, double.NaN, $"{Math.Abs(f.Yaw.Now):0.0} G",
                () => { c.LimitYaw = !c.LimitYaw; FlightStore.Touch(); }, d => { c.MaxG = (float)Math.Clamp(c.MaxG + d, 1.0, 20.0); FlightStore.Touch(); },
                $"limit {c.MaxG:0.0}  full rudder {f.Yaw.Full:0.0}{(c.LimitYaw ? "" : "  limit off")}");
            double rollNow = Math.Abs(f.Rates.Y) * 180.0 / Math.PI, rollFull = f.RollFull * 180.0 / Math.PI;
            double rollMax = Math.Max(30.0, Math.Max(c.MaxRoll, Math.Max(rollFull, rollNow))) * 1.1;
            y = Limiter("roll", x0, y, "ROLL", rollNow, rollMax, c.MaxRoll, c.LimitRoll, rollFull, double.NaN, $"{rollNow:0} DEG/S",
                () => { c.LimitRoll = !c.LimitRoll; FlightStore.Touch(); }, d => { c.MaxRoll = (float)Math.Clamp(c.MaxRoll + d, 30.0, 720.0); FlightStore.Touch(); },
                $"limit {c.MaxRoll:0} deg/s  full stick {rollFull:0} deg/s{(c.LimitRoll ? "" : "  limit off")}");
            y += 4f * s;

            // assist and autoland
            x = x0;
            x += Chip("assist", new Vector2(x, y), Open ? (c.Smooth ? "SMOOTH ASSIST ON" : "SMOOTH ASSIST OFF") : "ASSIST", c.Smooth ? Teal : Dim, false, () => { c.Smooth = !c.Smooth; FlightStore.Touch(); }) + 16f * s;
            Chip("autoland", new Vector2(x, y), "AUTOLAND", AutoLand.Flying ? Teal : Dim, false, () => { _open = true; Save(); });
            y += 18f * s;

            // What the assist (T) holds: RATE, as it always did, or HEADING (HeadingHold): a compass heading and a climb,
            // wings level, turned by the pilot's keys at KEYS degrees a second. Made easier on 2026-12-01 (Rhen: "it wasn't
            // working well for me ... robust and easy to use"): switching to HEADING also switches the assist on, each
            // number has arrows either side that step it (5 degrees of heading, 1 of climb) besides dragging it, LEVEL
            // holds the heading flown now and level flight, and the line under says what it is flying and, when that is
            // less climb than asked, why.
            x = x0;
            // The assist and what it holds, as plainly as the panel can say it (Rhen, 2026-12-01: clicking "HOLD RATE" to be
            // rid of it switched the heading hold on, and "something is still controlling it"). ASSIST ON/OFF is the T key;
            // HOLDS picks RATE or HEADING, the one lit is the one set. Choosing HEADING arms it for this craft and switches
            // the assist on; with the assist off neither does anything and the stick is the pilot's alone.
            bool assistOn = v.FlightComputer.AttitudeMode != FlightComputerAttitudeMode.Manual;
            void ToggleAssist() => InputEvents.VehicleInputBuffer.Add(new InputEvents.VehicleInputData { Vehicle = v, Action = InputAction.ToggleStabilization, KeyAction = Brutal.GlfwApi.GlfwKeyAction.Press });
            x += Chip("assist-onoff", new Vector2(x, y), assistOn ? "ASSIST ON (T)" : "ASSIST OFF (T)", assistOn ? Teal : Dim, false, ToggleAssist) + 14f * s;
            x += P.Text(new Vector2(x, y), "HOLDS", Dim, 1f, 11f * s) + 6f * s;
            x += Chip("hold-rate", new Vector2(x, y), "RATE", !HeadingHold.Heading ? Ink : Dim, !HeadingHold.Heading,
                () => { HeadingHold.Heading = false; Save(); }) + 6f * s;
            x += Chip("hold", new Vector2(x, y), "HEADING", HeadingHold.Heading ? Teal : Dim, HeadingHold.Heading,
                () =>
                {
                    HeadingHold.Heading = true;
                    HeadingHold.Arm(v);
                    if (!assistOn) ToggleAssist();
                    Save();
                }) + 14f * s;
            x += Chip("guidance", new Vector2(x, y), "SET GUIDANCE", _guidance ? Ink : Dim, _guidance, () => { _guidance = !_guidance; Save(); });
            if (HeadingHold.Heading || _guidance)
            {
                // SET GUIDANCE (Rhen, 2026-12-01: "a new menu ... called 'set guidance' where the user can set heading climb
                // and anything else that the hold guidance uses"): open, every number the hold flies by, each with arrows
                // and dragging; closed, only the heading and climb wanted.
                y += 18f * s; x = x0;
                if (_guidance)
                {
                    x += Stepper("hdg", x, y, string.Create(CultureInfo.InvariantCulture, $"HDG {HeadingHold.HeadingDeg:000}"),
                        d => HeadingHold.HeadingDeg = ((Math.Round(HeadingHold.HeadingDeg / 5.0) * 5.0 + d * 5.0) % 360.0 + 360.0) % 360.0,
                        d => HeadingHold.HeadingDeg = ((HeadingHold.HeadingDeg + d * 0.5) % 360.0 + 360.0) % 360.0) + 12f * s;
                    x += Stepper("climb", x, y, string.Create(CultureInfo.InvariantCulture, $"CLIMB {HeadingHold.ClimbDeg:+0;-0;0}"),
                        d => HeadingHold.ClimbDeg = Math.Clamp(Math.Round(HeadingHold.ClimbDeg) + d, -30.0, 30.0),
                        d => HeadingHold.ClimbDeg = Math.Clamp(HeadingHold.ClimbDeg + d * 0.05, -30.0, 30.0)) + 12f * s;
                    x += Chip("take", new Vector2(x, y), "TAKE CURRENT", Ink, false, HeadingHold.TakeCurrent) + 12f * s;
                    Chip("level", new Vector2(x, y), "LEVEL", Ink, false, () => { HeadingHold.HeadingDeg = Math.Round(HeadingHold.NowHeadingDeg); HeadingHold.ClimbDeg = 0.0; });
                    y += 18f * s; x = x0;
                    x += Stepper("bank", x, y, string.Create(CultureInfo.InvariantCulture, $"MAX BANK {HeadingHold.MaxBankDeg:0}"),
                        d => { HeadingHold.MaxBankDeg = Math.Clamp(Math.Round(HeadingHold.MaxBankDeg / 5.0) * 5.0 + 5.0 * d, 10.0, 60.0); Save(); },
                        d => { HeadingHold.MaxBankDeg = Math.Clamp(HeadingHold.MaxBankDeg + d * 0.1, 10.0, 60.0); Save(); }) + 12f * s;
                    x += Stepper("turnrate", x, y, string.Create(CultureInfo.InvariantCulture, $"TURN {HeadingHold.TurnRateDeg:0.0} DEG/S"),
                        d => { HeadingHold.TurnRateDeg = Math.Clamp(Math.Round(HeadingHold.TurnRateDeg * 2.0) / 2.0 + 0.5 * d, 1.0, 6.0); Save(); },
                        d => { HeadingHold.TurnRateDeg = Math.Clamp(HeadingHold.TurnRateDeg + d * 0.01, 1.0, 6.0); Save(); }) + 12f * s;
                    Stepper("keyrate", x, y, string.Create(CultureInfo.InvariantCulture, $"KEYS {HeadingHold.KeyRate:0} DEG/S"),
                        d => { HeadingHold.KeyRate = (float)Math.Clamp(Math.Round(HeadingHold.KeyRate) + d, 1.0, 45.0); Save(); },
                        d => { HeadingHold.KeyRate = (float)Math.Clamp(HeadingHold.KeyRate + d * 0.05, 1.0, 45.0); Save(); });
                }
                else
                {
                    // closed: the heading and climb with their arrows still (Rhen, 2026-12-01: "adjust the heading and climb
                    // with arrow keys in the menu like it used to have"); the rest is under SET GUIDANCE
                    x += Stepper("hdg", x, y, string.Create(CultureInfo.InvariantCulture, $"HDG {HeadingHold.HeadingDeg:000}"),
                        d => HeadingHold.HeadingDeg = ((Math.Round(HeadingHold.HeadingDeg / 5.0) * 5.0 + d * 5.0) % 360.0 + 360.0) % 360.0,
                        d => HeadingHold.HeadingDeg = ((HeadingHold.HeadingDeg + d * 0.5) % 360.0 + 360.0) % 360.0) + 12f * s;
                    x += Stepper("climb", x, y, string.Create(CultureInfo.InvariantCulture, $"CLIMB {HeadingHold.ClimbDeg:+0;-0;0}"),
                        d => HeadingHold.ClimbDeg = Math.Clamp(Math.Round(HeadingHold.ClimbDeg) + d, -30.0, 30.0),
                        d => HeadingHold.ClimbDeg = Math.Clamp(HeadingHold.ClimbDeg + d * 0.05, -30.0, 30.0)) + 12f * s;
                    Chip("take", new Vector2(x, y), "TAKE CURRENT", Ink, false, HeadingHold.TakeCurrent);
                }
                y += 16f * s;
                string line = HeadingHold.Flying && HeadingHold.Takeoff.Length > 0
                    ? $"THE HOLD IS FLYING THE TAKE-OFF: {HeadingHold.Takeoff}  (RATE or T to fly it yourself)"
                    : HeadingHold.Flying
                    ? string.Create(CultureInfo.InvariantCulture, $"THE HOLD IS FLYING THE CRAFT: heading {HeadingHold.NowHeadingDeg:000}  climb {HeadingHold.NowClimbDeg:+0.0;-0.0}  bank {HeadingHold.NowBankDeg:+0;-0;0}") +
                      (HeadingHold.Easing.Length > 0 ? string.Create(CultureInfo.InvariantCulture, $"  (climbing {HeadingHold.ClimbFlownDeg:+0;-0;0}: {HeadingHold.Easing})") : "  (A D set the heading, W S the climb; RATE or T to fly by hand)")
                    : HeadingHold.Why;
                P.Text(new Vector2(x0, y), Up(line), HeadingHold.Flying ? (HeadingHold.Easing.Length > 0 ? Amber : Dim) : Amber, 1f, 10f * s);
            }
            y += 18f * s;
            if (Open)
            {
                string gains = c.Smooth
                    ? $"pitch {100.0 * f.AssistGain.X:0}%  roll {100.0 * f.AssistGain.Y:0}%  yaw {100.0 * f.AssistGain.Z:0}%  gimbals {100.0 * f.GimbalGain:0}%"
                    : "off: springs back to where the stick was let go";
                P.Text(new Vector2(x0, y), Up(gains), Dim, 1f, 10f * s);
                y += 22f * s;
                y = Autoland(v, x0, y, a.X);
            }
        }

        // The jets in one line (Rhen, 2026-12-01: "a readout in the flight menu what the jet thrust currently is as well
        // as air supply ... as minimal as possible"): the thrust all of them give now, kN, and the share of the air they
        // want that the intakes give. NO FUEL in red when an engine is throttled up and would push, but the game gives
        // its nozzle nothing: no fuel reaches it (Rhen's SimplePassenger_001, whose engines stood on the frame's
        // side with no fuel joint).
        var jets = JetParts.Jets(v);
        if (jets.Count > 0)
        {
            double thrust = 0.0;
            bool starved = false;
            foreach (var (_, _, u) in jets)
            {
                thrust += u.Applied + u.Push;
                if (u.Throttle > 0.05f && u.Now.Thrust > 500.0 && u.Applied + u.Push < 0.02 * u.Now.Thrust) starved = true;
            }
            double air = JetParts.AirOf(v).Supply;
            x = x0;
            x += P.Text(new Vector2(x, y), "JETS", Dim, 1f, 12f * s) + 12f * s;
            x += P.Text(new Vector2(x, y), string.Create(CultureInfo.InvariantCulture, $"{thrust / 1000.0:0.0}"), Ink, 1f, 13f * s) + 4f * s;
            x += P.Text(new Vector2(x, y), "KN", Dim, 1f, 11f * s) + 16f * s;
            x += P.Text(new Vector2(x, y), "AIR", Dim, 1f, 12f * s) + 6f * s;
            x += P.Text(new Vector2(x, y), string.Create(CultureInfo.InvariantCulture, $"{100.0 * air:0}%"), air < 0.95 ? Amber : Ink, 1f, 13f * s) + 16f * s;
            if (starved) P.Text(new Vector2(x, y), "NO FUEL", Warn, 1f, 12f * s);
            y += 18f * s;
        }

        // one number a wheel: the load on it, kN
        if (gear.Count > 0 && !Open)
        {
            x = x0;
            x += P.Text(new Vector2(x, y), "WHEELS", Dim, 1f, 12f * s) + 12f * s;
            for (int i = 0; i < gear.Count && x < a.X - 40f * s; i++)
            {
                var rt = gear[i].Unit.Runtime;
                string t = rt.Broken ? $"{i + 1} BROKEN" : $"{i + 1} {gear[i].Unit.ForceAsmb.Length() / 1000:0}";
                x += P.Text(new Vector2(x, y), t, rt.Broken ? Warn : Ink, 1f, 13f * s) + 12f * s;
            }
            P.Text(new Vector2(x, y), "KN", Dim, 1f, 11f * s);
            y += 18f * s;
        }
        if (Open)
        {
            Chip("test", new Vector2(x0, y), "JETS AND PLUME (OLD WINDOW)", TestOpen ? Ink : Dim, false, () => TestOpen = !TestOpen);
            y += 18f * s;
        }
        return y;
    }

    /// <summary>One limiter bar: the axis's name (a click switches its limit), the bar (a drag moves the limit), one number, and under OPEN its figures.</summary>
    private static float Limiter(string id, float x0, float y, string name, double now, double max, double limit, bool on, double full, double wingsCan,
        string number, Action toggle, Action<double> moveLimit, string caption)
    {
        Chip(id + ":name", new Vector2(x0, y), name, on ? Amber : Dim, false, toggle);
        float b0 = x0 + 56f * s, len = 190f * s;
        float X(double val) => b0 + len * (float)Math.Clamp(val / max, 0.0, 1.0);
        P.Line(new Vector2(b0, y), new Vector2(b0 + len, y), Ink, 0.45f);
        P.Line(new Vector2(b0, y), new Vector2(X(now), y), Ink, 1f, 3f);
        if (double.IsFinite(wingsCan)) P.Line(new Vector2(X(wingsCan), y - 3f * s), new Vector2(X(wingsCan), y + 3f * s), Dim, 1f);
        if (double.IsFinite(full) && full > 0) P.Line(new Vector2(X(full), y - 3f * s), new Vector2(X(full), y + 3f * s), Blue, 1f);
        P.Line(new Vector2(X(limit), y - 5.5f * s), new Vector2(X(limit), y + 5.5f * s), on ? Amber : Dim, 1f, 1.4f);
        Hits.Add(new Hit(id + ":bar", new Vector2(b0 - 4f * s, y - 8f * s), new Vector2(b0 + len + 4f * s, y + 8f * s), null, d => moveLimit(d.X / len * max)));
        P.Text(new Vector2(b0 + len + 12f * s, y), number, Ink, 1f, 13f * s);
        y += 18f * s;
        if (Open)
        {
            P.Text(new Vector2(b0, y - 3f * s), Up(caption), Dim, 1f, 9.5f * s);
            y += 14f * s;
        }
        return y;
    }

    /// <summary>A number the pilot drags sideways (as the glide angle): the pixels dragged go to <paramref name="by"/>. Returns its width.</summary>
    /// <summary>A number with a click arrow either side (step: -1 or +1) that can also be dragged sideways (drag: pixels).</summary>
    private static float Stepper(string id, float x, float y, string text, Action<int> step, Action<double> drag)
    {
        float x1 = x;
        x1 += Chip(id + "-", new Vector2(x1, y), "<", Dim, false, () => step(-1)) + 4f * s;
        x1 += Drag(id, x1, y, text, drag) + 4f * s;
        x1 += Chip(id + "+", new Vector2(x1, y), ">", Dim, false, () => step(1));
        return x1 - x;
    }

    private static float Drag(string id, float x, float y, string text, Action<double> by)
    {
        float w = P.Text(new Vector2(x, y), text, Ink, 1f, 11f * s);
        Hits.Add(new Hit(id, new Vector2(x - 2f * s, y - 8f * s), new Vector2(x + w + 2f * s, y + 8f * s), null, d => by(d.X)));
        return w;
    }

    private static float Autoland(Vehicle v, float x0, float y, float right)
    {
        float x = x0;
        x += P.Text(new Vector2(x, y), "AUTOLAND", Dim, 1f, 12f * s) + 14f * s;
        string glide = string.Create(CultureInfo.InvariantCulture, $"GLIDE {AutoLand.SlopeDeg:0.0} DEG");
        float gw = P.Text(new Vector2(x, y), glide, Ink, 1f, 11f * s);
        Hits.Add(new Hit("glide", new Vector2(x - 2f * s, y - 8f * s), new Vector2(x + gw + 2f * s, y + 8f * s), null,
            d => AutoLand.SlopeDeg = Math.Clamp(AutoLand.SlopeDeg + d.X * 0.02f, 2f, 12f)));
        x += gw + 14f * s;
        Chip("reverse", new Vector2(x, y), "FROM THE OTHER END", AutoLand.Reverse ? Ink : Dim, false, () => AutoLand.Reverse = !AutoLand.Reverse);
        y += 18f * s;
        float width = right - x0;
        if (AutoLand.Flying)
        {
            y = Wrapped(x0, y, AutoLand.Status, width, Ink);
            Chip("stop", new Vector2(x0, y), "STOP THE AUTOMATIC LANDING", Warn, true, () => AutoLand.Disengage("stopped by the pilot"));
            return y + 22f * s;
        }
        if (AutoLand.Status.Length > 0 && AutoLand.Now == AutoLand.Stage.Stopped) y = Wrapped(x0, y, AutoLand.Status, width, Dim);
        if (AutoLand.Why.Length > 0) y = Wrapped(x0, y, "It stopped: " + AutoLand.Why, width, Amber);
        var strips = AutoLand.Strips(v);
        if (strips.Count == 0) y = Wrapped(x0, y, "No landing strip is known yet. A craft that stands still on its wheels has that place remembered as one.", width, Dim);
        for (int i = 0; i < strips.Count && i < 5; i++)
        {
            var strip = strips[i];
            float lw = Chip($"land{i}", new Vector2(x0, y), "LAND", Teal, true, () => AutoLand.Engage(v, strip));
            P.Text(new Vector2(x0 + lw + 12f * s, y), Up(strip.Name), Ink, 1f, 11f * s);
            y += 20f * s;
        }
        return y + 4f * s;
    }

    // ---------- the details column (open only) ----------
    private static float Details(Vehicle v, WingFlight.Flight? fl, bool wings, List<(Part Part, GearParts.Type Type, GearParts.Unit Unit)> gear, Vector2 a)
    {
        float x0 = a.X - D * s, y = a.Y + 8f * s;
        if (wings)
        {
            FlightStore.Craft set = FlightStore.For(fl!.StoreKey);
            P.Text(new Vector2(x0, y), "SURFACES, THE MOST EACH TURNS", Dim, 1f, 11f * s);
            y += 20f * s;
            if (fl.Rows.Count == 0) { P.Text(new Vector2(x0, y), "NO WING ABOARD HAS A CONTROL SURFACE", Dim, 1f, 10f * s); y += 18f * s; }
            var done = new HashSet<string>();
            foreach (WingFlight.Row row in fl.Rows)
            {
                if (!done.Add(row.Group)) continue;
                var members = fl.Rows.Where(r => r.Group == row.Group).ToList();
                string numbers = string.Join("+", members.Select(m => (m.Ordinal + 1).ToString(CultureInfo.InvariantCulture)));
                string what = string.Join(" ", new[] { row.Pitch ? "PITCH" : null, row.Roll ? "ROLL" : null, row.Yaw ? "YAW" : null }.Where(t => t is not null));
                P.Text(new Vector2(x0, y), $"{(members.Count > 1 ? "WINGS" : "WING")} {numbers}", Ink, 1f, 12f * s);
                P.Text(new Vector2(x0 + 110f * s, y), Up($"{row.SpanM:0.0} m  {(what.Length > 0 ? what : "no leverage")}"), Dim, 1f, 10f * s);
                P.Text(new Vector2(a.X, y), string.Join(" / ", members.Select(m => $"{m.NowDeg:+0;-0;0}")) + " DEG", Ink, 1f, 11f * s, 1f);
                y += 17f * s;
                if (row.Pitch) y = Travel(x0, y, a.X, "PITCH", 0, row.TravelDeg, set, members);
                if (row.Roll) y = Travel(x0, y, a.X, "ROLL", 1, row.TravelDeg, set, members);
                if (row.Yaw) y = Travel(x0, y, a.X, "YAW", 2, row.TravelDeg, set, members);
                if (members.Any(m => set.Wings.ContainsKey(FlightStore.Key(m.Ordinal))))
                {
                    Chip($"full{row.Ordinal}", new Vector2(x0 + 18f * s, y), "BACK TO FULL TRAVEL", Dim, false, () =>
                    {
                        foreach (WingFlight.Row m in members) set.Wings.Remove(FlightStore.Key(m.Ordinal));
                        FlightStore.Touch();
                    });
                    y += 16f * s;
                }
                y += 4f * s;
            }
            y += 8f * s;
        }

        if (gear.Count > 0)
        {
            P.Text(new Vector2(x0, y), "WHEELS  (CLICK ONE TO TUNE IT)", Dim, 1f, 11f * s);
            y += 20f * s;
            _gearPick = Math.Clamp(_gearPick, 0, gear.Count - 1);
            for (int i = 0; i < gear.Count; i++)
            {
                var (_, type, unit) = gear[i];
                var rt = unit.Runtime;
                string state = rt.Broken ? "BROKEN" : rt.Sequencer.Gear >= 1f ? "UP" : rt.Sequencer.Gear <= 0f ? "DOWN" : "MOVING";
                Rgb col = rt.Broken ? Warn : i == _gearPick ? Ink : Dim;
                int ii = i;
                float w = Chip($"gearrow{i}", new Vector2(x0, y), $"{i + 1} {type.Short.ToUpperInvariant()}  {state}", col, i == _gearPick, () => _gearPick = ii);
                string load = string.Create(CultureInfo.InvariantCulture, $"{unit.ForceAsmb.Length() / 1000:0.0} KN  {rt.CarriedMass / 1000:0.0} T");
                if (rt.Broken && GearParts.CanBreak)
                {
                    float rx = x0 + MathF.Max(w + 12f * s, 170f * s);
                    float rw = Chip($"repair{i}", new Vector2(rx, y), "REPAIR", Amber, true, () => { rt.Repair(); unit.StoredBroken = false; GearStore.Remember(unit.StoreKey, unit); });
                    P.Text(new Vector2(rx + rw + 10f * s, y), string.Create(CultureInfo.InvariantCulture, $"STRESS {rt.PeakStress * 100:0}%"), Dim, 1f, 10f * s);
                }
                else P.Text(new Vector2(a.X, y), load, Ink, 1f, 11f * s, 1f);
                y += 19f * s;
            }
            y += 4f * s;

            var (_, ptype, pu) = gear[_gearPick];
            var prt = pu.Runtime;
            var t = prt.Tuning;
            P.Text(new Vector2(x0, y), Up($"wheel {_gearPick + 1}: doors {prt.Sequencer.Doors * 100:0}% open, stroke {prt.Stroke * 100:0.0} cm, steer {prt.SteerAngleDeg:0} deg"), Dim, 1f, 9.5f * s);
            y += 16f * s;
            void Changed() => GearStore.Remember(pu.StoreKey, pu);
            y = Tune(x0, y, a.X, "SPRING", t.Spring * 100f, 30f, 300f, val => { t.Spring = val / 100f; Changed(); });
            y = Tune(x0, y, a.X, "DAMPER", t.Damper * 100f, 30f, 300f, val => { t.Damper = val / 100f; Changed(); });
            y = Tune(x0, y, a.X, "FRICTION", t.Friction * 100f, 10f, 300f, val => { t.Friction = val / 100f; Changed(); });
            if (prt.Model.Brake is not null) y = Tune(x0, y, a.X, "BRAKE", t.BrakeGain * 100f, 0f, 200f, val => { t.BrakeGain = val / 100f; Changed(); });
            if (prt.Steering is not null) y = Tune(x0, y, a.X, "STEER TRAVEL", t.SteerLimit * 100f, 0f, 100f, val => { t.SteerLimit = val / 100f; Changed(); });
            float x = x0;
            void Sw(string id, string label, bool on, Action flip)
            {
                float w = Chip(id, new Vector2(x, y), label, on ? Ink : Dim, false, () => { flip(); Changed(); });
                x += w + 14f * s;
                if (x > a.X - 80f * s) { x = x0; y += 18f * s; }
            }
            Sw("gdown", "DOWN", !pu.WantUp, () => pu.WantUp = !pu.WantUp);
            if (prt.Model.Brake is not null) Sw("gbrakes", "BRAKES", t.Brakes, () => t.Brakes = !t.Brakes);
            if (prt.Steering is not null)
            {
                Sw("gsteer", "STEERING", t.Steering, () => t.Steering = !t.Steering);
                Sw("grev", "REVERSED", t.SteerInvert, () => t.SteerInvert = !t.SteerInvert);
            }
            if (GearParts.CanBreak) Sw("gbreak", "CAN BREAK", t.Breakable, () => t.Breakable = !t.Breakable);
            Sw("gdesign", "DESIGN VALUES", false, () =>
            {
                t.Brakes = true; t.BrakeGain = 1f; t.Steering = true; t.SteerInvert = false; t.SteerLimit = 1f;
                t.Spring = 1f; t.Damper = 1f; t.Friction = 1f; t.Breakable = GearParts.CanBreak;
            });
            y += 18f * s;
        }
        return y;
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
        }, string.Create(CultureInfo.InvariantCulture, $"{now:0} OF {travel:0} DEG"));
    }

    /// <summary>A value on a bar from <paramref name="lo"/> to <paramref name="hi"/>, set by dragging the bar.</summary>
    private static float Tune(float x0, float y, float right, string name, float val, float lo, float hi, Action<float> set, string? number = null)
    {
        P.Text(new Vector2(x0, y), name, Dim, 1f, 10f * s);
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
        P.Text(new Vector2(right, y), number ?? string.Create(CultureInfo.InvariantCulture, $"{val:0}%"), Ink, 1f, 11f * s, 1f);
        return y + 17f * s;
    }

    // ---------- small pieces ----------
    /// <summary>A word that does something when clicked; boxed when it is a button rather than a switch. Returns its width.</summary>
    private static float Chip(string id, Vector2 at, string text, Rgb col, bool boxed, Action click, float align = 0f)
    {
        float size = (boxed ? 11f : 12f) * s;
        float w = P.TextWidth(text, size), pad = boxed ? 6f * s : 0f;
        float left = at.X - (w + pad * 2f) * align;
        P.Text(new Vector2(left + pad, at.Y), text, col, 1f, size);
        Vector2 min = new(left, at.Y - 8f * s), max = new(left + w + pad * 2f, at.Y + 8f * s);
        bool hot = _mouse.X >= min.X && _mouse.X <= max.X && _mouse.Y >= min.Y && _mouse.Y <= max.Y;
        if (boxed || hot) P.Rect(min, max, col, boxed ? 0.9f : 0.35f);
        Hits.Add(new Hit(id, min, max, click, null));
        return w + pad * 2f;
    }

    /// <summary>Text cut into lines no wider than <paramref name="width"/>.</summary>
    private static float Wrapped(float x0, float y, string text, float width, Rgb col)
    {
        string line = "";
        foreach (string word in Up(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string tryLine = line.Length == 0 ? word : line + " " + word;
            if (P.TextWidth(tryLine, 10f * s) > width && line.Length > 0)
            {
                P.Text(new Vector2(x0, y), line, col, 1f, 10f * s);
                y += 14f * s;
                line = word;
            }
            else line = tryLine;
        }
        if (line.Length > 0) { P.Text(new Vector2(x0, y), line, col, 1f, 10f * s); y += 16f * s; }
        return y;
    }

    private static string Up(FormattableString f) => f.ToString(CultureInfo.InvariantCulture).ToUpperInvariant();
    private static string Up(string t) => t.ToUpperInvariant();

    /// <summary>The clicks and pulls: a small window with no look of its own under the pointer, over the one area it is on (as SpatialHud does).</summary>
    private static void Interact()
    {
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
            if (hit.Drag is null) { if (clicked) hit.Click?.Invoke(); }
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

    // ---------- the panel's own settings ----------
    private static void Load()
    {
        _loaded = true;
        try
        {
            if (!File.Exists(FilePath)) { Save(); return; }
            float px = float.NaN, py = float.NaN;
            foreach (string line in File.ReadAllLines(FilePath))
            {
                string[] kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                string k = kv[0].Trim(), val = kv[1].Trim();
                switch (k)
                {
                    case "classic": _classic = val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    case "open": _open = val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                    case "scale": if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float sc)) _scale = Math.Clamp(sc, 0.6f, 2.2f); break;
                    case "x": float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out px); break;
                    case "y": float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out py); break;
                    case "hold": HeadingHold.Heading = val.Equals("heading", StringComparison.OrdinalIgnoreCase); break;
                    case "backing": if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float bk)) _backing = Math.Clamp(bk, 0f, 1f); break;
                    case "key_rate": if (float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float kr)) HeadingHold.KeyRate = Math.Clamp(kr, 1f, 45f); break;
                    case "max_bank": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double mb)) HeadingHold.MaxBankDeg = Math.Clamp(mb, 10.0, 60.0); break;
                    case "turn_rate": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double tr)) HeadingHold.TurnRateDeg = Math.Clamp(tr, 1.0, 6.0); break;
                    case "guidance_open": _guidance = val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                }
            }
            if (float.IsFinite(px) && float.IsFinite(py)) _place = new Vector2(px, py);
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
                $"open = {(_open ? "true" : "false")}",
                string.Create(CultureInfo.InvariantCulture, $"scale = {_scale:0.###}"),
                "# hold: what the assist (T) holds, rate or heading (HeadingHold); key_rate: degrees a second the keys turn the heading and climb",
                $"hold = {(HeadingHold.Heading ? "heading" : "rate")}",
                string.Create(CultureInfo.InvariantCulture, $"key_rate = {HeadingHold.KeyRate:0.#}"),
                string.Create(CultureInfo.InvariantCulture, $"max_bank = {HeadingHold.MaxBankDeg:0.#}"),
                string.Create(CultureInfo.InvariantCulture, $"turn_rate = {HeadingHold.TurnRateDeg:0.#}"),
                $"guidance_open = {(_guidance ? "true" : "false")}",
                "# backing: how dark the black behind the panel is, 0 (clear) to 1 (solid); the fade grip left of the move button sets it",
                string.Create(CultureInfo.InvariantCulture, $"backing = {_backing:0.##}"),
            };
            if (_place is { } p)
            {
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"x = {p.X:0.####}"));
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"y = {p.Y:0.####}"));
            }
            File.WriteAllLines(FilePath, lines);
        }
        catch (Exception e) { Log.Error($"flight panel settings: {e.Message}"); }
    }
}
