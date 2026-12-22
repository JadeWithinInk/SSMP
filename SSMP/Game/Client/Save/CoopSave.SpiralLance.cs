using System;
using System.Collections.Generic;
using UnityEngine;
using Point = System.Numerics.Vector2;

namespace SSMP.Game.Client.Save;

internal readonly record struct LancePose(Vector2 Origin, Vector2 Eye, Vector2 Entry, Vector2 Axis,
    Vector2 Tip, Vector2 Tail, Vector2 Contact, float Age, float Drive, float Duration, float Pause,
    float DrillAge, float ReleaseAge, float PulseAge, bool Solid, bool Locked, int Steps);

internal partial class CoopSave {
    private sealed class LanceAttack(int power, HealthManager? primary) {
        internal readonly int Power = power;
        internal readonly HealthManager? Primary = primary;
        internal readonly HashSet<int> Hit = [];
        internal LanceContact Target;
        internal float Travelled;
    }

    private readonly List<LanceContact> _lanceContacts = [];

    private static DamageEnemies? LanceDamager(GameObject actor) {
        var root = actor.transform.Find("Special Attacks/Needle Throw");
        if (root == null) return null;
        foreach (var part in root.GetComponentsInChildren<DamageEnemies>(true)) {
            if (part.name == "Needle Damage") return part;
        }
        return null;
    }

    private bool LanceOpen(ComboCast spear, ComboCast storm, Point entry) {
        var start = ComboVector(spear.Start.Position);
        var eye = SpearFlight.EntryEye(spear, storm, entry);
        var end = ComboVector(SpiralLance.Origin(spear.Start.Position, eye));
        var path = end - ComboVector(entry);
        var side = spear.Start.Right ? Vector2.right : Vector2.left;
        var distance = Mathf.Abs(entry.X - start.x);
        return LanceClear(start, side, distance) >= distance && LanceClear(end, side, .01f) >= .01f &&
            LanceClear(ComboVector(entry), path.normalized, path.magnitude) >= path.magnitude &&
            LanceDamager(HeroController.instance.gameObject) is { damageDealt: > 0 };
    }

    private LanceAttack? BeginLance(ref ComboShow show, Point entry) {
        var template = LanceDamager(HeroController.instance.gameObject);
        if (template == null || template.damageDealt <= 0) return null;
        var origin = ComboVector(SpiralLance.Origin(show.A, show.B));
        var gap = origin.x - show.A.X;
        var reach = SpiralLance.Reach - Mathf.Abs(gap);
        var (axis, range, main) = AimLance(origin, Mathf.Sign(gap), reach);
        if (range < .01f) return null;
        var span = 19.74f;
        if (template.TryGetComponent<BoxCollider2D>(out var blade)) {
            var measured = Mathf.Abs(blade.size.x * blade.transform.lossyScale.x);
            if (measured is > 1f and <= 10f) span = measured * 3f;
        }
        show = show with {
            C = entry,
            D = ComboPoint(origin + axis * range),
            Lance = new(span, main != null, range < reach - .001f)
        };
        return new LanceAttack(Mathf.RoundToInt(template.damageDealt * 2.2f), main);
    }

    private void UpdateLance(ComboEffect fx, ComboShow show, float latency) {
        var prior = fx.Show;
        if (prior.Form != show.Form || prior.First != show.First || prior.Second != show.Second ||
            prior.FirstCast != show.FirstCast || prior.SecondCast != show.SecondCast ||
            prior.A != show.A || prior.B != show.B || prior.C != show.C || prior.D != show.D ||
            !show.Lance.Follows(prior.Lance)) return;
        fx.Show = show;
        ShowLanceContact(fx, show, prior.Lance.Steps, latency);
    }

    private void ShowLanceContact(ComboEffect fx, ComboShow show, int previousSteps, float latency) {
        var state = show.Lance;
        if (state.Pass is { } spot && latency < .225f) fx.View.LanceHit(ComboVector(spot), latency);
        if (state.Steps != 4 || previousSteps == 4 || latency + state.Age - state.Pulse > .12f) return;
        var origin = ComboVector(SpiralLance.Origin(show.A, show.B));
        var direction = (ComboVector(show.D) - origin).normalized;
        SilkComboView.PlayLanceBreak(origin + direction * state.Pin);
        if (Time.time < _nextImpactShake) return;
        _nextImpactShake = Time.time + .15f;
        try {
            var shake = GameCameras.SilentInstance?.cameraShakeFSM;
            if (shake != null && shake.ActiveStateName == RestingStateName) shake.SendEvent("AverageShake");
        } catch (Exception error) {
            ComboFailure(error);
        }
    }

    private static bool LiveTarget(LanceContact hit) =>
        hit.Enemy != null && hit.Enemy.isActiveAndEnabled && !hit.Enemy.isDead && hit.Enemy.hp > 0 &&
        hit.Part != null && hit.Part.isActiveAndEnabled && !hit.Part.isDead && !hit.Part.IsInvincible &&
        hit.Shape != null && hit.Shape.isActiveAndEnabled;

    private bool StrikeLance(LanceContact hit, int amount, float x) {
        if (!LiveTarget(hit) || amount <= 0 || IsSceneHost?.Invoke() != true) return false;
        var before = hit.Enemy.hp;
        return SilkStrike(HeroController.instance, hit.Part, amount, x) &&
            (hit.Enemy == null || hit.Enemy.isDead || hit.Enemy.hp < before);
    }

