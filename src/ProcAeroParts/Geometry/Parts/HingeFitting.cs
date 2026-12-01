using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 7 (docs/parts/07_hinge_fitting.md): a bolted hinge, the joint every gear trunnion, brace
/// and door uses. A clevis fitting (two ears, flanged bronze bushings, gussets, a four-bolt base
/// flange, grease fittings) on the fixed side, a single-lug fitting on the moving side, and the pin.
/// Everything follows from the pin diameter: up to 3/4 in the pin is an AN bolt with castle nut and
/// cotter, above that a hollow gear pin with through-bolt and keeper.
/// </summary>
public sealed record HingeSpec(double PinDia = 0.75, double? LugThickness = null, double SwingDeg = 70);

public static class HingeFitting
{
    private const float K = HydraulicSpec.InchF;

    /// <summary>A rounded rectangle, half sizes hx by hy, corner radius r (inches).</summary>
    public static List<Vector2> RoundedRect(float hx, float hy, float r) =>
        Prims.Hull(new[] { new Vector2(hx - r, hy - r), new Vector2(-hx + r, hy - r), new Vector2(-hx + r, -hy + r), new Vector2(hx - r, -hy + r) }
            .SelectMany(c => Prims.Circle(r, 10, c)));

    /// <summary>The numbers both fittings share, all from the pin.</summary>
    /// <summary>
    /// Height: clevis pin above its base. LugHeight: the lug's base above the pin, high enough that its
    /// bolt heads and gussets pass over the clevis grease fittings (R + 0.55 in) as it swings.
    /// </summary>
    public sealed record Layout(Structure.LugSize Lug, Hardware.AnSize BaseBolt, float Height, float BaseT, float Gap,
        float HalfX, float ClevisHalfY, float LugHalfY, float LugHeight);

    /// <summary>How far the clevis grease fittings reach from the pin, plus a margin.</summary>
    public static float FittingReach(Structure.LugSize l) => l.R + Hardware.GreaseReach(l.Ear) + 0.08f;

    public static Layout Plan(HingeSpec s)
    {
        var l = Structure.Lug((float)s.PinDia, s.LugThickness is { } t ? (float)t : null);
        var bolt = Hardware.Nearest(MathF.Max(0.19f, 0.3f * l.Pin));
        float gap = l.Gap;
        float lugH = MathF.Max(1.7f * l.R, FittingReach(l) + bolt.WasherT + bolt.HeadH);
        return new Layout(l, bolt, 1.7f * l.R, MathF.Max(0.19f, 0.5f * l.Ear), gap,
            1.25f * l.R + 2.4f * bolt.D, gap / 2f + l.Ear + 2.6f * bolt.D, l.T / 2f + 2.6f * bolt.D, lugH);
    }

    /// <summary>
    /// A base flange with four bolts, under (sign -1) or over (sign +1) the pin: its pin-side face is
    /// at z = sign * height, the bolt heads and washers stand on that face.
    /// </summary>
    private static void Base(Piece p, Layout g, float halfY, float sign, float web, Cell cell)
    {
        float h = sign > 0 ? g.LugHeight : g.Height;
        float z0 = sign * h, z1 = sign * (h + g.BaseT);
        var outline = RoundedRect(g.HalfX, halfY, 1.2f * g.BaseBolt.D).Select(q => q * K).ToList();
        Prims.Prism(p, outline, Vector3.Zero, Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, MathF.Min(z0, z1) * K, MathF.Max(z0, z1) * K, cell);
        var b = g.BaseBolt;
        float bx = 1.25f * g.Lug.R + 1.2f * b.D, by = web + 1.3f * b.D;
        foreach (float x in new[] { -bx, bx })
        foreach (float y in new[] { -by, by })
        {
            Hardware.Washer(p, new Vector3(x, y, z0), -Vector3.UnitZ * sign, b);
            Hardware.Bolt(p, new Vector3(x, y, z0 - sign * b.WasherT), Vector3.UnitZ * sign, b, b.WasherT + g.BaseT, 0.3f);
        }
    }

