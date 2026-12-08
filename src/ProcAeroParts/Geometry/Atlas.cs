using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// Lays out every chart of a part's pieces in one texture (phase 5), all at one texel density, so
/// the part bakes into a single normal map and AO map.
///
/// The layout is a function of the charts' sizes alone. The game builds the part's preset at its
/// reference size, packs that, and applies the same layout (<see cref="Apply"/>) to the mesh at the
/// player's size: a piece's charts are numbered in build order, which the size does not change
/// (see <see cref="Lod"/>), so each chart lands on the pixels baked for it and stretches with the part.
/// </summary>
public static class Atlas
{
    /// <summary>Where one chart goes: its own (metres) bottom-left corner, whether it turns a quarter, and its place in the unit square.</summary>
    public readonly record struct Place(Vector2 Min, Vector2 Size, bool Turned, Vector2 At);

    /// <summary>A packed part: per piece, per chart, its place; and the scale, in texture units per metre.</summary>
    public sealed record Layout(IReadOnlyList<Place[]> Pieces, float Scale, int Resolution, bool Fits)
    {
        /// <summary>Texture pixels per inch of surface.</summary>
        public float PxPerInch => Scale * 0.0254f * Resolution;
    }

    /// <summary>
    /// Packs at <see cref="ResolutionFor"/>, doubling the texture (to 2048 at most) while the charts
    /// do not fit or come out under half the target density: a part of many small charts needs room
    /// for its padding.
    /// </summary>
    public static Layout PackFor(IReadOnlyList<Piece> pieces, float pxPerInch = 8.89f)
    {
        int res = ResolutionFor(pieces, pxPerInch);
        Layout l = Pack(pieces, res);
        while (res < 2048 && (!l.Fits || l.PxPerInch < 0.5f * pxPerInch))
            l = Pack(pieces, res *= 2);
        return l;
    }

    /// <summary>
    /// The texture size for a part: the power of two (128 to 2048) that comes closest to
    /// <paramref name="pxPerInch"/> of texture per inch of surface once the charts are packed (about
    /// 80% of the square is used). Owner, 2026-11-19: "2k at max but these are not high end
    /// photorealistic shots". Target 350 px per metre (8.9 px per inch), stock KSA's own density: a KSA
    /// developer measured every stock atlas, and the landing gear atlas (CoreLandingA) sits at 350 px/m
    /// median, large round parts at 160 to 250, parts seen close up (hatches, IVA) above 450.
    /// </summary>
    public static int ResolutionFor(IReadOnlyList<Piece> pieces, float pxPerInch = 8.89f)
    {
        double area = 0;
        foreach (Piece p in pieces)
        {
            var lo = Enumerable.Repeat(new Vector2(float.MaxValue), p.ChartCount).ToArray();
            var hi = Enumerable.Repeat(new Vector2(float.MinValue), p.ChartCount).ToArray();
            for (int i = 0; i < p.VertexCount; i++)
            {
                lo[p.Charts[i]] = Vector2.Min(lo[p.Charts[i]], p.Uv2[i]);
                hi[p.Charts[i]] = Vector2.Max(hi[p.Charts[i]], p.Uv2[i]);
            }
            for (int c = 0; c < p.ChartCount; c++)
                if (lo[c].X <= hi[c].X) area += (double)(hi[c].X - lo[c].X) * (hi[c].Y - lo[c].Y);
        }
        double side = Math.Sqrt(area / 0.8) / 0.0254 * pxPerInch;
        int res = 128;
        while (res < 2048 && Math.Abs(Math.Log2(res * 2 / side)) < Math.Abs(Math.Log2(res / side))) res *= 2;
        return res;
    }

