using ProcAeroParts.Physics;
using Xunit;
using Xunit.Abstractions;

namespace ProcAeroParts.Tests;

/// <summary>
/// The angle-of-attack limiter against a craft's pitching, worked as the simplest thing that swings like one: the
/// share of the stall angle answers the pitch surfaces as a damped spring (the short-period swing), and the
/// surfaces cross their travel at the mod's own rate (60 degrees a second over 25 degrees of travel). The cases
/// are the flights of 2026-12-05 that ended in a roll (docs/OPEN_ISSUES.md, issue 1): a full pitch key held, and
/// a craft whose own balance creeps up to the stall with the stick centred (the RATE assist holding the nose up
/// while the speed bleeds off).
/// </summary>
public class AlphaGuardTests(ITestOutputHelper output)
{
    private const double Dt = 1.0 / 120.0, Slew = 60.0 / 25.0;

    /// <summary>
    /// Flies `seconds`. `truePer`: the shares a full stick really adds; `toldPer`: what the limiter is told;
    /// `omega`, `zeta`: the swing; `stick(t)`: what is asked; `rest(t)`: the share the craft settles at with the
    /// surfaces centred. Answers the highest share, the share at the end and the lowest stick let through.
    /// </summary>
    private (double Peak, double End, double LeastStick, double Wobble) Fly(double seconds, double truePer, double toldPer, double omega, double zeta,
        Func<double, double> stick, Func<double, double> rest, bool guard = true)
    {
        var g = new AlphaGuard { PerStick = toldPer, Swing = omega };
        double share = rest(0.0), rate = 0.0, surface = 0.0, peak = share, least = 1.0, lastTurn = share, wobble = 0.0;
        int way = 0;
        bool turned = false;
        for (double t = 0.0; t < seconds; t += Dt)
        {
            g.Up = share; g.Down = share;
            double asked = stick(t), let = guard ? g.Limit(asked, Dt) : asked;
            least = Math.Min(least, let);
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            double pull = omega * omega * (rest(t) + truePer * surface - share) - 2.0 * zeta * omega * rate;
            rate += pull * Dt;
            share += rate * Dt;
            peak = Math.Max(peak, share);
            // the biggest swing between two turns in the final three seconds: is it still hunting?
            int now = Math.Sign(rate);
            if (t > seconds - 3.0 && now != 0 && now != way)
            {
                if (turned) wobble = Math.Max(wobble, Math.Abs(share - lastTurn));
                lastTurn = share; turned = true;
            }
            if (now != 0) way = now;
        }
        return (peak, share, least, wobble);
    }

    [Theory]
    [InlineData(2.6, 2.6, 7.0, 0.35)]      // the Viper at 170 m/s: a full stick is worth 2.6 times its stall angle
    [InlineData(2.6, 2.6, 3.0, 0.25)]      // slower, and swinging more freely
    [InlineData(2.6, 2.6, 14.0, 0.5)]      // fast
    [InlineData(4.0, 2.6, 7.0, 0.35)]      // livelier than its wings say, by half as much again
    [InlineData(1.5, 2.6, 7.0, 0.35)]      // more sluggish than worked out
    [InlineData(1.1, 1.1, 5.0, 0.4)]       // a full stick only just reaches the stall
    public void A_full_pull_stays_under_the_stall(double truePer, double toldPer, double omega, double zeta)
    {
        var free = Fly(8.0, truePer, toldPer, omega, zeta, t => t > 1.0 ? 1.0 : 0.0, _ => 0.25, guard: false);
        var held = Fly(8.0, truePer, toldPer, omega, zeta, t => t > 1.0 ? 1.0 : 0.0, _ => 0.25);
        output.WriteLine($"per {truePer} (told {toldPer}), swing {omega} rad/s damped {zeta}: unguarded peak {free.Peak:F2}; guarded peak {held.Peak:F2}, ends at {held.End:F2}, last swings {held.Wobble:F3}");
        Assert.True(free.Peak > 1.0, "the case proves nothing: the craft does not stall without the limiter");
        Assert.True(held.Peak < 1.0, $"the share reached {held.Peak:F2}");
        Assert.InRange(held.End, AlphaGuard.Most - 0.06, AlphaGuard.Most + 0.03);
        Assert.True(held.Wobble < 0.04, $"still hunting by {held.Wobble:F3} at the end");
    }

