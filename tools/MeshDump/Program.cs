// Writes every procedural part the catalogue below lists, in several poses, plus two demo
// assemblies, as one JSON file that blender/build_models.py turns into a .blend. The meshes come
// from src/ProcAeroParts/Geometry, the same code the game will run, so what Blender shows is what
// KSA will draw.
//
//   dotnet run --project tools/MeshDump -- blender/out
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProcAeroParts.Geometry;

string outDir = args.Length > 0 ? args[0] : "blender/out";
// The owner's door cuts, in each gear's own frame (saved from the file; tools/door_shapes.py).
var podFits = new Dictionary<string, ProcAeroParts.Geometry.Parts.PodShell.Fit>();
// Each pod's door leaves (hinge axis, opening angle, sense), for the game to pose them (pods.json).
var podLeaves = new JsonObject();
JsonNode? ownerCuts = File.Exists("blender/door_cuts_owner.json") ? JsonNode.Parse(File.ReadAllText("blender/door_cuts_owner.json")) : null;
Directory.CreateDirectory(outDir);
Palette.WritePngs(Path.Combine(outDir, "palette_albedo.png"), Path.Combine(outDir, "palette_orm.png"));

var parts = new JsonArray();
// Phase 5: the game-level meshes the bake lands on (Lod Detail.Game), keyed like their bake source.
var gameParts = new JsonArray();
var report = new List<string>();

JsonArray V3(Vector3 v) => new(v.X, v.Y, v.Z);
JsonArray Q(Quaternion q) => new(q.W, q.X, q.Y, q.Z);

JsonObject Poses(IEnumerable<(string Name, Dictionary<string, PiecePose> Pose)> poses)
{
    var o = new JsonObject();
    foreach (var (name, pose) in poses)
    {
        var po = new JsonObject();
        foreach (var (piece, pp) in pose) po[piece] = new JsonObject { ["p"] = V3(pp.Position), ["q"] = Q(pp.Rotation) };
        o[name] = po;
    }
    return o;
}

JsonArray PieceArray(string id, List<Piece> pieces)
{
    var pa = new JsonArray();
    foreach (Piece p in pieces)
    {
        int cap = Pools.Capacity(p.Pool);
        report.Add($"{id,-28} {p.Name,-9} {p.Pool,-6} {p.VertexCount,4}/{cap} vertices, {p.Indices.Count / 3,4} triangles{(p.VertexCount > cap ? "  OVER" : "")}");
        var flat = new JsonArray();
        foreach (Vector3 v in p.Positions) { flat.Add(v.X); flat.Add(v.Y); flat.Add(v.Z); }
        var nrm = new JsonArray();
        foreach (Vector3 v in p.Normals) { nrm.Add(v.X); nrm.Add(v.Y); nrm.Add(v.Z); }
        var uv = new JsonArray();
        foreach (Vector2 v in p.Uvs) { uv.Add(v.X); uv.Add(v.Y); }
        var uv2 = new JsonArray();
        foreach (Vector2 v in p.Uv2) { uv2.Add(v.X); uv2.Add(v.Y); }
        var idx = new JsonArray();
        foreach (int i in p.Indices) idx.Add(i);
        pa.Add(new JsonObject
        {
            ["name"] = p.Name,
            ["pool"] = p.Pool.ToString(),
            ["capacity"] = cap,
            ["origin"] = V3(p.Origin),
            ["hingeAxis"] = p.HingeAxis is { } h ? V3(h) : null,
            ["positions"] = flat,
            ["normals"] = nrm,
            ["uvs"] = uv,
            ["uvs2"] = uv2,
            ["indices"] = idx,
        });
    }
    return pa;
}

void AddGame(string id, Func<List<Piece>> build)
{
    List<Piece> pieces;
    using (Lod.Use(Detail.Game)) pieces = build();
    var layout = Atlas.PackFor(pieces);
    Atlas.Apply(pieces, layout);
    report.Add($"{id}@game atlas: {layout.PxPerInch / 2.54f:F2} px per cm at {layout.Resolution}{(layout.Fits ? "" : " DOES NOT FIT")}");
    gameParts.Add(new JsonObject { ["id"] = id, ["resolution"] = layout.Resolution, ["pieces"] = PieceArray(id + "@game", pieces) });
}

void Add(string id, string type, string label, object shape, List<Piece> pieces,
    IEnumerable<(string, Dictionary<string, PiecePose>)> poses)
{
    var pa = PieceArray(id, pieces);
    parts.Add(new JsonObject
    {
        ["id"] = id,
        ["type"] = type,
        ["label"] = label,
        ["shape"] = JsonSerializer.SerializeToNode(shape, shape.GetType(), new JsonSerializerOptions { IncludeFields = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }),
        ["pieces"] = pa,
        ["poses"] = Poses(poses),
    });
}

// ---- Wings --------------------------------------------------------------------------------------
var wings = new (string Id, string Label, WingPanelShape Shape)[]
{
    ("wing_plain", "Plain tapered panel", new WingPanelShape()),
    ("wing_aileron", "Aileron, 55-95% span", new WingPanelShape(Span: 6, RootChord: 2.4, TipShare: 0.45, SweepDeg: 8, DihedralDeg: 4, SurfaceInner: 0.55, SurfaceOuter: 0.95, SurfaceChordShare: 0.25)),
    ("wing_aileron_mirrored", "Same, Mirrored bit set", new WingPanelShape(Span: 6, RootChord: 2.4, TipShare: 0.45, SweepDeg: 8, DihedralDeg: 4, SurfaceInner: 0.55, SurfaceOuter: 0.95, SurfaceChordShare: 0.25, Mirrored: true)),
    ("wing_flap_twist", "Inboard flap, 3 deg washout, 6 deg dihedral", new WingPanelShape(Span: 7, RootChord: 2.8, TipShare: 0.4, SweepDeg: 4, TwistDeg: 3, DihedralDeg: 6, SurfaceInner: 0.0, SurfaceOuter: 0.45, SurfaceChordShare: 0.3, SurfaceMaxDeflectionDeg: 37.5)),
    ("wing_delta", "Delta, 55 deg sweep, elevon", new WingPanelShape(Span: 4.5, RootChord: 7.0, TipShare: 0.06, SweepDeg: 55, Thickness: 0.06, SurfaceInner: 0.1, SurfaceOuter: 0.8, SurfaceChordShare: 0.18)),
    ("wing_thick_rect", "Thick straight panel, 18%", new WingPanelShape(Span: 5, RootChord: 1.6, TipShare: 1.0, SweepDeg: 0, Thickness: 0.18)),
};
foreach (var (id, label, shape) in wings)
{
    var pieces = WingPanel.Build(shape);
    Add(id, "Wing", label, shape, pieces, new[]
    {
        ("rest", WingPanel.Pose(shape, pieces, 0)),
        ("down", WingPanel.Pose(shape, pieces, 25)),
        ("up", WingPanel.Pose(shape, pieces, -25)),
    });
}

