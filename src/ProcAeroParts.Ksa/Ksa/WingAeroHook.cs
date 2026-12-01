using System.Numerics;
using HarmonyLib;
using KSA;
using KSA.Aero;
using ProcAeroParts.Geometry;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Gives KSA's aerodynamics the wing's planform.
///
/// KSA builds its aero mesh from each part's colliders, taken from the part's template at a uniform
/// scale (AeroMeshSource.Gather, AeroShapeSetBuilder.TryAdd). The wing's collider in the part file is
/// a fixed stand-in box, so the aero overlay showed every wing as the same rectangle whatever its
/// shape (owner, 2026-11-23).
///
/// Here the stand-in is swapped, as the aero shapes are gathered, for a row of boxes along the span:
/// each as long as the chord there, as thick as the section, and turned with the wing's sweep line,
/// twist and dihedral. The game panels boxes itself and rebuilds when the shape changes, because
/// its rebuild is keyed on a hash of the shapes.
///
/// A convex hull of the wing's mesh was tried first (AeroShapeKind.Hull from Bepu's
/// ConvexHullHelper.CreateShape) and the game refused it on every build: "Hull panelled inward:
/// signed volume -2.6 over 3916 panels" (PanelMesh.VerifyOutward), flooding the screen with errors.
/// Why its panelling came out inside out was not found; boxes are the shape the game makes itself.
/// The collider used for contact is still the stand-in box.
/// </summary>
internal static class WingAero
{
    /// <summary>False: the mod's own flight model has the wings and KSA's aerodynamics leaves them out.</summary>
    public static bool KsaFliesWings = false;

    /// <summary>Boxes along the span.</summary>
    private const int Strips = 6;

    /// <summary>The full parts of the tree being gathered, in the order Gather numbers them.</summary>
    [ThreadStatic] private static List<Part>? _parts;
    private static bool _complained;

    internal static void Begin(PartTree tree)
    {
        var list = new List<Part>();
        ReadOnlySpan<Part> parts = tree.Parts;
        for (int i = 0; i < parts.Length; i++)
            if (!parts[i].IsSubPart) list.Add(parts[i]);
        _parts = list;
    }

    internal static void End() => _parts = null;

    /// <summary>True when the wing's boxes were added in the stand-in's place.</summary>
    internal static bool Replace(AeroShapeSetBuilder builder, Quaternion orientation, Vector3 position, int sourcePartIndex)
    {
        try
        {
            if (_parts is null || sourcePartIndex < 0 || sourcePartIndex >= _parts.Count) return false;
            Part wing = _parts[sourcePartIndex];
            // A landing gear's pod: a square-ended box to KSA, charged as a flat wall. The mod has its drag (GearDrag).
            if (GearDrag.Own && GearParts.Is(wing)) return true;
            // A procedural duct's collider is a stand-in box 3 x 1 x 1 m whatever the duct's shape: the same flat
            // wall, 1 m2 of it. Left out. What an intake costs in the air is in its engine's thrust already
            // (JetModel.Spec.Mach1, the air's own momentum).
            if (GearDrag.Own && DuctParts.Is(wing)) return true;
            if (!WingParts.Is(wing)) return false;
            // Where the part itself is: the stand-in sits at a fixed offset in the part, unturned.
            Span<ColliderModule> colliders = wing.SubtreeModules.Get<ColliderModule>();
            if (colliders.Length == 0) return false;
            var at = colliders[0].PositionPartAsmb;
            Vector3 partPosition = position - Vector3.Transform(new Vector3((float)at.X, (float)at.Y, (float)at.Z), orientation);

            // The mod flies its wings itself (WingFlight: lift with a stall, the section's camber, induced
            // drag, control surfaces), so KSA's aerodynamics gets nothing for a wing: the stand-in box is
            // dropped and no shape put in its place, or the wing's lift would be counted twice. The boxes
            // below are what KSA was given before WingFlight existed (KsaFliesWings), kept for a look at
            // the game's own answer for the same wing.
            if (!KsaFliesWings) return true;
            WingPanelShape s = WingParts.Shape(wing).Clamped();
            Matrix4x4 finish = s.Finish();
            Vector3 At(double eta, double xc) => Vector3.Transform(s.Place(eta, xc, 0.0), finish);
            for (int k = 0; k < Strips; k++)
            {
                double e0 = (double)k / Strips, e1 = (double)(k + 1) / Strips, mid = 0.5 * (e0 + e1);
                Vector3 le = At(mid, 0.0), te = At(mid, 1.0), inner = At(e0, 0.5), outer = At(e1, 0.5);
                float chord = Vector3.Distance(le, te), width = Vector3.Distance(inner, outer);
                if (chord < 1e-3f || width < 1e-3f) continue;
                // The box's axes: X along the chord, Y along the span here, Z across the thickness.
                Vector3 cx = Vector3.Normalize(le - te);
                Vector3 cz = Vector3.Normalize(Vector3.Cross(cx, outer - inner));
                Vector3 cy = Vector3.Cross(cz, cx);
                var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
                    cx.X, cx.Y, cx.Z, 0f, cy.X, cy.Y, cy.Z, 0f, cz.X, cz.Y, cz.Z, 0f, 0f, 0f, 0f, 1f)));
                // As thick as the section's mean, about 0.7 of its greatest thickness.
                var half = new Vector3(0.5f * chord, 0.5f * width, MathF.Max(0.005f, 0.5f * 0.7f * (float)s.Thickness * chord));
                Vector3 centre = 0.5f * (le + te);
                builder.Add(new AeroShape(AeroShapeKind.Box, Quaternion.Concatenate(turn, orientation), partPosition + Vector3.Transform(centre, orientation), half), sourcePartIndex);
            }
            return true;
        }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"wing aero shape failed, wings keep the stand-in box: {e}"); }
            return false;
        }
    }
}

[HarmonyPatch(typeof(AeroMeshSource), nameof(AeroMeshSource.Gather))]
internal static class WingAeroGatherHook
{
    [HarmonyPrefix]
    private static void Before(PartTree tree) => WingAero.Begin(tree);

    [HarmonyFinalizer]
    private static void After() => WingAero.End();
}

[HarmonyPatch(typeof(AeroShapeSetBuilder), nameof(AeroShapeSetBuilder.TryAdd))]
internal static class WingAeroShapeHook
{
    [HarmonyPrefix]
    private static bool Before(AeroShapeSetBuilder __instance, Quaternion orientation, Vector3 position, int sourcePartIndex, ref bool __result)
    {
        if (!WingAero.Replace(__instance, orientation, position, sourcePartIndex)) return true;
        __result = true;
        return false;
    }
}
