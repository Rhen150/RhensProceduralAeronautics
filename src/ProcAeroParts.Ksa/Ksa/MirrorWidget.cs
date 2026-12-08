using System.Numerics;
using System.Runtime.CompilerServices;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Mirror sets: a part and its symmetry copies laid out as mirror images across one, two or three of the
/// building's axes (Rhen, 2026-12-08, after the canvas mock-up "Mirror toggles on the part": "make it part of the
/// parts as a spatial UI like the current wing widgets rather than something in the UI panel ... a mirror symbol
/// for each axis to activate or deactivate that axis"). Each axis turned on doubles the parts: X alone is a pair,
/// X and Z four, all three eight.
///
/// The copies are KSA's own symmetry copies. A button rebuilds the group from the part clicked: the other copies
/// are taken out of the symmetry group and deleted (KSA deletes all of a part's copies with it, Part.Disconnect,
/// so they leave the group first), then VehicleEditor.CreateRadialCopies makes 2, 4 or 8 again, as a placement
/// with the editor's symmetry would, and they are put where the mirrors show the part. So saving, staging,
/// deleting and the editor's own tools treat them as any symmetry group.
///
/// Which copy is which: each part keeps a set of mirrors (bits 1 X, 2 Y, 4 Z) that take the group's first part to
/// it. Mirrors across the building's axes commute and undo themselves, so the copy of part A that stands as part B
/// is A seen in the mirrors of both sets combined (XOR), whichever part of the group was clicked last. A group
/// nobody has set (a craft just loaded, a pair just placed) is read from where its parts stand: the mirror set that
/// puts every copy where it is. A pair that matches none is mirrored across the guessed axis, as before; a ring of
/// 3, 4, 6 or 8 that matches none is KSA's radial symmetry, and is left alone until a button is clicked.
///
/// The planes pass through the part the group hangs on, which must not itself be a copy: a part on one of a mirrored
/// pair (a fin on a tailplane) follows its parent's mirroring through WingPanelUi's nested-symmetry path instead.
/// </summary>
internal static class MirrorSets
{
    internal sealed class Set
    {
        /// <summary>The building axes mirrored across: 1 X, 2 Y, 4 Z.</summary>
        public int Axes;
        /// <summary>KSA's radial symmetry, not mirror images: left alone.</summary>
        public bool Radial;
        public List<Part> Members = new();
    }

    private static readonly ConditionalWeakTable<Part, Set> Sets = new();
    private static readonly ConditionalWeakTable<Part, StrongBox<int>> Combos = new();
    private static System.Reflection.MethodInfo? _createRadial;

    /// <summary>The kinds of part the mirror buttons work on: wings, gear, jet engines and air intakes.</summary>
    internal static bool Mirrorable(Part? p) => p is not null && !p.IsSubPart && !DuctParts.Is(p)
        && (WingParts.Is(p) || GearParts.Is(p) || JetParts.Is(p) || JetParts.IntakeArea(p) > 0.0);

    /// <summary>Hung on a part that is not itself a copy, in one symmetry layer or none: the buttons' case.</summary>
    internal static bool Simple(Part p) =>
        p.TreeParent is { } parent && parent.SymmetryLink is null && (p.SymmetryLink is not { } link || link.Symmetries.Count == 1);

    /// <summary>The part and its symmetry copies of the same kind, the part first.</summary>
    private static List<Part> Group(Part p)
    {
        var g = new List<Part> { p };
        if (p.SymmetryLink is { } link)
            foreach (Part.SymmetryData sd in link.Symmetries)
                foreach (Part o in sd.Parts)
                    if (!ReferenceEquals(o, p) && !o.IsSubPart && o.Template.Id == p.Template.Id && !g.Contains(o)) g.Add(o);
        return g;
    }

    private static int Combo(Part p) => Combos.TryGetValue(p, out var b) ? b.Value : 0;
    private static void SetCombo(Part p, int c) => Combos.AddOrUpdate(p, new StrongBox<int>(c));

