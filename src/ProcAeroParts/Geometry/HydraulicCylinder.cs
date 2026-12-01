using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// A real hydraulic cylinder rebuilt from its catalogue: Parker Series 2H heavy-duty tie-rod cylinder,
/// cap fixed clevis mount (Style BB, NFPA MP1), rod end Style 4 (small male). Dimensions are the
/// catalogue's, in inches (Parker catalogue HY08-1314-2/NA, pages 12-13 and 22); docs/HYDRAULIC_2H.md
/// lists each with its source and marks the few that are inferred. Defaults are the 2.00" bore,
/// standard 1.000" rod; Stroke is free.
/// </summary>
public sealed record HydraulicSpec(
    double Bore = 2.00, double Rod = 1.000, double Stroke = 8.00,
    // Square head and cap, their lengths, envelope and port spacing (add stroke to LB and P).
    double E = 3.00, double G = 1.75, double J = 1.50, double LB = 5.25, double P = 2.88, double Y = 2.38,
    // Rod end Style 4.
    double W = 0.75, double F = 0.63, double WF = 1.38, double B = 1.499, double KK = 0.75, double A = 1.13,
    double D = 0.88, double NA = 0.94, double V = 0.25,
    // Tie rods: square spacing, thread, protrusion past the nuts' faces.
    double R = 2.05, double DD = 0.50, double K = 0.57,
    // Cap fixed clevis.
    double CB = 1.25, double CD = 0.751, double CW = 0.63, double L = 1.25, double LR = 1.00, double MR = 0.94,
    double XC = 7.25, double ZC = 8.00,
    // Not in the catalogue: inferred (docs/HYDRAULIC_2H.md says how).
    double TubeOD = 2.375, double PortThread = 0.875, double SpotFace = 1.38, double NutAF = 0.75, double NutH = 0.44)
{
    public const double Inch = 0.0254;
    public const float InchF = 0.0254f;
}

public static class HydraulicCylinder
{
    private static float In(double inches) => (float)(inches * HydraulicSpec.Inch);

