using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 8 (docs/parts/08_bogie_beam.md): a bogie beam and its pitch trimmer. A tubular beam pivots
/// on a pin through a fork at the foot of the piston (a stand-in); cross-tube sleeves at each axle
/// carry through axles with big castle nuts; jacking domes under the sleeves, a towing lug at the
/// front, grease fittings on top. The pitch trimmer, a small telescoping strut from the back of the
/// piston to a pedestal on the beam, sets the beam's angle for retraction and damps it on landing.
/// Two axles, or three with the middle one under the pivot. Sized by axle spacing, pivot pin and
/// axle diameter.
/// </summary>
public sealed record BogieSpec(double AxleSpacing = 45, int Axles = 2, double PivotPin = 2.5, double AxleDia = 0,
    double Track = 0, double PitchDeg = 12, double PistonRadius = 0, double PistonLength = 0, double TipDeg = 0)
{
    // PistonRadius and PistonLength (from the fork top, in): 0 = the review stand-in's; a gear
    // assembly sets them to continue its oleo's piston. TipDeg: the tilt the trimmer also gives the
    // bogie to stow it (it doubles as the positioning actuator, as on the 767 and 777); the trimmer is
    // sized to reach it.
    public float S => (float)AxleSpacing;
    public float Axle => AxleDia > 0 ? (float)AxleDia : 1.6f * (float)PivotPin;
    public float TrackW => Track > 0 ? (float)Track : 0.8f * S;
    public float[] AxleX => Axles == 3 ? new[] { -S, 0f, S } : new[] { -S / 2f, S / 2f };
}

public static class BogieBeam
{
    private const float K = HydraulicSpec.InchF;

    public sealed record Layout(BogieSpec S, Structure.LugSize Pivot, Structure.LugSize AxleLug, Structure.LugSize Trim,
        float BeamR, float BeamZ, float SleeveW, float PivotW, float PistonR, float ForkTop,
        Vector3 TrimTop, Vector3 TrimBeam, float TrimShort, float TrimLong, float TrimBarrelR);

    public static Layout Plan(BogieSpec s)
    {
        var lp = Structure.Lug((float)s.PivotPin);
        var la = Structure.Lug(s.Axle);
        var lt = Structure.Lug(MathF.Max(0.25f, 0.45f * (float)s.PivotPin));
        float beamR = 0.85f * la.R;
        float beamZ = s.Axles == 3 ? -(lp.R + 1.2f * la.R) : 0f;
        float sleeveW = 2.6f * beamR, pivotW = 2.4f * beamR, pistonR = s.PistonRadius > 0 ? (float)s.PistonRadius : 1.3f * lp.R, forkTop = 2.2f * lp.R;
        float xf = s.Axles == 3 ? 0.5f * s.S : 0.45f * s.S / 2f;
        var beamPin = new Vector3(xf, 0f, beamZ + beamR + 1.5f * lt.R);
        (float, float) Range(Vector3 top)
        {
            float lo = float.MaxValue, hi = 0f;
            foreach (double d in new[] { -s.PitchDeg, 0, s.PitchDeg, s.TipDeg })
            {
                float l = Vector3.Distance(top, Vector3.Transform(beamPin, Rot.AboutY((float)(d * Math.PI / 180))));
                lo = MathF.Min(lo, l);
                hi = MathF.Max(hi, l);
            }
            return (lo, hi);
        }
        float topX = pistonR + Structure.CollarWall(lt) + 1.3f * lt.R;
        var (top, lo2, hi2) = Structure.PlaceTelescope(new Vector3(topX, 0f, forkTop + 0.4f * s.S), new Vector3(0f, 0f, 0.05f * s.S), Range, lt);
        return new Layout(s, lp, la, lt, beamR, beamZ, sleeveW, pivotW, pistonR, forkTop, top, beamPin, lo2, hi2, MathF.Max(1.15f * lt.R, 0.04f * s.S));
    }

