// LuckyStarMOGAI UI Theme & Widgets, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using System;
using System.Numerics;

namespace LuckyStar;

internal static class UiTheme
{
    public static readonly Vector4 Accent = new(0.29f, 0.66f, 1.00f, 1.00f);
    public static readonly Vector4 AccentHover = new(0.39f, 0.73f, 1.00f, 1.00f);
    public static readonly Vector4 AccentActive = new(0.22f, 0.56f, 0.92f, 1.00f);
    public static readonly Vector4 Success = new(0.30f, 0.85f, 0.55f, 1.00f);
    public static readonly Vector4 Warning = new(0.96f, 0.73f, 0.26f, 1.00f);
    public static readonly Vector4 Danger = new(0.91f, 0.35f, 0.35f, 1.00f);
    public static readonly Vector4 DangerHover = new(0.96f, 0.44f, 0.44f, 1.00f);
    public static readonly Vector4 DangerActive = new(0.80f, 0.27f, 0.27f, 1.00f);
    public static readonly Vector4 Muted = new(0.64f, 0.69f, 0.77f, 1.00f);
    public static readonly Vector4 TextBright = new(0.95f, 0.96f, 0.99f, 1.00f);
    public static readonly Vector4 ForcedOpen = new(0.92f, 0.56f, 0.16f, 1.00f);
    public static readonly Vector4 HighProgressGold = new(0.86f, 0.71f, 0.28f, 1.00f);
    public static readonly Vector4 MidProgressGreen = new(0.24f, 0.78f, 0.46f, 1.00f);
    public static readonly Vector4 White = new(1.00f, 1.00f, 1.00f, 1.00f);
    public static readonly Vector4 CapsuleTextWhite = new(0.98f, 0.99f, 1.00f, 1.00f);

