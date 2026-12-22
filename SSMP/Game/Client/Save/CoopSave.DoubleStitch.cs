using System;
using System.Collections.Generic;
using HutongGames.PlayMaker.Actions;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;
using Point = System.Numerics.Vector2;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly record struct PaleBlade(DamageEnemies Blade, Rigidbody2D Body, ulong Serial, int Index, float Until,
        NailApproach Approach = default);
    private readonly List<PaleBlade> _paleBlades = [];
    private readonly NailInbox<HealthManager> _nailInbox = new();

    internal void OnPaleNails(SpawnObjectFromGlobalPool[] spawns) {
        if (!ComboReady) return;
        var now = Time.unscaledTime;
        _comboNailsPending = false;
        _comboCasting = ComboAction.Silk;
        _comboCastingSerial = ++_comboCastId;
        var link = ActionSettings().CoopCrossSilk ? WebPartner(ComboWire.Self) : null;
        var hero = HeroController.instance;
        var input = new ComboInput(ComboAction.Silk, GuardClock.RunId, _comboCastingSerial, now,
            ComboPoint(SilkHand(hero.gameObject)), hero.cState.facingRight) { LinkPair = link?.Pair };
        var found = false;
        for (var i = 0; i < spawns.Length; i++) {
            var nail = spawns[i].storeObject?.Value;
            if (nail == null || !nail.TryGetComponent<Rigidbody2D>(out var body) ||
                nail.FindGameObjectInChildren("Enemy Damager")?.GetComponent<DamageEnemies>() is not { } blade ||
                RemoteAttackComponent.IsRemoteAttack(blade.gameObject)) continue;
            _paleBlades.RemoveAll(item => item.Blade == blade);
            _paleBlades.Add(new(blade, body, input.Serial, i + 1, now + DoubleStitch.Lifetime));
            found = true;
        }
        PublishCombo(input with { Nails = found }, link);
    }

    internal void TrackNail(DamageEnemies attack, GameObject target) {
        if (_paleBlades.Count == 0 || target == null) return;
        try {
            for (var i = 0; i < _paleBlades.Count; i++) {
                var nail = _paleBlades[i];
                if (nail.Blade != attack || nail.Body == null || Time.unscaledTime > nail.Until) continue;
                var direction = nail.Body.linearVelocity.normalized;
                if (direction.sqrMagnitude >= .99f && target.GetComponentInParent<HealthManager>() is { } part) {
                    _paleBlades[i] = nail with {
                        Approach = new(part.GetInstanceID(), Time.frameCount, ComboPoint(direction))
                    };
                }
                return;
            }
        } catch (Exception error) {
            ComboFailure(error);
        }
    }

    internal NailContact? SampleNail(DamageEnemies attack, HealthManager part) {
        if (_paleBlades.Count == 0) return null;
        try {
            foreach (var nail in _paleBlades) {
                if (nail.Blade != attack || nail.Body == null || Time.unscaledTime > nail.Until || !ComboReady) continue;
                var flight = nail.Approach.Resolve(part.GetInstanceID(), Time.frameCount,
                    ComboPoint(nail.Body.linearVelocity.normalized));
                if (!(flight.LengthSquared() >= .99f)) return null;
                var bounds = attack.TryGetComponent<Collider2D>(out var blade) && blade.isActiveAndEnabled
                    ? blade.bounds : new UnityEngine.Bounds(nail.Body.position, Vector3.zero);
                var target = NailTarget(part, bounds.center, bounds.extents.magnitude + DoubleStitch.Radius);
                if (!LiveTarget(target)) return null;
                return new(GuardClock.RunId, nail.Serial, CoopHits.LocalStrikeNumber, nail.Index,
                    ComboPoint(target.Point), flight);
            }
        } catch (Exception error) {
            ComboFailure(error);
        }
        return null;
    }

    internal void OnNailWound(HealthManager part, CoopHitUpdate update, NailContact? local) {
        try {
            if (!ComboSession || part == null || update.Strike == 0) return;
            var now = Time.unscaledTime;
            if (local is { } hit) {
                if (update.Strike != hit.Strike) return;
                _paleBlades.RemoveAll(n => n.Serial == hit.Serial && n.Index == hit.Index);
                if (_comboHost) {
                    _nailInbox.Confirm(ComboWire.Self, hit.Strike, part, now);
                    _nailInbox.Report(ComboWire.Self, hit, now);
                } else {
                    update.Tag = NailContact.Name;
                    SendToRoomMembers(hit.Packet(_checkKey, _visitRoom, _visit, now));
                }
            } else if (_comboHost) {
                _nailInbox.Confirm(update.PlayerId, update.Strike, part, now);
            }
        } catch (Exception error) {
            ComboFailure(error);
        }
    }

    private void TickPaleNails(bool playing, float now) {
        for (var i = _paleBlades.Count - 1; i >= 0; --i) {
            var nail = _paleBlades[i];
            if (!playing || nail.Body == null || !nail.Body.gameObject.activeInHierarchy || now > nail.Until)
                _paleBlades.RemoveAt(i);
        }
        if (_comboHost && _nailInbox.HasEntries) _nailInbox.Tick(now, ResolveNail);
    }

    private LanceContact NailTarget(HealthManager part, Vector2 point, float radius) {
        FindComboShapes(point, point, radius);
        var target = default(LanceContact);
        foreach (var shape in _comboShapes) {
            if (!ComboEnemy(shape, out var struck, out var enemy) || struck != part) continue;
            var closest = shape.ClosestPoint(point);
            var distance = Vector2.Distance(closest, point);
            if (target.Shape == null || distance < target.Distance) target = new(enemy, part, closest, distance, shape);
        }
        _comboShapes.Clear();
        return target;
    }

    private bool ResolveNail(ushort peer, NailContact hit, float at, HealthManager part) {
        if (part == null || !part.isActiveAndEnabled || part.isDead || part.IsInvincible) return true;
        var point = ComboVector(hit.Point);
        var target = NailTarget(part, point, DoubleStitch.Radius);
        if (!LiveTarget(target)) return true;
        var centre = ComboPoint(target.Shape.bounds.center);
        if (_combos.PairNail(peer, hit, at, centre, ComboRelation, Eye, out var waiting) is not { } pair)
            return !waiting || Time.unscaledTime - at > .2f;
        var show = new ComboShow(Guid.NewGuid(), ComboForm.DoubleStitch, ComboPhase.Live, 0,
            peer, pair.B.Peer, hit.Serial, pair.B.Start.Serial, pair.Entry, hit.Point, hit.Direction, centre,
            DoubleStitch.Radius, DoubleStitch.Delay) { StitchIndex = hit.Index, StitchTarget = target.Enemy.GetInstanceID() };
        StopReplacedWebs(show);
        SendCombo(show, pair, nail: target, age: Mathf.Max(0f, Time.unscaledTime - at));
        return true;

        Point? Eye(ComboCast wind) {
            if (!ComboActor(wind.Peer, out var actor) || !StillCastingStorm(wind.Peer)) return null;
            var origin = (Vector2) SilkHand(actor);
            return ClearGuardLine(origin, point) ? ComboPoint(origin) : null;
        }
    }

    private void FinishDoubleStitch(ComboEffect fx, ComboPair pair, GameObject caster, float age) {
        var show = fx.Show;
        var target = fx.NailTarget;
        var wind = (Vector2) SilkHand(caster);
        var point = ComboVector(show.B);
        if (LiveTarget(target) && StillCastingStorm(show.Second) &&
            DoubleStitch.CanHit(pair, age, (target.Shape.ClosestPoint(point) - point).sqrMagnitude) &&
            ClearGuardLine(wind, point) &&
            StrikeLance(target, DoubleStitch.Damage(show.StitchIndex), wind.x)) {
            SendCombo(show with { Phase = ComboPhase.Burst, Duration = DoubleStitch.Fade }, null);
        } else {
            SendCombo(show with { Phase = ComboPhase.Stop }, null);
        }
    }
}
