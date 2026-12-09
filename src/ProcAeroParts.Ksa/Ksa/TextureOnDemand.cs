using System.Diagnostics;
using Brutal.VulkanApi;
using HarmonyLib;
using KSA;
using KSA.Rendering;
using Core;
using Brutal.VulkanApi.Abstractions;
using RenderCore;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The mod's textures on the graphics card only while a part that wears them is being drawn.
///
/// KSA 2026.11.16 holds at most 1024 textures on the graphics card, for the game and every mod together
/// (Program.cs: <c>new BindlessTextureLibrary(_renderer, 1024)</c>, a pool that is not allowed to grow), and it
/// puts every texture of every enabled mod there at start, used or not. The game takes about 390, this mod about
/// 385 (each part's maps and a copy of its colour map for each paint scheme), Launch Facilities about 100. What is
/// left is shared by the planet's streamed maps and the screen's own pictures; when it runs out the game stops with
/// "FreeListIndexPool is full", and resizing the window (new screen pictures) was enough to do it (Rhen, 2026-12-08:
/// "resizing the window appears to cause a crash"; with every mod on it crashed every time, without this mod's
/// cockpits it did not).
///
/// The game reads a part's texture slots afresh every frame (PartModel, PartModelDynamic and PartModelGlass
/// .WriteInstancesToGpu, and the ray tracer from the same templates); a part's maps are put on the card there, when
/// the model has something to draw that frame, and keeps every texture's data in memory
/// after putting it on the card (TextureReference.TextureAsset, freed only in Dispose). So:
///   - start as the game does, everything on the card, because the parts list's pictures are all taken in one batch
///     at start (ThumbnailCreator.PreparePartThumbnails, which waits for the batch to finish);
///   - after that batch, take every texture of this mod off the card again;
///   - put one back the first time a part wearing it is drawn (any view: flight, the editor, the map), and take it
///     off once nothing has drawn it for <see cref="IdleSeconds"/>.
/// The mod's share is then the parts in the world, not all of them. A part coming into view for the first time
/// costs a short pause while its maps are uploaded.
///
/// Taking one off: its slot is freed at once (the game's own FreeTexture points the slot at an empty picture, so a
/// stale read draws nothing worse than that), and the picture itself is destroyed a few frames later, when no frame
/// still in flight can be using it.
///
/// logs/procaeroparts_alltextures.txt turns all of this off (everything stays on the card, as the game does it).
/// </summary>
internal static class TextureOnDemand
{
    public const string Prefix = "ProcAeroParts_";
    public const double IdleSeconds = 120.0;
    private const int DisposeAfterFrames = 8;

    private static readonly bool Off = File.Exists(Path.Combine(global::KSA.Constants.DocumentsFolderPath /* the profile; a Borea instance moves it */, "logs", "procaeroparts_alltextures.txt"));

    /// <summary>The mod's textures put back on the card by this class, and when a part last drew each.</summary>
    private static readonly Dictionary<TextureReference, long> LastUsed = new();
    private static readonly List<(SimpleVkTexture Texture, int Frames)> Dying = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly object Gate = new();
    private static bool _armed, _failed;
    private static long _nextSweep;
    private static int _bound, _released;

    private static readonly AccessTools.FieldRef<object, bool>? IsBoundField = TryField("_isBound");
    private static readonly AccessTools.FieldRef<Renderer> RendererRef = AccessTools.StaticFieldRefAccess<Renderer>(AccessTools.Field(typeof(Program), "_renderer"));

    private static AccessTools.FieldRef<object, bool>? TryField(string name)
    {
        try { return AccessTools.FieldRefAccess<bool>(typeof(TextureReference), name); }
        catch (Exception e) { Log.Error($"textures: no {name}: {e.Message}"); return null; }
    }

    public static bool Ours(TextureReference? t) => t != null && t.Id != null && t.Id.StartsWith(Prefix, StringComparison.Ordinal);

    public static string State => Off ? "off (logs/procaeroparts_alltextures.txt)" : _failed ? "failed, see the log" : !_armed ? "waiting for the parts list's pictures"
        : $"{LastUsed.Count} of the mod's textures on the card now; {_bound} put back, {_released} taken off since start";

    /// <summary>After the parts list's pictures: every texture of this mod off the card.</summary>
    public static void AfterThumbnails()
    {
        if (Off || _failed) return;
        try
        {
            int n = 0;
            List<IBinder> binders;
            lock (ModLibrary.Binders) binders = ModLibrary.Binders.ToList();
            foreach (IBinder b in binders)
                if (b is TextureReference t && Ours(t) && t.IsBound && Release(t)) n++;
            _armed = true;
            Log.Info($"textures: {n} of the mod's textures taken off the graphics card after the parts list's pictures; each comes back when a part wearing it is drawn");
        }
        catch (Exception e) { _failed = true; Log.Error($"textures: {e}"); }
    }

