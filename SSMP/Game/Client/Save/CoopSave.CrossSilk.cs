using System;
using System.Collections.Generic;
using GlobalEnums;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    internal Func<HeroController, HealthManager, int, float, bool> SilkStrike { private get; set; } = null!;
    private readonly CrossSilk _cross = new();
    private readonly SilkContacts _silkContacts = new();
    private readonly CrossSilkView _silkThread = new();
    private readonly List<RaycastHit2D> _silkHits = [];
    private readonly List<Collider2D> _silkEnemies = [];
    private readonly Dictionary<ushort, CrossSilkView> _seenSilk = [];
    private readonly List<ushort> _endedSilk = [];
    private float _silkHintUntil;
    private bool _answeringSilk;

    private void StopCrossSilk(string reason) {
        if (_cross.Peer == null) return;
        _silkThread.Clear();
        Logger.Info($"[CrossSilk] {(_cross.Joined ? "link" : "offer")} ended: {reason}");
        _cross.Clear();
        _snareRequests = 0;
        _silkContacts.Clear();
        _silkEnemies.Clear();
        _silkHits.Clear();
        _vitalsNext = _vitalsRefresh = 0f;
    }

    private static Vector3 SilkHand(GameObject body) => body.transform.position + Vector3.down * .5f;

    private static bool BlocksSilk(Collider2D c) =>
        IsGroundForThePlayer(c) || c.GetComponentInParent<TransitionPoint>() != null ||
        c.GetComponentInParent<SceneTransitionZoneBase>() != null ||
        c.GetComponentInParent<Gate>() != null || c.GetComponentInParent<TempGate>() != null ||
        c.GetComponentInParent<TimelineGate>() != null;

    private ushort? FindSilkTarget(HeroController hero, float now, bool starting) {
        var nearest = new SilkTarget();
        var start = (Vector2) hero.transform.position;
        foreach (var id in _checkedMembers) {
            if (!_vitals.TryGetValue(id, out var sample) || !_playerData.TryGetValue(id, out var member)) continue;
            var order = member.LastRoomOrder;
            if (!starting && !sample.Silk.IsOffer || sample.BusyWithOther ||
                sample.Read(order, now) is not { Health: > 0 } || !ActionPeer(id, out var body)) continue;
            if (sample.Silk != default && !sample.TakeSilkOffer(order, now)) continue;
            nearest.Consider(id, ((Vector2) body.transform.position - start).sqrMagnitude);
        }
        return nearest.Peer;
    }

    private bool TickCrossSilk(HeroController hero, bool enabled, bool playing, float now) {
        var busy = _cross.Peer != null;
        if (!enabled || _carry.Peer != null || _tether.Mode != TetherMode.Idle ||
            _rescue != null || hero.cState.dead || PlayerData.instance is not { health: > 0 }) {
            StopCrossSilk(enabled ? "player unavailable" : "disabled");
            return busy;
        }
        var input = playing && CoopInput(hero);
        if (busy && _cross.CutPressed(input, CoopHeld(), CoopPressed())) {
            StopCrossSilk("manual");
            return true;
        }
        var before = _cross.Signal;
        var joined = _cross.Joined;
        var peer = _cross.Peer;
        if (peer == null) {
            if (!playing) return false;
            var start = input && CoopHeld() && InputHandler.Instance.inputActions.Attack.WasPressed && !_releaseTetherKey;
            peer = FindSilkTarget(hero, now, start);
            if (peer == null) return false;
            _answeringSilk = _vitals[peer.Value].Silk.IsOffer;
            if (!_answeringSilk) _cross.Offer(peer.Value);
        }
        var id = peer.Value;
        if (!ActionPeer(id, out var partner) || !_vitals.TryGetValue(id, out var sample) || sample.BusyWithOther) {
            StopCrossSilk("player unavailable");
            return true;
        }
        var age = sample.SilkAge(_playerData[id].LastRoomOrder, now);
        if (!_cross.Advance(id, sample.Silk, age)) {
            StopCrossSilk("partner ended or changed");
            return true;
        }
        if (before != _cross.Signal || joined != _cross.Joined) _vitalsNext = _vitalsRefresh = 0f;
        if (!playing || _cross.Suspended) {
            _silkThread.Hide();
            return true;
        }
        var web = _cross.Joined && HasComboWeb(ComboWire.Self, id);
        if (web) _silkThread.Hide();
        else DrawOwnSilk(hero, partner, id, _cross.Joined);
        if (!_cross.Joined) return true;
        if (!joined) _silkHintUntil = now + 1.2f;
        var a = SilkHand(hero.gameObject);
        var b = SilkHand(partner);
        var delta = (Vector2) (b - a);
        if (_cross.Signal.Leader && delta.sqrMagnitude > 0f && float.IsFinite(delta.sqrMagnitude)) {
            var token = Guid.ParseExact(_cross.Signal.Token!, "N");
            var filter = new ContactFilter2D { useTriggers = true };
            filter.SetLayerMask(1 << (int) PhysLayers.ENEMIES);
            Physics2D.OverlapBox((a + b) * .5f, new Vector2(delta.magnitude, .045f),
                Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, filter, _silkEnemies);
            foreach (var c in _silkEnemies) {
                if (c == null || !c.TryGetComponent<HealthManager>(out var enemy) || !enemy.isActiveAndEnabled ||
                    enemy.isDead || enemy.hp <= 0 ||
                    !_silkContacts.Enter(enemy.GetInstanceID(), Time.time, web)) continue;
                var along = Mathf.Clamp01(Vector2.Dot(c.bounds.center - a, delta) / delta.sqrMagnitude);
                var hp = enemy.hp;
                var struck = SilkStrike(hero, enemy, 5, hero.transform.position.x);
                if (!_cross.Joined) return true;
                if (struck) _silkThread.CrossFlash(Vector3.Lerp(a, b, along));
                if (enemy != null && SilkSnareRules.CanBind(hp, enemy.hp, !enemy.isDead, struck))
                    TrySilkCapture(enemy, token, a, b);
            }
            _silkEnemies.Clear();
        }
        _silkContacts.EndFrame();
        return true;
    }

    private static Vector3 SilkOrigin(GameObject actor) {
        var p = SilkHand(actor);
        var clip = actor.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name;
        if (clip is "Run" or "Sprint" or "Sprint Lv2" or "Sprint Lv3") p.y -= .15f;
        return p;
    }

    private void DrawOwnSilk(HeroController hero, GameObject partner, ushort peer, bool joined) {
        var local = SilkOrigin(hero.gameObject);
        var other = SilkOrigin(partner);
        if (_answeringSilk) _silkThread.Draw(other, local, peer, joined);
        else _silkThread.Draw(local, other, peer, joined);
    }

    private bool ShowCrossSilkPrompt(HeroController hero, float now) {
        if (_cross.Peer == null) return false;
        var key = ActionKey(_modSettings.Keybinds.CoopAction);
        if (!_cross.Joined || now < _silkHintUntil)
            _actionHud.Show(hero.gameObject, Lang.Pick($"{key}  Cut silk", $"{key}  断开丝线"));
        else _actionHud.Hide();
        return true;
    }

    private void ClearSeenSilk() {
        foreach (var line in _seenSilk.Values) line.Clear();
        _seenSilk.Clear();
    }

    private SeenSilk SilkAt(ushort id, float now) =>
        _vitals.TryGetValue(id, out var sample) && _playerData.TryGetValue(id, out var member) &&
        sample.RecentSilk(member.LastRoomOrder, now) ? sample.Seen : default;

    private void DrawSeenSilk(bool enabled, float now) {
        _endedSilk.Clear();
        _endedSilk.AddRange(_seenSilk.Keys);
        if (enabled && _checkedMembers.Count > 1) {
            foreach (var id in _checkedMembers) {
                var link = SilkAt(id, now);
                if (id >= link.Peer || !link.Matches(id, SilkAt(link.Peer, now)) ||
                    HasComboWeb(id, link.Peer) ||
                    !ActionPeer(id, out var left) || !ActionPeer(link.Peer, out var right)) continue;
                if (!_seenSilk.TryGetValue(id, out var line)) _seenSilk[id] = line = new CrossSilkView();
                line.Draw(SilkOrigin(left), SilkOrigin(right), link.Peer, true, link.Pair);
                _endedSilk.Remove(id);
            }
        }
        foreach (var id in _endedSilk) {
            _seenSilk[id].Clear();
            _seenSilk.Remove(id);
        }
    }
}
