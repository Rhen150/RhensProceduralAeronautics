using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// The pod's structure (owner, 2026-11-19: "a proper aluminium framed structure with joins and
/// everything with a lowpoly bake in mind", then "the shell first and then the doors then finally add a
/// frame after that, then details"). docs/parts/18_pod_frame.md. Replaces the box bay frame of
/// BayFrame.cs (parked), which ignored the pod.
///
/// Phase 1, the layout, all members inside the skin and clear of everything the gear sweeps:
/// - ring frames round the inside of the skin at stations along the pod, stopping at the door cut and
///   wherever the gear passes (a frame that would meet the gear is cut back, as real frames are);
/// - two longerons along the mounting face's edges (where the skin meets the face), and deck beams
///   across under the face at every ring station: the face is what bolts to the vehicle;
/// - a door surround: members round the door cut, just outside it, lying on the skin;
/// - a post from each of the gear's mounting faces up to the deck, with a deck beam over it.
/// Members are rectangular sections (depth h into the pod, width 0.6 h along the skin), h scaled to the
/// pod: 1.5% of its larger half size, 25 to 90 mm.
/// </summary>
public static class PodFrame
{
    public sealed record Report(float Depth, int Rings, int RingSegments, int Posts, int PostsSkipped, int Clipped, List<string> Notes);

    public static float Depth(PodShell.Fit f) => Math.Clamp(0.015f * MathF.Max(f.W, f.D) * 2f, 0.025f, 0.09f);