    /// <summary>
    /// The pieces, built along +X from the clevis pin's centre (x = 0) toward the rod end, ports up
    /// (+Z), pin along Y. The rod is posed by <see cref="Pose"/>.
    /// </summary>
    public static List<Piece> Build(HydraulicSpec s)
    {
        float half = In(s.E / 2.0), ch = In(0.10);
        float capBack = In(s.L), capFront = In(s.L + s.J);
        float headFront = In(s.L + s.LB + s.Stroke), headBack = headFront - In(s.G);
        float pilotEnd = headFront + In(s.F);
        // Ports on top: the head's sits Y - WF behind the head face; the cap's is P + stroke behind it.
        float headPort = headFront - In(s.Y - s.WF), capPort = headPort - In(s.P + s.Stroke);
        var pieces = new List<Piece>();

        // Cap: square block with chamfered edges, its port, a cushion-adjust plug, and the clevis.
        var cap = new Piece { Name = "Cap", Pool = Pool.Large };
        Prims.Prism(cap, Chamfered(half, ch), Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, capBack, capFront, Cell.StrutPaint);
        Port(cap, capPort, half, s);
        Plug(cap, (capBack + capFront) / 2f, half, s);
        // Clevis ears: from the cap's back face round the pin; the ear ends ZC - XC past the pin.
        float ear = In(s.ZC - s.XC), earHalfH = In(s.MR);
        var earShape = new List<Vector2>();
        for (int i = 0; i <= 8; i++)
        {
            float a = MathF.PI / 2f + MathF.PI * i / 8f;
            earShape.Add(new Vector2(MathF.Cos(a) * ear, MathF.Sin(a) * earHalfH));
        }
        earShape.Add(new Vector2(capBack + 0.001f, -earHalfH));
        earShape.Add(new Vector2(capBack + 0.001f, earHalfH));
        float slot = In(s.CB / 2.0), cheek = In(s.CW);
        foreach (float side in new[] { -1f, 1f })
        {
            float y0 = side * slot, y1 = side * (slot + cheek);
            Prims.Prism(cap, earShape, Vector3.Zero, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, MathF.Min(y0, y1), MathF.Max(y0, y1), Cell.DarkMetal);
        }
        pieces.Add(cap);

        // Tube between the cap and the head.
        var tube = new Piece { Name = "Tube", Pool = Pool.Small };
        Prims.Cylinder(tube, new Vector3(capFront - 0.002f, 0, 0), new Vector3(headBack + 0.002f, 0, 0), In(s.TubeOD / 2.0), 20, Cell.StrutPaint, Cell.DarkMetal);
        pieces.Add(tube);

        // Head: block, port, plug, the gland's pilot boss (B diameter, F proud) and the rod wiper.
        var head = new Piece { Name = "Head", Pool = Pool.Large };
        Prims.Prism(head, Chamfered(half, ch), Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, headBack, headFront, Cell.StrutPaint);
        Port(head, headPort, half, s);
        Plug(head, (headBack + headFront) / 2f, half, s);
        Prims.Cylinder(head, new Vector3(headFront - 0.001f, 0, 0), new Vector3(pilotEnd - In(0.10), 0, 0), In(s.B / 2.0), 20, Cell.DarkMetal);
        Prims.Cylinder(head, new Vector3(pilotEnd - In(0.10), 0, 0), new Vector3(pilotEnd, 0, 0), In(s.Rod / 2.0 + 0.09), 16, Cell.Rubber);
        pieces.Add(head);

        // Tie rods, cap face to head face and K past each, with a hex nut on each end.
        var rods = new Piece { Name = "TieRods", Pool = Pool.Large };
        float rr = In(s.R / 2.0), proud = In(s.K), nutH = In(s.NutH), nutR = In(s.NutAF / 2.0) / MathF.Cos(MathF.PI / 6f);
        foreach (var (y, z) in new[] { (rr, rr), (-rr, rr), (rr, -rr), (-rr, -rr) })
        {
            Prims.Cylinder(rods, new Vector3(capBack - proud, y, z), new Vector3(headFront + proud, y, z), In(s.DD / 2.0), 8, Cell.StrutPaint);
            Prims.Cylinder(rods, new Vector3(capBack - nutH, y, z), new Vector3(capBack, y, z), nutR, 6, Cell.DarkMetal);
            Prims.Cylinder(rods, new Vector3(headFront, y, z), new Vector3(headFront + nutH, y, z), nutR, 6, Cell.DarkMetal);
        }
        pieces.Add(rods);

        // Rod: from inside the head out to the rod-end shoulder (WF past the head face, retracted),
        // wrench flats V back from the shoulder, then the KK stud, A long, with a chamfered tip.
        var rod = new Piece { Name = "Rod", Pool = Pool.Large };
        float shoulder = headFront + In(s.WF);
        float flatLen = In(0.50), flatEnd = shoulder - In(s.V);
        // The rod runs back through the tube to the piston, which sits at the cap end when retracted,
        // so at full stroke it is still in the head. The piston itself is hidden in the tube.
        float pistonFace = capFront + In(0.10);
        Prims.Cylinder(rod, new Vector3(pistonFace, 0, 0), new Vector3(pistonFace + In(0.9), 0, 0), In(s.Bore / 2.0 - 0.01), 16, Cell.DarkMetal);
        Prims.Cylinder(rod, new Vector3(pistonFace + In(0.9), 0, 0), new Vector3(flatEnd - flatLen, 0, 0), In(s.Rod / 2.0), 16, Cell.Chrome);
        Prims.Prism(rod, Flatted(In(s.Rod / 2.0), In(s.D / 2.0)), Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, flatEnd - flatLen, flatEnd, Cell.Chrome);
        Prims.Cylinder(rod, new Vector3(flatEnd, 0, 0), new Vector3(shoulder, 0, 0), In(s.NA / 2.0), 16, Cell.Chrome);
        Prims.Cylinder(rod, new Vector3(shoulder, 0, 0), new Vector3(shoulder + In(s.A) - In(0.06), 0, 0), In(s.KK / 2.0), 12, Cell.DarkMetal);
        Prims.Cylinder(rod, new Vector3(shoulder + In(s.A) - In(0.06), 0, 0), new Vector3(shoulder + In(s.A), 0, 0), In(s.KK / 2.0 - 0.06), 12, Cell.DarkMetal);
        pieces.Add(rod);

        // Clevis pin through the ears, with a head and a retaining collar.
        var pin = new Piece { Name = "Pin", Pool = Pool.Medium };
        float pinHalf = slot + cheek + In(0.12);
        Prims.Cylinder(pin, new Vector3(0, -pinHalf, 0), new Vector3(0, pinHalf, 0), In(s.CD / 2.0), 12, Cell.Chrome);
        Prims.Cylinder(pin, new Vector3(0, pinHalf - In(0.12), 0), new Vector3(0, pinHalf + In(0.08), 0), In(s.CD / 2.0 + 0.12), 12, Cell.DarkMetal);
        pieces.Add(pin);

        // Fittings: a straight adapter in each port (hex body, tube nut, a stub of tube).
        foreach (var (name, x) in new[] { ("FittingCap", capPort), ("FittingHead", headPort) })
        {
            var fit = new Piece { Name = name, Pool = Pool.Medium };
            float z0 = half;
            Prims.Cylinder(fit, new Vector3(x, 0, z0), new Vector3(x, 0, z0 + In(0.45)), In(1.0 / 2.0) / MathF.Cos(MathF.PI / 6f), 6, Cell.Chrome);
            Prims.Cylinder(fit, new Vector3(x, 0, z0 + In(0.45)), new Vector3(x, 0, z0 + In(0.85)), In(0.875 / 2.0) / MathF.Cos(MathF.PI / 6f), 6, Cell.Hub);
            Prims.Cylinder(fit, new Vector3(x, 0, z0 + In(0.85)), new Vector3(x, 0, z0 + In(1.9)), In(0.5 / 2.0), 10, Cell.Chrome);
            pieces.Add(fit);
        }
        return pieces;
    }

