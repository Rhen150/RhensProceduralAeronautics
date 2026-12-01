using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// The four folding gear styles. Each is a real retraction layout with every link pinned at both
/// ends through the whole fold (a test checks the lengths stay fixed), each with its own size class
/// and wheel count, and each housed in its own pod (owner, 2026-11-19).
/// </summary>
public enum GearStyle
{
    /// <summary>Small airliner-type nose gear: swings forward; folding drag brace ahead; actuator behind; steering collar and torque links; two wheels side by side.</summary>
    NoseForward,

    /// <summary>
    /// Large main gear (Tu-154 style): swings aft into a streamwise pod on a folding drag brace; a
    /// four-wheel bogie tips 90 degrees as it folds so it lies along the strut. Was a sideways
    /// fold until the pods came in: a sideways fold needs a pod across the airflow.
    /// </summary>
    BogieAft,

    /// <summary>Medium fighter main gear (P-40, F4U, F6F): swings aft while a knuckle turns the strut 90 degrees so the single wheel lies flat; brace on a non-turning collar.</summary>
    TwistAft,

    /// <summary>Medium turboprop trailing-link gear (ATR, Dash 8): a rigid leg swings forward; two wheels on a trailing arm with its own shock absorber.</summary>
    TrailingLink,
}

/// <summary>How the wheels are arranged. Default means the style's own.</summary>
public enum WheelLayout
{
    Default,
    /// <summary>One wheel on a stub axle beside the strut.</summary>
    Single,
    /// <summary>Two wheels side by side on one axle.</summary>
    Twin,
    /// <summary>Four wheels: a bogie with two axles (big gear only).</summary>
    Bogie4,
    /// <summary>Six wheels: a bogie with three axles (big gear only).</summary>
    Bogie6,
}

/// <summary>
/// A folding landing gear (SPEC 3.3). Part frame as <see cref="WheelGearShape"/>: +X
/// forward, +Z up into the craft, the pod's top on the craft's skin at z = 0. Sizes of 0 mean the
/// style's own (<see cref="StyleSize"/>). StrutLength runs from the hinge to the axle (the bogie
/// pivot on the big gear), extended.
/// </summary>
public sealed record FoldingGearShape(
    GearStyle Style = GearStyle.BogieAft,
    double StrutLength = 0.0,
    double WheelDiameter = 0.0,
    double WheelWidth = 0.0,
    double FoldDeg = 0.0,
    bool Mirrored = false,
    WheelLayout Layout = WheelLayout.Default)
{
    /// <summary>
    /// The layout in use: the set one if the style can carry it, else the style's own. Only the
    /// big gear has a bogie (its tip-to-stow motion needs the long aft fold); the others take one
    /// or two wheels.
    /// </summary>
    public WheelLayout Wheeling
    {
        get
        {
            bool bogieStyle = Style == GearStyle.BogieAft;
            WheelLayout own = Style switch
            {
                GearStyle.TwistAft => WheelLayout.Single,
                GearStyle.BogieAft => WheelLayout.Bogie4,
                _ => WheelLayout.Twin,
            };
            return Layout switch
            {
                WheelLayout.Default => own,
                WheelLayout.Bogie4 or WheelLayout.Bogie6 => bogieStyle ? Layout : WheelLayout.Twin,
                _ => bogieStyle ? own : Layout,
            };
        }
    }

    /// <summary>Each style's own size: strut length, wheel diameter, wheel width, m.</summary>
    public static (double Length, double Diameter, double Width) StyleSize(GearStyle style) => style switch
    {
        GearStyle.NoseForward => (1.1, 0.5, 0.17),
        GearStyle.TwistAft => (1.5, 0.8, 0.22),
        GearStyle.TrailingLink => (1.6, 0.85, 0.26),
        _ => (2.6, 1.15, 0.38),
    };

    public int Wheels => Wheeling switch
    {
        WheelLayout.Single => 1,
        WheelLayout.Bogie4 => 4,
        WheelLayout.Bogie6 => 6,
        _ => 2,
    };

    public FoldingGearShape Clamped()
    {
        var (l, d, w) = StyleSize(Style);
        return this with
        {
            StrutLength = Math.Clamp(StrutLength > 0.0 ? StrutLength : l, 0.5, 6.0),
            WheelDiameter = Math.Clamp(WheelDiameter > 0.0 ? WheelDiameter : d, 0.2, 2.0),
            WheelWidth = Math.Clamp(WheelWidth > 0.0 ? WheelWidth : w, 0.05, 0.8),
            FoldDeg = FoldDeg <= 0.0 ? 0.0 : Math.Clamp(FoldDeg, 60.0, 120.0),
        };
    }

    /// <summary>The fold angle, deg: the set one, or the style's own.</summary>
    public double Fold => FoldDeg > 0.0 ? FoldDeg : Style switch
    {
        GearStyle.NoseForward => 100.0,
        GearStyle.BogieAft => 90.0,
        GearStyle.TwistAft => 90.0,
        _ => 95.0,
    };
}

/// <summary>
/// Builds and poses a <see cref="FoldingGearShape"/>. "Strut frame" means the main fitting's frame
/// with the gear down, origin on the hinge. Every moving body is a turn of it about the hinge.
/// The hinge sits as deep below the skin as the folded mechanism needs, and the pod is sized round
/// everything the gear sweeps above the stowed wheels' underside, so nothing ever pokes out.
/// </summary>
public sealed class FoldingGear
{
    public readonly FoldingGearShape S;
    public readonly float L, R, W, Rs, Rp, Travel, FoldRad, HingeDepth;
    public readonly Vector3 Hinge, HingeAxis, Toward;
    private readonly float _sign;

