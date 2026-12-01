using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// A complete retracting gear assembled from the detailed parts (owner, 2026-11-19: "can you
/// assemble it into all of the landing gear pieces?" - build the full gears). docs/parts/14_gear_assemblies.md.
///
/// Every style is the same linkage: a strut swinging about a trunnion pin (Y), held down by the part 6
/// drag brace (whose own solver gives the strut's swing for each knee angle), swung by a telescoping
/// retraction actuator. What swings is the style's: an oleo (part 4) with its torque links (part 5)
/// and twin nose wheels (part 2); the twist knuckle (part 11); a trailing-link leg (part 10) with twin
/// braked wheels (part 1); an oleo carrying a four-wheel bogie (part 8).
///
/// Frame: trunnion axis Y through the origin, Z up, gear down. The build folds toward +X; an
/// aft-folding style (twist, bogie) turns the whole gear half round about Z. Inches inside, metres out.
/// </summary>
public sealed record GearAssemblySpec(GearStyle Style = GearStyle.NoseForward, double Size = 1.0, double SwingDeg = 0, int Axles = 2,
    double TipDeg = 35, double SteerDeg = 0, BogieStow Stow = BogieStow.Tilt,
    double Load = 0, double StrokeIn = 0, double Pressure = 0, double WheelScale = 0, int NoseWheels = 2, bool NoseAft = false,
    bool CompactMounts = true)
{
    // CompactMounts: the drag brace's fitting and the actuator's anchor are placed by GearMounts (on the
    // flat mounting deck, inside the stowed gear's own box: docs/parts/20_compact_mounts.md); false keeps
    // the first layout (brace fitting along the brace's line, actuator anchor below and behind).
    // Stow: how a bogie gear packs its bogie (see BogieStow). Load (lb), StrokeIn (in), Pressure (psi)
    // and WheelScale override the oleo and wheel sizes that Size would give (0: from Size). NoseWheels:
    // 2 or 4 side by side on the oleo's axle. NoseAft: the nose gear folds aft instead of forward.
    // SteerDeg: nose-wheel steering each way (oleo nose gear only), 0 = none.
    // Axles: a bogie's axle count (2: four wheels, 3: six). TipDeg: how far the bogie tilts as the gear
    // retracts, set by its pitch trimmer.
    /// <summary>The swing: the style's own unless set.</summary>
    public double Swing => SwingDeg > 0 ? SwingDeg : Style switch
    {
        GearStyle.NoseForward => 100,
        GearStyle.TrailingLink => 95,
        _ => 90,
    };
}

/// <summary>How a bogie gear stows its bogie (owner, 2026-11-19: "is there a way to get the 6 wheel and
/// 4 wheel design to be more compact? the wheels stick out at 45 degrees").</summary>
public enum BogieStow
{
    /// <summary>Fold aft; the pitch trimmer tilts the bogie by TipDeg (767/777 truck positioning).</summary>
    Tilt,

    /// <summary>Fold aft; the rack-and-pinion turns the piston and bogie a quarter turn about the strut
    /// as it folds, so the bogie lies across the bay with its wheels flat (C-5 Galaxy style).</summary>
    Turn,

    /// <summary>Fold sideways (inboard), the bogie mounted across the fold so it stays level and its
    /// wheels lie flat; the bay runs across the airflow (747 / 767 / 777 style).</summary>
    Sideways,

    /// <summary>C-5 Galaxy: the three-arm bogie (TriBogie). The strut and bogie turn 90 degrees inboard,
    /// then the gear folds inboard and up while the bogie pitches about 85 degrees into line with the
    /// strut, its aft arms either side of it.</summary>
    C5,
}

public static class GearAssembly
{
    private const float K = HydraulicSpec.InchF;
    private static float Snap(float d) => MathF.Round(d * 16f) / 16f;
    private static Quaternion Heading(Vector3 from, Vector3 to) => Rot.AboutY(MathF.Atan2(-(to.Z - from.Z), to.X - from.X));

    /// <summary>A wheel on an axle: its name prefix, which side it faces (+1 = +Y), and its axle centre in the carrier's frame.</summary>
    public sealed record WheelAt(string Name, float Side, Vector3 Axle);

    public sealed record Layout(GearAssemblySpec S, float TrunZ, float StrutR, DragBraceSpec Brace, double Delta0, double Delta1,
        Structure.LugSize ActEye, Vector3 Lever, Vector2 LeverNeck, Vector3 ActFrame, float ActShort, float ActLong, bool ActExtendedDown,
        float ActBarrelR, float ActRodR, WheelSpec? Wheel, WheelSpec? WheelBase, float WheelK, IReadOnlyList<WheelAt> Wheels, Quaternion Flip, float TrunPin, float TrunHalf,
        OleoSpec? Oleo, OleoStrut.Layout? O, TwistSpec? Twist, TrailingLinkSpec? Trail, BogieSpec? Bogie, float ActClear = 0f, float LeverGap = 0f,
        TriBogie.Layout? Tri = null, Func<BraceChoice, DragBraceSpec>? MakeBrace = null, Func<double, double, (Vector3 Lever, Vector2 Neck)>? MakeLever = null,
        bool AnchorUp = false, string? MountNote = null, bool ActOnBrace = false, (BraceChoice? Brace, ActChoice? Act) Mounts = default);

    /// <summary>Half a turn about Z: each part's own frame faces the other way in the gear, so its torque links, shock or arm sit aft of the brace.</summary>
    private static readonly Quaternion StrutTurn = Rot.AboutZ(MathF.PI);

    /// <summary>From a part's own frame (trunnion at height trunZ) to the trunnion frame, at rest.</summary>
    private static Matrix4x4 StrutToTrunnion(float trunZ) => Matrix4x4.CreateTranslation(0f, 0f, -trunZ * K) * Matrix4x4.CreateFromQuaternion(StrutTurn);

    private static float CollarHalf(Structure.LugSize l, float gap)
    {
        float half = gap / 2f + l.Ear;
        return 1.1f * MathF.Max(l.R * 1.2f, half * 0.6f);
    }

    /// <summary>How far a hinge pin with its head, nut or end cap stands out from the middle of a clevis of gap g.</summary>
    private static float PinOuter(Structure.LugSize l, float gap)
    {
        var (before, after) = Hardware.Pin(new Piece { Name = "probe", Pool = Pool.Reference }, Vector3.Zero, Vector3.UnitY, gap + 2f * l.Ear, l.Pin, Vector3.UnitX);
        return gap / 2f + l.Ear + MathF.Max(before, after);
    }