    [Fact]
    public void A_craft_slowing_with_the_stick_centred_is_pushed_under_the_stall()
    {
        // the balance creeps from 0.6 of the stall to 1.4 over twenty seconds; the assist asks for a little nose-up all the while
        double Rest(double t) => 0.6 + 0.8 * Math.Clamp(t / 20.0, 0.0, 1.0);
        var free = Fly(30.0, 2.0, 2.0, 5.0, 0.4, _ => 0.1, Rest, guard: false);
        var held = Fly(30.0, 2.0, 2.0, 5.0, 0.4, _ => 0.1, Rest);
        output.WriteLine($"unguarded peak {free.Peak:F2}; guarded peak {held.Peak:F2}, ends at {held.End:F2}, the stick pushed to {held.LeastStick:F2}");
        Assert.True(free.Peak > 1.3);
        Assert.True(held.Peak < 0.95, $"the share reached {held.Peak:F2}");
        Assert.True(held.LeastStick < -0.1, "the limiter never pushed");
    }

    [Fact]
    public void Below_the_limit_the_stick_is_the_pilots()
    {
        // a full stick that is worth half the stall angle: nothing is cut
        var held = Fly(6.0, 0.5, 0.5, 7.0, 0.35, t => t > 1.0 ? 1.0 : 0.0, _ => 0.1);
        Assert.True(held.Peak < AlphaGuard.Most);
        Assert.Equal(0.0, held.LeastStick, 6);
        var g = new AlphaGuard { PerStick = 0.5, Up = 0.2, Down = 0.0 };
        for (int i = 0; i < 100; i++) Assert.Equal(1.0, g.Limit(1.0, Dt), 9);
        Assert.Equal(0, g.Limiting);
    }

    /// <summary>
    /// The stick thrown from full back to full forward and back again, as the Viper was on 2026-12-05: it went from
    /// 0.88 of its stall to 1.2 the other way up, stalled inverted, came back through to 2.5 and spun.
    /// </summary>
    [Theory]
    [InlineData(1.3, 1.3, 7.0, 0.35)]
    [InlineData(2.6, 2.6, 5.0, 0.3)]
    [InlineData(6.0, 6.0, 4.0, 0.4)]
    [InlineData(1.85, 1.37, 7.0, 0.25)]    // the Viper as it flew: a third livelier than its wings say
    [InlineData(1.85, 1.37, 10.0, 0.3)]
    [InlineData(4.0, 2.6, 7.0, 0.35)]
    public void A_stick_thrown_from_stop_to_stop_stalls_neither_way(double per, double told, double omega, double zeta)
    {
        var g = new AlphaGuard { PerStick = told, Swing = omega };
        double share = 0.2, rate = 0.0, surface = 0.0, low = share, high = share;
        for (double t = 0.0; t < 16.0; t += Dt)
        {
            // two strips, the one loaded three quarters as much as the other (the Viper's root and tip)
            g.Up = Math.Max(share, 0.75 * share); g.Down = Math.Min(share, 0.75 * share);
            double asked = t < 5.0 ? 1.0 : t < 8.0 ? -1.0 : t < 12.0 ? 1.0 : -1.0;
            double let = g.Limit(asked, Dt);
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            rate += (omega * omega * (0.2 + per * surface - share) - 2.0 * zeta * omega * rate) * Dt;
            share += rate * Dt;
            low = Math.Min(low, share); high = Math.Max(high, share);
        }
        output.WriteLine($"per {per} (told {told}), swing {omega} rad/s: between {low:F2} and {high:F2}");
        Assert.True(high < 1.0 && low > -1.0, $"the share went from {low:F2} to {high:F2}");
        Assert.True(high > 0.8 && low < -0.8, "the stick was not let near the limit");
    }

