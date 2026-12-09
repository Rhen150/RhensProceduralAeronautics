using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// This mod's commands for KsaBridge (..\..\..\KsaBridge, PLAN.md), the folder bridge an agent outside the game talks
/// to a running KSA through. Registered BY NAME: KsaBridge's <c>KsaBridge.Bridge</c> type is looked up among the
/// loaded assemblies and its Register methods called by reflection, so neither mod needs the other to build or to run
/// (the way LaunchCatapult reads GearParts.AllStowed). The delegates use only .NET library types (System.Text.Json.Nodes)
/// and object, which is what lets reflection bind them across the two assemblies.
///
///   hold      HEADING on or off, the heading and climb wanted (HeadingHold); answers with what it flies now.
///   gear      gear up or down (GearParts.Set), optionally snapped there at once.
///   stick     replaces the bridge's own: pitch, roll and yaw held for some seconds, proportionally on the wings'
///             surfaces (WingFlight.TestCommand) as well as on the attitude keys (gimbals, RCS).
///   scenario  one of GearScenario's test modes run in this game, answered with its SCENARIO lines and a verdict.
///
/// And for <c>telemetry</c>: the deck under the craft (taken off its height, as GearScenario.Height does), the gear,
/// the hold, the jets; and the craft's axes (GearParts.NoseAndTop), so heading, pitch and bank read as the hold reads them.
/// </summary>
internal static class BridgeCommands
{
    private static bool _done;
    private static int _tries;

