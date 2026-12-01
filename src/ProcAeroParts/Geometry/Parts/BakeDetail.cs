using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Detail that exists only in the bake source (<see cref="Detail.Bake"/>) and reaches the game as
/// normal and AO maps: hydraulic and brake lines with their bends and B-nut ends, wiring, Adel
/// (P-type) cushioned clamps, universal-head rivets, riveted placards. Every helper does nothing at
/// <see cref="Detail.Game"/>. Inches in the caller's frame, like <see cref="Hardware"/>.
///
/// Proportions (docs/parts/13_bake_detail.md):
/// - Rigid line bend radius 3 x the tube OD (AC 43.13-1B 9-29 gives a minimum of about 2.5 x OD
///   for 1/4 to 3/8 aluminium and stainless tube).
/// - AN818 coupling nut across flats about 2.25 x the tube OD, length about 2 x OD.
/// - MS21919 cushioned clamp: band 0.032-0.05 in thick, 3/8 to 1/2 in wide, rubber cushion.
/// - AN470 universal-head rivet: head diameter 2 D, head height 0.425 D.
/// </summary>
public static class BakeDetail
{
    private const float K = HydraulicSpec.InchF;

    /// <summary>Rounds each interior corner of a polyline into an arc of radius <paramref name="bendR"/> (shrunk to fit short legs).</summary>
    public static List<Vector3> Fillet(IReadOnlyList<Vector3> pts, float bendR, int arcSeg = 6)
    {
        var o = new List<Vector3> { pts[0] };
        for (int i = 1; i + 1 < pts.Count; i++)
        {
            Vector3 a = pts[i - 1], b = pts[i], c = pts[i + 1];
            Vector3 d0 = Vector3.Normalize(b - a), d1 = Vector3.Normalize(c - b);
            float cos = Math.Clamp(Vector3.Dot(d0, d1), -1f, 1f), turn = MathF.Acos(cos);
            if (turn < 1e-3f) { o.Add(b); continue; }
            float t = MathF.Tan(turn / 2f);
            float cut = MathF.Min(bendR * t, 0.45f * MathF.Min((b - a).Length(), (c - b).Length()));
            float r = cut / t;
            Vector3 p0 = b - d0 * cut, p1 = b + d1 * cut;
            // Arc centre: from p0 toward the inside of the bend.
            Vector3 inward = Vector3.Normalize(d1 - d0 * cos);
            Vector3 centre = p0 + inward * r;
            Vector3 r0 = p0 - centre, r1 = p1 - centre;
            for (int k = 0; k <= arcSeg; k++)
            {
                float f = (float)k / arcSeg;
                // Slerp between the two radius vectors.
                float s0 = MathF.Sin((1f - f) * turn) / MathF.Sin(turn), s1 = MathF.Sin(f * turn) / MathF.Sin(turn);
                o.Add(centre + r0 * s0 + r1 * s1);
            }
        }
        o.Add(pts[^1]);
        return o;
    }

    /// <summary>
    /// A round tube or wire of radius <paramref name="r"/> along a polyline (inches), corners bent
    /// at <paramref name="bendR"/> (default 3 x OD), flat ends. Smooth sides, frames carried along
    /// the path without twist.
    /// </summary>
    public static void Line(Piece p, IReadOnlyList<Vector3> pts, float r, Cell cell, float? bendR = null, int seg = 12)
    {
        if (!Lod.Bake) return;
        var path = Fillet(pts, bendR ?? 6f * r);
        int m = path.Count;
        var tan = new Vector3[m];
        for (int i = 0; i < m; i++)
            tan[i] = Vector3.Normalize(path[Math.Min(i + 1, m - 1)] - path[Math.Max(i - 1, 0)]);
        Vector3 nrm = Prims.AnyPerpendicular(tan[0]);
        float s = 0f, total = 0f;
        for (int i = 1; i < m; i++) total += (path[i] - path[i - 1]).Length();
        var rings = new int[m, seg + 1];
        for (int i = 0; i < m; i++)
        {
            if (i > 0)
            {
                s += (path[i] - path[i - 1]).Length();
                // Parallel transport: turn the frame by the rotation that takes the old tangent to the new.
                Vector3 axis = Vector3.Cross(tan[i - 1], tan[i]);
                float sin = axis.Length();
                if (sin > 1e-6f) nrm = Vector3.Transform(nrm, Quaternion.CreateFromAxisAngle(axis / sin, MathF.Atan2(sin, Vector3.Dot(tan[i - 1], tan[i]))));
                nrm = Vector3.Normalize(nrm - Vector3.Dot(nrm, tan[i]) * tan[i]);
            }
            Vector3 bin = Vector3.Cross(tan[i], nrm);
            for (int j = 0; j <= seg; j++)
            {
                float a = 2f * MathF.PI * j / seg;
                Vector3 d = nrm * MathF.Cos(a) + bin * MathF.Sin(a);
                rings[i, j] = p.Add((path[i] + d * r) * K, d, Palette.Uv(cell, (float)j / seg, s / MathF.Max(total, 1e-6f)));
            }
        }
        for (int i = 0; i + 1 < m; i++)
            for (int j = 0; j < seg; j++)
                p.Quad(rings[i, j], rings[i + 1, j], rings[i + 1, j + 1], rings[i, j + 1]);
        foreach (var (i, sign) in new[] { (0, -1f), (m - 1, 1f) })
        {
            Vector3 n = tan[i] * sign;
            var (u, v) = Hardware.Basis(tan[i]);
            int c = p.Add(path[i] * K, n, Palette.Uv(cell, 0.5f, 0.5f));
            int first = p.VertexCount;
            for (int j = 0; j < seg; j++)
            {
                float a = 2f * MathF.PI * j / seg;
                p.Add((path[i] + (u * MathF.Cos(a) + v * MathF.Sin(a)) * r) * K, n, Palette.Uv(cell, 0.5f + 0.4f * MathF.Cos(a), 0.5f + 0.4f * MathF.Sin(a)));
            }
            for (int j = 0; j < seg; j++) p.Tri(c, first + j, first + (j + 1) % seg);
        }
    }

