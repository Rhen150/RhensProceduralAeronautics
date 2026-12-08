using System.Numerics;

namespace ProcAeroParts.Ksa;

/// <summary>
/// An air intake and the duct that carries its air back to a jet engine: the procedural part
/// "ProcAeroParts_Duct". The shape a player sets in the editor (DuctPanelUi).
///
/// The part's frame is the engine's: +X forward, +Z up, metres. The duct starts at the origin, on the
/// engine's front face, and runs forward to its intake.
/// </summary>
/// <param name="Length">How far ahead of the engine's face the intake's back end is, m.</param>
/// <param name="Side">How far to the side of the engine's axis the intake sits, m. A pair sit this far either side.</param>
/// <param name="Up">How far above the engine's axis (below, if negative), m.</param>
/// <param name="RollDeg">How far the intake is turned about its own axis, degrees. A pair turn opposite ways.</param>
/// <param name="Size">The engine it feeds: 0 a 0.5 m one, 1 a 1 m one, 2 a 2 m one, 3 a 3 m one (added with the 3 m engines, 2026-11-25; the craft file had room for it).</param>
/// <param name="Intake">0 pitot, 1 shock cone, 2 ramp, 3 chin.</param>
/// <param name="Twin">Two intakes, one each side (mirrored left and right), each carrying half the air.</param>
/// <param name="Joined">For more than one: how much of the length they run as one pipe before they part, 0 to 1.</param>
/// <param name="Symmetry">
/// The other ways of having more than one intake (Rhen, 2026-11-25: "it should also allow for mirror on
/// the XY plane or radial symetry optionally"). 0: as Twin says, one intake or a left and right pair.
/// 1: a pair mirrored top and bottom. 2, 3, 4: that many, turned evenly round the engine's axis. Side and
/// Up place the first; the others follow from it. Five or more would not fit a duct's vertex slot
/// (DuctBuilder.MaxVertices). A craft file from before this has 0 here, and reads as it did.
/// </param>
/// <param name="IntakeSize">
/// How big each intake is (Rhen, 2026-12-04: "make it so the air intakes adapt to the size of the engine with
/// the loft ... if it is a 1m engine with a 2m intake it will expand the loft over that distance"). 0: matched to
/// the engine, as before: one intake the engine's size, or each of n intakes 1/sqrt(n) of it, so that together
/// they have the engine's face. 1 to 4: each intake that size, 0.5, 1, 2 or 3 m across at its outlet, whatever the
/// engine; the duct's loft widens or narrows from the engine's face to it over its length. A craft file from
/// before this has 0 here, and reads as it did.
/// </param>
public sealed record DuctShape(double Length = 3.0, double Side = 0.0, double Up = 0.0, double RollDeg = 0.0, int Size = 1, int Intake = 0,
    bool Twin = false, double Joined = 0.0, int Symmetry = 0, int IntakeSize = 0)
{
    public const int MirrorTopBottom = 1, MaxRadial = 4;

    /// <summary>
    /// The shape whose mesh is this one's mirror image in Y (left for right): the first intake on the other side,
    /// rolled the other way. What a duct's mirror twin wears (DuctParts.Mirrored). A pair either side is its own
    /// image and stays as it is: its first duct always leaves the engine's face from the +Y half, so with the sign
    /// of Side changed the two ducts would cross.
    /// </summary>
    public DuctShape MirrorImage() => Symmetry == 0 && Twin ? this : this with { Side = -Side, RollDeg = -RollDeg };

    /// <summary>How many intakes, each with its own duct.</summary>
    public int Count => Symmetry == 0 ? (Twin ? 2 : 1) : Symmetry == MirrorTopBottom ? 2 : Symmetry;

    /// <summary>How far the first intake stands off the plane or the axis the others are copied about, m: a pair or a ring need room there.</summary>
    public double Spread => Symmetry == 0 ? Math.Abs(Side) : Symmetry == MirrorTopBottom ? Math.Abs(Up) : Math.Sqrt(Side * Side + Up * Up);

    public const double MinLength = 0.4, MaxLength = 20.0, MaxOffset = 5.0;
    public static readonly string[] IntakeKinds = { "pitot", "cone", "ramp", "chin" };
    public static readonly double[] EngineDiameters = { 0.5, 1.0, 2.0, 3.0 };

    public double EngineRadius => EngineDiameters[Math.Clamp(Size, 0, 3)] / 2.0;

    /// <summary>Each intake's outlet across, m: the size chosen, or, matched, the share of the engine's face that is its own.</summary>
    public double IntakeDiameter => IntakeSize >= 1 ? EngineDiameters[Math.Clamp(IntakeSize - 1, 0, 3)] : 2.0 * EngineRadius / Math.Sqrt(Count);

    /// <summary>The intakes' outlets together, m2: the engine's face when matched.</summary>
    public double IntakeArea => Count * Math.PI * IntakeDiameter * IntakeDiameter / 4.0;
    public string Kind => IntakeKinds[Math.Clamp(Intake, 0, 3)];

    public DuctShape Clamped() => this with
    {
        Length = Math.Clamp(Length, MinLength, MaxLength), Side = Math.Clamp(Side, -MaxOffset, MaxOffset), Up = Math.Clamp(Up, -MaxOffset, MaxOffset),
        RollDeg = Math.Clamp(RollDeg, -180.0, 180.0), Size = Math.Clamp(Size, 0, 3), Intake = Math.Clamp(Intake, 0, 3), Joined = Math.Clamp(Joined, 0.0, 1.0),
        Symmetry = Math.Clamp(Symmetry, 0, MaxRadial), Twin = Twin && Symmetry <= 0,      // one way of saying each arrangement
        IntakeSize = Math.Clamp(IntakeSize, 0, 4),
    };
}

