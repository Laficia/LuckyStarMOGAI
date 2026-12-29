// LuckyStarMOGAI B-Rank Hunt Tab, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace LuckyStar;

public sealed partial class MainWindow
{
    private readonly record struct BRankSupportedMapItem(uint TerritoryId, string TerritoryIdText, string Name, string LineText);

    private BRankSupportedMapItem[]? cachedBRankSupportedMaps;

    private BRankSupportedMapItem[] GetBRankSupportedMaps()
    {
        if (cachedBRankSupportedMaps != null) return cachedBRankSupportedMaps;
        var territories = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>();
        var list = new List<BRankSupportedMapItem>(BRankRoutes.All.Count);
        foreach (var entry in BRankRoutes.All.OrderBy(z => z.Key))
        {
            var name = territories.GetRowOrDefault(entry.Key)?.PlaceName.ValueNullable?.Name.ToString() ?? $"地图 {entry.Key}";
            list.Add(new(
                entry.Key,
                entry.Key.ToString(CultureInfo.InvariantCulture),
                name,
                $"{name}（{entry.Value.NameIds.Length} 种 B 怪 · {entry.Value.Points.Length} 点）"));
        }
        cachedBRankSupportedMaps = list.ToArray();
        return cachedBRankSupportedMaps;
    }

    private void RefreshBRankTerritory(uint territory)
    {
        if (bRankTerritory == territory) return;
        bRankTerritory = territory;
        bRankDataError = null;
        bRankMap = null;
        bRankSelection.Clear();
        bRankMarkGoals.Clear();
        try
        {
            bRankMap = GameBRankCatalog.ForTerritory(territory);
            if (bRankMap is { } current)
            {
                if (Plugin.Configuration.BRankSelections.TryGetValue(territory, out var saved) && saved.Length > 0)
                {
                    var valid = current.Marks.Select(m => m.NameId).Intersect(saved).ToArray();
                    if (valid.Length > 0) bRankSelection.UnionWith(valid);
                    else bRankSelection.UnionWith(current.Marks.Select(m => m.NameId));
                }
                else
                {
                    bRankSelection.UnionWith(current.Marks.Select(m => m.NameId));
                }

                var defaultGoal = Math.Max(1, Plugin.Configuration.BRankKillGoal);
                Plugin.Configuration.BRankPerMarkGoals.TryGetValue(territory, out var savedGoals);
                foreach (var mark in current.Marks)
                {
                    var g = savedGoals != null && savedGoals.TryGetValue(mark.NameId, out var sg) && sg > 0 ? sg : defaultGoal;
                    bRankMarkGoals[mark.NameId] = Math.Clamp(g, 1, 9999);
                }
            }
        }
        catch (Exception ex)
        {
            bRankDataError = "无法读取 B 怪名单或巡航点位";
            Svc.Log.Error(ex, bRankDataError);
        }
    }

    private void SaveBRankSelection(uint territory)
    {
        Plugin.Configuration.BRankSelections[territory] = bRankSelection.ToArray();
        Plugin.Configuration.Save();
    }

    private void SaveBRankMarkGoals(uint territory, bool immediate = false)
    {
        Plugin.Configuration.BRankPerMarkGoals[territory] = new Dictionary<uint, int>(bRankMarkGoals);
        if (immediate) Plugin.Configuration.Save();
        else MarkConfigDirty();
    }

    private void ApplyUniformBRankGoal(uint territory, BRankMap map, int goal, bool immediate = true)
    {
        goal = Math.Clamp(goal, 1, 9999);
        foreach (var mark in map.Marks)
            bRankMarkGoals[mark.NameId] = goal;
        var config = Plugin.Configuration;
        config.BRankKillGoal = goal;
        config.BRankPerMarkGoals[territory] = new Dictionary<uint, int>(bRankMarkGoals);
        if (immediate) config.Save();
        else MarkConfigDirty();
    }

    private Dictionary<uint, int> BuildSelectedBRankGoals(int fallbackGoal)
    {
        var goals = new Dictionary<uint, int>(bRankSelection.Count);
        foreach (var id in bRankSelection)
            goals[id] = bRankMarkGoals.TryGetValue(id, out var g) && g > 0 ? g : Math.Max(1, fallbackGoal);
        return goals;
    }