    /// <summary>
    /// The end of a rigid line: an AN818 coupling nut and AN819 sleeve on the tube, and behind it the
    /// fitting it screws onto (a union or bulkhead body). <paramref name="at"/> is the tube end,
    /// <paramref name="dir"/> points out of the tube.
    /// </summary>
    public static void LineEnd(Piece p, Vector3 at, Vector3 dir, float tubeR, bool fitting = true)
    {
        if (!Lod.Bake) return;
        float od = 2f * tubeR, af = MathF.Max(0.3125f, 2.25f * od), len = MathF.Max(0.3f, 2f * od);
        var (u, v) = Hardware.Basis(dir);
        // Sleeve taper on the tube, then the hex nut.
        Hardware.Turned(p, at - dir * (len + 0.35f * od), dir, Cell.Steel, 16, (tubeR, 0f), (tubeR * 1.35f, 0.35f * od), (0f, 0.35f * od));
        Prims.Prism(p, HexPoly(af), Hardware.M(at - dir * len), dir, u, v, 0f, len * K, Cell.Steel);
        if (!fitting) return;
        // The union: a short round neck and a second, larger hex.
        Hardware.Turned(p, at, dir, Cell.Anodize, 16, (0f, 0f), (af * 0.42f, 0f), (af * 0.42f, 0.25f * len), (0f, 0.25f * len));
        Prims.Prism(p, HexPoly(af * 1.12f, MathF.PI / 6f), Hardware.M(at + dir * 0.25f * len), dir, u, v, 0f, 0.8f * len * K, Cell.Anodize);
    }

