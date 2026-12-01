using ProcAeroParts.Ksa;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>
/// When a jet leaves a contrail (JetContrail in JetModel.cs): cold enough for what the engine burns,
/// and damp enough. Every jet engine can trail (owner, 2026-11-25: "can you get conditional contrails
/// working?"; before, only the turbofans' plumes had a trail at all).
/// </summary>
public class JetContrailTests
{
    [Fact]
    public void No_trail_in_warm_air_however_damp()
    {
        foreach (string kind in JetModel.Specs.Keys)
            Assert.False(JetContrail.Forms(288.15, 1.0, JetContrail.ColdFor(kind)), kind);
    }

    [Fact]
    public void No_trail_in_dry_air_however_cold()
    {
        foreach (string kind in JetModel.Specs.Keys)
            Assert.False(JetContrail.Forms(210.0, JetContrail.Threshold - 0.01, JetContrail.ColdFor(kind)), kind);
    }

    [Fact]
    public void Every_jet_trails_in_cold_damp_air()
    {
        foreach (string kind in JetModel.Specs.Keys)
            Assert.True(JetContrail.Forms(215.0, JetContrail.Threshold + 0.01, JetContrail.ColdFor(kind)), kind);
    }

    [Fact]
    public void Wetter_exhaust_trails_in_warmer_air()
    {
        // 236 K is -37 C: too warm for kerosene, cold enough for hydrogen; methane sits between, its line at -37.15 C
        Assert.False(JetContrail.Forms(236.0, 0.9, JetContrail.ColdFor("turbofan")));
        Assert.False(JetContrail.Forms(236.0, 0.9, JetContrail.ColdFor("turbojet_large")));
        Assert.True(JetContrail.Forms(236.0, 0.9, JetContrail.ColdFor("bigjet")));
        Assert.True(JetContrail.Forms(236.0, 0.9, JetContrail.ColdFor("combined_huge")));
        Assert.True(JetContrail.ColdFor("combined") > JetContrail.ColdFor("bigjet_mid") && JetContrail.ColdFor("bigjet_mid") > JetContrail.ColdFor("hybrid"));
    }

    [Fact]
    public void The_air_is_trailing_air_about_half_the_time()
    {
        // away from any cloud layer, sampled along a long track: neither always nor never
        int yes = 0, n = 2000;
        for (int i = 0; i < n; i++)
            if (JetContrail.Forms(215.0, JetContrail.Humidity(6.4e6 + 7919.0 * i, 3.1e5 + 1543.0 * i, 9.0e4, 100.0 * i, 10000.0, Array.Empty<(double, double)>()))) yes++;
        Assert.InRange(yes / (double)n, 0.25, 0.75);
    }
}
