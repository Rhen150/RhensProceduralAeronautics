using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 11 (docs/parts/11_twist_knuckle.md): the twist-aft knuckle of the P-40 and its kind. The leg
/// hangs in a housing that swings aft about the trunnion axis (Y). A bevel gear on the top of the leg
/// meshes with a fixed bevel gear on the airframe, coaxial with the trunnion; the two are the same
/// size (45 degree pitch cones, apexes at the axes' crossing), so as the housing swings through 90
/// degrees the leg's gear rolls a quarter turn round the fixed one and turns the leg 90 degrees about
/// its own axis: the wheel lies flat in the wing. Sized by the strut diameter.
/// </summary>
public sealed record TwistSpec(double StrutDia = 4, int Teeth = 24, double SwingDeg = 90);

public static class TwistKnuckle
{
    private const float K = HydraulicSpec.InchF;
    private static readonly float S2 = MathF.Sqrt(2f);

    public sealed record Layout(TwistSpec S, float R, float Rp, float Face, float ToothH, float ToothW, float BackT, float StubR, float BlockY0, float BlockY1,
        float LegLen, WheelSpec Wheel, float WheelX);

    /// <summary>Where "KnuckleAirframe" bolts to the airframe: the two block plates' tops (piece frame, metres).</summary>
    public static List<MountFace> MountFaces(TwistSpec s)
    {
        var g = Plan(s);
        float D = (float)s.StrutDia;
        var blockLug = Structure.Lug(2f * g.StubR - 0.2f) with { Hole = 2f * g.StubR + 0.02f, R = 1.7f * g.StubR };
        float top = 2.4f * g.StubR + 0.6f * D;
        return new[] { -1f, 1f }.Select(sy => new MountFace("KnuckleAirframe", new Vector3(0f, sy * (g.BlockY0 + g.BlockY1) / 2f, top + 0.2f * D) * K,
            Vector3.UnitZ, Vector3.UnitX, 1.6f * blockLug.R * K, ((g.BlockY1 - g.BlockY0) / 2f + 0.3f * D) * K)).ToList();
    }

    public static Layout Plan(TwistSpec s)
    {
        float D = (float)s.StrutDia, R = D / 2f, rp = 1.0f * D, p = 2f * MathF.PI * rp / s.Teeth;
        double k = 2.3 * D / 4.0;
        var w = WheelSpec.Nose500x5.Scaled(k);
        float axleOuter = (float)w.HubWidth / 2f + 0.77f * (float)k;
        return new Layout(s, R, rp, 0.35f * rp, 0.6f * p, 0.42f * p, 0.2f * D, 0.3f * D, 1.3f * D, 1.7f * D, 7f * D, w, R + axleOuter + (float)w.ForkLeg + 0.3f);
    }

    /// <summary>A bevel gear on <paramref name="axis"/>, its pitch cone's apex at the origin, teeth facing the apex.</summary>
    private static void Gear(Piece p, Layout g, Vector3 axis, Func<float, Vector3> radial, float phase, float bore, Cell cell)
    {
        int n = g.S.Teeth;
        float s1 = g.Rp * S2, s0 = s1 - g.Face, h = g.ToothH;
        (float R, float A) Root(float s) => (s / S2 - h / (2f * S2), s / S2 + h / (2f * S2));
        var (r0, a0) = Root(s0);
        var (r1, a1) = Root(s1);
        Hardware.Turned(p, Vector3.Zero, axis, cell, 64,
            (bore, a0), (r0, a0), (r1, a1), (r1, a1 + g.BackT), (bore, a1 + g.BackT), (bore, a0));
        for (int i = 0; i < n; i++)
        {
            float ang = 2f * MathF.PI * (i + phase) / n;
            Vector3 u = radial(ang);
            Vector3 gen = Vector3.Normalize(u + axis);                       // along the cone, away from the apex
            Vector3 t = Vector3.Normalize(Vector3.Cross(axis, u));           // round the gear
            Vector3 nrm = Vector3.Cross(gen, t);
            // A bevel tooth tapers with the cone: its width is a fixed share of the local pitch, so
            // it narrows toward the apex. It stands from the root (-h/2) to 0.4 h, leaving the mate's
            // tip a tenth of h of clearance.
            // +nrm points into the blank (the root side), so the tip is at -0.4 h. The flanks lean
            // in at a 20 degree pressure angle, as a rack tooth's do.
            float w1 = g.ToothW / 2f, tan20 = MathF.Tan(20f * MathF.PI / 180f);
            float wRoot = w1 + 0.5f * h * tan20, wTip = w1 - 0.4f * h * tan20;
            Vector3 C(float sAt, float side, float a, float w) => (gen * sAt + t * (side * w * sAt / s1) + nrm * a) * K;
            var corners = new List<Vector3>();
            foreach (float sAt in new[] { s0, s1 })
                corners.AddRange(new[] { C(sAt, -1f, 0.5f * h, wRoot), C(sAt, 1f, 0.5f * h, wRoot), C(sAt, 1f, -0.4f * h, wTip), C(sAt, -1f, -0.4f * h, wTip) });
            Prims.Hexa(p, corners, cell);
        }
    }

