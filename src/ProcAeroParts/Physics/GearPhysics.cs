using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;

namespace ProcAeroParts.Physics;

/// <summary>
/// The gear's physics, game-free (Rhen, 2026-11-19: "usable and polished landing gear with proper
/// physics"; KSA itself stays closed until the GPU is free, so this is built and tested offline and
/// the mod calls it). docs/parts/17_gear_physics.md. SI units throughout.
///
/// Each gear's model comes from the same spec its mesh does: the oleo from its static load, stroke and
/// static pressure (the piston the mesh draws is the area that pressure needs); the tyres from the
/// wheel the mesh draws (outer and loaded radius); the wheel count; the steering angle.
/// </summary>
public static class Units
{
    public const float Lbf = 4.448222f, Inch = 0.0254f, Psi = 6894.757f, G = 9.80665f;
}

/// <summary>
/// The oleo-pneumatic strut: a gas spring (polytropic) and an orifice damper (force with the square of
/// the closing speed, stiffer on rebound), with hard end stops.
///
/// Gas: pressure P_ext fully extended over the volume V0, compressed by the piston (area A) through
/// the stroke s: P = P_ext (V0 / (V0 - A s))^n, n = 1 statically and 1.1 in a landing. Sized by the
/// usual ratios: the static pressure (the spec's) is 4 times the extended, the fully compressed 3 times
/// the static; so V0 = 12 A S / 11 and the strut sits at 9/11 (82%) of its stroke under its static load.
///
/// Orifice: sized so a landing at the design sink speed (3.05 m/s, FAR 25.473) is taken by the stroke
/// at 80% efficiency: the load factor that needs is N = v^2 / (2 g eta S), and the damper gives N W at
/// v: K = N W / v^2. Rebound three times stiffer (the snubber); a small linear term settles it at rest.
/// </summary>
public sealed record OleoModel(float Area, float Stroke, float V0, float PExt, float Kd, float KdRebound, float CLin)
{
    public const float DesignSink = 3.05f, Efficiency = 0.8f;

    public static OleoModel From(OleoSpec s)
    {
        float a = MathF.PI / 4f * MathF.Pow(s.PistonD * Units.Inch, 2f);
        float stroke = (float)s.Stroke * Units.Inch;
        float w = (float)s.StaticLoad * Units.Lbf;
        float pStatic = w / a;                          // the area is load / pressure, so this is the spec's pressure
        float v0 = 12f * a * stroke / 11f;
        float n = DesignSink * DesignSink / (2f * Units.G * Efficiency * stroke);
        float kd = n * w / (DesignSink * DesignSink);
        float m = w / Units.G;
        float kStatic = StaticStiffness(a, v0, pStatic / 4f, 9f / 11f * stroke);
        return new OleoModel(a, stroke, v0, pStatic / 4f, kd, 3f * kd, 2f * 0.15f * MathF.Sqrt(kStatic * m));
    }

    private static float StaticStiffness(float a, float v0, float pExt, float s) => pExt * a * a * v0 / ((v0 - a * s) * (v0 - a * s));

    /// <summary>The gas force at stroke s (0 extended, Stroke compressed), polytropic exponent n.</summary>
    public float Gas(float s, float n = 1.1f)
    {
        float vol = MathF.Max(V0 - Area * Math.Clamp(s, 0f, Stroke), 0.02f * V0);
        return PExt * Area * MathF.Pow(V0 / vol, n);
    }

    /// <summary>The strut's force (pushing the wheel down, the airframe up) at stroke s and closing speed v (positive compressing).</summary>
    public float Force(float s, float v, float n = 1.1f)
    {
        float f = Gas(s, n) + CLin * v + (v > 0 ? Kd : -KdRebound) * v * v;
        // End stops: very stiff and well damped past either end.
        float k = 50f * Gas(Stroke, n) / MathF.Max(Stroke, 1e-3f);
        if (s < 0f) f += k * s * 10f;                   // past full extension the strut pulls back (topping)
        if (s > Stroke) f += k * (s - Stroke) + 0.2f * k * MathF.Sqrt(Stroke) * MathF.Max(v, 0f);
        return MathF.Max(f, s < 0f ? f : 0f);
    }