    /// <summary>
    /// Craft that swing slowly (the Viper's yaw at 65 m/s): told their swing, the limiter holds them through a stick
    /// thrown from stop to stop, and still lets a full stick reach the limit in a few seconds.
    /// </summary>
    [Theory]
    [InlineData(2.0, 2.0, 1.0, 0.4)]
    [InlineData(2.0, 2.0, 1.5, 0.3)]
    [InlineData(3.0, 2.0, 1.5, 0.5)]
    [InlineData(2.6, 2.0, 2.0, 0.4)]
    public void A_slow_swinging_craft_is_held_too(double per, double told, double omega, double zeta)
    {
        var g = new AlphaGuard { PerStick = told, Swing = omega };
        double share = 0.2, rate = 0.0, surface = 0.0, low = share, high = share, reached = double.NaN;
        for (double t = 0.0; t < 34.0; t += Dt)
        {
            g.Up = Math.Max(share, 0.75 * share); g.Down = Math.Min(share, 0.75 * share);
            double asked = t < 10.0 ? 1.0 : t < 18.0 ? -1.0 : t < 26.0 ? 1.0 : -1.0;
            double let = g.Limit(asked, Dt);
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            rate += (omega * omega * (0.2 + per * surface - share) - 2.0 * zeta * omega * rate) * Dt;
            share += rate * Dt;
            low = Math.Min(low, share); high = Math.Max(high, share);
            if (double.IsNaN(reached) && share >= 0.8) reached = t;
        }
        output.WriteLine($"per {per} (told {told}), swing {omega} rad/s: between {low:F2} and {high:F2}, at 0.8 after {reached:F1} s");
        Assert.True(high < 1.0 && low > -1.0, $"the share went from {low:F2} to {high:F2}");
        // five seconds: a craft that swings at 1 radian a second takes 6.3 s over one swing of its own
        Assert.True(reached < 5.0, $"a full stick took {reached:F1} s to reach 0.8 of the limit");
    }

    /// <summary>
    /// The balance moved from outside, by 0.9 of the stall in three seconds, with the stick held full and with it
    /// centred: the share is held near the limit all the same. (A sideslip, in the flights of 2026-12-05: the
    /// Viper sat at 9 degrees of it in a banked pull with next to no rudder.)
    /// </summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(0.0)]
    public void A_balance_moved_from_outside_is_followed(double stick)
    {
        double Rest(double t) => 0.2 + 0.9 * Math.Clamp((t - 4.0) / 3.0, 0.0, 1.0);
        var held = Fly(12.0, 2.6, 2.6, 7.0, 0.35, _ => stick, Rest);
        output.WriteLine($"stick {stick}: peak {held.Peak:F2}, ends at {held.End:F2}");
        Assert.True(held.Peak < 1.1, $"the share reached {held.Peak:F2}");
        Assert.InRange(held.End, AlphaGuard.Most - 0.06, AlphaGuard.Most + 0.03);
    }

    /// <summary>
    /// Something from outside carries the share far past the limit and then lets go in half a second (a roll turning
    /// angle of attack into sideslip and back, the Viper, 2026-12-05). The limiter pushes against it while it lasts and
    /// must not throw the craft out the other side when it stops.
    /// </summary>
    [Theory]
    [InlineData(2.0, 1.2, 0.3)]
    [InlineData(2.6, 3.0, 0.25)]
    [InlineData(2.6, 7.0, 0.35)]
    public void A_push_lets_go_when_the_share_comes_back(double per, double omega, double zeta)
    {
        double Rest(double t) => 2.2 * Math.Clamp(t - 4.0, 0.0, 1.0) - 2.2 * Math.Clamp((t - 7.0) / 0.5, 0.0, 1.0);
        var g = new AlphaGuard { PerStick = per, Swing = omega };
        double share = 0.0, rate = 0.0, surface = 0.0, low = 0.0;
        for (double t = 0.0; t < 16.0; t += Dt)
        {
            g.Up = share; g.Down = share;
            double let = g.Limit(0.0, Dt);
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            rate += (omega * omega * (Rest(t) + per * surface - share) - 2.0 * zeta * omega * rate) * Dt;
            share += rate * Dt;
            low = Math.Min(low, share);
        }
        output.WriteLine($"per {per}, swing {omega} rad/s: lowest {low:F2}, ends at {share:F2}");
        Assert.True(low > -1.25, $"thrown to {low:F2} the other way");
        Assert.InRange(share, -0.1, 0.1);
    }

