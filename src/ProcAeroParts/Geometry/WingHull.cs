using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// A wing panel's convex hull, worked out from its shape and not from its mesh: the collider KSA gives
/// a wing (WingBody). Contact only: lift and drag come from the mod's own flight model (WingFlight), which
/// works from the airfoil and its camber line and never sees this shape, and KSA's aerodynamics leaves the
/// wings out (WingAeroHook). A cambered section's underside can be concave; the hull bridges it, which a
/// collider can afford.
///
/// Why not the mesh's points through the physics library's own hull builder (BepuPhysics
/// ConvexHullHelper.ComputeHull, as KSA 2026.11.16 ships it)? Measured 2026-12-07 over 6000 random wing
/// shapes: 0.3 % were refused outright ("the wing's points enclose no volume", which left the wing the
/// part file's 2 x 6 x 0.25 m box), and on about 4 in 10 the hull it did build left part of the wing
/// outside it, by over 10 cm on about 1 in 5; some came back a sliver of the wing. A wing is the case it
/// handles worst: a thin slab whose top and bottom are ruled surfaces, rows of points exactly in one
/// plane. Building it from a fattened copy of the points helped (95 % good), not enough.
///
/// The wing's hull is simple to build exactly. Every section of the panel lies in a plane across the span
/// (y constant before dihedral), and the panel is a loft from the root section to the tip section. So the
/// hull is the outline of the root section and of the tip section (of every section the mesh uses), each
/// a convex polygon, joined by the side faces a pair of convex polygons in parallel planes always has:
/// walk both outlines in the order of their edges' outward directions, and each step makes a triangle
/// (one polygon's edge, the other's corner) or, where both edges point the same way, a four-sided face.
/// Worked in double precision: in single, the far end of a long swept wing is rounded enough that its
/// edges no longer run parallel to the root's.
///
/// A twisted wing's middle sections bulge out of the loft between its ends, as the square of the twist. The
/// mesh is itself that loft except where a built-in surface's ends cut it into runs, and there the hull
/// leaves out up to 2.2 % of the root chord at 13.5 degrees of twist (5.5 cm on a 2.5 m chord, the worst of
/// 6428 wings, 2026-12-07), about 3 mm at 3 degrees. A collider can ignore that.
/// </summary>
public static class WingHull
{
    /// <summary>The hull in the part frame (dihedral and mirror applied, as the mesh has them): its corners, and its faces as loops of corner indices, each wound anticlockwise seen from outside.</summary>
    public static (List<Vector3> Points, List<int[]> Faces) Build(WingPanelShape shape)
    {
        WingPanelShape s = shape.Clamped();
        // Every section the mesh is lofted from, in chord units: the plain one, and with a built-in surface the one with
        // the cove and the surface's own. They are points on one airfoil, but at different places along it, and the
        // ones between another's corners stand out of its outline by up to 1.5 % of the chord.
        var section = new List<(double X, double Z)>(Airfoil.Full(s.Thickness, WingPanel.FullPoints, s.MeanLine));
        if (s.HasSurface)
        {
            var hinge = Airfoil.HingeAt(s.SurfaceChordShare, s.Thickness, s.MeanLine);
            section.AddRange(Airfoil.FixedWithCove(s.Thickness, hinge, WingPanel.CovePoints, WingPanel.CoveArc, s.MeanLine));
            section.AddRange(Airfoil.Moving(s.Thickness, hinge, WingPanel.MovingPoints, WingPanel.MovingNose, s.MeanLine));
        }
        // Each end's outline, in the section plane: u along the chord line (x), v across it (z).
        List<(double U, double V)> root = Outline(section, s, 0.0), tip = Outline(section, s, 1.0);
        int nr = root.Count, nt = tip.Count;

        var faces = new List<int[]>();
        var rootCap = new int[nr];
        for (int i = 0; i < nr; i++) rootCap[i] = i;
        var tipCap = new int[nt];
        for (int i = 0; i < nt; i++) tipCap[i] = nr + i;
        faces.Add(rootCap);
        faces.Add(tipCap);

        // The sides: both outlines walked from the corner that lies furthest out along +u (angle 0), edge by edge in
        // the order of the edges' outward directions.
        int sr = FirstEdge(root), st = FirstEdge(tip);
        int i0 = 0, j0 = 0;
        const double Same = 1e-9;   // radians: edges this close in direction make one four-sided face
        while (i0 < nr || j0 < nt)
        {
            int a = (sr + i0) % nr, b = (st + j0) % nt;
            double ar = i0 < nr ? Angle(root, a) : double.PositiveInfinity;
            double at = j0 < nt ? Angle(tip, b) : double.PositiveInfinity;
            int A = a, A1 = (a + 1) % nr, B = nr + b, B1 = nr + (b + 1) % nt;
            if (Math.Abs(ar - at) < Same) { faces.Add(new[] { A, A1, B1, B }); i0++; j0++; }
            else if (ar < at) { faces.Add(new[] { A, A1, B }); i0++; }
            else { faces.Add(new[] { A, B1, B }); j0++; }
        }

        // Into the part frame: dihedral, then the mirror (WingPanelShape.Finish, in double).
        double dh = s.DihedralDeg * Math.PI / 180.0, cos = Math.Cos(dh), sin = Math.Sin(dh), mirror = s.Mirrored ? -1.0 : 1.0;
        var exact = new List<(double X, double Y, double Z)>(nr + nt);
        void Add((double U, double V) p, double y) => exact.Add((p.U, y * cos - p.V * sin, mirror * (y * sin + p.V * cos)));
        foreach (var p in root) Add(p, 0.0);
        foreach (var p in tip) Add(p, s.Span);

        // Every face wound to face out from the middle, which also undoes the mirror's reversal of the winding.
        double mx = 0, my = 0, mz = 0;
        foreach (var p in exact) { mx += p.X; my += p.Y; mz += p.Z; }
        mx /= exact.Count; my /= exact.Count; mz /= exact.Count;
        foreach (int[] f in faces)
        {
            var (o, nx, ny, nz) = (exact[f[0]], 0.0, 0.0, 0.0);
            double cx = 0, cy = 0, cz = 0;
            for (int k = 0; k < f.Length; k++)
            {
                var p = exact[f[k]];
                cx += p.X; cy += p.Y; cz += p.Z;
                if (k < 2) continue;
                var q = exact[f[k - 1]];
                double ux = q.X - o.X, uy = q.Y - o.Y, uz = q.Z - o.Z, vx = p.X - o.X, vy = p.Y - o.Y, vz = p.Z - o.Z;
                nx += uy * vz - uz * vy; ny += uz * vx - ux * vz; nz += ux * vy - uy * vx;
            }
            cx /= f.Length; cy /= f.Length; cz /= f.Length;
            if (nx * (cx - mx) + ny * (cy - my) + nz * (cz - mz) < 0.0) Array.Reverse(f);
        }
        var points = exact.ConvertAll(p => new Vector3((float)p.X, (float)p.Y, (float)p.Z));
        return (points, faces);
    }