    // Pre-packed ABGR uint colors to avoid per-frame ColorConvertFloat4ToU32 calls in draw loops.
    public static readonly uint AccentU32 = Pack(Accent);
    public static readonly uint SuccessU32 = Pack(Success);
    public static readonly uint WarningU32 = Pack(Warning);
    public static readonly uint DangerU32 = Pack(Danger);
    public static readonly uint MutedU32 = Pack(Muted);
    public static readonly uint TextBrightU32 = Pack(TextBright);
    public static readonly uint ForcedOpenU32 = Pack(ForcedOpen);
    public static readonly uint HighProgressGoldU32 = Pack(HighProgressGold);
    public static readonly uint MidProgressGreenU32 = Pack(MidProgressGreen);
    public static readonly uint WhiteU32 = Pack(White);
    public static readonly uint CapsuleTextWhiteU32 = Pack(CapsuleTextWhite);
    public static readonly uint CardBgU32 = Pack(new(0.11f, 0.13f, 0.17f, 0.82f));
    public static readonly uint CardBorderU32 = Pack(new(0.42f, 0.50f, 0.64f, 0.24f));
    public static readonly uint ActiveRowU32 = Pack(new(0.22f, 0.72f, 0.46f, 0.16f));
    public static readonly uint CapsuleBaseU32 = Pack(new(0.09f, 0.11f, 0.15f, 0.92f));
    public static readonly uint ProgressTrackU32 = Pack(new(0.14f, 0.17f, 0.22f, 0.95f));
    public static readonly uint CooldownBarBgU32 = Pack(new(0.13f, 0.15f, 0.21f, 0.85f));
    public static readonly uint CooldownBarHoverU32 = Pack(new(0.18f, 0.21f, 0.28f, 0.90f));
    public static readonly uint CooldownBarBorderU32 = Pack(new(0.40f, 0.46f, 0.58f, 0.22f));
    public static readonly uint StripHoverBgU32 = Pack(new(0.22f, 0.27f, 0.37f, 0.65f));
    public static readonly uint StripTravelingBgU32 = Pack(new(0.16f, 0.30f, 0.48f, 0.56f));
    public static readonly uint StripHomeBgU32 = Pack(new(0.14f, 0.36f, 0.26f, 0.34f));
    public static readonly uint StripHighBgU32 = Pack(new(0.32f, 0.23f, 0.11f, 0.34f));
    public static readonly uint StripOpenBgU32 = Pack(new(0.14f, 0.21f, 0.24f, 0.36f));
    public static readonly uint StripSoonBgU32 = Pack(new(0.13f, 0.20f, 0.32f, 0.34f));
    public static readonly uint StripCooldownBgU32 = Pack(new(0.14f, 0.16f, 0.22f, 0.28f));
    public static readonly uint StripTravelingBorderU32 = Pack(Accent with { W = 0.75f });
    public static readonly uint StripHomeBorderU32 = Pack(MidProgressGreen with { W = 0.45f });
    public static readonly uint GoBtnDisabledBgU32 = Pack(new(0.22f, 0.28f, 0.38f, 0.45f));
    public static readonly uint GoBtnBgU32 = Pack(new(0.22f, 0.42f, 0.66f, 0.96f));
    public static readonly uint GoBtnHoverBgU32 = Pack(new(0.28f, 0.52f, 0.78f, 1.00f));
    public static readonly uint GoBtnActiveBgU32 = Pack(new(0.18f, 0.36f, 0.58f, 1.00f));
    public static readonly uint GoBtnCancelBgU32 = Pack(new(0.76f, 0.24f, 0.26f, 0.95f));
    public static readonly uint GoBtnCancelHoverBgU32 = Pack(DangerHover);
    public static readonly uint GoBtnCancelActiveBgU32 = Pack(DangerActive);
    public static readonly uint ExpOpenBgU32 = Pack(new(0.18f, 0.64f, 0.36f, 0.95f));
    public static readonly uint ExpRubyBgU32 = Pack(new(0.21f, 0.43f, 0.70f, 0.92f));
    public static readonly uint ExpIdleBgU32 = Pack(new(0.24f, 0.36f, 0.56f, 0.90f));
    public static readonly uint FarmStripBgU32 = Pack(new(0.12f, 0.15f, 0.20f, 0.78f));
    public static readonly uint FarmStripBorderU32 = Pack(new(0.42f, 0.50f, 0.64f, 0.18f));
    public static readonly uint FarmStripRubyBgU32 = Pack(new(0.14f, 0.22f, 0.34f, 0.40f));
    public static readonly uint FarmStripRubyBorderU32 = Pack(new(0.29f, 0.66f, 1.00f, 0.30f));
    public static readonly uint FarmStripActiveBorderU32 = Pack(new(0.24f, 0.78f, 0.46f, 0.52f));
    public static readonly uint FarmStripActiveBgU32 = Pack(new(0.14f, 0.36f, 0.26f, 0.36f));
    public static readonly Vector4 GhostBtnBg = new(0.13f, 0.16f, 0.22f, 0.78f);
    public static readonly Vector4 GhostBtnHover = new(0.19f, 0.24f, 0.33f, 0.92f);
    public static readonly Vector4 GhostBtnActive = new(0.16f, 0.21f, 0.29f, 1.00f);
    public static readonly Vector4 GhostBtnBorder = new(0.47f, 0.57f, 0.73f, 0.46f);
    public static readonly Vector4 GhostBtnFg = new(0.84f, 0.88f, 0.94f, 1.00f);

    public static uint Pack(Vector4 c)
    {
        var r = (uint)Math.Clamp((int)MathF.Round(c.X * 255f), 0, 255);
        var g = (uint)Math.Clamp((int)MathF.Round(c.Y * 255f), 0, 255);
        var b = (uint)Math.Clamp((int)MathF.Round(c.Z * 255f), 0, 255);
        var a = (uint)Math.Clamp((int)MathF.Round(c.W * 255f), 0, 255);
        return r | (g << 8) | (b << 16) | (a << 24);
    }

    public static uint PackWithAlpha(Vector4 c, float alpha) => Pack(c with { W = alpha });