// ---- Separate control surfaces ------------------------------------------------------------------
var surfaces = new (string Id, string Label, ControlSurfaceShape Shape)[]
{
    ("surface_te", "Trailing-edge surface", new ControlSurfaceShape()),
    ("surface_slab", "All-moving slab tail, 30 deg sweep", new ControlSurfaceShape(Span: 2.2, RootChord: 1.3, TipShare: 0.5, SweepDeg: 30, Thickness: 0.08, AllMoving: true)),
    ("surface_rudder", "Tapered rudder, swept hinge", new ControlSurfaceShape(Span: 1.6, RootChord: 0.7, TipShare: 0.55, SweepDeg: 15, Thickness: 0.12)),
};
foreach (var (id, label, shape) in surfaces)
{
    var pieces = ControlSurface.Build(shape);
    Add(id, "Surface", label, shape, pieces, new[]
    {
        ("rest", ControlSurface.Pose(shape, pieces, 0)),
        ("down", ControlSurface.Pose(shape, pieces, 20)),
        ("up", ControlSurface.Pose(shape, pieces, -20)),
    });
}

void AttachVolumes(string id, FoldingGear g)
{
    foreach (var node in parts)
        if (node!["id"]!.GetValue<string>() == id)
        {
            var vols = new JsonArray();
            foreach (var (name, lo, hi) in g.Volumes())
                vols.Add(new JsonObject { ["name"] = name, ["min"] = V3(lo), ["max"] = V3(hi) });
            node["volumes"] = vols;
        }
}

// ---- Folding gear -------------------------------------------------------------------------------
// Four mechanisms, each in static poses plus an animation track (fold up, fold down, a bounce).
var anims = new JsonObject();
JsonArray Track(FoldingGear g, bool steer)
{
    var frames = new JsonArray();
    void Frame(float f, float c, float st, float spin) =>
        frames.Add(Poses(new[] { ("f", g.Pose(f, c, st, spin)) })["f"]!.DeepClone());
    for (int i = 0; i <= 40; i++) Frame(Smooth(i / 40f), 0, 0, 0);
    for (int i = 0; i < 10; i++) Frame(1, 0, 0, 0);
    for (int i = 0; i <= 40; i++) Frame(Smooth(1 - i / 40f), 0, 0, 0);
    for (int i = 0; i < 10; i++) Frame(0, 0, 0, 0);
    for (int i = 0; i <= 40; i++)
    {
        float t = i / 40f;
        Frame(0, g.Travel * MathF.Sin(MathF.PI * t), steer ? 40f * MathF.Sin(2 * MathF.PI * t) : 0f, 6f * t);
    }
    return frames;
}
static float Smooth(float t) => t * t * (3 - 2 * t);

var volumeRows = new List<string>
{
    "| Gear | Wheels | Strut, m | Wheel, m | Stowed volume L x W x D, m | Floor opening L x W, m | Door swing depth, m |",
    "| --- | --- | --- | --- | --- | --- | --- |",
};
var folding = new (string Id, string Label, FoldingGearShape Shape)[]
{
    ("gear_nose_s1", "Nose, small, 1 wheel", new FoldingGearShape(GearStyle.NoseForward, 0.8, 0.4, 0.14, Layout: WheelLayout.Single)),
    ("gear_nose_m2", "Nose, medium, 2 wheels", new FoldingGearShape(GearStyle.NoseForward)),
    ("gear_nose_l2", "Nose, large, 2 wheels", new FoldingGearShape(GearStyle.NoseForward, 1.7, 0.85, 0.28)),
    ("gear_twist_s1", "Fighter, small, 1 wheel", new FoldingGearShape(GearStyle.TwistAft, 1.1, 0.6, 0.17)),
    ("gear_twist_m1", "Fighter, medium, 1 wheel", new FoldingGearShape(GearStyle.TwistAft)),
    ("gear_trail_m1", "Trailing link, medium, 1 wheel", new FoldingGearShape(GearStyle.TrailingLink, 1.3, 0.7, 0.22, Layout: WheelLayout.Single)),
    ("gear_trail_l2", "Trailing link, large, 2 wheels", new FoldingGearShape(GearStyle.TrailingLink)),
    ("gear_bogie_l4", "Bogie, large, 4 wheels", new FoldingGearShape(GearStyle.BogieAft)),
    ("gear_bogie_h6", "Bogie, heavy, 6 wheels", new FoldingGearShape(GearStyle.BogieAft, 3.1, 1.25, 0.42, Layout: WheelLayout.Bogie6)),
};
foreach (var (id, label, shape) in folding)
{
    var g = new FoldingGear(shape);
    var pieces = g.Build();
    bool steer = shape.Style == GearStyle.NoseForward;
    Add(id, "Gear", label, shape, pieces, new[]
    {
        ("down", g.Pose()),
        ("compressed", g.Pose(0, g.Travel, steer ? 30 : 0, 0.7f)),
        ("quarter", g.Pose(0.25f)),
        ("half", g.Pose(0.5f)),
        ("three_quarter", g.Pose(0.75f)),
        ("stowed", g.Pose(1f)),
    });
    anims[id] = Track(g, steer);
    AttachVolumes(id, g);
    var e = g.Space;
    volumeRows.Add($"| {label} | {g.S.Wheels} | {g.S.StrutLength:F2} | {g.S.WheelDiameter:F2} | {e.UMax - e.UMin:F2} x {2 * e.HalfWidth:F2} x {e.Top - e.Bottom:F2} | {e.SlotUMax - e.SlotUMin:F2} x {2 * e.SlotHalf:F2} | {e.SlotHalf:F2} |");
    report.Add($"{id}: stowed {e.UMax - e.UMin:F2} x {2 * e.HalfWidth:F2} x {e.Top - e.Bottom:F2} m, hinge {g.HingeDepth:F2} m deep, brace {g.Brace1:F3}+{g.Brace2:F3} m, actuator {g.ActBarrel:F3}/{g.ActRod:F3}, travel {g.Travel:F3}");
}

// ---- Hydraulic cylinder in isolation (Parker 2H, from its catalogue) --------------------------
{
    var hs = new HydraulicSpec();
    var hp = HydraulicCylinder.Build(hs);
    Add("hyd_2h_2in", "Hydraulic", "Parker 2H, 2.00 in bore x 8 in stroke, cap fixed clevis (Style BB)", hs, hp, new[]
    {
        ("retracted", HydraulicCylinder.Pose(hs, hp, 0)),
        ("extended", HydraulicCylinder.Pose(hs, hp, 1)),
    });
    var frames = new JsonArray();
    void HFrame(double e) => frames.Add(Poses(new[] { ("f", HydraulicCylinder.Pose(hs, hp, e)) })["f"]!.DeepClone());
    for (int i = 0; i <= 60; i++) HFrame(Smooth(i / 60f));
    for (int i = 0; i < 15; i++) HFrame(1);
    for (int i = 0; i <= 60; i++) HFrame(Smooth(1 - i / 60f));
    for (int i = 0; i < 15; i++) HFrame(0);
    anims["hyd_2h_2in"] = frames;

    // The aircraft-style actuator, same bore, rod, stroke and pressure, beside it.
    var aspec = new AircraftActuatorSpec();
    var ap = AircraftActuator.Build(aspec);
    Add("hyd_aircraft_2in", "Hydraulic", "Aircraft retraction actuator, 2.00 in bore x 8 in stroke, 3000 psi (MIL-PRF-5503 style)", aspec, ap, new[]
    {
        ("retracted", AircraftActuator.Pose(aspec, ap, 0)),
        ("extended", AircraftActuator.Pose(aspec, ap, 1)),
    });
    var aframes = new JsonArray();
    void AFrame(double e) => aframes.Add(Poses(new[] { ("f", AircraftActuator.Pose(aspec, ap, e)) })["f"]!.DeepClone());
    for (int i = 0; i <= 60; i++) AFrame(Smooth(i / 60f));
    for (int i = 0; i < 15; i++) AFrame(1);
    for (int i = 0; i <= 60; i++) AFrame(Smooth(1 - i / 60f));
    for (int i = 0; i < 15; i++) AFrame(0);
    anims["hyd_aircraft_2in"] = aframes;
    report.Add($"aircraft actuator: pin-to-pin retracted {AircraftActuator.RetractedLength(aspec):F2} in, extended {AircraftActuator.RetractedLength(aspec) + aspec.Stroke:F2} in");
}