    /// <summary>
    /// The rod's place with the cylinder extended by <paramref name="extension"/> (0 retracted, 1 at
    /// full stroke). Everything else stays put.
    /// </summary>
    public static Dictionary<string, PiecePose> Pose(HydraulicSpec s, IReadOnlyList<Piece> pieces, double extension)
    {
        var poses = new Dictionary<string, PiecePose>();
        foreach (Piece p in pieces) poses[p.Name] = PiecePose.At(Vector3.Zero);
        poses["Rod"] = PiecePose.At(new Vector3(In(s.Stroke * Math.Clamp(extension, 0.0, 1.0)), 0, 0));
        return poses;
    }

    /// <summary>A square of half-width h with its corners chamfered by c, in (u, v).</summary>
    private static List<Vector2> Chamfered(float h, float c) => new()
    {
        new(h, -h + c), new(h, h - c), new(h - c, h), new(-h + c, h),
        new(-h, h - c), new(-h, -h + c), new(-h + c, -h), new(h - c, -h),
    };

    /// <summary>A circle of radius r with two flats a distance 2f apart (wrench flats), in (u, v).</summary>
    private static List<Vector2> Flatted(float r, float f)
    {
        var pts = new List<Vector2>();
        float a0 = MathF.Acos(f / r);
        foreach (float side in new[] { 1f, -1f })
            for (int i = 0; i <= 5; i++)
            {
                float a = (side > 0 ? 0f : MathF.PI) + (-MathF.PI / 2f + a0) + (MathF.PI - 2f * a0) * i / 5f;
                pts.Add(new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r));
            }
        return pts;
    }

    /// <summary>An SAE straight-thread port on the top face: a spot face and the dark threaded bore.</summary>
    private static void Port(Piece p, float x, float half, HydraulicSpec s)
    {
        Prims.Cylinder(p, new Vector3(x, 0, half - 0.0005f), new Vector3(x, 0, half + In(0.03)), In(s.SpotFace / 2.0), 16, Cell.Hub);
        Prims.Cylinder(p, new Vector3(x, 0, half + In(0.03)), new Vector3(x, 0, half + In(0.035)), In(s.PortThread / 2.0), 12, Cell.Rubber);
    }

    /// <summary>A cushion-adjust plug on the side face (+Y): a hex head.</summary>
    private static void Plug(Piece p, float x, float half, HydraulicSpec s)
    {
        Prims.Cylinder(p, new Vector3(x, half - 0.0005f, 0), new Vector3(x, half + In(0.25), 0), In(0.5 / 2.0) / MathF.Cos(MathF.PI / 6f), 6, Cell.Chrome);
    }
}
