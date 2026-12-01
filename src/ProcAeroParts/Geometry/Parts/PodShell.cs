using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// The streamlined pod a gear stows into (owner, 2026-11-19: "making the pods much more conformal? they
/// will need to be aerodynamic ... the shell first and then the doors then finally add a frame after
/// that, then details"). docs/parts/15_gear_pod.md.
///
/// The pod hangs below a flat mounting face (where it attaches to the vehicle, as a surface-attached
/// part) and is a half-body along the flight direction (+X in the gear's frame: the nose gear swings
/// forward to +X, the aft-retracting mains to -X): an elliptical nose at the front, a
/// straight middle and a tail cone that closes smoothly to a point (a cubic that leaves the middle
/// and meets the axis with no slope). Seen from above and from the side the outline is the same curve,
/// scaled by the half width W and the depth D. Each cross-section is the lower half of a superellipse,
/// exponent <see cref="PodSpec.Exponent"/>, under the mounting face.
///
/// Fitting: every vertex of the stowed gear and its airframe fittings, grown by the clearance, must be
/// inside. Over a search of where the nose ends and the tail starts, the nose and tail lengths and the
/// depth-to-width ratio, the pod of least volume wins, subject to the nose being at least
/// <see cref="PodSpec.NoseRatio"/> and the tail at least <see cref="PodSpec.TailRatio"/> times the
/// pod's larger half size (W or D), which keeps the tail's steepest slope (1.5 D over its length) at about 31 degrees.
/// Metres, gear frame.
/// </summary>
public sealed record PodSpec(float Clearance = 0.03f, float Exponent = 2.4f, float NoseRatio = 1.0f, float TailRatio = 2.5f, int Stations = 48, int Around = 32);

public static class PodShell
{
    /// <summary>
    /// A fitted pod: nose tip at X0 (the front, the pod runs back to -X from there), nose, middle and tail lengths, centreline at Y0, mounting face at
    /// ZTop, half width W and depth D along the middle.
    /// </summary>
    public sealed record Fit(float X0, float Nose, float Mid, float Tail, float Y0, float ZTop, float W, float D, float Exponent)
    {
        public float Len => Nose + Mid + Tail;
        public float Volume => W * D * Shape.AreaFactor(Exponent) * (Nose * 2f / 3f + Mid + Tail * 13f / 35f);
        public float FinenessW => Len / (2f * W);
        public float FinenessD => Len / (2f * D);
        public float G(float x) => Shape.G(X0 - x, Nose, Mid, Tail);

        /// <summary>Half width and depth at x (zero outside the pod).</summary>
        public (float W, float D) At(float x)
        {
            float g = G(x);
            return (W * g, D * g);
        }
    }

    public static class Shape
    {
        /// <summary>The outline's scale at distance s behind the nose tip: elliptical nose, 1 along the middle, smooth cubic tail.</summary>
        public static float G(float s, float nose, float mid, float tail)
        {
            if (s <= 0f) return 0f;
            if (s < nose) { float t = 1f - s / nose; return MathF.Sqrt(MathF.Max(0f, 1f - t * t)); }
            s -= nose;
            if (s <= mid) return 1f;
            s -= mid;
            if (s >= tail) return 0f;
            float u = s / tail;
            return 1f - 3f * u * u + 2f * u * u * u;
        }

        /// <summary>Area of the full superellipse |y|^p + |z|^p = 1, over 4 (so a half is 2x this).</summary>
        public static float AreaFactor(float p)
        {
            static float Gamma(float z) => MathF.Exp(LogGamma(z));
            return Gamma(1f + 1f / p) * Gamma(1f + 1f / p) / Gamma(1f + 2f / p) * 4f / 2f;
        }

        private static float LogGamma(float z)
        {
            // Lanczos, good to many digits for z > 0.5.
            double[] c = { 676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059, 12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7 };
            double x = z - 1, a = 0.99999999999980993, t = x + 7.5;
            for (int i = 0; i < 8; i++) a += c[i] / (x + i + 1);
            return (float)(0.5 * Math.Log(2 * Math.PI) + (x + 0.5) * Math.Log(t) - t + Math.Log(a));
        }
    }

    /// <summary>
    /// The pod round the given points (the stowed gear and its fittings, gear frame): a coarse grid,
    /// refined three times round the best, over where the nose ends and the tail starts, the nose and
    /// tail lengths and the depth-to-width ratio.
    /// </summary>
    public static Fit Solve(IReadOnlyList<Vector3> pts, PodSpec spec)
    {
        // Solved in s = -x (distance back from the front), then turned round.
        var f = SolveBack(pts.Select(v => new Vector3(-v.X, v.Y, v.Z)).ToList(), spec);
        return f with { X0 = -f.X0 };
    }