    /// <param name="exactClearance">Optional: the least distance from a segment (a, b) to the moving gear in
    /// front of a plane (point, normal), m, for the fitting supports where the padded grid is too coarse.</param>
    /// <param name="faces">The gear's mounting faces, each posed in the gear's frame: centre, outward normal, in-face axis, half sizes.</param>
    public static (Piece Frame, Report Report) Build(PodShell.Fit f, List<Vector2> cut, PodDoors.Cells sweep,
        IEnumerable<(Vector3 C, Vector3 N, Vector3 U, float HalfU, float HalfV)> faces, string name = "PodFrame",
        Func<Vector3, Vector3, Vector3, Vector3, float>? exactClearance = null)
    {
        var un = new PodDoors.Unroll(f);
        var p = new Piece { Name = name, Pool = Pool.Reference };
        float h = Depth(f), bw = 0.6f * h, tSkin = PodDoors.LeafThickness(f);
        int clipped = 0;
        bool InCut(Vector2 q) => cut.Count >= 3 && PodDoors.PointIn(cut, q);
        // Rings stop short of the mounting face's edge by their width and an end clip, where the
        // longeron along the edge takes them (their square ends would otherwise stand above the face).
        float RingEnd(float half) => MathF.Min(0.25f * half, bw + 0.8f * h + tSkin);
        // The member's centre line at a skin point: in from the skin by its half depth (and the skin).
        Vector3 Inside(Vector2 q, float extra = 0f) => un.FromSkin(q) - Normal(un, q, f) * (tSkin + 0.5f * h + extra);
        bool Clear(Vector3 a, Vector3 b)
        {
            int n = Math.Max(1, (int)MathF.Ceiling((b - a).Length() / 0.03f));
            for (int i = 0; i <= n; i++) if (sweep.Hit(Vector3.Lerp(a, b, i / (float)n))) return false;
            return true;
        }
        // A chain of skin points as members: the clear stretches (off the cut, clear of the gear), each
        // swept as one member (shared vertices, capped ends). Returns the stretches made.
        int Chain(IList<Vector2> qs, float depthIn, float width, float depth, bool skipCut = true)
        {
            int runs = 0;
            var run = new List<(Vector3 C, Vector3 N)>();
            void Flush() { if (run.Count >= 2) { Sweep(p, run, width, depth); runs++; } run.Clear(); }
            for (int i = 0; i < qs.Count; i++)
            {
                bool ok = !(skipCut && InCut(qs[i])) && f.G(qs[i].X) > 0.02f;
                var c = un.FromSkin(qs[i]) - Normal(un, qs[i], f) * depthIn;
                if (ok && run.Count > 0 && !Clear(run[^1].C, c)) ok = false;
                if (ok && run.Count == 0 && sweep.Hit(c)) ok = false;
                if (!ok) { if (run.Count > 0 || i > 0) clipped++; Flush(); continue; }
                run.Add((c, Normal(un, qs[i], f)));
            }
            Flush();
            return runs;
        }

        // ---- Ring frames.
        int nRings = Math.Max(3, (int)(f.Len / 0.5f));
        var stations = new List<float>();
        int ringSegs = 0;
        for (int r = 1; r < nRings; r++)
        {
            float x = f.X0 - f.Len * r / nRings;
            if (f.G(x) < 0.3f) continue;          // the thin nose and tail need no frames (stiff by curvature)
            stations.Add(x);
            float half = un.HalfArc * f.G(x);
            int m = Math.Max(8, (int)(2f * half / 0.09f));
            var qs = Enumerable.Range(0, m + 1).Select(i => new Vector2(x, -half + RingEnd(half) + 2f * (half - RingEnd(half)) * i / m)).ToList();
            ringSegs += Chain(qs, tSkin + 0.5f * h, bw, h);
        }
        // ---- Longerons along the mounting face's edges, and deck beams across under the face.
        float xa = f.X0 - 0.08f * f.Len, xb = f.X0 - 0.85f * f.Len;
        foreach (float sg in new[] { -1f, 1f })
        {
            int m = Math.Max(4, (int)((xa - xb) / 0.1f));
            Vector3? prev = null;
            for (int i = 0; i <= m; i++)
            {
                float x = xa - (xa - xb) * i / m;
                float w = f.At(x).W;
                if (w < 1.5f * h) { prev = null; continue; }
                var at = new Vector3(x, f.Y0 + sg * (w - 0.5f * bw - tSkin), f.ZTop - 0.5f * h);
                if (prev is { } pv && Clear(pv, at)) Prims.Beam(p, pv, at, 0.5f * bw, 0.5f * h, Vector3.UnitY, Cell.WingPaint);
                prev = at;
            }
        }
        void Deck(float x)
        {
            float w = f.At(x).W - bw - tSkin;
            if (w < h) return;
            Vector3 a = new(x, f.Y0 - w, f.ZTop - 0.5f * h), b = new(x, f.Y0 + w, f.ZTop - 0.5f * h);
            // In pieces: only the clear stretches.
            int m = Math.Max(2, (int)((b - a).Length() / 0.05f));
            for (int i = 0; i < m; i++)
            {
                Vector3 s0 = Vector3.Lerp(a, b, i / (float)m), s1 = Vector3.Lerp(a, b, (i + 1) / (float)m);
                if (Clear(s0, s1)) Prims.Beam(p, s0, s1, 0.5f * h, 0.5f * bw, Vector3.UnitZ, Cell.WingPaint);
                else clipped++;
            }
        }
        foreach (float x in stations) Deck(x);
        // ---- Door surround: just outside the cut, on the skin, all round.
        if (cut.Count >= 3)
        {
            var ring = Offset(cut, 0.5f * bw + 0.01f);
            var qs = new List<Vector2>();
            for (int k = 0; k <= ring.Count; k++)
            {
                Vector2 a = ring[k % ring.Count], b = ring[(k + 1) % ring.Count];
                int m = Math.Max(1, (int)((b - a).Length() / 0.09f));
                for (int i = 0; i < m; i++) qs.Add(Vector2.Lerp(a, b, i / (float)m));
            }
            qs.Add(qs[0]);
            // The surround lies flatter than a frame: half the depth, wider.
            Chain(qs, tSkin + 0.25f * h, 1.4f * bw, 0.5f * h, skipCut: false);
        }
        // ---- Fitting posts: from each mounting face up to the deck, a deck beam over each.
        int posts = 0, skipped = 0;
        var notes = new List<string>();
        foreach (var (c, n, u, hu, hv) in faces)
        {
            // A pad on the face, then a post straight up from the pad's middle to the deck.
            var v = Vector3.Cross(n, u);
            var top = new Vector3(c.X, c.Y, f.ZTop - h);
            float padT = 0.4f * h;
            var padC = c + n * (0.5f * padT);
            Prims.Box(p, padC, new Vector3(hu + 0.1f * h, hv + 0.1f * h, 0.5f * padT), Quaternion.CreateFromRotationMatrix(new Matrix4x4(u.X, u.Y, u.Z, 0, v.X, v.Y, v.Z, 0, n.X, n.Y, n.Z, 0, 0, 0, 0, 1)), Cell.Primer);
            var from = c + n * padT;
            // A straight member from the pad along each bay axis that does not point back into the fitting,
            // to the skin (a ring frame takes it there) or up to the deck (a deck beam takes it); the
            // shortest that keeps clear of the gear. The pad squares the fitting's face to it.
            (Vector3 Dir, Vector3 Foot, bool Deck, float Len)? best = null;
            var why = new List<string>();
            foreach (var d in new[] { Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, -Vector3.UnitZ })
            {
                if (Vector3.Dot(d, n) < -0.2f) continue;
                Vector3 e = from;
                bool deck = false, hitSkin = false;
                for (int i = 0; i < 3000; i++)
                {
                    e += d * 0.01f;
                    if (d.Z > 0.5f && e.Z >= f.ZTop - h) { deck = true; break; }
                    if (un.E(e) >= 1f || e.Z >= f.ZTop) { hitSkin = un.E(e) >= 1f; break; }
                }
                if (!deck && !hitSkin) { why.Add($"{d}: nothing reached"); continue; }
                // On the skin, the end comes back far enough that the member's square corners stay
                // inside however slanted it meets the skin (half its width times the slant's tangent).
                float back = tSkin + 0.5f * h;
                if (!deck)
                {
                    var ns = Normal(un, un.ToSkin(e), f);
                    float cos = MathF.Max(0.2f, MathF.Abs(Vector3.Dot(d, ns)));
                    back = tSkin + 0.75f * bw * MathF.Sqrt(1f - cos * cos) / cos + 0.005f;
                }
                var foot = deck ? new Vector3(e.X, e.Y, f.ZTop - h) : e - d * back;
                // Ending on the skin inside the door cut would hang it on a door.
                if (hitSkin && InCut(un.ToSkin(e))) { why.Add($"{d}: lands in the door cut"); continue; }
                float len = (foot - from).Length();
                if (len < 0.25f * h) { best = (d, foot, deck, len); break; }
                if (best is { } b0 && len >= b0.Len) continue;
                // Clear of the gear in front of the fitting's face (its own arm, swinging in the clevis
                // behind the face, is the fitting's business, not the member's).
                bool clearAhead = true;
                {
                    Vector3 a0 = from + d * MathF.Min(0.03f, 0.5f * len);
                    int ns = Math.Max(1, (int)MathF.Ceiling((foot - a0).Length() / 0.03f));
                    for (int i = 0; i <= ns && clearAhead; i++) if (sweep.HitAhead(Vector3.Lerp(a0, foot, i / (float)ns), c, n)) clearAhead = false;
                }
                // The grid is conservative (padded cells); where it says no, the exact distance from the
                // member's line to the moving gear in front of the face decides, when the caller has it:
                // half the member's width (its corner) and a centimetre clear.
                if (!clearAhead && exactClearance is not null)
                {
                    Vector3 a0 = from + d * MathF.Min(0.03f, 0.5f * len);
                    float gap = exactClearance(a0, foot, c, n);
                    if (gap >= 0.71f * bw + 0.01f) { clearAhead = true; notes.Add($"face at {c.X:F2},{c.Y:F2},{c.Z:F2}: {d} member passes by the exact check, {gap * 100:F1} cm from the moving gear"); }
                    else why.Add($"{d}: exact gap {gap * 100:F1} cm over {len:F2} m");
                }
                if (!clearAhead)
                {
                    // Where along it the gear is met.
                    float at = -1f;
                    for (float t = MathF.Min(0.03f, 0.5f * len); t <= len; t += 0.01f) if (sweep.HitAhead(from + d * t, c, n)) { at = t; break; }
                    why.Add($"{d}: gear at {at:F2} of {len:F2} m");
                    continue;
                }
                best = (d, foot, deck, len);
            }
            if (best is { } bs)
            {
                if (bs.Len >= 0.25f * h)
                    Prims.Beam(p, from, bs.Foot, 0.5f * bw, 0.5f * bw, MathF.Abs(bs.Dir.X) > 0.5f ? Vector3.UnitY : Vector3.UnitX, Cell.WingPaint);
                // A frame or deck beam already within 0.3 m takes the support (a second one beside it would
                // overlap it, and the bake sees through overlapping members).
                bool near = stations.Any(x => MathF.Abs(x - (bs.Deck ? c.X : bs.Foot.X)) < 0.3f);
                if (bs.Deck) { if (!near) { Deck(c.X); stations.Add(c.X); } }
                else if (!near)
                {
                    var q = un.ToSkin(bs.Foot + bs.Dir * (tSkin + 0.5f * h));
                    stations.Add(q.X);
                    float half = un.HalfArc * f.G(q.X);
                    int m = Math.Max(8, (int)(2f * half / 0.09f));
                    Chain(Enumerable.Range(0, m + 1).Select(i => new Vector2(q.X, -half + RingEnd(half) + 2f * (half - RingEnd(half)) * i / m)).ToList(), tSkin + 0.5f * h, bw, h);
                }
                posts++;
            }
            else { skipped++; notes.Add($"face at {c.X:F2},{c.Y:F2},{c.Z:F2} normal {n.X:F2},{n.Y:F2},{n.Z:F2}: no clear member along any axis ({string.Join("; ", why)})"); }
        }
        return (p, new Report(h, stations.Count, ringSegs, posts, skipped, clipped, notes));
    }

