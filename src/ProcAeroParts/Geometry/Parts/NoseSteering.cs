using System.Numerics;

namespace ProcAeroParts.Geometry.Parts;

/// <summary>
/// Part 9 (docs/parts/09_nose_steering.md): light-aircraft nose steering, Cessna style. A steering
/// collar turns round the fixed strut cylinder and carries the fork (with the part 2 nose wheel), a
/// clevis arm for the shimmy damper and two horns for the steering bungees. The shimmy damper, a small
/// hydraulic cylinder, runs from a bracket clamped to the strut to the collar's arm; the bungees
/// (spring cartridges from the rudder pedals) run forward from the horns to clevis fittings on a
/// stand-in firewall. Pins stand vertical. Sized by the strut diameter and a wheel scale.
/// </summary>
public sealed record NoseSteerSpec(double StrutDia = 2.25, double WheelScale = 1.0, double SteerDeg = 25, double Trail = 0);

public static class NoseSteering
{
    private const float K = HydraulicSpec.InchF;
    private static readonly Matrix4x4 PinUp = Matrix4x4.CreateRotationX(MathF.PI / 2f);

    /// <summary>Pins along Y, heading +X, built at the origin, then stood up and turned to <paramref name="heading"/> at <paramref name="at"/> (inches).</summary>
    private static Matrix4x4 Place(float heading, Vector3 at) =>
        PinUp * Matrix4x4.CreateRotationZ(heading) * Matrix4x4.CreateTranslation(at * K);

    private static void Merge(Piece dst, Piece src, Matrix4x4 m)
    {
        src.Transform(m);
        dst.Append(src);
    }

    private static Piece Temp() => new() { Name = "tmp", Pool = Pool.Reference };

    public sealed record Layout(NoseSteerSpec S, WheelSpec Wheel, float R, float Trail, float AxleOuter, float YokeBottom, float YokeTop,
        float Zb, float Zd, float Ra, Structure.LugSize Eye, Vector3 DamperFix, float DamperShort, float DamperLong, float DamperR,
        float AnchorX, float BungeeShort, float BungeeLong, float BungeeR);

    private static WheelSpec Scaled(WheelSpec w, double k) => k == 1.0 ? w : w with
    {
        TyreOD = w.TyreOD * k, SectionWidth = w.SectionWidth * k, ShoulderDia = w.ShoulderDia * k, ShoulderWidth = w.ShoulderWidth * k,
        StaticLoadedRadius = w.StaticLoadedRadius * k, RimDia = w.RimDia * k, FlangeSpacing = w.FlangeSpacing * k, FlangeHeight = w.FlangeHeight * k,
        LedgeWidth = w.LedgeWidth * k, GrooveWidth = w.GrooveWidth * k, GrooveDepth = w.GrooveDepth * k, HubDia = w.HubDia * k, HubWidth = w.HubWidth * k,
        AxleDia = w.AxleDia * k, TieBoltCircle = w.TieBoltCircle * k, TieBoltDia = w.TieBoltDia * k, ForkLeg = w.ForkLeg * k,
    };

    private static float Snap(float d) => MathF.Round(d * 16f) / 16f;

    public static Vector3 Horn(Layout g, float sideSign, double deg)
    {
        float a = (float)((sideSign * 90 + deg) * Math.PI / 180);
        return new Vector3(g.Ra * MathF.Cos(a), g.Ra * MathF.Sin(a), g.Zb);
    }

    public static Vector3 DamperArm(Layout g, double deg)
    {
        float a = (float)((90 + deg) * Math.PI / 180);
        return new Vector3(g.Ra * MathF.Cos(a), g.Ra * MathF.Sin(a), g.Zd);
    }

