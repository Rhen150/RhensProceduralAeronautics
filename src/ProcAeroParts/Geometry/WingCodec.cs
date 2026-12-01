namespace ProcAeroParts.Geometry;

/// <summary>
/// Packs a <see cref="WingPanelShape"/> into a part's Scale, the only per-part numbers a KSA craft
/// file keeps (SPEC 4, 4.1). As in the owner's Airships mod (WingShapeCodec): each axis stays within
/// 1% of 1, so the part renders at its true size, and an integer rides in the fraction in units of
/// 1e-12. The craft file writes doubles round-trip, so nothing is lost. 33 bits per axis, 99 in all.
///
/// Layout version 1 (2026-11-23, with the NACA four-digit camber): 97 bits used, 2 spare. A part at
/// Scale exactly 1 (never shaped) reads as the default shape; any shaped part carries a non-zero
/// version, so it never reads as 1.
/// </summary>
public static class WingCodec
{
    public const int Version = 1;
    private const double Unit = 1e-12;
    private const int BitsPerAxis = 33;

    /// <summary>One packed field: lowest value, step, and how many bits it takes.</summary>
    private readonly record struct Field(double Min, double Step, int Bits)
    {
        public ulong Max => (1UL << Bits) - 1;
        public ulong Pack(double v) => Math.Min(Max, (ulong)Math.Max(0.0, Math.Round((v - Min) / Step)));
        public double Unpack(ulong k) => Min + k * Step;
    }

    // SPEC 4.1's table. Steps are what a player can see: 2 cm on a 60 m span, half a degree.
    private static readonly Field
        FVersion = new(0, 1, 2),
        FSpan = new(WingPanelShape.MinSpan, 0.02, 12),
        FChord = new(WingPanelShape.MinChord, 0.02, 11),
        FTip = new(WingPanelShape.MinTipShare, 0.01, 7),
        FSweep = new(WingPanelShape.MinSweepDeg, 0.5, 8),
        FThick = new(WingPanelShape.MinThickness, 0.005, 6),
        FTwist = new(WingPanelShape.MinTwistDeg, 0.5, 6),
        FDihedral = new(WingPanelShape.MinDihedralDeg, 0.5, 7),
        FMirrored = new(0, 1, 1),
        FInner = new(0, 0.02, 6),
        FOuter = new(0, 0.02, 6),
        FShare = new(WingPanelShape.MinSurfaceShare, 0.01, 6),
        FDeflection = new(0, 2.5, 4),
        FRoles = new(0, 1, 8),
        FCamber = new(0, 0.01, 4),
        FCamberPos = new(WingPanelShape.MinCamberPos, 0.1, 3),
        // The airbrake's two bits (SurfaceRoles.Brake), on the end where a craft file from before has zeros, and
        // handed about with the roles byte as its bits 8 and 9. These are the last two of the 99.
        FBrake = new(0, 1, 2);

    /// <summary>
    /// Whether a number is in the band a shaped wing's Scale lives in: above 1 by more than nothing
    /// and by no more than 33 bits of 1e-12. The game's save writer rounds numbers to four decimals;
    /// the mod lets this band through in full (WingSaveHook).
    /// </summary>
    public static bool InBand(double v) => v > 1.0 && v < 1.0 + ((1UL << BitsPerAxis) + 1) * Unit;

    /// <summary>
    /// A Scale that went through the game's four-decimal rounding: every axis a whole number of
    /// ten-thousandths. A real shape lands on that by chance once in 1e24, so this is a wing whose
    /// shape a save without the mod's hook threw away.
    /// </summary>
    public static bool LooksRounded(double x, double y, double z)
    {
        static bool Coarse(double v) => Math.Abs(v * 1e4 - Math.Round(v * 1e4)) < 1e-6;
        return Coarse(x) && Coarse(y) && Coarse(z) && !(x == 1.0 && y == 1.0 && z == 1.0);
    }

