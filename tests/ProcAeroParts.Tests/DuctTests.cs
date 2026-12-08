using System.Numerics;
using System.Text.Json;
using ProcAeroParts.Ksa;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>
/// The procedural intake and duct (src/ProcAeroParts.Ksa/Ksa/DuctGeometry.cs), which uses nothing of the
/// game and so is compiled into these tests: its craft-file packing, and the mesh for one intake, a
/// mirrored pair either way, and two to four round the engine's axis.
/// </summary>
public class DuctTests
{
    /// <summary>How many vertices each intake's own mesh has (the game's log at load, 2026-11-25): what a duct's slot must hold besides the duct.</summary>
    private static readonly Dictionary<string, int> IntakeVertices = new() { ["pitot"] = 331, ["cone"] = 451, ["ramp"] = 458, ["chin"] = 842 };

    private static readonly Lazy<Dictionary<string, (double Y, double Z)[]>> Outlines = new(() =>
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "src", "ProcAeroParts.Ksa", "jets.json"))) dir = Path.GetDirectoryName(dir) ?? throw new FileNotFoundException("jets.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "src", "ProcAeroParts.Ksa", "jets.json")));
        var all = new Dictionary<string, (double, double)[]>();
        foreach (JsonProperty kind in doc.RootElement.GetProperty("intakes").GetProperty("outlines").EnumerateObject())
            all[kind.Name] = kind.Value.EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble())).ToArray();
        return all;
    });

    /// <summary>A stand-in for an intake's mesh: the right number of points, lopsided, so a wrong mirror shows.</summary>
    private static IntakeMesh FakeIntake(int vertices)
    {
        var pos = new Vector3[vertices];
        var nor = new Vector3[vertices];
        var uv = new Vector2[vertices];
        var rng = new Random(7);
        for (int i = 0; i < vertices; i++)
        {
            pos[i] = new Vector3((float)rng.NextDouble(), (float)rng.NextDouble() * 0.5f, (float)rng.NextDouble() * 0.3f - 0.1f);
            nor[i] = Vector3.Normalize(pos[i] + new Vector3(0.1f, 0.2f, 0.3f));
        }
        // 1.4 triangles a vertex: the chin, the heaviest, has 1132 on 842
        int count = (int)(1.4 * vertices);
        var idx = new int[3 * count];
        for (int i = 0; i < count; i++) (idx[3 * i], idx[3 * i + 1], idx[3 * i + 2]) = (i % vertices, (i + 1) % vertices, (i + 2) % vertices);
        return new IntakeMesh(pos, nor, uv, idx);
    }

    private static DuctMesh Build(DuctShape s, bool withIntake = true) =>
        DuctBuilder.Build(s, Outlines.Value[s.Kind], withIntake ? FakeIntake(IntakeVertices[s.Kind]) : null, new Vector3(0.5f, 0.5f, 0.01f), new Vector3(0.2f, 0.2f, 0.01f));

    private static IEnumerable<DuctShape> Shapes()
    {
        foreach (int intake in new[] { 0, 1, 2, 3 })
        {
            yield return new DuctShape(Length: 3.0, Side: 0.0, Up: 0.4, Intake: intake);
            yield return new DuctShape(Length: 3.5, Side: 0.9, Up: 0.2, RollDeg: 20, Intake: intake, Twin: true, Joined: 0.3);
            yield return new DuctShape(Length: 4.0, Up: 0.3, Size: 1, Intake: intake, IntakeSize: 3);          // a 2 m intake on a 1 m engine
            yield return new DuctShape(Length: 5.0, Side: 1.2, Size: 3, Intake: intake, Twin: true, IntakeSize: 2);   // 1 m intakes on a 3 m engine
            yield return new DuctShape(Length: 3.5, Side: 0.2, Up: 0.9, RollDeg: 20, Intake: intake, Joined: 0.3, Symmetry: DuctShape.MirrorTopBottom);
            yield return new DuctShape(Length: 3.5, Side: 0.2, Up: -0.9, Intake: intake, Symmetry: DuctShape.MirrorTopBottom);
            for (int n = 2; n <= DuctShape.MaxRadial; n++)
                yield return new DuctShape(Length: 4.0, Side: 0.8, Up: 0.5, RollDeg: 30, Size: 2, Intake: intake, Joined: 0.25, Symmetry: n);
        }
    }

    [Fact]
    public void A_shape_comes_back_from_a_craft_file_as_it_went_in()
    {
        foreach (DuctShape s in Shapes())
        {
            var (x, y, z) = DuctCodec.Encode(s);
            var (back, shaped) = DuctCodec.Decode(x, y, z);
            Assert.True(shaped);
            Assert.Equal(s.Symmetry, back.Symmetry);
            Assert.Equal(s.Twin, back.Twin);
            Assert.Equal(s.Count, back.Count);
            Assert.Equal(s.IntakeSize, back.IntakeSize);
            Assert.Equal(DuctCodec.Snap(s), back);
            foreach (double v in new[] { x, y, z }) Assert.InRange(v, 0.99, 1.01);
        }
    }

    /// <summary>
    /// An intake of its own size (Rhen, 2026-12-04): a 2 m intake on a 1 m engine. The duct starts at the engine's
    /// face and widens over its length to the intake's outlet, four times the area. Matched, the default and what
    /// every craft from before has, is unchanged: one intake the engine's size.
    /// </summary>
    [Fact]
    public void A_bigger_intake_widens_the_duct_from_the_engine_to_it()
    {
        var matched = new DuctShape(Length: 4.0, Size: 1, Intake: 0);
        Assert.Equal(1.0, matched.IntakeDiameter, 9);
        Assert.Equal(Math.PI * 0.25, matched.IntakeArea, 9);
        Assert.Equal(1.0 / Math.Sqrt(2.0), (matched with { Twin = true }).IntakeDiameter, 9);

        var big = matched with { IntakeSize = 3 };
        Assert.Equal(2.0, big.IntakeDiameter, 9);
        Assert.Equal(Math.PI, big.IntakeArea, 9);
        DuctMesh mesh = Build(big, withIntake: false);
        Assert.InRange(mesh.AreaMin, 0.99, 1.01);                                // at the engine: its face
        Assert.InRange(mesh.AreaMax, 3.6, 4.4);                                  // at the intake: twice across, about four times the area
        // the duct's end, at the intake: about 1 m out from the axis either way
        Assert.InRange(mesh.Max.Y, 0.85, 1.15);
        Assert.InRange(-mesh.Min.Y, 0.85, 1.15);
        // the engine end stays the engine's: no point at the face is outside its 0.5 m casing
        foreach (Vector3 p in mesh.Positions) if (p.X < 0.01f) Assert.True(MathF.Sqrt(p.Y * p.Y + p.Z * p.Z) <= 0.501f);
        // smaller than the engine narrows it instead
        Assert.InRange(Build(matched with { IntakeSize = 1 }, withIntake: false).AreaMin, 0.2, 0.3);
    }

    [Fact]
    public void Symmetry_and_the_left_and_right_pair_are_not_both_set()
    {
        DuctShape s = new DuctShape(Twin: true, Symmetry: 3).Clamped();
        Assert.False(s.Twin);
        Assert.Equal(3, s.Count);
        Assert.Equal(DuctShape.MaxRadial, new DuctShape(Symmetry: 7).Clamped().Symmetry);
        Assert.Equal(2, new DuctShape(Twin: true).Count);
        Assert.Equal(2, new DuctShape(Symmetry: DuctShape.MirrorTopBottom).Count);
        Assert.Equal(1, new DuctShape().Count);
    }

    [Fact]
    public void Every_arrangement_fits_a_duct_slot_and_is_whole()
    {
        foreach (DuctShape s in Shapes())
        {
            DuctMesh m = Build(s);
            Assert.True(m.Positions.Count <= DuctBuilder.MaxVertices, $"{s}: {m.Positions.Count} vertices over {DuctBuilder.MaxVertices}");
            Assert.True(2 * m.Indices.Count <= DuctBuilder.MaxIndices, $"{s}: {m.Indices.Count} indices, written twice, over {DuctBuilder.MaxIndices}");
            Assert.Equal(m.Positions.Count, m.Normals.Count);
            Assert.Equal(m.Positions.Count, m.Uvs.Count);
            Assert.Equal(0, m.Indices.Count % 3);
            Assert.All(m.Indices, i => Assert.InRange(i, 0, m.Positions.Count - 1));
            Assert.All(m.Positions, p => Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)));
            Assert.All(m.Normals, n => Assert.InRange(n.Length(), 0.99f, 1.01f));
            Assert.Equal(0, Build(s, false).Positions.Count % s.Count);
            // matched, the section never grows past the engine's face; an intake of its own size takes it to that size's share
            double end = s.IntakeArea / (Math.PI * s.EngineRadius * s.EngineRadius);
            Assert.InRange(m.AreaMin, 0.3 * Math.Min(1.0, end), 1.0001);
            if (end > 1.0) Assert.InRange(m.AreaMax, 0.8 * end, 1.3 * end);     // the intakes' outlines are not all round: the chin's is 1.15 of its circle
        }
    }

    /// <summary>The points of a mesh, each moved by `move`, are the mesh's own points again.</summary>
    private static void AssertSameUnder(DuctMesh m, Func<Vector3, Vector3> move, string what)
    {
        var cells = new HashSet<(int, int, int)>();
        foreach (Vector3 p in m.Positions)
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                        cells.Add(((int)MathF.Round(p.X * 1000f) + dx, (int)MathF.Round(p.Y * 1000f) + dy, (int)MathF.Round(p.Z * 1000f) + dz));
        foreach (Vector3 p in m.Positions)
        {
            Vector3 q = move(p);
            Assert.True(cells.Contains(((int)MathF.Round(q.X * 1000f), (int)MathF.Round(q.Y * 1000f), (int)MathF.Round(q.Z * 1000f))), $"{what}: {p} has no partner at {q}");
        }
    }

    [Fact]
    public void A_left_and_right_pair_is_its_own_mirror_image_in_Y()
    {
        foreach (int intake in new[] { 0, 1, 2, 3 })
            AssertSameUnder(Build(new DuctShape(Length: 3.5, Side: 0.9, Up: 0.3, RollDeg: 25, Intake: intake, Twin: true, Joined: 0.2)), p => new Vector3(p.X, -p.Y, p.Z), "left and right");
    }

    /// <summary>
    /// A mirror twin's shape (Rhen, 2026-12-06: "air intakes don't respect symetry when using the left to right
    /// offset"): its duct is the leader's, left for right, in every arrangement, and it survives a craft file.
    /// Ducts alone: the stand-in intake is lopsided on purpose, and a real one is the same left and right.
    /// </summary>
    [Fact]
    public void A_mirror_twins_shape_is_the_leaders_duct_left_for_right()
    {
        foreach (DuctShape s in Shapes().Append(new DuctShape(Length: 3.0, Side: 1.1, Up: -0.4, RollDeg: 35, Intake: 3)))
        {
            DuctShape twin = DuctCodec.Snap(s.MirrorImage());
            Assert.Equal(DuctCodec.Snap(s), DuctCodec.Snap(twin.MirrorImage()));
            DuctMesh mine = Build(DuctCodec.Snap(s), withIntake: false), theirs = Build(twin, withIntake: false);
            var cells = new HashSet<(int, int, int)>();
            foreach (Vector3 p in theirs.Positions)
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                            cells.Add(((int)MathF.Round(p.X * 1000f) + dx, (int)MathF.Round(p.Y * 1000f) + dy, (int)MathF.Round(p.Z * 1000f) + dz));
            Assert.Equal(mine.Positions.Count, theirs.Positions.Count);
            foreach (Vector3 p in mine.Positions)
                Assert.True(cells.Contains(((int)MathF.Round(p.X * 1000f), (int)MathF.Round(-p.Y * 1000f), (int)MathF.Round(p.Z * 1000f))), $"{s}: {p} has no partner in the twin");
        }
    }

    [Fact]
    public void A_top_and_bottom_pair_is_its_own_mirror_image_in_Z()
    {
        foreach (int intake in new[] { 0, 1, 2, 3 })
            foreach (double up in new[] { 0.9, -0.9 })
                AssertSameUnder(Build(new DuctShape(Length: 3.5, Side: 0.3, Up: up, RollDeg: 25, Intake: intake, Joined: 0.2, Symmetry: DuctShape.MirrorTopBottom)), p => new Vector3(p.X, p.Y, -p.Z), "top and bottom");
    }

    [Fact]
    public void A_ring_of_intakes_is_itself_again_turned_one_place_round()
    {
        for (int n = 2; n <= DuctShape.MaxRadial; n++)
        {
            float a = MathF.Tau / n, c = MathF.Cos(a), s = MathF.Sin(a);
            AssertSameUnder(Build(new DuctShape(Length: 4.0, Side: 0.8, Up: 0.5, RollDeg: 30, Intake: 2, Joined: 0.25, Symmetry: n)), p => new Vector3(p.X, p.Y * c - p.Z * s, p.Y * s + p.Z * c), $"ring of {n}");
        }
    }

    [Fact]
    public void The_ducts_leave_the_engine_inside_its_face_and_cover_it_between_them()
    {
        foreach (DuctShape shape in Shapes())
        {
            DuctShape s = shape with { Joined = 0.0 };
            DuctMesh m = Build(s, false);
            double R = s.EngineRadius;
            // every duct's first ring is its slice of the face: Points points each, on x = 0
            int per = m.Positions.Count / s.Count;
            double area = 0.0;
            for (int d = 0; d < s.Count; d++)
            {
                Vector3[] ring = m.Positions.Skip(d * per).Take(DuctBuilder.Points).ToArray();
                foreach (Vector3 p in ring)
                {
                    Assert.InRange(p.X, -1e-4f, 1e-4f);
                    Assert.True(Math.Sqrt(p.Y * p.Y + p.Z * p.Z) <= R * 1.0005, $"{s}: a point {p} outside the engine's face");
                }
                double sum = 0.0;
                for (int i = 0; i < ring.Length; i++) { Vector3 a = ring[i], b = ring[(i + 1) % ring.Length]; sum += a.Y * b.Z - b.Y * a.Z; }
                area += 0.5 * Math.Abs(sum);
            }
            // 28 straight sides round a circle enclose 99.2 % of it; slices lose a little more at their corners
            Assert.InRange(area / (Math.PI * R * R), 0.90, 1.0);
        }
    }

    [Fact]
    public void A_copied_duct_still_faces_outward()
    {
        // the outside skin's normals point away from the duct's own centre line, on each copy as on the first
        foreach (DuctShape s in new[] { new DuctShape(Length: 3.0, Side: 1.2, Twin: true), new DuctShape(Length: 3.0, Up: 1.2, Symmetry: DuctShape.MirrorTopBottom), new DuctShape(Length: 3.0, Side: 1.2, Symmetry: 3) })
        {
            DuctMesh m = Build(s, false);
            int per = m.Positions.Count / s.Count;
            for (int d = 0; d < s.Count; d++)
            {
                // this duct's last outside ring: the outside and inside rings are laid down station by station, so find it by its place
                int at = -1;
                float far = float.MinValue;
                for (int ring = 0; ring * DuctBuilder.Points < per; ring++)
                {
                    int first = d * per + ring * DuctBuilder.Points;
                    if (m.Positions[first].X > far + 1e-5f) { far = m.Positions[first].X; at = first; }
                }
                Vector3 mid = Vector3.Zero;
                for (int j = 0; j < DuctBuilder.Points; j++) mid += m.Positions[at + j] / DuctBuilder.Points;
                for (int j = 0; j < DuctBuilder.Points; j++)
                    Assert.True(Vector3.Dot(m.Normals[at + j], m.Positions[at + j] - mid) > 0f, $"{s}: duct {d}'s skin faces inward at point {j}");
            }
        }
    }

    /// <summary>The intakes' own meshes, as the game loads them (jet_intakes.json, written by blender/export_jet_engine.py).</summary>
    private static readonly Lazy<Dictionary<string, IntakeMesh>> RealIntakes = new(() =>
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "src", "ProcAeroParts.Ksa", "jet_intakes.json"))) dir = Path.GetDirectoryName(dir) ?? throw new FileNotFoundException("jet_intakes.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "src", "ProcAeroParts.Ksa", "jet_intakes.json")));
        var all = new Dictionary<string, IntakeMesh>();
        foreach (JsonProperty kind in doc.RootElement.GetProperty("meshes").EnumerateObject())
        {
            float[] F(string key) => kind.Value.GetProperty(key).EnumerateArray().Select(v => v.GetSingle()).ToArray();
            float[] p = F("pos"), n = F("nrm"), u = F("uv");
            int count = p.Length / 3;
            all[kind.Name] = new IntakeMesh(
                Enumerable.Range(0, count).Select(i => new Vector3(p[3 * i], p[3 * i + 1], p[3 * i + 2])).ToArray(),
                Enumerable.Range(0, count).Select(i => new Vector3(n[3 * i], n[3 * i + 1], n[3 * i + 2])).ToArray(),
                Enumerable.Range(0, count).Select(i => new Vector2(u[2 * i], u[2 * i + 1])).ToArray(),
                kind.Value.GetProperty("idx").EnumerateArray().Select(v => v.GetInt32()).ToArray());
        }
        return all;
    });

    [Fact]
    public void Every_arrangement_fits_a_duct_slot_with_the_intakes_the_game_has()
    {
        foreach (DuctShape s in Shapes())
        {
            DuctMesh m = DuctBuilder.Build(s, Outlines.Value[s.Kind], RealIntakes.Value[s.Kind], new Vector3(0.5f, 0.5f, 0.01f), new Vector3(0.2f, 0.2f, 0.01f));
            Assert.True(m.Positions.Count <= DuctBuilder.MaxVertices, $"{s}: {m.Positions.Count} vertices over {DuctBuilder.MaxVertices}");
            Assert.True(2 * m.Indices.Count <= DuctBuilder.MaxIndices, $"{s}: {m.Indices.Count} indices, written twice, over {DuctBuilder.MaxIndices}");
        }
    }

    /// <summary>
    /// Not a check: with PROCAERO_DUCT_OBJ set to a folder, writes each arrangement there as an .obj file,
    /// to be looked at without starting the game.
    /// </summary>
    [Fact]
    public void Arrangements_can_be_written_out_to_look_at()
    {
        if (Environment.GetEnvironmentVariable("PROCAERO_DUCT_OBJ") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var shapes = new (string Name, DuctShape Shape)[]
        {
            ("pair_left_right", new DuctShape(Length: 3.5, Side: 0.9, RollDeg: 20, Intake: 2, Twin: true, Joined: 0.3)),
            ("pair_top_bottom", new DuctShape(Length: 3.5, Up: 0.9, Intake: 2, Joined: 0.3, Symmetry: DuctShape.MirrorTopBottom)),
            ("three_round", new DuctShape(Length: 4.0, Side: 0.9, Up: 0.3, Intake: 1, Joined: 0.2, Symmetry: 3)),
            ("four_round", new DuctShape(Length: 4.0, Side: 1.0, Intake: 3, Symmetry: 4)),
            ("two_round", new DuctShape(Length: 3.5, Side: 0.8, Up: 0.4, RollDeg: 30, Intake: 0, Joined: 0.2, Symmetry: 2)),
            ("intake_2m_on_1m_engine", new DuctShape(Length: 4.0, Up: 0.3, Size: 1, Intake: 0, IntakeSize: 3)),
            ("intakes_1m_pair_on_3m_engine", new DuctShape(Length: 6.0, Side: 1.4, Size: 3, Intake: 1, Twin: true, IntakeSize: 2)),
        };
        foreach (var (name, s) in shapes)
        {
            DuctMesh m = DuctBuilder.Build(s, Outlines.Value[s.Kind], RealIntakes.Value[s.Kind], new Vector3(0.5f, 0.5f, 0.01f), new Vector3(0.2f, 0.2f, 0.01f));
            var lines = new List<string>();
            foreach (Vector3 v in m.Positions) lines.Add(FormattableString.Invariant($"v {v.X:F5} {v.Y:F5} {v.Z:F5}"));
            foreach (Vector3 v in m.Normals) lines.Add(FormattableString.Invariant($"vn {v.X:F4} {v.Y:F4} {v.Z:F4}"));
            for (int i = 0; i + 2 < m.Indices.Count; i += 3) lines.Add($"f {m.Indices[i] + 1}//{m.Indices[i] + 1} {m.Indices[i + 1] + 1}//{m.Indices[i + 1] + 1} {m.Indices[i + 2] + 1}//{m.Indices[i + 2] + 1}");
            File.WriteAllLines(Path.Combine(dir, name + ".obj"), lines);
        }
    }

    [Fact]
    public void The_jet_engines_numbers_hold_together()
    {
        Assert.Empty(JetModel.SelfCheck());
    }
}