    /// <summary>The stroke at which the gas alone holds <paramref name="load"/> (static, n = 1).</summary>
    public float StaticStroke(float load)
    {
        float v = PExt * Area * V0 / MathF.Max(load, 1e-3f);    // P_ext A V0 / (V0 - A s) = load
        return Math.Clamp((V0 - v) / Area, 0f, Stroke);
    }
}

/// <summary>
/// A tyre: radial load against deflection, and grip. The load at a deflection follows a 1.25 power
/// through the rated point (the wheel's share of the gear's static load at the drawn wheel's deflection,
/// outer radius less loaded radius), stiffening to the rim. Grip: a simplified Magic Formula
/// (B 10, C 1.9, E 0.97) on slip ratio and slip angle, combined on a friction ellipse, peak mu 0.8
/// (dry runway). Rolling resistance 1.5% of the load; the wheel's inertia from its size.
/// </summary>
public sealed record TyreModel(float Radius, float LoadedRadius, float RatedLoad, float Width, float Mu = 0.8f, float Rolling = 0.015f)
{
    public float RatedDeflection => MathF.Max(1e-4f, Radius - LoadedRadius);

    /// <summary>
    /// Spin inertia: a tyre and wheel of 0.25% of the tyre's rated load in mass (a 737 main tyre is about
    /// 41 kg for some 20 t; this was 6% until the in-game tow of 2026-11-20 showed the wheels' spin-up
    /// eating most of the push), as a thick ring.
    /// </summary>
    public float Inertia => 0.0025f * RatedLoad / Units.G * 0.8f * Radius * Radius;

    public static TyreModel From(WheelSpec w, float k, float ratedLoad) =>
        new((float)w.TyreOD / 2f * k * Units.Inch, (float)w.StaticLoadedRadius * k * Units.Inch, ratedLoad, (float)w.SectionWidth * k * Units.Inch);

    public float Normal(float deflection)
    {
        if (deflection <= 0f) return 0f;
        float x = deflection / RatedDeflection;
        float f = RatedLoad * MathF.Pow(x, 1.25f);
        // Bottoming on the rim (at about three times the rated deflection).
        if (x > 3f) f += 20f * RatedLoad * (x - 3f);
        return f;
    }

    private static float Mf(float slip, float b) => MathF.Sin(1.9f * MathF.Atan(b * slip - 0.97f * (b * slip - MathF.Atan(b * slip))));

    /// <summary>Longitudinal and lateral force for a load, slip ratio and slip angle (radians), on a friction ellipse.</summary>
    public (float Fx, float Fy) Grip(float fz, float slipRatio, float slipAngle)
    {
        if (fz <= 0f) return (0f, 0f);
        float fx = Mf(slipRatio, 10f), fy = -Mf(MathF.Tan(slipAngle), 8f);
        float mag = MathF.Sqrt(fx * fx + fy * fy);
        if (mag > 1f) { fx /= mag; fy /= mag; }
        return (Mu * fz * fx, Mu * fz * fy);
    }
}

/// <summary>
/// Brakes: torque up to the most that stops the wheel's share of the static load at 0.5 g (with margin 1.2), proportional to the command.
///
/// Every gear has them now (Rhen, 2026-11-25: "the brakes need some work"). Before, the nose gears had none, and
/// a craft that stands on nose gear all round, as his spaceplane does, had no wheel brakes at all. Fitted says
/// whether the gear is one drawn with brakes; one that is not still brakes, except where it is a craft's
/// steering gear at the front (GearParts.Step).
///
/// And the brake is as strong as the load the wheel carries, not only as the load the gear was drawn for
/// (LoadShare): a light gear under a heavy craft had a brake sized for a tenth of what stood on it.
/// </summary>
public sealed record BrakeModel(float MaxTorque, bool Fitted = true)
{
    /// <summary>The share of the load a wheel carries that its brake can hold along the ground: 0.5 g with the margin of 1.2.</summary>
    public const float LoadShare = 0.6f;