    private static List<Vector2> HexPoly(float af, float turn = 0f) =>
        Enumerable.Range(0, 6).Select(i =>
        {
            float a = turn + MathF.PI / 3f * i + MathF.PI / 6f, r = af / 2f / MathF.Cos(MathF.PI / 6f);
            return new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r) * K;
        }).ToList();

    /// <summary>
    /// MS21919 cushioned clamp round a line whose centre is at <paramref name="at"/>, running along
    /// <paramref name="along"/>; the clamp's tab lies on the surface below (toward -<paramref name="outward"/>,
    /// <paramref name="standoff"/> from the line centre) and reaches out toward <paramref name="side"/>
    /// to its screw: an MS35206 pan-head screw with a washer.
    /// </summary>
    public static void Clamp(Piece p, Vector3 at, Vector3 along, Vector3 outward, Vector3 side, float lineR, float standoff)
    {
        if (!Lod.Bake) return;
        along = Vector3.Normalize(along);
        outward = Vector3.Normalize(outward - Vector3.Dot(outward, along) * along);
        side = Vector3.Normalize(side - Vector3.Dot(side, along) * along - Vector3.Dot(side, outward) * outward);
        float t = MathF.Min(0.05f, 0.03f + 0.04f * lineR), w = MathF.Max(0.3f, 2.2f * lineR), cushion = MathF.Max(0.04f, 0.18f * lineR);
        float ri = lineR + cushion, ro = ri + t;
        Vector3 c0 = at - along * (w / 2f);
        // Rubber cushion (proud of the band's edges) and the steel band.
        Hardware.Turned(p, c0 - along * 0.03f, along, Cell.Rubber, 20, (lineR, 0f), (ri + 0.005f, 0f), (ri + 0.005f, w + 0.06f), (lineR, w + 0.06f), (lineR, 0f));
        Hardware.Turned(p, c0, along, Cell.Steel, 20, (ri, 0f), (ro, 0f), (ro, w), (ri, w), (ri, 0f));
        // Tab: the band's two ends pressed together, flat on the surface, out to the screw.
        Vector3 surf = at - outward * standoff;
        float reach = ro + MathF.Max(0.3f, 0.9f * lineR);
        Vector3 tc = surf + outward * t + side * (reach / 2f);
        Prims.Box(p, Hardware.M(tc), new Vector3(reach / 2f, w / 2f, t) * K, Frame(side, along, outward), Cell.Steel);
        // Riser from the band down to the tab where the line stands off the surface.
        float rise = standoff - ro;
        if (rise > 0.01f)
            Prims.Box(p, Hardware.M(surf + outward * (rise / 2f + t) + side * (ro * 0.75f)), new Vector3(t, w / 2f, rise / 2f + t) * K, Frame(side, along, outward), Cell.Steel);
        // Screw and washer.
        Vector3 sc = surf + outward * (2f * t) + side * (reach - 0.15f);
        float hr = MathF.Max(0.12f, 0.3f * w);
        Hardware.Turned(p, sc, outward, Cell.Steel, 16, (0f, 0f), (hr * 1.35f, 0f), (hr * 1.35f, 0.03f), (0f, 0.03f));
        Hardware.TurnedSmooth(p, sc + outward * 0.03f, outward, Cell.Steel, 16, (hr, 0f), (hr * 0.95f, 0.05f), (hr * 0.7f, 0.11f), (0f, 0.13f));
    }

    /// <summary>How far a line's centre stands off the surface when it sits in a <see cref="Clamp"/> touching it.</summary>
    public static float ClampStandoff(float lineR) =>
        lineR + MathF.Max(0.04f, 0.18f * lineR) + MathF.Min(0.05f, 0.03f + 0.04f * lineR);

    /// <summary>A rotation whose X, Y and Z axes are the three given directions (orthonormal).</summary>
    private static Quaternion Frame(Vector3 x, Vector3 y, Vector3 z)
    {
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    /// <summary>AN470 universal-head rivet of shank <paramref name="d"/>, head on the surface at <paramref name="at"/>, facing <paramref name="n"/>.</summary>
    public static void Rivet(Piece p, Vector3 at, Vector3 n, float d = 0.09375f)
    {
        if (!Lod.Bake) return;
        float hr = d, hh = 0.425f * d;
        Hardware.TurnedSmooth(p, at - n * 0.01f, n, Cell.Steel, 10,
            (hr, 0f), (hr, 0.01f + 0.15f * hh), (0.85f * hr, 0.01f + 0.65f * hh), (0.5f * hr, 0.01f + 0.93f * hh), (0f, 0.01f + hh));
    }

    /// <summary>
    /// A placard riveted to a cylinder of radius <paramref name="cylR"/> about +Z through
    /// <paramref name="axisAt"/>: a curved plate centred at angle <paramref name="ang"/> (from +X
    /// toward +Y), <paramref name="width"/> round the surface and <paramref name="height"/> tall,
    /// with a rivet in each corner. The lettering comes later, in the texture.
    /// </summary>
    public static void Placard(Piece p, Vector3 axisAt, float cylR, float ang, float zMid, float width, float height, Cell cell = Cell.Hub)
    {
        if (!Lod.Bake) return;
        const float t = 0.032f;
        float half = width / 2f / cylR;
        int n = 12;
        var outer = new int[n + 1, 2];
        var bot = new List<(Vector3 In, Vector3 Out, Vector3 Dir)>();
        for (int i = 0; i <= n; i++)
        {
            float a = ang - half + 2f * half * i / n;
            var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
            bot.Add((axisAt + d * (cylR - 0.01f), axisAt + d * (cylR + t), d));
        }
        // Face, two curved edges, two straight edges: flat-shaded edges, smooth face.
        float z0 = zMid - height / 2f, z1 = zMid + height / 2f;
        int first = p.VertexCount;
        for (int i = 0; i <= n; i++)
        {
            p.Add((bot[i].Out + Vector3.UnitZ * z0) * K, bot[i].Dir, Palette.Uv(cell, (float)i / n, 0f));
            p.Add((bot[i].Out + Vector3.UnitZ * z1) * K, bot[i].Dir, Palette.Uv(cell, (float)i / n, 1f));
        }
        for (int i = 0; i < n; i++) p.Quad(first + 2 * i, first + 2 * i + 2, first + 2 * i + 3, first + 2 * i + 1);
        foreach (var (z, nz) in new[] { (z0, -1f), (z1, 1f) })
        {
            int f2 = p.VertexCount;
            for (int i = 0; i <= n; i++)
            {
                p.Add((bot[i].In + Vector3.UnitZ * z) * K, Vector3.UnitZ * nz, Palette.Uv(cell, (float)i / n, 0f));
                p.Add((bot[i].Out + Vector3.UnitZ * z) * K, Vector3.UnitZ * nz, Palette.Uv(cell, (float)i / n, 1f));
            }
            for (int i = 0; i < n; i++) p.Quad(f2 + 2 * i, f2 + 2 * i + 2, f2 + 2 * i + 3, f2 + 2 * i + 1);
        }
        foreach (int i in new[] { 0, n })
        {
            Vector3 tn = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, bot[i].Dir)) * (i == 0 ? -1f : 1f);
            int a = p.Add((bot[i].In + Vector3.UnitZ * z0) * K, tn, Palette.Uv(cell, 0f, 0f));
            int b = p.Add((bot[i].Out + Vector3.UnitZ * z0) * K, tn, Palette.Uv(cell, 1f, 0f));
            int c = p.Add((bot[i].Out + Vector3.UnitZ * z1) * K, tn, Palette.Uv(cell, 1f, 1f));
            int d = p.Add((bot[i].In + Vector3.UnitZ * z1) * K, tn, Palette.Uv(cell, 0f, 1f));
            p.Quad(a, b, c, d);
        }
        // Corner rivets, a rivet diameter and a half in from each edge.
        float rd = 0.09375f, insetA = 2.5f * rd / cylR, insetZ = 2.5f * rd;
        foreach (float sa in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
            {
                float a = ang + sa * (half - insetA);
                var d = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
                Rivet(p, axisAt + d * (cylR + t) + Vector3.UnitZ * (zMid + sz * (height / 2f - insetZ)), d, rd);
            }
    }

    /// <summary>
    /// A small bolt seen from its head (bake only): washer and hex head on the face at
    /// <paramref name="at"/>, facing <paramref name="n"/>; the shank is out of sight.
    /// </summary>
    public static void FaceBolt(Piece p, Vector3 at, Vector3 n, Hardware.AnSize s, float turn = 0f)
    {
        if (!Lod.Bake) return;
        n = Vector3.Normalize(n);
        Hardware.Washer(p, at, n, s);
        Hardware.Bolt(p, at + n * s.WasherT, -n, s, s.WasherT + 0.6f * s.D + 0.1f, turn);
    }

    /// <summary>A plain hex nut on a face (bake only), with the bolt's end standing proud of it.</summary>
    public static void FaceNut(Piece p, Vector3 at, Vector3 n, Hardware.AnSize s)
    {
        if (!Lod.Bake) return;
        n = Vector3.Normalize(n);
        Hardware.Washer(p, at, n, s);
        Prims.Cylinder(p, Hardware.M(at + n * s.WasherT), Hardware.M(at + n * (s.WasherT + 0.8f * s.NutH)), s.NutAF / 2f / MathF.Cos(MathF.PI / 6f) * K, 6, Cell.Steel);
        Hardware.Bar(p, at + n * (s.WasherT + 0.8f * s.NutH), at + n * (s.WasherT + 0.8f * s.NutH + 0.4f * s.D), s.D / 2f, Cell.Steel, 10);
    }

    /// <summary><paramref name="count"/> bolts on a circle of <paramref name="radius"/> round <paramref name="centre"/>, heads facing <paramref name="n"/> (bake only).</summary>
    public static void BoltCircle(Piece p, Vector3 centre, Vector3 n, float radius, int count, Hardware.AnSize s, float phase = 0f)
    {
        if (!Lod.Bake) return;
        var (u, v) = Hardware.Basis(Vector3.Normalize(n));
        for (int i = 0; i < count; i++)
        {
            float a = phase + 2f * MathF.PI * i / count;
            FaceBolt(p, centre + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius, n, s, a);
        }
    }

    /// <summary>Clamp stations along a run from <paramref name="z0"/> to <paramref name="z1"/>: at both ends (inset) and at most <paramref name="pitch"/> apart.</summary>
    public static IEnumerable<float> Stations(float z0, float z1, float pitch, float inset)
    {
        float a = z0 + inset, b = z1 - inset;
        int n = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(b - a) / pitch));
        for (int i = 0; i <= n; i++) yield return a + (b - a) * i / n;
    }
}