// ---- Aircraft parts in isolation (docs/PARTS_PLAN.md) -----------------------------------------
{
    var ws = new ProcAeroParts.Geometry.Parts.WheelSpec();
    var wp = ProcAeroParts.Geometry.Parts.AircraftWheel.Build(ws);
    AddGame("wheel_600_6", () => ProcAeroParts.Geometry.Parts.AircraftWheel.Build(ws));
    Add("wheel_600_6", "Component", "Main wheel: Goodyear 650C06-3 6.00-6 tyre, Cleveland 40-75B wheel, 30-52 brake", ws, wp, new[]
    {
        ("rest", ProcAeroParts.Geometry.Parts.AircraftWheel.Pose(wp, 0)),
        ("turned", ProcAeroParts.Geometry.Parts.AircraftWheel.Pose(wp, 1.0)),
    });
    var wf = new JsonArray();
    for (int i = 0; i <= 120; i++)
        wf.Add(Poses(new[] { ("f", ProcAeroParts.Geometry.Parts.AircraftWheel.Pose(wp, 2 * Math.PI * i / 120.0)) })["f"]!.DeepClone());
    anims["wheel_600_6"] = wf;
}

// ---- Hinges, arms and hardware in isolation (parts 5, 6, 7, 12), each at several sizes ----------
{
    // A motion as frames: ease from a to b over n frames, then hold.
    JsonArray Motion(Func<double, Dictionary<string, PiecePose>> pose, params (double To, int Frames, int Hold)[] legs)
    {
        var fr = new JsonArray();
        double at = legs.Length > 0 ? 0 : 0;
        double cur = 0;
        bool first = true;
        foreach (var (to, n, hold) in legs)
        {
            if (first) { cur = to; first = false; for (int i = 0; i < hold; i++) fr.Add(Poses(new[] { ("f", pose(cur)) })["f"]!.DeepClone()); continue; }
            for (int i = 1; i <= n; i++) fr.Add(Poses(new[] { ("f", pose(cur + (to - cur) * Smooth(i / (float)n))) })["f"]!.DeepClone());
            cur = to;
            for (int i = 0; i < hold; i++) fr.Add(Poses(new[] { ("f", pose(cur)) })["f"]!.DeepClone());
        }
        return fr;
    }

    foreach (var (id, label, hs) in new (string, string, ProcAeroParts.Geometry.Parts.HingeSpec)[]
    {
        ("hinge_s", "Hinge, 3/8 in pin (AN6 bolt): light aircraft door or brace", new(0.375)),
        ("hinge_m", "Hinge, 3/4 in pin (AN12 bolt): light twin gear", new(0.75)),
        ("hinge_l", "Hinge, 2.0 in hollow gear pin: airliner gear", new(2.0)),
    })
    {
        var pc = ProcAeroParts.Geometry.Parts.HingeFitting.Build(hs);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.HingeFitting.Build(hs));
        Add(id, "Component", label, hs, pc, new[] { ("rest", ProcAeroParts.Geometry.Parts.HingeFitting.Pose(0)), ("swung", ProcAeroParts.Geometry.Parts.HingeFitting.Pose(hs.SwingDeg)) });
        anims[id] = Motion(d => ProcAeroParts.Geometry.Parts.HingeFitting.Pose(d), (0, 0, 10), (hs.SwingDeg, 40, 10), (0, 40, 5), (-hs.SwingDeg, 40, 10), (0, 40, 5));
    }

    foreach (var (id, label, ts) in new (string, string, ProcAeroParts.Geometry.Parts.TorqueLinkSpec)[]
    {
        ("torque_s", "Torque links, 5 in, 3/8 in pins: light aircraft nose oleo", new(5, 0.375, 0.3125)),
        ("torque_m", "Torque links, 9 in, 3/4 and 5/8 in pins: business jet main", new(9, 0.75, 0.625)),
        ("torque_l", "Torque links, 20 in, 1.75 and 1.5 in gear pins: airliner main", new(20, 1.75, 1.5)),
    })
    {
        var pc = ProcAeroParts.Geometry.Parts.TorqueLinks.Build(ts);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.TorqueLinks.Build(ts));
        Add(id, "Component", label, ts, pc, new[] { ("extended", ProcAeroParts.Geometry.Parts.TorqueLinks.Pose(ts, 0)), ("compressed", ProcAeroParts.Geometry.Parts.TorqueLinks.Pose(ts, 1)) });
        anims[id] = Motion(c => ProcAeroParts.Geometry.Parts.TorqueLinks.Pose(ts, c), (0, 0, 10), (1, 60, 10), (0, 60, 5));
        var g = ProcAeroParts.Geometry.Parts.TorqueLinks.Plan(ts);
        report.Add($"{id}: crotch {g.Upper.Crotch:F2} in, apex {g.MinApexDeg:F0} deg at full compression");
    }

    foreach (var (id, label, bs) in new (string, string, ProcAeroParts.Geometry.Parts.DragBraceSpec)[]
    {
        ("brace_s", "Drag brace, 14 + 13 in welded steel tube: light aircraft", new(14, 13, 0.375, 0.3125, 0.3125, 0, ProcAeroParts.Geometry.Parts.Structure.Section.Tube)),
        ("brace_m", "Drag brace, 24 + 22 in forged I-section: business jet", new(24, 22, 0.75, 0.625, 0.625)),
        ("brace_l", "Drag brace, 50 + 46 in forged I-section, 2 in gear pins: airliner", new(50, 46, 2.0, 1.75, 1.75)),
    })
    {
        var pc = ProcAeroParts.Geometry.Parts.DragBrace.Build(bs);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.DragBrace.Build(bs));
        Add(id, "Component", label, bs, pc, new[] { ("locked", ProcAeroParts.Geometry.Parts.DragBrace.Pose(bs, -bs.OverCentreDeg)), ("folded", ProcAeroParts.Geometry.Parts.DragBrace.Pose(bs, bs.FoldDeg)) });
        anims[id] = Motion(d => ProcAeroParts.Geometry.Parts.DragBrace.Pose(bs, d), (-bs.OverCentreDeg, 0, 15), (bs.FoldDeg, 70, 10), (-bs.OverCentreDeg, 70, 5));
    }

    foreach (var (id, label, ts) in new (string, string, ProcAeroParts.Geometry.Parts.TrailingLinkSpec)[]
    {
        ("trail_s", "Trailing link, 8 in arm, 1/2 in pivot: light aircraft nose", new(8, 0.5)),
        ("trail_m", "Trailing link, 16 in arm, 1 in pivot: regional turboprop", new(16, 1.0)),
        ("trail_l", "Trailing link, 30 in arm, 2 in gear pin: military transport", new(30, 2.0)),
    })
    {
        var pc = ProcAeroParts.Geometry.Parts.TrailingLink.Build(ts);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.TrailingLink.Build(ts));
        Add(id, "Component", label, ts, pc, new[] { ("extended", ProcAeroParts.Geometry.Parts.TrailingLink.Pose(ts, 0)), ("compressed", ProcAeroParts.Geometry.Parts.TrailingLink.Pose(ts, 1)) });
        anims[id] = Motion(c => ProcAeroParts.Geometry.Parts.TrailingLink.Pose(ts, c), (0, 0, 10), (1, 50, 10), (0, 50, 5));
        var g = ProcAeroParts.Geometry.Parts.TrailingLink.Plan(ts);
        report.Add($"{id}: shock {g.ShortLen:F2}-{g.LongLen:F2} in pin to pin, stroke {g.LongLen - g.ShortLen:F2}, top pin {g.ShockTop.Z:F1} in up");
    }

    foreach (var (id, label, bs) in new (string, string, ProcAeroParts.Geometry.Parts.BogieSpec)[]
    {
        ("bogie_s", "Bogie beam, 2 axles 22 in apart, 1.25 in pivot: small four-wheel bogie", new(22, 2, 1.25)),
        ("bogie_m", "Bogie beam, 2 axles 45 in apart, 2.5 in pivot: narrow-body four-wheel bogie", new(45, 2, 2.5)),
        ("bogie_l", "Bogie beam, 3 axles 57 in apart, 4 in pivot: wide-body six-wheel bogie", new(57, 3, 4.0)),
    })
    {
        var pc = ProcAeroParts.Geometry.Parts.BogieBeam.Build(bs);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.BogieBeam.Build(bs));
        Add(id, "Component", label, bs, pc, new[] { ("level", ProcAeroParts.Geometry.Parts.BogieBeam.Pose(bs, 0)), ("pitched", ProcAeroParts.Geometry.Parts.BogieBeam.Pose(bs, bs.PitchDeg)) });
        anims[id] = Motion(d => ProcAeroParts.Geometry.Parts.BogieBeam.Pose(bs, d), (0, 0, 10), (bs.PitchDeg, 40, 10), (-bs.PitchDeg, 60, 10), (0, 40, 5));
        var g = ProcAeroParts.Geometry.Parts.BogieBeam.Plan(bs);
        report.Add($"{id}: trimmer {g.TrimShort:F1}-{g.TrimLong:F1} in pin to pin, top pin {g.TrimTop.Z:F1} in up");
    }

    foreach (var (id, label, os) in new (string, string, ProcAeroParts.Geometry.Parts.OleoSpec)[]
    {
        ("oleo_s", "Oleo strut, 900 lb static, 5 in stroke, 300 psi: light aircraft nose", new(900, 5, 300)),
        ("oleo_m", "Oleo strut, 12,000 lb static, 12 in stroke, 1500 psi: business jet main", new(12000, 12, 1500)),
        ("oleo_l", "Oleo strut, 100,000 lb static, 24 in stroke, 2000 psi: wide-body main", new(100000, 24, 2000)),
    })
    {
        var pc = ProcAeroParts.Geometry.Parts.OleoStrut.Build(os);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.OleoStrut.Build(os));
        Add(id, "Component", label, os, pc, new[] { ("extended", ProcAeroParts.Geometry.Parts.OleoStrut.Pose(os, 0)), ("compressed", ProcAeroParts.Geometry.Parts.OleoStrut.Pose(os, 1)) });
        anims[id] = Motion(c => ProcAeroParts.Geometry.Parts.OleoStrut.Pose(os, c), (0, 0, 10), (1, 60, 10), (0, 60, 5));
        var g = ProcAeroParts.Geometry.Parts.OleoStrut.Plan(os);
        report.Add($"{id}: piston {os.PistonD:F2} in, cylinder {os.CylinderD:F2} in, overlap {os.Overlap:F2} in, links {g.Links.L:F1} in on {g.Links.BasePin}/{g.Links.ApexPin} pins, axle {g.AxleD} in");
    }

    foreach (var (id, label, ns) in new (string, string, ProcAeroParts.Geometry.Parts.NoseSteerSpec)[]
    {
        ("steer_s", "Nose steering, 2.25 in strut, 5.00-5 wheel: shimmy damper, bungees (Cessna style)", new(2.25, 1.0)),
        ("steer_m", "Nose steering, 3.5 in strut, wheel scaled 1.5x: the same layout bigger", new(3.5, 1.5)),
    })
    {
        var pc = ProcAeroParts.Geometry.Parts.NoseSteering.Build(ns);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.NoseSteering.Build(ns));
        Add(id, "Component", label, ns, pc, new[] { ("straight", ProcAeroParts.Geometry.Parts.NoseSteering.Pose(ns, 0)), ("steered", ProcAeroParts.Geometry.Parts.NoseSteering.Pose(ns, ns.SteerDeg)) });
        anims[id] = Motion(d => ProcAeroParts.Geometry.Parts.NoseSteering.Pose(ns, d), (0, 0, 10), (ns.SteerDeg, 40, 10), (-ns.SteerDeg, 70, 10), (0, 40, 5));
        var g = ProcAeroParts.Geometry.Parts.NoseSteering.Plan(ns);
        report.Add($"{id}: damper {g.DamperShort:F2}-{g.DamperLong:F2} in, bungees {g.BungeeShort:F2}-{g.BungeeLong:F2} in, eye pin {g.Eye.Pin}");
    }

    foreach (var (id, label, tw) in new (string, string, ProcAeroParts.Geometry.Parts.TwistSpec)[]
    {
        ("twist_s", "Twist-aft knuckle, 3 in leg, 20-tooth bevel gears", new(3, 20)),
        ("twist_m", "Twist-aft knuckle, 4.5 in leg, 24-tooth bevel gears (P-40 class)", new(4.5, 24)),
    })
    {
        var pc = ProcAeroParts.Geometry.Parts.TwistKnuckle.Build(tw);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.TwistKnuckle.Build(tw));
        Add(id, "Component", label, tw, pc, new[] { ("down", ProcAeroParts.Geometry.Parts.TwistKnuckle.Pose(tw, 0)), ("stowed", ProcAeroParts.Geometry.Parts.TwistKnuckle.Pose(tw, tw.SwingDeg)) });
        anims[id] = Motion(d => ProcAeroParts.Geometry.Parts.TwistKnuckle.Pose(tw, d), (0, 0, 10), (tw.SwingDeg, 80, 15), (0, 80, 5));
    }

    // Complete gears assembled from the parts (docs/parts/14_gear_assemblies.md): retract, then extend.
    foreach (var (id, label, gs) in ProcAeroParts.Geometry.Parts.GearCatalog.Gears)
    {
        var pc = ProcAeroParts.Geometry.Parts.GearAssembly.Build(gs);
        // The bay's aluminium structure (docs/parts/15_bay_frame.md), round the owner's door cut, fixed
        // in the gear's frame: one more piece that stays put in every pose.
        Func<double, Dictionary<string, PiecePose>> poseOf = x => ProcAeroParts.Geometry.Parts.GearAssembly.Pose(gs, x);
        var sweepPoseOf = poseOf;
        var sweep = Enumerable.Range(0, 81).Select(i => poseOf(i / 80.0)).ToList();
        if (gs.SteerDeg > 0)
            sweep.AddRange(Enumerable.Range(-8, 17).Select(i => ProcAeroParts.Geometry.Parts.GearAssembly.Pose(gs, 0, steer: gs.SteerDeg * i / 8.0)));
        // The pod's shell (docs/parts/15_gear_pod.md): the least-volume streamlined pod round the stowed
        // gear and its fittings, fixed in the gear's frame; its doors (docs/parts/16_pod_doors.md).
        var leaves = new List<ProcAeroParts.Geometry.Parts.PodDoors.Leaf>();
        {
            var stowed = ProcAeroParts.Geometry.Parts.GearAssembly.Pose(gs, 1);
            var pts = pc.Where(q => stowed.ContainsKey(q.Name)).SelectMany(q => q.Positions.Select(v => stowed[q.Name].Position + Vector3.Transform(v, stowed[q.Name].Rotation))).ToList();
            var podSpec = new ProcAeroParts.Geometry.Parts.PodSpec();
            var fit = ProcAeroParts.Geometry.Parts.PodShell.Solve(pts, podSpec);
            podFits[id] = fit;
            var opening = ProcAeroParts.Geometry.Parts.PodDoors.Opening(pc, sweep, fit);
            var (cutPoly, cutArea, cutEdges) = ProcAeroParts.Geometry.Parts.PodDoors.Cut(opening);
            ProcAeroParts.Geometry.Parts.PodDoors.Notes.Clear();
            leaves = ProcAeroParts.Geometry.Parts.PodDoors.Leaves(cutPoly, fit, pc, sweep);
            podLeaves[id] = new JsonArray(leaves.Select(lf => (JsonNode)new JsonObject
            {
                ["name"] = lf.Name, ["a"] = new JsonArray(lf.HingeA.X, lf.HingeA.Y, lf.HingeA.Z),
                ["b"] = new JsonArray(lf.HingeB.X, lf.HingeB.Y, lf.HingeB.Z), ["open_deg"] = lf.OpenDeg, ["sign"] = lf.Sign,
            }).ToArray());
            if (Environment.GetEnvironmentVariable("POD_DEBUG") == "1") foreach (var n in ProcAeroParts.Geometry.Parts.PodDoors.Notes) Console.WriteLine($"   {id} {n}");
            // The pod as built: the shell with the cut out, the leaves (thick, with their hinge halves), the
            // pod's hinge halves. In the game it is a part of its own (KSP-style, surface-attached), with
            // its own atlas at the 350 px/m density.
            // The pod's frame (docs/parts/18_pod_frame.md): inside the skin, clear of the swept gear.
            // Cells and clearance scaled to the pod: 1.5 cm cells and 1.5 cm clearance on the small pods, 3 and 2 on the large.
            float podSize = MathF.Max(fit.W, fit.D);
            // Small pods (half width or depth under 1.3 m: the nose, trailing-link and twist pods) are packed tight round their gear: 1 cm cells, 0.8 cm clear
            // (the twist knuckle's stowed wheel sits 4.3 cm off its brace fitting's face).
            float cellSize = podSize < 1.3f ? 0.01f : Math.Clamp(podSize / 30f, 0.015f, 0.03f);
            var cells = ProcAeroParts.Geometry.Parts.PodDoors.SweepCells(pc, sweep, podSize < 1.3f ? 0.008f : Math.Clamp(cellSize, 0.015f, 0.02f), cellSize);
            var restPose = ProcAeroParts.Geometry.Parts.GearAssembly.Pose(gs, 0);
            var mountFaces = ProcAeroParts.Geometry.Parts.GearAssembly.MountFaces(gs).Select(mf =>
            {
                var q = restPose[mf.Piece];
                var n = Vector3.Normalize(Vector3.Transform(mf.Normal, q.Rotation));
                var u = Vector3.Normalize(Vector3.Transform(mf.U, q.Rotation));
                return (q.Position + Vector3.Transform(mf.Centre, q.Rotation), n, u, mf.HalfU, mf.HalfV);
            }).ToList();
            ProcAeroParts.Geometry.Parts.PodFrame.Report? frameReport = null;
            // For the small pods, the exact clearance of a fitting's support: every moving vertex over the
            // sampled poses (the padded grid cannot see a 4 cm gap).
            Func<Vector3, Vector3, Vector3, Vector3, float>? exact = null;
            if (podSize < 1.3f)
            {
                var fixedNames = ProcAeroParts.Geometry.Parts.PodDoors.Fixed;
                var cloud = new List<Vector3>();
                foreach (var pose in sweep)
                    foreach (var q in pc)
                        if (!fixedNames.Contains(q.Name) && pose.TryGetValue(q.Name, out var qp))
                            foreach (var v in q.Positions) cloud.Add(qp.Position + Vector3.Transform(v, qp.Rotation));
                exact = (a, b, pt, nrm) =>
                {
                    var d = b - a; float l2 = d.LengthSquared(), best = float.MaxValue;
                    foreach (var w in cloud)
                    {
                        if (Vector3.Dot(w - pt, nrm) <= 0f) continue;             // behind the face: the fitting's own
                        float u = l2 > 0 ? Math.Clamp(Vector3.Dot(w - a, d) / l2, 0f, 1f) : 0f;
                        best = MathF.Min(best, (w - (a + d * u)).Length());
                    }
                    return best;
                };
            }
            List<Piece> PodPieces()
            {
                var shell = ProcAeroParts.Geometry.Parts.PodShell.Build(fit, podSpec, skin: false);
                shell.Append(ProcAeroParts.Geometry.Parts.PodDoors.SkinWithCut(fit, podSpec, cutPoly));
                ProcAeroParts.Geometry.Parts.PodDoors.ShellDetail(shell, fit, cutPoly);
                var (frame, fr) = ProcAeroParts.Geometry.Parts.PodFrame.Build(fit, cutPoly, cells, mountFaces, exactClearance: exact);
                frameReport = fr;
                var l = new List<Piece> { shell, ProcAeroParts.Geometry.Parts.PodDoors.PodHinges(leaves, fit), frame };
                l.AddRange(leaves.Select(lf => ProcAeroParts.Geometry.Parts.PodDoors.ThickLeaf(lf, fit)));
                return l;
            }
            pc.AddRange(PodPieces());
            report.Add($"{id} pod frame: members {frameReport!.Depth * 100:F1} cm deep, {frameReport.Rings} rings in {frameReport.RingSegments} segments, "
                + $"{frameReport.Posts} fitting posts, {frameReport.PostsSkipped} not clear, {frameReport.Clipped} member segments left out (cut or gear)");
            Console.WriteLine(report[^1]);
            if (Environment.GetEnvironmentVariable("POD_DEBUG") == "1") foreach (var nt in frameReport.Notes) Console.WriteLine($"   {id} {nt}");
            // The pod alone, for review and baking (family "pod": blender/parts/pod.blend, bake_part.py --part pod_<gear>):
            // the bake source (Lod.Bake, with its details) shut and open; the game mesh as "pod_<gear>".
            AddGame("pod_" + id, PodPieces);
            {
                var podParts = PodPieces();
                Dictionary<string, PiecePose> PodOnly(float open)
                {
                    var d = new Dictionary<string, PiecePose> { ["PodShell"] = PiecePose.At(Vector3.Zero), ["PodHinges"] = PiecePose.At(Vector3.Zero), ["PodFrame"] = PiecePose.At(Vector3.Zero) };
                    foreach (var lf in leaves) d[lf.Name] = lf.Pose(open);
                    return d;
                }
                Add("pod_" + id, "Component", "Pod for: " + label, podSpec, podParts, new[] { ("shut", PodOnly(0f)), ("open", PodOnly(1f)) });
                anims["pod_" + id] = Motion(x => PodOnly((float)x), (0, 0, 10), (1, 24, 15), (0, 24, 5));
            }
            report.Add($"{id} pod opening: {opening.Area:F2} m2 of skin, grid {opening.Cell * 100:F1} cm; door cut {cutEdges} edges, {cutArea:F2} m2; "
                + $"{leaves.Count} leaves opening {string.Join("/", leaves.Select(l => l.OpenDeg.ToString("F0")))} deg");
            Console.WriteLine(report[^1]);
            report.Add($"{id} pod: {fit.Len:F2} m long, {2 * fit.W:F2} m wide, {fit.D:F2} m deep (fineness {fit.FinenessW:F1} by width, {fit.FinenessD:F1} by depth), nose tip at x {fit.X0:F2}, {fit.Volume:F2} m3");
            Console.WriteLine(report[^1]);
        }
        // x 0 to 1: the gear retracts, doors open; x 1 to 2: the doors shut, gear stowed. Steering (x < 0
        // in the animation) happens with the gear down and the doors open.
        Dictionary<string, PiecePose> PodPose(Dictionary<string, PiecePose> d, double doorOpen)
        {
            d["PodShell"] = d["PodHinges"] = d["PodFrame"] = new PiecePose(Vector3.Zero, Quaternion.Identity);
            foreach (var lf in leaves) d[lf.Name] = lf.Pose((float)doorOpen);
            return d;
        }
        Func<double, Dictionary<string, PiecePose>> withPod = x => PodPose(ProcAeroParts.Geometry.Parts.GearAssembly.Pose(gs, Math.Min(x, 1)), x <= 1 ? 1 : Math.Max(0, 2 - x));
        poseOf = withPod;
        // Parked (owner, 2026-11-19: shell first, then doors, then the frame): BAY_FRAME=1 builds it.
        if (Environment.GetEnvironmentVariable("BAY_FRAME") == "1" && ownerCuts?["gears"]?[id] is JsonObject oc)
        {
            var cut = oc["loops"]!.AsArray().Select(lp => lp!.AsArray().Select(q => new Vector2((float)q![0]!, (float)q[1]!)).ToArray()).ToList();
            var (bayFrame, br) = ProcAeroParts.Geometry.Parts.BayFrame.Build(pc, sweep, (float)oc["plane_z"]!, cut, ProcAeroParts.Geometry.Parts.GearAssembly.MountFaces(gs));
            pc.Add(bayFrame);
            poseOf = x => { var d = withPod(x); d["BayFrame"] = new PiecePose(Vector3.Zero, Quaternion.Identity); return d; };
            report.Add($"{id} bay frame: members {br.Member * 100:F0} cm deep, {br.Frames} frames, {br.Supports} fittings carried, {br.Unsupported} not, bay {br.BayHi.X - br.BayLo.X:F2} x {br.BayHi.Y - br.BayLo.Y:F2} x {br.BayHi.Z - br.BayLo.Z:F2} m");
            Console.WriteLine(report[^1]);
            if (Environment.GetEnvironmentVariable("BAY_DEBUG") == "1") foreach (var n in br.Notes) Console.WriteLine("   " + n);
        }
        AddGame(id, () => ProcAeroParts.Geometry.Parts.GearAssembly.Build(gs));
        Add(id, "Component", label, gs, pc, new[] { ("down", poseOf(0)), ("stowed", poseOf(2)) });
        // Steered gears steer both ways first (x below 0), then retract (x 0 to 1).
        anims[id] = gs.SteerDeg > 0
            ? Motion(x => { if (x >= 0) return poseOf(x); var d = PodPose(ProcAeroParts.Geometry.Parts.GearAssembly.Pose(gs, 0, steer: gs.SteerDeg * Math.Sin(Math.PI * x / 2)), 1); if (pc.Any(q => q.Name == "BayFrame")) d["BayFrame"] = new PiecePose(Vector3.Zero, Quaternion.Identity); return d; },
                (-4, 0, 10), (0, 120, 10), (1, 90, 5), (2, 20, 15), (1, 20, 5), (0, 90, 5))
            : Motion(f => poseOf(f), (0, 0, 10), (1, 90, 5), (2, 20, 15), (1, 20, 5), (0, 90, 5));
        // Touchdown (physics phase 3): after extending, the strut compresses and rebounds as the drop
        // test computes (3.05 m/s, lift equal to weight), the wheels spun up to 60 m/s at contact.
        {
            var pm = ProcAeroParts.Physics.GearModel.For(gs);
            var trace = pm.DropTrace(24f);
            double spin = 0, omega = 60.0 / pm.Tyre.LoadedRadius;
            foreach (float st in trace)
            {
                var d = PodPose(ProcAeroParts.Geometry.Parts.GearAssembly.Pose(gs, 0, compression: st / pm.Oleo.Stroke, spin: spin), 1);
                if (pc.Any(q => q.Name == "BayFrame")) d["BayFrame"] = new PiecePose(Vector3.Zero, Quaternion.Identity);
                anims[id]!.AsArray().Add(Poses(new[] { ("f", d) })["f"]!.DeepClone());
                spin += omega / 24.0;
            }
        }
        {
            var pm = ProcAeroParts.Physics.GearModel.For(gs);
            var (ms, pk, mt, st) = pm.Drop();
            report.Add($"{id} physics: static {pm.StaticLoad / 1000:F1} kN on {pm.Wheels} wheel(s), stroke {pm.Oleo.Stroke * 100:F1} cm (static {pm.Oleo.StaticStroke(pm.StaticLoad) * 100:F1}); "
                + $"drop at {ProcAeroParts.Physics.OleoModel.DesignSink} m/s: {ms / pm.Oleo.Stroke:P0} of stroke, peak {pk:F2} x static, tyre {mt / pm.Tyre.RatedDeflection:F1} x rated; "
                + $"brake {(pm.Brake?.MaxTorque ?? 0) / 1000:F1} kN m; retract {pm.RetractSeconds:F1} s");
            Console.WriteLine(report[^1]);
        }
        var g = ProcAeroParts.Geometry.Parts.GearAssembly.Plan(gs);
        report.Add($"{id}: strut radius {g.StrutR:F2} in, brace {g.Brace.UpperLength:F1}+{g.Brace.LowerLength:F1} in at {g.Brace.BraceAngleDeg} deg, knee {g.Delta1:F0} deg, actuator {g.ActShort:F1}-{g.ActLong:F1} in, {g.ActClear:F1} in off the strut axis (barrel radius {g.ActBarrelR:F2}) ({(g.ActExtendedDown ? "extended" : "closed")} when down)");
    }

    foreach (int dash in new[] { 3, 6, 10, 16 })
    {
        var s = ProcAeroParts.Geometry.Parts.Hardware.An.First(a => a.Dash == dash);
        string id = $"hw_an{dash}";
        var pc = ProcAeroParts.Geometry.Parts.HardwareShowcase.BoltStack(s);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.HardwareShowcase.BoltStack(s));
        Add(id, "Component", $"AN{dash} bolt ({s.Thread}), AN960 washer, AN310 castle nut, MS24665 cotter", s, pc,
            new[] { ("assembled", ProcAeroParts.Geometry.Parts.HardwareShowcase.BoltPose(s, 1)), ("apart", ProcAeroParts.Geometry.Parts.HardwareShowcase.BoltPose(s, 0)) });
        anims[id] = Motion(a => ProcAeroParts.Geometry.Parts.HardwareShowcase.BoltPose(s, a), (1, 0, 10), (0, 40, 15), (1, 50, 10));
    }
    foreach (var (b, male) in new[] { (0.25f, false), (0.375f, true), (0.625f, false) })
    {
        var s = new ProcAeroParts.Geometry.Parts.RodEndSize(b);
        string id = $"hw_rodend{(int)(b * 1000)}{(male ? "m" : "f")}";
        var pc = ProcAeroParts.Geometry.Parts.HardwareShowcase.RodEndJoint(s, male);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.HardwareShowcase.RodEndJoint(s, male));
        Add(id, "Component", $"Rod end, {b:0.###} in bore, {(male ? "male with AN316 jam nut" : "female")} (RBC AR series proportions), +/-{s.MisalignDeg:0.#} deg on the ball", s, pc,
            new[] { ("rest", ProcAeroParts.Geometry.Parts.HardwareShowcase.RodEndPose(0, 0)), ("tilted", ProcAeroParts.Geometry.Parts.HardwareShowcase.RodEndPose(30, 0.85 * s.MisalignDeg)) });
        var fr = new JsonArray();
        for (int i = 0; i < 160; i++)
        {
            double t = i / 160.0;
            fr.Add(Poses(new[] { ("f", ProcAeroParts.Geometry.Parts.HardwareShowcase.RodEndPose(35 * Math.Sin(2 * Math.PI * t), 0.85 * s.MisalignDeg * Math.Sin(4 * Math.PI * t))) })["f"]!.DeepClone());
        }
        anims[id] = fr;
    }
    foreach (float d in new[] { 1.25f, 3.0f })
    {
        string id = $"hw_pin{(int)(d * 100)}";
        var pc = ProcAeroParts.Geometry.Parts.HardwareShowcase.GearPin(d);
        AddGame(id, () => ProcAeroParts.Geometry.Parts.HardwareShowcase.GearPin(d));
        Add(id, "Component", $"Gear pin {d:0.##} in: hollow, through-bolt, end cap, keeper", d, pc,
            new[] { ("assembled", ProcAeroParts.Geometry.Parts.HardwareShowcase.GearPinPose(d, 1)), ("out", ProcAeroParts.Geometry.Parts.HardwareShowcase.GearPinPose(d, 0)) });
        anims[id] = Motion(a => ProcAeroParts.Geometry.Parts.HardwareShowcase.GearPinPose(d, a), (1, 0, 10), (0, 40, 15), (1, 50, 10));
    }
}

