using System.Numerics;

namespace ProcAeroParts.Physics;

/// <summary>
/// Physics phase 2: one gear's state from step to step, for the game to call each physics step
/// (docs/parts/17_gear_physics.md). The game supplies, per step, the gear's attachment frame and what
/// is under it; this returns the force to apply to the vehicle at the gear's contact point and the
/// strut's stroke and wheel spin (to pose the mesh: GearAssembly.Pose's compression and spin).
///
/// The strut and its tyres are massless in series (the usual game treatment; the unsprung mass is
/// small next to the vehicle's): along the strut's axis the total squeeze (how far the ground is
/// inside the fully extended, unloaded wheel) splits into stroke s and tyre deflection d with the strut's
/// force equal to the tyres' (all wheels share the load equally): F_oleo(s, ds/dt) = n F_tyre(d),
/// s + d = squeeze. Solved by bisection on s. Then the grip: slip ratio from the wheel's spin and the
/// contact's speed along the wheel, slip angle from the speed across it; the wheel's spin integrates
/// the grip's torque, the brake and rolling resistance.
/// </summary>
/// <summary>
/// What a player may change on one gear in flight, as on a KSP gear's right-click menu (Rhen,
/// 2026-11-22: "the same functionality as landing gear in KSP", lights excepted): brakes on or off and
/// their strength, steering on or off, reversed, and how much of its travel it uses, and the spring,
/// damper and tyre friction as multiples of the design values. All at 1 (the defaults) the gear
/// behaves exactly as designed.
/// </summary>
public sealed class GearTuning
{
    public bool Brakes = true;
    /// <summary>Brake torque as a multiple of the design maximum (KSP: 0 to 200%).</summary>
    public float BrakeGain = 1f;
    public bool Steering = true;
    public bool SteerInvert;
    /// <summary>The share of the gear's steering travel in use (0 to 1).</summary>
    public float SteerLimit = 1f;
    public float Spring = 1f, Damper = 1f, Friction = 1f;
    /// <summary>The gear fails when overloaded (KSP's wheel stress); off, it never does.</summary>
    public bool Breakable = true;

    /// <summary>The steering command this gear follows, from the craft's command (degrees, positive left).</summary>
    public float Steer(float commandDeg, float maxDeg)
    {
        if (!Steering) return 0f;
        float lim = Math.Clamp(SteerLimit, 0f, 1f) * maxDeg;
        return Math.Clamp(SteerInvert ? -commandDeg : commandDeg, -lim, lim);
    }
}

public sealed class GearRuntime
{
    public GearModel Model { get; }
    public GearTuning Tuning { get; } = new();
    public RetractSequencer Sequencer { get; }
    public SteeringModel? Steering { get; }
    public float Stroke { get; private set; }
    public float TyreDeflection { get; private set; }
    /// <summary>Wheel spin, radians per second (positive rolling forward).</summary>
    public float Spin { get; private set; }

    /// <summary>
    /// The ground load at which the gear fails: 2.5 times the peak of its design drop (FAR 25.473's
    /// limit load at 3.05 m/s of sink; the usual ultimate factor is 1.5, raised after Rhen found
    /// the gear far too easy to break, 2026-11-23). Worked out on first use. A craft heavier than the
    /// gear was sized for raises it in proportion (see Step).
    /// </summary>
    public float UltimateLoad => _ultimate ??= UltimateFactor * Model.Drop().PeakFactor * Model.StaticLoad;
    private float? _ultimate;
    public const float UltimateFactor = 2.5f;
    /// <summary>How long the load must stay over the limit before the gear fails (one hard step of the game's 1/60 s is not a failure).</summary>
    public const float OverloadSeconds = 0.05f;
    private float _overload;
    private float _carried = float.NaN, _standing = float.NaN;
    /// <summary>The most a gear pushes on the craft, as a multiple of the weight it carries.</summary>
    public const float MaxLoadFactor = 3.5f;
    /// <summary>How long the measure of the gear's standing load takes to follow it, s: long against a landing, so an impact is judged against what the gear stood under before it.</summary>
    public const float StandingSeconds = 5f;
    /// <summary>How long the measure of what the gear carries takes to follow the load, s.</summary>
    public const float CarriedSeconds = 0.5f;
    /// <summary>The multiple the gear has put on its own gas spring because it is loaded past its design (1 when it is not).</summary>
    public float AutoSpring { get; private set; } = 1f;
    /// <summary>The mass this gear has been carrying lately, kg.</summary>
    public float CarriedMass => float.IsNaN(_carried) ? 0f : _carried;
    private bool _locked = true;
    private float _engage;
    /// <summary>How fast a gear locked down into the ground takes its load up: this share of what is left per second, between the two speeds (m/s).</summary>
    public const float EngageRate = 1.5f, EngageMinSpeed = 0.05f, EngageMaxSpeed = 0.5f;
    /// <summary>The highest ground load so far as a share of <see cref="UltimateLoad"/> (KSP's wheel stress); back to 0 on <see cref="Repair"/>.</summary>
    public float PeakStress { get; private set; }
    /// <summary>The gear has failed: it carries nothing until repaired.</summary>
    public bool Broken { get; private set; }

