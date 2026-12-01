using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 1 (docs/parts/01_main_wheel.md): a Cessna 182 class main wheel, tyre and brake. Goodyear
/// 650C06-3 6.00-6 tyre and its rim (Goodyear Aviation Data Book 2022), Cleveland 40-75B two-piece
/// wheel, 30-52 brake, 164-01501 disc. Inches; the spec sheet marks every inferred value.
/// </summary>
public sealed record WheelSpec(
    // Tyre (Goodyear 650C06-3, maximum inflated dimensions).
    double TyreOD = 17.5, double SectionWidth = 6.3, double ShoulderDia = 15.45, double ShoulderWidth = 5.35,
    double StaticLoadedRadius = 6.9,
    // Rim (Goodyear "Wheel" columns).
    double RimDia = 6.0, double FlangeSpacing = 5.00, double FlangeHeight = 0.75, double LedgeWidth = 0.85,
    // Disc (APS 164-01501 table).
    double DiscWearOD = 7.49, double DiscBaseOD = 5.49, double DiscHeight = 2.34, double DiscThickness = 0.368,
    int DiscBolts = 3, double DiscBoltDia = 0.3125,
    // Inferred (spec sheet): tread, hub, axle, tie bolts, caliper.
    int TreadGrooves = 3, double GrooveWidth = 0.25, double GrooveDepth = 0.25,
    double HubDia = 2.4, double HubWidth = 4.6, double AxleDia = 1.00,
    int TieBolts = 3, double TieBoltCircle = 3.5, double TieBoltDia = 0.3125,
    double CaliperLength = 3.0, double CaliperDepth = 2.2, double CaliperThickness = 1.6, double PistonDia = 1.25,
    int Segments = 64,
    // Part 2: a nose wheel has no brake; it turns on a through axle between the fork's legs.
    bool Brake = true,
    // Nose wheel: the fork leg each side, between the spacer and the axle bolt's washer.
    double ForkLeg = 0.37)
{
    /// <summary>The Cessna nose wheel: Goodyear 5.00-5 6-ply tube type, Cleveland 40-77 wheel (docs/parts/02_nose_wheel.md).</summary>
    public static WheelSpec Nose500x5 => new(TyreOD: 13.25, SectionWidth: 5.05, ShoulderDia: 11.6, ShoulderWidth: 4.3, StaticLoadedRadius: 5.7,
        RimDia: 5.0, FlangeSpacing: 3.50, FlangeHeight: 0.75, LedgeWidth: 0.80, TreadGrooves: 3, GrooveWidth: 0.2, GrooveDepth: 0.2,
        HubDia: 2.0, HubWidth: 3.9, AxleDia: 0.75, TieBolts: 3, TieBoltCircle: 2.9, TieBoltDia: 0.25, Brake: false);

    /// <summary>The same wheel scaled by <paramref name="k"/>: tyre, rim, hub, axle, bolts, disc and caliper.</summary>
    public WheelSpec Scaled(double k) => this with
    {
        TyreOD = TyreOD * k, SectionWidth = SectionWidth * k, ShoulderDia = ShoulderDia * k, ShoulderWidth = ShoulderWidth * k,
        StaticLoadedRadius = StaticLoadedRadius * k, RimDia = RimDia * k, FlangeSpacing = FlangeSpacing * k, FlangeHeight = FlangeHeight * k,
        LedgeWidth = LedgeWidth * k, GrooveWidth = GrooveWidth * k, GrooveDepth = GrooveDepth * k, HubDia = HubDia * k, HubWidth = HubWidth * k,
        AxleDia = AxleDia * k, TieBoltCircle = TieBoltCircle * k, TieBoltDia = TieBoltDia * k, ForkLeg = ForkLeg * k,
        DiscWearOD = DiscWearOD * k, DiscBaseOD = DiscBaseOD * k, DiscHeight = DiscHeight * k, DiscThickness = DiscThickness * k,
        DiscBoltDia = DiscBoltDia * k, CaliperLength = CaliperLength * k, CaliperDepth = CaliperDepth * k,
        CaliperThickness = CaliperThickness * k, PistonDia = PistonDia * k,
    };
}

public static class AircraftWheel
{
    private static float In(double inches) => (float)(inches * HydraulicSpec.Inch);

    /// <summary>The pieces that turn with the wheel; the brake, torque plate and axle stay put.</summary>
    public static readonly string[] Spinning = { "Tyre", "WheelOutboard", "WheelInboard", "Disc", "WheelHardware" };