// ---- Part 2: the nose wheel, same generator, no brake --------------------------------------------
{
    var ns = ProcAeroParts.Geometry.Parts.WheelSpec.Nose500x5;
    var np = ProcAeroParts.Geometry.Parts.AircraftWheel.Build(ns);
    AddGame("wheel_500_5", () => ProcAeroParts.Geometry.Parts.AircraftWheel.Build(ns));
    Add("wheel_500_5", "Component", "Nose wheel: Goodyear 5.00-5 6-ply tube type, Cleveland 40-77 wheel, through axle", ns, np, new[]
    {
        ("rest", ProcAeroParts.Geometry.Parts.AircraftWheel.Pose(np, 0)),
        ("turned", ProcAeroParts.Geometry.Parts.AircraftWheel.Pose(np, 1.0)),
    });
    var nf = new JsonArray();
    for (int i = 0; i <= 120; i++)
        nf.Add(Poses(new[] { ("f", ProcAeroParts.Geometry.Parts.AircraftWheel.Pose(np, 2 * Math.PI * i / 120.0)) })["f"]!.DeepClone());
    anims["wheel_500_5"] = nf;
}

// ---- Pogo legs ----------------------------------------------------------------------------------
var legs = new (string Id, string Label, PogoLegShape Shape)[]
{
    ("leg_default", "Lander leg", new PogoLegShape()),
    ("leg_long", "Long, thin, 35 deg splay", new PogoLegShape(Length: 5.0, StrutDiameter: 0.09, FootDiameter: 0.7, SplayDeg: 35, FoldDeg: 140)),
    ("leg_stubby", "Short and stout", new PogoLegShape(Length: 0.9, StrutDiameter: 0.2, FootDiameter: 0.6, SplayDeg: 10, FoldDeg: 165)),
};
foreach (var (id, label, shape) in legs)
{
    var pieces = PogoLeg.Build(shape);
    var s = shape.Clamped();
    Add(id, "Leg", label, shape, pieces, new[]
    {
        ("deployed", PogoLeg.Pose(shape, pieces)),
        ("compressed", PogoLeg.Pose(shape, pieces, compression: s.Travel)),
        ("half", PogoLeg.Pose(shape, pieces, fold: 0.5)),
        ("stowed", PogoLeg.Pose(shape, pieces, fold: 1.0)),
    });
}

