// LuckyStarMOGAI Debug Tab, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using ECommons.DalamudServices;
using System.Collections.Generic;
using System.Numerics;

namespace LuckyStar;

public sealed partial class MainWindow
{
    private void DrawDebugTab()
    {
        if (!ImGui.BeginChild("DebugContent", Vector2.Zero)) { ImGui.EndChild(); return; }
        var player = Svc.Objects.LocalPlayer;
        if (UiTheme.BeginCard("DebugPosCard"))
        {
            UiTheme.SectionTitle("实时诊断");
            UiTheme.CardSeparator();
            ImGui.TextUnformatted($"角色坐标：{player?.Position}");
            ImGui.BeginDisabled(player == null);
            if (ImGui.Button("复制坐标") && player != null)
                ImGui.SetClipboardText($"({player.Position.X}f,{player.Position.Y}f,{player.Position.Z}f),");
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ImGui.Button("复制状态 JSON"))
                ImGui.SetClipboardText(controller.StatusJson());
            ImGui.Spacing();
            ImGui.TextWrapped(controller.NavigationSummary());
            if (!string.IsNullOrEmpty(cachedNavStatus.LastTerminationReason))
                ImGui.TextColored(UiTheme.Warning, $"寻路终态：{cachedNavStatus.LastTerminationReason}");
            ImGui.TextWrapped($"循环状态：{controller.CombatStatus}");
            ImGui.TextUnformatted($"连续死亡：{controller.ConsecutiveDeaths} / {Plugin.Configuration.MaxDeathRecoveries}");
            if (cachedCombatAvail is { Length: > 0 } reason)
                ImGui.TextColored(UiTheme.Warning, $"循环检查：{reason}");
        }
        UiTheme.EndCard();

        ImGui.Spacing();
        if (UiTheme.BeginCard("DebugStateCard"))
        {
            UiTheme.SectionTitle("运行状态机与观测进度");
            UiTheme.CardSeparator();
            if (controller.ShowingBRank)
            {
                ImGui.TextUnformatted($"B 怪巡查轮次：{controller.BRank.Laps}，已查 {controller.BRank.CoveredCount}，剩余 {controller.BRank.PendingCount}");
            }
            else if (controller.ShowingRuby)
            {
                ImGui.TextUnformatted($"洞穴：{RubyCaves.All[controller.Ruby.CaveIndex].Name}，阶段：{controller.Ruby.Phase}，已巡：{controller.Ruby.CompletedVisits}");
            }
            else
            {
                var legacy = controller.Legacy;
                ImGui.TextUnformatted($"点位索引：{legacy.DataIndex} / {legacy.CurrentList.Count}，水平距离：{legacy.PosDistance:F2}");
                ImGui.TextWrapped($"等待首怪：{legacy.WaitingFirst}　待起飞：{legacy.NeedToTakeOff}　准备换点：{legacy.ReadyToTheNextPos}");
            }
            if (!controller.ShowingBRank && controller.ActiveProfile is { } active)
            {
                UiTheme.CardSeparator();
                ImGui.TextUnformatted(active.Name);
                foreach (var name in active.Names)
                    ImGui.TextUnformatted($"{FarmController.MobName(name)}：{controller.Deaths.GetValueOrDefault(name)} / {active.Goals?.GetValueOrDefault(name)}");
            }
            if (gateClient.Snapshot is { } gateSnap)
            {
                UiTheme.CardSeparator();
                ImGui.TextUnformatted($"进闸缓存：{gateSnap.Source}，覆盖 {gateSnap.Worlds.Count} 服，{gateSnap.Mobs.Count} 只 S 怪");
            }
            var ver = versionGate.Status;
            ImGui.TextUnformatted($"版本检查：{ver.State}（当前 {ver.CurrentVersion} / 最新 {ver.LatestVersion ?? "未获取"}）");
            ImGui.TextUnformatted($"Sonar 状态：{(sonarGuard.IsLoaded ? $"已启用（{sonarGuard.LoadedName}）" : "未启用")}");
        }
        UiTheme.EndCard();

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("关于与开源许可"))
        {
            ImGui.TextWrapped("原作 NiGuangOwO/LuckyStar，定制 Laficia。遵循 AGPL-3.0-or-later 许可；完整许可与第三方 MIT 声明随包附带，完整源码随发行版提供。");
            ImGui.TextColored(UiTheme.Accent, "https://github.com/Laficia/LuckyStarMOGAI");
            ImGui.TextColored(UiTheme.Muted, "统一订阅：https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json");
        }
        ImGui.EndChild();
    }
}
