using System;
using System.Collections;
using System.Reflection;
using GlobalEnums;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using SSMP.Hooks;
using SSMP.Networking.Client;
using SSMP.Networking.Packet.Data;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client;

internal sealed class PauseManager(NetClient netClient, UiManager uiManager) {
    internal const KeyCode RoomPauseKey = KeyCode.F8;

    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Action<global::GameManager, bool> SetVanillaPausedState =
        (Action<global::GameManager, bool>) typeof(global::GameManager).GetMethod("SetPausedState", InstanceMembers)!
            .CreateDelegate(typeof(Action<global::GameManager, bool>));

    public static bool IsMultiplayerPauseMenuOpen => UIManager.instance != null &&
                                                      UIManager.instance.uiState == UIState.PAUSED;

    private readonly object _roomInputBlocker = new();
    private Hook? _togglePauseHook;
    private Hook? _inventoryHook;
    private Hook? _pausedStateHook;
    private Hook? _timeScaleHook;
    private ILHook? _sessionTimerHook;
    private Hook? _heroUpdateHook;
    private Hook? _transitionHook;
    private Hook? _dieFromHazardHook;
    private TimeManager.TimeControlInstance? _roomTime;
    private static TimeManager.TimeControlInstance? _quickTime;
    private RoomPauseState _roomPause;
    private bool _changingInventory;
    private bool _keepTimeRunning;

    public void RegisterHooks() {
        _togglePauseHook = new Hook(
            typeof(UIManager).GetMethod("TogglePauseGame", InstanceMembers)!, TogglePauseGame
        );
        _inventoryHook = new Hook(
            typeof(global::GameManager).GetMethod("SetIsInventoryOpen", InstanceMembers)!, SetInventoryOpen
        );
        _pausedStateHook = new Hook(
            typeof(global::GameManager).GetMethod("SetPausedState", InstanceMembers)!, SetPausedState
        );
        _timeScaleHook = new Hook(
            typeof(global::GameManager).GetMethod("SetTimeScale", InstanceMembers, null, [typeof(float)], null)!,
            SetGameTimeScale
        );
        _sessionTimerHook = GamePatcher.TryCreateILHook(typeof(global::GameManager), "Update", PauseSessionTimer);
        _heroUpdateHook = new Hook(
            typeof(HeroController).GetMethod("Update", InstanceMembers)!, HeroUpdate
        );
        _transitionHook = new Hook(
            typeof(TransitionPoint).GetMethod("OnTriggerEnter2D", InstanceMembers)!, EnterTransition
        );
        _dieFromHazardHook = new Hook(
            typeof(HeroController).GetMethod("DieFromHazard", InstanceMembers)!, DieFromHazard
        );

        EventHooks.HeroControllerDie += HeroDied;
        MonoBehaviourUtil.Instance.OnUpdateEvent += Update;

        if (HasLocalPauseMenu && TimeManager.TimeScale <= 0f) {
            TimeManager.TimeScale = 1f;
        }
    }

    public void DeregisterHooks() {
        MonoBehaviourUtil.Instance.OnUpdateEvent -= Update;
        EventHooks.HeroControllerDie -= HeroDied;

        _togglePauseHook?.Dispose();
        _togglePauseHook = null;
        _inventoryHook?.Dispose();
        _inventoryHook = null;
        _pausedStateHook?.Dispose();
        _pausedStateHook = null;
        _timeScaleHook?.Dispose();
        _timeScaleHook = null;
        _sessionTimerHook?.Dispose();
        _sessionTimerHook = null;
        _heroUpdateHook?.Dispose();
        _heroUpdateHook = null;
        _transitionHook?.Dispose();
        _transitionHook = null;
        _dieFromHazardHook?.Dispose();
        _dieFromHazardHook = null;
        _roomTime?.Release();
        _roomTime = null;
        _roomPause = default;
        uiManager.SetRoomPauseVisible(false);

        if (HasLocalPauseMenu) {
            TimeManager.TimeScale = 0f;
        }
    }

    private static bool HasLocalPauseMenu => IsMultiplayerPauseMenuOpen ||
                                            global::GameManager.SilentInstance?.playerData is { isInventoryOpen: true };

    internal void OnRoomPauseUpdate(RoomPauseUpdate update) => _roomPause = _roomPause.Accept(update.State);

    internal bool EncounterPaused => IsRoomPaused || _quickTime != null;

    private bool IsRoomPaused => _roomPause.IsPaused && netClient.IsConnected;

