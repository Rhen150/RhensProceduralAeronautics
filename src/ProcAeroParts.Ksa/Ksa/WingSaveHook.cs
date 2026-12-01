using System.Globalization;
using System.Reflection;
using HarmonyLib;
using ProcAeroParts.Geometry;

namespace ProcAeroParts.Ksa;

/// <summary>
/// Keeps a wing's shape through a save.
///
/// KSA 2026.11.16.5901 writes every craft and game save through NaNFilteringXmlWriter, which rounds
/// every number to four decimal places (found 2026-11-23 in the owner's autosaved craft: a wing's
/// Scale came back as "1.0015", "1", "1.0008"). A wing's shape rides in its Scale in steps of 1e-12
/// (WingCodec), so a save threw the shape away. The Airships mod's note that craft files keep doubles
/// in full was true of an earlier build.
///
/// These two prefixes let a number in the narrow band a shaped wing's Scale lives in, just above 1,
/// through at full precision. Everything else is rounded as before. Another number that happens to
/// fall in the band (a position of 1.0034567 m) is merely written more exactly. Reading needs no
/// change: the game parses whatever precision the file holds.
/// </summary>
[HarmonyPatch]
internal static class WingSaveTextHook
{
    internal static readonly Type Writer = AccessTools.TypeByName("KSA.NaNFilteringXmlWriter");

    private static MethodBase TargetMethod() => AccessTools.Method(Writer, "TryFormatRounded");

    /// <summary>The attribute path: the text the serializer wrote is already round-trip exact, keep it.</summary>
    [HarmonyPrefix]
    private static bool Prefix(string s, ref string formatted, ref bool __result)
    {
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !WingCodec.InBand(v)) return true;
        formatted = s;
        __result = true;
        return false;
    }
}

[HarmonyPatch]
internal static class WingSaveValueHook
{
    private static MethodBase TargetMethod() => AccessTools.Method(WingSaveTextHook.Writer, "WriteValue", new[] { typeof(double) });

    /// <summary>WriteValue(double): hand it on as text, which the writer treats like any other string.</summary>
    [HarmonyPrefix]
    private static bool Prefix(System.Xml.XmlWriter __instance, double value)
    {
        if (!WingCodec.InBand(value)) return true;
        __instance.WriteString(value.ToString("R", CultureInfo.InvariantCulture));
        return false;
    }
}
