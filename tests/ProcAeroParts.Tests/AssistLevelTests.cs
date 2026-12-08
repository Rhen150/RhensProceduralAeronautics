using ProcAeroParts.Physics;
using Xunit;

namespace ProcAeroParts.Tests;

public class AssistLevelTests
{
    [Fact]
    public void Full_strength_is_the_strict_law()
    {
        Assert.Equal(0.88, AssistLevel.Most(1.0, 0.88), 6);
        Assert.Equal(3.0, AssistLevel.KeyRate(1.0, 3.0, 10.0), 6);
        Assert.Equal(1.0, AssistLevel.Limiter(1.0), 6);
        Assert.Equal(0.0, AssistLevel.Direct(1.0), 6);
    }

    [Fact]
    public void The_default_asks_a_brisk_rate_at_any_speed_and_limits_at_the_stall_itself()
    {
        Assert.Equal(1.0, AssistLevel.Most(AssistLevel.Default, 0.88), 6);
        Assert.Equal(10.0, AssistLevel.KeyRate(AssistLevel.Default, 3.0, 10.0), 6);
        Assert.Equal(1.0, AssistLevel.Limiter(AssistLevel.Default), 6);
        Assert.Equal(0.0, AssistLevel.Direct(AssistLevel.Default), 6);
    }

    [Fact]
    public void Nothing_is_limited_at_zero_and_the_key_is_the_elevator()
    {
        Assert.Equal(0.0, AssistLevel.Limiter(0.0), 6);
        Assert.Equal(1.0, AssistLevel.Direct(0.0), 6);
    }

    [Fact]
    public void The_setting_has_no_step_in_it_and_never_gets_stricter_as_it_is_turned_down()
    {
        double lastRate = AssistLevel.KeyRate(1.0, 3.0, 10.0), lastMost = AssistLevel.Most(1.0, 0.88), lastLimiter = 1.0, lastDirect = 0.0;
        for (int i = 99; i >= 0; i--)
        {
            double level = i / 100.0;
            double rate = AssistLevel.KeyRate(level, 3.0, 10.0), most = AssistLevel.Most(level, 0.88), limiter = AssistLevel.Limiter(level), direct = AssistLevel.Direct(level);
            Assert.InRange(rate - lastRate, 0.0, 0.7);
            Assert.InRange(most - lastMost, 0.0, 0.01);
            Assert.InRange(lastLimiter - limiter, 0.0, 0.03);
            Assert.InRange(direct - lastDirect, 0.0, 0.03);
            (lastRate, lastMost, lastLimiter, lastDirect) = (rate, most, limiter, direct);
        }
    }

    [Fact]
    public void The_heading_holds_stall_margins_are_the_old_ones_at_full_strength_and_none_at_nothing()
    {
        Assert.Equal((0.35, 0.15), AssistLevel.HoldMargins(1.0));
        Assert.Equal(0.175, AssistLevel.HoldMargins(AssistLevel.Default).Full, 6);
        Assert.Equal((0.0, 0.0), AssistLevel.HoldMargins(0.0));
        for (int i = 0; i <= 100; i++)
        {
            var (full, glide) = AssistLevel.HoldMargins(i / 100.0);
            Assert.True(full >= glide);
        }
    }
}
