using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Brutal.Numerics;
using Brutal.Render.Mesh;
using KSA;
using RenderCore;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The procedural air intake and duct in the game: part "ProcAeroParts_Duct" (tools/gen_duct_assets.py).
/// It carries its shape in its Scale (DuctCodec) and gets its own mesh, built by DuctBuilder: the duct,
/// or pair of ducts, and the intake on each.
///
/// The same way the wing gets its mesh (WingParts.cs has the reasons): KSA keeps every part mesh in
/// one vertex buffer sized at load, so the part borrows a spare "slot" mesh from its atlas, the slot's
/// vertices and indices are rewritten in place and uploaded, and the sub-part is pointed at a
/// PartModel for that slot. The intake is not a sub-part of its own, because a pair of intakes are
/// 1/sqrt(2) the size and a sub-part cannot be scaled: its mesh (jet_intakes.json, written by
/// blender/export_jet_engine.py from the game mesh) is copied into the slot at the size and place the
/// duct ends at. The whole part wears the intakes' texture sheet; the duct takes one plain painted
/// spot of it.
/// </summary>
internal static class DuctParts
{
    public const string PartId = "ProcAeroParts_Duct";
    private const int Slots = 12, ReclaimFrames = 240;

    private sealed class Slot
    {
        public required string Name;
        public required MeshReference Mesh;
        /// <summary>The slot's mesh in each paint it has been drawn in, by the material's name (as WingParts.Slot.Models).</summary>
        public readonly Dictionary<string, PartModel> Models = new();
        public WeakReference<Part>? Owner;
        public DuctShape? Uploaded;
        public double3 UploadedScale;
        public bool Ready;
        public long LastSeen = long.MinValue;
    }

    private static readonly ConditionalWeakTable<PartModelModule, PartModel> Stock = new();
    private static Slot[]? _slots;
    private static bool _failed, _complained;
    private static long _frame;
    private static readonly Queue<(Slot Slot, DuctShape Shape, double3 Scale)> Pending = new();
    private static readonly Dictionary<string, (double Y, double Z)[]> Outlines = new();
    private static readonly Dictionary<string, IntakeMesh> Intakes = new();
    private static Vector3 _paintUv, _darkUv;
    /// <summary>For the panel: the last mesh built, by the part it was built for.</summary>
    private static readonly ConditionalWeakTable<Part, DuctMesh> Built = new();

    /// <summary>Whether a part is the duct or one of its paint schemes. Asked for every part model each frame, so it makes no string.</summary>
    public static bool Is(Part? part) => part is { IsSubPart: false } && IsDuctId(part.Template.Id);
    private static bool IsDuctId(string id) =>
        id.StartsWith(PartId, StringComparison.Ordinal) && (id.Length == PartId.Length || (id[PartId.Length] == '_' && PaintSchemes.Of(id).Length == id.Length - PartId.Length - 1));

    /// <summary>
    /// The duct's part in the paint scheme of the engine it is made for: an engine picked in a scheme gets its intake
    /// in the same one. The duct is not in the parts list, so it has no arrows of its own to pick a scheme with.
    /// The plain duct where the scheme has none.
    /// </summary>
    public static PartTemplate TemplateFor(Part engine)
    {
        string scheme = PaintSchemes.Of(engine.Template.Id);
        if (scheme.Length > 0 && ModLibrary.TryGet($"{PartId}_{scheme}", out PartTemplate? painted) && painted is not null) return painted;
        return ModLibrary.Get<PartTemplate>(PartId);
    }

    /// <summary>The intakes' sheet, which the duct is drawn on: the plain material's name and a scheme's.</summary>
    private const string PlainMaterial = "ProcAeroParts_Jet_intakes_Material";
    private static readonly Dictionary<string, DataReference<PbrMaterialReference>?> SchemeMaterials = new();

