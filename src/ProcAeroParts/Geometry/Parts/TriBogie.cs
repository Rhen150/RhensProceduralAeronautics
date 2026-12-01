using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// The C-5 Galaxy's three-arm main gear bogie (AFETS Dover "C-5 Landing Gear" training guide, 1997,
/// MLG chapter): a tubular frame on a pitch pin under the strut. One arm runs forward to a two-wheel
/// axle; two arms run aft, one inboard and one outboard of the strut, each with its own two-wheel
/// axle, so four wheels ride in a row behind. A pitch positioner (a cylinder from a collar on the
/// piston to the forward arm) holds the bogie square to the strut on the ground and pitches it down
/// about 85 degrees as the gear retracts, until bogie and strut are nearly in line (the manual's
/// 175 degrees) and the aft arms lie either side of the strut: the gear stows almost flat.
///
/// Frame: the pitch pin's axis is Y through the origin, the forward arm toward +X, gear down. Inches.
/// </summary>
/// <param name="WheelK">The part 1 main wheel's scale (2.8: a 49 in tyre, the C-5's size class).</param>
/// <param name="Clutter">How far from the strut's axis the aft wheels' inner tyre faces must stay:
/// they rise beside the strut when the bogie pitches.</param>
public sealed record TriBogieSpec(double WheelK = 2.8, double PitchPin = 4.5, double PistonR = 5, double Clutter = 12);

public static class TriBogie
{
    private const float K = HydraulicSpec.InchF;
    private static float Snap(float d) => MathF.Round(d * 16f) / 16f;
    private static Quaternion Toward(Vector3 from, Vector3 to) => Rot.AboutY(MathF.Atan2(-(to.Z - from.Z), to.X - from.X));

    public sealed record Layout(TriBogieSpec S, WheelSpec Wheel, float TyreD, float TyreW, float AxleD, float ArmR, Structure.LugSize Pitch,
        float HubW, float Gap, float PinOut, float Af, float Ab, float Yf, float FAxleHalf, float C, float D, float AAxleHalf, float BossHalf,
        Structure.LugSize Eye, Vector3 ArmPin, Vector3 TopPin, float Short, float Long, float BarrelR, float ForkTop);

    /// <summary>The ground pitch range each way and the stowing pitch, degrees.</summary>
    public const float GroundDeg = 11f, StowDeg = 85f;

    public static Layout Plan(TriBogieSpec s)
    {
        float k = (float)s.WheelK;
        var w = new WheelSpec();
        float tyreD = (float)w.TyreOD * k, tyreW = (float)w.SectionWidth * k, axleD = Snap((float)w.AxleDia * k);
        float armR = MathF.Max(0.6f * axleD, 0.05f * tyreD);
        var lp = Structure.Lug((float)s.PitchPin);
        float hubW = 2f * armR + 0.4f, gap = lp.GapFor(hubW);
        // Past the fork's ears and the pitch pin's head and nut, the hub's outer ends carry the aft arms.
        var (before, after) = Hardware.Pin(new Piece { Name = "probe", Pool = Pool.Reference }, Vector3.Zero, Vector3.UnitY, gap + 2f * lp.Ear, lp.Pin, Vector3.UnitX);
        float pinOut = gap / 2f + lp.Ear + MathF.Max(before, after) + 0.4f;
        float bossHalf = 1.3f * armR;
        var (yf, fHalf) = GearAssembly.WheelOffset(w, k, bossHalf, axleD);
        var (d, aHalf) = GearAssembly.WheelOffset(w, k, bossHalf, axleD);
        // Inner aft tyres clear the strut's clutter as they rise beside it.
        float c = MathF.Max((float)s.Clutter + 0.5f + d + tyreW / 2f, pinOut + 2f * armR);
        // Fore and aft far enough that the forward tyres and the aft row never overlap.
        // (and the aft tyres stay clear of the hub's cross tube in front of them).
        float af = 0.5f * tyreD + 0.85f * lp.R + 1.5f, ab = af;

        // Pitch positioner: from a collar clevis on the piston down to a clevis on the forward arm,
        // its top pin raised until it holds its rod (part 10 rule) over ground pitch and stowing pitch.
        var eye = Structure.Lug(Snap(MathF.Max(0.5f, 0.28f * lp.Pin)));
        // The positioner stands off far enough that, with the bogie pitched down, its line passes
        // clear of the piston's fork and the bogie's hub: its arm pin on a stand above the forward
        // arm, its top pin out from the piston.
        var armPin = new Vector3(0.42f * af, 0f, 1.15f * lp.R + 1.3f * eye.R);
        float forkTop = 2.2f * lp.R;
        float xt = MathF.Max((float)s.PistonR + Structure.CollarWall(eye) + 1.3f * eye.R, 1.15f * lp.R + 2.2f * eye.R);
        (float, float) Range(Vector3 top)
        {
            float lo = float.MaxValue, hi = 0f;
            foreach (float deg in new[] { -GroundDeg, 0f, GroundDeg, 30f, 60f, StowDeg })
            {
                float l = Vector3.Distance(top, Vector3.Transform(armPin, Rot.AboutY(deg * MathF.PI / 180f)));
                lo = MathF.Min(lo, l);
                hi = MathF.Max(hi, l);
            }
            return (lo, hi);
        }
        var (topPin, sh, lg) = Structure.PlaceTelescope(new Vector3(xt, 0f, forkTop + 2f * eye.R + 2f), new Vector3(0f, 0f, 0.5f), Range, eye);
        return new Layout(s, w, tyreD, tyreW, axleD, armR, lp, hubW, gap, pinOut, af, ab, yf, fHalf, c, d, aHalf, bossHalf,
            eye, armPin, topPin, sh, lg, MathF.Max(1.15f * eye.R, 0.05f * sh), forkTop);
    }

