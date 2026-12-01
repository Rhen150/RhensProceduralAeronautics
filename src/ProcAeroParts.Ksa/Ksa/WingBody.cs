using System.Numerics;
using System.Runtime.CompilerServices;
using BepuPhysics.Collidables;
using BepuUtilities;
using Brutal.Numerics;
using HarmonyLib;
using KSA;
using ProcAeroParts.Geometry;

namespace ProcAeroParts.Ksa;

/// <summary>
/// A wing's body: what it collides with and what it weighs, both from its shape.
///
/// The part file gives every wing the same stand-in, a 2 x 6 x 0.25 m box and 100 kg. KSA scales a
/// part's colliders and mass from the template by the part's Scale, and a wing's Scale is a hair off
/// 1 and only carries its shape. So, as the owner's Airships mod does for its wings (ScaleHooks):
///
/// - a prefix on ColliderModule.SetScale gives the wing's collider a shape of its own, the convex hull
///   of the wing's mesh (sweep, taper, dihedral, the mirror), in place of the template's box;
/// - a postfix on Part.RefreshScale, which has just let KSA recompute the mass from the template,
///   writes the wing's own: skin, ribs and spar at 9 kg per m2 of planform for a 12 % section, with
///   the inertia of a slab its size, at the middle of its planform.
///
/// KSA's picking ray and its aerodynamics still read the template's box; the aerodynamics leaves a
/// wing out altogether (WingAeroHook) and picking goes by the mesh.
/// </summary>
internal static class WingBody
{
    private static readonly AccessTools.FieldRef<ColliderModule, double> ColliderScaleRef =
        AccessTools.FieldRefAccess<ColliderModule, double>("_scale");
    private static readonly System.Reflection.MethodInfo ReleaseOwnedShape =
        AccessTools.Method(typeof(ColliderModule), "ReleaseOwnedShape");
    private static readonly ConditionalWeakTable<Part, StrongBox<WingPanelShape?>> Weighed = new();
    private static bool _complained;

    /// <summary>The wing's own mass and inertia onto the part, if its shape has changed since they were last written. True when written.</summary>
    public static bool ApplyMass(Part wing, bool force = false)
    {
        WingPanelShape s = WingParts.Shape(wing).Clamped();
        var last = Weighed.GetValue(wing, _ => new StrongBox<WingPanelShape?>(null));
        if (!force && last.Value == s) return false;
        last.Value = s;
        double mass = WingPanelUi.Mass(s);
        // A slab the wing's size: mean chord by span by its mean thickness, at the middle of the planform.
        double chord = 0.5 * (s.RootChord + s.TipChord), thick = Math.Max(0.02, 0.7 * s.Thickness * chord);
        Matrix4x4 finish = s.Finish();
        Vector3 centre = Vector3.Transform(s.Place(0.5 * (1.0 + 2.0 * s.TipShare) / (1.0 + s.TipShare) * 2.0 / 3.0 + 1.0 / 6.0, 0.45, 0.0), finish);
        var props = new OffsetMassProperties
        {
            Offset = new float3(centre.X, centre.Y, centre.Z),
            Props = new MassProperties
            {
                Mass = (float)mass,
                Inertia = new Symmetric3x3
                {
                    XX = (float)(mass / 12.0 * (s.Span * s.Span + thick * thick)),
                    YY = (float)(mass / 12.0 * (chord * chord + thick * thick)),
                    ZZ = (float)(mass / 12.0 * (chord * chord + s.Span * s.Span)),
                },
            },
        };
        wing.SetInertMassPropertiesAsmb(in props);
        return true;
    }

    [HarmonyPatch(typeof(ColliderModule), nameof(ColliderModule.SetScale))]
    private static class ColliderSetScale
    {
        [HarmonyPrefix]
        private static bool Prefix(ColliderModule __instance)
        {
            Part part = __instance.Parent;
            if (!WingParts.Is(part)) return true;
            try
            {
                var points = new List<Vector3>();
                foreach (Piece piece in WingPanel.Build(WingParts.Shape(part)))
                    foreach (Vector3 p in piece.Positions) points.Add(p + piece.Origin);
                ReleaseOwnedShape.Invoke(__instance, null);
                using (ShapesUnlock unlock = ConstraintSim.UnlockShapesBlocking())
                {
                    if (!ConvexHullHelper.CreateShape(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(points), unlock.BufferPool, out Vector3 centre, out ConvexHull hull))
                        throw new InvalidOperationException("the wing's points enclose no volume");
                    __instance.Handle = unlock.Shapes.Add(in hull);
                    __instance.PositionPartAsmb = new double3(centre.X, centre.Y, centre.Z);
                }
                // What KSA records as the scale it built the shape for; the wing's is its largest axis, as KSA would take it.
                double3 s = part.Scale;
                ColliderScaleRef(__instance) = Math.Max(s.X, Math.Max(s.Y, s.Z));
                __instance.NeedsColliderUpdate = true;
                return false;
            }
            catch (Exception e)
            {
                if (!_complained) { _complained = true; Log.Error($"wing collider failed, the wing keeps the stand-in box: {e}"); }
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(Part), nameof(Part.RefreshScale))]
    private static class PartRefreshScale
    {
        [HarmonyPostfix]
        private static void Postfix(Part __instance)
        {
            // RefreshScale has just let the inert mass recompute from the template; take it back.
            try { if (WingParts.Is(__instance)) ApplyMass(__instance, force: true); }
            catch (Exception e) { if (!_complained) { _complained = true; Log.Error($"wing mass failed, the wing keeps the stand-in 100 kg: {e}"); } }
        }
    }
}
