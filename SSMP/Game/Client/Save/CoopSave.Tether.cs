using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SSMP.Ui;
using SSMP.Util;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly TetherSession _tether = new();
    private readonly List<Vector2> _tetherPath = new(3);
    private readonly TetherView _tetherView;
    private float _catchAt;
    private string? _hintOffer;
    private TetherMode _otherEnd;
    private HeroController? _tetherHero;
    private int _tetherHealth;
    private Vector2 _tetherOrigin;
    private Vector2 _tetherVelocity;
    private bool _releaseTetherKey;
    private bool _canOfferTether;
    private int _tetherStep;
    private float _blockedUntil;
    private (ushort Id, TetherSignal Signal, float Time)? _tetherTap;
    private GameObject? _tetherHint;
    private bool _tetherError;

    private bool FreeForPair(HeroController hero) {
        var state = hero.cState;
        if (hero.rb2d == null || !CoopInput(hero) || hero.IsInputBlocked() ||
            hero.IsStunned || state.isInCutsceneMovement || state.recoiling || state.recoilFrozen || state.swimming ||
            state.attacking || state.isBinding || state.casting || state.GetState("isUsingSilkSkill") || state.dashing ||
            state.GetState("isHarpoonDashing") || state.superDashing || state.backDashing || state.evading || state.mantling ||
            state.GetState("isCaptured") || state.isToolThrowing || state.isSprinting || state.downSpiking ||
            state.airDashing || state.spellQuake ||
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
        signal = sample.Tether(_playerData[id].LastRoomOrder, Time.unscaledTime);
        var distance = ((Vector2) player.transform.position - hero.rb2d.position).sqrMagnitude;
        return signal.Mode != TetherMode.Idle && distance <= TetherSession.Reach * TetherSession.Reach;
    }

    private ushort? FindTether(HeroController hero, TetherMode mode) {
        var choice = new CoopTarget();
        foreach (var id in _checkedMembers) {
            if (!TetherPeer(id, hero, out var player, out var signal) || signal.Mode != mode ||
                mode == TetherMode.Request && signal.Offer != _tether.Signal.Offer) continue;
            var delta = (Vector2) player.transform.position - hero.rb2d.position;
            if (delta.sqrMagnitude < 1f) continue;
            choice.Consider(id, delta.x, delta.y, hero.cState.facingRight, TetherSession.Reach);
        }
        return choice.Id;
    }

    private void TrackTether(HeroController hero) {
        _tetherHero = hero;
        _tetherHealth = PlayerData.instance.health + PlayerData.instance.healthBlue;
        hero.OnTakenDamage += BreakTether;
        _tetherTap = null;
        _vitalsNext = _vitalsRefresh = 0f;
    }

    private void BreakTether() => StopTether(false);

    private void StopTether(bool stopMotion = true, bool landed = false) {
        _tetherTap = null;
        _tetherHint = null;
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

    private bool HasTetherOffer(float now) {
        foreach (var (id, sample) in _vitals) {
            if (_playerData.TryGetValue(id, out var player) && player.IsInLocalScene &&
                sample.Tether(player.LastRoomOrder, now).Mode == TetherMode.Offer) return true;
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TetherHeld() => _modSettings.Keybinds.CoopAction.IsPressed;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TetherPressed() => _modSettings.Keybinds.CoopAction.WasPressed;

    private void TickTether(HeroController hero, bool enabled, float now) {
        _tetherHint = null;
        _canOfferTether = false;
        var held = TetherHeld();
        if (!held) _releaseTetherKey = false;
        if (!enabled || (_tether.Mode == TetherMode.Idle && !held && _tetherTap == null &&
            !HasTetherOffer(now)) || !CanTether(hero)) {
            StopTether();
            return;
        }

        var actions = InputHandler.Instance.inputActions;
        var up = held && actions.Up.IsPressed && !actions.Down.IsPressed;
        if (_tether.Mode is TetherMode.Offer or TetherMode.Anchor) {
            if (!up || !hero.cState.onGround || !hero.CheckTouchingGround() ||
                (hero.rb2d.position - _tetherOrigin).sqrMagnitude > .09f) {
                StopTether();
                return;
            }
            if (_tether.Mode == TetherMode.Offer && FindTether(hero, TetherMode.Request) is { } asker &&
                TetherPeer(asker, hero, out _, out var request) && _tether.Grant(asker, request, now)) {
                _vitalsNext = _vitalsRefresh = 0f;
            }
            if (_tether.Peer is { } partner) {
                if (!TetherPeer(partner, hero, out _, out var reply) || !_tether.Matches(partner, reply, now)) {
                    var arrived = _tetherView.Pulling && ActionPeer(partner, out var nearby) &&
                        ((Vector2) nearby.transform.position - hero.rb2d.position).sqrMagnitude < 9f;
                    StopTether(landed: arrived);
                    return;
                }
                _otherEnd = reply.Mode;
            }
            return;
        }
        if (_tether.Peer is { } anchor) {
            if (TetherPressed() || actions.Jump.WasPressed || actions.Attack.WasPressed ||
                !LiveAnchor(hero, anchor, out var body, out var signal)) {
                StopTether();
                return;
            }
            if (_tether.Mode == TetherMode.Request && signal.Mode == TetherMode.Anchor &&
                Time.time - _catchAt >= TetherMotion.Windup) {
                if (!TryTetherPath(hero, body.transform.position, _tetherPath) || _tetherPath.Count == 0 ||
                    !_tether.BeginPull(anchor, signal, now)) {
                    StopTether();
                    _blockedUntil = now + 1f;
                    return;
                }
                _tetherOrigin = body.transform.position;
                _vitalsNext = _vitalsRefresh = 0f;
            }
            return;
        }

        if (_releaseTetherKey) return;
        _canOfferTether = held && hero.cState.onGround && hero.CheckTouchingGround() &&
            Mathf.Abs(hero.rb2d.linearVelocity.x) < .2f;
        if (up && _canOfferTether) {
            _tetherOrigin = hero.rb2d.position;
            _tether.Offer();
            TrackTether(hero);
            return;
        }

        if (up || actions.Down.IsPressed || actions.Cast.IsPressed || actions.Attack.IsPressed ||
            FindTether(hero, TetherMode.Offer) is not { } id ||
            !TetherPeer(id, hero, out var provider, out var offer)) {
            _tetherTap = null;
            return;
        }
        _tetherHint = provider;
        _hintOffer = offer.Offer;
        if (TetherPressed()) _tetherTap = (id, offer, now);
        if (_tetherTap is not { } tap) return;
        if (tap.Id != id || tap.Signal != offer || now - tap.Time > .35f) {
            _tetherTap = null;
            return;
        }
        if (held) return;
        _tetherTap = null;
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

    private void StepTether(HeroController hero) {
        try {
            if (_tetherHero != hero || !InActionSession || _actionCheck != _checkKey ||
                _actionRoom != ClientManager.RoomsEntered || !PlayingActions(hero) ||
                ActionSettings() is not { CoopActions: true, CoopTether: true, IsPvpEnabled: false } ||
                !CanTether(hero) || InputHandler.Instance.inputActions.Jump.WasPressed ||
                TetherPressed() || _tether.Peer is not { } id ||
                !LiveAnchor(hero, id, out _, out _)) {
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
                StopTether(landed: true);
                return;
            }
            var next = Vector2.MoveTowards(start, _tetherPath[_tetherStep], Mathf.Min(.35f, 14f * Time.fixedDeltaTime));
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
        if (_tether.Mode == TetherMode.Offer) {
            _tetherView.Show(hero, hero.gameObject, null, _tether.Signal.Offer!, TetherMode.Offer);
        } else if (_tether.Peer is { } id && ActionPeer(id, out var partner)) {
            var upper = _tether.Mode == TetherMode.Anchor;
            _tetherView.Show(hero, upper ? hero.gameObject : partner, upper ? partner : hero.gameObject,
                _tether.Signal.Offer!, upper ? _otherEnd : _tether.Mode);
        } else if (_tetherView.Recovering && FreeForPair(hero)) {
            _tetherView.Recover(hero);
        } else if (_tetherHint != null && _hintOffer != null) {
            var looking = hero.cState.onGround && Mathf.Abs(hero.rb2d.linearVelocity.x) < .2f;
            _tetherView.Show(hero, _tetherHint, looking ? hero.gameObject : null, _hintOffer, TetherMode.Offer);
        } else {
            _tetherView.Clear();
        }
    }

    private bool ShowTetherPrompt(HeroController hero, bool held) {
        var mode = _tether.Mode;
        if (_tetherView.Recovering) {
            _actionHud.Hide();
            return true;
        }
        if (mode == TetherMode.Idle && _tetherHint == null && Time.unscaledTime >= _blockedUntil) return false;
        var key = ActionKey(_modSettings.Keybinds.CoopAction);
        var text = mode switch {
            TetherMode.Offer => Lang.Pick("Offering silk · Release to cancel", "已伸出灵丝 · 松开取消"),
            TetherMode.Anchor => Lang.Pick("Hold steady · Release to cancel", "保持站稳 · 松开取消"),
            TetherMode.Request => Lang.Pick($"Catching · {key} to cancel", $"正在接丝 · {key} 取消"),
            TetherMode.Pull => Lang.Pick($"{key}  Release", $"{key}  松开灵丝"),
            _ when Time.unscaledTime < _blockedUntil => Lang.Pick("Path blocked", "牵引路径受阻"),
            _ when !held || _tetherTap != null => Lang.Pick($"Tap {key} to catch", $"轻按 {key} 接住灵丝"),
            _ => null
        };
        if (text == null) return false;
        _actionHud.Show(mode == TetherMode.Idle && _tetherHint != null ? _tetherHint : hero.gameObject, text);
        return true;
    }
}
