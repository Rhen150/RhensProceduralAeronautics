using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Lug, clevis and arm shapes shared by the hinges (part 7), torque links (part 5) and braces
/// (part 6). Everything is sized from the pin diameter by the rules in docs/parts/07_hinge_fitting.md,
/// so one set of numbers scales from a light aircraft to an airliner. Inches in, metres out. A
/// link lies in the X-Z plane with its pins along Y.
/// </summary>
public static class Structure
{
    private const float K = HydraulicSpec.InchF;
    private static Vector3 M(float x, float y, float z) => new Vector3(x, y, z) * K;

    /// <summary>
    /// Lug proportions for one pin. Hole = bushing OD; boss radius R = 1.0 x hole (edge distance
    /// e/D = 1.0); lug thickness T = 0.8 pin (D/T = 1.25, well inside the D/t &lt;= 5 range of the
    /// Melcon-Hoblit charts); a clevis ear is 0.55 T (two ears share the load); the clevis bushings'
    /// flanges face the lug and take its side load.
    /// </summary>
    public sealed record LugSize(float Pin, float Hole, float R, float T, float Ear, float FlangeT, float FlangeOD, float Clear)
    {
        /// <summary>Inner span of a clevis that holds a member <paramref name="width"/> wide, flanges included.</summary>
        public float GapFor(float width) => width + 2f * FlangeT + 2f * Clear;
        public float Gap => GapFor(T);
        public float ClevisWidth => Gap + 2f * Ear;
    }

    public static LugSize Lug(float pin, float? thickness = null)
    {
        var (od, ft) = Hardware.BushingFor(pin);
        float r = od;
        float t = thickness ?? MathF.Max(0.25f, 0.8f * pin);
        float ear = MathF.Max(0.19f, 0.55f * t);
        return new LugSize(pin, od, r, t, ear, ft, (od + 2f * r) / 2f, MathF.Max(0.012f, 0.01f * pin));
    }

    /// <summary>
    /// A plate with the lug hole at <paramref name="c"/> (x, z), from y0 to y1. The outline is the
    /// convex hull of the boss circle and the <paramref name="extra"/> points (relative to c).
    /// </summary>
    public static void Plate(Piece p, Vector2 c, LugSize l, float y0, float y1, IEnumerable<Vector2> extra, Cell cell, float? r = null, float? hole = null)
    {
        // The boss circle has as many points as HoledPlate samples (Lod.Seg(48) both), so each lands
        // on a sample and the ring's count is the samples plus the extra corners at every size.
        // With a 48-point circle under 16 game samples, the points the hull drops behind the neck
        // (which ones depends on the plate's proportions) changed the count between two sizes of one
        // preset, and the game plates carried 48 points round a boss the samples meant to be 16.
        var outline = Prims.Hull(Prims.Circle(r ?? l.R, Lod.Seg(48)).Concat(extra)).Select(q => q * K).ToList();
        Prims.HoledPlate(p, outline, (hole ?? l.Hole) / 2f * K, M(c.X, 0f, c.Y), Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, y0 * K, y1 * K, cell, Cell.Bronze);
    }

    /// <summary>The neck points of a lug that runs off toward <paramref name="toward"/> (a unit vector in x, z).</summary>
    public static IEnumerable<Vector2> Neck(Vector2 toward, float length, float halfWidth)
    {
        Vector2 n = new(-toward.Y, toward.X);
        yield return toward * length + n * halfWidth;
        yield return toward * length - n * halfWidth;
    }

    /// <summary>A single lug, centred on y = 0, with a plain bushing through it.</summary>
    public static void SingleLug(Piece p, Vector2 c, LugSize l, IEnumerable<Vector2> extra, Cell cell, float? width = null)
    {
        float w = width ?? l.T;
        Plate(p, c, l, -w / 2f, w / 2f, extra, cell);
        Hardware.Bushing(p, new Vector3(c.X, -w / 2f, c.Y), Vector3.UnitY, l.Pin, l.Hole, w, 0f, 0f);
    }

