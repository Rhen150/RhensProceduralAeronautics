using System;
using System.Runtime.CompilerServices;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The mod's own steps, named in the game's profiler, so that the game's recorder (KSA.ProfilerCapture, run by
/// KSA_Modding/scripts/perf_capture.sh) and its profiler window show what this mod takes each frame, apart from
/// the game's work round it. Owner, 2026-12-07: "i need to make sure nothing in my mods will cause problems for
/// other people's potato computers". A hook of the mod's runs inside one of the game's steps and was counted as
/// that step's; with these it is a row of its own under it.
///
/// Use: <c>using var _ = Perf.Zone(Perf.Gui);</c> at the top of the step. Costs two tests of a flag while the
/// profiler is not recording. Main thread only: the game's profiler is one thread's, and a zone opened on a
/// worker would spoil the frame, so anything else is left out.
/// </summary>
internal static class Perf
{
    public static readonly ProfilerTag Gui = new("ProcAeroParts.Gui"u8);
    public static readonly ProfilerTag AfterFrame = new("ProcAeroParts.AfterFrame"u8);
    public static readonly ProfilerTag DrawHook = new("ProcAeroParts.DrawHook"u8);
    public static readonly ProfilerTag GearPrepare = new("ProcAeroParts.GearPrepare"u8);
    public static readonly ProfilerTag JetPrepare = new("ProcAeroParts.JetPrepare"u8);
    public static readonly ProfilerTag GearStep = new("ProcAeroParts.GearStep"u8);
    public static readonly ProfilerTag PadRay = new("ProcAeroParts.PadRay"u8);
    public static readonly ProfilerTag WingPrepare = new("ProcAeroParts.WingPrepare"u8);
    public static readonly ProfilerTag GearContact = new("ProcAeroParts.GearContact"u8);
    public static readonly ProfilerTag GearSpring = new("ProcAeroParts.GearSpring"u8);
    public static readonly ProfilerTag GearPose = new("ProcAeroParts.GearPose"u8);

    private static int _mainThread;

    /// <summary>Called from the mod's per-frame entry, which the game calls on its main thread.</summary>
    public static void OnMainThread() { if (_mainThread == 0) _mainThread = Environment.CurrentManagedThreadId; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Scope Zone(ProfilerTag tag) => new(tag);

    internal readonly struct Scope : IDisposable
    {
        private readonly bool _open;

        public Scope(ProfilerTag tag)
        {
            _open = Profiler.MainThread.IsActive && _mainThread != 0 && Environment.CurrentManagedThreadId == _mainThread;
            if (_open) Profiler.MainThread.Begin(tag);
        }

        public void Dispose() { if (_open) Profiler.MainThread.End(); }
    }
}