// ---- Demo assemblies ----------------------------------------------------------------------------
var assemblies = new JsonArray();
JsonObject Inst(string part, string pose, Vector3 p, Quaternion q) =>
    new() { ["part"] = part, ["pose"] = pose, ["p"] = V3(p), ["q"] = Q(q) };
JsonObject Cyl(Vector3 a, Vector3 b, float r, float r2) =>
    new() { ["kind"] = "cone", ["a"] = V3(a), ["b"] = V3(b), ["r1"] = r, ["r2"] = r2 };

// A light plane, X forward, Z up. Left-side parts are the Mirrored copies turned 180 degrees about
// the fuselage axis, exactly what KSA's 2-fold symmetry would make of them.
var mainWing = new WingPanelShape(Span: 6, RootChord: 2.4, TipShare: 0.45, SweepDeg: 8, DihedralDeg: 4, SurfaceInner: 0.55, SurfaceOuter: 0.95, SurfaceChordShare: 0.25);
var tailWing = new WingPanelShape(Span: 2.0, RootChord: 1.2, TipShare: 0.6, SweepDeg: 18, Thickness: 0.10);
var fin = new WingPanelShape(Span: 1.8, RootChord: 1.7, TipShare: 0.45, SweepDeg: 35, Thickness: 0.10, SurfaceInner: 0.08, SurfaceOuter: 0.92, SurfaceChordShare: 0.3);
var nose = new FoldingGearShape(GearStyle.NoseForward, StrutLength: 1.0, WheelDiameter: 0.4, WheelWidth: 0.13);
var mainGear = new FoldingGearShape(GearStyle.TrailingLink, StrutLength: 1.0, WheelDiameter: 0.5, WheelWidth: 0.16);

