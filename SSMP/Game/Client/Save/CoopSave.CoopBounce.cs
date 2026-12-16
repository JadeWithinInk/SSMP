using System.Collections.Generic;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly List<NailAttackBase> _bounceAttacks = [];
    private readonly BraceContact _braceContact = new();
    private HashSet<GameObject> _currentBraces = [];
    private HashSet<GameObject> _previousBraces = [];
    private CoopBounceWindow _coopBounce;
    private HeroController? _bounceHero;
    private float _bounceUntil;
    private readonly Dictionary<GameObject, BracePose> _bracePoses = [];
    private string _braceToken = "";
    private BraceImpact? _outgoingLift;

    private static bool CanBrace(HeroController hero) {
        var state = hero.cState;
        var keys = InputHandler.Instance.inputActions;
        if (keys.Attack.IsPressed || keys.Cast.IsPressed || hero.IsInputBlocked() || hero.IsStunned ||
            state.attacking || state.downAttacking || state.isScrewDownAttacking || state.downTravelling ||
            state.downSpiking || state.downSpikeAntic || state.downSpikeRecovery || state.parryAttack ||
            state.isBinding || state.casting || state.isToolThrowing || state.isInCutsceneMovement ||
            state.recoiling || state.recoilFrozen || state.swimming || state.evading || state.parrying ||
            state.dashing || state.airDashing || state.superDashing || state.backDashing || state.mantling ||
            state.floating || state.wallSliding || state.wallClinging || state.wallScrambling || state.GetState("umbrellaFloating") ||
            state.GetState("isCaptured") || state.GetState("isHarpoonDashing") || state.GetState("isUsingSilkSkill"))
            return false;
        return !state.onGround || !keys.Up.IsPressed && hero.CheckTouchingGround();
    }

    private void ClearCoopBounce() {
        StopBounceBoost();
        _bounceAttacks.Clear();
        _braceContact.Clear();
        _currentBraces.Clear();
        _previousBraces.Clear();
        _coopBounce = default;
        _outgoingLift = null;
        foreach (var pose in _bracePoses.Values) pose.End();
        _bracePoses.Clear();
    }

    private void UpdateCoopBounce(HeroController hero, Dictionary<ushort, GameObject> partners) {
        (_currentBraces, _previousBraces) = (_previousBraces, _currentBraces);
        _currentBraces.Clear();
        if (Bracing) ShowBrace(hero.gameObject, _stance == BraceStance.Air);
        foreach (var (id, player) in partners) ShowBrace(player, _vitals[id].AirBrace);
        foreach (var player in _previousBraces) {
            if (!_currentBraces.Contains(player) && _bracePoses.Remove(player, out var pose)) pose.End();
        }

        _braceContact.NextFrame();
        var state = hero.cState;
        if (state.onGround || !state.attacking && !state.downAttacking && !state.isScrewDownAttacking &&
            !state.downSpiking && !state.downTravelling) {
            _coopBounce.EndStrike();
            return;
        }

        var now = Time.time;
        if (partners.Count == 0 || !_coopBounce.Ready(now) || state.dead || state.transitioning || state.isPaused ||
            state.isInCutsceneMovement || state.swimming || state.recoiling || hero.IsStunned || !hero.CanCustomRecoil() ||
            state.downSpikeBouncing || state.downSpikeBouncingShort || state.bouncing || state.downSpikeRecovery) return;

        var origin = (Vector2) hero.transform.position;
        var selected = new BraceTarget();
        NailAttackBase? strike = null;
        var contact = Vector2.zero;
        hero.GetComponentsInChildren(false, _bounceAttacks);
        foreach (var attack in _bounceAttacks) {
            if (!attack.isActiveAndEnabled || !attack.IsDamagerActive || attack.EnemyDamager == null ||
                attack.EnemyDamager.manualTrigger && !attack.CanDamageEnemies ||
                RemoteAttackComponent.IsRemoteAttack(attack.gameObject) || !CoopHits.IsDownstrike(hero, attack)) continue;

            if (attack.EnemyDamager.DidHit) {
                _coopBounce.TryUse(now, true);
                return;
            }
            foreach (var (id, player) in partners) {
                if (!TryBracePoint(hero, player, true, out var point, out var size)) continue;
                var offset = point - origin;
                if (!_braceContact.Touches(Physics2D.defaultPhysicsScene, id, _vitals[id].BraceToken,
                        attack.gameObject, origin, point, size, now) ||
                    !selected.Consider(id, offset.x, offset.y, state.facingRight)) continue;
                strike = attack;
                contact = point;
            }
        }
        if (strike == null || selected.Id is not { } partner || !_coopBounce.TryUse(now, strike.EnemyDamager.DidHit))
            return;

        if (strike is NailSlash slash) {
            hero.CancelAttack();
            slash.DoDownspikeBounce();
        } else {
            hero.DownspikeBounce(false, null);
        }

        if (_lyingBodyHook != null) {
            StopBounceBoost();
            _bounceHero = hero;
            _bounceUntil = now + .16f;
            hero.OnTakenDamage += StopBounceBoost;
        }
        ShowRescueBurst(contact);
        LiftBrace(partners[partner]);
        var sample = _vitals[partner];
        _outgoingLift = new BraceImpact(sample.BraceToken, sample.Issued);
        _vitalsRefresh = _vitalsNext = 0f;
    }

    private void StopBounceBoost() {
        if (_bounceHero != null) _bounceHero.OnTakenDamage -= StopBounceBoost;
        _bounceHero = null;
    }

    private void StepCoopBounce(HeroController hero) {
        var state = hero.cState;
        if (!state.downSpikeBouncing || Time.time >= _bounceUntil || state.onGround || state.recoiling ||
            state.recoilFrozen || state.isInCutsceneMovement || state.swimming || state.dashing || state.airDashing ||
            state.backDashing || state.doubleJumping || state.wallSliding || state.mantling || hero.IsStunned ||
            hero.rb2d == null || hero.rb2d.linearVelocity.y <= 0f || hero.IsInputBlocked() || !CoopInput(hero) ||
            !InActionSession || _actionCheck != _checkKey || _actionRoom != ClientManager.RoomsEntered ||
            !PlayingActions(hero) || _tether.Mode != TetherMode.Idle || _carry.Peer != null || _cross.Peer != null ||
            ActionSettings() is not { CoopActions: true, CoopBounce: true }) {
            StopBounceBoost();
            return;
        }

        var speed = hero.rb2d.linearVelocity;
        if (state.jumping) speed.y = Mathf.Max(speed.y, hero.JUMP_SPEED * 1.4f);
        var lateral = hero.move_input * hero.RUN_SPEED * 1.85f;
        if (speed.x * lateral > 0f && Mathf.Abs(speed.x) < Mathf.Abs(lateral)) speed.x = lateral;
        hero.rb2d.linearVelocity = speed;
    }

    private bool TryBracePoint(HeroController hero, GameObject player, bool hit, out Vector2 point, out Vector2 size) {
        point = size = default;
        if (!player.TryGetComponent<BoxCollider2D>(out var body) || !body.enabled) return false;
        var bounds = body.bounds;
        var origin = (Vector2) hero.transform.position;
        if ((hit || !hero.cState.onGround) && origin.y <= bounds.center.y) return false;
        point = (Vector2) bounds.center + Vector2.up * (bounds.extents.y * .5f);
        size = new Vector2(bounds.size.x, bounds.extents.y);
        return (point - origin).sqrMagnitude <= CoopTarget.Reach * CoopTarget.Reach && ClearPairLine(hero, point);
    }

    private ushort? FindBraceHint(HeroController hero) {
        var choice = new BraceTarget();
        foreach (var (id, player) in _bouncePartners) {
            if (!TryBracePoint(hero, player, false, out var point, out _)) continue;
            var delta = point - (Vector2) hero.transform.position;
            choice.Consider(id, delta.x, delta.y, hero.cState.facingRight);
        }
        return choice.Id;
    }

    private void ShowBrace(GameObject player, bool air) {
        if (!_currentBraces.Add(player)) return;
        if (!_previousBraces.Contains(player)) {
            ShowRescueBurst(player.transform.position + Vector3.up * .5f);
            var pose = BracePose.Begin(player);
            if (pose != null) _bracePoses[player] = pose;
        }
        if (_bracePoses.TryGetValue(player, out var current)) current.Draw(air);
    }

    private void LiftBrace(GameObject player) {
        if (_bracePoses.TryGetValue(player, out var pose)) pose.Lift();
    }

    private void ReceiveBraceImpact(ushort jumper, BraceImpact impact, float now) {
        if (!Bracing && _bouncePartners.Count == 0 || _checkKey == 0 || _checkKey != _actionCheck ||
            _actionRoom != ClientManager.RoomsEntered || !ActionPeer(jumper, out var jumping) ||
            ActionSettings() is not { CoopActions: true, CoopBounce: true }) return;
        GameObject? support = null;
        if (Bracing && impact.Matches(_braceToken, now)) {
            support = HeroController.SilentInstance?.gameObject;
        } else {
            foreach (var (id, body) in _bouncePartners) {
                if (id == jumper || !_vitals.TryGetValue(id, out var sample) ||
                    !_playerData.TryGetValue(id, out var member) || member.PlayerObject != body ||
                    !sample.Bracing(member.LastRoomOrder, now) ||
                    !impact.Matches(sample.BraceToken, sample.EstimatedTime(now))) continue;
                support = body;
                break;
            }
        }
        if (support == null || !support.activeInHierarchy || (jumping.transform.position - support.transform.position).sqrMagnitude >
            CoopTarget.Reach * CoopTarget.Reach) return;
        LiftBrace(support);
        ShowRescueBurst(support.transform.position + Vector3.up * .5f);
    }
}