    [Fact]
    public void A_push_is_held_the_same_way()
    {
        var g = new AlphaGuard { PerStick = 2.6 };
        double share = -0.25, rate = 0.0, surface = 0.0, low = share;
        for (double t = 0.0; t < 8.0; t += Dt)
        {
            g.Up = share; g.Down = share;
            double let = g.Limit(-1.0, Dt);
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            rate += (49.0 * (-0.25 + 2.6 * surface - share) - 2.0 * 0.35 * 7.0 * rate) * Dt;
            share += rate * Dt;
            low = Math.Min(low, share);
        }
        output.WriteLine($"lowest share {low:F2}, ends at {share:F2}");
        Assert.True(low > -1.0, $"the share reached {low:F2}");
        Assert.InRange(share, -AlphaGuard.Most - 0.03, -AlphaGuard.Most + 0.06);
    }

    /// <summary>
    /// The limiter's model of the craft swinging a quarter faster than the craft does, and a third slower: a stick
    /// thrown from stop to stop is still held. (The swing is worked out from the wings' restoring moment and the
    /// craft's inertia alone, so it is never exact.)
    /// </summary>
    [Theory]
    [InlineData(2.0, 2.0, 1.2, 0.3, 1.25)]
    [InlineData(2.0, 2.0, 1.2, 0.3, 0.7)]
    [InlineData(2.6, 2.6, 3.0, 0.25, 1.25)]
    [InlineData(2.6, 2.6, 7.0, 0.35, 1.25)]
    [InlineData(2.6, 2.6, 7.0, 0.35, 0.7)]
    [InlineData(1.85, 1.37, 7.0, 0.25, 1.25)]
    public void A_swing_misjudged_is_held_too(double per, double told, double omega, double zeta, double misjudged)
    {
        var g = new AlphaGuard { PerStick = told, Swing = omega * misjudged };
        double share = 0.2, rate = 0.0, surface = 0.0, low = share, high = share;
        for (double t = 0.0; t < 34.0; t += Dt)
        {
            g.Up = Math.Max(share, 0.75 * share); g.Down = Math.Min(share, 0.75 * share);
            double asked = t < 10.0 ? 1.0 : t < 18.0 ? -1.0 : t < 26.0 ? 1.0 : -1.0;
            double let = g.Limit(asked, Dt);
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            rate += (omega * omega * (0.2 + per * surface - share) - 2.0 * zeta * omega * rate) * Dt;
            share += rate * Dt;
            low = Math.Min(low, share); high = Math.Max(high, share);
        }
        output.WriteLine($"per {per} (told {told}), swing {omega} rad/s taken as {omega * misjudged:F1}: between {low:F2} and {high:F2}");
        Assert.True(high < 1.0 && low > -1.0, $"the share went from {low:F2} to {high:F2}");
    }