    /// <summary>The wheels: name, side faced (+1 = +Y), axle centre (bogie frame, inches).</summary>
    public static List<GearAssembly.WheelAt> Wheels(Layout g) => new()
    {
        new("WheelFL", -1f, new Vector3(g.Af, -g.Yf, 0f)),
        new("WheelFR", 1f, new Vector3(g.Af, g.Yf, 0f)),
        new("WheelAL2", -1f, new Vector3(-g.Ab, -g.C - g.D, 0f)),
        new("WheelAL1", 1f, new Vector3(-g.Ab, -g.C + g.D, 0f)),
        new("WheelAR1", -1f, new Vector3(-g.Ab, g.C - g.D, 0f)),
        new("WheelAR2", 1f, new Vector3(-g.Ab, g.C + g.D, 0f)),
    };

    /// <summary>The piston's end: a fork round the pitch pin and the positioner's collar clevis, in the piston's frame with the pin at height <paramref name="pivotZ"/>.</summary>
    public static void PistonEnd(Piece pis, Layout g, float pivotZ)
    {
        var lp = g.Pitch;
        Structure.ClevisEars(pis, new Vector2(0f, pivotZ), lp, g.Gap, Structure.Neck(Vector2.UnitY, g.ForkTop, 1.0f * lp.R), Cell.DarkMetal);
        Prims.Box(pis, new Vector3(0f, 0f, pivotZ + g.ForkTop + 0.2f * lp.R) * K, new Vector3(1.05f * lp.R, g.Gap / 2f + lp.Ear, 0.25f * lp.R) * K, Quaternion.Identity, Cell.DarkMetal);
        Structure.CollarClevis(pis, new Vector2(g.TopPin.X, pivotZ + g.TopPin.Z), (float)g.S.PistonR, g.Eye, g.Eye.Gap, Cell.DarkMetal);
    }

