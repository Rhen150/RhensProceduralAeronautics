using ProcAeroParts.Physics;
using Xunit;

namespace ProcAeroParts.Tests;

public class AssistLevelTests
{
    [Fact]
    public void Strict_protection_holds_the_wing_under_its_stall()
    {
        Assert.Equal(0.88, AssistLevel.Most(1.0, 0.88), 6);
        Assert.Equal(1.0, AssistLevel.Limiter(1.0), 6);
    }

    [Fact]
    public void The_default_protection_limits_at_the_stall_itself()
    {
        Assert.Equal(1.0, AssistLevel.Most(AssistLevel.Default, 0.88), 6);
        Assert.Equal(1.0, AssistLevel.Limiter(AssistLevel.Default), 6);
    }

    [Fact]
    public void Nothing_is_limited_at_zero_protection()
    {
        Assert.Equal(0.0, AssistLevel.Limiter(0.0), 6);
        Assert.Equal((0.0, 0.0), AssistLevel.HoldMargins(0.0));
    }

    [Fact]
    public void The_pitch_rate_runs_from_3_to_25_degrees_a_second_and_starts_at_10()
    {
        Assert.Equal(3.0, AssistLevel.RateMinDeg);
        Assert.Equal(100.0, AssistLevel.RateMaxDeg);
        Assert.InRange(AssistLevel.RateDefaultDeg, AssistLevel.RateMinDeg, AssistLevel.RateMaxDeg);
        Assert.Equal(30.0, AssistLevel.RateDefaultDeg);
    }

    [Fact]
    public void The_protection_has_no_step_in_it_and_never_gets_stricter_as_it_is_turned_down()
    {
        double lastMost = AssistLevel.Most(1.0, 0.88), lastLimiter = 1.0, lastFull = AssistLevel.HoldMargins(1.0).Full;
        for (int i = 99; i >= 0; i--)
        {
            double level = i / 100.0;
            double most = AssistLevel.Most(level, 0.88), limiter = AssistLevel.Limiter(level), full = AssistLevel.HoldMargins(level).Full;
            Assert.InRange(most - lastMost, 0.0, 0.01);
            Assert.InRange(lastLimiter - limiter, 0.0, 0.03);
            Assert.InRange(lastFull - full, 0.0, 0.01);
            (lastMost, lastLimiter, lastFull) = (most, limiter, full);
        }
    }

    [Fact]
    public void The_heading_holds_stall_margins_are_the_old_ones_at_full_strength_and_none_at_nothing()
    {
        Assert.Equal((0.35, 0.15), AssistLevel.HoldMargins(1.0));
        Assert.Equal(0.175, AssistLevel.HoldMargins(AssistLevel.Default).Full, 6);
        for (int i = 0; i <= 100; i++)
        {
            var (full, glide) = AssistLevel.HoldMargins(i / 100.0);
            Assert.True(full >= glide);
        }
    }
}
