// LuckyStarMOGAI Settings Tab, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using System;
using System.Numerics;

namespace LuckyStar;

public sealed partial class MainWindow
{
    private long cachedEorzeaUnix = -1;
    private string cachedEorzeaDateText = "";
    private bool cachedEorzeaFullMoon;

    private (string Text, bool FullMoon) GetCachedEorzeaDate()
    {
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (nowUnix != cachedEorzeaUnix)
        {
            cachedEorzeaUnix = nowUnix;
            cachedEorzeaDateText = FarmProfiles.EorzeaDate(nowUnix);
            cachedEorzeaFullMoon = FarmGateEvaluator.EvaluateOkinaMoon(nowUnix).IsFullMoon;
        }
        return (cachedEorzeaDateText, cachedEorzeaFullMoon);
    }

    private void DrawSettingsTab()
    {
        var config = Plugin.Configuration;
        var navStatus = cachedNavStatus;
        var (etText, isFullMoon) = GetCachedEorzeaDate();

        // Compact single-row navigation status bar + current ET moon indicator
        if (UiTheme.BeginCard("NavStatusBar"))
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Accent, "自动寻路");
            ImGui.SameLine(0, 8f);

            DrawCompactNavBadge("Navex", "首选", navStatus.NavexLoaded, navStatus.NavexReady, navStatus.Active == NavigationBackend.Navex, navStatus.Active == NavigationBackend.Navex ? navStatus.BuildProgress : null);
            ImGui.SameLine(0, 6f);
            DrawCompactNavBadge("vnavmesh", "回退", navStatus.VnavLoaded, navStatus.VnavReady, navStatus.Active == NavigationBackend.Vnavmesh, null);