    /// <summary>
    /// The material a duct is drawn in: its engine's paint scheme, whatever the duct's own part says. An engine's
    /// scheme can be changed after its duct was made (the arrows in the parts list, then the engine put on again),
    /// and a craft saved before the schemes has plain ducts; Rhen's first craft in harrier, 2026-12-07, had two white
    /// ducts on two dark engines. A duct on no engine keeps its own material, as does one whose scheme is not loaded.
    /// </summary>
    private static DataReference<PbrMaterialReference>? MaterialFor(Part duct, DataReference<PbrMaterialReference>? own)
    {
        if (own is null || EngineOf(duct) is not { } engine) return own;
        string scheme = PaintSchemes.Of(engine.Template.Id);
        string wanted = scheme.Length > 0 ? $"ProcAeroParts_Jet_intakes_{scheme}_Material" : PlainMaterial;
        if (own.Ref == wanted) return own;
        if (!SchemeMaterials.TryGetValue(wanted, out DataReference<PbrMaterialReference>? found))
        {
            found = ModLibrary.TryGet(wanted, out PbrMaterialReference? value) && value is not null
                ? new DataReference<PbrMaterialReference> { Ref = wanted, Value = value } : null;
            SchemeMaterials.Add(wanted, found);
        }
        return found ?? own;
    }

    /// <summary>The duct's one connector, at its engine end, and a jet engine's front one: the two that are joined.</summary>
    public const string OutletKey = "_engine", EngineFrontKey = "_stack_front";

    public static Part.Connector? ConnectorOf(Part part, string key)
    {
        foreach (Part.Connector c in part.Connectors)
            if (c.Id == key) return c;
        return null;
    }

    /// <summary>
    /// The jet engine a duct feeds: the one whose front node its engine end is joined to, or null. A
    /// duct is an engine's own (Rhen, 2026-11-25: "what i would like is for the loft to extend from the
    /// engine attach node forwards and the air intake follows. right now the air intakes can go anywhere
    /// and the ducting doesn't have to go to the engine"). It is put there from the engine's section of
    /// the mod's window (WingPanelUi.EngineSection) and is not in the parts list. One taken off its
    /// engine and put elsewhere is an empty pipe: it supplies no air (JetParts.IntakeArea).
    /// </summary>
    public static Part? EngineOf(Part duct)
    {
        // Two ways of being an engine's. Node to node, where the engine's front was free. Or hung on the
        // engine as its child in the craft's tree, standing at its front node, where that node was taken:
        // an engine in a stack has a tank on its front, and its duct still starts at that node (Rhen,
        // 2026-11-25, of such an engine: "i dont see the air intake generated").
        if (ConnectorOf(duct, OutletKey)?.Connection is { } joint)
        {
            Part other = joint.OtherPart(duct);
            if (!ReferenceEquals(other, duct) && ConnectorOf(other, EngineFrontKey)?.Connection == joint && JetParts.TypeOf(other) is not null) return other;
        }
        return duct.TreeParent is { } parent && JetParts.TypeOf(parent) is not null ? parent : null;
    }

    /// <summary>The duct that is a jet engine's own, or null.</summary>
    public static Part? On(Part engine)
    {
        if (ConnectorOf(engine, EngineFrontKey)?.Connection is { } joint)
        {
            Part other = joint.OtherPart(engine);
            if (!ReferenceEquals(other, engine) && Is(other)) return other;
        }
        foreach (Part child in engine.TreeChildren)
            if (Is(child)) return child;
        return null;
    }
    public static Part? Find(Part? part) => Is(part) ? part : part?.PartParent is { } parent && Is(parent) ? parent : null;
    public static (DuctShape Shape, bool Shaped) Read(Part duct) => DuctCodec.Decode(duct.Scale.X, duct.Scale.Y, duct.Scale.Z);
    public static DuctMesh? MeshOf(Part duct) => Built.TryGetValue(duct, out DuctMesh? m) ? m : null;

    public static void SetShape(Part duct, DuctShape shape)
    {
        var (x, y, z) = DuctCodec.Encode(shape);
        duct.Scale = new double3(x, y, z);
        duct.RefreshScale();       // not RefreshScaleAndReposition: the Scale only carries the shape (WingParts.Refresh)
        duct.UpdateBounds();
    }

