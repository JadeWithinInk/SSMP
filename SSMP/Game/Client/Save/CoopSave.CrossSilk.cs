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
    private Func<bool>? _paySilk;
    private readonly Dictionary<ushort, CrossSilkView> _seenSilk = [];
    private readonly List<ushort> _endedSilk = [];
    private HeroController? _silkHero;
    private float _silkHintUntil;
    private ushort? _silkInvitation;
    private bool _answeringSilk;

    private void OnSilkDamage() => StopCrossSilk("damage");

    private void StopCrossSilk(string reason) {
        if (_silkInvitation == null && _cross.Peer == null) return;
        _silkInvitation = null;
        _silkThread.Clear();
        if (_cross.Peer == null) return;
        if (_silkHero != null) _silkHero.OnTakenDamage -= OnSilkDamage;
        Logger.Info($"[CrossSilk] {(_cross.Joined ? "link" : "offer")} ended: {reason}");
        _silkHero = null;
        _cross.Clear();
        _snareRequests = 0;
        _silkContacts.Clear();
        _silkEnemies.Clear();
        _silkHits.Clear();
        _vitalsNext = _vitalsRefresh = 0f;
    }

    private static Vector3 SilkHand(GameObject body) => body.transform.position + Vector3.down * .5f;

    private bool SilkPath(GameObject first, GameObject second) {
        var a = (Vector2) SilkHand(first);
        var b = (Vector2) SilkHand(second);
        if (!((b - a).sqrMagnitude <= CrossSilk.Reach * CrossSilk.Reach)) return false;
        Physics2D.Linecast(a, b, new ContactFilter2D().NoFilter(), _silkHits);
        foreach (var hit in _silkHits) {
            var c = hit.collider;
            if (c.gameObject.layer == (int) PhysLayers.ENEMIES ||
                c.transform.IsChildOf(first.transform) || c.transform.IsChildOf(second.transform)) continue;
            if (BlocksSilk(c)) return false;
        }
        return true;
    }

    private static bool BlocksSilk(Collider2D c) =>
        IsGroundForThePlayer(c) || c.GetComponentInParent<TransitionPoint>() != null ||
        c.GetComponentInParent<SceneTransitionZoneBase>() != null ||
        c.GetComponentInParent<Gate>() != null || c.GetComponentInParent<TempGate>() != null ||
        c.GetComponentInParent<TimelineGate>() != null;

    private ushort? SilkTarget(HeroController hero, float now, bool starting) {
        var offers = new CoopTarget();
        var nearby = new CoopTarget();
        var start = SilkHand(hero.gameObject);
        foreach (var id in _checkedMembers) {
            if (!_vitals.TryGetValue(id, out var sample) || !_playerData.TryGetValue(id, out var member)) continue;
            var invited = sample.Silk is { Token: not null, Echo: "" } && sample.RecentSilk(member.LastRoomOrder, now);
            if (!invited && !starting || !ActionPeer(id, out var body) ||
                sample.Read(member.LastRoomOrder, now) is not { Silk: > 0, Health: > 0 }) continue;
            if (!SilkPath(hero.gameObject, body)) continue;
            var delta = SilkHand(body) - start;
            if (invited) offers.Consider(id, delta.x, delta.y, hero.cState.facingRight, CrossSilk.Reach);
            else nearby.Consider(id, delta.x, delta.y, hero.cState.facingRight, CrossSilk.Reach);
        }
        return offers.HasCandidate ? offers.Id : nearby.Id;
    }

    private bool SpendCrossSilk() {
        var before = PlayerData.instance.silk;
        if (_silkHero == null || before < 1) return false;
        _silkHero.TakeSilk(1);
        return PlayerData.instance.silk < before;
    }

    private bool TickCrossSilk(HeroController hero, bool enabled, float now) {
        var busy = _cross.Peer != null;
        if (!enabled || _carry.Peer != null || _tether.Mode != TetherMode.Idle ||
            hero.cState.isMaggoted || hero.cState.isInCutsceneMovement ||
            hero.cState.GetState("isCaptured") || PlayerData.instance is not { disableSilkAbilities: false, IsAnyCursed: false }) {
            StopCrossSilk(enabled ? "unavailable" : "disabled or not playing");
            return busy;
        }
        if (_cross.Peer == null) {
            if (!CoopInput(hero) || hero.cState.isBinding || hero.cState.recoiling || hero.IsStunned) {
                StopCrossSilk("input unavailable");
                return false;
            }
            var actions = InputHandler.Instance.inputActions;
            var start = CoopHeld() && actions.Attack.WasPressed && !actions.Down.IsPressed && !actions.Up.IsPressed &&
                !actions.Cast.IsPressed && _stance != BraceStance.Ground && !_releaseTetherKey;
            var candidate = PlayerData.instance.silk > 0 ? SilkTarget(hero, now, start) : null;
            if (candidate is not { } target || !ActionPeer(target, out var other)) {
                StopCrossSilk("no target");
                return false;
            }
            _silkInvitation = target;
            var offer = _vitals[target];
            _answeringSilk = offer.Silk is { Token: not null, Echo: "" } &&
                offer.RecentSilk(_playerData[target].LastRoomOrder, now);
            DrawOwnSilk(hero, other, target, false);
            if (!start) return false;
            _cross.Offer(target, now);
            _silkHero = hero;
            hero.OnTakenDamage += OnSilkDamage;
            _vitalsRefresh = _vitalsNext = 0f;
            return true;
        }
        if (_cross.CutPressed(CoopInput(hero), CoopHeld(), CoopPressed())) {
            StopCrossSilk("manual");
            return true;
        }
        var id = _cross.Peer.Value;
        if (_silkHero != hero || !ActionPeer(id, out var partner) || !_vitals.TryGetValue(id, out var sample)) {
            StopCrossSilk("player unavailable");
            return true;
        }
        var a = SilkHand(hero.gameObject);
        var b = SilkHand(partner);
        var before = _cross.Signal;
        if (before.Paid && _silkHistory.Spent(Guid.ParseExact(before.Leader ? before.Token! : before.Echo!, "N"), Time.time)) {
            StopCrossSilk("snare complete");
            return true;
        }
        var joined = _cross.Joined;
        var age = sample.SilkAge(_playerData[id].LastRoomOrder, now);
        var clearPath = SilkPath(hero.gameObject, partner);
        if (!_cross.Advance(id, sample.Silk, now, Time.time, _paySilk ??= SpendCrossSilk, clearPath, age)) {
            var distance = ((Vector2) (b - a)).magnitude;
            StopCrossSilk($"{_cross.StopReason}, distance={distance:F2}, sampleAge={age:F3}s");
            return true;
        }
        if (before != _cross.Signal || joined != _cross.Joined) _vitalsNext = _vitalsRefresh = 0f;
        if (_cross.Suspended) {
            _silkThread.Hide();
            return true;
        }
        DrawOwnSilk(hero, partner, id, _cross.Joined);
        if (!_cross.Joined) return true;
        if (!joined) _silkHintUntil = now + 1.2f;
        var delta = (Vector2) (b - a);
        if (_cross.Signal.Leader && delta.sqrMagnitude >= 1f) {
            var token = Guid.ParseExact(_cross.Signal.Token!, "N");
            if (_snareRequests > 0 && now >= _requestStarted + CrossSilk.Lease) _snareRequests = 0;
            if (_silkHistory.Full(token) || _snareRequests >= SilkSnareRules.Limit ||
                _snareRequests > 0 && Time.time >= _requestSweepEnd) return true;
            var filter = new ContactFilter2D { useTriggers = true };
            filter.SetLayerMask(1 << (int) PhysLayers.ENEMIES);
            Physics2D.OverlapBox((a + b) * .5f, new Vector2(delta.magnitude, .045f),
                Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, filter, _silkEnemies);
            foreach (var c in _silkEnemies) {
                if (c == null || !c.TryGetComponent<HealthManager>(out var enemy) || !enemy.isActiveAndEnabled ||
                    enemy.isDead || enemy.hp <= 0 || !_silkContacts.Enter(enemy.GetInstanceID(), Time.time)) continue;
                var along = Mathf.Clamp01(Vector2.Dot(c.bounds.center - a, delta) / delta.sqrMagnitude);
                var hp = enemy.hp;
                var struck = SilkStrike(hero, enemy, 5, hero.transform.position.x);
                if (!_cross.Joined) return true;
                if (struck) _silkThread.CrossFlash(Vector3.Lerp(a, b, along));
                if (enemy != null && SilkSnareRules.CanBind(hp, enemy.hp, !enemy.isDead, struck) &&
                    TrySilkCapture(enemy, token, a, b) &&
                    (_silkHistory.Full(token) || _snareRequests >= SilkSnareRules.Limit)) break;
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
        if (_cross.Peer == null && _silkInvitation == null) return false;
        var key = ActionKey(_modSettings.Keybinds.CoopAction);
        if (_cross.Joined) {
            if (now < _silkHintUntil) _actionHud.Show(hero.gameObject, Lang.Pick($"{key}  Cut silk", $"{key}  断开丝线"));
            else _actionHud.Hide();
            return true;
        }
        if ((_cross.Peer ?? _silkInvitation) is not { } id || !ActionPeer(id, out var target)) return false;
        var attack = ActionKey(InputHandler.Instance.inputActions.Attack);
        _actionHud.Show(target, _cross.Peer == null
            ? Lang.Pick($"{key} + {attack}  Link silk", $"{key} + {attack}  交叉丝线")
            : Lang.Pick($"Waiting for link · {key} to cancel", $"等待连线 · {key} 取消"));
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
                if (id >= link.Peer || _silkHistory.IsSpentPair(link.Pair, Time.time) ||
                    !link.Matches(id, SilkAt(link.Peer, now)) ||
                    !ActionPeer(id, out var left) || !ActionPeer(link.Peer, out var right)) continue;
                if (!SilkPath(left, right)) continue;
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
