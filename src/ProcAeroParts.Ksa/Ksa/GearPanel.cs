using Brutal.ImGuiApi;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// A small window for the controlled craft's gear: all gear up or down, the parking brake, and per
/// gear what a KSP gear's right-click menu offers (owner, 2026-11-22: "the same functionality as
/// landing gear in KSP", lights excepted): its own up or down, brakes on or off and their strength,
/// steering on or off, reversed and limited, and the spring, damper and friction as percentages of
/// the design values. Changes are kept across sessions (GearStore).
/// </summary>
internal static class GearPanel
{
    public static bool BrakesOn;

    /// <summary>In the editor: which of the craft's gear start retracted.</summary>
    private static bool DrawEditor()
    {
        if (Program.Editor is not { } editor) return false;
        GearParts.EditorOpened();
        var names = new List<string>();
        if (editor.EditingSpace.Parts is { } tree)
        {
            ReadOnlySpan<Part> parts = tree.Parts;
            for (int k = 0; k < parts.Length; k++)
                foreach (var (t, _) in GearParts.GearOn(parts[k])) names.Add(t.Short);
        }
        var start = GearParts.EditorStartUp;
        while (start.Count < names.Count) start.Add(false);
        if (start.Count > names.Count) start.RemoveRange(names.Count, start.Count - names.Count);
        if (names.Count == 0) return true;
        // The check boxes are in the parts outline now (WingPanelUi.Outline), one per gear row.
        return true;
    }

    public static void Draw()
    {
        if (DrawEditor()) return;
        if (FlightHud.InUse) return;          // in flight the gear is on the flight panel (FlightHud)
        Vehicle? v = Program.ControlledVehicle;
        if (v is null) return;
        var gear = GearParts.Gear(v).ToList();
        if (gear.Count == 0) return;
        if (Panel.Begin() && Panel.Section("Landing gear"))
        {
            bool down = !GearParts.AnyUp(v);
            if (ImGui.Checkbox("Gear down (G)", ref down)) GearParts.Set(v, !down);
            ImGui.Checkbox("Parking brake (B holds)", ref BrakesOn);
            int i = 0;
            foreach (var (part, type, unit) in gear)
            {
                var rt = unit.Runtime;
                var t = rt.Tuning;
                string state = rt.Broken ? "BROKEN" : rt.Sequencer.Gear >= 1f ? "up" : rt.Sequencer.Gear <= 0f ? "down" : "moving";
                // A gear that has just failed is remembered as broken.
                if (rt.Broken != unit.StoredBroken) { unit.StoredBroken = rt.Broken; GearStore.Remember(unit.StoreKey, unit); }
                ImGui.PushID(i);
                if (ImGui.TreeNode($"{i + 1} {type.Short}: {state}, {unit.ForceAsmb.Length() / 1000:F1} kN###gear"))
                {
                    ImGui.Text($"doors {rt.Sequencer.Doors * 100:F0}% open, stroke {rt.Stroke * 100:F1} cm, steer {rt.SteerAngleDeg:F0} deg");
                    ImGui.Text($"{Math.Abs(unit.Ahead):F1} m {(unit.Ahead >= 0 ? "ahead of" : "behind")} the centre of mass: steers {(unit.SteerSign > 0 ? "with the command" : unit.SteerSign < 0 ? "against it (rear gear)" : "not at all (level with it)")}");
                    ImGui.Text($"carrying {rt.CarriedMass / 1000:F1} t{(rt.AutoSpring > 1.01f ? $", spring stiffened {rt.AutoSpring:F1}x for the load" : "")}");
                    bool changed = false;
                    if (GearParts.CanBreak) ImGui.Text($"stress {rt.PeakStress * 100:F0}% of breaking (highest so far)");
                    if (GearParts.CanBreak) changed |= ImGui.Checkbox("Can break", ref t.Breakable);
                    if (GearParts.CanBreak && rt.Broken)
                    {
                        ImGui.SameLine();
                        if (ImGui.Button("Repair")) { rt.Repair(); unit.StoredBroken = false; changed = true; }
                    }
                    bool dn = !unit.WantUp;
                    if (ImGui.Checkbox("Down", ref dn)) { unit.WantUp = !dn; changed = true; }
                    if (rt.Model.Brake is not null)
                    {
                        changed |= ImGui.Checkbox("Brakes", ref t.Brakes);
                        float pct = t.BrakeGain * 100f;
                        if (ImGui.SliderFloat("Brake strength %", ref pct, 0f, 200f)) { t.BrakeGain = pct / 100f; changed = true; }
                    }
                    if (rt.Steering is not null)
                    {
                        changed |= ImGui.Checkbox("Steering", ref t.Steering);
                        ImGui.SameLine();
                        changed |= ImGui.Checkbox("Reversed", ref t.SteerInvert);
                        float lim = t.SteerLimit * 100f;
                        if (ImGui.SliderFloat("Steering travel %", ref lim, 0f, 100f)) { t.SteerLimit = lim / 100f; changed = true; }
                    }
                    float sp = t.Spring * 100f, da = t.Damper * 100f, fr = t.Friction * 100f;
                    if (ImGui.SliderFloat("Spring %", ref sp, 30f, 300f)) { t.Spring = sp / 100f; changed = true; }
                    if (ImGui.SliderFloat("Damper %", ref da, 30f, 300f)) { t.Damper = da / 100f; changed = true; }
                    if (ImGui.SliderFloat("Friction %", ref fr, 10f, 300f)) { t.Friction = fr / 100f; changed = true; }
                    if (ImGui.Button("Design values"))
                    {
                        t.Brakes = true; t.BrakeGain = 1f; t.Steering = true; t.SteerInvert = false; t.SteerLimit = 1f;
                        t.Spring = 1f; t.Damper = 1f; t.Friction = 1f; t.Breakable = GearParts.CanBreak;
                        changed = true;
                    }
                    if (changed) GearStore.Remember(unit.StoreKey, unit);
                    ImGui.TreePop();
                }
                ImGui.PopID();
                i++;
            }
        }
        ImGui.End();
        GearStore.Flush();
    }
}
