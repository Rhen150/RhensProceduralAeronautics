using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.Trees;
using BepuUtilities.Memory;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The real surface of a launch pad under a point, for the gear's ground contact.
///
/// The first version took a pad as one flat deck, GroundOffset + SurfaceHeight high, anywhere inside
/// its FootprintRadius (the game's own spawn rule, Vehicle.GetLaunchPadHeightAtDirCcf). That is right
/// in the middle of the stock pad and wrong everywhere the pad is not that high: the stock pad's
/// footprint is 108 m and most of that circle is open ground, ramps and paths, so a craft stood
/// floating 1.75 m up beside the pad (Rhen, 2026-11-23: "it only appeared to work across the bounding
/// box or convex hull of the landing pad, it appeared to be floating").
///
/// What a craft's colliders really meet is the pad's collision shape: a compound of the boxes and
/// cylinders in the static object's template and its sub-objects (StaticObject.BuildCollisionShape,
/// 146 boxes and 4 cylinders on the stock pad), set at the pad's place GroundOffset up, with the
/// pad's X up, Y east and Z north (ConstraintSim.UpdateStaticObjectCollider). The same pieces are
/// read here and a ray is dropped on them from a little above the tyre.
///
/// The ray is cast on the game's own shape, StaticObject.CollisionShape, with the physics library's
/// ray test (BigCompound.RayTest on ConstraintSim.ReadOnlyShapes), so whatever piece types a pad or a
/// mod's pad is built from, the gear meets exactly what the craft's body meets. The shapes registry
/// is locked against change while vehicles are stepped, which is when the gear asks. Should that
/// call ever fail, the mod falls back for the rest of the session to its own copy of the boxes
/// (a cylinder taken as the box round it), and says so in the log.
/// </summary>
internal static class PadSurface
{
    /// <summary>How far above the point the ray starts (so a deck the tyre has sunk into is still found), and how far below it looks, m.</summary>
    /// The lift is the caller's: as far as that gear can be pressed in (its stroke and its tyre), and
    /// no further, because from higher up the ray would land on things over the wheel, a pipe or a
    /// rail a metre up. A fixed 0.6 m was too little for a wide-body gear under a 46 t craft: pressed
    /// in 0.6 m, the ray began inside the runway's slab, the slab was taken for a wall and ignored,
    /// and that wheel lost its ground at 15 m/s (Rhen's FlyerTest_001, 2026-11-23).
    private const double DefaultLift = 0.6, Depth = 3.0;

    private readonly record struct Box(double3 Centre, double3 Ax, double3 Ay, double3 Az, double3 Half);

    private sealed class Pad
    {
        public double3 OriginCcf, Up, East, North;
        public double Reach;
        /// <summary>
        /// The box round all the pad's pieces, in the pad's own frame (X up, Y east, Z north), and whether every piece
        /// of the pad was one this mod can measure (a box or a cylinder). Only then is the box trusted to rule the pad
        /// out. Reach alone is a ball round the pad's origin: a 2.4 km runway's ball takes in every stand, shed and
        /// track piece beside it, and LaunchCatapult's site is 160 such objects. A craft parked on that runway tested
        /// each wheel against dozens of them every step, about 1 ms a frame (measured 2026-12-07).
        /// </summary>
        public double3 Min, Max;
        public bool Whole;
        public required List<Box> Boxes;
        public required StaticObject Object;
    }

    private static readonly BufferPool RayPool = new(16384);
    private static bool _ownBoxes;

    /// <summary>Keeps the nearest hit of a ray.</summary>
    private struct Nearest : IShapeRayHitHandler
    {
        public float T;
        public bool Inside;
        public bool AllowTest(int childIndex) => true;
        public void OnRayHit(in RayData ray, ref float maximumT, float t, Vector3 normal, int childIndex)
        {
            if (t <= 1e-4f) { Inside = true; return; }     // the ray started inside this piece
            if (t < T) T = t;
            if (t < maximumT) maximumT = t;
        }
    }

    private static readonly Dictionary<Celestial, List<Pad>> Pads = new();