foreach (bool mirrored in new[] { false, true })
{
    string m = mirrored ? "_L" : "_R";
    var w = mainWing with { Mirrored = mirrored };
    var wp = WingPanel.Build(w);
    Add("plane_wing" + m, "Wing", "Demo plane main wing", w, wp, new[] { ("rest", WingPanel.Pose(w, wp, 0)), ("deflected", WingPanel.Pose(w, wp, mirrored ? -20 : 20)) });
    var t = tailWing with { Mirrored = mirrored };
    var tp = WingPanel.Build(t);
    Add("plane_tail" + m, "Wing", "Demo plane tailplane", t, tp, new[] { ("rest", WingPanel.Pose(t, tp, 0)), ("deflected", WingPanel.Pose(t, tp, 0)) });
    var (elev, _, _) = ControlSurface.SnapToTrailingEdge(t, 0.04, 0.96, 0.35);
    var ep = ControlSurface.Build(elev);
    Add("plane_elevator" + m, "Surface", "Demo plane elevator, snapped to the tailplane", elev, ep, new[] { ("rest", ControlSurface.Pose(elev, ep, 0)), ("deflected", ControlSurface.Pose(elev, ep, -15)) });
    var g = new FoldingGear(mainGear with { Mirrored = mirrored });
    var gp = g.Build();
    Add("plane_main" + m, "Gear", "Demo plane main gear", g.S, gp, new[] { ("rest", g.Pose()), ("deflected", g.Pose(1f)) });
}
{
    var fp = WingPanel.Build(fin);
    Add("plane_fin", "Wing", "Demo plane fin with rudder", fin, fp, new[] { ("rest", WingPanel.Pose(fin, fp, 0)), ("deflected", WingPanel.Pose(fin, fp, 20)) });
    var ng = new FoldingGear(nose);
    var np = ng.Build();
    Add("plane_nose", "Gear", "Demo plane nose gear", nose, np, new[] { ("rest", ng.Pose(0, 0, 20)), ("deflected", ng.Pose(1f)) });
}

