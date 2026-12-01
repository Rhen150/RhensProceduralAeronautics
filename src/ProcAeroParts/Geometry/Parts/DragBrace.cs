using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 6 (docs/parts/06_drag_brace.md): a two-piece folding drag brace that locks over-centre. The
/// upper arm is an A-frame on a cross tube in an airframe trunnion fitting; the lower arm runs from
/// the knee to a collar clevis on a stand-in strut. Locked, the knee sits a few degrees past straight
/// with a stop tongue on the upper arm bearing on a stop pad on the lower arm, so a compressive load
/// only drives it harder into its stops. Retracting, the knee breaks the other way and folds. Sized
/// by the two arm lengths and three pin diameters; I-section (forged) or round tube (welded steel).
/// </summary>
public sealed record DragBraceSpec(double UpperLength = 24, double LowerLength = 22, double BasePin = 0.75, double KneePin = 0.625,
    double StrutPin = 0.625, double BaseWidth = 0, Structure.Section Section = Structure.Section.IBeam,
    double OverCentreDeg = 3, double FoldDeg = 100, double BraceAngleDeg = 55, double StrutRadius = 0, double StrutDrop = 0, bool FoldBack = false,
    bool FittingUp = false)
{
    // FittingUp: the airframe fitting's base flange faces straight up (bolted under a flat deck, as the
    // gear's other fittings are: docs/parts/20_compact_mounts.md) instead of along the brace's line.
    // StrutRadius and StrutDrop place the brace on a real strut in a gear assembly: the strut's
    // radius at the collar and how far below the trunnion the collar's pin is. 0 = the review
    // stand-in's (0.05 and 0.6 x the two arm lengths). FoldBack breaks the knee to the other side
    // (away from the strut's swing), for a strut that swings up past the brace line.
    public float Lu => (float)UpperLength;
    public float Ll => (float)LowerLength;
    public float W => BaseWidth > 0 ? (float)BaseWidth : 0.4f * Lu;
}

public static class DragBrace
{
    private const float K = HydraulicSpec.InchF;

    public sealed record Layout(DragBraceSpec S, Structure.LugSize Base, Structure.LugSize Knee, Structure.LugSize StrutLug,
        Structure.ArmShape Upper, Structure.ArmShape Lower, float StrutR, Vector3 A, Vector3 BLock, Vector3 FoldNormal,
        float BaseGap, float UpperSide, float LowerSide, float StopGap);

    private static float Clamp(float v, float lo, float hi) => MathF.Min(hi, MathF.Max(lo, v));
    private static float Ab(DragBraceSpec s, float deltaDeg)
    {
        float d = deltaDeg * MathF.PI / 180f;
        return MathF.Sqrt(s.Lu * s.Lu + s.Ll * s.Ll + 2f * s.Lu * s.Ll * MathF.Cos(d));
    }
    /// <summary>Rotation about Y that turns +X toward <paramref name="v"/> (in X-Z).</summary>
    private static float Heading(Vector3 v) => MathF.Atan2(-v.Z, v.X);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<DragBraceSpec, Layout> Plans = new();

    /// <summary>The brace's layout (worked out once per spec: the gear's mount search poses many braces).</summary>
    public static Layout Plan(DragBraceSpec s)
    {
        if (Plans.TryGetValue(s, out var l)) return l;
        if (Plans.Count > 20000) Plans.Clear();
        return Plans[s] = PlanCore(s);
    }

