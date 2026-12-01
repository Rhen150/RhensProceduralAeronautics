using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// A lathe profile: points in (radius, height along the axis) with their normals in that plane.
/// Consecutive points are joined into a band unless the second starts a new run, which is how a
/// hard edge is made (the corner point appears twice, once per side, each with its own normal).
///
/// Convention: a profile is traversed counter-clockwise in the (radius right, height up) plane,
/// from the bottom of the axis round the outside to the top. The outward normal of a segment is
/// then always (dz, -dr), with no guessing.
/// </summary>
public sealed class Profile
{
    public readonly List<(float R, float Z, float Nr, float Nz, Cell Cell, bool StartsRun)> Points = new();

    /// <summary>A run of straight segments with a hard edge at every corner.</summary>
    public Profile Hard(Cell cell, params (float R, float Z)[] pts)
    {
        for (int i = 0; i + 1 < pts.Length; i++)
        {
            var (r0, z0) = pts[i];
            var (r1, z1) = pts[i + 1];
            var (nr, nz) = Outward(r1 - r0, z1 - z0);
            Points.Add((r0, z0, nr, nz, cell, true));
            Points.Add((r1, z1, nr, nz, cell, false));
        }
        return this;
    }

    /// <summary>A smooth run: each point's normal from its neighbours.</summary>
    public Profile Smooth(Cell cell, params (float R, float Z)[] pts)
    {
        int n = pts.Length;
        for (int i = 0; i < n; i++)
        {
            var a = pts[Math.Max(i - 1, 0)];
            var b = pts[Math.Min(i + 1, n - 1)];
            var (nr, nz) = Outward(b.R - a.R, b.Z - a.Z);
            Points.Add((pts[i].R, pts[i].Z, nr, nz, cell, i == 0));
        }
        return this;
    }

    private static (float, float) Outward(float dr, float dz)
    {
        float len = MathF.Sqrt(dr * dr + dz * dz);
        return (dz / len, -dr / len);
    }
}