    /// <summary>Every subset of the axes named, 0 first.</summary>
    private static int[] Subsets(int axes)
    {
        var list = new List<int>();
        for (int m = 0; m < 8; m++) if ((m & ~axes) == 0) list.Add(m);
        return list.ToArray();
    }

    /// <summary>The part's mirror set, read from where the group stands if it has none yet (or the group changed).</summary>
    internal static Set SetOf(Part part)
    {
        List<Part> g = Group(part);
        if (Sets.TryGetValue(part, out Set? s) && s.Members.Count == g.Count && g.All(m => s.Members.Contains(m))) return s;
        s = Detect(part, g);
        foreach (Part m in g) Sets.AddOrUpdate(m, s);
        return s;
    }

    private static Set Detect(Part part, List<Part> g)
    {
        var s = new Set { Members = g };
        SetCombo(part, 0);
        int n = g.Count;
        if (n == 1 || part.TreeParent is not { } parent) return s;
        double3 anchor = parent.PositionParentAsmb;
        double best = 0.05;
        int bestAxes = -1;
        int[]? bestCombo = null;
        for (int axes = 1; axes < 8; axes++)
        {
            if (1 << BitOperations.PopCount((uint)axes) != n) continue;
            int[] subsets = Subsets(axes), combo = new int[n];
            var used = new bool[n];
            double worst = 0.0;
            for (int i = 1; i < n; i++)
            {
                double least = double.MaxValue;
                int pick = -1;
                for (int k = 1; k < n; k++)
                {
                    if (used[k]) continue;
                    double e = WingPanelUi.MirrorError(part, g[i], anchor, subsets[k]);
                    if (e < least) { least = e; pick = k; }
                }
                if (pick < 0) { worst = double.MaxValue; break; }
                used[pick] = true;
                combo[i] = subsets[pick];
                worst = Math.Max(worst, least);
            }
            if (worst < best) { best = worst; bestAxes = axes; bestCombo = combo; }
        }
        if (bestAxes < 0 && n == 2)
        {
            // a pair fresh from the editor's symmetry 2: mirrored across the guessed axis, as pairs always were
            bestAxes = 1 << WingPanelUi.GuessAxis(part, parent);
            bestCombo = new[] { 0, bestAxes };
        }
        if (bestAxes < 0 || bestCombo is null) { s.Radial = true; return s; }
        s.Axes = bestAxes;
        for (int i = 1; i < n; i++) SetCombo(g[i], bestCombo[i]);
        Log.Info($"mirror set of {n} {part.Template.Id} read: across {AxesText(bestAxes)}");
        return s;
    }

    internal static string AxesText(int axes) =>
        axes == 0 ? "none" : string.Join(" and ", new[] { "X", "Y", "Z" }.Where((_, i) => (axes & (1 << i)) != 0));

    /// <summary>Puts every copy where the mirrors show this part (each frame, while it is the one picked).</summary>
    internal static void Arrange(Part part)
    {
        if (part.Grabbed || part.TreeParent is not { } parent) return;
        Set s = SetOf(part);
        if (s.Radial || s.Members.Count < 2) return;
        int mine = Combo(part);
        double3 anchor = parent.PositionParentAsmb;
        foreach (Part m in s.Members)
            if (!ReferenceEquals(m, part) && m.Tree is not null) WingPanelUi.MirrorOne(part, m, anchor, Combo(m) ^ mine);
    }

    /// <summary>Whether <paramref name="other"/> is the other hand of <paramref name="part"/>; null outside a mirror set.</summary>
    internal static bool? Flipped(Part part, Part other)
    {
        if (!Sets.TryGetValue(part, out Set? s) || s.Radial || !Sets.TryGetValue(other, out Set? t) || !ReferenceEquals(s, t)) return null;
        return WingPanelUi.Odd(Combo(part) ^ Combo(other));
    }

    /// <summary>Turns one mirror (1 X, 2 Y, 4 Z) on or off for the part's group, rebuilding its copies.</summary>
    internal static void Toggle(Part part, int axis)
    {
        Set s = SetOf(part);
        int axes = s.Radial ? axis : s.Axes ^ axis;
        Rebuild(part, axes);
    }