    private static Layout PlanCore(DragBraceSpec s)
    {
        var lb = Structure.Lug((float)s.BasePin);
        var lk = Structure.Lug((float)s.KneePin);
        var ls = Structure.Lug((float)s.StrutPin);
        float ud0 = Clamp(0.085f * s.Lu, 1.1f * lb.R, 1.8f * lb.R), ud1 = Clamp(0.075f * s.Lu, 1.1f * lk.R, 1.8f * lk.R);
        float ld0 = Clamp(0.075f * s.Ll, 1.1f * ls.R, 1.8f * ls.R), ld1 = Clamp(0.075f * s.Ll, 1.1f * lk.R, 1.8f * lk.R);
        float interior = (float)((180 - s.FoldDeg) * Math.PI / 180);
        float crotch = MathF.Max(1.3f * lk.R, (ud1 / 2f + ld1 / 2f + 0.1f * lk.R) / MathF.Sin(interior) + 0.1f * lk.R);
        var upper = new Structure.ArmShape(s.Lu, lb, lk, true, s.Section, ud0, ud1, s.W, crotch);
        var lower = new Structure.ArmShape(s.Ll, ls, lk, false, s.Section, ld0, ld1, 0f, 0f, 0f, Cell.StrutPaint, crotch + 0.3f * lk.R);

        // Strut pivot T at the origin; the brace meets the strut at B, below T and out to the side the
        // brace comes from; the airframe end A is up the brace line at BraceAngle from vertical.
        float strutR = s.StrutRadius > 0 ? (float)s.StrutRadius : 0.05f * (s.Lu + s.Ll);
        float a = (float)(s.BraceAngleDeg * Math.PI / 180);
        var e = new Vector3(MathF.Sin(a), 0f, MathF.Cos(a));
        var bLock = new Vector3(strutR + MathF.Max(1.6f * ls.R, Structure.CollarWall(ls) + 1.25f * ls.R), 0f, -(s.StrutDrop > 0 ? (float)s.StrutDrop : 0.6f * (s.Lu + s.Ll)));
        var A = bLock + e * Ab(s, -(float)s.OverCentreDeg);
        var n = new Vector3(MathF.Cos(a), 0f, -MathF.Sin(a)) * (s.FoldBack ? -1f : 1f);

        // Which local Z side of each arm faces the fold side when locked.
        var (k, _) = Solve(s, A, bLock, n, -(float)s.OverCentreDeg);
        float hu = Heading(k - A), hl = Heading(k - bLock);
        float upperSide = MathF.Sign(MathF.Sin(hu) * n.X + MathF.Cos(hu) * n.Z);
        float lowerSide = MathF.Sign(MathF.Sin(hl) * n.X + MathF.Cos(hl) * n.Z);
        float stopGap = 1.6f * lk.R * MathF.Sin((float)(s.OverCentreDeg * Math.PI / 180)) + 0.004f;
        return new Layout(s, lb, lk, ls, upper, lower, strutR, A, bLock, n, lb.GapFor(s.W), upperSide, lowerSide, stopGap);
    }

    /// <summary>Knee and strut-end positions at knee deviation <paramref name="deltaDeg"/> (negative = over-centre).</summary>
    private static (Vector3 K, Vector3 B) Solve(DragBraceSpec s, Vector3 A, Vector3 bLock, Vector3 n, float deltaDeg)
    {
        float ab = Ab(s, deltaDeg);
        // B on the circle round T (origin) through bLock, at distance ab from A, same side of line T-A as bLock.
        float rb = bLock.Length(), dA = A.Length();
        float x = (rb * rb - ab * ab + dA * dA) / (2f * dA);
        float y = MathF.Sqrt(MathF.Max(0f, rb * rb - x * x));
        Vector3 ta = A / dA, perp = new(-ta.Z, 0f, ta.X);
        if (Vector3.Dot(bLock, perp) < 0f) perp = -perp;
        Vector3 b = ta * x + perp * y;
        Vector3 u = (b - A) / ab, nn = new(-u.Z, 0f, u.X);
        if (Vector3.Dot(nn, n) < 0f) nn = -nn;
        float alpha = MathF.Acos(Clamp((s.Lu * s.Lu + ab * ab - s.Ll * s.Ll) / (2f * s.Lu * ab), -1f, 1f));
        Vector3 k = A + s.Lu * (MathF.Cos(alpha) * u + MathF.Sign(deltaDeg) * MathF.Sin(alpha) * nn);
        return (k, b);
    }

