using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// A half-wing panel and its optional built-in control surface (SPEC 3.1, 5.2). Part frame, as in
/// LTAK: span along +Y from the root at y = 0, chord along X with the leading edge toward +X and
/// the root chord centred on the origin, thickness along Z. Dihedral turns the panel about X at the
/// root; the Mirrored bit reflects it through Z (SPEC 5.1).
/// </summary>
public sealed record WingPanelShape(
    double Span = 6.0,
    double RootChord = 2.5,
    double TipShare = 0.48,
    double SweepDeg = 10.0,
    double Thickness = 0.12,
    double TwistDeg = 0.0,
    double DihedralDeg = 0.0,
    bool Mirrored = false,
    double SurfaceInner = 0.0,
    double SurfaceOuter = 0.0,
    double SurfaceChordShare = 0.25,
    double SurfaceMaxDeflectionDeg = 25.0,
    double Camber = 0.0,
    double CamberPos = 0.4)
{
    /// <summary>NACA four-digit camber: the first digit over 100, and the second over 10 (owner, 2026-11-23: a choice of NACA airfoil, one per wing part).</summary>
    public const double MaxCamber = 0.09, MinCamberPos = 0.1, MaxCamberPos = 0.8;

    public Airfoil.Camber MeanLine => new(Camber, CamberPos);

    /// <summary>The section's NACA name, "2412"; a thickness on a half percent reads "2412.5".</summary>
    public string Naca
    {
        get
        {
            int m = (int)Math.Round(Camber * 100.0), p = m == 0 ? 0 : (int)Math.Round(CamberPos * 10.0);
            double t = Math.Round(Thickness * 200.0) / 2.0;
            return FormattableString.Invariant($"{m}{p}{(int)t:00}{(t % 1.0 != 0.0 ? ".5" : "")}");
        }
    }

    /// <summary>This shape with the section of a NACA four-digit name ("2412", "0012", "4415"), or null if it is not one.</summary>
    public WingPanelShape? WithNaca(string code)
    {
        code = code.Trim();
        if (code.StartsWith("NACA", StringComparison.OrdinalIgnoreCase)) code = code[4..].Trim();
        if (code.Length < 4 || !char.IsDigit(code[0]) || !char.IsDigit(code[1])) return null;
        if (!double.TryParse(code[2..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double t)) return null;
        int m = code[0] - '0', p = code[1] - '0';
        return (this with { Camber = m / 100.0, CamberPos = m == 0 ? 0.4 : p / 10.0, Thickness = t / 100.0 }).Clamped();
    }

    public const double MinSpan = 0.5, MaxSpan = 60.0;
    public const double MinChord = 0.2, MaxChord = 30.0;
    public const double MinTipShare = 0.02, MaxTipShare = 1.0;
    public const double MinSweepDeg = -30.0, MaxSweepDeg = 70.0;
    public const double MinThickness = 0.04, MaxThickness = 0.24;
    public const double MinTwistDeg = -15.0, MaxTwistDeg = 15.0;
    public const double MinDihedralDeg = -20.0, MaxDihedralDeg = 20.0;
    public const double MinSurfaceShare = 0.10, MaxSurfaceShare = 0.45;
    public const double MaxSurfaceDeflectionDeg = 37.5;

    /// <summary>The narrowest built-in surface, as a share of span.</summary>
    public const double MinSurfaceSpanShare = 0.05;

    public bool HasSurface => SurfaceOuter - SurfaceInner >= MinSurfaceSpanShare;

    public double TipChord => RootChord * TipShare;

    public WingPanelShape Clamped()
    {
        double inner = Math.Clamp(SurfaceInner, 0.0, 1.0), outer = Math.Clamp(SurfaceOuter, 0.0, 1.0);
        if (outer < inner) (inner, outer) = (outer, inner);
        return this with
        {
            Span = Math.Clamp(Span, MinSpan, MaxSpan),
            RootChord = Math.Clamp(RootChord, MinChord, MaxChord),
            TipShare = Math.Clamp(TipShare, MinTipShare, MaxTipShare),
            SweepDeg = Math.Clamp(SweepDeg, MinSweepDeg, MaxSweepDeg),
            Thickness = Math.Clamp(Thickness, MinThickness, MaxThickness),
            TwistDeg = Math.Clamp(TwistDeg, MinTwistDeg, MaxTwistDeg),
            DihedralDeg = Math.Clamp(DihedralDeg, MinDihedralDeg, MaxDihedralDeg),
            SurfaceInner = inner,
            SurfaceOuter = outer,
            SurfaceChordShare = Math.Clamp(SurfaceChordShare, MinSurfaceShare, MaxSurfaceShare),
            SurfaceMaxDeflectionDeg = Math.Clamp(SurfaceMaxDeflectionDeg, 0.0, MaxSurfaceDeflectionDeg),
            Camber = Math.Clamp(Camber, 0.0, MaxCamber),
            CamberPos = Math.Clamp(CamberPos, MinCamberPos, MaxCamberPos),
        };
    }

    /// <summary>Chord at a span share.</summary>
    public double ChordAt(double eta) => RootChord + (TipChord - RootChord) * eta;

    /// <summary>Leading edge x at a span share (before twist and dihedral).</summary>
    public double LeadingEdgeAt(double eta) => RootChord / 2.0 - eta * Span * Math.Tan(SweepDeg * Math.PI / 180.0);

    /// <summary>
    /// A section point (chord units, x from the leading edge) placed at a span share, in the panel
    /// frame before dihedral and mirroring: twisted nose-down about its quarter chord by
    /// TwistDeg x eta.
    /// </summary>
    public Vector3 Place(double eta, double xc, double zc)
    {
        double c = ChordAt(eta), le = LeadingEdgeAt(eta);
        double x = le - xc * c, z = zc * c;
        double th = TwistDeg * eta * Math.PI / 180.0;
        double xq = le - 0.25 * c, dx = x - xq;
        return new Vector3((float)(xq + dx * Math.Cos(th) + z * Math.Sin(th)), (float)(eta * Span),
            (float)(-dx * Math.Sin(th) + z * Math.Cos(th)));
    }

    /// <summary>Dihedral, then the mirror: the map from the plain panel frame to the part frame.</summary>
    public Matrix4x4 Finish()
    {
        Matrix4x4 m = Matrix4x4.CreateRotationX((float)(DihedralDeg * Math.PI / 180.0));
        if (Mirrored) m *= Matrix4x4.CreateScale(1f, 1f, -1f);
        return m;
    }
}

public static class WingPanel
{
    public const int FullPoints = 20;
    public const int CovePoints = 14, CoveArc = 7;
    public const int MovingPoints = 10, MovingNose = 8;

    /// <summary>Spanwise gap either side of a built-in surface, m.</summary>
    public static double SideGap(WingPanelShape s) => Math.Min(0.02, 0.01 * s.Span);

    /// <summary>The panel, and its built-in surface when it has one.</summary>
    public static List<Piece> Build(WingPanelShape shape)
    {
        WingPanelShape s = shape.Clamped();
        var panel = new Piece { Name = "Panel", Pool = Pool.Large };
        var pieces = new List<Piece> { panel };

        Vector3[] Ring((double X, double Z)[] section, double eta)
        {
            var ring = new Vector3[section.Length];
            for (int i = 0; i < section.Length; i++) ring[i] = s.Place(eta, section[i].X, section[i].Z);
            return ring;
        }

        Airfoil.Camber cam = s.MeanLine;
        var full = Airfoil.Full(s.Thickness, FullPoints, cam);
        double half = Math.Max(s.Thickness / 2.0 + s.Camber, 1e-6);

        // One run of the panel between two span shares, unwrapped onto the wing's sheet (WingSkin):
        // the chart folds about the leading edge, the cove and the end faces go to the edge strip.
        void Run((double X, double Z)[] section, double eta0, double eta1, int trailing, int coveEnd)
        {
            int n = section.Length;
            var etas = new[] { eta0, eta1 };
            // The chart's run, as WingSkin.Skin walks it: trailing edge, over the top, leading edge, back underneath.
            var run = new List<int>();
            for (int j = trailing; j >= 0; j--) run.Add(j);
            for (int j = n - 1; j > coveEnd; j--) run.Add(j);
            run.Add(coveEnd);
            int arcLen = coveEnd - trailing;
            WingSkin.Skin(panel, Ring(section, eta0), Ring(section, eta1), trailing, coveEnd,
                (k, t) => WingSkin.Panel(etas[k], section[run[t]].X, t <= trailing),
                (k, t) => WingSkin.Edge(etas[k], arcLen > 0 ? (double)t / arcLen : 0.0),
                (k, j) => WingSkin.Edge(section[j].X, 0.5 - 0.5 * Math.Clamp((section[j].Z - cam.Z(section[j].X)) / half, -1.0, 1.0)));
        }

        if (!s.HasSurface)
        {
            Run(full, 0.0, 1.0, FullPoints, FullPoints);
        }
        else
        {
            var hinge = Airfoil.HingeAt(s.SurfaceChordShare, s.Thickness, cam);
            var cove = Airfoil.FixedWithCove(s.Thickness, hinge, CovePoints, CoveArc, cam);
            if (s.SurfaceInner > 0.0) Run(full, 0.0, s.SurfaceInner, FullPoints, FullPoints);
            Run(cove, s.SurfaceInner, s.SurfaceOuter, CovePoints, CovePoints + CoveArc + 1);
            if (s.SurfaceOuter < 1.0) Run(full, s.SurfaceOuter, 1.0, FullPoints, FullPoints);

            // The moving surface, a side gap in from each end of its slot. Its chart is its own: along
            // its own span, and from its nose's front to the trailing edge.
            double gap = SideGap(s) / s.Span;
            double e0 = s.SurfaceInner + gap, e1 = s.SurfaceOuter - gap;
            var flap = new Piece { Name = "Surface", Pool = Pool.Medium };
            var moving = Airfoil.Moving(s.Thickness, hinge, MovingPoints, MovingNose, cam);
            int te = MovingNose / 2 + MovingPoints, m = moving.Length;
            double front = hinge.X - hinge.NoseRadius, chord = Math.Max(1.0 - front, 1e-6);
            var frun = new List<int>();
            for (int j = te; j >= 0; j--) frun.Add(j);
            for (int j = m - 1; j > te; j--) frun.Add(j);
            frun.Add(te);
            WingSkin.Skin(flap, Ring(moving, e0), Ring(moving, e1), te, te,
                (k, t) => WingSkin.Surface(k, (moving[frun[t]].X - front) / chord, t <= te),
                (k, t) => WingSkin.Edge(k, 0.5),
                (k, j) => WingSkin.Edge((moving[j].X - front) / chord, 0.5 - 0.5 * Math.Clamp((moving[j].Z - hinge.Z) / half, -1.0, 1.0)));
            Vector3 h0 = s.Place(e0, hinge.X, hinge.Z), h1 = s.Place(e1, hinge.X, hinge.Z);
            flap.Translate(-h0);
            flap.Origin = h0;
            flap.HingeAxis = Vector3.Normalize(h1 - h0);
            pieces.Add(flap);
        }

        Matrix4x4 finish = s.Finish();
        foreach (Piece p in pieces) p.Transform(finish);
        return pieces;
    }

    /// <summary>
    /// The pieces' places with the built-in surface turned by <paramref name="deflectionDeg"/>,
    /// positive trailing edge down, clamped to its limit. A mirrored panel turns the other way about
    /// its reflected axis, so "trailing edge down" means the same on both sides.
    /// </summary>
    public static Dictionary<string, PiecePose> Pose(WingPanelShape shape, IReadOnlyList<Piece> pieces, double deflectionDeg)
    {
        WingPanelShape s = shape.Clamped();
        var poses = new Dictionary<string, PiecePose>();
        foreach (Piece p in pieces)
        {
            if (p.Name != "Surface" || p.HingeAxis is not { } axis)
            {
                poses[p.Name] = PiecePose.At(p.Origin);
                continue;
            }
            double d = Math.Clamp(deflectionDeg, -s.SurfaceMaxDeflectionDeg, s.SurfaceMaxDeflectionDeg) * Math.PI / 180.0;
            float angle = (float)(s.Mirrored ? d : -d);
            poses[p.Name] = new PiecePose(p.Origin, Rot.About(axis, angle));
        }
        return poses;
    }
}