    /// <summary>
    /// The Blackbird's flight of 2026-12-05 (fix7_blackbird), on the sideslip limiter. Something outside (a roll at
    /// 150 degrees a second) holds the share far to one side while the limiter pushes full against it; then the
    /// outside lets go within half a second, as the pilot's stick does. The limiter that remembered the balance
    /// did nothing for a second while the nose swung through and 18 degrees out the other side (1.8 of the limit).
    /// Here the balance swings by 2.5 shares; the share has to stay under the limit's own measure on the far side.
    /// </summary>
    [Theory]
    [InlineData(2.0, 1.2, 0.3)]
    [InlineData(2.6, 3.0, 0.25)]
    [InlineData(1.9, 0.7, 0.4)]
    [InlineData(4.0, 7.0, 0.35)]
    public void A_balance_thrown_back_as_the_stick_lets_go_is_caught(double per, double omega, double zeta)
    {
        var g = new AlphaGuard { PerStick = per, Swing = omega };
        double share = 0.0, rate = 0.0, surface = 0.0, high = share;
        for (double t = 0.0; t < 16.0; t += Dt)
        {
            double rest = -2.5 * Math.Clamp((t - 2.0) / 1.0, 0.0, 1.0) + 2.5 * Math.Clamp((t - 6.0) / 0.4, 0.0, 1.0);
            g.Up = g.Down = share;
            double let = g.Limit(t > 3.0 && t < 6.0 ? 1.0 : 0.0, Dt);
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            rate += (omega * omega * (rest + per * surface - share) - 2.0 * zeta * omega * rate) * Dt;
            share += rate * Dt;
            if (t > 6.0) high = Math.Max(high, share);
        }
        output.WriteLine($"per {per}, swing {omega} rad/s: thrown back to {high:F2}");
        Assert.True(high < 1.0, $"the share went {high:F2} out the other side");
        Assert.InRange(share, -0.1, 0.1);
    }

    /// <summary>
    /// The take-off of Rhen's SimplePassenger_012, 2026-12-06 (AlphaGuard.Rest has the flight): a full stick worth 8
    /// stall angles, the pitch key held for the last 0.2 s on the wheels and let go 0.1 s after they leave. On the
    /// ground the share is the ground's (0.44) whatever the stick does.
    /// </summary>
    [Theory]
    [InlineData(8.0, 2.0, 0.5)]
    [InlineData(8.0, 4.0, 0.35)]
    [InlineData(2.6, 7.0, 0.35)]
    public void A_pull_held_at_lift_off_is_not_held_on_after_the_stick_is_let_go(double per, double omega, double zeta)
    {
        var g = new AlphaGuard { PerStick = per, Swing = omega };
        const double ground = 0.44, liftOff = 0.2, letGo = 0.3;
        double share = ground, rate = 0.0, surface = 0.0, heldOn = -1.0, firstCut = double.NaN, peakAfter = 0.0, low = 1.0;
        for (double t = 0.0; t < 6.0; t += Dt)
        {
            double asked = t < letGo ? 1.0 : 0.0, let;
            g.Up = share; g.Down = share - 0.25;      // the lowest strip a quarter of a stall angle under the highest, as it flew
            if (t < liftOff) { g.Rest(asked, held: true); let = asked; }
            else
            {
                let = g.Limit(asked, Dt);
                if (double.IsNaN(firstCut)) firstCut = let;
                // (a push up as the nose falls through toward the other stall is the limiter's proper work, and not this)
                if (t >= letGo && g.Down > 0.0 && rate >= 0.0) heldOn = Math.Max(heldOn, let);
                low = Math.Min(low, share - 0.25);
            }
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            if (t < liftOff) continue;
            rate += (omega * omega * (ground + per * surface - share) - 2.0 * zeta * omega * rate) * Dt;
            share += rate * Dt;
            if (t > letGo + 2.0) peakAfter = Math.Max(peakAfter, share);
        }
        output.WriteLine($"per {per}, swing {omega}: the held pull is cut to {firstCut:F3} at lift-off; most stick held on after letting go {heldOn:F3}; highest share from 2 s on {peakAfter:F2}, lowest strip's share at its lowest {low:F2}");
        Assert.True(firstCut < (AlphaGuard.Most - ground) / per + 0.02, $"a full pull went through at lift-off: {firstCut:F3}");
        Assert.True(heldOn <= 1e-9, $"the limiter held {heldOn:F3} of nose-up stick with the stick let go and the wing loaded from below");
        Assert.True(peakAfter < 1.0, $"the share was still at {peakAfter:F2} two seconds on");
        Assert.True(low > -1.0, $"the nose was thrown through to the other stall: {low:F2}");
    }