    /// <summary>How far the strut has swung about its trunnion at knee deviation <paramref name="deltaDeg"/>, radians (positive toward the brace).</summary>
    public static float StrutSwing(DragBraceSpec s, double deltaDeg)
    {
        var g = Plan(s);
        var (_, b) = Solve(s, g.A, g.BLock, g.FoldNormal, (float)deltaDeg);
        return MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(b), Vector3.Normalize(g.BLock)), -1f, 1f));
    }

    /// <summary>The knee deviation that swings the strut by <paramref name="swingRad"/>, or NaN if the brace cannot reach it.</summary>
    public static double DeviationForSwing(DragBraceSpec s, double swingRad)
    {
        double lo = -s.OverCentreDeg, hi = 178.0;
        if (StrutSwing(s, hi) < swingRad) return double.NaN;
        for (int i = 0; i < 60; i++)
        {
            double mid = (lo + hi) / 2;
            if (StrutSwing(s, mid) < swingRad) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    /// <summary>The collar clevis the brace's lower arm pins into, on the strut (strut frame, trunnion at the origin): for a gear assembly to add to its own strut.</summary>
    public static void StrutClevis(Piece p, DragBraceSpec s)
    {
        var g = Plan(s);
        Structure.CollarClevis(p, new Vector2(g.BLock.X, g.BLock.Z), g.StrutR, g.StrutLug, g.StrutLug.Gap, Cell.DarkMetal);
    }

    /// <summary>The collar's centre height below the trunnion, its half height and how far it stands out (the brace collar's keep-out).</summary>
    public static (float Z, float Half, float Wall) CollarZone(DragBraceSpec s)
    {
        var g = Plan(s);
        var l = g.StrutLug;
        float half = l.Gap / 2f + l.Ear, h = MathF.Max(l.R * 1.2f, half * 0.6f);
        // Structure.CollarClevis: the ring runs 2.2 h from 1.1 h below the pin.
        return (g.BLock.Z, 1.1f * h, Structure.CollarWall(l));
    }

    /// <summary>The airframe fitting's layout (a part 7 clevis sized to the brace's base pin and gap).</summary>
    public static HingeFitting.Layout FittingLayout(DragBraceSpec s)
    {
        var g = Plan(s);
        var hg = HingeFitting.Plan(new HingeSpec(s.BasePin));
        return hg with { Gap = g.BaseGap, ClevisHalfY = g.BaseGap / 2f + hg.Lug.Ear + 2.6f * hg.BaseBolt.D };
    }

    /// <summary>Where "AirframeFitting" bolts to the airframe: its base flange's underside (piece frame, metres).</summary>
    public static MountFace FittingFace(DragBraceSpec s)
    {
        var hg = FittingLayout(s);
        return new MountFace("AirframeFitting", new Vector3(0f, 0f, -(hg.Height + hg.BaseT)) * K, -Vector3.UnitZ, Vector3.UnitX, hg.HalfX * K, hg.ClevisHalfY * K);
    }

    public static List<Piece> Build(DragBraceSpec s)
    {
        var g = Plan(s);
        var lk = g.Knee;

        // Airframe trunnion fitting: a part 7 clevis whose ears hold the upper arm's cross tube.
        var hg = FittingLayout(s);
        var fitting = HingeFitting.Clevis(hg, "AirframeFitting");

        // Upper arm, with the stop tongue over the knee on its fold side.
        var up = new Piece { Name = "UpperArm", Pool = Pool.Reference };
        Structure.Arm(up, g.Upper);
        float su = g.UpperSide, R = lk.R, c = 0.06f * R, tp = 0.35f * R, outer = lk.Gap / 2f + lk.Ear, Lu = s.Lu;
        void Block(float x0, float x1, float y0, float y1, float z0, float z1) =>
            Prims.Box(up, new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, su * (z0 + z1) / 2f) * K,
                new Vector3((x1 - x0) / 2f, (y1 - y0) / 2f, (z1 - z0) / 2f) * K, Quaternion.Identity, Cell.StrutPaint);
        foreach (float sy in new[] { -1f, 1f })
            Block(Lu - 0.6f * R, Lu + 0.2f * R, MathF.Min(sy * lk.Gap / 2f, sy * outer), MathF.Max(sy * lk.Gap / 2f, sy * outer), 0.8f * R, R + c + tp);
        Block(Lu - 0.6f * R, Lu + 1.75f * R, -outer, outer, R + c, R + c + tp);
        float earMid = lk.Gap / 2f + lk.Ear / 2f;
        foreach (float y in new[] { -earMid, earMid }) Hardware.GreaseFitting(up, new Vector3(Lu, y, -su * R), -Vector3.UnitZ * su, lk.Ear);

        // Lower arm, with its stop pad on the knee neck.
        var lo = new Piece { Name = "LowerArm", Pool = Pool.Reference };
        Structure.Arm(lo, g.Lower);
        float sl = g.LowerSide, hd1 = g.Lower.Depth1 / 2f, Ll = s.Ll;
        Prims.Box(lo, new Vector3(Ll - 1.35f * R, 0f, sl * (hd1 * 0.8f + R + c - g.StopGap) / 2f) * K,
            new Vector3(0.25f * R, lk.T * 0.45f, (R + c - g.StopGap - hd1 * 0.8f) / 2f) * K, Quaternion.Identity, Cell.Steel);

        // Stand-in strut: a tube hanging from a trunnion at T, the brace's collar clevis at B.
        var strut = new Piece { Name = "Strut", Pool = Pool.Reference };
        float rs = g.StrutR, rb = -g.BLock.Z;
        Hardware.TurnedSmooth(strut, new Vector3(0f, 0f, -rb - 0.25f * (s.Lu + s.Ll)), Vector3.UnitZ, Cell.StrutPaint, 40,
            (0f, 0f), (rs * 0.8f, 0.001f), (rs * 0.8f, 0.2f * (s.Lu + s.Ll)), (rs, 0.2f * (s.Lu + s.Ll) + 0.02f), (rs, rb + 0.25f * (s.Lu + s.Ll) + rs), (0f, rb + 0.25f * (s.Lu + s.Ll) + rs + 0.001f));
        var trunnion = Structure.Lug(rs * 0.8f);
        Structure.Plate(strut, Vector2.Zero, trunnion, -2.2f * rs, 2.2f * rs, Array.Empty<Vector2>(), Cell.StrutPaint, 1.15f * rs, rs * 0.8f);
        Hardware.TurnedSmooth(strut, new Vector3(0f, -2.6f * rs, 0f), Vector3.UnitY, Cell.Chrome, 24, (0f, 0f), (rs * 0.4f, 0.001f), (rs * 0.4f, 5.2f * rs), (0f, 5.2f * rs + 0.001f));
        Structure.CollarClevis(strut, new Vector2(g.BLock.X, g.BLock.Z), rs, g.StrutLug, g.StrutLug.Gap, Cell.DarkMetal);

        Piece PinPiece(string name, Structure.LugSize l, float gap, Vector3 keeper, float faceR)
        {
            var p = new Piece { Name = name, Pool = Pool.Reference };
            float o = gap / 2f + l.Ear;
            Hardware.Pin(p, new Vector3(0f, -o, 0f), Vector3.UnitY, 2f * o, l.Pin, keeper, faceR);
            return p;
        }
        return new List<Piece>
        {
            fitting, up, lo, strut,
            PinPiece("BasePin", g.Base, g.BaseGap, -Vector3.UnitZ, 1.5f * g.Base.R),
            PinPiece("KneePin", lk, lk.Gap, -Vector3.UnitX, g.Upper.Crotch),
            PinPiece("StrutPin", g.StrutLug, g.StrutLug.Gap, -Vector3.UnitX, g.BLock.X - rs),
        };
    }

    /// <summary>
    /// The pose at knee deviation <paramref name="deltaDeg"/> from straight: -OverCentreDeg is
    /// locked down, FoldDeg is folded up. The strut swings about T to follow.
    /// </summary>
    public static Dictionary<string, PiecePose> Pose(DragBraceSpec s, double deltaDeg)
    {
        var g = Plan(s);
        var (k, b) = Solve(s, g.A, g.BLock, g.FoldNormal, (float)deltaDeg);
        var e = Vector3.Normalize(g.A - g.BLock);
        var qFit = s.FittingUp ? Rot.AboutY(MathF.PI) : Rot.AboutY(MathF.Atan2(-e.X, -e.Z));
        var qUp = Rot.AboutY(Heading(k - g.A));
        var qStrut = Rot.AboutY(Heading(b) - Heading(g.BLock));
        return new Dictionary<string, PiecePose>
        {
            ["AirframeFitting"] = new PiecePose(g.A * K, qFit),
            ["BasePin"] = new PiecePose(g.A * K, qFit),
            ["UpperArm"] = new PiecePose(g.A * K, qUp),
            ["KneePin"] = new PiecePose(k * K, qUp),
            ["LowerArm"] = new PiecePose(b * K, Rot.AboutY(Heading(k - b))),
            ["Strut"] = new PiecePose(Vector3.Zero, qStrut),
            ["StrutPin"] = new PiecePose(b * K, qStrut),
        };
    }
}
