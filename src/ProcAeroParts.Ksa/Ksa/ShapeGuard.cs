using HarmonyLib;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Closes a hole in the game's guard on its physics shapes, which crashed the owner's game twice in one
/// afternoon (2026-11-25, 14:13 and 14:23, each time while building in the editor; the second cost
/// twenty minutes of work):
///
///     Unhandled exception System.InvalidOperationException: Cannot start the vehicle update while the
///     shapes registry is unlocked for mutation
///        at KSA.ConstraintSim.BeginVehicleUpdate()
///        at KSA.VehicleUpdateTask.Run()
///
/// How it happens. Each frame the game's main thread waits for the last physics step
/// (Program.PrepareFrame: JobSystems.VehicleSolver.Wait), then queues the next one
/// (Universe.ExecuteNextVehicleSolvers) and carries on with the editor and the windows while a worker
/// runs it. Anything that adds or changes a collider's shape (a part taken from the parts list, a part
/// scaled, a wing or a duct reshaped by this mod's windows) asks for the shapes first with
/// ConstraintSim.UnlockShapesBlocking. That waits while a step is RUNNING. It does not wait for a step
/// that is QUEUED AND NOT YET STARTED: it finds the registry free and takes it. If the worker then
/// starts the step while the main thread still holds the shapes, BeginVehicleUpdate throws on the
/// worker and the game is gone. The gap between "queued" and "started" is the thread pool's delay,
/// short on an idle machine and long on a busy one.
///
/// The cure is the wait the game already does once a frame, done once more: before the main thread
/// takes the shapes, it waits for whatever physics step is queued or running. After that no step can
/// start until the main thread itself queues the next one, at the top of the next frame.
///
/// Only on the main thread: a worker waiting on its own scheduler would wait for ever. The main
/// thread is the one the game calls the mod's frame hook on (Mark).
/// </summary>
[HarmonyPatch(typeof(ConstraintSim), nameof(ConstraintSim.UnlockShapesBlocking))]
internal static class ShapeGuard
{
    private static int _mainThread = -1;
    private static readonly System.Reflection.FieldInfo? Solver = typeof(JobSystems).GetField("VehicleSolver");
    private static object? _solver;
    private static Action? _wait;
    private static bool _complained;

    /// <summary>How many times the wait was made, for the log line at the end of a test.</summary>
    public static long Waits;

    /// <summary>Called from the mod's own frame hooks, which the game runs on its main thread.</summary>
    public static void Mark()
    {
        if (_mainThread < 0) _mainThread = Environment.CurrentManagedThreadId;
    }

    [HarmonyPrefix]
    private static void Prefix()
    {
        try
        {
            if (Environment.CurrentManagedThreadId != _mainThread) return;
            // (the scheduler's type is in an assembly this project does not reference: reached by name, once per scheduler)
            object? solver = Solver?.GetValue(null);
            if (solver is null) return;
            if (!ReferenceEquals(solver, _solver))
            {
                _wait = (Action)Delegate.CreateDelegate(typeof(Action), solver, solver.GetType().GetMethod("Wait", Type.EmptyTypes)
                                                        ?? throw new InvalidOperationException("the game's job scheduler has no Wait"));
                _solver = solver;
            }
            _wait!();
            Waits++;
        }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"shape guard failed, further errors suppressed: {e}"); }
        }
    }
}