    private static List<Pad> PadsOf(Celestial body)
    {
        if (Pads.TryGetValue(body, out var pads)) return pads;
        pads = new();
        int boxes = 0;
        if (body.BodyTemplate is { } template)
            foreach (LocationReference location in template.Locations)
            {
                if (location is not LandmarkReference { IsLaunchPad: true } pad || pad.GetStaticObject() is not { } obj) continue;
                var list = new List<Box>();
                bool whole = Add(list, obj.Template.Colliders, double3.Zero, doubleQuat.Identity);
                foreach (var sub in obj.Template.SubObjectInstances)
                    if (sub.Value is { } value)
                        whole &= Add(list, value.Colliders, sub.Transform?.PositionValue ?? double3.Zero, sub.Transform?.RotationValue ?? doubleQuat.Identity);
                if (list.Count == 0) continue;
                var min = new double3(double.MaxValue, double.MaxValue, double.MaxValue);
                var max = new double3(double.MinValue, double.MinValue, double.MinValue);
                foreach (Box b in list)
                {
                    // how far the turned box reaches along each of the pad's axes
                    var e = new double3(
                        Math.Abs(b.Ax.X) * b.Half.X + Math.Abs(b.Ay.X) * b.Half.Y + Math.Abs(b.Az.X) * b.Half.Z,
                        Math.Abs(b.Ax.Y) * b.Half.X + Math.Abs(b.Ay.Y) * b.Half.Y + Math.Abs(b.Az.Y) * b.Half.Z,
                        Math.Abs(b.Ax.Z) * b.Half.X + Math.Abs(b.Ay.Z) * b.Half.Y + Math.Abs(b.Az.Z) * b.Half.Z);
                    min = new double3(Math.Min(min.X, b.Centre.X - e.X), Math.Min(min.Y, b.Centre.Y - e.Y), Math.Min(min.Z, b.Centre.Z - e.Z));
                    max = new double3(Math.Max(max.X, b.Centre.X + e.X), Math.Max(max.Y, b.Centre.Y + e.Y), Math.Max(max.Z, b.Centre.Z + e.Z));
                }
                pad.GetAxesCcf(out double3 up, out double3 east, out double3 north);
                double reach = 0.0;
                foreach (Box b in list) reach = Math.Max(reach, b.Centre.Length() + b.Half.Length());
                pads.Add(new Pad
                {
                    OriginCcf = pad.ForwardCcf * (body.MeanRadius + body.GetTerrainHeightFromDirCcf(pad.ForwardCcf)) + up * obj.GroundOffset,
                    Up = up, East = east, North = north, Reach = reach, Min = min, Max = max, Whole = whole, Boxes = list, Object = obj,
                });
                boxes += list.Count;
            }
        Log.Info($"{pads.Count} launch pads with collision pieces on {body.Id}, {boxes} pieces in all");
        return Pads[body] = pads;
    }

    /// <summary>The pieces of one collider list, placed as StaticObject.AddColliders places them.</summary>
    /// <summary>False if any piece was of a kind this mod does not measure, and so is not in the list.</summary>
    private static bool Add(List<Box> into, List<ColliderModule.Template> colliders, double3 position, doubleQuat sub2Asmb)
    {
        bool whole = true;
        foreach (ColliderModule.Template group in colliders)
            foreach (ColliderTemplate c in group.Colliders)
            {
                double3 half;
                if (c is BoxColliderTemplate box) half = 0.5 * new double3((double)box.LengthX, (double)box.LengthY, (double)box.LengthZ);
                else if (c is CylinderColliderTemplate cyl) half = new double3((double)cyl.Radius, 0.5 * (double)cyl.LengthY, (double)cyl.Radius);
                else { whole = false; continue; }
                doubleQuat turn = QuaternionEx.CreateFromXyzRadians(c.Collider2Asmb.ToDouble3());
                double3 centre = position + (c.LocationAsmb.ToDouble3() + c.ShapeOffsetCollider.Transform(turn)).Transform(sub2Asmb);
                into.Add(new Box(centre,
                    double3.UnitX.Transform(turn).Transform(sub2Asmb), double3.UnitY.Transform(turn).Transform(sub2Asmb), double3.UnitZ.Transform(turn).Transform(sub2Asmb), half));
            }
        return whole;
    }