/// <summary>
/// Packs a DuctShape into a part's Scale, as the wing's shape is (Geometry/WingCodec.cs, which has
/// the reasons): each axis stays within 1% of 1, so the part draws at its true size, and an integer
/// rides in the fraction in units of 1e-12, 33 bits an axis. The save hook that lets a wing's Scale
/// through the game's four-decimal rounding (WingSaveHook) passes any number in that band, so it
/// serves this too. 54 of the 99 bits are used. A part at Scale exactly 1 reads as the default shape.
/// New fields go on the end, where an older craft file has zeros: Symmetry was added so (2026-11-25).
/// </summary>
public static class DuctCodec
{
    public const int Version = 1;
    private const double Unit = 1e-12;
    private const int BitsPerAxis = 33;

    private readonly record struct Field(double Min, double Step, int Bits)
    {
        public ulong Max => (1UL << Bits) - 1;
        public ulong Pack(double v) => Math.Min(Max, (ulong)Math.Max(0.0, Math.Round((v - Min) / Step)));
        public double Unpack(ulong k) => Min + k * Step;
    }

    private static readonly Field
        FVersion = new(0, 1, 2), FLength = new(DuctShape.MinLength, 0.02, 10), FSide = new(-5.1, 0.01, 10), FUp = new(-5.1, 0.01, 10),
        FRoll = new(-180, 1, 9), FSize = new(0, 1, 2), FIntake = new(0, 1, 2), FTwin = new(0, 1, 1), FJoined = new(0, 0.05, 5), FSymmetry = new(0, 1, 3),
        FIntakeSize = new(0, 1, 3);

    public static (double X, double Y, double Z) Encode(DuctShape shape)
    {
        DuctShape s = shape.Clamped();
        UInt128 bits = 0;
        int at = 0;
        void Put(Field f, double v) { bits |= (UInt128)f.Pack(v) << at; at += f.Bits; }
        Put(FVersion, Version); Put(FLength, s.Length); Put(FSide, s.Side); Put(FUp, s.Up); Put(FRoll, s.RollDeg);
        Put(FSize, s.Size); Put(FIntake, s.Intake); Put(FTwin, s.Twin ? 1 : 0); Put(FJoined, s.Joined); Put(FSymmetry, s.Symmetry); Put(FIntakeSize, s.IntakeSize);
        ulong mask = (1UL << BitsPerAxis) - 1;
        return (1.0 + (ulong)(bits & mask) * Unit, 1.0 + (ulong)((bits >> BitsPerAxis) & mask) * Unit, 1.0 + (ulong)((bits >> (2 * BitsPerAxis)) & mask) * Unit);
    }

