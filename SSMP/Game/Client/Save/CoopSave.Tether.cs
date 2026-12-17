using System;
using System.Collections.Generic;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly TetherSession _tether = new();
    private readonly List<Vector2> _tetherPath = new(32);
    private readonly TetherView _tetherView = new();
    private static float TetherStepTolerance => Time.inFixedTimeStep ? Time.fixedUnscaledDeltaTime : 0f;
    private float _catchAt, _pullStarted;
    private TetherMode _otherEnd;
    private HeroController? _tetherHero;
    private int _tetherHealth;
    private Vector2 _tetherOrigin;
    private Vector2 _tetherVelocity;
    private bool _releaseTetherKey;
    private bool _canOfferTether;
    private int _tetherStep;
    private float _blockedUntil;
    private bool _tetherError;

    private bool FreeForPair(HeroController hero, bool running = false) {
        var state = hero.cState;
        if (hero.rb2d == null || !CoopInput(hero) || hero.IsInputBlocked() ||
            hero.IsStunned || state.isInCutsceneMovement || state.recoiling || state.recoilFrozen || state.swimming ||
            state.attacking || state.isBinding || state.casting || state.GetState("isUsingSilkSkill") ||
            state.GetState("isHarpoonDashing") || state.superDashing || state.backDashing || state.evading ||
            state.GetState("isCaptured") || state.isToolThrowing || state.downSpiking ||
            !running && (state.dashing || state.airDashing || state.isSprinting || state.mantling) || state.spellQuake ||
            QuickBusy || EncounterDps.Active || IsHeroLockedInArena?.Invoke() == true ||
            IsHeroInWaitingBossRoom?.Invoke() == true || _quickFightScene == SceneUtil.GetCurrentSceneName() ||
            IsInBossFight()) return false;
        return true;
    }

    private bool CanTether(HeroController hero) => _lyingBodyHook != null && FreeForPair(hero) &&
        (_tetherHero == null || _tetherHero == hero && _tetherHealth == PlayerData.instance.health + PlayerData.instance.healthBlue);

    private bool TetherPeer(ushort id, HeroController hero, out GameObject player, out TetherSignal signal) {
        signal = default;
        if (!ActionPeer(id, out player) || !_vitals.TryGetValue(id, out var sample)) return false;
        var order = _playerData[id].LastRoomOrder;
        var now = Time.unscaledTime;
        signal = sample.TetherAtStep(order, now, TetherStepTolerance);
        var distance = ((Vector2) player.transform.position - hero.rb2d.position).sqrMagnitude;
        return distance <= TetherSession.Reach * TetherSession.Reach && sample.Read(order, now) is { Health: > 0 };
    }

    private ushort? FindNeedleTarget(HeroController hero, float now) {
        var choice = new CoopTarget();
        foreach (var id in _checkedMembers) {
            if (!TetherPeer(id, hero, out var player, out var signal) || signal != default) continue;
            var sample = _vitals[id];
            var order = _playerData[id].LastRoomOrder;
            if (sample.ViewOfPair(order, now) != default || sample.ViewOfCarry(order, now) != default ||
                sample.Seen != default || sample.Silk != default || sample.Carry(order, now) != default) continue;
            var delta = (Vector2) player.transform.position - hero.rb2d.position;
            if (delta.sqrMagnitude < 1f || !NeedlePath(hero, player.transform.position)) continue;
            choice.Consider(id, delta.x, delta.y, hero.cState.facingRight, TetherSession.Reach);
        }
        return choice.Id;
    }

    private ushort? TakeIncomingNeedle(HeroController hero, float now) {
        var choice = new CoopTarget();
        foreach (var (id, sample) in _vitals) {
            if (!_playerData.TryGetValue(id, out var member) || !sample.TakeNeedle(member.LastRoomOrder, now) ||
                !ActionPeer(id, out var player)) continue;
            var delta = player.transform.position - hero.transform.position;
            if (delta.sqrMagnitude >= 1f)
                choice.Consider(id, delta.x, delta.y, hero.cState.facingRight, TetherSession.Reach);
        }
        return choice.Id;
    }

    private void TrackTether(HeroController hero) {
        _blockedUntil = 0f;
        _tetherHero = hero;
        _tetherHealth = PlayerData.instance.health + PlayerData.instance.healthBlue;
        hero.OnTakenDamage += BreakTether;
        _vitalsNext = _vitalsRefresh = 0f;
    }

    private void BreakTether() => StopTether(false);

    private void StopTether(bool stopMotion = true, bool landed = false) {
        if (_tether.Mode == TetherMode.Idle) return;
        _otherEnd = TetherMode.Idle;
        if (landed) _tetherView.Land();
        else _tetherView.Clear();
        if (_tetherHero != null) {
            _tetherHero.OnTakenDamage -= BreakTether;
            if (stopMotion) StopTetherVelocity(_tetherHero);
        }
        _tetherHero = null;
        _tetherVelocity = default;
        _tetherPath.Clear();
        _tetherStep = 0;
        _pullStarted = 0f;
        _releaseTetherKey = true;
        _tether.Clear();
        _vitalsNext = _vitalsRefresh = 0f;
    }

    private void StopTetherVelocity(HeroController hero) {
        if (_tetherVelocity == Vector2.zero || hero.rb2d == null || hero.controlReqlinquished ||
            hero.cState.recoiling || hero.cState.recoilFrozen || IsHeroTakenByGame(hero)) return;
        if ((hero.rb2d.linearVelocity - _tetherVelocity).sqrMagnitude < .25f) hero.rb2d.linearVelocity = Vector2.zero;
        _tetherVelocity = default;
    }

    private void TickTether(HeroController hero, bool enabled, float now) {
        _canOfferTether = false;
        var held = CoopHeld();
        if (!held) _releaseTetherKey = false;
        var incoming = TakeIncomingNeedle(hero, now);
        if (!enabled || (_tether.Mode == TetherMode.Idle && !held && incoming == null) || !CanTether(hero)) {
            StopTether();
            return;
        }

        var actions = InputHandler.Instance.inputActions;
        if (_tether.Peer is { } partner) {
            if (EscapePressed() || actions.Attack.WasPressed) {
                StopTether();
                return;
            }
            if (_tether.Mode is TetherMode.Offer or TetherMode.Anchor) {
                if (!hero.cState.onGround || !hero.CheckTouchingGround() ||
                    (hero.rb2d.position - _tetherOrigin).sqrMagnitude > .09f ||
                    !TetherPeer(partner, hero, out var target, out var reply)) {
                    StopTether();
                    return;
                }
                if (_tether.Mode == TetherMode.Offer) {
                    if (!_tether.Grant(partner, reply, now)) {
                        if (!_tether.Waiting(now)) StopTether();
                        return;
                    }
                    _vitalsNext = _vitalsRefresh = 0f;
                }
                if (reply == default && ActionSettings().CoopHandhold && CanKeepCarrying(hero)) {
                    var rider = _vitals[partner].Carry(_playerData[partner].LastRoomOrder, now);
                    if (_tether.CanCatch(partner, rider, now)) {
                        var offset = (Vector2) target.transform.position - hero.rb2d.position;
                        if (offset.sqrMagnitude > CarrySession.Reach * CarrySession.Reach ||
                            !ClearPairLine(hero, target.transform.position)) return;
                        if (_carry.CatchFromPull(_tether, partner, rider, now)) {
                            StopTether();
                            BeginCarry(hero);
                            _carryView.CatchFromTether(hero.gameObject, target);
                            _carryHintUntil = now + 2f;
                            return;
                        }
                    }
                }
                if (!_tether.Matches(partner, reply, now)) {
                    StopTether(landed: _tetherView.Pulling &&
                        ((Vector2) target.transform.position - hero.rb2d.position).sqrMagnitude < 9f);
                    return;
                }
                _otherEnd = reply.Mode;
                return;
            }
            if (!LiveAnchor(hero, partner, out var body, out var signal)) {
                StopTether();
                return;
            }
            if (_tether.Mode == TetherMode.Request && signal.Mode == TetherMode.Anchor &&
                Time.time - _catchAt >= TetherMotion.Windup) {
                if (!TryTetherPath(hero, body.transform.position, _tetherPath) || _tetherPath.Count == 0 ||
                    !_tether.BeginPull(partner, signal, now)) {
                    StopTether();
                    _blockedUntil = now + 1f;
                    return;
                }
                _pullStarted = Time.time;
                _tetherOrigin = body.transform.position;
                _vitalsNext = _vitalsRefresh = 0f;
            }
            return;
        }

        if (_releaseTetherKey || actions.Cast.IsPressed || actions.Attack.IsPressed || actions.Jump.WasPressed) return;
        _canOfferTether = held && hero.cState.onGround && hero.CheckTouchingGround() &&
            Mathf.Abs(hero.rb2d.linearVelocity.x) < .2f;
        if (_canOfferTether && actions.Up.IsPressed && !actions.Down.IsPressed) {
            _releaseTetherKey = true;
            if (FindNeedleTarget(hero, now) is not { } target) {
                _blockedUntil = now + 1f;
                return;
            }
            _tetherOrigin = hero.rb2d.position;
            _tether.Offer(target, now);
            TrackTether(hero);
            return;
        }

        if (CoopPressed() || incoming is not { } id ||
            !TetherPeer(id, hero, out var provider, out var offer)) return;
        if (!TryTetherPath(hero, provider.transform.position, _tetherPath)) {
            _blockedUntil = now + 1f;
            return;
        }
        if (_tether.Accept(id, offer, now)) {
            _catchAt = Time.time;
            _tetherOrigin = provider.transform.position;
            TrackTether(hero);
        }
    }

    private bool LiveAnchor(HeroController hero, ushort id, out GameObject body, out TetherSignal signal) =>
        TetherPeer(id, hero, out body, out signal) && _tether.Matches(id, signal, Time.unscaledTime) &&
        ((Vector2) body.transform.position - _tetherOrigin).sqrMagnitude <= .36f;

    private float PullRemaining(Vector2 start) {
        var distance = 0f;
        for (var i = _tetherStep; i < _tetherPath.Count; ++i) {
            distance += Vector2.Distance(start, _tetherPath[i]);
            start = _tetherPath[i];
        }
        return distance;
    }

    private void StepTether(HeroController hero) {
        try {
            if (_tetherHero != hero || !InActionSession || _actionCheck != _checkKey ||
                _actionRoom != ClientManager.RoomsEntered || !PlayingActions(hero) ||
                ActionSettings() is not { CoopActions: true, CoopTether: true } ||
                !CanTether(hero) || EscapePressed() || InputHandler.Instance.inputActions.Attack.WasPressed ||
                _tether.Peer is not { } id ||
                !LiveAnchor(hero, id, out var anchor, out var signal)) {
                StopTether();
                return;
            }
            var start = hero.rb2d.position;
            const float waypointTolerance = .075f;
            while (_tetherStep < _tetherPath.Count &&
                   (start - _tetherPath[_tetherStep]).sqrMagnitude <= waypointTolerance * waypointTolerance) {
                _tetherStep++;
            }
            if (_tetherStep == _tetherPath.Count) {
                var now = Time.unscaledTime;
                var offset = (Vector2) anchor.transform.position - start;
                if (ActionSettings().CoopHandhold && now >= _grabbableAfter && CanKeepCarrying(hero) &&
                    offset.sqrMagnitude <= CarrySession.Reach * CarrySession.Reach &&
                    SafeTetherLanding(hero, _tetherPath[^1]) && ClearPairLine(hero, anchor.transform.position) &&
                    _carry.RideFromPull(_tether, id, signal, now, DartPayment(hero) != null)) {
                    StopTether();
                    BeginRide(hero, anchor, now, fromPull: true);
                    return;
                }
                StopTether(landed: true);
                return;
            }
            var speed = TetherMotion.PullSpeed(Time.time - _pullStarted, PullRemaining(start));
            var budget = Mathf.Min(.46f, speed * Time.fixedDeltaTime);
            var next = start;
            while (_tetherStep < _tetherPath.Count - 1) {
                var corner = _tetherPath[_tetherStep];
                var segment = Vector2.Distance(next, corner);
                if (segment >= budget || Vector2.Dot(corner - next, _tetherPath[_tetherStep + 1] - corner) <= 0f)
                    break;
                budget -= segment;
                next = corner;
                _tetherStep++;
            }
            next = Vector2.MoveTowards(next, _tetherPath[_tetherStep], budget);
            if (!ClearTetherStep(hero, next) || !SafeTetherLanding(hero, _tetherPath[^1])) {
                StopTether();
                _blockedUntil = Time.unscaledTime + 1f;
                return;
            }
            _tetherVelocity = (next - start) / Time.fixedDeltaTime;
            hero.rb2d.MovePosition(next);
        } catch (Exception error) {
            StopTether();
            if (_tetherError) return;
            _tetherError = true;
            Logger.Warn($"Tether interrupted: {error}");
        }
    }

    private void DrawTether(HeroController hero, bool enabled) {
        if (!enabled) {
            _tetherView.Clear();
            return;
        }
        if (_tether.Peer is { } id && ActionPeer(id, out var partner)) {
            var upper = _tether.Mode is TetherMode.Offer or TetherMode.Anchor;
            var pulling = _tether.Mode == TetherMode.Pull;
            var grab = ActionSettings().CoopHandhold && (upper && _otherEnd == TetherMode.Pull ||
                pulling && Time.unscaledTime >= _grabbableAfter) &&
                CanKeepCarrying(hero);
            _tetherView.Show(hero, upper ? hero.gameObject : partner, upper ? partner : hero.gameObject,
                _tether.Signal.Offer!, _tether.Mode == TetherMode.Anchor ? _otherEnd : _tether.Mode,
                _tetherVelocity, pulling ? PullRemaining(hero.rb2d.position) : -1f, grab);
        } else if (_tetherView.Recovering && FreeForPair(hero)) {
            _tetherView.Recover(hero);
        } else {
            _tetherView.Clear();
        }
    }

    private bool ShowTetherPrompt(HeroController hero) {
        if (_tetherView.Recovering) {
            _actionHud.Hide();
            return true;
        }
        if (_tether.Mode == TetherMode.Idle && Time.unscaledTime >= _blockedUntil) return false;
        var key = ActionKey(_modSettings.Keybinds.CoopAction);
        var text = _tether.Mode switch {
            TetherMode.Offer or TetherMode.Anchor => Lang.Pick($"Pulling · {key} to cancel", $"飞针牵引 · {key} 取消"),
            TetherMode.Request or TetherMode.Pull => Lang.Pick($"Jump or {key} to break free", $"跳跃或 {key} 挣脱"),
            _ => Lang.Pick("No clear path to a teammate", "没有可牵引的队友")
        };
        _actionHud.Show(hero.gameObject, text);
        return true;
    }
}
