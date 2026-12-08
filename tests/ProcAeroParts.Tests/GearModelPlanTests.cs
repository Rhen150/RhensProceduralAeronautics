using ProcAeroParts.Geometry.Parts;
using ProcAeroParts.Physics;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>
/// GearModel.For plans without the compact mount search (it froze the game on a spec with no stored layout,
/// 2026-12-08). The strut, wheels and tyres must come out the same either way.
/// </summary>
public class GearModelPlanTests
{
    [Fact]
    public void TheStrutAndWheelsAreTheSameWithOrWithoutCompactMounts()
    {
        foreach (var (id, _, spec) in GearCatalog.Gears)
        {
            if (!GearMounts.Stored(spec)) continue;   // a stored layout, so the compact plan is fast here
            var a = GearAssembly.Plan(spec);
            var b = GearAssembly.Plan(spec with { CompactMounts = false });
            // the spring reads the load, the stroke and the pressure (OleoModel.From); the keep-out figures the
            // compact mounts add are for the mesh only
            Assert.Equal(a.Oleo?.StaticLoad, b.Oleo?.StaticLoad);
            Assert.Equal(a.Oleo?.Stroke, b.Oleo?.Stroke);
            Assert.Equal(a.Oleo?.StaticPressure, b.Oleo?.StaticPressure);
            Assert.True(Equals(a.WheelBase, b.WheelBase), $"{id}: wheel differs");
            Assert.Equal(a.WheelK, b.WheelK);
            Assert.Equal(a.Wheels.Count, b.Wheels.Count);
        }
    }

    [Fact]
    public void AGearHalfsTwistGearModelIsQuickWithNoStoredLayout()
    {
        var twist = GearCatalog.Gears.First(g => g.Id == "asm_twist").Spec;
        foreach (double d in new[] { 2.0, 3.0 })
        {
            var s = twist with { Size = 0.65 * d };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var m = GearModel.For(s);
            Assert.True(sw.ElapsedMilliseconds < 2000, $"{d} m half: {sw.ElapsedMilliseconds} ms");
            Assert.True(m.StaticLoad > 0f);
        }
    }
}
