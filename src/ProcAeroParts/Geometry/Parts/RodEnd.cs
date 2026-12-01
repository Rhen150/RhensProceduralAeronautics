using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 12, continued: spherical-bearing rod ends (docs/parts/12_hardware.md). Proportions are
/// straight-line fits in the bore B through two published rod ends, RBC Spherco AR5 (B 5/16) and
/// AR10 (B 5/8), female, standard series; both points land exactly on every line:
/// ball width W = B + 0.124, housing width T = 0.698 B + 0.126, head diameter D = 2 B + 0.25,
/// ball diameter = 1.6 B + 0.125, length to ball centre = 3.6 B + 0.25, flats = 1.2 B + 0.125,
/// thread length 2.4 B. The thread is the bore size (AR10: 5/8-18).
/// </summary>
public sealed record RodEndSize(float B)
{
    public float W => B + 0.124f;
    public float T => 0.698f * B + 0.126f;
    public float D => 2f * B + 0.25f;
    public float Ball => 1.6f * B + 0.125f;
    public float Length => 3.6f * B + 0.25f;
    public float Flats => 1.2f * B + 0.125f;
    public float ThreadLength => 2.4f * B;
    /// <summary>How far the housing can tilt on the ball before its face meets a clevis ear holding the ball's faces.</summary>
    public float MisalignDeg => MathF.Asin((W - T) / D) * 180f / MathF.PI;
}

public static class RodEnd
{
    private const float K = HydraulicSpec.InchF;

    /// <summary>The ball: a sphere cut to width W, bored B, on an axis along <paramref name="axis"/> through <paramref name="c"/>.</summary>
    public static void Ball(Piece p, Vector3 c, Vector3 axis, RodEndSize s)
    {
        float rb = s.Ball / 2f, hw = s.W / 2f, rf = MathF.Sqrt(rb * rb - hw * hw), bore = s.B / 2f + 0.003f;
        float a0 = MathF.Asin(hw / rb);
        // The game ball's curve is two bands (the bake's twelve are in its normal map): all that
        // shows of a ball is the sliver between its housing and the clevis ears.
        int bands = Lod.Game ? 2 : 12;
        var arc = Enumerable.Range(0, bands + 1).Select(i =>
        {
            float a = -a0 + 2f * a0 * i / bands;
            return (MathF.Cos(a) * rb * K, MathF.Sin(a) * rb * K);
        }).ToArray();
        var prof = new Profile()
            .Hard(Cell.Chrome, (bore * K, -hw * K), (rf * K, -hw * K))
            .Smooth(Cell.Chrome, arc)
            .Hard(Cell.Chrome, (rf * K, hw * K), (bore * K, hw * K), (bore * K, -hw * K));
        Prims.Lathe(p, prof, Hardware.M(c), axis, Hardware.Basis(axis).U, 32);
    }

    /// <summary>
    /// The rod end's body: housing round the ball (axis <paramref name="axis"/>), shank away from it
    /// along <paramref name="shank"/>. Female: a round body with two wrench flats and a threaded hole.
    /// Male: a short flatted body, the threaded stud and an AN316 jam nut.
    /// </summary>
    public static void Body(Piece p, Vector3 c, Vector3 axis, Vector3 shank, RodEndSize s, bool male)
    {
        float t = s.T / 2f, r = s.D / 2f, ch = 0.06f * s.D, ri = MathF.Sqrt(MathF.Pow(s.Ball / 2f, 2) - t * t);
        Hardware.Turned(p, c, axis, Cell.Steel, 40,
            (ri, -t), (r - ch, -t), (r, -t + ch), (r, t - ch), (r - ch, t), (ri, t), (ri, -t));
        // Neck: housing width, tapering from the head to the body.
        Vector3 side = Vector3.Normalize(Vector3.Cross(shank, axis));
        float bodyStart = r + 0.2f * s.B + 0.08f;
        var neck = new List<Vector2> { new(-r * 0.75f, r * 0.55f), new(r * 0.75f, r * 0.55f), new(s.Flats * 0.5f, bodyStart + 0.02f), new(-s.Flats * 0.5f, bodyStart + 0.02f) };
        Prims.Prism(p, neck.Select(q => q * K).ToList(), Hardware.M(c), axis, side, shank, -t * K, t * K, Cell.Steel);
        // Body with two wrench flats facing along the ball axis.
        float br = s.Flats * 0.62f, half = s.Flats / 2f;
        var sec = Prims.Hull(Prims.Circle(br, Lod.Seg(28)).Select(q => new Vector2(Math.Clamp(q.X, -half, half), q.Y))).Select(q => q * K).ToList();
        float bodyEnd = male ? bodyStart + 0.9f * s.B + 0.1f : s.Length;
        Prims.Prism(p, sec, Hardware.M(c), shank, axis, side, bodyStart * K, bodyEnd * K, Cell.Steel);
        if (!male)
        {
            // Threaded bore in the end face (shown as a dark disc).
            Hardware.Turned(p, c + shank * (bodyEnd + 0.002f), shank, Cell.DarkMetal, 20, (0f, 0f), (s.B / 2f, 0f), (s.B / 2f, 0.001f), (0f, 0.001f));
            return;
        }
        var an = Hardware.Nearest(s.B);
        float studEnd = bodyEnd + s.ThreadLength;
        Hardware.TurnedSmooth(p, c + shank * bodyEnd, shank, Cell.Steel, 20, (s.B / 2f * 0.96f, 0f), (s.B / 2f * 0.96f, studEnd - bodyEnd - 0.04f), (s.B / 2f * 0.75f, studEnd - bodyEnd), (0f, studEnd - bodyEnd + 0.001f));
        // AN316 jam nut: a thin hex run up against the body.
        var (u, v) = Hardware.Basis(shank);
        var hex = Enumerable.Range(0, 6).Select(i =>
        {
            float a = MathF.PI / 3f * i + MathF.PI / 6f, rr = an.NutAF / 2f / MathF.Cos(MathF.PI / 6f);
            return new Vector2(MathF.Cos(a) * rr, MathF.Sin(a) * rr) * K;
        }).ToList();
        Prims.Prism(p, hex, Hardware.M(c), shank, u, v, (bodyEnd + 0.01f) * K, (bodyEnd + 0.01f + 0.55f * an.NutH) * K, Cell.Steel);
    }
}
