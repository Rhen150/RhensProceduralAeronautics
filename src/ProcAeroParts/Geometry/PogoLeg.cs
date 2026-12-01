using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// A folding pogo leg for landers (SPEC 3.4, 7.3). Part frame, matching KSA's stock lander leg: the
/// craft's long axis is +X (KSA builds craft standing up), so "down" toward the ground is -X; the
/// mount sits on the side wall at the origin with the wall's outward normal along -Z. Deployed, the
/// leg points down and leans out by the splay angle. Folding swings it out and up about a hinge
/// standing just off the wall, until it lies along the wall pointing up.
/// Length runs from the hinge to the bottom of the foot, extended.
/// </summary>
public sealed record PogoLegShape(
    double Length = 2.4,
    double StrutDiameter = 0.12,
    double FootDiameter = 0.5,
    double TravelShare = 0.15,
    double SplayDeg = 20.0,
    double FoldDeg = 150.0,
    bool Mirrored = false)
{
    public PogoLegShape Clamped()
    {
        double splay = Math.Clamp(SplayDeg, 0.0, 45.0);
        return this with
        {
            Length = Math.Clamp(Length, 0.3, 8.0),
            StrutDiameter = Math.Clamp(StrutDiameter, 0.03, 0.6),
            FootDiameter = Math.Clamp(FootDiameter, 0.1, 2.0),
            TravelShare = Math.Clamp(TravelShare, 0.05, 0.5),
            SplayDeg = splay,
            // Never past lying along the wall.
            FoldDeg = Math.Clamp(FoldDeg, 0.0, 180.0 - splay),
        };
    }

    public float StrutRadius => (float)(StrutDiameter / 2.0);
    public float HingeDepth => 1.3f * StrutRadius + 0.02f;
    public Vector3 Hinge => new(0f, 0f, -HingeDepth);
    /// <summary>The pad's radius, never smaller than the ball joint it sits on allows.</summary>
    public float FootRadius => MathF.Max((float)(FootDiameter / 2.0), 3.0f * BallRadius);

    public float BallRadius => 1.15f * 0.72f * StrutRadius;
    public float FootHeight => MathF.Max(0.18f * FootRadius, 0.6f * StrutRadius);
    public float Travel => (float)Math.Min(TravelShare * Length, 0.35 * Length);
    public float UpperLength => 0.55f * (float)Length;

    /// <summary>The ball joint's centre, along the leg from the hinge (local -X), extended.</summary>
    public float BallDistance => (float)Length - FootHeight;
}

public static class PogoLeg
{
    public const int StrutSegments = 14, FootSegments = 14;

    public static List<Piece> Build(PogoLegShape shape)
    {
        PogoLegShape s = shape.Clamped();
        float rs = s.StrutRadius, rl = 0.72f * rs;
        Vector3 h = s.Hinge;
        Vector3 down = -Vector3.UnitX;

        // Mount: two cheeks from the wall out to the hinge pin, and the pin across them (along Y).
        var mount = new Piece { Name = "Mount", Pool = Pool.Small };
        Prims.Cylinder(mount, h - Vector3.UnitY * 1.9f * rs, h + Vector3.UnitY * 1.9f * rs, 0.45f * rs, 10, Cell.DarkMetal);
        foreach (float side in new[] { -1f, 1f })
            Prims.Box(mount, new Vector3(0f, side * 1.75f * rs, h.Z / 2f), new Vector3(1.1f * rs, 0.15f * rs, -h.Z / 2f + 0.5f * rs),
                Quaternion.Identity, Cell.DarkMetal);

        // Upper strut: from the hinge knuckle down; the leg's frame is unsplayed (along -X) at rest.
        var upper = new Piece { Name = "Upper", Pool = Pool.Small, Origin = h };
        Prims.Cylinder(upper, h + down * (-0.6f * rs), h + down * s.UpperLength, rs, StrutSegments, Cell.StrutPaint);

        // Lower strut: slides inside, its top kept inside the upper at full compression.
        var lower = new Piece { Name = "Lower", Pool = Pool.Small, Origin = h };
        float lowerTop = MathF.Max(s.UpperLength - s.Travel - 0.1f * (float)s.Length, 1.2f * rs);
        Prims.Cylinder(lower, h + down * lowerTop, h + down * (s.BallDistance - 0.5f * rl), rl, StrutSegments, Cell.Chrome);

        // Foot: a ball joint on a dished pad, about the leg's axis. Profile height runs along -X from
        // the ball's centre (so +profile height = toward the ground).
        var foot = new Piece { Name = "Foot", Pool = Pool.Medium, Origin = h + down * s.BallDistance };
        float rb = s.BallRadius, R = s.FootRadius, fh = s.FootHeight;
        // Traversed bottom-of-axis round the outside to the top, with "bottom" = the ball's top (toward the leg).
        var prof = new Profile()
            .Smooth(Cell.DarkMetal, (0f, -rb), (0.5f * rb, -0.87f * rb), (0.87f * rb, -0.5f * rb), (rb, 0f), (0.87f * rb, 0.5f * rb))
            .Hard(Cell.FootPad, (0.87f * rb, 0.5f * rb), (0.35f * R, 0.45f * fh), (0.95f * R, 0.75f * fh), (R, fh), (0f, fh));
        Prims.Lathe(foot, prof, Vector3.Zero, down, Vector3.UnitZ, FootSegments);

        var pieces = new List<Piece> { mount, upper, lower, foot };
        foreach (Piece p in pieces) if (p.Name != "Foot") p.Translate(-p.Origin);
        if (s.Mirrored)
            foreach (Piece p in pieces) p.Transform(Matrix4x4.CreateScale(1f, -1f, 1f));
        return pieces;
    }

    /// <summary>
    /// The pieces' places. <paramref name="fold"/> runs 0 (deployed) to 1 (stowed); compression
    /// pushes the lower strut and foot up the leg, m. Deployed, the foot pad turns back by the splay
    /// (up to 30 degrees) so it sits flat; folding, it turns with the leg.
    /// </summary>
    public static Dictionary<string, PiecePose> Pose(PogoLegShape shape, IReadOnlyList<Piece> pieces, double fold = 0.0, double compression = 0.0)
    {
        PogoLegShape s = shape.Clamped();
        float f = (float)Math.Clamp(fold, 0.0, 1.0);
        float angle = (float)(s.SplayDeg + f * s.FoldDeg) * Rot.Deg;
        Quaternion leg = Rot.AboutY(-angle);
        float level = (float)Math.Min(s.SplayDeg, 30.0) * Rot.Deg * (1f - MathF.Min(1f, 3f * f));
        Vector3 h = s.Hinge;
        Vector3 up = new(Math.Clamp((float)compression, 0f, s.Travel), 0f, 0f);
        var poses = new Dictionary<string, PiecePose>();
        foreach (Piece p in pieces)
        {
            Vector3 o = s.Mirrored ? p.Origin * new Vector3(1f, -1f, 1f) : p.Origin;
            PiecePose pose = p.Name switch
            {
                "Mount" => PiecePose.At(o),
                "Upper" => new PiecePose(h + Vector3.Transform(o - h, leg), leg),
                "Lower" => new PiecePose(h + Vector3.Transform(o - h + up, leg), leg),
                _ => new PiecePose(h + Vector3.Transform(o - h + up, leg), Quaternion.Concatenate(Rot.AboutY(level), leg)),
            };
            poses[p.Name] = s.Mirrored ? WheelGear.MirrorY(pose) : pose;
        }
        return poses;
    }
}