    /// <summary>A face's normal, its corners taken as a fan from the first (not unit length).</summary>
    public static Vector3 Normal(IReadOnlyList<Vector3> points, int[] face)
    {
        Vector3 n = Vector3.Zero, o = points[face[0]];
        for (int k = 2; k < face.Length; k++) n += Vector3.Cross(points[face[k - 1]] - o, points[face[k]] - o);
        return n;
    }

    /// <summary>
    /// The section's convex outline at a span share, in the panel's (x, z), anticlockwise, without repeated or
    /// in-line corners. The point is placed as WingPanelShape.Place does it, in double.
    /// </summary>
    private static List<(double U, double V)> Outline(List<(double X, double Z)> section, WingPanelShape s, double eta)
    {
        double c = s.ChordAt(eta), le = s.LeadingEdgeAt(eta), th = s.TwistDeg * eta * Math.PI / 180.0;
        double xq = le - 0.25 * c, cos = Math.Cos(th), sin = Math.Sin(th);
        var pts = new List<(double U, double V)>(section.Count);
        foreach (var (xc, zc) in section)
        {
            double dx = le - xc * c - xq, z = zc * c;
            pts.Add((xq + dx * cos + z * sin, -dx * sin + z * cos));
        }
        // Andrew's monotone chain. Corners a hair apart are one corner (the trailing edge's top and bottom points
        // differ by 1e-17 m), and a corner a hair off the line of its neighbours is on it.
        double size = Math.Max(c, 1e-3), weld = 1e-7 * size, flat = 1e-12 * size * size;
        pts.Sort((p, q) => p.U != q.U ? p.U.CompareTo(q.U) : p.V.CompareTo(q.V));
        var hull = new List<(double U, double V)>(pts.Count + 1);
        for (int pass = 0; pass < 2; pass++)
        {
            int start = hull.Count;
            for (int k = 0; k < pts.Count; k++)
            {
                var p = pts[pass == 0 ? k : pts.Count - 1 - k];
                if (hull.Count > start && Distance(hull[^1], p) <= weld) continue;
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], p) <= flat) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        // where the two passes meet
        while (hull.Count > 3 && Distance(hull[^1], hull[0]) <= weld) hull.RemoveAt(hull.Count - 1);
        Thin(hull, Shortest * (s.Span + s.RootChord));
        return hull;
    }

    /// <summary>
    /// No outline edge shorter than this share of the wing's size (span plus root chord). A side face gets its tilt
    /// across the span from the two ends' edges, and the physics library works in single precision, good to about
    /// 6e-8 of the distance from the part's origin: at the 3 cm tip of a 17 m swept wing an edge of 0.1 mm put a
    /// face 45 cm out of true (2026-12-07). The section's points are bunched at the leading and trailing edges, and
    /// three sections together bunch them more. At 2e-4 an edge is good to 1/3000 in direction.
    /// </summary>
    public const double Shortest = 2e-4;

    /// <summary>
    /// While an edge is shorter than <paramref name="least"/>, drops whichever of its two corners stands least
    /// out of the line of its neighbours: a corner on a smooth stretch goes, the sharp trailing edge stays. A
    /// convex outline stays convex, and shrinks by about the heights dropped: a few millimetres at the tip of a long
    /// wing with a small tip, a hair on an ordinary one.
    /// </summary>
    private static void Thin(List<(double U, double V)> poly, double least)
    {
        double Height(int k)
        {
            int n = poly.Count;
            var (a, p, b) = (poly[(k + n - 1) % n], poly[k], poly[(k + 1) % n]);
            double l = Distance(a, b);
            return l <= 0.0 ? 0.0 : Math.Abs(Cross(a, b, p)) / l;
        }
        while (poly.Count > 8)
        {
            int n = poly.Count, edge = -1;
            double shortest = least;
            for (int k = 0; k < n; k++)
            {
                double l = Distance(poly[k], poly[(k + 1) % n]);
                if (l < shortest) { shortest = l; edge = k; }
            }
            if (edge < 0) return;
            int a = edge, b = (edge + 1) % n;
            poly.RemoveAt(Height(a) <= Height(b) ? a : b);
        }
    }

    private static double Distance((double U, double V) a, (double U, double V) b) => Math.Sqrt((a.U - b.U) * (a.U - b.U) + (a.V - b.V) * (a.V - b.V));

    private static double Cross((double U, double V) o, (double U, double V) a, (double U, double V) b) => (a.U - o.U) * (b.V - o.V) - (a.V - o.V) * (b.U - o.U);

    /// <summary>The direction edge k (corner k to k + 1) faces outward, radians, 0 to 2 pi from +u.</summary>
    private static double Angle(List<(double U, double V)> poly, int k)
    {
        var (p, q) = (poly[k], poly[(k + 1) % poly.Count]);
        double eu = q.U - p.U, ev = q.V - p.V;
        double a = Math.Atan2(-eu, ev);   // anticlockwise outline: outward is the edge turned clockwise, (ev, -eu)
        return a < 0.0 ? a + 2.0 * Math.PI : a;
    }

    private static int FirstEdge(List<(double U, double V)> poly)
    {
        int best = 0;
        for (int k = 1; k < poly.Count; k++) if (Angle(poly, k) < Angle(poly, best)) best = k;
        return best;
    }
}