    public static List<Piece> Build(BogieSpec s)
    {
        var g = Plan(s);
        var lp = g.Pivot;
        var la = g.AxleLug;
        var lt = g.Trim;

        // ---- Piston (stand-in): chrome tube, the fork round the pivot cross tube, the trimmer's collar clevis.
        var pis = new Piece { Name = "BogiePiston", Pool = Pool.Reference };
        float gap = lp.GapFor(g.PivotW);
        Structure.ClevisEars(pis, Vector2.Zero, lp, gap, Structure.Neck(Vector2.UnitY, g.ForkTop, 1.0f * lp.R), Cell.DarkMetal);
        Prims.Box(pis, new Vector3(0f, 0f, g.ForkTop + 0.2f * lp.R) * K, new Vector3(1.05f * lp.R, gap / 2f + lp.Ear, 0.25f * lp.R) * K, Quaternion.Identity, Cell.DarkMetal);
        float pisTop = s.PistonLength > 0 ? g.ForkTop + 0.4f * lp.R + (float)s.PistonLength : g.TrimTop.Z + 0.5f * s.S;
        Hardware.TurnedSmooth(pis, new Vector3(0f, 0f, g.ForkTop + 0.4f * lp.R), Vector3.UnitZ, Cell.Chrome, 48,
            (0f, 0f), (g.PistonR, 0.001f), (g.PistonR, pisTop), (0f, pisTop + 0.001f));
        Structure.CollarClevis(pis, new Vector2(g.TrimTop.X, g.TrimTop.Z), g.PistonR, lt, lt.Gap, Cell.DarkMetal);

        // ---- Beam.
        var beam = new Piece { Name = "BogieBeam", Pool = Pool.Reference };
        float x0 = s.AxleX[0] - 0.75f * la.R, x1 = s.AxleX[^1] + 0.75f * la.R, z = g.BeamZ;
        Hardware.Turned(beam, new Vector3(x0, 0f, z), Vector3.UnitX, Cell.StrutPaint, 40,
            (0f, 0f), (g.BeamR * 0.8f, 0f), (g.BeamR, 0.15f * g.BeamR), (g.BeamR, x1 - x0 - 0.15f * g.BeamR), (g.BeamR * 0.8f, x1 - x0), (0f, x1 - x0));
        // Pivot cross tube, and for three axles the saddle down to the beam.
        Structure.Plate(beam, Vector2.Zero, lp, -g.PivotW / 2f, g.PivotW / 2f, Array.Empty<Vector2>(), Cell.StrutPaint);
        foreach (float sy in new[] { -1f, 1f })
            Hardware.Bushing(beam, new Vector3(0f, sy * g.PivotW / 2f, 0f), -Vector3.UnitY * sy, lp.Pin, lp.Hole, MathF.Min(g.PivotW / 2f, 1.3f * lp.T), 0f, 0f);
        if (s.Axles == 3)
            Prims.Box(beam, new Vector3(0f, 0f, z / 2f) * K, new Vector3(0.75f * lp.R, g.PivotW / 2f * 0.85f, -z / 2f) * K, Quaternion.Identity, Cell.StrutPaint);
        // Axle sleeves, axles, nuts, jacking domes, grease fittings.
        var nut = Hardware.SizeFor(s.Axle);
        float axleHalf = 0.6f * s.TrackW;
        foreach (float ax in s.AxleX)
        {
            Structure.Plate(beam, new Vector2(ax, z), la, -g.SleeveW / 2f, g.SleeveW / 2f, Array.Empty<Vector2>(), Cell.StrutPaint);
            Hardware.TurnedSmooth(beam, new Vector3(ax, -axleHalf, z), Vector3.UnitY, Cell.Chrome, 40,
                (0f, 0f), (s.Axle / 2f, 0.001f), (s.Axle / 2f, 2f * axleHalf), (0f, 2f * axleHalf + 0.001f));
            foreach (float sy in new[] { -1f, 1f })
            {
                Vector3 dir = Vector3.UnitY * sy;
                Vector3 face = new(ax, sy * (axleHalf - 0.9f * nut.NutH), z);
                float hole = Hardware.CastleNut(beam, face, dir, nut);
                Hardware.Cotter(beam, face + dir * hole, dir, Vector3.UnitX, nut);
                Hardware.GreaseFitting(beam, new Vector3(ax, sy * g.SleeveW * 0.25f, z + la.R), Vector3.UnitZ, la.T);
            }
            Hardware.Turned(beam, new Vector3(ax, 0f, z - la.R * 0.9f), -Vector3.UnitZ, Cell.DarkMetal, 24,
                (0f, -0.45f * la.R), (0.25f * la.R, -0.4f * la.R), (0.4f * la.R, -0.25f * la.R), (0.45f * la.R, 0f), (0f, 0.5f * la.R));
        }
        // Towing lug off the front end.
        var tow = Structure.Lug(MathF.Max(0.5f, 0.3f * s.Axle));
        Structure.SingleLug(beam, new Vector2(x0 - 1.4f * tow.R, z), tow, Structure.Neck(Vector2.UnitX, 1.6f * tow.R, 0.8f * tow.R), Cell.StrutPaint);
        // Trimmer pedestal clevis on top of the beam.
        Vector2 m = new(g.TrimBeam.X, g.TrimBeam.Z);
        Prims.Box(beam, new Vector3(m.X, 0f, (z + g.TrimBeam.Z - 1.1f * lt.R) / 2f) * K,
            new Vector3(1.0f * lt.R, lt.Gap / 2f + lt.Ear, (g.TrimBeam.Z - 1.1f * lt.R - z) / 2f) * K, Quaternion.Identity, Cell.StrutPaint);
        Structure.ClevisEars(beam, m, lt, lt.Gap, new[] { new Vector2(-1.0f * lt.R, -1.2f * lt.R), new Vector2(1.0f * lt.R, -1.2f * lt.R) }, Cell.StrutPaint);

        // ---- Pitch trimmer.
        var body = new Piece { Name = "TrimBody", Pool = Pool.Reference };
        var rod = new Piece { Name = "TrimRod", Pool = Pool.Reference };
        Structure.Telescope(body, rod, lt, g.TrimShort, g.TrimBarrelR, 0.55f * g.TrimBarrelR, Cell.Anodize, valve: false);

        Piece PinPiece(string name, Structure.LugSize l, float gp, Vector3 keeper, float faceR)
        {
            var p = new Piece { Name = name, Pool = Pool.Reference };
            float o = gp / 2f + l.Ear;
            Hardware.Pin(p, new Vector3(0f, -o, 0f), Vector3.UnitY, 2f * o, l.Pin, keeper, faceR);
            return p;
        }
        return new List<Piece>
        {
            pis, beam, body, rod,
            PinPiece("BogiePin", lp, gap, Vector3.UnitZ, g.ForkTop),
            PinPiece("TrimTopPin", lt, lt.Gap, -Vector3.UnitX, g.TrimTop.X - g.PistonR),
            PinPiece("TrimBeamPin", lt, lt.Gap, -Vector3.UnitZ, 1.2f * lt.R),
        };
    }

    /// <summary>The beam pitched by <paramref name="deg"/> (positive: rear axle down).</summary>
    public static Dictionary<string, PiecePose> Pose(BogieSpec s, double deg)
    {
        var g = Plan(s);
        var q = Rot.AboutY((float)(deg * Math.PI / 180));
        Vector3 m = Vector3.Transform(g.TrimBeam, q), top = g.TrimTop;
        Quaternion Toward(Vector3 from, Vector3 to) => Rot.AboutY(MathF.Atan2(-(to.Z - from.Z), to.X - from.X));
        return new Dictionary<string, PiecePose>
        {
            ["BogiePiston"] = PiecePose.At(Vector3.Zero),
            ["BogiePin"] = PiecePose.At(Vector3.Zero),
            ["BogieBeam"] = new PiecePose(Vector3.Zero, q),
            ["TrimBeamPin"] = new PiecePose(m * K, q),
            ["TrimTopPin"] = PiecePose.At(top * K),
            ["TrimBody"] = new PiecePose(top * K, Toward(top, m)),
            ["TrimRod"] = new PiecePose(m * K, Toward(m, top)),
        };
    }
}
