namespace ProcAeroParts.Geometry;

/// <summary>
/// Section shapes in chord units: x runs 0 at the leading edge to 1 at the trailing edge, z is up.
/// Every section is a closed ring ordered upper surface first (leading edge to trailing edge), then
/// the lower surface back, so rings of one kind loft point to point.
/// </summary>
public static class Airfoil
{
    /// <summary>
    /// A NACA four-digit mean line: the greatest camber over chord (the first digit over 100) and
    /// where along the chord it sits (the second digit over 10). The default is no camber.
    /// The sections here put the thickness straight above and below the mean line, where the NACA
    /// report lays it off square to the line; at 9% camber the two differ by under 0.7% of chord
    /// at the nose and by nothing a player sees, and every ring keeps its x stations, so plain,
    /// cove and moving sections still loft point to point.
    /// </summary>
    public readonly record struct Camber(double Max, double Pos)
    {
        public bool None => Max <= 0.0;

        /// <summary>The mean line's height over chord at a chord share.</summary>
        public double Z(double x)
        {
            if (None) return 0.0;
            x = Math.Clamp(x, 0.0, 1.0);
            double p = Math.Clamp(Pos, 0.05, 0.95);
            return x < p
                ? Max / (p * p) * (2.0 * p * x - x * x)
                : Max / ((1.0 - p) * (1.0 - p)) * (1.0 - 2.0 * p + 2.0 * p * x - x * x);
        }

        /// <summary>The mean line's slope at a chord share.</summary>
        public double Slope(double x)
        {
            if (None) return 0.0;
            x = Math.Clamp(x, 0.0, 1.0);
            double p = Math.Clamp(Pos, 0.05, 0.95);
            return x < p ? 2.0 * Max / (p * p) * (p - x) : 2.0 * Max / ((1.0 - p) * (1.0 - p)) * (p - x);
        }

        /// <summary>
        /// What thin-airfoil theory gives for the mean line: the angle of zero lift (radians, negative
        /// for positive camber) and the pitching moment coefficient about the quarter chord (negative
        /// is nose down). NACA 2412: -2.08 deg and -0.053.
        /// </summary>
        public (double ZeroLiftRad, double MomentQuarterChord) ThinAirfoil()
        {
            if (None) return (0.0, 0.0);
            const int n = 4000;
            double a0 = 0.0, a1 = 0.0, a2 = 0.0;
            for (int i = 0; i < n; i++)
            {
                double th = Math.PI * (i + 0.5) / n;
                double slope = Slope((1.0 - Math.Cos(th)) / 2.0);
                a0 += slope;
                a1 += slope * Math.Cos(th);
                a2 += slope * Math.Cos(2.0 * th);
            }
            a0 /= n; a1 *= 2.0 / n; a2 *= 2.0 / n;
            // alpha_L0 = -(1/pi) Int slope (cos th - 1) d th = a0 - a1/2;  cm_c/4 = pi/4 (A2 - A1).
            return (a0 - a1 / 2.0, Math.PI / 4.0 * (a2 - a1));
        }
    }

    /// <summary>Half-thickness over chord, NACA four-digit with a closed trailing edge.</summary>
    public static double HalfThickness(double x, double t)
    {
        x = Math.Clamp(x, 0.0, 1.0);
        return 5.0 * t * (0.2969 * Math.Sqrt(x) - 0.1260 * x - 0.3516 * x * x + 0.2843 * x * x * x - 0.1036 * x * x * x * x);
    }

    private static double Cosine(double a, double b, int i, int n) =>
        a + (b - a) * (1.0 - Math.Cos(Math.PI * i / n)) / 2.0;

    /// <summary>A whole NACA four-digit section: 2 x <paramref name="s"/> points.</summary>
    public static (double X, double Z)[] Full(double t, int s, Camber cam = default)
    {
        var ring = new List<(double, double)>(2 * s);
        for (int i = 0; i <= s; i++)
        {
            double x = Cosine(0.0, 1.0, i, s);
            ring.Add((x, cam.Z(x) + HalfThickness(x, t)));
        }
        for (int i = s - 1; i >= 1; i--)
        {
            double x = Cosine(0.0, 1.0, i, s);
            ring.Add((x, cam.Z(x) - HalfThickness(x, t)));
        }
        return ring.ToArray();
    }

