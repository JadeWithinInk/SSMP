using System;
using System.Collections.Generic;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    internal Func<ClientPlayerData, bool>? IsFriendlyPlayer { get; set; }

    private readonly RescueGuideHud _rescueGuides = new();
    private readonly RescueWatch _rescueWatch = new();
    private readonly List<ushort> _rescueViewIds = [];
    private CameraController? _watchCamera;
    private Vector2 _watchReturn;
    private bool _frozeWatchCamera;
    private bool _watchPrompt;
    private (string Name, bool Multiple)? _watchLine;
    private bool _viewErrorReported;

    internal bool ShowsRescueGuide(ushort id) => _rescueGuides.Shows(id);

    private bool TryRescueProgress(ushort id, out int hits, out int needed) {
        hits = needed = 0;
        if (!_checkedMembers.Contains(id) || !_waitingMembers.TryGetValue(id, out var waiting) ||
            waiting.KnockedOut || waiting.Scene.Length == 0) return false;
        needed = RescueHits;
        hits = System.Math.Min(waiting.Hits, needed);
        return true;
    }

    private void TickRescueView() {
        TickRebirths();
        try {
            if (_rescue == null && _rescueTargets.Count == 0 || !_netClient.IsConnected ||
                _netClient.UpdateManager.RestoringQuickWorld || !IsInGame() ||
                global::GameManager.SilentInstance is not { IsInSceneTransition: false } game ||
                GameCameras.SilentInstance is not { IsInCinematic: false } cameras ||
                cameras.mainCamera == null || HeroController.SilentInstance == null) {
                ResetRescueView();
                return;
            }

            _rescueViewIds.Clear();
            var room = SceneUtil.GetCurrentSceneName();
            var crawl = CrawlEnabled();
            foreach (var target in _rescueTargets.Values) {
                if (!target.KnockedOut && target.Scene == room && target.Cocoon != null &&
                    _waitingMembers.TryGetValue(target.PlayerId, out var member)) {
                    DrawCocoonCrawl(target.Cocoon, member.Crawl, crawl);
                }
            }
            if (_rescue != null) {
                _rescueGuides.Hide();
                if (_rescue is { Outcome: RescueOutcome.Waiting, ScreenBack: true, Chase: false } pending &&
                    pending.Scene == room && Time.frameCount - pending.HeldFrame <= 2 && cameras.cameraController != null) {
                    var canCrawl = crawl && !pending.KnockedOut && _rescueOwnCocoon != null;
                    var playing = !game.isPaused && !game.playerData.isInventoryOpen &&
                        Application.isFocused && !CoopMessageBox.IsOpen && !UiManager.InternalChatBox.IsOpen &&
                        !_modSettings.Keybinds.CoopLeave.IsPressed && EncounterDps.Paused?.Invoke() != true;
                    UpdateRescueWatch(cameras.cameraController, playing, canCrawl);
                    if (_rescueOwnCocoon != null) {
                        if (canCrawl && playing && _rescueWatch.Target == null) TickCocoonCrawl(pending, cameras.mainCamera);
                        DrawCocoonCrawl(_rescueOwnCocoon, pending.Crawl, canCrawl);
                    }
                } else {
                    StopRescueWatch();
                }
                return;
            }

            StopRescueWatch();
            if (game.isPaused || game.playerData.isInventoryOpen || HudGlobalHide.IsHidden || !cameras.IsHudVisible ||
                UiManager.UiGameObject == null) {
                _rescueGuides.Hide();
                return;
            }
            foreach (var target in _rescueTargets.Values) {
                if (target.Scene == room && target.Cocoon != null && target.Cocoon.activeInHierarchy &&
                    _playerData.TryGetValue(target.PlayerId, out var player) && IsFriendlyPlayer?.Invoke(player) == true) {
                    _rescueViewIds.Add(target.PlayerId);
                }
            }
            _rescueViewIds.Sort();
            _rescueGuides.Begin(cameras.mainCamera, UiManager.UiGameObject);
            foreach (var id in _rescueViewIds) {
                if (!TryRescueProgress(id, out var hits, out var needed)) continue;
                _rescueGuides.Show(id, _playerData[id].Username, hits, needed, cameras.mainCamera,
                    _rescueTargets[id].Cocoon);
            }
            _rescueGuides.End();
        } catch (Exception e) {
            ResetRescueView();
            ReportRescueViewError(e);
        }
    }

    private void UpdateRescueWatch(CameraController camera, bool playing, bool crawl) {
        foreach (var id in _checkedMembers) {
            if (_waitingMembers.ContainsKey(id) || !_playerData.TryGetValue(id, out var member) ||
                !member.IsInLocalScene || IsFriendlyPlayer?.Invoke(member) != true) continue;
            var body = member.PlayerObject;
            if (body != null && body.activeInHierarchy && !PlayerTargetRegistry.IsPlayerDown(body)) {
                _rescueViewIds.Add(id);
            }
        }
        if ((_rescueViewIds.Count == 0 && !crawl) || InputHandler.Instance == null) {
            StopRescueWatch();
            return;
        }

        _rescueViewIds.Sort();
        var actions = InputHandler.Instance.inputActions;
        var step = actions.Right.WasPressed ? 1 : actions.Left.WasPressed ? -1 : 0;
        _rescueWatch.Update(_rescueViewIds, playing, actions.Jump.IsPressed, step);
        _watchPrompt = true;
        if (_rescueWatch.Target is not { } target) {
            ReleaseWatchCamera();
            _watchLine = null;
            _uiManager.MinigamePrompt.Show(!crawl
                ? Lang.Pick("Jump to watch a teammate", "按跳跃键观战队友")
                : _rescueViewIds.Count == 0
                    ? Lang.Pick("Left/right to crawl · Up to hop · Attack to wiggle", "左右蠕动 · 上轻蹦 · 攻击晃动")
                    : Lang.Pick("Left/right to crawl · Up to hop · Attack to wiggle · Jump to watch",
                        "左右蠕动 · 上轻蹦 · 攻击晃动 · 跳跃观战"));
            return;
        }

        var player = _playerData[target];
        var position = player.PlayerObject!.transform.position;
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y)) {
            StopRescueWatch();
            return;
        }
        if (_watchCamera != camera) {
            ReleaseWatchCamera();
            _watchCamera = camera;
            _watchReturn = camera.transform.position;
        }
        if (camera.mode != CameraController.CameraMode.FROZEN) {
            _frozeWatchCamera = true;
            camera.FreezeInPlace(true);
        }
        camera.SnapTo(position.x, position.y);

        var line = (player.Username, _rescueViewIds.Count > 1);
        if (_watchLine == line) return;
        _watchLine = line;
        var name = player.Username.Replace('<', '‹').Replace('>', '›').Replace('\n', ' ').Replace('\r', ' ');
        _uiManager.MinigamePrompt.Show(_rescueViewIds.Count > 1
            ? Lang.Pick($"Watching {name} · Left/right to switch · Jump to return", $"观战 {name} · 左右换人 · 跳跃返回")
            : Lang.Pick($"Watching {name} · Jump to return", $"观战 {name} · 跳跃返回"));
    }

    private void ReleaseWatchCamera() {
        var camera = _watchCamera;
        _watchCamera = null;
        var owned = _frozeWatchCamera;
        _frozeWatchCamera = false;
        if (camera == null || camera.mode != CameraController.CameraMode.FROZEN) return;
        try {
            try {
                if (global::GameManager.SilentInstance is { IsInSceneTransition: false } &&
                    GameCameras.SilentInstance is { IsInCinematic: false }) {
                    camera.SnapTo(_watchReturn.x, _watchReturn.y);
                }
            } finally {
                if (owned) camera.StopFreeze(true);
            }
        } catch (Exception e) {
            ReportRescueViewError(e);
        }
    }

    private void StopRescueWatch() {
        _rescueWatch.Reset();
        ReleaseWatchCamera();
        if (!_watchPrompt) return;
        _watchPrompt = false;
        _watchLine = null;
        try {
            _uiManager.MinigamePrompt.Hide();
        } catch (Exception e) {
            ReportRescueViewError(e);
        }
    }

    private void ResetRescueView() {
        StopRescueWatch();
        _rescueGuides.Hide();
    }

    private void ReportRescueViewError(Exception error) {
        if (_viewErrorReported) return;
        _viewErrorReported = true;
        Logger.Warn($"Rescue view unavailable: {error}");
    }
}