    /// <summary>Marks the gear failed (a craft loaded with a broken gear).</summary>
    public void Break() => Broken = true;

    public void Repair()
    {
        Broken = false;
        _overload = 0f;
        PeakStress = 0f;
    }

    public GearRuntime(GearModel model)
    {
        Model = model;
        Sequencer = new RetractSequencer(model.RetractSeconds, model.DoorSeconds);
        Steering = model.SteerMaxDeg > 0 ? new SteeringModel(model.SteerMaxDeg) : null;
    }

    /// <summary>What is under the gear this step.</summary>
    /// <param name="Squeeze">How far the ground is inside the fully extended, unloaded wheel, along the strut (metres; 0 or less: in the air).</param>
    /// <param name="Forward">The wheel's rolling direction (unit, in the ground plane, after steering is applied by the caller or by <see cref="SteerAngleDeg"/>).</param>
    /// <param name="Normal">The ground's normal (unit).</param>
    /// <param name="ContactVelocity">The vehicle's velocity at the contact point relative to the ground (m/s).</param>
    /// <param name="MassShare">The craft's mass this gear carries, kg (its total over the gear down); 0 if unknown (the gear's own design share is used).</param>
    public readonly record struct Contact(float Squeeze, Vector3 Forward, Vector3 Normal, Vector3 ContactVelocity, float MassShare = 0f);

    public readonly record struct Output(Vector3 Force, float Stroke, float Spin, float SteerAngleDeg, float Gear, float Doors);

    /// <summary>The steering angle now (degrees), for the caller to turn the wheel's forward direction by.</summary>
    public float SteerAngleDeg => Steering?.AngleDeg ?? 0f;

    /// <summary>
    /// Taxi motors (Rhen, 2026-12-05: "can we make the gears driven with a taxi button"): a motor in every wheel,
    /// as the electric taxi systems fitted to airliners' main wheels. Each wheel pulls with up to TaxiTraction of
    /// the load it stands under, so a craft on level ground gains 1.5 m/s every second whatever it weighs and
    /// climbs a 10 % ramp. Full pull to half of TaxiSpeed, then constant power, then faded out over the last fifth
    /// so the craft settles just under TaxiSpeed. Asked to drive against the way the craft rolls, the motors slow it.
    /// </summary>
    public const float TaxiTraction = 0.15f, TaxiSpeed = 20f;

    /// <summary>The pull along the wheel one wheel's motor gives, N: <paramref name="drive"/> -1 to 1, the load on the wheel, the contact's speed along the wheel.</summary>
    public static float TaxiPull(float drive, float wheelLoad, float speedAlong)
    {
        drive = Math.Clamp(drive, -1f, 1f);
        if (drive == 0f || wheelLoad <= 0f) return 0f;
        float with = speedAlong * MathF.Sign(drive);                        // the speed the way the motor is asked to drive
        float power = MathF.Min(1f, 0.5f * TaxiSpeed / MathF.Max(MathF.Abs(speedAlong), 1e-3f));
        float fade = Math.Clamp((TaxiSpeed - with) / (0.2f * TaxiSpeed), 0f, 1f);
        return drive * TaxiTraction * wheelLoad * power * fade;
    }

