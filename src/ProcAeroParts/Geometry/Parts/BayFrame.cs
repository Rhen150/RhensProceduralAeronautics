using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// The aluminium structure of a gear bay (owner, 2026-11-19: "make the structure a proper aluminium
/// framed structure with joins and everything with a lowpoly bake in mind ... a lot of the frame is
/// going in at weird angles that would be difficult to fabricate"). docs/parts/15_bay_frame.md.
///
/// Every member runs along an axis of the bay. The bay is the box the gear sweeps through (its
/// surfaces stamped into a voxel grid over the whole motion), opened out to hold the door cut and the
/// airframe fittings, with clearance. Inverted-U frames (I-section top beam and posts) stand across the
/// bay at its ends and at each fitting's station; channel longerons join the frames' tops; channel
/// sills ring the door plane. Each fitting sits on a machined pad and is carried to its frame by a
/// straight member (a column up to the frame's top beam, or a beam across to a frame post), whichever
/// is shortest and clear of the gear. Gusset plates join frame corners and supports; rivet rows along
/// the gussets are bake detail. Metres, in the gear's own frame.
/// </summary>
/// <summary>
/// A face where a gear bolts to the airframe, in its piece's own frame (metres): the middle of the
/// face, its outward normal (away from the gear, into the structure), one in-face axis U and the
/// face's half sizes along U and along V = Normal x U.
/// </summary>
public sealed record MountFace(string Piece, Vector3 Centre, Vector3 Normal, Vector3 U, float HalfU, float HalfV);

public static class BayFrame
{
    private const float K = HydraulicSpec.InchF;
    public static readonly string[] Mounts = { "Airframe", "AirframeFitting", "KnuckleAirframe" };
    private static readonly HashSet<string> Fixed = new(Mounts) { "ActuatorFramePin", "FixedGear" };

    /// <summary>Occupancy of a box of space at one cell size.</summary>
    private sealed class Voxels
    {
        public readonly Vector3 Lo;
        public readonly float Cell;
        public readonly int Nx, Ny, Nz;
        private readonly bool[] bits;

        public Voxels(Vector3 lo, Vector3 hi, float cell)
        {
            Lo = lo; Cell = cell;
            Nx = (int)MathF.Ceiling((hi.X - lo.X) / cell) + 1; Ny = (int)MathF.Ceiling((hi.Y - lo.Y) / cell) + 1; Nz = (int)MathF.Ceiling((hi.Z - lo.Z) / cell) + 1;
            bits = new bool[Nx * Ny * Nz];
        }

        public void Mark(Vector3 p)
        {
            int i = (int)((p.X - Lo.X) / Cell), j = (int)((p.Y - Lo.Y) / Cell), k = (int)((p.Z - Lo.Z) / Cell);
            if (i >= 0 && j >= 0 && k >= 0 && i < Nx && j < Ny && k < Nz) bits[(k * Ny + j) * Nx + i] = true;
        }

