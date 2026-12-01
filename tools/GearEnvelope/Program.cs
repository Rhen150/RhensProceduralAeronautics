// Measures each catalogue gear's folded size (docs/parts/20_compact_mounts.md): the box round the
// stowed gear, which piece sets each of its six sides, and the pod the shell solver would fit round
// it, with and without the linkage (drag brace, actuator, airframe fittings) that the owner asked to
// compact. Metres, in the gear's frame (X forward, Y left, Z up; the mounting face is the top).
//     dotnet run --project tools/GearEnvelope [gear id]
using System.Numerics;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;

bool write = args.Contains("--write");
string? only = args.FirstOrDefault(a => !a.StartsWith("--"));
if (write)
{
    // Search every catalogue gear afresh and store the choices (src/ProcAeroParts/Geometry/Parts/GearMountsPresets.cs).
    Environment.SetEnvironmentVariable("PROCAERO_SEARCH_MOUNTS", "1");
    var ci = System.Globalization.CultureInfo.InvariantCulture;
    string F(float v) => v.ToString("R", ci) + "f";
    string D(double v) => v.ToString("R", ci);
    string V3(Vector3 v) => $"new({F(v.X)}, {F(v.Y)}, {F(v.Z)})";
    var lines = new List<string>();
    foreach (var (id, _, gs) in GearCatalog.Gears)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var g = GearMounts.Search(gs);
        Console.WriteLine($"{id}: {sw.ElapsedMilliseconds} ms: {g.MountNote}");
        var (b, a) = g.Mounts;
        string bs = b == null || a == null ? "null" : $"new BraceChoice({D(b.CollarAt)}, {D(b.Angle)}, {D(b.Sum)}, {D(b.Split)}, {b.Back.ToString().ToLowerInvariant()}, {b.FitUp.ToString().ToLowerInvariant()})";
        string acs = a == null ? "null" : $"new ActChoice({V3(a.Lever)}, new({F(a.Neck.X)}, {F(a.Neck.Y)}), {V3(a.Anchor)}, {F(a.Short)}, {F(a.Long)}, {a.ExtDown.ToString().ToLowerInvariant()}, {a.AnchorUp.ToString().ToLowerInvariant()}, {a.OnBrace.ToString().ToLowerInvariant()})";
        lines.Add($"        // {id}");
        lines.Add($"        [{System.Text.Json.JsonSerializer.Serialize(gs.ToString())}] = ({bs},");
        lines.Add($"            {acs},");
        lines.Add($"            {System.Text.Json.JsonSerializer.Serialize(g.MountNote)}),");
    }
    string path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ProcAeroParts", "Geometry", "Parts", "GearMountsPresets.cs");
    File.WriteAllText(Path.GetFullPath(path), string.Join(Environment.NewLine == "\r\n" ? "\n" : "\n", new[]
    {
        "namespace ProcAeroParts.Geometry.Parts;",
        "",
        "/// <summary>",
        "/// Stored compact-mount choices per gear spec (docs/parts/20_compact_mounts.md). Written by",
        "/// `dotnet run --project tools/GearEnvelope -- --write`, which searches every catalogue gear afresh;",
        "/// a spec not listed here is searched when first planned. Do not edit by hand.",
        "/// </summary>",
        "internal static class GearMountsPresets",
        "{",
        "    public static readonly Dictionary<string, (BraceChoice? Brace, ActChoice? Act, string Note)> Table = new()",
        "    {",
    }.Concat(lines).Concat(new[] { "    };", "}", "" })));
    Console.WriteLine($"wrote {Path.GetFullPath(path)}");
    return;
}
static bool Linkage(string n) => n.StartsWith("Actuator") || n == "Airframe" || n.Contains("Brace") || n.Contains("Upper") || n.Contains("Lower") || n.Contains("Knee") || n.Contains("BasePin") || n.Contains("StrutPin");
bool old = Environment.GetEnvironmentVariable("OLD_MOUNTS") == "1";
foreach (var (id, _, gs0) in GearCatalog.Gears)
{
    if (only != null && id != only) continue;
    var gs = old ? gs0 with { CompactMounts = false } : gs0;
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var plan = GearAssembly.Plan(gs);
    Console.WriteLine($"{id}: planned in {sw.ElapsedMilliseconds} ms: {plan.MountNote}");
    var pc = GearAssembly.Build(gs);
    var stowed = GearAssembly.Pose(gs, 1);
    var down = GearAssembly.Pose(gs, 0);
    var all = new List<(string N, Vector3 P)>();
    foreach (var q in pc.Where(q => stowed.ContainsKey(q.Name)))
        foreach (var v in q.Positions) all.Add((q.Name, stowed[q.Name].Position + Vector3.Transform(v, stowed[q.Name].Rotation)));
    Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
    foreach (var (_, p) in all) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
    string Who(Func<Vector3, float> f, bool max) { var e = max ? all.MaxBy(a => f(a.P)) : all.MinBy(a => f(a.P)); return $"{e.N} {f(e.P):F2}"; }
    var spec = new PodSpec();
    var fAll = PodShell.Solve(all.Select(a => a.P).ToList(), spec);
    var core = all.Where(a => !Linkage(a.N)).Select(a => a.P).ToList();
    var fCore = PodShell.Solve(core, spec);
    float L(PodShell.Fit f) => f.Nose + f.Mid + f.Tail;
    Console.WriteLine($"{id}: stowed box {hi.X - lo.X:F2} x {hi.Y - lo.Y:F2} x {hi.Z - lo.Z:F2} m");
    Console.WriteLine($"  X- {Who(p => p.X, false)} | X+ {Who(p => p.X, true)} | Y- {Who(p => p.Y, false)} | Y+ {Who(p => p.Y, true)} | Z- {Who(p => p.Z, false)} | Z+ {Who(p => p.Z, true)}");
    Console.WriteLine($"  pod: all {L(fAll):F2} long, {2 * fAll.W:F2} wide, {fAll.D:F2} deep, top {fAll.ZTop:F2}; gear alone {L(fCore):F2} x {2 * fCore.W:F2} x {fCore.D:F2}, top {fCore.ZTop:F2}");
    if (args.Contains("--blame"))
    {
        // How much each piece makes the pod bigger: the pod fitted without it, against the pod with everything.
        // Each linkage piece, stowed, past the box of the strut and wheels alone (m, per side), over the whole fold too.
        Vector3 clo = new(float.MaxValue), chi = new(float.MinValue);
        foreach (var (n, p) in all) if (!Linkage(n)) { clo = Vector3.Min(clo, p); chi = Vector3.Max(chi, p); }
        var fold = Enumerable.Range(0, 13).Select(i => GearAssembly.Pose(gs, i / 12.0)).ToList();
        foreach (var q in pc.Where(q => stowed.ContainsKey(q.Name) && Linkage(q.Name)))
        {
            float[] st = new float[6], fw = new float[6];
            void Past(float[] o, Vector3 x)
            {
                o[0] = MathF.Max(o[0], clo.X - x.X); o[1] = MathF.Max(o[1], x.X - chi.X);
                o[2] = MathF.Max(o[2], clo.Y - x.Y); o[3] = MathF.Max(o[3], x.Y - chi.Y);
                o[4] = MathF.Max(o[4], clo.Z - x.Z); o[5] = MathF.Max(o[5], x.Z - chi.Z);
            }
            foreach (var v in q.Positions) Past(st, stowed[q.Name].Position + Vector3.Transform(v, stowed[q.Name].Rotation));
            foreach (var ps in fold) if (ps.TryGetValue(q.Name, out var pp)) foreach (var v in q.Positions) Past(fw, pp.Position + Vector3.Transform(v, pp.Rotation));
            string S(float[] o) => string.Join(" ", new[] { "aft", "fwd", "right", "left", "down", "up" }.Select((d, i) => o[i] > 0.01f ? $"{d} {o[i]:F2}" : null).Where(x => x != null));
            if (st.Max() > 0.01f || fw.Max() > 0.01f) Console.WriteLine($"  past the strut and wheels: {q.Name}: stowed [{S(st)}], during the fold [{S(fw)}]");
        }
        float Size(PodShell.Fit f) => L(f) + 2f * f.D;
        foreach (var name in all.Select(a => a.N).Distinct())
        {
            var f = PodShell.Solve(all.Where(a => a.N != name).Select(a => a.P).ToList(), spec);
            float dl = L(fAll) - L(f), dd = fAll.D - f.D, dw = 2 * (fAll.W - f.W);
            if (dl > 0.01f || dd > 0.01f || dw > 0.01f) Console.WriteLine($"  without {name}: {dl:F2} m shorter, {dd:F2} m shallower, {dw:F2} m narrower");
        }
    }
    var mf = GearAssembly.MountFaces(gs);
    foreach (var m in mf) { var pp = down.TryGetValue(m.Piece, out var x) ? x : PiecePose.At(Vector3.Zero); var c = pp.Position + Vector3.Transform(m.Centre, pp.Rotation); var n = Vector3.Transform(m.Normal, pp.Rotation); Console.WriteLine($"  face {m.Piece} at {c.X:F2},{c.Y:F2},{c.Z:F2} n {n.X:F2},{n.Y:F2},{n.Z:F2}"); }
}