    /// <param name="drive">The taxi motors' command, -1 (astern) to 1 (ahead along <see cref="Contact.Forward"/>); nothing while the brake is on.</param>
    public Output Step(float dt, Contact c, bool gearUp, float brake = 0f, float steerCommandDeg = 0f, float drive = 0f)
    {
        Sequencer.Update(gearUp, dt);
        // A gear that locks down already pressed into the ground (extended under a craft lying on its
        // belly) takes the load up gradually: the squeeze it locked with is given back at an easing
        // rate, so it lifts the craft instead of kicking it (Rhen, 2026-11-23: "when finishing their
        // extension they bounce").
        bool locked = Sequencer.Gear <= 0f;
        if (locked && !_locked) _engage = MathF.Max(0f, c.Squeeze);
        _locked = locked;
        if (_engage > 0f)
        {
            _engage = MathF.Max(0f, _engage - Math.Clamp(EngageRate * _engage, EngageMinSpeed, EngageMaxSpeed) * dt);
            c = c with { Squeeze = c.Squeeze - _engage };
        }
        Steering?.Update(Tuning.Steer(steerCommandDeg, Model.SteerMaxDeg), dt);
        if (!Tuning.Brakes) brake = 0f;
        // Only a gear down and locked carries load.
        if (Sequencer.Gear > 0f || c.Squeeze <= 0f || Broken)
        {
            _overload = 0f;
            float prev = Stroke;
            Stroke = MathF.Max(0f, Stroke - 2f * Model.Oleo.Stroke * dt);   // extends quickly when unloaded
            TyreDeflection = 0f;
            Spin *= MathF.Max(0f, 1f - 0.5f * dt);                             // spins down in the air
            if (brake > 0f) Spin = 0f;
            return new Output(Vector3.Zero, Stroke, Spin, SteerAngleDeg, Sequencer.Gear, Sequencer.Doors);
        }
        var oleo = Model.Oleo;
        var tyre = Tuning.Friction == 1f ? Model.Tyre : Model.Tyre with { Mu = Model.Tyre.Mu * MathF.Max(0f, Tuning.Friction) };
        // The strut's force with the player's spring and damper multiples: the part at rest (gas and
        // end stops) times the spring, what the closing speed adds times the damper.
        // With the gear's own stiffening on top (AutoSpring: see below), the damper going up with its root.
        float springMul = Tuning.Spring * AutoSpring, damperMul = Tuning.Damper * MathF.Sqrt(AutoSpring);
        bool tuned = springMul != 1f || damperMul != 1f;
        float Strut(float s, float v)
        {
            if (!tuned) return oleo.Force(s, v);
            float rest = oleo.Force(s, 0f);
            return MathF.Max(0f, springMul * rest + damperMul * (oleo.Force(s, v) - rest));
        }
        int n = Model.Wheels;
        float last = Stroke;
        // Split the squeeze: bisection on s in [0, min(squeeze, stroke + a margin)].
        float lo = 0f, hi = MathF.Min(c.Squeeze, oleo.Stroke * 1.05f);
        for (int i = 0; i < 40; i++)
        {
            float s = 0.5f * (lo + hi);
            float v = (s - last) / dt;
            float diff = Strut(s, v) - n * AutoSpring * tyre.Normal(c.Squeeze - s);
            if (diff > 0f) hi = s; else lo = s;
        }
        Stroke = 0.5f * (lo + hi);
        TyreDeflection = MathF.Max(0f, c.Squeeze - Stroke);
        // The tyre goes up with the strut (AutoSpring): a gear stiffened for its load is pumped up for it too.
        float fn = n * AutoSpring * tyre.Normal(TyreDeflection);
        // The game applies this force once per physics step (1/60 s). A tyre sized for its design load
        // is far stiffer than a light craft's share of mass can follow at that rate, and undamped it
        // bounces the craft from gear to gear (the in-game test, 2026-11-20). So: radial damping in the
        // tyre at 40% of critical for the mass it carries; and no more push than stops the contact's
        // closing speed in one step and holds twice the share's weight.
        var nrm0 = Vector3.Normalize(c.Normal);
        float vn = Vector3.Dot(c.ContactVelocity, nrm0);          // + moving away from the ground
        float share = c.MassShare > 0f ? c.MassShare : Model.StaticLoad / Units.G;
        // What this gear really carries, which is not an even share: a nose gear under the centre of
        // mass can hold two thirds of the craft and the mains the rest between them (Rhen's
        // FlyerTest_001, 2026-11-23: 320 kN on the nose gear of a 46 t craft whose even share is
        // 150 kN). The damping and the per-step limit below are sized to it, not to the even share:
        // limited to twice an even share's weight, that nose gear could not hold its own load and sat
        // on its stop, while the lightly loaded mains, damped for 15 t each, chattered on and off.
        if (float.IsNaN(_carried)) _carried = share;
        float carry = Math.Clamp(_carried, 0.2f * share, 6f * share);
        if (TyreDeflection > 0f)
        {
            // Taken implicitly (the force that holds at the end of the step, not at its start): a stiff
            // tyre under a light craft is past what an explicit 1/60 s step can follow, and it showed as
            // the craft stuttering up and down while driving (Rhen, 2026-11-23).
            float kTyre = 1.25f * fn / TyreDeflection;
            float kc = kTyre * dt + 2f * 0.4f * MathF.Sqrt(kTyre * carry);
            // The weight the gear stands under comes into it too: over the step that weight pushes the
            // contact down as the gear's force pushes it up, and left out, a gear at rest read a force
            // well under its load (a third under on Rhen's 46 t craft), so it sat deeper than its
            // true static stroke, on its stop, and two mains traded the load between them step by step.
            // Only as much weight as the gear's compression already answers for, so a tyre that barely
            // touches the ground is not handed its full share.
            float x = kc * dt / carry;
            fn = (fn - kc * vn + x * MathF.Min(fn, carry * Units.G)) / (1f + x);
        }
        // What the ground asks of the gear this step: no more than stops the contact's closing speed
        // in one step and holds twice the weight on it. The overload check below judges this.
        float demand = Math.Clamp(fn, 0f, MathF.Max(share, 2.5f * carry) * (MathF.Max(-vn, 0f) / dt + 2f * Units.G));
        fn = demand;
        // What the gear gives the craft: never more than MaxLoadFactor times the weight it carries.
        // "Stops the closing speed in one step" is 6 g for every metre a second, and KSA destroys a
        // whole vehicle whose filtered g-load passes its limit (PhysicsBubble.DetectStructuralFailure:
        // 50 g for a 5 m craft, falling with its size to 5 g). A 46 t craft rolling at 30 m/s was
        // destroyed outright by one such spike from a bump (Rhen, 2026-11-23: "the gear snags and
        // destroys the whole rocket"). A real gear's limit load factor is 2 to 3. Past it the strut and
        // tyre simply give way further; a blow too hard for them ends on the craft's own colliders.
        fn = MathF.Min(fn, MathF.Max(share, carry) * MaxLoadFactor * Units.G);
        _carried += (fn / Units.G - _carried) * MathF.Min(1f, dt / CarriedSeconds);
        // The same, followed over seconds: what the gear stands under, which a landing's half second does not move.
        if (float.IsNaN(_standing)) _standing = share;
        _standing += (fn / Units.G - _standing) * MathF.Min(1f, dt / StandingSeconds);
        // A gear loaded past what it was sized for stiffens itself, as KSP's wheels set their own
        // spring: while the strut rides deeper than its design static stroke the gas spring's
        // multiple creeps up (never past 8), and it eases back toward 1 when the load has gone. A
        // gear at or under its design load is left exactly as designed.
        float designStroke = oleo.StaticStroke(Model.StaticLoad);
        if (designStroke > 1e-3f)
        {
            float over = Stroke / designStroke;
            // (From just past the design stroke: an oleo stands at most of its stroke under its design
            // load, so a strut can be on its stop before it is 10 % deeper. Rhen's wide-body nose
            // gear stood at 47 cm of 48 under 250 kN and its tyre, flattened 16 cm over a bump at
            // 30 m/s, let the tyre's collider reach the runway: the snag that destroyed the craft.)
            if (over > 1.02f) AutoSpring = MathF.Min(8f, AutoSpring * (1f + dt * (0.2f + 2f * (over - 1f))));
            else if (over < 0.8f && AutoSpring > 1f) AutoSpring = MathF.Max(1f, AutoSpring * (1f - 0.5f * dt));
        }
        // Overload: over the ultimate load for long enough, the gear fails and carries nothing more.
        // Against the larger of the design load and what this craft puts on the gear: a craft heavier
        // than the gear was sized for must not break it by standing on it.
        float stress = demand / (UltimateLoad * MathF.Max(1f, MathF.Max(share, _standing) * Units.G / Model.StaticLoad));
        PeakStress = MathF.Max(PeakStress, stress);
        // Time over the limit, weighted by how far over: a load six times the limit for one step breaks
        // the gear as surely as one just over it for three (the per-step limit above now lets a hard
        // landing arrive in fewer steps than the count of steps alone would catch).
        _overload = stress > 1f ? _overload + dt * stress : 0f;
        if (Tuning.Breakable && _overload >= OverloadSeconds)
        {
            Broken = true;
            Spin = 0f;
            return new Output(Vector3.Zero, Stroke, Spin, SteerAngleDeg, Sequencer.Gear, Sequencer.Doors);
        }
        // Grip, per wheel then times n. Directions in the ground plane.
        var nrm = Vector3.Normalize(c.Normal);
        var fwd = Vector3.Normalize(c.Forward - nrm * Vector3.Dot(c.Forward, nrm));
        var side = Vector3.Cross(nrm, fwd);
        float vx = Vector3.Dot(c.ContactVelocity, fwd), vy = Vector3.Dot(c.ContactVelocity, side);
        float r = tyre.LoadedRadius;
        float denom = MathF.Max(MathF.Abs(vx), 0.5f);                 // a floor keeps slip finite at a standstill
        float slip = (Spin * r - vx) / denom;
        float angle = MathF.Atan2(vy, MathF.Max(MathF.Abs(vx), 0.5f));
        var (gx, gy) = tyre.Grip(fn / n, slip, angle);
        // At very low speed, grip acts as a damper that brings the contact to rest (no creep on a slope).
        float creep = Math.Clamp(MathF.Max(MathF.Abs(vx), MathF.Abs(vy)) / 0.5f, 0f, 1f);
        float holdX = -vx / 0.5f * tyre.Mu * fn / n, holdY = -vy / 0.5f * tyre.Mu * fn / n;
        if (brake > 0.5f || MathF.Abs(vy) > 0f) gy = creep * gy + (1f - creep) * Math.Clamp(holdY, -tyre.Mu * fn / n, tyre.Mu * fn / n);
        float fzW = fn / n, limit = tyre.Mu * fzW, rolling = vx / r;
        float rollingDrag = -MathF.Sign(vx) * tyre.Rolling * fzW;
        float newSpin;
        if (brake <= 0f)
        {
            // A free wheel (implicit, stable at the game's 1/60 s step with a light wheel: the in-game
            // test of 2026-11-20): the grip along the wheel is just what brings it to rolling with the
            // ground this step, within friction; rolling resistance on top.
            float need = -tyre.Inertia * (rolling - Spin) / (r * dt);
            float scale = MathF.Sqrt(MathF.Max(0f, 1f - MathF.Min(1f, MathF.Abs(gy) / MathF.Max(limit, 1e-6f)) * MathF.Min(1f, MathF.Abs(gy) / MathF.Max(limit, 1e-6f))));
            float lim = limit * scale;
            gx = Math.Clamp(need, -lim, lim);
            newSpin = Spin + (-gx * r) / tyre.Inertia * dt;
            if (MathF.Abs(gx) < lim) newSpin = rolling;
            gx += rollingDrag;
            // The taxi motor's pull, within what the tyre still grips.
            if (drive != 0f) gx = Math.Clamp(gx + TaxiPull(drive, fzW, vx), -lim, lim);
        }
        else
        {
            // Braking, quasi-static (stable at the game's step): if the brake holds more than the tyre
            // grips, the wheel locks and skids at the Magic Formula's sliding friction; otherwise it rolls
            // and puts the brake's torque on the ground.
            // as strong as the load on the wheel now asks for, where that is more than the gear was drawn for
            float tb = Model.Brake is null ? 0f : MathF.Max(Model.Brake.Torque(brake), brake * BrakeModel.LoadShare * fzW * r) * MathF.Max(0f, Tuning.BrakeGain);
            float scale = MathF.Sqrt(MathF.Max(0f, 1f - MathF.Min(1f, MathF.Abs(gy) / MathF.Max(limit, 1e-6f)) * MathF.Min(1f, MathF.Abs(gy) / MathF.Max(limit, 1e-6f))));
            if (tb / r >= limit * scale)
            {
                var (sx, sy) = tyre.Grip(fzW, -MathF.Sign(vx), angle);
                gx = sx; gy = sy;
                newSpin = 0f;
            }
            else
            {
                gx = -MathF.Sign(vx) * tb / r + rollingDrag;
                newSpin = rolling;
            }
        }
        // The brake can stop the wheel but not turn it backwards.
        if (MathF.Sign(newSpin) != MathF.Sign(Spin) && Spin != 0f && brake > 0f) newSpin = 0f;
        Spin = float.IsFinite(newSpin) ? newSpin : rolling;
        if (brake > 0.5f && MathF.Abs(vx) < 0.5f) gx = (1f - creep) * Math.Clamp(holdX, -tyre.Mu * fn / n, tyre.Mu * fn / n) + creep * gx;
        var force = nrm * fn + (fwd * gx + side * gy) * n;
        return new Output(force, Stroke, Spin, SteerAngleDeg, Sequencer.Gear, Sequencer.Doors);
    }

    /// <summary>The stroke as GearAssembly.Pose's compression (0 extended, 1 fully compressed).</summary>
    public float Compression => Model.Oleo.Stroke > 0 ? Math.Clamp(Stroke / Model.Oleo.Stroke, 0f, 1f) : 0f;
}