    /// <summary>The shape a Scale carries, or the default for a part never shaped, or one whose Scale a save without the mod rounded away.</summary>
    public static (DuctShape Shape, bool Shaped) Decode(double x, double y, double z)
    {
        static UInt128 Axis(double v) => (UInt128)(ulong)Math.Max(0.0, Math.Round((v - 1.0) / Unit));
        static bool Coarse(double v) => Math.Abs(v * 1e4 - Math.Round(v * 1e4)) < 1e-6;
        if (Coarse(x) && Coarse(y) && Coarse(z)) return (new DuctShape(), false);
        UInt128 bits = Axis(x) | Axis(y) << BitsPerAxis | Axis(z) << (2 * BitsPerAxis);
        int at = 0;
        double Get(Field f) { ulong k = (ulong)(bits >> at) & f.Max; at += f.Bits; return f.Unpack(k); }
        if ((int)Get(FVersion) != Version) return (new DuctShape(), false);
        var s = new DuctShape(Length: Get(FLength), Side: Get(FSide), Up: Get(FUp), RollDeg: Get(FRoll), Size: (int)Get(FSize), Intake: (int)Get(FIntake),
            Twin: Get(FTwin) != 0.0, Joined: Get(FJoined), Symmetry: (int)Get(FSymmetry), IntakeSize: (int)Get(FIntakeSize));
        return (s.Clamped(), true);
    }

    /// <summary>The shape as it will come back from a craft file: every value on its step.</summary>
    public static DuctShape Snap(DuctShape s)
    {
        var (x, y, z) = Encode(s);
        return Decode(x, y, z).Shape;
    }
}

/// <summary>A triangle mesh as the game's vertex buffers take it. One winding: the slot upload writes both.</summary>
public sealed class DuctMesh
{
    public readonly List<Vector3> Positions = new(), Normals = new();
    public readonly List<Vector2> Uvs = new();
    public readonly List<int> Indices = new();
    public Vector3 Min = new(float.MaxValue), Max = new(float.MinValue);
    /// <summary>For the panel: the duct's smallest and largest section, as shares of the engine end's.</summary>
    public double AreaMin = 1.0, AreaMax = 1.0;
}

/// <summary>An intake's own mesh at its 1 m outlet, as blender/export_jet_engine.py wrote it (jet_intakes.json).</summary>
public sealed record IntakeMesh(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices);

/// <summary>
/// Builds a duct and its intake, or a pair of them. The loft is blender/build_jet_engine.py's duct(),
/// line for line, so the part in the game is the shape Rhen approved in Blender:
///
///   - the path is a cubic from the engine's face to the intake's back end, both ends square to X;
///   - the section blends, point by point, from the engine's circle to the intake's own back-end
///     outline (read from the intake's mesh at export, so a hand-edited intake is followed), and
///     turns about the path by the roll, all of it by the intake end;
///   - more than one duct leave the engine as equal slices of its face, walls between them, and may
///     run joined as one pipe before they part; each feeds an intake 1/sqrt(their number) the size, or
///     the size the player chose (DuctShape.IntakeSize), the loft widening or narrowing to it;
///     The first is built and the others are copies of it, mirrored or turned about the engine's axis
///     (DuctShape.Symmetry);
///   - an inside skin at Wall of the outside, so the engine's face shows down the duct.
///
/// Everything is worked in the engine's own numbers (its casing 0.5 in radius) and scaled at the end.
/// The duct has no chart of its own on the intakes' texture sheet: every point of its outside takes
/// one plain painted spot of that sheet, and its inside one dark spot.
/// </summary>
public static class DuctBuilder
{
    public const int Points = 28, Stations = 26;
    public const double Wall = 0.93, Casing = 0.5;
    public static readonly double TwinRadius = Casing / Math.Sqrt(2.0);
    /// <summary>What one duct's vertex slot holds (tools/gen_duct_assets.py, CAPACITY). Four chin intakes and their ducts are 8072.</summary>
    public const int MaxVertices = 8192;
    /// <summary>And its indices: twelve a vertex. Each triangle is written twice, once each way round.</summary>
    public const int MaxIndices = 12 * MaxVertices;

