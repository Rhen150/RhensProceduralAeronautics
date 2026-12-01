namespace ProcAeroParts.Ksa;

/// <summary>The mod's log: My Games/Kitten Space Agency/logs/ProcAeroParts.log, one line per event.</summary>
internal static class Log
{
    private static readonly object Gate = new();
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Kitten Space Agency", "logs", "ProcAeroParts.log");

    public static void Info(string m) => Write("info", m);
    public static void Error(string m) => Write("ERROR", m);

    private static void Write(string level, string m)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff} {level} {m}{Environment.NewLine}");
            }
        }
        catch
        {
            // A log that cannot write must not take the game down.
        }
    }
}