    /// <summary>
    /// Two clevis ears whose inner faces stand <paramref name="gap"/> apart, each with a flanged
    /// bushing whose flange faces into the gap.
    /// </summary>
    public static void ClevisEars(Piece p, Vector2 c, LugSize l, float gap, IEnumerable<Vector2> extra, Cell cell)
    {
        var ex = extra.ToList();
        foreach (float s in new[] { -1f, 1f })
        {
            float y0 = s * gap / 2f, y1 = s * (gap / 2f + l.Ear);
            Plate(p, c, l, MathF.Min(y0, y1), MathF.Max(y0, y1), ex, cell);
            Hardware.Bushing(p, new Vector3(c.X, y0, c.Y), Vector3.UnitY * s, l.Pin, l.Hole, l.Ear, l.FlangeOD, l.FlangeT);
        }
    }

    /// <summary>
    /// A flanged I-section from a to b (inches): half depth hd0 at a, hd1 at b; flanges
    /// <paramref name="width"/> wide across <paramref name="side"/>; web <paramref name="web"/> thick.
    /// </summary>
    public static void IBeam(Piece p, Vector3 a, Vector3 b, Vector3 side, float hd0, float hd1, float width, float web, float flange, Cell cell)
    {
        Vector3 dir = b - a;
        float len = dir.Length();
        dir /= len;
        Vector3 w = Vector3.Normalize(side - Vector3.Dot(side, dir) * dir);
        Vector3 n = Vector3.Cross(w, dir);
        List<Vector2> Q(params (float, float)[] q) => q.Select(t => new Vector2(t.Item1, t.Item2) * K).ToList();
        Prims.Prism(p, Q((0, -hd0 + flange), (len, -hd1 + flange), (len, hd1 - flange), (0, hd0 - flange)), a * K, w, dir, n, -web / 2f * K, web / 2f * K, cell);
        Prims.Prism(p, Q((0, hd0 - flange), (len, hd1 - flange), (len, hd1), (0, hd0)), a * K, w, dir, n, -width / 2f * K, width / 2f * K, cell);
        Prims.Prism(p, Q((0, -hd0), (len, -hd1), (len, -hd1 + flange), (0, -hd0 + flange)), a * K, w, dir, n, -width / 2f * K, width / 2f * K, cell);
    }

    /// <summary>A round tube from a to b with a welded fitting cone at each end (radius r, cones out to rc).</summary>
    public static void Tube(Piece p, Vector3 a, Vector3 b, float r, Cell cell, float cone = 0f, float rc = 0f)
    {
        Vector3 dir = Vector3.Normalize(b - a);
        float len = Vector3.Distance(a, b);
        if (cone <= 0f)
        {
            Hardware.TurnedSmooth(p, a, dir, cell, 24, (0f, 0f), (r, 0.001f), (r, len - 0.001f), (0f, len));
            return;
        }
        Hardware.TurnedSmooth(p, a, dir, cell, 24, (0f, 0f), (rc, 0.001f), (rc, cone * 0.25f), (r * 0.98f, cone), (r, cone * 1.1f),
            (r, len - cone * 1.1f), (r * 0.98f, len - cone), (rc, len - cone * 0.25f), (rc, len - 0.001f), (0f, len));
    }

    public enum Section { IBeam, Tube }

    /// <summary>
    /// The shape of one structural arm. Base pin at the origin, far pin at (L, 0, 0). Base end:
    /// a single lug, or (BaseWidth &gt; 0) a cross tube that wide for an A-frame. Far end: a single lug
    /// or a clevis. <paramref name="Crotch"/> is how far the clevis slot runs back from its pin, so
    /// the mating link can swing in it; depth is the section's full depth at each end.
    /// </summary>
    public sealed record ArmShape(float L, LugSize Base, LugSize Far, bool FarClevis, Section Section,
        float Depth0, float Depth1, float BaseWidth = 0f, float Crotch = 0f, float FarGap = 0f, Cell Cell = Cell.StrutPaint,
        float FarNeck = 0f);