    [Fact]
    public void A_wrong_model_never_pulls_a_wing_that_is_loaded_from_below()
    {
        // the limiter told the craft has settled on a full pull when it has not (what Rest did on the ground)
        var g = new AlphaGuard { PerStick = 8.0, Swing = 2.0 };
        g.Up = 0.44; g.Down = 0.19;
        g.Rest(1.0);
        for (int i = 0; i < 240; i++)
        {
            g.Up = 0.44 + i * 0.01; g.Down = g.Up - 0.25;
            double let = g.Limit(0.0, Dt);
            Assert.True(let <= 1e-9, $"step {i}: {let:F3} of nose-up stick let through with the stick centred and the share at {g.Up:F2}");
        }
    }

    /// <summary>
    /// A craft that answers the stick as a pitch acceleration and barely restores itself (SimplePassenger_016: a full
    /// stick is worth `power` shares of the stall a second, each second; the limiter is told the cap, 8). `wheels`:
    /// it starts on the runway at `start`, cannot go below that while on it, and leaves it at `off`.
    /// </summary>
    private (double Peak, double Reached, double End) Accelerating(double seconds, double power, bool open, double start, double startRate, bool wheels = false, bool guard = true, double off = 0.8, double reach = 0.6, double tips = 0.0)
    {
        var g = new AlphaGuard { PerStick = 8.0, Swing = 0.0, Power = open ? power : 0.0 };
        double share = start, rate = startRate, surface = 0.0, peak = share, reached = double.NaN;
        bool onWheels = wheels;
        for (double t = 0.0; t < seconds; t += Dt)
        {
            g.Up = share; g.Down = share - 0.3;
            double let = !guard ? 1.0 : onWheels ? g.Ground(1.0, Dt) : g.Limit(1.0, Dt);
            surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
            // The pitch rate (in stall angles a second): the surfaces, less the craft's pitch damping, less the
            // nose-down moment of a craft that needs 0.1 of its stick to hold its nose. 1.5 a second is what the
            // flight showed: the whole elevator on the runway turned the craft at 21 degrees a second, 3.6 stall angles.
            // On its main wheels with the nose up the wing lifts the nose further (`tips`, per share above standing):
            // the craft went on rotating at 6 degrees a second with the stick centred.
            rate += (power * (surface - 0.1) - 1.5 * rate + (onWheels ? tips * (share - start) : 0.0)) * Dt;
            // The angle of attack follows the pitch rate on the wheels. In the air the path bends up as the wing
            // loads, which takes the angle back out: about 2 a second at these speeds (g/V for each g the share is worth).
            share += (rate - (onWheels ? 0.0 : 2.0 * (share - 0.3))) * Dt;
            if (onWheels && share < start) { share = start; rate = Math.Max(rate, 0.0); }
            if (onWheels && share >= off) onWheels = false;
            peak = Math.Max(peak, share);
            if (double.IsNaN(reached) && share >= reach) reached = t;
        }
        return (peak, reached, share);
    }

