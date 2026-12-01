using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// The spare-mesh pool a piece is drawn from. KSA sizes its one part vertex buffer when the game
/// loads, so the mod ships blank "slot" meshes of these sizes and rewrites them per part (the
/// pattern LTAK's procedural wing proved). <see cref="Pools.Capacity"/> is the contract; a test
/// builds every piece at its extremes and checks it fits.
/// </summary>
public enum Pool
{
    Large,
    Medium,
    Small,
    /// <summary>Reference models built in isolation (docs/PARTS_PLAN.md phases 2-4): no game budget yet.</summary>
    Reference,
}

public static class Pools
{
    public static int Capacity(Pool pool) => pool switch
    {
        Pool.Large => 768,
        Pool.Medium => 256,
        Pool.Small => 128,
        Pool.Reference => 1 << 20,
        _ => throw new ArgumentOutOfRangeException(nameof(pool)),
    };

    /// <summary>Index capacity per slot. The game draws both windings, so this is twice a one-sided mesh's.</summary>
    public static int IndexCapacity(Pool pool) => Capacity(pool) * 12;

    /// <summary>How many slots of each pool the atlas ships.</summary>
    public static int SlotCount(Pool pool) => pool switch
    {
        Pool.Large => 128,
        Pool.Medium => 192,
        Pool.Small => 96,
        Pool.Reference => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(pool)),
    };
}

/// <summary>
/// One moving or fixed piece of a procedural part: a triangle mesh in its own local frame, plus
/// where that frame sits in the part at rest. Triangles are wound counter-clockwise seen from
/// outside (one winding; the game's slot upload writes both).
/// </summary>
public sealed class Piece
{
    public required string Name { get; init; }
    public required Pool Pool { get; init; }

    /// <summary>The piece's origin in the part frame at rest; its mesh is relative to this point.</summary>
    public Vector3 Origin { get; set; }

    /// <summary>For hinged pieces: the hinge axis in the part frame at rest, through <see cref="Origin"/>.</summary>
    public Vector3? HingeAxis { get; set; }

    public readonly List<Vector3> Positions = new();
    public readonly List<Vector3> Normals = new();
    public readonly List<Vector2> Uvs = new();
    public readonly List<int> Indices = new();

    /// <summary>
    /// The unwrap the baked maps use (phase 5): each vertex's place in its chart, in metres of
    /// surface, before <see cref="Atlas.Pack"/> lays the part's charts out in the unit square.
    /// UV0 (<see cref="Uvs"/>) stays the palette mapping.
    /// </summary>
    public readonly List<Vector2> Uv2 = new();

    /// <summary>The chart each vertex belongs to; charts are numbered in the order they were started.</summary>
    public readonly List<int> Charts = new();

    public int ChartCount { get; private set; }
    private int chart = -1;

    /// <summary>Starts a new chart: the vertices added after this, until the next call, unwrap together.</summary>
    public int NewChart() => chart = ChartCount++;

    public int VertexCount => Positions.Count;

    /// <summary>A vertex with no unwrap of its own: it gets a one-vertex chart at the origin (bake-only detail needs none).</summary>
    public int Add(Vector3 position, Vector3 normal, Vector2 uv) => Add(position, normal, uv, Vector2.Zero);

    public int Add(Vector3 position, Vector3 normal, Vector2 uv, Vector2 uv2)
    {
        Positions.Add(position);
        float len = normal.Length();
        Normals.Add(len > 1e-9f ? normal / len : Vector3.UnitZ);
        Uvs.Add(uv);
        Uv2.Add(uv2);
        if (chart < 0) NewChart();
        Charts.Add(chart);
        return Positions.Count - 1;
    }

    /// <summary>Copies another piece's mesh into this one (its frame must already match), charts and all.</summary>
    public void Append(Piece src)
    {
        int off = VertexCount, chartOff = ChartCount;
        for (int i = 0; i < src.VertexCount; i++)
        {
            Positions.Add(src.Positions[i]);
            Normals.Add(src.Normals[i]);
            Uvs.Add(src.Uvs[i]);
            Uv2.Add(src.Uv2[i]);
            Charts.Add(src.Charts[i] + chartOff);
        }
        foreach (int i in src.Indices) Indices.Add(i + off);
        ChartCount += src.ChartCount;
        chart = -1;
    }

    /// <summary>
    /// A triangle wound so its face normal agrees with its vertices' normals. Every generator goes
    /// through this, so no shape has to get its own winding right.
    /// </summary>
    public void Tri(int a, int b, int c)
    {
        Vector3 face = Vector3.Cross(Positions[b] - Positions[a], Positions[c] - Positions[a]);
        if (face.LengthSquared() < 1e-20f) return;
        Vector3 vn = Normals[a] + Normals[b] + Normals[c];
        if (Vector3.Dot(face, vn) < 0f) (b, c) = (c, b);
        Indices.Add(a);
        Indices.Add(b);
        Indices.Add(c);
    }

    public void Quad(int a, int b, int c, int d)
    {
        Tri(a, b, c);
        Tri(a, c, d);
    }

    /// <summary>Moves every vertex by <paramref name="offset"/> (to re-centre on a pivot).</summary>
    public void Translate(Vector3 offset)
    {
        for (int i = 0; i < Positions.Count; i++) Positions[i] += offset;
    }

    /// <summary>
    /// Applies a linear map to positions and normals (rotation, or a reflection). A reflection flips
    /// handedness, so the winding is reversed to keep faces outward.
    /// </summary>
    public void Transform(Matrix4x4 m)
    {
        for (int i = 0; i < Positions.Count; i++)
        {
            Positions[i] = Vector3.Transform(Positions[i], m);
            Normals[i] = Vector3.Normalize(Vector3.TransformNormal(Normals[i], m));
        }
        if (m.GetDeterminant() < 0f)
            for (int i = 0; i < Indices.Count; i += 3) (Indices[i + 1], Indices[i + 2]) = (Indices[i + 2], Indices[i + 1]);
        Origin = Vector3.Transform(Origin, m);
        if (HingeAxis is { } h) HingeAxis = Vector3.Normalize(Vector3.TransformNormal(h, m));
    }

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (Vector3 p in Positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return (min, max);
    }
}

/// <summary>Where a piece sits in the part for one pose: its origin and its turn, part frame.</summary>
public readonly record struct PiecePose(Vector3 Position, Quaternion Rotation)
{
    public static PiecePose At(Vector3 p) => new(p, Quaternion.Identity);
}

public static class Rot
{
    public const float Deg = MathF.PI / 180f;

    public static Quaternion About(Vector3 axis, float radians) =>
        Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), radians);

    public static Quaternion AboutX(float radians) => About(Vector3.UnitX, radians);
    public static Quaternion AboutY(float radians) => About(Vector3.UnitY, radians);
    public static Quaternion AboutZ(float radians) => About(Vector3.UnitZ, radians);
}
