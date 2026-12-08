using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;
using ProcAeroParts.Geometry;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The editor's sliders for the selected procedural wing (SPEC 8). The shape is written into the
/// part's Scale, which KSA saves with the craft. Every value shown is on the step the craft file
/// keeps (WingCodec.Snap), so what the player sees is what is saved.
///
/// KSA's symmetry only rotates a copy about the craft's axis (docs/SPIKES.md): the copy of a wing in
/// a pair comes out upside down on the other side. The panel therefore gives the other wing of a
/// two-fold pair the same shape with its Mirrored bit flipped, which makes it the true mirror image.
/// </summary>
internal static class WingPanelUi
{
    private static readonly (string Name, string Code)[] Sections =
    {
        ("0009", "0009"), ("0012", "0012"), ("0015", "0015"), ("2412", "2412"), ("2415", "2415"),
        ("4412", "4412"), ("4415", "4415"), ("6412", "6412"),
    };

    private static WeakReference<Part>? _current;
    private static Part? _loggedOn, _loggedWing;
    private static WeakReference<Part>? _gear;
    private static WeakReference<Part>? _engine;
    /// <summary>The last jet engine or air intake picked up or clicked: it leads its mirror pair.</summary>
    private static WeakReference<Part>? _jet;
    private static string? _attachNote, _attachWhy;
    /// <summary>The pointer is over the mod's window (Panel): read only, the panels no longer keep it themselves.</summary>
    // A click on one of the wing's handles (WingHandles) is not a click on the part behind it either.
    private static bool _hovered { get => Panel.Over || WingHandles.Busy || MirrorWidget.Busy; set { } }

    /// <summary>The wing the window is open for, if any (WingHandles draws on it).</summary>
    /// Only while the wing is on the craft now in the editor: after "new craft" or loading another one the old
    /// craft's parts keep their tree, and the handles were drawn in mid-air where its wing had been (owner,
    /// 2026-12-01: "i can see the spatial UI for wing editing when there is no wing").
    internal static Part? Wing => _current is not null && _current.TryGetTarget(out Part? w) && w.Tree is { } tree
        && ReferenceEquals(tree, Program.Editor?.EditingSpace?.Parts) ? w : null;

    /// <summary>
    /// The wing the window is for. KSA's editor only has a "selected" part while one of its move, turn
    /// or scale tools is on (VehicleEditor.Selected is cleared in PLACE mode; Rhen, 2026-11-23: no
    /// window after placing a wing). So the window follows the last wing picked up or clicked, in any
    /// mode, and stays until it is closed or the wing is gone.
    /// </summary>
    private static Part? Current(VehicleEditor editor)
    {
        Part? picked = WingParts.Find(editor.Selected);
        if (picked is null && !_hovered && WingParts.Find(editor.Highlighted) is { } under
            && (editor.Highlighted!.Grabbed || ImGui.IsMouseClicked(ImGuiMouseButton.Left)))
            picked = under;
        if (picked is not null) _current = new WeakReference<Part>(picked);
        return _current is not null && _current.TryGetTarget(out Part? wing) && wing.Tree is not null ? wing : null;
    }

    public static void Draw()
    {
        if (Program.Editor is not { } editor) { _current = null; _hovered = false; return; }
        // Landing gear placed in a two-fold pair is kept a mirror pair as well (Rhen, 2026-11-23:
        // "can you make the landing gear mirrorable?"): the last gear picked up or clicked leads, its
        // twin follows. A gear pod's mesh cannot be reflected, so the twin is the same pod at the
        // mirrored place, wheels down and facing the same way (MirrorOne turns it, side axis flipped).
        try
        {
            Part? under = editor.Highlighted;
            if (under is { IsSubPart: true }) under = under.PartParent;
            if (GearParts.Is(under) && (under!.Grabbed || ImGui.IsMouseClicked(ImGuiMouseButton.Left))) _gear = new WeakReference<Part>(under);
            if (_gear is not null && _gear.TryGetTarget(out Part? gear) && gear.Tree is not null) MirrorPair(gear); else _gear = null;
        }
        catch (Exception e) { Log.Error($"gear mirror: {e.Message}"); }
        // Jet engines and air intakes the same way (Rhen, 2026-11-29: "can you add symetry mode mirrored to jet
        // engines that we have?"). KSA's copy of a two-fold pair is turned half a turn about the parent's long axis,
        // so the far engine of a pair hung upside down: a chin intake's mouth on top, an engine's accessory side
        // facing the other way. Its twin now stands at the mirrored place, turned (side axis flipped), right way up.
        try
        {
            Part? under = editor.Highlighted;
            if (under is { IsSubPart: true }) under = under.PartParent;
            if (under is not null && (JetParts.Is(under) || JetParts.IntakeArea(under) > 0.0) && (under.Grabbed || ImGui.IsMouseClicked(ImGuiMouseButton.Left)))
                _jet = new WeakReference<Part>(under);
            if (_jet is not null && _jet.TryGetTarget(out Part? jet) && jet.Tree is not null) MirrorPair(jet); else _jet = null;
        }
        catch (Exception e) { Log.Error($"jet mirror: {e.Message}"); }
        try { Outline(editor); }
        catch (Exception e) { Log.Error($"parts outline: {e.Message}"); }
        if (Current(editor) is not { } wing) { _hovered = false; return; }
        try
        {
            // Once per attachment, for the log: what the editor's symmetry made of this wing.
            Part? on = wing.Grabbed ? null : wing.TreeParent;
            if (!ReferenceEquals(on, _loggedOn) || !ReferenceEquals(wing, _loggedWing))
            {
                _loggedOn = on; _loggedWing = wing;
                if (on is not null)
                {
                    int copies = 0; string orders = "";
                    if (wing.SymmetryLink is { } l) foreach (Part.SymmetryData sd in l.Symmetries) { orders += $" order {sd.Order} with {sd.Parts.Count} parts"; copies += sd.Parts.Count; }
                    Log.Info($"wing attached to {on.Template.Id}: editor symmetry {editor.SymmetryAmount}, link {(wing.SymmetryLink is null ? "none" : "yes")}{orders}, mirrored bit {WingParts.Shape(wing).Mirrored}, {wing.Tree?.Parts.Length} parts in the craft");
                }
            }
        }
        catch (Exception e) { Log.Error($"wing attach log: {e.Message}"); }
        try { PointOutward(wing); }
        catch (Exception e) { Log.Error($"wing attach: {e.Message}"); }
        try { MirrorPair(wing); }
        catch (Exception e) { Log.Error($"wing mirror: {e.Message}"); }
        // its settings show under the outliner while its row is the one picked (WingPanelUi.Outline)
        if (_filter == Filter.Craft || !IsFocus(wing)) return;
        if (Panel.Begin() && Panel.Section("Wing"))
        {
            ImGui.PushID(1001);
            Body(wing);
            if (ImGui.Button("Close")) { _current = null; Focus = null; }
            ImGui.PopID();
        }
        Panel.End();
    }

    private enum Filter { All, Wings, Gear, Jets, Craft }
    private static Filter _filter = Filter.All;
    /// <summary>The parts the outliner has lit in the editor's view, because the pointer is on their row.</summary>
    private static readonly List<Part> Lit = new();
    /// <summary>The part whose settings show under the list: the last one picked in the list or in the editor.</summary>
    internal static Part? Focus;
    private static Part? _editorSelWas;

    /// <summary>Whether this part is the one picked, or the mirror twin of it (a pair is one row).</summary>
    internal static bool IsFocus(Part p) => Focus is { } f && f.Tree is not null && (ReferenceEquals(f, p) || ReferenceEquals(Twin(f), p));

    /// <summary>The other part of a two-fold symmetry pair, of the same kind.</summary>
    private static Part? Twin(Part p)
    {
        if (p.SymmetryLink is not { } link) return null;
        foreach (Part.SymmetryData sym in link.Symmetries)
        {
            if (sym.Order != 2) continue;
            foreach (Part other in sym.Parts)
                if (!ReferenceEquals(other, p) && !other.IsSubPart && other.Template.Id == p.Template.Id) return other;
        }
        return null;
    }

    private static bool Ours(Part p) => WingParts.Is(p) || GearParts.Is(p) || DuctParts.Is(p) || JetParts.Is(p) || JetParts.IntakeArea(p) > 0.0;

