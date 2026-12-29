// LuckyStarMOGAI Gate Tracking Tab, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace LuckyStar;

public sealed partial class MainWindow
{
    private sealed class GateStripView
    {
        public required FarmGateRowItem Row { get; set; }
        public required int Id { get; init; }
        public required bool IsHomeWorld { get; init; }
        public required string DcChar { get; init; }
        public required uint DcColorU32 { get; init; }
        public required string? InstTag { get; init; }
        public required string EtaText { get; set; }
        public required uint EtaColorU32 { get; set; }
        public required float Fraction { get; set; }
        public required string CapLabel { get; set; }
        public required uint CapFillU32 { get; set; }
        public required uint CapBarU32 { get; set; }
        public required uint CapBorderU32 { get; set; }
        public required uint DefaultBgU32 { get; set; }
    }

    private sealed class GateDcGroupView
    {
        public required string Dc { get; init; }
        public required Vector4 DcColor { get; init; }
        public required string HeaderSummary { get; init; }
        public required List<GateStripView> Rows { get; init; }
    }

    private sealed class GateMobGroupView
    {
        public required FarmGateSpec Spec { get; init; }
        public required FarmGateSummaryCounts Counts { get; init; }
        public required int TotalCount { get; init; }
        public required int UnknownCount { get; init; }
        public required List<GateStripView> ActiveRows { get; init; }
        public required List<GateStripView> ClosedRows { get; init; }
        public required List<GateDcGroupView> ActiveByDc { get; init; }
        public required List<GateDcGroupView> ClosedByDc { get; init; }
        public required string FastestFoldText { get; set; }
    }

    private sealed class GateViewSnapshot
    {
        public required int CacheVersion { get; init; }
        public required long BuiltAtUnix { get; init; }
        public required long NextBoundaryUnix { get; init; }
        public long LabelsUpdatedAtUnix { get; set; }
        public required string DcScope { get; init; }
        public required int FilterFarmIndex { get; init; }
        public required bool IncludeSoon3h { get; init; }
        public required bool OnlyCurrentWorld { get; init; }
        public required string CurrentWorld { get; init; }
        public required FarmGateSortMode SortMode { get; init; }
        public required FarmGateSummaryCounts TotalCounts { get; init; }
        public required OkinaMoonInfo Moon { get; set; }
        public required List<GateMobGroupView> Groups { get; init; }
    }

    private GateViewSnapshot? gateSnapshot;

    private static readonly uint OpenCountBgU32 = UiTheme.Pack(new(0.76f, 0.42f, 0.14f, 0.95f));
    private static readonly uint SoonCountBgU32 = UiTheme.Pack(new(0.18f, 0.48f, 0.80f, 0.95f));
    private static readonly uint CapFillOpenFullU32 = UiTheme.PackWithAlpha(UiTheme.ForcedOpen, 0.36f);
    private static readonly uint CapBarOpenFullU32 = UiTheme.PackWithAlpha(UiTheme.ForcedOpen, 0.96f);
    private static readonly uint CapBorderOpenFullU32 = UiTheme.PackWithAlpha(UiTheme.ForcedOpen, 0.60f);
    private static readonly uint CapFillGoldU32 = UiTheme.PackWithAlpha(UiTheme.HighProgressGold, 0.36f);
    private static readonly uint CapBarGoldU32 = UiTheme.PackWithAlpha(UiTheme.HighProgressGold, 0.96f);
    private static readonly uint CapBorderGoldU32 = UiTheme.PackWithAlpha(UiTheme.HighProgressGold, 0.60f);
    private static readonly uint CapFillGreenU32 = UiTheme.PackWithAlpha(UiTheme.MidProgressGreen, 0.36f);
    private static readonly uint CapBarGreenU32 = UiTheme.PackWithAlpha(UiTheme.MidProgressGreen, 0.96f);
    private static readonly uint CapBorderGreenU32 = UiTheme.PackWithAlpha(UiTheme.MidProgressGreen, 0.60f);
    private static readonly uint CapBorderSoonU32 = UiTheme.PackWithAlpha(UiTheme.Accent, 0.60f);
    private static readonly uint CapBorderMutedU32 = UiTheme.PackWithAlpha(UiTheme.Muted, 0.60f);

