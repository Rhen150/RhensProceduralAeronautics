using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 4 (docs/parts/04_oleo_strut.md): an oleo-pneumatic shock strut with its torque links (part 5).
/// Sized from the static load, the stroke and the static gas pressure: the piston's area carries the
/// load at that pressure (Currey's method), the cylinder wraps it with bearing and wall, and the
/// bearings overlap by 2.75 piston diameters at full extension. On top, a trunnion with its pin
/// stubs and the charging valve; at the bottom of the cylinder, the gland nut and scraper; the
/// chrome piston ends in an axle fitting with a through axle. The torque links hang from collar
/// clevises on the cylinder and the axle fitting.
/// </summary>
/// <param name="AxleHalf">Axle length each side of the centre, in; 0 = the review default. A gear
/// assembly lengthens it to carry its wheels' hubs.</param>
/// <param name="KeepOutZ">A collar another part clamps round the cylinder (a drag brace's), in the
/// cylinder frame: centre height, half height and how far it stands out. The bake-only lines jog out
/// over it and no clamp or placard lands on it. KeepOutHalf = 0: none.</param>
/// <param name="BogieMount">The piston ends in a bogie's fork (part 8, added by the assembly), not an
/// axle fitting: no axle, and the pivot ("axle" height) PistonDrop below the torque-link collar; the
/// chrome ends ForkTop above the pivot, where the bogie's fork takes over.</param>
/// <param name="SteerDeg">Nose-wheel steering, 0 = none: the torque links' upper collar turns on the
/// cylinder, worked by a rack-and-pinion unit clamped above it (A320 type), up to this many degrees
/// each way; the links, the piston and the wheels turn with it.</param>
/// <param name="ValveDeg">Where the charging valve sits on the top cap, degrees round from +X (toward +Y).</param>
public sealed record OleoSpec(double StaticLoad = 12000, double Stroke = 12, double StaticPressure = 1500,
    double AxleHalf = 0, double KeepOutZ = 0, double KeepOutHalf = 0, double KeepOutWall = 0, double ValveDeg = 0,
    bool BogieMount = false, double PistonDrop = 0, double ForkTop = 0, double SteerDeg = 0)
{
    /// <summary>Piston diameter from area = load / pressure.</summary>
    public float PistonD => MathF.Sqrt((float)(4 * StaticLoad / (Math.PI * StaticPressure)));
    public float Wall => 0.06f * PistonD + 0.15f;
    public float CylinderD => PistonD + 2f * Wall;
    public float Overlap => 2.75f * PistonD;
    public float S => (float)Stroke;
}

public static class OleoStrut
{
    private const float K = HydraulicSpec.InchF;

    public sealed record Layout(OleoSpec S, TorqueLinkSpec Links, TorqueLinks.Layout L, float CylR, float PisR, float Gland, float CylTop,
        float PistonTopLocal, float AxleZLocal, Structure.LugSize AxleLug, Structure.LugSize Trunnion, float AxleD);

    /// <summary>Trunnion pin height in the cylinder frame (the piece origin is the torque-link collar).</summary>
    public static float TrunnionZ(Layout g) => g.CylTop - 1.1f * g.CylR;

    /// <summary>Half the trunnion cross tube's length; the chrome pin stubs stand out 0.9 pin past it.</summary>
    public static float TrunnionHalf(Layout g) => 2.5f * g.CylR;

    /// <summary>Half the axle boss's width.</summary>
    public static float BossHalf(Layout g) => 1.5f * g.CylR;

    public static Layout Plan(OleoSpec s)
    {
        float dP = s.PistonD, dC = s.CylinderD;
        float linkL = s.S / 1.1f;
        float basePin = Snap(MathF.Max(0.25f, 0.2f * dC)), apexPin = Snap(0.82f * basePin);
        var links = new TorqueLinkSpec(linkL, basePin, apexPin, BaseWidth: MathF.Max(0.5f * linkL, 1.1f * dC), Stroke: s.S, StrutDia: dC);
        var tl = TorqueLinks.Plan(links);
        float gland = -1.6f * tl.Base.R;
        // Cylinder top: the piston's top bearing rises a full stroke above where it sits extended
        // (one overlap above the gland), plus half a piston diameter of gas space and the top cap.
        float cylTop = gland + s.Overlap + s.S + 0.5f * dP + 0.6f * dP;
        float pistonTopLocal = gland + s.Overlap + links.HExtended;
        float axleD = Snap(MathF.Max(0.5f, 0.45f * dP));
        var la = Structure.Lug(axleD);
        float axleZ = s.BogieMount ? -(float)s.PistonDrop : -2.4f * tl.Base.R - 1.2f * la.R;
        return new Layout(s, links, tl, dC / 2f, dP / 2f, gland, cylTop, pistonTopLocal, axleZ, la, Structure.Lug(Snap(0.4f * dC)), axleD);
    }

