using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// The pod's doors (owner, 2026-11-19: "modular pods (like kerbal space program) with folding door
/// hatches and hinges"; order: shell, then doors). docs/parts/16_pod_doors.md.
///
/// Door phase 1, the opening: where on the curved skin the gear passes through over its motion. The
/// skin is unrolled into (x, s): x along the pod, s the arc length round the section from the bottom
/// line, scaled to the station (the unwrap's own coordinates, so a shape drawn there is the shape on
/// the skin). At every sampled pose each moving piece's triangles that cross the skin give crossing
/// points; their hull in (x, s), together with the same piece's hull at the next pose (the piece
/// moves between samples), is stamped into a grid. The union over the motion, grown by the clearance
/// and with holes filled, is the opening.
/// </summary>
public static class PodDoors
{
    public static readonly HashSet<string> Fixed = new() { "Airframe", "AirframeFitting", "KnuckleAirframe", "ActuatorFramePin", "FixedGear", "BayFrame", "PodShell", "BasePin" };

    /// <summary>The skin's unrolled coordinates for a fitted pod.</summary>
    public sealed class Unroll
    {
        public readonly PodShell.Fit F;
        private readonly float[] arc;     // arc length round the fullest section, at angle index
        private const int N = 2048;

        public Unroll(PodShell.Fit f)
        {
            F = f;
            arc = new float[N + 1];
            for (int i = 1; i <= N; i++)
            {
                var (y0, z0) = Sec(MathF.PI * (i - 1) / N); var (y1, z1) = Sec(MathF.PI * i / N);
                arc[i] = arc[i - 1] + MathF.Sqrt(MathF.Pow(f.W * (y1 - y0), 2) + MathF.Pow(f.D * (z1 - z0), 2));
            }
        }

        public float HalfArc => 0.5f * arc[N];

        /// <summary>Unit section point at angle a (0 at +Y's top edge, pi/2 the bottom, pi at -Y's).</summary>
        public (float Y, float Z) Sec(float a)
        {
            float p = F.Exponent, cy = MathF.Cos(a), sz = MathF.Sin(a);
            return (MathF.Sign(cy) * MathF.Pow(MathF.Abs(cy), 2f / p), -MathF.Pow(MathF.Abs(sz), 2f / p));
        }

        /// <summary>How far out a point is: below 1 inside the skin, 1 on it.</summary>
        public float E(Vector3 v)
        {
            var (w, d) = F.At(v.X);
            if (w <= 1e-5f) return 99f;
            float dz = MathF.Max(0f, F.ZTop - v.Z);
            return MathF.Pow(MathF.Abs(v.Y - F.Y0) / w, F.Exponent) + MathF.Pow(dz / d, F.Exponent);
        }

        /// <summary>The (x, s) of the skin point radially out from (or in to) v.</summary>
        public Vector2 ToSkin(Vector3 v)
        {
            var (w, d) = F.At(v.X);
            // (At the pod's very tips the section closes to nothing.)
            w = MathF.Max(w, 1e-4f); d = MathF.Max(d, 1e-4f);
            float g = F.G(v.X), p = F.Exponent;
            float u = (v.Y - F.Y0) / w, q = MathF.Max(0f, F.ZTop - v.Z) / d;
            float s = MathF.Pow(MathF.Pow(MathF.Abs(u), p) + MathF.Pow(q, p), 1f / p);
            if (s < 1e-6f) return new Vector2(v.X, 0f);
            u /= s; q /= s;
            float a = MathF.Atan2(MathF.Pow(q, p / 2f), MathF.Sign(u) * MathF.Pow(MathF.Abs(u), p / 2f));
            return new Vector2(v.X, (ArcAt(a) - HalfArc) * g);
        }

        public float ArcAt(float a)
        {
            float t = Math.Clamp(a / MathF.PI, 0f, 1f) * N;
            int i = Math.Min(N - 1, (int)t);
            return arc[i] + (arc[i + 1] - arc[i]) * (t - i);
        }

        public float AngleAt(float arcLen)
        {
            int lo = 0, hi = N;
            while (hi - lo > 1) { int m = (lo + hi) / 2; if (arc[m] < arcLen) lo = m; else hi = m; }
            float t = (arcLen - arc[lo]) / MathF.Max(1e-9f, arc[hi] - arc[lo]);
            return MathF.PI * (lo + Math.Clamp(t, 0f, 1f)) / N;
        }

        /// <summary>The skin point at (x, s), lifted off the skin by <paramref name="lift"/> along its outward direction.</summary>
        public Vector3 FromSkin(Vector2 xs, float lift = 0f)
        {
            float g = F.G(xs.X);
            float a = AngleAt(g > 1e-4f ? xs.Y / g + HalfArc : HalfArc);
            var (w, d) = F.At(xs.X);
            var (y, z) = Sec(a);
            var pt = new Vector3(xs.X, F.Y0 + w * y, F.ZTop + d * z);
            var outward = new Vector3(0f, y / MathF.Max(w, 1e-4f), z / MathF.Max(d, 1e-4f));
            return pt + (outward.LengthSquared() > 1e-12f ? Vector3.Normalize(outward) : Vector3.Zero) * lift;
        }
    }

    /// <summary>A grid over the unrolled skin: cell (i, j) covers x = X0 + i Cell, s = S0 + j Cell.</summary>
    public sealed record Grid(float X0, float S0, float Cell, bool[,] On)
    {
        public int Nx => On.GetLength(0);
        public int Ns => On.GetLength(1);
        public float Area { get { int n = 0; foreach (bool b in On) if (b) n++; return n * Cell * Cell; } }
    }

    /// <summary>The opening: the skin the gear crosses over the given poses, grown by <paramref name="clear"/>.</summary>
    public static Grid Opening(IReadOnlyList<Piece> pieces, IReadOnlyList<Dictionary<string, PiecePose>> poses, PodShell.Fit f, float clear = 0.04f)
    {
        var un = new Unroll(f);
        float cell = Math.Clamp(f.Len / 300f, 0.01f, 0.04f);
        float x0 = f.X0 - f.Len - cell, s0 = -un.HalfArc - cell;
        int nx = (int)MathF.Ceiling((f.Len + 2 * cell) / cell) + 1, ns = (int)MathF.Ceiling((2 * un.HalfArc + 2 * cell) / cell) + 1;
        var on = new bool[nx, ns];
        var moving = pieces.Where(p => !Fixed.Contains(p.Name)).ToList();
        List<Vector2>? Crossings(Piece p, PiecePose pp)
        {
            var w = p.Positions.Select(v => pp.Position + Vector3.Transform(v, pp.Rotation)).ToArray();
            var e = w.Select(un.E).ToArray();
            var pts = new List<Vector2>();
            for (int t = 0; t < p.Indices.Count; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = p.Indices[t + k], b = p.Indices[t + (k + 1) % 3];
                    float ea = e[a] - 1f, eb = e[b] - 1f;
                    if ((ea < 0f) == (eb < 0f)) continue;
                    float u = ea / (ea - eb);
                    var q = w[a] + (w[b] - w[a]) * u;
                    if (q.Z > f.ZTop) continue;               // through the mounting face, not the skin
                    pts.Add(un.ToSkin(q));
                }
            return pts.Count > 0 ? pts : null;
        }
        foreach (Piece p in moving)
        {
            List<Vector2>? prev = null;
            foreach (var pose in poses)
            {
                if (!pose.TryGetValue(p.Name, out var pp)) { prev = null; continue; }
                var cur = Crossings(p, pp);
                if (cur != null) Stamp(on, x0, s0, cell, Prims.Hull(prev != null ? cur.Concat(prev) : cur));
                prev = cur;
            }
        }
        on = Grow(on, (int)MathF.Ceiling(clear / cell));
        on = FillHoles(on);
        return new Grid(x0, s0, cell, on);
    }

