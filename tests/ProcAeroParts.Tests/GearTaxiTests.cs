using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using ProcAeroParts.Physics;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>
/// The taxi motors (GearRuntime.TaxiPull, the drive argument of Step; Rhen, 2026-12-05: "can we make the gears
/// driven with a taxi button"): one gear carrying its design load on level ground, at the game's 1/60 s step.
/// </summary>
public class GearTaxiTests
{
    private static GearRuntime MainGear() => new(GearModel.For(new GearAssemblySpec(GearStyle.BogieAft, Stow: BogieStow.Turn)));

    /// <summary>The speed along the wheel after <paramref name="seconds"/> of a held command, from <paramref name="v0"/>.</summary>
    private static float Run(GearRuntime rt, float drive, float seconds, float v0 = 0f, float brake = 0f, Vector3? forward = null)
    {
        float m = rt.Model.StaticLoad / Units.G, dt = 1f / 60f;
        float sq = rt.Model.Oleo.StaticStroke(rt.Model.StaticLoad) + rt.Model.Tyre.RatedDeflection;
        Vector3 fwd = forward ?? Vector3.UnitX;
        float vx = v0;
        for (int i = 0; i < 120; i++) rt.Step(dt, new GearRuntime.Contact(sq, fwd, Vector3.UnitY, fwd * vx, m), false);
        for (float t = 0f; t < seconds; t += dt)
        {
            var o = rt.Step(dt, new GearRuntime.Contact(sq, fwd, Vector3.UnitY, fwd * vx, m), false, brake, 0f, drive);
            vx += Vector3.Dot(o.Force, fwd) / m * dt;
        }
        return vx;
    }

    [Fact]
    public void DrivesAheadToJustUnderTaxiSpeed()
    {
        float after5 = Run(MainGear(), 1f, 5f);
        // about 0.15 g less the rolling resistance: 5 to 8 m/s after five seconds
        Assert.InRange(after5, 4f, 8f);
        float settled = Run(MainGear(), 1f, 120f);
        Assert.InRange(settled, 0.75f * GearRuntime.TaxiSpeed, GearRuntime.TaxiSpeed);
    }

    [Fact]
    public void DrivesAsternTheSame()
    {
        float after5 = Run(MainGear(), -1f, 5f);
        Assert.InRange(after5, -8f, -4f);
    }

    [Fact]
    public void HalfCommandPullsHalf()
    {
        float full = Run(MainGear(), 1f, 3f), half = Run(MainGear(), 0.5f, 3f);
        Assert.InRange(half, 0.3f * full, 0.6f * full);
    }

    [Fact]
    public void NoCommandNoPullAndTheBrakeWins()
    {
        Assert.InRange(Run(MainGear(), 0f, 5f), -0.05f, 0.05f);
        Assert.InRange(Run(MainGear(), 1f, 5f, brake: 1f), -0.05f, 0.05f);
    }

    [Fact]
    public void AskedAsternWhileRollingAheadItSlows()
    {
        float coast = Run(MainGear(), 0f, 4f, v0: 10f), driven = Run(MainGear(), -1f, 4f, v0: 10f);
        Assert.True(driven < coast - 3f, $"coasting left {coast:F1} m/s, the motors astern {driven:F1} m/s");
    }

    [Fact]
    public void NothingOverTaxiSpeedAhead()
    {
        // already faster than the motors go: they add nothing ahead
        Assert.Equal(0f, GearRuntime.TaxiPull(1f, 10000f, 1.1f * GearRuntime.TaxiSpeed));
        Assert.True(GearRuntime.TaxiPull(-1f, 10000f, 1.1f * GearRuntime.TaxiSpeed) < 0f);
        Assert.Equal(GearRuntime.TaxiTraction * 10000f, GearRuntime.TaxiPull(1f, 10000f, 0f), 3);
    }
}