    // Strut-frame design points (relative to the hinge, gear down, uncompressed).
    public readonly float SleeveBottom, PistonTop, AxleZ;
    public readonly Vector3 BraceOnStrut, ActLug, TorqueUpper, TorqueLower, TorqueOut;
    /// <summary>Wheel centres, strut frame. On the bogie gear: relative to the bogie pivot instead.</summary>
    public readonly Vector3[] WheelCentres;
    public readonly Vector3 BogiePivot;
    public readonly float BogieHalf;

    /// <summary>Distance of each bogie side beam from the strut's axis, m: clear of the sleeve.</summary>
    public float BogieBeamY => 1.4f * Rs;

    // Airframe anchors, relative to the hinge (inside the stowed volume).
    private readonly Vector3 _braceAnchorRel, _actAnchorRel;
    public Vector3 BraceAnchor => Hinge + _braceAnchorRel;
    public Vector3 ActAnchor => Hinge + _actAnchorRel;

    public readonly float Brace1, Brace2, ActBarrel, ActRod, Torque1, Torque2;

    // Trailing link.
    public readonly Vector3 ArmPivot, ShockOnLeg, ShockOnArm;
    public readonly float ShockBarrel, ShockRod, ArmReach;

    public bool Bogie => S.Style == GearStyle.BogieAft;

    /// <summary>Main gear carries brakes; a nose gear does not.</summary>
    public bool HasBrakes => S.Style != GearStyle.NoseForward;

    /// <summary>One wheel, on a stub axle beside the strut (or the trailing arm).</summary>
    public readonly bool Single;

    /// <summary>True when the brace's knee folds up into the pod's roof, false when it folds down
    /// toward the floor: each gear takes whichever needs the smaller stowed volume.</summary>
    public readonly bool KneeUp;

    public FoldingGear(FoldingGearShape shape) : this(shape, Choose(shape)) { }

    /// <summary>
    /// The hinge depth that keeps the folded mechanism under the skin (a probe gear with its hinge on
    /// the skin shows how far the mechanism reaches above it), for the knee direction that gives the
    /// smaller stowed volume.
    /// </summary>
    private static (float Depth, bool KneeUp) Choose(FoldingGearShape shape)
    {
        (float, bool) best = (0f, true);
        float bestSize = float.MaxValue;
        // Only up: a knee folding down lands on the strut. Kept as a loop so another layout
        // could be tried here later.
        foreach (bool up in new[] { true })
        {
            var probe = new FoldingGear(shape, (0f, up));
            float top = float.MinValue;
            foreach (var cloud in probe.Sweep(17)) foreach (Vector3 v in cloud.Points) top = MathF.Max(top, v.Z);
            float depth = top + 0.04f * probe.L + 0.03f;
            var e = new FoldingGear(shape, (depth, up)).Space;
            float size = (e.Top - e.Bottom) * (e.UMax - e.UMin) * e.HalfWidth;
            if (size < bestSize) { bestSize = size; best = (depth, up); }
        }
        return best;
    }

