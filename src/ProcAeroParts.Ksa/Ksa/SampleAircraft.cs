using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Sample aircraft that come with the mod (Rhen, 2026-12-09: Concordia, K15, K20_Harpia and Albatross).
///
/// The mod folder carries them in SampleAircraft\&lt;name&gt;\ (meta.toml and vehicle.xml, as the game saves a
/// craft). On start each one is copied into the player's own vehicle library, Documents\My Games\Kitten Space
/// Agency\Vehicles\&lt;name&gt;\, where the editor's Load list finds it, and the list is read again.
///
/// A sample is copied once, and never over anything. Its name goes into
/// ProcAeroParts\sample_aircraft_installed.txt when it is copied, so a player who deletes or renames it does not
/// get it back on the next start, and a craft of the same name already in the library is left alone. A later
/// release that adds a sample installs only the new one.
///
/// The game's own default-vehicle list (Content\Core\defaultvehicles) is not used: it sits in the install folder,
/// it is not shown in the editor's Load list, and a mod cannot add a folder to it.
/// </summary>
internal static class SampleAircraft
{
    private const string Folder = "SampleAircraft";
    private const string RecordName = "sample_aircraft_installed.txt";

    public static void Install()
    {
        string? dll = Path.GetDirectoryName(typeof(SampleAircraft).Assembly.Location);
        if (dll is null) return;
        string source = Path.Combine(dll, Folder);
        if (!Directory.Exists(source)) return;

        string library = VehicleSaves.SaveFolderPath;
        string recordDir = Path.Combine(global::KSA.Constants.DocumentsFolderPath, "ProcAeroParts");
        string record = Path.Combine(recordDir, RecordName);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(record))
            foreach (string line in File.ReadAllLines(record))
                if (line.Trim() is { Length: > 0 } n && n[0] != '#') done.Add(n);

        var copied = new List<string>();
        var recorded = new List<string>();
        foreach (string dir in Directory.GetDirectories(source))
        {
            string name = Path.GetFileName(dir);
            if (done.Contains(name)) continue;
            if (!File.Exists(Path.Combine(dir, "vehicle.xml")) || !File.Exists(Path.Combine(dir, "meta.toml"))) continue;
            string target = Path.Combine(library, name);
            recorded.Add(name);
            if (Directory.Exists(target))
            {
                Log.Info($"sample aircraft '{name}': the library already has a craft of that name; left as it is");
                continue;
            }
            Directory.CreateDirectory(target);
            foreach (string file in Directory.GetFiles(dir))
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            copied.Add(name);
        }
        if (recorded.Count == 0) return;

        Directory.CreateDirectory(recordDir);
        if (!File.Exists(record))
            File.WriteAllText(record, "# Sample aircraft the ProcAeroParts mod has put in the vehicle library. One a line.\n" +
                                      "# A name here is never copied again; take a line out to get that sample back.\n");
        File.AppendAllLines(record, recorded);
        if (copied.Count == 0) return;
        Log.Info($"sample aircraft added to the vehicle library: {string.Join(", ", copied)}");
        VehicleSaves.Refresh();
    }
}