            var etDisplay = isFullMoon ? $"{etText}（满月）" : etText;
            var etW = ImGui.CalcTextSize(etDisplay).X + 4f;
            var prevRightLocal = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX();
            var rightLocal = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - 10f;
            if (rightLocal - etW > prevRightLocal + 10f)
                ImGui.SameLine(rightLocal - etW);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(isFullMoon ? UiTheme.Success : UiTheme.Warning, etDisplay);
        }
        UiTheme.EndCard();

        ImGui.Spacing();

        var availW = ImGui.GetContentRegionAvail().X;
        const float colGap = 8f;
        if (availW >= 560f)
        {
            var colW = (availW - colGap) * 0.5f;
            var startPos = ImGui.GetCursorScreenPos();
            DrawFarmSettingsCard(config, colW);
            var leftBottom = ImGui.GetItemRectMax().Y;

            ImGui.SetCursorScreenPos(new Vector2(startPos.X + colW + colGap, startPos.Y));
            DrawSafetyNotifyCard(config, colW);
            var rightBottom = ImGui.GetItemRectMax().Y;

            ImGui.SetCursorScreenPos(new Vector2(startPos.X, MathF.Max(leftBottom, rightBottom)));
            ImGui.Dummy(Vector2.Zero);
        }
        else
        {
            DrawFarmSettingsCard(config, 0f);
            ImGui.Spacing();
            DrawSafetyNotifyCard(config, 0f);
        }
    }

    private void DrawFarmSettingsCard(Configuration config, float width)
    {
        if (!UiTheme.BeginCard("FarmSettingsCard", width)) { UiTheme.EndCard(); return; }
        UiTheme.SectionTitle("农怪与红玉海");
        UiTheme.CardSeparator();

        ImGui.BeginDisabled(controller.IsRunning);
        if (config.Rotation is RotationProvider.RotationSolverReborn or RotationProvider.Prome)
        {
            if (ImGui.Checkbox("一键托管循环（自动启停）", ref config.AllowRotationStart))
                config.Save();
        }
        if (ImGui.Checkbox("原版六项达标自动停止", ref config.StopLegacyOnGoal))
            config.Save();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("不改动原版巡点算法，仅外层统计本机视野死亡；达到社区参考数量（卢克洛塔 50，其余 100）时自动停止。");

        if (ImGui.Checkbox("红玉海：小怪间自动上坐骑", ref config.MountBetweenTargets))
            config.Save();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("潜水时也会自动骑乘赶路。");
        if (config.MountBetweenTargets && ImGui.Checkbox("红玉海：骑乘飞行寻路（含洞内）", ref config.FlyBetweenTargets))
            config.Save();

        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.Muted, "洞穴：");
        var caveRowRightX = ImGui.GetCursorScreenPos().X + (width > 0f ? width - 20f : ImGui.GetContentRegionAvail().X - 10f);
        for (var i = 0; i < RubyCaves.All.Length; i++)
        {
            var cbW = CheckboxWidth(RubyCaves.All[i].Name);
            if (ImGui.GetItemRectMax().X + 6f + cbW <= caveRowRightX)
                ImGui.SameLine(0, 6f);
            if (ImGui.Checkbox(RubyCaves.All[i].Name, ref config.RubyCaves[i])) config.Save();
        }
        ImGui.EndDisabled();

        UiTheme.CardSeparator();
        if (ImGui.Checkbox("进闸前往：落地自动开农（默认关）", ref config.AutoStartFarmAfterTravel))
            config.Save();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("与进闸页「落地自动开农」同步；跨服落地后最多等待 30 秒，切图/切服/死亡会取消。");

        ImGui.Spacing();
        ImGui.TextColored(UiTheme.Muted, "请勿同时运行原版 LuckyStar 或 RankA helper 找怪；Wrath 严格限目标时请关闭 AoEIgnoreManual。");
        UiTheme.EndCard();
    }

    private void DrawSafetyNotifyCard(Configuration config, float width)
    {
        if (!UiTheme.BeginCard("SafetyNotifyCard", width)) { UiTheme.EndCard(); return; }
        UiTheme.SectionTitle("安全、狩猎与提醒");
        UiTheme.CardSeparator();

        DrawRightAlignedIntRow("连续死亡熔断上限", "次##MaxDeath", ref config.MaxDeathRecoveries, 1, 10, width,
            "单次会话连续死亡超过此次数将触发熔断并停止任务；产生有效击杀或重新启动后清零。");
        DrawRightAlignedIntRow("装备低耐久预警阈值", "%##Durability", ref config.DurabilityWarningThreshold, 0, 50, width,
            "挂机期间每 30 秒检查一次身上装备（跳过灵魂水晶），低于此阈值提醒一次；设为 0 关闭。");

        UiTheme.CardSeparator();

        if (ImGui.Checkbox("B 怪死亡自动复活返回", ref config.BRankDeathRecovery))
            config.Save();
        if (ImGui.Checkbox("B 怪遇活 S 怪提醒", ref config.AlertSRankDuringBRank))
            config.Save();
        if (config.AlertSRankDuringBRank)
        {
            ImGui.Indent(18f);
            if (ImGui.Checkbox("遇活 S 怪自动停止巡航", ref config.StopBRankOnSRank))
                config.Save();
            ImGui.Unindent(18f);
        }

        if (ImGui.Checkbox("启用迷你悬浮条（/luckystar hud）", ref config.ShowMiniHud))
            config.Save();
        if (config.ShowMiniHud)
        {
            ImGui.Indent(18f);
            if (ImGui.Checkbox("仅运行期间显示悬浮条", ref config.MiniHudOnlyWhenRunning))
                config.Save();
            ImGui.Unindent(18f);
        }
        if (ImGui.Checkbox("完成或遇 S 怪播放提示音", ref config.PlayNotificationSound))
            config.Save();
        if (ImGui.Checkbox("开发者模式（Debug 页签）", ref config.DevMode))
            config.Save();

        UiTheme.EndCard();
    }

    private static void DrawRightAlignedIntRow(string label, string inputLabel, ref int value, int min, int max, float cardWidth, string tooltip)
    {
        var labelStartX = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextBright, label);
        const float inputW = 76f;
        var unitEnd = inputLabel.IndexOf('#');
        var unitText = unitEnd >= 0 ? inputLabel[..unitEnd] : inputLabel;
        var ctrlTotalW = inputW + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(unitText).X;
        var rightLocal = cardWidth > 0f
            ? labelStartX + cardWidth - 20f
            : labelStartX + ImGui.GetContentRegionAvail().X - 10f;
        var prevRightLocal = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX();
        if (rightLocal - ctrlTotalW > prevRightLocal + 8f)
            ImGui.SameLine(rightLocal - ctrlTotalW);
        else
            ImGui.SameLine();

        ImGui.SetNextItemWidth(inputW);
        if (ImGui.InputInt(inputLabel, ref value))
        {
            value = Math.Clamp(value, min, max);
            Plugin.Configuration.Save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
    }

    private static void DrawCompactNavBadge(string name, string role, bool loaded, bool ready, bool isActive, float? buildProgress)
    {
        var tint = !loaded ? UiTheme.Muted : isActive && ready ? UiTheme.Success : ready ? UiTheme.Accent : UiTheme.Warning;
        var label = !loaded
            ? $"{name} · 未装载"
            : isActive && ready
                ? $"{name} · {role}生效中"
                : ready
                    ? $"{name} · {role}就绪"
                    : buildProgress is { } pct
                        ? $"{name} · 加载 {Math.Clamp((int)Math.Round(pct * 100f), 0, 99)}%"
                        : $"{name} · 加载中";
        UiTheme.DrawBadge(label, tint, () =>
            $"自动优先检测 Navex，未装载或未启用时自动回退国服 vnavmesh。\n当前：{name}（{role}）— " +
            (!loaded ? "未装载" : ready ? "已装载且网格就绪" : "已装载但网格加载中"));
    }
}
