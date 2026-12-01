using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 10 (docs/parts/10_trailing_link.md): a trailing-link arm and its shock. The arm is a forged
/// A-frame: a cross tube on the pivot at the foot of the leg, I-section legs, a shear web carrying a
/// pedestal clevis for the shock, and a boss for a through axle at the far end. The shock is a
/// compact oleo: a barrel hung by its eye from a collar clevis on the leg, a chrome rod down to the
/// arm. Sized by the pivot-to-axle length and the pivot pin; every other size follows. The leg is a
/// stand-in.
/// </summary>
public sealed record TrailingLinkSpec(double ArmLength = 16, double PivotPin = 1.0, double AxleDia = 0, double ShockPin = 0,
    double ExtendedDeg = 30, double CompressedDeg = -6, double LegLength = 0, double AxleHalf = 0)
{
    // LegLength (tube above the fork, in) and AxleHalf (axle each side of the arm's centre, in): 0 =
    // the review stand-in's; a gear assembly sets them for its trunnion and its wheels.
    public float LegLen => LegLength > 0 ? (float)LegLength : 1.4f * L;
    public float L => (float)ArmLength;
    public float Axle => AxleDia > 0 ? (float)AxleDia : 1.25f * (float)PivotPin;
    public float ShockD => ShockPin > 0 ? (float)ShockPin : MathF.Max(0.25f, 0.625f * (float)PivotPin);
}

public static class TrailingLink
{
    private const float K = HydraulicSpec.InchF;

    public sealed record Layout(TrailingLinkSpec S, Structure.LugSize Pivot, Structure.LugSize Shock, Structure.LugSize AxleLug,
        Structure.ArmShape Arm, float W, float AxleBossW, float LegR, Vector3 ShockTop, Vector3 ShockArm, float BarrelR, float RodR,
        float LongLen, float ShortLen, float PedestalTop);

    public static Layout Plan(TrailingLinkSpec s)
    {
        float L = s.L;
        var lp = Structure.Lug((float)s.PivotPin);
        var ls = Structure.Lug(s.ShockD);
        var la = Structure.Lug(s.Axle);
        float d0 = MathF.Min(1.8f * lp.R, MathF.Max(1.1f * lp.R, 0.16f * L)), d1 = MathF.Min(1.8f * la.R, MathF.Max(1.1f * la.R, 0.12f * L));
        float W = 0.45f * L;
        var arm = new Structure.ArmShape(L, lp, la, false, Structure.Section.IBeam, d0, d1, W);
        float legR = 0.11f * L;
        // Shock: from a clevis on the back of the leg to a pedestal clevis on the arm's web.
        float pedestalTop = d1 / 2f + 1.5f * ls.R;
        var arm_ = new Vector3(0.72f * L, 0f, pedestalTop);
        // The top pin goes high enough that the shock, at its shortest, still holds the rod by at
        // least the stroke plus two eye necks: a short shock cannot keep its rod in its barrel.
        float x = legR + Structure.CollarWall(ls) + 1.3f * ls.R, z = 0.9f * L, lo = 0f, hi = 0f;
        Vector3 top = default;
        float Len(double deg) => Vector3.Distance(top, Vector3.Transform(arm_, Rot.AboutY((float)(deg * Math.PI / 180))));
        for (int i = 0; i < 40; i++, z += 0.1f * L)
        {
            top = new Vector3(x, 0f, z);
            lo = MathF.Min(Len(s.ExtendedDeg), Len(s.CompressedDeg));
            hi = MathF.Max(Len(s.ExtendedDeg), Len(s.CompressedDeg));
            if (lo >= 2.2f * (hi - lo) + 4f * ls.R) break;
        }
        float barrelR = MathF.Max(1.15f * ls.R, 0.06f * L), rodR = 0.55f * barrelR;
        return new Layout(s, lp, ls, la, arm, W, 0.55f * W, legR, top, arm_, barrelR, rodR, hi, lo, pedestalTop);
    }