    /// <summary>
    /// The shape of a duct's mirror image, in the frame of a twin that stands as WingPanelUi.MirrorOne puts any part
    /// but a wing: at the mirrored place, with its side axis (Y) flipped so that it is turned and not reflected. In
    /// that frame the image of a point (x, y, z) is (x, -y, z), so the first intake goes to the other side and
    /// rolls the other way. Up and everything else stay. A pair either side, a top and bottom pair and a ring are
    /// each their own image under this.
    ///
    /// Owner, 2026-12-06: "air intakes don't respect symetry when using the left to right offset, at least the ones
    /// generated from engines". The twin was given the leader's shape as it was. With its Y axis flipped back by the
    /// mirror it stands the same way round as the leader, so both intakes went off to the same side of the craft.
    /// </summary>
    public static DuctShape Mirrored(DuctShape s) => DuctCodec.Snap(s.MirrorImage());

    /// <summary>
    /// What a symmetry twin of <paramref name="src"/> is to wear when src wears <paramref name="shape"/>: the mirror
    /// image (Mirrored) when the two stand as a mirror pair, the same shape otherwise (a ring of copies, or a pair
    /// still turned half a turn as the game made it, where the same shape is already the matching one).
    /// The plane is read from where the two stand: mirror images lie on a line square to their plane.
    /// </summary>
    public static DuctShape TwinShape(Part src, Part dst, DuctShape shape)
    {
        double3 d = dst.PositionParentAsmb - src.PositionParentAsmb;
        double far = d.Length();
        if (far < 1e-4) return shape;
        double3 n = d / far;
        double3 M(double3 v) => v - 2.0 * double3.Dot(v, n) * n;
        doubleQuat a = src.Asmb2ParentAsmb, b = dst.Asmb2ParentAsmb;
        bool pair = double3.Dot(double3.UnitX.Transform(b), M(double3.UnitX.Transform(a))) > 0.99
                    && double3.Dot(double3.UnitY.Transform(b), M(double3.UnitY.Transform(a))) < -0.99
                    && double3.Dot(double3.UnitZ.Transform(b), M(double3.UnitZ.Transform(a))) > 0.99;
        return pair ? Mirrored(shape) : shape;
    }

