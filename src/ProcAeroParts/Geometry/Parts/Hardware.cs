using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 12 (docs/parts/12_hardware.md): the fasteners every hinge and arm uses. AN3-AN20 hex bolts
/// with AN310 castle nuts, AN960 washers and MS24665 cotter pins; MS15001 grease fittings; flanged
/// bronze bushings; and, above 3/4 in, the hollow landing gear pin held by a through-bolt with an
/// anti-rotation keeper. Every helper takes inches in the caller's frame and writes metres.
/// </summary>
public static class Hardware
{
    public const float K = HydraulicSpec.InchF;
    public static Vector3 M(Vector3 inch) => inch * K;

    /// <summary>One AN bolt size with its nut, washer and cotter pin (inches).</summary>
    public readonly record struct AnSize(int Dash, float D, string Thread, float HeadAF, float HeadH, float NutH,
        float WasherOD, float WasherT, float Cotter)
    {
        public float NutAF => HeadAF;
    }

    private static AnSize Size(int dash, float d, string thread, float cotter)
    {
        // Head and nut across flats: max(1.5 D, D + 3/16) matches AN3 3/8, AN4 7/16, AN5 1/2, AN6 9/16, AN8 3/4.
        float af = dash == 3 ? 0.375f : MathF.Max(1.5f * d, d + 0.1875f);
        float washerOD = 1.75f * d + 0.0625f, washerT = d <= 0.5f ? 0.0625f : 0.125f;
        return new AnSize(dash, d, thread, af, 0.6f * d + 0.016f, d + 0.0625f, washerOD, washerT, cotter);
    }

    /// <summary>AN3 to AN20: diameter and thread from MIL-B-6812 (TM 1-1500-204-23-6 table); the rest per the spec sheet.</summary>
    public static readonly AnSize[] An =
    {
        Size(3, 0.190f, "10-32", 0.0625f), Size(4, 0.250f, "1/4-28", 0.0625f), Size(5, 0.3125f, "5/16-24", 0.0625f),
        Size(6, 0.375f, "3/8-24", 0.09375f), Size(7, 0.4375f, "7/16-20", 0.09375f), Size(8, 0.500f, "1/2-20", 0.09375f),
        Size(9, 0.5625f, "9/16-18", 0.125f), Size(10, 0.625f, "5/8-18", 0.125f), Size(12, 0.750f, "3/4-16", 0.125f),
        Size(14, 0.875f, "7/8-14", 0.125f), Size(16, 1.000f, "1-14", 0.125f), Size(18, 1.125f, "1-1/8-12", 0.15625f),
        Size(20, 1.250f, "1-1/4-12", 0.15625f),
    };

    /// <summary>
    /// The AN size if <paramref name="d"/> is one, else the same rules carried to any diameter (an
    /// axle nut on a 5 in axle): dash 0, thread "special", cotter 0.04 D.
    /// </summary>
    public static AnSize SizeFor(double d)
    {
        var an = An.FirstOrDefault(s => MathF.Abs(s.D - (float)d) < 0.005f);
        return an.Dash != 0 ? an : Size(0, (float)d, "special", MathF.Max(0.0625f, 0.04f * (float)d));
    }

    /// <summary>The smallest AN size at least <paramref name="d"/> across (the largest if none is).</summary>
    public static AnSize Nearest(double d) => An.FirstOrDefault(s => s.D >= d - 0.005, An[^1]);

    /// <summary>Two unit vectors at right angles to <paramref name="dir"/>.</summary>
    public static (Vector3 U, Vector3 V) Basis(Vector3 dir)
    {
        Vector3 u = Prims.AnyPerpendicular(dir);
        return (u, Vector3.Cross(dir, u));
    }

