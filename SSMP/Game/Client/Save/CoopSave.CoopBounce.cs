using System.Collections.Generic;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly List<Collider2D> _bounceOverlap = [];
    private readonly List<RaycastHit2D> _bounceObstacles = [];
    private HashSet<GameObject> _currentBraces = [];
    private HashSet<GameObject> _previousBraces = [];
    private CoopBounceWindow _coopBounce;
    private readonly Dictionary<GameObject, BracePose> _bracePoses = [];
    private string _braceToken = "";
    private BraceImpact? _outgoingLift;

    private void ClearCoopBounce() {
        _bounceOverlap.Clear();
        _bounceObstacles.Clear();
        _currentBraces.Clear();
        _previousBraces.Clear();
        _coopBounce = default;
        _outgoingLift = null;
        foreach (var pose in _bracePoses.Values) {
            if (pose != null) pose.End();
        }
        _bracePoses.Clear();
    }

    private void UpdateCoopBounce(HeroController? hero, bool bracing, Dictionary<ushort, GameObject> partners) {
        (_currentBraces, _previousBraces) = (_previousBraces, _currentBraces);
        _currentBraces.Clear();
        if (hero != null && bracing) {
            ShowBrace(hero.gameObject);
        }

        foreach (var player in partners.Values) {
            if (player != null && player.activeInHierarchy) {
                ShowBrace(player);
            }
        }

        foreach (var player in _previousBraces) {
            if (!_currentBraces.Contains(player) && _bracePoses.Remove(player, out var pose) && pose != null)
                pose.End();
        }

        if (hero == null) {
            return;
        }

        var state = hero.cState;
        if (state.onGround) {
            if (_coopBounce.Used && !state.swimming && !state.dead && !state.transitioning) {
                _coopBounce.Land(hero.CheckTouchingGround());
            }

            return;
        }

        if (_coopBounce.Used || partners.Count == 0 || state.dead || state.transitioning || state.isPaused ||
            state.isInCutsceneMovement || state.swimming || state.recoiling || hero.IsStunned || !hero.CanCustomRecoil() ||
            state.downSpikeBouncing || state.downSpikeBouncingShort || state.bouncing || state.downSpikeRecovery) {
            return;
        }

        if (FindBouncePartner(hero, partners) is not { } partner ||
            !partners[partner].TryGetComponent<BoxCollider2D>(out var body) || !body.enabled) {
            return;
        }

        var origin = (Vector2) hero.transform.position;
        var bounds = body.bounds;
        var contact = (Vector2) bounds.center + Vector2.up * (bounds.extents.y * .5f);
        if (origin.y <= bounds.center.y ||
            FindDownStrike(hero, contact, new Vector2(bounds.size.x, bounds.extents.y)) is not { } attack) {
            return;
        }

        Physics2D.Linecast(origin, contact, new ContactFilter2D().NoFilter(), _bounceObstacles);
        foreach (var hit in _bounceObstacles) {
            if (!hit.collider.transform.IsChildOf(hero.transform) && IsGroundForThePlayer(hit.collider)) {
                return;
            }
        }

        if (!_coopBounce.TryUse(attack.EnemyDamager.DidHit)) {
            return;
        }

        if (attack is NailSlash slash) {
            hero.CancelAttack();
            slash.DoDownspikeBounce();
        } else {
            hero.DownspikeBounce(false, null);
        }

        ShowRescueBurst(contact);
        LiftBrace(partners[partner]);
        if (_vitals.TryGetValue(partner, out var sample) && sample.BraceToken.Length == 32) {
            _outgoingLift = new BraceImpact(sample.BraceToken, sample.Issued);
            _vitalsRefresh = _vitalsNext = 0f;
        }
    }

    private void ShowBrace(GameObject player) {
        if (!_currentBraces.Add(player)) return;
        if (!_previousBraces.Contains(player)) {
            ShowRescueBurst(player.transform.position + Vector3.up * .5f);
            var pose = BracePose.Begin(player);
            if (pose != null) _bracePoses[player] = pose;
        }
        if (_bracePoses.TryGetValue(player, out var current) && current != null) current.Draw();
    }

    private void LiftBrace(GameObject player) {
        if (_bracePoses.TryGetValue(player, out var pose) && pose != null) pose.Draw(lift: true);
    }

    private void ReceiveBraceImpact(ushort jumper, BraceImpact impact, float now) {
        if (!_bracing && _bouncePartners.Count == 0 || _checkKey == 0 || _checkKey != _actionCheck ||
            _actionRoom != ClientManager.RoomsEntered || !ActionPeer(jumper, out var jumping) ||
            ActionSettings() is not { CoopActions: true, CoopBounce: true, IsPvpEnabled: false }) return;
        GameObject? support = null;
        if (_bracing && impact.Matches(_braceToken, now)) {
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
        ShowRescueBurst(support.transform.position);
    }

    private static ushort? FindBouncePartner(HeroController hero, Dictionary<ushort, GameObject> partners) {
        var nearest = new CoopTarget();
        foreach (var pair in partners) {
            if (pair.Value == null || !pair.Value.activeInHierarchy) {
                continue;
            }

            var delta = pair.Value.transform.position - hero.transform.position;
            nearest.Consider(pair.Key, delta.x, delta.y, hero.cState.facingRight);
        }

        return nearest.Id;
    }

    private NailAttackBase? FindDownStrike(HeroController hero, Vector2 center, Vector2 size) {
        Physics2D.OverlapBox(center, size, 0f, new ContactFilter2D().NoFilter(), _bounceOverlap);
        foreach (var collider in _bounceOverlap) {
            if (!collider.transform.IsChildOf(hero.transform) || RemoteAttackComponent.IsRemoteAttack(collider.gameObject) ||
                !collider.TryGetComponent<NailAttackBase>(out var attack) || !attack.isActiveAndEnabled ||
                !attack.IsDamagerActive || attack.EnemyDamager == null ||
                attack.EnemyDamager.manualTrigger && !attack.CanDamageEnemies) {
                continue;
            }

            if (attack is Downspike || attack.TryGetComponent<HeroDownAttack>(out _) ||
                attack is NailSlash && (hero.cState.downAttacking || hero.cState.isScrewDownAttacking)) {
                return attack;
            }
        }

        return null;
    }
}

internal struct CoopBounceWindow {
    internal bool Used { get; private set; }

    internal void Land(bool touchingGround) {
        if (touchingGround) {
            Used = false;
        }
    }

    internal bool TryUse(bool alreadyHit) {
        if (Used || alreadyHit) {
            return false;
        }

        Used = true;
        return true;
    }
}
