using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// A bug report in one file: the flight panel's SAVE REPORT chip (FLY tab) and the bridge's `report` command write
/// exports/ProcAeroParts/reports/report_&lt;time&gt;_&lt;craft&gt;.zip in the game's user folder and show it in Explorer.
///
/// Why (Rhen, 2026-12-08): "we also need some debug tools, mainly we need an easy way for people to export a craft
/// file and the flight recorder for that craft, so when other people say they have problems we can analyze them".
///
/// What it holds:
///   - craft/&lt;id&gt;/vehicle.xml and meta.toml: the craft as it flies now, written by the game's own serializer
///     (VehicleSaveData.Create from the part tree), so it loads in the vehicle editor once copied to Vehicles\;
///   - flight.csv: the flight recorder's last two and a half minutes (FlightRecorder, the same columns as the bridge's
///     `record`), and the uncommanded-roll recordings of this session (roll_*.csv);
///   - info.txt: game and mod versions, the mods enabled, the craft's state, its limiter figures (what the stall and
///     sideslip limiters were told about it: PerStick, Swing, Power, Trim), its saved flight settings and the panel's;
///   - ProcAeroParts.log and the game's newest log, the last 3000 lines of each.
///
/// Every text file has the user's profile folder replaced by %USERPROFILE%, so a report does not carry the Windows
/// account name. Nothing is sent anywhere: the player attaches the zip to their report themselves.
/// </summary>
internal static class DebugReport
{
    /// <summary>The last report written (its path), and when, for the panel's line under the chip.</summary>
    public static string Last = "";
    public static double LastAt = double.NegativeInfinity;
    private const int LogLines = 3000;

    private static string UserDir => Path.GetDirectoryName(Path.GetDirectoryName(Log.FilePath)!)!;