    private static (double Y, double Z)[] Circle(double r)
    {
        var pts = new (double, double)[Points];
        for (int k = 0; k < Points; k++)
        {
            double a = Math.Tau * k / Points;
            pts[k] = (r * Math.Cos(a), r * Math.Sin(a));
        }
        return pts;
    }

    /// <summary>
    /// One of `count` equal slices of the engine's face, for one of that many ducts: its outline about
    /// its own middle, at the same angles as a circle's points, and that middle's offset from the axis.
    /// The slice's middle line points `turn` round from +Y.
    /// </summary>
    private static ((double Y, double Z)[] Points, (double Y, double Z) Offset) Slice(double radius, int count, double turn)
    {
        double half = Math.PI / count;
        double mid = 2.0 * radius * Math.Sin(half) / (3.0 * half);       // a slice's centre of area: 4R/3pi for a half
        var pts = new (double, double)[Points];
        for (int k = 0; k < Points; k++)
        {
            double world = Math.Tau * k / Points, a = world - turn, b = mid * Math.Cos(a);
            double t = -b + Math.Sqrt(b * b - mid * mid + radius * radius);          // out to the casing
            double over = Math.Sin(a - half), under = Math.Sin(a + half);            // or to one of the slice's two walls first
            if (over > 1e-9) t = Math.Min(t, mid * Math.Sin(half) / over);
            if (under < -1e-9) t = Math.Min(t, -mid * Math.Sin(half) / under);
            pts[k] = (t * Math.Cos(world), t * Math.Sin(world));
        }
        return (pts, (mid * Math.Cos(turn), mid * Math.Sin(turn)));
    }

    /// <summary>
    /// How the first duct is copied to make the others: each a turn about X (radians) and whether it is
    /// mirrored first (in Y). And which way the first one's slice of the engine's face points.
    /// </summary>
    private static ((double Turn, bool Mirror)[] Copies, double SliceTurn) Arrangement(DuctShape s)
    {
        if (s.Symmetry == DuctShape.MirrorTopBottom)          // mirrored in Z, which is mirrored in Y and turned half round
            return (new[] { (0.0, false), (Math.PI, true) }, s.Up >= 0.0 ? Math.PI / 2 : -Math.PI / 2);
        if (s.Symmetry >= 2)
        {
            var copies = new (double, bool)[s.Symmetry];
            for (int i = 0; i < copies.Length; i++) copies[i] = (Math.Tau * i / copies.Length, false);
            return (copies, Math.Abs(s.Side) + Math.Abs(s.Up) > 1e-9 ? Math.Atan2(s.Up, s.Side) : 0.0);
        }
        return (s.Twin ? new[] { (0.0, false), (0.0, true) } : new[] { (0.0, false) }, 0.0);
    }

    private static double Area((double Y, double Z)[] p)
    {
        double sum = 0.0;
        for (int i = 0; i < p.Length; i++) { var a = p[i]; var b = p[(i + 1) % p.Length]; sum += a.Y * b.Z - b.Y * a.Z; }
        return 0.5 * Math.Abs(sum);
    }

    private static double Smooth(double t) => t * t * (3.0 - 2.0 * t);