    // CN 4 Data Center distinct badge colors (white bold text on rich rounded square, matching ref image 2).
    public static readonly Vector4 DcChocobo = new(0.84f, 0.53f, 0.12f, 1.00f); // 鸟: 暖琥珀橙
    public static readonly Vector4 DcMoogle = new(0.84f, 0.20f, 0.46f, 1.00f);  // 猪: 饱和玫红
    public static readonly Vector4 DcFatCat = new(0.55f, 0.34f, 0.86f, 1.00f);  // 猫: 柔雅紫罗兰
    public static readonly Vector4 DcDog = new(0.15f, 0.55f, 0.86f, 1.00f);     // 狗: 清亮天蓝
    private static readonly uint DcChocoboU32 = Pack(DcChocobo);
    private static readonly uint DcMoogleU32 = Pack(DcMoogle);
    private static readonly uint DcFatCatU32 = Pack(DcFatCat);
    private static readonly uint DcDogU32 = Pack(DcDog);

    public static Vector4 DcColor(string dc) => dc switch
    {
        "陆行鸟" => DcChocobo,
        "莫古力" => DcMoogle,
        "猫小胖" => DcFatCat,
        "豆豆柴" => DcDog,
        _ => Accent
    };

    public static uint DcColorU32(string dc) => dc switch
    {
        "陆行鸟" => DcChocoboU32,
        "莫古力" => DcMoogleU32,
        "猫小胖" => DcFatCatU32,
        "豆豆柴" => DcDogU32,
        _ => AccentU32
    };

    public static readonly Vector4 CardBg = new(0.11f, 0.13f, 0.17f, 0.82f);
    public static readonly Vector4 CardBorder = new(0.42f, 0.50f, 0.64f, 0.24f);
    public static readonly Vector4 FrameBg = new(0.16f, 0.19f, 0.25f, 0.90f);
    public static readonly Vector4 FrameHover = new(0.21f, 0.25f, 0.33f, 0.95f);
    public static readonly Vector4 FrameActive = new(0.24f, 0.31f, 0.42f, 1.00f);
    public static readonly Vector4 ActiveRow = new(0.22f, 0.72f, 0.46f, 0.16f);

    public readonly struct StyleScope : IDisposable
    {
        private readonly int colors;
        private readonly int vars;
        public StyleScope(int colors, int vars) { this.colors = colors; this.vars = vars; }
        public void Dispose()
        {
            if (vars > 0) ImGui.PopStyleVar(vars);
            if (colors > 0) ImGui.PopStyleColor(colors);
        }
    }

