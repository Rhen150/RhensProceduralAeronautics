using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The editor's section (in the mod's one window, Panel) for the procedural air intake and duct (plan step 13: "a panel for length,
/// offset, roll and the twin option, like the wing panel"). The shape is written into the part's
/// Scale, which KSA saves with the craft; every value shown is on the step the craft file keeps
/// (DuctCodec.Snap), so what the player sees is what is saved.
///
/// The window follows the last duct picked up or clicked, as the wing's does (WingPanelUi.Current has
/// the reason: the editor only has a "selected" part while one of its tools is on).
/// </summary>
internal static class DuctPanelUi
{
    private static WeakReference<Part>? _current;
    /// <summary>The pointer is over the mod's window (Panel): read only, the panels no longer keep it themselves.</summary>
    private static bool _hovered { get => Panel.Over; set { } }

    /// <summary>The duct the section is for, for the parts outline (WingPanelUi.Outline).</summary>
    public static Part? CurrentPart => _current is not null && _current.TryGetTarget(out Part? duct) && duct.Tree is not null ? duct : null;

    /// <summary>A duct in a few words, for its row in the parts outline.</summary>
    public static string Describe(Part duct)
    {
        DuctShape s = DuctParts.Read(duct).Item1;
        return $"{IntakeNames[Math.Clamp(s.Intake, 0, IntakeNames.Length - 1)]}, {SizeNames[Math.Clamp(s.Size, 0, SizeNames.Length - 1)]}{(s.Count > 1 ? $", {s.Count} of them" : "")}";
    }

    /// <summary>The ways of having more than one intake, as the window offers them: (label, Twin, DuctShape.Symmetry).</summary>
    private static readonly (string Name, bool Twin, int Symmetry)[] Arrangements =
    {
        ("One intake", false, 0), ("Pair, left and right", true, 0), ("Pair, top and bottom", false, DuctShape.MirrorTopBottom),
        ("2 round the engine", false, 2), ("3 round the engine", false, 3), ("4 round the engine", false, 4),
    };

    /// <summary>For the in-game test: how many frames the window's contents have been drawn, and the last error drawing them.</summary>
    public static int Drawn;
    public static string? LastError;

    /// <summary>For the in-game test: makes a duct the one the window is for, as picking it up in the editor does.</summary>
    public static void Select(Part duct) { _current = new WeakReference<Part>(duct); WingPanelUi.Focus = duct; }
    private static readonly string[] SizeNames = { "0.5 m engine", "1 m engine", "2 m engine", "3 m engine" };
    private static readonly string[] IntakeSizeNames = { "Matched", "0.5 m", "1 m", "2 m", "3 m" };
    private static readonly string[] IntakeNames = { "Pitot (subsonic)", "Shock cone (supersonic)", "Ramp (supersonic)", "Chin (bean mouth)" };

    private static Part? Current(VehicleEditor editor)
    {
        Part? picked = DuctParts.Find(editor.Selected);
        if (picked is null && !_hovered && DuctParts.Find(editor.Highlighted) is { } under
            && (editor.Highlighted!.Grabbed || ImGui.IsMouseClicked(ImGuiMouseButton.Left)))
            picked = under;
        if (picked is not null) _current = new WeakReference<Part>(picked);
        return _current is not null && _current.TryGetTarget(out Part? duct) && duct.Tree is not null ? duct : null;
    }

    public static void Draw()
    {
        if (Program.Editor is not { } editor) { _current = null; _hovered = false; return; }
        if (Current(editor) is not { } duct) { _hovered = false; return; }
        // its settings show under the outliner while its row is the one picked (WingPanelUi.Outline)
        if (!WingPanelUi.ShowsParts || !WingPanelUi.IsFocus(duct)) return;
        if (Panel.Begin() && Panel.Section("Air intake and duct"))
        {
            ImGui.PushID(1002);
            Body(duct);
            Drawn++;
            if (ImGui.Button("Close")) { _current = null; WingPanelUi.Focus = null; }
            ImGui.PopID();
        }
        Panel.End();
    }

    private static void Body(Part duct)
    {
        var (shape, shaped) = DuctParts.Read(duct);
        DuctShape s = shape;
        bool changed = !shaped;      // a duct fresh from the parts list takes the default shape at once

        ImGui.Text("Feeds");
        int size = s.Size;
        for (int i = 0; i < SizeNames.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            if (ImGui.RadioButton(SizeNames[i], size == i)) { size = i; changed = true; }
        }
        ImGui.Text("Intake");
        int intake = s.Intake;
        for (int i = 0; i < IntakeNames.Length; i++)
        {
            if (i % 2 == 1) ImGui.SameLine();
            if (ImGui.RadioButton(IntakeNames[i], intake == i)) { intake = i; changed = true; }
        }
        // Each intake's size (Rhen, 2026-12-04): matched to the engine, or a size of its own, the duct widening or narrowing to it.
        ImGui.Text("Intake size, each");
        int intakeSize = s.IntakeSize;
        for (int i = 0; i < IntakeSizeNames.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            if (ImGui.RadioButton(IntakeSizeNames[i] + "##isz", intakeSize == i)) { intakeSize = i; changed = true; }
        }
        ImGui.Separator();
        float length = (float)s.Length, side = (float)s.Side, up = (float)s.Up, roll = (float)s.RollDeg, joined = (float)(s.Joined * 100.0);
        changed |= ImGui.SliderFloat("Length m", ref length, (float)DuctShape.MinLength, 12f, "%.2f");
        changed |= ImGui.SliderFloat("To the side m", ref side, -4f, 4f, "%.2f");
        changed |= ImGui.SliderFloat("Up m (down if negative)", ref up, -4f, 4f, "%.2f");
        changed |= ImGui.SliderFloat("Intake roll deg", ref roll, -180f, 180f, "%.0f");
        // One intake, a mirrored pair either way, or a ring of them (Rhen, 2026-11-25: "it should also allow for
        // mirror on the XY plane or radial symetry optionally"). Side and Up above place the first one.
        bool twin = s.Twin;
        int symmetry = s.Symmetry;
        ImGui.Text("How many");
        for (int i = 0; i < Arrangements.Length; i++)
        {
            if (i % 3 != 0) ImGui.SameLine();
            if (ImGui.RadioButton(Arrangements[i].Name, twin == Arrangements[i].Twin && symmetry == Arrangements[i].Symmetry))
            {
                (twin, symmetry) = (Arrangements[i].Twin, Arrangements[i].Symmetry);
                changed = true;
            }
        }
        if (twin || symmetry != 0) changed |= ImGui.SliderFloat("Run as one pipe for % of the length", ref joined, 0f, 60f, "%.0f");

        if (changed)
        {
            DuctShape next = DuctCodec.Snap(new DuctShape(length, side, up, roll, size, intake, twin, joined / 100.0, symmetry, intakeSize));
            if (next != shape || !shaped)
            {
                DuctParts.SetShape(duct, next);
                // Onto its symmetry copies, the way KSA's own scale tool reaches them: the same shape, or its mirror
                // image for a twin that stands as a mirror pair (DuctParts.TwinShape).
                if (duct.SymmetryLink is { } link)
                    foreach (Part.SymmetryData sym in link.Symmetries)
                        foreach (Part other in sym.Parts)
                            if (!ReferenceEquals(other, duct) && DuctParts.Is(other))
                                DuctParts.SetShape(other, sym.Order == 2 ? DuctParts.TwinShape(duct, other, next) : next);
                duct.Tree?.RefreshStaticMass();
            }
        }
        ImGui.Separator();
        if (DuctParts.MeshOf(duct) is { } mesh)
        {
            ImGui.Text($"Duct section: {100 * mesh.AreaMin:F0} to {100 * mesh.AreaMax:F0} % of the engine's face");
            ImGui.Text($"Intake: {s.IntakeDiameter:0.##} m across{(s.Count > 1 ? " each" : "")}, {s.IntakeArea:F2} m2 for the engine's {Math.PI * s.EngineRadius * s.EngineRadius:F2} m2");
            if (mesh.AreaMin < 0.6) ImGui.Text("It necks in: a real engine would be starved of air here.");
            ImGui.Text($"{mesh.Indices.Count / 3} triangles");
        }
        if (s.Count > 1 && s.Spread < 0.3 * s.EngineRadius)
            ImGui.Text(s.Symmetry == DuctShape.MirrorTopBottom ? "A top and bottom pair need room between them: move them up or down."
                : s.Symmetry >= 2 ? "A ring of intakes need room between them: move the first off the engine's axis."
                : "A pair need room between them: move them to the side.");
    }
}