    public static List<Piece> Build(TrailingLinkSpec s)
    {
        var g = Plan(s);
        float L = s.L;
        var lp = g.Pivot;
        var ls = g.Shock;

        // ---- Leg (stand-in): tube down to a fork round the pivot cross tube; a collar clevis for the shock.
        var leg = new Piece { Name = "TrailLeg", Pool = Pool.Reference };
        float pivotGap = lp.GapFor(g.W), forkTop = 2.2f * lp.R;
        Structure.ClevisEars(leg, Vector2.Zero, lp, pivotGap, Structure.Neck(Vector2.UnitY, forkTop, 1.0f * lp.R), Cell.StrutPaint);
        Prims.Box(leg, new Vector3(0f, 0f, forkTop + 0.2f * lp.R) * K, new Vector3(1.05f * lp.R, pivotGap / 2f + lp.Ear, 0.25f * lp.R) * K, Quaternion.Identity, Cell.StrutPaint);
        Hardware.TurnedSmooth(leg, new Vector3(0f, 0f, forkTop + 0.4f * lp.R), Vector3.UnitZ, Cell.StrutPaint, 40,
            (0f, 0f), (g.LegR, 0.001f), (g.LegR, s.LegLen), (0f, s.LegLen + 0.001f));
        Structure.CollarClevis(leg, new Vector2(g.ShockTop.X, g.ShockTop.Z), g.LegR, ls, ls.Gap, Cell.StrutPaint);

        // ---- Arm: A-frame, axle boss, shock pedestal clevis, grease fittings, axle with its nuts.
        var arm = new Piece { Name = "TrailArm", Pool = Pool.Reference };
        Structure.Arm(arm, g.Arm);
        var la = g.AxleLug;
        Structure.Plate(arm, new Vector2(L, 0f), la, -g.AxleBossW / 2f, g.AxleBossW / 2f, Array.Empty<Vector2>(), Cell.StrutPaint);
        float pedHalfY = ls.Gap / 2f + ls.Ear;
        Vector2 m = new(g.ShockArm.X, g.ShockArm.Z);
        Prims.Box(arm, new Vector3(m.X, 0f, (g.Arm.Depth1 * 0.25f + g.PedestalTop - 1.1f * ls.R) / 2f) * K,
            new Vector3(1.0f * ls.R, pedHalfY, (g.PedestalTop - 1.1f * ls.R - g.Arm.Depth1 * 0.25f) / 2f) * K, Quaternion.Identity, Cell.StrutPaint);
        Structure.ClevisEars(arm, m, ls, ls.Gap, new[] { new Vector2(-1.0f * ls.R, -1.2f * ls.R), new Vector2(1.0f * ls.R, -1.2f * ls.R) }, Cell.StrutPaint);
        foreach (float y in new[] { -1f, 1f })
            Hardware.GreaseFitting(arm, new Vector3(L, y * g.AxleBossW * 0.3f, la.R), Vector3.UnitZ, la.T);
        // Through axle: chrome, past the boss each side to carry a wheel, with a big castle nut each end.
        float axleHalf = s.AxleHalf > 0 ? (float)s.AxleHalf : g.AxleBossW / 2f + 0.6f * L * 0.25f + 0.3f * s.Axle;
        Hardware.TurnedSmooth(arm, new Vector3(L, -axleHalf, 0f), Vector3.UnitY, Cell.Chrome, 32,
            (0f, 0f), (s.Axle / 2f, 0.001f), (s.Axle / 2f, 2f * axleHalf), (0f, 2f * axleHalf + 0.001f));
        var an = Hardware.SizeFor(s.Axle);
        foreach (float sy in new[] { -1f, 1f })
        {
            Vector3 dir = Vector3.UnitY * sy;
            Vector3 face = new(L, sy * (axleHalf - 0.9f * an.NutH), 0f);
            float hole = Hardware.CastleNut(arm, face - dir * 0.0f, dir, an);
            Hardware.Cotter(arm, face + dir * hole, dir, Vector3.UnitZ, an);
        }

        // ---- Shock: barrel with its eye at the top pin, rod with its eye at the arm. Each built along
        // local +X from its own eye.
        var barrel = new Piece { Name = "ShockBody", Pool = Pool.Reference };
        var rod = new Piece { Name = "ShockPiston", Pool = Pool.Reference };
        Structure.Telescope(barrel, rod, ls, g.ShortLen, g.BarrelR, g.RodR, Cell.Anodize, valve: true);

        Piece PinPiece(string name, Structure.LugSize l, float gap, Vector3 keeper, float faceR)
        {
            var p = new Piece { Name = name, Pool = Pool.Reference };
            float o = gap / 2f + l.Ear;
            Hardware.Pin(p, new Vector3(0f, -o, 0f), Vector3.UnitY, 2f * o, l.Pin, keeper, faceR);
            return p;
        }
        return new List<Piece>
        {
            leg, arm, barrel, rod,
            PinPiece("PivotPin", lp, pivotGap, Vector3.UnitZ, forkTop),
            PinPiece("ShockTopPin", ls, ls.Gap, -Vector3.UnitX, g.ShockTop.X - g.LegR),
            PinPiece("ShockArmPin", ls, ls.Gap, -Vector3.UnitZ, 1.2f * ls.R),
        };
    }

    /// <summary>Stroke fraction 0 (arm down, extended) to 1 (arm up, compressed).</summary>
    public static Dictionary<string, PiecePose> Pose(TrailingLinkSpec s, double compression)
    {
        var g = Plan(s);
        float deg = (float)(s.ExtendedDeg + (s.CompressedDeg - s.ExtendedDeg) * compression);
        var qa = Rot.AboutY(deg * MathF.PI / 180f);
        Vector3 m = Vector3.Transform(g.ShockArm, qa), top = g.ShockTop;
        Quaternion Toward(Vector3 from, Vector3 to) => Rot.AboutY(MathF.Atan2(-(to.Z - from.Z), to.X - from.X));
        return new Dictionary<string, PiecePose>
        {
            ["TrailLeg"] = PiecePose.At(Vector3.Zero),
            ["PivotPin"] = PiecePose.At(Vector3.Zero),
            ["TrailArm"] = new PiecePose(Vector3.Zero, qa),
            ["ShockArmPin"] = new PiecePose(m * K, qa),
            ["ShockTopPin"] = PiecePose.At(top * K),
            ["ShockBody"] = new PiecePose(top * K, Toward(top, m)),
            ["ShockPiston"] = new PiecePose(m * K, Toward(m, top)),
        };
    }
}