    private static Fit SolveBack(IReadOnlyList<Vector3> pts, PodSpec spec)
    {
        float c = spec.Clearance, p = spec.Exponent;
        // The mounting face sits a frame's depth above the stowed gear (plus the clearance): the pod's
        // deck beams run under it (PodFrame). The depth is the frame's rule on a first guess at the
        // pod's size, the points' half width or depth.
        float guess = MathF.Max(0.5f * (pts.Max(v => v.Y) - pts.Min(v => v.Y)), pts.Max(v => v.Z) - pts.Min(v => v.Z));
        float zTop = pts.Max(v => v.Z) + c + Math.Clamp(0.03f * guess, 0.025f, 0.09f);
        float xmin = pts.Min(v => v.X) - c, xmax = pts.Max(v => v.X) + c;
        float y0 = 0.5f * (pts.Min(v => v.Y) + pts.Max(v => v.Y));
        var bind = Thin(pts, c, y0, zTop);
        float span = xmax - xmin;
        float s0 = MathF.Max(bind.Max(q => q.AY), bind.Max(q => q.DZ));   // a first guess at the size

        Fit? Try(float a, float b, float nose, float tail, float k)
        {
            if (b < a || nose <= 0f || tail <= 0f) return null;
            float x0 = a - nose;
            float need = 0f;
            foreach (var (x, ay, dz) in bind)
            {
                float g = Shape.G(x - x0, nose, b - a, tail);
                if (g <= 1e-4f) return null;
                float r = MathF.Pow(MathF.Pow(ay, p) + MathF.Pow(dz / k, p), 1f / p) / g;
                if (r > need) need = r;
            }
            var f = new Fit(x0, nose, b - a, tail, y0, zTop, need, k * need, p);
            float size = MathF.Max(f.W, f.D);
            if (nose < spec.NoseRatio * size || tail < spec.TailRatio * size) return null;
            return f;
        }

        Fit? best = null;
        (float A, float B, float N, float T, float K) at = (xmin + 0.3f * span, xmax - 0.3f * span, 1.5f * s0, 4.5f * s0, 1f);
        foreach (int round in new[] { 0, 1, 2, 3 })
        {
            float sc = MathF.Pow(3f, -round);
            float sa = 0.15f * span * sc, sn = 0.5f * s0 * sc, sk = 0.25f * sc;
            var c0 = at;
            for (int i = -4; i <= 4; i++)
                for (int j = -4; j <= 4; j++)
                    for (int n = -3; n <= 3; n++)
                        for (int t = -3; t <= 3; t++)
                            for (int m = -3; m <= 3; m++)
                            {
                                float k = c0.K + m * sk;
                                if (k < 0.25f || k > 3f) continue;
                                var f = Try(c0.A + i * sa, c0.B + j * sa, c0.N + n * sn, c0.T + 2f * t * sn, k);
                                if (f == null) continue;
                                if (best == null || f.Volume < best.Volume) { best = f; at = (c0.A + i * sa, c0.B + j * sa, c0.N + n * sn, c0.T + 2f * t * sn, k); }
                            }
        }
        // Fallback: grow the nose and tail until the ratios hold.
        for (float g = 2f; best == null && g < 50f; g *= 1.3f)
            best = Try(xmin + 0.3f * span, xmax - 0.3f * span, g * s0, 3f * g * s0, 1f);
        return best!;
    }

    private static List<(float X, float AY, float DZ)> Thin(IReadOnlyList<Vector3> pts, float c, float y0, float zTop)
    {
        float xmin = pts.Min(v => v.X), xmax = pts.Max(v => v.X);
        int n = 120;
        float dx = MathF.Max(1e-3f, (xmax - xmin) / n);
        var slices = new Dictionary<int, List<(float AY, float DZ)>>();
        foreach (var v in pts)
        {
            int i = (int)((v.X - xmin) / dx);
            if (!slices.TryGetValue(i, out var l)) slices[i] = l = new();
            l.Add((MathF.Abs(v.Y - y0) + c, MathF.Max(0f, zTop - v.Z) + c));
        }
        var outp = new List<(float, float, float)>();
        foreach (var (i, l) in slices)
        {
            // The slice's outline in (|y|, depth): keep points not dominated by another in both.
            var keep = l.OrderByDescending(q => q.AY).ToList();
            float bestDz = -1f;
            foreach (var q in keep)
                if (q.DZ > bestDz) { bestDz = q.DZ; foreach (float xe in new[] { xmin + i * dx - c, xmin + (i + 1) * dx + c }) outp.Add((xe, q.AY, q.DZ)); }
        }
        return outp;
    }