    private static IEnumerable<Part> Subtree(Part p)
    {
        yield return p;
        foreach (Part c in p.TreeChildren.ToList())
            foreach (Part q in Subtree(c)) yield return q;
    }

    private static void Rebuild(Part part, int axes)
    {
        if (Program.Editor is not { } editor || part.TreeParent is not { } parent || part.Tree is not { } tree) return;
        _createRadial ??= HarmonyLib.AccessTools.Method(typeof(VehicleEditor), "CreateRadialCopies");
        if (_createRadial is null) { Log.Error("mirror: the editor's CreateRadialCopies was not found"); return; }
        VehicleEditor.SyncHistoryBeforeEditFor(tree);
        List<Part> old = Group(part);
        // Out of every symmetry group first, children too: deleting a part that still has copies deletes them all,
        // this part with them.
        var gone = new HashSet<Part>();
        for (int i = 1; i < old.Count; i++)
            foreach (Part q in Subtree(old[i])) { q.RemoveFromSymmetryGroups(); gone.Add(q); }
        foreach (Part q in Subtree(part))
        {
            if (q.SymmetryLink is not { } link) continue;
            link.Symmetries.RemoveAll(sd => sd.Parts is null || sd.Parts.Count <= 1);
            if (link.Symmetries.Count == 0) q.SymmetryLink = null;
        }
        if (editor.Highlighted is { } h && gone.Contains(h)) editor.Highlighted = null;
        if (editor.Selected is { } sel && gone.Contains(sel)) editor.Selected = null;
        if (WingPanelUi.Focus is { } f && gone.Contains(f)) WingPanelUi.Focus = part;
        for (int i = 1; i < old.Count; i++) editor.DeletePart(old[i]);

        int count = 1 << BitOperations.PopCount((uint)axes);
        if (count > 1)
        {
            tree.BeginBulkChange();
            try { _createRadial.Invoke(null, new object[] { part, parent, count }); }
            finally { tree.EndBulkChange(); }
        }
        // the clicked part is the set's first; its copies take the other mirror combinations in the order made
        List<Part> g = Group(part);
        var s = new Set { Axes = axes, Members = g };
        int[] subsets = Subsets(axes);
        for (int i = 0; i < g.Count; i++) { Sets.AddOrUpdate(g[i], s); SetCombo(g[i], i < subsets.Length ? subsets[i] : 0); }
        if (g.Count != count) Log.Error($"mirror: wanted {count} parts, the group has {g.Count}");
        Arrange(part);
        tree.RefreshStaticMass();
        editor.IsChangeStartOrEnd = true;
        editor.MarkHistoryStep(count > old.Count ? EditorHistoryAction.AddPart : EditorHistoryAction.DeletePart);
        Log.Info($"mirror set of {part.Template.Id}: across {AxesText(axes)}, {g.Count} parts (was {old.Count})");
    }
}

/// <summary>
/// The mirror buttons on the part (Rhen, 2026-12-08): one per building axis, by the wing, gear leg, jet engine or
/// intake last picked up or clicked in the editor. Each is two boxes split by a line; the line lies along that
/// axis's mirror plane, so the button turns with the craft on screen. Colour on: that mirror is on. A click turns it
/// on or off (MirrorSets.Toggle); the pointer on the buttons shows the planes through the part it hangs on.
/// The mouse is taken the way WingHandles takes it: while the pointer is on a button ImGui is asked to want it.
/// </summary>
internal static class MirrorWidget
{
    public static bool On = true;
    /// <summary>The pointer is on a button: a click here is the button's.</summary>
    public static bool Busy { get; private set; }

    private static WeakReference<Part>? _part;
    private static Part? _focusWas;
    private static int _hover = -1;
    private static bool _failed;

    private static readonly Rgb[] Cols = { new(0xe5, 0x53, 0x4b), new(0x57, 0xab, 0x5a), new(0x53, 0x9b, 0xf5) };
    private static readonly Rgb Grey = new(0x8a, 0x93, 0xa0), Edge = new(0x3a, 0x43, 0x50), White = new(0xff, 0xff, 0xff);
    private static readonly string[] Names = { "X", "Y", "Z" };
    private static readonly HudPen Pen = new() { Hair = 1.5f, TextScale = 1.0f };
    private const float Half = 18f;      // px: half a button's side
    private const float Step = 44f;      // px: from one button's centre to the next
    private const float Below = 64f;     // px: from the part's origin down to the buttons' centres