    [Theory]
    [InlineData(5.6)]      // SimplePassenger_016 at 75 m/s
    [InlineData(12.0)]     // the same at 110 m/s
    [InlineData(2.0)]      // a weak elevator
    [InlineData(40.0)]     // a strong one
    public void A_pull_far_under_the_stall_is_let_through_on_a_craft_that_barely_restores_itself(double power)
    {
        // Rhen's nosedive, 2026-12-06: the wing at a quarter of its stall and falling away from it, the pull key held
        var before = Accelerating(8.0, power, open: false, start: 0.25, startRate: -0.3);
        var now = Accelerating(8.0, power, open: true, start: 0.25, startRate: -0.3);
        output.WriteLine($"power {power}: the wing was back at 0.6 of its stall after {before.Reached:F2} s, is after {now.Reached:F2} s; peak share was {before.Peak:F2}, is {now.Peak:F2}; ends at {now.End:F2}");
        // a stronger elevator is given less of it (OpenPace over Power), so the gain is asked only of the weaker ones
        if (power < 10.0) Assert.True(now.Reached < 0.75 * before.Reached, $"back at 0.6 of the stall after {now.Reached:F2} s, {before.Reached:F2} s before");
        // A strong elevator got there sooner before only by going past the limit (1.04 at power 40); it may now
        // take a little longer and stops at the limit.
        Assert.True(now.Reached <= before.Reached + (before.Peak > 0.95 ? 0.4 : 1e-6), $"slower than before: {now.Reached:F2} s, {before.Reached:F2} s");
        // no nearer the stall than the limiter already went on such a craft
        Assert.True(now.Peak < Math.Max(1.0, before.Peak + 0.02), $"the share reached {now.Peak:F2}, {before.Peak:F2} before");
    }

    [Theory]
    [InlineData(6.0, 0.63)]     // SimplePassenger_016 at 64 m/s: it stands on its wheels at 0.63 of its stall
    [InlineData(12.0, 0.63)]    // faster down the runway
    [InlineData(6.0, 0.2)]      // a craft that stands level
    [InlineData(30.0, 0.2)]     // and one with a strong elevator
    public void The_whole_elevator_on_the_runway_does_not_rotate_the_craft_through_its_stall(double power, double stands)
    {
        var free = Accelerating(6.0, power, open: true, start: stands, startRate: 0.0, wheels: true, guard: false);
        var held = Accelerating(6.0, power, open: true, start: stands, startRate: 0.0, wheels: true);
        var tipping = Accelerating(6.0, power, open: true, start: stands, startRate: 0.0, wheels: true, tips: 8.0);
        output.WriteLine($"  and with a nose that lifts itself on the wheels: peak {tipping.Peak:F2}, ends at {tipping.End:F2}");
        Assert.True(tipping.Peak < 1.1, $"with a nose that lifts itself the share reached {tipping.Peak:F2}");
        output.WriteLine($"power {power}, standing at {stands}: unguarded peak {free.Peak:F2}; guarded peak {held.Peak:F2}, ends at {held.End:F2}");
        Assert.True(free.Peak > 1.5, "the case proves nothing: the craft does not stall without the limiter");
        // 1.1 and not 1.0: once off the wheels the limiter proper has the craft, and on one with a very strong
        // elevator it goes to 1.04 by itself (the test above, power 40). What is asked here is the rotation.
        Assert.True(held.Peak < 1.1, $"the share reached {held.Peak:F2}");
        Assert.True(held.End > 0.7, $"the craft did not rotate: it ends at {held.End:F2}");
    }