    /// <summary>
    /// Built about the axle along Y, wheel centre at the origin, outboard toward +Y, the brake
    /// inboard (-Y) with its caliper at the top (+Z).
    /// </summary>
    public static List<Piece> Build(WheelSpec s)
    {
        var pieces = new List<Piece>();
        int seg = s.Segments;
        float r0 = (float)(s.RimDia / 2), rf = (float)(s.RimDia / 2 + s.FlangeHeight), hw = (float)(s.FlangeSpacing / 2);
        float ro = (float)(s.TyreOD / 2), rs = (float)(s.ShoulderDia / 2), ws = (float)(s.ShoulderWidth / 2), wmax = (float)(s.SectionWidth / 2);
        float rmax = r0 + 0.55f * (ro - r0);      // widest point of the section (inferred)
        // Part 1's fixed dimensions along the axle and across the web scale with the wheel (1 for part 1).
        float ky = (float)(s.FlangeSpacing / 5.0), kr = (float)(s.RimDia / 6.0);
        float crownHalf = ws - 0.75f;             // tread edge, inside the shoulder

        // ---- Tyre: bead on the seat, sidewall out to the section width, shoulder, ribbed crown.
        var tyre = new Piece { Name = "Tyre", Pool = Pool.Reference };
        // The two points between the flange and the widest point stand 0.85 in above the one and
        // 0.75 in below the other. On a low section (the small nose wheel: 1.24 in between them)
        // they crossed, the sidewall doubled back on itself, and the smooth normals across the fold
        // came out against the faces: dark triangles round the inner sidewall (owner, 2026-11-22:
        // "there are triangular patterns on the inside rim of the tire"). Both offsets shrink
        // together once the room is under 1.9 in; taller sections are as they were.
        float side = MathF.Min(1f, (rmax - rf) / 1.9f);
        var inboard = new List<(float, float)>
        {
            (r0, -hw), (rf, -hw - 0.12f), (rf + 0.85f * side, -wmax + 0.2f), (rmax - 0.75f * side, -wmax + 0.03f), (rmax, -wmax),
            (rmax + 0.8f, -wmax + 0.15f), (rs, -ws), (rs + 0.55f, -ws + 0.32f), (ro - 0.12f, -crownHalf - 0.18f), (ro, -crownHalf),
        };
        var crown = new List<(float, float)> { (ro, -crownHalf) };
        float gw = (float)s.GrooveWidth / 2f, gd = ro - (float)s.GrooveDepth;
        // The tread grooves are baked, not built (owner, 2026-11-22: "the grooves on the wheel i think
        // can be baked, though the highpoly will need some taper so the groove walls don't get
        // hidden"). The game tyre's crown is one plain band. The bake source's grooves have sloped
        // walls, 1.4 of the groove's width at the top and 0.6 at the bottom (the stated width at half
        // depth): a bake ray comes straight down on the crown, and a wall standing upright under it
        // takes no pixels at all, so the groove would bake as a flat dark stripe with no sides.
        for (int g = 0; g < s.TreadGrooves && Lod.Bake; g++)
        {
            float c = s.TreadGrooves == 1 ? 0f : -crownHalf * 0.55f + crownHalf * 1.1f * g / (s.TreadGrooves - 1);
            crown.Add((ro, c - 1.4f * gw));
            crown.Add((gd, c - 0.6f * gw));
            crown.Add((gd, c + 0.6f * gw));
            crown.Add((ro, c + 1.4f * gw));
        }
        crown.Add((ro, crownHalf));
        var outboard = inboard.Select(p => (p.Item1, -p.Item2)).Reverse().ToList();
        var tprof = new Profile()
            .Smooth(Cell.Rubber, inboard.Select(p => (In(p.Item1), In(p.Item2))).ToArray())
            .Hard(Cell.Rubber, crown.Select(p => (In(p.Item1), In(p.Item2))).ToArray())
            .Smooth(Cell.Rubber, outboard.Select(p => (In(p.Item1), In(p.Item2))).ToArray())
            .Hard(Cell.Rubber, (In(r0), In(hw)), (In(r0), In(-hw)));
        Prims.Lathe(tyre, tprof, Vector3.Zero, Vector3.UnitY, Vector3.UnitX, seg);
        pieces.Add(tyre);

        // ---- Wheel halves: rim seat and flange, mating face, web, hub with bearing boss. The
        // outboard half carries the hub cap; the inboard half is its mirror without one.
        Piece Half(string name, bool cap)
        {
            var p = new Piece { Name = name, Pool = Pool.Reference };
            float hub = (float)(s.HubDia / 2), hubEnd = (float)(s.HubWidth / 2), web0 = 1.55f * ky, web1 = 1.95f * ky, shell = r0 - 0.12f;
            var pts = new List<(float, float)>
            {
                ((float)(s.AxleDia / 2 + 0.12), 0.25f), (hub, 0.25f), (hub, web0), (shell - 0.2f, web0), (shell - 0.2f, 0f),
                (r0, 0f), (r0, hw - (float)s.LedgeWidth), (r0, hw), (rf - 0.15f, hw), (rf, hw + 0.15f), (rf - 0.05f, hw + 0.3f),
                (r0 + 0.1f, hw + 0.33f), (shell, hw + 0.1f), (shell, web1), (hub + 0.05f, web1), (hub + 0.05f, hubEnd),
            };
            // The game half is its outer face alone, from the bead seat's outer corner over the flange
            // and down the web to the hub. The first seven points are the bore, the mating face
            // against the other half, the inside of the shell and the rim seat under the tyre: no
            // camera reaches them, and they were a third of the half's triangles.
            if (Lod.Game) pts.RemoveRange(0, 7);
            if (cap) pts.AddRange(new[] { (hub - 0.2f, hubEnd), (hub - 0.2f, hubEnd + 0.25f), (0f, hubEnd + 0.3f) });
            else pts.Add(((float)(s.AxleDia / 2 + 0.12), hubEnd));
            Prims.Lathe(p, new Profile().Hard(Cell.Hub, pts.Select(q => (In(q.Item1), In(q.Item2))).ToArray()), Vector3.Zero, Vector3.UnitY, Vector3.UnitX, seg);
            return p;
        }
        pieces.Add(Half("WheelOutboard", cap: true));
        var inner = Half("WheelInboard", cap: !s.Brake);
        inner.Transform(Matrix4x4.CreateScale(1f, -1f, 1f));
        pieces.Add(inner);

        // ---- Disc: a cup whose base bolts to the inboard half's web; the wear ring stands inboard.
        var disc = new Piece { Name = "Disc", Pool = Pool.Reference };
        float baseY = -1.95f, wearOuter = baseY - (float)s.DiscHeight, wearInner = wearOuter + (float)s.DiscThickness;
        float rwo = (float)(s.DiscWearOD / 2), rbo = (float)(s.DiscBaseOD / 2), wall = 0.14f;
        var dprof = new Profile().Hard(Cell.DarkMetal,
            (In(1.55), In(baseY - 0.16)), (In(rbo - wall), In(baseY - 0.16)), (In(rbo - wall), In(wearInner)),
            (In(rwo), In(wearInner)), (In(rwo), In(wearOuter)), (In(rbo - 0.35), In(wearOuter)), (In(rbo - 0.35), In(wearInner - 0.02)),
            (In(rbo), In(wearInner - 0.02)), (In(rbo), In(baseY)), (In(1.55), In(baseY)));
        Prims.Lathe(disc, dprof, Vector3.Zero, Vector3.UnitY, Vector3.UnitX, seg);
        if (s.Brake) pieces.Add(disc);

        // ---- Hardware that turns with the wheel: tie bolts (heads outboard, nuts inboard), the
        // disc bolts, and the valve stem through the outboard half.
        var hw_ = new Piece { Name = "WheelHardware", Pool = Pool.Reference };
        float tbr = (float)(s.TieBoltCircle / 2);
        for (int i = 0; i < s.TieBolts; i++)
        {
            float a = 2f * MathF.PI * i / s.TieBolts + 0.3f;
            float x = tbr * MathF.Cos(a), z = tbr * MathF.Sin(a);
            Prims.Cylinder(hw_, P(x, -2.15f * ky, z), P(x, 2.15f * ky, z), In(s.TieBoltDia / 2), 8, Cell.Steel);
            float nutAF = (float)Math.Max(1.5 * s.TieBoltDia, s.TieBoltDia + 0.1875);
            Prims.Cylinder(hw_, P(x, 1.95f * ky, z), P(x, 1.95f * ky + 0.25f, z), In(nutAF / 2) / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
            Prims.Cylinder(hw_, P(x, -1.95f * ky - 0.25f, z), P(x, -1.95f * ky, z), In(nutAF / 2) / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
        }
        for (int i = 0; i < (s.Brake ? s.DiscBolts : 0); i++)
        {
            float a = 2f * MathF.PI * i / s.DiscBolts + 1.35f;
            float x = 2.05f * MathF.Cos(a), z = 2.05f * MathF.Sin(a);
            Prims.Cylinder(hw_, P(x, baseY - 0.16f - 0.2f, z), P(x, baseY - 0.16f, z), In(0.4375 / 2) / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
        }
        {
            float a = 2.2f;
            Vector3 b = P(2.45f * kr * MathF.Cos(a), 1.95f * ky, 2.45f * kr * MathF.Sin(a));
            Vector3 dir = Vector3.Normalize(new Vector3(MathF.Cos(a) * 0.35f, 1f, MathF.Sin(a) * 0.35f));
            Prims.Cylinder(hw_, b, b + dir * In(0.9), In(0.11), 8, Cell.Rubber);
            Prims.Cylinder(hw_, b + dir * In(0.9), b + dir * In(1.15), In(0.13), 8, Cell.Chrome);
        }
        pieces.Add(hw_);

        // ---- Brake (30-52): housing with two pistons inboard of the disc's wear ring, back plate
        // outboard of it, linings both sides, two anchor bolts, bleeder and inlet fitting.
        var brake = new Piece { Name = "Brake", Pool = Pool.Reference };
        float rc = (rwo + rbo) / 2f + 0.1f;                       // caliper over the middle of the wear face
        float halfL = (float)s.CaliperLength / 2f, halfD = (float)s.CaliperDepth / 2f, th = (float)s.CaliperThickness;
        float gap = 0.04f, lining = 0.25f;
        float housing0 = wearOuter - gap - lining, housing1 = housing0 - th;
        float back0 = wearInner + gap + lining, back1 = back0 + 0.35f;
        var block = new List<Vector2>
        {
            new(-halfL, -halfD + 0.25f), new(-halfL + 0.25f, -halfD), new(halfL - 0.25f, -halfD), new(halfL, -halfD + 0.25f),
            new(halfL, halfD - 0.25f), new(halfL - 0.25f, halfD), new(-halfL + 0.25f, halfD), new(-halfL, halfD - 0.25f),
        };
        Vector3 cc = P(0, 0, rc);
        Prims.Prism(brake, Scale(block, 1f), cc, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, In(housing1), In(housing0), Cell.StrutPaint);
        // The back plate and outboard lining sit on the wear ring only, clear of the disc's cup wall
        // inside it: raised and narrower than the housing.
        Vector3 ccBack = P(0, 0, rc + 0.35f);
        Prims.Prism(brake, Scale(block, 0.7f), ccBack, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, In(back0), In(back1), Cell.StrutPaint);
        Prims.Prism(brake, Scale(block, 0.62f), cc, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, In(housing0), In(housing0 + lining), Cell.Rubber);
        Prims.Prism(brake, Scale(block, 0.55f), P(0, 0, rc + 0.15f), Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, In(back0 - lining), In(back0), Cell.Rubber);
        // Anchor bolts tie the back plate to the housing past the disc's outer edge.
        // Low enough to stay off the tyre's inboard sidewall, high enough to clear the disc's edge.
        float boltZ = rc + halfD * 0.65f;
        foreach (float x in new[] { -halfL * 0.62f, halfL * 0.62f })
        {
            Prims.Cylinder(brake, P(x, housing1 - 0.05f, boltZ), P(x, back1 + 0.12f, boltZ), In(0.25), 8, Cell.Steel);
            Prims.Cylinder(brake, P(x, back1, boltZ), P(x, back1 + 0.16f, boltZ), In(0.4375 / 2) / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
        }
        foreach (float x in new[] { -halfL * 0.3f, halfL * 0.3f })
            Prims.Cylinder(brake, P(x, housing1 - 0.12f, rc - 0.15f), P(x, housing1, rc - 0.15f), In(s.PistonDia / 2 + 0.06), 16, Cell.StrutPaint);
        Prims.Cylinder(brake, P(-halfL * 0.5f, (housing0 + housing1) / 2f, rc + halfD), P(-halfL * 0.5f, (housing0 + housing1) / 2f, rc + halfD + 0.45f), In(0.18), 6, Cell.Steel);
        Prims.Cylinder(brake, P(halfL * 0.45f, housing1, rc + 0.35f), P(halfL * 0.45f, housing1 - 0.45f, rc + 0.35f), In(0.3), 6, Cell.Steel);
        Prims.Cylinder(brake, P(halfL * 0.45f, housing1 - 0.45f, rc + 0.35f), P(halfL * 0.45f, housing1 - 0.45f, rc + 1.4f), In(0.125), 8, Cell.Chrome);
        if (s.Brake) pieces.Add(brake);

        // ---- Torque plate: bolted to the gear leg round the axle, reaching up behind the housing.
        var plate = new Piece { Name = "TorquePlate", Pool = Pool.Reference };
        var outline = new List<Vector2>();
        for (int i = 0; i <= 12; i++)
        {
            float a = MathF.PI + MathF.PI * i / 12f;      // the lower half round the axle
            outline.Add(new Vector2(MathF.Cos(a) * 1.9f, MathF.Sin(a) * 1.9f));
        }
        outline.Add(new Vector2(halfL * 0.95f, rc + halfD * 0.4f));
        outline.Add(new Vector2(-halfL * 0.95f, rc + halfD * 0.4f));
        Prims.Prism(plate, outline.Select(v => v * HydraulicSpec.InchF).ToList(), Vector3.Zero, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, In(housing1 - 0.3f), In(housing1), Cell.DarkMetal);
        if (s.Brake) pieces.Add(plate);

        // ---- Axle: through the hub, out to the gear leg behind the torque plate.
        var axle = new Piece { Name = "Axle", Pool = Pool.Reference };
        float hubEndA = (float)s.HubWidth / 2f;
        if (s.Brake)
        {
            Prims.Cylinder(axle, P(0, housing1 - 1.2f, 0), P(0, hubEndA + 0.1f, 0), In(s.AxleDia / 2), 20, Cell.Chrome);
            Prims.Cylinder(axle, P(0, hubEndA + 0.1f, 0), P(0, hubEndA + 0.28f, 0), In(0.75 / 2) / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
        }
        else
        {
            // Nose wheel: a hollow axle through the hub, a spacer each side out to the fork's legs, and
            // the AN axle bolt through it all with its castle nut and cotter.
            float spacer = 0.45f, outer = hubEndA + 0.32f + spacer;
            Prims.Cylinder(axle, P(0, -outer, 0), P(0, outer, 0), In(s.AxleDia / 2), 24, Cell.Chrome);
            foreach (float sy in new[] { -1f, 1f })
                Hardware.Turned(axle, new Vector3(0f, sy * (hubEndA + 0.32f), 0f), Vector3.UnitY * sy, Cell.Steel, 24,
                    ((float)s.AxleDia / 2f, 0f), ((float)s.AxleDia / 2f + 0.22f, 0f), ((float)s.AxleDia / 2f + 0.22f, spacer), ((float)s.AxleDia / 2f, spacer));
            var bolt = Hardware.Nearest(0.6 * s.AxleDia);
            float clamp = outer + (float)s.ForkLeg;
            Hardware.Washer(axle, new Vector3(0f, -clamp - bolt.WasherT, 0f), Vector3.UnitY, bolt);
            Hardware.Bolt(axle, new Vector3(0f, -clamp - bolt.WasherT, 0f), Vector3.UnitY, bolt, 2f * clamp + 2f * bolt.WasherT + bolt.NutH + bolt.Cotter * 1.5f + 0.08f);
            Hardware.Washer(axle, new Vector3(0f, clamp, 0f), Vector3.UnitY, bolt);
            float hole = Hardware.CastleNut(axle, new Vector3(0f, clamp + bolt.WasherT, 0f), Vector3.UnitY, bolt);
            Hardware.Cotter(axle, new Vector3(0f, clamp + bolt.WasherT + hole, 0f), Vector3.UnitY, Vector3.UnitX, bolt);
        }
        pieces.Add(axle);
        return pieces;
    }

    private static Vector3 P(float x, float y, float z) => new(In(x), In(y), In(z));

    private static List<Vector2> Scale(List<Vector2> poly, float k) => poly.Select(v => v * k * HydraulicSpec.InchF).ToList();

    /// <summary>The wheel turned by <paramref name="spinRad"/> about its axle; everything else stays.</summary>
    public static Dictionary<string, PiecePose> Pose(IReadOnlyList<Piece> pieces, double spinRad)
    {
        var q = Rot.AboutY((float)spinRad);
        var poses = new Dictionary<string, PiecePose>();
        foreach (Piece p in pieces) poses[p.Name] = Spinning.Contains(p.Name) ? new PiecePose(Vector3.Zero, q) : PiecePose.At(Vector3.Zero);
        return poses;
    }
}
