namespace ProcAeroParts.Geometry;

/// <summary>
/// Which version of a piece the generators build (docs/PARTS_PLAN.md, phase 5).
/// </summary>
public enum Detail
{
    /// <summary>
    /// The bake source: the full reference model plus detail that exists only to be baked into the
    /// game mesh's normal and AO maps (brake lines, wiring, clamps, rivets, placards).
    /// </summary>
    Bake,

    /// <summary>
    /// The game mesh the bake lands on. The same generator with fewer segments on turned shapes, the
    /// bake-only detail left out, and small hardware simplified: bolt heads and nuts stay as plain
    /// hexes (they stand out of the silhouette), while washers, cotter pins, nut crowns, grease
    /// nipples and thread ends are baked. Not a minimal mesh (owner, 2026-11-19: "modern games can
    /// handle geometry so again don't make it too lowpoly").
    /// </summary>
    Game,
}

/// <summary>
/// The detail level the generators read while building. Ambient, per thread, so the two dozen
/// generators and their helpers need no extra parameter: <c>using (Lod.Use(Detail.Game)) Build(...)</c>.
///
/// Every segment count in the game level is a fixed function of the bake level's, never of the
/// part's size, so a piece has the same vertex order at every size of a preset. That is what lets
/// one bake (and one unwrap) serve the whole slider range.
/// </summary>
public static class Lod
{
    [ThreadStatic] private static Detail? current;

    public static Detail Current => current ?? Detail.Bake;
    public static bool Bake => Current == Detail.Bake;
    public static bool Game => Current == Detail.Game;

    public static IDisposable Use(Detail d)
    {
        Detail? before = current;
        current = d;
        return new Restore(before);
    }

    private sealed class Restore(Detail? before) : IDisposable
    {
        public void Dispose() => current = before;
    }

    /// <summary>
    /// Segments round a turned shape: unchanged for the bake; fewer in the game, in steps of 4, never
    /// below 8. Up to 8 stays as it is (hexes, small pins).
    /// 64 and over is halved (64 -> 32: tyres and wheel rims, whose outline is the gear's largest
    /// circle). Below that about n / 2.75: 56 -> 20, 48 -> 16, 40 -> 16, 32 -> 12, 28 -> 12,
    /// 24 -> 8, 20 -> 8, 16 -> 8, 12 -> 8.
    /// Until 2026-11-22 everything was halved (48 -> 24, 32 -> 16). Owner, that day: "most of our
    /// savings will come from baking our highpoly details into a lowpoly version" and "go ahead and
    /// keep working on baking to reduce geometry": the stock leg is 2 800 triangles, our nose gear's
    /// game mesh was 25 540, and its weight was in the round ends of lugs, the bearing balls and the
    /// turned bosses, each 450 to 640 triangles at 5 to 14 cm across. The normal map carries their
    /// roundness; only the outline gets coarser.
    /// </summary>
    public static int Seg(int n)
    {
        if (Bake || n <= 8) return n;
        if (n >= 64) return n / 2;
        return Math.Max(8, 4 * (int)MathF.Round(n / 11f, MidpointRounding.AwayFromZero));
    }
}