Quaternion flip = Rot.AboutX(MathF.PI);
foreach (string state in new[] { "rest", "deflected" })
{
    var inst = new JsonArray();
    var (elevR, elevPosR, elevRotR) = ControlSurface.SnapToTrailingEdge(tailWing, 0.04, 0.96, 0.35);
    var (_, elevPosL, elevRotL) = ControlSurface.SnapToTrailingEdge(tailWing with { Mirrored = true }, 0.04, 0.96, 0.35);
    Vector3 wingAt = new(0.4f, 0.72f, -0.25f), tailAt = new(-5.2f, 0.32f, 0.1f);
    inst.Add(Inst("plane_wing_R", state, wingAt, Quaternion.Identity));
    inst.Add(Inst("plane_wing_L", state, wingAt * new Vector3(1, -1, 1), flip));
    inst.Add(Inst("plane_tail_R", state, tailAt, Quaternion.Identity));
    inst.Add(Inst("plane_tail_L", state, tailAt * new Vector3(1, -1, 1), flip));
    // A snapped surface sits in its wing's frame; carry it into the plane's.
    inst.Add(Inst("plane_elevator_R", state, tailAt + elevPosR, elevRotR));
    inst.Add(Inst("plane_elevator_L", state, tailAt * new Vector3(1, -1, 1) + Vector3.Transform(elevPosL, flip), Quaternion.Concatenate(elevRotL, flip)));
    inst.Add(Inst("plane_fin", state, new Vector3(-5.0f, 0f, 0.35f), Rot.AboutX(MathF.PI / 2)));
    inst.Add(Inst("plane_nose", state, new Vector3(3.0f, 0f, -0.55f), Quaternion.Identity));
    inst.Add(Inst("plane_main_R", state, new Vector3(-0.35f, 1.7f, -0.42f), Quaternion.Identity));
    inst.Add(Inst("plane_main_L", state, new Vector3(-0.35f, -1.7f, -0.42f), Quaternion.Identity));
    assemblies.Add(new JsonObject
    {
        ["id"] = "plane_" + state,
        ["label"] = state == "rest" ? "Demo plane: gear down, nose wheel steered 20 deg" : "Demo plane: gear up, ailerons rolling right, elevator up, rudder 20 deg",
        ["upright"] = false,
        ["placeholders"] = new JsonArray(
            Cyl(new Vector3(-6.2f, 0, 0), new Vector3(2.0f, 0, 0), 0.25f, 0.75f),
            Cyl(new Vector3(2.0f, 0, 0), new Vector3(3.8f, 0, 0), 0.75f, 0.6f),
            Cyl(new Vector3(3.8f, 0, 0), new Vector3(4.6f, 0, 0), 0.6f, 0.05f)),
        ["instances"] = inst,
    });
}