    private void PauseSessionTimer(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.AfterLabel,
            i => i.MatchLdarg(0),
            i => i.MatchLdarg(0),
            i => i.MatchLdflda(typeof(global::GameManager), "sessionPlayTimer"),
            i => i.MatchCall<global::GameManager>(nameof(global::GameManager.IncreaseGameTimer)));
        var afterTimer = cursor.Instrs[cursor.Index + 4];
        cursor.EmitDelegate(() => IsRoomPaused);
        cursor.Emit(OpCodes.Brtrue, afterTimer);
    }

    private void Update() {
        var game = global::GameManager.UnsafeInstance;
        var hero = HeroController.UnsafeInstance;
        var restoring = netClient.UpdateManager.RestoringQuickWorld;
        var connected = netClient.IsConnected;
        var playing = connected && !restoring && game != null && hero != null &&
                      game.GameState is GameState.PLAYING or GameState.PAUSED && !game.IsInSceneTransition &&
                      !game.RespawningHero && !hero.cState.dead && !hero.cState.hazardDeath &&
                      !hero.cState.hazardRespawning;

        if (playing && _roomPause.IsPaused) {
            _roomTime ??= TimeManager.CreateTimeControl(0f, TimeManager.TimeControlInstance.Type.MinValue);
        } else if (_roomTime != null) {
            _roomTime.Release();
            _roomTime = null;
        }

        if (Time.timeScale > 0f && (_quickTime ?? _roomTime) is { } hold) {
            hold.TimeScale = 0f;
        }

        uiManager.SetRoomPauseVisible(IsRoomPaused);
        if (connected && !UiManager.EnteringCommand && (playing || _roomPause.IsPaused) && Input.GetKeyDown(RoomPauseKey)) {
            netClient.UpdateManager.RequestRoomPause(_roomPause.Revision);
        }
    }

    private void SetInventoryOpen(Action<global::GameManager, bool> orig, global::GameManager self, bool open) {
        var wasChangingInventory = _changingInventory;
        _changingInventory = true;
        try {
            orig(self, open);
        } finally {
            _changingInventory = wasChangingInventory;
        }
    }

    private void SetPausedState(Action<global::GameManager, bool> orig, global::GameManager self, bool paused) {
        var wasKeepingTimeRunning = _keepTimeRunning;
        _keepTimeRunning = netClient.IsConnected && (_changingInventory || IsMultiplayerPauseMenuOpen ||
                                                     self.GameState == GameState.PAUSED);
        try {
            orig(self, paused);
        } finally {
            _keepTimeRunning = wasKeepingTimeRunning;
        }
    }

    private void SetGameTimeScale(Action<global::GameManager, float> orig, global::GameManager self, float timeScale) {
        if (!_keepTimeRunning) orig(self, timeScale);
    }

    private static void TogglePauseGame(Action<UIManager> orig, UIManager self) {
        if (_quickTime == null) orig(self);
    }

    private void HeroUpdate(Action<HeroController> orig, HeroController self) {
        if (_roomTime == null) {
            orig(self);
            return;
        }

        self.AddInputBlocker(_roomInputBlocker);
        try {
            orig(self);
        } finally {
            self.RemoveInputBlocker(_roomInputBlocker);
        }
    }

    private static void HeroDied(bool nonLethal, bool frostDeath) {
        ImmediateUnpauseIfPaused();
    }

    private static IEnumerator DieFromHazard(
        Func<HeroController, HazardType, float, IEnumerator> orig, HeroController self, HazardType hazardType, float angle
    ) {
        ImmediateUnpauseIfPaused();
        return orig(self, hazardType, angle);
    }

    private static void EnterTransition(Action<TransitionPoint, Collider2D> orig, TransitionPoint self, Collider2D obj) {
        if (!self.isADoor) {
            ImmediateUnpauseIfPaused();
        }

        orig(self, obj);
    }

    internal static void ImmediateUnpauseIfPaused() {
        if (!IsMultiplayerPauseMenuOpen) return;

        var game = global::GameManager.instance;
        game.inputHandler.PreventPause();
        game.isPaused = false;
        game.ui.SetState(UIState.PLAYING);
        SetVanillaPausedState(game, false);
        game.SetState(GameState.PLAYING);

        if (HeroController.instance != null) {
            HeroController.instance.UnPause();
        }

        MenuButtonList.ClearAllLastSelected();
        game.inputHandler.AllowPause();
    }

    internal static void HoldQuickTime() {
        _quickTime ??= TimeManager.CreateTimeControl(0f, TimeManager.TimeControlInstance.Type.MinValue);
    }

    internal static void ReleaseQuickTime() {
        _quickTime?.Release();
        _quickTime = null;
    }
}