    /// <summary>Builds an arm (see <see cref="ArmShape"/>) into <paramref name="p"/>.</summary>
    public static void Arm(Piece p, ArmShape a)
    {
        float hd0 = a.Depth0 / 2f, hd1 = a.Depth1 / 2f;
        LugSize lb = a.Base, lf = a.Far;
        float farX = a.L;
        float gap = a.FarGap > 0f ? a.FarGap : lf.Gap;
        float earMid = gap / 2f + lf.Ear / 2f;
        float crotch = MathF.Max(a.Crotch, lf.R + 0.25f * lf.R);
        float tubeR = MathF.Min(hd0, hd1) * 0.85f;

        // ---- Far end.
        float farNeck;        // where the arm body meets the far end, measured back from the far pin
        if (a.FarClevis)
        {
            farNeck = crotch + 0.35f * lf.R;
            ClevisEars(p, new Vector2(farX, 0f), lf, gap, Neck(-Vector2.UnitX, farNeck, hd1), a.Cell);
            // Crotch block joining the ears behind the slot.
            Prims.Box(p, M(farX - crotch - 0.175f * lf.R, 0f, 0f), new Vector3(0.175f * lf.R, gap / 2f + lf.Ear * 0.5f, hd1 * 0.92f) * K, Quaternion.Identity, a.Cell);
        }
        else
        {
            // A lug that swings inside a clevis keeps a straight neck as far back as the clevis slot runs.
            farNeck = MathF.Max(1.5f * lf.R, a.FarNeck);
            SingleLug(p, new Vector2(farX, 0f), lf, Neck(-Vector2.UnitX, farNeck, hd1), a.Cell);
        }

        // ---- Base end and body.
        if (a.BaseWidth <= 0f)
        {
            float baseNeck = 1.5f * lb.R;
            SingleLug(p, Vector2.Zero, lb, Neck(Vector2.UnitX, baseNeck, hd0), a.Cell);
            Vector3 s = new(baseNeck * 0.7f, 0f, 0f), e = new(farX - farNeck * 0.85f, 0f, 0f);
            if (a.Section == Section.IBeam)
            {
                float width = MathF.Min(lb.T, a.FarClevis ? gap + 2f * lf.Ear : lf.T);
                IBeam(p, s, e, Vector3.UnitY, hd0, hd1, width, 0.3f * width, 0.16f * MathF.Min(a.Depth0, a.Depth1), a.Cell);
            }
            else
                // Welded steel tube: each end swaged down to a tang no thicker than its lug, so the
                // tube's full diameter starts clear of the clevis it hangs in.
                Tube(p, s, e, tubeR, a.Cell, MathF.Max(lb.R, lf.R) * 1.2f, MathF.Min(lb.T, lf.T) * 0.45f);
            return;
        }

        // A-frame: a cross tube at the base, two legs converging on the far end.
        float W = a.BaseWidth;
        Plate(p, Vector2.Zero, lb, -W / 2f, W / 2f, Array.Empty<Vector2>(), a.Cell);
        float bush = MathF.Min(W / 2f, 1.3f * lb.T);
        foreach (float s in new[] { -1f, 1f })
            Hardware.Bushing(p, new Vector3(0f, s * W / 2f, 0f), -Vector3.UnitY * s, lb.Pin, lb.Hole, bush, 0f, 0f);
        float legW = a.FarClevis ? lf.Ear : lf.T * 0.5f;
        float legY0 = W / 2f - legW / 2f - 0.05f * W, legY1 = a.FarClevis ? earMid : lf.T * 0.25f;
        float x0 = lb.R * 0.55f, x1 = farX - farNeck * 0.9f;
        foreach (float s in new[] { -1f, 1f })
        {
            Vector3 a0 = new(x0, s * legY0, 0f), a1 = new(x1, s * legY1, 0f);
            if (a.Section == Section.IBeam)
                IBeam(p, a0, a1, Vector3.UnitY, hd0, hd1, legW, 0.32f * legW, 0.16f * MathF.Min(a.Depth0, a.Depth1), a.Cell);
            else
                Tube(p, a0, a1, tubeR, a.Cell);
        }
        // Webs between the legs: a shear web near the far end, a box rib near the cross tube.
        float LegY(float x) => legY0 + (legY1 - legY0) * (x - x0) / (x1 - x0);
        float webT = 0.18f * MathF.Min(a.Depth0, a.Depth1);
        void Web(float xa, float xb)
        {
            var poly = new List<Vector2> { new(xa, -LegY(xa)), new(xb, -LegY(xb)), new(xb, LegY(xb)), new(xa, LegY(xa)) };
            Prims.Prism(p, poly.Select(q => q * K).ToList(), Vector3.Zero, Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, -webT / 2f * K, webT / 2f * K, a.Cell);
        }
        // The far web stops inside the crotch block: any closer and it would sit in the clevis slot.
        float webEnd = a.FarClevis ? farX - crotch - 0.1f * lf.R : x1 + 0.1f * farNeck;
        Web(MathF.Min(webEnd, x1) - 0.32f * (x1 - x0), webEnd);
        Web(x0 + 0.3f * lb.R, x0 + 0.3f * lb.R + 0.12f * (x1 - x0));
    }