    /// <summary>The hinge geometry at a chord share: where the hinge sits, the moving nose's radius and the cove's.</summary>
    public readonly record struct Hinge(double X, double NoseRadius, double CoveRadius, double Z = 0.0);

    /// <summary>The hinge sits on the mean line, so the moving nose and its cove stay round on a cambered section.</summary>
    public static Hinge HingeAt(double chordShare, double t, Camber cam = default)
    {
        double x = 1.0 - chordShare;
        double r = HalfThickness(x, t);
        double gap = Math.Max(0.004, 0.15 * r);
        return new Hinge(x, r, r + gap, cam.Z(x));
    }

    /// <summary>
    /// The fixed part of a section in front of a built-in surface: the airfoil up to the cove, then a
    /// concave arc round the hinge, so the moving surface's round nose turns inside it with a
    /// constant gap. Points: 2 x <paramref name="s"/> + 1 + <paramref name="arc"/>.
    /// </summary>
    public static (double X, double Z)[] FixedWithCove(double t, Hinge h, int s, int arc, Camber cam = default)
    {
        double r = h.NoseRadius, big = h.CoveRadius;
        double a = Math.Asin(Math.Min(r / big, 0.999));
        double xu = h.X - big * Math.Cos(a);
        var ring = new List<(double, double)>();
        for (int i = 0; i <= s; i++)
        {
            double x = Cosine(0.0, xu, i, s);
            // The last point meets the cove's arc, which is round about the hinge.
            ring.Add((x, i == s ? h.Z + Math.Max(HalfThickness(x, t), r) : cam.Z(x) + HalfThickness(x, t)));
        }
        for (int k = 1; k <= arc; k++)
        {
            double phi = Math.PI - a + 2.0 * a * k / (arc + 1);
            ring.Add((h.X + big * Math.Cos(phi), h.Z + big * Math.Sin(phi)));
        }
        for (int i = s; i >= 1; i--)
        {
            double x = Cosine(0.0, xu, i, s);
            ring.Add((x, i == s ? h.Z - Math.Max(HalfThickness(x, t), r) : cam.Z(x) - HalfThickness(x, t)));
        }
        return ring.ToArray();
    }

    /// <summary>
    /// A moving surface's section, aft of the hinge: a round nose centred on the hinge, then the
    /// airfoil to the trailing edge. Upper surface first, like every ring. Points:
    /// <paramref name="nose"/> + 2 x <paramref name="s"/>.
    /// </summary>
    public static (double X, double Z)[] Moving(double t, Hinge h, int s, int nose, Camber cam = default)
    {
        double r = h.NoseRadius;
        var ring = new List<(double, double)>();
        // Nose: from the top of the hinge round the front to the bottom.
        var noseArc = new List<(double, double)>();
        for (int k = 0; k <= nose; k++)
        {
            double phi = Math.PI / 2.0 + Math.PI * k / nose;
            noseArc.Add((h.X + r * Math.Cos(phi), h.Z + r * Math.Sin(phi)));
        }
        // The ring starts at the nose's front point and runs over the top, so it reads
        // upper-then-lower like the others: front to top, upper surface to the trailing edge,
        // lower surface back, bottom of the nose to the front.
        int mid = nose / 2;
        for (int k = mid; k >= 0; k--) ring.Add(noseArc[k]);
        for (int i = 1; i <= s; i++)
        {
            double x = Cosine(h.X, 1.0, i, s);
            ring.Add((x, i == s ? 0.0 : cam.Z(x) + HalfThickness(x, t)));
        }
        for (int i = s - 1; i >= 1; i--)
        {
            double x = Cosine(h.X, 1.0, i, s);
            ring.Add((x, cam.Z(x) - HalfThickness(x, t)));
        }
        for (int k = nose; k > mid; k--) ring.Add(noseArc[k]);
        return ring.ToArray();
    }
}