    /// <summary>The shell's mesh: the curved skin (one chart, unrolled) and the flat mounting face (one chart).</summary>
    /// <summary>The shell: the curved skin (unless <paramref name="skin"/> is false: PodDoors.SkinWithCut builds it with the door cut out) and the flat mounting face.</summary>
    public static Piece Build(Fit f, PodSpec spec, string name = "PodShell", bool skin = true)
    {
        var piece = new Piece { Name = name, Pool = Pool.Reference };
        int ns = Lod.Game ? Math.Max(24, 3 * spec.Stations / 4) : spec.Stations, na = Lod.Game ? Math.Max(12, spec.Around / 2) : spec.Around;
        // Stations: closer on the nose (where the outline turns fastest), even along the middle and tail.
        int nn = Math.Max(4, ns / 4), nm = Math.Max(1, (int)(ns * f.Mid / f.Len)), nt = Math.Max(4, ns - nn - nm);
        var xs = Enumerable.Range(0, nn).Select(i => f.X0 - f.Nose * (1f - MathF.Cos(0.5f * MathF.PI * i / nn)))
            .Concat(Enumerable.Range(0, nm).Select(i => f.X0 - f.Nose - f.Mid * i / nm))
            .Concat(Enumerable.Range(0, nt + 1).Select(i => f.X0 - f.Nose - f.Mid - f.Tail * i / nt)).ToArray();
        ns = xs.Length - 1;
        float p = f.Exponent;
        // Section point at angle a from +Y round under to -Y (a in 0..pi), unit superellipse.
        (float Y, float Z) Sec(float a)
        {
            float cy = MathF.Cos(a), sz = MathF.Sin(a);
            return (MathF.Sign(cy) * MathF.Pow(MathF.Abs(cy), 2f / p), -MathF.Pow(MathF.Abs(sz), 2f / p));
        }
        Vector3 Pt(float x, float a)
        {
            var (w, d) = f.At(x);
            var (y, z) = Sec(a);
            return new Vector3(x, f.Y0 + w * y, f.ZTop + d * z);
        }
        if (skin)
        {
            // Skin: grid of stations x angles. Normals from the surface's partial derivatives.
            piece.NewChart();
            var idx = new int[ns + 1, na + 1];
            // Unwrap: v along the length (metres), u the arc length round the fullest section, scaled per
            // station by the section's size (a cone-like unroll; the stretch is at the thin ends).
            var arcs = new float[na + 1];
            for (int j = 1; j <= na; j++)
            {
                var (y0, z0) = Sec(MathF.PI * (j - 1) / na); var (y1, z1) = Sec(MathF.PI * j / na);
                arcs[j] = arcs[j - 1] + MathF.Sqrt((f.W * (y1 - y0)) * (f.W * (y1 - y0)) + (f.D * (z1 - z0)) * (f.D * (z1 - z0)));
            }
            for (int i = 0; i <= ns; i++)
                for (int j = 0; j <= na; j++)
                {
                    float a = MathF.PI * j / na, x = xs[i];
                    float ex = MathF.Max(1e-3f, 1e-3f * f.Len);
                    Vector3 p0 = Pt(x, a);
                    Vector3 tx = Pt(Math.Clamp(x + ex, f.X0 - f.Len, f.X0), a) - Pt(Math.Clamp(x - ex, f.X0 - f.Len, f.X0), a);
                    // Round the section: one-sided at the top edges (the section is mirror-symmetric about
                    // them, so a central difference there cancels to nothing).
                    float da = 1e-3f;
                    Vector3 ta = Pt(x, MathF.Min(MathF.PI, a + da)) - Pt(x, MathF.Max(0f, a - da));
                    Vector3 nrm = Vector3.Cross(ta, tx);
                    if (nrm.LengthSquared() < 1e-14f) nrm = new Vector3(i == 0 ? 1f : -1f, 0f, 0f);
                    // Outward: away from the pod's axis line.
                    var axisPt = new Vector3(x, f.Y0, f.ZTop - 0.5f * f.At(x).D);
                    if (Vector3.Dot(nrm, p0 - axisPt) < 0 && i > 0 && i < ns) nrm = -nrm;
                    float gs = f.G(x);
                    var uv2 = new Vector2((arcs[j] - 0.5f * arcs[na]) * MathF.Max(gs, 0.05f), f.X0 - x);
                    idx[i, j] = piece.Add(p0, nrm, Palette.Uv(Cell.WingPaint, (float)j / na, (float)i / ns), uv2);
                }
            for (int i = 0; i < ns; i++)
                for (int j = 0; j < na; j++)
                    piece.Quad(idx[i, j], idx[i, j + 1], idx[i + 1, j + 1], idx[i + 1, j]);
        }
        // Mounting face: the top outline (y = +-w(x)) filled flat, facing up.
        piece.NewChart();
        var top = new List<(int L, int R)>();
        for (int i = 0; i <= ns; i++)
        {
            var (w, _) = f.At(xs[i]);
            int l = piece.Add(new Vector3(xs[i], f.Y0 + w, f.ZTop), Vector3.UnitZ, Palette.Uv(Cell.WingPaint, 0f, (float)i / ns), new Vector2(w, f.X0 - xs[i]));
            int r = piece.Add(new Vector3(xs[i], f.Y0 - w, f.ZTop), Vector3.UnitZ, Palette.Uv(Cell.WingPaint, 1f, (float)i / ns), new Vector2(-w, f.X0 - xs[i]));
            top.Add((l, r));
        }
        for (int i = 0; i < ns; i++)
            piece.Quad(top[i].R, top[i].L, top[i + 1].L, top[i + 1].R);
        return piece;
    }
}
