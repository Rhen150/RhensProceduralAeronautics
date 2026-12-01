using System.Numerics;

namespace ProcAeroParts.Geometry;

public enum Retract
{
    Fixed,
    Forward,
    Backward,
    SidePlusY,
    SideMinusY,
}

public enum Steering
{
    None,
    Steered,
    Castering,
}

/// <summary>
/// A wheeled landing gear unit (SPEC 3.3, 7.2). Part frame, as LTAK's gear: +X forward (the
/// rolling direction), +Z up into the craft, the mount on the craft's skin at the origin. The leg
/// hangs from a hinge a little below the skin, so a retracted leg folds flat against it.
/// StrutLength runs from that hinge to the axle with the leg fully extended.
/// </summary>
public sealed record WheelGearShape(
    double StrutLength = 1.4,
    double WheelDiameter = 0.6,
    double WheelWidth = 0.18,
    int Wheels = 1,
    double TravelShare = 0.2,
    Retract Retract = Retract.Backward,
    double FoldDeg = 90.0,
    Steering Steering = Steering.None,
    double MaxSteerDeg = 45.0,
    bool Brakes = true,
    bool Mirrored = false)
{
    public WheelGearShape Clamped() => this with
    {
        StrutLength = Math.Clamp(StrutLength, 0.3, 6.0),
        WheelDiameter = Math.Clamp(WheelDiameter, 0.2, 2.0),
        WheelWidth = Math.Clamp(WheelWidth, 0.05, 0.8),
        Wheels = Math.Clamp(Wheels, 1, 2),
        TravelShare = Math.Clamp(TravelShare, 0.05, 0.4),
        FoldDeg = Math.Clamp(FoldDeg, 0.0, 120.0),
        MaxSteerDeg = Math.Clamp(MaxSteerDeg, 0.0, 70.0),
    };

    public float WheelRadius => (float)(WheelDiameter / 2.0);
    public float StrutRadius => (float)Math.Clamp(0.11 * WheelDiameter + 0.012 * StrutLength, 0.02, 0.35);
    public float RodRadius => 0.68f * StrutRadius;
    public float HingeDepth => 1.4f * StrutRadius + 0.02f;
    public Vector3 Hinge => new(0f, 0f, -HingeDepth);
    public Vector3 Axle => Hinge - new Vector3(0f, 0f, (float)StrutLength);

    /// <summary>Wheel centres, part frame, extended.</summary>
    public Vector3[] WheelCentres()
    {
        if (Wheels == 1) return new[] { Axle };
        float y = (float)(WheelWidth / 2.0) + RodRadius + 0.02f * (float)WheelDiameter;
        return new[] { Axle + new Vector3(0f, y, 0f), Axle - new Vector3(0f, y, 0f) };
    }

    /// <summary>Where the sliding rod ends at the bottom: the fork crown over one wheel, the axle for two.</summary>
    public float RodBottomZ => Wheels == 1
        ? Axle.Z + WheelRadius + 0.06f * (float)WheelDiameter + 0.6f * RodRadius
        : Axle.Z;

    /// <summary>Usable travel, m: the set share, cut if the sleeve would get too short.</summary>
    public float Travel
    {
        get
        {
            float want = (float)(TravelShare * StrutLength);
            float room = Hinge.Z - RodBottomZ - 0.08f * (float)StrutLength - 0.04f * (float)StrutLength;
            return MathF.Max(0.0f, MathF.Min(want, 0.7f * room));
        }
    }

    public float SleeveBottomZ => RodBottomZ + Travel + 0.04f * (float)StrutLength;

    public Vector3 HingeAxis => Retract is Retract.SidePlusY or Retract.SideMinusY ? Vector3.UnitX : Vector3.UnitY;
}

public static class WheelGear
{
    public const int StrutSegments = 14, RodSegments = 12, WheelSegments = 18, TrunnionSegments = 10;

