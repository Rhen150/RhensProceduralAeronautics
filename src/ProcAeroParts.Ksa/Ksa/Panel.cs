using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The mod's one window, "ProcAeroParts", with a section for each thing it has to show (owner,
/// 2026-11-25: "make it so there is only one menu for proc-aero with multiple sub-menus"). Before
/// this there were six windows: the parts outline, the wing, the duct, the gear, the jets and the
/// plume preview, each opening on its own.
///
/// Each panel still draws itself, where and when it did. It opens the window with Begin (Dear ImGui
/// adds to a window that is begun again under the same name in one frame, so the sections stack in
/// the order the panels are drawn), puts its content under a heading the player can fold with
/// Section, and ends the window as before.
/// </summary>
internal static class Panel
{
    public const string Title = "ProcAeroParts";
    private static bool _overNow;

    /// <summary>Whether the pointer was over the window in the last frame: a click there is not a click on the part behind it.</summary>
    public static bool Over { get; private set; }

    /// <summary>Once a frame, before any panel draws.</summary>
    public static void NextFrame()
    {
        Over = _overNow;
        _overNow = false;
    }

    /// <summary>Opens the window (to be closed with ImGui.End, shown or not). True if its contents are shown.</summary>
    public static bool Begin()
    {
        var main = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(main.Pos.X + main.Size.X - 460f, main.Pos.Y + 120f), ImGuiCond.FirstUseEver);
        // The player's to size, both ways (owner, 2026-11-25: "can you make the outliner configurable in
        // size?"): dragged by its edges like any window, and the game keeps the size between sessions. It
        // starts as tall as what is in it; what does not fit scrolls. (For a day it was refitted to its
        // contents every frame, which left the player no say in its height.) The list of parts has a
        // height of its own to drag: Panel.BeginList.
        ImGui.SetNextWindowSizeConstraints(new float2(320f, 120f), new float2(1600f, MathF.Max(200f, main.Size.Y - 40f)));
        ImGui.SetNextWindowSize(new float2(440f, 0f), ImGuiCond.FirstUseEver);
        bool open = ImGui.Begin(Title);
        _overNow |= ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
        return open;
    }

    /// <summary>
    /// A framed list inside the window with a height of its own: the player drags its bottom edge, and
    /// the game keeps that height. It starts tall enough for `rows` lines, up to twelve. Close it with
    /// ImGui.EndChild, shown or not.
    /// </summary>
    public static bool BeginList(string id, int rows)
    {
        float line = ImGui.GetFrameHeightWithSpacing();
        return ImGui.BeginChild(id, new float2(0f, line * Math.Clamp(rows, 3, 12) + 8f), ImGuiChildFlags.Borders | ImGuiChildFlags.ResizeY);
    }

    /// <summary>A heading in the window that folds its section away. True while the section is unfolded.</summary>
    public static bool Section(string title, bool openAtFirst = true) =>
        ImGui.CollapsingHeader(title, openAtFirst ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None);
}