    private FoldingGear(FoldingGearShape shape, (float Depth, bool KneeUp) layout)
    {
        float hingeDepth = layout.Depth;
        KneeUp = layout.KneeUp;
        S = shape.Clamped();
        L = (float)S.StrutLength;
        R = (float)(S.WheelDiameter / 2.0);
        W = (float)S.WheelWidth;
        Rs = MathF.Max(0.03f, 0.045f * L + 0.06f * (float)S.WheelDiameter);
        Rp = 0.72f * Rs;
        Travel = 0.18f * L;
        FoldRad = (float)S.Fold * Rot.Deg;
        HingeDepth = hingeDepth;
        Hinge = new Vector3(0f, 0f, -hingeDepth);

        Toward = S.Style switch
        {
            GearStyle.BogieAft or GearStyle.TwistAft => -Vector3.UnitX,
            _ => Vector3.UnitX,
        };
        HingeAxis = Vector3.UnitY;
        Vector3 swung = Vector3.Transform(-Vector3.UnitZ, Rot.About(HingeAxis, 0.5f));
        _sign = Vector3.Dot(swung, Toward) > 0f ? 1f : -1f;

        SleeveBottom = -0.6f * L;
        PistonTop = SleeveBottom + 0.22f * L;
        AxleZ = -L;

        // The anchor stands well above the hinge: the stowed strut lies along Toward at hinge
        // height, so an anchor on that line would fold the brace into the strut.
        // A fold past 90 degrees tips the stowed strut up toward the anchor, so the anchor rises
        // with it: above the stowed strut's widest collar (1.25 sleeve radii) plus the brace's eye.
        float tilt = MathF.Max(0f, FoldRad - MathF.PI / 2f);
        _braceAnchorRel = Toward * (0.58f * L) + new Vector3(0f, 0f, 0.58f * L * MathF.Tan(tilt) + 0.03f * L + 2.3f * Rs);
        // The lug stands out from the sleeve so the brace's eye never reaches inside it.
        BraceOnStrut = Toward * (1.55f * Rs) + new Vector3(0f, 0f, -0.46f * L);
        _actAnchorRel = -Toward * (0.32f * L) + new Vector3(0f, 0f, 0.12f * L);
        float lever = MathF.Min(1.6f * Rs, 0.1f * L);
        ActLug = -Toward * lever + new Vector3(0f, 0f, 0.05f * L);

        // Torque links on the side away from the brace, which folds toward Toward.
        TorqueOut = -Toward;
        TorqueUpper = TorqueOut * (1.25f * Rs) + new Vector3(0f, 0f, SleeveBottom + 0.03f * L);
        TorqueLower = TorqueOut * (1.0f * Rp + 0.4f * Rs) + new Vector3(0f, 0f, AxleZ + 0.13f * L + (Bogie ? 0.05f * L : 0f));

        float gap = 0.02f + 0.1f * W;
        BogiePivot = new Vector3(0f, 0f, AxleZ);
        Single = S.Wheeling == WheelLayout.Single;
        // Bogie axles 2.16 wheel radii apart: one either side of the pivot, or three with one on it.
        BogieHalf = S.Wheeling == WheelLayout.Bogie6 ? 2.16f * R : 1.08f * R;
        Vector3 axleAt = S.Style == GearStyle.TrailingLink ? new Vector3(-0.42f * L, 0f, AxleZ) : new Vector3(0f, 0f, AxleZ);
        // Wheels beside a strut sit out past its widest collar (1.22 sleeve radii), so neither
        // compression nor steering brings a tyre onto it.
        float side = W / 2f + (S.Style == GearStyle.TrailingLink ? 0.45f * Rs : 1.3f * Rs) + gap;
        if (Bogie)
        {
            // Relative to the bogie pivot: two wheels per axle.
            // Two side beams pass either side of the strut when the bogie tips, so the wheels sit
            // outboard of them, clear of the sleeve.
            float by = BogieBeamY + 0.3f * Rs + gap + W / 2f;
            float[] axles = S.Wheeling == WheelLayout.Bogie6 ? new[] { BogieHalf, 0f, -BogieHalf } : new[] { BogieHalf, -BogieHalf };
            WheelCentres = axles.SelectMany(x => new[] { new Vector3(x, by, 0f), new Vector3(x, -by, 0f) }).ToArray();
        }
        else if (Single)
            WheelCentres = new[] { axleAt - new Vector3(0f, W / 2f + (S.Style == GearStyle.TrailingLink ? 0.45f * Rs : 1.3f * Rs) + gap, 0f) };
        else
            WheelCentres = TwinAt(axleAt, side);

        ArmPivot = new Vector3(0f, 0f, -0.62f * L);
        ArmReach = 0.42f * L;
        ShockOnLeg = new Vector3(-1.3f * Rs, 0f, -0.2f * L);
        ShockOnArm = ArmPivot + (new Vector3(-0.42f * L, 0f, AxleZ) - ArmPivot) * 0.55f + new Vector3(0f, 0f, 0.05f * L);

        float braceMax = 0f;
        for (int i = 0; i <= 48; i++) braceMax = MathF.Max(braceMax, Vector3.Distance(BraceAnchor, BracePoint(i / 48f)));
        Brace1 = Brace2 = 0.5f * braceMax / 0.998f;

        (ActBarrel, ActRod) = Telescope(ActAnchor, f => Hinge + Vector3.Transform(ActLug, Body(f)));

        float torqueMax = Vector3.Distance(TorqueUpper, TorqueLower);
        Torque1 = Torque2 = 0.5f * torqueMax / 0.94f;

        // Each two-link chain keeps its knee on one side of its line for the whole motion, as a
        // real linkage does: the side is chosen once, here, never per frame. The brace takes the
        // side whose knee stays furthest from the strut over the whole fold (tried both ways); the
        // torque links bulge toward TorqueOut.
        {
            float best = float.MinValue;
            foreach (int kneeSide in new[] { 1, -1 })
            {
                float worst = float.MaxValue;
                for (int i = 0; i <= 40; i++)
                {
                    float f = i / 40f;
                    Vector3 k = Knee(BraceAnchor, BracePoint(f), Brace1, Brace2, HingeAxis, kneeSide);
                    Vector3 axis = Vector3.Transform(-Vector3.UnitZ, Body(f));
                    float t = Math.Clamp(Vector3.Dot(k - Hinge, axis), 0f, L);
                    worst = MathF.Min(worst, Vector3.Distance(k, Hinge + axis * t));
                }
                if (worst > best) { best = worst; _braceSide = kneeSide; }
            }
            _torqueSide = SideOf(TorqueUpper, TorqueLower, Vector3.UnitY, TorqueOut);
        }

        float shMin = float.MaxValue, shMax = 0f;
        for (int i = 0; i <= 24; i++)
        {
            float d = Vector3.Distance(ShockOnLeg, ArmPoint(ShockOnArm, Travel * i / 24f));
            shMin = MathF.Min(shMin, d);
            shMax = MathF.Max(shMax, d);
        }
        (ShockBarrel, ShockRod) = TelescopeLengths(shMin, shMax);
    }

    private static Vector3[] TwinAt(Vector3 axle, float y) => new[] { axle + new Vector3(0f, y, 0f), axle - new Vector3(0f, y, 0f) };

    // ---- Kinematics ---------------------------------------------------------------------------------

    private readonly int _braceSide, _torqueSide;

    /// <summary>Which side of the line a to b (in the plane normal to n) a direction points: +1 or -1.</summary>
    private static int SideOf(Vector3 a, Vector3 b, Vector3 n, Vector3 toward)
    {
        Vector3 u = b - a;
        u -= Vector3.Dot(u, n) * n;
        return Vector3.Dot(Vector3.Cross(n, Vector3.Normalize(u)), toward) >= 0f ? 1 : -1;
    }

    public Quaternion Body(float f) => Rot.About(HingeAxis, _sign * Math.Clamp(f, 0f, 1f) * FoldRad);