    public static List<Piece> Build(WheelGearShape shape)
    {
        WheelGearShape s = shape.Clamped();
        float rs = s.StrutRadius, rr = s.RodRadius, R = s.WheelRadius, W = (float)s.WheelWidth;
        Vector3 h = s.Hinge;

        // Mount: on the skin. A retracting unit hangs its trunnion between two cheeks; a fixed one
        // sits in a round foot plate.
        var mount = new Piece { Name = "Mount", Pool = Pool.Small };
        if (s.Retract == Retract.Fixed)
        {
            Prims.Cylinder(mount, Vector3.Zero, h, 1.9f * rs, 16, Cell.DarkMetal);
        }
        else
        {
            Vector3 ax = s.HingeAxis;
            Vector3 across = Vector3.Cross(Vector3.UnitZ, ax);
            Prims.Cylinder(mount, h - ax * 1.7f * rs, h + ax * 1.7f * rs, 0.75f * rs, TrunnionSegments, Cell.DarkMetal);
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 c = h * 0.5f + ax * side * 1.85f * rs;
                Prims.Box(mount, c, new Vector3(0f, 0f, 0f) + BoxHalf(ax, across, 0.15f * rs, 1.0f * rs, -h.Z * 0.5f + 0.75f * rs),
                    Quaternion.Identity, Cell.DarkMetal);
            }
        }

        // Strut: the outer sleeve, hinge to sleeve bottom.
        var strut = new Piece { Name = "Strut", Pool = Pool.Small, Origin = h };
        Prims.Cylinder(strut, new Vector3(0f, 0f, s.SleeveBottomZ), h + new Vector3(0f, 0f, 0.9f * rs), rs, StrutSegments, Cell.StrutPaint);

        // Rod: the chrome slider, from the bottom up well inside the sleeve.
        var rod = new Piece { Name = "Rod", Pool = Pool.Small, Origin = h };
        float rodTop = MathF.Min(s.SleeveBottomZ + s.Travel + 0.12f * (float)s.StrutLength, h.Z - 0.5f * rs);
        Prims.Cylinder(rod, new Vector3(0f, 0f, s.RodBottomZ), new Vector3(0f, 0f, rodTop), rr, RodSegments, Cell.Chrome);

        // Fork: crown and arms round one wheel, or an axle beam carrying two.
        var fork = new Piece { Name = "Fork", Pool = Pool.Small, Origin = h };
        Vector3 axle = s.Axle;
        if (s.Wheels == 1)
        {
            float armY = W / 2f + 0.035f * (float)s.WheelDiameter + 0.35f * rr;
            float crownZ = s.RodBottomZ;
            Prims.Beam(fork, new Vector3(0f, -armY, crownZ), new Vector3(0f, armY, crownZ), 0.5f * rr, 0.6f * rr, Vector3.UnitX, Cell.DarkMetal);
            foreach (float side in new[] { -1f, 1f })
                Prims.Beam(fork, new Vector3(0f, side * armY, crownZ), axle + new Vector3(0f, side * armY, 0f), 0.6f * rr, 0.3f * rr, Vector3.UnitX, Cell.DarkMetal);
            Prims.Beam(fork, axle - new Vector3(0f, armY + 0.3f * rr, 0f), axle + new Vector3(0f, armY + 0.3f * rr, 0f), 0.25f * rr, 0.25f * rr, Vector3.UnitX, Cell.Chrome);
        }
        else
        {
            float y = MathF.Abs(s.WheelCentres()[0].Y) + W / 2f + 0.02f;
            Prims.Beam(fork, axle - new Vector3(0f, y, 0f), axle + new Vector3(0f, y, 0f), 0.55f * rr, 0.55f * rr, Vector3.UnitX, Cell.DarkMetal);
            Prims.Beam(fork, axle + new Vector3(0f, 0f, -0.2f * rr), new Vector3(0f, 0f, s.RodBottomZ + 1.6f * rr), 0.8f * rr, 0.8f * rr, Vector3.UnitX, Cell.DarkMetal);
        }