    private bool StillPinned(LanceContact hit, Vector2 origin, Vector2 axis, float pin) {
        if (!LiveTarget(hit)) return false;
        var tip = origin + axis * pin;
        var point = hit.Shape.ClosestPoint(tip);
        var path = point - origin;
        return (point - tip).sqrMagnitude <= SpiralLance.Radius * SpiralLance.Radius &&
            LanceClear(origin, path.normalized, path.magnitude) >= path.magnitude;
    }

    private void DrillLance(ComboEffect fx, LanceAttack attack, Vector2 origin, Vector2 axis, float age) {
        var state = fx.Show.Lance;
        var hit = attack.Target;
        if (StillPinned(hit, origin, axis, state.Pin)) {
            if (!state.Due(age)) return;
            if (StrikeLance(hit, SpiralLance.Damage(attack.Power, state.Steps), origin.x)) {
                state = state.Strike(age, state.Pin);
                if (LiveTarget(hit)) {
                    SendCombo(fx.Show with { Lance = state }, fx.Pair);
                    return;
                }
            }
        }
        SendCombo(fx.Show with { Lance = state.Release(age) }, fx.Pair);
    }

    private void PierceLance(ComboEffect fx, LanceAttack attack, Vector2 origin, Vector2 axis, float range,
        float distance, float age) {
        if (distance <= attack.Travelled) return;
        CollectLanceHits(origin, axis, attack.Travelled, distance, range, _lanceContacts);
        foreach (var hit in _lanceContacts) {
            if (!LiveTarget(hit) || !attack.Hit.Add(hit.Enemy.GetInstanceID())) continue;
            var primary = hit.Enemy == attack.Primary;
            var amount = primary ? SpiralLance.Damage(attack.Power, 0) : attack.Power;
            if (!StrikeLance(hit, amount, origin.x)) continue;
            var state = fx.Show.Lance;
            if (!primary) {
                SendCombo(fx.Show with { Lance = state with { Age = age, Pass = ComboPoint(hit.Point) } }, fx.Pair);
                continue;
            }
            attack.Target = hit;
            distance = Mathf.Clamp(hit.Distance + .4f, attack.Travelled, range);
            state = state.Strike(age, distance);
            if (!LiveTarget(hit)) state = state.Release(age);
            SendCombo(fx.Show with { Lance = state }, fx.Pair);
            break;
        }
        _lanceContacts.Clear();
        attack.Travelled = distance;
    }

    private void TickLance(ComboEffect fx, GameObject spear, GameObject caster, float age, int index) {
        var show = fx.Show;
        var origin = ComboVector(SpiralLance.Origin(show.A, show.B));
        var path = ComboVector(show.D) - origin;
        var range = path.magnitude;
        var axis = path.normalized;
        age = Mathf.Max(age, show.Lance.Age);
        var travel = SpiralLance.Sample(age, range, show.Lance);
        if (fx.Lance is { } attack) {
            if (fx.Pair is { Cancelled: true } && travel.Drive < 0) {
                SendCombo(show with { Phase = ComboPhase.Stop }, fx.Pair);
                return;
            }
            if (show.Lance.Drilling) DrillLance(fx, attack, origin, axis, age);
            else if (travel.Drive >= 0) PierceLance(fx, attack, origin, axis, range, travel.Tip, age);
            show = fx.Show;
            travel = SpiralLance.Sample(age, range, show.Lance);
        }
        var state = show.Lance;
        var elapsed = age - travel.Pause;
        var hold = Mathf.Max(0, travel.Drive - travel.Duration);
        if (hold > .47f) {
            RemoveCombo(index);
            return;
        }
        var head = travel.Tip;
        var fire = Mathf.Sign(axis.x);
        if (travel.Drive < 0) {
            var turn = Mathf.SmoothStep(0, 1, age / .082f);
            var angle = Mathf.Atan2(axis.y, Mathf.Abs(axis.x)) * turn;
            axis = new Vector2(fire * Mathf.Cos(angle), Mathf.Sin(angle));
            head = Mathf.Lerp(-2.45f, head, Mathf.SmoothStep(0, 1, age / .079f));
        }
        var gap = Mathf.Abs(origin.x - show.A.X);
        var tail = -Mathf.Lerp(gap - 1.3f, 3.1f, Mathf.SmoothStep(0, 1, elapsed / .22f));
        if (axis.y > .095f) tail = Mathf.Max(tail, -.94f / axis.y);
        tail = Mathf.Max(tail, head - Mathf.Min(state.Span, range + 1.7f));
        tail = Mathf.SmoothStep(tail, head, (hold - .092f) / .234f);
        fx.View.DrawLance(spear, caster, new LancePose(origin, ComboVector(show.B), ComboVector(show.C), axis,
            origin + axis * head, origin + axis * tail, origin + axis * state.Pin, age, travel.Drive, travel.Duration,
            travel.Pause, state.Steps == 0 ? -1f : age - state.Inserted, state.Released == 0 ? -1f : age - state.Released,
            age - state.Pulse, state.Solid, state.Locked, state.Steps));
    }
}
