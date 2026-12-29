// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace LuckyStar;

internal sealed unsafe partial class GameFarmHost : IBRankHost, IDisposable
{
    // All consumers finish on the framework thread before the next update.
    private readonly List<FarmMob> tickMobs = [];
    private bool mobsLoaded;
    private bool contextLoaded;
    private int tickScopeDepth;
    private FarmContext cachedContext;
    private readonly Func<IReadOnlyList<FarmMob>> mobsGetter;

    public readonly struct TickScope(GameFarmHost host) : IDisposable
    {
        public void Dispose()
        {
            if (host.tickScopeDepth <= 0) return;
            host.tickScopeDepth--;
            if (host.tickScopeDepth == 0)
            {
                host.mobsLoaded = false;
                host.contextLoaded = false;
            }
        }
    }

    // Optional single-pass S-rank detection during B-rank CollectHuntSightings scan.
    private Dictionary<uint, string>? bRankSRankFilter;
    private HashSet<ulong>? bRankAlertedSRanks;
    private bool bRankSRankCheckEnabled;
    private ulong detectedSRankObjectId;
    private string? detectedSRankName;

    private readonly GameRotationApi rotationApi = new();
    private readonly NavigationRouter navigation = new(new NavexNavigationProvider(), new VnavmeshNavigationProvider());
    private ulong focusedTarget;
    private long nextAttack;
    private bool ownsAutoAttack;

    public CombatRotationSession Rotation { get; }
    public Func<IReadOnlyList<FarmMob>> MobsGetter => mobsGetter;

    public GameFarmHost()
    {
        Rotation = new(rotationApi);
        mobsGetter = () => Mobs;
    }

    public TickScope BeginTickScope()
    {
        if (tickScopeDepth == 0)
        {
            mobsLoaded = false;
            contextLoaded = false;
        }
        tickScopeDepth++;
        return new TickScope(this);
    }

    public void ArmBRankSRankScan(Dictionary<uint, string>? filter, HashSet<ulong>? alerted)
    {
        bRankSRankFilter = filter;
        bRankAlertedSRanks = alerted;
        bRankSRankCheckEnabled = filter is { Count: > 0 } && alerted != null;
        detectedSRankObjectId = 0;
        detectedSRankName = null;
    }

    public bool TryTakeDetectedBRankSRank(out ulong objectId, out string name)
    {
        if (detectedSRankObjectId != 0 && detectedSRankName != null)
        {
            objectId = detectedSRankObjectId;
            name = detectedSRankName;
            detectedSRankObjectId = 0;
            detectedSRankName = null;
            return true;
        }
        objectId = 0;
        name = "";
        return false;
    }

    public void Dispose()
    {
        try { Rotation.Dispose(); }
        finally { StopOwnedAttack(); rotationApi.Dispose(); navigation.Unlock(); }
    }

    public NavigationStatus GetNavigationStatus() => navigation.GetStatus();
    public NavigationBackend LockNavigation() => navigation.Lock();
    public void UnlockNavigation() => navigation.Unlock();
    public string NavigationEngineName => navigation.EngineName;
    public bool PreferHostFlight => navigation.PreferHostFlight;
    public string? LastNavigationTermination => navigation.LastTerminationReason;
    public bool? HasGroundLineOfSight(Vector3 from, Vector3 to) => navigation.HasGroundLineOfSight(from, to);
    public bool ManagesCombatMovement => (Rotation.Begun ? Rotation.Provider : Plugin.Configuration.Rotation) != RotationProvider.AE;
    public float EngageDistance => !ManagesCombatMovement || Svc.Objects.LocalPlayer?.ClassJob.Value.Role is 3 or 4 ? 25 : 3;

