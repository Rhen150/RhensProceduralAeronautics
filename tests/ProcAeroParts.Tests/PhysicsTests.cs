using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using ProcAeroParts.Physics;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>The gear's physics (Physics/GearPhysics.cs, docs/parts/17_gear_physics.md).</summary>
public class PhysicsTests
{
    public static IEnumerable<object[]> Gears() => new[]
    {
        new object[] { new GearAssemblySpec(GearStyle.NoseForward) },
        new object[] { new GearAssemblySpec(GearStyle.TrailingLink) },
        new object[] { new GearAssemblySpec(GearStyle.TwistAft) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Size: 1.15, Axles: 3, Stow: BogieStow.Turn) },
        new object[] { new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.C5, Load: 190000, StrokeIn: 25, Pressure: 2500, WheelScale: 2.8) },
    };

    [Theory]
    [MemberData(nameof(Gears))]
    public void StrutHoldsItsStaticLoadAtNineEleventhsOfItsStroke(GearAssemblySpec s)
    {
        var m = GearModel.For(s);
        float st = m.Oleo.StaticStroke(m.StaticLoad);
        Assert.Equal(9f / 11f * m.Oleo.Stroke, st, 3);
        Assert.Equal(m.StaticLoad, m.Oleo.Gas(st, 1f), m.StaticLoad * 1e-3f);
        // Static pressure is the spec's: 4x the extended.
        Assert.Equal(4f * m.Oleo.PExt * m.Oleo.Area, m.StaticLoad, m.StaticLoad * 1e-3f);
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void DropTestAtDesignSinkStaysInsideTheStrokeAndSettles(GearAssemblySpec s)
    {
        var m = GearModel.For(s);
        var (maxStroke, peak, maxTyre, settled) = m.Drop();
        Assert.True(maxStroke < m.Oleo.Stroke, $"bottomed: {maxStroke / m.Oleo.Stroke:P0} of the stroke");
        Assert.InRange(peak, 1.2f, 3.5f);
        Assert.True(maxTyre < 3f * m.Tyre.RatedDeflection, $"tyre to {maxTyre / m.Tyre.RatedDeflection:F1}x its rated deflection");
        // Lift equals weight, so the strut ends near full extension with only the wheel's own weight on it.
        Assert.InRange(settled, -0.02f * m.Oleo.Stroke, 0.5f * m.Oleo.Stroke);
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void TyreCarriesItsRatedLoadAtItsRatedDeflection(GearAssemblySpec s)
    {
        var t = GearModel.For(s).Tyre;
        Assert.Equal(t.RatedLoad, t.Normal(t.RatedDeflection), t.RatedLoad * 1e-3f);
        Assert.Equal(0f, t.Normal(-0.01f));
        Assert.True(t.Normal(2f * t.RatedDeflection) > t.Normal(t.RatedDeflection));
    }

    [Fact]
    public void GripNeverExceedsTheFrictionLimit()
    {
        var t = GearModel.For(new GearAssemblySpec(GearStyle.NoseForward)).Tyre;
        for (float sr = -1f; sr <= 1f; sr += 0.05f)
            for (float sa = -0.5f; sa <= 0.5f; sa += 0.05f)
            {
                var (fx, fy) = t.Grip(1000f, sr, sa);
                Assert.True(MathF.Sqrt(fx * fx + fy * fy) <= t.Mu * 1000f * 1.0001f);
            }
        var (pfx, _) = t.Grip(1000f, 0.1f, 0f);
        Assert.True(pfx > 0.9f * t.Mu * 1000f, "near-peak grip at 10% slip");
    }

    [Fact]
    public void BrakesStopAtHalfAGWithMargin()
    {
        var m = GearModel.For(new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn));
        Assert.NotNull(m.Brake);
        float decel = m.Brake!.Torque(1f) / m.Tyre.LoadedRadius / m.Tyre.RatedLoad;
        Assert.Equal(0.6f, decel, 3);
        Assert.Equal(0f, m.Brake.Torque(-1f));
    }

    [Fact]
    public void SteeringIsRateLimitedAndStaysInItsTravel()
    {
        var st = new SteeringModel(70f, 30f);
        st.Update(90f, 1f);
        Assert.Equal(30f, st.AngleDeg, 3);
        for (int i = 0; i < 10; i++) st.Update(90f, 1f);
        Assert.Equal(70f, st.AngleDeg, 3);
    }

    [Fact]
    public void GearOnlyMovesWithTheDoorsOpenAndTheDoorsShutWhenStowed()
    {
        var q = new RetractSequencer(8f, 2f);
        float dt = 0.05f;
        for (float t = 0; t < 15f; t += dt)
        {
            float g0 = q.Gear;
            q.Update(true, dt);
            if (q.Gear != g0) Assert.Equal(1f, q.Doors);
        }
        Assert.Equal(1f, q.Gear);
        Assert.Equal(0f, q.Doors);
        for (float t = 0; t < 15f; t += dt)
        {
            float g0 = q.Gear;
            q.Update(false, dt);
            if (q.Gear != g0) Assert.Equal(1f, q.Doors);
        }
        Assert.Equal(0f, q.Gear);
        Assert.Equal(1f, q.Doors);
    }
}