    /// <summary>Before the parts list's pictures (the game may take them again): every texture of this mod back on the card.</summary>
    public static void BeforeThumbnails()
    {
        if (Off || _failed || !_armed) return;
        try
        {
            List<IBinder> binders;
            lock (ModLibrary.Binders) binders = ModLibrary.Binders.ToList();
            foreach (IBinder b in binders)
                if (b is TextureReference t && Ours(t)) Use(t);
        }
        catch (Exception e) { _failed = true; Log.Error($"textures: {e}"); }
    }

    /// <summary>A part is about to be drawn in this material: its textures on the card.</summary>
    public static void Use(PbrMaterialReference? m)
    {
        if (!_armed || _failed || m == null) return;
        Use(m.DiffuseReference?.Value);
        Use(m.NormalReference?.Value);
        Use(m.PBRMap?.Value);
        Use(m.EmissiveMap?.Value);
        Use(m.ThinFilmMap?.Value);
    }

    private static void Use(TextureReference? t)
    {
        if (!Ours(t)) return;
        long now = Clock.ElapsedMilliseconds;
        lock (Gate)
        {
            if (t!.IsBound) { LastUsed[t] = now; return; }
            try
            {
                Renderer? r = RendererRef();
                if (r == null) return;
                using (StagingPool pool = r.Allocator.CreateStagingPool(r.Graphics, 1))
                    t.Bind(r, pool);
                LastUsed[t] = now;
                _bound++;
            }
            catch (Exception e) { _failed = true; Log.Error($"textures: putting {t.Id} back failed, the mod stops taking textures off: {e}"); }
        }
    }

    private static bool Release(TextureReference t)
    {
        if (IsBoundField == null) { _failed = true; return false; }
        SimpleVkTexture tex = t.Texture;
        int handle = t.BindlessHandle;
        IsBoundField(t) = false;
        Program.Instance.BindlessTextures.FreeTexture(handle);
        if (tex != null) Dying.Add((tex, 0));
        LastUsed.Remove(t);
        _released++;
        return true;
    }

    /// <summary>Once a frame: textures nothing has drawn for a while off the card, and old pictures destroyed.</summary>
    public static void Tick()
    {
        if (Off || _failed || !_armed) return;
        lock (Gate)
        {
            for (int i = Dying.Count - 1; i >= 0; i--)
            {
                var (tex, frames) = Dying[i];
                if (frames + 1 < DisposeAfterFrames) { Dying[i] = (tex, frames + 1); continue; }
                try { tex.Dispose(); } catch (Exception e) { Log.Error($"textures: destroying a picture: {e.Message}"); }
                Dying.RemoveAt(i);
            }
            long now = Clock.ElapsedMilliseconds;
            if (now < _nextSweep) return;
            _nextSweep = now + 2000;
            long idle = (long)(IdleSeconds * 1000.0);
            List<TextureReference>? old = null;
            foreach (var (t, at) in LastUsed)
                if (now - at > idle) (old ??= new()).Add(t);
            if (old == null) return;
            foreach (TextureReference t in old)
                if (t.IsBound) Release(t); else LastUsed.Remove(t);
        }
    }
}

[HarmonyPatch(typeof(ThumbnailCreator), nameof(ThumbnailCreator.PreparePartThumbnails))]
internal static class TextureOnDemandThumbnailHook
{
    [HarmonyPrefix] private static void Before() => TextureOnDemand.BeforeThumbnails();
    [HarmonyPostfix] private static void After() => TextureOnDemand.AfterThumbnails();
}

// Where a part model writes its draw data: the game reads the texture slots in this same method, after the check for
// instances. It runs for every model each frame, drawn or not, so only a model with instances this frame counts.
// (Hooked here and not at AddInstance: AddInstance is small enough to be inlined into its callers, and a hook on an
// inlined method never runs. On 2026-12-08 that left most parts drawn without their maps.)
[HarmonyPatch(typeof(PartModel), nameof(PartModel.WriteInstancesToGpu))]
internal static class TextureOnDemandModelHook
{
    [HarmonyPrefix]
    private static void Before(PartModel __instance, IViewport viewport)
    {
        if (PartModel.ViewportData.Get(__instance, viewport).InstanceList.Count > 0) TextureOnDemand.Use(__instance.Template?.Material?.Value);
    }
}

[HarmonyPatch(typeof(PartModelDynamic), nameof(PartModelDynamic.WriteInstancesToGpu))]
internal static class TextureOnDemandDynamicHook
{
    [HarmonyPrefix]
    private static void Before(PartModelDynamic __instance, IViewport viewport)
    {
        if (PartModelDynamic.ViewportData.Get(__instance, viewport).InstanceList.Count > 0) TextureOnDemand.Use(__instance.Template?.Material?.Value);
    }
}

[HarmonyPatch(typeof(PartModelGlass), nameof(PartModelGlass.WriteInstancesToGpu))]
internal static class TextureOnDemandGlassHook
{
    [HarmonyPrefix]
    private static void Before(PartModelGlass __instance, IViewport viewport)
    {
        if (PartModelGlass.ViewportData.Get(__instance, viewport).InstanceList.Count > 0) TextureOnDemand.Use(__instance.Template?.Material?.Value);
    }
}