    private GateViewSnapshot GetGateSnapshot(FarmGateCacheData? cache, int cacheVersion, long nowUnix, string currentWorld)
    {
        var s = gateSnapshot;
        var sameKey = s != null &&
                      s.CacheVersion == cacheVersion &&
                      s.FilterFarmIndex == gateFilterFarmIndex &&
                      s.IncludeSoon3h == gateIncludeSoon3h &&
                      s.OnlyCurrentWorld == gateOnlyCurrentWorld &&
                      s.SortMode == gateSortMode &&
                      string.Equals(s.DcScope, gateDcScope, StringComparison.Ordinal) &&
                      string.Equals(s.CurrentWorld, currentWorld, StringComparison.Ordinal);
        if (sameKey && nowUnix >= s!.BuiltAtUnix && nowUnix < s.BuiltAtUnix + 15 && nowUnix < s.NextBoundaryUnix)
        {
            if (s.LabelsUpdatedAtUnix != nowUnix)
            {
                s.LabelsUpdatedAtUnix = nowUnix;
                s.Moon = FarmGateEvaluator.EvaluateOkinaMoon(nowUnix);
                RefreshSnapshotLabelsInPlace(s, nowUnix);
            }
            return s;
        }

        var allScopeRows = FarmGateQuery.BuildRows(cache, gateDcScope, onlyMobNameId: null, nowUnix);
        var totalCounts = FarmGateQuery.Summarize(allScopeRows);
        var moon = FarmGateEvaluator.EvaluateOkinaMoon(nowUnix);
        var sortMode = gateSortMode == FarmGateSortMode.Server ? FarmGateSortMode.Server : FarmGateSortMode.Urgency;
        var groupByDc = sortMode == FarmGateSortMode.Server && gateDcScope == FarmGateSpecs.AllDcScope;

        var nextBoundary = long.MaxValue;
        for (var i = 0; i < allScopeRows.Count; i++)
        {
            var e = allScopeRows[i].Eval;
            if (e.Status == FarmGateStatus.Cooldown)
            {
                if (e.WindowStartUnix > nowUnix && e.WindowStartUnix < nextBoundary) nextBoundary = e.WindowStartUnix;
                var soonEdge = e.WindowStartUnix - FarmGateEvaluation.SoonThresholdSeconds;
                if (soonEdge > nowUnix && soonEdge < nextBoundary) nextBoundary = soonEdge;
            }
            else if (e.Status == FarmGateStatus.Open && e.WindowEndUnix > nowUnix && e.WindowEndUnix < nextBoundary)
            {
                nextBoundary = e.WindowEndUnix;
            }
        }

        var rowsByMob = new Dictionary<uint, List<FarmGateRowItem>>(FarmGateSpecs.All.Length);
        for (var i = 0; i < allScopeRows.Count; i++)
        {
            var r = allScopeRows[i];
            if (!rowsByMob.TryGetValue(r.Spec.NameId, out var bucket))
            {
                bucket = [];
                rowsByMob[r.Spec.NameId] = bucket;
            }
            bucket.Add(r);
        }

        var groups = new List<GateMobGroupView>(gateFilterFarmIndex < 0 ? FarmGateSpecs.DisplayOrder.Length : 1);
        var nextId = 1;
        foreach (var idx in FarmGateSpecs.DisplayOrder)
        {
            if (gateFilterFarmIndex >= 0 && gateFilterFarmIndex != idx) continue;
            var spec = FarmGateSpecs.All[idx];
            if (!rowsByMob.TryGetValue(spec.NameId, out var mobRows))
                mobRows = [];

            List<FarmGateRowItem> scopedRows;
            if (gateOnlyCurrentWorld && !string.IsNullOrEmpty(currentWorld))
            {
                scopedRows = [];
                for (var i = 0; i < mobRows.Count; i++)
                    if (string.Equals(mobRows[i].WorldName, currentWorld, StringComparison.Ordinal))
                        scopedRows.Add(mobRows[i]);
            }
            else
            {
                scopedRows = mobRows;
            }

            var counts = FarmGateQuery.Summarize(scopedRows);
            var activeRows = new List<FarmGateRowItem>();
            var closedRows = new List<FarmGateRowItem>();
            var unknownCount = 0;
            for (var i = 0; i < scopedRows.Count; i++)
            {
                var r = scopedRows[i];
                if (r.Eval.Status is FarmGateStatus.OpenFull or FarmGateStatus.Open ||
                    (gateIncludeSoon3h && r.Eval.IsSoon3h))
                {
                    activeRows.Add(r);
                }
                else if (r.Eval.Status == FarmGateStatus.Cooldown)
                {
                    closedRows.Add(r);
                }
                else
                {
                    unknownCount++;
                }
            }

            FarmGateQuery.Sort(activeRows, sortMode);
            FarmGateQuery.Sort(closedRows, sortMode);

            var activeViews = BuildStripViews(activeRows, currentWorld, nowUnix, ref nextId);
            var closedViews = BuildStripViews(closedRows, currentWorld, nowUnix, ref nextId);
            var foldText = "";
            if (closedRows.Count > 0)
            {
                var fastest = closedRows[0];
                for (var i = 1; i < closedRows.Count; i++)
                    if (closedRows[i].Eval.RemainingSeconds < fastest.Eval.RemainingSeconds)
                        fastest = closedRows[i];
                foldText = $"未进闸 · 冷却中 ({closedRows.Count} 服)   最快：{fastest.WorldName} {FarmGateEvaluator.FormatShortClock(fastest.Eval.WindowStartUnix, nowUnix)} ({FarmGateEvaluator.FormatCompactDuration(fastest.Eval.RemainingSeconds)}后)";
            }

            groups.Add(new GateMobGroupView
            {
                Spec = spec,
                Counts = counts,
                TotalCount = scopedRows.Count,
                UnknownCount = unknownCount,
                ActiveRows = activeViews,
                ClosedRows = closedViews,
                ActiveByDc = groupByDc ? GroupStripsByDc(activeViews) : [],
                ClosedByDc = groupByDc ? GroupStripsByDc(closedViews) : [],
                FastestFoldText = foldText
            });
        }

        var includeSoon = gateIncludeSoon3h;
        groups.Sort((a, b) =>
        {
            var tierA = a.Counts.FullOpen > 0 ? 3 : a.Counts.Open > 0 ? 2 : (includeSoon && a.Counts.Soon3h > 0) ? 1 : 0;
            var tierB = b.Counts.FullOpen > 0 ? 3 : b.Counts.Open > 0 ? 2 : (includeSoon && b.Counts.Soon3h > 0) ? 1 : 0;
            if (tierA != tierB) return tierB.CompareTo(tierA);
            var scoreA = a.Counts.FullOpen * 100 + a.Counts.Open * 10 + (includeSoon ? a.Counts.Soon3h : 0);
            var scoreB = b.Counts.FullOpen * 100 + b.Counts.Open * 10 + (includeSoon ? b.Counts.Soon3h : 0);
            if (scoreA != scoreB) return scoreB.CompareTo(scoreA);
            return FarmGateSpecs.MobRank(a.Spec.FarmIndex).CompareTo(FarmGateSpecs.MobRank(b.Spec.FarmIndex));
        });

        s = new GateViewSnapshot
        {
            CacheVersion = cacheVersion,
            BuiltAtUnix = nowUnix,
            NextBoundaryUnix = nextBoundary,
            LabelsUpdatedAtUnix = nowUnix,
            DcScope = gateDcScope,
            FilterFarmIndex = gateFilterFarmIndex,
            IncludeSoon3h = includeSoon,
            OnlyCurrentWorld = gateOnlyCurrentWorld,
            CurrentWorld = currentWorld,
            SortMode = sortMode,
            TotalCounts = totalCounts,
            Moon = moon,
            Groups = groups
        };
        gateSnapshot = s;
        return s;
    }

