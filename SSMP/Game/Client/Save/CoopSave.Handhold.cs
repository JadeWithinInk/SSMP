using System.Collections.Generic;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly HandholdSession _handhold = new();
    private readonly TetherSilk _handSilk = new();
    private readonly List<RaycastHit2D> _pairBarriers = [];
    private HeroController? _handHero;
    private (ushort Id, HandholdSignal Offer, float At)? _handTap;
    private GameObject? _handHint;
    private bool _handInvited;
    private bool _handReady;
    private int _handHealth;
    private float _handHintUntil;
    private ushort? _lastHandHint;

    private void ReleaseHands() {
        _handTap = null;
        _handHint = null;
        _handSilk.Clear();
        if (_handHero != null) _handHero.OnTakenDamage -= ReleaseHands;
        _handHero = null;
        if (_handhold.Peer == null) return;
        _handhold.Clear();
        _vitalsNext = _vitalsRefresh = 0f;
        _handHintUntil = 0f;
    }

    private bool HandPeer(HeroController hero, ushort id, float now, out GameObject body, out HandholdSignal signal) {
        signal = default;
        if (!ActionPeer(id, out body) || !_vitals.TryGetValue(id, out var sample)) return false;
        var order = _playerData[id].LastRoomOrder;
        signal = sample.Handhold(order, now);
        if (signal == default && !sample.CanInvite(order, now)) return false;
        var distance = _handhold.Linked ? HandholdSession.BreakDistance : HandholdSession.Reach;
        var start = (Vector2) hero.transform.position;
        var end = (Vector2) body.transform.position;
        if (!((end - start).sqrMagnitude <= distance * distance)) return false;
        return ClearPairLine(hero, end);
    }

    private bool ClearPairLine(HeroController hero, Vector2 end) {
        Physics2D.Linecast(hero.transform.position, end, new ContactFilter2D().NoFilter(), _pairBarriers);
        foreach (var hit in _pairBarriers) {
            if (!hit.collider.transform.IsChildOf(hero.transform) && (IsGroundForThePlayer(hit.collider) ||
                hit.collider.GetComponentInParent<TransitionPoint>() != null)) return false;
        }
        return true;
    }

    private void TickHandhold(HeroController hero, bool enabled, float now) {
        _handHint = null;
        var key = _modSettings.Keybinds.CoopAction;
        var safe = enabled && _tether.Mode == TetherMode.Idle && _tetherTap == null && _tetherHint == null &&
            Time.time >= _vitalsCombatUntil && hero.cState.onGround && !hero.cState.jumping && FreeForPair(hero) &&
            !InputHandler.Instance.inputActions.Jump.WasPressed && !InputHandler.Instance.inputActions.Attack.WasPressed;
        var still = safe && Mathf.Abs(hero.rb2d.linearVelocity.x) < .2f;
        var ready = still && _handhold.Peer == null && !_bracing;
        if (_handReady != ready) {
            _handReady = ready;
            _vitalsRefresh = 0f;
        }
        if (!safe || !_handhold.Linked && !still) {
            _lastHandHint = null;
            ReleaseHands();
            return;
        }
        if (_handhold.Peer is { } peer) {
            var previous = _handhold.Mode;
            if (key.WasPressed || _handHero != hero || _handHealth != PlayerData.instance.health + PlayerData.instance.healthBlue ||
                !HandPeer(hero, peer, now, out var partner, out var signal) || !_handhold.Advance(peer, signal, now)) {
                ReleaseHands();
                return;
            }
            if (_handhold.Mode != previous) {
                _vitalsNext = _vitalsRefresh = 0f;
                if (_handhold.Linked) _handHintUntil = now + 1.5f;
            }
            if (_handhold.Linked) _handSilk.Draw(hero, hero.gameObject, partner, handhold: true);
            _handHint = partner;
            return;
        }

        var controls = InputHandler.Instance.inputActions;
        if (!ready || controls.Down.IsPressed || controls.Up.IsPressed || controls.Cast.IsPressed ||
            controls.Attack.IsPressed || _releaseTetherKey) {
            _handTap = null;
            return;
        }
        var invited = new CoopTarget();
        var nearby = new CoopTarget();
        foreach (var id in _checkedMembers) {
            if (!HandPeer(hero, id, now, out var body, out var offer)) continue;
            var delta = body.transform.position - hero.transform.position;
            if (offer.Mode == HandholdMode.Invite) invited.Consider(id, delta.x, delta.y, hero.cState.facingRight);
            else if (offer == default) nearby.Consider(id, delta.x, delta.y, hero.cState.facingRight);
        }
        var selected = invited.HasCandidate ? invited.Id : nearby.Id;
        if (selected is not { } target || !HandPeer(hero, target, now, out var figure, out var invitation)) {
            _handTap = null;
            _lastHandHint = null;
            return;
        }
        _handHint = figure;
        _handInvited = invitation.Mode == HandholdMode.Invite;
        if (_lastHandHint != target) {
            _lastHandHint = target;
            _handHintUntil = now + 2f;
        }
        if (key.WasPressed) _handTap = (target, invitation, now);
        if (_handTap is not { } tap) return;
        if (now - tap.At > .35f || tap.Id != target || tap.Offer != invitation) {
            _handTap = null;
            return;
        }
        if (key.IsPressed) return;
        _handTap = null;
        if (!(_handInvited ? _handhold.Accept(target, invitation, now) : _handhold.Invite(target, now))) return;
        _handHero = hero;
        _handHealth = PlayerData.instance.health + PlayerData.instance.healthBlue;
        hero.OnTakenDamage += ReleaseHands;
        _vitalsNext = _vitalsRefresh = 0f;
    }

    private bool ShowHandholdPrompt(HeroController hero, bool held) {
        if (_handHint == null) return false;
        var now = Time.unscaledTime;
        if (_handhold.Linked && now >= _handHintUntil) {
            _actionHud.Hide();
            return true;
        }
        if (_handhold.Mode == HandholdMode.Idle && (held || !_handInvited && now >= _handHintUntil)) return false;
        var key = ActionKey(_modSettings.Keybinds.CoopAction);
        var text = _handhold.Mode switch {
            HandholdMode.Invite => Lang.Pick($"Waiting · {key} to cancel", $"等待牵手 · {key} 取消"),
            HandholdMode.Accept or HandholdMode.Confirm => Lang.Pick($"Joining · {key} to cancel", $"确认中 · {key} 取消"),
            HandholdMode.Linked => Lang.Pick($"{key}  Let go", $"{key}  松手"),
            _ when _handInvited => Lang.Pick($"Tap {key} to accept", $"轻按 {key} 接受牵手"),
            _ => Lang.Pick($"Tap {key} to hold hands", $"轻按 {key} 邀请牵手")
        };
        _actionHud.Show(_handhold.Linked ? hero.gameObject : _handHint, text);
        return true;
    }
}
