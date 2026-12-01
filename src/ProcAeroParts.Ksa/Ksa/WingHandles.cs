using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;
using ProcAeroParts.Geometry;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Handles on the wing itself in the editor (owner, 2026-11-29, after the browser mockup "Wing handles in 3D":
/// "can you try making this in KSA?"). Each handle is a dot on the wing the window is open for, with arrows
/// that show the way it moves; dragging it changes the same shape the window's sliders change, through the
/// same Apply, so the window, the symmetry copies and the saved craft all follow.
///
/// How a drag is worked out. Every handle is a point of the wing as a function of the shape (At), and one or
/// two of the shape's numbers it moves (Params). Each frame the point is projected to the screen with each
/// number nudged, which gives how many pixels the dot moves per unit of that number. The pointer's movement is
/// then shared out between the numbers (one: along its arrow; two: the 2 x 2 solve). Nothing is written per
/// handle about which way is "out" or "aft", so it holds for any dihedral, twist, sweep and for a mirrored wing.
/// The arrows are drawn the same way: the dot's true path as its number goes a little up and down, so a turn
/// (twist, surface travel) draws curved and a slide draws straight. An arrow stops at the slider's limit.
///
/// The mouse. KSA gives a click to the editor unless Dear ImGui wants the mouse (Program.OnMouseButton). While
/// the pointer is on a handle, or one is held, this asks ImGui to want it next frame, so the editor neither
/// picks up the wing nor turns the camera. WingPanelUi does not take the click as choosing a wing either (Busy).
/// Shift: a quarter of the movement, for fine steps.
/// </summary>
internal static class WingHandles
{
    /// <summary>The pointer is on a handle, or one is held: a click here is the handle's.</summary>
    public static bool Busy { get; private set; }

    /// <summary>Shown or not; the wing window has the switch.</summary>
    public static bool On = true;

    private enum Group { Shape, Surface, Foil }

    /// <param name="Show">The window's figure is the number times this (a share of 0.4 shows as 40 %).</param>
    private sealed record Param(string Name, string Unit, double Min, double Max, double Show, string Fmt,
        Func<WingPanelShape, double> Get, Func<WingPanelShape, double, WingPanelShape> Set);

    private sealed record Handle(string Name, Group Group, bool NeedsSurface, Func<WingPanelShape, Vector3> At, Param[] Params);

    // The window's limits (WingPanelUi.Body), so a handle goes no further than its slider.
    private static readonly Param Span = new("Span", "m", WingPanelShape.MinSpan, 30.0, 1.0, "F2", s => s.Span, (s, v) => s with { Span = v });
    private static readonly Param Sweep = new("Sweep", "deg", WingPanelShape.MinSweepDeg, WingPanelShape.MaxSweepDeg, 1.0, "F1", s => s.SweepDeg, (s, v) => s with { SweepDeg = v });
    private static readonly Param Root = new("Root chord", "m", WingPanelShape.MinChord, 15.0, 1.0, "F2", s => s.RootChord, (s, v) => s with { RootChord = v });
    private static readonly Param Tip = new("Tip chord", "% of root", 0.02, 1.0, 100.0, "F0", s => s.TipShare, (s, v) => s with { TipShare = v });
    private static readonly Param Dihedral = new("Dihedral", "deg", WingPanelShape.MinDihedralDeg, WingPanelShape.MaxDihedralDeg, 1.0, "F1", s => s.DihedralDeg, (s, v) => s with { DihedralDeg = v });
    private static readonly Param Twist = new("Twist", "deg nose down", WingPanelShape.MinTwistDeg, WingPanelShape.MaxTwistDeg, 1.0, "F1", s => s.TwistDeg, (s, v) => s with { TwistDeg = v });
    private static readonly Param Thick = new("Thickness", "%", WingPanelShape.MinThickness, WingPanelShape.MaxThickness, 100.0, "F1", s => s.Thickness, (s, v) => s with { Thickness = v });
    private static readonly Param Camber = new("Camber", "%", 0.0, WingPanelShape.MaxCamber, 100.0, "F0", s => s.Camber, (s, v) => s with { Camber = v });
    private static readonly Param CamberAt = new("Camber at", "tenths", WingPanelShape.MinCamberPos, WingPanelShape.MaxCamberPos, 10.0, "F0", s => s.CamberPos, (s, v) => s with { CamberPos = v });
    private static readonly Param Inner = new("Surface from", "% of span", 0.0, 0.95, 100.0, "F0", s => s.SurfaceInner, (s, v) => s with { SurfaceInner = v });
    private static readonly Param Outer = new("Surface to", "% of span", 0.05, 1.0, 100.0, "F0", s => s.SurfaceOuter, (s, v) => s with { SurfaceOuter = v });
    private static readonly Param Share = new("Surface chord", "% of chord", WingPanelShape.MinSurfaceShare, WingPanelShape.MaxSurfaceShare, 100.0, "F0", s => s.SurfaceChordShare, (s, v) => s with { SurfaceChordShare = v });
    private static readonly Param Travel = new("Surface travel", "deg", 0.0, WingPanelShape.MaxSurfaceDeflectionDeg, 1.0, "F1", s => s.SurfaceMaxDeflectionDeg, (s, v) => s with { SurfaceMaxDeflectionDeg = v });

    /// <summary>A point of the wing in the part's frame: span share, chord share from the leading edge, height in chords.</summary>
    private static Vector3 P(WingPanelShape s, double eta, double xc, double zc) => Vector3.Transform(s.Place(eta, xc, zc), s.Finish());

    // NACA four-digit section, chord 1: the mean line and the half thickness at x.
    private static double Mean(WingPanelShape s, double x)
    {
        double m = s.Camber, p = s.CamberPos;
        if (m <= 0.0) return 0.0;
        return x < p ? m / (p * p) * (2.0 * p * x - x * x) : m / ((1.0 - p) * (1.0 - p)) * (1.0 - 2.0 * p + 2.0 * p * x - x * x);
    }
    private static double Half(WingPanelShape s, double x) =>
        5.0 * s.Thickness * (0.2969 * Math.Sqrt(x) - 0.1260 * x - 0.3516 * x * x + 0.2843 * x * x * x - 0.1015 * x * x * x * x);
    private static double Upper(WingPanelShape s, double x) => Mean(s, x) + Half(s, x);
    private static double SurfaceMid(WingPanelShape s) => 0.5 * (s.SurfaceInner + s.SurfaceOuter);

    private static readonly Handle[] Handles =
    {
        // the planform: the tip's leading edge sets span and sweep together, the trailing edges the two chords
        new("tip leading edge", Group.Shape, false, s => P(s, 1.0, 0.0, 0.0), new[] { Span, Sweep }),
        new("root trailing edge", Group.Shape, false, s => P(s, 0.0, 1.0, 0.0), new[] { Root }),
        new("tip trailing edge", Group.Shape, false, s => P(s, 1.0, 1.0, 0.0), new[] { Tip }),
        new("dihedral", Group.Shape, false, s => P(s, 1.0, 0.5, Upper(s, 0.5)), new[] { Dihedral }),
        // twist: a whisker ahead of the tip's nose, on its chord line, so it swings visibly about the quarter chord
        new("twist", Group.Foil, false, s => P(s, 1.0, -0.4, 0.0), new[] { Twist }),
        // the airfoil, on the section half way out: thickness on its top at 30 % chord, camber at its highest point
        new("thickness", Group.Foil, false, s => P(s, 0.5, 0.3, Upper(s, 0.3)), new[] { Thick }),
        new("camber", Group.Foil, false, s => P(s, 0.5, s.CamberPos, s.Camber), new[] { Camber, CamberAt }),
        // the built-in surface: its two ends, its hinge line, and how far it swings (drawn swung down)
        new("surface inner end", Group.Surface, true, s => P(s, s.SurfaceInner, 1.0 - 0.5 * s.SurfaceChordShare, 0.0), new[] { Inner }),
        new("surface outer end", Group.Surface, true, s => P(s, s.SurfaceOuter, 1.0 - 0.5 * s.SurfaceChordShare, 0.0), new[] { Outer }),
        new("surface hinge", Group.Surface, true, s => P(s, SurfaceMid(s), 1.0 - s.SurfaceChordShare, Upper(s, 1.0 - s.SurfaceChordShare)), new[] { Share }),
        new("surface travel", Group.Surface, true, s =>
        {
            double hx = 1.0 - s.SurfaceChordShare, d = s.SurfaceMaxDeflectionDeg * Math.PI / 180.0;
            return P(s, SurfaceMid(s), hx + s.SurfaceChordShare * Math.Cos(d), Mean(s, hx) - s.SurfaceChordShare * Math.Sin(d));
        }, new[] { Travel }),
    };

    private static readonly Rgb ShapeCol = new(0xf0, 0xa6, 0x40), SurfCol = new(0x4f, 0xc7, 0xd6), FoilCol = new(0xb7, 0x9c, 0xf2), White = new(0xff, 0xff, 0xff);
    private static Rgb Colour(Group g) => g == Group.Shape ? ShapeCol : g == Group.Surface ? SurfCol : FoilCol;

    private static readonly HudPen Pen = new() { Hair = 2f, TextScale = 1.0f };
    private const float Reach = 16f;          // px: how near the pointer must be to take a handle
    private const float ArrowPx = 34f;        // px: how far each arrow reaches from its dot

    private static int _held = -1;
    private static double[] _raw = Array.Empty<double>();
    private static Vector2 _last;
    private static Part? _heldWing;
    private static bool _failed;

    /// <summary>Once a frame, after the wing window (which says which wing is being worked on).</summary>
    public static void Draw()
    {
        Busy = false;
        try { Frame(); }
        catch (Exception e)
        {
            _held = -1;
            if (!_failed) { _failed = true; Log.Error($"wing handles: {e}"); }
        }
    }

    private static void Frame()
    {
        if (!On || Program.Editor is not { } editor || WingPanelUi.Wing is not { } wing || wing.Grabbed || editor.EditingSpace?.Parts is null)
        { _held = -1; return; }
        if (_held >= 0 && !ReferenceEquals(wing, _heldWing)) _held = -1;
        IGameViewport viewport = Program.MainViewport;
        Camera camera = viewport.GetCamera();
        double4x4 toEgo = editor.EditingSpace.GetMatrixAsmb2Ego(camera);
        float2 origin = viewport.Position;
        double3 at = wing.PositionVehicleAsmb;
        doubleQuat turn = wing.Asmb2VehicleAsmb;
        Vector2 Screen(Vector3 local)
        {
            double3 v = (new double3(local.X, local.Y, local.Z).Transform(turn) + at).Transform(toEgo);
            float2 p = origin + camera.EgoToScreen(v);
            return new Vector2(p.X, p.Y);
        }

        var (shape, roles, _) = WingParts.Read(wing);
        WingPanelShape now = shape;
        if (_held >= 0) for (int k = 0; k < Handles[_held].Params.Length; k++) now = Handles[_held].Params[k].Set(now, _raw[k]);

        // where every handle is, and which one the pointer is on
        float2 mp = ImGui.GetMousePos();
        var mouse = new Vector2(mp.X, mp.Y);
        var dots = new Vector2[Handles.Length];
        int hover = -1;
        float best = Reach;
        for (int i = 0; i < Handles.Length; i++)
        {
            dots[i] = new Vector2(float.NaN);
            if (Handles[i].NeedsSurface && !shape.HasSurface) continue;
            Vector2 d = Screen(Handles[i].At(now));
            if (!float.IsFinite(d.X) || !float.IsFinite(d.Y)) continue;
            dots[i] = d;
            float dist = Vector2.Distance(d, mouse);
            if (_held < 0 && !Panel.Over && dist < best) { best = dist; hover = i; }
        }

        // a press on a handle takes it; letting go puts it down
        if (_held < 0 && hover >= 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _held = hover;
            _heldWing = wing;
            _raw = Handles[hover].Params.Select(p => p.Get(shape)).ToArray();
            _last = mouse;
        }
        else if (_held >= 0 && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) _held = -1;

        if (_held >= 0)
        {
            Handle h = Handles[_held];
            Vector2 move = mouse - _last;
            _last = mouse;
            if (ImGui.GetIO().KeyShift) move *= 0.25f;
            if (move.LengthSquared() > 0f)
            {
                Vector2[] g = h.Params.Select(p => Rate(Screen, h, now, p)).ToArray();
                double[] step = new double[g.Length];
                if (g.Length == 1) { float gg = Vector2.Dot(g[0], g[0]); if (gg > 1e-6f) step[0] = Vector2.Dot(move, g[0]) / gg; }
                else
                {
                    double det = (double)g[0].X * g[1].Y - (double)g[1].X * g[0].Y;
                    if (Math.Abs(det) > 1e-3 * g[0].Length() * g[1].Length())
                    {
                        step[0] = (move.X * g[1].Y - g[1].X * move.Y) / det;
                        step[1] = (g[0].X * move.Y - move.X * g[0].Y) / det;
                    }
                    else for (int k = 0; k < 2; k++) { float gg = Vector2.Dot(g[k], g[k]); if (gg > 1e-6f) step[k] = Vector2.Dot(move, g[k]) / gg; }
                }
                for (int k = 0; k < step.Length; k++) _raw[k] = Math.Clamp(_raw[k] + step[k], h.Params[k].Min, h.Params[k].Max);
                WingPanelShape next = shape;
                for (int k = 0; k < step.Length; k++) next = h.Params[k].Set(next, _raw[k]);
                // the window's rule: the surface at least 6 % of the span wide
                if (ReferenceEquals(h.Params[0], Inner)) next = next with { SurfaceInner = Math.Min(next.SurfaceInner, next.SurfaceOuter - 0.06) };
                if (ReferenceEquals(h.Params[0], Outer)) next = next with { SurfaceOuter = Math.Max(next.SurfaceOuter, next.SurfaceInner + 0.06) };
                WingPanelShape snapped = WingCodec.Snap(next.Clamped(), roles);
                if (snapped != shape) WingPanelUi.Apply(wing, snapped, roles);
                now = next;
            }
        }

        Busy = hover >= 0 || _held >= 0;
        if (Busy) ImGui.SetNextFrameWantCaptureMouse(wantCaptureMouse: true);

        // the drawing: arrows along each handle's path, then its dot, then the figures by the pointer
        Pen.Begin(ImGuiHelper.GetMainOverlayDrawList());
        for (int i = 0; i < Handles.Length; i++)
        {
            if (!float.IsFinite(dots[i].X)) continue;
            Handle h = Handles[i];
            bool hot = i == hover || i == _held;
            Rgb col = Colour(h.Group);
            float alpha = _held >= 0 && !hot ? 0.35f : 1f;
            if (ReferenceEquals(h.Params[0], Twist)) Pen.Line(Screen(P(now, 1.0, 0.0, 0.0)), dots[i], col, 0.6f * alpha, 1f);
            if (ReferenceEquals(h.Params[0], Travel)) Pen.Line(Screen(P(now, SurfaceMid(now), 1.0 - now.SurfaceChordShare, Mean(now, 1.0 - now.SurfaceChordShare))), dots[i], col, 0.6f * alpha, 1f);
            foreach (Param p in h.Params) Arrow(Screen, h, now, p, dots[i], col, alpha, hot ? 3f : 2f);
            float r = hot ? 7f : 5.5f;
            Pen.Dl.AddCircleFilled(F(dots[i]), r + 2f, HudPen.Shadow.A(0.8f * alpha));
            Pen.Dl.AddCircleFilled(F(dots[i]), r, (hot ? White : col).A(alpha));
            if (hot) Pen.Dl.AddCircle(F(dots[i]), r + 4f, col.A(0.9f), 24, 2f);
        }
        int shown = _held >= 0 ? _held : hover;
        if (shown >= 0)
        {
            WingPanelShape s = WingParts.Shape(wing);
            string text = string.Join("   ", Handles[shown].Params.Select(p => $"{p.Name} {(p.Get(s) * p.Show).ToString(p.Fmt)} {p.Unit}"));
            Vector2 tp = mouse + new Vector2(18f, -18f);
            float w = Pen.TextWidth(text, 14f);
            Pen.RectFilled(tp - new Vector2(6f, 11f), tp + new Vector2(w + 6f, 11f), HudPen.Shadow, 0.85f);
            Pen.Text(tp, text, White, 1f, 14f);
        }
    }

    private static float2 F(Vector2 v) => new(v.X, v.Y);

    /// <summary>Pixels the handle's dot moves per unit of one of its numbers, at this shape.</summary>
    private static Vector2 Rate(Func<Vector3, Vector2> screen, Handle h, WingPanelShape s, Param p)
    {
        double v = p.Get(s), d = (p.Max - p.Min) * 1e-3;
        double lo = Math.Max(p.Min, v - d), hi = Math.Min(p.Max, v + d);
        if (hi - lo < 1e-12) return Vector2.Zero;
        Vector2 a = screen(h.At(p.Set(s, lo))), b = screen(h.At(p.Set(s, hi)));
        Vector2 g = (b - a) / (float)(hi - lo);
        return float.IsFinite(g.X) && float.IsFinite(g.Y) ? g : Vector2.Zero;
    }

    /// <summary>The dot's path as one number goes up and down a little, with a head at each end it can reach.</summary>
    private static void Arrow(Func<Vector3, Vector2> screen, Handle h, WingPanelShape s, Param p, Vector2 dot, Rgb col, float alpha, float width)
    {
        float rate = Rate(screen, h, s, p).Length();
        if (rate < 1e-4f) return;
        double v = p.Get(s), reach = ArrowPx / rate;
        foreach (int sign in new[] { -1, 1 })
        {
            Vector2 prev = dot, before = dot;
            const int steps = 8;
            for (int k = 1; k <= steps; k++)
            {
                double x = Math.Clamp(v + sign * reach * k / steps, p.Min, p.Max);
                Vector2 q = screen(h.At(p.Set(s, x)));
                if (!float.IsFinite(q.X) || !float.IsFinite(q.Y)) break;
                Pen.Line(prev, q, col, alpha, width);
                before = prev;
                prev = q;
            }
            // a head only where the number can still go that way
            if (Vector2.Distance(prev, dot) < 10f) continue;
            Vector2 dir = prev - before;
            if (dir.LengthSquared() < 1e-6f) continue;
            dir = Vector2.Normalize(dir);
            var side = new Vector2(-dir.Y, dir.X);
            Vector2 tipPt = prev + dir * 7f;
            Pen.Triangle(tipPt, prev - dir * 3f + side * 6f, prev - dir * 3f - side * 6f, col, alpha, filled: true);
        }
    }
}