    /// <summary>Gussets on the outer faces of a plate at y = ±<paramref name="face"/>, standing on the base.</summary>
    private static void Gussets(Piece p, Layout g, float face, float sign, float reach, float thick, Cell cell)
    {
        float h = sign > 0 ? g.LugHeight : g.Height;
        foreach (float s in new[] { -1f, 1f })
        {
            var tri = new List<Vector2>
            {
                new(s * face, sign * h), new(s * face, sign * (h - reach)), new(s * (face + 1.9f * g.BaseBolt.D), sign * h),
            }.Select(q => q * K).ToList();
            Prims.Prism(p, tri, Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, -thick / 2f * K, thick / 2f * K, cell);
        }
    }

    /// <summary>The fixed clevis fitting: ears up from a base flange below the pin (pin along Y at the origin).</summary>
    public static Piece Clevis(Layout g, string name = "Clevis", Cell cell = Cell.Primer, bool grease = true)
    {
        var p = new Piece { Name = name, Pool = Pool.Reference };
        var l = g.Lug;
        Structure.ClevisEars(p, Vector2.Zero, l, g.Gap, new[] { new Vector2(-1.25f * l.R, -g.Height), new Vector2(1.25f * l.R, -g.Height) }, cell);
        float outer = g.Gap / 2f + l.Ear;
        Base(p, g, g.ClevisHalfY, -1f, outer, cell);
        Gussets(p, g, outer, -1f, 0.95f * l.R, 0.5f * l.Ear, cell);
        if (grease)
            foreach (float s in new[] { -1f, 1f }) Hardware.GreaseFitting(p, new Vector3(0f, s * (g.Gap / 2f + l.Ear / 2f), l.R), Vector3.UnitZ, l.Ear);
        return p;
    }

    /// <summary>The moving single-lug fitting: the lug down from a base flange above the pin.</summary>
    public static Piece LugFitting(Layout g, string name = "Lug", Cell cell = Cell.StrutPaint)
    {
        var p = new Piece { Name = name, Pool = Pool.Reference };
        var l = g.Lug;
        Structure.SingleLug(p, Vector2.Zero, l, new[] { new Vector2(-1.25f * l.R, g.LugHeight), new Vector2(1.25f * l.R, g.LugHeight) }, cell);
        Base(p, g, g.LugHalfY, 1f, l.T / 2f, cell);
        // Gussets start beyond the clevis grease fittings' reach so the lug can swing past them.
        Gussets(p, g, l.T / 2f, 1f, MathF.Min(0.9f * l.R, g.LugHeight - FittingReach(l)), 0.5f * l.Ear, cell);
        return p;
    }

    /// <summary>The pin through the clevis, head on the -Y side, keeper (gear pins) pointing down the ear.</summary>
    public static Piece Pin(Layout g, string name = "Pin")
    {
        var p = new Piece { Name = name, Pool = Pool.Reference };
        float outer = g.Gap / 2f + g.Lug.Ear;
        Hardware.Pin(p, new Vector3(0f, -outer, 0f), Vector3.UnitY, 2f * outer, g.Lug.Pin, -Vector3.UnitZ, 1.5f * g.Lug.R);
        return p;
    }

    public static List<Piece> Build(HingeSpec s)
    {
        var g = Plan(s);
        return new List<Piece> { Clevis(g), LugFitting(g), Pin(g) };
    }

    /// <summary>The lug swung by <paramref name="deg"/> about the pin; the clevis and pin stay.</summary>
    public static Dictionary<string, PiecePose> Pose(double deg) => new()
    {
        ["Clevis"] = PiecePose.At(Vector3.Zero),
        ["Pin"] = PiecePose.At(Vector3.Zero),
        ["Lug"] = new PiecePose(Vector3.Zero, Rot.AboutY((float)(deg * Math.PI / 180))),
    };
}