    /// <summary>
    /// How far a point (body-fixed frame) is above the pad surface beneath it: negative when it has
    /// sunk in. Null when no pad piece lies under it within reach (open ground: the terrain decides).
    /// </summary>
    /// <param name="lift">How far above the point the ray starts: how far the point can be under a surface and still find it.</param>
    /// <param name="insideIsGround">What a ray that starts inside a piece means. True, under the tyre's
    /// bottom: the wheel is that deep in the ground, and the answer is minus the lift (full squeeze).
    /// False, at the tyre's fore and aft points: a wall ahead, which is the craft's colliders' business.</param>
    /// <param name="depth">How far below the point the ray looks, m. The gear's 3 m by default; DeckUnder looks hundreds of metres down.</param>
    public static double? Clearance(Celestial body, double3 pointCcf, double lift = DefaultLift, bool insideIsGround = false, double depth = Depth)
    {
        double best = double.MaxValue;
        bool inside = false;
        foreach (Pad pad in PadsOf(body))
        {
            double3 d = pointCcf - pad.OriginCcf;
            if (d.LengthSquared() > (pad.Reach + lift + depth) * (pad.Reach + lift + depth)) continue;
            // The pad's own frame: X up, Y east, Z north. The ray starts the lift above the point and goes down.
            var o = new double3(double3.Dot(d, pad.Up) + lift, double3.Dot(d, pad.East), double3.Dot(d, pad.North));
            // The ray goes straight down the pad's X from o, lift + depth long. Off to the side of every piece, or
            // wholly over or under them: nothing to hit, and not inside one. A hand's width to spare.
            const double Spare = 0.1;
            if (pad.Whole && (o.Y < pad.Min.Y - Spare || o.Y > pad.Max.Y + Spare || o.Z < pad.Min.Z - Spare || o.Z > pad.Max.Z + Spare
                              || o.X < pad.Min.X - Spare || o.X - (lift + depth) > pad.Max.X + Spare)) continue;
            using var perfZone = Perf.Zone(Perf.PadRay);
            if (!_ownBoxes && pad.Object.CollisionShape.Exists)
            {
                try
                {
                    ref BigCompound shape = ref ConstraintSim.ReadOnlyShapes.GetShape<BigCompound>(pad.Object.CollisionShape.Index);
                    RigidPose pose = RigidPose.Identity;
                    var ray = new RayData { Origin = new Vector3((float)o.X, (float)o.Y, (float)o.Z), Direction = new Vector3(-1f, 0f, 0f) };
                    float maxT = (float)(lift + depth);
                    var nearest = new Nearest { T = float.MaxValue };
                    shape.RayTest(ref pose, ref ray, ref maxT, ConstraintSim.ReadOnlyShapes, RayPool, ref nearest);
                    if (nearest.T <= (float)(lift + depth) && nearest.T < best) best = nearest.T;      // no hit leaves T at float.MaxValue
                    inside |= nearest.Inside;
                    continue;
                }
                catch (Exception e)
                {
                    _ownBoxes = true;
                    Log.Error($"ray test on a launch pad's collision shape failed, using the mod's own copy of its boxes: {e.Message}");
                }
            }
            foreach (Box b in pad.Boxes)
            {
                double3 r = o - b.Centre;
                // Ray origin and direction (0 - X) in the box's frame; slabs.
                double t0 = 0.0, t1 = lift + depth;
                bool hit = Slab(double3.Dot(r, b.Ax), -b.Ax.X, b.Half.X, ref t0, ref t1)
                        && Slab(double3.Dot(r, b.Ay), -b.Ay.X, b.Half.Y, ref t0, ref t1)
                        && Slab(double3.Dot(r, b.Az), -b.Az.X, b.Half.Z, ref t0, ref t1);
                if (!hit) continue;
                if (t0 <= 1e-4) inside = true;
                else if (t0 < best) best = t0;
            }
        }
        if (inside && insideIsGround) return -lift;
        return best == double.MaxValue ? null : best - lift;
    }

    /// <summary>
    /// For the in-game test: the pad surface's height over the pad's own origin every 10 m along its
    /// north line and its east line, from 120 m one side to 120 m the other ("-" where no piece is
    /// within reach of the probe, which rides 1 m over the nominal deck).
    /// </summary>
    public static (string North, string East) Profile(Celestial body, int index)
    {
        var pads = PadsOf(body);
        if (index < 0 || index >= pads.Count) return ("no such pad", "");
        Pad pad = pads[index];
        double probe = pad.Object.SurfaceHeight + 1.0;
        string Line(double3 along)
        {
            var parts = new List<string>();
            for (int x = -120; x <= 120; x += 10)
                parts.Add(Clearance(body, pad.OriginCcf + pad.Up * probe + along * x) is { } c ? (probe - c).ToString("F1") : "-");
            return string.Join(" ", parts);
        }
        return (Line(pad.North), Line(pad.East));
    }

    /// <summary>
    /// For the in-game test: the height over the terrain of the topmost pad surface under a direction
    /// (body-fixed), looking down from <paramref name="from"/> m up, or null with none. A deck on
    /// piers has open air under it, so this looks from the top, not from the ground.
    /// </summary>
    public static double? TopOver(Celestial body, double3 dirCcf, double from = 250.0)
    {
        double ground = body.MeanRadius + body.GetTerrainHeightFromDirCcf(dirCcf);
        for (double h = from; h > -10.0; h -= 2.5)
            if (Clearance(body, dirCcf * (ground + h)) is { } c) return h - c;
        return null;
    }

    /// <summary>Narrows [t0, t1] to where origin + t * direction is inside one slab. False when it never is.</summary>
    private static bool Slab(double origin, double direction, double half, ref double t0, ref double t1)
    {
        if (Math.Abs(direction) < 1e-9) return Math.Abs(origin) <= half;
        double a = (-half - origin) / direction, b = (half - origin) / direction;
        if (a > b) (a, b) = (b, a);
        t0 = Math.Max(t0, a);
        t1 = Math.Min(t1, b);
        return t0 <= t1;
    }
}
