using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// Joins rings of equal size point to point, with smooth normals along the sides and flat caps at
/// both ends. Rings are closed loops; caps are fans from point 0, which is right for any ring that
/// is star-shaped about that point (every section here is).
/// </summary>
public static class Loft
{
    /// <param name="closed">False for open rings (an arc, like a pod's shell over its gear slot):
    /// no band joins the last point to the first, and neither end is capped.</param>
    public static void Build(Piece piece, IReadOnlyList<Vector3[]> rings, Func<Vector3, Vector2> uv, bool capStart = true, bool capEnd = true, bool closed = true)
    {
        int n = rings[0].Length, m = rings.Count;
        var idx = new int[m, n];
        for (int k = 0; k < m; k++)
        {
            Vector3[] ring = rings[k];
            Vector3 centre = Centroid(ring);
            Vector3[] prevRing = rings[Math.Max(k - 1, 0)], nextRing = rings[Math.Min(k + 1, m - 1)];
            for (int j = 0; j < n; j++)
            {
                Vector3 t = closed
                    ? ring[(j + 1) % n] - ring[(j - 1 + n) % n]
                    : ring[Math.Min(j + 1, n - 1)] - ring[Math.Max(j - 1, 0)];
                Vector3 e = nextRing[j] - prevRing[j];
                Vector3 nrm = Vector3.Cross(t, e);
                if (Vector3.Dot(nrm, ring[j] - centre) < 0f) nrm = -nrm;
                idx[k, j] = piece.Add(ring[j], nrm, uv(ring[j]));
            }
        }
        for (int k = 0; k + 1 < m; k++)
            for (int j = 0; j < (closed ? n : n - 1); j++)
            {
                int jn = (j + 1) % n;
                piece.Quad(idx[k, j], idx[k + 1, j], idx[k + 1, jn], idx[k, jn]);
            }
        if (!closed) return;
        if (capStart) Cap(piece, rings[0], Centroid(rings[0]) - Centroid(rings[1]), uv);
        if (capEnd) Cap(piece, rings[m - 1], Centroid(rings[m - 1]) - Centroid(rings[m - 2]), uv);
    }

    private static void Cap(Piece piece, Vector3[] ring, Vector3 outward, Func<Vector3, Vector2> uv)
    {
        int first = -1;
        for (int j = 0; j < ring.Length; j++)
        {
            int v = piece.Add(ring[j], outward, uv(ring[j]));
            if (first < 0) first = v;
        }
        for (int j = 1; j + 1 < ring.Length; j++) piece.Tri(first, first + j, first + j + 1);
    }

    public static Vector3 Centroid(Vector3[] ring)
    {
        Vector3 c = Vector3.Zero;
        foreach (Vector3 p in ring) c += p;
        return c / ring.Length;
    }
}