    public static StyleScope PushScope()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 10));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 4.5f));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 5f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, 5f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 6f);

        ImGui.PushStyleColor(ImGuiCol.ChildBg, CardBg);
        ImGui.PushStyleColor(ImGuiCol.Border, CardBorder);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, FrameBg);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, FrameHover);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, FrameActive);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.19f, 0.24f, 0.32f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.25f, 0.33f, 0.45f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.20f, 0.28f, 0.40f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Accent);
        ImGui.PushStyleColor(ImGuiCol.Tab, new Vector4(0.14f, 0.17f, 0.23f, 0.90f));
        ImGui.PushStyleColor(ImGuiCol.TabHovered, new Vector4(0.24f, 0.48f, 0.78f, 0.85f));
        ImGui.PushStyleColor(ImGuiCol.TabActive, new Vector4(0.20f, 0.44f, 0.72f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.17f, 0.22f, 0.30f, 0.88f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.23f, 0.31f, 0.43f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.20f, 0.38f, 0.62f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.Separator, new Vector4(0.42f, 0.50f, 0.64f, 0.22f));
        return new StyleScope(16, 8);
    }

    public static bool PrimaryButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.17f, 0.48f, 0.84f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, AccentActive);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static bool DangerButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.76f, 0.24f, 0.26f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, DangerHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, DangerActive);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static bool SuccessButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.17f, 0.58f, 0.38f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.68f, 0.45f, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.14f, 0.48f, 0.31f, 1.00f));
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static bool GhostButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGui.PushStyleColor(ImGuiCol.Button, GhostBtnBg);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, GhostBtnHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, GhostBtnActive);
        ImGui.PushStyleColor(ImGuiCol.Border, GhostBtnBorder);
        ImGui.PushStyleColor(ImGuiCol.Text, GhostBtnFg);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar();
        return clicked;
    }

    public static void DrawStatusDot(Vector4 color, float radius = 4.5f, bool glow = false)
    {
        var pos = ImGui.GetCursorScreenPos();
        var frameH = ImGui.GetFrameHeight();
        var center = new Vector2(pos.X + radius + 2, pos.Y + frameH * 0.5f);
        var dl = ImGui.GetWindowDrawList();
        if (glow)
        {
            var halo = color with { W = 0.26f };
            dl.AddCircleFilled(center, radius + 3.2f, ImGui.ColorConvertFloat4ToU32(halo), 16);
        }
        dl.AddCircleFilled(center, radius, ImGui.ColorConvertFloat4ToU32(color), 16);
        ImGui.Dummy(new Vector2(radius * 2 + 4, frameH));
    }

    public static void DrawBadge(string text, Vector4 tint, string? tooltip = null)
        => DrawBadge(text, tint, tooltip == null ? null : () => tooltip);

    public static void DrawBadge(string text, Vector4 tint, Func<string>? tooltipFactory)
    {
        var textSize = ImGui.CalcTextSize(text);
        var padX = 8f;
        var height = Math.Max(ImGui.GetTextLineHeight() + 6f, ImGui.GetFrameHeight() - 2f);
        var width = textSize.X + padX * 2f + 10f;
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(pos, end, PackWithAlpha(tint, 0.15f), height * 0.5f);
        dl.AddRect(pos, end, PackWithAlpha(tint, 0.42f), height * 0.5f, ImDrawFlags.None, 1f);

        var dotCenter = new Vector2(pos.X + padX + 2.5f, pos.Y + height * 0.5f);
        dl.AddCircleFilled(dotCenter, 3.2f, Pack(tint), 12);

        var textPos = new Vector2(pos.X + padX + 9f, pos.Y + (height - textSize.Y) * 0.5f);
        dl.AddText(textPos, TextBrightU32, text);

        ImGui.Dummy(new Vector2(width, height));
        if (tooltipFactory != null && ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltipFactory());
    }

    public static void DrawTag(string text, Vector4 tint)
    {
        var textSize = ImGui.CalcTextSize(text);
        var padX = 5.5f;
        var height = ImGui.GetTextLineHeight() + 3f;
        var width = textSize.X + padX * 2f;
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(tint.X, tint.Y, tint.Z, 0.18f)), 4f);
        dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(tint.X, tint.Y, tint.Z, 0.45f)), 4f);
        dl.AddText(new Vector2(pos.X + padX, pos.Y + (height - textSize.Y) * 0.5f), ImGui.ColorConvertFloat4ToU32(tint), text);
        ImGui.Dummy(new Vector2(width, height));
    }

    public static void DrawSolidPill(string text, Vector4 bg, Vector4? textColor = null, float minWidth = 0f, float padX = 6f)
    {
        var textSize = ImGui.CalcTextSize(text);
        var height = ImGui.GetTextLineHeight() + 4f;
        var width = Math.Max(minWidth, textSize.X + padX * 2f);
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();

        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(bg), 4f);
        var fg = textColor ?? new Vector4(0.98f, 0.99f, 1.00f, 1.00f);
        dl.AddText(new Vector2(pos.X + (width - textSize.X) * 0.5f, pos.Y + (height - textSize.Y) * 0.5f),
            ImGui.ColorConvertFloat4ToU32(fg), text);
        ImGui.Dummy(new Vector2(width, height));
    }

    public static void DrawDcPill(string dc)
    {
        var badge = FarmGateSpecs.DcShortBadge(dc);
        var color = DcColor(dc);
        var size = Math.Max(22f, ImGui.GetTextLineHeight() + 5f);
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + size, pos.Y + size);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(color), 5f);
        var ts = ImGui.CalcTextSize(badge);
        dl.AddText(new Vector2(pos.X + (size - ts.X) * 0.5f, pos.Y + (size - ts.Y) * 0.5f - 0.5f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 1f)), badge);
        ImGui.Dummy(new Vector2(size, size));
    }

    /// <summary>
    /// Ref-image-2 style gate progress capsule: dark translucent base, soft tinted fill,
    /// crisp 2.5px bright progress accent bar along the bottom edge, subtle border, centered pure white label.
    /// </summary>
    public static void DrawGateCapsule(float fraction, string label, Vector4 tint, float width = 104f, float height = 22f)
    {
        fraction = Math.Clamp(fraction, 0f, 1f);
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();
        const float radius = 5f;

        // Dark charcoal capsule base
        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(0.09f, 0.11f, 0.15f, 0.92f)), radius);

        if (fraction > 0.005f)
        {
            var fillW = Math.Max(radius * 1.4f, width * fraction);
            var fillX = Math.Min(end.X, pos.X + fillW);
            var roundFlags = fraction >= 0.97f ? ImDrawFlags.RoundCornersAll : ImDrawFlags.RoundCornersLeft;
            // Soft translucent progress wash
            dl.AddRectFilled(pos, new Vector2(fillX, end.Y),
                ImGui.ColorConvertFloat4ToU32(tint with { W = 0.36f }), radius, roundFlags);
            // Crisp bright bottom accent bar (signature visual of ref image 2)
            var barTop = Math.Max(pos.Y, end.Y - 2.6f);
            dl.AddRectFilled(new Vector2(pos.X + 1f, barTop), new Vector2(Math.Max(pos.X + 4f, fillX - 1f), end.Y - 0.5f),
                ImGui.ColorConvertFloat4ToU32(tint with { W = 0.96f }), 1.5f);
        }

        // Crisp subtle outline in matching tint
        dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(tint with { W = 0.58f }), radius, ImDrawFlags.None, 1f);

        // Centered crisp white label
        var textSize = ImGui.CalcTextSize(label);
        var textPos = new Vector2(pos.X + (width - textSize.X) * 0.5f, pos.Y + (height - textSize.Y) * 0.5f - 0.5f);
        dl.AddText(textPos, ImGui.ColorConvertFloat4ToU32(new Vector4(0.98f, 0.99f, 1.00f, 1.00f)), label);
        ImGui.Dummy(new Vector2(width, height));
    }

    public static void DrawInlineMeterPill(float fraction, string label, Vector4 fillColor, float width, float height = 20f) =>
        DrawGateCapsule(fraction, label, fillColor, width, height);

    public static bool SegmentButton(string label, bool active, Vector4? activeColor = null, Vector2 size = default)
    {
        if (!active) return ImGui.Button(label, size);
        var c = activeColor ?? Accent;
        ImGui.PushStyleColor(ImGuiCol.Button, c with { W = 0.85f });
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, c with { W = 0.95f });
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, c);
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static void DrawProgressBar(float fraction, string overlay, Vector4 fillColor, float height = 18f)
    {
        fraction = Math.Clamp(fraction, 0f, 1f);
        var padRight = CardStack.Count > 0 ? 10f : 0f;
        var width = Math.Max(40f, ImGui.GetContentRegionAvail().X - padRight);
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + width, pos.Y + height);
        var dl = ImGui.GetWindowDrawList();
        var radius = height * 0.35f;

        dl.AddRectFilled(pos, end, ImGui.ColorConvertFloat4ToU32(new Vector4(0.14f, 0.17f, 0.22f, 0.95f)), radius);
        if (fraction > 0.001f)
        {
            var fillWidth = Math.Max(radius * 2f, width * fraction);
            var fillEnd = new Vector2(Math.Min(end.X, pos.X + fillWidth), end.Y);
            dl.AddRectFilled(pos, fillEnd, ImGui.ColorConvertFloat4ToU32(fillColor with { W = 0.85f }), radius);
        }
        dl.AddRect(pos, end, ImGui.ColorConvertFloat4ToU32(CardBorder), radius);

        if (!string.IsNullOrEmpty(overlay))
        {
            var textSize = ImGui.CalcTextSize(overlay);
            var textPos = new Vector2(pos.X + (width - textSize.X) * 0.5f, pos.Y + (height - textSize.Y) * 0.5f);
            dl.AddText(textPos, ImGui.ColorConvertFloat4ToU32(TextBright), overlay);
        }
        ImGui.Dummy(new Vector2(width, height));
    }

    private static readonly System.Collections.Generic.Stack<(Vector2 TopLeft, float Width)> CardStack = new();

    public static bool BeginCard(string id, float width = 0f)
    {
        var padX = 10f;
        var padY = 8f;
        var pos = ImGui.GetCursorScreenPos();
        var localX = ImGui.GetCursorPosX();
        var availW = width > 0f ? Math.Max(40f, width) : Math.Max(40f, ImGui.GetContentRegionAvail().X);
        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        CardStack.Push((pos, availW));

        ImGui.PushID(id);
        ImGui.BeginGroup();
        ImGui.SetCursorScreenPos(new Vector2(pos.X + padX, pos.Y + padY));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(localX + availW - padX);
        ImGui.PushItemWidth(Math.Max(60f, availW - padX * 2f));
        return true;
    }

    public static void CardSeparator()
    {
        if (CardStack.Count == 0) { ImGui.Separator(); return; }
        var (topLeft, width) = CardStack.Peek();
        var y = ImGui.GetCursorScreenPos().Y + 2f;
        var dl = ImGui.GetWindowDrawList();
        dl.AddLine(new Vector2(topLeft.X + 10f, y), new Vector2(topLeft.X + width - 10f, y), ImGui.ColorConvertFloat4ToU32(CardBorder), 1f);
        ImGui.Dummy(new Vector2(0, 5f));
    }

    public static void EndCard()
    {
        const float padY = 8f;
        ImGui.PopItemWidth();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var contentMax = ImGui.GetItemRectMax();
        var (topLeft, width) = CardStack.Pop();
        var bottomRight = new Vector2(topLeft.X + width, Math.Max(topLeft.Y + padY * 2f + 4f, contentMax.Y + padY));

        ImGui.SetCursorScreenPos(topLeft);
        ImGui.Dummy(new Vector2(width, bottomRight.Y - topLeft.Y));
        ImGui.EndGroup();
        ImGui.PopID();

        var dl = ImGui.GetWindowDrawList();
        dl.ChannelsSetCurrent(0);
        dl.AddRectFilled(topLeft, bottomRight, CardBgU32, 6f);
        dl.AddRect(topLeft, bottomRight, CardBorderU32, 6f, ImDrawFlags.None, 1f);
        dl.ChannelsMerge();
    }

    public static void SameLineRightAligned(float width, float rightPadding = 10f)
    {
        var rightLocal = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - rightPadding;
        var prevRightLocal = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX();
        if (rightLocal - width > prevRightLocal + 8f)
            ImGui.SameLine(rightLocal - width);
        else
            ImGui.SameLine();
    }

    public static void SectionTitle(string title, string? subtitle = null)
    {
        ImGui.TextColored(Accent, title);
        if (!string.IsNullOrEmpty(subtitle))
        {
            ImGui.SameLine();
            ImGui.TextColored(Muted, subtitle);
        }
    }

    public static string FormatElapsed(TimeSpan? elapsed)
    {
        if (elapsed is not { } span) return "--:--";
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes:00}:{span.Seconds:00}";
    }
}
