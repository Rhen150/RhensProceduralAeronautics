using Brutal.Numerics;
using HarmonyLib;
using KSA;
using KSA.Rendering;
using KSA.Rendering.Thumbnails;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The jet engines' pictures in the parts list (owner, 2026-11-25: "for the engines can you have it
/// focus on the nozzle from behind the engine? and make the smaller ones have slightly smaller looking
/// icons so it's easy to tell the size difference").
///
/// The game takes a part's picture by turning the part (ThumbnailCreator.BaseRotation, then the part's
/// own ThumbnailRotation, then a 25 degree look down) and standing the camera off far enough for the
/// part's whole bounding sphere to fit (ThumbnailCreator.MoveRootPart). Two things follow for these
/// engines. Every engine fills its picture, so a 0.5 m engine and a 3 m one look the same size. And an
/// engine is seven times as long as it is wide, so fitted whole it is a thin stick with its nozzle a
/// few pixels across.
///
/// The turn is in the part files (tools/gen_jet_xml.py: ThumbnailRotation, the engine's back to the
/// camera and its top up). Here, after the game has placed the part, the camera's stand-off is set
/// again: aimed at the engine's back end instead of its middle, and fitted to the engine's width
/// instead of its length, so the nozzle is the picture. The width fitted is made larger for the
/// smaller engines, so they come out smaller: a 3 m engine fills the picture, a 2 m one 85 % of it,
/// a 1 m one 70 % and a 0.5 m one 55 %.
/// </summary>
[HarmonyPatch(typeof(ThumbnailCreator), nameof(ThumbnailCreator.MoveRootPart), new[] { typeof(ThumbnailPart), typeof(PartTemplate), typeof(double), typeof(double) })]
internal static class JetThumbnailHook
{
    private static bool _complained;
    private const bool JetEngineIcons = false;
    /// <summary>For a test only: logs/procaeroparts_nojeticon.txt leaves the engines' pictures as the game takes them.</summary>
    private static readonly bool NoJetHook = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Kitten Space Agency", "logs", "procaeroparts_nojeticon.txt"));
    /// <summary>The engines whose picture has been placed here, for one log line each: proof that the game takes its pictures after the mod is in.</summary>
    private static readonly HashSet<string> Placed = new();

    /// <summary>The share of its picture an engine this far across fills.</summary>
    public static double Shown(double across) => across >= 2.5 ? 1.0 : across >= 1.5 ? 0.85 : across >= 0.75 ? 0.70 : 0.55;

    [HarmonyPostfix]
    private static void After(ThumbnailPart inRoot, PartTemplate inTemplate, double inFieldOfView, double inNearPlane)
    {
        try
        {
            if (inTemplate.Id is "ProcAeroParts_Wing" or "ProcAeroParts_WingMoving") { FaceWing(inRoot, inTemplate); return; }
            // The engines keep the game's own picture (2026-11-30). Every change tried here on that day, the camera
            // stood by the nozzle as on 2026-11-25, stood further back, or the engine drawn smaller, left the pictures
            // empty or specks in the in-game icon sheet (GearScenario "icons"); untouched they all show whole. The
            // code below stays for whoever takes it up again; JetEngineIcons turns it back on.
            if (!JetEngineIcons || NoJetHook || JetParts.FaceOf(inTemplate.Id) is not { } face || face <= 0.0) return;
            double across = Math.Sqrt(4.0 * face / Math.PI);
            float radius = inRoot.ComputeBoundingSphereRadius(out float3 centre);
            // The game's own camera and placement are kept, and the smaller engines are drawn smaller (LocalScale) about
            // their middle. The camera itself cannot be moved: the picture's depth range is fitted round the game's own
            // placement, and on 2026-11-30 (the in-game icon sheet) a camera stood nearer the nozzle left every engine's
            // picture empty, and one stood further back left specks; with the hook off they all showed whole.
            double3 view = Camera.ForwardView;
            double3 mid = new(centre.X, centre.Y, centre.Z);
            double gameOff = double3.Dot(inRoot.LocalPosition + mid.Transform(inRoot.LocalRotation), view);
            double shrink = Shown(across);
            inRoot.LocalScale = new double3(shrink, shrink, shrink);
            inRoot.LocalPosition = view * gameOff - (mid * shrink).Transform(inRoot.LocalRotation);
            double off = gameOff;
            lock (Placed) if (Placed.Add(inTemplate.Id)) Log.Info($"jet picture: {inTemplate.Id}, {across:F1} m across, fills {100 * Shown(across):F0} % of its picture, seen from {off:F1} m behind");
        }
        catch (Exception e)
        {
            if (!_complained) { _complained = true; Log.Error($"jet thumbnail hook failed, further errors suppressed: {e}"); }
        }
    }

    /// <summary>
    /// A wing's picture, its planform to the camera. The quarter turn in the part file (gen_wing_assets.py) laid the
    /// wing flat, and the game's picture camera looks down only 25 degrees (ThumbnailCreator.ViewRotation), so the
    /// wing came out a thin dark sliver (the in-game icon sheet of 2026-11-30). Here, after the game has placed it,
    /// the wing is turned on until its thickness axis (+Z, either side) points at the camera, and stood off again at
    /// the game's own distance.
    /// </summary>
    private static void FaceWing(ThumbnailPart root, PartTemplate template)
    {
        float radius = root.ComputeBoundingSphereRadius(out float3 c);
        double3 centre = new(c.X, c.Y, c.Z);
        doubleQuat rot = root.LocalRotation;
        double3 view = Camera.ForwardView;
        double dist = double3.Dot(root.LocalPosition + centre.Transform(rot), view);
        double3 n = double3.UnitZ.Transform(rot);
        double3 toCamera = -view;
        // the nearer side, the upper one after the part file's turn (both sides drew nearly black on 2026-11-30: the
        // stand-in mesh's UVs were all at one point, fixed in tools/gen_wing_assets.py)
        if (double3.Dot(n, toCamera) < 0.0) n = -n;
        double3 axis = double3.Cross(n, toCamera);
        double angle = Math.Acos(Math.Clamp(double3.Dot(n, toCamera), -1.0, 1.0));
        if (axis.Length() > 1e-9 && angle > 1e-6)
            rot = doubleQuat.Concatenate(rot, doubleQuat.CreateFromAxisAngle(axis.Normalized(), angle));
        root.LocalRotation = rot;
        root.LocalPosition = view * dist - centre.Transform(rot);
        lock (Placed) if (Placed.Add(template.Id)) Log.Info($"wing picture: {template.Id} turned {angle * 180.0 / Math.PI:F0} deg more to face the camera");
    }
}