    public static void Draw()
    {
        Busy = false;
        try { Frame(); }
        catch (Exception e)
        {
            _hover = -1;
            if (!_failed) { _failed = true; Log.Error($"mirror buttons: {e}"); }
        }
    }

    /// <summary>The part the buttons are for: the last mirrorable part picked up or clicked, or picked in the outliner.</summary>
    private static Part? Picked(VehicleEditor editor)
    {
        Part? under = editor.Highlighted;
        if (under is { IsSubPart: true }) under = under.PartParent;
        bool click = ImGui.IsMouseClicked(ImGuiMouseButton.Left) && _hover < 0 && !ImGui.GetIO().WantCaptureMouse;
        if (under is not null && MirrorSets.Mirrorable(under) && (under.Grabbed || click)) _part = new WeakReference<Part>(under);
        else if (click) _part = null; // a click on anything else puts the buttons away
        if (WingPanelUi.Focus is { } f && !ReferenceEquals(f, _focusWas))
        {
            _focusWas = f;
            if (MirrorSets.Mirrorable(f)) _part = new WeakReference<Part>(f);
        }
        if (_part is null || !_part.TryGetTarget(out Part? p)) return null;
        return ReferenceEquals(p.Tree, editor.EditingSpace?.Parts) ? p : null;
    }

