namespace ProcAeroParts.Geometry;

/// <summary>
/// What a wing's control surface is allowed to answer: pitch, roll and yaw, each one of four choices,
/// two bits each in the roles a wing carries in its shape (WingCodec, SPEC 6.4). Two more pairs say
/// whether it also works as a flap and as an airbrake (below).
///
/// Automatic is the rule the mod flew by before there was a choice: a surface answers an axis when at
/// least a third of its turning effect is about that axis. It leaves out a surface the owner means for
/// one axis and that sits better for another (owner, 2026-11-25, of small flaps on a spaceplane's
/// chines, far ahead of the centre of mass and close in to the fuselage: "they're too focussed on pitch
/// (doing almost nothing but being aerobrakes) to do anything for the roll"; "there needs to be the
/// ability to mark what control surfaces are allowed to do in terms of pitch/yaw/roll control").
/// Yes makes it answer the axis however little it turns the craft about it, No keeps it out, and
/// Reversed makes it answer the wrong way round on purpose.
///
/// Whichever is chosen, which way the surface goes is still worked out from where it sits: Yes on a
/// mirrored pair gives roll opposite ways on the two sides without anything more being set.
/// </summary>
public static class SurfaceRoles
{
    public const int Auto = 0, Yes = 1, Reversed = 2, No = 3;
    public const int Pitch = 0, Roll = 1, Yaw = 2, Flap = 3, Brake = 4;

    /// <summary>Every bit a wing's roles use: five inputs, two bits each.</summary>
    public const int Mask = 0x3FF;

    /// <summary>The least share of a surface's turning effect that makes it answer an axis by itself.</summary>
    public const double AutoShare = 0.33;

    public static readonly string[] Names = { "Automatic", "Yes", "Reversed", "No" };

    public static int Of(int roles, int axis) => (roles >> (2 * axis)) & 3;

    public static int With(int roles, int axis, int choice) => ((roles & ~(3 << (2 * axis))) | ((choice & 3) << (2 * axis))) & Mask;

    /// <summary>
    /// Flap and airbrake (owner, 2026-11-25, asking for an automatic landing: "we may also need some
    /// aerobrake (using a flat plane that lifts for a placeholder is fine)", and of his spaceplane, "will
    /// need some work for low speed manueverabiltiy"). Nothing is guessed for these two: a surface is a
    /// flap or an airbrake only where it is told to be. +1 it goes out with the flaps or the airbrake,
    /// -1 it goes the other way (the lower half of a split brake, or one of a pair set against each
    /// other so their lift cancels), 0 it takes no part.
    ///
    /// A flap goes the way that adds lift toward the craft's top, whichever way up the wing was built. An
    /// airbrake goes toward the wing's own upper side: an all-moving wing told to be one stands up into
    /// the air on its root, which is the placeholder asked for.
    /// </summary>
    public static double Deploys(int roles, int input) => Of(roles, input) switch { Yes => 1.0, Reversed => -1.0, _ => 0.0 };

    /// <summary>
    /// Whether a surface answers an axis: +1 it does, -1 it does the wrong way round, 0 it does not.
    /// </summary>
    /// <param name="roles">The wing's roles byte.</param>
    /// <param name="axis">Pitch, Roll or Yaw.</param>
    /// <param name="lever">The surface's turning effect about this axis (any sign).</param>
    /// <param name="size">Its turning effect in all, about every axis together.</param>
    public static double Answers(int roles, int axis, double lever, double size) => Of(roles, axis) switch
    {
        Yes => 1.0,
        Reversed => -1.0,
        No => 0.0,
        _ => Math.Abs(lever) >= AutoShare * size ? 1.0 : 0.0,
    };
}