    private static bool Load()
    {
        if (_slots is not null || _failed) return !_failed;
        try
        {
            string dir = Path.GetDirectoryName(typeof(DuctParts).Assembly.Location)!;
            var jets = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "jets.json")))!["intakes"]!;
            foreach (var (kind, pts) in jets["outlines"]!.AsObject())
                Outlines[kind] = pts!.AsArray().Select(p => ((double)p![0]!, (double)p[1]!)).ToArray();
            JsonNode copied = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "jet_intakes.json")))!;
            _paintUv = new Vector3((float)copied["paint_uv"]![0]!, (float)copied["paint_uv"]![1]!, (float)copied["paint_uv"]![2]!);
            _darkUv = new Vector3((float)copied["dark_uv"]![0]!, (float)copied["dark_uv"]![1]!, (float)copied["dark_uv"]![2]!);
            foreach (var (kind, m) in copied["meshes"]!.AsObject())
            {
                float[] F(string key) => m![key]!.AsArray().Select(v => (float)v!).ToArray();
                float[] p = F("pos"), n = F("nrm"), u = F("uv");
                int count = p.Length / 3;
                Intakes[kind] = new IntakeMesh(
                    Enumerable.Range(0, count).Select(i => new Vector3(p[3 * i], p[3 * i + 1], p[3 * i + 2])).ToArray(),
                    Enumerable.Range(0, count).Select(i => new Vector3(n[3 * i], n[3 * i + 1], n[3 * i + 2])).ToArray(),
                    Enumerable.Range(0, count).Select(i => new Vector2(u[2 * i], u[2 * i + 1])).ToArray(),
                    m!["idx"]!.AsArray().Select(v => (int)v!).ToArray());
            }
            foreach (string kind in DuctShape.IntakeKinds)
                if (!Outlines.TryGetValue(kind, out var o) || o.Length != DuctBuilder.Points || !Intakes.ContainsKey(kind))
                    throw new InvalidOperationException($"intake '{kind}' is missing from jets.json or jet_intakes.json, or its outline is not {DuctBuilder.Points} points");
            var slots = new Slot[Slots];
            for (int k = 0; k < Slots; k++)
            {
                string name = $"ProcAeroParts_DuctSlot_{k:00}";
                slots[k] = new Slot { Name = name, Mesh = ModLibrary.Get<MeshReference>(name) };
            }
            _slots = slots;
            Log.Info($"procedural ducts: {Slots} slots of {Capacity(slots[0])} vertices; intakes {string.Join(", ", Intakes.Select(kv => $"{kv.Key} {kv.Value.Positions.Length} vertices"))}");
        }
        catch (Exception e)
        {
            _failed = true;
            Log.Error($"procedural ducts unavailable, a duct keeps its stock mesh: {e}");
        }
        return !_failed;
    }

    private static int Capacity(Slot s) => s.Mesh.HostMesh.GetVertexSpan<float3>(MeshAttribute.Position).Length;

    /// <summary>The mesh for a shape: the duct or ducts, and the intake on each.</summary>
    public static DuctMesh Build(DuctShape shape) => DuctBuilder.Build(shape, Outlines[shape.Kind], Intakes[shape.Kind], _paintUv, _darkUv);

    /// <summary>Called for every part model of a part tree before KSA brings its draw batches up to date (WingDrawHook).</summary>
    internal static void BeforeDraw(PartModelModule module)
    {
        // Every part model of every craft comes through here each frame: nothing may be handed out before the
        // part is known to be a duct's (WingParts.BeforeDraw has the measurement).
        Part sub = module.Parent;
        if (sub.PartParent is not { } duct || !Is(duct)) return;
        Draw(module, sub, duct);
    }

    private static bool Queued(Slot slot)
    {
        foreach (var p in Pending) if (p.Slot == slot) return true;
        return false;
    }

    private static void Draw(PartModelModule module, Part sub, Part duct)
    {
        try
        {
            if (!Load()) return;
            DuctShape shape = Read(duct).Shape;
            Slot? slot = SlotOf(sub) ?? Claim(sub);
            if (slot is null) return;
            slot.LastSeen = _frame;
            double3 scale = duct.Scale;
            if (!(slot.Ready && slot.Uploaded == shape && slot.UploadedScale.Equals(scale)))
            {
                if (!Queued(slot)) Pending.Enqueue((slot, shape, scale));
                if (!slot.Ready) ShowStock(module, sub, duct);      // while a new shape is on its way the old one stays, so dragging a slider does not flicker
                if (!slot.Ready) return;
            }
            if (!Stock.TryGetValue(module, out PartModel? stock)) { stock = module.PartModel; Stock.Add(module, stock); }
            DataReference<PbrMaterialReference>? material = MaterialFor(duct, stock.Template.Material);
            string paint = material?.Ref ?? "";
            if (!slot.Models.TryGetValue(paint, out PartModel? model))
            {
                model = PartModel.Get(new PartModelModule.Template
                {
                    Key = $"{slot.Name}_Model_{paint}",
                    Mesh = new DataReference<MeshReference> { Ref = slot.Mesh.Id, Value = slot.Mesh },
                    Material = material,
                    ShadowCaster = true,
                });
                slot.Models.Add(paint, model);
            }
            if (module.PartModel != model)
            {
                module.PartModel = model;
                Span<MeshViewModule> views = sub.Modules.Get<MeshViewModule>();
                for (int i = 0; i < views.Length; i++) views[i].MeshView = slot.Mesh;
                duct.UpdateBounds();
                duct.Tree?.RenderData.InvalidateMembership();
            }
        }
        catch (Exception e)
        {
            if (_complained) return;
            _complained = true;
            Log.Error($"procedural duct draw hook failed, further errors suppressed: {e}");
        }
    }

    private static void ShowStock(PartModelModule module, Part sub, Part duct)
    {
        if (!Stock.TryGetValue(module, out PartModel? stock) || module.PartModel == stock) return;
        module.PartModel = stock;
        if (stock.Template.Mesh?.Value is { } mesh)
        {
            Span<MeshViewModule> views = sub.Modules.Get<MeshViewModule>();
            for (int i = 0; i < views.Length; i++) views[i].MeshView = mesh;
        }
        duct.Tree?.RenderData.InvalidateMembership();
    }

    private static Slot? SlotOf(Part sub)
    {
        foreach (Slot s in _slots!)
            if (s.Owner is not null && s.Owner.TryGetTarget(out Part? p) && ReferenceEquals(p, sub)) return s;
        return null;
    }

    private static Slot? Claim(Part sub)
    {
        foreach (Slot s in _slots!)
        {
            bool dead = s.Owner is null || !s.Owner.TryGetTarget(out Part? p) || p.Tree is null;
            if (!dead && _frame - s.LastSeen <= ReclaimFrames) continue;
            s.Owner = new WeakReference<Part>(sub);
            s.Ready = false;
            return s;
        }
        return null;
    }

    /// <summary>Writes queued shapes into their slots, after the frame was submitted, on the main thread. At most two a frame.</summary>
    public static void AfterFrame()
    {
        _frame++;
        int budget = 2;
        while (Pending.Count > 0 && budget-- > 0)
        {
            var (slot, shape, scale) = Pending.Dequeue();
            try
            {
                DuctMesh mesh = Build(shape);
                Upload(slot, mesh, scale);
                slot.Uploaded = shape;
                slot.UploadedScale = scale;
                slot.Ready = true;
                if (slot.Owner is not null && slot.Owner.TryGetTarget(out Part? sub) && sub.PartParent is { } duct)
                {
                    Built.Remove(duct);
                    Built.Add(duct, mesh);
                    duct.UpdateBounds();
                }
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error($"procedural duct upload failed, disabling procedural ducts: {e}");
            }
        }
    }

    /// <summary>A mesh into a slot, as WingParts.Upload does it. No tangents: KSA's vessel shader takes none from a mesh.</summary>
    private static void Upload(Slot slot, DuctMesh mesh, double3 scale)
    {
        MeshReference r = slot.Mesh;
        MeshAsset host = r.HostMesh;
        Span<float3> pos = host.GetVertexSpan<float3>(MeshAttribute.Position);
        Span<float3> nrm = host.GetVertexSpan<float3>(MeshAttribute.Normal);
        Span<float2> uv = host.GetVertexSpan<float2>(MeshAttribute.Uv0);
        Span<int> idx = host.IndexBuffer!.ToSpan<int>();
        int n = mesh.Positions.Count, tri = mesh.Indices.Count, m = 2 * tri;
        if (pos.Length < n || nrm.Length < n || uv.Length < n || idx.Length < m)
            throw new InvalidOperationException($"{slot.Name} too small: {n} vertices and {m} indices into {pos.Length} and {idx.Length}");
        for (int v = 0; v < pos.Length; v++)
        {
            int s = v < n ? v : 0;       // spare vertices sit on vertex 0, inside the bounds
            Vector3 p = mesh.Positions[s];
            pos[v] = new float3((float)(p.X / scale.X), (float)(p.Y / scale.Y), (float)(p.Z / scale.Z));
            nrm[v] = new float3(mesh.Normals[s].X, mesh.Normals[s].Y, mesh.Normals[s].Z);
            uv[v] = new float2(mesh.Uvs[s].X, mesh.Uvs[s].Y);
        }
        for (int i = 0; i < idx.Length; i++)
        {
            if (i < tri) idx[i] = mesh.Indices[i];
            else if (i < m) { int k = i - tri, t = k - k % 3; idx[i] = mesh.Indices[t + (2 - k % 3)]; }
            else idx[i] = 0;
        }
        var soup = new double3[tri];
        double3 min = new(double.MaxValue), max = new(double.MinValue);
        for (int i = 0; i < tri; i++)
        {
            soup[i] = double3.Unpack(in pos[mesh.Indices[i]]);
            min = double3.Min(min, soup[i]);
            max = double3.Max(max, soup[i]);
        }
        r.PositionsCompare[0] = soup;
        r.BoundsCenter = (min + max) * 0.5;
        r.BoundsRadius = (max - min).Length() * 0.5;
        r.BoundingSphereRadius = Math.Max(Math.Max(min.Length(), max.Length()), r.BoundsRadius);
        DeviceMeshInterleaved device = r.DeviceMeshInterleaved;
        device.Bind();
        device.IndexCount = m;
    }

    /// <summary>For the in-game test: the shape whose mesh this duct is showing now, or null while it still shows its stock mesh.</summary>
    public static DuctShape? Shown(Part duct)
    {
        if (_slots is null) return null;
        foreach (Part sub in duct.SubParts)
            if (SlotOf(sub) is { Ready: true } slot) return slot.Uploaded;
        return null;
    }

    /// <summary>For the log and the in-game test: how many slots hold an uploaded duct.</summary>
    public static int ReadySlots => _slots?.Count(s => s.Ready) ?? 0;
}