    private static void RefreshSnapshotLabelsInPlace(GateViewSnapshot snapshot, long nowUnix)
    {
        for (var g = 0; g < snapshot.Groups.Count; g++)
        {
            var group = snapshot.Groups[g];
            for (var i = 0; i < group.ActiveRows.Count; i++)
                UpdateStripDynamicFields(group.ActiveRows[i], nowUnix);
            if (group.ClosedRows.Count > 0)
            {
                GateStripView? fastest = null;
                for (var i = 0; i < group.ClosedRows.Count; i++)
                {
                    var view = group.ClosedRows[i];
                    UpdateStripDynamicFields(view, nowUnix);
                    if (fastest == null || view.Row.Eval.RemainingSeconds < fastest.Row.Eval.RemainingSeconds)
                        fastest = view;
                }
                if (fastest != null)
                {
                    group.FastestFoldText = $"未进闸 · 冷却中 ({group.ClosedRows.Count} 服)   最快：{fastest.Row.WorldName} {FarmGateEvaluator.FormatShortClock(fastest.Row.Eval.WindowStartUnix, nowUnix)} ({FarmGateEvaluator.FormatCompactDuration(fastest.Row.Eval.RemainingSeconds)}后)";
                }
            }
        }
    }

    private static void UpdateStripDynamicFields(GateStripView view, long nowUnix)
    {
        var oldRow = view.Row;
        if (oldRow.RawTimer == null) return;
        var eval = FarmGateEvaluator.Evaluate(oldRow.RawTimer, nowUnix);
        view.Row = oldRow with { Eval = eval };
        var (etaText, etaColor, frac, capLabel, capFill, capBar, capBorder, defaultBg) =
            ComputeStripVisuals(eval, view.IsHomeWorld, nowUnix);
        view.EtaText = etaText;
        view.EtaColorU32 = etaColor;
        view.Fraction = frac;
        view.CapLabel = capLabel;
        view.CapFillU32 = capFill;
        view.CapBarU32 = capBar;
        view.CapBorderU32 = capBorder;
        view.DefaultBgU32 = defaultBg;
    }

    private static (string EtaText, uint EtaColor, float Fraction, string CapLabel, uint CapFill, uint CapBar, uint CapBorder, uint DefaultBg)
        ComputeStripVisuals(FarmGateEvaluation eval, bool isHome, long nowUnix)
    {
        var defaultBg = isHome
            ? UiTheme.StripHomeBgU32
            : eval.Status == FarmGateStatus.OpenFull || (eval.Status == FarmGateStatus.Open && eval.Percent >= 50.0)
                ? UiTheme.StripHighBgU32
                : eval.Status == FarmGateStatus.Open
                    ? UiTheme.StripOpenBgU32
                    : eval.IsSoon3h
                        ? UiTheme.StripSoonBgU32
                        : UiTheme.StripCooldownBgU32;

        var (etaText, etaColor) = eval.Status switch
        {
            FarmGateStatus.OpenFull => ("可随时触发", UiTheme.ForcedOpenU32),
            FarmGateStatus.Open => ($"距满 {FarmGateEvaluator.FormatCompactDuration(eval.RemainingSeconds)}", UiTheme.MutedU32),
            FarmGateStatus.Cooldown when eval.IsSoon3h => ($"{FarmGateEvaluator.FormatShortClock(eval.WindowStartUnix, nowUnix)}", UiTheme.AccentU32),
            FarmGateStatus.Cooldown => ($"{FarmGateEvaluator.FormatCompactDuration(eval.RemainingSeconds)}后", UiTheme.MutedU32),
            _ => ("", UiTheme.MutedU32)
        };

        float frac = 0f;
        string capLabel;
        uint capFill = 0, capBar = 0, capBorder;
        switch (eval.Status)
        {
            case FarmGateStatus.OpenFull:
                frac = 1f;
                capLabel = "强制 100%";
                capFill = CapFillOpenFullU32;
                capBar = CapBarOpenFullU32;
                capBorder = CapBorderOpenFullU32;
                break;
            case FarmGateStatus.Open when eval.Percent >= 50.0:
                frac = (float)(eval.Percent / 100.0);
                capLabel = $"进闸 {Math.Round(eval.Percent):F0}%";
                capFill = CapFillGoldU32;
                capBar = CapBarGoldU32;
                capBorder = CapBorderGoldU32;
                break;
            case FarmGateStatus.Open:
                frac = (float)(eval.Percent / 100.0);
                capLabel = $"进闸 {Math.Round(eval.Percent):F0}%";
                capFill = CapFillGreenU32;
                capBar = CapBarGreenU32;
                capBorder = CapBorderGreenU32;
                break;
            case FarmGateStatus.Cooldown when eval.IsSoon3h:
                capLabel = $"3h内 · {FarmGateEvaluator.FormatCompactDuration(eval.RemainingSeconds)}";
                capBorder = CapBorderSoonU32;
                break;
            case FarmGateStatus.Cooldown:
                capLabel = "冷却中";
                capBorder = CapBorderMutedU32;
                break;
            default:
                capLabel = "未同步";
                capBorder = CapBorderMutedU32;
                break;
        }
        return (etaText, etaColor, frac, capLabel, capFill, capBar, capBorder, defaultBg);
    }