    /// <param name="outline">The intake's back-end outline at an outlet radius of 0.5, Points of them, at the same angles as a circle's.</param>
    /// <param name="intake">The intake's own mesh at its 1 m outlet, or null to build the duct alone.</param>
    /// <param name="paint">A plain painted spot of the intakes' sheet for the duct's outside: u, v, and the radius of the patch round it that is as plain.</param>
    /// <param name="dark">The same for its inside.</param>
    public static DuctMesh Build(DuctShape shape, (double Y, double Z)[] outline, IntakeMesh? intake, Vector3 paint, Vector3 dark)
    {
        DuctShape s = shape.Clamped();
        double k = s.EngineRadius / Casing;                  // metres per engine unit
        double length = s.Length / k, side = s.Side / k, up = s.Up / k;
        int count = s.Count;
        var (copies, sliceTurn) = Arrangement(s);
        double r = Casing * s.IntakeDiameter / (2.0 * s.EngineRadius);     // each intake's outlet radius, in engine units
        var end = new (double Y, double Z)[Points];
        for (int i = 0; i < Points; i++) end[i] = (outline[i].Y * r / Casing, outline[i].Z * r / Casing);
        var mesh = new DuctMesh();

        // ---- the first duct and its intake, by themselves
        var pos = new List<Vector3>();
        var uvs = new List<Vector2>();
        var normalSum = new List<Vector3>();
        var tris = new List<int>();
        {
            (double Y, double Z)[] start;
            Vector3 p0;
            if (count > 1) { var (pts, off) = Slice(Casing, count, sliceTurn); start = pts; p0 = new Vector3(0f, (float)off.Y, (float)off.Z); }
            else { start = Circle(Casing); p0 = Vector3.Zero; }
            Vector3 p1 = new((float)length, (float)side, (float)up);
            double roll = s.RollDeg * Math.PI / 180.0;
            float lead = (float)Math.Max(0.0, Math.Min(count > 1 ? s.Joined * length : 0.0, 0.6 * (p1.X - p0.X)));
            Vector3 q0 = p0 + new Vector3(lead, 0f, 0f);
            float reach = Math.Max(0.5f, p1.X - q0.X);
            Vector3 m0 = new(0.9f * reach, 0f, 0f), m1 = m0;
            var outer = new List<int>();          // each ring's first vertex
            var inner = new List<int>();
            // The duct is spread over a small plain patch of the sheet, along its length one way and
            // round it the other (there and back, so the seam joins): KSA's shader builds its
            // normal-map frame from how the coordinates change across the screen, and with every
            // point on one coordinate the duct came out speckled black.
            int Ring(Vector3 c, Vector3 right, Vector3 upv, (double Y, double Z)[] pts, double scale, bool inside, double along)
            {
                int at = pos.Count;
                Vector3 spot = inside ? dark : paint;
                for (int j = 0; j < pts.Length; j++)
                {
                    var (y, z) = pts[j];
                    pos.Add(c + right * (float)(y * scale) + upv * (float)(z * scale));
                    float round = 2f * Math.Abs(2f * j / pts.Length - 1f) - 1f;
                    uvs.Add(new Vector2(spot.X + 0.7f * spot.Z * (float)(2.0 * along - 1.0), spot.Y + 0.7f * spot.Z * round));
                    normalSum.Add(Vector3.Zero);
                }
                return at;
            }
            if (lead > 1e-6f)
            {
                outer.Add(Ring(p0, Vector3.UnitY, Vector3.UnitZ, start, 1.0, false, 0.0));
                inner.Add(Ring(p0, Vector3.UnitY, Vector3.UnitZ, start, Wall, true, 0.0));
            }
            Vector3 endC = p1, endT = Vector3.UnitX, endR = Vector3.UnitY, endU = Vector3.UnitZ;
            for (int i = 0; i < Stations; i++)
            {
                float t = i / (float)(Stations - 1), t2 = t * t, t3 = t2 * t;
                Vector3 c = (2 * t3 - 3 * t2 + 1) * q0 + (t3 - 2 * t2 + t) * m0 + (-2 * t3 + 3 * t2) * p1 + (t3 - t2) * m1;
                Vector3 d = (6 * t2 - 6 * t) * q0 + (3 * t2 - 4 * t + 1) * m0 + (-6 * t2 + 6 * t) * p1 + (3 * t2 - 2 * t) * m1;
                Vector3 tan = Vector3.Normalize(d);
                Vector3 right = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, tan));
                Vector3 upv = Vector3.Normalize(Vector3.Cross(tan, right));
                double sm = Smooth(t), a = roll * sm;
                Vector3 r2 = right * (float)Math.Cos(a) + upv * (float)Math.Sin(a), u2 = -right * (float)Math.Sin(a) + upv * (float)Math.Cos(a);
                var mixed = new (double Y, double Z)[Points];
                for (int j = 0; j < Points; j++) mixed[j] = (start[j].Y + (end[j].Y - start[j].Y) * sm, start[j].Z + (end[j].Z - start[j].Z) * sm);
                double share = Area(mixed) / Area(start);
                mesh.AreaMin = i == 0 ? share : Math.Min(mesh.AreaMin, share);
                mesh.AreaMax = i == 0 ? share : Math.Max(mesh.AreaMax, share);
                double along = 0.04 + 0.96 * t;
                outer.Add(Ring(c, r2, u2, mixed, 1.0, false, along));
                if (i % 2 == 0 || i == Stations - 1) inner.Add(Ring(c, r2, u2, mixed, Wall, true, along));
                (endC, endT, endR, endU) = (c, tan, r2, u2);
            }
            foreach (var (rings, turn) in new[] { (outer, false), (inner, true) })
                for (int i = 0; i + 1 < rings.Count; i++)
                    for (int j = 0; j < Points; j++)
                    {
                        int a = rings[i] + j, b = rings[i] + (j + 1) % Points, c = rings[i + 1] + (j + 1) % Points, d = rings[i + 1] + j;
                        if (turn) (b, d) = (d, b);
                        foreach (var (x, y, z) in new[] { (a, b, c), (a, c, d) })
                        {
                            tris.Add(x); tris.Add(y); tris.Add(z);
                            Vector3 n = Vector3.Cross(pos[y] - pos[x], pos[z] - pos[x]);
                            normalSum[x] += n; normalSum[y] += n; normalSum[z] += n;
                        }
                    }
            // the intake, seated on the duct's end: its own X along the path
            if (intake is not null)
            {
                float size = (float)(r / Casing);
                int at = pos.Count;
                Vector3 To(Vector3 v) => endT * v.X + endR * v.Y + endU * v.Z;
                for (int i = 0; i < intake.Positions.Length; i++)
                {
                    pos.Add(endC + To(intake.Positions[i] * size));
                    uvs.Add(intake.Uvs[i]);
                    normalSum.Add(To(intake.Normals[i]));
                }
                for (int i = 0; i < intake.Indices.Length; i++) tris.Add(at + intake.Indices[i]);
            }
        }

        // ---- every duct: the first, mirrored or turned about the engine's axis. A mirrored copy's
        // triangles are wound the other way, so its faces still look outward; its normals mirror as its
        // points do (the two sign changes, of the mirror and of the winding, cancel).
        var summed = new List<Vector3>();
        foreach (var (turn, mirror) in copies)
        {
            float cs = (float)Math.Cos(turn), sn = (float)Math.Sin(turn), my = mirror ? -1f : 1f;
            Vector3 Place(Vector3 v) { float y = v.Y * my; return new Vector3(v.X, y * cs - v.Z * sn, y * sn + v.Z * cs); }
            int at = mesh.Positions.Count;
            for (int i = 0; i < pos.Count; i++)
            {
                mesh.Positions.Add(Place(pos[i]));
                mesh.Uvs.Add(uvs[i]);
                summed.Add(Place(normalSum[i]));
            }
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                mesh.Indices.Add(at + tris[i]);
                mesh.Indices.Add(at + tris[i + (mirror ? 2 : 1)]);
                mesh.Indices.Add(at + tris[i + (mirror ? 1 : 2)]);
            }
        }
        normalSum = summed;
        float metres = (float)k;
        for (int i = 0; i < mesh.Positions.Count; i++)
        {
            mesh.Positions[i] *= metres;
            mesh.Min = Vector3.Min(mesh.Min, mesh.Positions[i]);
            mesh.Max = Vector3.Max(mesh.Max, mesh.Positions[i]);
            Vector3 n = normalSum[i];
            mesh.Normals.Add(n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : Vector3.UnitZ);
        }
        return mesh;
    }
}
