using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>Parts 5, 6, 7 and 12: the sizing rules and the linkage geometry, at every size.</summary>
public class PartsTests
{
    private const float K = HydraulicSpec.InchF;

    [Theory]
    [InlineData(3, 0.375, 0.25)]     // AN3: 3/8 across flats; AN310-3 nut 1/4 tall
    [InlineData(6, 0.5625, 0.4375)]  // AN6: 9/16 across flats (sellers' 13/32 nut height is within 1/32)
    [InlineData(8, 0.75, 0.5625)]    // AN8: 3/4 across flats, AN310-8 nut 0.546-0.578 tall
    public void AnSizesMatchThePublishedPoints(int dash, double af, double nutH)
    {
        var s = Hardware.An.Single(a => a.Dash == dash);
        Assert.Equal(af, s.HeadAF, 3);
        Assert.Equal(nutH, s.NutH, 2);
    }

    [Theory]
    [InlineData(0.19, 3)]
    [InlineData(0.3, 5)]
    [InlineData(0.75, 12)]
    [InlineData(0.8, 14)]
    [InlineData(9.0, 20)]
    public void NearestBoltIsTheSmallestThatIsBigEnough(double d, int dash) => Assert.Equal(dash, Hardware.Nearest(d).Dash);

    [Fact]
    public void HullDropsInteriorPointsAndRunsCounterClockwise()
    {
        var h = Prims.Hull(new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), new Vector2(0.5f, 0.5f) });
        Assert.Equal(4, h.Count);
        float area = 0;
        for (int i = 0; i < h.Count; i++) area += h[i].X * h[(i + 1) % h.Count].Y - h[(i + 1) % h.Count].X * h[i].Y;
        Assert.True(area > 0);
    }

    [Theory]
    [InlineData(0.19)]
    [InlineData(0.75)]
    [InlineData(2.0)]
    [InlineData(5.0)]
    public void LugProportionsHoldAtEverySize(double pin)
    {
        var l = Structure.Lug((float)pin);
        Assert.True(l.Hole > l.Pin);
        Assert.True(l.R >= l.Hole * 0.99f, "edge distance e/D >= 1");
        Assert.True(l.Pin / l.T <= 5f, "D/t inside the Melcon-Hoblit chart range");
        Assert.True(l.FlangeOD < 2f * l.R && l.FlangeOD > l.Hole);
        Assert.True(l.Gap > l.T);
    }

    public static IEnumerable<object[]> PinSizes() => new[] { 0.19, 0.375, 0.75, 1.0, 2.0, 4.0 }.Select(d => new object[] { d });

    [Theory]
    [MemberData(nameof(PinSizes))]
    public void HingeBuildsCleanlyAndScalesWithItsPin(double pin)
    {
        var pieces = HingeFitting.Build(new HingeSpec(pin));
        foreach (Piece p in pieces)
        {
            Assert.True(p.VertexCount > 0);
            Assert.All(p.Positions, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)));
            Assert.All(p.Normals, n => Assert.InRange(n.Length(), 0.99f, 1.01f));
        }
        var (min, max) = pieces[0].Bounds();
        float height = (max.Z - min.Z) / K;
        Assert.InRange(height / (float)Math.Max(pin, 0.3), 2f, 12f);
    }

    [Fact]
    public void BoltPinsStopAtThreeQuartersAndGearPinsTakeOver()
    {
        int Count(double d) => HingeFitting.Build(new HingeSpec(d)).Single(p => p.Name == "Pin").VertexCount;
        Assert.True(Count(1.0) > Count(0.75), "a gear pin has its keeper, cap and through-bolt");
    }

    public static IEnumerable<object[]> TorqueSpecs() => new[]
    {
        new TorqueLinkSpec(5, 0.375, 0.3125), new TorqueLinkSpec(9, 0.75, 0.625), new TorqueLinkSpec(20, 1.75, 1.5),
        new TorqueLinkSpec(12, 1.0, 0.75, BaseWidth: 3, Stroke: 8),
    }.Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(TorqueSpecs))]
    public void TorqueLinksKeepTheirLengthOverTheStroke(TorqueLinkSpec s)
    {
        for (int i = 0; i <= 20; i++)
        {
            var p = TorqueLinks.Pose(s, i / 20.0);
            Vector3 u = p["UpperLink"].Position / K, l = p["LowerLink"].Position / K, a = p["ApexPin"].Position / K;
            Assert.InRange(Vector3.Distance(u, a), s.L - 1e-3f, s.L + 1e-3f);
            Assert.InRange(Vector3.Distance(l, a), s.L - 1e-3f, s.L + 1e-3f);
            // The upper link's +X really points at the apex.
            Vector3 dir = Vector3.Transform(Vector3.UnitX, p["UpperLink"].Rotation);
            Assert.True(Vector3.Dot(dir, Vector3.Normalize(a - u)) > 0.9999f);
            // The piston's collar pin moves with the piston.
            Assert.InRange(p["StrutPiston"].Position.Z / K - l.Z, -1e-3f, 1e-3f);
        }
        Assert.True(TorqueLinks.Plan(s).MinApexDeg > 20f);
    }

    public static IEnumerable<object[]> BraceSpecs() => new[]
    {
        new DragBraceSpec(14, 13, 0.375, 0.3125, 0.3125, 0, Structure.Section.Tube), new DragBraceSpec(24, 22, 0.75, 0.625, 0.625),
        new DragBraceSpec(50, 46, 2.0, 1.75, 1.75), new DragBraceSpec(30, 36, 1.0, 1.0, 1.0, OverCentreDeg: 5, FoldDeg: 120, BraceAngleDeg: 40),
    }.Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(BraceSpecs))]
    public void BraceArmsKeepTheirLengthsAndTheStrutPinStaysOnItsCircle(DragBraceSpec s)
    {
        var g = DragBrace.Plan(s);
        float rb = g.BLock.Length();
        for (double d = -s.OverCentreDeg; d <= s.FoldDeg; d += 2.5)
        {
            var p = DragBrace.Pose(s, d);
            Vector3 a = p["UpperArm"].Position / K, k = p["KneePin"].Position / K, b = p["LowerArm"].Position / K;
            Assert.InRange(Vector3.Distance(a, k), s.Lu - 2e-3f, s.Lu + 2e-3f);
            Assert.InRange(Vector3.Distance(b, k), s.Ll - 2e-3f, s.Ll + 2e-3f);
            Assert.InRange(b.Length(), rb - 2e-3f, rb + 2e-3f);
            Assert.Equal(b, Vector3.Transform(g.BLock, p["Strut"].Rotation), new Vec3Close(2e-3f));
        }
    }

    [Theory]
    [MemberData(nameof(BraceSpecs))]
    public void LockedKneeSitsPastStraightOnTheStopSide(DragBraceSpec s)
    {
        var g = DragBrace.Plan(s);
        float Side(double d)
        {
            var p = DragBrace.Pose(s, d);
            Vector3 a = p["UpperArm"].Position / K, k = p["KneePin"].Position / K, b = p["LowerArm"].Position / K;
            Vector3 n = Vector3.Normalize(Vector3.Cross(b - a, Vector3.UnitY));
            float side = Vector3.Dot(k - a, n);
            return Vector3.Dot(n, g.FoldNormal) >= 0 ? side : -side;
        }
        Assert.True(Side(-s.OverCentreDeg) < 0f, "locked: knee past centre, away from the fold side");
        Assert.True(Side(s.FoldDeg / 2) > 0f, "folding: knee on the fold side");
        Assert.True(g.StopGap > 0f && g.StopGap < 0.25f * g.Knee.R);
    }

    public static IEnumerable<object[]> TrailSpecs() => new[] { new TrailingLinkSpec(8, 0.5), new TrailingLinkSpec(16, 1.0), new TrailingLinkSpec(30, 2.0), new TrailingLinkSpec(12, 0.75, ExtendedDeg: 40, CompressedDeg: 0) }
        .Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(TrailSpecs))]
    public void TrailingShockStaysInsideItsRangeAndKeepsItsRodIn(TrailingLinkSpec s)
    {
        var g = TrailingLink.Plan(s);
        Assert.True(g.ShortLen >= 2.2f * (g.LongLen - g.ShortLen) + 4f * g.Shock.R - 1e-3f, "rod overlap rule");
        for (int i = 0; i <= 20; i++)
        {
            var p = TrailingLink.Pose(s, i / 20.0);
            float len = Vector3.Distance(p["ShockTopPin"].Position, p["ShockArmPin"].Position) / K;
            Assert.InRange(len, g.ShortLen - 1e-3f, g.LongLen + 1e-3f);
            // Body and piston point at each other's eye.
            Vector3 dir = Vector3.Transform(Vector3.UnitX, p["ShockBody"].Rotation);
            Assert.True(Vector3.Dot(dir, Vector3.Normalize(p["ShockArmPin"].Position - p["ShockTopPin"].Position)) > 0.9999f);
        }
    }

    public static IEnumerable<object[]> BogieSpecs() => new[] { new BogieSpec(22, 2, 1.25), new BogieSpec(45, 2, 2.5), new BogieSpec(57, 3, 4.0), new BogieSpec(60, 2, 3.0, PitchDeg: 20) }
        .Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(BogieSpecs))]
    public void BogieTrimmerStaysInsideItsRange(BogieSpec s)
    {
        var g = BogieBeam.Plan(s);
        Assert.True(g.TrimShort >= 2.2f * (g.TrimLong - g.TrimShort) + 4f * g.Trim.R - 1e-3f, "rod overlap rule");
        for (double d = -s.PitchDeg; d <= s.PitchDeg; d += 1)
        {
            var p = BogieBeam.Pose(s, d);
            float len = Vector3.Distance(p["TrimTopPin"].Position, p["TrimBeamPin"].Position) / K;
            Assert.InRange(len, g.TrimShort - 1e-3f, g.TrimLong + 1e-3f);
        }
        Assert.Equal(s.Axles, s.AxleX.Length);
    }

    [Fact]
    public void BigAxlesGetNutsToMatch()
    {
        var n = Hardware.SizeFor(5.0);
        Assert.Equal(5.0f, n.D, 3);
        Assert.True(n.NutAF > 5.0f && n.NutH > 5.0f);
        Assert.Equal(12, Hardware.SizeFor(0.75).Dash);
    }

    public static IEnumerable<object[]> OleoSpecs() => new[] { new OleoSpec(900, 5, 300), new OleoSpec(12000, 12, 1500), new OleoSpec(100000, 24, 2000), new OleoSpec(3000, 8, 800) }
        .Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(OleoSpecs))]
    public void OleoCarriesItsLoadAndKeepsItsPistonInside(OleoSpec s)
    {
        float area = MathF.PI * s.PistonD * s.PistonD / 4f;
        Assert.InRange(area * (float)s.StaticPressure, (float)s.StaticLoad * 0.999f, (float)s.StaticLoad * 1.001f);
        var g = OleoStrut.Plan(s);
        foreach (double c in new[] { 0.0, 0.5, 1.0 })
        {
            var p = OleoStrut.Pose(s, c);
            float pistonTop = p["OleoPiston"].Position.Z / K + g.PistonTopLocal;
            Assert.True(pistonTop < g.CylTop - 0.5f * s.PistonD, "piston top bearing stays under the top cap");
            Assert.True(pistonTop - g.Gland >= s.Overlap - 1e-3f, "bearings never closer than the overlap");
        }
    }

    [Theory]
    [InlineData(2.25, 1.0)]
    [InlineData(3.5, 1.5)]
    [InlineData(1.75, 0.8)]
    public void SteeringDamperAndBungeesStayInRange(double strut, double wheel)
    {
        var s = new NoseSteerSpec(strut, wheel);
        var g = NoseSteering.Plan(s);
        for (double d = -s.SteerDeg; d <= s.SteerDeg; d += 1)
        {
            var p = NoseSteering.Pose(s, d);
            float dl = Vector3.Distance(p["DamperFixPin"].Position, p["DamperArmPin"].Position) / K;
            Assert.InRange(dl, g.DamperShort - 1e-3f, g.DamperLong + 1e-3f);
            foreach (string t in new[] { "L", "R" })
            {
                float bl = Vector3.Distance(p[$"Bungee{t}HornPin"].Position, p[$"Bungee{t}AnchorPin"].Position) / K;
                Assert.InRange(bl, g.BungeeShort - 1e-3f, g.BungeeLong + 1e-3f);
            }
        }
    }

    [Theory]
    [InlineData(3.0, 20)]
    [InlineData(4.5, 24)]
    public void TwistKnuckleLaysTheWheelFlatWhenStowed(double d, int teeth)
    {
        var s = new TwistSpec(d, teeth);
        Vector3 Axle(double deg) => Vector3.Transform(Vector3.UnitY, TwistKnuckle.Pose(s, deg)["Tyre"].Rotation);
        Assert.True(MathF.Abs(Axle(0).Y) > 0.9999f, "down: axle sideways");
        Assert.True(MathF.Abs(Axle(90).Z) > 0.9999f, "stowed: axle vertical, wheel flat");
        Vector3 leg = Vector3.Transform(-Vector3.UnitZ, TwistKnuckle.Pose(s, 90)["KnuckleLeg"].Rotation);
        Assert.True(MathF.Abs(leg.X) > 0.9999f, "stowed: leg horizontal, fore and aft");
    }

    private sealed class Vec3Close(float tol) : IEqualityComparer<Vector3>
    {
        public bool Equals(Vector3 x, Vector3 y) => Vector3.Distance(x, y) <= tol;
        public int GetHashCode(Vector3 v) => 0;
    }
}