    /// <summary>
    /// The part the editor has picked: what it selects with its move and turn tools, or the part picked up or clicked in
    /// the view (KSA's own "selected" is cleared in PLACE mode, so a click counts too). It becomes the outliner's Focus.
    /// </summary>
    private static void FollowEditor(VehicleEditor editor)
    {
        Part? sel = editor.Selected;
        if (sel is { IsSubPart: true }) sel = sel.PartParent;
        if (!ReferenceEquals(sel, _editorSelWas))
        {
            _editorSelWas = sel;
            if (sel is not null && Ours(sel)) Focus = sel;
        }
        Part? under = editor.Highlighted;
        if (under is { IsSubPart: true }) under = under.PartParent;
        if (under is not null && !_hovered && Ours(under) && (under.Grabbed || ImGui.IsMouseClicked(ImGuiMouseButton.Left))) Focus = under;
    }

    /// <summary>The editor's private "a move, turn or scale tool is on": only then does it keep a selected part.</summary>
    private static readonly System.Reflection.PropertyInfo? GizmoOn = typeof(VehicleEditor).GetProperty("AnyGizmoEnabled",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);

    /// <summary>A row clicked: that part is picked, here and, while one of its tools is on, in the editor too.</summary>
    private static void Pick(VehicleEditor editor, Part p)
    {
        Focus = p;
        if (WingParts.Is(p)) _current = new WeakReference<Part>(p);
        else if (GearParts.Is(p)) _gear = new WeakReference<Part>(p);
        else if (DuctParts.Is(p)) DuctPanelUi.Select(p);
        else if (JetParts.Is(p)) _engine = new WeakReference<Part>(p);
        try { if (GizmoOn?.GetValue(editor) is true) editor.Selected = p; }
        catch (Exception e) { Log.Error($"outliner select: {e.Message}"); }
        _editorSelWas = editor.Selected;
    }

    /// <summary>The parts lit in the view are these now: the others go dark.</summary>
    private static void Light(List<Part> want)
    {
        foreach (Part p in Lit) if (p.Tree is not null && !want.Contains(p)) p.Highlighted = false;
        foreach (Part p in want) if (!p.Highlighted) p.Highlighted = true;
        Lit.Clear();
        Lit.AddRange(want);
    }

    private sealed record Row(Part Part, Filter Kind, string Name, string Detail, bool Warn);

    /// <summary>
    /// The outliner (Rhen, 2026-12-04: "have the outline display a list of all aero parts so you can click on different
    /// parts. it should also automatically select the active part in the editor as well as highlight the part when
    /// hovered over"). A row for every wing, gear leg, jet engine, intake and duct on the craft, a mirror pair as one
    /// row; tabs over it filter the list by kind, and CRAFT shows the whole craft's figures instead. The picked row has
    /// an arrow and a box of its own; the others a dot. The pointer on a row lights that part in the editor's view.
    /// Under the list, the picked part's settings.
    /// </summary>
    private static void Outline(VehicleEditor editor)
    {
        // the craft, and any loose parts set down beside it in the editor (a craft loaded while one is open lands there too)
        var trees = new List<PartTree>();
        if (editor.EditingSpace.Parts is { } main) trees.Add(main);
        foreach (PartTree loose in editor.UnattachedPartTrees) if (loose is not null) trees.Add(loose);
        if (trees.Count == 0) { Light(new List<Part>()); return; }
        PartTree tree = trees[0];
        FollowEditor(editor);
        if (Focus is { } f && (f.Tree is null || !trees.Any(tr => ReferenceEquals(tr, f.Tree)))) Focus = null;

        var rows = new List<Row>();
        int wingN = 0, gearN = 0, jetN = 0, ductN = 0, intakeN = 0;
        double intakes = 0.0, faces = 0.0;          // m2: the craft's air intakes, and what its jets want at full thrust
        var listed = new HashSet<Part>(ReferenceEqualityComparer.Instance);
        foreach (PartTree tr in trees)
        for (int i = 0; i < tr.Parts.Length; i++)
        {
            Part p = tr.Parts[i];
            if (p.IsSubPart || !Ours(p)) continue;
            intakes += JetParts.IntakeArea(p);
            if (JetParts.TypeOf(p) is { } jt) faces += jt.Face;
            if (listed.Contains(p)) continue;
            Part? twin = Twin(p);
            listed.Add(p);
            if (twin is not null) listed.Add(twin);
            string Num(ref int n) { int a = ++n; if (twin is null) return $"{a}"; int b = ++n; return $"{a}+{b}"; }
            if (WingParts.Is(p))
            {
                WingPanelShape ws = WingParts.Shape(p);
                string num = Num(ref wingN);
                rows.Add(new Row(p, Filter.Wings, twin is null ? $"Wing {num}" : $"Wings {num}",
                    WingParts.IsMoving(p) ? $"all-moving, {ws.Span:F1} m" : $"NACA {ws.Naca}, {ws.Span:F1} m", false));
            }
            else if (GearParts.Is(p))
            {
                string num = Num(ref gearN);
                rows.Add(new Row(p, Filter.Gear, $"Gear {num}", GearParts.TypeOf(p)?.Short ?? p.Template.Id, false));
            }
            else if (JetParts.TypeOf(p) is { } jet)
            {
                string num = Num(ref jetN);
                rows.Add(new Row(p, Filter.Jets, twin is null ? $"Jet engine {num}" : $"Jet engines {num}", JetModel.Title(jet.Kind), false));
            }
            else if (DuctParts.Is(p))
            {
                string num = Num(ref ductN);
                bool dry = DuctParts.EngineOf(p) is null;
                rows.Add(new Row(p, Filter.Jets, twin is null ? $"Duct {num}" : $"Ducts {num}", dry ? "not on an engine: no air" : DuctPanelUi.Describe(p), dry));
            }
            else
            {
                string num = Num(ref intakeN);
                rows.Add(new Row(p, Filter.Jets, twin is null ? $"Air intake {num}" : $"Air intakes {num}", $"{JetParts.IntakeArea(p):F2} m2 each", false));
            }
        }
        if (rows.Count == 0) { Light(new List<Part>()); return; }
        bool airShort = faces > 0.0 && intakes < 0.995 * faces;

        var want = new List<Part>();
        if (Panel.Begin() && Panel.Section("Aero design"))
        {
            // the tabs: one per kind of part aboard, each with its count; CRAFT last
            int Count(Filter k) => rows.Count(r => r.Kind == k);
            void Tab(Filter k, string label)
            {
                if (Panel.Choice(label, _filter == k, "##tab" + k)) _filter = k;
                ImGui.SameLine(0f, 14f);
            }
            Tab(Filter.All, $"ALL {rows.Count}");
            if (Count(Filter.Wings) > 0) Tab(Filter.Wings, $"WINGS {Count(Filter.Wings)}");
            if (Count(Filter.Gear) > 0) Tab(Filter.Gear, $"GEAR {Count(Filter.Gear)}");
            if (Count(Filter.Jets) > 0) Tab(Filter.Jets, $"JETS {Count(Filter.Jets)}{(airShort || rows.Any(r => r.Kind == Filter.Jets && r.Warn) ? " !" : "")}");
            if (Panel.Choice("CRAFT", _filter == Filter.Craft, "##tabCraft")) _filter = Filter.Craft;
            if (_filter != Filter.All && _filter != Filter.Craft && Count(_filter) == 0) _filter = Filter.All;
            ImGui.Spacing();

            if (_filter == Filter.Craft) Craft(tree, intakes, faces);
            else
            {
                var shown = rows.Where(r => _filter == Filter.All || r.Kind == _filter).ToList();
                if (Panel.BeginList("parts", shown.Count))
                {
                    ImDrawListPtr dl = ImGui.GetWindowDrawList();
                    float line = ImGui.GetTextLineHeight();
                    for (int i = 0; i < shown.Count; i++)
                    {
                        Row r = shown[i];
                        bool sel = IsFocus(r.Part);
                        ImGui.PushID(i);
                        float2 at = ImGui.GetCursorScreenPos();
                        float width = ImGui.GetContentRegionAvail().X;
                        if (ImGui.InvisibleButton("row", new float2(width, line + 6f))) Pick(editor, r.Part);
                        bool hot = ImGui.IsItemHovered();
                        if (hot)
                        {
                            dl.AddRectFilled(at, new float2(at.X + width, at.Y + line + 6f), new ImColor8(255, 255, 255, 30));
                            want.Add(r.Part);
                            if (Twin(r.Part) is { } tw) want.Add(tw);
                        }
                        if (sel) dl.AddRect(at, new float2(at.X + width, at.Y + line + 6f), new ImColor8(255, 255, 255, 80));
                        float mid = at.Y + 3f + 0.5f * line;
                        if (sel)
                            dl.AddTriangleFilled(new float2(at.X + 6f, mid - 4f), new float2(at.X + 12f, mid), new float2(at.X + 6f, mid + 4f), Panel.White);
                        else dl.AddCircleFilled(new float2(at.X + 9f, mid), 2f, Panel.Dim);
                        dl.AddText(new float2(at.X + 20f, at.Y + 3f), sel ? Panel.White : Panel.Dim, r.Name);
                        float dw = ImGui.CalcTextSize(r.Detail).X;
                        dl.AddText(new float2(at.X + width - dw - 6f, at.Y + 3f), r.Warn ? Panel.Amber : Panel.Dim, r.Detail);
                        ImGui.PopID();
                    }
                }
                ImGui.EndChild();
                if (_filter == Filter.Jets && faces > 0.0)
                    Panel.Note(intakes <= 0.0 ? "No air intake: the jets will give no thrust on fuel. Add an air intake part or an intake and duct, anywhere."
                        : airShort ? $"Air intakes {intakes:F2} m2 for {faces:F2} m2 of jet engines: at full throttle together they get {100 * intakes / faces:F0} % of their thrust."
                        : $"Air intakes {intakes:F2} m2 for {faces:F2} m2 of jet engines: enough.", airShort ? Panel.Amber : null);
                if (Focus is null) Panel.Note("Pick a part in the list or in the editor: its settings open here.");
                else if (GearParts.Is(Focus)) GearSection(Focus, tree);
                else if (JetParts.IntakeArea(Focus) > 0.0 && !JetParts.Is(Focus) && !DuctParts.Is(Focus))
                {
                    Panel.Section("Air intake");
                    ImGui.Text($"{Focus.Template.DisplayName}: {JetParts.IntakeArea(Focus):F2} m2 of intake. Any jet engine on the craft draws on it.");
                    MirrorRow(Focus);
                }
            }
        }
        Panel.End();
        Light(want);
        if (_engine is not null && (!_engine.TryGetTarget(out Part? eng) || eng.Tree is null)) _engine = null;
        if (Focus is { } fe && JetParts.Is(fe) && _filter != Filter.Craft) EngineSection(editor, fe);
    }