    /// <summary>
    /// The twist-aft strut's turn about its own axis. It turns the wheel's side away from the
    /// brace, so the wheel ends up flat below the folded strut instead of sweeping through the brace.
    /// </summary>
    public Quaternion Twist(float f) => S.Style == GearStyle.TwistAft ? Rot.AboutZ(MathF.PI / 2f * Math.Clamp(f, 0f, 1f)) : Quaternion.Identity;

    /// <summary>
    /// The bogie's pitch about its pivot, strut frame: toes 6 degrees down hanging free, level when
    /// compressed, and tipped 90 degrees by the time the gear is stowed, so it lies along the strut.
    /// </summary>
    public Quaternion BogiePitch(float f, float c)
    {
        if (!Bogie) return Quaternion.Identity;
        float hang = -6f * Rot.Deg * (1f - Math.Clamp(c / MathF.Max(Travel, 1e-6f), 0f, 1f));
        float tip = 90f * Rot.Deg * Smooth01(Math.Clamp(f / 0.4f, 0f, 1f));
        return Rot.AboutY(hang + tip);
    }

    private static float Smooth01(float t) => t * t * (3f - 2f * t);

    public Vector3 BracePoint(float f) => Hinge + Vector3.Transform(BraceOnStrut, Body(f));

    /// <summary>
    /// The brace's knee, always on the side fixed at design time (away from the strut). Choosing
    /// the side per frame made knees flip across their line in a single frame.
    /// </summary>
    public Vector3 BraceKnee(float f) =>
        Knee(BraceAnchor, BracePoint(f), Brace1 > 0 ? Brace1 : 1f, Brace2 > 0 ? Brace2 : 1f, HingeAxis, _braceSide == 0 ? 1 : _braceSide);

    public Vector3 ArmPoint(Vector3 s, float c) => ArmPivot + Vector3.Transform(s - ArmPivot, ArmTurn(c));

    public Quaternion ArmTurn(float c) => Rot.AboutY(MathF.Asin(Math.Clamp(Math.Clamp(c, 0f, Travel) / ArmReach, -0.95f, 0.95f)));

    /// <summary>The knee of links l1 (from a) and l2 (to b), in the plane through a and b normal to n, on side +1 or -1 of the line.</summary>
    public static Vector3 Knee(Vector3 a, Vector3 b, float l1, float l2, Vector3 n, int side)
    {
        Vector3 ab = b - a;
        ab -= Vector3.Dot(ab, n) * n;
        float d = Math.Clamp(ab.Length(), MathF.Abs(l1 - l2) + 1e-5f, l1 + l2 - 1e-5f);
        Vector3 u = Vector3.Normalize(ab);
        float x = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
        float h = MathF.Sqrt(MathF.Max(0f, l1 * l1 - x * x));
        return a + u * x + Vector3.Normalize(Vector3.Cross(n, u)) * (side * h);
    }

    public static Vector3 Knee(Vector3 a, Vector3 b, float l1, float l2, Vector3 n, Vector3 bend)
    {
        Vector3 ab = b - a;
        ab -= Vector3.Dot(ab, n) * n;
        float d = Math.Clamp(ab.Length(), MathF.Abs(l1 - l2) + 1e-5f, l1 + l2 - 1e-5f);
        Vector3 u = Vector3.Normalize(ab);
        float x = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
        float h = MathF.Sqrt(MathF.Max(0f, l1 * l1 - x * x));
        Vector3 v = Vector3.Normalize(Vector3.Cross(n, u));
        if (Vector3.Dot(v, bend) < 0f) v = -v;
        return a + u * x + v * h;
    }

    private static (float Barrel, float Rod) Telescope(Vector3 anchor, Func<float, Vector3> end)
    {
        float min = float.MaxValue, max = 0f;
        for (int i = 0; i <= 48; i++)
        {
            float d = Vector3.Distance(anchor, end(i / 48f));
            min = MathF.Min(min, d);
            max = MathF.Max(max, d);
        }
        return TelescopeLengths(min, max);
    }

    public static (float Barrel, float Rod) TelescopeLengths(float min, float max)
    {
        float barrel = MathF.Max(0.5f * min, (max - 0.92f * min) / 0.9f);
        barrel = MathF.Min(barrel, 0.92f * min);
        float rod = MathF.Min(max - 0.9f * barrel, 0.92f * min);
        return (barrel, rod);
    }

    public sealed record State(
        Quaternion Fitting, Quaternion Yoke, Quaternion Piston, Vector3 PistonAt,
        Vector3 BraceB, Vector3 BraceK, Vector3 ActD,
        Vector3 TorqueU, Vector3 TorqueA, Vector3 TorqueP, Vector3 TorquePin,
        Quaternion Arm, Vector3 ArmAt, Vector3 ShockA, Vector3 ShockB, float Compression);

    public State Solve(float retract, float compression = 0f, float steerDeg = 0f)
    {
        float f = Math.Clamp(retract, 0f, 1f);
        float c = Math.Clamp(compression, 0f, Travel) * (1f - MathF.Min(1f, 4f * f));
        Quaternion body = Body(f);
        Quaternion fitting = Quaternion.Concatenate(Twist(f), body);
        float steer = S.Style == GearStyle.NoseForward ? Math.Clamp(steerDeg, -60f, 60f) * Rot.Deg * (1f - MathF.Min(1f, 4f * f)) : 0f;
        Quaternion lower = Quaternion.Concatenate(Rot.AboutZ(steer), fitting);
        Vector3 up = new(0f, 0f, c);
        Vector3 Map(Quaternion q, Vector3 s) => Hinge + Vector3.Transform(s, q);

        Vector3 tU = TorqueUpper, tP = TorqueLower + up;
        Vector3 tA = Knee(tU, tP, Torque1, Torque2, Vector3.UnitY, _torqueSide == 0 ? 1 : _torqueSide);

        Quaternion arm = Quaternion.Concatenate(ArmTurn(c), body);
        return new State(
            fitting, body, lower, Map(lower, up),
            BracePoint(f), BraceKnee(f), Map(body, ActLug),
            Map(lower, tU), Map(lower, tA), Map(lower, tP), Vector3.Transform(Vector3.UnitY, lower),
            arm, Map(body, ArmPivot), Map(body, ShockOnLeg), Map(body, ArmPoint(ShockOnArm, c)), c);
    }

