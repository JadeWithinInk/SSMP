using System;
using System.Linq;
using GlobalEnums;
using Newtonsoft.Json;
using SSMP.Util;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private sealed record RematchOrigin(string Json, string SlotKey, CoopSaveMarker Marker, QuickMember? SavedPosition,
        string? SavedScene, bool TriedBossSave);

    private RematchOrigin? _rematchOrigin;
    private volatile int _rematchProtectedSlot;
    private bool _rematchSaveGuards;
    private bool _rematchAtOrigin;
    private bool _rematchLeaving;

    internal bool RematchProtected => _rematchProtectedSlot > 0;

    private bool RematchCanGather => _rescue == null && !_waitingMembers.Keys.Any(_checkedMembers.Contains) &&
        HeroController.UnsafeInstance is { cState.dead: false, cState.hazardDeath: false, cState.hazardRespawning: false } &&
        !IsInBossFight() && !_held;

    private bool CanPlayRematch => _rematchSaveGuards && RematchSideEffectsGuarded && !_rematchLeaving &&
        ResetGameTimer != null && _slotEntranceHook != null && _timePassesHook != null &&
        _takeDamageHook != null && _specialDamageHook != null && Platform.Current is DesktopPlatform &&
        !SteelPending && _steelProtectedSlot == 0 && _sessionSlot > 0 &&
        global::GameManager.UnsafeInstance is { } gm && gm.profileID == _sessionSlot &&
        gm.playerData is { permadeathMode: PermadeathModes.Off };

    private void CaptureRematch(string scene) {
        if (!CanPlayRematch || RematchProtected || !_netClient.IsConnected || _quick != null || _quickRuntime != null ||
            _quickRequest != null || _quickReturn != null || _quickArrivalScene != null || _deathReturn != null ||
            _startingAnchor != null || _copyStarted != null || _joinButton != null || _checkingLegacySave ||
            HasPendingNativeSave(_sessionSlot) || _clearingUnifiedSlots.Contains(_sessionSlot) ||
            GiftPeers.Any(peer => peer.Pending) || _hostSaveSends.Count != 0 || _hostSaveRequests.Count != 0 ||
            _worldStateSends.Count != 0 || GetCurrentMarker() is not { BossScene: null } marker || _heldStep != null ||
            HeroController.UnsafeInstance is not { cState.onGround: true, cState.hazardRespawning: false } ||
            PlayerData.instance is not { atBench: false, IsAct3IntroQueued: false, isInventoryOpen: false }) {
            throw new InvalidOperationException(Lang.Pick("Wait for a safe moment in a normal co-op save.",
                "请在普通联机档中站稳，等存档和同步完成后再试。"));
        }

        try {
            FreezeQuickMember(scene);
            var json = CaptureQuickMember(scene, out _, forRematch: true);
            var restore = ReadRematchOrigin(json);
            if (IsGameSaving() || HasPendingNativeSave(_sessionSlot) || !CanCommitQuickSave(scene)) {
                throw new InvalidOperationException(Lang.Pick("The save changed. Try again.", "存档状态已变化，请重试。"));
            }
            var key = GetSlotKey(_sessionSlot);
            _rematchOrigin = new RematchOrigin(json, key, marker, _savedPosition, _quickSavedScene, _triedBossQuickSave);
            GetMarkers().Slots[key] = restore.Member.Marker!;
            _rematchAtOrigin = true;
            _rematchProtectedSlot = _sessionSlot;
        } catch {
            _quickFrozenScene = null;
            UnholdQuickRuntime();
            throw;
        }
    }

    private QuickRestore ReadRematchOrigin(string json) {
        var member = JsonConvert.DeserializeObject<QuickMember>(json);
        if (member == null || !ValidAnchor(member) || member.Player != LocalKey || member.Slot != _sessionSlot ||
            global::GameManager.UnsafeInstance?.profileID != member.Slot) {
            throw new InvalidOperationException("The rematch origin no longer matches the current player or save.");
        }
        var data = ReadGameData(member.Game!);
        if (data?.sceneData == null || data.playerData is not { health: > 0, permadeathMode: PermadeathModes.Off }) {
            throw new InvalidOperationException("The rematch origin does not contain a playable adventure.");
        }
        RestoreAnchorFields(data.playerData, member);
        return new QuickRestore(member, data, null, member.Scene, false) { Rematch = true };
    }

    private void StartRematchRuntime() {
        if (!CanPlayRematch || !_rematchAtOrigin || _rematchProtectedSlot != _sessionSlot ||
            _rematchOrigin == null || _quickRuntime is { Committed: true }) {
            throw new InvalidOperationException("The rematch cannot start without a protected adventure.");
        }
        _rematchAtOrigin = false;
        BeginRematchRescue();
        ReleaseQuickRuntime();
    }

    private void RestoreRematch(Action<bool> done) {
        if (_rematchLeaving || _rematchOrigin is not { } origin || _rematchProtectedSlot != _sessionSlot ||
            _quickRuntime is { Committed: true }) {
            done(false);
            return;
        }
        if (_rematchAtOrigin) {
            done(true);
            return;
        }
        try {
            _netClient.UpdateManager.RestoringQuickWorld = true;
            PauseManager.ImmediateUnpauseIfPaused();
            PrepareRematchRescueReturn();
            _quickRuntime = ReadRematchOrigin(origin.Json);
            CommitQuickRestore(ok => {
                if (!ReferenceEquals(origin, _rematchOrigin) || _rematchLeaving) return;
                _rematchAtOrigin = ok;
                done(ok);
            });
        } catch (Exception e) {
            Logger.Error($"Failed to restore the adventure after a rematch: {e}");
            done(false);
        }
    }

    private void DiscardRematch() {
        if (_rematchOrigin is not { } origin || _rematchLeaving) return;
        if (!_rematchAtOrigin || _sessionSlot != _rematchProtectedSlot || QuickSlot != _sessionSlot) {
            FailRematchRestore();
            return;
        }
        _savedPosition = origin.SavedPosition;
        _quickSavedScene = origin.SavedScene;
        _triedBossQuickSave = origin.TriedBossSave;
        ReleaseRematchProtection(origin);
    }

    private void FailRematchRestore() {
        if (_rematchLeaving || !RematchProtected) return;
        _rematchLeaving = true;
        ReleaseQuickRuntime();
        Logger.Error("Could not restore the adventure. Returning to the title without saving the rematch.");
        _uiManager.LeaveTheGame();
        _uiManager.ReturnToMainMenuFromGame(false);
    }

    private void ResetRematchProtection() {
        if (_rematchOrigin is { } origin) ReleaseRematchProtection(origin);
    }

    private void ReleaseRematchProtection(RematchOrigin origin) {
        GetMarkers().Slots[origin.SlotKey] = origin.Marker;
        EndRematchRescue();
        ReleaseQuickRuntime();
        _rematchOrigin = null;
        _rematchAtOrigin = false;
        _rematchLeaving = false;
        _rematchProtectedSlot = 0;
    }
}
