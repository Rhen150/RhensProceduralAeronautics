using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// Detailed meshes for the landing gear (owner, 2026-11-19: "more detail ... wheel patterns,
/// hydraulic parts"): treaded tyres on dished rims with lug nuts, brake packs, gland rings, hose
/// ports and clevises on the hydraulic cylinders, I-section braces, and line and valve detail on the
/// shock struts. Every builder stays inside its piece's pool; the tests build every gear at its
/// slider extremes to prove it.
/// </summary>
public static class Details
{
    public const int WheelSegments = 20, LugNuts = 5;

    /// <summary>
    /// A wheel about its axle (local Y), outboard face toward +Y when <paramref name="outboard"/> is
    /// +1, else -Y. A tyre with two tread grooves and rounded shoulders, a dished inboard rim, and an
    /// outboard hub with a raised cap and a ring of lug nuts.
    /// </summary>
    public static void Wheel(Piece p, float r, float w, int outboard)
    {
        int first = p.VertexCount, firstIdx = p.Indices.Count;
        var prof = new Profile()
            // Inboard rim: hub face, then the dish out to the bead.
            .Hard(Cell.Hub, (0f, -0.28f * w), (0.34f * r, -0.28f * w), (0.52f * r, -0.44f * w))
            // Tyre: sidewall, shoulder, two grooves in the crown, shoulder, sidewall.
            .Smooth(Cell.Rubber,
                (0.52f * r, -0.44f * w), (0.75f * r, -0.50f * w), (0.97f * r, -0.38f * w), (r, -0.20f * w),
                (0.93f * r, -0.15f * w), (r, -0.10f * w), (r, 0.10f * w), (0.93f * r, 0.15f * w),
                (r, 0.20f * w), (0.97f * r, 0.38f * w), (0.75f * r, 0.50f * w), (0.52f * r, 0.44f * w))
            // Outboard: the dish down to the hub face, the raised cap.
            .Hard(Cell.Hub, (0.52f * r, 0.44f * w), (0.36f * r, 0.26f * w), (0.22f * r, 0.26f * w), (0.16f * r, 0.36f * w), (0f, 0.36f * w));
        Prims.Lathe(p, prof, Vector3.Zero, Vector3.UnitY, Vector3.UnitX, WheelSegments);
        // Lug nuts on the hub face.
        for (int i = 0; i < LugNuts; i++)
        {
            float a = 2f * MathF.PI * i / LugNuts;
            Vector3 at = new(0.29f * r * MathF.Cos(a), 0.275f * w, 0.29f * r * MathF.Sin(a));
            Prims.Box(p, at, new Vector3(0.035f * r, 0.018f * w + 0.002f, 0.035f * r), Rot.AboutY(-a), Cell.DarkMetal);
        }
        // Lightening holes round the outboard dish, between the nuts: dark recesses.
        for (int i = 0; i < LugNuts; i++)
        {
            float a = 2f * MathF.PI * (i + 0.5f) / LugNuts;
            Vector3 at = new(0.44f * r * MathF.Cos(a), 0.355f * w, 0.44f * r * MathF.Sin(a));
            Quaternion tilt = Quaternion.Concatenate(Rot.AboutZ(0.75f), Rot.AboutY(-a));
            Prims.Box(p, at, new Vector3(0.045f * r, 0.012f * w + 0.002f, 0.075f * r), tilt, Cell.DarkMetal);
        }
        if (outboard < 0) TurnOver(p, first, firstIdx);
    }

    /// <summary>
    /// A brake pack inboard of a wheel: the disc housing inside the rim and a caliper on top. It sits
    /// on the axle and does not turn with the wheel.
    /// </summary>
    public static void Brake(Piece p, float r, float w, int outboard)
    {
        int first = p.VertexCount, firstIdx = p.Indices.Count;
        Prims.Cylinder(p, new Vector3(0f, -0.22f * w, 0f), new Vector3(0f, -0.46f * w, 0f), 0.33f * r, 10, Cell.DarkMetal, Cell.Hub);
        Prims.Box(p, new Vector3(0f, -0.34f * w, 0.36f * r), new Vector3(0.12f * r, 0.11f * w, 0.06f * r), Quaternion.Identity, Cell.StrutPaint);
        if (outboard < 0) TurnOver(p, first, firstIdx);
    }

    /// <summary>Turns the vertices from <paramref name="first"/> half a turn about Z, so +Y becomes -Y (a proper turn: no winding change).</summary>
    private static void TurnOver(Piece p, int first, int firstIdx)
    {
        Quaternion q = Rot.AboutZ(MathF.PI);
        for (int i = first; i < p.VertexCount; i++)
        {
            p.Positions[i] = Vector3.Transform(p.Positions[i], q);
            p.Normals[i] = Vector3.Transform(p.Normals[i], q);
        }
    }

