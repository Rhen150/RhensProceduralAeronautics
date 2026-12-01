using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// An aircraft-style retraction actuator, the same bore, rod, stroke and pressure as the Parker 2H
/// (<see cref="HydraulicSpec"/>) so the two compare directly. Not a copy of one part number: aircraft
/// actuator drawings are not published, so this is designed to the published rules (MIL-PRF-5503) and
/// common practice. docs/HYDRAULIC_AIRCRAFT.md derives every dimension. Inches.
/// </summary>
public sealed record AircraftActuatorSpec(
    double Bore = 2.00, double Rod = 1.000, double Stroke = 8.00, double Pressure = 3000,
    // Barrel: 7075-T73 aluminium, anodised; wall from burst (2.5 x operating) hoop stress.
    double BarrelOD = 2.25,
    // Finger-lock housing at the cap end (locks the gear retracted or extended, per installation).
    double LockOD = 2.70, double LockLength = 2.00,
    // Cap-end eye: lug, spherical bearing; eye centre to lock housing.
    double CapEyeToHousing = 1.10, double CapLugWidth = 0.875, double CapEyeOD = 1.75, double CapBall = 1.00, double CapBore = 0.625,
    // Working chamber: stroke + piston + end clearance.
    double PistonLength = 1.00, double EndClearance = 0.25,
    // Gland nut: rod bearing at least the rod's diameter (MIL-PRF-5503 3.7.1).
    double GlandOD = 2.45, double GlandLength = 1.40, double GlandProud = 0.90,
    // Rod end: 5/8-18 thread, jam nut (lock-wired), adjustable eye with spherical bearing.
    double RodThread = 0.625, double ThreadLength = 1.25, double JamAF = 0.9375, double JamH = 0.30,
    double EyeShank = 0.875, double EyeShankLength = 0.90, double RodEyeOD = 1.50, double RodLugWidth = 0.75,
    double RodBall = 0.80, double RodBore = 0.50,
    // Ports: AS5202 -6 bosses (9/16-18), raised off the barrel.
    double BossOD = 0.95, double BossHeight = 0.15, double PortFromGland = 0.80, double PortFromHousing = 0.70,
    // Lock switch (proximity sensor) on the lock housing.
    double SwitchOD = 0.75, double SwitchLength = 1.60)
{
    /// <summary>Chamber length, inside the barrel between the lock housing and the gland.</summary>
    public double Chamber => Stroke + PistonLength + EndClearance;
}

public static class AircraftActuator
{
    private static float In(double inches) => (float)(inches * HydraulicSpec.Inch);

