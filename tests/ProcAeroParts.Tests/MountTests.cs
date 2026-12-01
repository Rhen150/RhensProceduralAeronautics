using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using Xunit;

namespace ProcAeroParts.Tests;

/// <summary>Compact mounting points (docs/parts/20_compact_mounts.md).</summary>
public class MountTests
{
    public static IEnumerable<object[]> Gears() => GearCatalog.Gears.Select(g => new object[] { g.Id, g.Spec });

    private static (Vector3 Lo, Vector3 Hi) StowedBox(GearAssemblySpec s)
    {
        var pieces = GearAssembly.Build(s);
        var pose = GearAssembly.Pose(s, 1);
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var p in pieces.Where(p => pose.ContainsKey(p.Name)))
            foreach (var v in p.Positions)
            {
                var x = pose[p.Name].Position + Vector3.Transform(v, pose[p.Name].Rotation);
                lo = Vector3.Min(lo, x); hi = Vector3.Max(hi, x);
            }
        return (lo, hi);
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void EveryCatalogueGearHasAStoredChoice(string id, GearAssemblySpec s)
    {
        // Rerun `dotnet run --project tools/GearEnvelope -- --write` after changing a gear.
        Assert.True(GearMounts.Stored(s), $"{id}: no stored mount choice");
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void BraceAndActuatorClearTheGearOverTheWholeRetraction(string id, GearAssemblySpec s)
    {
        Assert.True(GearMounts.Verify(s) is null, $"{id}: {GearMounts.Verify(s)}");
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void FoldsNoBiggerThanTheFirstLayout(string id, GearAssemblySpec s)
    {
        var (lo, hi) = StowedBox(s);
        var (lo0, hi0) = StowedBox(s with { CompactMounts = false });
        Assert.True(hi.X - lo.X <= hi0.X - lo0.X + 0.01f, $"{id}: {hi.X - lo.X:F2} m long, was {hi0.X - lo0.X:F2}");
        Assert.True(hi.Z - lo.Z <= hi0.Z - lo0.Z + 0.01f, $"{id}: {hi.Z - lo.Z:F2} m deep, was {hi0.Z - lo0.Z:F2}");
    }

    [Theory]
    [MemberData(nameof(Gears))]
    public void TheBraceFittingFacesTheDeck(string id, GearAssemblySpec s)
    {
        var g = GearAssembly.Plan(s);
        if (g.Mounts.Brace == null) return;
        var face = DragBrace.FittingFace(g.Brace);
        var pose = GearAssembly.Pose(s, 0)["AirframeFitting"];
        Assert.True(Vector3.Transform(face.Normal, pose.Rotation).Z > 0.99f, id);
    }
}