public static class Prims
{
    /// <summary>
    /// Turns a profile about an axis. <paramref name="radial"/> is the zero-angle direction, at
    /// right angles to <paramref name="axis"/>. The seam is duplicated so the UVs wrap cleanly.
    /// </summary>
    public static void Lathe(Piece piece, Profile profile, Vector3 origin, Vector3 axis, Vector3 radial, int segments)
    {
        segments = Lod.Seg(segments);
        axis = Vector3.Normalize(axis);
        radial = Vector3.Normalize(radial - Vector3.Dot(radial, axis) * axis);
        Vector3 other = Vector3.Cross(axis, radial);
        var pts = profile.Points;
        int cols = segments + 1;
        float zMin = float.MaxValue, zMax = float.MinValue;
        foreach (var p in pts) { zMin = MathF.Min(zMin, p.Z); zMax = MathF.Max(zMax, p.Z); }
        float zSpan = MathF.Max(zMax - zMin, 1e-6f);

        // One chart per run, split again wherever a smooth run turns by more than 45 degrees (a bar's
        // rounded end meeting its side), so each chart unrolls with little stretch. Only the game
        // level splits: the split doubles a ring, and the bake level keeps its vertex counts.
        float Turn(int k)
        {
            Vector2 a = new(pts[k].R - pts[k - 1].R, pts[k].Z - pts[k - 1].Z), b = new(pts[k + 1].R - pts[k].R, pts[k + 1].Z - pts[k].Z);
            float la = a.Length(), lb = b.Length();
            return la < 1e-9f || lb < 1e-9f ? 0f : MathF.Acos(Math.Clamp(Vector2.Dot(a, b) / (la * lb), -1f, 1f));
        }
        const float split = 45f * MathF.PI / 180f;
        int i = 0;
        while (i < pts.Count)
        {
            int e = i + 1;
            while (e < pts.Count && !pts[e].StartsRun) e++;
            int c0 = i;
            float rLo = pts[i].R, rHi = pts[i].R;
            for (int k = i + 1; k < e; k++)
            {
                rLo = MathF.Min(rLo, pts[k].R);
                rHi = MathF.Max(rHi, pts[k].R);
                // Also cut where the next ring would take the chart's radii past 1.5 to 1 (a tyre's
                // sidewall): each chart is laid out as a rectangle at its mean radius, and within
                // 1.5 to 1 that stretches no texel by more than a fifth.
                bool wide = Lod.Game && k < e - 1 && k > c0
                    && MathF.Max(rHi, pts[k + 1].R) > 1.5f * MathF.Max(MathF.Min(rLo, pts[k + 1].R), 1e-6f);
                if (k == e - 1 || (Lod.Game && Turn(k) > split) || wide)
                {
                    Chart(c0, k);
                    c0 = k;
                    rLo = rHi = pts[k].R;
                }
            }
            i = e;
        }

        void Chart(int a, int b)
        {
            var s = new float[b - a + 1];
            for (int k = a + 1; k <= b; k++)
                s[k - a] = s[k - a - 1] + MathF.Sqrt(MathF.Pow(pts[k].R - pts[k - 1].R, 2) + MathF.Pow(pts[k].Z - pts[k - 1].Z, 2));
            // How a band is laid out in the texture (owner, 2026-11-22: "a lot of improvement can be
            // made with UV packmaster as well as straightening curved UVs and cutting strips that are
            // too long"; the gear's sheets were a third full).
            // The bake level, whose unwrap nobody uses, keeps the true unrolling: a cylinder to a
            // rectangle, a cone or flat ring to an annular sector, a curved run to circumference
            // across and arc length down.
            // The game level makes every band a rectangle, as wide as the circumference at the
            // chart's mean radius: the packer gives each chart the box round it, and a ring's or a
            // sidewall's box was mostly empty. Only a disc that runs in to under a third of its
            // outer radius (a cap, a wheel's face) stays a true sector, where a rectangle would
            // stretch its middle threefold.
            // And the game level cuts every band into arcs of about eight segments, each its own
            // chart: a tyre's tread was one strip 1.7 m long, and the longest chart sets the scale
            // of the whole sheet. The cut depends on the segment count alone, never on the size, so a
            // preset's sizes keep one vertex order.
            float dr = pts[b].R - pts[a].R, slant = s[^1];
            float rMin = float.MaxValue, rMax = 0f, rSum = 0f;
            for (int k = a; k <= b; k++) { rMin = MathF.Min(rMin, pts[k].R); rMax = MathF.Max(rMax, pts[k].R); rSum += pts[k].R; }
            float rMean = rSum / (b - a + 1);
            bool cone = b == a + 1 && MathF.Abs(dr) > 1e-4f * slant && (Lod.Bake || rMin < 0.33f * rMax);
            bool straight = Lod.Game && !cone;
            int arcs = Lod.Game && segments >= 16 ? segments / 8 : 1;
            for (int arc = 0; arc < arcs; arc++)
            {
                int j0 = (int)MathF.Round((float)arc * segments / arcs), j1 = (int)MathF.Round((float)(arc + 1) * segments / arcs);
                float phiMid = MathF.PI * (j0 + j1) / segments;
                piece.NewChart();
                var idx = new int[b - a + 1, j1 - j0 + 1];
                for (int k = a; k <= b; k++)
                {
                    var (r, z, nr, nz, cell, _) = pts[k];
                    for (int j = j0; j <= j1; j++)
                    {
                        float phi = 2f * MathF.PI * j / segments;
                        Vector3 dir = radial * MathF.Cos(phi) + other * MathF.Sin(phi);
                        Vector3 pos = origin + axis * z + dir * r;
                        Vector3 nrm = axis * nz + dir * nr;
                        float turn = arcs == 1 ? phi - MathF.PI : phi - phiMid;
                        Vector2 uv2;
                        if (cone)
                        {
                            float rho = r * slant / MathF.Abs(dr), th = turn * MathF.Abs(dr) / slant;
                            uv2 = new Vector2(rho * MathF.Sin(th), MathF.Sign(dr) * rho * MathF.Cos(th));
                        }
                        else
                        {
                            uv2 = new Vector2(turn * (straight ? MathF.Max(rMean, 1e-5f) : r), s[k - a]);
                        }
                        // u around, v along the axis: never collapsed, even at a pole (r = 0).
                        idx[k - a, j - j0] = piece.Add(pos, nrm, Palette.Uv(cell, (float)j / segments, (z - zMin) / zSpan * 0.8f + 0.2f * k / pts.Count), uv2);
                    }
                }
                for (int k = 0; k < b - a; k++)
                    for (int j = 0; j < j1 - j0; j++)
                        piece.Quad(idx[k, j], idx[k + 1, j], idx[k + 1, j + 1], idx[k, j + 1]);
            }
        }
    }

