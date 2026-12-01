using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>A drag brace layout to try: collar height (0 low .. 1 high in its band), angle from the strut (deg), total arm length (in), the upper arm's share, which way the knee breaks, and whether the airframe fitting faces up.</summary>
public sealed record BraceChoice(double CollarAt, double Angle, double Sum, double Split, bool Back, bool FitUp);

/// <summary>An actuator layout: the lever on the strut, the anchor's pin (plan frame, inches), the pin-to-pin lengths, and whether the anchor's neck runs straight up to the deck.</summary>
public sealed record ActChoice(Vector3 Lever, Vector2 Neck, Vector3 Anchor, float Short, float Long, bool ExtDown, bool AnchorUp, bool OnBrace = false);

/// <summary>
/// Compact mounting points (docs/parts/20_compact_mounts.md; owner, 2026-11-20: "some of the strut
/// angles make the fairings for the landing gear much larger than they need to be. can you work on
/// compacting the structural mounting points to make the overall folded size more compact?").
///
/// The strut and its wheels set the smallest box the folded gear can fold into. The drag brace and the
/// retraction actuator are then fitted inside that box: the brace's airframe fitting and the actuator's
/// anchor bolt up, flange level, preferably on the mount plane (the trunnion blocks' plates, so the airframe
/// meets every fitting at one height; off it is scored inch for inch), never above the deck at the box's
/// top (the face the pod's top and the aircraft share), and nothing rises above the deck at any point of
/// the fold. Candidates are scored by how far they stand out of
/// the gear's own box (stowed, and less heavily over the whole fold), cheapest first; each is then
/// checked, pose by pose over the retraction, for a clear gap to the strut and wheels (their surfaces
/// sampled as point clouds) and, for the actuator, to the brace. The first clear one is used.
/// Plan frame throughout: the gear's own frame before an aft or sideways gear is turned round (it folds
/// toward +X), inches.
/// </summary>
public static class GearMounts
{
    private const float K = HydraulicSpec.InchF;
    private const int N = 48;

    /// <summary>
    /// The layout with compact mounts: the stored choice for this spec (GearMountsPresets.cs, written by
    /// tools/GearEnvelope --write, so the game and the tests don't search), else a fresh search.
    /// </summary>
    public static GearAssembly.Layout Compact(GearAssemblySpec s)
    {
        if (Environment.GetEnvironmentVariable("PROCAERO_SEARCH_MOUNTS") != "1" && GearMountsPresets.Table.TryGetValue(s.ToString(), out var pre))
            return (pre.Act == null ? GearAssembly.PlanCore(s) : GearAssembly.PlanCore(s, pre.Brace, pre.Act)) with { MountNote = "stored: " + pre.Note, Mounts = (pre.Brace, pre.Act) };
        return Search(s);
    }

    /// <summary>Whether a spec has a stored choice.</summary>
    public static bool Stored(GearAssemblySpec s) => GearMountsPresets.Table.ContainsKey(s.ToString());

    /// <summary>
    /// Re-checks a gear's planned brace and actuator against its strut and wheels over the whole
    /// retraction (the search's own full check): null if clear (or the first layout is kept), else what hits.
    /// </summary>
    public static string? Verify(GearAssemblySpec s)
    {
        var g = GearAssembly.Plan(s);
        if (g.Mounts.Act == null) return null;
        var env = Envelope.Of(GearAssembly.PlanCore(s));
        var run = Run.Of(g.Brace, s, g.Delta1)!;
        if (g.Mounts.Brace != null && !BraceClear(run, env, out float gap, out int at)) return $"brace hits the gear at pose {at} ({gap:F2} in)";
        var lv = run.Dev.Select(d => GearAssembly.LeverAt(g, d).Pin).ToArray();
        return ActClear(g, g.Mounts.Act, lv, run, env) ? null : "actuator hits the gear or the brace";
    }

    public static GearAssembly.Layout Search(GearAssemblySpec s)
    {
        // Twice: with the fittings on the mount plane where they can be (level with the trunnion blocks),
        // and with them anywhere under the deck. The level layout stands (owner, 2026-11-20: "lets see what
        // the level mounts look like") unless it found no actuator; the note gives both pods' sizes. On a
        // gear that folds forward, its strut lies along the plane stowed and the fittings stand out behind it.
        var g0 = GearAssembly.PlanCore(s);
        var env = Envelope.Of(g0);
        var lv = SearchWith(s, g0, env, level: true);
        var any = SearchWith(s, g0, env, level: false);
        float a = PodSize(lv), b = PodSize(any);
        return lv.Mounts.Act == null && any.Mounts.Act != null ? any with { MountNote = $"{any.MountNote}; under the deck (level with the trunnion blocks: pod {a:F2} m, this {b:F2} m)" }
                             : lv with { MountNote = $"{lv.MountNote}; level with the trunnion blocks (under the deck: pod {b:F2} m, this {a:F2} m)" };
    }

    /// <summary>The stowed pod's length plus twice its depth (m), as the pod shell would fit round this layout.</summary>
    private static float PodSize(GearAssembly.Layout g)
    {
        var pose = GearAssembly.PoseFrom(g, 1);
        var pts = new List<Vector3>();
        foreach (var p in GearAssembly.BuildFrom(g, true).Where(p => pose.ContainsKey(p.Name)))
            foreach (var v in p.Positions) pts.Add(pose[p.Name].Position + Vector3.Transform(v, pose[p.Name].Rotation));
        var f = PodShell.Solve(pts, new PodSpec());
        return f.Nose + f.Mid + f.Tail + 2f * f.D;
    }