    [Theory]
    [InlineData(13.0)]     // SimplePassenger_016 at 66 m/s
    [InlineData(5.6)]
    [InlineData(30.0)]
    public void A_pull_from_a_trimmed_dive_goes_to_the_limit_at_once(double power)
    {
        // Rhen's crash, 2026-12-06 (AlphaGuard.Base): the craft settled with the stick at the 0.15 that holds
        // its nose, the wing at 0.65 of its stall, then the pull key held. Before, the wing took six seconds to
        // reach 0.85.
        (double At, double Peak) Pull(bool open)
        {
            var g = new AlphaGuard { PerStick = 6.4, Swing = 0.0, Power = open ? power : 0.0 };
            // the stick that holds 0.65: the craft of Accelerating, which needs `need` of its stick at a share of 0.65
            const double need = 0.15;
            double share = 0.65, rate = 2.0 * (0.65 - 0.3), surface = need, peak = share, at = double.NaN;
            g.Rest(need);
            for (double t = 0.0; t < 12.0; t += Dt)
            {
                g.Up = share; g.Down = share - 0.3;
                double let = g.Limit(t < 3.0 ? need : 1.0, Dt);
                surface += Math.Clamp(let - surface, -Slew * Dt, Slew * Dt);
                rate += (power * (surface - need) - 1.5 * (rate - 2.0 * (0.65 - 0.3))) * Dt;
                share += (rate - 2.0 * (share - 0.3)) * Dt;
                peak = Math.Max(peak, share);
                if (double.IsNaN(at) && share >= 0.85) at = t - 3.0;
            }
            return (at, peak);
        }
        var before = Pull(false);
        var now = Pull(true);
        output.WriteLine($"power {power}: the wing was at 0.85 of its stall {before.At:F2} s after the pull, is {now.At:F2} s after it; peak share was {before.Peak:F2}, is {now.Peak:F2}");
        // This craft is livelier than the real one (it got there in 1.7 s before, the real one in 6), so what is
        // asked is only that the line does not slow it and does not go past the limit. The flight is the test.
        Assert.True(now.At < Math.Max(2.0, before.At), $"the wing took {now.At:F2} s to reach 0.85 of its stall, {before.At:F2} s before");
        Assert.True(now.Peak < 0.9, $"the share reached {now.Peak:F2}");
    }

    /// <summary>
    /// A brisk craft, read one step late as the game reads it (AlphaGuard.Seen), held at the limit with the pull key
    /// down. The K20 Harpia, 2026-12-08 (logs, procaeroparts_flight_harpia_pull_osc.csv): its pitch swings at about
    /// 10 radians a second, and the limiter hunted between 0.3 and 0.8 of the stall about twice a second. Read one
    /// step late with the model compared as it is now, a craft hunts from a swing of about 7; and the line counted
    /// from a stale Base pushed it to nothing at the limit. The last case is the Harpia as the limiter was told it
    /// (a full stick worth 3 stall angles, a swing of 3.4) against what it flew (1 and 10).
    /// </summary>
    [Theory]
    [InlineData(1.0, 1.0, 7.0, 7.0, 0.5)]
    [InlineData(1.0, 1.0, 10.0, 10.0, 0.5)]
    [InlineData(3.0, 3.0, 10.0, 10.0, 0.5)]
    [InlineData(1.0, 1.0, 20.0, 20.0, 0.4)]
    [InlineData(1.0, 3.0, 10.0, 3.4, 0.5)]
    public void A_brisk_craft_read_a_step_late_is_held_without_hunting(double per, double told, double omega, double toldSwing, double zeta)
    {
        const double Step = 1.0 / 72.0;
        var g = new AlphaGuard { PerStick = told, Swing = toldSwing, Power = omega * omega * per, Seen = 1 };
        double share = 0.1, rate = 0.0, surface = 0.0, read = share, low = 9.0, high = -9.0, peak = share;
        for (double t = 0.0; t < 10.0; t += Step)
        {
            g.Up = read; g.Down = read;
            double let = g.Limit(t > 1.0 ? 1.0 : 0.0, Step);
            read = share;
            surface += Math.Clamp(let - surface, -Slew * Step, Slew * Step);
            rate += (omega * omega * (0.05 + per * surface - share) - 2.0 * zeta * omega * rate) * Step;
            share += rate * Step;
            peak = Math.Max(peak, share);
            if (t > 6.0) { low = Math.Min(low, share); high = Math.Max(high, share); }
        }
        output.WriteLine($"per {per} (told {told}), swing {omega} (told {toldSwing}): peak {peak:F2}, last 4 s between {low:F2} and {high:F2}");
        Assert.True(peak < 1.0, $"the share reached {peak:F2}");
        Assert.True(high - low < 0.04, $"still hunting between {low:F2} and {high:F2}");
        Assert.True(low > AlphaGuard.Most - 0.06, $"held at {low:F2}, under the limit's {AlphaGuard.Most:F2}");
    }
}
