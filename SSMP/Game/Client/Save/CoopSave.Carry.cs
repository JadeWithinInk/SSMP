using System;
using System.Collections.Generic;
using HutongGames.PlayMaker.Actions;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly CarrySession _carry = new();
    private readonly CarryView _carryView = new();
    private Vector2 _carryVelocity;
    private float _carryLag;
    private float _lastRideAt;
    private readonly List<RaycastHit2D> _pairBarriers = [];
    private HeroController? _carryHero;
    private (ushort Id, float At)? _carryTap;
    private GameObject? _carryHint;
    private float _grabbableAfter;
    private bool _carryReady;
    private int _carryHealth;
    private float _carryHintUntil;
    private ushort? _lastCarryHint;
    private (ushort Peer, string Reply)? _declinedDart;

    private void ReleaseCarry() => EndCarry(false);

    private void EndCarry(bool lower, int launch = 0) {
        _carryTap = null;
        _carryHint = null;
        var active = _carryHero != null || _carry.Peer != null;
        if (_carryHero != null) {
            _carryHero.OnTakenDamage -= ReleaseCarry;
            _carryHero.RemoveInputBlocker(_carry);
            StopCarryVelocity(_carryHero);
        }
        _carryLag = 0f;
        _carryVelocity = default;
        if (launch != 0) {
            if (!_carryView.Tossing) _carryView.Launch(launch);
        } else if (lower && _carry.Linked) {
            _carryView.Lower();
        } else {
            _carryView.Clear();
        }
        _carryHero = null;
        if (!active) return;
        if (_carry.Mode == CarryMode.Riding) {
            _grabbableAfter = Time.unscaledTime + CarrySession.Lease;
            if (_carry.Signal.SharpDart && _carry.Peer is { } carrier)
                _declinedDart = (carrier, _carry.Signal.Reply!);
        }
        _carry.Clear();
        _vitalsNext = _vitalsRefresh = 0f;
        _carryHintUntil = 0f;
    }

    private bool CarryPeer(HeroController hero, ushort id, float now, out GameObject body, out CarrySignal signal) {
        signal = default;
        if (!ActionPeer(id, out body) || !_vitals.TryGetValue(id, out var sample)) return false;
        var order = _playerData[id].LastRoomOrder;
        signal = sample.Carry(order, now);
        if (signal == default && !sample.CanBeGrabbed(order, now)) return false;
        var pickedUp = _carry.Linked || _carry.Mode == CarryMode.Grab && signal.Mode == CarryMode.Riding;
        var distance = pickedUp ? CarrySession.BreakDistance : CarrySession.Reach;
        var start = (Vector2) hero.transform.position;
        var end = (Vector2) body.transform.position;
        if (!((end - start).sqrMagnitude <= distance * distance)) return false;
        return pickedUp || ClearPairLine(hero, end);
    }

    private bool ClearPairLine(HeroController hero, Vector2 end) {
        Physics2D.Linecast(hero.transform.position, end, new ContactFilter2D().NoFilter(), _pairBarriers);
        foreach (var hit in _pairBarriers) {
            if (!hit.collider.transform.IsChildOf(hero.transform) && (IsGroundForThePlayer(hit.collider) ||
                hit.collider.GetComponentInParent<TransitionPoint>() != null)) return false;
        }
        return true;
    }

    private bool CanKeepCarrying(HeroController hero) {
        var rider = _carry.Mode == CarryMode.Riding;
        if (rider) hero.RemoveInputBlocker(_carry);
        try {
            return FreeForPair(hero, running: true) && Time.time >= _vitalsCombatUntil &&
                !InputHandler.Instance.inputActions.Attack.WasPressed;
        } finally {
            if (rider) hero.AddInputBlocker(_carry);
        }
    }

    private void StopCarryVelocity(HeroController hero) {
        if (_carryVelocity != default && hero.rb2d != null && !hero.cState.recoiling && !hero.cState.recoilFrozen &&
            !hero.controlReqlinquished && !IsHeroTakenByGame(hero) &&
            (hero.rb2d.linearVelocity - _carryVelocity).sqrMagnitude < .25f)
            hero.rb2d.linearVelocity = Vector2.zero;
        _carryVelocity = default;
    }

    private bool EscapePressed() => CoopPressed() || InputHandler.Instance.inputActions.Jump.WasPressed;

    private bool AwaitingCatch(ushort id, float now) =>
        _vitals.TryGetValue(id, out var sample) && _playerData.TryGetValue(id, out var player) &&
        _carry.AwaitingCatch(id, sample.TetherAtStep(player.LastRoomOrder, now, TetherStepTolerance), now);

    private void StepCarry(HeroController hero) {
        try {
            if (!InActionSession || _actionCheck != _checkKey || _actionRoom != ClientManager.RoomsEntered ||
                !PlayingActions(hero) || !CanKeepCarrying(hero) ||
                ActionSettings() is not { CoopActions: true, CoopHandhold: true } ||
                _carry.Peer is not { } id || Time.unscaledTime - _lastRideAt >= CarrySession.Lease ||
                !ActionPeer(id, out var carrier)) {
                ReleaseCarry();
                return;
            }

            if (EscapePressed()) {
                EndCarry(true);
                return;
            }
            if (AwaitingCatch(id, Time.unscaledTime)) return;
            var body = hero.rb2d;
            var delta = (Vector2) carrier.transform.position - body.position;
            _carryLag = delta.sqrMagnitude > 2.25f ? _carryLag + Time.fixedDeltaTime : 0f;
            if (_carryLag > .35f || !(delta.sqrMagnitude <= CarrySession.BreakDistance * CarrySession.BreakDistance)) {
                ReleaseCarry();
                return;
            }
            var step = Vector2.ClampMagnitude(delta, Mathf.Min(.55f, 32f * Time.fixedDeltaTime));
            _carryVelocity = step / Time.fixedDeltaTime;
            body.MovePosition(body.position + step);
        } catch (Exception error) {
            ReleaseCarry();
            Logger.Warn($"Carry interrupted: {error.Message}");
        }
    }

    private void BeginCarry(HeroController hero) {
        _carryTap = null;
        _carryReady = false;
        _carryHero = hero;
        _carryHealth = PlayerData.instance.health + PlayerData.instance.healthBlue;
        hero.OnTakenDamage += ReleaseCarry;
        _vitalsNext = _vitalsRefresh = 0f;
    }

    private void BeginRide(HeroController hero, GameObject carrier, float now, bool fromPull = false) {
        BeginCarry(hero);
        hero.ResetInputQueues();
        hero.AddInputBlocker(_carry);
        _lastRideAt = now;
        _carryHintUntil = now + 2f;
        _carryHint = carrier;
        if (fromPull) _carryView.CatchFromTether(carrier, hero.gameObject);
        else _carryView.Show(carrier, hero.gameObject);
    }

    private int SpendThrowSilk() {
        var data = PlayerData.instance;
        if (_carryHero == null || data.disableSilkAbilities || data.IsAnyCursed || _carryHero.cState.isMaggoted) return 0;
        var cost = data.SilkSkillCost;
        var before = data.silk;
        if (cost <= 0 || before < cost) return 0;
        _carryHero.TakeSilk(cost, SilkSpool.SilkTakeSource.ActiveUse);
        return before - data.silk;
    }

    private static TakeSilk? DartPayment(HeroController hero) {
        var skill = hero.silkSpecialFSM;
        if (skill == null || !skill.isActiveAndEnabled ||
            skill.GetStateOrNull("Silk Charge Begin") is not { } begin ||
            skill.GetStateOrNull("Silk Charge Start") == null || skill.GetStateOrNull("Silk Charge") == null) return null;
        TakeSilk? payment = null;
        foreach (var action in begin.Actions) {
            if (!action.Enabled || action is not TakeSilk take) continue;
            if (payment != null) return null;
            payment = take;
        }
        return payment;
    }

    private static bool CastThrownDart(HeroController hero) {
        if (DartPayment(hero) is not { } payment || hero.silkSpecialFSM.ActiveStateName != "Idle" ||
            !hero.CanDoSpecial() || hero.cState.isMaggoted || hero.cState.wallSliding || hero.cState.wallScrambling ||
            PlayerData.instance is not { disableSilkAbilities: false, IsAnyCursed: false } ||
            hero.silkSpecialFSM.FsmVariables.FindFsmFloat("Silk Charge Cooldown") is { } cooldown && cooldown.Value > Time.time)
            return false;
        payment.Enabled = false;
        try {
            hero.silkSpecialFSM.SendEvent("SILK CHARGE");
            return hero.cState.GetState("isUsingSilkSkill");
        } finally {
            payment.Enabled = true;
        }
    }

    private void LaunchPassenger(HeroController hero, ushort carrier, CarrySignal signal, float now) {
        var direction = signal.Direction;
        EndCarry(false, direction);
        _grabbableAfter = now + CarrySession.Lease;
        if (direction > 0) hero.FaceRight();
        else hero.FaceLeft();
        ShowRescueBurst(hero.transform.position + Vector3.down * .55f);
        if (signal.SharpDart) {
            if (CastThrownDart(hero)) return;
            _declinedDart = (carrier, signal.Reply!);
        }
        var speed = 18f * direction;
        hero.rb2d.linearVelocity = new Vector2(speed, 15.5f);
        hero.AddExtraAirMoveVelocity(new HeroController.DecayingVelocity {
            Velocity = new Vector2(speed, 0f),
            Decay = 4f,
            SkipBehaviour = HeroController.DecayingVelocity.SkipBehaviours.WhileMovingBackward,
            CancelOnTurn = true
        });
    }

    private void TickCarry(HeroController hero, bool enabled, float now) {
        _carryHint = null;
        if (_carry.Throwing) {
            if (!enabled || _carryHero != hero || _carry.Peer is not { } thrown ||
                !ActionPeer(thrown, out _) || !_vitals.TryGetValue(thrown, out var status)) {
                ReleaseCarry();
                return;
            }
            if (hero.cState.attacking || hero.cState.recoiling || !_carryView.Finish()) _carryView.Clear();
            var order = _playerData[thrown].LastRoomOrder;
            if (!_carry.Advance(thrown, status.Carry(order, now), now)) {
                if (_carryView.Tossing && status.ReleasedCarry(order, now)) EndCarry(false, _carry.Signal.Direction);
                else ReleaseCarry();
            }
            return;
        }
        if (_carryView.Lowering) {
            if (enabled && _tether.Mode == TetherMode.Idle && !Bracing && !hero.cState.recoiling &&
                !hero.cState.attacking && _carryView.Finish()) return;
            _carryView.Clear();
        }
        var safe = enabled && _lyingBodyHook != null && _tether.Mode == TetherMode.Idle && CanKeepCarrying(hero);
        var ready = safe && _carry.Peer == null && !Bracing &&
            hero.cState.onGround && !hero.cState.jumping && !hero.cState.dashing && !hero.cState.mantling &&
            !InputHandler.Instance.inputActions.Jump.WasPressed;
        var grabbable = ready && now >= _grabbableAfter;
        if (_carryReady != grabbable) {
            _carryReady = grabbable;
            _vitalsNext = _vitalsRefresh = 0f;
        }
        if (!safe || _carry.Peer == null && !ready) {
            _lastCarryHint = null;
            ReleaseCarry();
            return;
        }
        if (_carry.Peer is { } peer) {
            TickCarryPair(hero, peer, now);
            return;
        }

        var controls = InputHandler.Instance.inputActions;
        var grabs = new CoopTarget();
        var nearby = new CoopTarget();
        foreach (var id in _checkedMembers) {
            if (!_vitals.TryGetValue(id, out var sample) || !_playerData.TryGetValue(id, out var player)) continue;
            var grab = sample.NewGrab(sample.Carry(player.LastRoomOrder, now));
            if (!CarryPeer(hero, id, now, out var body, out var signal)) continue;
            var delta = body.transform.position - hero.transform.position;
            if (grab && grabbable) grabs.Consider(id, delta.x, delta.y, hero.cState.facingRight);
            else if (signal == default) nearby.Consider(id, delta.x, delta.y, hero.cState.facingRight);
        }
        if (grabs.Id is { } carrier && !EscapePressed() && !controls.Attack.IsPressed && !controls.Cast.IsPressed &&
            CarryPeer(hero, carrier, now, out var partner, out var request) &&
            _carry.Ride(carrier, request, now, DartPayment(hero) != null)) {
            BeginRide(hero, partner, now);
            return;
        }
        if (controls.Down.IsPressed || controls.Up.IsPressed || controls.Cast.IsPressed || controls.Attack.IsPressed ||
            _releaseTetherKey || nearby.Id is not { } target || !ActionPeer(target, out var figure)) {
            _carryTap = null;
            _lastCarryHint = null;
            return;
        }
        _carryHint = figure;
        if (_lastCarryHint != target) {
            _lastCarryHint = target;
            _carryHintUntil = now + 2f;
        }
        if (CoopPressed()) _carryTap = (target, now);
        if (_carryTap is not { } tap) return;
        if (now - tap.At > .35f || tap.Id != target) {
            _carryTap = null;
            return;
        }
        if (!CoopHeld() && _carry.Grab(target, now)) BeginCarry(hero);
    }

    private void TickCarryPair(HeroController hero, ushort peer, float now) {
        if (_carryHero != hero || _carryHealth != PlayerData.instance.health + PlayerData.instance.healthBlue) {
            ReleaseCarry();
            return;
        }
        if (_carry.Mode == CarryMode.Riding && EscapePressed()) {
            EndCarry(true);
            return;
        }
        if (AwaitingCatch(peer, now) && ActionPeer(peer, out var anchor)) {
            _carryHint = anchor;
            _carryView.Show(anchor, hero.gameObject);
            return;
        }
        if (_carry.Linked && _vitals.TryGetValue(peer, out var sample) && ActionPeer(peer, out _) &&
            sample.ReleasedCarry(_playerData[peer].LastRoomOrder, now)) {
            EndCarry(true);
            return;
        }
        if (!CarryPeer(hero, peer, now, out var partner, out var signal)) {
            ReleaseCarry();
            return;
        }
        var previous = _carry.Mode;
        var direction = _carry.TakeThrow(peer, signal, now);
        if (direction != 0) {
            LaunchPassenger(hero, peer, signal, now);
            return;
        }
        if (!_carry.Advance(peer, signal, now)) {
            ReleaseCarry();
            return;
        }
        if (previous != CarryMode.Riding && CoopPressed()) _carry.Throw(hero.cState.facingRight, now);
        if (_carry.Mode != previous) {
            _vitalsNext = _vitalsRefresh = 0f;
            _carryHintUntil = now + 2f;
        }
        if (_carry.Throwing) {
            _carry.PowerThrow(peer, signal, SpendThrowSilk);
            _carryView.Launch(_carry.Signal.Direction);
            ShowRescueBurst(hero.transform.position + Vector3.down * .55f);
            return;
        }
        if (_carry.Mode == CarryMode.Carrying) _carryView.Show(hero.gameObject, partner);
        if (_carry.Mode == CarryMode.Riding) {
            _lastRideAt = now;
            _carryView.Show(partner, hero.gameObject);
        }
        _carryHint = partner;
    }

    private bool ShowCarryPrompt(HeroController hero, bool held) {
        if (_carry.Throwing || _carry.Mode == CarryMode.Grab || _carry.Linked && Time.unscaledTime >= _carryHintUntil) {
            _actionHud.Hide();
            return true;
        }
        if (_carryHint == null || !_carry.Linked && (held || Time.unscaledTime >= _carryHintUntil)) return false;
        var key = ActionKey(_modSettings.Keybinds.CoopAction);
        var text = _carry.Mode switch {
            CarryMode.Carrying => Lang.Pick($"{key}  Throw", $"{key}  扔出去"),
            CarryMode.Riding => Lang.Pick($"Jump or {key} to break free", $"跳跃或 {key} 挣脱"),
            _ => Lang.Pick($"Tap {key} to grab", $"轻按 {key} 抓走队友")
        };
        _actionHud.Show(_carry.Linked ? hero.gameObject : _carryHint, text);
        return true;
    }
}