    /// <summary>A gear leg's settings, under the list: start retracted and its mirror plane.</summary>
    private static void GearSection(Part gear, PartTree tree)
    {
        Panel.Section($"Gear: {GearParts.TypeOf(gear)?.Short}");
        // EditorStartUp has one entry per gear unit on the craft, in part order (GearPanel.DrawEditor, GearParts)
        var start = GearParts.EditorStartUp;
        if (!ReferenceEquals(gear.Tree, tree)) { Panel.Note("Loose, not on the craft: put it on the craft to set how it starts."); return; }
        int at = 0;
        ReadOnlySpan<Part> parts = tree.Parts;
        for (int i = 0; i < parts.Length && !ReferenceEquals(parts[i], gear); i++) at += GearParts.GearOn(parts[i]).Count();
        int units = GearParts.GearOn(gear).Count();
        for (int k = 0; k < units && at + k < start.Count; k++)
        {
            bool up = start[at + k];
            ImGui.PushID(k);
            if (ImGui.Checkbox(units > 1 ? $"Start retracted ({k + 1})" : "Start retracted", ref up)) start[at + k] = up;
            ImGui.PopID();
        }
        if (gear.SymmetryLink is null) Panel.Note("No mirror twin. For a pair, set symmetry to 2, pick it up and place it again.");
        else MirrorRow(gear);
    }