// A lander, KSA style: long axis +X (shown standing up in Blender), four legs at 90 degrees, a
// radial pattern, so none is mirrored.
var landerLeg = new PogoLegShape(Length: 2.6, StrutDiameter: 0.12, FootDiameter: 0.6, SplayDeg: 25, FoldDeg: 150);
{
    var lp = PogoLeg.Build(landerLeg);
    Add("lander_leg", "Leg", "Demo lander leg", landerLeg, lp, new[] { ("rest", PogoLeg.Pose(landerLeg, lp)), ("deflected", PogoLeg.Pose(landerLeg, lp, fold: 1.0)) });
}
foreach (string state in new[] { "rest", "deflected" })
{
    var inst = new JsonArray();
    const float bodyR = 1.4f;
    for (int k = 0; k < 4; k++)
    {
        float phi = k * MathF.PI / 2f + MathF.PI / 4f;
        Vector3 at = new(0.9f, bodyR * MathF.Cos(phi), bodyR * MathF.Sin(phi));
        inst.Add(Inst("lander_leg", state, at, Rot.AboutX(phi + MathF.PI / 2f)));
    }
    assemblies.Add(new JsonObject
    {
        ["id"] = "lander_" + state,
        ["label"] = state == "rest" ? "Demo lander: legs deployed" : "Demo lander: legs folded",
        ["upright"] = true,
        ["placeholders"] = new JsonArray(
            Cyl(new Vector3(-0.6f, 0, 0), new Vector3(0.0f, 0, 0), 0.55f, 0.9f),
            Cyl(new Vector3(0.0f, 0, 0), new Vector3(3.2f, 0, 0), bodyR, bodyR),
            Cyl(new Vector3(3.2f, 0, 0), new Vector3(4.4f, 0, 0), bodyR, 0.5f)),
        ["instances"] = inst,
    });
}

var root = new JsonObject
{
    ["generator"] = "tools/MeshDump",
    ["palette"] = new JsonObject { ["albedo"] = "palette_albedo.png", ["orm"] = "palette_orm.png", ["cellsPerRow"] = Palette.CellsPerRow },
    ["parts"] = parts,
    ["assemblies"] = assemblies,
    ["game"] = gameParts,
    ["animations"] = anims,
};
File.WriteAllText(Path.Combine(outDir, "catalog.json"), root.ToJsonString());
File.WriteAllText(Path.Combine(outDir, "pods.json"), podLeaves.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
File.WriteAllLines(Path.Combine(outDir, "budget.txt"), report);
File.WriteAllLines(Path.Combine(outDir, "gear_volumes.md"), volumeRows);
foreach (string line in report) Console.WriteLine(line);
Console.WriteLine($"wrote {parts.Count} parts, {assemblies.Count} assemblies to {outDir}");
