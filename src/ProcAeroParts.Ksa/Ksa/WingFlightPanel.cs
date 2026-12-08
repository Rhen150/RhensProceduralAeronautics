using Brutal.ImGuiApi;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The wings' section of the mod's window in flight (Rhen, 2026-11-25: "can you add a flight menu for
/// proc aero? it should allow me to adjust things like max pitch/roll/yaw angles on specific wings ...
/// lastly for the flight procaero menu an option that allows me to adjust max G load for wings").
///
/// Three things, top to bottom:
///
///   - the air: speed, Mach number and the air's pressure on the craft, with the game's own breaking
///     points beside them (200 kPa of pressure for any craft; a load in g that goes by the craft's size);
///   - the G limiter: on or off and its limit, and what it is doing now (WingFlight.Limit);
///   - every control surface, a mirrored pair as one: the most it turns for pitch, for roll and for yaw,
///     in degrees, up to the travel the wing was built with. Only the axes a surface can turn the craft
///     about are offered (WingFlight.Prepare works that out from where the surface sits).
///
/// What is set is kept by the craft's design (FlightStore, keyed by its wings: Flight.StoreKey) and is there the
/// next time a craft of that design flies.
/// </summary>
internal static class WingFlightPanel
{
    public static void Draw()
    {
        if (Program.Editor is not null || Program.EditorFlag) return;
        if (FlightHud.InUse) return;          // the flight panel in SpatialHud's look draws all of this now
        Vehicle? v = Program.ControlledVehicle;
        if (v is null || WingFlight.FlightOf(v) is not { } fl || fl.WingCount == 0) return;
        if (Panel.Begin() && Panel.Section("Wings and controls"))
        {
            FlightStore.Craft set = FlightStore.For(fl.StoreKey);
            StructuralLoad load = v.StructuralLoad;
            ImGui.Text($"Speed {fl.Speed:F0} m/s, Mach {fl.Mach:F2}");
            ImGui.Text($"Air pressure on the craft {fl.Q / 1000.0:F1} kPa (the game breaks any craft at {load.MaxDynamicPressure / 1000.0:F0})");
            ImGui.Text($"Load now {fl.GNow:F1} g on the wings, {load.PeakGLoad:F1} g in all (the game breaks this craft at {load.MaxGLoad:F0})");
            ImGui.Text($"At this speed the wings could pull {fl.GAvailable:F1} g");
            ImGui.Separator();
            bool on = set.LimitG, onYaw = set.LimitYaw;
            if (ImGui.Checkbox("Limit pitch", ref on)) { set.LimitG = on; FlightStore.Touch(); }
            ImGui.SameLine();
            if (ImGui.Checkbox("Limit yaw", ref onYaw)) { set.LimitYaw = onYaw; FlightStore.Touch(); }
            float max = set.MaxG;
            if (ImGui.SliderFloat("Most load, g (both)", ref max, FlightStore.Craft.MinG, FlightStore.Craft.TopG, "%.1f")) { set.MaxG = Math.Clamp(max, FlightStore.Craft.MinG, FlightStore.Craft.TopG); FlightStore.Touch(); }
            ImGui.Text($"A full stick here would pull about {fl.GFull:F1} g");
            ImGui.Text($"Side load now {fl.Yaw.Now:F1} g; a full rudder here would pull about {fl.Yaw.Full:F1} g");
            ImGui.Text($"Pitch: {(on ? $"held to {100.0 * fl.Authority:F0} % of the surfaces' travel now" : "not limited")}");
            ImGui.Text($"Yaw: {(onYaw ? $"held to {100.0 * fl.Yaw.Authority:F0} % of the surfaces' travel now" : "not limited")}");
            bool alpha = set.LimitAlpha;
            if (ImGui.Checkbox("Limit angle of attack", ref alpha)) { set.LimitAlpha = alpha; FlightStore.Touch(); }
            double worst = Math.Max(fl.Alpha.Up, -fl.Alpha.Down);
            ImGui.Text($"Angle of attack: {100.0 * worst:F0} % of the stall angle{(alpha ? $", held to {100.0 * ProcAeroParts.Physics.AlphaGuard.Most:F0} %{(fl.Alpha.Limiting != 0 ? " (limiting now)" : "")}" : ", not limited")}");
            bool slip = set.LimitSlip;
            if (ImGui.Checkbox("Limit sideslip", ref slip)) { set.LimitSlip = slip; FlightStore.Touch(); }
            ImGui.Text($"Sideslip: {Math.Abs(fl.Slip.Up) * WingFlight.SlipLimitDeg:F1} deg{(slip ? $", held to {WingFlight.SlipHold * WingFlight.SlipLimitDeg:F0} deg{(fl.Slip.Limiting != 0 ? " (limiting now)" : "")}{(fl.RollForSlip < 0.99 ? $", roll cut to {100.0 * fl.RollForSlip:F0} %" : "")}" : ", not limited")}");
            ImGui.Separator();
            bool roll = set.LimitRoll;
            if (ImGui.Checkbox("Limit roll", ref roll)) { set.LimitRoll = roll; FlightStore.Touch(); }
            float most = set.MaxRoll;
            if (ImGui.SliderFloat("Most roll, deg/s", ref most, 30f, 720f, "%.0f")) { set.MaxRoll = Math.Clamp(most, 30f, 720f); FlightStore.Touch(); }
            ImGui.Text($"A full stick here would roll about {fl.RollFull * 180.0 / Math.PI:F0} deg/s{(roll ? $": roll has {100.0 * fl.RollAuthority:F0} % of the surfaces' travel now" : "")}");
            ImGui.Separator();
            bool smooth = set.Smooth;
            if (ImGui.Checkbox("Smooth stability assist", ref smooth)) { set.Smooth = smooth; FlightStore.Touch(); }
            if (smooth)
            {
                ImGui.Text($"Assist strength: pitch {100.0 * fl.AssistGain.X:F0} %, roll {100.0 * fl.AssistGain.Y:F0} %, yaw {100.0 * fl.AssistGain.Z:F0} %, gimbals {100.0 * fl.GimbalGain:F0} %");
                ImGui.Text("(it turns an axis down by itself where it finds a wobble)");
            }
            else ImGui.Text("Off: the first assist, which springs back to where the stick was let go");
            ImGui.Separator();
            // Flaps and airbrake: the surfaces told to be one in the editor's wing window.
            float flap = (float)(fl.Flap * 3.0);
            if (ImGui.SliderFloat("Flaps (0 up, 3 full)", ref flap, 0f, 3f, "%.0f")) fl.Flap = Math.Round(flap) / 3.0;
            bool airbrake = fl.Airbrake > 0.5;
            if (ImGui.Checkbox("Airbrake out (B holds it out, with the wheel brakes)", ref airbrake)) fl.Airbrake = airbrake ? 1.0 : 0.0;
            ImGui.Separator();
            // The automatic landing (AutoLand).
            ImGui.Text("Automatic landing");
            if (AutoLand.Flying)
            {
                ImGui.TextWrapped(AutoLand.Status);
                if (ImGui.Button("Stop the automatic landing")) AutoLand.Disengage("stopped by the pilot");
                ImGui.SameLine();
                ImGui.Checkbox("From the other end", ref AutoLand.Reverse);
            }
            else
            {
                if (AutoLand.Status.Length > 0 && AutoLand.Now == AutoLand.Stage.Stopped) ImGui.TextWrapped(AutoLand.Status);
                if (AutoLand.Why.Length > 0) ImGui.TextWrapped($"It stopped: {AutoLand.Why}");
                var strips = AutoLand.Strips(v);
                if (strips.Count == 0) ImGui.TextWrapped("No landing strip is known yet. A craft that stands still on its wheels has that place remembered as one.");
                for (int i = 0; i < strips.Count; i++)
                {
                    ImGui.PushID(1000 + i);
                    if (ImGui.Button("Land")) AutoLand.Engage(v, strips[i]);
                    ImGui.SameLine();
                    ImGui.Text(strips[i].Name);
                    ImGui.PopID();
                }
            }
            ImGui.SliderFloat("Glide path, deg", ref AutoLand.SlopeDeg, 2f, 12f, "%.1f");
            ImGui.Separator();
            if (fl.Rows.Count == 0) ImGui.Text("No wing aboard has a control surface.");
            else ImGui.Text("Control surfaces: the most each turns, degrees");
            // A pair is one entry: the rows of a group, in the order the wings come.
            var done = new HashSet<string>();
            for (int i = 0; i < fl.Rows.Count; i++)
            {
                WingFlight.Row row = fl.Rows[i];
                if (!done.Add(row.Group)) continue;
                var members = new List<WingFlight.Row>();
                foreach (WingFlight.Row r in fl.Rows) if (r.Group == row.Group) members.Add(r);
                string numbers = string.Join("+", members.Select(m => (m.Ordinal + 1).ToString()));
                string what = string.Join(", ", new[] { row.Pitch ? "pitch" : null, row.Roll ? "roll" : null, row.Yaw ? "yaw" : null }.Where(s => s is not null));
                string head = $"{(members.Count > 1 ? "Wings" : "Wing")} {numbers}: {row.SpanM:F1} m, {(what.Length > 0 ? what : "no leverage")}, now {string.Join(" / ", members.Select(m => $"{m.NowDeg:+0;-0;0}"))} deg";
                ImGui.PushID(row.Ordinal);
                if (ImGui.TreeNode($"{head}###surface"))
                {
                    if (what.Length == 0) ImGui.Text("It answers nothing: it sits too near the craft's middle, or was told not to.");
                    ImGui.Text("(which of pitch, roll and yaw it answers is set on the wing, in the editor)");
                    Axis("Pitch", 0, row.Pitch, row.TravelDeg, set, members);
                    Axis("Roll", 1, row.Roll, row.TravelDeg, set, members);
                    Axis("Yaw", 2, row.Yaw, row.TravelDeg, set, members);
                    if (members.Any(m => set.Wings.ContainsKey(FlightStore.Key(m.Ordinal))) && ImGui.Button("Back to full travel"))
                    {
                        foreach (WingFlight.Row m in members) set.Wings.Remove(FlightStore.Key(m.Ordinal));
                        FlightStore.Touch();
                    }
                    ImGui.TreePop();
                }
                ImGui.PopID();
            }
        }
        Panel.End();
        FlightStore.Flush();
    }

    /// <summary>One axis of one entry: a slider from nothing to the surface's travel, written to every wing of the entry.</summary>
    private static void Axis(string name, int axis, bool answers, double travelDeg, FlightStore.Craft set, List<WingFlight.Row> members)
    {
        if (!answers) return;
        float travel = (float)travelDeg;
        float now = set.Wings.TryGetValue(FlightStore.Key(members[0].Ordinal), out float[]? a) && a is not null && axis < a.Length && a[axis] >= 0f ? Math.Min(a[axis], travel) : travel;
        if (!ImGui.SliderFloat($"{name}, deg", ref now, 0f, travel, "%.1f")) return;
        foreach (WingFlight.Row m in members)
        {
            string key = FlightStore.Key(m.Ordinal);
            if (!set.Wings.TryGetValue(key, out float[]? mine) || mine is null || mine.Length < 3) set.Wings[key] = mine = new[] { -1f, -1f, -1f };
            mine[axis] = Math.Clamp(now, 0f, travel);
        }
        FlightStore.Touch();
    }
}
