using System;
using System.Collections.Generic;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly RescueWatch _rescueWatch = new();
    private readonly List<ushort> _rescueViewIds = [];
    private CameraController? _watchCamera;
    private Transform? _watchVignette;
    private Transform? _watchVignetteParent;
    private Vector2 _watchReturn;
    private bool _frozeWatchCamera;
    private bool _viewErrorReported;

    private bool TryRescueProgress(ushort id, out int hits, out int needed) {
        hits = needed = 0;
        if (!_checkedMembers.Contains(id) || !_waitingMembers.TryGetValue(id, out var waiting) ||
            waiting.KnockedOut || waiting.Scene.Length == 0) return false;
        needed = waiting.Tally.Needed;
        hits = System.Math.Min(waiting.Tally.Hits, needed);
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
                StopRescueWatch();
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
            if (_rescue is { Outcome: RescueOutcome.Waiting, ScreenBack: true, Chase: false } pending &&
                pending.Scene == room && Time.frameCount - pending.HeldFrame <= 2 && cameras.cameraController != null) {
                var canCrawl = crawl && !pending.KnockedOut && _rescueOwnCocoon != null;
                var playing = !game.isPaused && !game.playerData.isInventoryOpen &&
                    Application.isFocused && !CoopMessageBox.IsOpen && !UiManager.EnteringCommand &&
                    !_modSettings.Keybinds.CoopLeave.IsPressed && EncounterDps.Paused?.Invoke() != true;
                UpdateRescueWatch(cameras.cameraController, playing, canCrawl);
                if (_rescueOwnCocoon != null) {
                    if (canCrawl && playing && _rescueWatch.Target == null) TickCocoonCrawl(pending, cameras.mainCamera);
                    DrawCocoonCrawl(_rescueOwnCocoon, pending.Crawl, canCrawl);
                }
            } else {
                StopRescueWatch();
            }
        } catch (Exception e) {
            StopRescueWatch();
            ReportRescueViewError(e);
        }
    }

    private void UpdateRescueWatch(CameraController camera, bool playing, bool crawl) {
        foreach (var id in _checkedMembers) {
            if (_waitingMembers.ContainsKey(id) || !_playerData.TryGetValue(id, out var member) ||
                !member.IsInLocalScene) continue;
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
        if (_rescueWatch.Target is not { } target) {
            ReleaseWatchCamera();
            return;
        }

        var position = _playerData[target].PlayerObject!.transform.position;
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y)) {
            StopRescueWatch();
            return;
        }
        var hero = HeroController.SilentInstance.transform;
        if (_watchCamera != camera) {
            ReleaseWatchCamera();
            _watchCamera = camera;
            _watchReturn = camera.transform.position;
            foreach (var fsm in hero.GetComponentsInChildren<PlayMakerFSM>(true)) {
                if (fsm.FsmName != DarknessFsmName || fsm.transform == hero) continue;
                _watchVignette = fsm.transform;
                _watchVignetteParent = _watchVignette.parent;
                break;
            }
        }
        if (camera.mode != CameraController.CameraMode.FROZEN) {
            _frozeWatchCamera = true;
            camera.FreezeInPlace(true);
        }
        camera.SnapTo(position.x, position.y);
        if (_watchVignette != null && _watchVignetteParent != null &&
            _watchVignette.parent == _watchVignetteParent) {
            var delta = (Vector2) position - (Vector2) hero.position;
            var offset = _watchVignetteParent.InverseTransformVector(delta);
            var local = _watchVignette.localPosition;
            var at = _rescueWatch.FollowVignette(new(local.x, local.y, local.z), new(offset.x, offset.y));
            _watchVignette.localPosition = new Vector3(at.X, at.Y, at.Z);
        }
    }

    private void ReleaseWatchCamera() {
        var vignette = _watchVignette;
        var parent = _watchVignetteParent;
        _watchVignette = null;
        _watchVignetteParent = null;
        if (_rescueWatch.ReleaseVignette() is { } home && vignette != null && parent != null &&
            vignette.parent == parent) {
            vignette.localPosition = new Vector3(home.X, home.Y, home.Z);
        }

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
    }

    private void ReportRescueViewError(Exception error) {
        if (_viewErrorReported) return;
        _viewErrorReported = true;
        Logger.Warn($"Rescue view unavailable: {error}");
    }
}
