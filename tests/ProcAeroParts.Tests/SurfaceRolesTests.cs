using ProcAeroParts.Geometry;
using Xunit;

namespace ProcAeroParts.Tests;

public class SurfaceRolesTests
{
    [Fact]
    public void A_craft_from_before_the_choice_flies_by_the_automatic_rule()
    {
        // roles 0: a third of the turning effect or more answers, less does not
        Assert.Equal(1.0, SurfaceRoles.Answers(0, SurfaceRoles.Pitch, -0.9, 1.0));
        Assert.Equal(1.0, SurfaceRoles.Answers(0, SurfaceRoles.Roll, 0.33, 1.0));
        Assert.Equal(0.0, SurfaceRoles.Answers(0, SurfaceRoles.Roll, 0.2, 1.0));
    }

    [Fact]
    public void A_flap_close_to_the_fuselage_can_be_given_roll_and_kept_out_of_pitch()
    {
        // the owner's chine flaps: 0.95 of their effect is pitch, 0.2 roll
        int roles = SurfaceRoles.With(SurfaceRoles.With(0, SurfaceRoles.Pitch, SurfaceRoles.No), SurfaceRoles.Roll, SurfaceRoles.Yes);
        Assert.Equal(0.0, SurfaceRoles.Answers(roles, SurfaceRoles.Pitch, 0.95, 1.0));
        Assert.Equal(1.0, SurfaceRoles.Answers(roles, SurfaceRoles.Roll, 0.2, 1.0));
        Assert.Equal(0.0, SurfaceRoles.Answers(roles, SurfaceRoles.Yaw, 0.1, 1.0));       // left automatic
    }

    [Fact]
    public void Reversed_answers_the_other_way()
        => Assert.Equal(-1.0, SurfaceRoles.Answers(SurfaceRoles.With(0, SurfaceRoles.Yaw, SurfaceRoles.Reversed), SurfaceRoles.Yaw, 0.5, 1.0));

    [Fact]
    public void Each_axis_keeps_its_own_choice_and_the_whole_fits_the_byte_a_wing_carries()
    {
        int roles = 0;
        for (int axis = 0; axis < 4; axis++) roles = SurfaceRoles.With(roles, axis, 3 - axis);
        for (int axis = 0; axis < 4; axis++) Assert.Equal(3 - axis, SurfaceRoles.Of(roles, axis));
        Assert.InRange(roles, 0, 255);
        Assert.Equal(SurfaceRoles.Auto, SurfaceRoles.Of(SurfaceRoles.With(roles, SurfaceRoles.Pitch, SurfaceRoles.Auto), SurfaceRoles.Pitch));
    }
}
