using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// The review model for part 12: a bolted joint (two plates, AN bolt, washer, castle nut, cotter
/// pin) that assembles itself, at any AN size; and, above 3/4 in, a hollow gear pin sliding into a
/// clevis and lug. Pin axis along +Y.
/// </summary>
public static class HardwareShowcase
{
    private const float K = HydraulicSpec.InchF;

    public static float PlateT(float d) => MathF.Max(0.125f, 0.5f * d);

    public static List<Piece> BoltStack(Hardware.AnSize s)
    {
        float t = PlateT(s.D), g = 2f * t, hole = s.D + 0.01f;
        var l = Structure.Lug(s.D) with { Hole = hole };
        var plates = new Piece { Name = "Plates", Pool = Pool.Reference };
        var rect = new[] { new Vector2(-2.2f * s.D - 0.2f, -1.4f * s.D - 0.15f), new Vector2(2.2f * s.D + 0.2f, -1.4f * s.D - 0.15f),
            new Vector2(2.2f * s.D + 0.2f, 1.4f * s.D + 0.15f), new Vector2(-2.2f * s.D - 0.2f, 1.4f * s.D + 0.15f) };
        Structure.Plate(plates, Vector2.Zero, l, 0f, t - 0.004f, rect, Cell.Primer, s.D, hole);
        Structure.Plate(plates, new Vector2(0.4f * s.D, 0f), l, t + 0.004f, g, rect.Select(v => v - new Vector2(0.4f * s.D, 0f)), Cell.StrutPaint, s.D, hole);

        float nutAt = g + s.WasherT, protrude = s.NutH + s.Cotter * 1.5f + 0.08f;
        var bolt = new Piece { Name = "Bolt", Pool = Pool.Reference };
        Hardware.Bolt(bolt, Vector3.Zero, Vector3.UnitY, s, nutAt + protrude);
        var washer = new Piece { Name = "Washer", Pool = Pool.Reference };
        Hardware.Washer(washer, new Vector3(0f, g, 0f), Vector3.UnitY, s);
        var nut = new Piece { Name = "Nut", Pool = Pool.Reference };
        float hole2 = Hardware.CastleNut(nut, new Vector3(0f, nutAt, 0f), Vector3.UnitY, s);
        var cotter = new Piece { Name = "Cotter", Pool = Pool.Reference };
        Hardware.Cotter(cotter, new Vector3(0f, nutAt + hole2, 0f), Vector3.UnitY, Hardware.Basis(Vector3.UnitY).U, s);
        return new List<Piece> { plates, bolt, washer, nut, cotter };
    }

    /// <summary>Assembly fraction 0 (laid out along the axis) to 1 (done up).</summary>
    public static Dictionary<string, PiecePose> BoltPose(Hardware.AnSize s, double assembled)
    {
        float k = 1f - (float)assembled, d = MathF.Max(0.5f, s.D);
        Vector3 Y(float v) => new Vector3(0f, v * k, 0f) * K;
        return new()
        {
            ["Plates"] = PiecePose.At(Vector3.Zero),
            ["Bolt"] = PiecePose.At(Y(-(2f * PlateT(s.D) + 3f * d))),
            ["Washer"] = PiecePose.At(Y(2f * d)),
            ["Nut"] = PiecePose.At(Y(4f * d)),
            ["Cotter"] = PiecePose.At(Y(6.5f * d)),
        };
    }

    public static List<Piece> GearPin(float d)
    {
        var l = Structure.Lug(d);
        var joint = new Piece { Name = "Joint", Pool = Pool.Reference };
        var neck = Structure.Neck(-Vector2.UnitY, 2.2f * l.R, 0.9f * l.R).ToList();
        Structure.ClevisEars(joint, Vector2.Zero, l, l.Gap, neck, Cell.Primer);
        Structure.SingleLug(joint, Vector2.Zero, l, Structure.Neck(Vector2.UnitY, 2.2f * l.R, 0.9f * l.R), Cell.StrutPaint);
        var pin = new Piece { Name = "Pin", Pool = Pool.Reference };
        float outer = l.Gap / 2f + l.Ear;
        Hardware.Pin(pin, new Vector3(0f, -outer, 0f), Vector3.UnitY, 2f * outer, d, -Vector3.UnitZ, 2f * l.R);
        return new List<Piece> { joint, pin };
    }

    /// <summary>
    /// A rod end hanging from a clevis whose ears clamp the ball's faces: the ball turns with the bolt,
    /// the body swings and tilts on it. Pin axis Y, shank down (-Z).
    /// </summary>
    public static List<Piece> RodEndJoint(RodEndSize s, bool male)
    {
        var an = Hardware.Nearest(s.B);
        float ear = MathF.Max(0.19f, 0.55f * s.T), er = s.D / 2f + 0.04f;
        var l = Structure.Lug(s.B) with { Hole = s.B + 0.005f, R = er };
        var joint = new Piece { Name = "Joint", Pool = Pool.Reference };
        var neck = Structure.Neck(Vector2.UnitY, er + 1.4f * s.B + 0.2f, er).ToList();
        foreach (float sy in new[] { -1f, 1f })
        {
            float y0 = sy * s.W / 2f, y1 = sy * (s.W / 2f + ear);
            Structure.Plate(joint, Vector2.Zero, l, MathF.Min(y0, y1), MathF.Max(y0, y1), neck, Cell.Primer);
        }
        Prims.Box(joint, new Vector3(0f, 0f, er + 1.4f * s.B + 0.2f + 0.1f) * K, new Vector3(er, s.W / 2f + ear, 0.1f) * K, Quaternion.Identity, Cell.Primer);
        var pin = new Piece { Name = "Pin", Pool = Pool.Reference };
        Hardware.Pin(pin, new Vector3(0f, -(s.W / 2f + ear), 0f), Vector3.UnitY, s.W + 2f * ear, an.D, -Vector3.UnitZ);
        RodEnd.Ball(pin, Vector3.Zero, Vector3.UnitY, s);
        var body = new Piece { Name = "RodEnd", Pool = Pool.Reference };
        RodEnd.Body(body, Vector3.Zero, Vector3.UnitY, -Vector3.UnitZ, s, male);
        return new List<Piece> { joint, pin, body };
    }

    /// <summary>Swing about the pin by <paramref name="swingDeg"/>, tilt on the ball by <paramref name="tiltDeg"/>.</summary>
    public static Dictionary<string, PiecePose> RodEndPose(double swingDeg, double tiltDeg) => new()
    {
        ["Joint"] = PiecePose.At(Vector3.Zero),
        ["Pin"] = PiecePose.At(Vector3.Zero),
        ["RodEnd"] = new PiecePose(Vector3.Zero, Rot.AboutY((float)(swingDeg * Math.PI / 180)) * Rot.AboutX((float)(tiltDeg * Math.PI / 180))),
    };

    public static Dictionary<string, PiecePose> GearPinPose(float d, double assembled)
    {
        var l = Structure.Lug(d);
        float out_ = (float)(1 - assembled) * (l.Gap + 2f * l.Ear + 1.5f * d);
        return new() { ["Joint"] = PiecePose.At(Vector3.Zero), ["Pin"] = PiecePose.At(new Vector3(0f, -out_, 0f) * K) };
    }
}
