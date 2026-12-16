using System;
using System.Collections.Generic;
using GlobalEnums;
using SSMP.Networking.Packet.Data;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly TeammateVitalsHud _vitalsHud = new();
    private readonly Dictionary<ushort, VitalsSample> _vitals = [];
    private readonly List<ushort> _vitalsIds = [];
    private readonly List<TeammateVitalsHud.Entry> _vitalsRows = [];
    private ulong _vitalsCheck;
    private ulong _vitalsSequence;
    private float _vitalsNext;
    private float _vitalsRefresh;
    private string? _vitalsScene;
    private TeammateVitals? _lastVitals;
    private float _vitalsCombatUntil;
    private bool _vitalsError;

    internal void NoteVitalsCombat() => _vitalsCombatUntil = Time.time + 5f;

    private void ResetTeammateVitals() {
        if (_vitalsCheck != 0) HurtByCreature -= NoteVitalsCombat;
        _vitalsCheck = 0;
        _vitals.Clear();
        _vitalsRows.Clear();
        _vitalsIds.Clear();
        _lastVitals = null;
        _vitalsScene = null;
        _vitalsCombatUntil = _vitalsNext = _vitalsRefresh = 0f;
        _vitalsHud.Clear();
    }

    private bool HasVitalsSession() {
        if (!_netClient.IsConnected || _sessionSlot <= 0 || _checkKey == 0 || _checkedMembers.Count == 0 ||
            _netClient.UpdateManager.RestoringQuickWorld) return false;
        if (_vitalsCheck != _checkKey) {
            ResetTeammateVitals();
            _vitalsCheck = _checkKey;
            HurtByCreature += NoteVitalsCombat;
        }
        return true;
    }

    private bool SharesVitals(ushort id) => _checkedMembers.Contains(id) && _playerData.ContainsKey(id);

    private void ReceiveTeammateVitals(CoopSaveUpdate update) {
        if (!HasVitalsSession() || !SharesVitals(update.PlayerId)) return;
        var player = _playerData[update.PlayerId];
        if (!_vitals.TryGetValue(player.Id, out var sample)) _vitals[player.Id] = sample = new VitalsSample();
        var now = Time.unscaledTime;
        if (!sample.Receive(_checkKey, player.Room, player.LastRoomOrder, update.Key, update.Scene, update.Sequence,
                update.Amounts, now, update.Part == 1, update.PartnerKey, update.PlayTime,
                TetherSignal.Decode(update.Part, update.ObjectPath, update.FsmName),
                CarrySignal.Decode(update.Part, update.ObjectPath, update.FsmName, update.PartCount),
                update.Part == 0 && update.PartCount == CarrySession.Ready)) return;
        BraceTiming.ReadStance(update, sample);
        if (update.Part == 0) {
            if (update.PartCount == CarrySignal.Declined && player.IsInLocalScene && _carryHero != null &&
                _carry.DeclineDart(player.Id, update.ObjectPath) is > 0 and var cost) _carryHero.AddSilk(cost, true);
            sample.Observed = ObservedTether.Decode(update.FlagValues);
            sample.CarryView = ObservedCarry.Decode(update.FlagValues);
            sample.Seen = SeenSilk.Decode(update.FlagValues);
        }
        if (player.IsInLocalScene) {
            sample.Silk = SilkSignal.Decode(update.Part, update.ObjectPath, update.FsmName);
            if (_cross.Peer != null) sample.TakeSilkOffer(player.LastRoomOrder, now);
        }
        if (BraceImpact.Read(update) is { } hit) ReceiveBraceImpact(player.Id, hit, now);
    }

    private void TickTeammateVitals() {
        try {
            if (!HasVitalsSession()) {
                if (_vitalsCheck != 0) ResetTeammateVitals();
                if (_netClient.IsConnected && UIManager.instance != null &&
                    UIManager.instance.menuState == MainMenuState.SAVE_PROFILES) _vitalsHud.PrepareIcons();
                return;
            }

            if (global::GameManager.SilentInstance is not { IsInSceneTransition: false, playerData: { } data } game ||
                game.profileID != _sessionSlot || !IsInGame()) {
                _vitalsHud.Hide();
                _vitalsScene = null;
                _vitalsCombatUntil = 0f;
                return;
            }

            var now = Time.unscaledTime;
            var scene = SceneUtil.GetCurrentSceneName();
            if (now >= _vitalsNext || scene != _vitalsScene) SendTeammateVitals(data, scene, now);

            _vitalsIds.Clear();
            foreach (var id in _checkedMembers) {
                if (SharesVitals(id)) _vitalsIds.Add(id);
                else _vitals.Remove(id);
            }
            var mode = _modSettings.TeammateVitals;
            if (mode == VitalsMode.Off || HudGlobalHide.IsHidden || game.GameState != GameState.PLAYING ||
                data.isInventoryOpen || UIManager.instance?.uiState != UIState.PLAYING ||
                GameCameras.SilentInstance is not { IsInCinematic: false, IsHudVisible: true, mainCamera: { } camera } ||
                camera == null || UiManager.UiGameObject == null) {
                _vitalsHud.Hide();
                return;
            }

            _vitalsIds.Sort();
            _vitalsRows.Clear();
            var fighting = EncounterDps.Active || Time.time < _vitalsCombatUntil;
            foreach (var id in _vitalsIds) {
                var player = _playerData[id];
                _vitals.TryGetValue(id, out var sample);
                var rescue = TryRescueProgress(id, out var hits, out var needed);
                if (rescue) sample?.Invalidate();
                var value = sample?.Read(player.LastRoomOrder, now);
                if (!TeammateVitals.Show(mode, fighting, rescue, value)) continue;
                _vitalsRows.Add(new TeammateVitalsHud.Entry(id, player.Username, player.IsInLocalScene, value,
                    hits, needed, sample?.AlertUntil ?? 0f));
            }
            _vitalsHud.Show(UiManager.UiGameObject, camera, _vitalsRows, now);
        } catch (Exception error) {
            _vitalsHud.Hide();
            if (_vitalsError) return;
            _vitalsError = true;
            Logger.Warn($"Teammate HUD unavailable: {error.Message}");
        }
    }

    private void SendTeammateVitals(PlayerData data, string scene, float now) {
        _vitalsNext = now + .1f;
        var down = _rescue != null;
        var health = data.CurrentMaxHealth;
        var maxSilk = data.disableSilkAbilities ? 0 : data.CurrentSilkMax;
        var stats = new TeammateVitals(down ? 0 : Mathf.Clamp(data.health, 0, health), health,
            down ? 0 : data.healthBlue, down ? 0 : Mathf.Clamp(data.silk, 0, maxSilk), maxSilk);
        if (!stats.Valid || scene == _vitalsScene && stats == _lastVitals && now < _vitalsRefresh) return;
        var interval = _cross.Peer != null ? CrossSilk.Pulse :
            _carry.Peer != null ? CarrySession.Pulse : _stance == BraceStance.Air ? .10f :
            Bracing ? .25f : VitalsSample.Heartbeat;
        _vitalsRefresh = now + (_tether.Mode != TetherMode.Idle ? TetherSession.Pulse : interval);
        _lastVitals = stats;
        _vitalsScene = scene;
        var serial = ++_vitalsSequence;
        var lift = _outgoingLift;
        _outgoingLift = null;
        foreach (var id in _checkedMembers) {
            if (!SharesVitals(id)) continue;
            var sameRoom = !down && _playerData[id].IsInLocalScene;
            var link = sameRoom ? _tether.For(id) : default;
            var carry = sameRoom ? _carry.For(id) : default;
            var update = new CoopSaveUpdate {
                TargetId = id, Kind = CoopSaveUpdateKind.TeammateVitals, Key = _checkKey,
                Sequence = serial, Scene = scene, Amounts = stats.Pack(),
                Part = link != default ? (ushort) link.Mode : (ushort) carry.Mode,
                PartCount = carry.SharpDart ? CarrySignal.Dart :
                    (ushort) (sameRoom && _carryReady && _carry.Peer == null ? CarrySession.Ready : 0),
                PartnerKey = _aidToken, PlayTime = now,
                ObjectPath = link.Offer ?? carry.Offer ?? "",
                FsmName = link.Request ?? carry.Reply ?? ""
            };
            if (sameRoom && link == default && _tether.Mode != TetherMode.Offer && _tether.Peer is { } partner)
                update.FlagValues = [(int) _tether.Mode, partner, _tether.PairId];
            if (sameRoom && carry == default && (_carry.Linked || _carry.Throwing) && _carry.Peer is { } peer)
                update.FlagValues = [(int) _carry.Mode, peer, _carry.PairId];
            if (sameRoom) {
                if (update.Part == 0 && _declinedDart is { } declined && declined.Peer == id) {
                    update.PartCount = CarrySignal.Declined;
                    update.ObjectPath = declined.Reply;
                }
                if (Bracing) BraceTiming.WriteStance(update, _stance, _braceToken);
                lift?.WriteTo(update);
                if (_cross.Peer == id) {
                    var silk = _cross.Signal;
                    update.Part = silk.IsLive ? SilkSignal.Live : SilkSignal.Offer;
                    update.ObjectPath = silk.Token!;
                    update.FsmName = silk.Echo!;
                } else if (_cross.Peer is { } end) {
                    update.FlagValues = _cross.Joined ? [SilkSignal.Live, end, _cross.Signal.Pair] : [SilkSignal.Offer];
                } else if (update.Part == 0 && update.FlagValues.Count == 0 &&
                    _vitals.TryGetValue(id, out var sample) && sample.HandledSilkOffer) {
                    update.FlagValues = [SilkSignal.Offer];
                }
            }
            Send(update);
        }
        _declinedDart = null;
    }
}
