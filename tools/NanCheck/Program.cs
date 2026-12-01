using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
foreach (var (id, _, s) in GearCatalog.Gears)
{
    var g = GearAssembly.Plan(s);
    var pc = GearAssembly.Build(s);
    var air = pc.First(p => p.Name == "Airframe");
    Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
    foreach (var v in air.Positions) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
    var st = GearAssembly.Pose(s, 1);
    Vector3 glo = new(float.MaxValue), ghi = new(float.MinValue);
    foreach (var p in pc.Where(p => st.ContainsKey(p.Name)))
        foreach (var v in p.Positions) { var x = st[p.Name].Position + Vector3.Transform(v, st[p.Name].Rotation); glo = Vector3.Min(glo, x); ghi = Vector3.Max(ghi, x); }
    Console.WriteLine($"{id}: Airframe X {lo.X:F2}..{hi.X:F2} Z {lo.Z:F2}..{hi.Z:F2} m; anchor pin {g.ActFrame.X * 0.0254f:F2},{g.ActFrame.Z * 0.0254f:F2} m, up {g.AnchorUp}; folded gear top {ghi.Z:F2}, bottom {glo.Z:F2}; mount faces: " +
        string.Join(" | ", GearAssembly.MountFaces(s).Select(m => $"{m.Piece} z {m.Centre.Z:F2} n {m.Normal.X:F1},{m.Normal.Z:F1}")));
}
