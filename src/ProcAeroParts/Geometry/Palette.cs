using System.IO.Compression;
using System.Numerics;

namespace ProcAeroParts.Geometry;

/// <summary>
/// One small texture of flat colours that every procedural piece maps into, so a single material
/// can show paint, rubber, metal and chrome on one mesh. Each cell is 16 px; a piece's UVs stay
/// inside its cell's inner 70%, so filtering and the smaller mip levels never bleed a neighbour in.
///
/// UVs are never collapsed to a point inside a cell. KSA's shader builds the surface frame from the
/// UV derivatives, and LTAK found that a collapsed UV shows as speckle.
/// </summary>
public enum Cell
{
    WingPaint = 0,
    SurfacePaint = 1,
    Rubber = 2,
    Hub = 3,
    Chrome = 4,
    StrutPaint = 5,
    DarkMetal = 6,
    FootPad = 7,
    /// <summary>Chromate-anodised aluminium, the gold tint of aircraft hydraulic bodies.</summary>
    Anodize = 8,
    /// <summary>Bare or cadmium-plated steel: rod ends, nuts, fittings.</summary>
    Steel = 9,
    /// <summary>Aluminium-bronze bushings, the warm metal in every lug bore.</summary>
    Bronze = 10,
    /// <summary>Zinc-chromate primer, the yellow-green of airframe fittings and inner structure.</summary>
    Primer = 11,
}

public static class Palette
{
    public const int CellsPerRow = 4;
    public const int CellPx = 16;
    public const int SizePx = CellsPerRow * CellPx;

    /// <summary>Base colour per cell, sRGB 0-255.</summary>
    public static readonly (byte R, byte G, byte B)[] Albedo =
    {
        (218, 220, 222), // wing paint: light grey-white
        (196, 200, 206), // control surface: a shade darker, so it reads as a separate piece
        (28, 28, 30),    // tyre rubber
        (150, 152, 156), // wheel hub
        (205, 208, 212), // chrome oleo rod
        (122, 126, 132), // strut paint
        (66, 68, 72),    // dark metal: forks, brackets, hinges
        (176, 170, 150), // foot pad: worn alloy
        (196, 176, 110), // chromate anodise
        (176, 178, 170), // cadmium-plated steel
        (184, 134, 82),  // aluminium bronze
        (150, 160, 80),  // zinc-chromate primer
    };

    /// <summary>KSA's AoRoughMetal packing: R = ambient occlusion, G = roughness, B = metalness.</summary>
    public static readonly (byte Ao, byte Rough, byte Metal)[] AoRoughMetal =
    {
        (255, 140, 0),
        (255, 150, 0),
        (255, 235, 0),
        (255, 110, 230),
        (255, 40, 255),
        (255, 120, 120),
        (255, 150, 200),
        (255, 170, 180),
        (255, 115, 60),
        (255, 75, 230),
        (255, 90, 240),
        (255, 165, 0),
    };

    /// <summary>A UV inside a cell, from local coordinates that run 0 to 1 across the piece.</summary>
    public static Vector2 Uv(Cell cell, float u, float v)
    {
        int c = (int)cell;
        float cu = c % CellsPerRow, cv = c / CellsPerRow;
        float fu = 0.15f + 0.7f * Math.Clamp(u, 0f, 1f);
        float fv = 0.15f + 0.7f * Math.Clamp(v, 0f, 1f);
        return new Vector2((cu + fu) / CellsPerRow, (cv + fv) / CellsPerRow);
    }

    /// <summary>The albedo and AoRoughMetal textures as PNG files.</summary>
    public static void WritePngs(string albedoPath, string ormPath)
    {
        WritePng(albedoPath, (cell) => Albedo[cell]);
        WritePng(ormPath, (cell) => AoRoughMetal[cell]);
    }

    private static void WritePng(string path, Func<int, (byte, byte, byte)> colour)
    {
        int rows = SizePx;
        var raw = new byte[rows * (1 + SizePx * 3)];
        int k = 0;
        for (int y = 0; y < rows; y++)
        {
            raw[k++] = 0; // filter: none
            for (int x = 0; x < SizePx; x++)
            {
                int cell = (y / CellPx) * CellsPerRow + x / CellPx;
                var (r, g, b) = cell < Albedo.Length ? colour(cell) : ((byte)255, (byte)0, (byte)255);
                raw[k++] = r;
                raw[k++] = g;
                raw[k++] = b;
            }
        }
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        WriteBe(ihdr, 0, SizePx);
        WriteBe(ihdr, 4, rows);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 2;  // colour type: RGB
        Chunk(fs, "IHDR", ihdr);
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw);
            Chunk(fs, "IDAT", ms.ToArray());
        }
        Chunk(fs, "IEND", Array.Empty<byte>());
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteBe(len, 0, data.Length);
        s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        Buffer.BlockCopy(data, 0, td, 4, data.Length);
        s.Write(td);
        var crc = new byte[4];
        WriteBe(crc, 0, (int)Crc(td));
        s.Write(crc);
    }

    private static void WriteBe(byte[] b, int at, int v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static uint Crc(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte d in data)
        {
            c ^= d;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFF;
    }
}