    private static void Stamp(bool[,] on, float x0, float s0, float cell, List<Vector2> hull)
    {
        if (hull.Count == 0) return;
        float lx = hull.Min(q => q.X), hx = hull.Max(q => q.X), ls = hull.Min(q => q.Y), hs = hull.Max(q => q.Y);
        int i0 = Math.Max(0, (int)((lx - x0) / cell)), i1 = Math.Min(on.GetLength(0) - 1, (int)((hx - x0) / cell));
        int j0 = Math.Max(0, (int)((ls - s0) / cell)), j1 = Math.Min(on.GetLength(1) - 1, (int)((hs - s0) / cell));
        for (int i = i0; i <= i1; i++)
            for (int j = j0; j <= j1; j++)
            {
                var c = new Vector2(x0 + (i + 0.5f) * cell, s0 + (j + 0.5f) * cell);
                if (hull.Count < 3 ? true : Inside(hull, c, 0.5f * cell)) on[i, j] = true;
            }
    }

    /// <summary>Inside a convex hull (counter-clockwise or clockwise), or within <paramref name="tol"/> of it.</summary>
    private static bool Inside(List<Vector2> h, Vector2 c, float tol)
    {
        int sign = 0;
        for (int k = 0; k < h.Count; k++)
        {
            Vector2 a = h[k], b = h[(k + 1) % h.Count], e = b - a;
            float len = e.Length();
            if (len < 1e-9f) continue;
            float cr = (e.X * (c.Y - a.Y) - e.Y * (c.X - a.X)) / len;
            int sg = cr > tol ? 1 : cr < -tol ? -1 : 0;
            if (sg == 0) continue;
            if (sign == 0) sign = sg; else if (sg != sign) return false;
        }
        return true;
    }