    // The fixed gear turns about Y with its contact toward +Z; the leg's gear about Z with its contact toward +Y.
    private static Vector3 FixedRadial(float a) => new(MathF.Sin(a), 0f, MathF.Cos(a));
    private static Vector3 LegRadial(float a) => new(-MathF.Sin(a), MathF.Cos(a), 0f);

    public static List<Piece> Build(TwistSpec s)
    {
        var g = Plan(s);
        float D = (float)s.StrutDia, R = g.R;

        var fixedGear = new Piece { Name = "FixedGear", Pool = Pool.Reference };
        Gear(fixedGear, g, Vector3.UnitY, FixedRadial, 0f, g.StubR + 0.05f * D, Cell.Steel);
        var legGear = new Piece { Name = "LegGear", Pool = Pool.Reference };
        Gear(legGear, g, Vector3.UnitZ, LegRadial, 0.5f, R, Cell.Steel);

        // ---- Airframe: two pillow-block fittings on the trunnion axis; the fixed gear bolts to the +Y one.
        var air = new Piece { Name = "KnuckleAirframe", Pool = Pool.Reference };
        var blockLug = Structure.Lug(2f * g.StubR - 0.2f) with { Hole = 2f * g.StubR + 0.02f, R = 1.7f * g.StubR };
        float top = 2.4f * g.StubR + 0.6f * D;
        foreach (float sy in new[] { -1f, 1f })
        {
            float y0 = sy * g.BlockY0, y1 = sy * g.BlockY1;
            Structure.Plate(air, Vector2.Zero, blockLug, MathF.Min(y0, y1), MathF.Max(y0, y1),
                new[] { new Vector2(-1.3f * blockLug.R, top), new Vector2(1.3f * blockLug.R, top) }, Cell.Primer);
            Prims.Box(air, new Vector3(0f, sy * (g.BlockY0 + g.BlockY1) / 2f, top + 0.1f * D) * K,
                new Vector3(1.6f * blockLug.R, (g.BlockY1 - g.BlockY0) / 2f + 0.3f * D, 0.1f * D) * K, Quaternion.Identity, Cell.Primer);
            // Four bolts up through the plate's overhang into the airframe.
            var bb = Hardware.Nearest(MathF.Max(0.25f, 0.08f * D));
            foreach (float ey in new[] { -1f, 1f })
                foreach (float ex in new[] { -1f, 1f })
                    BakeDetail.FaceBolt(air, new Vector3(ex * 0.9f * blockLug.R, sy * (g.BlockY0 + g.BlockY1) / 2f + ey * ((g.BlockY1 - g.BlockY0) / 2f + 0.15f * D), top), -Vector3.UnitZ, bb);
        }
        // Spacer from the fixed gear's back to the +Y block, and its bolts.
        float gearBack = g.Rp + g.ToothH / (2f * S2) + g.BackT;
        Hardware.Turned(air, new Vector3(0f, gearBack, 0f), Vector3.UnitY, Cell.Primer, 48,
            (g.StubR + 0.05f * D, 0f), (1.15f * g.StubR + 0.3f * D, 0f), (1.15f * g.StubR + 0.3f * D, g.BlockY0 - gearBack), (g.StubR + 0.05f * D, g.BlockY0 - gearBack));
        var gb = Hardware.Nearest(0.06f * D);
        // Six bolts through the gear's flat front face (inside the toothed cone), into the spacer.
        float front = (g.Rp * S2 - g.Face) / S2 + g.ToothH / (2f * S2);
        for (int i = 0; i < 6; i++)
        {
            float a = MathF.PI / 3f * i + MathF.PI / 6f, rr = 0.5f * g.Rp;
            Hardware.Bolt(air, new Vector3(rr * MathF.Sin(a), front, rr * MathF.Cos(a)), Vector3.UnitY, gb, gearBack - front + 0.3f);
        }

        // ---- Housing: a bearing ring round the leg, stubs out to both blocks.
        var housing = new Piece { Name = "KnuckleHousing", Pool = Pool.Reference };
        float ringTop = g.Rp - g.Face / S2 - 0.2f * D, ringBottom = -1.3f * D, ringR = R + 0.18f * D;
        Hardware.Turned(housing, new Vector3(0f, 0f, ringBottom), Vector3.UnitZ, Cell.StrutPaint, 48,
            (R, 0f), (ringR, 0f), (ringR, ringTop - ringBottom), (R, ringTop - ringBottom));
        Hardware.TurnedSmooth(housing, new Vector3(0f, -g.BlockY1 - 0.15f * D, 0f), Vector3.UnitY, Cell.Chrome, 32,
            (0f, 0f), (g.StubR, 0.001f), (g.StubR, 2f * g.BlockY1 + 0.3f * D), (0f, 2f * g.BlockY1 + 0.3f * D + 0.001f));
        Prims.Box(housing, new Vector3(0f, 0f, 0f) * K, new Vector3(0.9f * g.StubR, ringR + 0.1f * D, 1.1f * g.StubR) * K, Quaternion.Identity, Cell.StrutPaint);

        // ---- Leg: the strut tube up through its gear, an axle stub at the foot.
        var leg = new Piece { Name = "KnuckleLeg", Pool = Pool.Reference };
        float legTop = g.Rp + g.ToothH / (2f * S2) + g.BackT;
        Hardware.TurnedSmooth(leg, new Vector3(0f, 0f, -g.LegLen), Vector3.UnitZ, Cell.StrutPaint, 48,
            (0f, 0f), (R, 0.001f), (R, g.LegLen + legTop), (0f, g.LegLen + legTop + 0.001f));
        float axR = 0.65f * (float)g.Wheel.AxleDia;
        float stubEnd = g.WheelX - (float)g.Wheel.HubWidth / 2f - 0.77f * (float)(g.Wheel.TyreOD / 13.25) - (float)g.Wheel.ForkLeg;
        // Axle stub sideways (+Y, parallel to the trunnion) when down; the quarter twist lays it vertical, the wheel flat.
        Hardware.TurnedSmooth(leg, new Vector3(0f, 0f, -g.LegLen), Vector3.UnitY, Cell.StrutPaint, 32,
            (0f, 0f), (1.4f * axR, 0.001f), (1.4f * axR, stubEnd + (float)g.Wheel.ForkLeg), (0f, stubEnd + (float)g.Wheel.ForkLeg + 0.001f));

        var parts = new List<Piece> { air, fixedGear, housing, leg, legGear };
        parts.AddRange(AircraftWheel.Build(g.Wheel));
        return parts;
    }

    /// <summary>Swung aft by <paramref name="deg"/>; the leg turns the same angle about its own axis.</summary>
    public static Dictionary<string, PiecePose> Pose(TwistSpec s, double deg)
    {
        var g = Plan(s);
        float a = (float)(deg * Math.PI / 180);
        var qh = Rot.AboutY(a);
        var ql = qh * Rot.AboutZ(a);
        var p = new Dictionary<string, PiecePose>
        {
            ["KnuckleAirframe"] = PiecePose.At(Vector3.Zero),
            ["FixedGear"] = PiecePose.At(Vector3.Zero),
            ["KnuckleHousing"] = new PiecePose(Vector3.Zero, qh),
            ["KnuckleLeg"] = new PiecePose(Vector3.Zero, ql),
            ["LegGear"] = new PiecePose(Vector3.Zero, ql),
        };
        Vector3 wc = Vector3.Transform(new Vector3(0f, g.WheelX, -g.LegLen), ql) * K;
        foreach (string n in new[] { "Tyre", "WheelOutboard", "WheelInboard", "WheelHardware", "Axle" }) p[n] = new PiecePose(wc, ql);
        return p;
    }
}