    public FarmContext Context
    {
        get
        {
            if (tickScopeDepth > 0 && contextLoaded) return cachedContext;
            var p = Svc.Objects.LocalPlayer;
            var loading = Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51] ||
                Svc.GameGui.GetAddonByName("NowLoading", 1).IsVisible || Svc.GameGui.GetAddonByName("FadeMiddle", 1).IsVisible || Svc.GameGui.GetAddonByName("FadeBack", 1).IsVisible;
            var ready = Svc.ClientState.IsLoggedIn && p != null && !loading;
            var snapshot = new FarmContext(ready, new(p?.CurrentWorld.RowId ?? 0, Svc.ClientState.TerritoryType, UIState.Instance()->PublicInstance.InstanceId),
                p?.Position ?? Vector3.Zero, p?.CurrentHp == 0,
                Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Svc.Condition[ConditionFlag.WatchingCutscene78],
                Svc.Condition[ConditionFlag.InCombat], Svc.Condition[ConditionFlag.Mounted], Svc.Condition[ConditionFlag.InFlight],
                Svc.Condition[ConditionFlag.Diving], loading, Svc.ClientState.IsLoggedIn, p?.IsCasting ?? false);
            if (tickScopeDepth > 0)
            {
                cachedContext = snapshot;
                contextLoaded = true;
            }
            return snapshot;
        }
    }

    public IReadOnlyList<FarmMob> Mobs
    {
        get
        {
            if (tickScopeDepth > 0 && mobsLoaded) return tickMobs;
            tickMobs.Clear();
            foreach (var obj in Svc.Objects)
            {
                if (obj is not IBattleChara b || b.ObjectKind != ObjectKind.BattleNpc || b.EntityId == 0xE0000000) continue;
                var nameId = b.NameId;
                if (nameId != 0)
                    tickMobs.Add(new(b.GameObjectId, nameId, b.Position, b.CurrentHp, b.MaxHp, b.HitboxRadius));
            }
            if (tickScopeDepth > 0) mobsLoaded = true;
            return tickMobs;
        }
    }

    public bool NavigationReady => navigation.NavigationReady;
    public bool PathRunning => navigation.PathRunning;
    public bool NavigationBusy => navigation.NavigationBusy;
    public Vector3? NavigationPoint(Vector3 candidate, bool fly) => navigation.NavigationPoint(candidate, fly);

    public void ReportNavigation(string message)
    {
        var c = Context;
        Svc.Log.Information($"[LuckyStar/{navigation.EngineName}] {message}，位置 {c.Position}，{c.Scope}，骑乘 {c.Mounted}，飞行 {c.Flying}，潜水 {c.Diving}");
    }

    public bool MovementAllowed => navigation.MovementAllowed;
    public bool Move(Vector3 p, bool fly) => navigation.Move(p, fly);
    public Vector3? GroundPoint(Vector3 position) => navigation.GroundPoint(position);
    public bool MoveDirect(Vector3 p, bool fly) => navigation.MoveDirect(p, fly);
    public void StopMovement() => navigation.StopMovement();

    public void SetCombat(bool on)
    {
        try { Rotation.SetCombat(on); }
        finally { if (!on) StopOwnedAttack(); }
    }

    public void Focus(ulong id)
    {
        var current = Svc.Targets.Target;
        var b = current?.GameObjectId == id ? current : Svc.Objects.SearchById(id);
        if (b == null) return;
        focusedTarget = id;
        if (current?.GameObjectId != id) Svc.Targets.Target = b;
        if (b is IBattleChara battle && battle.CurrentHp > 0 && Rotation.Provider != RotationProvider.AE &&
            !Svc.Condition[ConditionFlag.InCombat] && !UIState.Instance()->WeaponState.AutoAttackState.IsAutoAttacking &&
            Svc.Objects.LocalPlayer is { } player && Vector3.Distance(player.Position, b.Position) <= 3 && Environment.TickCount64 >= nextAttack)
        {
            nextAttack = Environment.TickCount64 + 2000;
            if (ActionManager.Instance()->UseAction(ActionType.GeneralAction, 1)) ownsAutoAttack = true;
        }
    }

    public void ClearTarget()
    {
        if (focusedTarget != 0 && Svc.Targets.Target?.GameObjectId == focusedTarget) Svc.Targets.Target = null;
        focusedTarget = 0;
    }

    public void StopOwnedAttack()
    {
        if (!ownsAutoAttack) return;
        ownsAutoAttack = false;
        if (Svc.Objects.LocalPlayer != null && UIState.Instance()->WeaponState.AutoAttackState.IsAutoAttacking)
            ActionManager.Instance()->UseAction(ActionType.GeneralAction, 1);
    }

    public void Mount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, 9);
    public void TakeOff() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, 2);
    public void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23);
}
