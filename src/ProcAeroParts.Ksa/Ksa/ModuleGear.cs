using System.Numerics;
using System.Text.Json.Nodes;
using KSA;
using ProcAeroParts.Geometry;
using ProcAeroParts.Geometry.Parts;
using ProcAeroParts.Physics;
using NVec = System.Numerics.Vector3;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The landing gear in the gear halves (modules Q, 2 m, and R, 3 m: "MB-2 Gear Half", "MB-3 Gear Half"), made to
/// work (Rhen, 2026-12-01, of SimplePassenger_001: "i suspect the issue is the gear, i'm using the 2m half bottom
/// gear that i think is non functional ... fix the other issues you saw like the gear"). Until then the half was
/// only a model: GearParts drove only parts named ProcAeroParts_Gear_*, so the half's two wheels had no spring,
/// did not roll and had no brake, and the craft sat on them as on two skids.
///
/// <para>Each half carries two of the mod's twist gear (asm_twist), the right one a mirror image, scaled and leaned
/// out by the cockpits' builder (blender/module_gear.py). Here each of the two is a gear of its own to GearParts: a
/// <see cref="GearParts.Type"/> per side with its axle (the tyre's middle in the part's frame, gear down, from the
/// half's piece bounds in modules.json), the twist gear's spring and brake with the tyre made the half's size, and
/// a <see cref="Side"/> that poses its pieces. So the springs, brakes, steering sign, raising and lowering, the
/// stored state, the flight panel's wheel numbers and the G key all work for it as for any other gear.</para>
///
/// <para>The pieces are posed from the builder's own fold (module_X_gear_poses.json, written beside modules.json:
/// for each gear piece a 4x4 for each of 51 steps from down to folded, taking the piece as the mesh holds it to its
/// place at that step, in the part's frame), stepped by the gear's sequencer, and the six door leaves turn about
/// their hinges (modules.json "movers": left-handed about a -> b by open_deg, as every mover in that pipeline).
/// Both files are read from the cockpits mod's folder, mods/ProcAeroPartsCockpits, which tools/deploy_cockpits_ksa.sh
/// installs.</para>
/// </summary>
internal static class ModuleGear
{
    /// <summary>One gear of a half: its letter (Q, R), its side ("L", "R"), its fold, and its door leaves.</summary>
    public sealed class Side
    {
        public required string Letter, Lr;
        /// <summary>For each gear piece (its key in the part, "GearLTyre_1"), its place at each step from down (0) to folded (last).</summary>
        public required Dictionary<string, (NVec P, Quaternion Q)[]> Fold;
        /// <summary>For each door piece (its key in the part), the leaf it belongs to and where the piece stands shut (its sub-part position: the leaf's mesh is drawn about its hinge's first end, not the part's origin).</summary>
        public required Dictionary<string, (PodDoors.Leaf Leaf, NVec Shut)> Doors;

        /// <summary>
        /// A door piece opened by <paramref name="frac"/> (0 shut, 1 open): turned about its hinge line, from where it
        /// stands shut. The first version took the pieces as drawn about the part's origin, as a pod's are, and threw
        /// every leaf a metre and a half out under the craft (Rhen, 2026-12-01: "the landing gear doors look borked").
        /// </summary>
        public PiecePose DoorPose((PodDoors.Leaf Leaf, NVec Shut) d, float frac)
        {
            Quaternion q = d.Leaf.Pose(frac).Rotation;
            return new PiecePose(d.Leaf.HingeA + NVec.Transform(d.Shut - d.Leaf.HingeA, q), q);
        }
    }

    /// <summary>The two gear of each half's letter, as GearParts types (Short "Q_L", "Q_R", ...).</summary>
    private static readonly Dictionary<string, GearParts.Type[]> Halves = new();
    private static bool _loaded;

    public const string Prefix = "ProcAeroParts_Module_";