    public static BrakeModel For(TyreModel t, bool fitted = true) => new(1.2f * 0.5f * t.RatedLoad * t.LoadedRadius, fitted);
    public float Torque(float command) => Math.Clamp(command, 0f, 1f) * MaxTorque;
}

/// <summary>Nose-wheel steering: the angle chases the command at a limited rate, inside the gear's travel; free to castor when unpowered.</summary>
public sealed class SteeringModel
{
    public float MaxDeg { get; }
    public float RateDegPerSec { get; }
    public float AngleDeg { get; private set; }

    public SteeringModel(float maxDeg, float rateDegPerSec = 30f) { MaxDeg = maxDeg; RateDegPerSec = rateDegPerSec; }

    public float Update(float commandDeg, float dt)
    {
        float target = Math.Clamp(commandDeg, -MaxDeg, MaxDeg);
        float step = RateDegPerSec * dt;
        AngleDeg += Math.Clamp(target - AngleDeg, -step, step);
        return AngleDeg;
    }
}

/// <summary>
/// Gear and door sequencing, as the animation runs it: retracting, the doors (already open with the
/// gear down) stay open while the gear swings up, then shut; extending, the doors open first, then the
/// gear swings down, and the doors stay open. A command reversing mid-way turns the motion round from
/// where it is. The gear only moves with the doors fully open.
/// </summary>
public sealed class RetractSequencer
{
    public float GearSeconds { get; }
    public float DoorSeconds { get; }
    /// <summary>0 down and locked, 1 up and stowed.</summary>
    public float Gear { get; private set; }
    /// <summary>0 shut, 1 open.</summary>
    public float Doors { get; private set; } = 1f;

    public RetractSequencer(float gearSeconds, float doorSeconds) { GearSeconds = gearSeconds; DoorSeconds = doorSeconds; }

    /// <summary>Puts the gear straight at one end, with no motion: up with the doors shut, or down with them open (a craft loaded from a save).</summary>
    public void Snap(bool up)
    {
        Gear = up ? 1f : 0f;
        Doors = up ? 0f : 1f;
    }

    public void Update(bool up, float dt)
    {
        float g = dt / GearSeconds, d = dt / DoorSeconds;
        if (up)
        {
            if (Gear < 1f)
            {
                if (Doors < 1f) Doors = MathF.Min(1f, Doors + d);   // reversing an extension: doors open first
                else Gear = MathF.Min(1f, Gear + g);
            }
            else Doors = MathF.Max(0f, Doors - d);
        }
        else
        {
            if (Doors < 1f) Doors = MathF.Min(1f, Doors + d);
            else Gear = MathF.Max(0f, Gear - g);
        }
    }
}

/// <summary>One gear's physics: its strut, tyres and wheel count, brakes, steering, sequencing.</summary>
public sealed record GearModel(OleoModel Oleo, TyreModel Tyre, int Wheels, BrakeModel? Brake, float SteerMaxDeg, float StaticLoad, float RetractSeconds, float DoorSeconds)
{
    /// <summary>The model for a gear assembly, from the same plan its mesh is built from.</summary>
    public static GearModel For(GearAssemblySpec s)
    {
        // The strut, wheels and tyres only: they come out of the plan the same with or without the compact
        // mounts, which move only the drag brace and the actuator. A spec with no stored mount layout
        // (GearMountsPresets) searched for one here, minutes on the game's main thread: the cockpits' gear halves
        // ask for the twist gear at 0.65 times their diameter, and the first module part placed in the editor
        // froze the game (Rhen, 2026-12-08, "a crash with one of the dual fuselage structural frame pieces").
        var g = GearAssembly.Plan(s with { CompactMounts = false });
        // The trailing-link and twist-knuckle gears have no oleo of their own in the plan: an equivalent
        // strut sized as the oleo gear of the same size would be.
        float k = (float)s.Size;
        var os = g.Oleo ?? new OleoSpec(9000 * k * k, 10 * k, 1500);
        var oleo = OleoModel.From(os);
        int wheels = Math.Max(1, g.Wheels.Count);
        float w = (float)os.StaticLoad * Units.Lbf;
        var wheel = g.WheelBase ?? WheelSpec.Nose500x5;
        var tyre = TyreModel.From(wheel, g.WheelK, w / wheels);
        bool braked = g.WheelBase?.Brake ?? false;
        // Retraction: about 6 s on a light gear, up to 12 s on the heaviest (scales with the strut's size).
        float retract = Math.Clamp(6f * MathF.Sqrt(oleo.Stroke / (10f * Units.Inch)), 6f, 12f);
        return new GearModel(oleo, tyre, wheels, BrakeModel.For(tyre, braked), (float)s.SteerDeg, w, retract, 2f);
    }