    /// <summary>Rounds to the nearest 1/16 in, as a pin or axle would be drawn.</summary>
    private static float Snap(float d) => MathF.Round(d * 16f) / 16f;

    public static List<Piece> Build(OleoSpec s)
    {
        var g = Plan(s);
        var lb = g.L.Base;
        float cylR = g.CylR, pisR = g.PisR, dC = 2f * cylR;

        // ---- Cylinder: barrel, top cap with trunnion and charging valve, gland nut and scraper, torque-link collar.
        var cyl = new Piece { Name = "OleoCylinder", Pool = Pool.Reference };
        float top = g.CylTop;
        Hardware.Turned(cyl, new Vector3(0f, 0f, g.Gland), Vector3.UnitZ, Cell.StrutPaint, 56,
            (pisR + 0.02f, 0f), (cylR * 0.97f, 0f), (cylR, 0.04f * dC), (cylR, top - g.Gland - 0.1f * dC), (cylR * 1.04f, top - g.Gland - 0.08f * dC),
            (cylR * 1.04f, top - g.Gland), (0f, top - g.Gland));
        // Gland nut with spanner slots (shown as a ring of shallow notches), and the scraper lip.
        Hardware.Turned(cyl, new Vector3(0f, 0f, g.Gland - 0.12f * dC), Vector3.UnitZ, Cell.DarkMetal, 56,
            (pisR + 0.03f, 0f), (cylR * 0.94f, 0f), (cylR * 0.94f, 0.12f * dC + 0.01f), (pisR + 0.03f, 0.12f * dC + 0.01f));
        for (int i = 0; i < 6; i++)
        {
            float a = MathF.PI / 3f * i;
            var c = new Vector3(MathF.Cos(a) * cylR * 0.94f, MathF.Sin(a) * cylR * 0.94f, g.Gland - 0.06f * dC);
            Prims.Box(cyl, c * K, new Vector3(0.05f * dC, 0.035f * dC, 0.062f * dC) * K, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, a), Cell.DarkMetal);
        }
        Hardware.TurnedSmooth(cyl, new Vector3(0f, 0f, g.Gland - 0.12f * dC - 0.06f * dC), Vector3.UnitZ, Cell.Rubber, 40,
            (pisR + 0.005f, 0f), (pisR + 0.06f * dC, 0.01f * dC), (pisR + 0.07f * dC, 0.06f * dC), (pisR + 0.03f, 0.065f * dC));
        // Trunnion: a cross tube through the top, chrome pin stubs each side.
        var lt = g.Trunnion;
        float trunZ = top - 0.55f * dC;
        Structure.Plate(cyl, new Vector2(0f, trunZ), lt, -1.25f * dC, 1.25f * dC, Array.Empty<Vector2>(), Cell.StrutPaint, 0.75f * dC * 0.62f, lt.Pin);
        Hardware.TurnedSmooth(cyl, new Vector3(0f, -1.25f * dC - 0.9f * lt.Pin, trunZ), Vector3.UnitY, Cell.Chrome, 32,
            (0f, 0f), (lt.Pin / 2f, 0.001f), (lt.Pin / 2f, 2.5f * dC + 1.8f * lt.Pin), (0f, 2.5f * dC + 1.8f * lt.Pin + 0.001f));
        // Charging valve (MS28889 style): hex body and cap on the top cap.
        float va = (float)(s.ValveDeg * Math.PI / 180);
        var vb = new Vector3(0.45f * cylR * MathF.Cos(va), 0.45f * cylR * MathF.Sin(va), top);
        Prims.Cylinder(cyl, vb * K, (vb + new Vector3(0f, 0f, 0.3f)) * K, 0.36f * K, 6, Cell.Steel);
        Hardware.TurnedSmooth(cyl, vb + new Vector3(0f, 0f, 0.3f), Vector3.UnitZ, Cell.DarkMetal, 16, (0f, 0f), (0.2f, 0.001f), (0.2f, 0.35f), (0.15f, 0.42f), (0f, 0.43f));
        var steer = s.SteerDeg > 0 ? new Piece { Name = "SteerCollar", Pool = Pool.Reference } : cyl;
        Structure.CollarClevis(steer, new Vector2(g.L.PinX, 0f), cylR, lb, g.L.CollarGap, Cell.StrutPaint, split: s.SteerDeg <= 0);
        var steering = s.SteerDeg > 0 ? SteeringParts(cyl, steer, g) : new List<Piece>();

