using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using ProcAeroParts.Physics;
using Xunit;
using Xunit.Abstractions;

namespace ProcAeroParts.Tests;

/// <summary>
/// A wheel rolling over a bump (owner, 2026-11-23: "are the wheels able to go over small bumps?").
/// The gear meets the ground at one point under each tyre, so a bump is a step in the height under
/// that point: up by the bump's height for as long as the wheel is on it, then back down. One gear
/// with the mass it carries, stepped at the game's 1/60 s, vertical motion only.
/// </summary>
public class GearBumpTests
{
    private readonly ITestOutputHelper _out;
    public GearBumpTests(ITestOutputHelper output) => _out = output;

    /// <param name="massFactor">The mass on the gear as a share of what it was designed to carry.</param>
    private (float PeakLoadFactor, float Hop, float AirTime, bool Broken) Over(float bump, float length, float speed, float massFactor)
    {
        var rt = new GearRuntime(GearModel.For(new GearAssemblySpec(GearStyle.NoseForward)));
        float m = massFactor * rt.Model.StaticLoad / Units.G, dt = 1f / 60f;
        float h = 0.0f, v = 0f;                    // the tyre bottom's height over flat ground with the strut out, and its speed
        float ground = 0f, peak = 0f, top = float.MinValue, air = 0f, rest = 0f;
        float onAt = 3f, offAt = 3f + length / speed;
        for (int i = 0; i < 60 * 8; i++)
        {
            float t = i * dt;
            ground = t >= onAt && t < offAt ? bump : 0f;
            var o = rt.Step(dt, new GearRuntime.Contact(ground - h, Vector3.UnitX, Vector3.UnitY, new Vector3(speed, v, 0f), m), false);
            v += (o.Force.Y / m - Units.G) * dt;
            h += v * dt;
            if (t < onAt) rest = h;
            else
            {
                peak = MathF.Max(peak, o.Force.Y / (m * Units.G));
                top = MathF.Max(top, h - rest);
                if (o.Force.Y <= 0f && h > ground) air += dt;
            }
        }
        return (peak, top, air, rt.Broken);
    }

    [Theory]
    [InlineData(0.02f, 0.5f, 5f, 1.0f)]      // a 2 cm slab joint at taxi speed
    [InlineData(0.05f, 0.5f, 5f, 1.0f)]      // a 5 cm lip
    [InlineData(0.05f, 0.5f, 30f, 1.0f)]     // the same on a take-off run
    [InlineData(0.10f, 1.0f, 10f, 1.0f)]     // a 10 cm kerb
    [InlineData(0.05f, 0.5f, 5f, 0.15f)]     // a craft far lighter than the gear was sized for (the in-game test craft)
    [InlineData(0.10f, 1.0f, 10f, 0.15f)]
    public void ASmallBumpIsRiddenOverWithoutBreakingOrThrowingTheCraft(float bump, float length, float speed, float massFactor)
    {
        var (peak, hop, air, broken) = Over(bump, length, speed, massFactor);
        _out.WriteLine($"bump {bump * 100:F0} cm x {length:F1} m at {speed:F0} m/s, {massFactor * 100:F0}% of design mass: peak load {peak:F2} x its weight, rises {hop * 100:F1} cm, off the ground {air:F2} s, broken {broken}");
        Assert.False(broken);
        // It must not be thrown: the gear rises by about the bump, not by many times it.
        Assert.True(hop < bump + 0.10f, $"rose {hop * 100:F1} cm over a {bump * 100:F0} cm bump");
        Assert.True(peak < 6f, $"peak load {peak:F2} x weight");
    }
}