    /// <summary>
    /// Where a wheel sits off its carrier's centre so everything on its inboard side (tyre bulge,
    /// brake, torque plate, measured off the built wheel) clears what is inboard of it (half width
    /// <paramref name="inner"/>). <paramref name="w"/> is the wheel at its real size, scaled by k.
    /// </summary>
    internal static (float Y, float AxleHalf) WheelOffset(WheelSpec w, float k, float inner, float axleD)
    {
        float reach = 0f;
        foreach (Piece p in AircraftWheel.Build(w).Where(p => p.Name != "Axle"))
            foreach (Vector3 v in p.Positions) reach = MathF.Max(reach, -v.Y / K);
        float y = inner + 0.4f + k * reach;
        var nut = Hardware.SizeFor(axleD);
        return (y, y + k * (float)w.HubWidth / 2f + 0.05f + 0.9f * nut.NutH);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<GearAssemblySpec, Lazy<Layout>> Plans = new();

    /// <summary>
    /// The gear's layout, worked out once per spec: the first layout (<see cref="PlanCore"/>), then, with
    /// <see cref="GearAssemblySpec.CompactMounts"/>, the drag brace and actuator re-placed by
    /// <see cref="GearMounts"/> so the folded gear is no bigger than its strut and wheels.
    /// </summary>
    public static Layout Plan(GearAssemblySpec s) =>
        Plans.GetOrAdd(s, k => new Lazy<Layout>(() => k.CompactMounts ? GearMounts.Compact(k) : PlanCore(k))).Value;

    /// <summary>The layout with the given brace and actuator (null: the first layout's own choice).</summary>
    internal static Layout PlanCore(GearAssemblySpec s, BraceChoice? bc = null, ActChoice? ac = null)
    {
        float k = (float)s.Size;
        double swing = s.Swing * Math.PI / 180;

        // ---- The strut: its trunnion height (own frame), radius where the brace clamps on, the band of
        // its length the brace's collar may use, its trunnion pin and the half span of its cross tube.
        OleoSpec? os = null;
        OleoStrut.Layout? og = null;
        TwistSpec? tw = null;
        TrailingLinkSpec? ts = null;
        BogieSpec? bsp = null;
        // A wheel is built at its real size (WheelBase) and its mesh scaled by WheelK: the brake and disc
        // are drawn with fixed offsets, so scaling the finished mesh keeps them where they belong.
        WheelSpec? wheel = null, wheelBase = null;
        TriBogie.Layout? tri = null;
        float wheelK = 1f;
        float trunZ, strutR, collarLo, collarHi, trunPin = 0f, trunHalf = 0f, topAbove, collarAt = 0.3f;
        switch (s.Style)
        {
            case GearStyle.TwistAft:
            {
                tw = new TwistSpec(4.0 * k, 24, s.Swing);
                var kg = TwistKnuckle.Plan(tw);
                float D = (float)tw.StrutDia;
                trunZ = 0f;
                strutR = kg.R;
                collarHi = -1.3f * D - 0.6f;
                collarLo = -kg.LegLen + (float)kg.Wheel.TyreOD / 2f + 1.0f;
                topAbove = 0f;
                // High on the leg: the stowed wheel lies flat out along the folded leg, so the brace's
                // airframe end has to stay well short of it.
                collarAt = 0.9f;
                break;
            }
            case GearStyle.TrailingLink:
            {
                ts = new TrailingLinkSpec(18 * k, Snap(1.25f * k));
                var tg = TrailingLink.Plan(ts);
                float z0 = 2.2f * tg.Pivot.R + 0.4f * tg.Pivot.R;
                trunZ = tg.ShockTop.Z + 1.0f * ts.L;
                strutR = tg.LegR;
                collarLo = tg.ShockTop.Z + CollarHalf(tg.Shock, tg.Shock.Gap) + 0.5f;
                trunPin = Snap(0.8f * tg.LegR);
                trunHalf = 2.5f * tg.LegR;
                collarHi = trunZ - 0.93f * tg.LegR - 0.4f;
                topAbove = 1.1f * tg.LegR;
                ts = ts with { LegLength = trunZ + topAbove - z0 };
                break;
            }
            default:
            {
                bool bogie = s.Style == GearStyle.BogieAft;
                os = bogie ? new OleoSpec(40000 * k * k, 16 * k, 1800) : new OleoSpec(9000 * k * k, 10 * k, 1500);
                if (s.Load > 0) os = new OleoSpec(s.Load, s.StrokeIn > 0 ? s.StrokeIn : os.Stroke, s.Pressure > 0 ? s.Pressure : os.StaticPressure);
                og = OleoStrut.Plan(os);
                trunZ = OleoStrut.TrunnionZ(og);
                strutR = og.CylR;
                collarLo = CollarHalf(og.L.Base, og.L.CollarGap) + (s.SteerDeg > 0 || TurnsBogie(s) || IsC5(s) ? 1.6f : 0f);
                collarHi = trunZ - 0.94f * og.CylR - 0.4f;
                trunPin = og.Trunnion.Pin;
                trunHalf = OleoStrut.TrunnionHalf(og);
                topAbove = 1.1f * og.CylR;
                break;
            }
        }

        // ---- Drag brace: its collar low in the free band, its arms the shortest that reach the swing
        // with the knee folded no more than 155 degrees, the knee breaking to whichever side keeps it
        // further from the strut.
        float pin = Snap(MathF.Max(0.375f, 0.32f * strutR)), knee = Snap(MathF.Max(0.3125f, 0.85f * pin));
        DragBraceSpec Brace(float drop, double sum, double angle, bool back = false, double split = 0.52, bool up = false) =>
            new(split * sum, (1 - split) * sum, pin, knee, pin, 0, Structure.Section.IBeam, 3, 100, angle, strutR, drop, back, up);
        var zone0 = DragBrace.CollarZone(Brace(10f, 20, 55));
        float avail = collarHi - collarLo - 2f * zone0.Half - 1.0f;
        if (avail < 0f) throw new InvalidOperationException($"{s.Style}: no room on the strut for the brace collar");
        float DropAt(double at) => trunZ - (collarLo + zone0.Half + 0.5f + (float)at * avail);
        DragBraceSpec Make(BraceChoice c) => Brace(DropAt(c.CollarAt), c.Sum, c.Angle, c.Back, c.Split, c.FitUp);
        float drop = DropAt(collarAt);
        DragBraceSpec? bs = null;
        double d1 = double.NaN;
        if (bc != null)
        {
            bs = Make(bc);
            d1 = DragBrace.DeviationForSwing(bs, swing);
        }
        // The shortest brace whose airframe fitting the stowed strut passes clear of; failing that,
        // the one that gives the most room.
        // (Not on the twist knuckle: its brace sits high on the leg, and the stowed wheel, not the
        // strut, is what comes near the fitting; the shortest brace keeps furthest from it.)
        float need = s.Style == GearStyle.TwistAft ? float.MinValue : strutR + 3.5f * pin + 1.5f + (s.SteerDeg > 0 ? 4f * strutR : 0f);
        float bestRoom = bc != null ? float.MaxValue : float.MinValue;
        if (bc == null)
        foreach (double sum in new[] { 1.2, 1.35, 1.5, 1.7, 1.9, 2.2, 2.6, 3.0 })
        {
            foreach (double ang in new[] { 55.0, 50, 45, 40, 35, 30 })
            {
                var b = Brace(drop, sum * drop, ang);
                double d = DragBrace.DeviationForSwing(b, swing);
                if (double.IsNaN(d) || d > 155) continue;
                var back = b with { FoldBack = true };
                var pick = KneeClearance(back, d, drop) > KneeClearance(b, d, drop) ? back : b;
                double dp = DragBrace.DeviationForSwing(pick, swing);
                float room = FittingClearance(pick, dp, topAbove, trunZ - collarLo + 6f);
                if (room >= need) { bs = pick; d1 = dp; bestRoom = float.MaxValue; break; }
                if (room > bestRoom) { bestRoom = room; bs = pick; d1 = dp; }
            }
            if (bestRoom == float.MaxValue) break;
        }
        if (bs == null || double.IsNaN(d1)) throw new InvalidOperationException($"no drag brace reaches a {s.Swing} degree swing");
        bs = bs with { FoldDeg = Math.Ceiling(d1 + 4) };
        var zone = DragBrace.CollarZone(bs);

        // ---- Wheels.
        var wheels = new List<WheelAt>();
        switch (s.Style)
        {
            case GearStyle.NoseForward:
            {
                wheelBase = WheelSpec.Nose500x5;
                wheelK = s.WheelScale > 0 ? (float)s.WheelScale : 1.6f * MathF.Sqrt(k);
                wheel = wheelBase.Scaled(wheelK) with { AxleDia = og!.AxleD };
                float inner = MathF.Max(OleoStrut.BossHalf(og), PinOuter(og.L.Base, og.L.CollarGap));
                if (s.SteerDeg > 0)
                {
                    // The tyres rise past the ends of the steering rack's housing.
                    var st = OleoStrut.SteerPlan(OleoStrut.Plan(os! with { SteerDeg = s.SteerDeg }));
                    inner = MathF.Max(inner, st.HousingHalf + 0.5f);
                }
                var (y, axleHalf) = WheelOffset(wheelBase, wheelK, inner, og.AxleD);
                // Four wheels: a second pair outside the first, a tyre width and an inch further out.
                float y2 = y + wheelK * (float)wheelBase.SectionWidth + 1.0f;
                if (s.NoseWheels == 4) axleHalf += y2 - y;
                os = os! with
                {
                    ValveDeg = 90, SteerDeg = s.SteerDeg, AxleHalf = axleHalf, KeepOutZ = trunZ + zone.Z, KeepOutHalf = zone.Half, KeepOutWall = zone.Wall,
                };
                og = OleoStrut.Plan(os);
                wheels.Add(new WheelAt("WheelL", -1f, new Vector3(0f, -y, og.AxleZLocal)));
                wheels.Add(new WheelAt("WheelR", 1f, new Vector3(0f, y, og.AxleZLocal)));
                if (s.NoseWheels == 4)
                {
                    wheels.Add(new WheelAt("WheelL2", -1f, new Vector3(0f, -y2, og.AxleZLocal)));
                    wheels.Add(new WheelAt("WheelR2", 1f, new Vector3(0f, y2, og.AxleZLocal)));
                }
                break;
            }
            case GearStyle.TrailingLink:
            {
                var tg = TrailingLink.Plan(ts!);
                wheelBase = new WheelSpec();
                wheelK = k;
                wheel = wheelBase.Scaled(wheelK) with { AxleDia = ts!.Axle };
                var (y, axleHalf) = WheelOffset(wheelBase, wheelK, tg.AxleBossW / 2f, ts.Axle);
                ts = ts with { AxleHalf = axleHalf };
                wheels.Add(new WheelAt("WheelL", -1f, new Vector3(ts.L, -y, 0f)));
                wheels.Add(new WheelAt("WheelR", 1f, new Vector3(ts.L, y, 0f)));
                break;
            }
            case GearStyle.BogieAft when IsC5(s):
            {
                wheelBase = new WheelSpec();
                wheelK = s.WheelScale > 0 ? (float)s.WheelScale : 2.8f * k;
                wheel = wheelBase.Scaled(wheelK);
                // The aft arms and wheels rise beside the strut as the bogie pitches: clear the
                // cylinder's collars, the torque links and the turning unit's rack housing.
                var st = OleoStrut.SteerPlan(OleoStrut.Plan(os! with { SteerDeg = 90 }));
                float clutter = MathF.Max(MathF.Max(og!.CylR + zone.Wall + 0.5f, PinOuter(og.L.Base, og.L.CollarGap)), st.HousingHalf + 0.5f);
                tri = TriBogie.Plan(new TriBogieSpec(wheelK, Snap(0.45f * og.S.PistonD), og.PisR, clutter));
                float linkHalf = CollarHalf(og.L.Base, og.L.CollarGap);
                os = os with
                {
                    ValveDeg = 90, BogieMount = true, SteerDeg = 90, PistonDrop = tri.TopPin.Z + CollarHalf(tri.Eye, tri.Eye.Gap) + linkHalf + 1.0f,
                    ForkTop = tri.ForkTop + 0.4f * tri.Pitch.R, KeepOutZ = trunZ + zone.Z, KeepOutHalf = zone.Half, KeepOutWall = zone.Wall,
                };
                og = OleoStrut.Plan(os);
                wheels.AddRange(TriBogie.Wheels(tri));
                break;
            }
            case GearStyle.BogieAft:
            {
                wheelBase = new WheelSpec();
                wheelK = 1.8f * k;
                var w0 = wheelBase.Scaled(wheelK);
                float axleD = Snap((float)w0.AxleDia);
                wheel = w0 with { AxleDia = axleD };
                float S = 1.15f * (float)w0.TyreOD;
                float pivot = Snap(0.45f * og!.S.PistonD);
                // Two axles 1.15 tyre diameters apart, or three each that far from the next.
                if (s.Axles == 3) S = 1.1f * (float)w0.TyreOD;
                var probe = BogieBeam.Plan(new BogieSpec(S, s.Axles, pivot, axleD, PitchDeg: 10, PistonRadius: og.PisR, TipDeg: TipOf(s)));
                // The wheels sit fore and aft of the strut, so on two axles only the beam's own sleeves are
                // inboard of them: the track (and the axles) stay short. A middle axle sits under the pivot,
                // and its tyres rise beside the pivot pin's ends, the fork and the trimmer's collar.
                float inner = probe.SleeveW / 2f;
                if (s.Axles == 3)
                    inner = MathF.Max(inner, MathF.Max(PinOuter(probe.Pivot, probe.Pivot.GapFor(probe.PivotW)),
                        og.PisR + Structure.CollarWall(probe.Trim) + 0.3f));
                var (y, axleHalf) = WheelOffset(wheelBase, wheelK, inner, axleD);
                float trimHalf = CollarHalf(probe.Trim, probe.Trim.Gap), linkHalf = CollarHalf(og.L.Base, og.L.CollarGap);
                float forkTop = probe.ForkTop + 0.4f * probe.Pivot.R;
                bsp = new BogieSpec(S, s.Axles, pivot, axleD, axleHalf / 0.6, 10, og.PisR, probe.TrimTop.Z + trimHalf + 0.5f - forkTop, TipOf(s));
                os = os! with
                {
                    ValveDeg = 90, BogieMount = true, SteerDeg = TurnsBogie(s) ? 90 : 0, PistonDrop = probe.TrimTop.Z + trimHalf + linkHalf + 1.0f, ForkTop = forkTop,
                    KeepOutZ = trunZ + zone.Z, KeepOutHalf = zone.Half, KeepOutWall = zone.Wall,
                };
                og = OleoStrut.Plan(os);
                int i = 1;
                float beamZ = BogieBeam.Plan(bsp).BeamZ;
                foreach (float ax in bsp.AxleX)
                {
                    wheels.Add(new WheelAt($"Wheel{i}L", -1f, new Vector3(ax, -y, beamZ)));
                    wheels.Add(new WheelAt($"Wheel{i}R", 1f, new Vector3(ax, y, beamZ)));
                    i++;
                }
                break;
            }
        }

        // ---- Retraction actuator, on the side away from the brace (aft of the trunnion in this frame).
        // On an oleo or a leg: a lever above the trunnion, clear of the strut's top. On the twist
        // knuckle: a lug on the back of the housing's bearing ring (its top holds the bevel gears).
        var eye = Structure.Lug(Snap(MathF.Max(0.375f, 0.24f * strutR)));
        // The lever: on the twist knuckle a lug on the housing's ring. Elsewhere (down = 0) above the
        // trunnion, leaning by the given angle from straight up (negative: away from the brace), necked
        // into the strut's top; or (down > 0) a lug on the strut's side below the trunnion, that far down
        // the strut's free band, on the brace's side (lean >= 0) or the other, necked into the strut.
        Func<double, double, (Vector3, Vector2)>? makeLever = null;
        if (s.Style != GearStyle.TwistAft)
        {
            float leverUp = topAbove + 2.2f * eye.R + 0.6f, bandTop = collarHi - trunZ - 1.2f * eye.R, band = collarHi - collarLo - 2.4f * eye.R;
            makeLever = (deg, down) =>
            {
                if (down > 0)
                {
                    float side = deg >= 0 ? 1f : -1f, z = bandTop - (float)down * band;
                    return (new Vector3(side * (strutR + 1.3f * eye.R), 0f, z), new Vector2(side * 0.6f * strutR, z));
                }
                float lean = (float)(deg * Math.PI / 180), ra = leverUp / MathF.Cos(lean);
                return (new Vector3(ra * MathF.Sin(lean), 0f, ra * MathF.Cos(lean)), Vector2.Zero);
            };
        }
        Vector3 lever;
        Vector2 neckTo;
        if (ac != null) (lever, neckTo) = (ac.Lever, ac.Neck);
        else if (s.Style == GearStyle.TwistAft)
        {
            float D = (float)tw!.StrutDia, ringR = strutR + 0.18f * D;
            lever = new Vector3(-(ringR + 1.3f * eye.R), 0f, -0.6f * D);
            neckTo = new Vector2(-0.8f * ringR, lever.Z);
        }
        else (lever, neckTo) = makeLever!(-40, 0);
        Vector3 c0 = lever, c1 = Vector3.Transform(lever, StrutQ(bs, d1));
        float chord = Vector3.Distance(c0, c1), stroke = 0.8f * chord;
        float lShort = 2.2f * stroke + 4f * eye.R + 0.6f, lLong = lShort + stroke;
        (Vector3 P, bool Ext, float Score)? best = null;
        if (ac != null)
        {
            (lShort, lLong) = (ac.Short, ac.Long);
            best = (ac.Anchor, ac.ExtDown, 0f);
        }
        else
        foreach (bool extDown in new[] { true, false })
        {
            float l0 = extDown ? lLong : lShort, l1 = extDown ? lShort : lLong;
            foreach (Vector3 p in Circles(c0, l0, c1, l1))
            {
                bool ok = true;
                for (int i = 0; i <= 24 && ok; i++)
                {
                    double d = -bs.OverCentreDeg + (d1 + bs.OverCentreDeg) * i / 24.0;
                    Quaternion qd = StrutQ(bs, d);
                    Vector3 lv = Vector3.Transform(lever, qd), nk = Vector3.Transform(new Vector3(neckTo.X, 0f, neckTo.Y), qd) - lv;
                    float len = Vector3.Distance(p, lv);
                    // ...and never folds back over the lever's own neck.
                    ok = len > lShort - 0.05f && len < lLong + 0.05f && Vector3.Dot(Vector3.Normalize(p - lv), Vector3.Normalize(nk)) < 0.34f;
                }
                // On the twist knuckle the anchor stays low, below the bevel gears; elsewhere it is the
                // one whose actuator keeps furthest from the strut over the swing.
                float score = s.Style == GearStyle.TwistAft ? -p.Z : StrutClearance(p, lever, bs, d1, topAbove, eye.R);
                if (ok && p.X < lever.X && (best == null || score > best.Value.Score)) best = (p, extDown, score);
            }
        }
        if (best == null) throw new InvalidOperationException("no actuator anchor keeps the actuator within its stroke");
        float barrelR = BarrelR(eye, lShort);

        // Aft-folding styles turn half round; a sideways bogie a quarter, so its fold runs inboard (+Y).
        Quaternion flip = s.Style == GearStyle.BogieAft && s.Stow is BogieStow.Sideways or BogieStow.C5 ? Rot.AboutZ(MathF.PI / 2f)
            : s.Style is GearStyle.TwistAft or GearStyle.BogieAft || (s.Style == GearStyle.NoseForward && s.NoseAft) ? Rot.AboutZ(MathF.PI) : Quaternion.Identity;
        return new Layout(s, trunZ, strutR, bs, -bs.OverCentreDeg, d1, eye, lever, neckTo, best.Value.P, lShort, lLong, best.Value.Ext,
            barrelR, 0.5f * barrelR, wheel, wheelBase, wheelK, wheels, flip, trunPin, trunHalf, os, og, tw, ts, bsp,
            StrutClearance(best.Value.P, lever, bs, d1, topAbove, eye.R),
            // The lever's ears stand wide enough for the actuator's rod to pass between them (a
            // spacer on the pin centres the eye): the rod is wider than a plain clevis gap.
            MathF.Max(eye.Gap, 2f * 0.5f * barrelR + 0.25f), tri, Make, makeLever, ac?.AnchorUp ?? false, null, ac?.OnBrace ?? false);
    }

    /// <summary>The actuator barrel's radius for its closed length.</summary>
    internal static float BarrelR(Structure.LugSize eye, float lShort) => MathF.Max(1.15f * eye.R, 0.07f * lShort);

    /// <summary>The strut's turn at retraction f (the brace's knee driven over its fold).</summary>
    internal static Quaternion StrutAt(Layout g, double f) => StrutQ(g.Brace, g.Delta0 + (g.Delta1 - g.Delta0) * FoldOf(g.S, f));

    /// <summary>
    /// Which way the actuator anchor's neck runs from its pin to its mounting plate (X-Z): straight up
    /// to the deck (compact mounts), or away from the actuator's mid-stroke line (the first layout).
    /// </summary>
    internal static Vector2 AnchorAway(Layout g)
    {
        if (g.AnchorUp) return Vector2.UnitY;
        var pf = new Vector2(g.ActFrame.X, g.ActFrame.Z);
        var (mid, _) = LeverAt(g, (g.Delta0 + g.Delta1) / 2);
        return Vector2.Normalize(pf - new Vector2(mid.X, mid.Z));
    }

    /// <summary>
    /// The actuator's lever pin (plan frame, inches) and its lug's turn at knee deviation <paramref name="delta"/>:
    /// on the strut, it swings with the strut; on the brace (<see cref="Layout.ActOnBrace"/>), with the upper arm.
    /// </summary>
    internal static (Vector3 Pin, Quaternion Turn) LeverAt(Layout g, double delta)
    {
        if (!g.ActOnBrace)
        {
            var q = StrutQ(g.Brace, delta);
            return (Vector3.Transform(g.Lever, q), q);
        }
        var up = DragBrace.Pose(g.Brace, delta)["UpperArm"];
        return (up.Position / K + Vector3.Transform(g.Lever, up.Rotation), up.Rotation);
    }

    private static bool IsC5(GearAssemblySpec s) => s.Style == GearStyle.BogieAft && s.Stow == BogieStow.C5;

    /// <summary>The C-5's sequence: the bogie turns first (the first quarter of the motion), then the gear folds.</summary>
    internal static double FoldOf(GearAssemblySpec s, double f) => IsC5(s) ? Math.Clamp((f - 0.25) / 0.75, 0, 1) : f;

    private static bool TurnsBogie(GearAssemblySpec s) => s.Style == GearStyle.BogieAft && s.Stow == BogieStow.Turn;
    private static double TipOf(GearAssemblySpec s) => s.Stow == BogieStow.Tilt ? s.TipDeg : 0;

    /// <summary>The bogie's turn about the strut at retraction f: a quarter turn over the first 60% (Turn), always a quarter (Sideways), none (Tilt).</summary>
    private static double BogieTurnDeg(GearAssemblySpec s, double f)
    {
        double t = Math.Clamp(f / 0.6, 0, 1);
        return s.Stow switch { BogieStow.Turn => 90 * t * t * (3 - 2 * t), BogieStow.Sideways => 90, _ => 0 };
    }

    /// <summary>The knee's least distance from the strut's axis (from the trunnion down 1.6 x the collar drop) over the fold.</summary>
    private static float KneeClearance(DragBraceSpec s, double d1, float drop)
    {
        float least = float.MaxValue;
        for (int i = 0; i <= 30; i++)
        {
            double d = -s.OverCentreDeg + (d1 + s.OverCentreDeg) * i / 30.0;
            var p = DragBrace.Pose(s, d);
            Vector3 knee = p["KneePin"].Position / K, axis = Vector3.Transform(-Vector3.UnitZ, p["Strut"].Rotation);
            float t = Math.Clamp(Vector3.Dot(knee, axis), 0f, 1.6f * drop);
            least = MathF.Min(least, Vector3.Distance(knee, axis * t));
        }
        return least;
    }

    /// <summary>The least distance, over the swing, between the actuator (short of the lever's eye) and the strut's axis above its collar band.</summary>
    private static float StrutClearance(Vector3 p, Vector3 lever, DragBraceSpec s, double d1, float top, float eyeR)
    {
        float least = float.MaxValue;
        for (int i = 0; i <= 16; i++)
        {
            Quaternion q = StrutQ(s, -s.OverCentreDeg + (d1 + s.OverCentreDeg) * i / 16.0);
            Vector3 l = Vector3.Transform(lever, q), axis = Vector3.Transform(-Vector3.UnitZ, q);
            Vector3 end = l + Vector3.Normalize(p - l) * 2.5f * eyeR;
            Vector3 a0 = axis * -top, a1 = axis * 12f;
            for (int k = 0; k <= 10; k++)
            {
                Vector3 x = Vector3.Lerp(p, end, k / 10f);
                float t = Math.Clamp(Vector3.Dot(x - a0, a1 - a0) / (a1 - a0).LengthSquared(), 0f, 1f);
                least = MathF.Min(least, Vector3.Distance(x, a0 + (a1 - a0) * t));
            }
        }
        return least;
    }

    /// <summary>How far the brace's airframe end is from the strut's axis (from its top to its foot) when stowed.</summary>
    private static float FittingClearance(DragBraceSpec s, double d1, float top, float foot)
    {
        Vector3 a = DragBrace.Plan(s).A, axis = Vector3.Transform(-Vector3.UnitZ, StrutQ(s, d1));
        float t = Math.Clamp(Vector3.Dot(a, axis), -top, foot);
        return Vector3.Distance(a, axis * t);
    }

    /// <summary>The strut's turn at knee deviation d (the drag brace part's own solve).</summary>
    private static Quaternion StrutQ(DragBraceSpec s, double d) => DragBrace.Pose(s, d)["Strut"].Rotation;

    /// <summary>The points (in X-Z) at distance r0 from a and r1 from b.</summary>
    private static IEnumerable<Vector3> Circles(Vector3 a, float r0, Vector3 b, float r1)
    {
        Vector3 ab = b - a;
        float d = ab.Length();
        if (d < 1e-6f || d > r0 + r1 || d < MathF.Abs(r0 - r1)) yield break;
        float x = (r0 * r0 - r1 * r1 + d * d) / (2f * d), h = MathF.Sqrt(MathF.Max(0f, r0 * r0 - x * x));
        Vector3 u = ab / d, n = new(-u.Z, 0f, u.X);
        yield return a + u * x + n * h;
        yield return a + u * x - n * h;
    }

    /// <summary>Builds in the trunnion frame, then carries the mesh into a part's own frame and adds it to <paramref name="into"/>.</summary>
    private static void AddInTrunnionFrame(Piece into, float trunZ, Action<Piece> build)
    {
        var tmp = new Piece { Name = "tmp", Pool = Pool.Reference };
        build(tmp);
        Matrix4x4.Invert(StrutToTrunnion(trunZ), out var toPart);
        tmp.Transform(toPart);
        into.Append(tmp);
    }

    public static List<Piece> Build(GearAssemblySpec s) => BuildFrom(Plan(s), true);

    /// <summary>
    /// The gear's pieces for layout <paramref name="g"/>. Without <paramref name="linkage"/>: the strut, wheels
    /// and trunnion blocks only, no drag brace, actuator, lever or anchor (GearMounts fits those round it).
    /// </summary>
    internal static List<Piece> BuildFrom(Layout g, bool linkage)
    {
        var s = g.S;
        var parts = new List<Piece>();
        Piece main;

        // ---- The strut and what hangs on it.
        switch (s.Style)
        {
            case GearStyle.TwistAft:
            {
                parts.AddRange(TwistKnuckle.Build(g.Twist!));
                main = parts.First(p => p.Name == "KnuckleHousing");
                // The brace clamps on a collar that swings with the housing but does not twist with the leg.
                if (linkage)
                {
                    var collar = new Piece { Name = "BraceCollar", Pool = Pool.Reference };
                    DragBrace.StrutClevis(collar, g.Brace);
                    parts.Add(collar);
                }
                break;
            }
            case GearStyle.TrailingLink:
            {
                parts.AddRange(TrailingLink.Build(g.Trail!));
                main = parts.First(p => p.Name == "TrailLeg");
                // Trunnion cross tube and chrome pin stubs on top of the leg.
                var tl = Structure.Lug(g.TrunPin);
                Structure.Plate(main, new Vector2(0f, g.TrunZ), tl, -g.TrunHalf, g.TrunHalf, Array.Empty<Vector2>(), Cell.StrutPaint, 0.93f * g.StrutR, g.TrunPin);
                Hardware.TurnedSmooth(main, new Vector3(0f, -g.TrunHalf - 0.9f * g.TrunPin, g.TrunZ), Vector3.UnitY, Cell.Chrome, 32,
                    (0f, 0f), (g.TrunPin / 2f, 0.001f), (g.TrunPin / 2f, 2f * g.TrunHalf + 1.8f * g.TrunPin), (0f, 2f * g.TrunHalf + 1.8f * g.TrunPin + 0.001f));
                if (linkage) AddInTrunnionFrame(main, g.TrunZ, p => DragBrace.StrutClevis(p, g.Brace));
                break;
            }
            default:
            {
                var oleo = OleoStrut.Build(g.Oleo!);
                parts.AddRange(oleo);
                main = oleo.First(p => p.Name == "OleoCylinder");
                if (linkage) AddInTrunnionFrame(main, g.TrunZ, p => DragBrace.StrutClevis(p, g.Brace));
                if (g.Tri != null)
                {
                    // The C-5 bogie: its fork and positioner collar on the piston, mounted a quarter turn
                    // round (the bogie fore and aft with the gear down; the turn takes it athwart to fold).
                    var pis = oleo.First(p => p.Name == "OleoPiston");
                    var end = new Piece { Name = "tmp", Pool = Pool.Reference };
                    TriBogie.PistonEnd(end, g.Tri, 0f);
                    end.Transform(Matrix4x4.CreateRotationZ(MathF.PI / 2f) * Matrix4x4.CreateTranslation(0f, 0f, g.O!.AxleZLocal * K));
                    pis.Append(end);
                    parts.AddRange(TriBogie.Build(g.Tri));
                }
                if (g.Bogie != null)
                {
                    // The bogie's fork and trimmer collar continue the oleo's piston; its pivot is the piston's "axle".
                    var bogie = BogieBeam.Build(g.Bogie);
                    var pis = oleo.First(p => p.Name == "OleoPiston");
                    var fork = bogie.First(p => p.Name == "BogiePiston");
                    // Mounted across the fold for a sideways gear: the fork turned a quarter about the strut.
                    if (s.Stow == BogieStow.Sideways) fork.Transform(Matrix4x4.CreateRotationZ(MathF.PI / 2f));
                    fork.Translate(new Vector3(0f, 0f, g.O!.AxleZLocal * K));
                    pis.Append(fork);
                    parts.AddRange(bogie.Where(p => p.Name != "BogiePiston"));
                }
                break;
            }
        }

        // ---- Actuator lever: clevis ears on the strut, necked into it (built in the trunnion frame), or
        // on the drag brace's upper arm (in the arm's own frame).
        if (linkage && !g.ActOnBrace) AddInTrunnionFrame(main, g.TrunZ, p => BuildLever(p, g));

        // ---- Drag brace (without its stand-in strut).
        if (linkage)
        {
            var brace = DragBrace.Build(g.Brace).Where(p => p.Name != "Strut").ToList();
            if (g.ActOnBrace) BuildLever(brace.First(p => p.Name == "UpperArm"), g);
            parts.AddRange(brace);
        }

        // ---- Airframe: pillow blocks round the trunnion's pin stubs (the twist knuckle has its own), the actuator's anchor.
        var air = new Piece { Name = "Airframe", Pool = Pool.Reference };
        float top = 1.0f;
        if (g.TrunPin > 0f)
        {
            float pinR = g.TrunPin / 2f, yi = g.TrunHalf + 0.15f, yo = yi + 0.7f * g.TrunPin;
            var block = Structure.Lug(g.TrunPin) with { Hole = g.TrunPin + 0.02f, R = 1.8f * pinR + 0.3f };
            top = block.R + 0.8f * pinR + 0.5f;
            foreach (float sy in new[] { -1f, 1f })
            {
                Structure.Plate(air, Vector2.Zero, block, MathF.Min(sy * yi, sy * yo), MathF.Max(sy * yi, sy * yo),
                    new[] { new Vector2(-1.35f * block.R, top), new Vector2(1.35f * block.R, top) }, Cell.Primer);
                Prims.Box(air, new Vector3(0f, sy * (yi + yo) / 2f, top + 0.15f) * K, new Vector3(1.6f * block.R, (yo - yi) / 2f + 0.4f, 0.15f) * K, Quaternion.Identity, Cell.Primer);
                // Base bolts up through the plate's overhang; a keeper bolt on the block's outer face
                // holding the trunnion pin's end cap.
                var bb = Hardware.Nearest(MathF.Max(0.25f, 0.15f * g.TrunPin));
                foreach (float ey in new[] { -1f, 1f })
                    foreach (float ex in new[] { -1f, 1f })
                        BakeDetail.FaceBolt(air, new Vector3(ex * 0.95f * block.R, sy * (yi + yo) / 2f + ey * ((yo - yi) / 2f + 0.2f), top), -Vector3.UnitZ, bb);
                BakeDetail.FaceBolt(air, new Vector3(0f, sy * yo, pinR + 0.5f * (block.R - pinR)), Vector3.UnitY * sy, bb);
            }
        }
        parts.Add(air);
        if (!linkage) return AddWheels(g, parts);
        BuildAnchor(air, g);

        // ---- Retraction actuator and its two pins.
        var barrel = new Piece { Name = "ActuatorBarrel", Pool = Pool.Reference };
        var rod = new Piece { Name = "ActuatorRod", Pool = Pool.Reference };
        Structure.Telescope(barrel, rod, g.ActEye, g.ActShort, g.ActBarrelR, g.ActRodR, Cell.Anodize, valve: true);
        parts.Add(barrel);
        parts.Add(rod);
        foreach (string n in new[] { "ActuatorStrutPin", "ActuatorFramePin" })
        {
            var p = new Piece { Name = n, Pool = Pool.Reference };
            float o = (n == "ActuatorStrutPin" ? g.LeverGap : g.ActEye.Gap) / 2f + g.ActEye.Ear;
            Hardware.Pin(p, new Vector3(0f, -o, 0f), Vector3.UnitY, 2f * o, g.ActEye.Pin, -Vector3.UnitX, 1.2f * g.ActEye.R);
            parts.Add(p);
        }
        return AddWheels(g, parts);
    }

    /// <summary>The actuator's lever on the strut: clevis ears necked into it (trunnion frame).</summary>
    internal static void BuildLever(Piece p, Layout g)
    {
        var lv = new Vector2(g.Lever.X, g.Lever.Z);
        var to = g.LeverNeck - lv;
        float sink = g.ActOnBrace ? 0f : 0.3f * g.StrutR;
        Structure.ClevisEars(p, lv, g.ActEye, g.LeverGap, Structure.Neck(Vector2.Normalize(to), to.Length() - sink, 0.9f * g.ActEye.R), Cell.StrutPaint);
    }

    /// <summary>The actuator's anchor: clevis ears on a neck running (AnchorAway) into a bolted mounting plate.</summary>
    internal static void BuildAnchor(Piece air, Layout g)
    {
        // The anchor's neck runs up to the deck, or away from the actuator (the mid-stroke line), into a mounting plate.
        var pf = new Vector2(g.ActFrame.X, g.ActFrame.Z);
        var away = AnchorAway(g);
        float neckLen = AnchorNeck(g), half = g.ActEye.Gap / 2f + g.ActEye.Ear;
        Structure.ClevisEars(air, pf, g.ActEye, g.ActEye.Gap, Structure.Neck(away, neckLen, 0.9f * g.ActEye.R), Cell.Primer);
        var plate = pf + away * (neckLen + 0.15f);
        Prims.Box(air, new Vector3(plate.X, 0f, plate.Y) * K, new Vector3(0.15f, half + 0.3f, 1.6f * g.ActEye.R) * K,
            Rot.AboutY(MathF.Atan2(-away.Y, away.X)), Cell.Primer);
        // Four bolts through the mounting plate, heads on the actuator's side.
        var pb = Hardware.Nearest(MathF.Max(0.25f, 0.4f * g.ActEye.Pin));
        var across = new Vector2(-away.Y, away.X);
        foreach (float ey in new[] { -1f, 1f })
            foreach (float ex in new[] { -1f, 1f })
            {
                var q = plate - away * 0.15f + across * (ex * 1.15f * g.ActEye.R);
                BakeDetail.FaceBolt(air, new Vector3(q.X, ey * (half + 0.12f), q.Y), new Vector3(-away.X, 0f, -away.Y), pb);
            }
    }

    private static List<Piece> AddWheels(Layout g, List<Piece> parts)
    {
        // ---- Wheels on their axles (the axle is the carrier's own).
        if (g.WheelBase != null)
            foreach (var w in g.Wheels)
                foreach (Piece src in AircraftWheel.Build(g.WheelBase).Where(p => p.Name != "Axle"))
                {
                    src.Transform(Matrix4x4.CreateScale(g.WheelK));
                    for (int i = 0; i < src.VertexCount; i++) src.Uv2[i] *= g.WheelK;
                    var named = new Piece { Name = $"{w.Name}.{src.Name}", Pool = src.Pool };
                    named.Append(src);
                    parts.Add(named);
                }
        return parts;
    }

    /// <summary>
    /// The gear's pose: <paramref name="retract"/> 0 (down and locked) to 1 (stowed);
    /// <paramref name="compression"/> 0 to 1 of the shock's stroke (only while the gear is down);
    /// <paramref name="spin"/> the wheels' turn, radians.
    /// </summary>
    /// <summary>
    /// The actuator anchor's neck (inches), from its pin to its mounting plate: long enough that the plate
    /// sits beyond the barrel's swing round the pin (the barrel's radius and a margin past the eye), so the
    /// pod's frame can reach the plate (docs/parts/18_pod_frame.md); never shorter than 2.2 eye radii.
    /// </summary>
    internal static float AnchorNeck(Layout g) => MathF.Max(2.2f * g.ActEye.R, g.ActEye.R + 1.6f * g.ActBarrelR + 0.5f);

    /// <summary>
    /// The level plane the gear's airframe fittings bolt to (plan frame Z, inches): the top of the trunnion
    /// pillow blocks' plates. The compact-mount search puts the drag brace's fitting and the actuator's anchor
    /// plate on it too, so the airframe meets every fitting at one height (docs/parts/20_compact_mounts.md).
    /// NaN for a gear without pillow blocks (the twist knuckle has its own blocks).
    /// </summary>
    internal static float MountPlane(Layout g)
    {
        if (!(g.TrunPin > 0f)) return float.NaN;
        float pinR = g.TrunPin / 2f, blockR = 1.8f * pinR + 0.3f;
        return blockR + 0.8f * pinR + 0.5f + 0.3f;
    }

    /// <summary>
    /// The faces where the gear bolts to the airframe, each in its piece's own frame (metres): the
    /// pillow blocks' top plates and the actuator anchor's plate ("Airframe"), the drag brace's base
    /// fitting, the twist knuckle's blocks. The bay structure (BayFrame) is built to meet these.
    /// </summary>
    public static List<MountFace> MountFaces(GearAssemblySpec s)
    {
        var g = Plan(s);
        var faces = new List<MountFace>();
        if (g.TrunPin > 0f)
        {
            float pinR = g.TrunPin / 2f, yi = g.TrunHalf + 0.15f, yo = yi + 0.7f * g.TrunPin;
            float blockR = 1.8f * pinR + 0.3f, top = blockR + 0.8f * pinR + 0.5f;
            foreach (float sy in new[] { -1f, 1f })
                faces.Add(new MountFace("Airframe", new Vector3(0f, sy * (yi + yo) / 2f, top + 0.3f) * K, Vector3.UnitZ, Vector3.UnitX, 1.6f * blockR * K, ((yo - yi) / 2f + 0.4f) * K));
        }
        var pf = new Vector2(g.ActFrame.X, g.ActFrame.Z);
        var away = AnchorAway(g);
        float neckLen = AnchorNeck(g), half = g.ActEye.Gap / 2f + g.ActEye.Ear;
        var plate = pf + away * (neckLen + 0.15f + 0.15f);
        faces.Add(new MountFace("Airframe", new Vector3(plate.X, 0f, plate.Y) * K, new Vector3(away.X, 0f, away.Y), new Vector3(-away.Y, 0f, away.X), 1.6f * g.ActEye.R * K, (half + 0.3f) * K));
        if (g.Twist != null) faces.AddRange(TwistKnuckle.MountFaces(g.Twist));
        faces.Add(DragBrace.FittingFace(g.Brace));
        return faces;
    }

    public static Dictionary<string, PiecePose> Pose(GearAssemblySpec s, double retract, double compression = 0, double spin = 0, double steer = 0)
        => PoseFrom(Plan(s), retract, compression, spin, steer);

    internal static Dictionary<string, PiecePose> PoseFrom(Layout g, double retract, double compression = 0, double spin = 0, double steer = 0)
    {
        var s = g.S;
        double f = Math.Clamp(retract, 0, 1);
        double c = Math.Clamp(compression, 0, 1) * (1 - Math.Min(1, 4 * f));
        double delta = g.Delta0 + (g.Delta1 - g.Delta0) * FoldOf(s, f);
        var brace = DragBrace.Pose(g.Brace, delta);
        Quaternion qs = brace["Strut"].Rotation;
        var poses = new Dictionary<string, PiecePose>();
        foreach (var (n, p) in brace)
            if (n != "Strut") poses[n] = p;

        // A part's own-frame pose into the trunnion frame, swung with the strut.
        var off = new Vector3(0f, 0f, -g.TrunZ * K);
        PiecePose Swung(PiecePose p) => new(Vector3.Transform(Vector3.Transform(p.Position + off, StrutTurn), qs), qs * StrutTurn * p.Rotation);
        // Wheels: carrier pose (own frame, unswung) and the axle centre in the carrier's frame.
        void Wheels(PiecePose cp)
        {
            foreach (var w in g.Wheels)
            {
                Vector3 at = cp.Position + Vector3.Transform(w.Axle * K, cp.Rotation);
                Quaternion face = w.Side < 0 ? Rot.AboutZ(MathF.PI) : Quaternion.Identity;
                foreach (string part in new[] { "Tyre", "WheelOutboard", "WheelInboard", "WheelHardware", "Disc", "Brake", "TorquePlate" })
                {
                    bool turns = AircraftWheel.Spinning.Contains(part);
                    poses[$"{w.Name}.{part}"] = Swung(new PiecePose(at, cp.Rotation * face * (turns ? Rot.AboutY((float)spin * w.Side) : Quaternion.Identity)));
                }
            }
        }

        switch (s.Style)
        {
            case GearStyle.TwistAft:
            {
                // The knuckle swings and twists itself; it only needs turning into this frame.
                float deg = DragBrace.StrutSwing(g.Brace, delta) * 180f / MathF.PI;
                foreach (var (n, p) in TwistKnuckle.Pose(g.Twist!, deg))
                    poses[n] = new PiecePose(Vector3.Transform(p.Position, StrutTurn), StrutTurn * p.Rotation);
                poses["BraceCollar"] = new PiecePose(Vector3.Zero, qs);
                break;
            }
            case GearStyle.TrailingLink:
            {
                var tp = TrailingLink.Pose(g.Trail!, c);
                foreach (var (n, p) in tp) poses[n] = Swung(p);
                Wheels(tp["TrailArm"]);
                break;
            }
            default:
            {
                // A turning bogie rides the steering collar: the rack turns piston, links and bogie together.
                double turn = BogieTurnDeg(s, f);
                double tt = Math.Clamp(f / 0.25, 0, 1), c5Turn = -90 * tt * tt * (3 - 2 * tt);
                var op = OleoStrut.Pose(g.Oleo!, c, IsC5(s) ? c5Turn : TurnsBogie(s) ? turn : steer * (1 - Math.Min(1, 4 * f)));
                foreach (var (n, p) in op) poses[n] = Swung(p);
                Vector3 pivot = op["OleoPiston"].Position + new Vector3(0f, 0f, g.O!.AxleZLocal * K);
                if (g.Tri != null)
                {
                    // Turned on the rack over the first quarter (the piston's turn is in op), pitched over the fold.
                    double ff = FoldOf(s, f), pitch = TriBogie.StowDeg * ff * ff * (3 - 2 * ff);
                    var mount = op["OleoPiston"].Rotation * Rot.AboutZ(MathF.PI / 2f);
                    foreach (var (n, p) in TriBogie.Pose(g.Tri, pitch))
                        poses[n] = Swung(new PiecePose(pivot + Vector3.Transform(p.Position, mount), mount * p.Rotation));
                    Wheels(new PiecePose(pivot, mount * Rot.AboutY((float)(pitch * Math.PI / 180))));
                }
                else if (g.Bogie != null)
                {
                    // The trimmer tilts the bogie over the first 60% of the retraction (and levels it again on the way down).
                    double t = Math.Clamp(f / 0.6, 0, 1);
                    var bp = BogieBeam.Pose(g.Bogie, TipOf(s) * t * t * (3 - 2 * t));
                    var r = Rot.AboutZ((float)(turn * Math.PI / 180));
                    foreach (var (n, p) in bp)
                        if (n != "BogiePiston") poses[n] = Swung(new PiecePose(pivot + Vector3.Transform(p.Position, r), r * p.Rotation));
                    Wheels(new PiecePose(pivot, r * bp["BogieBeam"].Rotation));
                }
                else
                    Wheels(op["OleoPiston"]);
                break;
            }
        }

        // Actuator: from the airframe anchor to the lever, which swings with the strut (or the brace's upper arm).
        var (lever, leverTurn) = LeverAt(g, delta);
        Vector3 frame = g.ActFrame;
        poses["Airframe"] = PiecePose.At(Vector3.Zero);
        poses["ActuatorBarrel"] = new PiecePose(frame * K, Heading(frame, lever));
        poses["ActuatorRod"] = new PiecePose(lever * K, Heading(lever, frame));
        poses["ActuatorStrutPin"] = new PiecePose(lever * K, leverTurn);
        poses["ActuatorFramePin"] = PiecePose.At(frame * K);

        if (g.Flip != Quaternion.Identity)
            foreach (string n in poses.Keys.ToList())
                poses[n] = new PiecePose(Vector3.Transform(poses[n].Position, g.Flip), g.Flip * poses[n].Rotation);
        return poses;
    }
}
