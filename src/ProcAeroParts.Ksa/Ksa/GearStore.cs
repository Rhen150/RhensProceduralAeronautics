using System.Text.Json;
using ProcAeroParts.Physics;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Each gear's state across sessions: up or down, and the player's settings (GearTuning). KSA's save
/// format is a closed set of typed lists a mod cannot extend (the owner's Airships mod, PartStore), so
/// this keeps its own JSON beside the game's user data, keyed by the vehicle's Id and the gear's
/// ordinal among the craft's gear parts. The key is not per save game: two saves flying a craft of the
/// same name share the values.
/// </summary>
internal static class GearStore
{
    public sealed class Saved
    {
        public bool Up { get; set; }
        public bool Brakes { get; set; } = true;
        public float BrakeGain { get; set; } = 1f;
        public bool Steering { get; set; } = true;
        public bool SteerInvert { get; set; }
        public float SteerLimit { get; set; } = 1f;
        public float Spring { get; set; } = 1f;
        public float Damper { get; set; } = 1f;
        public float Friction { get; set; } = 1f;
        public bool Breakable { get; set; } = true;
        public bool Broken { get; set; }
    }

    private static readonly string? FilePath = Resolve();
    private static Dictionary<string, Saved>? _values;
    private static bool _dirty;
    private static long _lastSaveMs;

    private static string? Resolve()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Kitten Space Agency", "ProcAeroParts");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "gear.json");
        }
        catch
        {
            return null;
        }
    }

    private static Dictionary<string, Saved> Values
    {
        get
        {
            if (_values is not null) return _values;
            try
            {
                _values = FilePath is not null && File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<Dictionary<string, Saved>>(File.ReadAllText(FilePath)) ?? new()
                    : new();
            }
            catch (Exception e)
            {
                Log.Error($"gear store unreadable, starting empty: {e.Message}");
                _values = new();
            }
            return _values;
        }
    }

    public static string Key(string vehicleId, int ordinal) => $"{vehicleId}#{ordinal}";

    /// <summary>Puts a gear's saved state on a fresh unit. False if nothing was saved for it.</summary>
    public static bool Restore(string key, GearParts.Unit unit)
    {
        if (!Values.TryGetValue(key, out var s)) return false;
        var t = unit.Runtime.Tuning;
        t.Brakes = s.Brakes; t.BrakeGain = s.BrakeGain;
        t.Steering = s.Steering; t.SteerInvert = s.SteerInvert; t.SteerLimit = s.SteerLimit;
        t.Spring = s.Spring; t.Damper = s.Damper; t.Friction = s.Friction;
        t.Breakable = s.Breakable && GearParts.CanBreak;
        if (s.Broken && GearParts.CanBreak) unit.Runtime.Break();
        unit.StoredBroken = s.Broken && GearParts.CanBreak;
        unit.WantUp = s.Up;
        unit.Runtime.Sequencer.Snap(s.Up);         // a craft loaded with its gear up has it up, not retracting
        return true;
    }

    public static void Remember(string key, GearParts.Unit unit)
    {
        if (key.Length == 0) return;
        var t = unit.Runtime.Tuning;
        var s = new Saved
        {
            Up = unit.WantUp, Brakes = t.Brakes, BrakeGain = t.BrakeGain, Steering = t.Steering, SteerInvert = t.SteerInvert,
            SteerLimit = t.SteerLimit, Spring = t.Spring, Damper = t.Damper, Friction = t.Friction,
            Breakable = t.Breakable, Broken = unit.Runtime.Broken,
        };
        if (Values.TryGetValue(key, out var old) && JsonSerializer.Serialize(old) == JsonSerializer.Serialize(s)) return;
        Values[key] = s;
        _dirty = true;
    }

    /// <summary>Drops a gear's saved state (the in-game test cleans up after itself).</summary>
    public static void Forget(string key)
    {
        if (Values.Remove(key)) _dirty = true;
    }

    /// <summary>Forgets what is in memory, so the next read comes from the file (the in-game test's round trip).</summary>
    public static void Reload() => _values = null;

    /// <summary>Writes at most every two seconds, so a dragged slider is not a disk write per frame.</summary>
    public static void Flush(bool force = false)
    {
        if (!_dirty || FilePath is null) return;
        long now = Environment.TickCount64;
        if (!force && now - _lastSaveMs < 2000) return;
        _lastSaveMs = now;
        _dirty = false;
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Values, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            Log.Error($"could not save the gear store: {e.Message}");
        }
    }
}
