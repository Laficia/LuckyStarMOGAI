// Modified from NiGuangOwO/LuckyStar MainWindow, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using ECommons.DalamudServices;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace LuckyStar;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly FarmController controller = new();
    private readonly FarmGateClient gateClient;
    private readonly VersionGateClient versionGate;
    private readonly SonarGuard sonarGuard;
    private uint? bRankTerritory;
    private BRankMap? bRankMap;
    private string? bRankDataError;
    private readonly HashSet<uint> bRankSelection = [];
    private readonly Dictionary<uint, int> bRankMarkGoals = [];
    private string bRankKillInput;
    private string bRankMapFilter = "";

    // Gate view state: DC / All-DC comparison with ref-image-2 card styling.
    private string gateDcScope = FarmGateSpecs.AllDcScope;
    private int gateFilterFarmIndex = -1; // -1 = show all 7 S-rank cards
    private bool gateIncludeSoon3h = true;
    private bool gateOnlyCurrentWorld;
    private FarmGateSortMode gateSortMode = FarmGateSortMode.Urgency;
    private readonly HashSet<int> gateExpandedCooldownMobs = [];

    // 250ms throttled header probe cache to avoid 60fps IPC polling.
    private NavigationStatus cachedNavStatus;
    private string cachedCombatAvail = "";
    private long nextHeaderProbeTick;
    private long configDirtySaveAt;

    private static readonly int[] RowOrder = [1, 2, 3, 0, 4, 5, 6];
    private static readonly int[] QuickGoals = [1, 5, 10, 20];

    public FarmController Controller => controller;

    public MainWindow(FarmGateClient gateClient, VersionGateClient versionGate, SonarGuard sonarGuard) : base("LuckyStarMOGAI###LuckyStarMOGAI")
    {
        this.gateClient = gateClient;
        this.versionGate = versionGate;
        this.sonarGuard = sonarGuard;
        Size = new Vector2(780, 580);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new(620, 460),
            MaximumSize = new(float.MaxValue, float.MaxValue)
        };
        var savedGoal = Plugin.Configuration.BRankKillGoal;
        bRankKillInput = savedGoal > 0 ? savedGoal.ToString(CultureInfo.InvariantCulture) : "1";
    }

    public void Dispose() { FlushPendingConfigSave(force: true); controller.Dispose(); }
    public override void OnClose() { FlushPendingConfigSave(force: true); base.OnClose(); }
    public void Stop() { controller.Stop(); InvalidateHeaderCache(); }
    public string StatusJson() => controller.StatusJson();
    public string NavigationSummary() => controller.NavigationSummary();

    private void MarkConfigDirty() => configDirtySaveAt = Environment.TickCount64 + 400;

    private void FlushPendingConfigSave(bool force = false)
    {
        if (configDirtySaveAt == 0) return;
        if (!force && Environment.TickCount64 < configDirtySaveAt) return;
        configDirtySaveAt = 0;
        Plugin.Configuration.Save();
    }

    private void InvalidateHeaderCache() => nextHeaderProbeTick = 0;

    public string? GetUsageBlockReason()
    {
        TryGetUsageBlockReason(out var reason, out _);
        return reason.Length > 0 ? reason : null;
    }

    public bool TryGetUsageBlockReason(out string reason, out bool isOutdated)
    {
        var ver = versionGate.Status;
        if (ver.IsOutdated)
        {
            isOutdated = true;
            reason = $"当前版本 {ver.CurrentVersion} 已过期（最新版 {ver.LatestVersion}），请先在卫月更新后再使用。";
            return true;
        }
        isOutdated = false;
        if (!sonarGuard.IsLoaded)
        {
            reason = "未检测到已启用的 Sonar 插件，请先在卫月安装并开启 SonarPlugin 或 SonarPlugin-preview 后再使用。";
            return true;
        }
        reason = "";
        return false;
    }

    private void EnsureHeaderProbe()
    {
        versionGate.TickAutoCheck();
        var now = Environment.TickCount64;
        if (now < nextHeaderProbeTick) return;
        nextHeaderProbeTick = now + 250;
        cachedNavStatus = controller.NavigationStatus;
        cachedCombatAvail = controller.CombatAvailability;
    }

    public bool ResumeFromCheckpoint(string json)
    {
        if (Plugin.Configuration.SelectedFarm != 0) return false;
        if (json.Length > 8192) return false;
        try { return JsonSerializer.Deserialize<FarmCheckpoint>(json) is { } checkpoint && StartSelected(checkpoint); }
        catch (JsonException) { return false; }
    }

    public bool StartSelected(FarmCheckpoint? checkpoint = null)
    {
        var config = Plugin.Configuration;
        var profile = FarmProfiles.Profile(config.SelectedFarm, config.Selections[config.SelectedFarm]);
        // RubyPatrol picks live points on arrival at each cave.
        var points = config.SelectedFarm == 0 ? [] : FarmProfiles.Preset(config.SelectedFarm, config.Selections[config.SelectedFarm]);
        var started = controller.Start(profile, points, checkpoint);
        InvalidateHeaderCache();
        if (config.SelectedFarm != 0 && started) return true;
        var message = started
            ? controller.IsWaitingNavigation
                ? controller.State
                : $"农怪已启动（{controller.NavigationEngineName}）：{controller.State}"
            : "无法开始农怪：" + controller.State;
        if (started) { Svc.Chat.Print("[LuckyStarMOGAI] " + message); Svc.Toasts.ShowNormal(message); }
        else { Svc.Chat.PrintError("[LuckyStarMOGAI] " + message); Svc.Toasts.ShowError(message); Svc.Log.Warning(message); }
        return started;
    }

    public bool StartBRankCommand(int? overrideGoal = null)
    {
        var territory = Svc.ClientState.TerritoryType;
        RefreshBRankTerritory(territory);
        if (bRankMap is not { } map)
        {
            var err = bRankDataError ?? "当前地图没有可用的 B 怪巡航路线";
            Svc.Chat.PrintError("[LuckyStarMOGAI] " + err);
            Svc.Toasts.ShowError(err);
            return false;
        }
        if (bRankSelection.Count == 0)
            bRankSelection.UnionWith(map.Marks.Select(m => m.NameId));

        Dictionary<uint, int> goals;
        if (overrideGoal is { } forced && forced > 0)
        {
            bRankKillInput = forced.ToString(CultureInfo.InvariantCulture);
            ApplyUniformBRankGoal(territory, map, forced);
            goals = bRankSelection.ToDictionary(id => id, _ => forced);
        }
        else
        {
            var fallback = int.TryParse(bRankKillInput, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
                ? parsed
                : Math.Max(1, Plugin.Configuration.BRankKillGoal);
            goals = BuildSelectedBRankGoals(fallback);
        }

        var started = controller.StartBRank(map, goals);
        InvalidateHeaderCache();
        if (started) return true;
        Svc.Chat.PrintError("[LuckyStarMOGAI] " + controller.State);
        Svc.Toasts.ShowError(controller.State);
        return false;
    }

    public override void Draw()
    {
        using var _ = UiTheme.PushScope();
        try
        {
            FlushPendingConfigSave();
            EnsureHeaderProbe();
            if (versionGate.IsOutdated)
            {
                DrawVersionBlockedCard();
                return;
            }
            if (!sonarGuard.IsLoaded)
            {
                DrawSonarBlockedCard();
                return;
            }
            DrawHeroHeader();
            ImGui.Spacing();
            if (!ImGui.BeginTabBar("mainTab")) return;
            if (ImGui.BeginTabItem("农怪"))
            {
                if (ImGui.BeginChild("FarmContent", Vector2.Zero)) DrawFarmTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("进闸情况"))
            {
                if (ImGui.BeginChild("GateContent", Vector2.Zero)) DrawGateTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("B级狩猎"))
            {
                if (ImGui.BeginChild("HuntContent", Vector2.Zero)) DrawBRankTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("运行设置"))
            {
                if (ImGui.BeginChild("SettingsContent", Vector2.Zero)) DrawSettingsTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }
            if (Plugin.Configuration.DevMode && ImGui.BeginTabItem("Debug"))
            {
                DrawDebugTab();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        finally
        {
            UiTheme.RecoverCards();
        }
    }

    private void DrawHeroHeader()
    {
        var config = Plugin.Configuration;
        var running = controller.IsRunning;
        var traveling = controller.IsTraveling;
        var busy = running || traveling;
        var navStatus = cachedNavStatus;
        var combatAvail = cachedCombatAvail;

        if (!UiTheme.BeginCard("HeroHeaderCard")) { UiTheme.EndCard(); return; }

        // Row 1 (compact 2-row header): Stop + Status (+ Elapsed) on left, Nav & Rotation badges on right.
        ImGui.BeginDisabled(!busy && !controller.CleanupFailed);
        var stopClicked = busy || controller.CleanupFailed
            ? UiTheme.DangerButton(traveling ? "取消" : "停止", new Vector2(60, 0))
            : ImGui.Button("停止", new Vector2(60, 0));
        if (stopClicked) Stop();
        ImGui.EndDisabled();

        if (controller.IsRunning && !controller.ShowingBRank && !controller.ShowingRuby && controller.Legacy.DataIndex == 0 && controller.Legacy.WaitingFirst)
        {
            ImGui.SameLine(0, 5f);
            if (UiTheme.PrimaryButton("强制跳过")) controller.Legacy.ForceSkipFirst();
        }

        ImGui.SameLine(0, 8f);
        var dotColor = controller.CleanupFailed ? UiTheme.Danger : running ? UiTheme.Success : traveling ? UiTheme.Accent : UiTheme.Muted;
        UiTheme.DrawStatusDot(dotColor, 4.5f, glow: busy);
        ImGui.SameLine(0, 4f);

        var navTint = navStatus.Active switch
        {
            NavigationBackend.None => UiTheme.Danger,
            _ when !navStatus.Ready || !navStatus.MovementAllowed => UiTheme.Warning,
            NavigationBackend.Navex => UiTheme.Success,
            _ => UiTheme.Accent
        };
        var navText = navStatus.Active == NavigationBackend.None ? "寻路缺失" : navStatus.Summary;
        var rotOk = combatAvail.Length == 0;
        var rotShort = config.Rotation switch
        {
            RotationProvider.AE => "AE",
            RotationProvider.RotationSolverReborn => "RSR",
            RotationProvider.WrathCombo => "Wrath",
            _ => "Prome"
        };
        var rotText = $"{rotShort} · {(rotOk ? "就绪" : "待配置")}";
        var elapsedText = controller.Elapsed.HasValue ? $"耗时 {UiTheme.FormatElapsed(controller.Elapsed)}" : "";

        var navBadgeW = UiTheme.BadgeWidth(navText);
        var rotBadgeW = UiTheme.BadgeWidth(rotText);
        var elapsedW = elapsedText.Length > 0 ? ImGui.CalcTextSize(elapsedText).X + 10f : 0f;
        var rightGroupW = elapsedW + navBadgeW + 6f + rotBadgeW;
        var curScreenX = ImGui.GetCursorScreenPos().X;
        var rightScreenX = UiTheme.CardContentRightScreenX(10f);
        var minStatusW = 120f;
        var fitOnOneRow = rightScreenX - curScreenX >= rightGroupW + minStatusW;

        ImGui.AlignTextToFramePadding();
        if (fitOnOneRow)
        {
            var statusWrapScreenX = Math.Max(curScreenX + 80f, rightScreenX - rightGroupW - 8f);
            ImGui.PushTextWrapPos(statusWrapScreenX - ImGui.GetWindowPos().X + ImGui.GetScrollX());
        }
        ImGui.TextColored(controller.CleanupFailed ? UiTheme.Danger : running ? UiTheme.Success : traveling ? UiTheme.Accent : UiTheme.TextBright, controller.State);
        var row1MinBottomY = ImGui.GetItemRectMax().Y;
        if (fitOnOneRow)
        {
            ImGui.PopTextWrapPos();
            var prevRightScreenX = ImGui.GetItemRectMax().X;
            var targetScreenX = Math.Max(prevRightScreenX + 8f, rightScreenX - rightGroupW);
            ImGui.SameLine(0f, 0f);
            ImGui.SetCursorScreenPos(new Vector2(targetScreenX, ImGui.GetCursorScreenPos().Y));
        }

        if (elapsedText.Length > 0)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, elapsedText);
            ImGui.SameLine(0, 6f);
        }

        UiTheme.DrawBadge(navText, navTint, () =>
        {
            var navexDetail = !navStatus.NavexLoaded
                ? "未装载"
                : navStatus.NavexReady
                    ? "已装载 · 就绪"
                    : navStatus.Active == NavigationBackend.Navex && navStatus.BuildProgress is { } pct
                        ? $"已装载 · 网格加载 {Math.Clamp((int)Math.Round(pct * 100f), 0, 99)}%"
                        : "已装载 · 网格加载中";
            return $"自动寻路优先级：Navex（优先） › vnavmesh（自动回退），无需手动切换。\n" +
                   $"Navex：{navexDetail}\n" +
                   $"vnavmesh：{(navStatus.VnavLoaded ? (navStatus.VnavReady ? "已装载 · 就绪" : "已装载 · 网格加载中") : "未装载")}" +
                   (navStatus.Locked ? "\n当前运行已锁定生效引擎，停止后自动释放。" : "") +
                   (!string.IsNullOrEmpty(navStatus.LastTerminationReason) ? $"\n最近中断：{navStatus.LastTerminationReason}" : "");
        });

        ImGui.SameLine(0, 6f);
        UiTheme.DrawBadge(rotText, rotOk ? UiTheme.Success : UiTheme.Warning, () =>
            rotOk
                ? $"当前循环引擎：{CombatRotationSession.Names[(int)config.Rotation]}（接口就绪）\n状态：{controller.CombatStatus}"
                : $"循环引擎未就绪：{combatAvail}");

        var row1NextY = Math.Max(row1MinBottomY, ImGui.GetItemRectMax().Y) + ImGui.GetStyle().ItemSpacing.Y;
        var curAfterRow1 = ImGui.GetCursorScreenPos();
        if (curAfterRow1.Y < row1NextY)
            ImGui.SetCursorScreenPos(new Vector2(curAfterRow1.X, row1NextY));

        UiTheme.CardSeparator();

        // Row 2: Rotation dropdown on left, Mount delay checkbox (+ seconds) on right.
        ImGui.BeginDisabled(running);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.Muted, "循环");
        ImGui.SameLine(0, 6f);
        var comboWidth = Math.Min(195f, Math.Max(130f, UiTheme.CardContentWidth() * 0.42f));
        ImGui.SetNextItemWidth(comboWidth);
        var rotation = (int)config.Rotation;
        if (ImGui.Combo("##循环插件", ref rotation, CombatRotationSession.Names, CombatRotationSession.Names.Length))
        {
            config.Rotation = (RotationProvider)rotation;
            config.Save();
            InvalidateHeaderCache();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && combatAvail.Length > 0)
            ImGui.SetTooltip(combatAvail);

        var delayRightW = CheckboxWidth("首怪延迟下骑") + (config.DelayEnable
            ? 6f + 68f + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize("秒").X + 2f
            : 0f);
        UiTheme.SameLineRightAligned(delayRightW);
        if (ImGui.Checkbox("首怪延迟下骑", ref config.DelayEnable)) config.Save();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("农怪时，每轮第一只小怪刷新后延迟若干秒再下坐骑。");
        if (config.DelayEnable)
        {
            ImGui.SameLine(0, 6f);
            ImGui.SetNextItemWidth(68f);
            if (ImGui.InputInt("秒##DelaySec", ref config.DelayTime))
            {
                config.DelayTime = Math.Clamp(config.DelayTime, 0, 120);
                MarkConfigDirty();
            }
        }
        ImGui.EndDisabled();

        UiTheme.EndCard();
    }

    private void DrawFarmTab()
    {
        var running = controller.IsRunning;
        var traveling = controller.IsTraveling;
        var selectedFarm = Plugin.Configuration.SelectedFarm;
        foreach (var farm in RowOrder)
        {
            DrawFarmRow(farm, running, traveling, selectedFarm);
            ImGui.Dummy(new Vector2(0f, 3f));
        }
    }

    private void DrawFarmRow(int farm, bool running, bool traveling, int selectedFarm)
    {
        var config = Plugin.Configuration;
        var spec = FarmGateSpecs.All[farm];
        var choices = config.Selections[farm];
        var isActiveRow = running && !controller.ShowingBRank && selectedFarm == farm;

        var availW = Math.Max(320f, ImGui.GetContentRegionAvail().X);
        var pos = ImGui.GetCursorScreenPos();
        const float padX = 12f;
        const float padY = 7f;
        const float tpW = 48f;
        const float startW = 58f;
        const float actionAreaW = tpW + 6f + startW;
        var dl = ImGui.GetWindowDrawList();

        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        ImGui.PushID(farm);
        ImGui.BeginGroup();
        ImGui.SetCursorScreenPos(new Vector2(pos.X + padX, pos.Y + padY));
        ImGui.BeginGroup();

        var frameH = ImGui.GetFrameHeight();
        var rightActionsScreenX = pos.X + availW - 10f - actionAreaW;
        var leftLimitScreenX = rightActionsScreenX - 10f;

        // Expansion badge (unified quiet slate style across all 7 rows; green only when active)
        var expTextSz = ImGui.CalcTextSize(spec.Expansion);
        var expH = ImGui.GetTextLineHeight() + 4f;
        var expW = Math.Max(34f, expTextSz.X + 12f);
        var expPos = ImGui.GetCursorScreenPos();
        expPos.Y += MathF.Max(0f, (frameH - expH) * 0.5f);
        var expEnd = new Vector2(expPos.X + expW, expPos.Y + expH);
        dl.AddRectFilled(expPos, expEnd, isActiveRow ? UiTheme.ExpOpenBgU32 : UiTheme.ExpIdleBgU32, 4f);
        if (!isActiveRow) dl.AddRect(expPos, expEnd, UiTheme.ExpIdleBorderU32, 4f, ImDrawFlags.None, 1f);
        dl.AddText(new Vector2(expPos.X + (expW - expTextSz.X) * 0.5f, expPos.Y + (expH - expTextSz.Y) * 0.5f),
            isActiveRow ? UiTheme.WhiteU32 : UiTheme.ExpIdleFgU32, spec.Expansion);
        ImGui.Dummy(new Vector2(expW, frameH));

        // S-rank name + territory name
        ImGui.SameLine(0, 8f);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(isActiveRow ? UiTheme.Success : UiTheme.TextBright, spec.ChineseName);
        ImGui.SameLine(0, 6f);
        ImGui.TextColored(UiTheme.Muted, spec.TerritoryName);

        // Vertical hairline divider
        ImGui.SameLine(0, 10f);
        var divPos = ImGui.GetCursorScreenPos();
        dl.AddLine(new Vector2(divPos.X, divPos.Y + 5f), new Vector2(divPos.X, divPos.Y + frameH - 5f), UiTheme.DividerSubtleU32, 1f);
        ImGui.Dummy(new Vector2(1f, frameH));

        // Trigger mob checkboxes (wraps cleanly before the right action buttons on narrow windows)
        ImGui.BeginDisabled(running);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        var hasSelected = farm == 6;
        if (farm != 6)
        {
            for (var i = 0; i < choices.Length; i++)
            {
                if (choices[i]) hasSelected = true;
                var label = FarmProfiles.Labels[farm][i];
                var cbW = CheckboxWidth(label);
                if (ImGui.GetItemRectMax().X + 8f + cbW <= leftLimitScreenX)
                    ImGui.SameLine(0, 8f);
                if (ImGui.Checkbox(label, ref choices[i])) config.Save();
            }
        }
        else
        {
            const string fixedLabel = "土元精（固定全点位）";
            if (ImGui.GetItemRectMax().X + 8f + ImGui.CalcTextSize(fixedLabel).X <= leftLimitScreenX)
                ImGui.SameLine(0, 8f);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.Muted, fixedLabel);
        }
        ImGui.PopStyleVar();
        ImGui.EndDisabled();

        ImGui.EndGroup();
        var contentBottomY = ImGui.GetItemRectMax().Y;
        var rowBottomY = MathF.Max(pos.Y + padY * 2f + frameH, contentBottomY + padY);
        var actionY = pos.Y + (rowBottomY - pos.Y - frameH) * 0.5f;

        // Right-aligned secondary "传送" + primary "开始" / green "运行中"
        ImGui.SetCursorScreenPos(new Vector2(rightActionsScreenX, actionY));
        ImGui.BeginDisabled(running || traveling);
        if (UiTheme.GhostButton("传送", new Vector2(tpW, 0)))
            controller.TeleportToFarm(farm, out _);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(traveling
                ? "正在自动前往目标服务器或地图，请先取消后再传送"
                : farm == 0
                    ? "使用已解锁的就近以太之光传送（红玉海优先玉水村）"
                    : "使用已解锁的就近以太之光传送至该农怪地图");
        ImGui.EndDisabled();

        ImGui.SameLine(0, 6f);
        var empty = !hasSelected;
        if (isActiveRow)
        {
            if (UiTheme.SuccessButton("运行中", new Vector2(startW, 0)))
                Stop();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("点击立即停止当前农怪任务");
        }
        else
        {
            ImGui.BeginDisabled(running || empty);
            if (UiTheme.PrimaryButton("开始", new Vector2(startW, 0)))
            {
                config.SelectedFarm = farm;
                if (farm == 6) choices[0] = true;
                config.Save();
                StartSelected();
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                if (empty) ImGui.SetTooltip("请至少勾选一种触发小怪");
                else if (farm == 0) ImGui.SetTooltip("可从玉水村、三个农怪洞穴或已下潜的海底开始。\n洞穴与骑乘飞行选项可在「运行设置」页调整。");
            }
            ImGui.EndDisabled();
        }

        var rowEnd = new Vector2(pos.X + availW, rowBottomY);
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(new Vector2(availW, rowBottomY - pos.Y));
        ImGui.EndGroup();
        ImGui.PopID();

        dl.ChannelsSetCurrent(0);
        var rowHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) &&
                         ImGui.IsMouseHoveringRect(pos, rowEnd, true);
        var bgU32 = isActiveRow
            ? UiTheme.FarmStripActiveBgU32
            : rowHovered ? UiTheme.FarmStripHoverBgU32 : UiTheme.FarmStripBgU32;
        var borderU32 = isActiveRow
            ? UiTheme.FarmStripActiveBorderU32
            : rowHovered ? UiTheme.FarmStripHoverBorderU32 : UiTheme.FarmStripBorderU32;
        dl.AddRectFilled(pos, rowEnd, bgU32, 6f);
        dl.AddRect(pos, rowEnd, borderU32, 6f, ImDrawFlags.None, 1f);
        if (isActiveRow)
            dl.AddRectFilled(new Vector2(pos.X, pos.Y + 6f), new Vector2(pos.X + 3f, rowEnd.Y - 6f), UiTheme.FarmStripAccentBarU32, 1.5f);
        dl.ChannelsMerge();
    }

    private void DrawVersionBlockedCard()
    {
        var ver = versionGate.Status;
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!UiTheme.BeginCard("VersionGateBlockedCard")) { UiTheme.EndCard(); return; }

        UiTheme.SectionTitle("需要更新插件", "· 旧版本已停用");
        UiTheme.CardSeparator();
        ImGui.TextColored(UiTheme.Danger, $"当前版本：{ver.CurrentVersion}　|　最新版本：{ver.LatestVersion ?? "未知"}");
        ImGui.Spacing();
        ImGui.TextWrapped("本插件要求更新到最新版后才能继续使用。请在卫月「设置 → 第三方插件库」刷新以下统一主订阅库并更新 LuckyStarMOGAI：");
        ImGui.Spacing();
        ImGui.TextColored(UiTheme.Accent, VersionGateRules.FeedUrl);
        if (ImGui.Button("复制主订阅地址"))
            ImGui.SetClipboardText(VersionGateRules.FeedUrl);

        ImGui.SameLine();
        var wait = versionGate.RemainingManualCooldownSeconds(nowUnix);
        var checking = versionGate.IsChecking;
        ImGui.BeginDisabled(checking || wait > 0);
        var label = checking ? "检查中..." : wait > 0 ? $"重新检查 ({wait}s)" : "重新检查版本";
        if (UiTheme.PrimaryButton(label))
            versionGate.TryTriggerCheck(manual: true);
        ImGui.EndDisabled();

        if (!string.IsNullOrEmpty(ver.Error))
        {
            ImGui.Spacing();
            ImGui.TextColored(UiTheme.Warning, ver.Error);
        }

        ImGui.Spacing();
        ImGui.TextColored(UiTheme.Muted, "更新完成后重新加载插件即可自动恢复。");
        UiTheme.EndCard();
    }

    private void DrawSonarBlockedCard()
    {
        if (!UiTheme.BeginCard("SonarRequiredBlockedCard")) { UiTheme.EndCard(); return; }

        UiTheme.SectionTitle("必须先启用 Sonar", "· 未检测到运行中的 Sonar 插件");
        UiTheme.CardSeparator();
        ImGui.TextWrapped("使用 LuckyStarMOGAI 前必须安装并启用 Sonar 插件（支持 SonarPlugin / SonarPlugin-preview / SonarPlugin-cn / Sonar）。检测到 Sonar 已加载后将自动解除限制。");
        ImGui.Spacing();
        ImGui.TextColored(UiTheme.Muted, "官方 Sonar 订阅库：");
        ImGui.TextColored(UiTheme.Accent, SonarRequirementRules.OfficialRepoUrl);
        if (ImGui.Button("复制 Sonar 订阅地址"))
            ImGui.SetClipboardText(SonarRequirementRules.OfficialRepoUrl);
        ImGui.SameLine();
        if (UiTheme.PrimaryButton("重新检测 Sonar"))
            sonarGuard.Refresh();

        ImGui.Spacing();
        ImGui.TextColored(UiTheme.Muted, "启用 Sonar 后无需重启游戏；如仍未解锁请点击上方「重新检测 Sonar」。");
        UiTheme.EndCard();
    }

    private static float CheckboxWidth(string label) =>
        ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(label).X + 2f;

    private static void SameLineIfFits(float width)
    {
        var right = UiTheme.CardContentRightScreenX(10f);
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right)
            ImGui.SameLine();
    }
}