    private void DrawBRankTab()
    {
        var territory = Svc.ClientState.TerritoryType;
        RefreshBRankTerritory(territory);

        if (bRankMap is not { } map)
        {
            DrawBRankEmptyState();
            return;
        }

        var patrol = controller.BRank;
        var running = controller.IsRunning;

        if (UiTheme.BeginCard("BRankConfigCard"))
        {
            UiTheme.SectionTitle($"当前地图 · {map.Label}");
            ImGui.SameLine();
            UiTheme.DrawTag($"{map.Marks.Length} 种 B 怪", UiTheme.Accent);
            ImGui.SameLine();
            UiTheme.DrawTag($"{map.Points.Length} 个巡航点", UiTheme.Muted);
            UiTheme.CardSeparator();

            ImGui.BeginDisabled(running);

            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, "统一目标");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(68f);
            if (ImGui.InputTextWithHint("##BRankKillGoal", "正整数", ref bRankKillInput, 6, ImGuiInputTextFlags.CharsDecimal) &&
                int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var typed) && typed > 0)
            {
                ApplyUniformBRankGoal(territory, map, typed, immediate: false);
            }
            ImGui.SameLine();
            ImGui.TextUnformatted("次");

            foreach (var preset in QuickGoals)
            {
                ImGui.SameLine();
                var text = preset.ToString(CultureInfo.InvariantCulture);
                var isCurrent = bRankKillInput == text;
                if (isCurrent)
                {
                    foreach (var m in map.Marks)
                        if (bRankMarkGoals.GetValueOrDefault(m.NameId) != preset) { isCurrent = false; break; }
                }
                if (isCurrent ? UiTheme.PrimaryButton($"{text}##q{text}", new Vector2(34, 0)) : ImGui.Button($"{text}##q{text}", new Vector2(34, 0)))
                {
                    bRankKillInput = text;
                    ApplyUniformBRankGoal(territory, map, preset);
                }
            }

