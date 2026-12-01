using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The air's drag on a landing gear and its pod, worked out by the mod and not by the game.
///
/// Why. KSA builds its aerodynamics from colliders (AeroMeshSource.Gather), and a gear's only collider
/// is its pod's box: a square-ended box the size of the whole pod. KSA's pressure law also treats any
/// speed under Mach 1.3 as Mach 1.3 (LocalInclinationLaw: mach = Max(mach, 1.3)), where a flat face
/// square to the flow is charged a pressure coefficient of 1.45 and the face behind it -0.59. So each
/// pod, stowed or not, was a flat wall with a drag coefficient of about 2 on its whole front.
///
/// The owner's craft that showed it (2026-11-25: "the engine i tested (2m turbojet, the long one)
/// seemed to be a bit underpowered, it couldn't get past about 160m/s", with full throttle, the gear
/// stowed and a nosecone): one c5 nose gear (pod front 2.21 x 1.25 m) and two nose gear (1.23 x 0.93 m
/// each), 5.1 m2 of front between them. At 160 m/s by the sea that is 160 kN, of the 226 kN the engine
/// gives with its afterburner. Its 130 m2 of wing cost 20 kN at the same speed.
///
/// What is done. The pod's box is left out of KSA's aerodynamics (WingAero.Replace drops it, as it
/// drops a wing's stand-in), and the gear gets a drag of the mod's own, against the flow, at the part:
///
///   - stowed, the pod is a fairing: 0.12 of its front area (a faired blister on a fuselage);
///   - down, the legs, wheels and open doors stand in the air: 0.70 of the same area, coming in with the
///     gear's travel;
///   - through the speed of sound the figure rises to three times as much by Mach 1.25, the wave drag
///     of a blunt-ended body, and stays there.
///
/// Read on the main thread once a step (Prepare), applied on the workers (Apply), as the wings are.
/// The box is still the pod's collider for contact: only the air no longer sees it.
/// </summary>
internal static class GearDrag
{
    /// <summary>True: the mod has the gear's drag and KSA's aerodynamics leaves the pods out.</summary>
    public static readonly bool Own = true;

    public const double StowedCd = 0.12, DownCd = 0.70, SupersonicTimes = 3.0;

    /// <param name="Point">Where the drag acts, craft axes, m.</param>
    /// <param name="Area">Drag coefficient times front area at low speed, m2.</param>
    public readonly record struct Pod(double3 Point, double Area);

    public static readonly ConcurrentDictionary<int, Pod[]> Pods = new();

    /// <summary>For the panel and the test log: the gear's drag at the last physics step, N.</summary>
    public static double LastDrag;

    private sealed class Front { public double Area = double.NaN; }
    private static readonly ConditionalWeakTable<Part, Front> Fronts = new();

    /// <summary>
    /// The pod's front area, m2: its box collider's two shorter sides (the box lies along the gear's
    /// own X, the way it rolls). A gear with no box has 0.3 m2, a bare leg and a wheel.
    /// </summary>
    public static double FrontArea(Part gear)
    {
        Front f = Fronts.GetValue(gear, _ => new Front());
        if (!double.IsNaN(f.Area)) return f.Area;
        double area = 0.0;
        Span<ColliderModule> colliders = gear.SubtreeModules.Get<ColliderModule>();
        for (int i = 0; i < colliders.Length; i++)
            if (colliders[i].ShapeTemplate is BoxColliderTemplate box)
            {
                double scale = colliders[i].Scale;
                area = Math.Max(area, (double)box.LengthY * (double)box.LengthZ * scale * scale);
            }
        return f.Area = area > 0.0 ? area : 0.3;
    }

    /// <summary>Main thread, once a physics step: every gear aboard, where it is and how far down.</summary>
    public static Pod[] Prepare(Vehicle vehicle)
    {
        if (!Own) return Array.Empty<Pod>();
        List<Pod>? list = null;
        foreach (var (part, _, unit) in GearParts.Gear(vehicle))
        {
            // Sequencer.Gear: 0 down and locked, 1 up and stowed.
            double down = 1.0 - Math.Clamp(unit.Runtime.Sequencer.Gear, 0f, 1f);
            (list ??= new List<Pod>()).Add(new Pod(part.PositionVehicleAsmb, FrontArea(part) * (StowedCd + (DownCd - StowedCd) * down)));
        }
        return list?.ToArray() ?? Array.Empty<Pod>();
    }

    /// <summary>Worker threads, every derivative: each gear's drag from the air it meets.</summary>
    public static void Apply(Pod[] pods, ref Disturbances result, double3 com, double3 airBody, double3 turnBody, double density, double soundSpeed)
    {
        double sum = 0.0;
        foreach (Pod p in pods)
        {
            double3 arm = p.Point - com;
            double3 v = airBody + double3.Cross(turnBody, arm);
            double speed = v.Length();
            if (speed < 1.0) continue;
            double mach = soundSpeed > 1.0 ? speed / soundSpeed : 0.0;
            double rise = 1.0 + (SupersonicTimes - 1.0) * Math.Clamp((mach - 0.85) / 0.4, 0.0, 1.0);
            double k = 0.5 * density * speed * p.Area * rise;
            result.AddForceBody(arm, v * -k);
            sum += k * speed;
        }
        LastDrag = sum;
    }
}