        // ---- Piston: chrome tube, the top bearing ring, the axle fitting with its collar clevis and axle.
        var pis = new Piece { Name = "OleoPiston", Pool = Pool.Reference };
        float pBottom = g.AxleZLocal + (s.BogieMount ? (float)s.ForkTop : 0.3f * g.AxleLug.R);
        Hardware.TurnedSmooth(pis, new Vector3(0f, 0f, pBottom), Vector3.UnitZ, Cell.Chrome, 56,
            (0f, 0f), (pisR, 0.001f), (pisR, g.PistonTopLocal - pBottom), (0f, g.PistonTopLocal - pBottom + 0.001f));
        Hardware.Turned(pis, new Vector3(0f, 0f, g.PistonTopLocal - 0.25f * dC), Vector3.UnitZ, Cell.Bronze, 40,
            (pisR - 0.01f, 0f), (cylR * 0.94f, 0f), (cylR * 0.94f, 0.25f * dC), (pisR - 0.01f, 0.25f * dC));
        Structure.CollarClevis(pis, new Vector2(g.L.PinX, 0f), pisR, lb, g.L.CollarGap, Cell.DarkMetal);
        var la = g.AxleLug;
        float bossW = 1.5f * dC;
        if (!s.BogieMount)
        {
            Structure.Plate(pis, new Vector2(0f, g.AxleZLocal), la, -bossW / 2f, bossW / 2f, Array.Empty<Vector2>(), Cell.DarkMetal);
            Prims.Box(pis, new Vector3(0f, 0f, (g.AxleZLocal + pBottom + 0.6f * dC) / 2f) * K,
                new Vector3(0.85f * la.R, MathF.Min(bossW / 2f, pisR * 1.05f), (pBottom + 0.6f * dC - g.AxleZLocal) / 2f) * K, Quaternion.Identity, Cell.DarkMetal);
            float axleHalf = s.AxleHalf > 0 ? (float)s.AxleHalf : bossW / 2f + 0.9f * dC;
            Hardware.TurnedSmooth(pis, new Vector3(0f, -axleHalf, g.AxleZLocal), Vector3.UnitY, Cell.Chrome, 40,
                (0f, 0f), (g.AxleD / 2f, 0.001f), (g.AxleD / 2f, 2f * axleHalf), (0f, 2f * axleHalf + 0.001f));
            var nut = Hardware.SizeFor(g.AxleD);
            foreach (float sy in new[] { -1f, 1f })
            {
                Vector3 dir = Vector3.UnitY * sy;
                Vector3 face = new(0f, sy * (axleHalf - 0.9f * nut.NutH), g.AxleZLocal);
                float hole = Hardware.CastleNut(pis, face, dir, nut);
                Hardware.Cotter(pis, face + dir * hole, dir, Vector3.UnitX, nut);
            }
        }

        BakeLines(cyl, pis, g, trunZ - 0.47f * dC, bossW);