    public static List<Piece> Build(Layout g)
    {
        var lp = g.Pitch;
        float r = g.ArmR;
        var bogie = new Piece { Name = "TriBogie", Pool = Pool.Reference };
        // Hub: the centre between the fork's ears, the two outer ends beyond the pin's head and nut.
        Structure.Plate(bogie, Vector2.Zero, lp, -g.HubW / 2f, g.HubW / 2f, Array.Empty<Vector2>(), Cell.StrutPaint, 1.0f * lp.R);
        foreach (float sy in new[] { -1f, 1f })
        {
            float y0 = sy * g.PinOut, y1 = sy * (g.PinOut + 2.2f * r);
            Structure.Plate(bogie, Vector2.Zero, lp, MathF.Min(y0, y1), MathF.Max(y0, y1), Array.Empty<Vector2>(), Cell.StrutPaint, 1.0f * lp.R);
        }
        // Arms: forged box sections, deep at the hub and tapering to the axle (Prims.Hexa: a box
        // that tapers two ways), their edges flat-shaded like a machined forging.
        var axleLug = Structure.Lug(g.AxleD);
        float hd0 = 1.3f * r, hw0 = 0.9f * r, hd1 = 0.85f * r, hw1 = 0.7f * r;
        void Box(Vector3 a, Vector3 b, float w0, float d0, float w1, float d1)
        {
            Vector3 ax = Vector3.Normalize(b - a), side = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, ax)), up = Vector3.UnitZ;
            Vector3 C(Vector3 o, float w, float d, float sw, float sd) => (o + side * (sw * w) + up * (sd * d)) * K;
            Prims.Hexa(bogie, new[]
            {
                C(a, w0, d0, -1, -1), C(a, w0, d0, 1, -1), C(a, w0, d0, 1, 1), C(a, w0, d0, -1, 1),
                C(b, w1, d1, -1, -1), C(b, w1, d1, 1, -1), C(b, w1, d1, 1, 1), C(b, w1, d1, -1, 1),
            }, Cell.StrutPaint);
        }
        void Axle(float x, float y, float half, bool boss = true)
        {
            if (boss) Structure.Plate(bogie, new Vector2(x, 0f), axleLug, y - g.BossHalf, y + g.BossHalf, new[] { new Vector2(-1.6f * axleLug.R, -hd1), new Vector2(-1.6f * axleLug.R, hd1) }, Cell.StrutPaint);
            Hardware.TurnedSmooth(bogie, new Vector3(x, y - half, 0f), Vector3.UnitY, Cell.Chrome, 32,
                (0f, 0f), (g.AxleD / 2f, 0.001f), (g.AxleD / 2f, 2f * half), (0f, 2f * half + 0.001f));
            var nut = Hardware.SizeFor(g.AxleD);
            foreach (float sy in new[] { -1f, 1f })
            {
                Vector3 dir = Vector3.UnitY * sy, face = new(x, y + sy * (half - 0.9f * nut.NutH), 0f);
                float hole = Hardware.CastleNut(bogie, face, dir, nut);
                Hardware.Cotter(bogie, face + dir * hole, dir, Vector3.UnitX, nut);
            }
            Hardware.GreaseFitting(bogie, new Vector3(x, y, axleLug.R), Vector3.UnitZ, 0.6f * g.BossHalf);
        }
        // Forward arm: a box out to a yoke whose two cheeks hold the floating forward axle beam (the
        // manual's "socket"), the beam itself carrying the two forward wheels.
        float yokeX = g.Af - 2.6f * axleLug.R, cheek = 0.42f * g.BossHalf;
        Box(new Vector3(0.7f * lp.R, 0f, 0f), new Vector3(yokeX, 0f, 0f), hw0, hd0, g.BossHalf, hd1);
        foreach (float sy in new[] { -1f, 1f })
        {
            float y0 = sy * (g.BossHalf - cheek), y1 = sy * g.BossHalf;
            Structure.Plate(bogie, new Vector2(g.Af, 0f), axleLug, MathF.Min(y0, y1), MathF.Max(y0, y1),
                new[] { new Vector2(-2.6f * axleLug.R, -hd1), new Vector2(-2.6f * axleLug.R, hd1) }, Cell.StrutPaint);
        }
        Axle(g.Af, 0f, g.FAxleHalf, boss: false);
        // A floating beam between the cheeks: the axle's centre section, larger than its journals.
        Hardware.TurnedSmooth(bogie, new Vector3(g.Af, -(g.BossHalf - cheek), 0f), Vector3.UnitY, Cell.Steel, 32,
            (g.AxleD / 2f + 0.1f * r, 0f), (0.62f * axleLug.R, 0.15f), (0.62f * axleLug.R, 2f * (g.BossHalf - cheek) - 0.15f), (g.AxleD / 2f + 0.1f * r, 2f * (g.BossHalf - cheek)));
        // Brake torque compensator links (manual figure 1-20): from a lug under the forward axle's
        // cheeks back to the hub's cross tube, either side of the forward arm.
        foreach (float sy in new[] { -1f, 1f })
        {
            var front = new Vector3(g.Af - 0.6f * axleLug.R, sy * (g.BossHalf + 0.45f * r), -1.15f * axleLug.R);
            var back = new Vector3(0.15f * lp.R, sy * (g.PinOut + 0.9f * r), -0.95f * lp.R);
            Hardware.Bar(bogie, front, back, 0.3f * r, Cell.Steel, 16);
            foreach (var e in new[] { front, back })
                Hardware.Turned(bogie, e - Vector3.UnitY * sy * 0.45f * r, Vector3.UnitY * sy, Cell.Steel, 16,
                    (0f, 0f), (0.55f * r, 0f), (0.55f * r, 0.9f * r), (0f, 0.9f * r));
            // Their lugs: a tab down from the cheek and one down from the cross tube.
            Prims.Box(bogie, Hardware.M((front + new Vector3(g.Af, sy * (g.BossHalf - 0.2f * r), -0.5f * axleLug.R)) / 2f),
                new Vector3(0.45f * r, 0.3f * r + 0.25f, 0.55f * axleLug.R) * K, Quaternion.Identity, Cell.StrutPaint);
            Prims.Box(bogie, Hardware.M(back + new Vector3(0f, -sy * 0.45f * r, 0.35f * lp.R)), new Vector3(0.5f * r, 0.25f * r, 0.4f * lp.R) * K, Quaternion.Identity, Cell.StrutPaint);
        }
        // Aft arms: the hub's cross tube runs out to them either side of the strut, and they run
        // straight aft to their axles, so the inner wheels sit between the arms.
        foreach (float sy in new[] { -1f, 1f })
        {
            Hardware.TurnedSmooth(bogie, new Vector3(0f, sy * g.PinOut, 0f), Vector3.UnitY * sy, Cell.StrutPaint, 32,
                (0.85f * lp.R, 0f), (0.85f * lp.R, g.C - g.PinOut + r), (0f, g.C - g.PinOut + r + 0.001f));
            Box(new Vector3(0f, sy * g.C, 0f), new Vector3(-g.Ab + 1.4f * axleLug.R, sy * g.C, 0f), hw0, hd0, hw1, hd1);
            Axle(-g.Ab, sy * g.C, g.AAxleHalf);
            // Gussets above and below the joint of arm and cross tube, in the arm's own plane.
            foreach (float sz in new[] { -1f, 1f })
            {
                var tri = new List<Vector2> { new(-0.5f * lp.R, sz * 0.8f * lp.R), new(-0.5f * lp.R - 3.2f * r, sz * hd0 * 0.95f), new(-0.5f * lp.R, sz * hd0 * 0.95f) };
                if (sz < 0) tri.Reverse();
                Prims.Prism(bogie, tri.Select(q => q * K).ToList(), new Vector3(0f, sy * g.C, 0f) * K, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ,
                    -0.32f * r * K, 0.32f * r * K, Cell.StrutPaint);
            }
        }
        // The positioner's clevis on top of the forward arm.
        var ap = new Vector2(g.ArmPin.X, g.ArmPin.Z);
        Structure.ClevisEars(bogie, ap, g.Eye, g.Eye.Gap, new[] { new Vector2(-1.0f * g.Eye.R, -ap.Y + 0.5f * r), new Vector2(1.0f * g.Eye.R, -ap.Y + 0.5f * r) }, Cell.StrutPaint);

        Piece PinPiece(string name, Structure.LugSize l, float gap, Vector3 keeper, float faceR)
        {
            var p = new Piece { Name = name, Pool = Pool.Reference };
            float o = gap / 2f + l.Ear;
            Hardware.Pin(p, new Vector3(0f, -o, 0f), Vector3.UnitY, 2f * o, l.Pin, keeper, faceR);
            return p;
        }
        var body = new Piece { Name = "PitchBody", Pool = Pool.Reference };
        var rod = new Piece { Name = "PitchRod", Pool = Pool.Reference };
        Structure.Telescope(body, rod, g.Eye, g.Short, g.BarrelR, 0.55f * g.BarrelR, Cell.Anodize, valve: true);
        return new List<Piece>
        {
            bogie, body, rod,
            PinPiece("PitchPin", lp, g.Gap, -Vector3.UnitX, 1.2f * lp.R),
            PinPiece("PitchTopPin", g.Eye, g.Eye.Gap, -Vector3.UnitX, 1.2f * g.Eye.R),
            PinPiece("PitchArmPin", g.Eye, g.Eye.Gap, -Vector3.UnitZ, 1.2f * g.Eye.R),
        };
    }

    /// <summary>Pitched <paramref name="deg"/> (positive: forward arm down, aft arms up beside the strut), bogie frame.</summary>
    public static Dictionary<string, PiecePose> Pose(Layout g, double deg)
    {
        var q = Rot.AboutY((float)(deg * Math.PI / 180));
        Vector3 arm = Vector3.Transform(g.ArmPin, q), top = g.TopPin;
        return new Dictionary<string, PiecePose>
        {
            ["TriBogie"] = new PiecePose(Vector3.Zero, q),
            ["PitchPin"] = PiecePose.At(Vector3.Zero),
            ["PitchTopPin"] = PiecePose.At(top * K),
            ["PitchArmPin"] = new PiecePose(arm * K, q),
            ["PitchBody"] = new PiecePose(top * K, Toward(top, arm)),
            ["PitchRod"] = new PiecePose(arm * K, Toward(arm, top)),
        };
    }
}
