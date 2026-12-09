using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace ProcAeroParts.Ksa;

/// <summary>A colour without its opacity; every draw call gives the opacity.</summary>
internal readonly struct Rgb(byte r, byte g, byte b)
{
    public readonly byte R = r, G = g, B = b;
    public ImColor8 A(float alpha) => new(R, G, B, (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255));
}

/// <summary>
/// Thin lines and edged text on one ImGui draw list, for the flight panel (FlightHud). The same look as the
/// SpatialHud mod's own drawing, copied here rather than shared so this mod needs nothing from that one:
/// hairlines with a dark stroke under them, and text with a dark edge, since there is no panel behind
/// either and a pale line over a sunlit cloud would vanish.
/// </summary>
internal sealed class HudPen
{
    public static readonly Rgb Shadow = new(0x08, 0x0b, 0x12);
    public ImDrawListPtr Dl;
    public ImFontPtr Font;
    public float FontBase = 13f, Hair = 1f, TextScale = 1.25f;
    /// <summary>Lines get the dark stroke under them. Off for what is drawn on a panel's black (the bar's controls and icons, Chrome.cs), where the stroke only thickens a small drawing.</summary>
    public bool Under = true;

    private static float2 F(Vector2 v) => new(v.X, v.Y);
    private static bool Ok(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

    /// <summary>
    /// The smallest box round everything drawn since <see cref="ResetBounds"/> (lines with their dark stroke, text
    /// with its edge, filled shapes): the flight panel's black backing is sized from it, so the black covers what
    /// is actually drawn. It had been worked out from the columns' nominal width, and text and buttons past that
    /// width stood outside it (Rhen, 2026-11-30: "the black background for the proc aero menu doesn't cover the
    /// whole thing").
    /// </summary>
    public Vector2 BoundsMin, BoundsMax;
    public bool HasBounds => BoundsMax.X >= BoundsMin.X;
    public void ResetBounds() { BoundsMin = new(float.MaxValue); BoundsMax = new(float.MinValue); }
    private void Grow(Vector2 p, float pad = 0f)
    {
        if (!Ok(p)) return;
        BoundsMin = Vector2.Min(BoundsMin, p - new Vector2(pad));
        BoundsMax = Vector2.Max(BoundsMax, p + new Vector2(pad));
    }

    /// <summary>
    /// While not null, every text drawn is noted here with its box: the flight panel's own check for words drawn over
    /// one another (FlightHud.Faults; Rhen, 2026-12-04: "there's overlapping text").
    /// </summary>
    public List<(Vector2 Min, Vector2 Max, string Text)>? Seen;

    public void Begin(ImDrawListPtr dl)
    {
        ResetBounds();
        Dl = dl;
        Font = ImGui.GetFont();
        FontBase = MathF.Max(1f, ImGui.GetFontSize());
    }

    public void Line(Vector2 a, Vector2 b, Rgb col, float alpha, float width = 0f)
    {
        if (alpha <= 0.01f || !Ok(a) || !Ok(b)) return;
        float w = width > 0f ? width : Hair;
        Grow(a, w + 1f); Grow(b, w + 1f);
        if (Under) Dl.AddLine(F(a), F(b), Shadow.A(alpha * 0.55f), w + 2f);
        Dl.AddLine(F(a), F(b), col.A(alpha), w);
    }

    public void Circle(Vector2 c, float radius, Rgb col, float alpha, float width = 0f, int segments = 0)
    {
        if (alpha <= 0.01f || !Ok(c)) return;
        float w = width > 0f ? width : Hair;
        Grow(c, radius + w + 1f);
        if (Under) Dl.AddCircle(F(c), radius, Shadow.A(alpha * 0.55f), segments, w + 2f);
        Dl.AddCircle(F(c), radius, col.A(alpha), segments, w);
    }

    /// <summary>A filled shape through the given points, which need not be convex.</summary>
    public void Fill(ReadOnlySpan<Vector2> pts, Rgb col, float alpha)
    {
        if (alpha <= 0.01f || pts.Length < 3) return;
        Span<float2> f = stackalloc float2[pts.Length];
        for (int i = 0; i < pts.Length; i++)
        {
            if (!Ok(pts[i])) return;
            f[i] = F(pts[i]);
        }
        foreach (Vector2 q in pts) Grow(q);
        Dl.AddConcavePolyFilled(f, col.A(alpha));
    }

    public void Rect(Vector2 min, Vector2 max, Rgb col, float alpha, float width = 0f)
    {
        if (alpha <= 0.01f) return;
        Grow(min); Grow(max);
        Dl.AddRect(F(min), F(max), col.A(alpha), 0f, ImDrawFlags.None, width > 0f ? width : Hair);
    }

    public void RectFilled(Vector2 min, Vector2 max, Rgb col, float alpha, float rounding = 0f)
    {
        if (alpha <= 0.01f) return;
        Grow(min); Grow(max);
        Dl.AddRectFilled(F(min), F(max), col.A(alpha), rounding);
    }

    public void Triangle(Vector2 a, Vector2 b, Vector2 c, Rgb col, float alpha, bool filled)
    {
        if (alpha <= 0.01f) return;
        Grow(a); Grow(b); Grow(c);
        if (filled) Dl.AddTriangleFilled(F(a), F(b), F(c), col.A(alpha));
        else Dl.AddTriangle(F(a), F(b), F(c), col.A(alpha), Hair);
    }

    public float TextWidth(string s, float size) => s.Length == 0 ? 0f : ImGui.CalcTextSize(s).X * size * TextScale / FontBase;

    /// <summary>One line of text, centred vertically on <paramref name="at"/>; align 0 left, 0.5 centre, 1 right. Returns its width.</summary>
    /// <summary>How much brighter every text is drawn than its caller asks (see Text).</summary>
    public const float TextLift = 1.3f;

    public float Text(Vector2 at, string s, Rgb col, float alpha, float size, float align = 0f)
    {
        // Every text a third brighter than asked, capped at full: Rhen, 2026-12-09, "can you brighten up all the text in
        // all of the UIs?". Multiplied, not lifted, so a text faded to nothing stays nothing.
        alpha = MathF.Min(1f, alpha * TextLift);
        if (s.Length == 0 || alpha <= 0.01f || !Ok(at)) return 0f;
        float w = TextWidth(s, size);
        size *= TextScale;
        Vector2 p = new(MathF.Round(at.X - w * align), MathF.Round(at.Y - size * 0.5f));
        Grow(p - Vector2.One); Grow(p + new Vector2(w, size) + Vector2.One);
        Seen?.Add((p, p + new Vector2(w, size), s));
        ImColor8 edge = Shadow.A(alpha * 0.85f);
        Dl.AddText(Font, size, F(p + new Vector2(1, 1)), edge, s);
        Dl.AddText(Font, size, F(p + new Vector2(-1, 1)), edge, s);
        Dl.AddText(Font, size, F(p + new Vector2(1, -1)), edge, s);
        Dl.AddText(Font, size, F(p + new Vector2(-1, -1)), edge, s);
        Dl.AddText(Font, size, F(p), col.A(alpha), s);
        return w;
    }
}