    /// <summary>
    /// The CRAFT tab: will it fly? Its mass, wing area, stall and lift-off speeds, balance, and a line each for the air
    /// and the control surfaces (WingFlight.Check).
    /// </summary>
    private static void Craft(PartTree tree, double intakes, double faces)
    {
        WingFlight.Figures? f = null;
        try { f = WingFlight.Check(tree); }
        catch (Exception e) { Log.Error($"craft check: {e.Message}"); }
        if (f is null) { Panel.Note("No wing aboard: nothing here to fly on."); return; }
        // the air at sea level, and at the Kilimanjaro airfield's height (as measured there on 2026-12-02)
        double sea = f.Stall(1.225), high = f.Stall(0.82);
        if (ImGui.BeginTable("figures", 4))
        {
            void Fig(string number, string unit, string label)
            {
                ImGui.TableNextColumn();
                ImGui.Text(number);
                ImGui.SameLine(0f, 4f);
                ImGui.PushStyleColor(ImGuiCol.Text, Panel.Dim); ImGui.Text(unit); ImGui.Text(label); ImGui.PopStyleColor();
            }
            Fig($"{f.MassKg / 1000.0:F1}", "t", "MASS");
            Fig($"{f.WingArea:F0}", "m2", "WING AREA");
            Fig($"{sea:F0}", "m/s", "STALL");
            Fig($"{1.15 * sea:F0}", "m/s", "LIFT-OFF");
            ImGui.EndTable();
        }
        Panel.Note($"Stall and lift-off at sea level. At the Kilimanjaro airfield, where the air is thinner, they are {high:F0} and {1.15 * high:F0} m/s. The heading hold lifts the nose at 1.15 times the stall.");
        ImGui.Spacing();
        void Check(bool ok, string text)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ok ? Panel.White : Panel.Amber);
            ImGui.Text(ok ? "OK   " : "CHECK");
            ImGui.PopStyleColor();
            ImGui.SameLine(0f, 10f);
            ImGui.TextWrapped(text);
        }
        double share = f.MeanChord > 0.0 ? f.MarginM / f.MeanChord : 0.0;
        Check(f.MarginM > 0.0, f.MarginM > 0.0
            ? $"The mass sits {f.MarginM:F1} m ahead of the lift ({100 * share:F0}% of the main wing's chord). Stable in pitch."
            : $"The mass sits {-f.MarginM:F1} m behind the lift. It will pitch up and away: move weight forward or the wings back.");
        Check(f.Pitch && f.Roll && f.Yaw, f.Pitch && f.Roll && f.Yaw ? "Pitch, roll and yaw each have a surface."
            : $"No surface answers {string.Join(" or ", new[] { f.Pitch ? null : "pitch", f.Roll ? null : "roll", f.Yaw ? null : "yaw" }.Where(t => t is not null))}.");
        if (faces > 0.0)
            Check(intakes >= 0.995 * faces, intakes >= 0.995 * faces ? $"Air intakes {intakes:F2} m2 for {faces:F2} m2 of jet engines."
                : intakes <= 0.0 ? "No air intake: the jets will give no thrust on fuel." : $"Air intakes {intakes:F2} m2 for {faces:F2} m2 of jet engines: {100 * intakes / faces:F0}% of their thrust.");
        Panel.Note("A first look: the balance leaves out the body's own lift and the main wing's downwash on the tail.");
    }

    /// <summary>The other wing of a mirrored pair, if this wing is one of a pair.</summary>
    private static Part? WingTwin(Part wing)
    {
        if (wing.SymmetryLink is not { } link) return null;
        foreach (Part.SymmetryData sym in link.Symmetries)
        {
            if (sym.Order != 2) continue;
            foreach (Part other in sym.Parts)
                if (!ReferenceEquals(other, wing) && !other.IsSubPart && WingParts.Is(other)) return other;
        }
        return null;
    }

    /// <summary>
    /// For the in-game test: every mirrored pair of wings and gear on a craft just loaded is put through
    /// MirrorPair, as clicking each would do, and how far the furthest copy was moved by it is returned, m,
    /// with how many pairs there were. A craft saved with its pairs in place must come back with none moved.
    /// </summary>
    public static (double Moved, int Pairs) TestMirrorOnLoad(PartTree craft)
    {
        double worst = 0.0;
        int pairs = 0;
        var seen = new HashSet<Part>();
        ReadOnlySpan<Part> parts = craft.Parts;
        for (int i = 0; i < parts.Length; i++)
        {
            Part p = parts[i];
            if (p.IsSubPart || p.SymmetryLink is not { } link || seen.Contains(p) || !(WingParts.Is(p) || GearParts.Is(p))) continue;
            var before = new List<(Part, double3)>();
            foreach (Part.SymmetryData sym in link.Symmetries)
                foreach (Part other in sym.Parts) { seen.Add(other); if (!ReferenceEquals(other, p)) before.Add((other, other.PositionParentAsmb)); }
            if (before.Count == 0) continue;
            pairs++;
            MirrorPair(p);
            foreach (var (other, was) in before) worst = Math.Max(worst, (other.PositionParentAsmb - was).Length());
        }
        return (worst, pairs);
    }

    /// <summary>
    /// For the in-game test of the stacked fins (docs/OPEN_ISSUES.md item 0): a new wing attached, with symmetry 2,
    /// to the tip of a wing that is itself one of a mirrored pair on the craft's centre, through the editor's own
    /// Attach (as a player's click makes it), so the game makes its four parts in two layers. Then MirrorPair is run
    /// on each of the four, twice round, as selecting them would. No two of the four may end up in one place, and
    /// the new wing's twin on the other parent must be its mirror image.
    /// </summary>
    public static (bool Ok, string Text) TestNestedMirror(VehicleEditor ed, PartTree craft)
    {
        // the parent: a wing of a mirrored pair hung on a part that is not itself a copy (a tailplane on the fuselage)
        Part? parent = null;
        ReadOnlySpan<Part> all = craft.Parts;
        for (int i = 0; i < all.Length; i++)
            if (WingParts.Is(all[i]) && !all[i].IsSubPart && all[i].SymmetryLink is { } l && l.Symmetries.Count == 1 && l.Symmetries[0].Order == 2
                && all[i].TreeParent is { SymmetryLink: null }) { parent = all[i]; break; }
        IGameViewport view = Program.MainViewport;
        var toEgo = ed.EditingSpace.GetMatrixAsmb2Ego(view.GetCamera());
        // VehicleEditor.Attach(in SnapTarget), private, with the target a surface click makes
        Type? targetType = typeof(VehicleEditor).GetNestedType("SnapTarget", System.Reflection.BindingFlags.NonPublic);
        Type? kindType = typeof(VehicleEditor).GetNestedType("SnapKind", System.Reflection.BindingFlags.NonPublic);
        var attach = HarmonyLib.AccessTools.Method(typeof(VehicleEditor), "Attach");
        var drop = HarmonyLib.AccessTools.Method(typeof(VehicleEditor), "DropGrabbedPart");
        if (targetType is null || kindType is null || attach is null || drop is null) return (false, "nested mirror: the editor's Attach was not found");
        var seatType = targetType.GetProperty("Seat")!.PropertyType;
        // A new wing, put down loose, then attached to `to` at `at` turned by `turn`, with the editor's symmetry 2.
        Part? Hang(Part to, double3 at, doubleQuat turn)
        {
            ed.SpawnPart(ModLibrary.Get<PartTemplate>("ProcAeroParts_Wing"), in toEgo, view);
            if (ed.Highlighted is not { Grabbed: true } made) return null;
            drop.Invoke(ed, null);
            made.PositionParentAsmb = at;
            made.Asmb2ParentAsmb = turn;
            object target = Activator.CreateInstance(targetType, Enum.Parse(kindType, "ToSurface"), made, to, to, -1, -1, 2, true, Activator.CreateInstance(seatType))!;
            return attach.Invoke(ed, new[] { target }) is true ? made : null;
        }
        // A craft loaded by the test has no symmetry links (2026-12-07: none on any craft), so the mirrored pair is made
        // first, as a player makes a tailplane: a wing put with symmetry 2 on a part on the centre line.
        if (parent is null)
        {
            Part? centre = null;
            for (int i = 0; i < all.Length && centre is null; i++) if (!all[i].IsSubPart && !WingParts.Is(all[i]) && all[i].SymmetryLink is null && all[i].TreeParent is not null) centre = all[i];
            centre ??= craft.Root;
            if (centre is null) return (false, "nested mirror: no part to hang a tailplane on");
            double3 side = double3.UnitY.Transform(centre.Asmb2ParentAsmb);
            parent = Hang(centre, centre.PositionParentAsmb + side * 0.5, centre.Asmb2ParentAsmb);
            if (parent is null) return (false, "nested mirror: the tailplane pair could not be made");
            MirrorPair(parent);
        }
        // out at the parent's tip, standing across it (turned a quarter about the parent's chord)
        WingPanelShape ps = WingParts.Shape(parent).Clamped();
        double3 tip = new double3(0.0, ps.Span * 0.9, 0.0).Transform(parent.Asmb2ParentAsmb) + parent.PositionParentAsmb;
        Part? fin = Hang(parent, tip, doubleQuat.CreateFromAxisAngle(double3.UnitX.Transform(parent.Asmb2ParentAsmb), Math.PI / 2.0) * parent.Asmb2ParentAsmb);
        if (fin is null) return (false, "nested mirror: the editor refused the attach");
        if (fin.SymmetryLink is not { } link) return (false, "nested mirror: the attached wing has no symmetry");
        var four = new List<Part>();
        foreach (Part.SymmetryData sd in link.Symmetries) foreach (Part p in sd.Parts) if (!four.Contains(p)) four.Add(p);
        string layers = string.Join(", ", link.Symmetries.Select(sd => $"order {sd.Order} of {sd.Parts.Count}"));
        for (int round = 0; round < 2; round++) foreach (Part p in four) MirrorPair(p);
        MirrorPair(parent);
        double closest = double.MaxValue;
        for (int i = 0; i < four.Count; i++)
            for (int j = i + 1; j < four.Count; j++) closest = Math.Min(closest, (four[i].PositionParentAsmb - four[j].PositionParentAsmb).Length());
        // the new wing's twin across the centre: the part on the other parent nearest the mirror image of the wing
        Part twinParent = parent.SymmetryLink!.Value.Symmetries[0].Parts.First(p => !ReferenceEquals(p, parent));
        double3 anchor = parent.TreeParent!.PositionParentAsmb;
        double best = double.MaxValue;
        foreach (Part p in four)
            if (ReferenceEquals(p.TreeParent, twinParent))
                for (int axis = 0; axis < 3; axis++) best = Math.Min(best, MirrorError(fin, p, anchor, 1 << axis));
        bool ok = four.Count == 4 && closest > 0.05 && best < 0.01;
        return (ok, $"nested mirror: a wing put with symmetry 2 on {parent.Template.Id} '{parent.Id}' made {four.Count} parts ({layers}); " +
                    $"after mirroring, the closest two stand {closest:F2} m apart, the new wing's twin is {best * 100:F1} cm from its mirror image");
    }

    /// <summary>For the in-game test: the engine whose section is shown, as if its row in the list had been clicked.</summary>
    public static void SelectEngine(Part engine) { _engine = new WeakReference<Part>(engine); Focus = engine; }

    /// <summary>Whether the outliner shows a part's settings now: not while its CRAFT tab is up.</summary>
    internal static bool ShowsParts => _filter != Filter.Craft;

    /// <summary>For the in-game test: how many frames a jet engine's section has been drawn.</summary>
    public static int EngineDrawn;

    /// <summary>The procedural intake and duct on an engine's front node, if it has one.</summary>
    private static Part? DuctOn(Part engine) => DuctParts.On(engine);

    /// <summary>
    /// Puts a new intake and duct on a jet engine's front node and returns it. Null if it could not be
    /// done (_attachWhy says why); then, if a duct was made at all, it is left in the player's hand.
    ///
    /// The duct's own origin is its engine end, and its axes are the engine's (+X forward, +Z up), so it
    /// is seated with its origin on the engine's front node and turned as the engine is.
    ///
    /// It is the editor's own three steps, with the cursor's part in them left out. SpawnPart makes the
    /// part and puts it in hand. PreviewSnapTarget seats it. DropGrabbedPart commits that: makes the
    /// duct the engine's child, copies it to the engine's mirror twin if it has one, and marks the step
    /// for undo. Where the engine's front node is free the two are joined node to node (the editor's
    /// "Stack"). Where it is taken, as on an engine in a stack with a tank on its front, the duct is
    /// hung on the engine at the same place (the editor's "FaceSnap", a mount on the part itself), and
    /// starts with a pair of intakes set out either side of the body ahead, for the player to move.
    /// The last two steps and their types are private to the game, so they are reached by name.
    /// </summary>
    private static Part? AttachDuct(VehicleEditor editor, Part engine, int size)
    {
        _attachWhy = null;
        if (DuctParts.ConnectorOf(engine, DuctParts.EngineFrontKey) is not { } front)
        { _attachWhy = $"the engine has no '{DuctParts.EngineFrontKey}' connector; it has {string.Join(", ", engine.Connectors.Select(c => c.Id))}"; return null; }
        if (DuctParts.On(engine) is not null) { _attachWhy = "the engine has a duct already"; return null; }
        bool free = front.Connection is null;
        IGameViewport view = Program.MainViewport;
        var toEgo = editor.EditingSpace.GetMatrixAsmb2Ego(view.GetCamera());
        editor.SpawnPart(DuctParts.TemplateFor(engine), in toEgo, view);
        if (editor.Highlighted is not { Grabbed: true } duct || !DuctParts.Is(duct))
        { _attachWhy = $"no duct came to hand: the editor holds {editor.Highlighted?.Template.Id ?? "nothing"}"; return null; }
        double across = DuctShape.EngineDiameters[Math.Clamp(size, 0, DuctShape.EngineDiameters.Length - 1)];
        // In a stack the body ahead is as wide as the engine: a pair of pitot intakes (each 0.71 of the
        // engine across) clear of its sides, three engine widths ahead, running as one pipe for a fifth.
        DuctShape first = free ? new DuctShape(Length: Math.Min(3.0 * across, DuctShape.MaxLength), Size: size)
            : new DuctShape(Length: Math.Min(3.0 * across, DuctShape.MaxLength), Side: Math.Min(0.5 * across * (1.0 + 1.0 / Math.Sqrt(2.0)) + 0.08 * across, DuctShape.MaxOffset),
                            Size: size, Intake: 0, Twin: true, Joined: 0.2);
        DuctParts.SetShape(duct, DuctCodec.Snap(first));
        if (DuctParts.ConnectorOf(duct, DuctParts.OutletKey) is not { } outlet)
        { _attachWhy = $"the duct has no '{DuctParts.OutletKey}' connector; it has {string.Join(", ", duct.Connectors.Select(c => c.Id))}"; return null; }
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;
        System.Type math = typeof(VehicleEditor).Assembly.GetType("KSA.EditorSnapMath") ?? throw new InvalidOperationException("the game has no EditorSnapMath");
        System.Type pose = math.GetNestedType("Pose", hidden) ?? throw new InvalidOperationException("the game has no Pose");
        System.Type target = typeof(VehicleEditor).GetNestedType("SnapTarget", hidden) ?? throw new InvalidOperationException("the game has no SnapTarget");
        System.Type kind = typeof(VehicleEditor).GetNestedType("SnapKind", hidden) ?? throw new InvalidOperationException("the game has no SnapKind");
        // where the duct stands: its origin less its own engine end's offset (none, as it is built) on the engine's front node
        object seat = Activator.CreateInstance(pose, front.PositionVehicleAsmb - outlet.PositionParentAsmb.Transform(engine.Asmb2ParentAsmb), engine.Asmb2ParentAsmb)!;
        object snap = Activator.CreateInstance(target, Enum.Parse(kind, free ? "Stack" : "FaceSnap"), duct, engine, engine,
            free ? Array.IndexOf(engine.Connectors, front) : -1, free ? Array.IndexOf(duct.Connectors, outlet) : -1, 1, engine.SymmetryLink is not null, seat)!;
        (typeof(VehicleEditor).GetMethod("PreviewSnapTarget", hidden) ?? throw new InvalidOperationException("the game has no PreviewSnapTarget")).Invoke(editor, new[] { duct, snap });
        (typeof(VehicleEditor).GetMethod("DropGrabbedPart", hidden) ?? throw new InvalidOperationException("the game has no DropGrabbedPart")).Invoke(editor, null);
        if (!ReferenceEquals(DuctParts.On(engine), duct) || !ReferenceEquals(DuctParts.EngineOf(duct), engine))
        {
            _attachWhy = $"the editor did not join them ({(free ? "node to node" : "hung on the engine")}): the duct is {(duct.Grabbed ? "still in hand" : "put down")}, its tree is {(ReferenceEquals(duct.Tree, engine.Tree) ? "the engine's" : "its own")}, " +
                         $"its parent is {duct.TreeParent?.Template.Id ?? "nothing"}, its engine end is {(outlet.Connection is null ? "free" : "joined to " + outlet.Connection.OtherPart(duct).Template.Id)}";
            return null;
        }
        // its twins, made by the editor, take the same shape, or its mirror image where they stand as a mirror pair
        if (duct.SymmetryLink is { } link)
            foreach (Part.SymmetryData sym in link.Symmetries)
                foreach (Part other in sym.Parts)
                    if (!ReferenceEquals(other, duct) && DuctParts.Is(other))
                        DuctParts.SetShape(other, sym.Order == 2 ? DuctParts.TwinShape(duct, other, DuctParts.Read(duct).Shape) : DuctParts.Read(duct).Shape);
        duct.Tree?.RefreshStaticMass();
        return duct;
    }

    /// <summary>For the in-game test: a duct put on this engine's front as the section's button does it. Null if it failed, with why in the log.</summary>
    public static Part? TestAttachDuct(VehicleEditor editor, Part engine)
    {
        try
        {
            Part? made = AttachDuct(editor, engine, SizeFor(engine));
            if (made is null) Log.Error($"duct onto an engine: {_attachWhy ?? "no reason given"}");
            return made;
        }
        catch (Exception e) { Log.Error($"duct onto an engine: {e}"); return null; }
    }

    /// <summary>Which of the duct's engine sizes an engine is: 0 to 3.</summary>
    private static int SizeFor(Part engine)
    {
        double across = JetParts.TypeOf(engine) is { } t ? Math.Sqrt(4.0 * t.Face / Math.PI) : 1.0;
        int size = 0;
        for (int i = 1; i < DuctShape.EngineDiameters.Length; i++)
            if (Math.Abs(DuctShape.EngineDiameters[i] - across) < Math.Abs(DuctShape.EngineDiameters[size] - across)) size = i;
        return size;
    }

    /// <summary>
    /// A jet engine's section in the editor (Rhen, 2026-11-25: "i dont seem to be able to access the
    /// engines procedural menu": an engine's row in the list did nothing). What the engine is, in
    /// numbers, and its air: the procedural intake and duct on it, whose own section opens with this
    /// one, or a button that puts a new one on the engine's front node, set to this engine's size
    /// (AttachDuct: the duct starts at the engine, and its intake goes where its sliders send it). The
    /// duct can also be left off and the simple intake parts used, anywhere on the craft.
    /// </summary>
    private static void EngineSection(VehicleEditor editor, Part engine)
    {
        if (JetParts.TypeOf(engine) is not { } type) return;
        if (Panel.Begin() && Panel.Section("Jet engine"))
        {
            ImGui.PushID(1003);
            JetModel.Spec s = type.Spec;
            double across = Math.Sqrt(4.0 * type.Face / Math.PI);
            ImGui.Text($"{engine.Template.DisplayName}");
            ImGui.Text(s.WetThrust > s.DryThrust
                ? $"Thrust standing at sea level: {s.DryThrust / 1000.0:F0} kN, {s.WetThrust / 1000.0:F0} kN with afterburner"
                : $"Thrust standing at sea level: {s.DryThrust / 1000.0:F0} kN");
            ImGui.Text($"Fuel at that thrust: {s.DryThrust * s.TsfcDry:F2} kg/s" + (s.WetThrust > s.DryThrust ? $", {s.DryThrust * s.TsfcDry + (s.WetThrust - s.DryThrust) * s.TsfcWet:F2} kg/s with afterburner" : ""));
            ImGui.Text($"Runs to about Mach {s.MachLimit + s.MachFade:F1}. Wants {type.Face:F2} m2 of air intake ({across:g2} m across).");
            if (type.Dual) ImGui.Text("With no air intake it runs on its oxygen alone.");
            if (type.Electric is { } e) ImGui.Text($"On its battery alone: {100 * e.OnlyShare:F0} % of its thrust, with no air intake and in any gas.");
            ImGui.Separator();
            if (DuctOn(engine) is { } duct)
            {
                ImGui.Text($"Intake and duct on it: {DuctPanelUi.Describe(duct)}");
                if (!ReferenceEquals(DuctPanelUi.CurrentPart, duct) && ImGui.Button("Shape its intake and duct")) DuctPanelUi.Select(duct);
            }
            else
            {
                ImGui.Text("No intake and duct on it. Any air intake part on the craft feeds it.");
                if (DuctParts.ConnectorOf(engine, DuctParts.EngineFrontKey)?.Connection is { } taken)
                    ImGui.Text($"Its front is joined to {taken.OtherPart(engine).Template.DisplayName}:\na duct starts there and its intakes are set out either side.");
                if (ImGui.Button("Add an intake and duct to its front"))
                {
                    try
                    {
                        if (AttachDuct(editor, engine, SizeFor(engine)) is { } made) DuctPanelUi.Select(made);
                        else
                        {
                            _attachNote = "It could not be put on by itself. If one is in your hand, put its round end on the engine's front.";
                            if (DuctParts.Is(editor.Highlighted)) DuctPanelUi.Select(editor.Highlighted!);
                        }
                    }
                    catch (Exception ex) { _attachNote = "It could not be put on: see the mod's log."; Log.Error($"new duct for an engine: {ex}"); }
                }
                if (_attachNote is not null) ImGui.Text(_attachNote);
            }
            MirrorRow(engine);
            if (ImGui.Button("Close")) { _engine = null; Focus = null; }
            EngineDrawn++;
            ImGui.PopID();
        }
        Panel.End();
    }

    private static void Body(Part wing)
    {
        var (shape, roles, shaped) = WingParts.Read(wing);
        WingPanelShape s = shape;
        bool changed = !shaped;      // a wing fresh from the parts list takes the default shape at once

        float span = (float)s.Span, root = (float)s.RootChord, tip = (float)(s.TipShare * 100.0);
        float sweep = (float)s.SweepDeg, twist = (float)s.TwistDeg, dihedral = (float)s.DihedralDeg;
        changed |= ImGui.SliderFloat("Span m (this panel)", ref span, (float)WingPanelShape.MinSpan, 30f);
        changed |= ImGui.SliderFloat("Root chord m", ref root, (float)WingPanelShape.MinChord, 15f);
        changed |= ImGui.SliderFloat("Tip chord % of root", ref tip, 2f, 100f);
        changed |= ImGui.SliderFloat("Leading-edge sweep deg", ref sweep, (float)WingPanelShape.MinSweepDeg, (float)WingPanelShape.MaxSweepDeg);
        changed |= ImGui.SliderFloat("Twist at tip deg (nose down)", ref twist, (float)WingPanelShape.MinTwistDeg, (float)WingPanelShape.MaxTwistDeg);
        changed |= ImGui.SliderFloat("Dihedral deg", ref dihedral, (float)WingPanelShape.MinDihedralDeg, (float)WingPanelShape.MaxDihedralDeg);

        ImGui.Separator();
        ImGui.Text($"Airfoil: NACA {s.Naca}");
        float camber = (float)(s.Camber * 100.0), pos = (float)(s.CamberPos * 10.0), thick = (float)(s.Thickness * 100.0);
        changed |= ImGui.SliderFloat("Camber % of chord (1st digit)", ref camber, 0f, 9f, "%.0f");
        changed |= ImGui.SliderFloat("Camber position, tenths (2nd digit)", ref pos, 1f, 8f, "%.0f");
        changed |= ImGui.SliderFloat("Thickness % of chord (last digits)", ref thick, 4f, 24f, "%.1f");
        string? preset = null;
        for (int i = 0; i < Sections.Length; i++)
        {
            if (i % 4 != 0) ImGui.SameLine();
            if (ImGui.Button(Sections[i].Name)) preset = Sections[i].Code;
        }

        ImGui.Separator();
        bool moving = WingParts.IsMoving(wing);
        bool surface = s.HasSurface && !moving;
        float inner = (float)(s.SurfaceInner * 100.0), outer = (float)(s.SurfaceOuter * 100.0);
        float share = (float)(s.SurfaceChordShare * 100.0), deflection = (float)s.SurfaceMaxDeflectionDeg;
        if (moving)
        {
            // The all-moving wing: the whole of it is the surface. Its travel is kept in the plain wing's surface-travel
            // number, 1.6 times as far (WingParts.MovingTravel), in steps of 4 degrees.
            ImGui.Text("All-moving: the whole wing turns about its root in flight.");
            float travel = (float)(deflection * WingParts.MovingTravel);
            if (ImGui.SliderFloat("Travel each way deg", ref travel, 0f, 60f, "%.0f")) { changed = true; deflection = (float)(travel / WingParts.MovingTravel); }
            (inner, outer) = (0f, 0f);
        }
        else if (ImGui.Checkbox("Built-in control surface", ref surface))
        {
            changed = true;
            (inner, outer) = surface ? (55f, 95f) : (0f, 0f);
        }
        if (surface)
        {
            changed |= ImGui.SliderFloat("Surface from % of span", ref inner, 0f, 95f, "%.0f");
            changed |= ImGui.SliderFloat("Surface to % of span", ref outer, 5f, 100f, "%.0f");
            changed |= ImGui.SliderFloat("Surface chord % of wing chord", ref share, 10f, 45f, "%.0f");
            changed |= ImGui.SliderFloat("Surface travel deg", ref deflection, 0f, 37.5f, "%.1f");
            if (outer < inner + 6f) outer = inner + 6f;
        }
        if (surface || moving)
        {
            // What the surface may answer (SurfaceRoles): kept in the wing's shape, so it is saved with the craft and
            // its mirror twin has the same.
            ImGui.Text("In flight it answers (Automatic: where it has leverage)");
            for (int axis = 0; axis < 3; axis++)
            {
                ImGui.Text(axis == 0 ? "Pitch" : axis == 1 ? "Roll " : "Yaw  ");
                for (int choice = 0; choice < 4; choice++)
                {
                    ImGui.SameLine();
                    if (ImGui.RadioButton($"{SurfaceRoles.Names[choice]}##role{axis}", SurfaceRoles.Of(roles, axis) == choice) && SurfaceRoles.Of(roles, axis) != choice)
                    { roles = SurfaceRoles.With(roles, axis, choice); changed = true; }
                }
            }
            // And whether it goes out with the flaps and with the airbrake. Neither is guessed.
            for (int input = SurfaceRoles.Flap; input <= SurfaceRoles.Brake; input++)
            {
                ImGui.Text(input == SurfaceRoles.Flap ? "Flap    " : "Airbrake");
                int now = SurfaceRoles.Of(roles, input) is SurfaceRoles.Yes or SurfaceRoles.Reversed ? SurfaceRoles.Of(roles, input) : SurfaceRoles.Auto;
                foreach (int choice in new[] { SurfaceRoles.Auto, SurfaceRoles.Yes, SurfaceRoles.Reversed })
                {
                    ImGui.SameLine();
                    if (ImGui.RadioButton($"{(choice == SurfaceRoles.Auto ? "No" : SurfaceRoles.Names[choice])}##does{input}", now == choice) && now != choice)
                    { roles = SurfaceRoles.With(roles, input, choice); changed = true; }
                }
            }
        }
        bool mirrored = s.Mirrored;
        changed |= ImGui.Checkbox("Mirrored (the other side's wing)", ref mirrored);

        if (changed || preset is not null)
        {
            var next = new WingPanelShape(span, root, tip / 100.0, sweep, thick / 100.0, twist, dihedral, mirrored,
                inner / 100.0, outer / 100.0, share / 100.0, deflection, Math.Round(camber) / 100.0, Math.Round(pos) / 10.0);
            if (preset is not null) next = next.WithNaca(preset) ?? next;
            Apply(wing, WingCodec.Snap(next, roles), roles);
            s = WingParts.Shape(wing);
        }

        ImGui.Separator();
        double area = 0.5 * (s.RootChord + s.TipChord) * s.Span;
        var (zero, moment) = s.MeanLine.ThinAirfoil();
        ImGui.Text($"Area {area:F1} m2, aspect ratio of a pair {4.0 * s.Span * s.Span / (2.0 * area):F1}, mass {Mass(s):N0} kg");
        ImGui.Text($"Zero lift at {zero * 180.0 / Math.PI:F1} deg, pitching moment {moment:F3}");
        MirrorRow(wing);
        ImGui.Checkbox("Handles on the wing (drag the dots; Shift for fine steps)", ref WingHandles.On);
        ImGui.TextDisabled("Applies to symmetry copies too. KSA's own scale tool would reset the shape.");
    }

    /// <summary>
    /// A wing set on a surface must stand out from it. The editor seats a surface part by its
    /// connector, and with either sign of the wing connector's turn Rhen found the wing pointing
    /// into the craft (2026-11-23, twice). So the mod checks the result: once a wing is attached and
    /// let go, if its span points back toward what it is mounted on, it is stood up the plain way:
    /// span straight out from the parent's long axis, leading edge toward the root part's +X (the
    /// nose), flat. A wing already pointing outward is left exactly as the player put it.
    /// </summary>
    private static void PointOutward(Part wing)
    {
        // TreeParent: what a full part is attached to. (PartParent is a sub-part's owner, null here.)
        if (wing.TreeParent is not { } parent || wing.Grabbed || wing.Tree?.Root is not { } root) return;
        double3 nose = double3.UnitX.Transform(root.Asmb2ParentAsmb).NormalizeOrZero();
        double3 out3 = wing.PositionParentAsmb - parent.PositionParentAsmb;
        out3 -= double3.Dot(out3, nose) * nose;
        if (out3.Length() < 1e-3) return;                    // on the axis: no side to speak of
        out3 = out3.NormalizeOrZero();
        double3 span = double3.UnitY.Transform(wing.Asmb2ParentAsmb);
        if (double3.Dot(span, out3) >= 0.0) return;
        double3 up = double3.Cross(nose, out3).NormalizeOrZero();
        doubleQuat q = FromAxes(nose, out3, up);
        if ((double3.UnitX.Transform(q) - nose).Length() + (double3.UnitY.Transform(q) - out3).Length() > 1e-3) q = doubleQuat.Conjugate(q);
        wing.Asmb2ParentAsmb = q;
        Log.Info("a wing placed pointing into the craft was stood outward");
    }

    /// <summary>
    /// The same for a wing still in the hand, hovering over the part it would go on (owner,
    /// 2026-11-23: "it places correctly on click now but the preview is incorrect when on mouse hover").
    /// Called right after the editor has written its seat onto the grabbed wing (WingPreviewHook).
    /// Only where the loose wing's frame is the craft's own, which is how the editor holds it.
    /// </summary>
    internal static void PreviewOutward(Part wing, Part target)
    {
        if (target.Tree?.Root is not { } root) return;
        doubleQuat frame = wing.ParentAsmb2VehicleAsmb;
        if ((double3.UnitX.Transform(frame) - double3.UnitX).Length() + (double3.UnitY.Transform(frame) - double3.UnitY).Length() > 1e-6) return;
        double3 nose = double3.UnitX.Transform(root.Asmb2VehicleAsmb).NormalizeOrZero();
        double3 out3 = wing.PositionVehicleAsmb - target.PositionVehicleAsmb;
        out3 -= double3.Dot(out3, nose) * nose;
        if (out3.Length() < 1e-3) return;
        out3 = out3.NormalizeOrZero();
        if (double3.Dot(double3.UnitY.Transform(wing.Asmb2ParentAsmb), out3) >= 0.0) return;
        double3 up = double3.Cross(nose, out3).NormalizeOrZero();
        doubleQuat q = FromAxes(nose, out3, up);
        if ((double3.UnitX.Transform(q) - nose).Length() + (double3.UnitY.Transform(q) - out3).Length() > 1e-3) q = doubleQuat.Conjugate(q);
        wing.Asmb2ParentAsmb = q;
        if (!_previewLogged) { _previewLogged = true; Log.Info("a wing's hover preview was stood outward"); }
    }
    private static bool _previewLogged;

    /// <summary>Which of the root part's two side axes the mirror plane stands across, per wing, once chosen.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Part, System.Runtime.CompilerServices.StrongBox<int>> AcrossY = new();

    /// <summary>
    /// Keeps the other wing of a two-fold pair the mirror image of this one in place and attitude too
    /// (Rhen, 2026-11-23), the way KSP's editor does it (EditorLogic.UpdateSymmetry, read in the
    /// Rhen's decompile, KSA_Modding/work/mirroring-research):
    ///
    ///   - one mirror plane for the craft, fixed to the ROOT part: it holds the root's long axis and
    ///     stands across one of its side axes (KSP: the root's own X is negated);
    ///   - the plane passes through the first ancestor that is not itself a symmetry copy
    ///     (FirstNonSymmetricalParentFrom), so wings on a centreline fuselage mirror about it;
    ///   - the copy's position is the reflection of the original's, and its axes are the reflections
    ///     of the original's, with one of its own axes flipped to keep it a proper rotation. KSP then
    ///     flips the model along that axis (Part.SetMirror, a negative scale); here that is the wing's
    ///     Mirrored bit, which reflects the mesh along the part's Z.
    ///
    /// KSA's symmetry only turns the copy half a turn about the parent's +X. KSA also has no fixed
    /// "side" axis: its root's long axis is +X and either Y or Z may be the side. The first time a
    /// pair is seen the side the wing is further out along is taken, and kept (no flipping while the
    /// wing is moved); the window's button swaps it.
    /// </summary>
    private static void MirrorPair(Part wing)
    {
        // A part hung on one that is not itself a copy, in one symmetry layer: its group is laid out by the mirror
        // buttons by the part (MirrorSets, owner 2026-12-08). What follows is the nested case, a part on a copy.
        if (MirrorSets.Simple(wing)) { MirrorSets.Arrange(wing); return; }
        if (wing.SymmetryLink is not { } link || wing.TreeParent is null || wing.Grabbed || wing.Tree?.Root is not { } root) return;
        // Which of its symmetry layers the wing is in, and where in it: the partner in another layer is the one at the
        // same place in its own (the game clones a layer's parts in order: KSA VehicleEditor.HandleInheritMirror).
        int ownLayer = -1, ownIndex = -1;
        for (int l = 0; l < link.Symmetries.Count && ownLayer < 0; l++)
        {
            int at = link.Symmetries[l].Parts.IndexOf(wing);
            if (at >= 0) { ownLayer = l; ownIndex = at; }
        }
        for (int l = 0; l < link.Symmetries.Count; l++)
        {
            Part.SymmetryData sym = link.Symmetries[l];
            if (sym.Order != 2) continue;
            foreach (Part other in sym.Parts)
            {
                if (ReferenceEquals(other, wing) || other.IsSubPart || other.Template.Id != wing.Template.Id) continue;
                // Nested symmetry: a part attached with symmetry on to a part that is itself one of a mirrored pair (a fin
                // on one of two tailplanes) comes as four, in two layers: a pair on that parent, turned half a turn about
                // it, and their copies on the parent's twin. Only the copy at the same place in the twin's layer is this
                // wing's mirror image. Every part of every layer used to be put there, so three of the four stood in one
                // spot, flying as three fins on one side and one on the other (2026-12-07: 12 of Rhen's craft, and
                // 17 of 26 uncommanded rolls the flight recorder had caught). The pair on the one parent is left where
                // the game put it: what the editor shows is then what the craft has.
                bool sameParent = ReferenceEquals(other.TreeParent, wing.TreeParent);
                if (sameParent && wing.TreeParent.SymmetryLink is not null) continue;
                if (!sameParent && l != ownLayer && ownLayer >= 0 && sym.Parts.Count == link.Symmetries[ownLayer].Parts.Count && sym.Parts.IndexOf(other) != ownIndex) continue;
                // The plane's anchor: the first ancestor that is not a symmetry copy.
                Part anchorPart = wing.TreeParent;
                while (anchorPart.SymmetryLink is not null && anchorPart.TreeParent is { } up) anchorPart = up;
                // A full part's place and rotation are kept in the craft's frame (Part.PositionVehicleAsmb
                // returns PositionParentAsmb for anything that is not a sub-part), so no parent frame comes into it.
                double3 anchor = anchorPart.PositionParentAsmb;
                // The plane stands across one of the BUILDING's axes, not the root part's (owner,
                // 2026-11-23: turning the capsule turned the mirror with it). First seen, it is the
                // building axis the wing is further out along, of the two that are not the long axis
                // of the part the wings hang from; the window's button steps through all three.
                if (!AcrossY.TryGetValue(wing, out var side))
                {
                    int guess = GuessAxis(wing, anchorPart);
                    // But first what the pair itself says. The choice is not in the craft file, and a
                    // craft loaded from one comes with its pair already standing as mirror images across
                    // the plane they were built on: if the other part is where one of the three planes
                    // would put it, that is the plane. Without this the guess above was made afresh on
                    // every load, and where the player had picked another plane with the button the
                    // copy was thrown across to the wrong side (Rhen, 2026-11-25: "symetry on the
                    // wings don't tend to save"; his tail planes, mounted further up the engine than
                    // out from it, were mirrored top to bottom on loading).
                    int kept = -1;
                    double least = 0.05;
                    for (int axis = 0; axis < 3; axis++)
                    {
                        double off = MirrorError(wing, other, anchor, 1 << axis);
                        if (off < least) { least = off; kept = axis; }
                    }
                    side = new(kept >= 0 ? kept : guess);
                    if (kept >= 0 && kept != guess) Log.Info($"mirror plane of a {wing.Template.Id} pair read from where the pair stands: across {"XYZ"[kept]}, not the guess {"XYZ"[guess]}");
                    AcrossY.Add(wing, side);
                }
                AcrossY.Remove(other);
                AcrossY.Add(other, side);
                MirrorOne(wing, other, anchor, 1 << side.Value);
            }
        }
    }

    /// <summary>
    /// Puts <paramref name="dst"/> where a mirror in the plane through <paramref name="anchor"/> with
    /// normal <paramref name="n"/> shows <paramref name="src"/>, then does the same for everything
    /// attached to it (KSP's UpdateChildMirrorSymmetry: the same plane and anchor all the way down).
    /// A reflection alone is not a rotation, so one of the part's own axes is flipped as well: a wing's
    /// Z, which its Mirrored bit matches by reflecting the mesh; any other part's Y, its side axis,
    /// so a gear pod under a wing keeps its wheels down and still faces forward (it is turned, not
    /// reflected: its mesh cannot be).
    /// </summary>
    /// <summary>
    /// How far <paramref name="dst"/> stands from where MirrorOne would put it for this plane: metres between
    /// the two places, plus how far apart the two attitudes' X and Y axes point (a unit of that counted as
    /// a metre). Next to nothing for the plane a pair was built on.
    /// </summary>
    internal static double MirrorError(Part src, Part dst, double3 anchor, int axes)
    {
        double3 M(double3 v) => Reflect(v, axes);
        bool odd = Odd(axes);
        doubleQuat r = src.Asmb2ParentAsmb, have = dst.Asmb2ParentAsmb;
        double3 wantPos = anchor + M(src.PositionParentAsmb - anchor);
        double3 ex = M(double3.UnitX.Transform(r)), ey = M(double3.UnitY.Transform(r));
        if (odd && !(WingParts.Is(src) && WingParts.Is(dst))) ey = -ey;
        return (dst.PositionParentAsmb - wantPos).Length() + (double3.UnitX.Transform(have) - ex).Length() + (double3.UnitY.Transform(have) - ey).Length();
    }

    internal static void MirrorOne(Part src, Part dst, double3 anchor, int axes)
    {
        double3 M(double3 v) => Reflect(v, axes);
        // An odd number of mirrors is a reflection, so one of the part's own axes is flipped to keep it a turn;
        // an even number (two planes: a half turn about the line where they cross) is a turn already.
        bool odd = Odd(axes);
        bool wings = WingParts.Is(src) && WingParts.Is(dst);
        doubleQuat r = src.Asmb2ParentAsmb;
        double3 wantPos = anchor + M(src.PositionParentAsmb - anchor);
        double3 ex = M(double3.UnitX.Transform(r)), ey = M(double3.UnitY.Transform(r)), ez = M(double3.UnitZ.Transform(r));
        if (odd) { if (wings) ez = -ez; else ey = -ey; }
        doubleQuat q = FromAxes(ex, ey, ez);
        // Whichever way the library reads a quaternion, the one that sends X and Y where they must go.
        if ((double3.UnitX.Transform(q) - ex).Length() + (double3.UnitY.Transform(q) - ey).Length() > 1e-3) q = doubleQuat.Conjugate(q);
        if ((dst.PositionParentAsmb - wantPos).Length() > 1e-6) dst.PositionParentAsmb = wantPos;
        doubleQuat have = dst.Asmb2ParentAsmb;
        if ((double3.UnitX.Transform(have) - ex).Length() + (double3.UnitY.Transform(have) - ey).Length() > 1e-6) dst.Asmb2ParentAsmb = q;
        if (wings)
        {
            // The shape: the same, with the Mirrored bit the other way after an odd number of mirrors.
            var (mine, roles, shaped) = WingParts.Read(src);
            // (Also for a wing nobody has shaped yet: its copy still has to be the mirrored default,
            // or a pair fresh from the part list is two wings of the same hand.)
            _ = shaped;
            WingPanelShape want = mine with { Mirrored = mine.Mirrored ^ odd };
            if (WingParts.Shape(dst) != want)
            {
                WingParts.SetShape(dst, want, roles);
                WingParts.Refresh(dst);
            }
        }
        if (DuctParts.Is(src) && DuctParts.Is(dst))
        {
            // An intake's twin wears the mirror image of the leader's shape (DuctParts.Mirrored): turned as it now
            // is, the same shape would put both intakes on the same side of the craft. Two mirrors away it is a
            // turned copy, and wears the same shape.
            DuctShape mine = DuctParts.Read(src).Shape;
            DuctShape want = odd ? DuctParts.Mirrored(mine) : mine;
            if (DuctParts.Read(dst).Shape != want) DuctParts.SetShape(dst, want);
        }
        // Children, matched in order: KSA copies a part's whole subtree for its symmetry copy.
        var mine2 = src.TreeChildren.Where(c => !c.IsSubPart).ToList();
        var theirs = dst.TreeChildren.Where(c => !c.IsSubPart).ToList();
        for (int i = 0; i < Math.Min(mine2.Count, theirs.Count); i++)
            if (mine2[i].Template.Id == theirs[i].Template.Id) MirrorOne(mine2[i], theirs[i], anchor, axes);
    }

    /// <summary>The window's line for a wing in a pair: which side axis the mirror stands across, and the button that swaps it.</summary>
    private static readonly double3[] BuildingAxes = { double3.UnitX, double3.UnitY, double3.UnitZ };

    /// <summary>A vector mirrored across the building's axes named in <paramref name="axes"/> (1 X, 2 Y, 4 Z).</summary>
    internal static double3 Reflect(double3 v, int axes) =>
        new((axes & 1) != 0 ? -v.X : v.X, (axes & 2) != 0 ? -v.Y : v.Y, (axes & 4) != 0 ? -v.Z : v.Z);

    /// <summary>Whether an odd number of mirrors is named: the image is then the other hand.</summary>
    internal static bool Odd(int axes) => (System.Numerics.BitOperations.PopCount((uint)axes) & 1) == 1;

    /// <summary>
    /// The first guess at a pair's mirror plane: the building axis the part stands further out along, of the two
    /// that are not the long axis of the part it hangs from.
    /// </summary>
    internal static int GuessAxis(Part part, Part anchorPart)
    {
        double3 p = part.PositionParentAsmb - anchorPart.PositionParentAsmb;
        double3 along = double3.UnitX.Transform(anchorPart.Asmb2ParentAsmb);
        int longAxis = Math.Abs(along.X) >= Math.Abs(along.Y) && Math.Abs(along.X) >= Math.Abs(along.Z) ? 0 : Math.Abs(along.Y) >= Math.Abs(along.Z) ? 1 : 2;
        int a = (longAxis + 1) % 3, b = (longAxis + 2) % 3;
        return Math.Abs(double3.Dot(p, BuildingAxes[a])) >= Math.Abs(double3.Dot(p, BuildingAxes[b])) ? a : b;
    }

    private static void MirrorRow(Part wing)
    {
        // The mirror buttons by the part do this now (Rhen, 2026-12-08); the row stays for a part on a copy.
        if (MirrorSets.Simple(wing)) { Panel.Note("Mirror: the X, Y and Z buttons by the part turn each mirror on or off."); return; }
        if (!AcrossY.TryGetValue(wing, out var side)) return;
        ImGui.Text($"Mirror plane: across the building's {"XYZ"[side.Value]} axis");
        ImGui.SameLine();
        if (ImGui.Button("Next axis")) side.Value = (side.Value + 1) % 3;
    }

    /// <summary>The rotation that sends the X, Y and Z axes to three given right-handed unit vectors.</summary>
    private static doubleQuat FromAxes(double3 x, double3 y, double3 z)
    {
        double m00 = x.X, m10 = x.Y, m20 = x.Z, m01 = y.X, m11 = y.Y, m21 = y.Z, m02 = z.X, m12 = z.Y, m22 = z.Z;
        double trace = m00 + m11 + m22;
        if (trace > 0.0)
        {
            double s = Math.Sqrt(trace + 1.0) * 2.0;
            return new doubleQuat((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25 * s);
        }
        if (m00 > m11 && m00 > m22)
        {
            double s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2.0;
            return new doubleQuat(0.25 * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
        }
        if (m11 > m22)
        {
            double s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2.0;
            return new doubleQuat((m01 + m10) / s, 0.25 * s, (m12 + m21) / s, (m02 - m20) / s);
        }
        else
        {
            double s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2.0;
            return new doubleQuat((m02 + m20) / s, (m12 + m21) / s, 0.25 * s, (m10 - m01) / s);
        }
    }

    /// <summary>Skin, ribs and spar: 9 kg per m2 of planform at 12% thickness (SPEC 8, Airships' figure), scaled by thickness.</summary>
    public static double Mass(WingPanelShape s) => 9.0 * 0.5 * (s.RootChord + s.TipChord) * s.Span * (0.5 + 0.5 * s.Thickness / 0.12);

    /// <summary>The shape onto the wing and its symmetry copies, the way KSA's own scale tool reaches them.</summary>
    internal static void Apply(Part wing, WingPanelShape shape, int roles)
    {
        WingParts.SetShape(wing, shape, roles);
        WingParts.Refresh(wing);
        if (wing.SymmetryLink is { } link)
            foreach (Part.SymmetryData sym in link.Symmetries)
                foreach (Part other in sym.Parts)
                {
                    if (ReferenceEquals(other, wing) || !WingParts.Is(other)) continue;
                    // A mirror image is the other hand; round a fin ring every copy is the same. In a mirror set
                    // (MirrorSets) a copy two mirrors away is a turned copy, the same hand.
                    bool flip = MirrorSets.Flipped(wing, other) ?? sym.Order == 2;
                    WingPanelShape theirs = flip ? shape with { Mirrored = !shape.Mirrored } : shape;
                    WingParts.SetShape(other, theirs, roles);
                    WingParts.Refresh(other);
                }
        wing.Tree?.RefreshStaticMass();
    }
}