    /// <summary>
    /// A capped cylinder from <paramref name="a"/> to <paramref name="b"/>. Six segments make a hex
    /// (nuts, bolt heads, fittings): those get flat faces, as a real hex has, not the rounded shading
    /// a smooth cylinder would give them (owner, 2026-11-19: "weird normals on the hydraulic").
    /// </summary>
    public static void Cylinder(Piece piece, Vector3 a, Vector3 b, float radius, int segments, Cell cell, Cell? capCell = null)
    {
        Vector3 axis = b - a;
        float len = axis.Length();
        Vector3 dir = axis / len;
        if (segments == 6)
        {
            Vector3 u = AnyPerpendicular(dir), v = Vector3.Cross(dir, u);
            var hex = new List<Vector2>();
            for (int i = 0; i < 6; i++)
            {
                float t = 2f * MathF.PI * i / 6f;
                hex.Add(new Vector2(MathF.Cos(t) * radius, MathF.Sin(t) * radius));
            }
            Prism(piece, hex, a, dir, u, v, 0f, len, cell);
            return;
        }
        var prof = new Profile()
            .Hard(capCell ?? cell, (0f, 0f), (radius, 0f))
            .Hard(cell, (radius, 0f), (radius, len))
            .Hard(capCell ?? cell, (radius, len), (0f, len));
        Lathe(piece, prof, a, dir, AnyPerpendicular(dir), segments);
    }

    /// <summary>A box with its own flat-shaded faces, given its centre, half sizes and orientation.</summary>
    public static void Box(Piece piece, Vector3 centre, Vector3 half, Quaternion rotation, Cell cell)
    {
        Vector3[] n = { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ };
        foreach (Vector3 f in n)
        {
            // Two in-face directions.
            Vector3 u = MathF.Abs(f.X) > 0.5f ? Vector3.UnitY : Vector3.UnitX;
            Vector3 v = Vector3.Cross(f, u);
            int[] q = new int[4];
            piece.NewChart();
            float hu = Vector3.Dot(Vector3.Abs(u), half), hv = Vector3.Dot(Vector3.Abs(v), half);
            for (int k = 0; k < 4; k++)
            {
                float su = (k == 0 || k == 3) ? -1f : 1f;
                float sv = k < 2 ? -1f : 1f;
                Vector3 local = (f + u * su + v * sv) * half;
                Vector3 pos = centre + Vector3.Transform(local, rotation);
                q[k] = piece.Add(pos, Vector3.Transform(f, rotation), Palette.Uv(cell, (su + 1f) / 2f, (sv + 1f) / 2f), new Vector2(su * hu, sv * hv));
            }
            piece.Quad(q[0], q[1], q[2], q[3]);
        }
    }

    /// <summary>A box spanning from <paramref name="a"/> to <paramref name="b"/>, with a square section.</summary>
    public static void Beam(Piece piece, Vector3 a, Vector3 b, float halfWidth, float halfDepth, Vector3 widthDir, Cell cell)
    {
        Vector3 along = b - a;
        float len = along.Length();
        Vector3 x = along / len;
        Vector3 y = Vector3.Normalize(widthDir - Vector3.Dot(widthDir, x) * x);
        Vector3 z = Vector3.Cross(x, y);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        Box(piece, (a + b) / 2f, new Vector3(len / 2f, halfWidth, halfDepth), Quaternion.CreateFromRotationMatrix(m), cell);
    }

