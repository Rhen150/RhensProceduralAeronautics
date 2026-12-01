using System.Numerics;
using ProcAeroParts.Geometry;
using Xunit;

namespace ProcAeroParts.Tests;

public class FoldingGearTests
{
    public static IEnumerable<object[]> Shapes()
    {
        foreach (GearStyle style in Enum.GetValues<GearStyle>())
        foreach (WheelLayout layout in style == GearStyle.BogieAft ? new[] { WheelLayout.Bogie4, WheelLayout.Bogie6 } : new[] { WheelLayout.Single, WheelLayout.Twin })
        foreach (double len in new[] { 0.5, 1.6, 6.0 })
        foreach (double d in new[] { 0.2, 0.8, 2.0 })
            yield return new object[] { new FoldingGearShape(style, len, d, 0.3, Layout: layout) };
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void EveryLinkKeepsItsLengthThroughTheFold(FoldingGearShape shape)
    {
        var g = new FoldingGear(shape);
        float tol = 1e-3f * g.L + 1e-4f;
        for (int i = 0; i <= 60; i++)
        {
            float f = i / 60f;
            var st = g.Solve(f);
            Assert.InRange(Vector3.Distance(g.BraceAnchor, st.BraceK) - g.Brace1, -tol, tol);
            Assert.InRange(Vector3.Distance(st.BraceK, st.BraceB) - g.Brace2, -tol, tol);
            // The actuator's rod stays inside its barrel and never pokes past the barrel's anchor.
            float span = Vector3.Distance(g.ActAnchor, st.ActD);
            Assert.InRange(span - g.ActRod, 0f, g.ActBarrel);
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void KneesMoveSmoothlyAndNeverFlip(FoldingGearShape shape)
    {
        // Between two samples 1/400 of the fold apart, no knee may jump: a flip across the brace's
        // line moves it by about twice the knee's height in one step.
        var g = new FoldingGear(shape);
        float worst = 0f;
        var prev = g.Solve(0f);
        for (int i = 1; i <= 400; i++)
        {
            var st = g.Solve(i / 400f);
            worst = MathF.Max(worst, Vector3.Distance(st.BraceK, prev.BraceK));
            prev = st;
        }
        // The knee travels at most about the brace's length over the whole fold; a step is a
        // small fraction of that.
        Assert.True(worst < 0.05f * (g.Brace1 + g.Brace2), $"brace knee jumped {worst:F3} m in one step");

        float worstT = 0f;
        var p0 = g.Solve(0f, 0f);
        for (int i = 1; i <= 200; i++)
        {
            var st = g.Solve(0f, g.Travel * i / 200f);
            worstT = MathF.Max(worstT, Vector3.Distance(st.TorqueA, p0.TorqueA));
            p0 = st;
        }
        Assert.True(worstT < 0.05f * (g.Torque1 + g.Torque2), $"torque link knee jumped {worstT:F3} m in one step");
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void TorqueLinksAndShockStayConnectedThroughTheTravel(FoldingGearShape shape)
    {
        var g = new FoldingGear(shape);
        float tol = 1e-3f * g.L + 1e-4f;
        for (int i = 0; i <= 20; i++)
        {
            float c = g.Travel * i / 20f;
            var st = g.Solve(0f, c, 25f);
            if (shape.Style == GearStyle.TrailingLink)
            {
                float span = Vector3.Distance(st.ShockA, st.ShockB);
                Assert.InRange(span - g.ShockRod, 0f, g.ShockBarrel);
            }
            else
            {
                Assert.InRange(Vector3.Distance(st.TorqueU, st.TorqueA) - g.Torque1, -tol, tol);
                Assert.InRange(Vector3.Distance(st.TorqueA, st.TorqueP) - g.Torque2, -tol, tol);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void DownTheBraceIsLockedNearlyStraightAndStowedTheWheelsAreUp(FoldingGearShape shape)
    {
        var g = new FoldingGear(shape);
        var down = g.Solve(0f);
        Vector3 a = Vector3.Normalize(down.BraceK - g.BraceAnchor), b = Vector3.Normalize(down.BraceB - down.BraceK);
        Assert.True(Vector3.Dot(a, b) > MathF.Cos(10f * Rot.Deg), $"brace bent {MathF.Acos(Vector3.Dot(a, b)) / Rot.Deg:F1} deg with the gear down");

        var poseDown = g.Pose(0f);
        var poseUp = g.Pose(1f);
        // The axle's middle (a twin pair lying flat has one wheel lower than the other).
        Vector3 Axle(Dictionary<string, PiecePose> p) => p.Where(kv => kv.Key.StartsWith("Wheel")).Aggregate(Vector3.Zero, (a, kv) => a + kv.Value.Position) / p.Count(kv => kv.Key.StartsWith("Wheel"));
        // The twist-aft wheel stows flat beside the strut's side, so a big wheel on a short strut
        // rises less; containment in the stowed volume is checked separately.
        float rise = shape.Style == GearStyle.TwistAft ? 0.1f : 0.5f;
        Assert.True(Axle(poseUp).Z > Axle(poseDown).Z + rise * g.L, "stowed wheels are well up");
        foreach (var (name, p) in poseUp)
            Assert.True(float.IsFinite(p.Position.X) && float.IsFinite(p.Rotation.W), $"{name} not finite");
    }

    [Fact]
    public void TwistAftLaysTheWheelFlat()
    {
        var g = new FoldingGear(new FoldingGearShape(GearStyle.TwistAft));
        Quaternion q = g.Pose(1f)["Wheel"].Rotation;
        Vector3 axle = Vector3.Transform(Vector3.UnitY, q);
        Assert.True(MathF.Abs(axle.Z) > 0.95f, $"stowed axle {axle} should be vertical");
        // Gear down, the axle is level and across the craft.
        Vector3 axleDown = Vector3.Transform(Vector3.UnitY, g.Pose(0f)["Wheel"].Rotation);
        Assert.True(MathF.Abs(axleDown.Y) > 0.99f);
    }

    [Theory]
    [InlineData(GearStyle.NoseForward, 1, 0)]
    [InlineData(GearStyle.TrailingLink, 1, 0)]
    [InlineData(GearStyle.TwistAft, -1, 0)]
    [InlineData(GearStyle.BogieAft, -1, 0)]
    public void EachStyleFoldsTheWayItSays(GearStyle style, int sx, int sy)
    {
        var g = new FoldingGear(new FoldingGearShape(style));
        var up = g.Pose(1f);
        string wheel = up.ContainsKey("Wheel") ? "Wheel" : "Wheel1";
        Vector3 w = up[wheel].Position;
        if (sx != 0) Assert.Equal(sx, Math.Sign(w.X));
        if (sy != 0) Assert.True(Math.Sign(w.Y) == sy || MathF.Abs(w.Y) > 0.3f * g.L, $"wheel at {w}");
    }

    [Fact]
    public void MirroredGearIsTheMirrorImage()
    {
        var shape = new FoldingGearShape(GearStyle.BogieAft);
        var a = new FoldingGear(shape).Pose(0.6f, 0f);
        var b = new FoldingGear(shape with { Mirrored = true }).Pose(0.6f, 0f);
        foreach (var (name, p) in a)
            Assert.True(Vector3.Distance(p.Position * new Vector3(1, -1, 1), b[name].Position) < 1e-4f, name);
    }

    [Theory]
    [InlineData(GearStyle.NoseForward, WheelLayout.Default, 2)]
    [InlineData(GearStyle.NoseForward, WheelLayout.Single, 1)]
    [InlineData(GearStyle.TwistAft, WheelLayout.Default, 1)]
    [InlineData(GearStyle.TwistAft, WheelLayout.Twin, 2)]
    [InlineData(GearStyle.TrailingLink, WheelLayout.Single, 1)]
    [InlineData(GearStyle.TrailingLink, WheelLayout.Default, 2)]
    [InlineData(GearStyle.BogieAft, WheelLayout.Default, 4)]
    [InlineData(GearStyle.BogieAft, WheelLayout.Bogie6, 6)]
    [InlineData(GearStyle.BogieAft, WheelLayout.Single, 4)]
    [InlineData(GearStyle.NoseForward, WheelLayout.Bogie6, 2)]
    public void EachLayoutHasItsWheelCount(GearStyle style, WheelLayout layout, int wheels)
    {
        var shape = new FoldingGearShape(style, Layout: layout);
        var g = new FoldingGear(shape);
        Assert.Equal(wheels, shape.Wheels);
        Assert.Equal(wheels, g.Build().Count(p => p.Name.StartsWith("Wheel")));
        Assert.Equal(wheels, g.Pose().Count(kv => kv.Key.StartsWith("Wheel")));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void StowedGearAndMechanismSitInsideTheStowedVolume(FoldingGearShape shape)
    {
        var g = new FoldingGear(shape);
        var pod = g.Space;
        foreach (var (f, pts) in g.Sweep(13))
            foreach (Vector3 v in pts)
            {
                if (f < 0.999f && v.Z < pod.Bottom) continue; // hanging out of the slot while moving or down
                Assert.True(v.Z <= pod.Top + 1e-3f, $"f={f}: {v} above the pod top");
                Assert.True(v.Z >= pod.Bottom - 1e-3f, $"f={f}: {v} below the pod floor");
                float u = Vector3.Dot(v, g.Toward), w = MathF.Abs(Vector3.Dot(v, g.HingeAxis));
                Assert.InRange(u, pod.UMin - 1e-3f, pod.UMax + 1e-3f);
                Assert.True(w <= pod.HalfWidth + 1e-3f, $"f={f}: {v} outside the pod's side");
            }
        // Everything is under the skin (the pod's top is buried a little into the craft).
        Assert.True(g.Hinge.Z < 0f);
    }

    [Fact]
    public void VolumesNestTheOpeningInTheFloorAndTheDoorsBelowIt()
    {
        var g = new FoldingGear(new FoldingGearShape(GearStyle.BogieAft, Layout: WheelLayout.Bogie6));
        var v = g.Volumes().ToDictionary(x => x.Name);
        Assert.Equal(0f, v["Stowed"].Max.Z, 4);
        Assert.Equal(v["Stowed"].Min.Z, (v["Opening"].Min.Z + v["Opening"].Max.Z) / 2f, 3);
        Assert.True(v["DoorSwing"].Max.Z <= v["Stowed"].Min.Z + 1e-4f);
        Assert.True(v["Opening"].Min.X >= v["Stowed"].Min.X - 1e-4f && v["Opening"].Max.X <= v["Stowed"].Max.X + 1e-4f);
    }

    [Fact]
    public void FoldingGearFitsItsPools()
    {
        foreach (object[] o in Shapes())
        foreach (Piece p in new FoldingGear((FoldingGearShape)o[0]).Build())
            Assert.True(p.VertexCount <= Pools.Capacity(p.Pool), $"{o[0]} {p.Name}: {p.VertexCount}");
    }
}