/// <summary>Physics phase 2: the per-step runtime (Physics/GearRuntime.cs).</summary>
public class GearRuntimeTests
{
    [Fact]
    public void RestsOnTheGroundAtItsStaticStroke()
    {
        var rt = new GearRuntime(GearModel.For(new GearAssemblySpec(GearStyle.NoseForward)));
        float m = rt.Model.StaticLoad / Units.G;
        // Squeeze moves down as the body sinks: integrate the body's height h (squeeze = -h).
        float h = 0f, v = 0f, dt = 1e-3f;
        for (float t = 0; t < 6f; t += dt)
        {
            var o = rt.Step(dt, new GearRuntime.Contact(-h, Vector3.UnitX, Vector3.UnitY, new Vector3(0f, v, 0f)), false);
            v += (o.Force.Y / m - Units.G) * dt;
            h += v * dt;
        }
        float st = rt.Model.Oleo.StaticStroke(rt.Model.StaticLoad);
        Assert.InRange(rt.Stroke, 0.9f * st, 1.1f * st);
        Assert.True(MathF.Abs(v) < 0.02f, $"still moving at {v:F3} m/s");
    }

    [Fact]
    public void BrakingFromThirtyMetresASecondStopsTheWheel()
    {
        var spec = new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn);
        var rt = new GearRuntime(GearModel.For(spec));
        float m = rt.Model.StaticLoad / Units.G;
        float sq = rt.Model.Oleo.StaticStroke(rt.Model.StaticLoad) + rt.Model.Tyre.RatedDeflection;
        float vx = 30f, dt = 1e-3f, t = 0f;
        // Rolling, then full brakes.
        for (int i = 0; i < 200; i++) rt.Step(dt, new GearRuntime.Contact(sq, Vector3.UnitX, Vector3.UnitY, new Vector3(vx, 0f, 0f)), false);
        while (vx > 0.2f && t < 60f)
        {
            var o = rt.Step(dt, new GearRuntime.Contact(sq, Vector3.UnitX, Vector3.UnitY, new Vector3(vx, 0f, 0f)), false, brake: 1f);
            vx += o.Force.X / m * dt;
            t += dt;
        }
        // 0.5 g brakes (x 1.2) under a 0.8 friction limit: about 30 / (0.6 g) = 5 s, never faster than mu g allows.
        Assert.InRange(t, 30f / (0.8f * Units.G), 30f / (0.4f * Units.G));
    }

    [Fact]
    public void ARetractedGearCarriesNothing()
    {
        var rt = new GearRuntime(GearModel.For(new GearAssemblySpec(GearStyle.NoseForward)));
        for (int i = 0; i < 20000; i++) rt.Step(1e-3f, new GearRuntime.Contact(0.1f, Vector3.UnitX, Vector3.UnitY, Vector3.Zero), true);
        var o = rt.Step(1e-3f, new GearRuntime.Contact(0.1f, Vector3.UnitX, Vector3.UnitY, Vector3.Zero), true);
        Assert.Equal(Vector3.Zero, o.Force);
        Assert.Equal(1f, o.Gear);
        Assert.Equal(0f, o.Doors);
    }

    [Fact]
    public void SideslipPushesBackAcrossTheWheel()
    {
        var rt = new GearRuntime(GearModel.For(new GearAssemblySpec(GearStyle.NoseForward)));
        float sq = rt.Model.Oleo.StaticStroke(rt.Model.StaticLoad) + rt.Model.Tyre.RatedDeflection;
        GearRuntime.Output o = default;
        for (int i = 0; i < 200; i++) o = rt.Step(1e-3f, new GearRuntime.Contact(sq, Vector3.UnitX, Vector3.UnitY, new Vector3(20f, 0f, 2f)), false);
        Assert.True(o.Force.Z < 0f, $"side force {o.Force.Z}");
    }

    /// <summary>
    /// The in-game failure of 2026-11-20 (a 549 kg test craft on three gears sized for 4 t): KSA applies
    /// the force once per 1/60 s step, and the stiff, undamped tyre bounced the craft from gear to gear.
    /// A light craft's share dropped onto one gear, force held over each 1/60 s step, must settle.
    /// </summary>
    [Fact]
    public void ALightCraftSettlesAtSixtyHertz()
    {
        var rt = new GearRuntime(GearModel.For(new GearAssemblySpec(GearStyle.TrailingLink)));
        float m = 183f, dt = 1f / 60f;
        float h = 0.3f, v = 0f;                    // the tyre's bottom above the ground, m; up positive
        float maxV = 0f;
        for (int i = 0; i < 60 * 8; i++)
        {
            var o = rt.Step(dt, new GearRuntime.Contact(-h, Vector3.UnitX, Vector3.UnitY, new Vector3(0f, v, 0f), m), false);
            v += (o.Force.Y / m - Units.G) * dt;
            h += v * dt;
            if (i > 60 * 5) maxV = MathF.Max(maxV, MathF.Abs(v));
        }
        Assert.True(maxV < 0.05f, $"still moving at {maxV:F2} m/s after 5 s");
        Assert.True(h < 0f && h > -0.1f, $"resting {-h * 100:F1} cm into the tyre");
    }

    /// <summary>
    /// The in-game tow of 2026-11-20 at the game's step: a light craft's share on one gear, towed at
    /// 1.5 m/s/s along the wheel, must speed up at nearly that (the wheels roll; their spin-up and the
    /// rolling resistance take a little), and stay finite throughout.
    /// </summary>
    [Fact]
    public void ALightCraftRollsWhenTowedAtSixtyHertz()
    {
        var rt = new GearRuntime(GearModel.For(new GearAssemblySpec(GearStyle.TrailingLink)));
        float m = 183f, dt = 1f / 60f;
        float h = -0.005f, vy = 0f, vx = 0f;
        for (int i = 0; i < 60 * 3; i++)
        {
            var o = rt.Step(dt, new GearRuntime.Contact(-h, Vector3.UnitX, Vector3.UnitY, new Vector3(vx, vy, 0f), m), false);
            Assert.True(float.IsFinite(o.Force.X) && float.IsFinite(o.Force.Y) && float.IsFinite(rt.Spin), $"not finite at step {i}");
            vy += (o.Force.Y / m - Units.G) * dt;
            h += vy * dt;
            vx += (o.Force.X / m + 1.5f) * dt;
        }
        float accel = vx / 3f;
        Assert.InRange(accel, 1.2f, 1.5f);
    }
}