        /// <summary>Stamps a triangle's surface (sampled finer than a cell).</summary>
        public void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            float l = MathF.Max((b - a).Length(), MathF.Max((c - a).Length(), (c - b).Length()));
            int n = Math.Max(1, (int)MathF.Ceiling(l / (0.5f * Cell)));
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= n - i; j++)
                    Mark(a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n));
        }

        public bool Any(Vector3 lo, Vector3 hi)
        {
            int i0 = Math.Max(0, (int)((lo.X - Lo.X) / Cell)), j0 = Math.Max(0, (int)((lo.Y - Lo.Y) / Cell)), k0 = Math.Max(0, (int)((lo.Z - Lo.Z) / Cell));
            int i1 = Math.Min(Nx - 1, (int)((hi.X - Lo.X) / Cell)), j1 = Math.Min(Ny - 1, (int)((hi.Y - Lo.Y) / Cell)), k1 = Math.Min(Nz - 1, (int)((hi.Z - Lo.Z) / Cell));
            for (int k = k0; k <= k1; k++)
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                        if (bits[(k * Ny + j) * Nx + i]) return true;
            return false;
        }

        /// <summary>The plan box of everything occupied between two heights.</summary>
        public (Vector2 Lo, Vector2 Hi) PlanBetween(float z0, float z1)
        {
            var lo = new Vector2(float.MaxValue); var hi = new Vector2(float.MinValue);
            int k0 = Math.Max(0, (int)((z0 - Lo.Z) / Cell)), k1 = Math.Min(Nz - 1, (int)((z1 - Lo.Z) / Cell));
            for (int k = k0; k <= k1; k++)
                for (int j = 0; j < Ny; j++)
                    for (int i = 0; i < Nx; i++)
                        if (bits[(k * Ny + j) * Nx + i])
                        {
                            var p = new Vector2(Lo.X + (i + 0.5f) * Cell, Lo.Y + (j + 0.5f) * Cell);
                            lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p);
                        }
            return (lo, hi);
        }
    }

    public sealed record Report(float Member, int Frames, int Supports, int Unsupported, Vector3 BayLo, Vector3 BayHi, List<string> Notes);

    private static Vector3 Apply(PiecePose p, Vector3 v) => p.Position + Vector3.Transform(v, p.Rotation);

    /// <summary>
    /// Builds the structure for a gear: its pieces, its poses over the motion (`poses`, sampled), the
    /// door plane height and the door cut outline(s) (gear frame, metres).
    /// </summary>
    public static (Piece Frame, Report Report) Build(IReadOnlyList<Piece> pieces, IReadOnlyList<Dictionary<string, PiecePose>> poses,
        float planeZ, IReadOnlyList<Vector2[]> cut, IReadOnlyList<MountFace> faces)
    {
        // ---- Sweep: bounds first, then the voxel stamp of every moving surface at every pose.
        var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
        foreach (var pose in poses)
            foreach (Piece p in pieces)
                if (pose.TryGetValue(p.Name, out var pp))
                    foreach (Vector3 v in p.Positions) { var w = Apply(pp, v); lo = Vector3.Min(lo, w); hi = Vector3.Max(hi, w); }
        float span = MathF.Max(hi.X - lo.X, hi.Y - lo.Y);
        float cell = Math.Clamp(span / 160f, 0.008f, 0.04f);
        var vox = new Voxels(lo - new Vector3(0.5f), hi + new Vector3(0.5f), cell);
        foreach (var pose in poses)
            foreach (Piece p in pieces)
            {
                if (Fixed.Contains(p.Name) || !pose.TryGetValue(p.Name, out var pp)) continue;
                for (int t = 0; t < p.Indices.Count; t += 3)
                    vox.Tri(Apply(pp, p.Positions[p.Indices[t]]), Apply(pp, p.Positions[p.Indices[t + 1]]), Apply(pp, p.Positions[p.Indices[t + 2]]));
            }

        // ---- Fittings: each declared mounting face, posed where the gear stands.
        var rest = poses[0];
        var mounts = faces.Select(f =>
        {
            var q = rest[f.Piece];
            Vector3 n = Vector3.Normalize(Vector3.Transform(f.Normal, q.Rotation)), u = Vector3.Normalize(Vector3.Transform(f.U, q.Rotation));
            return (C: Apply(q, f.Centre), N: n, U: u, V: Vector3.Cross(n, u), f.HalfU, f.HalfV);
        }).ToList();
        // Everything fixed to the airframe stays inside the bay too.
        var fixedPts = pieces.Where(p => Fixed.Contains(p.Name) && rest.ContainsKey(p.Name)).SelectMany(p => p.Positions.Select(v => Apply(rest[p.Name], v))).ToList();

        // ---- Bay: the plan box of the sweep above the door, the cut, the fittings; deck over it all.
        float clear = MathF.Max(0.02f, 1.5f * cell);
        var (plo, phi) = vox.PlanBetween(planeZ, hi.Z);
        foreach (var lp in cut) foreach (var q in lp) { plo = Vector2.Min(plo, q); phi = Vector2.Max(phi, q); }
        foreach (var v in fixedPts) { plo = Vector2.Min(plo, new Vector2(v.X, v.Y)); phi = Vector2.Max(phi, new Vector2(v.X, v.Y)); }
        float bay = MathF.Max(phi.X - plo.X, phi.Y - plo.Y);
        float h = Math.Clamp(0.035f * bay, 0.04f, 0.22f), bf = 0.55f * h, tw = MathF.Max(0.003f, 0.07f * h);
        plo -= new Vector2(clear + 0.5f * h); phi += new Vector2(clear + 0.5f * h);
        float zDeck = MathF.Max(fixedPts.Max(v => v.Z), hi.Z) + clear + 0.5f * h;
        float zSill = planeZ + 0.5f * h;
        bool alongX = phi.X - plo.X >= phi.Y - plo.Y;           // the bay's long axis
        Vector3 L = alongX ? Vector3.UnitX : Vector3.UnitY, T = alongX ? Vector3.UnitY : Vector3.UnitX;
        float l0 = alongX ? plo.X : plo.Y, l1 = alongX ? phi.X : phi.Y, t0 = alongX ? plo.Y : plo.X, t1 = alongX ? phi.Y : phi.X;
        Vector3 P(float l, float t, float z) => L * l + T * t + new Vector3(0f, 0f, z);

        var frame = new Piece { Name = "BayFrame", Pool = Pool.Reference };
        // Longerons along the deck's sides; sills round the door plane.
        foreach (float t in new[] { t0, t1 })
        {
            Member(frame, P(l0, t, zDeck), P(l1, t, zDeck), T, h, bf, tw, Section.Channel);
            Member(frame, P(l0, t, zSill), P(l1, t, zSill), T, h, bf, tw, Section.Channel);
        }
        foreach (float l in new[] { l0, l1 })
            Member(frame, P(l, t0, zSill), P(l, t1, zSill), L, h, bf, tw, Section.Channel);

        // ---- Fitting supports. A fitting is bolted to the structure through its base plate: the face
        // of its box nearest its far point (the side furthest from the trunnion). A machined pad
        // covers that face. From the pad the load goes by straight, square members only:
        //  - top face: a post up to a frame's top beam, or a bracket bar stepping out along one bay
        //    axis to the nearest clear spot first;
        //  - side face: a bar straight out to the bay wall (met by a stiffener in the wall), or out
        //    some way and then a post up.
        // A post landing between frames gets a frame of its own there. Every member is tested against
        // the gear's swept space; the cheapest clear route (bars cost more than posts) wins.
        var stations = new List<float> { l0, l1 };
        int supported = 0, unsupported = 0;
        var notes = new List<string> { $"bay L {l0:F2}..{l1:F2} T {t0:F2}..{t1:F2} z {zSill:F2}..{zDeck:F2} alongX {alongX}" };
        float half = 0.5f * h, pad = 0.4f * h;
        bool ClearBox(Vector3 a, Vector3 b, float r) => !vox.Any(Vector3.Min(a, b) - new Vector3(r + clear), Vector3.Max(a, b) + new Vector3(r + clear));
        // A bar from a to b, tested from just off its start (it starts on the pad).
        bool ClearBar(Vector3 a, Vector3 b)
        {
            float len = (b - a).Length();
            if (len < 1e-4f) return true;
            var d = (b - a) / len;
            Vector3 a2 = a + d * (2f * clear), lo = Vector3.Min(a2, b), hi = Vector3.Max(a2, b);
            var lat = new Vector3(half) - Vector3.Abs(d) * half;
            return !vox.Any(lo - lat - new Vector3(clear) + Vector3.Abs(d) * clear, hi + lat + new Vector3(clear));
        }
        bool PostClear(float l, float t, float z0) => ClearBox(P(l, t, z0 + clear), P(l, t, zDeck - half), half);
        float NewFrameCost(float l) => stations.All(x => MathF.Abs(x - l) > half) ? 0.25f * (t1 - t0) : 0f;

        foreach (var m in mounts)
        {
            // The bay axis nearest the face's normal is the side the structure meets it from. The pad is a
            // machined block, flat on the face (whatever its tilt) and square to the bay on its other
            // side: a wedge where the face is tilted, a plate where it is square.
            var axesN = new[] { L, -L, T, -T, Vector3.UnitZ, -Vector3.UnitZ };
            Vector3 n = axesN.OrderByDescending(a => Vector3.Dot(a, m.N)).First();
            var corners = new[] { -1f, 1f }.SelectMany(a => new[] { -1f, 1f }.Select(b => m.C + m.U * (a * m.HalfU) + m.V * (b * m.HalfV))).ToArray();
            float outer = corners.Max(c => Vector3.Dot(c, n)) + pad;
            Vector3 fc = m.C + n * (outer - Vector3.Dot(m.C, n));
            float fl = Vector3.Dot(fc, L), ft = Vector3.Dot(fc, T);
            bool onL = MathF.Abs(Vector3.Dot(n, L)) > 0.5f;
            var routes = new List<(float Cost, List<(Vector3 A, Vector3 B, string Kind)> Segs, float? Station)>();
            // A level bar from over (or under) the pad straight out to one of the four walls, where a
            // stiffener in the wall picks it up.
            void WallBars(float z, Vector3 start)
            {
                foreach (var (wl, wt) in new (float?, float?)[] { (l0, null), (l1, null), (null, t0), (null, t1) })
                {
                    Vector3 w = wl is float lw ? P(lw, Vector3.Dot(start, T), z) : P(Vector3.Dot(start, L), wt!.Value, z);
                    Vector3 s0 = new(start.X, start.Y, z);
                    if ((w - s0).Length() < h) continue;
                    routes.Add((1.5f * (w - s0).Length() + 0.3f * (zDeck - zSill) + 0.2f * (t1 - t0),
                        new() { (s0, w, "bar"), (new Vector3(w.X, w.Y, zSill), new Vector3(w.X, w.Y, zDeck), "stiffener") }, null));
                }
            }
            if (n.Z > 0.5f)
            {
                float barZ = fc.Z;
                int kmax = (int)MathF.Ceiling(MathF.Max(l1 - l0, t1 - t0) / (0.25f * h));
                var spots = new List<(float L, float T)>();
                for (int k = -kmax; k <= kmax; k++) { spots.Add((fl + k * 0.25f * h, ft)); spots.Add((fl, ft + k * 0.25f * h)); }
                foreach (float st in stations) spots.Add((st, ft));
                foreach (var (cl, ct) in spots)
                {
                    if (cl < l0 || cl > l1 || ct < t0 + half || ct > t1 - half) continue;
                    float off = MathF.Abs(cl - fl) + MathF.Abs(ct - ft);
                    var segs = new List<(Vector3, Vector3, string)>();
                    float z0 = barZ;
                    if (off > 1e-4f) { segs.Add((P(fl, ft, barZ + half), P(cl, ct, barZ + half), "bar")); z0 = barZ + h; }
                    segs.Add((P(cl, ct, z0), P(cl, ct, zDeck - half), "post"));
                    routes.Add((1.5f * off + (zDeck - z0) + NewFrameCost(cl), segs, cl));
                }
                WallBars(fc.Z + half, fc);
            }
            else if (n.Z < -0.5f)
            {
                // Bolted on from below (the drag brace's fitting, down by the door sill): a floor beam
                // under the pad, out to a wall.
                WallBars(fc.Z - half, fc);
            }
            else
            {
                float zb = fc.Z;
                // Straight out to the wall.
                float nl = Vector3.Dot(n, L), nt = Vector3.Dot(n, T);
                float wallAt = nl > 0.5f ? l1 : nl < -0.5f ? l0 : nt > 0.5f ? t1 : t0;
                Vector3 wallP = onL ? P(wallAt, ft, zb) : P(fl, wallAt, zb);
                if ((wallP - fc).Length() > 1e-3f)
                    routes.Add((1.5f * (wallP - fc).Length() + 0.3f * (zDeck - zSill),
                        new() { (fc, wallP, "bar"), (new Vector3(wallP.X, wallP.Y, zSill), new Vector3(wallP.X, wallP.Y, zDeck), "stiffener") }, null));
                // Out some way, then up.
                for (float d = h; d < (wallP - fc).Length(); d += 0.25f * h)
                {
                    Vector3 e = fc + n * d;
                    float el = Vector3.Dot(e, L), et = Vector3.Dot(e, T);
                    routes.Add((1.5f * d + (zDeck - zb) + NewFrameCost(el),
                        new() { (fc, e + n * half, "bar"), (P(el, et, zb + half), P(el, et, zDeck - half), "post") }, el));
                }
            }
            bool done = false;
            foreach (var r in routes.OrderBy(r => r.Cost))
            {
                bool ok = true;
                foreach (var (a, b, kind) in r.Segs)
                {
                    ok = kind switch
                    {
                        "bar" => ClearBar(a, b),
                        "post" => PostClear(Vector3.Dot(a, L), Vector3.Dot(a, T), a.Z),
                        _ => true,   // wall stiffeners stand in the bay's walls, outside the sweep
                    };
                    if (!ok) break;
                }
                if (!ok) continue;
                // Build it: pad (bolted to the fitting), then the members.
                Vector3 pext = WedgePad(frame, corners, n, outer, 0.15f * h);
                BoltPattern(frame, fc, n, pext, h);
                foreach (var (a, b, kind) in r.Segs)
                {
                    if ((b - a).Length() < 1e-4f) continue;
                    var d = Vector3.Normalize(b - a);
                    if (kind == "bar")
                        Prims.Beam(frame, a, b, half, half, MathF.Abs(d.Z) > 0.5f ? L : Vector3.UnitZ, Cell.WingPaint);
                    else if (kind == "post")
                        Member(frame, a, b, L, h, bf, tw, Section.I);
                    else
                        Member(frame, a, b, n, h, bf, tw, Section.Channel);
                }
                if (r.Station is float st2 && stations.All(x => MathF.Abs(x - st2) > half)) stations.Add(st2);
                notes.Add($"mount at {m.C.X:F2},{m.C.Y:F2},{m.C.Z:F2} face {n}: {string.Join(" + ", r.Segs.Select(q => q.Kind))}");
                done = true;
                break;
            }
            if (done) supported++;
            else { unsupported++; notes.Add($"mount at {m.C.X:F2},{m.C.Y:F2},{m.C.Z:F2} face {n}: nothing clear"); }
        }
        stations.Sort();
        // Frame stations: the ends and each fitting's station (close ones merged).
        foreach (float s in stations)
        {
            Member(frame, P(s, t0, zDeck), P(s, t1, zDeck), L, h, bf, tw, Section.I);
            foreach (float t in new[] { t0, t1 })
            {
                Member(frame, P(s, t, zSill), P(s, t, zDeck), L, h, bf, tw, Section.I);
                foreach (float sz in new[] { 1f, -1f })   // gussets at the top and bottom corners
                {
                    float zc = sz > 0 ? zDeck : zSill, dt = t == t0 ? 1f : -1f;
                    Gusset(frame, P(s, t, zc), T * dt, -Vector3.UnitZ * sz, L, 2.2f * h, tw);
                }
            }
        }
        return (frame, new Report(h, stations.Count, supported, unsupported, new Vector3(plo, zSill), new Vector3(phi, zDeck), notes));
    }

    /// <summary>
    /// The machined pad between a fitting's face (its four corners) and the structure: the hull of the
    /// face and its outline carried out to the plane <paramref name="outer"/> along <paramref name="n"/>
    /// (a bay axis), with a lip of <paramref name="lip"/> round it on the square side. The face's tilt is
    /// about one bay axis (the gear's fittings turn about their pin axes), so the pad is a prism along
    /// that axis. Returns the square side's half sizes (for its bolt pattern).
    /// </summary>
    private static Vector3 WedgePad(Piece p, Vector3[] corners, Vector3 n, float outer, float lip)
    {
        var world = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        // The prism axis: the bay axis the face's edges are most nearly square to (other than n).
        Vector3 e1 = corners[1] - corners[0], e2 = corners[2] - corners[0];
        Vector3 ax = world.Where(a => MathF.Abs(Vector3.Dot(a, n)) < 0.5f)
            .OrderByDescending(a => MathF.Max(MathF.Abs(Vector3.Dot(Vector3.Normalize(e1), a)), MathF.Abs(Vector3.Dot(Vector3.Normalize(e2), a)))).First();
        Vector3 u = Vector3.Abs(n), v = Vector3.Cross(ax, u);
        if (Vector3.Dot(Vector3.Cross(u, v), ax) < 0) v = -v;
        var pts = new List<Vector2>();
        foreach (var c in corners)
        {
            var proj = c + n * (outer - Vector3.Dot(c, n));
            pts.Add(new Vector2(Vector3.Dot(c, u), Vector3.Dot(c, v)));
            pts.Add(new Vector2(Vector3.Dot(proj, u), Vector3.Dot(proj, v)));
            // The lip, on the square side only.
            foreach (float sg in new[] { -1f, 1f })
                pts.Add(new Vector2(Vector3.Dot(proj, u), Vector3.Dot(proj, v) + sg * lip));
        }
        var hull = Prims.Hull(pts);
        float a0 = corners.Min(c => Vector3.Dot(c, ax)) - lip, a1 = corners.Max(c => Vector3.Dot(c, ax)) + lip;
        Prims.Prism(p, hull, Vector3.Zero, ax, u, v, a0, a1, Cell.WingPaint);
        float hv = 0.5f * (hull.Max(q => q.Y) - hull.Min(q => q.Y));
        return Vector3.Abs(ax) * (0.5f * (a1 - a0)) + Vector3.Abs(v) * hv;
    }

    /// <summary>Bolts through a pad into its fitting (bake): two rows along the pad's longer side.</summary>
    private static void BoltPattern(Piece p, Vector3 at, Vector3 n, Vector3 pext, float h)
    {
        if (!Lod.Bake) return;
        var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ }.Where(a => MathF.Abs(Vector3.Dot(a, n)) < 0.5f)
            .OrderByDescending(a => Vector3.Dot(a, pext)).ToArray();
        float lu = Vector3.Dot(axes[0], pext), lv = Vector3.Dot(axes[1], pext);
        int count = Math.Clamp((int)(2f * lu / (0.6f * h)), 2, 6);
        int dash = (int)MathF.Round(0.12f * h / K * 16f);
        var size = Hardware.An.OrderBy(a => Math.Abs(a.Dash - dash)).First();
        for (int i = 0; i < count; i++)
            foreach (float sg in new[] { -1f, 1f })
            {
                Vector3 q = at + axes[0] * (lu * 0.8f * ((i + 0.5f) / count * 2f - 1f)) + axes[1] * (sg * lv * 0.7f);
                BakeDetail.FaceBolt(p, q / K, n, size);
            }
    }

    private static (Vector3, Vector3) Box(Vector3 a, Vector3 b, float r) =>
        (Vector3.Min(a, b) - new Vector3(r), Vector3.Max(a, b) + new Vector3(r));

    public enum Section { I, Channel }

    /// <summary>
    /// A straight extruded member from a to b (metres). The web stands in the plane that holds the
    /// member and <paramref name="webNormal"/> is square to; flanges <paramref name="bf"/> wide at
    /// each edge of the web (both sides for an I, one for a channel). Built of boxes, which suit a low
    /// poly game mesh. Rivets along the flanges every few depths are bake detail.
    /// </summary>
    public static void Member(Piece p, Vector3 a, Vector3 b, Vector3 webNormal, float h, float bf, float tw, Section sec)
    {
        Vector3 ax = b - a;
        float len = ax.Length();
        if (len < 1e-4f) return;
        ax /= len;
        Vector3 n = Vector3.Normalize(webNormal - Vector3.Dot(webNormal, ax) * ax), d = Vector3.Cross(ax, n);   // d: across the web (depth)
        Quaternion q = Quaternion.CreateFromRotationMatrix(new Matrix4x4(ax.X, ax.Y, ax.Z, 0, n.X, n.Y, n.Z, 0, d.X, d.Y, d.Z, 0, 0, 0, 0, 1));
        Vector3 mid = (a + b) / 2f;
        Prims.Box(p, mid, new Vector3(len / 2f, tw / 2f, h / 2f - tw), q, Cell.WingPaint);
        foreach (float s in new[] { -1f, 1f })
        {
            float off = sec == Section.I ? 0f : bf / 2f - tw / 2f;
            Prims.Box(p, mid + d * (s * (h / 2f - tw / 2f)) + n * off, new Vector3(len / 2f, bf / 2f, tw / 2f), q, Cell.WingPaint);
        }
        // Rivets down the flanges (bake): the flanges are riveted to the skin and the frames.
        if (Lod.Bake)
        {
            float pitch = MathF.Max(3f * h, 0.12f);
            int nr = Math.Max(1, (int)(len / pitch));
            for (int i = 1; i < nr; i++)
                foreach (float s in new[] { -1f, 1f })
                {
                    Vector3 at = a + ax * (len * i / nr) + d * (s * h / 2f) + n * (sec == Section.I ? 0f : bf / 2f - tw / 2f);
                    BakeDetail.Rivet(p, at / K, d * s, MathF.Max(0.09375f, 0.04f * h / K));
                }
        }
    }

    /// <summary>A triangular gusset plate in the corner at <paramref name="at"/> between the legs along u and v, in the plane square to n.</summary>
    public static void Gusset(Piece p, Vector3 at, Vector3 u, Vector3 v, Vector3 n, float leg, float tw)
    {
        u = Vector3.Normalize(u); v = Vector3.Normalize(v);
        var tri = new List<Vector2> { Vector2.Zero, new(leg, 0f), new(0f, leg) };
        Vector3 nn = Vector3.Normalize(Vector3.Cross(u, v));
        Prims.Prism(p, tri, at + nn * 0f, nn, u, v, -tw, tw, Cell.WingPaint);
        if (Lod.Bake)
            for (int i = 1; i <= 3; i++)
                foreach (var dir in new[] { u, v })
                    BakeDetail.Rivet(p, (at + dir * (leg * i / 4.2f) + (dir == u ? v : u) * (0.18f * leg) + nn * tw) / K, nn, MathF.Max(0.09375f, 0.03f * leg / K));
    }

    /// <summary>The islands (connected vertex sets) of a piece, posed.</summary>
    private static List<List<Vector3>> Islands(Piece p, PiecePose pose)
    {
        int n = p.VertexCount;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
        for (int t = 0; t < p.Indices.Count; t += 3)
        {
            int a = Find(p.Indices[t]), b = Find(p.Indices[t + 1]), c = Find(p.Indices[t + 2]);
            parent[a] = b; parent[Find(c)] = Find(b);
        }
        // Vertices at the same place (split for hard edges) belong together.
        var byPos = new Dictionary<(int, int, int), int>();
        for (int i = 0; i < n; i++)
        {
            var key = ((int)MathF.Round(p.Positions[i].X * 2000), (int)MathF.Round(p.Positions[i].Y * 2000), (int)MathF.Round(p.Positions[i].Z * 2000));
            if (byPos.TryGetValue(key, out int j)) parent[Find(i)] = Find(j); else byPos[key] = i;
        }
        var groups = new Dictionary<int, List<Vector3>>();
        for (int i = 0; i < n; i++)
        {
            int r = Find(i);
            if (!groups.TryGetValue(r, out var g)) groups[r] = g = new List<Vector3>();
            g.Add(Apply(pose, p.Positions[i]));
        }
        return groups.Values.ToList();
    }

    private static List<(Vector3 Far, Vector3 Lo, Vector3 Hi, Vector3 Hint)> MergeMounts(List<(Vector3 Far, Vector3 Lo, Vector3 Hi, Vector3 Hint)> m)
    {
        // A fitting's bolts and bushings are islands of their own: islands whose boxes come within a
        // centimetre join, repeatedly (a merge can grow a box into one it missed before). The far
        // point is the biggest island's.
        const float gap = 0.01f;
        var outp = m.OrderByDescending(x => (x.Hi - x.Lo).Length()).ToList();
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < outp.Count && !changed; i++)
                for (int j = i + 1; j < outp.Count && !changed; j++)
                {
                    var (a, b) = (outp[i], outp[j]);
                    if (a.Lo.X - gap <= b.Hi.X && b.Lo.X - gap <= a.Hi.X && a.Lo.Y - gap <= b.Hi.Y && b.Lo.Y - gap <= a.Hi.Y && a.Lo.Z - gap <= b.Hi.Z && b.Lo.Z - gap <= a.Hi.Z)
                    {
                        outp[i] = (a.Far, Vector3.Min(a.Lo, b.Lo), Vector3.Max(a.Hi, b.Hi), a.Hint != Vector3.Zero ? a.Hint : b.Hint);
                        outp.RemoveAt(j);
                        changed = true;
                    }
                }
        }
        return outp;
    }
}