    private static void Frame()
    {
        if (!On || Program.Editor is not { } editor || editor.EditingSpace?.Parts is null) { _hover = -1; return; }
        if (Picked(editor) is not { } part || part.Grabbed || !MirrorSets.Simple(part) || part.TreeParent is not { } parent) { _hover = -1; return; }
        MirrorSets.Set set = MirrorSets.SetOf(part);
        int axes = set.Radial ? 0 : set.Axes;

        IGameViewport viewport = Program.MainViewport;
        Camera camera = viewport.GetCamera();
        double4x4 toEgo = editor.EditingSpace.GetMatrixAsmb2Ego(camera);
        float2 origin = viewport.Position;
        Vector2 Screen(double3 asmb)
        {
            float2 p = origin + camera.EgoToScreen(asmb.Transform(toEgo));
            return new Vector2(p.X, p.Y);
        }
        static bool Ok(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

        double3 at3 = part.PositionVehicleAsmb;
        Vector2 at = Screen(at3);
        if (!Ok(at)) { _hover = -1; return; }
        var centres = new Vector2[3];
        for (int i = 0; i < 3; i++) centres[i] = at + new Vector2((i - 1) * Step, Below);

        // which button the pointer is on, and a click on it
        float2 mp = ImGui.GetMousePos();
        var mouse = new Vector2(mp.X, mp.Y);
        _hover = -1;
        if (!Panel.Over && !WingHandles.Busy)
            for (int i = 0; i < 3; i++)
                if (MathF.Abs(mouse.X - centres[i].X) <= Half + 2f && MathF.Abs(mouse.Y - centres[i].Y) <= Half + 2f) _hover = i;
        if (_hover >= 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            MirrorSets.Toggle(part, 1 << _hover);
            set = MirrorSets.SetOf(part);
            axes = set.Radial ? 0 : set.Axes;
        }
        Busy = _hover >= 0;
        if (Busy) ImGui.SetNextFrameWantCaptureMouse(wantCaptureMouse: true);

        Pen.Begin(ImGuiHelper.GetMainOverlayDrawList());
        // the pointer on the buttons: the mirror planes through the part the group hangs on
        if (_hover >= 0)
        {
            double3 anchor = parent.PositionVehicleAsmb;
            double reach = Math.Max(2.0, 1.3 * (at3 - anchor).Length() + 1.0);
            for (int i = 0; i < 3; i++)
            {
                bool on = (axes & (1 << i)) != 0;
                if (!on && i != _hover) continue;
                double3 e1 = Axis((i + 1) % 3) * reach, e2 = Axis((i + 2) % 3) * reach;
                Vector2[] q = { Screen(anchor + e1 + e2), Screen(anchor + e1 - e2), Screen(anchor - e1 - e2), Screen(anchor - e1 + e2) };
                if (!q.All(Ok)) continue;
                float a = i == _hover ? 1f : 0.5f;
                Pen.Fill(q, Cols[i], 0.14f * a);
                for (int k = 0; k < 4; k++) Pen.Line(q[k], q[(k + 1) % 4], Cols[i], 0.8f * a, 1.5f);
            }
        }
        // a line from the part to its buttons, then the buttons
        Pen.Line(at, centres[1] - new Vector2(0f, Half), White, 0.5f, 1f);
        Pen.Dl.AddCircleFilled(new float2(at.X, at.Y), 3.5f, White.A(0.8f));
        for (int i = 0; i < 3; i++)
        {
            bool on = (axes & (1 << i)) != 0, hot = i == _hover;
            Vector2 c = centres[i];
            Pen.RectFilled(c - new Vector2(Half), c + new Vector2(Half), HudPen.Shadow, 0.88f, 8f);
            Pen.Dl.AddRect(new float2(c.X - Half, c.Y - Half), new float2(c.X + Half, c.Y + Half), (on ? Cols[i] : hot ? Grey : Edge).A(1f), 8f, ImDrawFlags.None, hot ? 2.5f : 1.5f);
            // the boxes lie either side of the mirror plane: along the axis as it runs on screen here
            Vector2 d = Screen(at3 + Axis(i)) - at;
            Vector2 u = Ok(d) && d.Length() > 4f ? Vector2.Normalize(d) : i == 1 ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
            Glyph(c, u, on ? Cols[i] : Grey, on);
            Pen.Text(c + new Vector2(0f, Half + 9f), Names[i], on ? White : Grey, 1f, 12f, 0.5f);
        }
        if (_hover >= 0)
        {
            bool on = (axes & (1 << _hover)) != 0;
            int after = on ? axes & ~(1 << _hover) : axes | (1 << _hover);
            string text = $"Mirror across {Names[_hover]}: {(on ? "on" : "off")}. Click for {1 << BitOperations.PopCount((uint)after)} parts.";
            if (set.Radial) text = $"Radial symmetry now. Click to mirror across {Names[_hover]} instead (2 parts).";
            Vector2 tp = mouse + new Vector2(18f, -18f);
            float w = Pen.TextWidth(text, 14f);
            Pen.RectFilled(tp - new Vector2(6f, 11f), tp + new Vector2(w + 6f, 11f), HudPen.Shadow, 0.85f);
            Pen.Text(tp, text, White, 1f, 14f);
        }
    }

    private static double3 Axis(int i) => i == 0 ? double3.UnitX : i == 1 ? double3.UnitY : double3.UnitZ;

    /// <summary>Two boxes either side of a split line; <paramref name="u"/> runs from one box to the other.</summary>
    private static void Glyph(Vector2 c, Vector2 u, Rgb col, bool on)
    {
        Vector2 v = new(-u.Y, u.X);
        Vector2[] Box(Vector2 m) => new[] { m + u * 4.5f + v * 7f, m + u * 4.5f - v * 7f, m - u * 4.5f - v * 7f, m - u * 4.5f + v * 7f };
        Vector2[] a = Box(c - u * 7.5f), b = Box(c + u * 7.5f);
        Pen.Fill(a, col, on ? 1f : 0.35f);
        if (on) Pen.Fill(b, col, 0.4f);
        for (int k = 0; k < 4; k++)
        {
            Pen.Line(a[k], a[(k + 1) % 4], col, 1f, 1.5f);
            Pen.Line(b[k], b[(k + 1) % 4], col, on ? 1f : 0.6f, on ? 1.5f : 1f);
        }
        Pen.Line(c - v * 12f, c + v * 12f, on ? White : col, 1f, 1.6f);
    }
}
