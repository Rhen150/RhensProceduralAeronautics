using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// Where a wing panel and its built-in surface lie on the wing's own texture sheet
/// (ProcAeroParts_wing_*.png, painted by tools/wing_skin.py: keep the numbers there in step; a test
/// holds them here).
///
/// The palette (<see cref="Palette"/>) gave a wing one flat colour. A wing is rebuilt at whatever
/// size the player asks for, so its unwrap cannot come from Blender and cannot be in metres: it is
/// in shares. Across the sheet runs the span share, root at the left; down the sheet runs the way
/// round the section, unfolded about the leading edge: upper trailing edge at the top of the chart,
/// leading edge in the middle, lower trailing edge at the bottom. So the only seam on a panel is its
/// trailing edge, and a line painted at a chord share follows the wing's own taper and sweep.
///
/// The chart is laid out so that, seen from outside, the sheet is not mirrored on either surface
/// (upper: tip to the right, leading edge toward the viewer's bottom; it is the same picture a
/// Blender unwrap would give), which keeps a normal map's green channel the way round the baked
/// parts have it.
///
/// UVs are in the glTF sense: v = 0 is the image's top row.
/// </summary>
public static class WingSkin
{
    /// <summary>Span share 0 to 1 runs across this much of the sheet.</summary>
    public const float U0 = 0.005f, U1 = 0.995f;

    /// <summary>The panel's chart: upper trailing edge at <see cref="PanelV0"/>, leading edge half way, lower trailing edge at <see cref="PanelV1"/>.</summary>
    public const float PanelV0 = 0.005f, PanelV1 = 0.685f;

    /// <summary>The moving surface's chart, the same way round: its nose in the middle.</summary>
    public const float SurfaceV0 = 0.705f, SurfaceV1 = 0.955f;

    /// <summary>A plain dark strip for what is never looked at square on: end faces and the cove a surface turns in.</summary>
    public const float EdgeV0 = 0.965f, EdgeV1 = 0.995f;

    /// <summary>
    /// A point of a chart. <paramref name="share"/> is the span share (for a surface: along its own
    /// span); <paramref name="chord"/> is 0 at the leading edge (a surface: at its nose's front) and
    /// 1 at the trailing edge; <paramref name="upper"/> says which side of the fold.
    /// </summary>
    public static Vector2 Chart(float v0, float v1, double share, double chord, bool upper)
    {
        double c = Math.Clamp(chord, 0.0, 1.0);
        double w = upper ? 1.0 - c : 1.0 + c;
        return new Vector2((float)(U0 + Math.Clamp(share, 0.0, 1.0) * (U1 - U0)), (float)(v0 + w / 2.0 * (v1 - v0)));
    }

    public static Vector2 Panel(double eta, double chord, bool upper) => Chart(PanelV0, PanelV1, eta, chord, upper);

    public static Vector2 Surface(double share, double chord, bool upper) => Chart(SurfaceV0, SurfaceV1, share, chord, upper);

    /// <summary>A point of the edge strip: <paramref name="along"/> across the sheet, <paramref name="across"/> 0 to 1 down the strip. Never collapsed to a point (see <see cref="Palette"/>).</summary>
    public static Vector2 Edge(double along, double across) =>
        new((float)(U0 + Math.Clamp(along, 0.0, 1.0) * (U1 - U0)), (float)(EdgeV0 + (0.1 + 0.8 * Math.Clamp(across, 0.0, 1.0)) * (EdgeV1 - EdgeV0)));

    /// <summary>
    /// Lofts one run of a panel between two span stations and caps both ends, with the sheet's
    /// unwrap. Both rings are the same section; <paramref name="trailing"/> is the ring index of
    /// the trailing edge (a whole section, a moving surface) or of the last upper point before a
    /// cove. Points <paramref name="trailing"/> + 1 to <paramref name="coveEnd"/> - 1 are a cove's
    /// arc (none when <paramref name="coveEnd"/> equals <paramref name="trailing"/>).
    ///
    /// Normals are the closed ring's, as <see cref="Loft"/> makes them, so the seam vertices this
    /// adds (one at the trailing edge, two at a cove) shade exactly like the single vertex did.
    /// </summary>
    public static void Skin(Piece piece, Vector3[] ring0, Vector3[] ring1, int trailing, int coveEnd,
        Func<int, int, Vector2> chart, Func<int, int, Vector2> cove, Func<int, int, Vector2> cap)
    {
        int n = ring0.Length;
        var rings = new[] { ring0, ring1 };
        var nrm = new Vector3[2][];
        for (int k = 0; k < 2; k++)
        {
            Vector3[] ring = rings[k];
            Vector3 centre = Loft.Centroid(ring);
            nrm[k] = new Vector3[n];
            for (int j = 0; j < n; j++)
            {
                Vector3 t = ring[(j + 1) % n] - ring[(j - 1 + n) % n];
                Vector3 e = ring1[j] - ring0[j];
                Vector3 nv = Vector3.Cross(t, e);
                if (Vector3.Dot(nv, ring[j] - centre) < 0f) nv = -nv;
                nrm[k][j] = nv;
            }
        }

        // The chart's run: from the trailing edge (or the cove's upper lip) forward over the top to
        // the leading edge, and back along the bottom to the trailing edge (or the cove's lower lip).
        var run = new List<int>();
        for (int j = trailing; j >= 0; j--) run.Add(j);
        for (int j = n - 1; j > coveEnd; j--) run.Add(j);
        run.Add(coveEnd);
        Strip(piece, rings, nrm, run, (k, t) => chart(k, t));

        if (coveEnd > trailing)
        {
            var arc = new List<int>();
            for (int j = trailing; j <= coveEnd; j++) arc.Add(j);
            Strip(piece, rings, nrm, arc, (k, t) => cove(k, t));
        }

        for (int k = 0; k < 2; k++)
        {
            Vector3 outward = Loft.Centroid(rings[k]) - Loft.Centroid(rings[1 - k]);
            int first = piece.VertexCount;
            for (int j = 0; j < n; j++) piece.Add(rings[k][j], outward, cap(k, j));
            for (int j = 1; j + 1 < n; j++) piece.Tri(first, first + j, first + j + 1);
        }
    }

    /// <summary>One band between the two rings along a run of ring indices; <paramref name="uv"/> takes the ring and the place in the run.</summary>
    private static void Strip(Piece piece, Vector3[][] rings, Vector3[][] nrm, List<int> run, Func<int, int, Vector2> uv)
    {
        var idx = new int[2, run.Count];
        for (int k = 0; k < 2; k++)
            for (int t = 0; t < run.Count; t++)
                idx[k, t] = piece.Add(rings[k][run[t]], nrm[k][run[t]], uv(k, t));
        for (int t = 0; t + 1 < run.Count; t++)
            piece.Quad(idx[0, t], idx[1, t], idx[1, t + 1], idx[0, t + 1]);
    }
}