        var pieces = new List<Piece> { mount, strut, rod, fork };
        Vector3[] centres = s.WheelCentres();
        for (int i = 0; i < centres.Length; i++)
        {
            var wheel = new Piece { Name = centres.Length == 1 ? "Wheel" : $"Wheel{i + 1}", Pool = Pool.Medium, Origin = centres[i] };
            Prims.Lathe(wheel, WheelProfile(R, W), Vector3.Zero, Vector3.UnitY, Vector3.UnitX, WheelSegments);
            wheel.HingeAxis = Vector3.UnitY;
            pieces.Add(wheel);
        }
        // Meshes relative to their origins.
        foreach (Piece p in pieces) p.Translate(p.Name.StartsWith("Wheel") ? Vector3.Zero : -p.Origin);
        if (s.Mirrored)
            foreach (Piece p in pieces) p.Transform(Matrix4x4.CreateScale(1f, -1f, 1f));
        return pieces;
    }

    private static Vector3 BoxHalf(Vector3 axis, Vector3 across, float alongAxis, float alongAcross, float alongZ) =>
        Abs(axis * alongAxis) + Abs(across * alongAcross) + new Vector3(0f, 0f, alongZ);

    private static Vector3 Abs(Vector3 v) => new(MathF.Abs(v.X), MathF.Abs(v.Y), MathF.Abs(v.Z));

    /// <summary>
    /// A tyre on a hub, about the axle (profile height = along the axle). Hub faces are hard-edged
    /// and grey; the tyre is smooth rubber. Traversed bottom-of-axis, round the outside, to the top.
    /// </summary>
    public static Profile WheelProfile(float r, float w)
    {
        float hw = 0.32f * w, rh = 0.46f * r;
        return new Profile()
            .Hard(Cell.Hub, (0f, -hw), (rh, -hw))
            .Smooth(Cell.Rubber,
                (rh, -hw), (0.7f * r, -0.5f * w), (0.93f * r, -0.44f * w), (r, -0.15f * w),
                (r, 0.15f * w), (0.93f * r, 0.44f * w), (0.7f * r, 0.5f * w), (rh, hw))
            .Hard(Cell.Hub, (rh, hw), (0f, hw));
    }

    /// <summary>
    /// The pieces' places. <paramref name="retract"/> runs 0 (down) to 1 (stowed); compression is
    /// how far the rod is pushed up, m; steer turns the rod, fork and wheels about the leg; spin
    /// turns the wheels on their axles. A mirrored unit swings and steers as the mirror image.
    /// </summary>
    public static Dictionary<string, PiecePose> Pose(WheelGearShape shape, IReadOnlyList<Piece> pieces,
        double retract = 0.0, double compression = 0.0, double steerDeg = 0.0, double spinRad = 0.0)
    {
        WheelGearShape s = shape.Clamped();
        float fold = (float)(Math.Clamp(retract, 0.0, 1.0) * s.FoldDeg) * Rot.Deg;
        Quaternion ret = s.Retract switch
        {
            Retract.Forward => Rot.AboutY(-fold),
            Retract.Backward => Rot.AboutY(fold),
            Retract.SidePlusY => Rot.AboutX(fold),
            Retract.SideMinusY => Rot.AboutX(-fold),
            _ => Quaternion.Identity,
        };
        float steerLimit = s.Steering == Steering.None ? 0f : (float)s.MaxSteerDeg;
        Quaternion steer = Rot.AboutZ(Math.Clamp((float)steerDeg, -steerLimit, steerLimit) * Rot.Deg * (1f - (float)Math.Clamp(retract * 4.0, 0.0, 1.0)));
        float c = Math.Clamp((float)compression, 0f, s.Travel);
        Vector3 h = s.Hinge;
        Vector3 up = new(0f, 0f, c);

        var poses = new Dictionary<string, PiecePose>();
        foreach (Piece p in pieces)
        {
            // Rest origins are stored mirrored; work unmirrored and reflect the answer.
            Vector3 o = s.Mirrored ? p.Origin * new Vector3(1f, -1f, 1f) : p.Origin;
            PiecePose pose = p.Name switch
            {
                "Mount" => PiecePose.At(o),
                "Strut" => new PiecePose(h + Vector3.Transform(o - h, ret), ret),
                "Rod" or "Fork" => new PiecePose(h + Vector3.Transform(Vector3.Transform(o - h, steer) + up, ret),
                    Quaternion.Concatenate(steer, ret)),
                _ => new PiecePose(h + Vector3.Transform(Vector3.Transform(o - h, steer) + up, ret),
                    Quaternion.Concatenate(Quaternion.Concatenate(Rot.AboutY((float)spinRad), steer), ret)),
            };
            poses[p.Name] = s.Mirrored ? MirrorY(pose) : pose;
        }
        return poses;
    }

    /// <summary>A pose reflected through the XZ plane (the mirror image across the craft's centre line).</summary>
    public static PiecePose MirrorY(PiecePose p) =>
        new(p.Position * new Vector3(1f, -1f, 1f), new Quaternion(-p.Rotation.X, p.Rotation.Y, -p.Rotation.Z, p.Rotation.W));
}
