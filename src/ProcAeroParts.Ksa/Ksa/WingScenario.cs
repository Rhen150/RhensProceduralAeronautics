using Brutal.Numerics;
using KSA;
using ProcAeroParts.Geometry;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The in-game check of the procedural wing's mesh (tools/scenario_ksa.sh WingTest1): a wing on the
/// test craft is given a shape the way the editor panel does, and three seconds later its two
/// sub-parts must be drawing from slot meshes of the right size, with the shape still readable from
/// the part's Scale.
/// </summary>
internal static class WingScenario
{
    private static readonly WingPanelShape Test =
        WingCodec.Snap(new WingPanelShape(Span: 5.0, RootChord: 2.0, TipShare: 0.5, SweepDeg: 12.0, TwistDeg: 2.0, DihedralDeg: 4.0,
            SurfaceInner: 0.5, SurfaceOuter: 0.9, SurfaceChordShare: 0.25).WithNaca("4412")!);

    private static IEnumerable<Part> Wings(Vehicle v)
    {
        ReadOnlySpan<Part> parts = v.Parts.Parts;
        var list = new List<Part>();
        for (int i = 0; i < parts.Length; i++)
            if (WingParts.Is(parts[i])) list.Add(parts[i]);
        return list;
    }

    public static bool Has(Vehicle v) => Wings(v).Any();

    public static void Begin(Vehicle v)
    {
        foreach (Part wing in Wings(v))
        {
            var (_, _, shaped) = WingParts.Read(wing);
            Log.Info($"SCENARIO WING found, shaped {shaped}, scale {wing.Scale.X:R} {wing.Scale.Y:R} {wing.Scale.Z:R}");
            // Which way the editor would seat this wing on a surface: the game's own mount maths
            // (VehicleEditor.ComputeMountQuat) on the wing's surface connector, for a surface facing +Y.
            try
            {
                var connector = wing.Connectors[0];
                double3 cx = double3.UnitX.Transform(connector.Asmb2ParentAsmb);
                Log.Info($"SCENARIO WING connector +X in the part: {cx.X:F2} {cx.Y:F2} {cx.Z:F2}, flags {connector.Flags}");
                var mount = typeof(VehicleEditor).GetMethod("ComputeMountQuat", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                foreach (double z in new[] { -1.5708, 1.5708 })
                {
                    double3 align = -double3.UnitX.Transform(QuaternionEx.CreateFromXyzRadians(new double3(0.0, 0.0, z)));
                    var q = (doubleQuat)mount!.Invoke(null, new object[] { align, double3.UnitY, doubleQuat.Identity, doubleQuat.Identity })!;
                    double3 span = double3.UnitY.Transform(q), le = double3.UnitX.Transform(q);
                    Log.Info($"SCENARIO WING connector Z {z:F4}: on a +Y surface the span points {span.X:F2} {span.Y:F2} {span.Z:F2}, the leading edge {le.X:F2} {le.Y:F2} {le.Z:F2}");
                }
            }
            catch (Exception e) { Log.Info($"SCENARIO WING mount probe failed: {e.Message}"); }
            WingParts.SetShape(wing, Test);
            WingParts.Refresh(wing);
        }
        v.Parts.RefreshStaticMass();
    }

    public static (bool Ok, string Text) Check(Vehicle v)
    {
        foreach (Part wing in Wings(v))
        {
            var (shape, _, shaped) = WingParts.Read(wing);
            if (!shaped || shape != Test) return (false, $"the wing's shape did not come back from its Scale: NACA {shape.Naca}, span {shape.Span}");
            int slots = 0;
            double reach = 0.0;
            ReadOnlySpan<Part> subs = wing.SubParts;
            for (int i = 0; i < subs.Length; i++)
            {
                Span<PartModelModule> models = subs[i].Modules.Get<PartModelModule>();
                for (int k = 0; k < models.Length; k++)
                {
                    string key = models[k].PartModel.Template.Key;
                    Log.Info($"SCENARIO WING {subs[i].Template.Id} draws {key}, bounds radius {models[k].PartModel.Template.Mesh?.Value?.BoundsRadius:F2} m");
                    if (!key.StartsWith("ProcAeroParts_WingSlot_", StringComparison.Ordinal)) continue;
                    slots++;
                    reach = Math.Max(reach, models[k].PartModel.Template.Mesh?.Value?.BoundsRadius ?? 0.0);
                }
            }
            if (slots != 2) return (false, $"{slots} of the wing's 2 sub-parts draw from a slot mesh ({WingParts.ReadySlots} slots uploaded)");
            // The panel's bounds: half the diagonal of a 5 m span and 2 m chord wing is about 2.8 m.
            if (reach < 2.4 || reach > 3.4) return (false, $"the panel's mesh has a bounds radius of {reach:F2} m, expected about 2.8");
        }
        // Through a craft file: the game's writer rounds numbers to four decimals unless WingSaveHook
        // lets a wing's Scale through. Save the craft, read the wing's Scale back out of the file.
        const string name = "ProcAeroPartsSaveCheck";
        string folder = Path.Combine(VehicleSaves.SaveFolderPath, name);
        try
        {
            if (UncompressedVehicleSave.FromRootPart(v.Parts, name) is null) return (false, "the game could not write the test craft");
            string xml = File.ReadAllText(Path.Combine(folder, "vehicle.xml"));
            var m = System.Text.RegularExpressions.Regex.Match(xml,
                "InstanceOf=\"ProcAeroParts_Wing\".*?<Scale X=\"([^\"]+)\" Y=\"([^\"]+)\" Z=\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (!m.Success) return (false, "no wing with a Scale in the saved craft file");
            double P(int i) => double.Parse(m.Groups[i].Value, System.Globalization.CultureInfo.InvariantCulture);
            var (saved, _, savedShaped) = WingCodec.Decode(P(1), P(2), P(3));
            Log.Info($"SCENARIO WING saved Scale {m.Groups[1].Value} {m.Groups[2].Value} {m.Groups[3].Value}");
            if (!savedShaped || saved != Test) return (false, $"the wing's shape did not survive the craft file: Scale {m.Groups[1].Value} {m.Groups[2].Value} {m.Groups[3].Value}");
        }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { }
            VehicleSaves.Refresh();
        }
        return (true, $"procedural wing NACA {Test.Naca}: panel and control surface drawn from their own meshes, shape read back from the part's Scale and from a saved craft file");
    }
}
