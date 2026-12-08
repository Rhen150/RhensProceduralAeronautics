namespace ProcAeroParts.Ksa;

/// <summary>
/// The paint schemes a part of this mod can come in (docs/parts/24_paint_schemes.md: the six cockpit palettes).
/// In the game a scheme is a "variant" of the part: a part of its own whose name is the part's with the scheme
/// after it (ProcAeroParts_Gear_nose_kestrel), stepped through with the arrows under the part's picture in the
/// editor. Everything the mod knows about a part it knows by the part's name, so a scheme's name is taken off
/// before anything is looked up (Head).
/// Written by tools/part_schemes.py (gear fairings, engines, intakes) and tools/gen_wing_assets.py (wings).
/// </summary>
internal static class PaintSchemes
{
    /// <summary>The same six, in the same order, as tools/paint_schemes.py.</summary>
    public static readonly string[] Names = { "kestrel", "harrier", "albatross", "heron", "pelican", "kite" };

    /// <summary>The scheme a part's name ends in, or "" for a part in its own paint.</summary>
    public static string Of(string id)
    {
        foreach (string n in Names)
            if (id.Length > n.Length + 1 && id[^(n.Length + 1)] == '_' && id.EndsWith(n, StringComparison.Ordinal)) return n;
        return "";
    }

    /// <summary>A part's name without its scheme: the part the scheme is a variant of.</summary>
    public static string Head(string id) => Of(id) is { Length: > 0 } n ? id[..^(n.Length + 1)] : id;
}