    private static GearAssembly.Layout SearchWith(GearAssemblySpec s, GearAssembly.Layout g0, Envelope env, bool level)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long tEnv = 0;
        var braces = PickBraces(g0, env, 2, level, out string braceNote);
        long tBrace = sw.ElapsedMilliseconds;
        // The brace and the actuator share the room: each of the few best clear braces gets its own
        // actuator search, and the pair that stands out least wins.
        (BraceChoice? Bc, ActChoice? Ac, float Score, string Note) best = (null, null, float.MaxValue, "");
        // (The first layout's own brace is always tried too; if no pair works, the first layout stands.)
        {
            // Scored as the others are (its fitting faces along its line: its box is close enough).
            var r0 = Run.Of(g0.Brace, s, g0.Delta1)!;
            var sw0 = Box.Empty;
            for (int i = 0; i <= N; i += 4) sw0.Add(BraceBox(r0, i));
            braces.Add((null!, BraceBox(r0, N).Out(env.Lo, env.Hi) + 0.3f * sw0.Out(env.SLo, env.SHi), "brace: the first layout's"));
        }
        foreach (var (bc, bScore, bNote) in braces)
        {
            var g1 = bc != null ? GearAssembly.PlanCore(s, bc) : g0;
            var run = Run.Of(g1.Brace, s, g1.Delta1)!;
            var ac = PickActuator(g1, env, run, level, out string actNote, out float aScore);
            if (ac == null) continue;
            float total = bScore + aScore;
            if (total < best.Score) best = (bc, ac, total, $"{(bc != null ? bNote : braceNote)}; {actNote}");
        }
        if (Environment.GetEnvironmentVariable("MOUNT_DEBUG") == "1") Console.WriteLine($"  times: envelope {tEnv} ms, brace {tBrace - tEnv} ms, actuator {sw.ElapsedMilliseconds - tBrace} ms; cloud {env.Fixed.Count}+{env.Rigid.Count}+{env.Own.Count}+{env.MoverPoints} points, q {env.Q:F2} in");
        if (best.Ac == null) return g0 with { MountNote = $"{braceNote}; no actuator clears any brace: the first layout kept" };
        return GearAssembly.PlanCore(s, best.Bc, best.Ac) with { MountNote = best.Note, Mounts = (best.Bc, best.Ac) };
    }

    // ---------------------------------------------------------------- the gear without its linkage

    /// <summary>Points on surfaces, hashed into cubes for nearest-point queries.</summary>
    internal sealed class Cloud
    {
        private readonly float h, q;
        private readonly Dictionary<(int, int, int), List<Vector3>> cells = new();
        private readonly HashSet<(int, int, int)> seen = new();
        public int Count { get; private set; }
        public Cloud(float cell, float quantum) { h = cell; q = quantum; }

        public void Add(Vector3 p)
        {
            if (!seen.Add(((int)MathF.Floor(p.X / q), (int)MathF.Floor(p.Y / q), (int)MathF.Floor(p.Z / q)))) return;
            var k = Key(p);
            if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<Vector3>();
            l.Add(p);
            Count++;
        }

        private (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / h), (int)MathF.Floor(p.Y / h), (int)MathF.Floor(p.Z / h));

        /// <summary>The least distance from <paramref name="p"/> to the cloud, or <paramref name="r"/> if nothing is nearer.</summary>
        public float Gap(Vector3 p, float r)
        {
            // Only the cubes the sphere of radius r round p reaches.
            int x0 = (int)MathF.Floor((p.X - r) / h), x1 = (int)MathF.Floor((p.X + r) / h);
            int y0 = (int)MathF.Floor((p.Y - r) / h), y1 = (int)MathF.Floor((p.Y + r) / h);
            int z0 = (int)MathF.Floor((p.Z - r) / h), z1 = (int)MathF.Floor((p.Z + r) / h);
            float best = r * r;
            for (int i = x0; i <= x1; i++)
                for (int j = y0; j <= y1; j++)
                    for (int k = z0; k <= z1; k++)
                        if (cells.TryGetValue((i, j, k), out var l))
                            foreach (var c in l)
                            {
                                float d = Vector3.DistanceSquared(p, c);
                                if (d < best) best = d;
                            }
            return MathF.Sqrt(best);
        }
    }

    /// <summary>Points over a piece's surface (its own frame, metres), no further apart than <paramref name="step"/>.</summary>
    internal static List<Vector3> Surface(Piece p, float step)
    {
        var pts = new List<Vector3>(p.Positions);
        for (int t = 0; t + 2 < p.Indices.Count; t += 3)
        {
            Vector3 a = p.Positions[p.Indices[t]], b = p.Positions[p.Indices[t + 1]], c = p.Positions[p.Indices[t + 2]];
            float e = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
            int n = Math.Min(60, (int)MathF.Ceiling(e / step));
            if (n < 2) continue;
            for (int i = 0; i <= n; i++)
                for (int j = 0; i + j <= n; j++)
                    if (!(i == 0 && j == 0) && i != n && j != n)
                        pts.Add(a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n));
        }
        return pts;
    }

    /// <summary>
    /// The gear's strut, wheels and trunnion blocks over its retraction: their stowed box and swept box,
    /// and their surfaces as clouds. Fixed pieces in one cloud; pieces that only swing with the strut in
    /// one cloud in the strut's frame; the rest (a turning bogie, a twisting leg) one cloud per pose, in
    /// the strut's frame. A query at pose i maps its point into the strut's frame with the strut's turn
    /// at that pose, so a brace that swings the strut a little differently is still checked exactly.
    /// </summary>
    internal sealed class Envelope
    {
        public Vector3 Lo = new(float.MaxValue), Hi = new(float.MinValue), SLo = new(float.MaxValue), SHi = new(float.MinValue);
        public float Q, Margin;
        public Cloud Fixed = null!, Rigid = null!, Own = null!;
        /// <summary>A piece that moves against the strut (a turning bogie's wheel): its cloud in its own frame, bounding sphere, and its pose in the strut's frame at each sample.</summary>
        public sealed record Mover(Cloud C, Vector3 Centre, float Radius, Vector3[] P, Quaternion[] InvR);
        public readonly List<Mover> Movers = new();
        public int MoverPoints => Movers.Sum(m => m.C.Count);

        public static Envelope Of(GearAssembly.Layout g)
        {
            var e = new Envelope();
            var pieces = GearAssembly.BuildFrom(g, linkage: false);
            var inv = Quaternion.Inverse(g.Flip);
            var poses = new List<Dictionary<string, PiecePose>>();
            var qs = new Quaternion[N + 1];
            for (int i = 0; i <= N; i++)
            {
                poses.Add(GearAssembly.PoseFrom(g, i / (double)N));
                qs[i] = GearAssembly.StrutAt(g, i / (double)N);
            }
            // Plan-frame pose of each piece at each sample.
            (Vector3 P, Quaternion R) At(Piece pc, int i)
            {
                var pp = poses[i][pc.Name];
                return (Vector3.Transform(pp.Position, inv) / K, inv * pp.Rotation);
            }
            foreach (var pc in pieces.Where(pc => poses[0].ContainsKey(pc.Name)))
                for (int i = 0; i <= N; i++)
                {
                    var (P, R) = At(pc, i);
                    for (int v = 0; v < pc.Positions.Count; v += i == N ? 1 : 3)
                    {
                        var x = P + Vector3.Transform(pc.Positions[v], R) / K;
                        e.SLo = Vector3.Min(e.SLo, x); e.SHi = Vector3.Max(e.SHi, x);
                        if (i == N) { e.Lo = Vector3.Min(e.Lo, x); e.Hi = Vector3.Max(e.Hi, x); }
                    }
                }
            var size = e.Hi - e.Lo;
            e.Q = Math.Clamp(0.005f * MathF.Max(size.X, MathF.Max(size.Y, size.Z)), 0.25f, 1.0f);
            e.Margin = 0.35f + 0.75f * e.Q;
            float cell = MathF.Max(1.0f, 2f * e.Margin);
            e.Fixed = new Cloud(cell, e.Q);
            e.Rigid = new Cloud(cell, e.Q);
            e.Own = new Cloud(cell, e.Q);
            string main = g.S.Style switch { GearStyle.TwistAft => "KnuckleHousing", GearStyle.TrailingLink => "TrailLeg", _ => "OleoCylinder" };
            foreach (var pc in pieces.Where(pc => poses[0].ContainsKey(pc.Name)))
            {
                var (P0, R0) = At(pc, 0);
                bool still = true, rigid = true;
                var (S0, T0) = (Vector3.Transform(P0, Quaternion.Inverse(qs[0])), Quaternion.Inverse(qs[0]) * R0);
                for (int i = 1; i <= N && (still || rigid); i++)
                {
                    var (P, R) = At(pc, i);
                    if (Vector3.Distance(P, P0) > 0.01f || MathF.Abs(Quaternion.Dot(R, R0)) < 0.99999f) still = false;
                    var qi = Quaternion.Inverse(qs[i]);
                    if (Vector3.Distance(Vector3.Transform(P, qi), S0) > 0.01f || MathF.Abs(Quaternion.Dot(qi * R, T0)) < 0.99999f) rigid = false;
                }
                var surf = Surface(pc, e.Q * K);
                if (still)
                    foreach (var v in surf) e.Fixed.Add(P0 + Vector3.Transform(v, R0) / K);
                else if (rigid)
                    foreach (var v in surf) (pc.Name == main ? e.Own : e.Rigid).Add(S0 + Vector3.Transform(v, T0) / K);
                else
                {
                    var c = new Cloud(cell, e.Q);
                    foreach (var v in surf) c.Add(v / K);
                    var lo = surf.Aggregate(new Vector3(float.MaxValue), Vector3.Min) / K;
                    var hi = surf.Aggregate(new Vector3(float.MinValue), Vector3.Max) / K;
                    var ps = new Vector3[N + 1];
                    var invR = new Quaternion[N + 1];
                    for (int i = 0; i <= N; i++)
                    {
                        var (P, R) = At(pc, i);
                        var qi = Quaternion.Inverse(qs[i]);
                        ps[i] = Vector3.Transform(P, qi);
                        invR[i] = Quaternion.Inverse(qi * R);
                    }
                    e.Movers.Add(new Mover(c, (lo + hi) / 2f, (hi - lo).Length() / 2f, ps, invR));
                }
            }
            return e;
        }

        /// <summary>The least gap (up to r) from p (plan frame) to the gear at pose i, the strut turned by the inverse of <paramref name="strutInv"/>.</summary>
        public float Gap(int i, Quaternion strutInv, Vector3 p, float r, bool own = true)
        {
            float gap = Fixed.Gap(p, r);
            if (gap < r) return gap;
            var ps = Vector3.Transform(p, strutInv);
            if (own && (gap = Own.Gap(ps, r)) < r) return gap;
            gap = Rigid.Gap(ps, r);
            foreach (var m in Movers)
            {
                if (gap < r) return gap;
                var local = Vector3.Transform(ps - m.P[i], m.InvR[i]);
                if (Vector3.Distance(local, m.Centre) < m.Radius + r) gap = MathF.Min(gap, m.C.Gap(local, r));
            }
            return gap;
        }
    }

    /// <summary>A box that grows round points (each with a radius).</summary>
    private struct Box
    {
        public Vector3 Lo, Hi;
        public static Box Empty => new() { Lo = new(float.MaxValue), Hi = new(float.MinValue) };
        public void Add(Vector3 p, float r = 0f) { Lo = Vector3.Min(Lo, p - new Vector3(r)); Hi = Vector3.Max(Hi, p + new Vector3(r)); }
        public void Add(Box b) { Lo = Vector3.Min(Lo, b.Lo); Hi = Vector3.Max(Hi, b.Hi); }
        /// <summary>How far this box stands out of [lo, hi], depth counted twice (a deeper pod also grows longer).</summary>
        public readonly float Out(Vector3 lo, Vector3 hi) =>
            2f * (MathF.Max(0f, lo.Z - Lo.Z) + MathF.Max(0f, Hi.Z - hi.Z)) + MathF.Max(0f, lo.X - Lo.X) + MathF.Max(0f, Hi.X - hi.X)
            + MathF.Max(0f, lo.Y - Lo.Y) + MathF.Max(0f, Hi.Y - hi.Y);
    }

    // ---------------------------------------------------------------- the drag brace

    /// <summary>A brace driven over the retraction: its knee deviation, pins and strut turn at each of the N + 1 samples.</summary>
    internal sealed record Run(DragBraceSpec B, double D1, double[] Dev, Vector3 A, Vector3[] Knee, Vector3[] Bp, Quaternion[] Q)
    {
        /// <summary>The brace's run over the retraction, at every <paramref name="step"/>-th sample (the others left empty).</summary>
        public static Run? Of(DragBraceSpec b, GearAssemblySpec s, double d1, int step = 1)
        {
            if (double.IsNaN(d1) || d1 > 155) return null;
            b = b with { FoldDeg = Math.Ceiling(d1 + 4) };
            var dev = new double[N + 1];
            var knee = new Vector3[N + 1];
            var bp = new Vector3[N + 1];
            var q = new Quaternion[N + 1];
            Vector3 a = Vector3.Zero;
            for (int i = 0; i <= N; i += step)
            {
                dev[i] = -b.OverCentreDeg + (d1 + b.OverCentreDeg) * GearAssembly.FoldOf(s, i / (double)N);
                var p = DragBrace.Pose(b, dev[i]);
                a = p["UpperArm"].Position / K;
                knee[i] = p["KneePin"].Position / K;
                bp[i] = p["StrutPin"].Position / K;
                q[i] = p["Strut"].Rotation;
            }
            return new Run(b, d1, dev, a, knee, bp, q);
        }
    }

    /// <summary>The upper arm's turn at sample i (its own frame's X along the arm, toward the knee).</summary>
    private static Quaternion UpperTurn(Run r, int i)
    {
        var d = r.Knee[i] - r.A;
        return Rot.AboutY(MathF.Atan2(-d.Z, d.X));
    }

    private static double Straight(double split) => Math.Sqrt(split * split + (1 - split) * (1 - split) + 2 * split * (1 - split) * Math.Cos(3 * Math.PI / 180));

    /// <summary>The brace's bulk at pose i as capsules (from, to, radius), plan frame: the A-frame's two legs and the lower arm.</summary>
    private static IEnumerable<(Vector3 A, Vector3 B, float R)> Capsules(Run r, int i)
    {
        var g = DragBrace.Plan(r.B);
        float rU = 0.5f * MathF.Max(g.Upper.Depth0, g.Upper.Depth1), rL = 0.5f * MathF.Max(g.Lower.Depth0, g.Lower.Depth1);
        float kh = g.Knee.Gap / 2f + g.Knee.Ear;
        foreach (float sy in new[] { -1f, 1f })
            yield return (r.A + new Vector3(0f, sy * r.B.W / 2f, 0f), r.Knee[i] + new Vector3(0f, sy * kh, 0f), MathF.Max(rU, g.Knee.R));
        yield return (r.Knee[i], r.Bp[i], MathF.Max(rL, g.StrutLug.R));
    }

    /// <summary>The airframe fitting's box (plan frame), flange up.</summary>
    private static Box FittingBox(Run r)
    {
        var hg = DragBrace.FittingLayout(r.B);
        var b = Box.Empty;
        b.Add(r.A + new Vector3(-hg.HalfX, -hg.ClevisHalfY, -hg.Lug.R));
        b.Add(r.A + new Vector3(hg.HalfX, hg.ClevisHalfY, hg.Height + hg.BaseT + 0.3f));
        return b;
    }

    private static Box BraceBox(Run r, int i)
    {
        var b = FittingBox(r);
        foreach (var (p0, p1, rad) in Capsules(r, i)) { b.Add(p0, rad); b.Add(p1, rad); }
        return b;
    }

    /// <summary>Up to <paramref name="want"/> braces that clear the gear, least outstanding first, each with its score and a note.</summary>
    private static List<(BraceChoice C, float Score, string Note)> PickBraces(GearAssembly.Layout g0, Envelope e, int want, bool level, out string note)
    {
        var s = g0.S;
        double swing = s.Swing * Math.PI / 180;
        float top = e.Hi.Z, depth = e.Hi.Z - e.Lo.Z;
        float plane = level ? GearAssembly.MountPlane(g0) : float.NaN;
        var cands = new List<(float Score, BraceChoice C, Run R)>();
        var bd = new int[5];
        foreach (double at in new[] { 0.1, 0.3, 0.5, 0.7, 0.9 })
            foreach (double split in new[] { 0.52, 0.4, 0.64 })
                // The fitting's flange level with the trunnion blocks' plates (NaN: the mount plane), just
                // under the deck (level 0), lower in the gear's box, or (negative) with the deck raised above
                // the stowed gear where nothing fits under it. Off the mount plane is penalised by how far.
                foreach (double lev in new[] { double.NaN, 0.0, 0.12, 0.25, -0.1, -0.2, -0.35 })
                    // From the strut, toward its fold (or, negative, leaning back over the trunnion);
                    // never within 20 degrees of the strut, where it would brace it poorly.
                    foreach (double ang in new double[] { 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, -20, -25, -30, -35, -40 })
                        foreach (bool back in new[] { false, true })
                        {
                            if (double.IsNaN(lev) && float.IsNaN(plane)) continue;
                            double sum = 20;
                            for (int it = 0; it < 3 && !double.IsNaN(sum); it++)
                            {
                                var probe = g0.MakeBrace!(new BraceChoice(at, ang, sum, split, back, true));
                                var pl = DragBrace.Plan(probe);
                                var hg = DragBrace.FittingLayout(probe);
                                float zA = double.IsNaN(lev) ? plane - (hg.Height + hg.BaseT)
                                    : top - (hg.Height + hg.BaseT) - 0.3f - (float)lev * depth;
                                double ab = (zA - pl.BLock.Z) / Math.Cos(ang * Math.PI / 180);
                                sum = ab > 6 ? ab / Straight(split) : double.NaN;
                            }
                            bd[0]++;
                            if (double.IsNaN(sum)) continue;
                            bd[1]++;
                            var c = new BraceChoice(at, ang, sum, split, back, true);
                            var b = g0.MakeBrace!(c);
                            var run = Run.Of(b, s, DragBrace.DeviationForSwing(b, swing), 4);
                            if (run == null) continue;
                            bd[2]++;
                            // The fitting's flange is under the deck: the upper arm never swings up past level with its pin.
                            if (Enumerable.Range(0, N / 4 + 1).Any(i => run.Knee[4 * i].Z - run.A.Z > 0.1f * run.B.Lu)) continue;
                            bd[3]++;
                            var sweep = Box.Empty;
                            for (int i = 0; i <= N; i += 4) sweep.Add(BraceBox(run, i));
                            float deck = MathF.Max(top, FittingBox(run).Hi.Z);
                            if (sweep.Hi.Z > deck + 0.05f) continue;
                            bd[4]++;
                            // Off the mount plane: the flange's height from the trunnion blocks' plates, inch for inch.
                            float flange = FittingBox(run).Hi.Z - 0.3f;
                            float off = float.IsNaN(plane) ? 0.02f * (float)lev * depth : MathF.Abs(flange - plane);
                            float score = BraceBox(run, N).Out(e.Lo, e.Hi) + 0.3f * sweep.Out(e.SLo, e.SHi) + 0.004f * (float)sum + off;
                            cands.Add((score, c, run));
                        }
        if (Environment.GetEnvironmentVariable("MOUNT_DEBUG") == "1") Console.WriteLine($"  brace filters: {string.Join(" ", bd)} top {top:F1} lo {e.Lo} hi {e.Hi}");
        int tried = 0;
        var found = new List<(BraceChoice, float, string)>();
        foreach (var (score, c, rough) in cands.OrderBy(x => x.Score))
        {
            if (!BraceRough(rough, e)) continue;
            if (++tried > 40 || found.Count >= want) break;
            var run = Run.Of(rough.B, s, rough.D1)!;
            if (BraceClear(run, e, out _, out _))
                found.Add((c, score, $"brace {c.Sum:F1} in at {c.Angle:F0} deg, collar {c.CollarAt:F1} up its band, fitting {top - FittingBox(run).Hi.Z + 0.3f:F1} in under the deck, {score:F1} in outside the gear's box ({tried} tried of {cands.Count})"));
        }
        note = found.Count > 0 ? found[0].Item3 : $"brace: none of {cands.Count} candidates ({tried} checked) clears the gear; the first layout kept";
        return found;
    }

    /// <summary>A quick first look: the brace's members' centre lines, and its fitting's middle, clear of the gear at every fourth pose.</summary>
    private static bool BraceRough(Run r, Envelope e)
    {
        var fit = FittingBox(r);
        Vector3 fc = (fit.Lo + fit.Hi) / 2f;
        float fr = 0.5f * MathF.Min(fit.Hi.X - fit.Lo.X, fit.Hi.Z - fit.Lo.Z);
        for (int i = N; i >= 0; i -= 4)
        {
            var qi = Quaternion.Inverse(r.Q[i]);
            if (e.Gap(i, qi, fc, fr + e.Margin) < fr) return false;
            foreach (var (a, b, rad) in Capsules(r, i))
            {
                int n = Math.Max(2, (int)(Vector3.Distance(a, b) / MathF.Max(0.5f, rad)));
                for (int k = 1; k < n; k++)
                    if (e.Gap(i, qi, Vector3.Lerp(a, b, k / (float)n), rad) < 0.6f * rad) return false;
            }
        }
        return true;
    }

    /// <summary>Whether the brace's pieces keep the margin from the strut and wheels at every pose.</summary>
    private static bool BraceClear(Run r, Envelope e, out float least, out int where)
    {
        least = e.Margin;
        where = -1;
        var pieces = DragBrace.Build(r.B).Where(p => p.Name != "Strut").Select(p => (p.Name, Pts: Surface(p, 2f * e.Q * K))).ToList();
        float skip = 2.2f * DragBrace.Plan(r.B).StrutLug.R;
        for (int i = N; i >= 0; i--)
        {
            var pose = DragBrace.Pose(r.B, r.Dev[i]);
            var qi = Quaternion.Inverse(r.Q[i]);
            foreach (var (name, pts) in pieces)
            {
                var pp = pose[name];
                bool nearStrut = name is "LowerArm" or "StrutPin";
                foreach (var v in pts)
                {
                    var x = (pp.Position + Vector3.Transform(v, pp.Rotation)) / K;
                    if (nearStrut && Vector3.Distance(x, r.Bp[i]) < skip) continue;
                    float gap = e.Gap(i, qi, x, e.Margin);
                    if (gap < e.Margin) { least = gap; where = i; if (Environment.GetEnvironmentVariable("MOUNT_DEBUG") == "3") Console.WriteLine($"    brace {name} hits at pose {i}, {x}"); return false; }
                }
            }
        }
        return true;
    }

    // ---------------------------------------------------------------- the actuator

    private static Quaternion Heading(Vector3 from, Vector3 to) => Rot.AboutY(MathF.Atan2(-(to.Z - from.Z), to.X - from.X));

    private static float SegDist(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1)
    {
        Vector3 d1 = p1 - p0, d2 = q1 - q0, r = p0 - q0;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        float s, t;
        if (a < 1e-9f && e < 1e-9f) return r.Length();
        if (a < 1e-9f) { s = 0f; t = Math.Clamp(f / e, 0f, 1f); }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e < 1e-9f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
            else
            {
                float b = Vector3.Dot(d1, d2), den = a * e - b * b;
                s = den > 1e-9f ? Math.Clamp((b * f - c * e) / den, 0f, 1f) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
                else if (t > 1f) { t = 1f; s = Math.Clamp((b - c) / a, 0f, 1f); }
            }
        }
        return Vector3.Distance(p0 + d1 * s, q0 + d2 * t);
    }

    private static ActChoice? PickActuator(GearAssembly.Layout g, Envelope e, Run brace, bool level, out string note, out float best)
    {
        best = float.MaxValue;
        var eye = g.ActEye;
        float top = MathF.Max(e.Hi.Z, FittingBox(brace).Hi.Z);       // the deck: the gear's top, or raised to the brace's fitting
        float plane = level ? GearAssembly.MountPlane(g) : float.NaN;
        var onStrut = g.MakeLever is null
            ? new[] { (OnBrace: false, L: (g.Lever, g.LeverNeck)) }
            : new[] { -75.0, -60, -45, -30, -15, 0, 15, 30, 45, 60 }.Select(d => (OnBrace: false, L: g.MakeLever(d, 0)))
                .Concat(from side in new[] { -1.0, 1.0 } from down in new[] { 0.1, 0.3, 0.55 } select (OnBrace: false, L: g.MakeLever(side, down)));
        // Or on the brace's upper arm (its own frame: X along the arm from the airframe pin, Z across it
        // in the fold plane), a lug on its top or bottom face near the knee: the actuator breaks the brace
        // and the brace folds the strut (as many fighters' and airliners' main gears do).
        var bl = DragBrace.Plan(brace.B);
        var onBrace = from t in new[] { 0.6f, 0.75f, 0.88f }
                      from side in new[] { -1f, 1f }
                      let hd = 0.5f * (bl.Upper.Depth0 + (bl.Upper.Depth1 - bl.Upper.Depth0) * t)
                      select (OnBrace: true, L: (new Vector3(t * brace.B.Lu, 0f, side * (hd + 1.3f * eye.R)), new Vector2(t * brace.B.Lu, side * 0.2f * hd)));
        var levers = onStrut.Concat(onBrace).ToArray();
        var cands = new List<(float Score, ActChoice C, Vector3[] Lv)>();
        const int NX = 28, NZ = 16;
        var dbg = new int[6];
        var dbgB = new int[6];
        foreach (var (isBrace, (lever, neck)) in levers)
        {
            var lv = new Vector3[N + 1];
            var nk = new Vector3[N + 1];
            Vector3 pivot = isBrace ? brace.A : Vector3.Zero;
            for (int i = 0; i <= N; i++)
            {
                var q = isBrace ? UpperTurn(brace, i) : brace.Q[i];
                lv[i] = pivot + Vector3.Transform(lever, q);
                nk[i] = pivot + Vector3.Transform(new Vector3(neck.X, 0f, neck.Y), q);
            }
            float ra = lever.Length();
            for (int ix = 0; ix <= 2 * NX; ix++)
                for (int iz = 0; iz <= NZ + 1; iz++)
                {
                    // Anchors over the gear's box (and a little past it) for a lever on the strut; for one on
                    // the brace, a finer grid round the brace's airframe pin. The last row (iz = NZ + 1) hangs
                    // the anchor's plate on the mount plane, level with the trunnion blocks' plates, on a grid
                    // twice as fine along the gear.
                    bool onPlane = iz == NZ + 1;
                    if (onPlane ? float.IsNaN(plane) : ix % 2 == 1) continue;
                    float x0 = e.Lo.X - 0.25f * (e.Hi.X - e.Lo.X), x1 = e.Hi.X, z0 = e.Lo.Z - 0.15f * (top - e.Lo.Z);
                    if (isBrace) { x0 = brace.A.X - 3f * brace.B.Lu; x1 = brace.A.X + 3f * brace.B.Lu; z0 = MathF.Max(z0, brace.A.Z - 3f * brace.B.Lu); }
                    var p = new Vector3(x0 + (x1 - x0) * ix / (2 * NX), 0f, z0 + (top - z0) * iz / NZ);
                    var len = new float[N + 1];
                    for (int pass = 0; pass < (onPlane ? 3 : 1); pass++)
                    {
                        // On the plane the anchor's pin sits a neck below it, and the neck depends on the barrel
                        // (sized from the actuator's closed length): settle the two together.
                        if (onPlane)
                        {
                            float br = pass == 0 ? g.ActBarrelR : GearAssembly.BarrelR(eye, len.Min());
                            p.Z = plane - MathF.Max(2.2f * eye.R, eye.R + 1.6f * br + 0.5f) - 0.3f;
                        }
                        for (int i = 0; i <= N; i++) len[i] = Vector3.Distance(p, lv[i]);
                    }
                    bool up = true, down = true;
                    for (int i = 1; i <= N; i++) { if (len[i] < len[i - 1] - 0.02f) up = false; if (len[i] > len[i - 1] + 0.02f) down = false; }
                    dbg[0]++; if (isBrace) dbgB[0]++;
                    if (!up && !down) continue;                            // the actuator only ever extends, or only closes
                    dbg[1]++; if (isBrace) dbgB[1]++;
                    float lMin = len.Min(), lMax = len.Max(), stroke = lMax - lMin;
                    float barrelR = GearAssembly.BarrelR(eye, lMin);
                    float rodLen = lMin - 2.56f * eye.R - 0.3f * barrelR;
                    if (rodLen - stroke < MathF.Max(0.35f * stroke, 2f * barrelR)) continue;   // the rod stays well inside its barrel
                    dbg[2]++; if (isBrace) dbgB[2]++;
                    bool ok = true, anchorUp = true;
                    for (int i = 0; i <= N && ok; i++)
                    {
                        var u = Vector3.Normalize(lv[i] - p);
                        // Leverage: the actuator's line never passes nearer the trunnion than a quarter of the lever.
                        if (Vector3.Cross(u, pivot - p).Length() < 0.25f * ra) { ok = false; dbg[5]++; if (isBrace) dbgB[5]++; }
                        // Never folds back within 45 degrees of the lever's own neck (the rod would hit it).
                        var toNeck = nk[i] - lv[i];
                        if (toNeck.LengthSquared() > 1e-6f && Vector3.Dot(-u, Vector3.Normalize(toNeck)) >= 0.7f) ok = false;
                        if (u.Z >= 0.34f) anchorUp = false;
                    }
                    if (!ok) continue;
                    dbg[3]++; if (isBrace) dbgB[3]++;
                    var c = new ActChoice(lever, neck, p, lMin, lMax, len[0] > len[N], anchorUp, isBrace);
                    var trial = Trial(g, c);
                    var stowed = ActBox(trial, lv[N]);
                    var sweep = Box.Empty;
                    for (int i = 0; i <= N; i += 4) sweep.Add(ActBox(trial, lv[i]));
                    sweep.Add(stowed);
                    if (sweep.Hi.Z > top + 0.05f) continue;
                    dbg[4]++; if (isBrace) dbgB[4]++;
                    // Off the mount plane: a level plate (its neck straight up) by its height from the plane, inch
                    // for inch; a tilted plate (its neck run sideways, away from the actuator) by that and 8 in more.
                    float plateTop = AnchorPlate(trial).Hi.Z;
                    float off = float.IsNaN(plane) ? (anchorUp ? 0f : 0.5f) + 0.02f * (top - plateTop)
                        : anchorUp ? MathF.Abs(p.Z + GearAssembly.AnchorNeck(trial) + 0.3f - plane) : 8f + MathF.Abs(plateTop - 0.25f - plane);
                    float score = stowed.Out(e.Lo, e.Hi) + 0.3f * sweep.Out(e.SLo, e.SHi) + 0.004f * lMax + off;
                    cands.Add((score, c, lv));
                }
        }
        if (Environment.GetEnvironmentVariable("MOUNT_DEBUG") == "1") Console.WriteLine($"  act filters: {string.Join(" ", dbg)}");
        if (Environment.GetEnvironmentVariable("MOUNT_DEBUG") == "1") { var d0 = brace.Knee[0] - brace.A; var d1 = brace.Knee[N] - brace.A; Console.WriteLine($"  upper arm from {MathF.Atan2(d0.Z, d0.X) * 57.3f:F0} to {MathF.Atan2(d1.Z, d1.X) * 57.3f:F0} deg, A {brace.A}, Lu {brace.B.Lu:F1}"); }
        if (Environment.GetEnvironmentVariable("MOUNT_DEBUG") == "1")
            Console.WriteLine($"  on brace: {cands.Count(x => x.C.OnBrace)} candidates, {cands.Count(x => x.C.OnBrace && ActRough(x.C, x.Lv, brace, e, GearAssembly.BarrelR(eye, x.C.Short)))} pass the quick look, best score {cands.Where(x => x.C.OnBrace).Select(x => x.Score).DefaultIfEmpty(-1).Min():F1}; filters by type {string.Join(" ", dbgB)}");
        Array.Clear(Fails);
        int tried = 0;
        foreach (var (score, c, lv) in cands.OrderBy(x => x.Score))
        {
            if (!ActRough(c, lv, brace, e, GearAssembly.BarrelR(eye, c.Short))) continue;
            if (++tried > 80) break;
            if (ActClear(g, c, lv, brace, e))
            {
                best = score;
                note = $"actuator {c.Short:F1}-{c.Long:F1} in, anchor at {c.Anchor.X:F1},{c.Anchor.Z:F1} in{(c.AnchorUp ? " hung from the deck" : "")}, {score:F1} in outside the gear's box ({tried} tried of {cands.Count})";
                return c;
            }
        }
        if (Environment.GetEnvironmentVariable("MOUNT_DEBUG") == "1") Console.WriteLine($"  act fails: {string.Join(" ", Fails)}");
        note = $"actuator: none of {cands.Count} candidates ({tried} checked) clears the gear; the first layout kept";
        return null;
    }

    /// <summary>A quick first look: the actuator's centre line clear of the gear by its barrel's radius at every fourth pose.</summary>
    private static bool ActRough(ActChoice c, Vector3[] lv, Run brace, Envelope e, float r)
    {
        // The barrel's radius (the rod's, past the barrel) round the centre line, against the gear and
        // the brace's capsules, every fourth pose.
        for (int i = N; i >= 0; i -= 4)
        {
            var qi = Quaternion.Inverse(brace.Q[i]);
            float len = Vector3.Distance(c.Anchor, lv[i]);
            for (int k = 0; k <= 12; k++)
            {
                float t = 0.05f + 0.8f * k / 12f;
                float rr = t * len < c.Short - 2f * r ? r : 0.5f * r;
                if (e.Gap(i, qi, Vector3.Lerp(c.Anchor, lv[i], t), rr) < 0.9f * rr) return false;
            }
            Vector3 end = Vector3.Lerp(c.Anchor, lv[i], 0.85f);
            foreach (var (b0, b1, rad) in Capsules(brace, i))
                if (SegDist(c.Anchor, end, b0, b1) < r + rad) return false;
        }
        return true;
    }

    /// <summary>The layout with this actuator (enough of it for the anchor's and actuator's geometry).</summary>
    private static GearAssembly.Layout Trial(GearAssembly.Layout g, ActChoice c) =>
        g with { Lever = c.Lever, LeverNeck = c.Neck, ActFrame = c.Anchor, ActShort = c.Short, ActLong = c.Long, ActExtendedDown = c.ExtDown,
            ActBarrelR = GearAssembly.BarrelR(g.ActEye, c.Short), ActRodR = 0.5f * GearAssembly.BarrelR(g.ActEye, c.Short), AnchorUp = c.AnchorUp, ActOnBrace = c.OnBrace };

    private static Box AnchorPlate(GearAssembly.Layout t)
    {
        var away = GearAssembly.AnchorAway(t);
        float neck = GearAssembly.AnchorNeck(t), half = t.ActEye.Gap / 2f + t.ActEye.Ear + 0.3f;
        var a3 = new Vector3(away.X, 0f, away.Y);
        var across = new Vector3(-away.Y, 0f, away.X);
        var b = Box.Empty;
        b.Add(t.ActFrame, t.ActEye.R);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sy in new[] { -1f, 1f })
                b.Add(t.ActFrame + a3 * (neck + 0.3f + 0.25f) + across * (sx * 1.6f * t.ActEye.R) + new Vector3(0f, sy * half, 0f));
        return b;
    }

    private static Box ActBox(GearAssembly.Layout t, Vector3 lever)
    {
        var b = AnchorPlate(t);
        b.Add(lever, t.ActEye.R);
        b.Add(t.ActFrame, t.ActBarrelR);
        b.Add(t.ActFrame + Vector3.Normalize(lever - t.ActFrame) * MathF.Min(t.ActShort, Vector3.Distance(lever, t.ActFrame)), t.ActBarrelR);
        return b;
    }

    internal static readonly int[] Fails = new int[6];
    private static bool Why(int k, int i) { Fails[k]++; if (Environment.GetEnvironmentVariable("MOUNT_DEBUG") == "2") Console.WriteLine($"    fail {k} at pose {i}"); return false; }

    /// <summary>Whether the actuator and its anchor keep the margin from the strut and wheels, and from the brace, at every pose.</summary>
    private static bool ActClear(GearAssembly.Layout g, ActChoice c, Vector3[] lv, Run brace, Envelope e)
    {
        var t = Trial(g, c);
        var barrel = new Piece { Name = "b", Pool = Pool.Reference };
        var rod = new Piece { Name = "r", Pool = Pool.Reference };
        Structure.Telescope(barrel, rod, t.ActEye, t.ActShort, t.ActBarrelR, t.ActRodR, Cell.Anodize, valve: true);
        var air = new Piece { Name = "a", Pool = Pool.Reference };
        GearAssembly.BuildAnchor(air, t);
        float step = 2f * e.Q * K;
        var bp = Surface(barrel, step);
        var rp = Surface(rod, step);
        var ap = Surface(air, step).Select(v => v / K).ToList();
        // The lever's ears, in the trunnion frame at rest: the part outside the strut (the neck runs into it).
        var ears = new Piece { Name = "l", Pool = Pool.Reference };
        GearAssembly.BuildLever(ears, t);
        var lp = Surface(ears, step).Select(v => v / K).ToList();
        float skip = 2.5f * t.ActEye.R;
        var fit = FittingBox(brace);
        for (int i = N; i >= 0; i--)
        {
            var qi = Quaternion.Inverse(brace.Q[i]);
            var qb = Heading(c.Anchor, lv[i]);
            var qr = Heading(lv[i], c.Anchor);
            bool Bad(Vector3 x) => Vector3.Distance(x, lv[i]) >= skip && e.Gap(i, qi, x, e.Margin) < e.Margin;
            foreach (var v in bp) if (Bad(c.Anchor + Vector3.Transform(v, qb) / K)) return Why(0, i);
            foreach (var v in rp) if (Bad(lv[i] + Vector3.Transform(v, qr) / K)) return Why(1, i);
            foreach (var x in ap) if (e.Gap(i, qi, x, e.Margin) < e.Margin) return Why(2, i);
            // (The ears are welded to the strut's main piece: checked against everything else.)
            foreach (var v in lp)
            {
                var x = c.OnBrace ? brace.A + Vector3.Transform(v, UpperTurn(brace, i)) : Vector3.Transform(v, brace.Q[i]);
                if (e.Gap(i, qi, x, e.Margin, own: c.OnBrace) < e.Margin) return Why(3, i);
            }
            // The brace: capsule against capsule, and the brace's fitting.
            Vector3 end = lv[i] + Vector3.Normalize(c.Anchor - lv[i]) * skip;
            foreach (var (b0, b1, rad) in Capsules(brace, i))
                if (SegDist(c.Anchor, end, b0, b1) < t.ActBarrelR + rad + e.Margin) return Why(4, i);
            for (int k = 0; k <= 10; k++)
            {
                var x = Vector3.Lerp(c.Anchor, end, k / 10f);
                var cl = Vector3.Clamp(x, fit.Lo, fit.Hi);
                if (Vector3.Distance(x, cl) < t.ActBarrelR + e.Margin) return Why(5, i);
            }
        }
        return true;
    }
}