    /// <summary>
    /// A clevis on a collar round a vertical strut (axis Z through the origin, radius
    /// <paramref name="strutR"/>): ears <paramref name="gap"/> apart holding a pin at
    /// <paramref name="pin"/> (x, z), x outboard of the strut.
    /// </summary>
    /// <summary>
    /// A telescoping strut (shock, damper, trimmer): a barrel with its eye at its own origin and a
    /// rod with its eye at its own origin, each running along local +X toward the other eye. Sized
    /// for a shortest pin-to-pin length <paramref name="shortLen"/>: there the barrel's end just
    /// clears the rod's eye and the rod's tip just clears the barrel's top cap.
    /// </summary>
    public static void Telescope(Piece barrel, Piece rod, LugSize eye, float shortLen, float barrelR, float rodR, Cell barrelCell, bool valve)
    {
        float eyeNeck = 1.6f * eye.R;
        SingleLug(barrel, Vector2.Zero, eye, Neck(Vector2.UnitX, eyeNeck, 0.8f * eye.R), barrelCell);
        float barrelLen = shortLen - eyeNeck - 0.4f * eye.R - eyeNeck * 0.8f;
        Hardware.Turned(barrel, new Vector3(eyeNeck * 0.8f, 0f, 0f), Vector3.UnitX, barrelCell, 40,
            (0f, 0f), (barrelR * 0.8f, 0f), (barrelR, 0.15f * barrelR), (barrelR, barrelLen * 0.15f), (barrelR * 0.94f, barrelLen * 0.17f),
            (barrelR * 0.94f, barrelLen - 0.25f * barrelR), (barrelR * 1.02f, barrelLen - 0.2f * barrelR), (barrelR * 1.02f, barrelLen), (rodR + 0.02f, barrelLen));
        // Charging valve (or bleed fitting) on the barrel's top cap.
        if (valve) Hardware.GreaseFitting(barrel, new Vector3(eyeNeck + 0.12f * barrelLen, 0f, barrelR * 0.97f), Vector3.UnitZ, 0.4375f);
        SingleLug(rod, Vector2.Zero, eye, Neck(Vector2.UnitX, eyeNeck, 0.7f * eye.R), Cell.Steel);
        float rodLen = shortLen - 1.6f * eyeNeck - 0.3f * barrelR;
        Hardware.TurnedSmooth(rod, new Vector3(eyeNeck * 0.8f, 0f, 0f), Vector3.UnitX, Cell.Chrome, 32,
            (0f, 0f), (rodR, 0.001f), (rodR, rodLen), (0f, rodLen + 0.001f));
    }

