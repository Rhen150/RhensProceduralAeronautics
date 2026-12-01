using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace ProcAeroParts.Ksa;

/// <summary>
/// For the in-game test only (GearScenario's "icons" mode, run as `scenario_ksa.sh batch &lt;Craft&gt;:icons`): a
/// window over the vehicle editor showing the parts-list picture of every part of this mod and of the cockpit
/// mod, each with its id under it, so one screenshot shows which pictures are missing or empty (owner,
/// 2026-11-30: "making sure there are icons for all models in the editor").
///
/// The game takes every part's picture once while it loads (ThumbnailCreator.PreparePartThumbnails, every
/// part that is not a test part and did not fail to load) and the editor's list draws it
/// (VehicleEditor's DrawPartImageButton: PartTemplate.Thumbnail, or a plain button when there is none). The
/// same picture is drawn here, the same way. A part with no picture gets a red "NO PICTURE" box.
/// </summary>
internal static class IconSheet
{
    /// <summary>Set by the test while the sheet is wanted; the page shown (0 first).</summary>
    public static bool Show;
    public static int Page;
    public const int Columns = 14, Rows = 6;
    public const float Size = 104f;

    /// <summary>This mod's parts and the cockpit mod's, in id order, without sub-parts and test parts.</summary>
    public static List<PartTemplate> Ours()
    {
        var list = new List<PartTemplate>();
        // ModLibrary.AllParts is internal to the game
        var all = (SerializedCollection<PartTemplate>)HarmonyLib.AccessTools.Field(typeof(ModLibrary), "AllParts").GetValue(null)!;
        foreach (PartTemplate p in all.GetList())
            if (!p.IsSubPart && !p.Test && p.Id.StartsWith("ProcAeroParts_", StringComparison.Ordinal)) list.Add(p);
        list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return list;
    }

    public static int Pages => Math.Max(1, (Ours().Count + Columns * Rows - 1) / (Columns * Rows));

    /// <summary>With the windows, while <see cref="Show"/>.</summary>
    public static void Draw()
    {
        if (!Show) return;
        List<PartTemplate> parts = Ours();
        float2 at = ImGui.GetMainViewport().Pos;
        ImGui.SetNextWindowPos(at + new float2(10f, 10f));
        ImGui.SetNextWindowSize(new float2(Columns * (Size + 30f) + 20f, Rows * (Size + 34f) + 50f));
        ImGui.Begin($"ProcAeroParts icons, page {Page + 1} of {Pages}, {parts.Count} parts###procaero_icons", ImGuiWindowFlags.NoCollapse);
        int first = Page * Columns * Rows;
        for (int i = first; i < Math.Min(parts.Count, first + Columns * Rows); i++)
        {
            PartTemplate p = parts[i];
            if ((i - first) % Columns != 0) ImGui.SameLine();
            ImGui.BeginGroup();
            float2 size = new(Size, Size);
            if (p.Thumbnail is { } th)
                ImGui.Image(th.GetOrCreateImGuiTexture(Program.LinearClampedSampler), size, (float2?)null, (float2?)null);
            else
            {
                float2 tl = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddRectFilled(tl, tl + size, 0xFF2020C0);
                ImGui.Dummy(size);
                ImGui.GetWindowDrawList().AddText(tl + new float2(6f, Size * 0.45f), 0xFFFFFFFF, "NO PICTURE");
            }
            string name = p.Id["ProcAeroParts_".Length..];
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Size + 24f);
            ImGui.Text(name.Length > 30 ? name[..30] : name);
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();
        }
        ImGui.End();
    }
}
