using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace ProcAeroParts.Ksa;

/// <summary>
/// The mod's one window, "ProcAeroParts", with a section for each thing it has to show (Rhen,
/// 2026-11-25: "make it so there is only one menu for proc-aero with multiple sub-menus"). Before
/// this there were six windows: the parts outline, the wing, the duct, the gear, the jets and the
/// plume preview, each opening on its own.
///
/// Each panel still draws itself, where and when it did. It opens the window with Begin (Dear ImGui
/// adds to a window that is begun again under the same name in one frame, so the sections stack in
/// the order the panels are drawn), puts its content under a heading with Section, and ends the window
/// with End.
///
/// <para>Since 2026-12-04 the window is drawn in the flight panel's look (Rhen: "white text on a
/// transparent black background", "sharp corners", one font): Begin pushes the colours and shapes and End
/// takes them off again, so nothing else in the game is touched. The headings no longer fold: the editor's
/// window is an outliner (WingPanelUi.Outline) with the picked part's settings under it.</para>
/// </summary>
internal static class Panel
{
    public const string Title = "ProcAeroParts";
    private static bool _overNow;

    /// <summary>Whether the pointer was over the window in the last frame: a click there is not a click on the part behind it.</summary>
    public static bool Over { get; private set; }

    public static readonly ImColor8 White = new(255, 255, 255, 255), Dim = new(255, 255, 255, 205), Faint = new(255, 255, 255, 105),
        Amber = new(255, 200, 87, 255), Red = new(255, 93, 77, 255);

    /// <summary>Once a frame, before any panel draws.</summary>
    public static void NextFrame()
    {
        Over = _overNow;
        _overNow = false;
    }

    private static readonly (ImGuiCol Col, ImColor8 Value)[] Colours =
    {
        (ImGuiCol.WindowBg, new ImColor8(0, 0, 0, 150)),
        (ImGuiCol.ChildBg, new ImColor8(0, 0, 0, 0)),
        (ImGuiCol.PopupBg, new ImColor8(0, 0, 0, 220)),
        (ImGuiCol.TitleBg, new ImColor8(0, 0, 0, 180)),
        (ImGuiCol.TitleBgActive, new ImColor8(0, 0, 0, 200)),
        (ImGuiCol.TitleBgCollapsed, new ImColor8(0, 0, 0, 150)),
        (ImGuiCol.Text, new ImColor8(255, 255, 255, 255)),
        (ImGuiCol.TextDisabled, new ImColor8(255, 255, 255, 150)),
        (ImGuiCol.Border, new ImColor8(255, 255, 255, 115)),
        (ImGuiCol.Separator, new ImColor8(255, 255, 255, 56)),
        (ImGuiCol.FrameBg, new ImColor8(255, 255, 255, 20)),
        (ImGuiCol.FrameBgHovered, new ImColor8(255, 255, 255, 36)),
        (ImGuiCol.FrameBgActive, new ImColor8(255, 255, 255, 52)),
        (ImGuiCol.SliderGrab, new ImColor8(255, 255, 255, 200)),
        (ImGuiCol.SliderGrabActive, new ImColor8(255, 255, 255, 255)),
        (ImGuiCol.CheckMark, new ImColor8(255, 255, 255, 255)),
        (ImGuiCol.Button, new ImColor8(255, 255, 255, 20)),
        (ImGuiCol.ButtonHovered, new ImColor8(255, 255, 255, 46)),
        (ImGuiCol.ButtonActive, new ImColor8(255, 255, 255, 70)),
        (ImGuiCol.Header, new ImColor8(255, 255, 255, 30)),
        (ImGuiCol.HeaderHovered, new ImColor8(255, 255, 255, 40)),
        (ImGuiCol.HeaderActive, new ImColor8(255, 255, 255, 56)),
        (ImGuiCol.ScrollbarBg, new ImColor8(0, 0, 0, 40)),
        (ImGuiCol.ScrollbarGrab, new ImColor8(255, 255, 255, 60)),
        (ImGuiCol.ScrollbarGrabHovered, new ImColor8(255, 255, 255, 90)),
        (ImGuiCol.ScrollbarGrabActive, new ImColor8(255, 255, 255, 120)),
        (ImGuiCol.ResizeGrip, new ImColor8(90, 169, 255, 120)),
        (ImGuiCol.ResizeGripHovered, new ImColor8(90, 169, 255, 200)),
        (ImGuiCol.ResizeGripActive, new ImColor8(90, 169, 255, 255)),
    };
    private static readonly (ImGuiStyleVar Var, float Value)[] Shapes =
    {
        (ImGuiStyleVar.WindowRounding, 0f), (ImGuiStyleVar.ChildRounding, 0f), (ImGuiStyleVar.FrameRounding, 0f),
        (ImGuiStyleVar.GrabRounding, 0f), (ImGuiStyleVar.PopupRounding, 0f), (ImGuiStyleVar.ScrollbarRounding, 0f),
        (ImGuiStyleVar.WindowBorderSize, 0f), (ImGuiStyleVar.ChildBorderSize, 1f), (ImGuiStyleVar.FrameBorderSize, 0f),
    };

