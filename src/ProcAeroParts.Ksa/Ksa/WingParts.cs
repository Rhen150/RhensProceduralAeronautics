using System.Numerics;
using System.Runtime.CompilerServices;
using Brutal.Numerics;
using Brutal.Render.Mesh;
using HarmonyLib;
using KSA;
using ProcAeroParts.Geometry;
using RenderCore;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The procedural wing in the game (docs/SPIKES.md; Rhen's Airships ProcWing, for KSA 2026.11.16).
/// Every ProcAeroParts_Wing part carries its shape in its Scale (WingCodec) and gets its own meshes:
/// one for the fixed panel, one for the built-in control surface when it has one.
///
/// KSA keeps every part mesh in one vertex buffer sized at load, so geometry cannot be added later.
/// The wing atlas (tools/gen_wing_assets.py) ships spare "slot" meshes in two sizes; a sub-part
/// borrows one, its vertices and indices are rewritten in place and uploaded through the mesh's own
/// Bind, and the sub-part is pointed at a PartModel for that slot. Picking and bounds read the same
/// mesh. A slot not drawn for a while goes back to its pool.
/// </summary>
internal static class WingParts
{
    public const string PartId = "ProcAeroParts_Wing";
    /// <summary>Slots per pool, as tools/gen_wing_assets.py ships them.</summary>
    private const int LargeSlots = 24, MediumSlots = 24;
    /// <summary>Frames a slot may go undrawn before another wing can take it.</summary>
    private const int ReclaimFrames = 240;

    private sealed class Slot
    {
        public required string Name;
        public required MeshReference Mesh;
        /// <summary>
        /// The slot's mesh in each paint it has been drawn in, by the material's name. One a slot was enough while
        /// every wing wore the one sheet; with the paint schemes (2026-12-06) a slot handed on to a wing in another
        /// scheme would have kept the first wing's paint.
        /// </summary>
        public readonly Dictionary<string, PartModel> Models = new();
        public WeakReference<Part>? Owner;
        public WingPanelShape? Uploaded;
        public double3 UploadedScale;
        public bool Ready;
        public long LastSeen = long.MinValue;
    }

    private static readonly ConditionalWeakTable<PartModelModule, PartModel> Stock = new();
    private static Slot[]? _large, _medium;
    private static bool _failed, _complained;
    private static long _frame;
    private static readonly Queue<(Slot Slot, string Piece, WingPanelShape Shape, double3 Scale)> Pending = new();

    /// <summary>
    /// The all-moving wing (Rhen, 2026-11-25: "can you make another wing type where it moves along the root? it
    /// should have all the same parameters but it should have a larger range of motion and no control surface
    /// because it is one obviously"). A wing in every way (Is), with the same shape numbers. Two things differ:
    /// it has no built-in surface (Read takes one out, whatever its Scale says), and the number a plain wing
    /// keeps for its surface's travel is this wing's own travel about its root, 1.6 times as far (MovingTravel:
    /// up to 60 degrees each way for the plain wing's 37.5). WingFlight turns it.
    /// </summary>
    public const string MovingId = "ProcAeroParts_WingMoving";
    public const double MovingTravel = 1.6;

    /// <summary>
    /// Whether a part template's name is a wing's: the wing itself or one of its paint schemes, which the game has
    /// as parts of their own named after it (ProcAeroParts_Wing_kestrel; tools/gen_wing_assets.py, "Variants").
    /// </summary>
    private static bool Named(string id, string head) =>
        id == head || (id.Length > head.Length + 1 && id[head.Length] == '_' && id.StartsWith(head, StringComparison.Ordinal));
    public static bool IsWingId(string id) => Named(id, PartId) || Named(id, MovingId);

    public static bool Is(Part? part) => part is { IsSubPart: false } && IsWingId(part.Template.Id);

    public static bool IsMoving(Part? part) => part is { IsSubPart: false } && Named(part.Template.Id, MovingId);

    /// <summary>How far an all-moving wing of this shape turns each way, degrees.</summary>
    public static double MovingTravelDeg(WingPanelShape shape) => shape.SurfaceMaxDeflectionDeg * MovingTravel;

    /// <summary>The wing a part is, or is a sub-part of.</summary>
    public static Part? Find(Part? part) => Is(part) ? part : part?.PartParent is { } parent && Is(parent) ? parent : null;

    public static (WingPanelShape Shape, int Roles, bool Shaped) Read(Part wing)
    {
        var read = WingCodec.Decode(wing.Scale.X, wing.Scale.Y, wing.Scale.Z);
        return IsMoving(wing) ? (read.Shape with { SurfaceInner = 0.0, SurfaceOuter = 0.0 }, read.Roles, read.Shaped) : read;
    }

    public static WingPanelShape Shape(Part wing) => Read(wing).Shape;

    public static void SetShape(Part wing, WingPanelShape shape, int roles = 0)
    {
        var (x, y, z) = WingCodec.Encode(shape, roles);
        wing.Scale = new double3(x, y, z);
    }

    /// <summary>
    /// After SetShape: tells the part's modules of the new Scale and refreshes its bounds. Not the
    /// game's RefreshScaleAndReposition, which also re-seats the part on its surface mount as if it
    /// had changed size: a wing's Scale only carries its shape, and that call nudged an already
    /// placed wing every time it was selected (Rhen, 2026-11-23).
    /// </summary>
    public static void Refresh(Part wing)
    {
        wing.RefreshScale();
        wing.UpdateBounds();
    }

    private static bool Load()
    {
        if (_large is not null || _failed) return !_failed;
        try
        {
            Slot[] Pool(string letter, int count)
            {
                var slots = new Slot[count];
                for (int k = 0; k < count; k++)
                {
                    string name = $"ProcAeroParts_WingSlot_{letter}{k:00}";
                    slots[k] = new Slot { Name = name, Mesh = ModLibrary.Get<MeshReference>(name) };
                }
                return slots;
            }
            _large = Pool("L", LargeSlots);
            _medium = Pool("M", MediumSlots);
            Log.Info($"procedural wings: {LargeSlots} slots of {Capacity(_large[0])} vertices, {MediumSlots} of {Capacity(_medium[0])}");
        }
        catch (Exception e)
        {
            _failed = true;
            Log.Error($"procedural wings unavailable, wings keep their stock mesh: {e}");
        }
        return !_failed;
    }

    private static int Capacity(Slot s) => s.Mesh.HostMesh.GetVertexSpan<float3>(MeshAttribute.Position).Length;

    /// <summary>Which of the wing's pieces a sub-part shows, by its template's name.</summary>
    private static string? PieceOf(Part sub) =>
        sub.Template.Id.EndsWith("_Panel", StringComparison.Ordinal) ? "Panel"
        : sub.Template.Id.EndsWith("_Surface", StringComparison.Ordinal) ? "Surface" : null;

    /// <summary>
    /// Called for every part model of a part tree before KSA brings the tree's draw batches up to date
    /// (WingDrawHook): makes sure a wing's sub-part has a slot holding its current shape, and points
    /// the sub-part at it once the upload has happened.
    /// </summary>
    internal static void BeforeDraw(PartModelModule module)
    {
        // This runs for every part model of every craft, every frame, and nearly all of them are not wings. So the
        // test for "a wing's piece" stands outside Draw: Draw has a local that a search holds on to, and C# makes
        // the object for such a local on the way into its block, before any early return. Standing in here that
        // was two small objects for every part model in the game each frame (measured 2026-12-07 with the game's
        // recorder: 91 kB a frame in "UpdateRenderData.Parts" with a stock rocket and no wing in the world).
        Part sub = module.Parent;
        if (sub.PartParent is not { } wing || !Is(wing)) return;
        Draw(module, sub, wing);
    }

    private static bool Queued(Slot slot)
    {
        foreach (var p in Pending) if (p.Slot == slot) return true;
        return false;
    }

    private static void Draw(PartModelModule module, Part sub, Part wing)
    {
        try
        {
            if (PieceOf(sub) is not { } piece || !Load()) return;
            WingPanelShape shape = Shape(wing);
            // A wing with no built-in surface keeps the surface's stock mesh, which is next to nothing.
            if (piece == "Surface" && !shape.HasSurface) { ShowStock(module, sub, wing); return; }
            Slot[] pool = piece == "Panel" ? _large! : _medium!;
            Slot? slot = SlotOf(sub, pool) ?? Claim(sub, pool);
            if (slot is null) return;
            slot.LastSeen = _frame;
            double3 scale = wing.Scale;
            if (!(slot.Ready && slot.Uploaded == shape && slot.UploadedScale.Equals(scale)))
            {
                if (!Queued(slot)) Pending.Enqueue((slot, piece, shape, scale));
                // Until its own mesh is in, the stock one, not whatever the slot held.
                ShowStock(module, sub, wing);
                return;
            }
            if (!Stock.TryGetValue(module, out PartModel? stock)) { stock = module.PartModel; Stock.Add(module, stock); }
            // The paint is the sub-part's own, as the part files give it: the wing's scheme.
            string paint = stock.Template.Material?.Ref ?? "";
            if (!slot.Models.TryGetValue(paint, out PartModel? model))
            {
                model = PartModel.Get(new PartModelModule.Template
                {
                    Key = $"{slot.Name}_Model_{paint}",
                    Mesh = new DataReference<MeshReference> { Ref = slot.Mesh.Id, Value = slot.Mesh },
                    Material = stock.Template.Material,
                    ShadowCaster = true,
                });
                slot.Models.Add(paint, model);
            }
            if (module.PartModel != model)
            {
                module.PartModel = model;
                Span<MeshViewModule> views = sub.Modules.Get<MeshViewModule>();
                for (int i = 0; i < views.Length; i++) views[i].MeshView = slot.Mesh;
                wing.UpdateBounds();
                // KSA 2026.11 draws a tree from batches grouped by PartModel, regrouped only when told.
                wing.Tree?.RenderData.InvalidateMembership();
            }
        }
        catch (Exception e)
        {
            if (_complained) return;
            _complained = true;
            Log.Error($"procedural wing draw hook failed, further errors suppressed: {e}");
        }
    }

    private static void ShowStock(PartModelModule module, Part sub, Part wing)
    {
        if (!Stock.TryGetValue(module, out PartModel? stock) || module.PartModel == stock) return;
        module.PartModel = stock;
        if (stock.Template.Mesh?.Value is { } mesh)
        {
            Span<MeshViewModule> views = sub.Modules.Get<MeshViewModule>();
            for (int i = 0; i < views.Length; i++) views[i].MeshView = mesh;
        }
        wing.Tree?.RenderData.InvalidateMembership();
    }

    private static Slot? SlotOf(Part sub, Slot[] slots)
    {
        foreach (Slot s in slots)
            if (s.Owner is not null && s.Owner.TryGetTarget(out Part? p) && ReferenceEquals(p, sub)) return s;
        return null;
    }

    private static Slot? Claim(Part sub, Slot[] slots)
    {
        foreach (Slot s in slots)
        {
            bool dead = s.Owner is null || !s.Owner.TryGetTarget(out Part? p) || p.Tree is null;
            if (!dead && _frame - s.LastSeen <= ReclaimFrames) continue;
            s.Owner = new WeakReference<Part>(sub);
            s.Ready = false;
            return s;
        }
        return null;
    }

    /// <summary>
    /// Writes queued shapes into their slots. After the frame was submitted, on the main thread: the
    /// upload waits on the graphics queue, which is why it is not done mid-draw. At most four a frame.
    /// </summary>
    public static void AfterFrame()
    {
        _frame++;
        int budget = 4;
        while (Pending.Count > 0 && budget-- > 0)
        {
            var (slot, piece, shape, scale) = Pending.Dequeue();
            try
            {
                Piece? mesh = WingPanel.Build(shape).FirstOrDefault(p => p.Name == piece);
                if (mesh is null) continue;
                Upload(slot, mesh, scale);
                slot.Uploaded = shape;
                slot.UploadedScale = scale;
                slot.Ready = true;
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Error($"procedural wing upload failed, disabling procedural wings: {e}");
            }
        }
    }

    /// <summary>
    /// A piece into a slot. Positions go in the part's frame (the piece's own origin added back: the
    /// sub-part sits at the part's origin), divided by the part's Scale per axis, because the part
    /// draws with its Scale applied and the codec keeps that a hair off 1. Both windings, so the
    /// piece shows whichever way the renderer culls and whether or not it is mirrored.
    /// </summary>
    private static void Upload(Slot slot, Piece piece, double3 scale)
    {
        MeshReference r = slot.Mesh;
        MeshAsset host = r.HostMesh;
        Span<float3> pos = host.GetVertexSpan<float3>(MeshAttribute.Position);
        Span<float3> nrm = host.GetVertexSpan<float3>(MeshAttribute.Normal);
        Span<float2> uv = host.GetVertexSpan<float2>(MeshAttribute.Uv0);
        Span<int> idx = host.IndexBuffer!.ToSpan<int>();
        int n = piece.VertexCount, tri = piece.Indices.Count, m = 2 * tri;
        if (pos.Length < n || nrm.Length < n || uv.Length < n || idx.Length < m)
            throw new InvalidOperationException($"{slot.Name} too small for {piece.Name}: {n} vertices and {m} indices into {pos.Length} and {idx.Length}");

        for (int v = 0; v < pos.Length; v++)
        {
            int s = v < n ? v : 0;       // spare vertices sit on vertex 0, inside the bounds
            Vector3 p = piece.Positions[s] + piece.Origin;
            pos[v] = new float3((float)(p.X / scale.X), (float)(p.Y / scale.Y), (float)(p.Z / scale.Z));
            nrm[v] = new float3(piece.Normals[s].X, piece.Normals[s].Y, piece.Normals[s].Z);
            uv[v] = new float2(piece.Uvs[s].X, piece.Uvs[s].Y);
        }
        for (int i = 0; i < idx.Length; i++)
        {
            if (i < tri) idx[i] = piece.Indices[i];
            else if (i < m) { int k = i - tri, t = k - k % 3; idx[i] = piece.Indices[t + (2 - k % 3)]; }
            else idx[i] = 0;
        }

        // Picking walks the triangle list; bounds and the shadow cull read these.
        var soup = new double3[tri];
        double3 min = new(double.MaxValue), max = new(double.MinValue);
        for (int i = 0; i < tri; i++)
        {
            soup[i] = double3.Unpack(in pos[piece.Indices[i]]);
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

    /// <summary>For the log and the in-game test: how many slots hold an uploaded wing piece.</summary>
    public static int ReadySlots => (_large?.Count(s => s.Ready) ?? 0) + (_medium?.Count(s => s.Ready) ?? 0);
}

/// <summary>
/// The mod's look at every part model before it is drawn (Airships' PartDrawHook): a prefix on
/// PartTree.UpdateRenderData, which runs on the main thread before the tree's draw batches are
/// brought up to date.
/// </summary>
[HarmonyPatch(typeof(PartTree), nameof(PartTree.UpdateRenderData))]
internal static class WingDrawHook
{
    [HarmonyPrefix]
    private static void Prefix(PartTree __instance)
    {
        using var perfZone = Perf.Zone(Perf.DrawHook);
        Span<PartModelModule> models = __instance.Modules.Get<PartModelModule>();
        for (int i = 0; i < models.Length; i++)
            if (models[i].Parent is not null) { WingParts.BeforeDraw(models[i]); DuctParts.BeforeDraw(models[i]); }
    }
}