    /// <summary>Packs the charts of <paramref name="pieces"/> (each piece's <see cref="Piece.Uv2"/> in metres).</summary>
    public static Layout Pack(IReadOnlyList<Piece> pieces, int resolution = 2048, int padPx = 0)
    {
        var charts = new List<(int Piece, int Chart, Vector2 Min, Vector2 Size)>();
        for (int pi = 0; pi < pieces.Count; pi++)
        {
            Piece p = pieces[pi];
            var lo = Enumerable.Repeat(new Vector2(float.MaxValue), p.ChartCount).ToArray();
            var hi = Enumerable.Repeat(new Vector2(float.MinValue), p.ChartCount).ToArray();
            for (int i = 0; i < p.VertexCount; i++)
            {
                int c = p.Charts[i];
                lo[c] = Vector2.Min(lo[c], p.Uv2[i]);
                hi[c] = Vector2.Max(hi[c], p.Uv2[i]);
            }
            for (int c = 0; c < p.ChartCount; c++)
                if (lo[c].X <= hi[c].X) charts.Add((pi, c, lo[c], Vector2.Max(hi[c] - lo[c], new Vector2(1e-5f))));
        }
        // Padding: 1 px at 128 and 256, 2 at 512, 4 at 1024, 8 at 2048, unless given.
        if (padPx <= 0) padPx = Math.Max(1, resolution / 256);
        float pad = padPx / (float)resolution;
        double area = charts.Sum(c => (double)c.Size.X * c.Size.Y);
        // Each chart is a rectangle (its bounds). They are placed largest first, each where its top
        // comes lowest on the skyline of what is already placed, turned a quarter where that is
        // lower, and the scale is the largest at which all fit, found by halving. (Maximal
        // rectangles packed a little tighter but took over ten minutes on the assemblies' few
        // thousand charts.) Until 2026-11-22 this was a shelf packer: rows of charts, tallest first.
        // It left the sheets 33 to 41% full (owner: "are you sure the texture space is used
        // efficiently when the UVs are unwrapped?").
        var order = Enumerable.Range(0, charts.Count)
            .OrderByDescending(k => MathF.Max(charts[k].Size.X, charts[k].Size.Y))
            .ThenByDescending(k => charts[k].Size.X * charts[k].Size.Y).ThenBy(k => k).ToList();
        var at = new Vector2[charts.Count];
        var turned = new bool[charts.Count];
        bool Try(float sc, Vector2[] outAt, bool[] outTurned)
        {
            // The skyline: the top edge of what is placed so far, as steps (x, y, width) left to right.
            var sky = new List<(float X, float Y, float W)> { (pad, pad, 1f - pad) };
            foreach (int k in order)
            {
                float w = charts[k].Size.X * sc + pad, h = charts[k].Size.Y * sc + pad;
                int best = -1;
                bool bestTurn = false;
                float bestTop = float.MaxValue, bestX = float.MaxValue, bestY = 0f;
                for (int t = 0; t < 2; t++)
                {
                    float cw = t == 0 ? w : h, ch = t == 0 ? h : w;
                    for (int n = 0; n < sky.Count; n++)
                    {
                        float x = sky[n].X;
                        if (x + cw > 1f + 1e-6f) break;
                        float y = 0f, left = cw;
                        for (int m = n; m < sky.Count && left > 1e-7f; m++)
                        {
                            y = MathF.Max(y, sky[m].Y);
                            left -= sky[m].W;
                        }
                        if (y + ch > 1f + 1e-6f) continue;
                        if (y + ch < bestTop - 1e-7f || (MathF.Abs(y + ch - bestTop) <= 1e-7f && x < bestX))
                        {
                            best = n; bestTurn = t == 1; bestTop = y + ch; bestX = x; bestY = y;
                        }
                    }
                }
                if (best < 0) return false;
                float pw = bestTurn ? h : w;
                outAt[k] = new Vector2(bestX, bestY);
                outTurned[k] = bestTurn;
                // the new step, and the steps it covers shortened or dropped
                float end = bestX + pw;
                sky.Insert(best, (bestX, bestTop, pw));
                int q = best + 1;
                while (q < sky.Count)
                {
                    var n2 = sky[q];
                    if (n2.X + n2.W <= end + 1e-7f) { sky.RemoveAt(q); continue; }
                    if (n2.X < end) sky[q] = (end, n2.Y, n2.X + n2.W - end);
                    break;
                }
                // neighbours at one height merge
                for (int m = 0; m + 1 < sky.Count; )
                {
                    if (MathF.Abs(sky[m].Y - sky[m + 1].Y) < 1e-7f) { sky[m] = (sky[m].X, sky[m].Y, sky[m].W + sky[m + 1].W); sky.RemoveAt(m + 1); }
                    else m++;
                }
            }
            return true;
        }
        float hiScale = (float)Math.Sqrt(1.0 / Math.Max(area, 1e-12)), loScale = 0f, scale = 0f;
        bool fitted = false;
        var tAt = new Vector2[charts.Count];
        var tTurned = new bool[charts.Count];
        for (int attempt = 0; attempt < 18; attempt++)
        {
            float mid = attempt == 0 ? hiScale * 0.92f : (loScale + hiScale) / 2f;
            if (Try(mid, tAt, tTurned))
            {
                loScale = scale = mid;
                fitted = true;
                Array.Copy(tAt, at, at.Length);
                Array.Copy(tTurned, turned, turned.Length);
            }
            else hiScale = mid;
        }
        if (!fitted)
            for (scale = hiScale * 0.5f; scale > 1e-6f && !(fitted = Try(scale, at, turned)); scale *= 0.8f) { }
        var result = pieces.Select(p => new Place[p.ChartCount]).ToArray();
        for (int k = 0; k < charts.Count; k++)
        {
            var c = charts[k];
            result[c.Piece][c.Chart] = new Place(c.Min, c.Size, turned[k], at[k]);
        }
        return new Layout(result, scale, resolution, fitted);
    }

    /// <summary>
    /// Writes each vertex's packed UV over its chart coordinates, in the game's convention (v = 0 at
    /// the image's top row, as <see cref="Piece.Uvs"/>). A chart turned a quarter is rotated, never
    /// mirrored, so the baked normals keep their sense.
    /// </summary>
    public static void Apply(IReadOnlyList<Piece> pieces, Layout layout)
    {
        for (int pi = 0; pi < pieces.Count; pi++)
        {
            Piece p = pieces[pi];
            Place[] places = layout.Pieces[pi];
            // This mesh's own chart bounds: at another size a chart is bigger or smaller than the
            // packed one, and is fitted to the packed one's box (stretching with the part).
            var lo = Enumerable.Repeat(new Vector2(float.MaxValue), p.ChartCount).ToArray();
            var hi = Enumerable.Repeat(new Vector2(float.MinValue), p.ChartCount).ToArray();
            for (int i = 0; i < p.VertexCount; i++)
            {
                lo[p.Charts[i]] = Vector2.Min(lo[p.Charts[i]], p.Uv2[i]);
                hi[p.Charts[i]] = Vector2.Max(hi[p.Charts[i]], p.Uv2[i]);
            }
            for (int i = 0; i < p.VertexCount; i++)
            {
                int c = p.Charts[i];
                if (c >= places.Length) continue;
                Place pl = places[c];
                Vector2 l = (p.Uv2[i] - lo[c]) / Vector2.Max(hi[c] - lo[c], new Vector2(1e-5f)) * pl.Size;
                if (pl.Turned) l = new Vector2(pl.Size.Y - l.Y, l.X);
                Vector2 uv = pl.At + l * layout.Scale;
                p.Uv2[i] = new Vector2(uv.X, 1f - uv.Y);
            }
        }
    }
}