    /// <summary>An I-section link from its origin along +X, pinned on Y at both ends.</summary>
    public static void IBeamLink(Piece p, float length, float halfDepth, float halfWidth, float eye, Cell cell)
    {
        float inset = 0.6f * eye, half = MathF.Max(length / 2f - inset, 0.001f), mid = length / 2f;
        float flange = 0.22f * halfDepth;
        // Web, then the two flanges.
        Prims.Box(p, new Vector3(mid, 0f, 0f), new Vector3(half, 0.3f * halfWidth, halfDepth - flange), Quaternion.Identity, cell);
        foreach (float s in new[] { -1f, 1f })
            Prims.Box(p, new Vector3(mid, 0f, s * (halfDepth - flange / 2f)), new Vector3(half, halfWidth, flange / 2f), Quaternion.Identity, cell);
        foreach (float x in new[] { 0f, length })
            Prims.Cylinder(p, new Vector3(x, -1.15f * halfWidth, 0f), new Vector3(x, 1.15f * halfWidth, 0f), eye, 7, Cell.DarkMetal);
    }

    /// <summary>
    /// A hydraulic cylinder's barrel from its origin along +X: the tube, its mounting eye, a gland
    /// ring where the rod comes out, and a hose port near each end.
    /// </summary>
    public static void Barrel(Piece p, float length, float radius, Cell cell)
    {
        Prims.Cylinder(p, new Vector3(0.6f * radius, 0f, 0f), new Vector3(length, 0f, 0f), radius, 10, cell);
        Prims.Cylinder(p, new Vector3(0f, -0.9f * radius, 0f), new Vector3(0f, 0.9f * radius, 0f), 0.8f * radius, 7, Cell.DarkMetal);
        float gland = MathF.Min(0.12f * length, 1.4f * radius);
        Prims.Cylinder(p, new Vector3(length - gland, 0f, 0f), new Vector3(length + 0.02f * radius, 0f, 0f), 1.18f * radius, 10, Cell.DarkMetal);
        foreach (float x in new[] { 0.6f * radius + 0.5f * gland, length - 1.6f * gland })
            Prims.Box(p, new Vector3(x, 0f, radius * 1.05f), new Vector3(0.28f * radius, 0.28f * radius, 0.3f * radius), Quaternion.Identity, Cell.Chrome);
    }

    /// <summary>A hydraulic cylinder's rod from its origin along +X, with a clevis round its eye.</summary>
    public static void Rod(Piece p, float length, float radius)
    {
        Prims.Cylinder(p, new Vector3(0.6f * radius, 0f, 0f), new Vector3(length, 0f, 0f), 0.5f * radius, 10, Cell.Chrome);
        Prims.Cylinder(p, new Vector3(0f, -0.9f * radius, 0f), new Vector3(0f, 0.9f * radius, 0f), 0.75f * radius, 7, Cell.DarkMetal);
        Prims.Box(p, new Vector3(0.55f * radius, 0f, 0f), new Vector3(0.5f * radius, 1.0f * radius, 0.55f * radius), Quaternion.Identity, Cell.DarkMetal);
    }

    /// <summary>
    /// Shock-strut detail on a sleeve along -Z from <paramref name="top"/> to <paramref name="bottom"/>
    /// (strut frame, about the hinge): the gland nut where the piston enters, a hydraulic line down
    /// the side (+Y), and a charging valve near the top on the <paramref name="back"/> side.
    /// </summary>
    public static void Sleeve(Piece p, float rs, float top, float bottom, Vector3 back, bool cap)
    {
        Prims.Cylinder(p, new Vector3(0f, 0f, bottom + 0.9f * rs), new Vector3(0f, 0f, bottom - 0.04f * rs), 1.14f * rs, 14, Cell.DarkMetal);
        if (cap) Prims.Cylinder(p, new Vector3(0f, 0f, top + 0.12f * rs), new Vector3(0f, 0f, top - 0.6f * rs), 1.08f * rs, 12, Cell.DarkMetal);
        Prims.Cylinder(p, new Vector3(0f, 1.12f * rs, top - 0.8f * rs), new Vector3(0f, 1.12f * rs, bottom + 1.0f * rs), 0.11f * rs, 6, Cell.Chrome);
        Prims.Box(p, back * (1.05f * rs) + new Vector3(0f, 0f, top - 1.4f * rs), new Vector3(0.22f * rs, 0.18f * rs, 0.32f * rs), Quaternion.Identity, Cell.Chrome);
    }
}