    // ---- Meshes -------------------------------------------------------------------------------------

    public static void LinkMesh(Piece p, float length, float halfDepth, float halfWidth, float eye, Cell cell)
    {
        float inset = 0.6f * eye;
        if (length > 2f * inset)
            Prims.Box(p, new Vector3(length / 2f, 0f, 0f), new Vector3(length / 2f - inset, halfWidth, halfDepth), Quaternion.Identity, cell);
        foreach (float x in new[] { 0f, length })
            Prims.Cylinder(p, new Vector3(x, -1.15f * halfWidth, 0f), new Vector3(x, 1.15f * halfWidth, 0f), eye, 7, Cell.DarkMetal);
    }

    private static void BarrelMesh(Piece p, float length, float radius, Cell cell)
    {
        Prims.Cylinder(p, new Vector3(0.6f * radius, 0f, 0f), new Vector3(length, 0f, 0f), radius, 12, cell);
        Prims.Cylinder(p, new Vector3(0f, -0.9f * radius, 0f), new Vector3(0f, 0.9f * radius, 0f), 0.8f * radius, 7, Cell.DarkMetal);
    }

    private static void RodMesh(Piece p, float length, float radius)
    {
        Prims.Cylinder(p, new Vector3(0.6f * radius, 0f, 0f), new Vector3(length, 0f, 0f), 0.5f * radius, 10, Cell.Chrome);
        Prims.Cylinder(p, new Vector3(0f, -0.9f * radius, 0f), new Vector3(0f, 0.9f * radius, 0f), 0.75f * radius, 7, Cell.DarkMetal);
    }

    private static void Lug(Piece p, Vector3 at, float size) =>
        Prims.Box(p, at, new Vector3(size, 0.9f * size, size), Quaternion.Identity, Cell.DarkMetal);

    /// <summary>A lug standing out from a sleeve of radius r, joined to it by a web.</summary>
    private static void LugOnSleeve(Piece p, Vector3 at, float size, float r)
    {
        Vector3 out_ = new(at.X, at.Y, 0f);
        Vector3 root = Vector3.Normalize(out_) * (0.85f * r) + new Vector3(0f, 0f, at.Z);
        Prims.Beam(p, root, at, 0.35f * size, 0.8f * size, Vector3.UnitZ, Cell.DarkMetal);
        Lug(p, at, size);
    }

    private static Vector3 Abs(Vector3 v) => new(MathF.Abs(v.X), MathF.Abs(v.Y), MathF.Abs(v.Z));