    /// <summary>
    /// A flat-shaded prism: a convex polygon in the (u, v) plane at <paramref name="origin"/>, swept
    /// along <paramref name="axis"/> from a0 to a1, with flat end caps. Each side face has its own
    /// vertices, so edges stay sharp.
    /// </summary>
    public static void Prism(Piece piece, IList<Vector2> poly, Vector3 origin, Vector3 axis, Vector3 u, Vector3 v,
        float a0, float a1, Cell cell)
    {
        Vector3 P(Vector2 q, float a) => origin + u * q.X + v * q.Y + axis * a;
        Vector2 c2 = Vector2.Zero;
        foreach (Vector2 q in poly) c2 += q;
        c2 /= poly.Count;
        int n = poly.Count;
        // Sides: one strip round the outline; caps: flat charts. Each chart is laid out so that its u
        // and v turn the right way about the face normal (no mirrored charts).
        piece.NewChart();
        float run = 0f, sideSign = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector2 q0 = poly[i], q1 = poly[(i + 1) % n];
            Vector3 e = P(q1, a0) - P(q0, a0);
            Vector3 nrm = Vector3.Cross(e, axis);
            Vector2 mid = (q0 + q1) / 2f - c2;
            if (Vector3.Dot(nrm, u * mid.X + v * mid.Y) < 0f) nrm = -nrm;
            float len = (q1 - q0).Length();
            if (sideSign == 0f && len > 1e-7f) sideSign = Vector3.Dot(Vector3.Cross(e, axis * (a1 - a0)), nrm) >= 0f ? 1f : -1f;
            float sg = sideSign == 0f ? 1f : sideSign;
            int k0 = piece.Add(P(q0, a0), nrm, Palette.Uv(cell, 0f, 0f), new Vector2(sg * run, a0));
            int k1 = piece.Add(P(q1, a0), nrm, Palette.Uv(cell, 1f, 0f), new Vector2(sg * (run + len), a0));
            int k2 = piece.Add(P(q1, a1), nrm, Palette.Uv(cell, 1f, 1f), new Vector2(sg * (run + len), a1));
            int k3 = piece.Add(P(q0, a1), nrm, Palette.Uv(cell, 0f, 1f), new Vector2(sg * run, a1));
            run += len;
            if (len > 1e-7f) piece.Quad(k0, k1, k2, k3);
        }
        bool rightHanded = Vector3.Dot(Vector3.Cross(u, v), axis) > 0f;
        foreach (var (a, sign) in new[] { (a0, -1f), (a1, 1f) })
        {
            Vector3 nrm = axis * sign;
            float flip = (sign > 0f) == rightHanded ? 1f : -1f;
            piece.NewChart();
            int c = piece.Add(P(c2, a), nrm, Palette.Uv(cell, 0.5f, 0.5f), new Vector2(flip * c2.X, c2.Y));
            int first = piece.VertexCount;
            for (int i = 0; i < n; i++)
            {
                Vector2 q = poly[i];
                piece.Add(P(q, a), nrm, Palette.Uv(cell, 0.5f + 0.4f * (q.X - c2.X) / 1f, 0.5f + 0.4f * (q.Y - c2.Y) / 1f), new Vector2(flip * q.X, q.Y));
            }
            for (int i = 0; i < n; i++) piece.Tri(c, first + i, first + (i + 1) % n);
        }
    }

    /// <summary>The convex hull of a point set, counter-clockwise (monotone chain).</summary>
    public static List<Vector2> Hull(IEnumerable<Vector2> points)
    {
        var p = points.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count < 3) return p;
        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var h = new List<Vector2>();
        foreach (var pass in new[] { p, Enumerable.Reverse(p).ToList() })
        {
            int start = h.Count;
            foreach (Vector2 q in pass)
            {
                while (h.Count >= start + 2 && Cross(h[^2], h[^1], q) <= 1e-9f) h.RemoveAt(h.Count - 1);
                h.Add(q);
            }
            h.RemoveAt(h.Count - 1);
        }
        return h;
    }

    /// <summary>Points round a circle, counter-clockwise from +u.</summary>
    public static List<Vector2> Circle(float r, int n, Vector2 centre = default) =>
        Enumerable.Range(0, n).Select(i => centre + r * new Vector2(MathF.Cos(2f * MathF.PI * i / n), MathF.Sin(2f * MathF.PI * i / n))).ToList();

    /// <summary>
    /// A plate with a round hole: the outline is convex and contains the hole, which is centred on
    /// (0, 0) of the (u, v) plane at <paramref name="origin"/>; the plate runs along
    /// <paramref name="axis"/> from a0 to a1. Lugs, clevis ears and bosses are all this. The outline
    /// is resampled at even angles (keeping its corners) so the hole stays round; side walls are
    /// smooth where neighbouring edges turn by less than <paramref name="smoothDeg"/> and sharp
    /// elsewhere; the bore faces the axis and is smooth.
    /// </summary>
    public static void HoledPlate(Piece piece, IList<Vector2> outline, float holeR, Vector3 origin, Vector3 axis,
        Vector3 u, Vector3 v, float a0, float a1, Cell cell, Cell? boreCell = null, int samples = 48, float smoothDeg = 35f)
    {
        samples = Lod.Seg(samples);
        // Resample: even angles plus every corner, each pushed out to the outline along its ray.
        int n0 = outline.Count;
        var angles = Enumerable.Range(0, samples).Select(i => 2f * MathF.PI * i / samples)
            .Concat(outline.Select(q => (MathF.Atan2(q.Y, q.X) + 2f * MathF.PI) % (2f * MathF.PI)))
            .OrderBy(a => a).ToList();
        var ring = new List<(Vector2 Out, Vector2 In)>();
        foreach (float ang in angles)
        {
            var d = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
            float best = float.MaxValue;
            for (int i = 0; i < n0; i++)
            {
                Vector2 e0 = outline[i], e1 = outline[(i + 1) % n0], e = e1 - e0;
                float den = d.X * e.Y - d.Y * e.X;
                if (MathF.Abs(den) < 1e-12f) continue;
                float t = (e0.X * e.Y - e0.Y * e.X) / den, s = (e0.X * d.Y - e0.Y * d.X) / den;
                if (t > 0f && s >= -1e-4f && s <= 1f + 1e-4f) best = MathF.Min(best, t);
            }
            Vector2 o = d * best;
            if (ring.Count > 0 && Vector2.Distance(ring[^1].Out, o) < 1e-6f) continue;
            ring.Add((o, d * holeR));
        }
        if (Vector2.Distance(ring[0].Out, ring[^1].Out) < 1e-6f) ring.RemoveAt(ring.Count - 1);
        int n = ring.Count;
        Vector3 W(Vector2 q, float a) => origin + u * q.X + v * q.Y + axis * a;
        Vector3 Dir(Vector2 q) => u * q.X + v * q.Y;

        // Faces.
        bool rightHanded = Vector3.Dot(Vector3.Cross(u, v), axis) > 0f;
        foreach (var (a, sign) in new[] { (a0, -1f), (a1, 1f) })
        {
            Vector3 nrm = axis * sign;
            float flip = (sign > 0f) == rightHanded ? 1f : -1f;
            piece.NewChart();
            int first = piece.VertexCount;
            float span = MathF.Max(1e-6f, ring.Max(r => r.Out.Length()));
            foreach (var (o, h) in ring)
            {
                piece.Add(W(o, a), nrm, Palette.Uv(cell, 0.5f + 0.5f * o.X / span, 0.5f + 0.5f * o.Y / span), new Vector2(flip * o.X, o.Y));
                piece.Add(W(h, a), nrm, Palette.Uv(cell, 0.5f + 0.5f * h.X / span, 0.5f + 0.5f * h.Y / span), new Vector2(flip * h.X, h.Y));
            }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                piece.Quad(first + 2 * i, first + 2 * j, first + 2 * j + 1, first + 2 * i + 1);
            }
        }

        // Side walls: one quad per edge; corner normals shared where the turn is gentle.
        var edgeN = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 e = ring[(i + 1) % n].Out - ring[i].Out;
            edgeN[i] = Vector2.Normalize(new Vector2(e.Y, -e.X));
            if (Vector2.Dot(edgeN[i], ring[i].Out + e / 2f) < 0f) edgeN[i] = -edgeN[i];
        }
        float cosSmooth = MathF.Cos(smoothDeg * MathF.PI / 180f);
        Vector2 CornerN(int vtx, int edge)
        {
            int other = edge == vtx ? (vtx - 1 + n) % n : (vtx) % n;
            return Vector2.Dot(edgeN[edge], edgeN[other]) >= cosSmooth ? Vector2.Normalize(edgeN[edge] + edgeN[other]) : edgeN[edge];
        }
        // Walls and bore: one strip each, u along the outline, v through the thickness, turned so
        // that it is not mirrored about its normal.
        float StripSign(Vector3 p0, Vector3 p1, Vector3 nrm) => Vector3.Dot(Vector3.Cross(p1 - p0, axis * (a1 - a0)), nrm) >= 0f ? 1f : -1f;
        piece.NewChart();
        float run = 0f, wallSign = StripSign(W(ring[0].Out, a0), W(ring[1 % n].Out, a0), Dir(edgeN[0]));
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Vector2 n0v = CornerN(i, i), n1v = CornerN(j, i);
            float uu0 = (float)i / n, uu1 = (float)(i + 1) / n, len = (ring[j].Out - ring[i].Out).Length();
            int k0 = piece.Add(W(ring[i].Out, a0), Dir(n0v), Palette.Uv(cell, uu0, 0f), new Vector2(wallSign * run, a0));
            int k1 = piece.Add(W(ring[j].Out, a0), Dir(n1v), Palette.Uv(cell, uu1, 0f), new Vector2(wallSign * (run + len), a0));
            int k2 = piece.Add(W(ring[j].Out, a1), Dir(n1v), Palette.Uv(cell, uu1, 1f), new Vector2(wallSign * (run + len), a1));
            int k3 = piece.Add(W(ring[i].Out, a1), Dir(n0v), Palette.Uv(cell, uu0, 1f), new Vector2(wallSign * run, a1));
            run += len;
            piece.Quad(k0, k1, k2, k3);
        }

        // Bore, facing the axis.
        Cell bc = boreCell ?? cell;
        piece.NewChart();
        run = 0f;
        float boreSign = StripSign(W(ring[0].In, a0), W(ring[1 % n].In, a0), -Dir(ring[0].In + ring[1 % n].In));
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            float len = (ring[j].In - ring[i].In).Length();
            int k0 = piece.Add(W(ring[i].In, a0), -Dir(ring[i].In), Palette.Uv(bc, (float)i / n, 0f), new Vector2(boreSign * run, a0));
            int k1 = piece.Add(W(ring[j].In, a0), -Dir(ring[j].In), Palette.Uv(bc, (float)(i + 1) / n, 0f), new Vector2(boreSign * (run + len), a0));
            int k2 = piece.Add(W(ring[j].In, a1), -Dir(ring[j].In), Palette.Uv(bc, (float)(i + 1) / n, 1f), new Vector2(boreSign * (run + len), a1));
            int k3 = piece.Add(W(ring[i].In, a1), -Dir(ring[i].In), Palette.Uv(bc, (float)i / n, 1f), new Vector2(boreSign * run, a1));
            run += len;
            piece.Quad(k0, k1, k2, k3);
        }
    }

    /// <summary>
    /// A flat-shaded convex hexahedron from eight corners: 0-3 one end (round its outline), 4-7 the
    /// other end in the same order. A box that tapers two ways, such as a bevel gear tooth.
    /// </summary>
    public static void Hexa(Piece piece, IReadOnlyList<Vector3> c, Cell cell)
    {
        Vector3 mid = Vector3.Zero;
        foreach (Vector3 v in c) mid += v;
        mid /= 8f;
        int[][] faces = { new[] { 0, 1, 2, 3 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 } };
        foreach (int[] f in faces)
        {
            Vector3 n = Vector3.Cross(c[f[1]] - c[f[0]], c[f[2]] - c[f[0]]);
            Vector3 fc = (c[f[0]] + c[f[1]] + c[f[2]] + c[f[3]]) / 4f;
            if (Vector3.Dot(n, fc - mid) < 0f) n = -n;
            piece.NewChart();
            Vector3 nn = Vector3.Normalize(n), t = Vector3.Normalize(c[f[1]] - c[f[0]]), bt = Vector3.Cross(nn, t);
            Vector2 F(Vector3 q) => new(Vector3.Dot(q - c[f[0]], t), Vector3.Dot(q - c[f[0]], bt));
            int k0 = piece.Add(c[f[0]], n, Palette.Uv(cell, 0f, 0f), F(c[f[0]])), k1 = piece.Add(c[f[1]], n, Palette.Uv(cell, 1f, 0f), F(c[f[1]]));
            int k2 = piece.Add(c[f[2]], n, Palette.Uv(cell, 1f, 1f), F(c[f[2]])), k3 = piece.Add(c[f[3]], n, Palette.Uv(cell, 0f, 1f), F(c[f[3]]));
            piece.Quad(k0, k1, k2, k3);
        }
    }

    public static Vector3 AnyPerpendicular(Vector3 v)
    {
        Vector3 t = MathF.Abs(v.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        return Vector3.Normalize(Vector3.Cross(v, t));
    }
}