    public static Layout Plan(NoseSteerSpec s)
    {
        var w = Scaled(WheelSpec.Nose500x5, s.WheelScale);
        float D = (float)s.StrutDia, R = D / 2f, rw = (float)w.TyreOD / 2f;
        float trail = s.Trail > 0 ? (float)s.Trail : 0.12f * rw;
        float axleOuter = (float)w.HubWidth / 2f + 0.77f * (float)s.WheelScale;
        float yokeBottom = rw + 0.6f, yokeTop = yokeBottom + 0.5f * D;
        float zb = yokeTop + 1.6f * D, zd = zb + 1.4f * D;
        var eye = Structure.Lug(Snap(MathF.Max(0.25f, 0.12f * D)));
        float ra = R + 0.18f * D + 1.4f * eye.R;
        var tmp = new Layout(s, w, R, trail, axleOuter, yokeBottom, yokeTop, zb, zd, ra, eye, default, 0, 0, 0, 0, 0, 0, 0);
        double S = s.SteerDeg;
        (float, float) Range(Func<double, Vector3> moving, Vector3 fix)
        {
            float lo = float.MaxValue, hi = 0f;
            foreach (double d in new[] { -S, -S / 2, 0, S / 2, S })
            {
                float l = Vector3.Distance(fix, moving(d));
                lo = MathF.Min(lo, l);
                hi = MathF.Max(hi, l);
            }
            return (lo, hi);
        }
        var (fix, dLo, dHi) = Structure.PlaceTelescope(new Vector3(-2f * D, ra, zd), new Vector3(-0.1f * D, 0f, 0f), f => Range(d => DamperArm(tmp, d), f), eye);
        var (anc, bLo, bHi) = Structure.PlaceTelescope(new Vector3(2.5f * D, ra, zb), new Vector3(0.1f * D, 0f, 0f), f => Range(d => Horn(tmp, 1f, d), f), eye);
        return tmp with
        {
            DamperFix = fix, DamperShort = dLo, DamperLong = dHi, DamperR = MathF.Max(1.15f * eye.R, 0.2f * D),
            AnchorX = anc.X, BungeeShort = bLo, BungeeLong = bHi, BungeeR = MathF.Max(1.15f * eye.R, 0.22f * D),
        };
    }