    private static List<GateStripView> BuildStripViews(List<FarmGateRowItem> rows, string currentWorld, long nowUnix, ref int nextId)
    {
        var list = new List<GateStripView>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var eval = row.Eval;
            var isHome = !string.IsNullOrEmpty(currentWorld) && string.Equals(row.WorldName, currentWorld, StringComparison.Ordinal);
            var (etaText, etaColor, frac, capLabel, capFill, capBar, capBorder, defaultBg) =
                ComputeStripVisuals(eval, isHome, nowUnix);

            list.Add(new GateStripView
            {
                Row = row,
                Id = nextId++,
                IsHomeWorld = isHome,
                DcChar = FarmGateSpecs.DcShortBadge(row.Dc),
                DcColorU32 = UiTheme.DcColorU32(row.Dc),
                InstTag = row.MultiInstance ? $"[{eval.Instance}线]" : null,
                EtaText = etaText,
                EtaColorU32 = etaColor,
                Fraction = frac,
                CapLabel = capLabel,
                CapFillU32 = capFill,
                CapBarU32 = capBar,
                CapBorderU32 = capBorder,
                DefaultBgU32 = defaultBg
            });
        }
        return list;
    }

    private static List<GateDcGroupView> GroupStripsByDc(List<GateStripView> strips)
    {
        var result = new List<GateDcGroupView>(FarmGateSpecs.DcOrder.Length);
        foreach (var dc in FarmGateSpecs.DcOrder)
        {
            List<GateStripView>? dcRows = null;
            int full = 0, open = 0, soon = 0, cd = 0;
            for (var i = 0; i < strips.Count; i++)
            {
                var item = strips[i];
                if (!string.Equals(item.Row.Dc, dc, StringComparison.Ordinal)) continue;
                dcRows ??= [];
                dcRows.Add(item);
                switch (item.Row.Eval.Status)
                {
                    case FarmGateStatus.OpenFull: full++; break;
                    case FarmGateStatus.Open: open++; break;
                    case FarmGateStatus.Cooldown when item.Row.Eval.IsSoon3h: soon++; break;
                    case FarmGateStatus.Cooldown: cd++; break;
                }
            }
            if (dcRows == null || dcRows.Count == 0) continue;
            result.Add(new GateDcGroupView
            {
                Dc = dc,
                DcColor = UiTheme.DcColor(dc),
                HeaderSummary = $"满 {full} · 进 {open} · 3h内 {soon} · 冷 {cd}",
                Rows = dcRows
            });
        }
        return result;
    }

    private void DrawGateTab()
    {
        var config = Plugin.Configuration;
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var cache = gateClient.Snapshot;
        var cacheVersion = gateClient.CacheVersion;
        var currentWorld = Svc.Objects.LocalPlayer?.CurrentWorld.ValueNullable?.Name.ToString() ?? "";
        var currentDc = FarmGateSpecs.DcOfWorld(currentWorld);
        var running = controller.IsRunning;
        var traveling = controller.IsTraveling;
        var activeTravel = controller.ActiveTravel;

        var snapshot = GetGateSnapshot(cache, cacheVersion, nowUnix, currentWorld);
        var totalCounts = snapshot.TotalCounts;

        // Top Compact Toolbar Card
        if (UiTheme.BeginCard("GateTopCard"))
        {
            // Row 1: DC / All-DC scope buttons + Refresh (always fetches all 28 worlds) + Source badge
            DrawGateDcButton(FarmGateSpecs.AllDcScope, currentDc, UiTheme.Accent);
            foreach (var dc in FarmGateSpecs.DcOrder)
            {
                ImGui.SameLine(0, 4f);
                DrawGateDcButton(dc, currentDc, UiTheme.DcColor(dc));
            }

            var isRefreshing = gateClient.IsRefreshing;
            var cooldownWait = gateClient.RemainingCooldownSeconds(nowUnix);
            var cacheRemain = gateClient.RemainingCacheSeconds(nowUnix);
            var refreshLabel = isRefreshing
                ? "刷新中..."
                : cooldownWait > 0
                    ? $"冷却 {FarmGateEvaluator.FormatCompactDuration(cooldownWait)}"
                    : "刷新";
            var refreshW = Math.Max(74f, ImGui.CalcTextSize(refreshLabel).X + 18f);
            SameLineIfFits(refreshW + 6f);
            ImGui.BeginDisabled(isRefreshing || cooldownWait > 0);
            if (UiTheme.PrimaryButton(refreshLabel, new Vector2(refreshW, 0)))
                gateClient.TryRefreshScope(FarmGateSpecs.AllDcScope, out _);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                var cacheHint = cacheRemain > 0
                    ? $"当前缓存仍在 {FarmGatePolicy.CacheTtlMinutes} 分钟有效期内（剩余 {FarmGateEvaluator.FormatDuration(cacheRemain)}），点击不会发起网络请求。"
                    : $"缓存已超过 {FarmGatePolicy.CacheTtlMinutes} 分钟，点击将 1 次批量拉齐全部四大区 28 服（熊站优先，不可达回退雀巢）。";
                ImGui.SetTooltip(cooldownWait > 0
                    ? $"手动刷新冷却中（剩余 {FarmGateEvaluator.FormatDuration(cooldownWait)}）。\n{cacheHint}"
                    : $"{cacheHint}\n手动冷却 {FarmGatePolicy.MinCooldownMinutes} 分钟、缓存 {FarmGatePolicy.CacheTtlMinutes} 分钟、零后台轮询、绝不请求魔法水桶服务器。");
            }
            ImGui.EndDisabled();

            if (cache != null)
            {
                var badgeText = $"{cache.Source} · {FarmGateEvaluator.FormatAge(cache.FetchedAtUnix, nowUnix)}";
                var badgeW = UiTheme.BadgeWidth(badgeText);
                SameLineIfFits(badgeW);
                UiTheme.DrawBadge(badgeText, UiTheme.Accent);
            }

            UiTheme.CardSeparator();

            // Row 2: Summary counters + Filters + Auto-start switch + Sort toggle
            UiTheme.DrawTag($"强制 {totalCounts.FullOpen}", totalCounts.FullOpen > 0 ? UiTheme.ForcedOpen : UiTheme.Muted);
            ImGui.SameLine(0, 5f);
            UiTheme.DrawTag($"进闸 {totalCounts.Open}", totalCounts.Open > 0 ? UiTheme.MidProgressGreen : UiTheme.Muted);
            ImGui.SameLine(0, 5f);
            UiTheme.DrawTag($"3h内 {totalCounts.Soon3h}", totalCounts.Soon3h > 0 ? UiTheme.Accent : UiTheme.Muted);
            ImGui.SameLine(0, 5f);
            UiTheme.DrawTag($"未进闸 {totalCounts.Cooldown}", UiTheme.Muted);

            SameLineIfFits(CheckboxWidth("含3h内") + 10f);
            ImGui.Checkbox("含3h内", ref gateIncludeSoon3h);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("将 3 小时内即将进闸的服务器提前展示在活跃列表中");

            if (!string.IsNullOrEmpty(currentWorld))
            {
                SameLineIfFits(CheckboxWidth("仅本服") + 8f);
                ImGui.Checkbox("仅本服", ref gateOnlyCurrentWorld);
            }

            SameLineIfFits(CheckboxWidth("落地自动开农") + 10f);
            if (ImGui.Checkbox("落地自动开农", ref config.AutoStartFarmAfterTravel)) config.Save();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("默认关闭。开启后点击行条「前往」，跨服落地目标地图且角色与寻路网格就绪后自动开始农怪（最多等待 30 秒）。");

            SameLineIfFits(148f);
            if (UiTheme.SegmentButton("按进度##gSortU", gateSortMode != FarmGateSortMode.Server))
                gateSortMode = FarmGateSortMode.Urgency;
            ImGui.SameLine(0, 3f);
            if (UiTheme.SegmentButton("按大区##gSortD", gateSortMode == FarmGateSortMode.Server))
                gateSortMode = FarmGateSortMode.Server;

            // Row 3: Slim single-line mob focus filter pills
            if (UiTheme.SegmentButton("全部(7)##gfAll", gateFilterFarmIndex < 0))
                gateFilterFarmIndex = -1;
            foreach (var idx in FarmGateSpecs.DisplayOrder)
            {
                var spec = FarmGateSpecs.All[idx];
                var btnW = ImGui.CalcTextSize(spec.ChineseName).X + 18f;
                SameLineIfFits(btnW);
                if (UiTheme.SegmentButton($"{spec.ChineseName}##gf{idx}", gateFilterFarmIndex == idx))
                    gateFilterFarmIndex = gateFilterFarmIndex == idx ? -1 : idx;
            }

            if (gateClient.HasError || gateClient.HasCacheNotice || cache == null || gateClient.IsRefreshing)
            {
                ImGui.TextColored(gateClient.HasError ? UiTheme.Warning : gateClient.HasCacheNotice ? UiTheme.Accent : UiTheme.Muted, gateClient.StatusMessage);
            }

            if (traveling)
            {
                UiTheme.CardSeparator();
                UiTheme.DrawStatusDot(UiTheme.Accent, 4f, glow: true);
                ImGui.SameLine(0, 5f);
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(UiTheme.Accent, controller.TravelState);
                const float cancelW = 72f;
                UiTheme.SameLineRightAligned(cancelW);
                if (UiTheme.DangerButton("取消前往##GateCancelTravel", new Vector2(cancelW, 0)))
                    controller.CancelTravel();
            }
        }
        UiTheme.EndCard();

        ImGui.Spacing();

        var groupByDc = snapshot.SortMode == FarmGateSortMode.Server && snapshot.DcScope == FarmGateSpecs.AllDcScope;
        foreach (var group in snapshot.Groups)
        {
            DrawGateMobGroupCard(group, snapshot.Moon, running, traveling, activeTravel, groupByDc);
            ImGui.Spacing();
        }

        ImGui.TextColored(UiTheme.Muted, $"数据源：优先直连公开熊站（刷新默认 1 次拉齐全四大区 28 服），次选公开雀巢；无后台轮询、手动冷却 {FarmGatePolicy.MinCooldownMinutes} 分钟、缓存 {FarmGatePolicy.CacheTtlMinutes} 分钟、零占用魔法水桶服务器。");
    }

    private void DrawGateDcButton(string dc, string currentDc, Vector4 tint)
    {
        var active = string.Equals(gateDcScope, dc, StringComparison.Ordinal);
        var isHomeDc = !string.IsNullOrEmpty(currentDc) && string.Equals(dc, currentDc, StringComparison.Ordinal);
        var label = isHomeDc ? $"{dc}*" : dc;
        if (UiTheme.SegmentButton(label + $"##dc_{dc}", active, tint))
            gateDcScope = dc;
        if (ImGui.IsItemHovered())
        {
            var count = FarmGateSpecs.WorldNamesInScope(dc).Length;
            ImGui.SetTooltip(dc == FarmGateSpecs.AllDcScope
                ? $"跨四大区排比全部 {count} 个服务器（切换纯读本地缓存，0 请求）"
                : $"查看「{dc}」大区 {count} 个服务器排比" + (isHomeDc ? "（当前所在大区）" : ""));
        }
    }

    private void DrawGateMobGroupCard(
        GateMobGroupView group,
        OkinaMoonInfo moon,
        bool running,
        bool traveling,
        TravelRequest? activeTravel,
        bool groupByDc)
    {
        var spec = group.Spec;
        var counts = group.Counts;

        if (!UiTheme.BeginCard($"GateMobGroup_{spec.FarmIndex}")) { UiTheme.EndCard(); return; }

        // Card Header: muted outline secondary "传送" right-aligned with the strip "前往" button below.
        var hasOpen = counts.FullOpen > 0 || counts.Open > 0;
        var expPos = ImGui.GetCursorScreenPos();
        var expTextSz = ImGui.CalcTextSize(spec.Expansion);
        var expH = ImGui.GetTextLineHeight() + 4f;
        var expW = Math.Max(34f, expTextSz.X + 12f);
        var expDl = ImGui.GetWindowDrawList();
        var expEnd = new Vector2(expPos.X + expW, expPos.Y + expH);
        expDl.AddRectFilled(expPos, expEnd, hasOpen ? UiTheme.ExpOpenBgU32 : UiTheme.ExpIdleBgU32, 4f);
        if (!hasOpen) expDl.AddRect(expPos, expEnd, UiTheme.ExpIdleBorderU32, 4f, ImDrawFlags.None, 1f);
        expDl.AddText(new Vector2(expPos.X + (expW - expTextSz.X) * 0.5f, expPos.Y + (expH - expTextSz.Y) * 0.5f),
            hasOpen ? UiTheme.WhiteU32 : UiTheme.ExpIdleFgU32, spec.Expansion);
        ImGui.Dummy(new Vector2(expW, expH));

        ImGui.SameLine(0, 8f);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextBright, spec.ChineseName);
        ImGui.SameLine(0, 6f);
        ImGui.TextColored(UiTheme.Muted, spec.TerritoryName);

        if (counts.FullOpen > 0)
        {
            ImGui.SameLine(0, 8f);
            UiTheme.DrawSolidPill($"满开 {counts.FullOpen}", UiTheme.ForcedOpen, UiTheme.White);
        }
        if (counts.Open > 0)
        {
            ImGui.SameLine(0, 5f);
            DrawSolidPillU32($"{counts.Open}服进闸", OpenCountBgU32);
        }
        if (gateIncludeSoon3h && counts.Soon3h > 0)
        {
            ImGui.SameLine(0, 5f);
            DrawSolidPillU32($"{counts.Soon3h}服3h内", SoonCountBgU32);
        }

        if (spec.FarmIndex == 0)
        {
            ImGui.SameLine(0, 6f);
            UiTheme.DrawTag(moon.IsFullMoon ? "满月窗口中" : $"ET 第 {moon.EorzeaDay} 日", moon.IsFullMoon ? UiTheme.MidProgressGreen : UiTheme.Muted);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(moon.Summary);
        }

        // Match the right edge of the 46px "前往" button inside each strip (10px card pad + 6px strip inner pad); wrap safely on narrow windows.
        const float tpW = 46f;
        var tpRightScreenX = UiTheme.CardContentRightScreenX(16f);
        if (tpRightScreenX - tpW > ImGui.GetItemRectMax().X + 8f)
        {
            ImGui.SameLine(0f, 0f);
            ImGui.SetCursorScreenPos(new Vector2(tpRightScreenX - tpW, ImGui.GetCursorScreenPos().Y));
        }

        ImGui.BeginDisabled(running || traveling);
        if (UiTheme.GhostButton($"传送##gtp_{spec.FarmIndex}", new Vector2(tpW, 0)))
            controller.TeleportToFarm(spec.FarmIndex, out _);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(traveling
                ? "正在自动前往目标服务器或地图，请先取消后再传送"
                : $"传送至 {spec.TerritoryName}（使用已解锁的就近以太之光）");
        ImGui.EndDisabled();

        UiTheme.CardSeparator();

        if (group.ActiveRows.Count > 0)
        {
            DrawGateStripList(group.ActiveRows, group.ActiveByDc, running, activeTravel, groupByDc);
        }
        else if (group.UnknownCount == group.TotalCount && group.TotalCount > 0)
        {
            ImGui.TextColored(UiTheme.Muted, $"暂无「{gateDcScope}」缓存数据，请点击上方「刷新」获取。");
        }
        else if (group.ClosedRows.Count == 0)
        {
            ImGui.TextColored(UiTheme.Muted, "当前筛选范围内无匹配服务器。");
        }

        if (group.ClosedRows.Count > 0)
        {
            if (group.ActiveRows.Count > 0) ImGui.Spacing();
            var expanded = gateExpandedCooldownMobs.Contains(spec.FarmIndex);
            if (DrawGateCooldownToggleBar(spec.FarmIndex, group.FastestFoldText, expanded))
            {
                if (expanded) gateExpandedCooldownMobs.Remove(spec.FarmIndex);
                else gateExpandedCooldownMobs.Add(spec.FarmIndex);
                expanded = !expanded;
            }
            if (expanded)
            {
                ImGui.Spacing();
                DrawGateStripList(group.ClosedRows, group.ClosedByDc, running, activeTravel, groupByDc);
            }
        }

        UiTheme.EndCard();
    }

    private static void DrawSolidPillU32(string text, uint bgU32)
    {
        var textSize = ImGui.CalcTextSize(text);
        var height = ImGui.GetTextLineHeight() + 4f;
        var width = textSize.X + 12f;
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, new Vector2(pos.X + width, pos.Y + height), bgU32, 4f);
        dl.AddText(new Vector2(pos.X + 6f, pos.Y + (height - textSize.Y) * 0.5f), UiTheme.WhiteU32, text);
        ImGui.Dummy(new Vector2(width, height));
    }

    private static bool DrawGateCooldownToggleBar(int farmIndex, string text, bool expanded)
    {
        var availW = Math.Max(120f, UiTheme.CardContentWidth());
        const float barH = 26f;
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + availW, pos.Y + barH);

        ImGui.PushID(farmIndex);
        var clicked = ImGui.InvisibleButton("##cdtoggle", new Vector2(availW, barH));
        var hovered = ImGui.IsItemHovered();
        ImGui.PopID();

        if (!ImGui.IsRectVisible(pos, end)) return clicked;

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, end, hovered ? UiTheme.CooldownBarHoverU32 : UiTheme.CooldownBarBgU32, 5f);
        dl.AddRect(pos, end, UiTheme.CooldownBarBorderU32, 5f);

        // Vector triangle indicator (down when expanded, right when collapsed).
        var cy = pos.Y + barH * 0.5f;
        var cx = pos.X + 12f;
        if (expanded)
            dl.AddTriangleFilled(new Vector2(cx - 4f, cy - 2.5f), new Vector2(cx + 4f, cy - 2.5f), new Vector2(cx, cy + 3.5f), UiTheme.MutedU32);
        else
            dl.AddTriangleFilled(new Vector2(cx - 2.5f, cy - 4f), new Vector2(cx + 3.5f, cy), new Vector2(cx - 2.5f, cy + 4f), UiTheme.MutedU32);
        var textY = pos.Y + (barH - ImGui.GetTextLineHeight()) * 0.5f - 0.5f;
        dl.PushClipRect(pos, new Vector2(end.X - 6f, end.Y), true);
        dl.AddText(new Vector2(pos.X + 24f, textY), UiTheme.MutedU32, text);
        dl.PopClipRect();
        return clicked;
    }

    private void DrawGateStripList(
        List<GateStripView> rows,
        List<GateDcGroupView> byDc,
        bool running,
        TravelRequest? activeTravel,
        bool groupByDc)
    {
        if (!groupByDc)
        {
            for (var i = 0; i < rows.Count; i++)
                DrawGateServerStrip(rows[i], running, activeTravel);
            return;
        }

        for (var d = 0; d < byDc.Count; d++)
        {
            var dcGroup = byDc[d];
            if (d > 0) ImGui.Spacing();
            ImGui.TextColored(dcGroup.DcColor, $"▌ {dcGroup.Dc}");
            ImGui.SameLine(0, 8f);
            ImGui.TextColored(UiTheme.Muted, dcGroup.HeaderSummary);
            for (var i = 0; i < dcGroup.Rows.Count; i++)
                DrawGateServerStrip(dcGroup.Rows[i], running, activeTravel);
        }
    }

    private void DrawGateServerStrip(GateStripView view, bool running, TravelRequest? activeTravel)
    {
        var availW = Math.Max(280f, UiTheme.CardContentWidth());
        const float rowH = 30f;
        var pos = ImGui.GetCursorScreenPos();
        var end = new Vector2(pos.X + availW, pos.Y + rowH);

        // Skip drawing and text measuring for strips scrolled outside the viewport while keeping card height exact.
        if (!ImGui.IsRectVisible(pos, end))
        {
            ImGui.Dummy(new Vector2(availW, rowH));
            return;
        }

        var row = view.Row;
        const float capsuleW = 100f;
        const float capsuleH = 22f;
        const float goBtnW = 46f;
        const float goBtnH = 22f;
        var timeColW = availW >= 490f ? 92f : 0f;

        var isThisTraveling = activeTravel is { } tr &&
                              tr.FarmIndex == row.Spec.FarmIndex &&
                              string.Equals(tr.TargetWorld, row.WorldName, StringComparison.Ordinal);

        var btnPos = new Vector2(end.X - 6f - goBtnW, pos.Y + (rowH - goBtnH) * 0.5f);
        var btnEnd = new Vector2(btnPos.X + goBtnW, btnPos.Y + goBtnH);

        // Integer PushID avoids per-frame interpolated ID strings.
        ImGui.PushID(view.Id);
        var infoW = Math.Max(40f, btnPos.X - pos.X - 4f);
        ImGui.InvisibleButton("##r", new Vector2(infoW, rowH));
        var rowHovered = ImGui.IsItemHovered();
        if (rowHovered) ImGui.SetTooltip(BuildGateRowTooltip(row, gateClient.Snapshot?.FetchedAtUnix ?? 0));

        ImGui.SetCursorScreenPos(btnPos);
        ImGui.BeginDisabled(running);
        var goClicked = ImGui.InvisibleButton("##g", new Vector2(goBtnW, goBtnH));
        var btnHovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);
        var btnActive = ImGui.IsItemActive();
        ImGui.EndDisabled();

        ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + rowH));
        ImGui.Dummy(new Vector2(availW, 0f));

        if (goClicked)
        {
            if (isThisTraveling) controller.CancelTravel();
            else controller.StartCrossWorldTravel(row.Spec.FarmIndex, row.WorldName, out _, Plugin.Configuration.AutoStartFarmAfterTravel);
            InvalidateHeaderCache();
        }
        if (btnHovered)
        {
            var autoStartNote = Plugin.Configuration.AutoStartFarmAfterTravel ? "（落地就绪后自动开农）" : "";
            var tip = running
                ? "请先停止当前运行中的农怪或 B 级狩猎任务"
                : isThisTraveling
                    ? "点击取消当前前往任务"
                    : view.IsHomeWorld
                        ? $"本服直传：点击传送至 {row.Spec.TerritoryName}（{row.Spec.ChineseName}）{autoStartNote}"
                        : $"点击自动跨服前往「{row.WorldName}」并传送至 {row.Spec.TerritoryName}{autoStartNote}（优先 DailyRoutines 快捷跨服 / 回退 Lifestream）";
            ImGui.SetTooltip(tip);
        }
        ImGui.PopID();

        var dl = ImGui.GetWindowDrawList();
        var rowBgU32 = isThisTraveling
            ? UiTheme.StripTravelingBgU32
            : rowHovered || btnHovered
                ? UiTheme.StripHoverBgU32
                : view.DefaultBgU32;

        dl.AddRectFilled(pos, end, rowBgU32, 6f);
        if (isThisTraveling)
            dl.AddRect(pos, end, UiTheme.StripTravelingBorderU32, 6f);
        else if (view.IsHomeWorld)
            dl.AddRect(pos, end, UiTheme.StripHomeBorderU32, 6f);

        const float badgeSize = 22f;
        var badgePos = new Vector2(pos.X + 6f, pos.Y + (rowH - badgeSize) * 0.5f);
        var badgeEnd = new Vector2(badgePos.X + badgeSize, badgePos.Y + badgeSize);
        dl.AddRectFilled(badgePos, badgeEnd, view.DcColorU32, 5f);
        var dcTextSz = ImGui.CalcTextSize(view.DcChar);
        dl.AddText(new Vector2(badgePos.X + (badgeSize - dcTextSz.X) * 0.5f, badgePos.Y + (badgeSize - dcTextSz.Y) * 0.5f - 0.5f),
            UiTheme.WhiteU32, view.DcChar);

        var textY = pos.Y + (rowH - ImGui.GetTextLineHeight()) * 0.5f - 0.5f;
        var cursorX = badgeEnd.X + 9f;
        dl.AddText(new Vector2(cursorX, textY), UiTheme.TextBrightU32, row.WorldName);
        cursorX += ImGui.CalcTextSize(row.WorldName).X + 6f;

        if (view.IsHomeWorld)
        {
            const string tag = "[本服]";
            dl.AddText(new Vector2(cursorX, textY), UiTheme.MidProgressGreenU32, tag);
            cursorX += ImGui.CalcTextSize(tag).X + 5f;
        }
        if (view.InstTag != null)
        {
            dl.AddText(new Vector2(cursorX, textY), UiTheme.HighProgressGoldU32, view.InstTag);
            cursorX += ImGui.CalcTextSize(view.InstTag).X + 5f;
        }
        if (row.Eval.IsReboot)
        {
            const string maintTag = "[维护]";
            dl.AddText(new Vector2(cursorX, textY), UiTheme.WarningU32, maintTag);
        }

        var capEnd = new Vector2(btnPos.X - 6f, pos.Y + (rowH + capsuleH) * 0.5f);
        var capPos = new Vector2(capEnd.X - capsuleW, pos.Y + (rowH - capsuleH) * 0.5f);

        if (timeColW > 0f && view.EtaText.Length > 0 && capPos.X - cursorX > timeColW + 10f)
        {
            var etaSz = ImGui.CalcTextSize(view.EtaText);
            dl.AddText(new Vector2(capPos.X - 8f - etaSz.X, textY), view.EtaColorU32, view.EtaText);
        }

        const float capRadius = 5f;
        dl.AddRectFilled(capPos, capEnd, UiTheme.CapsuleBaseU32, capRadius);
        if (view.Fraction > 0.005f)
        {
            var fillW = Math.Max(capRadius * 1.4f, capsuleW * Math.Clamp(view.Fraction, 0f, 1f));
            var fillX = Math.Min(capEnd.X, capPos.X + fillW);
            var rFlags = view.Fraction >= 0.97f ? ImDrawFlags.RoundCornersAll : ImDrawFlags.RoundCornersLeft;
            dl.AddRectFilled(capPos, new Vector2(fillX, capEnd.Y), view.CapFillU32, capRadius, rFlags);
            dl.AddRectFilled(new Vector2(capPos.X + 1f, capEnd.Y - 2.6f), new Vector2(Math.Max(capPos.X + 4f, fillX - 1f), capEnd.Y - 0.5f),
                view.CapBarU32, 1.5f);
        }
        dl.AddRect(capPos, capEnd, view.CapBorderU32, capRadius, ImDrawFlags.None, 1f);
        var capTextSz = ImGui.CalcTextSize(view.CapLabel);
        dl.AddText(new Vector2(capPos.X + (capsuleW - capTextSz.X) * 0.5f, capPos.Y + (capsuleH - capTextSz.Y) * 0.5f - 0.5f),
            UiTheme.CapsuleTextWhiteU32, view.CapLabel);

        var btnText = isThisTraveling ? "取消" : "前往";
        var btnBgU32 = running
            ? UiTheme.GoBtnDisabledBgU32
            : isThisTraveling
                ? btnActive ? UiTheme.GoBtnCancelActiveBgU32 : btnHovered ? UiTheme.GoBtnCancelHoverBgU32 : UiTheme.GoBtnCancelBgU32
                : btnActive ? UiTheme.GoBtnActiveBgU32 : btnHovered ? UiTheme.GoBtnHoverBgU32 : UiTheme.GoBtnBgU32;

        dl.AddRectFilled(btnPos, btnEnd, btnBgU32, 5f);
        var btnTxtSz = ImGui.CalcTextSize(btnText);
        dl.AddText(new Vector2(btnPos.X + (goBtnW - btnTxtSz.X) * 0.5f, btnPos.Y + (goBtnH - btnTxtSz.Y) * 0.5f - 0.5f),
            running ? UiTheme.MutedU32 : UiTheme.CapsuleTextWhiteU32, btnText);
    }

    private static string BuildGateRowTooltip(FarmGateRowItem row, long cacheFetchedAtUnix)
    {
        var spec = row.Spec;
        var eval = row.Eval;
        var tip = $"[{row.Dc}] {row.WorldName}" + (row.MultiInstance ? $" · {eval.Instance}线" : "") +
                  $"\n{spec.Expansion} {spec.TerritoryName} · {spec.ChineseName}" +
                  $"\n常规窗口：{spec.CooldownHours}h 冷却 / {spec.WindowHours}h 进闸｜维护：{spec.MaintCooldownHours}h / {spec.MaintWindowHours}h";
        if (eval.LastKilledAtUnix > 0)
            tip += $"\n上次击杀：{FormatLocalTime(eval.LastKilledAtUnix)}";
        else if (eval.IsReboot && row.RawTimer is { AnchorAtUnix: > 0 } raw)
            tip += $"\n维护开服：{FormatLocalTime(raw.AnchorAtUnix)}";
        if (eval.WindowStartUnix > 0)
            tip += $"\n预计进闸：{FormatLocalTime(eval.WindowStartUnix)}";
        if (eval.WindowEndUnix > 0)
            tip += $"\n预计满开：{FormatLocalTime(eval.WindowEndUnix)}";
        if (row.EntryFetchedAtUnix > 0 && Math.Abs(row.EntryFetchedAtUnix - cacheFetchedAtUnix) > 60)
            tip += $"\n本服数据更新：{FormatLocalTime(row.EntryFetchedAtUnix)}";
        if (!string.IsNullOrEmpty(spec.ExtraHint))
            tip += $"\n特殊条件：{spec.ExtraHint}";
        return tip;
    }

    private static string FormatLocalTime(long unix)
    {
        try { return DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture); }
        catch { return "-"; }
    }
}