        // ---- Torque links and their pins (part 5), without its stand-ins.
        var links = TorqueLinks.Build(g.Links).Where(p => p.Name is not ("StrutCylinder" or "StrutPiston"));
        return new List<Piece> { cyl, pis }.Concat(links).Concat(steering).ToList();
    }

    /// <summary>
    /// Bake-only detail (phase 5): the brake line down the +Y side of the cylinder in cushioned
    /// clamps, from a union under the trunnion to a union above the torque-link collar, with the
    /// weight-on-wheels switch harness beside it; a servicing placard on the -X side; and on the
    /// piston the line from a union on the axle fitting down and out past the axle boss toward the
    /// brake. The flexible hose that spans the sliding joint moves, so it is not baked.
    /// </summary>
    private static void BakeLines(Piece cyl, Piece pis, Layout g, float lineTop, float bossW)
    {
        if (!Lod.Bake) return;
        var lb = g.L.Base;
        float cylR = g.CylR, dC = 2f * cylR;
        float lineR = Math.Clamp(0.03f * dC, 0.09375f, 0.1875f), so = BakeDetail.ClampStandoff(lineR);
        float half = g.L.CollarGap / 2f + lb.Ear, h = MathF.Max(lb.R * 1.2f, half * 0.6f);
        float zA = lineTop - 0.6f, zB = 1.1f * h + 0.35f * dC + 0.6f;
        float pitch = MathF.Max(4f, 2f * dC);
        float rl = cylR + so;
        // A collar clamped round the cylinder (a drag brace's, in an assembly): the lines jog out over
        // it at 45 degrees, and nothing else lands on it.
        var sp = g.S;
        float k0 = (float)(sp.KeepOutZ - sp.KeepOutHalf) - 0.2f, k1 = (float)(sp.KeepOutZ + sp.KeepOutHalf) + 0.2f, wall = (float)sp.KeepOutWall;
        bool jog = sp.KeepOutHalf > 0 && k1 > zB && k0 < zA;
        List<Vector3> Run(float a, float r, float z0, float z1)
        {
            Vector3 P(float rr, float z) => new(MathF.Cos(a) * rr, MathF.Sin(a) * rr, z);
            if (!jog) return new List<Vector3> { P(r, z0), P(r, z1) };
            float d = wall + 0.3f;
            return new List<Vector3> { P(r, z0), P(r, k0 - d), P(r + wall, k0), P(r + wall, k1), P(r, k1 + d), P(r, z1) };
        }
        bool Free(float z) => !jog || z < k0 - wall - 0.8f || z > k1 + wall + 0.8f;
        var stations = BakeDetail.Stations(zB, zA, pitch, 0.9f).Where(Free).ToList();

        // Brake line at +Y; its clamps reach toward +X.
        BakeDetail.Line(cyl, Run(MathF.PI / 2f, rl, zB, zA), lineR, Cell.Steel);
        BakeDetail.LineEnd(cyl, new Vector3(0f, rl, zA), Vector3.UnitZ, lineR);
        BakeDetail.LineEnd(cyl, new Vector3(0f, rl, zB), -Vector3.UnitZ, lineR);
        foreach (float z in stations)
            BakeDetail.Clamp(cyl, new Vector3(0f, rl, z), Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, lineR, so);

        // Weight-on-wheels harness beside it, toward -X, in its own smaller clamps, from a connector
        // under the trunnion down to a second connector above the collar, where the switch's own
        // lead (on the torque links, which move) plugs in.
        float wireR = MathF.Max(0.07f, 0.6f * lineR), sw = BakeDetail.ClampStandoff(wireR);
        float aw = MathF.PI / 2f + (lineR + wireR + 0.9f) / cylR;
        Vector3 Rad(float a, float r, float z) => new(MathF.Cos(a) * r, MathF.Sin(a) * r, z);
        var outW = Rad(aw, 1f, 0f);
        var sideW = new Vector3(-MathF.Sin(aw), MathF.Cos(aw), 0f);
        float wTop = zA + 0.2f, wBottom = zB + 0.3f;
        BakeDetail.Line(cyl, Run(aw, cylR + sw, wBottom, wTop), wireR, Cell.Rubber, 6f * wireR, 10);
        foreach (float z in stations.Where(z => Free(z + 0.6f)))
            BakeDetail.Clamp(cyl, Rad(aw, cylR + sw, z + 0.6f), Vector3.UnitZ, outW, sideW, wireR, sw);
        // MS3106 style connector backshells, lying along the cylinder.
        float cr = wireR * 2.2f;
        Hardware.Turned(cyl, Rad(aw, cylR + cr + 0.02f, wTop), Vector3.UnitZ, Cell.DarkMetal, 16,
            (wireR, 0f), (cr * 0.8f, 0.25f), (cr, 0.3f), (cr, 0.9f), (cr * 1.08f, 0.95f), (cr * 1.08f, 1.15f), (0f, 1.15f));
        Hardware.Turned(cyl, Rad(aw, cylR + cr + 0.02f, wBottom), -Vector3.UnitZ, Cell.DarkMetal, 16,
            (wireR, 0f), (cr * 0.8f, 0.25f), (cr, 0.3f), (cr, 0.9f), (cr * 1.08f, 0.95f), (cr * 1.08f, 1.15f), (0f, 1.15f));

        // Servicing placard on the -X side, between the trunnion and the collar.
        float pw = MathF.Max(1.0f, 1.0f * cylR), ph = 0.6f * pw;
        // Centred in the longest stretch clear of the collar; left off if none is tall enough.
        var spans = jog ? new[] { (zB, k0 - 0.3f), (k1 + 0.3f, zA) } : new[] { (zB, zA) };
        var (s0, s1) = spans.OrderByDescending(t => t.Item2 - t.Item1).First();
        if (s1 - s0 > ph + 0.6f) BakeDetail.Placard(cyl, Vector3.Zero, cylR, MathF.PI, (s0 + s1) / 2f, pw, ph);

        // Piston: down the axle fitting's +Y face, then out over the axle boss toward the brake.
        float pisR = g.PisR, boxY = MathF.Min(bossW / 2f, pisR * 1.05f);
        float pBottom = g.AxleZLocal + 0.3f * g.AxleLug.R, boxTop = pBottom + 0.6f * dC;
        float yl = boxY + so, zTop = boxTop - 0.5f, zBend = g.AxleZLocal + g.AxleLug.R + 3f * lineR + 0.3f;
        if (zTop - zBend > 1.0f && !g.S.BogieMount)
        {
            float yOut = bossW / 2f + 0.8f;
            BakeDetail.Line(pis, new[] { new Vector3(0f, yl, zTop), new Vector3(0f, yl, zBend), new Vector3(0f, yOut, zBend) }, lineR, Cell.Steel);
            BakeDetail.LineEnd(pis, new Vector3(0f, yl, zTop), Vector3.UnitZ, lineR);
            BakeDetail.LineEnd(pis, new Vector3(0f, yOut, zBend), Vector3.UnitY, lineR);
            BakeDetail.Clamp(pis, new Vector3(0f, yl, (zTop + zBend) / 2f), Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, lineR, so);
        }
    }

    /// <summary>
    /// Rack-and-pinion steering (A320 type), oleo frame, inches: a toothed ring round the top of the
    /// steering collar (RingR at the tooth roots), and a rack in a horizontal housing along Y on the
    /// collar's forward side (-X, away from the torque links), held by hangers from a clamp ring
    /// above the collar.
    /// </summary>
    public sealed record Steering(float RingR, float ToothH, int Teeth, float Z0, float Z1, float HousingR, float HousingX,
        float HousingHalf, float ClampZ);

    public static Steering SteerPlan(Layout g)
    {
        var lb = g.L.Base;
        float cylR = g.CylR;
        float half = g.L.CollarGap / 2f + lb.Ear, h = MathF.Max(lb.R * 1.2f, half * 0.6f);
        float ringR = cylR + Structure.CollarWall(lb), toothH = MathF.Max(0.15f, 0.07f * cylR);
        int teeth = (int)MathF.Round(2f * MathF.PI * ringR / (2.4f * toothH));
        float hr = MathF.Max(0.7f, 0.38f * cylR);
        float steer = (float)(g.S.SteerDeg * Math.PI / 180);
        // The rack runs the arc the pitch circle turns through, each way, plus a piston and a seal at each end.
        float travel = (ringR + 0.5f * toothH) * steer;
        return new Steering(ringR, toothH, teeth, 0.15f * h, 1.05f * h, hr, -(ringR + toothH + 0.1f + hr), travel + 2.2f * hr + 0.5f, 1.1f * h + 0.9f);
    }

    /// <summary>
    /// The rack-and-pinion in detail. Game geometry: the ring gear's band, the cast gear case with its
    /// mounting flange and side cover, the two cylinder barrels with flanged end caps, the port bosses,
    /// the position transducer, the bracket and the split clamp ring. Bake detail (Lod.Bake only): the
    /// gear teeth, every bolt, the hydraulic lines and their fittings, bleed screws, the transducer's
    /// connector and lead.
    /// </summary>
    private static List<Piece> SteeringParts(Piece cyl, Piece collar, Layout g)
    {
        var st = SteerPlan(g);
        float cylR = g.CylR;
        float zc = (st.Z0 + st.Z1) / 2f, zh = (st.Z1 - st.Z0) / 2f;
        float x = st.HousingX, r = st.HousingR, hh = st.HousingHalf;
        float caseX0 = -(st.RingR + st.ToothH + 0.06f), caseX1 = x - 1.05f * r, caseHalfY = 1.3f * r, caseHalfZ = 1.0f * r;
        var small = Hardware.Nearest(MathF.Max(0.19f, 0.16f * r));

        // ---- Ring gear on the collar. Game: a band at the teeth's mid height. Bake: the teeth.
        if (Lod.Game)
            Hardware.Turned(collar, new Vector3(0f, 0f, st.Z0), Vector3.UnitZ, Cell.Steel, 64,
                (st.RingR - 0.02f, 0f), (st.RingR + 0.45f * st.ToothH, 0.05f), (st.RingR + 0.55f * st.ToothH, 0.15f), (st.RingR + 0.55f * st.ToothH, 2f * zh - 0.15f),
                (st.RingR + 0.45f * st.ToothH, 2f * zh - 0.05f), (st.RingR - 0.02f, 2f * zh));
        else
        {
            Hardware.Turned(collar, new Vector3(0f, 0f, st.Z0), Vector3.UnitZ, Cell.Steel, 64,
                (st.RingR - 0.02f, 0f), (st.RingR + 0.05f, 0f), (st.RingR + 0.05f, 2f * zh), (st.RingR - 0.02f, 2f * zh));
            for (int i = 0; i < st.Teeth; i++)
            {
                float a = 2f * MathF.PI * i / st.Teeth;
                var c = new Vector3(MathF.Cos(a), MathF.Sin(a), 0f) * (st.RingR + st.ToothH / 2f) + new Vector3(0f, 0f, zc);
                Prims.Box(collar, c * K, new Vector3(st.ToothH / 2f, 0.42f * MathF.PI * st.RingR / st.Teeth, zh - 0.05f) * K, Rot.AboutZ(a), Cell.Steel);
            }
        }

        // ---- Gear case: an octagon in X-Z, along Y, from the ring's side out past the barrels' axis.
        float ch = 0.25f * r;
        var oct = new List<Vector2>
        {
            new(caseX1 + ch, zc - caseHalfZ), new(caseX0 - ch, zc - caseHalfZ), new(caseX0, zc - caseHalfZ + ch), new(caseX0, zc + caseHalfZ - ch),
            new(caseX0 - ch, zc + caseHalfZ), new(caseX1 + ch, zc + caseHalfZ), new(caseX1, zc + caseHalfZ - ch), new(caseX1, zc - caseHalfZ + ch),
        };
        Prims.Prism(cyl, oct.Select(q => q * K).ToList(), Vector3.Zero, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, -caseHalfY * K, caseHalfY * K, Cell.Anodize);
        // Side cover on the case's forward face, six bolts.
        Hardware.Turned(cyl, new Vector3(caseX1, 0f, zc), -Vector3.UnitX, Cell.Anodize, 32, (0f, 0f), (0.8f * r, 0f), (0.8f * r, 0.12f), (0.7f * r, 0.18f), (0f, 0.18f));
        BakeDetail.BoltCircle(cyl, new Vector3(caseX1 - 0.12f, 0f, zc), -Vector3.UnitX, 0.62f * r, 6, small);
        // Mounting flange on top of the case, bolted to the bracket.
        float flT = 0.22f * r, flHalfY = 1.7f * r;
        Prims.Box(cyl, new Vector3((caseX0 + caseX1) / 2f, 0f, zc + caseHalfZ + flT / 2f) * K, new Vector3((caseX0 - caseX1) / 2f, flHalfY, flT / 2f) * K, Quaternion.Identity, Cell.Anodize);
        foreach (float sy in new[] { -1f, 1f })
            foreach (float fx in new[] { 0.2f, 0.8f })
                BakeDetail.FaceBolt(cyl, new Vector3(caseX1 + (caseX0 - caseX1) * fx, sy * (flHalfY - 0.35f * r), zc + caseHalfZ + flT), Vector3.UnitZ, small);
        // Grease fitting on the case's underside, at the pinion.
        Hardware.GreaseFitting(cyl, new Vector3((caseX0 + caseX1) / 2f, 0f, zc - caseHalfZ), -Vector3.UnitZ, 0.6f * r);

        // ---- Barrels: from the case out to flanged end caps; a port boss near each end.
        foreach (float sy in new[] { -1f, 1f })
        {
            var dir = Vector3.UnitY * sy;
            float y0 = caseHalfY, yCap = hh - 0.55f * r;
            Hardware.TurnedSmooth(cyl, new Vector3(x, sy * y0, zc), dir, Cell.Anodize, 32, (0.95f * r, 0f), (r, 0.08f), (r, yCap - y0), (0.95f * r, yCap - y0 + 0.001f));
            // End cap: flange, a raised boss, a hex plug.
            Hardware.Turned(cyl, new Vector3(x, sy * yCap, zc), dir, Cell.Anodize, 32,
                (0f, 0f), (1.28f * r, 0f), (1.3f * r, 0.03f), (1.3f * r, 0.3f * r), (0.95f * r, 0.32f * r), (0.85f * r, 0.55f * r), (0f, 0.55f * r));
            Prims.Cylinder(cyl, Hardware.M(new Vector3(x, sy * (yCap + 0.55f * r), zc)), Hardware.M(new Vector3(x, sy * (yCap + 0.55f * r + 0.18f), zc)),
                0.32f * r * K / MathF.Cos(MathF.PI / 6f), 6, Cell.Steel);
            BakeDetail.BoltCircle(cyl, new Vector3(x, sy * (yCap + 0.3f * r), zc), dir, 1.12f * r, 6, small, MathF.PI / 6f);
            // Bleed screw on the cap's top.
            if (Lod.Bake)
                Prims.Cylinder(cyl, Hardware.M(new Vector3(x, sy * (yCap + 0.42f * r), zc + 0.62f * r)), Hardware.M(new Vector3(x, sy * (yCap + 0.42f * r), zc + 0.62f * r + 0.15f)), 0.12f * K, 6, Cell.Steel);
            // Port boss on the barrel's top, its fitting and line running up to the bracket arm.
            float py = sy * (yCap - 0.7f * r), lineR = MathF.Max(0.0625f, 0.1f * r);
            Hardware.Turned(cyl, new Vector3(x, py, zc + 0.92f * r), Vector3.UnitZ, Cell.Anodize, 20, (0f, 0f), (0.38f * r, 0f), (0.38f * r, 0.28f * r), (0f, 0.28f * r));
            var portTop = new Vector3(x, py, zc + 1.2f * r);
            BakeDetail.LineEnd(cyl, portTop + Vector3.UnitZ * 0.5f, -Vector3.UnitZ, lineR);
            float armTop = st.ClampZ + 0.45f;
            BakeDetail.Line(cyl, new[] { portTop + Vector3.UnitZ * 0.5f, new Vector3(x, py, armTop + 0.5f), new Vector3(x + 0.6f * r, py, armTop + 0.5f) }, lineR, Cell.Steel);
            BakeDetail.LineEnd(cyl, new Vector3(x + 0.6f * r, py, armTop + 0.5f), Vector3.UnitX, lineR);
        }

        // ---- Position transducer under the case: body, connector, lead.
        var tz = zc - caseHalfZ;
        Hardware.Turned(cyl, new Vector3(caseX1 + 0.5f * r, 0.55f * r, tz), -Vector3.UnitZ, Cell.DarkMetal, 20,
            (0f, 0f), (0.36f * r, 0f), (0.36f * r, 0.9f * r), (0.3f * r, 1.0f * r), (0f, 1.0f * r));
        if (Lod.Bake)
        {
            Hardware.Turned(cyl, new Vector3(caseX1 + 0.5f * r, 0.55f * r, tz - 1.0f * r), -Vector3.UnitZ, Cell.DarkMetal, 16,
                (0f, 0f), (0.22f * r, 0f), (0.24f * r, 0.15f * r), (0.24f * r, 0.45f * r), (0f, 0.45f * r));
            BakeDetail.Line(cyl, new[] { new Vector3(caseX1 + 0.5f * r, 0.55f * r, tz - 1.45f * r), new Vector3(caseX1 + 0.5f * r, 0.55f * r, tz - 1.9f * r),
                new Vector3(caseX1 - 0.6f * r, 0.55f * r, tz - 1.9f * r) }, 0.08f * r + 0.03f, Cell.Rubber, 0.4f * r, 10);
        }

        // ---- Bracket: an arm out from the clamp ring above the collar, dropping to the case's flange.
        float armX0 = -cylR - 0.2f, armX1 = caseX1 + 0.1f * r, armZ = st.ClampZ;
        float dropX0 = caseX1 + 0.1f * r, dropX1 = caseX0 - 0.1f, dropZ0 = zc + caseHalfZ + flT, dropZ1 = armZ - 0.45f;
        foreach (float sy in new[] { -1f, 1f })
        {
            float wy = sy * 0.95f * r;
            Prims.Box(cyl, new Vector3((armX0 + armX1) / 2f, wy, armZ) * K, new Vector3((armX0 - armX1) / 2f, 0.16f * r + 0.06f, 0.45f) * K, Quaternion.Identity, Cell.Primer);
            if (dropZ1 > dropZ0 + 0.1f)
                Prims.Box(cyl, new Vector3((dropX0 + dropX1) / 2f, wy, (dropZ0 + dropZ1) / 2f) * K, new Vector3((dropX1 - dropX0) / 2f, 0.16f * r + 0.06f, (dropZ1 - dropZ0) / 2f) * K, Quaternion.Identity, Cell.Primer);
        }
        // Foot plate under the drops, on the flange.
        Prims.Box(cyl, new Vector3((dropX0 + dropX1) / 2f, 0f, dropZ0 + 0.1f) * K, new Vector3((dropX1 - dropX0) / 2f, 1.15f * r, 0.1f) * K, Quaternion.Identity, Cell.Primer);

        // ---- Clamp ring, split on the side away from the bracket, two pinch bolts.
        Hardware.Turned(cyl, new Vector3(0f, 0f, armZ - 0.45f), Vector3.UnitZ, Cell.Primer, 48,
            (cylR, 0f), (cylR + 0.3f, 0f), (cylR + 0.3f, 0.9f), (cylR, 0.9f), (cylR, 0f));
        var cb = Hardware.Nearest(MathF.Max(0.25f, 0.1f * cylR));
        float lugT = 0.9f * cb.D, lugLen = cb.HeadAF + 0.3f;
        foreach (float sy in new[] { -1f, 1f })
            Prims.Box(cyl, new Vector3(cylR + 0.15f + lugLen / 2f, sy * (0.05f + lugT / 2f), armZ) * K, new Vector3(lugLen / 2f + 0.15f, lugT / 2f, 0.42f) * K, Quaternion.Identity, Cell.Primer);
        foreach (float dz in new[] { -0.2f, 0.2f })
        {
            BakeDetail.FaceBolt(cyl, new Vector3(cylR + 0.3f + 0.45f * lugLen, -(0.05f + lugT), armZ + dz), -Vector3.UnitY, cb);
            BakeDetail.FaceNut(cyl, new Vector3(cylR + 0.3f + 0.45f * lugLen, 0.05f + lugT, armZ + dz), Vector3.UnitY, cb);
        }
        return new List<Piece> { collar };
    }

    /// <summary>Stroke fraction 0 (fully extended) to 1 (fully compressed), steered <paramref name="steerDeg"/> (left positive).</summary>
    public static Dictionary<string, PiecePose> Pose(OleoSpec s, double compression, double steerDeg)
    {
        var p = Pose(s, compression);
        if (s.SteerDeg <= 0) return p;
        float a = (float)(Math.Clamp(steerDeg, -s.SteerDeg, s.SteerDeg) * Math.PI / 180);
        var q = Rot.AboutZ(a);
        foreach (string n in new[] { "OleoPiston", "UpperLink", "LowerLink", "UpperPin", "LowerPin", "ApexPin" })
            p[n] = new PiecePose(Vector3.Transform(p[n].Position, q), q * p[n].Rotation);
        p["SteerCollar"] = new PiecePose(Vector3.Zero, q);
        return p;
    }

    /// <summary>Stroke fraction 0 (fully extended) to 1 (fully compressed).</summary>
    public static Dictionary<string, PiecePose> Pose(OleoSpec s, double compression)
    {
        var g = Plan(s);
        var p = TorqueLinks.Pose(g.Links, compression);
        p["OleoCylinder"] = p["StrutCylinder"];
        p["OleoPiston"] = p["StrutPiston"];
        p.Remove("StrutCylinder");
        p.Remove("StrutPiston");
        return p;
    }
}