    /// <summary>Writes the report for `v` (the controlled craft). Answers the zip's path; logs and throws nothing.</summary>
    public static string Save(Vehicle v, bool show = true)
    {
        try
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string name = Safe(v.Id);
            string root = Path.Combine(UserDir, "exports", "ProcAeroParts", "reports");
            string work = Path.Combine(root, $"report_{stamp}_{name}");
            Directory.CreateDirectory(work);

            // the craft, as the game writes one
            string craftDir = Path.Combine(work, "craft", name);
            Directory.CreateDirectory(craftDir);
            try
            {
                VehicleSaveData.Create(v.Id, v.Parts).WriteTo(new DirectoryInfo(craftDir));
                string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(craftDir, "meta.toml"),
                    $"name = \"{v.Id.Replace("\"", "'")}\"\ncreated = {now}\nupdated = {now}\nversion = \"{VersionInfo.Current.VersionString}\"\nsystems = [ \"Sol\", ]\n");
            }
            catch (Exception e) { File.WriteAllText(Path.Combine(craftDir, "NOT_WRITTEN.txt"), "the craft could not be written: " + e.Message); }

            // the flight recorder, and this session's uncommanded rolls
            int rows = FlightRecorder.Write(Path.Combine(work, "flight.csv"), $"report {stamp}, craft '{v.Id}'");
            string logs = Path.GetDirectoryName(Log.FilePath)!;
            DateTime began = Process.GetCurrentProcess().StartTime;
            foreach (string f in Directory.GetFiles(logs, "procaeroparts_roll_*.csv"))
                if (File.GetLastWriteTime(f) >= began) File.Copy(f, Path.Combine(work, Path.GetFileName(f)["procaeroparts_".Length..]), true);

            File.WriteAllText(Path.Combine(work, "info.txt"), Info(v, rows));
            File.WriteAllText(Path.Combine(work, "ProcAeroParts.log"), Tail(Log.FilePath));
            if (Directory.GetFiles(logs, "KittenSpaceAgency*.log").OrderByDescending(File.GetLastWriteTime).FirstOrDefault() is { } game)
                File.WriteAllText(Path.Combine(work, "game.log"), Tail(game));
            File.WriteAllText(Path.Combine(work, "README.txt"),
                "ProcAeroParts bug report. Attach this zip to your report and say what you did and what went wrong.\n\n" +
                "craft\\       the craft as it was flying (copy the folder into Documents\\My Games\\Kitten Space Agency\\Vehicles to open it)\n" +
                "flight.csv   the last 2.5 minutes of the flight, one row a physics step\n" +
                "roll_*.csv   recordings made by themselves after an uncommanded roll this session\n" +
                "info.txt     versions, mods, the craft's state and settings\n" +
                "*.log        the mod's and the game's logs\n");

            // no account name in any text file
            foreach (string f in Directory.GetFiles(work, "*", SearchOption.AllDirectories))
                if (f.EndsWith(".txt") || f.EndsWith(".log") || f.EndsWith(".csv") || f.EndsWith(".xml") || f.EndsWith(".toml"))
                    File.WriteAllText(f, Scrub(File.ReadAllText(f)));

            string zip = work + ".zip";
            if (File.Exists(zip)) File.Delete(zip);
            ZipFile.CreateFromDirectory(work, zip);
            Directory.Delete(work, true);
            Last = zip; LastAt = Universe.GetElapsedSeconds();
            Log.Info($"report: {Scrub(zip)}, {rows} rows of flight");
            if (show) try { Process.Start("explorer.exe", $"/select,\"{zip}\""); } catch { }
            return zip;
        }
        catch (Exception e)
        {
            Log.Error($"report: {e.Message}");
            Last = ""; LastAt = Universe.GetElapsedSeconds();
            return "";
        }
    }

    private static string Info(Vehicle v, int rows)
    {
        var sb = new StringBuilder();
        CultureInfo inv = CultureInfo.InvariantCulture;
        sb.AppendLine($"written {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv)}");
        sb.AppendLine($"game {VersionInfo.Current.VersionString}, ProcAeroParts {typeof(DebugReport).Assembly.GetName().Version}, {Environment.OSVersion}");
        sb.AppendLine();
        sb.AppendLine("mods enabled (manifest.toml):");
        try
        {
            string[] lines = File.ReadAllLines(Path.Combine(UserDir, "manifest.toml"));
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Trim().StartsWith("id", StringComparison.Ordinal))
                {
                    bool on = i + 1 < lines.Length && lines[i + 1].Contains("true");
                    sb.AppendLine($"  {lines[i].Split('=').Last().Trim().Trim('"')}{(on ? "" : " (off)")}");
                }
        }
        catch (Exception e) { sb.AppendLine("  not read: " + e.Message); }
        sb.AppendLine();
        sb.AppendLine($"craft '{v.Id}', {v.Parts.Count} parts, situation {v.Situation}, assist {v.FlightComputer.AttitudeMode}");
        if (WingFlight.FlightOf(v) is { } fl)
        {
            sb.AppendLine(string.Create(inv, $"speed {fl.Speed:F1} m/s, Mach {fl.Mach:F3}, q {fl.Q:F0} Pa, alpha {fl.Alpha.Up:F3} of the stall (up), stall angle {fl.StallRad * 180.0 / Math.PI:F1} deg"));
            sb.AppendLine(string.Create(inv, $"g available {fl.GAvailable:F2}, pitch g per stick {fl.GPerStick:F2}"));
            sb.AppendLine(string.Create(inv, $"stall limiter: per stick {fl.Alpha.PerStick:F2}, swing {fl.Alpha.Swing:F2} rad/s, power {fl.Alpha.Power:F1}, trim {fl.Alpha.Trim:F2}, ceiling {fl.Alpha.Ceiling:F3}, floor {fl.Alpha.Floor:F3}"));
            sb.AppendLine(string.Create(inv, $"sideslip limiter: per stick {fl.Slip.PerStick:F2}, swing {fl.Slip.Swing:F2} rad/s, trim {fl.Slip.Trim:F2}"));
            sb.AppendLine($"settings key '{fl.StoreKey}':");
            try { sb.AppendLine(JsonSerializer.Serialize(FlightStore.For(fl.StoreKey), new JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception e) { sb.AppendLine("  not read: " + e.Message); }
        }
        else sb.AppendLine("no wings of this mod aboard (no flight figures)");
        sb.AppendLine($"flight recorder: {rows} rows");
        sb.AppendLine();
        sb.AppendLine("flight panel settings (flight_panel.txt):");
        try
        {
            string panel = Path.Combine(UserDir, "ProcAeroParts", "flight_panel.txt");
            sb.AppendLine(File.Exists(panel) ? File.ReadAllText(panel) : "  none saved");
        }
        catch (Exception e) { sb.AppendLine("  not read: " + e.Message); }
        return sb.ToString();
    }

    /// <summary>The last lines of a file another process may be writing.</summary>
    private static string Tail(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs);
            var q = new Queue<string>(LogLines + 1);
            while (sr.ReadLine() is { } line)
            {
                q.Enqueue(line);
                if (q.Count > LogLines) q.Dequeue();
            }
            return string.Join("\n", q) + "\n";
        }
        catch (Exception e) { return "not read: " + e.Message + "\n"; }
    }

    /// <summary>The profile folder (both slash forms) as %USERPROFILE%.</summary>
    internal static string Scrub(string text)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length < 4) return text;
        return text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase)
                   .Replace(home.Replace('\\', '/'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    private static string Safe(string s)
    {
        var sb = new StringBuilder();
        foreach (char ch in s) sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        return sb.Length > 0 ? sb.ToString() : "craft";
    }
}