    private static List<Vector2> Hex(float af, float turn = 0f) =>
        Enumerable.Range(0, 6).Select(i =>
        {
            float a = turn + MathF.PI / 3f * i + MathF.PI / 6f;
            float r = af / 2f / MathF.Cos(MathF.PI / 6f);
            return new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r) * K;
        }).ToList();

    /// <summary>A turned shape on an axis: profile in (radius, distance along <paramref name="dir"/>) inches.</summary>
    public static void Turned(Piece p, Vector3 at, Vector3 dir, Cell cell, int seg, params (float R, float Z)[] pts)
    {
        var prof = new Profile();
        for (int i = 0; i + 1 < pts.Length; i++) prof.Hard(cell, (pts[i].R * K, pts[i].Z * K), (pts[i + 1].R * K, pts[i + 1].Z * K));
        Prims.Lathe(p, prof, M(at), dir, Basis(dir).U, seg);
    }

    /// <summary>A smooth turned shape (one run, shared normals): bars, tubes, balls.</summary>
    public static void TurnedSmooth(Piece p, Vector3 at, Vector3 dir, Cell cell, int seg, params (float R, float Z)[] pts)
    {
        var prof = new Profile().Smooth(cell, pts.Select(q => (q.R * K, q.Z * K)).ToArray());
        Prims.Lathe(p, prof, M(at), dir, Basis(dir).U, seg);
    }

    /// <summary>A round bar from a to b (inches), radius r, flat ends.</summary>
    public static void Bar(Piece p, Vector3 a, Vector3 b, float r, Cell cell, int seg = 12) =>
        Prims.Cylinder(p, M(a), M(b), r * K, seg == 6 ? 7 : seg, cell);

    /// <summary>
    /// AN hex bolt. <paramref name="face"/> is where the head bears; the shank runs along
    /// <paramref name="dir"/> for <paramref name="length"/> (grip plus what shows past the nut).
    /// </summary>
    public static void Bolt(Piece p, Vector3 face, Vector3 dir, AnSize s, float length, float turn = 0f)
    {
        var (u, v) = Basis(dir);
        if (Lod.Game)
        {
            // Plain hex head and the end that shows past the nut; the shank inside the joint is hidden.
            Prims.Prism(p, Hex(s.HeadAF, turn), M(face), dir, u, v, -s.HeadH * K, 0f, Cell.Steel);
            Bar(p, face + dir * (length * 0.6f), face + dir * length, s.D / 2f, Cell.Steel, 8);
            return;
        }
        Prims.Prism(p, Hex(s.HeadAF, turn), M(face), dir, u, v, -s.HeadH * K, -0.02f * s.D * K, Cell.Steel);
        // Washer face under the head, then the shank, then a chamfered threaded end.
        Turned(p, face, dir, Cell.Steel, 20, (0f, -0.03f * s.D), (s.HeadAF * 0.47f, -0.03f * s.D), (s.HeadAF * 0.47f, 0f), (s.D / 2f, 0f));
        float r = s.D / 2f, ch = MathF.Min(0.06f, 0.1f * s.D);
        TurnedSmooth(p, face, dir, Cell.Steel, 20, (r, 0f), (r, length * 0.6f));
        Turned(p, face, dir, Cell.Steel, 20, (r, length * 0.6f), (r * 0.94f, length * 0.6f + 0.02f), (r * 0.94f, length - ch), (r * 0.78f, length), (0f, length));
    }

    /// <summary>AN960 flat washer, its first face at <paramref name="at"/>, thickness along <paramref name="dir"/>.</summary>
    public static void Washer(Piece p, Vector3 at, Vector3 dir, AnSize s, Cell cell = Cell.Steel)
    {
        if (Lod.Game) return; // baked
        Turned(p, at, dir, cell, 24, (s.D / 2f + 0.015f, 0f), (s.WasherOD / 2f, 0f), (s.WasherOD / 2f, s.WasherT), (s.D / 2f + 0.015f, s.WasherT), (s.D / 2f + 0.015f, 0f));
    }

    /// <summary>
    /// AN310 castle nut: hex body, then a crown with six slots for the cotter pin. <paramref name="at"/>
    /// is its bearing face. Returns the distance along <paramref name="dir"/> to the cotter hole centre.
    /// </summary>
    public static float CastleNut(Piece p, Vector3 at, Vector3 dir, AnSize s, float turn = 0f)
    {
        var (u, v) = Basis(dir);
        float body = 0.62f * s.NutH, crownR = s.NutAF * 0.43f, holeR = s.D / 2f;
        Prims.Prism(p, Hex(s.NutAF, turn), M(at), dir, u, v, 0f, body * K, Cell.Steel);
        if (Lod.Game)
        {
            // A plain round crown; its slots are baked.
            Turned(p, at + dir * body, dir, Cell.Steel, 12, (crownR, 0f), (crownR, s.NutH - body), (0f, s.NutH - body));
            return body + (s.NutH - body) * 0.55f;
        }
        float slotHalf = MathF.Asin(MathF.Min(0.9f, s.Cotter * 0.65f / crownR));
        for (int k = 0; k < 6; k++)
        {
            float a0 = turn + MathF.PI / 3f * k + slotHalf, a1 = turn + MathF.PI / 3f * (k + 1) - slotHalf, am = (a0 + a1) / 2f;
            var seg = new List<Vector2>
            {
                new(MathF.Cos(a0) * holeR, MathF.Sin(a0) * holeR), new(MathF.Cos(a0) * crownR, MathF.Sin(a0) * crownR),
                new Vector2(MathF.Cos(am) * crownR, MathF.Sin(am) * crownR),
                new(MathF.Cos(a1) * crownR, MathF.Sin(a1) * crownR), new(MathF.Cos(a1) * holeR, MathF.Sin(a1) * holeR),
            };
            Prims.Prism(p, seg.Select(q => q * K).ToList(), M(at), dir, u, v, body * K, s.NutH * K, Cell.Steel);
        }
        return body + (s.NutH - body) * 0.55f;
    }

    /// <summary>
    /// MS24665 cotter pin through a castle nut's slots: the doubled shank across the bolt along
    /// <paramref name="across"/>, the eye on one side, the legs bent over the bolt end and down the nut.
    /// </summary>
    public static void Cotter(Piece p, Vector3 centre, Vector3 dir, Vector3 across, AnSize s)
    {
        if (Lod.Game) return; // baked
        float c = s.Cotter, w = c * 0.5f, reach = s.NutAF * 0.5f;
        Vector3 side = Vector3.Normalize(Vector3.Cross(dir, across));
        foreach (float k in new[] { -0.5f, 0.5f })
        {
            Vector3 off = dir * (k * w * 1.9f);
            Bar(p, centre - across * reach + off, centre + across * reach + off, w, Cell.Steel, 8);
        }
        // Eye: a ring standing off the near side.
        Vector3 eye = centre - across * (reach + c * 0.9f);
        TurnedSmooth(p, eye, side, Cell.Steel, 12, (c * 0.45f, -w), (c * 0.95f, -w), (c * 0.95f, w), (c * 0.45f, w));
        // Legs on the far side: one bent up over the bolt end, one down the nut flat.
        Vector3 exit = centre + across * reach;
        Bar(p, exit + dir * (w * 0.95f), exit + dir * (w * 0.95f) + dir * (c * 1.4f), w, Cell.Steel, 8);
        Bar(p, exit + dir * (w * 0.95f + c * 1.4f), exit + dir * (w * 0.95f + c * 1.4f) - across * (reach * 0.9f), w, Cell.Steel, 8);
        Bar(p, exit - dir * (w * 0.95f), exit - dir * (w * 0.95f) - dir * (s.NutH * 0.5f), w, Cell.Steel, 8);
    }

    /// <summary>
    /// MS15001-1 straight grease fitting (1/4-28): the threaded shank sits in the part, then a 7/16
    /// hex, a neck and the ball check head, pointing along <paramref name="dir"/> from the surface.
    /// </summary>
    public static void GreaseFitting(Piece p, Vector3 surface, Vector3 dir, float width = 0.4375f)
    {
        // On a boss narrower than the 7/16 hex, the smaller drive-type fitting: the same shape scaled
        // to 85% of the boss width, so it never stands out over the boss's faces.
        float k = MathF.Min(1f, 0.85f * width / 0.4375f);
        var (u, v) = Basis(dir);
        if (Lod.Game)
        {
            Prims.Prism(p, Hex(0.4375f * k), M(surface), dir, u, v, 0f, 0.2f * k * K, Cell.Steel);
            TurnedSmooth(p, surface, dir, Cell.Steel, 8, (0.09f * k, 0.2f * k), (0.14f * k, 0.43f * k), (0f, 0.55f * k));
            return;
        }
        Bar(p, surface - dir * (0.15f * k), surface + dir * (0.02f * k), 0.125f * k, Cell.Steel, 10);
        Prims.Prism(p, Hex(0.4375f * k), M(surface), dir, u, v, 0.02f * k * K, 0.2f * k * K, Cell.Steel);
        TurnedSmooth(p, surface, dir, Cell.Steel, 14,
            (0.09f * k, 0.2f * k), (0.085f * k, 0.33f * k), (0.13f * k, 0.36f * k), (0.14f * k, 0.43f * k), (0.12f * k, 0.5f * k), (0.06f * k, 0.54f * k), (0f, 0.55f * k));
    }

    /// <summary>How far a grease fitting sized for <paramref name="width"/> stands off its surface.</summary>
    public static float GreaseReach(float width) => 0.55f * MathF.Min(1f, 0.85f * width / 0.4375f);

    /// <summary>
    /// Flanged bronze bushing on an axis: bore <paramref name="id"/>, fitted into a hole of
    /// <paramref name="od"/>, body from 0 to <paramref name="length"/> along <paramref name="dir"/>; the
    /// flange (when <paramref name="flangeT"/> &gt; 0) sits before 0, outside the lug face.
    /// </summary>
    public static void Bushing(Piece p, Vector3 at, Vector3 dir, float id, float od, float length, float flangeOD, float flangeT)
    {
        float ri = id / 2f, ro = od / 2f;
        if (flangeT > 0f)
            Turned(p, at, dir, Cell.Bronze, 32, (ri, length), (ri, -flangeT), (flangeOD / 2f, -flangeT), (flangeOD / 2f, 0f), (ro, 0f), (ro, length), (ri, length));
        else
            Turned(p, at, dir, Cell.Bronze, 32, (ri, length), (ri, 0f), (ro, 0f), (ro, length), (ri, length));
    }

    /// <summary>Bushing proportions for a pin: wall max(1/16, 0.1 D), flange 1/16 or 0.06 D thick.</summary>
    public static (float Od, float FlangeT) BushingFor(float pinD) => (pinD + 2f * MathF.Max(0.0625f, 0.1f * pinD), MathF.Max(0.05f, 0.06f * pinD));

    /// <summary>Above this diameter a hinge pin is a hollow gear pin, not an AN bolt.</summary>
    public const float BoltPinMax = 0.75f;

    /// <summary>
    /// A hinge pin along <paramref name="dir"/> through faces at 0 and <paramref name="span"/> from
    /// <paramref name="at"/>. Up to 3/4 in it is an AN bolt: head and washer before 0, washer, castle
    /// nut and cotter after the span. Larger, it is a hollow chrome pin with a head flange, an end
    /// cap, a through-bolt down the bore and a keeper tab against rotation (toward
    /// <paramref name="keeperDir"/>). Returns how far it stands out past each face.
    /// </summary>
    public static (float Before, float After) Pin(Piece p, Vector3 at, Vector3 dir, float span, float d, Vector3 keeperDir, float faceR = 0f)
    {
        var (u, _) = Basis(dir);
        if (d <= BoltPinMax + 1e-4f)
        {
            AnSize s = Nearest(d);
            Washer(p, at - dir * s.WasherT, dir, s);
            float nutAt = span + s.WasherT;
            float protrude = s.NutH + s.Cotter * 1.5f + 0.08f;
            Bolt(p, at - dir * s.WasherT, dir, s, nutAt + protrude + s.WasherT);
            Washer(p, at + dir * span, dir, s);
            float hole = CastleNut(p, at + dir * nutAt, dir, s);
            Cotter(p, at + dir * (nutAt + hole), dir, u, s);
            return (s.WasherT + s.HeadH, s.WasherT + s.NutH + s.Cotter * 2.4f);
        }
        float r = d / 2f, bore = 0.28f * d, flT = 0.16f * d, capT = 0.13f * d, flR = 0.72f * d;
        AnSize tb = Nearest(0.36f * d);
        // Pin body with its integral head flange, chamfered, hollow.
        Turned(p, at, dir, Cell.Chrome, 40,
            (bore, -flT), (flR - 0.03f * d, -flT), (flR, -flT + 0.03f * d), (flR, 0f), (r, 0f), (r, span + 0.02f * d),
            (r - 0.03f * d, span + 0.05f * d), (bore, span + 0.05f * d));
        // End cap against the far face.
        Turned(p, at + dir * (span + 0.05f * d), dir, Cell.Steel, 40,
            (tb.D / 2f + 0.02f, 0f), (flR * 0.92f, 0f), (flR * 0.92f, capT - 0.02f * d), (flR * 0.9f, capT), (tb.D / 2f + 0.02f, capT));
        // Keeper tab: a plate from the head flange out to a small bolt in the lug face.
        // The keeper bolt has to land on the lug face: inside faceR (when given) with an edge margin.
        float tabLen = faceR > 0f ? MathF.Max(flR + 0.2f, MathF.Min(flR + 0.5f, faceR - 0.3f)) : flR + 0.5f;
        var kd = Vector3.Normalize(keeperDir - Vector3.Dot(keeperDir, dir) * dir);
        var kv = Vector3.Cross(dir, kd);
        var tab = new List<Vector2> { new(0f, -0.28f * d), new(tabLen, -0.22f), new(tabLen + 0.22f, 0f), new(tabLen, 0.22f), new(0f, 0.28f * d) };
        Prims.Prism(p, tab.Select(q => q * K).ToList(), M(at), dir, kd, kv, (-flT - 0.1f) * K, -flT * K, Cell.Steel);
        AnSize k3 = An[0];
        Bolt(p, at + kd * tabLen - dir * (flT + 0.1f), dir, k3, flT + 0.1f + 0.2f);
        // Through-bolt: head on the flange side, castle nut and cotter past the cap.
        float tail = span + 0.05f * d + capT;
        Washer(p, at - dir * (flT + 0.1f + tb.WasherT), dir, tb);
        Bolt(p, at - dir * (flT + 0.1f + tb.WasherT), dir, tb, flT + 0.1f + tb.WasherT + tail + tb.WasherT + tb.NutH + tb.Cotter * 1.5f + 0.08f);
        Washer(p, at + dir * tail, dir, tb);
        float hole2 = CastleNut(p, at + dir * (tail + tb.WasherT), dir, tb);
        Cotter(p, at + dir * (tail + tb.WasherT + hole2), dir, u, tb);
        return (flT + 0.1f + tb.WasherT + tb.HeadH, capT + 0.05f * d + tb.WasherT + tb.NutH + tb.Cotter * 2.4f);
    }
}