    /// <summary>
    /// Registers everything if KsaBridge is loaded. Called when all mods have loaded and again on the first frames (in
    /// case KsaBridge's assembly came later); gives up after three looks, so a game without KsaBridge pays nothing.
    /// </summary>
    public static void TryRegister()
    {
        if (_done || _tries++ >= 3) return;
        Type? bridge = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "KsaBridge")?.GetType("KsaBridge.Bridge");
        if (bridge is null) return;
        _done = true;
        try
        {
            MethodInfo reg = Method(bridge, "Register", typeof(string), typeof(Func<JsonObject, JsonObject>), typeof(string));
            MethodInfo regLong = Method(bridge, "RegisterLong", typeof(string), typeof(Func<JsonObject, Func<JsonObject?>>), typeof(Action), typeof(string), typeof(double));
            MethodInfo regTele = Method(bridge, "RegisterTelemetry", typeof(string), typeof(Func<object, JsonNode?>));
            MethodInfo regAxes = Method(bridge, "RegisterAxes", typeof(Func<object, double[]?>));

            reg.Invoke(null, new object[] { "textures", (Func<JsonObject, JsonObject>)(_ => new JsonObject { ["on_card"] = global::KSA.Program.Instance.BindlessTextures.TextureCount, ["limit"] = global::KSA.Program.Instance.BindlessTextures.MaxTextures, ["mod"] = TextureOnDemand.State }), "ProcAeroParts: how full the game's texture table on the graphics card is (on_card of limit) and the mod's own share (TextureOnDemand)" });
            reg.Invoke(null, new object[] { "autoland", (Func<JsonObject, JsonObject>)Land, "ProcAeroParts autolander: args go (true: engage it on the nearest runway at least 2 km long), else only read; answers its stage, status and why" });
            reg.Invoke(null, new object[] { "wings", (Func<JsonObject, JsonObject>)Wings, "ProcAeroParts: every wing of the controlled craft, slice by slice from root to tip: its angle of attack and the angle it stalls at (deg), its lift coefficient, and the sideslip" });
            reg.Invoke(null, new object[] { "report", (Func<JsonObject, JsonObject>)(a => new JsonObject { ["zip"] = DebugReport.Save(Controlled(), a["show"]?.GetValue<bool>() == true) }), "ProcAeroParts bug report, as the FLY tab's SAVE REPORT chip: the controlled craft, the flight recorder, info and logs in exports/ProcAeroParts/reports/*.zip; args show (true: select it in Explorer); answers the zip's path" });
            reg.Invoke(null, new object[] { "record", (Func<JsonObject, JsonObject>)Record, "ProcAeroParts flight recorder (the controlled craft, the last 2.5 minutes, a row a physics step): args name (writes logs/procaeroparts_flight_<name>.csv); answers the file, its rows, and how many uncommanded rolls it has caught by itself (logs/procaeroparts_roll_*.csv)" });
            reg.Invoke(null, new object[] { "alphalimit", (Func<JsonObject, JsonObject>)AlphaLimit, "ProcAeroParts angle-of-attack limiter: args on (true/false forces it for the controlled craft, \"craft\" gives the craft's own setting back), most (share of the stall angle held to), lead (s), push (0 to 1); and the sideslip limiter: slip (true/false/\"craft\"), slip_deg (the sideslip counted as 1), slip_hold (the share of it held to); answers its state" });
            reg.Invoke(null, new object[] { "ratelaw", (Func<JsonObject, JsonObject>)RateLawCommand, "ProcAeroParts RATE mode's law for a craft on its wings (RateLaw): args on (false: the assist's old law everywhere), pitch_deg (the pitch rate a full pitch key asks, deg/s); answers whether it flies the controlled craft and what it holds" });
            reg.Invoke(null, new object[] { "jetair", (Func<JsonObject, JsonObject>)JetAir, "ProcAeroParts jets, for a test craft put in the air: args supply (0 to 1: all the air the engines want, whatever the intakes give; leave out to read; -1 gives the intakes' own back); answers the engines' state" });
            reg.Invoke(null, new object[] { "fuel", (Func<JsonObject, JsonObject>)Fuel, "ProcAeroParts: every jet engine of the controlled craft and the tanks its fuel lines reach, each with the part it is in and what it holds (kg); read twice, it shows which tanks an engine is draining" });
            reg.Invoke(null, new object[] { "deck", (Func<JsonObject, JsonObject>)Deck, "ProcAeroParts: the runway surface the wheels meet, every `step` m (5) along the nearest strip's centre line and `side` m (6) either side: its length and every step in it over `jump` m (0.05)" });
            reg.Invoke(null, new object[] { "panel", (Func<JsonObject, JsonObject>)PanelCheck, "ProcAeroParts flight panel, for its pictures and its check for words over one another: args tab (fly, auto, surfaces, wheels, jets; '' for the player's own), out (every other tab in a panel of its own), hover (as if the pointer were on it), hints (every row's explanation shown in place of its values), check (true starts noting faults, false stops), clear (forget the faults noted); answers the faults noted so far. Nothing is saved" });
            reg.Invoke(null, new object[] { "gear", (Func<JsonObject, JsonObject>)Gear, "ProcAeroParts gear: args up (true/false; leave out to only read), snap (put it there at once)" });
            reg.Invoke(null, new object[] { "taxi", (Func<JsonObject, JsonObject>)Taxi, "ProcAeroParts taxi motors: args on (the WHEELS tab's TAXI switch), drive (-1 astern to 1 ahead, held in place of the pitch keys until release), release (true: back to the keys), brake (the parking brake); answers the switch, the command and the speed over the ground" });
            regLong.Invoke(null, new object[] { "hold", (Func<JsonObject, Func<JsonObject?>>)Hold, (Action)(() => { }),
                "ProcAeroParts heading hold: args on (HEADING true, RATE false), heading (deg), climb (deg), wait (s to wait for it to take the craft)", 30.0 });
            regLong.Invoke(null, new object[] { "stick", (Func<JsonObject, Func<JsonObject?>>)Stick, (Action)StickOff,
                "pitch, roll, yaw (-1 to 1) held for some game seconds: on the wings' surfaces (ProcAeroParts) and on the attitude keys; args pitch, roll, yaw, seconds", 120.0 });
            regLong.Invoke(null, new object[] { "scenario", (Func<JsonObject, Func<JsonObject?>>)Scenario, (Action)(() => { }),
                "a ProcAeroParts in-game test (GearScenario) run in this game: args craft, at (location as scenario_ksa.sh takes it), mode; or tests ['Craft:mode', ...]; answers its SCENARIO lines and the verdict", 900.0 });

            regTele.Invoke(null, new object[] { "deck_m", (Func<object, JsonNode?>)(o => GearParts.DeckUnder((Vehicle)o) is { } d ? JsonValue.Create(Math.Round(d, 2)) : null) });
            regTele.Invoke(null, new object[] { "gear", (Func<object, JsonNode?>)(o => GearState((Vehicle)o)) });
            regTele.Invoke(null, new object[] { "hold", (Func<object, JsonNode?>)(o => ReferenceEquals(o, Program.ControlledVehicle) ? HoldState() : null) });
            regTele.Invoke(null, new object[] { "jets", (Func<object, JsonNode?>)(o => JetParts.Describe((Vehicle)o) is { Length: > 0 } s ? JsonValue.Create(s) : null) });
            regAxes.Invoke(null, new object[] { (Func<object, double[]?>)(o =>
            {
                var (nose, top) = GearParts.NoseAndTop((Vehicle)o);
                return nose.Length() > 0.5 && top.Length() > 0.5 ? new[] { nose.X, nose.Y, nose.Z, top.X, top.Y, top.Z } : null;
            }) });
            Log.Info("KsaBridge found: hold, gear, stick and scenario registered");
        }
        catch (Exception e)
        {
            Log.Error($"KsaBridge registration failed: {(e.InnerException ?? e).Message}");
        }
    }

    /// <summary>
    /// The surface of the nearest landing strip as the gear reads it (PadSurface.TopOver, the pad's own collision pieces), in
    /// three lanes along it: the centre line and `side` m either side. Every place where the surface jumps by more than
    /// `jump` m from one sample to the next is listed, and every stretch with no pad under it (Rhen, 2026-12-01: "there's a
    /// bump at the end of the runway that needs fixing").
    /// </summary>
    private static JsonObject Deck(JsonObject a)
    {
        Vehicle v = Controlled();
        var strips = AutoLand.Strips(v);
        if (strips.Count == 0) throw new InvalidOperationException("no landing strip known on this body");
        // the nearest runway (not a few hundred metres ahead of where the craft stood; with the Cape's runways the
        // longest could be on the other side of the world)
        var st = Runway(strips);
        Celestial body = st.Body;
        double step = Math.Clamp(Num(a, "step") ?? 5.0, 0.5, 50.0), side = Math.Clamp(Num(a, "side") ?? 6.0, 0.0, 40.0), jump = Math.Clamp(Num(a, "jump") ?? 0.05, 0.005, 5.0);
        double3 along = st.B - st.A;
        double length = along.Length();
        along = along.Normalized();
        double3 up = (0.5 * (st.A + st.B)).Normalized();
        double3 across = double3.Cross(up, along).Normalized();
        var steps = new JsonArray();
        var gaps = new JsonArray();
        int samples = 0, missing = 0;
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (double off in new[] { -side, 0.0, side })
        {
            double? prev = null; double gapFrom = double.NaN;
            for (double d = 0.0; d <= length; d += step)
            {
                double3 at = st.A + along * d + across * off;
                double3 dir = at.Normalized();
                double ground = body.MeanRadius + body.GetTerrainHeightFromDirCcf(dir);
                samples++;
                if (PadSurface.TopOver(body, dir) is not { } top)
                {
                    missing++;
                    if (double.IsNaN(gapFrom)) gapFrom = d;
                    prev = null;
                    continue;
                }
                if (!double.IsNaN(gapFrom)) { gaps.Add(new JsonObject { ["lane_m"] = off, ["from_m"] = Math.Round(gapFrom), ["to_m"] = Math.Round(d) }); gapFrom = double.NaN; }
                double h = ground + top - body.MeanRadius;           // the surface over the mean radius
                lo = Math.Min(lo, h); hi = Math.Max(hi, h);
                if (prev is { } p && Math.Abs(h - p) > jump && steps.Count < 60)
                    steps.Add(new JsonObject { ["lane_m"] = off, ["at_m"] = Math.Round(d, 1), ["from_m"] = Math.Round(p, 2), ["to_m"] = Math.Round(h, 2), ["jump_m"] = Math.Round(h - p, 2) });
                prev = h;
            }
            if (!double.IsNaN(gapFrom)) gaps.Add(new JsonObject { ["lane_m"] = off, ["from_m"] = Math.Round(gapFrom), ["to_m"] = Math.Round(length) });
        }
        return new JsonObject
        {
            ["strip"] = st.Name, ["length_m"] = Math.Round(length), ["samples"] = samples, ["no_pad_under"] = missing,
            ["surface_low_m"] = Math.Round(lo, 2), ["surface_high_m"] = Math.Round(hi, 2), ["steps"] = steps, ["gaps"] = gaps,
        };
    }

    /// <summary>
    /// Each jet engine's tanks: the ones the game's fuel lines reach from it (PlumbedCore.ResourceManager.Entries), the
    /// part each is in and what it holds. Read twice it shows which tanks are draining, which the craft's one propellant
    /// figure cannot: Rhen's SimplePassenger_016 (2026-12-06) carries three fuel halves and a tank in its tail cone, and
    /// whether the halves fed the engines could not be told from the total.
    /// </summary>
    private static JsonObject Fuel(JsonObject a)
    {
        Vehicle v = Controlled();
        var engines = new JsonArray();
        foreach (var (part, _, _) in JetParts.Jets(v))
            foreach (RocketCore rc in part.SubtreeModules.Get<RocketCore>())
            {
                var tanks = new JsonArray();
                if (rc is PlumbedCore core && core.ResourceManager?.Entries is { } entries)
                    foreach (var t in entries)
                    {
                        if (t is null) continue;
                        double kg = t.Moles.Sum(m => (double)v.Parts.Moles.GetModuleAndAllMutableStatesForInitialization(m).State.Mass);
                        tanks.Add(new JsonObject { ["part"] = $"{t.FullPart.Id}#{t.FullPart.InstanceId}", ["kg"] = Math.Round(kg, 1) });
                    }
                engines.Add(new JsonObject { ["engine"] = $"{part.Id}#{part.InstanceId}", ["tanks"] = tanks });
            }
        return new JsonObject { ["craft"] = v.Id.ToString(), ["propellant_kg"] = Math.Round(v.PropellantMass, 1), ["engines"] = engines, ["feeds"] = JetParts.Feeds(v) };
    }

    /// <summary>
    /// The controlled craft's wings slice by slice (WingFlight.Slices, root to tip): angle of attack, the angle that slice
    /// stalls at, and its lift coefficient. Read while a craft rolls off at the stall, it shows which wing and which part of
    /// its span went first (Rhen's SimplePassenger_006, 2026-12-01: "i was still struggling with the rolling").
    /// </summary>
    private static JsonObject Wings(JsonObject a)
    {
        Vehicle v = Controlled();
        var list = new JsonArray();
        foreach (var (ord, part, w) in WingFlight.ControlledWings)
        {
            if (w.Slices is not { } slices) continue;
            var alpha = new JsonArray(); var stall = new JsonArray(); var lift = new JsonArray(); var load = new JsonArray();
            foreach (var sl in slices)
            {
                double at = (ProcAeroParts.Physics.WingLift.StallAngle(sl.Section, ProcAeroParts.Physics.WingLift.Slope(sl.Section, 0f), 0f) + sl.Section.ZeroLiftRad) * 180.0 / Math.PI;
                alpha.Add(Math.Round(sl.AlphaDeg, 1)); stall.Add(Math.Round(at, 1)); lift.Add(Math.Round(sl.Lift, 2)); load.Add(Math.Round(sl.Section.Load, 2));
            }
            double3 side = w.Point;
            list.Add(new JsonObject { ["wing"] = ord, ["id"] = part.Id.ToString(), ["at"] = $"{side.X:F1} {side.Y:F1} {side.Z:F1}", ["span_m"] = Math.Round(slices.Length > 1 ? (slices[^1].Point - slices[0].Point).Length() * slices.Length / (slices.Length - 1) : 0, 1), ["alpha_deg"] = alpha, ["stall_deg"] = stall, ["lift"] = lift, ["load"] = load, ["aspect_ratio"] = Math.Round(slices[0].Section.AspectRatio, 1) });
        }
        return new JsonObject { ["craft"] = v.Id.ToString(), ["wings"] = list };
    }

    /// <summary>The nearest strip at least 2 km long (the list comes nearest first), else the longest.</summary>
    private static AutoLand.Strip Runway(List<AutoLand.Strip> strips) =>
        strips.FirstOrDefault(x => (x.B - x.A).Length() >= 2000.0) ?? strips.OrderByDescending(x => (x.B - x.A).Length()).First();

    /// <summary>The autolander, engaged on the nearest runway at least 2 km long (Runway), or only read.</summary>
    private static JsonObject Land(JsonObject a)
    {
        Vehicle v = Controlled();
        if (a["trace"]?.GetValue<string>() is { Length: > 0 } trace) AutoLand.TraceTo = trace;   // a CSV of every step it flies
        if (a["go"]?.GetValue<bool>() == true)
        {
            var strips = AutoLand.Strips(v);
            if (strips.Count == 0) throw new InvalidOperationException("no landing strip known on this body");
            AutoLand.Engage(v, Runway(strips));
        }
        return new JsonObject { ["stage"] = AutoLand.Now.ToString(), ["strip"] = AutoLand.Target?.Name, ["status"] = AutoLand.Status, ["why"] = AutoLand.Why };
    }

    private static MethodInfo Method(Type t, string name, params Type[] args) =>
        t.GetMethod(name, BindingFlags.Public | BindingFlags.Static, args) ?? throw new MissingMethodException(t.FullName, name);

    private static Vehicle Controlled() => Program.ControlledVehicle ?? throw new InvalidOperationException("no craft is under control");

    private static double? Num(JsonObject a, string k) => a[k] is JsonValue v && v.TryGetValue(out double d) ? d : null;

    private static bool? Flag(JsonObject a, string k) => a[k] is not JsonValue v ? null
        : v.TryGetValue(out bool b) ? b
        : v.TryGetValue(out string? s) ? s is "true" or "on" or "up" or "heading" or "1"
        : v.TryGetValue(out double d) ? d != 0.0 : null;

    // ---- gear ----------------------------------------------------------------------------------------------------------

    private static JsonObject GearState(Vehicle v)
    {
        var all = GearParts.Gear(v).ToList();
        return new JsonObject
        {
            ["units"] = all.Count,
            ["wanted_up"] = all.Count(g => g.Unit.WantUp),
            ["all_stowed"] = GearParts.AllStowed(v),
            ["touching"] = all.Count(g => g.Unit.Touching),
        };
    }

    private static JsonObject Gear(JsonObject a)
    {
        Vehicle v = Controlled();
        if (Flag(a, "up") is { } up)
        {
            if (!GearParts.Gear(v).Any()) throw new InvalidOperationException($"{v.Id} has no landing gear of this mod");
            GearParts.Set(v, up);
            if (Flag(a, "snap") == true) foreach (var (_, _, unit) in GearParts.Gear(v)) unit.Runtime.Sequencer.Snap(up);
        }
        JsonObject o = GearState(v);
        o["craft"] = v.Id;
        return o;
    }

    /// <summary>The taxi motors (GearKeys.Taxi), with a command held in place of the pitch keys for a test.</summary>
    private static JsonObject Taxi(JsonObject a)
    {
        Vehicle v = Controlled();
        if (Flag(a, "on") is { } on) GearKeys.Taxi = on;
        if (Num(a, "drive") is { } d) GearKeys.DriveOverride = (float)Math.Clamp(d, -1.0, 1.0);
        if (Flag(a, "release") == true) GearKeys.DriveOverride = null;
        if (Flag(a, "brake") is { } b) GearPanel.BrakesOn = b;
        return new JsonObject
        {
            ["craft"] = v.Id,
            ["taxi"] = GearKeys.Taxi,
            ["drive"] = Math.Round(GearKeys.Drive, 2),
            ["held"] = GearKeys.DriveOverride is { } h ? JsonValue.Create(Math.Round(h, 2)) : null,
            ["parking_brake"] = GearPanel.BrakesOn,
            ["ground_speed_ms"] = Math.Round(v.GetSurfaceSpeed(), 2),
            ["wheels_touching"] = GearParts.Gear(v).Count(g => g.Unit.Touching),
        };
    }

    /// <summary>
    /// The flight panel's test switches (FlightHud.TestTab, TestAllOut, ForceOpen, Checking) and the faults its own check
    /// has noted: words drawn over one another or past a panel's edge (Rhen, 2026-12-04: "there's overlapping text").
    /// </summary>
    private static JsonObject PanelCheck(JsonObject a)
    {
        if (a["tab"] is JsonValue tv && tv.TryGetValue(out string? tab))
            FlightHud.TestTab = Array.IndexOf(new[] { "fly", "auto", "surfaces", "wheels", "jets" }, tab ?? "");
        if (Flag(a, "out") is { } o) FlightHud.TestAllOut = o;
        if (Flag(a, "hover") is { } h) FlightHud.ForceOpen = h;
        if (Flag(a, "hints") is { } hi) FlightHud.ForceHints = hi;
        if (Flag(a, "check") is { } c) FlightHud.Checking = c;
        var faults = new JsonArray();
        foreach (string f in FlightHud.Faults) faults.Add(f);
        if (Flag(a, "clear") == true) FlightHud.Faults.Clear();
        return new JsonObject { ["tab"] = FlightHud.TestTab, ["out"] = FlightHud.TestAllOut, ["hover"] = FlightHud.ForceOpen, ["hints"] = FlightHud.ForceHints, ["checking"] = FlightHud.Checking, ["faults"] = faults };
    }

    // ---- hold ----------------------------------------------------------------------------------------------------------

    private static JsonObject HoldState() => new()
    {
        ["mode"] = HeadingHold.Heading ? "heading" : "rate",
        ["flying"] = HeadingHold.Flying,
        ["takeoff"] = HeadingHold.Takeoff,
        ["alpha_deg"] = Program.ControlledVehicle is { } cv ? Math.Round(WingFlight.Incidence(cv).Alpha * 180.0 / Math.PI, 1) : 0.0,
        ["stall_alpha_deg"] = Program.ControlledVehicle is { } cv2 && WingFlight.FlightOf(cv2) is { } f2 ? Math.Round(f2.StallAlphaDeg, 1) : 0.0,
        ["why"] = HeadingHold.Why,
        ["heading_deg"] = Math.Round(HeadingHold.HeadingDeg, 1),
        ["climb_deg"] = Math.Round(HeadingHold.ClimbDeg, 1),
        ["now_heading_deg"] = Math.Round(HeadingHold.NowHeadingDeg, 1),
        ["now_climb_deg"] = Math.Round(HeadingHold.NowClimbDeg, 2),
        ["now_bank_deg"] = Math.Round(HeadingHold.NowBankDeg, 2),
        ["climb_flown_deg"] = Math.Round(HeadingHold.ClimbFlownDeg, 2),
        ["easing"] = HeadingHold.Easing,
        ["agl_m"] = Math.Round(HeadingHold.AglM, 1),
    };

    /// <summary>
    /// HEADING on (or off), then the heading and climb wanted. The hold takes the heading and climb the craft has at
    /// the moment it takes the craft (HeadingHold.Tick), so the values asked for are put in once it flies, waiting up
    /// to "wait" seconds (5) for that; if it has not taken the craft by then the answer says why not.
    /// </summary>
    private static Func<JsonObject?> Hold(JsonObject a)
    {
        if (GearScenario.Running) throw new InvalidOperationException("a ProcAeroParts scenario is flying the craft");
        Vehicle v = Controlled();
        double? hdg = Num(a, "heading"), climb = Num(a, "climb");
        bool on = Flag(a, "on") ?? (hdg is not null || climb is not null || HeadingHold.Heading);
        double wait = Math.Clamp(Num(a, "wait") ?? 5.0, 0.0, 25.0);
        // a test left the hold forced to RATE (GearScenario sets TestOff for its flights and never clears it)
        HeadingHold.TestOff = false;
        HeadingHold.Heading = on;
        if (on) HeadingHold.Arm(v);   // asked for over the bridge: armed for the craft flown now
        if (on && v.FlightComputer.AttitudeMode == FlightComputerAttitudeMode.Manual)
            InputEvents.VehicleInputBuffer.Add(new InputEvents.VehicleInputData { Vehicle = v, Action = InputAction.ToggleStabilization, KeyAction = Brutal.GlfwApi.GlfwKeyAction.Press });
        if (!on || (hdg is null && climb is null)) return () => HoldState();
        DateTime until = DateTime.UtcNow.AddSeconds(wait);
        return () =>
        {
            if (HeadingHold.Flying)
            {
                if (hdg is { } h) HeadingHold.HeadingDeg = (h % 360.0 + 360.0) % 360.0;
                if (climb is { } c) HeadingHold.ClimbDeg = Math.Clamp(c, -90.0, 90.0);
                JsonObject s = HoldState();
                s["applied"] = true;
                return s;
            }
            if (DateTime.UtcNow < until) return null;
            JsonObject n = HoldState();
            n["applied"] = false;
            n["note"] = $"HEADING is set but the hold has not taken the craft ({HeadingHold.Why}); heading and climb not set";
            return n;
        };
    }

    private static JsonObject RateLawCommand(JsonObject a)
    {
        if (a["on"] is JsonValue on && on.TryGetValue(out bool b)) RateLaw.On = b;
        // rate_deg: the PITCH row; stall (or the old name, assist): the STALL row, 0 to 1
        if (Num(a, "rate_deg") is { } deg) ProcAeroParts.Physics.AssistLevel.RateDeg = Math.Clamp(deg, ProcAeroParts.Physics.AssistLevel.RateMinDeg, ProcAeroParts.Physics.AssistLevel.RateMaxDeg);
        if ((Num(a, "stall") ?? Num(a, "assist")) is { } level) ProcAeroParts.Physics.AssistLevel.Protection = Math.Clamp(level, 0.0, 1.0);
        return new JsonObject
        {
            ["on"] = RateLaw.On, ["rate_deg"] = ProcAeroParts.Physics.AssistLevel.RateDeg, ["stall"] = ProcAeroParts.Physics.AssistLevel.Protection,
            ["flying"] = RateLaw.Flying, ["trim"] = Math.Round(RateLaw.TrimNow, 3),
            ["held_nose_deg"] = double.IsNaN(RateLaw.HeldNoseDeg) ? null : Math.Round(RateLaw.HeldNoseDeg, 2),
            ["held_bank_deg"] = double.IsNaN(RateLaw.HeldBankDeg) ? null : Math.Round(RateLaw.HeldBankDeg, 2),
        };
    }

    private static JsonObject AlphaLimit(JsonObject a)
    {
        if (a["on"] is JsonValue on) WingFlight.TestAlphaLimit = on.TryGetValue(out bool b) ? b : null;
        if (Num(a, "most") is { } most) ProcAeroParts.Physics.AlphaGuard.Most = Math.Clamp(most, 0.3, 1.0);
        if (Num(a, "lead") is { } lead) ProcAeroParts.Physics.AlphaGuard.Lead = Math.Clamp(lead, 0.0, 2.0);
        if (Num(a, "push") is { } push) ProcAeroParts.Physics.AlphaGuard.Push = Math.Clamp(push, 0.0, 1.0);
        if (a["slip"] is JsonValue slipOn) WingFlight.TestSlipLimit = slipOn.TryGetValue(out bool sb) ? sb : null;
        if (Num(a, "slip_deg") is { } slipDeg) WingFlight.SlipLimitDeg = Math.Clamp(slipDeg, 2.0, 45.0);
        if (Num(a, "slip_hold") is { } slipHold) WingFlight.SlipHold = Math.Clamp(slipHold, 0.3, 1.0);
        var o = new JsonObject
        {
            ["forced"] = WingFlight.TestAlphaLimit is { } f ? f : null, ["most"] = ProcAeroParts.Physics.AlphaGuard.Most,
            ["lead_s"] = ProcAeroParts.Physics.AlphaGuard.Lead, ["push"] = ProcAeroParts.Physics.AlphaGuard.Push,
        };
        if (Program.ControlledVehicle is { } v && WingFlight.FlightOf(v) is { } fl)
        {
            o["craft_setting"] = FlightStore.For(fl.StoreKey).LimitAlpha;
            o["share_up"] = Math.Round(fl.Alpha.Up, 3); o["share_down"] = Math.Round(fl.Alpha.Down, 3); o["per_stick"] = Math.Round(fl.Alpha.PerStick, 2);
            o["swing_rad_s"] = Math.Round(fl.Alpha.Swing, 2); o["trim"] = Math.Round(fl.Alpha.Trim, 2); o["ceiling"] = Math.Round(fl.Alpha.Ceiling, 3); o["floor"] = Math.Round(fl.Alpha.Floor, 3); o["limiting"] = fl.Alpha.Limiting;
            o["slip"] = new JsonObject { ["forced"] = WingFlight.TestSlipLimit is { } sf ? sf : null, ["craft_setting"] = FlightStore.For(fl.StoreKey).LimitSlip,
                ["limit_deg"] = WingFlight.SlipLimitDeg, ["hold"] = WingFlight.SlipHold, ["share"] = Math.Round(fl.Slip.Up, 3), ["per_stick"] = Math.Round(fl.Slip.PerStick, 2), ["swing_rad_s"] = Math.Round(fl.Slip.Swing, 2),
                ["trim"] = Math.Round(fl.Slip.Trim, 2), ["ceiling"] = Math.Round(fl.Slip.Ceiling, 3), ["floor"] = Math.Round(fl.Slip.Floor, 3), ["limiting"] = fl.Slip.Limiting };
        }
        return o;
    }

    private static JsonObject JetAir(JsonObject a)
    {
        if (Num(a, "supply") is { } s) JetParts.TestSupply = s < 0.0 ? null : (float)Math.Clamp(s, 0.0, 1.0);
        Vehicle v = Controlled();
        return new JsonObject { ["supply_forced"] = JetParts.TestSupply is { } f ? f : null, ["jets"] = JetParts.Describe(v) };
    }

    private static JsonObject Record(JsonObject a)
    {
        string name = a["name"]?.GetValue<string>() ?? "";
        var o = new JsonObject { ["roll_events"] = FlightRecorder.Events, ["last_file"] = FlightRecorder.LastFile };
        if (name.Length == 0) return o;
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        string path = Path.Combine(Path.GetDirectoryName(Log.FilePath) ?? ".", $"procaeroparts_flight_{name}.csv");
        o["rows"] = FlightRecorder.Write(path);
        o["file"] = path;
        return o;
    }

    // ---- stick ---------------------------------------------------------------------------------------------------------

    private static Vehicle? _stickCraft;

    private static Func<JsonObject?> Stick(JsonObject a)
    {
        Vehicle v = Controlled();
        double p = Math.Clamp(Num(a, "pitch") ?? 0, -1, 1), r = Math.Clamp(Num(a, "roll") ?? 0, -1, 1), y = Math.Clamp(Num(a, "yaw") ?? 0, -1, 1);
        double secs = Math.Clamp(Num(a, "seconds") ?? 1.0, 0.0, 100.0);
        ThrusterMapFlags f = ThrusterMapFlags.None;
        if (p > 0.3) f |= ThrusterMapFlags.PitchUp; else if (p < -0.3) f |= ThrusterMapFlags.PitchDown;
        if (r > 0.3) f |= ThrusterMapFlags.RollRight; else if (r < -0.3) f |= ThrusterMapFlags.RollLeft;
        if (y > 0.3) f |= ThrusterMapFlags.YawRight; else if (y < -0.3) f |= ThrusterMapFlags.YawLeft;
        _stickCraft = v;
        bool wings = WingFlight.FlightOf(v) is not null;
        // game seconds, not real ones: in a 10x warp half a real second was five of roll (2026-12-01, bank past 100 degrees)
        double until = Universe.GetElapsedSeconds() + secs;
        return () =>
        {
            if (Universe.GetElapsedSeconds() < until)
            {
                WingFlight.TestCommand = new double3(p, r, y);
                WingFlight.Attitude(v, f);
                return null;
            }
            StickOff();
            return new JsonObject { ["craft"] = v.Id, ["pitch"] = p, ["roll"] = r, ["yaw"] = y, ["seconds"] = secs, ["wings"] = wings, ["keys"] = f.ToString(), ["hold_flying"] = HeadingHold.Flying };
        };
    }

    private static void StickOff()
    {
        WingFlight.TestCommand = null;
        if (_stickCraft is { } v) WingFlight.Attitude(v, ThrusterMapFlags.None);
        _stickCraft = null;
    }

    // ---- scenario ------------------------------------------------------------------------------------------------------

    private static string RequestPath => Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "procaeroparts_scenario.txt");

    /// <summary>
    /// Writes GearScenario's request file (one "craft location mode" a line, as scenario_ksa.sh writes it) and has it
    /// read now, in this game, instead of at the next launch (GearScenario.Load is what reads it at launch). Then reads
    /// the mod's log from where it stood for the SCENARIO lines, and answers at SCENARIO END with the verdict the
    /// script gives: PASS when a "SCENARIO PASS" line is followed by a lower-case letter and no line says FAIL.
    /// </summary>
    private static Func<JsonObject?> Scenario(JsonObject a)
    {
        if (GearScenario.Running) throw new InvalidOperationException("a scenario is already running");
        string at = (a["at"] as JsonValue)?.ToString() ?? "28.6150,-80.6945";
        var lines = new List<string>();
        if (a["tests"] is JsonArray tests)
        {
            foreach (JsonNode? t in tests)
            {
                string s = t?.ToString() ?? "";
                int c = s.IndexOf(':');
                if (c <= 0) throw new ArgumentException($"a test is 'Craft:mode', not '{s}'");
                lines.Add($"{s[..c]} {at} {s[(c + 1)..]}");
            }
        }
        else
        {
            string craft = (a["craft"] as JsonValue)?.ToString() ?? throw new ArgumentException("scenario needs craft and mode, or tests");
            lines.Add($"{craft} {at} {(a["mode"] as JsonValue)?.ToString() ?? "full"}");
        }
        if (lines.Count == 0) throw new ArgumentException("no tests given");
        foreach (string l in lines)
            if (l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length != 3) throw new ArgumentException($"no spaces inside a craft, a place or a mode: '{l}'");

        long offset = File.Exists(Log.FilePath) ? new FileInfo(Log.FilePath).Length : 0;
        File.WriteAllLines(RequestPath, lines);
        GearScenario.Load();
        if (!GearScenario.Running) throw new InvalidOperationException("the scenario did not start; see log_tail mod=ProcAeroParts pattern=SCENARIO");

        var seen = new List<string>();
        var partial = new StringBuilder();
        return () =>
        {
            if (File.Exists(Log.FilePath))
            {
                using var fs = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length < offset) offset = 0;
                fs.Seek(offset, SeekOrigin.Begin);
                using var sr = new StreamReader(fs);
                partial.Append(sr.ReadToEnd());
                offset = fs.Length;
            }
            string text = partial.ToString();
            int last = text.LastIndexOf('\n');
            if (last < 0) return null;
            partial.Clear().Append(text[(last + 1)..]);
            bool end = false;
            foreach (string line in text[..last].Split('\n'))
            {
                if (!line.Contains("SCENARIO ")) continue;
                seen.Add(line.TrimEnd('\r'));
                if (line.Contains("SCENARIO END")) end = true;
            }
            if (!end) return null;
            // the flight tests leave the hold forced to RATE; a session driven from outside goes on after the test
            HeadingHold.TestOff = false;
            bool pass = seen.Any(l => Regex.IsMatch(l, "SCENARIO PASS [a-z]")) && !seen.Any(l => l.Contains("SCENARIO FAIL"));
            var arr = new JsonArray();
            foreach (string l in seen) arr.Add(l);
            return new JsonObject { ["verdict"] = pass ? "PASS" : "FAIL", ["tests"] = lines.Count, ["lines"] = arr };
        };
    }
}