    public static List<Piece> Build(NoseSteerSpec s)
    {
        var g = Plan(s);
        float D = (float)s.StrutDia, R = g.R, wall = 0.18f * D;
        var eye = g.Eye;

        // ---- Fixed strut cylinder, the damper bracket clamped to it.
        var strut = new Piece { Name = "NoseStrut", Pool = Pool.Reference };
        float cylBottom = g.Zb - 0.6f * D, top = g.Zd + 5f * D;
        Hardware.Turned(strut, new Vector3(0f, 0f, cylBottom), Vector3.UnitZ, Cell.StrutPaint, 48,
            (0.72f * R, 0f), (R, 0f), (R, top - cylBottom), (0f, top - cylBottom));
        float clamp0 = g.Zd + 0.62f * D, clamp1 = clamp0 + 0.5f * D;
        Hardware.Turned(strut, new Vector3(0f, 0f, clamp0), Vector3.UnitZ, Cell.DarkMetal, 48,
            (R, 0f), (R + wall, 0f), (R + wall, clamp1 - clamp0), (R, clamp1 - clamp0));
        // Clamp bolts on the split.
        var cb = Hardware.Nearest(0.19);
        foreach (float z in new[] { clamp0 + 0.15f * D, clamp1 - 0.15f * D })
            Hardware.Bolt(strut, new Vector3(-R - wall, -0.6f * R, z), Vector3.UnitY, cb, 1.2f * R);
        Vector3 pf = g.DamperFix;
        float postT = 0.35f * D, postX = pf.X - 1.3f * eye.R - postT / 2f, armZ = (clamp0 + clamp1) / 2f;
        Prims.Beam(strut, new Vector3(-0.5f * R, 0.3f * R, armZ) * K, new Vector3(postX, pf.Y, armZ) * K, 0.18f * D * K, 0.25f * D * K, Vector3.UnitZ, Cell.DarkMetal);
        float earBottom = g.Zd - eye.Gap / 2f - eye.Ear;
        Prims.Box(strut, new Vector3(postX, pf.Y, (earBottom + armZ + 0.18f * D) / 2f) * K,
            new Vector3(postT / 2f, eye.R, (armZ + 0.18f * D - earBottom) / 2f) * K, Quaternion.Identity, Cell.DarkMetal);
        var ears = Temp();
        Structure.ClevisEars(ears, Vector2.Zero, eye, eye.Gap, Structure.Neck(-Vector2.UnitX, 1.3f * eye.R + postT / 2f, 0.9f * eye.R), Cell.DarkMetal);
        Merge(strut, ears, Place(0f, pf));

        // ---- Steering collar and fork: one turning assembly.
        var fork = new Piece { Name = "SteerFork", Pool = Pool.Reference };
        float c0 = g.Zb - 0.5f * D, c1 = g.Zd + 0.5f * D;
        Hardware.Turned(fork, new Vector3(0f, 0f, c0), Vector3.UnitZ, Cell.StrutPaint, 48,
            (R, 0f), (R + wall, 0f), (R + wall, c1 - c0), (R, c1 - c0));
        void ArmClevis(float headingDeg, float z)
        {
            var t = Temp();
            float a = headingDeg * MathF.PI / 180f;
            Structure.ClevisEars(t, Vector2.Zero, eye, eye.Gap, Structure.Neck(-Vector2.UnitX, g.Ra - R - 0.5f * wall, 0.9f * eye.R), Cell.StrutPaint);
            Merge(fork, t, Place(a, new Vector3(g.Ra * MathF.Cos(a), g.Ra * MathF.Sin(a), z)));
        }
        ArmClevis(90f, g.Zd);
        ArmClevis(90f, g.Zb);
        ArmClevis(-90f, g.Zb);
        // Chrome piston down to the yoke, the yoke, two fork legs to the axle.
        Hardware.TurnedSmooth(fork, new Vector3(0f, 0f, g.YokeTop - 0.2f), Vector3.UnitZ, Cell.Chrome, 40,
            (0f, 0f), (0.72f * R, 0.001f), (0.72f * R, cylBottom + 0.5f * D - g.YokeTop + 0.2f), (0f, cylBottom + 0.5f * D - g.YokeTop + 0.201f));
        float tf = (float)g.Wheel.ForkLeg, legY = g.AxleOuter + tf;
        Prims.Box(fork, new Vector3(-g.Trail / 2f, 0f, (g.YokeBottom + g.YokeTop) / 2f) * K,
            new Vector3(g.Trail / 2f + 0.6f * D, legY, (g.YokeTop - g.YokeBottom) / 2f) * K, Quaternion.Identity, Cell.StrutPaint);
        var axleLug = Structure.Lug((float)g.Wheel.AxleDia) with { Hole = (float)g.Wheel.AxleDia + 0.01f };
        // Leg tops under the yoke, relative to the axle hole.
        var legTop = new[] { new Vector2(-0.45f * D + g.Trail, g.YokeBottom + 0.1f), new Vector2(0.45f * D + g.Trail, g.YokeBottom + 0.1f) };
        foreach (float sy in new[] { -1f, 1f })
        {
            float y0 = sy * g.AxleOuter, y1 = sy * legY;
            Structure.Plate(fork, new Vector2(-g.Trail, 0f), axleLug, MathF.Min(y0, y1), MathF.Max(y0, y1), legTop, Cell.StrutPaint, 1.1f * (float)g.Wheel.AxleDia + 0.25f);
        }

        // ---- Shimmy damper and bungees: telescopes stood up so their pins are vertical.
        Piece Up(Piece p) { p.Transform(PinUp); return p; }
        var dBody = new Piece { Name = "DamperBody", Pool = Pool.Reference };
        var dRod = new Piece { Name = "DamperRod", Pool = Pool.Reference };
        Structure.Telescope(dBody, dRod, eye, g.DamperShort, g.DamperR, 0.45f * g.DamperR, Cell.Anodize, valve: false);
        var parts = new List<Piece> { strut, fork, Up(dBody), Up(dRod) };
        foreach (var (side, tag) in new[] { (1f, "L"), (-1f, "R") })
        {
            var b = new Piece { Name = $"Bungee{tag}Body", Pool = Pool.Reference };
            var r = new Piece { Name = $"Bungee{tag}Rod", Pool = Pool.Reference };
            Structure.Telescope(b, r, eye, g.BungeeShort, g.BungeeR, 0.5f * g.BungeeR, Cell.StrutPaint, valve: false);
            parts.Add(Up(b));
            parts.Add(Up(r));
        }

        // ---- Firewall (stand-in) with a part 7 clevis fitting for each bungee.
        var fw = new Piece { Name = "Firewall", Pool = Pool.Reference };
        var hg = HingeFitting.Plan(new HingeSpec(eye.Pin));
        foreach (float sy in new[] { 1f, -1f })
        {
            // No grease fittings: on an anchor they would point straight down the bungee.
            var c = HingeFitting.Clevis(hg, "tmp", grease: false);
            Merge(fw, c, PinUp * Matrix4x4.CreateRotationZ(-MathF.PI / 2f) * Matrix4x4.CreateTranslation(new Vector3(g.AnchorX, sy * g.Ra, g.Zb) * K));
        }
        float fwX = g.AnchorX + hg.Height + hg.BaseT;
        Prims.Box(fw, new Vector3(fwX + 0.04f, 0f, (g.Zb + g.Zd) / 2f) * K, new Vector3(0.04f, g.Ra + 2.5f * D, 1.8f * D) * K, Quaternion.Identity, Cell.Primer);
        parts.Add(fw);

        // ---- Pins, all vertical.
        Piece Pin(string name)
        {
            var p = new Piece { Name = name, Pool = Pool.Reference };
            float o = eye.Gap / 2f + eye.Ear;
            Hardware.Pin(p, new Vector3(0f, -o, 0f), Vector3.UnitY, 2f * o, eye.Pin, -Vector3.UnitZ);
            return Up(p);
        }
        parts.AddRange(new[] { Pin("DamperFixPin"), Pin("DamperArmPin"), Pin("BungeeLHornPin"), Pin("BungeeRHornPin"), Pin("BungeeLAnchorPin"), Pin("BungeeRAnchorPin") });

        // ---- The nose wheel (part 2) in the fork.
        parts.AddRange(AircraftWheel.Build(g.Wheel));
        return parts;
    }

