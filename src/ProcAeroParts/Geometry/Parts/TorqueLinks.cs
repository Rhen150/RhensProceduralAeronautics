using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 5 (docs/parts/05_torque_links.md): the scissor links that stop an oleo's piston turning in
/// its cylinder. Two A-frame links with flanged I-section legs, cross tubes at their bases, a clevis
/// on the upper link's apex and a lug on the lower one, all on pins and bronze bushings, hung from
/// collar clevises on stand-in cylinder and piston. Sized by link length and the two pin diameters;
/// every other dimension follows (docs/parts/05_torque_links.md lists the rules).
/// </summary>
public sealed record TorqueLinkSpec(double LinkLength = 9, double BasePin = 0.75, double ApexPin = 0.625,
    double BaseWidth = 0, double Stroke = 0, double StrutDia = 0, Structure.Section Section = Structure.Section.IBeam)
{
    public float L => (float)LinkLength;
    /// <summary>Cross tube width: half the link length unless given.</summary>
    public float W => BaseWidth > 0 ? (float)BaseWidth : 0.5f * L;
    /// <summary>Pin spacing at full extension (1.8 L) less the stroke (1.1 L unless given).</summary>
    public float HExtended => 1.8f * L;
    public float HCompressed => HExtended - (Stroke > 0 ? (float)Stroke : 1.1f * L);
    public float CylR => (StrutDia > 0 ? (float)StrutDia : 0.5f * L) / 2f;
}

public static class TorqueLinks
{
    private const float K = HydraulicSpec.InchF;

    public sealed record Layout(TorqueLinkSpec S, Structure.LugSize Base, Structure.LugSize Apex, float PinX, float CollarGap,
        Structure.ArmShape Upper, Structure.ArmShape Lower, float MinApexDeg);

    public static Layout Plan(TorqueLinkSpec s)
    {
        var lb = Structure.Lug((float)s.BasePin);
        var la = Structure.Lug((float)s.ApexPin);
        float L = s.L;
        float d0 = MathF.Min(1.8f * lb.R, MathF.Max(1.1f * lb.R, 0.13f * L));
        float d1 = MathF.Min(1.8f * la.R, MathF.Max(1.1f * la.R, 0.10f * L));
        // The links are closest at full compression: the clevis slot has to run back far enough for the
        // lower link's neck to swing in it at that angle, with a tenth of the lug radius to spare.
        float minApex = 2f * MathF.Asin(s.HCompressed / (2f * L));
        float crotch = MathF.Max(1.3f * la.R, (d1 + 0.1f * la.R) / MathF.Sin(minApex) + 0.1f * la.R);
        var upper = new Structure.ArmShape(L, lb, la, true, s.Section, d0, d1, s.W, crotch);
        var lower = new Structure.ArmShape(L, lb, la, false, s.Section, d0, d1, s.W, 0f, 0f, Cell.StrutPaint, crotch + 0.3f * la.R);
        float pinX = s.CylR + MathF.Max(1.6f * lb.R, Structure.CollarWall(lb) + 1.25f * lb.R);
        return new Layout(s, lb, la, pinX, lb.GapFor(s.W), upper, lower, minApex * 180f / MathF.PI);
    }