    /// <summary>Opens the window (to be closed with End, shown or not). True if its contents are shown.</summary>
    public static bool Begin()
    {
        foreach (var (col, value) in Colours) ImGui.PushStyleColor(col, value);
        foreach (var (v, value) in Shapes) ImGui.PushStyleVar(v, value);
        var main = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(main.Pos.X + main.Size.X - 460f, main.Pos.Y + 120f), ImGuiCond.FirstUseEver);
        // The player's to size, both ways (Rhen, 2026-11-25: "can you make the outliner configurable in
        // size?"): dragged by its edges like any window, and the game keeps the size between sessions. It
        // starts as tall as what is in it; what does not fit scrolls. The list of parts has a height of its
        // own to drag: Panel.BeginList.
        ImGui.SetNextWindowSizeConstraints(new float2(320f, 120f), new float2(1600f, MathF.Max(200f, main.Size.Y - 40f)));
        ImGui.SetNextWindowSize(new float2(460f, 0f), ImGuiCond.FirstUseEver);
        bool open = ImGui.Begin(Title);
        _overNow |= ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
        return open;
    }

    /// <summary>Closes the window Begin opened and takes its look off again.</summary>
    public static void End()
    {
        ImGui.End();
        ImGui.PopStyleVar(Shapes.Length);
        ImGui.PopStyleColor(Colours.Length);
    }

    /// <summary>
    /// A framed list inside the window with a height of its own: the player drags its bottom edge, and
    /// the game keeps that height. It starts tall enough for `rows` lines, up to twelve. Close it with
    /// ImGui.EndChild, shown or not.
    /// </summary>
    public static bool BeginList(string id, int rows)
    {
        float line = ImGui.GetTextLineHeightWithSpacing() + 2f;
        return ImGui.BeginChild(id, new float2(0f, line * Math.Clamp(rows, 3, 12) + 10f), ImGuiChildFlags.Borders | ImGuiChildFlags.ResizeY);
    }

    /// <summary>A section's heading: its name dim and in capitals over a thin line. Always true (the sections no longer fold).</summary>
    public static bool Section(string title, bool openAtFirst = true)
    {
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, Dim);
        ImGui.Text(title.ToUpperInvariant());
        ImGui.PopStyleColor();
        ImGui.Separator();
        return true;
    }

    /// <summary>A sub-heading inside a section, dim and in capitals.</summary>
    public static void Sub(string title)
    {
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, Dim);
        ImGui.Text(title.ToUpperInvariant());
        ImGui.PopStyleColor();
    }

    /// <summary>A line of explanation, dim, wrapped to the window.</summary>
    public static void Note(string text, ImColor8? col = null)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, col ?? Dim);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    /// <summary>
    /// A choice in the flight panel's manner: its word bright and underlined while it is on, dim while it is off, a
    /// faint underline under the pointer. True when clicked. Put it on the line with ImGui.SameLine as wanted.
    /// </summary>
    public static bool Choice(string label, bool on, string? id = null)
    {
        float2 size = ImGui.CalcTextSize(label);
        float2 at = ImGui.GetCursorScreenPos();
        bool clicked = ImGui.InvisibleButton(id ?? label, new float2(size.X + 2f, size.Y + 4f));
        bool hot = ImGui.IsItemHovered();
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        dl.AddText(new float2(at.X + 1f, at.Y + 1f), on ? White : Dim, label);
        if (on || hot) dl.AddLine(new float2(at.X + 1f, at.Y + size.Y + 2f), new float2(at.X + 1f + size.X, at.Y + size.Y + 2f), on ? White : Faint, 1f);
        if (hot) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return clicked;
    }
}