    /// <summary>The gear's own pieces, unmirrored, without the pod.</summary>
    private List<Piece> BuildGear()
    {
        var pieces = new List<Piece>();
        Piece Make(string name, Pool pool, Vector3 origin)
        {
            var p = new Piece { Name = name, Pool = pool, Origin = origin };
            pieces.Add(p);
            return p;
        }
        float rs = Rs, rp = Rp;
        Vector3 ax = HingeAxis;
        bool twist = S.Style == GearStyle.TwistAft, trailing = S.Style == GearStyle.TrailingLink;

        var frame = Make("Airframe", Pool.Small, Vector3.Zero);
        foreach (float side in new[] { -1f, 1f })
            Prims.Box(frame, Hinge + ax * side * 2.0f * rs + new Vector3(0, 0, 0.45f * rs), new Vector3(0.45f * rs, 0.45f * rs, 0.9f * rs) + Abs(ax) * -0.1f * rs, Quaternion.Identity, Cell.DarkMetal);

        var fit = Make(trailing ? "Leg" : "Fitting", Pool.Large, Hinge);
        float sleeveTop = twist ? -0.4f * rs : 0.5f * rs;
        float bottom = trailing ? ArmPivot.Z : SleeveBottom;
        Prims.Cylinder(fit, new Vector3(0, 0, sleeveTop), new Vector3(0, 0, bottom), rs, 14, Cell.StrutPaint);
        Details.Sleeve(fit, rs, sleeveTop, bottom, -Toward, cap: !twist && !trailing);
        if (!twist)
        {
            Prims.Cylinder(fit, -ax * 1.75f * rs, ax * 1.75f * rs, 0.55f * rs, 10, Cell.DarkMetal);
            LugOnSleeve(fit, BraceOnStrut, 0.42f * rs, rs);
            Lug(fit, ActLug, 0.38f * rs);
        }
        if (twist || S.Style == GearStyle.BogieAft) Lug(fit, TorqueUpper, 0.3f * rs);
        if (trailing)
        {
            Prims.Cylinder(fit, ArmPivot - Vector3.UnitY * 0.9f * rs, ArmPivot + Vector3.UnitY * 0.9f * rs, 0.6f * rs, 10, Cell.DarkMetal);
            Lug(fit, ShockOnLeg, 0.32f * rs);
        }

        if (twist)
        {
            var yoke = Make("Yoke", Pool.Medium, Hinge);
            Prims.Cylinder(yoke, -ax * 1.75f * rs, ax * 1.75f * rs, 0.55f * rs, 10, Cell.DarkMetal);
            Prims.Cylinder(yoke, new Vector3(0, 0, 0.55f * rs), new Vector3(0, 0, -0.45f * rs), 1.3f * rs, 12, Cell.DarkMetal);
            Lug(yoke, ActLug, 0.38f * rs);
            var collar = Make("Collar", Pool.Medium, Hinge);
            float z0 = BraceOnStrut.Z - 0.06f * L, z1 = BraceOnStrut.Z + 0.06f * L;
            var ring = new Profile().Hard(Cell.DarkMetal, (rs, z0), (1.22f * rs, z0), (1.22f * rs, z1), (rs, z1), (rs, z0));
            Prims.Lathe(collar, ring, Vector3.Zero, Vector3.UnitZ, Vector3.UnitX, 12);
            LugOnSleeve(collar, BraceOnStrut, 0.42f * rs, 1.22f * rs);
        }
        if (S.Style == GearStyle.NoseForward)
        {
            var collar = Make("SteerCollar", Pool.Small, Hinge);
            Prims.Cylinder(collar, new Vector3(0, 0, SleeveBottom + 0.07f * L), new Vector3(0, 0, SleeveBottom - 0.005f), 1.2f * rs, 12, Cell.DarkMetal);
            Lug(collar, TorqueUpper, 0.3f * rs);
        }

        if (!trailing)
        {
            var piston = Make("Piston", Pool.Medium, Hinge);
            Prims.Cylinder(piston, new Vector3(0, 0, PistonTop), new Vector3(0, 0, AxleZ + (Bogie ? 0.6f * rp : 0.05f * L)), rp, 12, Cell.Chrome);
            Lug(piston, TorqueLower, 0.3f * rs);
            if (Single)
            {
                Vector3 w = WheelCentres[0];
                Prims.Box(piston, new Vector3(0, 0, AxleZ + 0.02f * L), new Vector3(1.1f * rp, 1.1f * rp, 0.06f * L), Quaternion.Identity, Cell.DarkMetal);
                Prims.Cylinder(piston, new Vector3(0, 0, AxleZ), new Vector3(0, w.Y - 0.5f * W, AxleZ), 0.45f * rp, 10, Cell.DarkMetal);
            }
            else if (Bogie)
            {
                // The pivot's fork ends on the piston; the bogie beam hangs in it.
                Prims.Box(piston, new Vector3(0, 0, AxleZ + 0.5f * rp), new Vector3(0.9f * rp, 1.15f * rp, 0.9f * rp), Quaternion.Identity, Cell.DarkMetal);
            }
            else
            {
                float y = MathF.Abs(WheelCentres[0].Y) + 0.5f * W;
                Prims.Cylinder(piston, new Vector3(0, -y, AxleZ), new Vector3(0, y, AxleZ), 0.55f * rp, 10, Cell.DarkMetal);
            }
        }
        else
        {
            var arm = Make("Arm", Pool.Medium, Hinge + ArmPivot);
            Vector3 axle = new(-0.42f * L, 0f, AxleZ);
            Prims.Beam(arm, Vector3.Zero, axle - ArmPivot, 0.45f * rs, 0.5f * rs, Vector3.UnitY, Cell.StrutPaint);
            float y = MathF.Abs(WheelCentres[0].Y) + 0.5f * W;
            Prims.Cylinder(arm, axle - ArmPivot + new Vector3(0, -y, 0), axle - ArmPivot + new Vector3(0, Single ? 0f : y, 0), 0.45f * rp, 10, Cell.DarkMetal);
            Lug(arm, ShockOnArm - ArmPivot, 0.3f * rs);
            Details.Barrel(Make("ShockBarrel", Pool.Medium, Vector3.Zero), ShockBarrel, 0.42f * rs, Cell.StrutPaint);
            Details.Rod(Make("ShockRod", Pool.Medium, Vector3.Zero), ShockRod, 0.42f * rs);
        }

        if (Bogie)
        {
            // Bogie beam about its pivot: the beam fore and aft, an axle at each end, the pivot boss.
            // Two side beams, one each side of the strut, with stub axles out to the wheels and a
            // cross tube at the pivot: tipping 90 degrees, the beams pass either side of the strut.
            var beam = Make("Bogie", Pool.Large, Hinge + BogiePivot);
            float by = BogieBeamY, wy = MathF.Abs(WheelCentres[0].Y) - 0.5f * W;
            foreach (float side in new[] { -1f, 1f })
            {
                Prims.Beam(beam, new Vector3(-BogieHalf - 0.25f * rs, side * by, 0), new Vector3(BogieHalf + 0.25f * rs, side * by, 0), 0.25f * rs, 0.45f * rs, Vector3.UnitY, Cell.StrutPaint);
                foreach (float x in WheelCentres.Select(c => c.X).Distinct())
                    Prims.Cylinder(beam, new Vector3(x, side * by, 0), new Vector3(x, side * (wy + 0.5f * W), 0), 0.45f * rp, 6, Cell.DarkMetal);
            }
            Prims.Cylinder(beam, new Vector3(0, -by - 0.25f * rs, 0), new Vector3(0, by + 0.25f * rs, 0), 0.6f * rp, 8, Cell.DarkMetal);
        }

        for (int i = 0; i < WheelCentres.Length; i++)
        {
            var wheel = Make(WheelCentres.Length == 1 ? "Wheel" : $"Wheel{i + 1}", Pool.Large, Vector3.Zero);
            int outboard = WheelCentres[i].Y < 0f ? -1 : 1;
            Details.Wheel(wheel, R, W, outboard);
            if (HasBrakes)
                Details.Brake(Make(WheelCentres.Length == 1 ? "Brake" : $"Brake{i + 1}", Pool.Small, Vector3.Zero), R, W, outboard);
            wheel.HingeAxis = Vector3.UnitY;
        }

        Details.IBeamLink(Make("BraceUpper", Pool.Medium, BraceAnchor), Brace1, 0.32f * rs, 0.5f * rs, 0.42f * rs, Cell.StrutPaint);
        Details.IBeamLink(Make("BraceLower", Pool.Medium, BraceAnchor), Brace2, 0.32f * rs, 0.42f * rs, 0.42f * rs, Cell.StrutPaint);
        Details.Barrel(Make("ActBarrel", Pool.Medium, ActAnchor), ActBarrel, 0.34f * rs, Cell.StrutPaint);
        Details.Rod(Make("ActRod", Pool.Medium, ActAnchor), ActRod, 0.34f * rs);
        if (!trailing)
        {
            LinkMesh(Make("TorqueUpper", Pool.Small, Hinge), Torque1, 0.16f * rs, 0.3f * rs, 0.2f * rs, Cell.DarkMetal);
            LinkMesh(Make("TorqueLower", Pool.Small, Hinge), Torque2, 0.16f * rs, 0.24f * rs, 0.2f * rs, Cell.DarkMetal);
        }
        return pieces;
    }