    /// <summary>The bits used of the 99.</summary>
    public const int BitsUsed = 2 + 12 + 11 + 7 + 8 + 6 + 6 + 7 + 1 + 6 + 6 + 6 + 4 + 8 + 4 + 3 + 2;

    /// <summary>
    /// The shape as it will come back from a craft file: every value on its step. The editor shows
    /// and builds this, so what the player sees is what is saved.
    /// </summary>
    public static WingPanelShape Snap(WingPanelShape s, int roles = 0)
    {
        var (x, y, z) = Encode(s, roles);
        return Decode(x, y, z).Shape;
    }

    /// <param name="roles">What the surface answers and does, two bits an input (SurfaceRoles: pitch, roll, yaw, flap, airbrake); 0 is all automatic.</param>
    public static (double X, double Y, double Z) Encode(WingPanelShape shape, int roles = 0)
    {
        WingPanelShape s = shape.Clamped();
        UInt128 bits = 0;
        int at = 0;
        void Put(Field f, double v)
        {
            bits |= (UInt128)f.Pack(v) << at;
            at += f.Bits;
        }
        Put(FVersion, Version);
        Put(FSpan, s.Span);
        Put(FChord, s.RootChord);
        Put(FTip, s.TipShare);
        Put(FSweep, s.SweepDeg);
        Put(FThick, s.Thickness);
        Put(FTwist, s.TwistDeg);
        Put(FDihedral, s.DihedralDeg);
        Put(FMirrored, s.Mirrored ? 1 : 0);
        Put(FInner, s.SurfaceInner);
        Put(FOuter, s.SurfaceOuter);
        Put(FShare, s.SurfaceChordShare);
        Put(FDeflection, s.SurfaceMaxDeflectionDeg);
        Put(FRoles, roles & 0xFF);
        Put(FCamber, s.Camber);
        Put(FCamberPos, s.CamberPos);
        Put(FBrake, (roles >> 8) & 3);
        ulong mask = (1UL << BitsPerAxis) - 1;
        return (1.0 + (ulong)(bits & mask) * Unit,
                1.0 + (ulong)((bits >> BitsPerAxis) & mask) * Unit,
                1.0 + (ulong)((bits >> (2 * BitsPerAxis)) & mask) * Unit);
    }

    /// <summary>The shape a Scale carries, or the default for a part never shaped (Scale 1) or of a layout this build does not know.</summary>
    public static (WingPanelShape Shape, int Roles, bool Shaped) Decode(double x, double y, double z)
    {
        static UInt128 Axis(double v) => (UInt128)(ulong)Math.Max(0.0, Math.Round((v - 1.0) / Unit));
        // Rounded away by a save (see LooksRounded): the bits are noise, start again from the default.
        if (LooksRounded(x, y, z)) return (new WingPanelShape(), 0, false);
        UInt128 bits = Axis(x) | Axis(y) << BitsPerAxis | Axis(z) << (2 * BitsPerAxis);
        int at = 0;
        double Get(Field f)
        {
            ulong k = (ulong)(bits >> at) & f.Max;
            at += f.Bits;
            return f.Unpack(k);
        }
        if ((int)Get(FVersion) != Version) return (new WingPanelShape(), 0, false);
        var s = new WingPanelShape(
            Span: Get(FSpan), RootChord: Get(FChord), TipShare: Get(FTip), SweepDeg: Get(FSweep), Thickness: Get(FThick),
            TwistDeg: Get(FTwist), DihedralDeg: Get(FDihedral), Mirrored: Get(FMirrored) != 0.0,
            SurfaceInner: Get(FInner), SurfaceOuter: Get(FOuter), SurfaceChordShare: Get(FShare), SurfaceMaxDeflectionDeg: Get(FDeflection));
        int roles = (int)Get(FRoles);
        s = s with { Camber = Get(FCamber), CamberPos = Get(FCamberPos) };
        roles |= (int)Get(FBrake) << 8;
        return (s.Clamped(), roles, true);
    }
}