    /// <summary>Steered <paramref name="deg"/> (positive turns the wheel's front toward +Y).</summary>
    public static Dictionary<string, PiecePose> Pose(NoseSteerSpec s, double deg)
    {
        var g = Plan(s);
        var q = Rot.AboutZ((float)(deg * Math.PI / 180));
        Quaternion Toward(Vector3 from, Vector3 to) => Rot.AboutZ(MathF.Atan2(to.Y - from.Y, to.X - from.X));
        var p = new Dictionary<string, PiecePose>
        {
            ["NoseStrut"] = PiecePose.At(Vector3.Zero),
            ["Firewall"] = PiecePose.At(Vector3.Zero),
            ["SteerFork"] = new PiecePose(Vector3.Zero, q),
        };
        Vector3 pm = DamperArm(g, deg);
        p["DamperBody"] = new PiecePose(g.DamperFix * K, Toward(g.DamperFix, pm));
        p["DamperRod"] = new PiecePose(pm * K, Toward(pm, g.DamperFix));
        p["DamperFixPin"] = PiecePose.At(g.DamperFix * K);
        p["DamperArmPin"] = new PiecePose(pm * K, q);
        foreach (var (side, tag) in new[] { (1f, "L"), (-1f, "R") })
        {
            Vector3 h = Horn(g, side, deg), a = new(g.AnchorX, side * g.Ra, g.Zb);
            p[$"Bungee{tag}Body"] = new PiecePose(a * K, Toward(a, h));
            p[$"Bungee{tag}Rod"] = new PiecePose(h * K, Toward(h, a));
            p[$"Bungee{tag}HornPin"] = new PiecePose(h * K, q);
            p[$"Bungee{tag}AnchorPin"] = PiecePose.At(a * K);
        }
        var wheelAt = Vector3.Transform(new Vector3(-g.Trail, 0f, 0f), q) * K;
        foreach (string n in new[] { "Tyre", "WheelOutboard", "WheelInboard", "WheelHardware", "Axle" }) p[n] = new PiecePose(wheelAt, q);
        return p;
    }
}