    /// <summary>
    /// A drop test (FAR 25.473): the gear's share of the aircraft (static load / g) and the unsprung parts
    /// (wheels and piston, 10% of that) dropped onto the ground at <paramref name="sink"/>, wing lift equal
    /// to weight throughout. Returns the deepest stroke, the peak ground load over the static load, the
    /// deepest tyre deflection, and where the strut settles.
    /// </summary>
    public (float MaxStroke, float PeakFactor, float MaxTyre, float Settled) Drop(float sink = OleoModel.DesignSink, float seconds = 3f, float dt = 2e-5f)
        => Drop(sink, seconds, dt, null, 0f);

    /// <summary>
    /// The drop test's stroke, sampled every 1/<paramref name="fps"/> s from touchdown (for the touchdown
    /// animation). After the first second the wing's lift fades over two seconds, so the aircraft
    /// settles onto the gear at its static stroke, as after a real landing.
    /// </summary>
    public List<float> DropTrace(float fps = 24f, float seconds = 4f)
    {
        var trace = new List<float>();
        Drop(OleoModel.DesignSink, seconds, 2e-5f, trace, 1f / fps, liftFades: true);
        return trace;
    }

    private (float MaxStroke, float PeakFactor, float MaxTyre, float Settled) Drop(float sink, float seconds, float dt, List<float>? trace, float every, bool liftFades = false)
    {
        float nextSample = 0f;
        float m = StaticLoad / Units.G, mu = 0.1f * m;
        // Positions: upper mass yb, wheel axle yw (up positive); stroke = (yw - yb) + extended length.
        float yw = Tyre.Radius + 1e-4f, yb = yw;           // axle just above contact, strut fully extended
        float vb = -sink, vw = -sink;
        float maxS = 0f, peak = 0f, maxT = 0f;
        for (float t = 0f; t < seconds; t += dt)
        {
            float s = yw - yb, sv = vw - vb;              // stroke and its closing speed
            float fo = Oleo.Force(s, sv);
            float def = Tyre.Radius - yw;
            float ft = Wheels * Tyre.Normal(def) + (def > 0 ? 0.02f * MathF.Sqrt(Wheels * Tyre.RatedLoad / Tyre.RatedDeflection * mu) * MathF.Max(-vw, 0f) : 0f);
            // Upper mass: weight, lift (= weight), strut pushing up. Wheel: weight, strut pushing down, ground pushing up.
            float lift = liftFades ? Math.Clamp(1f - (t - 1f) / 2f, 0f, 1f) : 1f;
            float ab = fo / m - (1f - lift) * Units.G;
            float aw = (-fo + ft) / mu - Units.G;
            vb += ab * dt; vw += aw * dt;
            yb += vb * dt; yw += vw * dt;
            maxS = MathF.Max(maxS, s); peak = MathF.Max(peak, ft / StaticLoad); maxT = MathF.Max(maxT, def);
            if (trace != null && t >= nextSample) { trace.Add(MathF.Max(0f, yw - yb)); nextSample += every; }
        }
        return (maxS, peak, maxT, yw - yb);
    }
}
