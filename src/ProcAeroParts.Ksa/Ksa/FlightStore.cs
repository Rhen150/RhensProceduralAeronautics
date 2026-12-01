using System.Text.Json;

namespace ProcAeroParts.Ksa;

/// <summary>
/// A craft's flight settings across sessions (owner, 2026-11-25: "can you add a flight menu for proc
/// aero? it should allow me to adjust things like max pitch/roll/yaw angles on specific wings ... an
/// option that allows me to adjust max G load for wings"): the G limiter and its limit, and how far
/// each wing's control surface may turn for pitch, for roll and for yaw.
///
/// Kept as GearStore keeps the gear's: a JSON file of the mod's own beside the game's user data,
/// because KSA's save format cannot be extended by a mod. The key is the craft's design, not its name:
/// how many wings it has and a mark made from each one's part and shape (WingFlight.Flight.StoreKey).
/// The game's own name for a craft in flight changes with every launch from the editor ("NewRocket_1",
/// "NewRocket_2"), and settings kept under it were lost each time. A wing is known by its ordinal among
/// the craft's wing parts. Change a wing in the editor and the design is a new one, with fresh settings.
/// </summary>
internal static class FlightStore
{
    public sealed class Craft
    {
        /// <summary>The G limiter (WingFlight.Limit) is on for pitch: the load up and down through the craft.</summary>
        public bool LimitG { get; set; }
        /// <summary>
        /// And for yaw: the load sideways. A switch of its own (owner, 2026-11-25: "make the checkmarks for limit
        /// pitch and limit yaw different, and name them as such as well"). Both hold to MaxG.
        /// </summary>
        public bool LimitYaw { get; set; }
        /// <summary>The load the limiter holds the wings to, in g.</summary>
        public float MaxG { get; set; } = 6f;
        /// <summary>The roll limiter is on (WingFlight.Prepare), and the roll rate a full stick is held to, degrees a second.</summary>
        public bool LimitRoll { get; set; } = true;
        public float MaxRoll { get; set; } = 200f;
        /// <summary>The stability assist's smooth law (WingFlight.Assist), which sizes itself to the craft. Off is the first, plain law.</summary>
        public bool Smooth { get; set; } = true;
        /// <summary>
        /// By wing ordinal: the most its surface turns for pitch, roll and yaw, degrees. A wing not
        /// here, or a figure under zero, is the surface's whole travel (the wing's own setting).
        /// </summary>
        public Dictionary<string, float[]> Wings { get; set; } = new();
    }

    private static readonly string? FilePath = Resolve();
    private static Dictionary<string, Craft>? _values;
    private static bool _dirty;
    private static long _lastSaveMs;

    private static string? Resolve()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Kitten Space Agency", "ProcAeroParts");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "flight.json");
        }
        catch
        {
            return null;
        }
    }

    private static Dictionary<string, Craft> Values
    {
        get
        {
            if (_values is not null) return _values;
            try
            {
                _values = FilePath is not null && File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<Dictionary<string, Craft>>(File.ReadAllText(FilePath)) ?? new()
                    : new();
            }
            catch (Exception e)
            {
                Log.Error($"flight store unreadable, starting empty: {e.Message}");
                _values = new();
            }
            return _values;
        }
    }

    /// <summary>A craft's settings. One that has none yet gets the defaults, kept only once something is changed (Touch).</summary>
    public static Craft For(string vehicleId)
    {
        if (!Values.TryGetValue(vehicleId, out Craft? c)) Values[vehicleId] = c = new Craft();
        return c;
    }

    /// <summary>The share of its travel, 0 to 1, a wing's surface has for an axis (0 pitch, 1 roll, 2 yaw).</summary>
    public static double Share(Craft craft, int ordinal, int axis, double travelDeg)
    {
        if (travelDeg <= 0.0 || !craft.Wings.TryGetValue(Key(ordinal), out float[]? a) || a is null || axis >= a.Length || a[axis] < 0f) return 1.0;
        return Math.Clamp(a[axis] / travelDeg, 0.0, 1.0);
    }

    public static string Key(int ordinal) => ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Something was changed: to be written.</summary>
    public static void Touch() => _dirty = true;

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
            // only craft with something set: a craft merely flown leaves no entry
            var keep = Values.Where(kv => kv.Value.LimitG || kv.Value.LimitYaw || kv.Value.MaxG != 6f || !kv.Value.Smooth || !kv.Value.LimitRoll || kv.Value.MaxRoll != 200f || kv.Value.Wings.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(keep, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            Log.Error($"could not save the flight store: {e.Message}");
        }
    }
}
