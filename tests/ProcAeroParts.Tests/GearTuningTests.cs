using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using ProcAeroParts.Physics;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>The player's per-gear settings (GearTuning: brakes, steering, spring, damper, friction).</summary>
public class GearTuningTests
{
    private static GearRuntime Nose() => new(GearModel.For(new GearAssemblySpec(GearStyle.NoseForward, SteerDeg: 35)));

    /// <summary>Seconds to stop from 20 m/s under full brakes.</summary>
    private static float StopTime(GearRuntime rt)
    {
        float m = rt.Model.StaticLoad / Units.G;
        float sq = rt.Model.Oleo.StaticStroke(rt.Model.StaticLoad) + rt.Model.Tyre.RatedDeflection;
        float vx = 20f, dt = 1e-3f, t = 0f;
        for (int i = 0; i < 200; i++) rt.Step(dt, new GearRuntime.Contact(sq, Vector3.UnitX, Vector3.UnitY, new Vector3(vx, 0f, 0f)), false);
        while (vx > 0.2f && t < 120f)
        {
            var o = rt.Step(dt, new GearRuntime.Contact(sq, Vector3.UnitX, Vector3.UnitY, new Vector3(vx, 0f, 0f)), false, brake: 1f);
            vx += o.Force.X / m * dt;
            t += dt;
        }
        return t;
    }

    [Fact]
    public void BrakesOffRollsOnAndHalfBrakesTakeLonger()
    {
        var spec = new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn);
        float full = StopTime(new GearRuntime(GearModel.For(spec)));
        var half = new GearRuntime(GearModel.For(spec));
        half.Tuning.BrakeGain = 0.5f;
        var off = new GearRuntime(GearModel.For(spec));
        off.Tuning.Brakes = false;
        float tHalf = StopTime(half), tOff = StopTime(off);
        Assert.InRange(tHalf, 1.5f * full, 2.5f * full);
        // Only rolling resistance (1.5%): far longer than any braked stop.
        Assert.True(tOff > 10f * full, $"brakes off stopped in {tOff:F1} s against {full:F1} s braked");
    }

    /// <summary>The gear's design share dropped at a sink rate, the force held over the game's 1/60 s step.</summary>
    private static GearRuntime Dropped(float sink, bool breakable = true)
    {
        var rt = new GearRuntime(GearModel.For(new GearAssemblySpec(GearStyle.NoseForward)));
        rt.Tuning.Breakable = breakable;
        float m = rt.Model.StaticLoad / Units.G, dt = 1f / 60f, h = 0.01f, v = -sink;
        for (int i = 0; i < 60 * 4; i++)
        {
            var o = rt.Step(dt, new GearRuntime.Contact(-h, Vector3.UnitX, Vector3.UnitY, new Vector3(0f, v, 0f), m), false);
            v += (o.Force.Y / m - Units.G) * dt;
            h += v * dt;
            if (h < -2f) break;              // through the floor: the gear gave way
        }
        return rt;
    }

    [Fact]
    public void ADesignLandingHoldsAndAFarHarderOneBreaksTheGear()
    {
        var design = Dropped(3.05f);
        Assert.False(design.Broken, $"broke at the design sink rate, stress {design.PeakStress:F2}");
        var hard = Dropped(15f);
        Assert.True(hard.Broken, $"held at 15 m/s, stress {hard.PeakStress:F2}");
        // Broken, it carries nothing, until repaired.
        var o = hard.Step(1f / 60f, new GearRuntime.Contact(0.1f, Vector3.UnitX, Vector3.UnitY, Vector3.Zero), false);
        Assert.Equal(Vector3.Zero, o.Force);
        hard.Repair();
        o = hard.Step(1f / 60f, new GearRuntime.Contact(0.1f, Vector3.UnitX, Vector3.UnitY, Vector3.Zero), false);
        Assert.True(o.Force.Y > 0f);
        Assert.False(Dropped(15f, breakable: false).Broken);
    }

    [Fact]
    public void LowFrictionLimitsTheBrakes()
    {
        var spec = new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn);
        var ice = new GearRuntime(GearModel.For(spec));
        ice.Tuning.Friction = 0.25f;                       // mu 0.2: no more than 0.2 g
        Assert.True(StopTime(ice) > 20f / (0.21f * Units.G));
    }

    [Fact]
    public void SteeringOffInvertedAndLimited()
    {
        var rt = Nose();
        float Run(float cmd)
        {
            float a = 0f;
            for (int i = 0; i < 5000; i++) a = rt.Step(1e-3f, default, false, 0f, cmd).SteerAngleDeg;
            return a;
        }
        Assert.Equal(35f, Run(90f), 2);
        rt.Tuning.SteerInvert = true;
        Assert.Equal(-35f, Run(90f), 2);
        rt.Tuning.SteerInvert = false;
        rt.Tuning.SteerLimit = 0.4f;
        Assert.Equal(14f, Run(90f), 2);
        rt.Tuning.Steering = false;
        Assert.Equal(0f, Run(90f), 2);
    }

    [Fact]
    public void AStifferSpringSitsHigherAndDefaultsChangeNothing()
    {
        float Rest(float spring, float damper)
        {
            var rt = new GearRuntime(GearModel.For(new GearAssemblySpec(GearStyle.NoseForward)));
            rt.Tuning.Spring = spring;
            rt.Tuning.Damper = damper;
            float m = rt.Model.StaticLoad / Units.G, h = 0f, v = 0f, dt = 1e-3f;
            for (float t = 0; t < 8f; t += dt)
            {
                var o = rt.Step(dt, new GearRuntime.Contact(-h, Vector3.UnitX, Vector3.UnitY, new Vector3(0f, v, 0f)), false);
                v += (o.Force.Y / m - Units.G) * dt;
                h += v * dt;
            }
            Assert.True(MathF.Abs(v) < 0.05f, $"spring {spring}, damper {damper}: still moving at {v:F3} m/s");
            return rt.Stroke;
        }
        float design = Rest(1f, 1f);
        Assert.True(Rest(1.5f, 1f) < 0.9f * design);
        Assert.True(Rest(0.7f, 1f) > 1.05f * design);
        // The damper changes how it gets there, not where it rests.
        Assert.InRange(Rest(1f, 2f), 0.97f * design, 1.03f * design);
    }
}
