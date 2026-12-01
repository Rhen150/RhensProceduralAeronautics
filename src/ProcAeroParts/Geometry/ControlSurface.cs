using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// The separate control surface part (SPEC 3.2): one moving piece on a hinge. The part's origin is
/// on the hinge line at the root; span runs along +Y, the leading edge toward +X, and the hinge
/// line sweeps back by SweepDeg. A trailing-edge surface hinges just behind its round nose, so it
/// sits behind a wing's trailing edge; an all-moving surface (a slab tail, a canard) pivots on a
/// spindle at its quarter chord.
/// </summary>
public sealed record ControlSurfaceShape(
    double Span = 2.0,
    double RootChord = 0.6,
    double TipShare = 0.8,
    double SweepDeg = 0.0,
    double Thickness = 0.10,
    double MaxUpDeg = 25.0,
    double MaxDownDeg = 25.0,
    bool AllMoving = false,
    bool Mirrored = false)
{
    public const double MinSpan = 0.2, MaxSpan = 30.0;
    public const double MinChord = 0.05, MaxChord = 10.0;
    public const double MaxDeflectionDeg = 37.5;

    /// <summary>Hinge position as a share of chord from the leading edge.</summary>
    public double HingeShare => AllMoving ? 0.25 : 0.06;

    public double TipChord => RootChord * TipShare;

    public ControlSurfaceShape Clamped() => this with
    {
        Span = Math.Clamp(Span, MinSpan, MaxSpan),
        RootChord = Math.Clamp(RootChord, MinChord, MaxChord),
        TipShare = Math.Clamp(TipShare, 0.05, 1.0),
        SweepDeg = Math.Clamp(SweepDeg, -45.0, 70.0),
        Thickness = Math.Clamp(Thickness, 0.04, 0.24),
        MaxUpDeg = Math.Clamp(MaxUpDeg, 0.0, MaxDeflectionDeg),
        MaxDownDeg = Math.Clamp(MaxDownDeg, 0.0, MaxDeflectionDeg),
    };

    public double ChordAt(double eta) => RootChord + (TipChord - RootChord) * eta;

    /// <summary>A section point (chord units from the leading edge) at a span share, part frame before mirroring.</summary>
    public Vector3 Place(double eta, double xc, double zc)
    {
        double c = ChordAt(eta), y = eta * Span;
        double hingeX = -y * Math.Tan(SweepDeg * Math.PI / 180.0);
        return new Vector3((float)(hingeX - (xc - HingeShare) * c), (float)y, (float)(zc * c));
    }
}

public static class ControlSurface
{
    public const int FullPoints = 16;
    public const int MovingPoints = 12, MovingNose = 8;

    public static List<Piece> Build(ControlSurfaceShape shape)
    {
        ControlSurfaceShape s = shape.Clamped();
        var surface = new Piece { Name = "Surface", Pool = Pool.Medium };
        Func<Vector3, Vector2> uv = p => Palette.Uv(Cell.SurfacePaint,
            (float)(-p.X / Math.Max(s.RootChord, 1e-6) * 0.5 + 0.3), (float)(p.Y / s.Span));
        (double X, double Z)[] section = s.AllMoving
            ? Airfoil.Full(s.Thickness, FullPoints)
            : Airfoil.Moving(s.Thickness, Airfoil.HingeAt(1.0 - s.HingeShare, s.Thickness), MovingPoints, MovingNose);
        Vector3[] Ring(double eta)
        {
            var ring = new Vector3[section.Length];
            for (int i = 0; i < section.Length; i++) ring[i] = s.Place(eta, section[i].X, section[i].Z);
            return ring;
        }
        Loft.Build(surface, new[] { Ring(0.0), Ring(1.0) }, uv);
        Vector3 tipHinge = s.Place(1.0, s.HingeShare, 0.0);
        surface.Origin = Vector3.Zero;
        surface.HingeAxis = Vector3.Normalize(tipHinge);

        // The fixed piece: a hinge rod along the line, or the spindle an all-moving surface turns on.
        var hinge = new Piece { Name = "Hinge", Pool = Pool.Small };
        float rootHalf = (float)(Airfoil.HalfThickness(s.HingeShare, s.Thickness) * s.RootChord);
        if (s.AllMoving)
        {
            Vector3 axis = Vector3.Normalize(tipHinge);
            float r = MathF.Max(0.25f * rootHalf, 0.01f);
            Prims.Cylinder(hinge, -axis * (float)(0.12 * s.RootChord), axis * (float)(0.15 * s.Span), r, 12, Cell.DarkMetal);
        }
        else
        {
            float r = MathF.Max(0.35f * rootHalf, 0.004f);
            float tipR = MathF.Max(0.35f * (float)(Airfoil.HalfThickness(s.HingeShare, s.Thickness) * s.TipChord), 0.004f);
            Prims.Cylinder(hinge, Vector3.Zero, tipHinge, MathF.Min(r, tipR), 10, Cell.DarkMetal);
        }

        var pieces = new List<Piece> { hinge, surface };
        if (s.Mirrored)
            foreach (Piece p in pieces) p.Transform(Matrix4x4.CreateScale(1f, 1f, -1f));
        return pieces;
    }