            var validGoal = int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var killGoal) && killGoal > 0;
            SameLineIfFits(104f);
            ImGui.BeginDisabled(bRankSelection.Count == 0);
            if (UiTheme.PrimaryButton("开始巡航", new Vector2(96, 0)))
            {
                var goals = BuildSelectedBRankGoals(validGoal ? killGoal : 1);
                if (!controller.StartBRank(map, goals))
                    Svc.Chat.PrintError("[LuckyStarMOGAI] " + controller.State);
                InvalidateHeaderCache();
            }
            ImGui.EndDisabled();

            UiTheme.CardSeparator();

            ImGui.TextColored(UiTheme.Muted, "狩猎目标与单怪次数（可分别微调）：");
            foreach (var mark in map.Marks)
            {
                ImGui.PushID((int)mark.NameId);
                var selected = bRankSelection.Contains(mark.NameId);
                if (ImGui.Checkbox(mark.Label, ref selected))
                {
                    if (selected) bRankSelection.Add(mark.NameId);
                    else bRankSelection.Remove(mark.NameId);
                    SaveBRankSelection(territory);
                }

                var markGoal = bRankMarkGoals.TryGetValue(mark.NameId, out var mg) && mg > 0 ? mg : 1;
                ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 12f, 220f));
                ImGui.BeginDisabled(!selected);
                if (ImGui.Button("-", new Vector2(24f, 0)) && markGoal > 1)
                {
                    bRankMarkGoals[mark.NameId] = markGoal - 1;
                    SaveBRankMarkGoals(territory);
                }
                ImGui.SameLine(0, 4f);
                ImGui.SetNextItemWidth(58f);
                if (ImGui.InputInt("##MarkGoal", ref markGoal, 0, 0))
                {
                    bRankMarkGoals[mark.NameId] = Math.Clamp(markGoal, 1, 9999);
                    SaveBRankMarkGoals(territory);
                }
                ImGui.SameLine(0, 4f);
                if (ImGui.Button("+", new Vector2(24f, 0)) && markGoal < 9999)
                {
                    bRankMarkGoals[mark.NameId] = markGoal + 1;
                    SaveBRankMarkGoals(territory);
                }
                ImGui.SameLine(0, 4f);
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(UiTheme.Muted, "次");
                ImGui.EndDisabled();
                ImGui.PopID();
            }

            ImGui.EndDisabled();

            if (bRankSelection.Count == 0)
                ImGui.TextColored(UiTheme.Warning, "请至少勾选一种 B 怪。");
            else if (!patrol.Running)
                ImGui.TextColored(UiTheme.Muted, $"所选目标全部达标后自动停止并通知（当前寻路引擎：{controller.NavigationEngineName}）。");
        }
        UiTheme.EndCard();

        if (controller.ShowingBRank && patrol.Scope.Territory == map.Territory && patrol.Selected.Count > 0)
        {
            ImGui.Spacing();
            if (UiTheme.BeginCard("BRankProgressCard"))
            {
                var headerLabel = patrol.Running
                    ? "本次巡航进度"
                    : controller.IsRunning ? "巡航死亡恢复中" : "上次巡航结果";
                UiTheme.SectionTitle(headerLabel, $"· 第 {patrol.Laps + 1} 轮 · 耗时 {UiTheme.FormatElapsed(controller.Elapsed)}");
                UiTheme.CardSeparator();

                var totalKills = 0;
                foreach (var mark in patrol.Selected)
                {
                    var count = patrol.Kills.GetValueOrDefault(mark.NameId);
                    var targetGoal = patrol.GoalFor(mark.NameId);
                    totalKills += count;
                    var done = targetGoal > 0 && count >= targetGoal;
                    var ratio = targetGoal > 0 ? (float)count / targetGoal : 0f;
                    ImGui.TextColored(done ? UiTheme.Success : UiTheme.TextBright, mark.Label);
                    UiTheme.DrawProgressBar(ratio, $"{count} / {targetGoal}" + (done ? "（已完成）" : ""), done ? UiTheme.Success : UiTheme.Accent, 18f);
                }

                if (patrol.TotalPointCount > 0)
                {
                    ImGui.Spacing();
                    var scanned = patrol.CoveredCount + patrol.SkippedCount;
                    var pointRatio = Math.Clamp((float)scanned / patrol.TotalPointCount, 0f, 1f);
                    ImGui.TextColored(UiTheme.Muted, $"本轮点位覆盖（剩余 {patrol.PendingCount} 点）");
                    UiTheme.DrawProgressBar(pointRatio, $"已查 {patrol.CoveredCount} / 共 {patrol.TotalPointCount} 点", UiTheme.Accent, 16f);
                }

                if (totalKills > 0 && controller.Elapsed is { TotalMinutes: >= 0.5 } span)
                {
                    var rate = totalKills / span.TotalHours;
                    ImGui.TextColored(UiTheme.Muted, $"本次总击杀 {totalKills} 只，约 {rate:F1} 只/小时");
                }
            }
            UiTheme.EndCard();
        }
    }

    private void DrawBRankEmptyState()
    {
        if (UiTheme.BeginCard("BRankEmptyCard"))
        {
            UiTheme.SectionTitle("当前地图没有可用的 B 怪巡航路线");
            ImGui.Spacing();
            ImGui.TextWrapped(bRankDataError ?? "请传送至任意支持恶名精英（B 怪）的 2.0–7.0 野外地图，页面将自动识别该地图的 B 怪并载入巡航点位。");
            ImGui.TextColored(UiTheme.Muted, "内置数据覆盖 47 张野外地图、77 种 B 怪、920 个点位；快捷命令：/luckystar b [次数]");
        }
        UiTheme.EndCard();

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("查看支持的 47 张 B 怪地图"))
        {
            ImGui.SetNextItemWidth(220f);
            ImGui.InputTextWithHint("##MapFilter", "按地图 ID 或名称筛选...", ref bRankMapFilter, 32);
            if (ImGui.BeginChild("BRankSupportedList", new Vector2(-1, 180), true))
            {
                var maps = GetBRankSupportedMaps();
                var filter = bRankMapFilter.Trim();
                for (var i = 0; i < maps.Length; i++)
                {
                    var item = maps[i];
                    if (filter.Length > 0 &&
                        !item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                        !item.TerritoryIdText.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    ImGui.BulletText(item.LineText);
                }
            }
            ImGui.EndChild();
        }
    }
}