    /// <summary>
    /// Raises a strut's fixed pin (from <paramref name="start"/>, by <paramref name="step"/>) until the
    /// shortest pin-to-pin length over the motion is at least 2.2 x the stroke plus four eye radii, so
    /// a <see cref="Telescope"/> always holds its rod well inside its barrel. Returns the pin and the
    /// shortest and longest lengths.
    /// </summary>
    public static (Vector3 Top, float Short, float Long) PlaceTelescope(Vector3 start, Vector3 step, Func<Vector3, (float, float)> range, LugSize eye)
    {
        Vector3 top = start;
        float lo = 0f, hi = 0f;
        for (int i = 0; i < 60; i++, top += step)
        {
            (lo, hi) = range(top);
            if (lo >= 2.2f * (hi - lo) + 4f * eye.R) break;
        }
        return (top, lo, hi);
    }

    /// <summary>How far a collar stands out from its strut; a pin sits at least this plus 1.25 R out.</summary>
    public static float CollarWall(LugSize l) => 0.2f * l.R + 0.2f;

    /// <param name="split">A clamped collar (the default): split on the side away from the clevis, two
    /// lugs pulled together by two pinch bolts (the bolts are bake detail). False for a collar that
    /// turns on its strut (a steering collar).</param>
    public static void CollarClevis(Piece p, Vector2 pin, float strutR, LugSize l, float gap, Cell cell, bool split = true)
    {
        float half = gap / 2f + l.Ear, h = MathF.Max(l.R * 1.2f, half * 0.6f);
        var neck = new[] { new Vector2(-(pin.X - strutR * 0.8f), -h), new Vector2(-(pin.X - strutR * 0.8f), h) };
        ClevisEars(p, pin, l, gap, neck, cell);
        // The collar ring, and a pad joining it to the ears.
        Hardware.Turned(p, new Vector3(0f, 0f, pin.Y - h * 1.1f), Vector3.UnitZ, cell, 48,
            (strutR, 0f), (strutR + 0.12f * l.R + 0.15f, 0f), (strutR + CollarWall(l), h * 0.3f), (strutR + CollarWall(l), h * 1.9f),
            (strutR + 0.12f * l.R + 0.15f, h * 2.2f), (strutR, h * 2.2f));
        // It stops short of the boss circle so whatever turns on the pin keeps its clearance.
        float padEnd = pin.X - 1.15f * l.R;
        Prims.Box(p, M((strutR * 0.9f + padEnd) / 2f, 0f, pin.Y), new Vector3((padEnd - strutR * 0.9f) / 2f, half, h * 0.95f) * K, Quaternion.Identity, cell);
        if (!split) return;
        var b = Hardware.Nearest(MathF.Max(0.19f, 0.22f * l.Pin));
        float wall = CollarWall(l), lugT = MathF.Max(0.15f, 0.9f * b.D), slot = 0.06f, len = 2.2f * b.HeadAF / 2f + 0.15f;
        float x0 = -(strutR + 0.4f * wall), x1 = -(strutR + wall + len), zh = MathF.Min(1.0f * h, 0.5f * b.HeadAF + 1.2f * h * 0.5f);
        foreach (float sy in new[] { -1f, 1f })
            Prims.Box(p, M((x0 + x1) / 2f, sy * (slot + lugT / 2f), pin.Y), new Vector3((x0 - x1) / 2f, lugT / 2f, zh) * K, Quaternion.Identity, cell);
        float bx = x1 + len * 0.45f;
        foreach (float dz in new[] { -0.5f * zh, 0.5f * zh })
        {
            BakeDetail.FaceBolt(p, new Vector3(bx, -(slot + lugT), pin.Y + dz), -Vector3.UnitY, b);
            BakeDetail.FaceNut(p, new Vector3(bx, slot + lugT, pin.Y + dz), Vector3.UnitY, b);
        }
    }
}