    public static List<Piece> Build(TorqueLinkSpec s)
    {
        var g = Plan(s);
        var lb = g.Base;
        float cylR = s.CylR, pisR = 0.72f * cylR, L = s.L;

        // Cylinder: its lower end with the gland nut, the collar clevis just above.
        var cyl = new Piece { Name = "StrutCylinder", Pool = Pool.Reference };
        // Long enough that the piston top stays inside at full compression.
        float bottom = -1.6f * lb.R, cylLen = (s.HExtended - s.HCompressed) + 0.45f * L - bottom;
        Hardware.Turned(cyl, new Vector3(0f, 0f, bottom), Vector3.UnitZ, Cell.StrutPaint, 48,
            (pisR + 0.02f, 0f), (cylR * 0.98f, 0f), (cylR, 0.06f * cylR), (cylR, cylLen), (pisR + 0.02f, cylLen));
        Hardware.Turned(cyl, new Vector3(0f, 0f, bottom - 0.12f * cylR), Vector3.UnitZ, Cell.DarkMetal, 48,
            (pisR + 0.03f, 0f), (cylR * 0.93f, 0f), (cylR * 0.93f, 0.12f * cylR + 0.01f), (pisR + 0.03f, 0.12f * cylR + 0.01f));
        Structure.CollarClevis(cyl, new Vector2(g.PinX, 0f), cylR, lb, g.CollarGap, Cell.StrutPaint);

        // Piston: chrome tube up into the cylinder, the axle fitting and its collar clevis at the bottom.
        var pis = new Piece { Name = "StrutPiston", Pool = Pool.Reference };
        float pisTop = s.HExtended + 0.25f * L;
        Hardware.TurnedSmooth(pis, new Vector3(0f, 0f, -2.4f * lb.R), Vector3.UnitZ, Cell.Chrome, 40, (0f, 0f), (pisR, 0.001f), (pisR, pisTop + 2.4f * lb.R), (0f, pisTop + 2.4f * lb.R + 0.001f));
        Structure.CollarClevis(pis, new Vector2(g.PinX, 0f), pisR, lb, g.CollarGap, Cell.DarkMetal);
        Hardware.Turned(pis, new Vector3(0f, 0f, -2.4f * lb.R - 0.3f * cylR), Vector3.UnitZ, Cell.DarkMetal, 40,
            (0f, 0f), (cylR * 0.9f, 0f), (cylR * 0.9f, 0.3f * cylR), (pisR, 0.3f * cylR + 0.05f));

        // The links. Each is built with its base pin at the origin and its apex at (L, 0, 0).
        var up = new Piece { Name = "UpperLink", Pool = Pool.Reference };
        Structure.Arm(up, g.Upper);
        float earMid = g.Apex.Gap / 2f + g.Apex.Ear / 2f;
        // Apex grease fittings on the ears' upper (+Z) edge: the lower link always lies on the -Z side.
        foreach (float y in new[] { -earMid, earMid }) Hardware.GreaseFitting(up, new Vector3(L, y, g.Apex.R), Vector3.UnitZ, g.Apex.Ear);
        var lo = new Piece { Name = "LowerLink", Pool = Pool.Reference };
        Structure.Arm(lo, g.Lower);

        // Pins: base pins through the collar clevises, the apex pin through the upper link's clevis.
        Piece PinPiece(string name, Structure.LugSize l, float gap, Vector3 keeper, float faceR)
        {
            var p = new Piece { Name = name, Pool = Pool.Reference };
            float outer = gap / 2f + l.Ear;
            Hardware.Pin(p, new Vector3(0f, -outer, 0f), Vector3.UnitY, 2f * outer, l.Pin, keeper, faceR);
            return p;
        }
        var pins = new[]
        {
            PinPiece("UpperPin", lb, g.CollarGap, -Vector3.UnitX, g.PinX - cylR),
            PinPiece("LowerPin", lb, g.CollarGap, -Vector3.UnitX, g.PinX - pisR),
            PinPiece("ApexPin", g.Apex, g.Apex.Gap, -Vector3.UnitX, g.Upper.Crotch),
        };
        return new List<Piece> { cyl, pis, up, lo }.Concat(pins).ToList();
    }

    /// <summary>
    /// The pose at stroke fraction <paramref name="compression"/> (0 = fully extended, 1 = fully
    /// compressed): the piston rises, the links fold, the apex swings out.
    /// </summary>
    public static Dictionary<string, PiecePose> Pose(TorqueLinkSpec s, double compression)
    {
        var g = Plan(s);
        float h = s.HExtended + (s.HCompressed - s.HExtended) * (float)compression;
        float dx = MathF.Sqrt(s.L * s.L - h * h / 4f);
        var U = new Vector3(g.PinX, 0f, 0f);
        var Lp = new Vector3(g.PinX, 0f, -h);
        var P = new Vector3(g.PinX + dx, 0f, -h / 2f);
        Quaternion Toward(Vector3 from, Vector3 to) => Rot.AboutY(MathF.Atan2(-(to.Z - from.Z), to.X - from.X));
        var qu = Toward(U, P);
        return new Dictionary<string, PiecePose>
        {
            ["StrutCylinder"] = PiecePose.At(Vector3.Zero),
            ["StrutPiston"] = PiecePose.At(new Vector3(0f, 0f, -h) * K),
            ["UpperLink"] = new PiecePose(U * K, qu),
            ["LowerLink"] = new PiecePose(Lp * K, Toward(Lp, P)),
            ["UpperPin"] = PiecePose.At(U * K),
            ["LowerPin"] = PiecePose.At(Lp * K),
            ["ApexPin"] = new PiecePose(P * K, qu),
        };
    }
}