    /// <summary>The two gear types of a gear half, or null for any other part. A paint variant (ProcAeroParts_Module_Q_kestrel) is the same half.</summary>
    public static GearParts.Type[]? SidesOf(Part p)
    {
        if (p is not { IsSubPart: false } || !p.Id.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        if (!_loaded) Load();
        string rest = p.Id[Prefix.Length..];
        string letter = rest.Split('_')[0];
        return Halves.TryGetValue(letter, out var sides) ? sides : null;
    }

    private static void Load()
    {
        _loaded = true;
        try
        {
            string mine = Path.GetDirectoryName(typeof(ModuleGear).Assembly.Location)!;
            // The release carries the cockpits inside this mod's own folder (Rhen, 2026-12-08: "those should all be
            // tied into one mod"); the development install keeps them in mods/ProcAeroPartsCockpits beside it.
            string dir = File.Exists(Path.Combine(mine, "modules.json")) ? mine : Path.Combine(Path.GetDirectoryName(mine)!, "ProcAeroPartsCockpits");
            string file = Path.Combine(dir, "modules.json");
            if (!File.Exists(file)) { Log.Info($"gear halves: no {file}, the cockpits mod is not installed"); return; }
            var all = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            var twist = GearCatalog.Gears.FirstOrDefault(g => g.Id == "asm_twist");
            if (twist.Id is null) { Log.Error("gear halves: the twist gear is not in the catalogue"); return; }
            foreach (var (letter, node) in all)
            {
                if (node?["gear"] is not JsonObject gear || gear["poses"] is null) continue;
                string posesFile = Path.Combine(dir, (string)gear["poses"]!);
                if (!File.Exists(posesFile)) { Log.Error($"gear half {letter}: no {posesFile}"); continue; }
                var poses = JsonNode.Parse(File.ReadAllText(posesFile))!["pieces"]!.AsObject();
                var pieces = node["pieces"]!.AsArray();
                var movers = node["movers"]?.AsArray() ?? new JsonArray();
                var types = new List<GearParts.Type>();
                foreach (string lr in new[] { "L", "R" })
                {
                    string gearPrefix = "Gear" + lr;
                    // the axle: the middle of the tyre's bounds, gear down; the tyre's radius: half its height
                    JsonNode? tyre = pieces.FirstOrDefault(q => (string?)q?["piece"] == gearPrefix + "Tyre");
                    if (tyre is null) { Log.Error($"gear half {letter}: no {gearPrefix}Tyre"); continue; }
                    NVec lo = V(tyre["lo"]!), hi = V(tyre["hi"]!);
                    NVec axle = 0.5f * (lo + hi);
                    float radius = 0.5f * (hi.Z - lo.Z);

                    var fold = new Dictionary<string, (NVec, Quaternion)[]>();
                    var list = new List<(string Key, string Piece, bool Pod)>();
                    foreach (var (piece, steps) in poses)
                    {
                        if (!piece.StartsWith(gearPrefix, StringComparison.Ordinal)) continue;
                        var arr = steps!.AsArray();
                        var at = new (NVec, Quaternion)[arr.Count];
                        for (int k = 0; k < arr.Count; k++) at[k] = Rigid(arr[k]!.AsArray());
                        fold[piece + "_1"] = at;
                        list.Add((piece + "_1", piece, false));
                    }
                    var doors = new Dictionary<string, (PodDoors.Leaf, NVec)>();
                    foreach (JsonNode? m in movers)
                    {
                        string name = (string)m!["name"]!;
                        if (!name.StartsWith("Door" + lr, StringComparison.Ordinal)) continue;
                        var leaf = new PodDoors.Leaf(name, new(), V(m["hinge_a"]!), V(m["hinge_b"]!), (float)m["open_deg"]!, -1f);   // left-handed about a -> b
                        foreach (JsonNode? pc in m["pieces"]!.AsArray())
                        {
                            JsonNode? info = pieces.FirstOrDefault(q => (string?)q?["piece"] == (string)pc!);
                            NVec rest = info?["pos"] is JsonNode pn ? V(pn) : NVec.Zero;
                            doors[(string)pc! + "_1"] = (leaf, rest);
                            list.Add(((string)pc! + "_1", (string)pc!, true));
                        }
                    }
                    // The twist gear's spring and brake, sized for the craft a half of this diameter carries: the strut
                    // the plan gives a gear of Size k (GearModel.For: 9000 k2 lbf static, 10 k inches of stroke) at
                    // k = 0.65 D, about 68 kN a wheel for the 2 m half and 160 kN for the 3 m. At the trial's own
                    // size (0.8) a 13 t craft's two main wheels were pressed to the end of their travel. The tyre is
                    // the half's, so the ground is read round the tyre that is drawn.
                    double diameter = (double?)node["diameter"] ?? 2.0;
                    var model = GearModel.For(twist.Spec with { Size = 0.65 * diameter });
                    float k0 = radius / model.Tyre.Radius;
                    model = model with { Tyre = model.Tyre with { Radius = radius, LoadedRadius = model.Tyre.LoadedRadius * k0 } };
                    // The half's collision shape (one hull round the shell and the gear down) reaches to the tyres'
                    // bottoms, so a spring read at the drawn tyre never pressed: the hull met the runway first and
                    // held the craft, the wheels 1 to 2 cm up and carrying nothing (the take-off test of 2026-12-01).
                    // The spring is read as far below the drawn tyre as it presses in under its design load: standing,
                    // the drawn tyre is on the ground and the hull just clear of it.
                    float sag = model.Oleo.StaticStroke(model.StaticLoad);
                    axle.Z -= sag;
                    var side = new Side { Letter = letter, Lr = lr, Fold = fold, Doors = doors };
                    types.Add(new GearParts.Type($"{letter}_{lr}", twist.Spec, list, new List<PodDoors.Leaf>(), axle) { Model = model, Module = side });
                    Log.Info($"gear half {letter} {lr}: {fold.Count} gear pieces, {doors.Count} door pieces, axle at {axle}, tyre radius {radius:F3} m, static load {model.StaticLoad / 1000f:F0} kN, stroke {model.Oleo.Stroke:F3} m, read {sag:F3} m below the drawn tyre");
                }
                if (types.Count == 2) Halves[letter] = types.ToArray();
            }
        }
        catch (Exception e) { Log.Error($"gear halves: {e}"); }
    }

    private static NVec V(JsonNode n) => new((float)n[0]!, (float)n[1]!, (float)n[2]!);

    /// <summary>A 4x4 written row by row, taking a point p to M p (column vectors), as a position and a turn.</summary>
    private static (NVec, Quaternion) Rigid(JsonArray m)
    {
        float F(int i) => (float)m[i]!;
        // System.Numerics turns row vectors (p M): the transpose of the rotation written for column vectors
        var r = new Matrix4x4(F(0), F(4), F(8), 0f, F(1), F(5), F(9), 0f, F(2), F(6), F(10), 0f, 0f, 0f, 0f, 1f);
        return (new NVec(F(3), F(7), F(11)), Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(r)));
    }

    /// <summary>The place of a gear piece with the gear <paramref name="gear"/> of the way up (0 down, 1 folded).</summary>
    public static PiecePose GearPose((NVec P, Quaternion Q)[] steps, float gear)
    {
        float at = Math.Clamp(gear, 0f, 1f) * (steps.Length - 1);
        int i = Math.Min((int)at, steps.Length - 2);
        float t = at - i;
        return new PiecePose(NVec.Lerp(steps[i].P, steps[i + 1].P, t), Quaternion.Slerp(steps[i].Q, steps[i + 1].Q, t));
    }
}