    /// <summary>
    /// A member of rectangular section swept along a run of centre points, each with the skin's normal
    /// there (the section's depth runs along it, its width along the skin across the run): shared
    /// vertices along the run, flat-shaded faces, capped ends. One chart per face strip.
    /// </summary>
    public static void Sweep(Piece p, List<(Vector3 C, Vector3 N)> run, float width, float depth)
    {
        int n = run.Count;
        var frames = new (Vector3 C, Vector3 D, Vector3 W)[n];
        for (int i = 0; i < n; i++)
        {
            var t = Vector3.Normalize(run[Math.Min(n - 1, i + 1)].C - run[Math.Max(0, i - 1)].C);
            var d = Vector3.Normalize(run[i].N - t * Vector3.Dot(run[i].N, t));
            frames[i] = (run[i].C, d, Vector3.Cross(t, d));
        }
        float hw = 0.5f * width, hd = 0.5f * depth;
        // Four faces round the section: +D, +W, -D, -W.
        var faces = new (float Sd, float Sw, float Ed, float Ew, int Nd, int Nw)[]
        {
            (1, -1, 1, 1, 1, 0), (1, 1, -1, 1, 0, 1), (-1, 1, -1, -1, -1, 0), (-1, -1, 1, -1, 0, -1),
        };
        foreach (var (sd, sw, ed, ew, nd, nw) in faces)
        {
            p.NewChart();
            float run0 = 0f;
            int prevA = -1, prevB = -1;
            for (int i = 0; i < n; i++)
            {
                var fr = frames[i];
                if (i > 0) run0 += (fr.C - frames[i - 1].C).Length();
                var nrm = fr.D * nd + fr.W * nw;
                int a = p.Add(fr.C + fr.D * (sd * hd) + fr.W * (sw * hw), nrm, Palette.Uv(Cell.WingPaint, 0f, 0f), new Vector2(run0, 0f));
                int b = p.Add(fr.C + fr.D * (ed * hd) + fr.W * (ew * hw), nrm, Palette.Uv(Cell.WingPaint, 1f, 0f), new Vector2(run0, (sd != ed ? depth : width)));
                if (i > 0) p.Quad(prevA, a, b, prevB);
                prevA = a; prevB = b;
            }
        }
        // Bake detail: a rivet row down the middle of the member's inner face (it is riveted through its
        // skin-side flange; the heads show inside), and an angle clip at each end where it meets the
        // skin, a longeron or the next member, with two rivets.
        if (Lod.Bake)
        {
            float pitch = MathF.Max(0.035f, 3f * width), acc = 0f;
            float rd = Math.Clamp(0.09375f * depth / 0.03f, 0.09375f, 0.1875f);
            for (int i = 1; i < n; i++)
            {
                acc += (frames[i].C - frames[i - 1].C).Length();
                if (acc < pitch) continue;
                acc = 0f;
                var fr = frames[i];
                BakeDetail.Rivet(p, (fr.C - fr.D * hd) / HydraulicSpec.InchF, -fr.D, rd);
            }
            foreach (int i in new[] { 0, n - 1 })
            {
                var fr = frames[i];
                var t = Vector3.Cross(fr.D, fr.W) * (i == 0 ? -1f : 1f);
                var q = Quaternion.CreateFromRotationMatrix(new Matrix4x4(t.X, t.Y, t.Z, 0, fr.W.X, fr.W.Y, fr.W.Z, 0, fr.D.X, fr.D.Y, fr.D.Z, 0, 0, 0, 0, 1));
                var clipC = fr.C + t * (0.6f * depth) + fr.D * (0.0f);
                Prims.Box(p, clipC, new Vector3(0.6f * depth, 0.55f * width, 0.08f * depth), q, Cell.Primer);
                foreach (float sg in new[] { -1f, 1f })
                    BakeDetail.Rivet(p, (clipC + fr.W * (sg * 0.25f * width) + fr.D * (0.08f * depth)) / HydraulicSpec.InchF, fr.D, rd);
            }
        }
        // End caps.
        foreach (int i in new[] { 0, n - 1 })
        {
            var fr = frames[i];
            var t = Vector3.Cross(fr.D, fr.W) * (i == 0 ? -1f : 1f);
            p.NewChart();
            var idx = new[] { (1f, 1f), (1f, -1f), (-1f, -1f), (-1f, 1f) }
                .Select(q => p.Add(fr.C + fr.D * (q.Item1 * hd) + fr.W * (q.Item2 * hw), t, Palette.Uv(Cell.WingPaint, 0.5f, 0.5f), new Vector2(q.Item2 * hw, q.Item1 * hd))).ToArray();
            p.Quad(idx[0], idx[1], idx[2], idx[3]);
        }
    }