    public static PiecePose LinkPose(Vector3 from, Vector3 to, Vector3 pin)
    {
        Vector3 x = Vector3.Normalize(to - from);
        Vector3 y = pin - Vector3.Dot(pin, x) * x;
        y = y.LengthSquared() < 1e-10f ? Prims.AnyPerpendicular(x) : Vector3.Normalize(y);
        Vector3 z = Vector3.Cross(x, y);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return new PiecePose(from, Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m)));
    }

    /// <summary>The gear's pieces' places, unmirrored, without the pod.</summary>
    private Dictionary<string, PiecePose> PoseGear(float retract, float compression, float steerDeg, float spinRad)
    {
        float f = Math.Clamp(retract, 0f, 1f);
        State st = Solve(f, compression, steerDeg);
        var poses = new Dictionary<string, PiecePose>
        {
            ["Airframe"] = PiecePose.At(Vector3.Zero),
            ["BraceUpper"] = LinkPose(BraceAnchor, st.BraceK, HingeAxis),
            ["BraceLower"] = LinkPose(st.BraceK, st.BraceB, HingeAxis),
            ["ActBarrel"] = LinkPose(ActAnchor, st.ActD, HingeAxis),
            ["ActRod"] = LinkPose(st.ActD, ActAnchor, HingeAxis),
        };
        Quaternion spin = Rot.AboutY(spinRad);
        float c = st.Compression;
        switch (S.Style)
        {
            case GearStyle.TrailingLink:
                poses["Leg"] = new PiecePose(Hinge, st.Yoke);
                poses["Arm"] = new PiecePose(st.ArmAt, st.Arm);
                poses["ShockBarrel"] = LinkPose(st.ShockA, st.ShockB, HingeAxis);
                poses["ShockRod"] = LinkPose(st.ShockB, st.ShockA, HingeAxis);
                break;
            default:
                poses["Fitting"] = new PiecePose(Hinge, st.Fitting);
                poses["Piston"] = new PiecePose(st.PistonAt, st.Piston);
                poses["TorqueUpper"] = LinkPose(st.TorqueU, st.TorqueA, st.TorquePin);
                poses["TorqueLower"] = LinkPose(st.TorqueA, st.TorqueP, st.TorquePin);
                break;
        }
        if (S.Style == GearStyle.TwistAft)
        {
            poses["Yoke"] = new PiecePose(Hinge, st.Yoke);
            poses["Collar"] = new PiecePose(Hinge, st.Yoke);
        }
        if (S.Style == GearStyle.NoseForward) poses["SteerCollar"] = new PiecePose(Hinge, st.Piston);

        Quaternion pitch = BogiePitch(f, c);
        Quaternion bogieRot = Quaternion.Concatenate(pitch, st.Piston);
        Vector3 bogieAt = Hinge + Vector3.Transform(BogiePivot + new Vector3(0, 0, c), st.Piston);
        if (Bogie) poses["Bogie"] = new PiecePose(bogieAt, bogieRot);

        for (int i = 0; i < WheelCentres.Length; i++)
        {
            string name = WheelCentres.Length == 1 ? "Wheel" : $"Wheel{i + 1}";
            // The brake sits where its wheel does but does not spin.
            (Vector3 at, Quaternion carrier) = S.Style == GearStyle.TrailingLink
                ? (Hinge + Vector3.Transform(ArmPoint(WheelCentres[i], c), st.Yoke), st.Arm)
                : Bogie
                    ? (bogieAt + Vector3.Transform(WheelCentres[i], bogieRot), bogieRot)
                    : (Hinge + Vector3.Transform(WheelCentres[i] + new Vector3(0, 0, c), st.Piston), st.Piston);
            poses[name] = new PiecePose(at, Quaternion.Concatenate(spin, carrier));
            if (HasBrakes) poses[WheelCentres.Length == 1 ? "Brake" : $"Brake{i + 1}"] = new PiecePose(at, carrier);
        }
        return poses;
    }

    /// <summary>Every gear vertex, part frame, at each of n retraction steps (unmirrored).</summary>
    public IEnumerable<(float F, List<Vector3> Points)> Sweep(int n)
    {
        var pieces = BuildGear();
        for (int i = 0; i < n; i++)
        {
            float f = i / (float)(n - 1);
            var poses = PoseGear(f, 0f, 0f, 0f);
            var pts = new List<Vector3>();
            foreach (Piece p in pieces)
            {
                PiecePose pp = poses[p.Name];
                foreach (Vector3 v in p.Positions) pts.Add(pp.Position + Vector3.Transform(v, pp.Rotation));
            }
            yield return (f, pts);
        }
    }

    // ---- Space the gear needs -----------------------------------------------------------------------

    /// <summary>
    /// The room the gear needs, for whoever models its pod (the owner does, 2026-11-19): u along
    /// <see cref="Toward"/>, w along <see cref="HingeAxis"/>, z up, part frame. The stowed volume
    /// holds everything the gear sweeps above the stowed gear's underside (mechanism included); the
    /// floor opening is where the gear passes through that floor; the doors, hinged along the
    /// opening's long edges, swing down through the door volume.
    /// </summary>
    public sealed record Envelope(float UMin, float UMax, float HalfWidth, float Bottom, float Top,
        float SlotUMin, float SlotUMax, float SlotHalf);

    private Envelope? _envelope;
    public Envelope Space => _envelope ??= ComputeEnvelope();

    private Envelope ComputeEnvelope()
    {
        var sweep = Sweep(25).ToList();
        float floor = sweep[^1].Points.Min(v => v.Z);
        float margin = 0.05f * L + 0.03f;
        float bottom = floor - margin;
        float uMin = float.MaxValue, uMax = float.MinValue, wMax = 0f;
        float sMin = float.MaxValue, sMax = float.MinValue, sw = 0f;
        foreach (var (_, pts) in sweep)
            foreach (Vector3 v in pts)
            {
                float u = Vector3.Dot(v, Toward), w = MathF.Abs(Vector3.Dot(v, HingeAxis));
                if (v.Z >= bottom)
                {
                    uMin = MathF.Min(uMin, u);
                    uMax = MathF.Max(uMax, u);
                    wMax = MathF.Max(wMax, w);
                }
                // The opening only has to pass what crosses the floor: points in a band about it
                // (the steps between samples move a point less than the band).
                if (MathF.Abs(v.Z - bottom) <= 0.12f * L)
                {
                    sMin = MathF.Min(sMin, u);
                    sMax = MathF.Max(sMax, u);
                    sw = MathF.Max(sw, w);
                }
            }
        uMin = MathF.Min(uMin, sMin);
        uMax = MathF.Max(uMax, sMax);
        wMax = MathF.Max(wMax, sw);
        float half = wMax + margin;
        return new Envelope(uMin - margin, uMax + margin, half, bottom, 0f,
            sMin - 0.5f * margin, sMax + 0.5f * margin, MathF.Min(sw + 0.5f * margin, half));
    }

    /// <summary>Opening angle the door volume allows for, deg: past straight down, a little outboard.</summary>
    public const float DoorOpenDeg = 105f;

    /// <summary>
    /// The reference volumes, part frame, as axis-aligned boxes (every style folds along X): the
    /// stowed gear and mechanism, the floor opening (a thin slab on the floor), and the doors' swing
    /// below it, for two doors each half the opening wide, hinged on its long edges, opening to
    /// <see cref="DoorOpenDeg"/>.
    /// </summary>
    public List<(string Name, Vector3 Min, Vector3 Max)> Volumes()
    {
        Envelope e = Space;
        (Vector3, Vector3) Box(float u0, float u1, float w, float z0, float z1)
        {
            Vector3 a = Toward * u0 + HingeAxis * -w + new Vector3(0, 0, z0);
            Vector3 b = Toward * u1 + HingeAxis * w + new Vector3(0, 0, z1);
            return (Vector3.Min(a, b), Vector3.Max(a, b));
        }
        float reach = e.SlotHalf;
        float outboard = reach * MathF.Sin((DoorOpenDeg - 90f) * Rot.Deg);
        var list = new List<(string, Vector3, Vector3)>();
        var (a1, b1) = Box(e.UMin, e.UMax, e.HalfWidth, e.Bottom, e.Top);
        list.Add(("Stowed", a1, b1));
        var (a2, b2) = Box(e.SlotUMin, e.SlotUMax, e.SlotHalf, e.Bottom - 0.01f, e.Bottom + 0.01f);
        list.Add(("Opening", a2, b2));
        var (a3, b3) = Box(e.SlotUMin, e.SlotUMax, e.SlotHalf + outboard, e.Bottom - reach, e.Bottom);
        list.Add(("DoorSwing", a3, b3));
        if (S.Mirrored)
            for (int i = 0; i < list.Count; i++)
            {
                var (n, lo, hi) = list[i];
                Vector3 m1 = lo * new Vector3(1, -1, 1), m2 = hi * new Vector3(1, -1, 1);
                list[i] = (n, Vector3.Min(m1, m2), Vector3.Max(m1, m2));
            }
        return list;
    }

    public List<Piece> Build()
    {
        var pieces = BuildGear();
        if (S.Mirrored)
            foreach (Piece p in pieces) p.Transform(Matrix4x4.CreateScale(1f, -1f, 1f));
        return pieces;
    }

    /// <summary>
    /// The pieces' places. retract runs 0 (down) to 1 (stowed); compression pushes the wheels up, m;
    /// steer turns a nose gear's wheels; spin turns the wheels on their axles.
    /// </summary>
    public Dictionary<string, PiecePose> Pose(float retract = 0f, float compression = 0f, float steerDeg = 0f, float spinRad = 0f)
    {
        var poses = PoseGear(retract, compression, steerDeg, spinRad);
        if (S.Mirrored)
            foreach (string k in poses.Keys.ToList()) poses[k] = WheelGear.MirrorY(poses[k]);
        return poses;
    }
}