    /// <summary>
    /// Built along +X from the cap eye's centre (x = 0) toward the rod eye, ports up (+Z), both eye
    /// bearings on Y. Only the rod (with its eye) moves: <see cref="Pose"/>.
    /// </summary>
    public static List<Piece> Build(AircraftActuatorSpec s)
    {
        float lockStart = In(s.CapEyeToHousing), lockEnd = lockStart + In(s.LockLength);
        float barrelEnd = lockEnd + In(s.Chamber);
        float glandFace = barrelEnd + In(s.GlandProud);
        float rb = In(s.BarrelOD / 2.0), rl = In(s.LockOD / 2.0), ch = In(0.08);
        var pieces = new List<Piece>();

        // Body: the lock housing (with chamfers) necking down to the barrel, which ends in the
        // gland's thread boss. One lathe, traversed from the cap end's axis round the outside.
        var body = new Piece { Name = "Body", Pool = Pool.Large };
        var prof = new Profile()
            .Hard(Cell.Anodize, (0f, lockStart), (rl - ch, lockStart), (rl, lockStart + ch), (rl, lockEnd - ch), (rl - ch, lockEnd))
            .Hard(Cell.Anodize, (rl - ch, lockEnd), (rb + 0.002f, lockEnd + In(0.25)), (rb, lockEnd + In(0.35)), (rb, barrelEnd - In(0.30)), (rb + In(0.05), barrelEnd - In(0.25)), (rb + In(0.05), barrelEnd))
            .Hard(Cell.DarkMetal, (rb + In(0.05), barrelEnd), (0f, barrelEnd));
        Prims.Lathe(body, prof, Vector3.Zero, Vector3.UnitX, Vector3.UnitZ, 18);
        pieces.Add(body);
        // Cap-end lug and its spherical bearing: a flat lug with a round end on the eye. Its own
        // piece only to keep each mesh inside its pool; it never moves relative to the body.
        var capEye = new Piece { Name = "CapEye", Pool = Pool.Large };
        float lugHalf = In(s.CapLugWidth / 2.0), eyeR = In(s.CapEyeOD / 2.0);
        var lug = new List<Vector2>();
        for (int i = 0; i <= 10; i++)
        {
            float a = MathF.PI / 2f + MathF.PI * i / 10f;
            lug.Add(new Vector2(MathF.Cos(a) * eyeR, MathF.Sin(a) * eyeR));
        }
        lug.Add(new Vector2(lockStart + 0.001f, -eyeR * 0.85f));
        lug.Add(new Vector2(lockStart + 0.001f, eyeR * 0.85f));
        Prims.Prism(capEye, lug, Vector3.Zero, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, -lugHalf, lugHalf, Cell.Anodize);
        Bearing(capEye, Vector3.Zero, In(s.CapBall / 2.0), In(s.CapBore / 2.0), lugHalf);
        pieces.Add(capEye);
        // Port bosses on top: near the gland (rod-side chamber) and near the lock housing (cap side).
        foreach (float x in new[] { barrelEnd - In(s.PortFromGland), lockEnd + In(s.PortFromHousing) })
        {
            Prims.Cylinder(body, new Vector3(x, 0, rb * 0.8f), new Vector3(x, 0, rb + In(s.BossHeight)), In(s.BossOD / 2.0), 12, Cell.Anodize);
            Prims.Cylinder(body, new Vector3(x, 0, rb + In(s.BossHeight)), new Vector3(x, 0, rb + In(s.BossHeight) + 0.0005f), In(0.5625 / 2.0), 8, Cell.Rubber);
        }

        // Gland nut: screwed into the barrel, spanner slots on its face, wiper at the rod.
        var gland = new Piece { Name = "Gland", Pool = Pool.Large };
        float rg = In(s.GlandOD / 2.0);
        var gprof = new Profile()
            .Hard(Cell.Steel, (In(s.Rod / 2.0 + 0.05), barrelEnd), (rg, barrelEnd), (rg, glandFace - In(0.08)), (rg - In(0.08), glandFace), (In(s.Rod / 2.0 + 0.12), glandFace))
            .Hard(Cell.Rubber, (In(s.Rod / 2.0 + 0.12), glandFace), (In(s.Rod / 2.0 + 0.10), glandFace + In(0.10)), (In(s.Rod / 2.0 + 0.005), glandFace + In(0.10)));
        Prims.Lathe(gland, gprof, Vector3.Zero, Vector3.UnitX, Vector3.UnitZ, 18);
        for (int i = 0; i < 4; i++)
        {
            float a = MathF.PI / 4f + MathF.PI / 2f * i;
            Vector3 at = new(glandFace - In(0.05), MathF.Cos(a) * (rg - In(0.12)), MathF.Sin(a) * (rg - In(0.12)));
            Prims.Box(gland, at, new Vector3(In(0.06), In(0.10), In(0.10)), Rot.AboutX(a), Cell.DarkMetal);
        }
        pieces.Add(gland);

        // Rod, retracted: piston at the lock end, chrome rod through the gland, the threaded end with
        // its lock-wired jam nut, then the adjustable rod-end eye and its spherical bearing.
        var rod = new Piece { Name = "Rod", Pool = Pool.Large };
        float piston0 = lockEnd + In(0.10), shoulder = glandFace + In(0.30);
        float threadEnd = shoulder + In(s.ThreadLength);
        Prims.Cylinder(rod, new Vector3(piston0, 0, 0), new Vector3(piston0 + In(s.PistonLength), 0, 0), In(s.Bore / 2.0 - 0.01), 16, Cell.DarkMetal);
        Prims.Cylinder(rod, new Vector3(piston0 + In(s.PistonLength), 0, 0), new Vector3(shoulder, 0, 0), In(s.Rod / 2.0), 16, Cell.Chrome);
        Prims.Cylinder(rod, new Vector3(shoulder, 0, 0), new Vector3(threadEnd, 0, 0), In(s.RodThread / 2.0), 12, Cell.Steel);
        float jam0 = shoulder + In(0.15);
        Prims.Cylinder(rod, new Vector3(jam0, 0, 0), new Vector3(jam0 + In(s.JamH), 0, 0), In(s.JamAF / 2.0) / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
        // Lock wire from the jam nut to the eye's shank.
        float eye0 = jam0 + In(s.JamH) + 0.0005f;
        Prims.Cylinder(rod, new Vector3(jam0 + In(s.JamH * 0.5), In(s.JamAF / 2.0), 0), new Vector3(eye0 + In(0.5), In(s.EyeShank / 2.0), 0), In(0.016), 4, Cell.Chrome);
        // Rod-end eye: shank, lug, bearing.
        float eyeC = eye0 + In(s.EyeShankLength) + In(s.RodEyeOD / 2.0) * 0.85f;
        Prims.Cylinder(rod, new Vector3(eye0, 0, 0), new Vector3(eye0 + In(s.EyeShankLength), 0, 0), In(s.EyeShank / 2.0), 12, Cell.Steel);
        float rlug = In(s.RodLugWidth / 2.0), reye = In(s.RodEyeOD / 2.0);
        var rlugShape = new List<Vector2> { new(eye0 + In(s.EyeShankLength) - 0.001f - eyeC, -reye * 0.7f), new(eye0 + In(s.EyeShankLength) - 0.001f - eyeC, reye * 0.7f) };
        for (int i = 0; i <= 10; i++)
        {
            float a = MathF.PI / 2f - MathF.PI * i / 10f;
            rlugShape.Add(new Vector2(MathF.Cos(a) * reye, MathF.Sin(a) * reye));
        }
        Prims.Prism(rod, rlugShape, new Vector3(eyeC, 0, 0), Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, -rlug, rlug, Cell.Steel);
        Bearing(rod, new Vector3(eyeC, 0, 0), In(s.RodBall / 2.0), In(s.RodBore / 2.0), rlug);
        pieces.Add(rod);

        // Lock switch: a threaded proximity sensor in a boss on the lock housing, jam nut, connector.
        var sw = new Piece { Name = "LockSwitch", Pool = Pool.Large };
        float sx = (lockStart + lockEnd) / 2f;
        Vector3 dir = Vector3.Normalize(new Vector3(0f, 1f, 0.55f));
        Vector3 at0 = new Vector3(sx, 0, 0) + dir * (rl - In(0.05));
        Prims.Cylinder(sw, at0, at0 + dir * In(0.20), In(s.SwitchOD / 2.0 + 0.12), 12, Cell.Anodize);
        Prims.Cylinder(sw, at0 + dir * In(0.20), at0 + dir * In(0.42), In(1.0 / 2.0) / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
        Prims.Cylinder(sw, at0 + dir * In(0.42), at0 + dir * In(s.SwitchLength), In(s.SwitchOD / 2.0), 12, Cell.Steel);
        Prims.Cylinder(sw, at0 + dir * In(s.SwitchLength), at0 + dir * In(s.SwitchLength + 0.55), In(0.62 / 2.0), 12, Cell.DarkMetal);
        pieces.Add(sw);

        // Fittings: an elbow in each boss turning aft along the barrel, with its B-nut and a tube.
        int k = 0;
        foreach (float x in new[] { barrelEnd - In(s.PortFromGland), lockEnd + In(s.PortFromHousing) })
        {
            var fit = new Piece { Name = k++ == 0 ? "FittingRodSide" : "FittingCapSide", Pool = Pool.Large };
            float z0 = rb + In(s.BossHeight);
            Prims.Cylinder(fit, new Vector3(x, 0, z0), new Vector3(x, 0, z0 + In(0.22)), In(0.6875 / 2.0) / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
            Prims.Cylinder(fit, new Vector3(x, 0, z0 + In(0.22)), new Vector3(x, 0, z0 + In(0.62)), In(0.22), 10, Cell.Steel);
            Prims.Cylinder(fit, new Vector3(x + In(0.20), 0, z0 + In(0.45)), new Vector3(x - In(0.30), 0, z0 + In(0.45)), In(0.22), 10, Cell.Steel);
            Prims.Cylinder(fit, new Vector3(x - In(0.30), 0, z0 + In(0.45)), new Vector3(x - In(0.62), 0, z0 + In(0.45)), In(0.6875 / 2.0) / MathF.Cos(MathF.PI / 6f), 6, Cell.Hub);
            Prims.Cylinder(fit, new Vector3(x - In(0.62), 0, z0 + In(0.45)), new Vector3(x - In(1.8), 0, z0 + In(0.45)), In(0.375 / 2.0), 10, Cell.Chrome);
            pieces.Add(fit);
        }
        return pieces;
    }

    /// <summary>A spherical bearing in an eye: the outer race ring and the ball with its bore, on Y.</summary>
    private static void Bearing(Piece p, Vector3 c, float ball, float bore, float halfWidth)
    {
        Prims.Cylinder(p, c - Vector3.UnitY * (halfWidth + 0.0005f), c + Vector3.UnitY * (halfWidth + 0.0005f), ball * 1.12f, 12, Cell.DarkMetal);
        Prims.Cylinder(p, c - Vector3.UnitY * (halfWidth + ball * 0.25f), c + Vector3.UnitY * (halfWidth + ball * 0.25f), ball * 0.82f, 12, Cell.Chrome);
        Prims.Cylinder(p, c - Vector3.UnitY * (halfWidth + ball * 0.26f), c + Vector3.UnitY * (halfWidth + ball * 0.26f), bore, 8, Cell.Rubber);
    }

    public static Dictionary<string, PiecePose> Pose(AircraftActuatorSpec s, IReadOnlyList<Piece> pieces, double extension)
    {
        var poses = new Dictionary<string, PiecePose>();
        foreach (Piece p in pieces) poses[p.Name] = PiecePose.At(Vector3.Zero);
        poses["Rod"] = PiecePose.At(new Vector3(In(s.Stroke * Math.Clamp(extension, 0.0, 1.0)), 0, 0));
        return poses;
    }

    /// <summary>Pin-to-pin length retracted, inches.</summary>
    public static double RetractedLength(AircraftActuatorSpec s) =>
        s.CapEyeToHousing + s.LockLength + s.Chamber + s.GlandProud + 0.30 + 0.15 + s.JamH + s.EyeShankLength + s.RodEyeOD / 2.0 * 0.85;
}