    public static bool[,] Grow(bool[,] m, int r)
    {
        int nx = m.GetLength(0), ns = m.GetLength(1);
        var o = new bool[nx, ns];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ns; j++)
            {
                if (!m[i, j]) continue;
                for (int di = -r; di <= r; di++)
                    for (int dj = -r; dj <= r; dj++)
                    {
                        if (di * di + dj * dj > r * r) continue;
                        int a = i + di, b = j + dj;
                        if (a >= 0 && b >= 0 && a < nx && b < ns) o[a, b] = true;
                    }
            }
        return o;
    }

    public static bool[,] FillHoles(bool[,] m)
    {
        int nx = m.GetLength(0), ns = m.GetLength(1);
        var reach = new bool[nx, ns];
        var st = new Stack<(int, int)>();
        for (int i = 0; i < nx; i++) { st.Push((i, 0)); st.Push((i, ns - 1)); }
        for (int j = 0; j < ns; j++) { st.Push((0, j)); st.Push((nx - 1, j)); }
        while (st.Count > 0)
        {
            var (i, j) = st.Pop();
            if (i < 0 || j < 0 || i >= nx || j >= ns || reach[i, j] || m[i, j]) continue;
            reach[i, j] = true;
            st.Push((i + 1, j)); st.Push((i - 1, j)); st.Push((i, j + 1)); st.Push((i, j - 1));
        }
        var o = new bool[nx, ns];
        for (int i = 0; i < nx; i++) for (int j = 0; j < ns; j++) o[i, j] = !reach[i, j];
        return o;
    }


    /// <summary>
    /// Door phase 2, the cut: a simple outline round the opening on the unrolled skin, from edges along
    /// the pod, across it and at 45 degrees only (owner's door-cut rules, 2026-11-19: "mostly
    /// perpendicular and 45 degree shapes ... simple but tight", "12 is a good target, 24 is max").
    ///
    /// The opening is resampled on square cells (about 1/60 of its length); per column along the pod
    /// it spans [lo, hi] (gaps bridged by a two-cell neck). The cut's upper and lower sides are each a
    /// chain of segments of slope 0 or +-1 (45 degrees) that never come inside the opening, with
    /// vertical steps allowed (each one an edge); its ends are vertical. A dynamic programme gives, for
    /// every edge count, the least area per side; the two sides are combined, and the cut is the one
    /// whose edge count is nearest the target among those within <paramref name="slack"/> of the
    /// tightest cut at <paramref name="maxEdges"/>.
    /// </summary>
    public static (List<Vector2> Poly, float Area, int Edges) Cut(Grid g, int target = 12, int maxEdges = 24, float slack = 1.2f)
    {
        // Occupied extent.
        int ia = int.MaxValue, ib = -1, ja = int.MaxValue, jb = -1;
        for (int i = 0; i < g.Nx; i++) for (int j = 0; j < g.Ns; j++) if (g.On[i, j]) { ia = Math.Min(ia, i); ib = Math.Max(ib, i); ja = Math.Min(ja, j); jb = Math.Max(jb, j); }
        if (ib < 0) return (new List<Vector2>(), 0f, 0);
        float len = (ib - ia + 1) * g.Cell;
        int f = Math.Max(1, (int)MathF.Round(len / 60f / g.Cell));
        float cc = f * g.Cell;
        int C = (ib - ia) / f + 1, H = (jb - ja) / f + 3;     // columns; heights 0..H (cell corners)
        var hi = new int[C]; var lo = new int[C];
        for (int c = 0; c < C; c++)
        {
            hi[c] = int.MinValue; lo[c] = int.MaxValue;
            for (int i = ia + c * f; i < Math.Min(g.Nx, ia + (c + 1) * f); i++)
                for (int j = ja; j <= jb; j++)
                    if (g.On[i, j]) { int r = (j - ja) / f + 1; hi[c] = Math.Max(hi[c], r + 1); lo[c] = Math.Min(lo[c], r); }
        }
        // Bridge gaps: interpolate a two-cell neck between neighbours.
        for (int c = 0; c < C; c++)
            if (hi[c] == int.MinValue)
            {
                int l = c - 1, r = c + 1;
                while (r < C && hi[r] == int.MinValue) r++;
                int mid = (int)MathF.Round(0.5f * ((lo[l] + hi[l]) / 2f + (r < C ? (lo[r] + hi[r]) / 2f : (lo[l] + hi[l]) / 2f)));
                hi[c] = mid + 1; lo[c] = mid - 1;
            }
        int K = maxEdges;
        var up = Side(hi, H, K);
        var dn = Side(lo.Select(v => H - v).ToArray(), H, K);   // the lower side, turned over
        float A(int k1, int k2) => up.Area[k1] + dn.Area[k2];   // cell units: area above 0 for up, below H for dn
        // Area of the cut = sum over columns of (upper - lower) = up.Area + dn.Area - H * C.
        float best24 = float.MaxValue;
        var byEdges = new Dictionary<int, (float Area, int K1, int K2)>();
        for (int k1 = 1; k1 <= K; k1++)
            for (int k2 = 1; k2 <= K; k2++)
            {
                if (float.IsInfinity(up.Area[k1]) || float.IsInfinity(dn.Area[k2])) continue;
                int e = k1 + k2 + 2;
                if (e > maxEdges) continue;
                float area = A(k1, k2) - H * C;
                if (!byEdges.TryGetValue(e, out var cur) || area < cur.Area) byEdges[e] = (area, k1, k2);
                best24 = MathF.Min(best24, area);
            }
        var pick = byEdges.Where(kv => kv.Value.Area <= slack * best24)
            .OrderBy(kv => Math.Abs(kv.Key - target)).ThenBy(kv => kv.Key).First();
        var upper = up.Path(pick.Value.K1);
        var lower = dn.Path(pick.Value.K2).Select(q => (q.B, H - q.H)).ToList();
        // Polygon: lower side left to right, then the upper side right to left (counter-clockwise in (x, s)).
        var poly = new List<Vector2>();
        float x0 = g.X0 + ia * g.Cell, s0 = g.S0 + ja * g.Cell - cc;   // height 0 is one coarse cell below ja
        foreach (var (b, h) in lower) poly.Add(new Vector2(x0 + b * cc, s0 + h * cc));
        for (int k = upper.Count - 1; k >= 0; k--) poly.Add(new Vector2(x0 + upper[k].B * cc, s0 + upper[k].H * cc));
        poly = Compress(poly);
        return (poly, pick.Value.Area * cc * cc, poly.Count);
    }

    /// <summary>One side's dynamic programme: chains from boundary 0 to C, heights never under need[c] across column c.</summary>
    private sealed class SideResult
    {
        public float[] Area = Array.Empty<float>();
        public Func<int, List<(int B, int H)>> Path = _ => new();
    }

    private static SideResult Side(int[] need, int H, int K)
    {
        int C = need.Length, B = C + 1;
        const float Inf = float.PositiveInfinity;
        // end[b, h, k]: least area of a chain ending a segment at boundary b, height h, k edges used.
        var end = new float[B, H + 1, K + 1];
        var start = new float[B, H + 1, K + 1];
        var endFrom = new (int B, int H, int K)[B, H + 1, K + 1];
        var startFrom = new (int H, int K)[B, H + 1, K + 1];
        for (int b = 0; b < B; b++) for (int h = 0; h <= H; h++) for (int k = 0; k <= K; k++) { end[b, h, k] = Inf; start[b, h, k] = Inf; }
        for (int h = 0; h <= H; h++) { start[0, h, 0] = 0f; startFrom[0, h, 0] = (h, 0); }
        for (int b = 0; b < B; b++)
        {
            // Starts here: carry on from a segment's end at the same height, or step to any height (one edge).
            if (b > 0)
                for (int k = 0; k <= K; k++)
                {
                    float m = Inf; int mh = -1;
                    for (int h = 0; h <= H; h++) if (end[b, h, k] < m) { m = end[b, h, k]; mh = h; }
                    for (int h = 0; h <= H; h++)
                    {
                        if (end[b, h, k] < start[b, h, k]) { start[b, h, k] = end[b, h, k]; startFrom[b, h, k] = (h, k); }
                        if (k + 1 <= K && mh >= 0 && h != mh && m < start[b, h, k + 1]) { start[b, h, k + 1] = m; startFrom[b, h, k + 1] = (mh, k); }
                    }
                }
            if (b == B - 1) break;
            for (int h = 0; h <= H; h++)
                for (int k = 0; k < K; k++)
                {
                    float a0 = start[b, h, k];
                    if (float.IsInfinity(a0)) continue;
                    foreach (int sl in new[] { 0, 1, -1 })
                    {
                        float area = a0;
                        int hh = h;
                        for (int e = b + 1; e < B; e++)
                        {
                            int hn = hh + sl;
                            if (hn < 0 || hn > H) break;
                            if (Math.Min(hh, hn) < need[e - 1]) break;
                            area += 0.5f * (hh + hn);
                            hh = hn;
                            if (area < end[e, hh, k + 1]) { end[e, hh, k + 1] = area; endFrom[e, hh, k + 1] = (b, h, k); }
                        }
                    }
                }
        }
        var res = new SideResult { Area = new float[K + 1] };
        var endH = new int[K + 1];
        for (int k = 0; k <= K; k++)
        {
            res.Area[k] = Inf; endH[k] = -1;
            for (int h = 0; h <= H; h++) if (end[B - 1, h, k] < res.Area[k]) { res.Area[k] = end[B - 1, h, k]; endH[k] = h; }
        }
        res.Path = k =>
        {
            var pts = new List<(int B, int H)>();
            int b = B - 1, h = endH[k], kk = k;
            pts.Add((b, h));
            while (true)
            {
                var (sb, sh, sk) = endFrom[b, h, kk];
                pts.Add((sb, sh));
                if (sb == 0) break;
                var (fh, fk) = startFrom[sb, sh, sk];
                if (fh != sh) pts.Add((sb, fh));   // a vertical step
                b = sb; h = fh; kk = fk;
            }
            pts.Reverse();
            return pts;
        };
        return res;
    }

    /// <summary>Drops repeated points and points on a straight line between their neighbours.</summary>
    private static List<Vector2> Compress(List<Vector2> poly)
    {
        var p = new List<Vector2>();
        foreach (var v in poly) if (p.Count == 0 || (p[^1] - v).Length() > 1e-6f) p.Add(v);
        if (p.Count > 1 && (p[0] - p[^1]).Length() < 1e-6f) p.RemoveAt(p.Count - 1);
        bool changed = true;
        while (changed && p.Count > 3)
        {
            changed = false;
            for (int i = 0; i < p.Count; i++)
            {
                Vector2 a = p[(i + p.Count - 1) % p.Count], b = p[i], c = p[(i + 1) % p.Count];
                Vector2 d1 = b - a, d2 = c - b;
                if (MathF.Abs(d1.X * d2.Y - d1.Y * d2.X) < 1e-7f) { p.RemoveAt(i); changed = true; break; }
            }
        }
        return p;
    }

    /// <summary>The cut drawn on the skin (lifted a little more than the opening): the polygon's cells, filled.</summary>
    public static Piece CutMesh(List<Vector2> poly, Grid g, PodShell.Fit f, string name = "PodDoorCut")
    {
        var on = new bool[g.Nx, g.Ns];
        for (int i = 0; i < g.Nx; i++)
            for (int j = 0; j < g.Ns; j++)
                on[i, j] = PointIn(poly, new Vector2(g.X0 + (i + 0.5f) * g.Cell, g.S0 + (j + 0.5f) * g.Cell));
        return OpeningMesh(g with { On = on }, f, name, 0.007f);
    }

    public static bool PointIn(List<Vector2> poly, Vector2 q)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            if ((poly[i].Y > q.Y) != (poly[j].Y > q.Y) && q.X < (poly[j].X - poly[i].X) * (q.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    /// <summary>The opening as a mesh lying on the skin (lifted a few millimetres): one quad per cell.</summary>
    public static Piece OpeningMesh(Grid g, PodShell.Fit f, string name = "PodOpening", float lift = 0.004f)
    {
        var un = new Unroll(f);
        var p = new Piece { Name = name, Pool = Pool.Reference };
        p.NewChart();
        for (int i = 0; i < g.Nx; i++)
            for (int j = 0; j < g.Ns; j++)
            {
                if (!g.On[i, j]) continue;
                var c = new[] { (i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1) }
                    .Select(q => un.FromSkin(new Vector2(g.X0 + q.Item1 * g.Cell, g.S0 + q.Item2 * g.Cell), lift)).ToArray();
                var n = Vector3.Cross(c[1] - c[0], c[3] - c[0]);
                if (n.LengthSquared() < 1e-14f) continue;
                var mid = (c[0] + c[2]) / 2f;
                // Outward: away from the line along the mounting face's middle.
                var outward = new Vector3(0f, mid.Y - f.Y0, mid.Z - f.ZTop);
                n = Vector3.Normalize(Vector3.Dot(n, outward) >= 0 ? n : -n);
                int[] q4 = c.Select(v => p.Add(v, n, Palette.Uv(Cell.WingPaint, 0.5f, 0.5f))).ToArray();
                p.Quad(q4[0], q4[1], q4[2], q4[3]);
            }
        return p;
    }

    /// <summary>A door leaf: its outline on the unrolled skin (convex pieces), its hinge axis, how far it opens.</summary>
    public sealed record Leaf(string Name, List<List<Vector2>> Pieces, Vector3 HingeA, Vector3 HingeB, float OpenDeg, float Sign)
    {
        /// <summary>The leaf's pose, opened by <paramref name="frac"/> of its full angle (0 shut, 1 open).</summary>
        public PiecePose Pose(float frac)
        {
            var axis = Vector3.Normalize(HingeB - HingeA);
            var q = Quaternion.CreateFromAxisAngle(axis, Sign * frac * OpenDeg * MathF.PI / 180f);
            return new PiecePose(HingeA - Vector3.Transform(HingeA, q), q);
        }
    }

    /// <summary>
    /// Door phase 3, leaves and hinges. The cut (an x-monotone outline: a lower and an upper chain) is
    /// cut across at its corners into strips; neighbouring strips whose sides step by less than a
    /// quarter of their width join into one door section (a hinge with a gooseneck arm reaches a leaf
    /// edge that steps in a little). Each section opens as two leaves split along the middle of its
    /// span, each hinged along the pod at its outer edge (the chord between the edge's ends on the
    /// skin), swinging outward. Each leaf opens to the least angle from 90 to 150 degrees, in 5 degree
    /// steps, at which it keeps <paramref name="clear"/> from everything the gear sweeps.
    /// </summary>
    public static List<Leaf> Leaves(List<Vector2> cut, PodShell.Fit f, IReadOnlyList<Piece> pieces, IReadOnlyList<Dictionary<string, PiecePose>> poses, float clear = 0.03f)
    {
        var un = new Unroll(f);
        var xs = cut.Select(v => v.X).Distinct().OrderBy(x => x).ToList();
        xs = xs.Where((x, i) => i == 0 || x - xs[i - 1] > 1e-4f).ToList();
        // Strip i spans xs[i]..xs[i+1]: its lower and upper sides at either end.
        (float Lo, float Hi) SpanAt(float x)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int k = 0; k < cut.Count; k++)
            {
                Vector2 a = cut[k], b = cut[(k + 1) % cut.Count];
                if (MathF.Abs(b.X - a.X) < 1e-6f || x < MathF.Min(a.X, b.X) || x > MathF.Max(a.X, b.X)) continue;
                float s = a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X);
                lo = MathF.Min(lo, s); hi = MathF.Max(hi, s);
            }
            return (lo, hi);
        }
        var strips = new List<(float Xa, float Xb, float LoA, float HiA, float LoB, float HiB)>();
        for (int i = 0; i + 1 < xs.Count; i++)
        {
            float e = 1e-3f * (xs[i + 1] - xs[i]);
            var (la, ha) = SpanAt(xs[i] + e);
            var (lb, hb) = SpanAt(xs[i + 1] - e);
            strips.Add((xs[i], xs[i + 1], la, ha, lb, hb));
        }
        // Sections: runs of strips whose sides step only a little where they meet.
        var sections = new List<List<int>>();
        for (int i = 0; i < strips.Count; i++)
        {
            if (sections.Count > 0)
            {
                var p = strips[i - 1]; var c = strips[i];
                float w = MathF.Max(p.HiB - p.LoB, c.HiA - c.LoA);
                if (MathF.Abs(c.HiA - p.HiB) < 0.25f * w && MathF.Abs(c.LoA - p.LoB) < 0.25f * w) { sections[^1].Add(i); continue; }
            }
            sections.Add(new List<int> { i });
        }
        var sweep = SweepCells(pieces, poses, clear);
        var leaves = new List<Leaf>();
        int n = 0;
        // A leaf's best hinge and angle. Hinge choices, in order of preference: along the pod at the
        // outer edge; across the pod at the leaf's front edge, then its back edge (a hatch swinging
        // forward or aft). The angle is the least of 90 to 160 degrees at which no sample (off the
        // hinge band) is near the swept gear or back inside the pod's skin; failing that, the fewest such.
        (Leaf Leaf, float Deg, int Hits, string Kind) Choose(List<List<Vector2>> parts, float xa, float xb, float mid, float sh)
        {
            var centre = un.FromSkin(new Vector2(0.5f * (xa + xb), 0.5f * (mid + sh)));
            var hinges = new List<(string Kind, Vector3 A, Vector3 B)>
            {
                ("side", un.FromSkin(new Vector2(xa, sh)), un.FromSkin(new Vector2(xb, sh))),
                ("front", un.FromSkin(new Vector2(xb, mid)), un.FromSkin(new Vector2(xb, sh))),
                ("back", un.FromSkin(new Vector2(xa, mid)), un.FromSkin(new Vector2(xa, sh))),
            };
            (Leaf Leaf, float Deg, int Hits, string Kind)? pick = null;
            foreach (var (kind, ha, hb) in hinges)
            {
                if ((hb - ha).Length() < 0.05f) continue;
                var axis = Vector3.Normalize(hb - ha);
                float sign = 1f;
                {
                    var q = Quaternion.CreateFromAxisAngle(axis, 0.2f);
                    var moved = ha + Vector3.Transform(centre - ha, q);
                    if (un.E(moved) < un.E(centre)) sign = -1f;
                }
                var leaf = new Leaf("", parts, ha, hb, 90f, sign);
                var samples = LeafSamples(leaf, un).Where(v => DistToLine(v, ha, hb) > 2f * clear).ToList();
                for (float deg = 90f; deg <= 160f; deg += 5f)
                {
                    var pose = (leaf with { OpenDeg = deg }).Pose(1f);
                    int hits = samples.Count(v =>
                    {
                        var w = pose.Position + Vector3.Transform(v, pose.Rotation);
                        return sweep.Hit(w) || (w.Z < f.ZTop - 0.01f && un.E(w) < 0.97f);
                    });
                    if (pick is not { } pk || hits < pk.Hits) pick = (leaf with { OpenDeg = deg }, deg, hits, kind);
                    if (hits == 0) break;
                }
                if (pick is { Hits: 0 }) break;
            }
            return pick!.Value;
        }
        foreach (var sec in sections)
        {
            float lo = sec.Min(i => MathF.Min(strips[i].LoA, strips[i].LoB)), hi = sec.Max(i => MathF.Max(strips[i].HiA, strips[i].HiB));
            float mid = 0.5f * (lo + hi);
            float xa = strips[sec[0]].Xa, xb = strips[sec[^1]].Xb;
            foreach (int side in new[] { -1, 1 })
            {
                // The leaf: each strip's half on this side of the middle (a convex quadrilateral).
                var parts = new List<List<Vector2>>();
                foreach (int i in sec)
                {
                    var t = strips[i];
                    parts.Add(side < 0
                        ? new List<Vector2> { new(t.Xa, t.LoA), new(t.Xb, t.LoB), new(t.Xb, mid), new(t.Xa, mid) }
                        : new List<Vector2> { new(t.Xa, mid), new(t.Xb, mid), new(t.Xb, t.HiB), new(t.Xa, t.HiA) });
                }
                float sh = side < 0 ? lo : hi;
                var chosen = Choose(parts, xa, xb, mid, sh);
                // Still near the gear: try the leaf as two, split across the pod at its middle, each half
                // with its own hinge and angle; keep that if it does better.
                List<(Leaf Leaf, float Deg, int Hits, string Kind)> result = new() { chosen };
                if (chosen.Hits > 0 && xb - xa > 0.3f)
                {
                    float xm = 0.5f * (xa + xb);
                    const float Big = 1e3f;
                    var fore = parts.Select(q => Clip(q, new List<Vector2> { new(xm, -Big), new(Big, -Big), new(Big, Big), new(xm, Big) })).Where(q => q.Count >= 3).ToList();
                    var aft = parts.Select(q => Clip(q, new List<Vector2> { new(-Big, -Big), new(xm, -Big), new(xm, Big), new(-Big, Big) })).Where(q => q.Count >= 3).ToList();
                    var halves = new List<(Leaf Leaf, float Deg, int Hits, string Kind)> { Choose(aft, xa, xm, mid, sh), Choose(fore, xm, xb, mid, sh) };
                    if (halves.Sum(h => h.Hits) < chosen.Hits) result = halves;
                }
                foreach (var c in result)
                {
                    var leaf = c.Leaf with { Name = $"PodDoor{n++}" };
                    Notes.Add(c.Hits == 0 ? $"{leaf.Name}: {c.Kind} hinge, clear at {c.Deg} deg" : $"{leaf.Name}: {c.Kind} hinge, {c.Hits} samples still within the clearance at {c.Deg} deg");
                    leaves.Add(leaf);
                }
            }
        }
        return leaves;
    }

    public static readonly List<string> Notes = new();

    private static float DistToLine(Vector3 v, Vector3 a, Vector3 b)
    {
        var d = Vector3.Normalize(b - a);
        var r = v - a;
        return (r - d * Vector3.Dot(r, d)).Length();
    }

    /// <summary>Points over a leaf's surface (its pieces sampled on a grid, on the skin).</summary>
    private static List<Vector3> LeafSamples(Leaf leaf, Unroll un)
    {
        var pts = new List<Vector3>();
        foreach (var part in leaf.Pieces)
        {
            float lx = part.Min(q => q.X), hx = part.Max(q => q.X), ls = part.Min(q => q.Y), hs = part.Max(q => q.Y);
            for (int i = 0; i <= 8; i++)
                for (int j = 0; j <= 8; j++)
                {
                    var q = new Vector2(lx + (hx - lx) * i / 8f, ls + (hs - ls) * j / 8f);
                    if (PointIn(part, q) || i == 0 || j == 0 || i == 8 || j == 8) pts.Add(un.FromSkin(q));
                }
        }
        return pts;
    }

    /// <summary>The cells the gear's moving surfaces pass through over the poses, and a padded hit test.</summary>
    public sealed class Cells
    {
        private readonly HashSet<(int, int, int)> set = new();
        private readonly float cell;
        private readonly int pad;
        public Cells(float cell, float clear) { this.cell = cell; pad = (int)MathF.Ceiling(clear / cell); }
        public void Mark(Vector3 v) => set.Add(((int)MathF.Floor(v.X / cell), (int)MathF.Floor(v.Y / cell), (int)MathF.Floor(v.Z / cell)));
        /// <summary>A hit counting only swept cells in front of a plane (point, normal): a fitting's own
        /// moving parts behind its mounting face do not block a member leaving that face.</summary>
        public bool HitAhead(Vector3 v, Vector3 planePoint, Vector3 planeNormal)
        {
            int i = (int)MathF.Floor(v.X / cell), j = (int)MathF.Floor(v.Y / cell), k = (int)MathF.Floor(v.Z / cell);
            for (int a = -pad; a <= pad; a++) for (int b = -pad; b <= pad; b++) for (int c = -pad; c <= pad; c++)
                if (set.Contains((i + a, j + b, k + c)))
                {
                    var centre = new Vector3((i + a + 0.5f) * cell, (j + b + 0.5f) * cell, (k + c + 0.5f) * cell);
                    // Clearly in front: a cell straddling the face belongs to whatever is behind it.
                    if (Vector3.Dot(centre - planePoint, planeNormal) > 0.9f * cell) return true;
                }
            return false;
        }

        public bool Hit(Vector3 v)
        {
            int i = (int)MathF.Floor(v.X / cell), j = (int)MathF.Floor(v.Y / cell), k = (int)MathF.Floor(v.Z / cell);
            for (int a = -pad; a <= pad; a++) for (int b = -pad; b <= pad; b++) for (int c = -pad; c <= pad; c++)
                if (set.Contains((i + a, j + b, k + c))) return true;
            return false;
        }
    }

    public static Cells SweepCells(IReadOnlyList<Piece> pieces, IReadOnlyList<Dictionary<string, PiecePose>> poses, float clear, float cell = 0.03f)
    {
        var cells = new Cells(cell, clear);
        foreach (Piece p in pieces.Where(p => !Fixed.Contains(p.Name)))
            foreach (var pose in poses)
            {
                if (!pose.TryGetValue(p.Name, out var pp)) continue;
                for (int t = 0; t < p.Indices.Count; t += 3)
                {
                    Vector3 a = pp.Position + Vector3.Transform(p.Positions[p.Indices[t]], pp.Rotation);
                    Vector3 b = pp.Position + Vector3.Transform(p.Positions[p.Indices[t + 1]], pp.Rotation);
                    Vector3 c = pp.Position + Vector3.Transform(p.Positions[p.Indices[t + 2]], pp.Rotation);
                    float l = MathF.Max((b - a).Length(), MathF.Max((c - a).Length(), (c - b).Length()));
                    int m = Math.Max(1, (int)MathF.Ceiling(l / (0.5f * cell)));
                    for (int i = 0; i <= m; i++) for (int j = 0; j <= m - i; j++) cells.Mark(a + (b - a) * (i / (float)m) + (c - a) * (j / (float)m));
                }
            }
        return cells;
    }

    /// <summary>A leaf's mesh, shut, lying on the skin: each convex piece covered by grid cells clipped to it, mapped onto the skin.</summary>
    public static Piece LeafMesh(Leaf leaf, PodShell.Fit f, float lift = 0.002f)
    {
        var un = new Unroll(f);
        var p = new Piece { Name = leaf.Name, Pool = Pool.Reference };
        p.NewChart();
        float step = Math.Clamp(f.Len / 120f, 0.01f, 0.08f);
        foreach (var part in leaf.Pieces)
        {
            float lx = part.Min(q => q.X), hx = part.Max(q => q.X), ls = part.Min(q => q.Y), hs = part.Max(q => q.Y);
            int ni = Math.Max(1, (int)MathF.Ceiling((hx - lx) / step)), nj = Math.Max(1, (int)MathF.Ceiling((hs - ls) / step));
            for (int i = 0; i < ni; i++)
                for (int j = 0; j < nj; j++)
                {
                    var cellPoly = new List<Vector2>
                    {
                        new(lx + (hx - lx) * i / ni, ls + (hs - ls) * j / nj), new(lx + (hx - lx) * (i + 1) / ni, ls + (hs - ls) * j / nj),
                        new(lx + (hx - lx) * (i + 1) / ni, ls + (hs - ls) * (j + 1) / nj), new(lx + (hx - lx) * i / ni, ls + (hs - ls) * (j + 1) / nj),
                    };
                    var poly = Clip(cellPoly, part);
                    if (poly.Count < 3) continue;
                    var pts = poly.Select(q => un.FromSkin(q, lift)).ToArray();
                    var mid = pts.Aggregate(Vector3.Zero, (a, b) => a + b) / pts.Length;
                    var outward = new Vector3(0f, mid.Y - f.Y0, mid.Z - f.ZTop);
                    var nrm = Vector3.Cross(pts[1] - pts[0], pts[^1] - pts[0]);
                    if (nrm.LengthSquared() < 1e-14f) nrm = outward;
                    nrm = Vector3.Normalize(Vector3.Dot(nrm, outward) >= 0 ? nrm : -nrm);
                    int[] idx = pts.Select((v, k) => p.Add(v, nrm, Palette.Uv(Cell.WingPaint, 0.5f, 0.5f), poly[k])).ToArray();
                    for (int k = 1; k + 1 < idx.Length; k++) p.Tri(idx[0], idx[k], idx[k + 1]);
                }
        }
        return p;
    }

    /// <summary>Sutherland-Hodgman: a polygon clipped to a convex one (either winding).</summary>
    private static List<Vector2> Clip(List<Vector2> subject, List<Vector2> clip)
    {
        float area = 0f;
        for (int i = 0; i < clip.Count; i++) { var a = clip[i]; var b = clip[(i + 1) % clip.Count]; area += a.X * b.Y - b.X * a.Y; }
        float w = MathF.Sign(area);
        var output = subject;
        for (int e = 0; e < clip.Count && output.Count > 0; e++)
        {
            Vector2 a = clip[e], b = clip[(e + 1) % clip.Count];
            float Side(Vector2 q) => w * ((b.X - a.X) * (q.Y - a.Y) - (b.Y - a.Y) * (q.X - a.X));
            var input = output;
            output = new List<Vector2>();
            for (int i = 0; i < input.Count; i++)
            {
                Vector2 cur = input[i], prev = input[(i + input.Count - 1) % input.Count];
                float sc = Side(cur), sp = Side(prev);
                if (sc >= 0)
                {
                    if (sp < 0) output.Add(prev + (cur - prev) * (sp / (sp - sc)));
                    output.Add(cur);
                }
                else if (sp >= 0) output.Add(prev + (cur - prev) * (sp / (sp - sc)));
            }
        }
        return output;
    }

    // ---- Door phase 4: the hole in the skin, thick leaves, hinges ---------------------------------

    /// <summary>The skin's outward normal at (x, s), from the unrolled map's derivatives.</summary>
    private static Vector3 SkinNormal(Unroll un, Vector2 q, PodShell.Fit f)
    {
        float e = 1e-3f * MathF.Max(1f, f.Len);
        Vector3 dx = un.FromSkin(q + new Vector2(e, 0f)) - un.FromSkin(q - new Vector2(e, 0f));
        Vector3 ds = un.FromSkin(q + new Vector2(0f, e)) - un.FromSkin(q - new Vector2(0f, e));
        var n = Vector3.Cross(dx, ds);
        var p = un.FromSkin(q);
        var outward = new Vector3(0f, p.Y - f.Y0, p.Z - f.ZTop);
        if (n.LengthSquared() < 1e-14f) n = outward;
        return Vector3.Normalize(Vector3.Dot(n, outward) >= 0f ? n : -n);
    }

    /// <summary>
    /// The pod's curved skin with the door cut taken out, cut exactly along the outline (the leaves
    /// are built from the same unrolled coordinates, so their edges meet the hole's). The skin's grid
    /// (stations along the pod by angle round it) gets extra stations at the cut's corners; inside each
    /// strip the cut's sides are straight lines in (x, s), so every grid cell is clipped to the two
    /// half-planes outside the cut. One chart, in the unrolled coordinates.
    /// </summary>
    public static Piece SkinWithCut(PodShell.Fit f, PodSpec spec, List<Vector2> cut, string name = "PodSkin")
    {
        var un = new Unroll(f);
        var p = new Piece { Name = name, Pool = Pool.Reference };
        p.NewChart();
        int ns = Lod.Game ? Math.Max(24, 3 * spec.Stations / 4) : spec.Stations, na = Lod.Game ? Math.Max(12, spec.Around / 2) : spec.Around;
        int nn = Math.Max(4, ns / 4), nm = Math.Max(1, (int)(ns * f.Mid / f.Len)), nt = Math.Max(4, ns - nn - nm);
        var xs = Enumerable.Range(0, nn).Select(i => f.X0 - f.Nose * (1f - MathF.Cos(0.5f * MathF.PI * i / nn)))
            .Concat(Enumerable.Range(0, nm).Select(i => f.X0 - f.Nose - f.Mid * i / nm))
            .Concat(Enumerable.Range(0, nt + 1).Select(i => f.X0 - f.Nose - f.Mid - f.Tail * i / nt))
            .Concat(cut.Select(v => v.X)).Distinct().OrderBy(x => x).ToList();
        xs = xs.Where((x, i) => i == 0 || x - xs[i - 1] > 1e-4f).ToList();
        float cx0 = cut.Count > 0 ? cut.Min(v => v.X) : 0f, cx1 = cut.Count > 0 ? cut.Max(v => v.X) : 0f;
        (float Lo, float Hi) SpanAt(float x)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int k = 0; k < cut.Count; k++)
            {
                Vector2 a = cut[k], b = cut[(k + 1) % cut.Count];
                if (MathF.Abs(b.X - a.X) < 1e-6f || x < MathF.Min(a.X, b.X) || x > MathF.Max(a.X, b.X)) continue;
                float s = a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X);
                lo = MathF.Min(lo, s); hi = MathF.Max(hi, s);
            }
            return (lo, hi);
        }
        void Emit(List<Vector2> poly)
        {
            if (poly.Count < 3) return;
            var idx = poly.Select(q => p.Add(un.FromSkin(q), SkinNormal(un, q, f), Palette.Uv(Cell.WingPaint, 0.5f, 0.5f), q - new Vector2(f.X0, 0f))).ToArray();
            for (int k = 1; k + 1 < idx.Length; k++) p.Tri(idx[0], idx[k], idx[k + 1]);
        }
        for (int i = 0; i + 1 < xs.Count; i++)
        {
            float xa = xs[i], xb = xs[i + 1];
            bool inCut = cut.Count > 0 && xa >= cx0 - 1e-5f && xb <= cx1 + 1e-5f;
            float e = 1e-3f * (xb - xa);
            var (la, ha) = inCut ? SpanAt(xa + e) : (0f, 0f);
            var (lb, hb) = inCut ? SpanAt(xb - e) : (0f, 0f);
            for (int j = 0; j < na; j++)
            {
                float a0 = MathF.PI * j / na, a1 = MathF.PI * (j + 1) / na;
                Vector2 S(float x, float a) => new(x, (un.ArcAt(a) - un.HalfArc) * f.G(x));
                var quad = new List<Vector2> { S(xa, a0), S(xb, a0), S(xb, a1), S(xa, a1) };
                if (!inCut) { Emit(quad); continue; }
                // Below the cut: s <= lo(x); above it: s >= hi(x). Each a half-plane, clipped by a big quad.
                const float Big = 1e3f;
                Emit(Clip(quad, new List<Vector2> { new(xa, la), new(xa, -Big), new(xb, -Big), new(xb, lb) }));
                Emit(Clip(quad, new List<Vector2> { new(xa, ha), new(xb, hb), new(xb, Big), new(xa, Big) }));
            }
        }
        return p;
    }

    /// <summary>Thickness of a pod's door leaves and its hinge sizes, from the pod's size.</summary>
    public static float LeafThickness(PodShell.Fit f) => Math.Clamp(0.012f * MathF.Max(f.W, f.D), 0.008f, 0.035f);

    /// <summary>
    /// A leaf with thickness: the outer face flush with the skin, the inner face the thickness in from
    /// it, side walls along its outline (not between its own parts), and its half of each hinge (a
    /// knuckle on the hinge axis and an arm from it to the leaf's inner face). Bake detail adds rivet
    /// rows along the leaf's edges.
    /// </summary>
    public static Piece ThickLeaf(Leaf leaf, PodShell.Fit f)
    {
        var un = new Unroll(f);
        float t = LeafThickness(f);
        var p = new Piece { Name = leaf.Name, Pool = Pool.Reference };
        float step = Math.Clamp(f.Len / (Lod.Game ? 40f : 120f), 0.01f, 0.12f);
        foreach (float depth in new[] { 0f, -t })
        {
            p.NewChart();
            foreach (var part in leaf.Pieces)
            {
                float lx = part.Min(q => q.X), hx = part.Max(q => q.X), ls = part.Min(q => q.Y), hs = part.Max(q => q.Y);
                int ni = Math.Max(1, (int)MathF.Ceiling((hx - lx) / step)), nj = Math.Max(1, (int)MathF.Ceiling((hs - ls) / step));
                for (int i = 0; i < ni; i++)
                    for (int j = 0; j < nj; j++)
                    {
                        var cellPoly = new List<Vector2>
                        {
                            new(lx + (hx - lx) * i / ni, ls + (hs - ls) * j / nj), new(lx + (hx - lx) * (i + 1) / ni, ls + (hs - ls) * j / nj),
                            new(lx + (hx - lx) * (i + 1) / ni, ls + (hs - ls) * (j + 1) / nj), new(lx + (hx - lx) * i / ni, ls + (hs - ls) * (j + 1) / nj),
                        };
                        var poly = Clip(cellPoly, part);
                        if (poly.Count < 3) continue;
                        var idx = poly.Select(q =>
                        {
                            var n = SkinNormal(un, q, f);
                            var uv = depth == 0f ? q : new Vector2(q.X, q.Y) + new Vector2(0f, 0f);
                            return p.Add(un.FromSkin(q) + n * depth, depth == 0f ? n : -n, Palette.Uv(Cell.WingPaint, 0.5f, 0.5f), uv);
                        }).ToArray();
                        for (int k = 1; k + 1 < idx.Length; k++) p.Tri(idx[0], idx[k], idx[k + 1]);
                    }
            }
        }
        // Side walls: outline edges of the parts that no other part shares.
        var edges = new List<(Vector2 A, Vector2 B)>();
        foreach (var part in leaf.Pieces)
            for (int k = 0; k < part.Count; k++) edges.Add((part[k], part[(k + 1) % part.Count]));
        bool Shared((Vector2 A, Vector2 B) e) => edges.Count(o => OnSegment(e.A, o) && OnSegment(e.B, o) || OnSegment(o.A, e) && OnSegment(o.B, e)) > 1;
        p.NewChart();
        float run = 0f;
        foreach (var e in edges.Where(e => (e.B - e.A).Length() > 1e-5f && !Shared(e)))
        {
            int m = Math.Max(1, (int)MathF.Ceiling((e.B - e.A).Length() / step));
            for (int k = 0; k < m; k++)
            {
                Vector2 q0 = Vector2.Lerp(e.A, e.B, k / (float)m), q1 = Vector2.Lerp(e.A, e.B, (k + 1) / (float)m);
                Vector3 n0 = SkinNormal(un, q0, f), n1 = SkinNormal(un, q1, f);
                Vector3 o0 = un.FromSkin(q0), o1 = un.FromSkin(q1), i0 = o0 - n0 * t, i1 = o1 - n1 * t;
                var side = Vector3.Cross(o1 - o0, n0);
                // Facing out of the leaf: away from the leaf's middle on the skin.
                var mid2 = leaf.Pieces.SelectMany(q => q).Aggregate(Vector2.Zero, (a, b) => a + b) / leaf.Pieces.Sum(q => q.Count);
                var away = un.FromSkin(0.5f * (q0 + q1)) - un.FromSkin(mid2);
                if (side.LengthSquared() < 1e-14f) continue;
                side = Vector3.Normalize(Vector3.Dot(side, away) >= 0f ? side : -side);
                float l = (o1 - o0).Length();
                int a = p.Add(o0, side, Palette.Uv(Cell.WingPaint, 0.5f, 0.5f), new Vector2(run, 0f));
                int b = p.Add(o1, side, Palette.Uv(Cell.WingPaint, 0.5f, 0.5f), new Vector2(run + l, 0f));
                int c = p.Add(i1, side, Palette.Uv(Cell.WingPaint, 0.5f, 0.5f), new Vector2(run + l, t));
                int d = p.Add(i0, side, Palette.Uv(Cell.WingPaint, 0.5f, 0.5f), new Vector2(run, t));
                p.Quad(a, b, c, d);
                run += l;
            }
        }
        // The leaf's half of the hinges: knuckles on the axis, an arm from each to the inner face.
        foreach (var (at, toLeaf, _) in HingeStations(leaf, un, f))
        {
            float r = HingeRadius(f);
            Vector3 ax = Vector3.Normalize(leaf.HingeB - leaf.HingeA);
            Prims.Cylinder(p, at - ax * (0.9f * r), at + ax * (0.9f * r), r, Lod.Game ? 8 : 16, Cell.Steel);
            if ((toLeaf - at).Length() > r)
                Prims.Beam(p, at, toLeaf, 0.6f * r, 0.35f * r, ax, Cell.WingPaint);
            if (Lod.Bake)
                foreach (float sg in new[] { -1f, 1f })
                    BakeDetail.Rivet(p, (toLeaf + ax * (sg * 0.4f * r)) / HydraulicSpec.InchF, Vector3.Normalize(toLeaf - at), 0.09375f);
        }
        LeafDetail(p, leaf, f);
        return p;
    }

    private static bool OnSegment(Vector2 q, (Vector2 A, Vector2 B) s)
    {
        Vector2 d = s.B - s.A;
        float l2 = d.LengthSquared();
        if (l2 < 1e-12f) return (q - s.A).Length() < 1e-5f;
        float u = Vector2.Dot(q - s.A, d) / l2;
        return u >= -1e-4f && u <= 1 + 1e-4f && (s.A + d * u - q).Length() < 1e-5f;
    }

    public static float HingeRadius(PodShell.Fit f) => Math.Clamp(0.012f * MathF.Max(f.W, f.D), 0.008f, 0.04f);

    /// <summary>
    /// Where a leaf's hinges sit: 2 to 5 along its hinge axis (about one per 0.6 m, inset from the ends),
    /// each with the point on the leaf's inner face its arm reaches and the point inside the pod's skin
    /// its bracket reaches.
    /// </summary>
    public static List<(Vector3 At, Vector3 ToLeaf, Vector3 ToPod)> HingeStations(Leaf leaf, Unroll un, PodShell.Fit f)
    {
        float t = LeafThickness(f);
        Vector3 a = leaf.HingeA, b = leaf.HingeB;
        float len = (b - a).Length();
        int n = Math.Clamp((int)MathF.Round(len / 0.6f), 2, 5);
        var outp = new List<(Vector3, Vector3, Vector3)>();
        var pts = leaf.Pieces.SelectMany(q => q).ToList();
        for (int i = 0; i < n; i++)
        {
            float u = (i + 0.5f) / n;
            Vector3 at = Vector3.Lerp(a, b, u);
            // The leaf point nearest the axis point (on its inner face), searched over the leaf's outline.
            Vector3 best = at; float bd = float.MaxValue; Vector2 bq = Vector2.Zero;
            foreach (var part in leaf.Pieces)
                for (int k = 0; k < part.Count; k++)
                    for (int m = 0; m <= 8; m++)
                    {
                        var q = Vector2.Lerp(part[k], part[(k + 1) % part.Count], m / 8f);
                        var v = un.FromSkin(q) - SkinNormal(un, q, f) * t;
                        float d = (v - at).Length();
                        if (d < bd) { bd = d; best = v; bq = q; }
                    }
            // The pod side: from the axis point, in through the skin by three leaf thicknesses.
            var skinN = SkinNormal(un, bq, f);
            Vector3 toPod = at - skinN * (3f * t);
            outp.Add((at, best, toPod));
        }
        return outp;
    }

    /// <summary>The pod's halves of every leaf's hinges (fixed to the pod): a bracket from inside the skin to a pair of knuckles either side of the leaf's.</summary>
    public static Piece PodHinges(IEnumerable<Leaf> leaves, PodShell.Fit f, string name = "PodHinges")
    {
        var un = new Unroll(f);
        var p = new Piece { Name = name, Pool = Pool.Reference };
        float r = HingeRadius(f);
        foreach (var leaf in leaves)
        {
            Vector3 ax = Vector3.Normalize(leaf.HingeB - leaf.HingeA);
            foreach (var (at, _, toPod) in HingeStations(leaf, un, f))
            {
                foreach (float sg in new[] { -1f, 1f })
                {
                    Vector3 c = at + ax * (sg * 1.5f * r);
                    Prims.Cylinder(p, c - ax * (0.55f * r), c + ax * (0.55f * r), r, Lod.Game ? 8 : 16, Cell.Steel);
                    Prims.Beam(p, c, toPod + ax * (sg * 1.5f * r), 0.5f * r, 0.35f * r, ax, Cell.Primer);
                }
                // The pin through all three knuckles (bake: its head and nut).
                if (Lod.Bake)
                    Prims.Cylinder(p, at - ax * (2.2f * r), at + ax * (2.2f * r), 0.35f * r, 10, Cell.Steel);
            }
        }
        return p;
    }

    // ---- Pod details (bake only): rivets, seams, mounting bolts -----------------------------------

    private const float In = HydraulicSpec.InchF;

    /// <summary>Rivet diameter (inches) for a pod: 3/32 in on small pods up to 3/16 in on the largest.</summary>
    private static float RivetD(PodShell.Fit f) => Math.Clamp(0.09375f * MathF.Max(f.W, f.D) / 0.5f, 0.09375f, 0.1875f);

    /// <summary>
    /// The shell's bake detail (nothing at <c>Lod.Game</c>): a rivet row 25 mm outside the door cut all
    /// round (the doubler that frames the hole); skin seams round the pod every 0.6 m or so (a raised lap
    /// strip 3 mm proud and 25 mm wide, with a rivet row along it), stopping at the cut; a bolt row
    /// along both edges of the mounting face, 25 mm in.
    /// </summary>
    public static void ShellDetail(Piece p, PodShell.Fit f, List<Vector2> cut)
    {
        if (!Lod.Bake) return;
        var un = new Unroll(f);
        float rd = RivetD(f), pitch = MathF.Max(0.04f, 8f * rd * In);
        bool InCut(Vector2 q) => cut.Count >= 3 && PointIn(cut, q);
        // Round the cut: outward offset of each edge.
        if (cut.Count >= 3)
        {
            float area = 0f;
            for (int k = 0; k < cut.Count; k++) { var a = cut[k]; var b = cut[(k + 1) % cut.Count]; area += a.X * b.Y - b.X * a.Y; }
            float w = MathF.Sign(area);
            for (int k = 0; k < cut.Count; k++)
            {
                Vector2 a = cut[k], b = cut[(k + 1) % cut.Count], e = b - a;
                float len = e.Length();
                if (len < 1e-4f) continue;
                var nrm = w * new Vector2(e.Y, -e.X) / len;
                int m = Math.Max(1, (int)(len / pitch));
                for (int i = 0; i <= m; i++)
                {
                    var q = a + e * (i / (float)m) + nrm * 0.025f;
                    if (InCut(q) || f.G(q.X) < 0.05f) continue;
                    BakeDetail.Rivet(p, un.FromSkin(q) / In, SkinNormal(un, q, f), rd);
                }
            }
        }
        // Seams round the pod.
        int rings = Math.Max(1, (int)(f.Len / 0.6f));
        for (int r = 1; r < rings; r++)
        {
            float x = f.X0 - f.Len * r / rings;
            if (f.G(x) < 0.15f) continue;
            float half = un.HalfArc * f.G(x);
            int m = Math.Max(4, (int)(2f * half / pitch));
            Vector3? prev = null;
            for (int i = 0; i <= m; i++)
            {
                var q = new Vector2(x, -half + 2f * half * i / m);
                if (InCut(q)) { prev = null; continue; }
                var n = SkinNormal(un, q, f);
                var at = un.FromSkin(q);
                if (prev is { } pv && (at - pv).Length() > 1e-4f)
                    Prims.Beam(p, pv + n * 0.0015f, at + n * 0.0015f, 0.0125f, 0.0015f, Vector3.Cross(n, Vector3.Normalize(at - pv)), Cell.WingPaint);
                prev = at;
                if (i % 2 == 0) BakeDetail.Rivet(p, (at + n * 0.003f) / In, n, rd);
            }
        }
        // Mounting face: bolts along both edges, 25 mm in.
        var size = Hardware.An.OrderBy(a => Math.Abs(a.Dash - Math.Clamp((int)MathF.Round(16f * 1.5f * rd), 3, 8))).First();
        int nb = Math.Max(2, (int)(f.Len / 0.15f));
        for (int i = 1; i < nb; i++)
        {
            float x = f.X0 - f.Len * i / nb;
            float w = f.At(x).W - 0.025f;
            if (w < 0.05f) continue;
            foreach (float sg in new[] { -1f, 1f })
                BakeDetail.FaceBolt(p, new Vector3(x, f.Y0 + sg * w, f.ZTop) / In, Vector3.UnitZ, size);
        }
    }

    /// <summary>A leaf's bake detail: a rivet row 20 mm in from its outline (its skin riveted to its frame).</summary>
    public static void LeafDetail(Piece p, Leaf leaf, PodShell.Fit f)
    {
        if (!Lod.Bake) return;
        var un = new Unroll(f);
        float rd = RivetD(f), pitch = MathF.Max(0.04f, 8f * rd * In);
        var all = leaf.Pieces;
        var edges = new List<(Vector2 A, Vector2 B)>();
        foreach (var part in all) for (int k = 0; k < part.Count; k++) edges.Add((part[k], part[(k + 1) % part.Count]));
        bool Shared((Vector2 A, Vector2 B) e) => edges.Count(o => OnSegment(e.A, o) && OnSegment(e.B, o) || OnSegment(o.A, e) && OnSegment(o.B, e)) > 1;
        bool Inside(Vector2 q) => all.Any(part => PointIn(part, q));
        foreach (var e in edges.Where(e => (e.B - e.A).Length() > 0.05f && !Shared(e)))
        {
            var d = e.B - e.A;
            float len = d.Length();
            var n1 = new Vector2(d.Y, -d.X) / len;
            var mid = 0.5f * (e.A + e.B);
            var inward = Inside(mid + n1 * 0.02f) ? n1 : -n1;
            int m = Math.Max(1, (int)((len - 0.04f) / pitch));
            for (int i = 0; i <= m; i++)
            {
                var q = e.A + d * ((0.02f + (len - 0.04f) * i / m) / len) + inward * 0.02f;
                if (!Inside(q)) continue;
                BakeDetail.Rivet(p, un.FromSkin(q) / In, SkinNormal(un, q, f), rd);
            }
        }
    }
}
