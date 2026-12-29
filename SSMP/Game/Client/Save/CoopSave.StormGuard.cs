using System;
using GlobalEnums;
using SSMP.Game.Client.Entity;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private sealed class GuardBattle {
        internal float Opened, Clashed, Slashed, Caught, Cut, Closed, Side;
        internal Vector2 Pivot, Contact, Exit;
        internal HealthManager? Target;
        internal bool Responded, Defended, SentSlash, SentCatch, Done;
    }

    private sealed record StormHit(Guid Token, ulong Cast, HeroController Hero, DamageHero Hit, int Amount,
        DamagePropertyFlags Flags, CollisionSide Side, bool Audio, ulong Key, int Visit, string Room, float At);

    private StormHit? _stormHit;
    private DamageHero? _stormContact;
    private float _stormContactUntil;
    private ulong _stitchSerial;
    private float _stitchStarted;
    private tk2dSpriteAnimationClip? _heldStance;
    private float _stanceFps;
    private StormReport? _earlyStitch;

    private bool GuardOpen(ComboCast wind, ComboCast stitch) {
        if (!wind.Storming || Time.unscaledTime - stitch.At >= StormGuard.Window) return false;
        if (stitch.Peer == ComboWire.Self && (_stitchSerial != stitch.Start.Serial ||
            !InStitchStance(HeroController.instance) && _earlyStitch == null)) return false;
        return (wind.Start.Position - stitch.Start.Position).LengthSquared() <= 36f ||
            ActionSettings().CoopCrossSilk && WebPartner(stitch.Peer) is { } link &&
            link.Peer == wind.Peer && link.Pair == stitch.Start.LinkPair;
    }

    private bool GuardConnected(ComboShow show, GameObject first, GameObject second) {
        if (!OpenNeedlePath(first.transform, second.transform)) return false;
        if ((first.transform.position - second.transform.position).sqrMagnitude <= 36f) return true;
        return ActionSettings().CoopCrossSilk && WebPartner(show.Second)?.Peer == show.First;
    }

    private static bool InStitchStance(HeroController hero) =>
        hero.silkSpecialFSM?.ActiveStateName == "Parry Stance" && hero.cState.parrying && !hero.cState.parryAttack;

    private void StartStitch(ulong serial) {
        RestoreStitch();
        _earlyStitch = null;
        _stitchSerial = serial;
        _stitchStarted = Time.time;
    }

    private void ExtendStitch(ComboEffect fx) {
        if (fx.Show.Second != ComboWire.Self || fx.Show.SecondCast != _stitchSerial || _heldStance != null) return;
        var hero = HeroController.instance;
        if (!InStitchStance(hero) || hero.GetComponent<tk2dSpriteAnimator>() is not
            { CurrentClip: { name: "Parry Stance" or "Parry Stance Ground" } clip, ClipFps: > 0f } animator) return;
        var left = StormGuard.Window - (Time.time - Mathf.Min(fx.Started, _stitchStarted));
        var frames = clip.frames.Length - animator.ClipTimeSeconds * animator.ClipFps;
        if (left <= 0f || frames <= 0f || frames / animator.ClipFps >= left) return;
        _heldStance = clip;
        _stanceFps = animator.ClipFps;
        animator.ClipFps = frames / left;
    }

    private void RestoreStitch() {
        var clip = _heldStance;
        _heldStance = null;
        var hero = HeroController.SilentInstance;
        if (clip != null && hero != null && hero.TryGetComponent<tk2dSpriteAnimator>(out var animator) &&
            animator.CurrentClip == clip) animator.ClipFps = _stanceFps;
    }

    private void EndStormGuard(ComboEffect fx) {
        if (fx.Show.Second == ComboWire.Self && fx.Show.SecondCast == _stitchSerial) {
            RestoreStitch();
            _earlyStitch = null;
        }
        if (_stormHit?.Token == fx.Show.Token) SettleStormHit(true);
    }

    private void ClearStormGuard() {
        RestoreStitch();
        _earlyStitch = null;
        _stitchSerial = 0;
        _stormContact = null;
        SettleStormHit(true);
    }

    private static ParryEnemy GuardEnemy(HealthManager enemy) {
        var obj = enemy.gameObject;
        return new(OwnCreatures.PathOf(obj)?.Path ?? ScenePath.Get(obj.transform),
            OwnLosses.SetsOf(enemy), OwnCreatures.DeathsOf(obj));
    }

    internal void TellStitch(DamageHero source) {
        try {
            if (_stitchSerial == 0 || !ComboReady || Time.time - _stitchStarted >= StormGuard.Window) return;
            if (MeleeEnemy(source) is not { } enemy || !LiveParryEnemy(enemy)) {
                UpdateCombo(_stitchSerial, ComboAction.Cancel);
                RestoreStitch();
                _stitchSerial = 0;
                return;
            }
            var point = (Vector2) SilkHand(HeroController.instance.gameObject);
            if (source.TryGetComponent<Collider2D>(out var blade)) point = blade.ClosestPoint(point);
            var report = new StormReport(Guid.Empty, _stitchSerial, GuardSignal.Contact, GuardEnemy(enemy), ComboPoint(point));
            foreach (var fx in _comboEffects) {
                if (fx.Guard == null || fx.Show.Second != ComboWire.Self || fx.Show.SecondCast != _stitchSerial) continue;
                if (fx.Show.Phase == ComboPhase.Live)
                    SendStormReport(report with { Token = fx.Show.Token });
                return;
            }
            _earlyStitch = report;
        } catch (Exception error) {
            ComboFailure(error);
        }
    }

    private bool TryStormGuard(HeroController hero, GameObject source, int amount, HazardType hazard,
        DamagePropertyFlags flags, CollisionSide side, bool audio) {
        if (hazard != HazardType.ENEMY || source == null || amount <= 0 || (flags & DamagePropertyFlags.Self) != 0 ||
            hero != HeroController.SilentInstance || !ComboReady) return false;
        try {
            if (!source.TryGetComponent<DamageHero>(out var hit)) return false;
            var now = Time.unscaledTime;
            if (ReferenceEquals(hit, _stormContact) && now < _stormContactUntil) return true;
            if (_stormHit != null || _comboCasting != ComboAction.Storm) return false;
            foreach (var fx in _comboEffects) {
                var show = fx.Show;
                if (fx.Guard == null || show.Phase != ComboPhase.Live || show.First != ComboWire.Self ||
                    show.FirstCast != _comboCastingSerial || Time.time - fx.Started >= StormGuard.Window ||
                    !ComboActor(show.Second, out var partner) || !GuardConnected(show, hero.gameObject, partner))
                    continue;
                if (hit.damageDealt != amount || !Guardable(hero, source, hit) ||
                    MeleeEnemy(hit) is not { } enemy || !LiveParryEnemy(enemy)) return false;
                var point = (Vector2) SilkHand(hero.gameObject);
                if (source.TryGetComponent<Collider2D>(out var blade)) point = blade.ClosestPoint(point);
                var report = new StormReport(show.Token, show.FirstCast, GuardSignal.Contact,
                    GuardEnemy(enemy), ComboPoint(point));
                if (!SendStormReport(report)) return false;
                _stormHit = new(show.Token, show.FirstCast, hero, hit, amount, flags, side, audio, _checkKey, _visit, _visitRoom, now);
                if (_guardActivationHook != null) {
                    _stormContact = hit;
                    _stormContactUntil = now + .12f;
                }
                return true;
            }
        } catch (Exception error) {
            ComboFailure(error);
        }
        return false;
    }

    private void SettleStormHit(bool cancel = false) {
        if (_stormHit is not { } pending || !cancel && Time.unscaledTime - pending.At < .65f) return;
        _stormHit = null;
        var source = ReferenceEquals(_stormContact, pending.Hit) && pending.Hit != null &&
            pending.Hit.isActiveAndEnabled ? pending.Hit.gameObject : null;
        _stormContact = null;
        var hero = pending.Hero;
        if (hero == null || hero != HeroController.SilentInstance || pending.Key != _checkKey ||
            pending.Visit != _visit || pending.Room != _visitRoom || _actionRoom != ClientManager.RoomsEntered ||
            hero.cState.dead || hero.cState.hazardDeath || hero.cState.hazardRespawning || hero.cState.transitioning ||
            _rescue != null || PlayerData.instance is not { health: > 0 }) return;
        _replayingTwinHit = true;
        try {
            hero.TakeDamage(source != null ? source : hero.gameObject, pending.Side, pending.Amount,
                HazardType.ENEMY, pending.Flags, pending.Audio);
        } finally {
            _replayingTwinHit = false;
        }
    }

    private bool SendStormReport(StormReport report) {
        var now = Time.unscaledTime;
        if (_comboHost) return AcceptStormReport(ComboWire.Self, report, now);
        if (IsSceneClient?.Invoke() != true) return false;
        SendToRoomMembers(report.Packet(_checkKey, _visitRoom, _visit, GuardClock.RunId, now));
        return true;
    }

    private void ReceiveStormReport(ushort peer, StormReport report, float at) {
        if (!_comboHost) {
            if (report.Signal == GuardSignal.Denied && _stormHit is { } pending &&
                pending.Token == report.Token && pending.Cast == report.Serial) SettleStormHit(true);
            return;
        }
        if (AcceptStormReport(peer, report, at) || report.Signal != GuardSignal.Contact) return;
        var rejection = report with { Signal = GuardSignal.Denied, Enemy = default };
        Send(rejection.Packet(_checkKey, _visitRoom, _visit, GuardClock.RunId, Time.unscaledTime), [peer]);
    }

    private bool AcceptStormReport(ushort peer, StormReport report, float at) {
        if (!_comboHost || !ComboSession || IsSceneHost?.Invoke() != true) return false;
        foreach (var fx in _comboEffects) {
            if (fx.Guard is not { } guard || fx.Show.Token != report.Token || fx.Pair is not { } pair) continue;
            var show = fx.Show;
            if (report.Signal == GuardSignal.Contact && show.Phase == ComboPhase.Burst &&
                show.Mask == 1 && show.First == peer && show.FirstCast == report.Serial) return true;
            if (report.Signal == GuardSignal.Abort && show.Second == peer && report.Serial == show.SecondCast &&
                show.GuardBeat == StormGuard.Clash) {
                StopStormGuard(fx);
                return true;
            }
            if (!ComboActor(show.First, out var wind) || !ComboActor(show.Second, out var stitch)) return false;
            if (report.Signal != GuardSignal.Contact) {
                if (Time.time - fx.Started >= StormGuard.BurstTime ||
                    StormGuard.Advance(show, report, peer) is not { } next) return false;
                if (guard.Target != null) next = next with { D = ComboPoint(GuardCentre(guard.Target)) };
                SendCombo(next, pair);
                return true;
            }
            var age = Time.time - fx.Started;
            var cast = pair.A.Peer == peer ? pair.A : pair.B;
            if (pair.Cancelled || !(pair.A.Storming || pair.B.Storming) || at < cast.At - .1f ||
                !GuardConnected(show, wind, stitch) || show.Phase != ComboPhase.Live ||
                (peer != show.First && peer != show.Second) || report.Serial != cast.Start.Serial) return false;
            var actor = peer == show.First ? wind : stitch;
            var point = ComboVector(report.Point);
            var tolerance = 3f + Mathf.Min(4f, Mathf.Max(0f, Time.unscaledTime - at) * 25f);
            if (((Vector2) SilkHand(actor) - point).sqrMagnitude > tolerance * tolerance ||
                FindParryEnemy(report.Enemy) is not { } target) return false;
            var centre = GuardCentre(target);
            if ((centre - point).sqrMagnitude > 14f * 14f || !ClearGuardLine(point, centre) ||
                StormGuard.Counter(show, report, peer, age, ComboPoint(centre)) is not { } result) return false;
            guard.Target = target;
            SendCombo(result with { A = ComboPoint(SilkHand(wind)), B = ComboPoint(SilkHand(stitch)) }, pair);
            return true;
        }
        return false;
    }

    private static Vector2 GuardCentre(HealthManager enemy) =>
        enemy.TryGetComponent<Collider2D>(out var shape) && shape.isActiveAndEnabled ?
            shape.bounds.center : enemy.transform.position;

    private bool ClearGuardLine(Vector2 from, Vector2 to) {
        var path = to - from;
        return LanceClear(from, path.normalized, path.magnitude) + .001f >= path.magnitude;
    }

    private void ApplyStormGuard(ComboEffect fx, ComboShow show, float started) {
        var battle = fx.Guard!;
        var old = fx.Show;
        fx.Show = show;
        var delay = Mathf.Max(0f, Time.time - started);
        if (show.Phase == ComboPhase.Live) {
            fx.Started = started - show.C.X;
            battle.Opened = fx.Started;
            battle.Pivot = ComboVector(show.B);
            if (Time.time - fx.Started < StormGuard.Window) ExtendStitch(fx);
            return;
        }
        if (_stormHit is { } pending && pending.Token == show.Token && pending.Cast == show.FirstCast &&
            show.First == ComboWire.Self) {
            var result = StormGuard.ShieldResult(show);
            if (result == true) _stormHit = null;
            if (result == false) SettleStormHit(true);
        }
        if (show.Second == ComboWire.Self && show.SecondCast == _stitchSerial &&
            show.GuardBeat != StormGuard.Clash) RestoreStitch();
        if (show.Phase == ComboPhase.Stop) {
            battle.Closed = Time.time;
            return;
        }
        var now = Time.unscaledTime - delay;
        if (old.Phase != ComboPhase.Burst || battle.Clashed == 0f) {
            fx.Started = started;
            battle.Clashed = now;
            battle.Pivot = ComboVector(show.B);
            battle.Contact = ComboVector(show.C);
            battle.Side = show.D.X >= show.B.X ? 1f : -1f;
            battle.Exit = new Vector2(show.D.X + battle.Side * 2.8f, show.B.Y);
        }
        if (show.GuardBeat >= StormGuard.Slash && battle.Slashed == 0f) battle.Slashed = now;
        if (show.GuardBeat >= StormGuard.Catch) {
            battle.Exit = ComboVector(show.C);
            if (battle.Caught == 0f) battle.Caught = started;
            if (show.GuardBeat > StormGuard.Catch) battle.Cut = Time.time - StormGuard.CutStartAge(delay);
        }
    }

    private void StopStormGuard(ComboEffect fx) {
        if (fx.Show.Phase == ComboPhase.Stop) return;
        SendCombo(fx.Show with { Phase = ComboPhase.Stop, GuardBeat = 0, Mask = 0 }, fx.Pair);
    }

    private void DriveStitch(ComboEffect fx, HeroController hero) {
        var show = fx.Show;
        var battle = fx.Guard!;
        if (show.Second != ComboWire.Self || show.SecondCast != _stitchSerial || !ComboReady) return;
        var skill = hero.silkSpecialFSM;
        if (skill == null) return;
        if (!battle.Responded) {
            battle.Responded = true;
            if (show.GuardBeat == StormGuard.Clash) {
                if (!InStitchStance(hero) || Time.time - _stitchStarted >= StormGuard.Window) {
                    SendStormReport(new(show.Token, _stitchSerial, GuardSignal.Abort, default, default));
                    return;
                }
                if (battle.Side > 0f) hero.FaceRight();
                else hero.FaceLeft();
                skill.SendEvent("PARRIED");
                if (skill.ActiveStateName != "Parry Clash") {
                    SendStormReport(new(show.Token, _stitchSerial, GuardSignal.Abort, default, default));
                    return;
                }
                hero.cState.parrying = false;
                hero.cState.parryAttack = true;
                SendStormReport(new(show.Token, _stitchSerial, GuardSignal.Confirm, default, default));
            }
            battle.Defended = true;
        }
        if (!battle.Defended) return;
        if (!battle.SentSlash && skill.ActiveStateName == "Parry Cross Slash") {
            battle.SentSlash = true;
            SendStormReport(new(show.Token, _stitchSerial, GuardSignal.Slash, default, ComboPoint(SilkHand(hero.gameObject))));
        }
        if (!battle.SentCatch && battle.SentSlash && skill.ActiveStateName == "Parry Catch") {
            battle.SentCatch = true;
            FinishStitch(hero, ComboVector(show.D), battle.Side);
            SendStormReport(new(show.Token, _stitchSerial, GuardSignal.Catch, default, ComboPoint(SilkHand(hero.gameObject))));
        }
    }

    private void FinishStitch(HeroController hero, Vector2 target, float side) {
        if (!TryTetherBody(hero, out var origin, out var offset, out var size)) return;
        if ((target.x - origin.x) * side <= 0f || Mathf.Abs(origin.y - target.y) > 4f) return;
        var end = new Vector2(target.x + side * 3.1f, origin.y);
        if (Mathf.Abs(end.x - origin.x) > 13.5f || !SafeTetherLanding(hero, end) ||
            SweepTether(hero, end + offset, end + offset, size) != TetherClearance.Clear) return;
        var filter = new ContactFilter2D().NoFilter();
        Physics2D.BoxCast(origin + offset, size, 0f, Vector2.right * side, filter, _tetherHits, Mathf.Abs(end.x - origin.x));
        foreach (var hit in _tetherHits) {
            var shape = hit.collider;
            if (shape == null || shape.transform.IsChildOf(hero.transform) ||
                shape.GetComponentInParent<HealthManager>() != null) continue;
            if (TetherObstacle(hero, shape) != TetherClearance.Clear) return;
        }
        var position = hero.transform.position;
        position.x = end.x;
        hero.transform.position = position;
        hero.rb2d.position = end;
        if (side > 0f) hero.FaceLeft();
        else hero.FaceRight();
        hero.rb2d.linearVelocity = Vector2.right * (side * 6.45f);
        Physics2D.SyncTransforms();
    }

    private void StrikeStorm(ComboEffect fx) {
        var guard = fx.Guard!;
        var show = fx.Show;
        if (guard.Done || show.GuardBeat < StormGuard.Catch || show.GuardBeat >= StormGuard.Final) return;
        var damage = StormGuard.NextDamage(show.GuardBeat, Time.time - guard.Caught);
        if (damage == 0) return;
        var target = guard.Target;
        if (target == null || !LiveParryEnemy(target) || target.IsInvincible) {
            guard.Done = true;
            return;
        }
        var point = GuardCentre(target);
        if ((point - ComboVector(show.D)).sqrMagnitude > 4f * 4f ||
            !ClearGuardLine(guard.Contact, point)) {
            guard.Done = true;
            return;
        }
        var hp = target.hp;
        if (!SilkStrike(HeroController.instance, target, damage, guard.Pivot.x) ||
            target != null && !target.isDead && target.hp >= hp) {
            guard.Done = true;
            return;
        }
        SendCombo(show with { GuardBeat = show.GuardBeat + 1, D = ComboPoint(point) }, fx.Pair);
    }

    private bool TickStormGuard(ComboEffect fx, GameObject caster, GameObject defender) {
        var guard = fx.Guard!;
        var show = fx.Show;
        var time = Time.time;
        var now = Time.unscaledTime;
        if (show.Phase == ComboPhase.Live) {
            if (time - fx.Started >= StormGuard.Window || !GuardConnected(show, caster, defender) ||
                fx.Pair is { } pair && (pair.Cancelled || !(pair.A.Storming || pair.B.Storming))) {
                if (_comboHost) StopStormGuard(fx);
                else {
                    if (show.Second == ComboWire.Self && show.SecondCast == _stitchSerial) RestoreStitch();
                    fx.View.Clear();
                    return time - fx.Started < StormGuard.Window + .3f;
                }
            } else if (show.Second == ComboWire.Self && show.SecondCast == _stitchSerial) {
                if (_earlyStitch is { } report && report.Serial == _stitchSerial) {
                    _earlyStitch = null;
                    SendStormReport(report with { Token = show.Token });
                } else {
                    ExtendStitch(fx);
                }
            }
        }
        if (fx.Show.Phase == ComboPhase.Burst) {
            if (time - fx.Started > StormGuard.BurstTime || guard.Caught > 0f && time - guard.Caught > .72f)
                return false;
            if (_comboHost && fx.Show.GuardBeat == StormGuard.Clash && now - guard.Clashed > .55f) {
                StopStormGuard(fx);
                return false;
            }
            DriveStitch(fx, HeroController.instance);
            if (_comboHost) StrikeStorm(fx);
        }
        show = fx.Show;
        if (show.Phase == ComboPhase.Stop && (guard.Clashed != 0f || time - guard.Closed >= .25f)) return false;
        var burst = show.Phase == ComboPhase.Burst;
        var pivot = burst ? guard.Pivot : (Vector2) SilkHand(defender);
        var side = burst ? guard.Side : -Mathf.Sign(defender.transform.localScale.x);
        var clash = burst ? Mathf.Max(0f, now - guard.Clashed) : -1f;
        fx.View.DrawStormGuard(caster, defender, new StormGuardPose(SilkHand(caster), pivot, guard.Contact,
            guard.Exit, ComboVector(show.D), side, time - guard.Opened, clash,
            guard.Slashed == 0f ? -1f : now - guard.Slashed, guard.Caught == 0f ? -1f : time - guard.Caught,
            guard.Cut == 0f ? -1f : time - guard.Cut, burst ? clash : guard.Closed == 0f ? -1f : time - guard.Closed,
            show.Mask == 1, Mathf.Max(0, show.GuardBeat - StormGuard.Catch)));
        return true;
    }
}
