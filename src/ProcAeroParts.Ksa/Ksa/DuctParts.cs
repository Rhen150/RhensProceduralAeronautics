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
        public PartModel? Model;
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

    public static bool Is(Part? part) => part is { IsSubPart: false } && part.Template.Id == PartId;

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
    /// duct is an engine's own (owner, 2026-11-25: "what i would like is for the loft to extend from the
    /// engine attach node forwards and the air intake follows. right now the air intakes can go anywhere
    /// and the ducting doesn't have to go to the engine"). It is put there from the engine's section of
    /// the mod's window (WingPanelUi.EngineSection) and is not in the parts list. One taken off its
    /// engine and put elsewhere is an empty pipe: it supplies no air (JetParts.IntakeArea).
    /// </summary>
    public static Part? EngineOf(Part duct)
    {
        // Two ways of being an engine's. Node to node, where the engine's front was free. Or hung on the
        // engine as its child in the craft's tree, standing at its front node, where that node was taken:
        // an engine in a stack has a tank on its front, and its duct still starts at that node (the owner,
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
        try
        {
            Part sub = module.Parent;
            if (sub.PartParent is not { } duct || !Is(duct) || !Load()) return;
            DuctShape shape = Read(duct).Shape;
            Slot? slot = SlotOf(sub) ?? Claim(sub);
            if (slot is null) return;
            slot.LastSeen = _frame;
            double3 scale = duct.Scale;
            if (!(slot.Ready && slot.Uploaded == shape && slot.UploadedScale.Equals(scale)))
            {
                if (!Pending.Any(p => p.Slot == slot)) Pending.Enqueue((slot, shape, scale));
                if (!slot.Ready) ShowStock(module, sub, duct);      // while a new shape is on its way the old one stays, so dragging a slider does not flicker
                if (!slot.Ready) return;
            }
            if (!Stock.TryGetValue(module, out _)) Stock.Add(module, module.PartModel);
            slot.Model ??= PartModel.Get(new PartModelModule.Template
            {
                Key = slot.Name + "_Model",
                Mesh = new DataReference<MeshReference> { Ref = slot.Mesh.Id, Value = slot.Mesh },
                Material = module.PartModel.Template.Material,
                ShadowCaster = true,
            });
            if (module.PartModel != slot.Model)
            {
                module.PartModel = slot.Model;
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