    private static Vector3 Normal(PodDoors.Unroll un, Vector2 q, PodShell.Fit f)
    {
        float e = 1e-3f * MathF.Max(1f, f.Len);
        Vector3 dx = un.FromSkin(q + new Vector2(e, 0f)) - un.FromSkin(q - new Vector2(e, 0f));
        Vector3 ds = un.FromSkin(q + new Vector2(0f, e)) - un.FromSkin(q - new Vector2(0f, e));
        var n = Vector3.Cross(dx, ds);
        var pt = un.FromSkin(q);
        var outward = new Vector3(0f, pt.Y - f.Y0, pt.Z - f.ZTop);
        if (n.LengthSquared() < 1e-14f) n = outward;
        return Vector3.Normalize(Vector3.Dot(n, outward) >= 0f ? n : -n);
    }

    /// <summary>Each edge of a polygon moved outward by d (either winding); corners where neighbours meet.</summary>
    public static List<Vector2> Offset(List<Vector2> poly, float d)
    {
        float area = 0f;
        for (int k = 0; k < poly.Count; k++) { var a = poly[k]; var b = poly[(k + 1) % poly.Count]; area += a.X * b.Y - b.X * a.Y; }
        float w = MathF.Sign(area);
        int n = poly.Count;
        var lines = new List<(Vector2 P, Vector2 T)>();
        for (int k = 0; k < n; k++)
        {
            Vector2 a = poly[k], b = poly[(k + 1) % n];
            var t = Vector2.Normalize(b - a);
            lines.Add((a + w * new Vector2(t.Y, -t.X) * d, t));
        }
        var outp = new List<Vector2>();
        for (int k = 0; k < n; k++)
        {
            var (p1, t1) = lines[(k + n - 1) % n]; var (p2, t2) = lines[k];
            float den = t1.X * t2.Y - t1.Y * t2.X;
            if (MathF.Abs(den) < 1e-9f) { outp.Add(p2); continue; }
            var dp = p2 - p1;
            float s = (dp.X * t2.Y - dp.Y * t2.X) / den;
            outp.Add(p1 + t1 * s);
        }
        return outp;
    }
}