    /// <summary>Positive deflection is trailing edge down, clamped to the up and down limits.</summary>
    public static Dictionary<string, PiecePose> Pose(ControlSurfaceShape shape, IReadOnlyList<Piece> pieces, double deflectionDeg)
    {
        ControlSurfaceShape s = shape.Clamped();
        var poses = new Dictionary<string, PiecePose>();
        foreach (Piece p in pieces)
        {
            if (p.Name != "Surface" || p.HingeAxis is not { } axis)
            {
                poses[p.Name] = PiecePose.At(p.Origin);
                continue;
            }
            double d = Math.Clamp(deflectionDeg, -s.MaxUpDeg, s.MaxDownDeg) * Math.PI / 180.0;
            poses[p.Name] = new PiecePose(p.Origin, Rot.About(axis, (float)(s.Mirrored ? d : -d)));
        }
        return poses;
    }

    /// <summary>
    /// A surface sized and placed to sit behind a wing panel's trailing edge between two span
    /// shares (SPEC 7, "snapping"): its shape, and its origin and turn in the wing's part frame.
    /// The surface's root chord is <paramref name="chordShare"/> of the wing's local chord.
    /// </summary>
    public static (ControlSurfaceShape Shape, Vector3 Position, Quaternion Rotation) SnapToTrailingEdge(
        WingPanelShape wing, double eta0, double eta1, double chordShare = 0.3)
    {
        WingPanelShape w = wing.Clamped() with { Mirrored = false };
        Vector3 te0 = w.Place(eta0, 1.0, 0.0), te1 = w.Place(eta1, 1.0, 0.0);
        Vector3 line = te1 - te0;
        double span = Math.Sqrt(line.Y * line.Y + line.Z * line.Z);
        double sweep = Math.Atan2(-line.X, line.Y) * 180.0 / Math.PI;
        double c0 = chordShare * w.ChordAt(eta0), c1 = chordShare * w.ChordAt(eta1);
        var shape = new ControlSurfaceShape(span, c0, c1 / c0, sweep, Math.Min(0.24, w.Thickness * 1.6), Mirrored: wing.Mirrored);
        // The surface's nose sits a hair behind the trailing edge.
        double nose = shape.HingeShare * c0 + Airfoil.HalfThickness(shape.HingeShare, shape.Thickness) * c0;
        Vector3 origin = te0 - new Vector3((float)nose, 0f, 0f);
        Matrix4x4 finish = w.Finish();
        if (wing.Mirrored) finish *= Matrix4x4.CreateScale(1f, 1f, -1f);
        origin = Vector3.Transform(origin, finish);
        Quaternion rot = Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateRotationX((float)(w.DihedralDeg * Math.PI / 180.0)));
        if (wing.Mirrored) rot = new Quaternion(-rot.X, -rot.Y, rot.Z, rot.W);
        return (shape, origin, rot);
    }
}
