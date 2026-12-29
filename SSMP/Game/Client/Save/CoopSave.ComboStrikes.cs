using System;
using System.Collections.Generic;
using GlobalEnums;
using SSMP.Game.Client.Entity;
using SSMP.Ui;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly Dictionary<Guid, WebContacts> _webContacts = [];
    private readonly List<Vector2> _webHits = new(4);
    private readonly List<Collider2D> _comboShapes = [];
    private readonly Dictionary<HealthManager, (HealthManager Part, Vector2 Point)> _comboTargets = [];

    private void EndComboStrikes(Guid token) => _webContacts.Remove(token);

    private void FindComboShapes(Vector2 a, Vector2 b, float radius) {
        var delta = b - a;
        var length = delta.magnitude;
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(1 << (int) PhysLayers.ENEMIES);
        if (length > 0f) {
            Physics2D.OverlapCapsule((a + b) * .5f, new Vector2(length + 2f * radius, 2f * radius),
                CapsuleDirection2D.Horizontal, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, filter, _comboShapes);
        } else {
            Physics2D.OverlapCircle(a, radius, filter, _comboShapes);
        }
    }

    private bool ComboEnemy(Collider2D shape, out HealthManager part, out HealthManager enemy) {
        part = enemy = null!;
        if (shape == null) return false;
        part = shape.GetComponentInParent<HealthManager>();
        if (part == null || !part.isActiveAndEnabled || part.isDead || part.IsInvincible) return false;
        var owner = OwnCreatures.OwningHealth(part);
        enemy = owner != null && owner.TryGetComponent<HealthManager>(out var main)
            ? main : part.sendDamageTo != null ? part.sendDamageTo : part;
        var obj = enemy.gameObject;
        return (obj.scene.name == _visitRoom || OwnCreatures.PathOf(obj)?.Scene == _visitRoom) &&
            !PersonalPlaces.Contains(obj) && !OwnCreatures.FightsCreatures(obj);
    }

    private bool TouchesSpin(Collider2D shape, Vector2 centre, float age, bool right, out Vector2 point) {
        var angle = PierceSpin.Angle(age);
        // Limit the narrow phase to the visible half-turn. Check terrain from the carrier.
        for (var i = 0; i <= 16; i++) {
            var t = angle + Mathf.PI * (i / 16f - .5f);
            var edge = centre + new Vector2((right ? 1f : -1f) * Mathf.Cos(t), Mathf.Sin(t)) * PierceSpin.Radius;
            point = shape.ClosestPoint(edge);
            if ((point - edge).sqrMagnitude <= PierceSpin.Margin * PierceSpin.Margin &&
                PierceReachable(centre, Vector2.zero, point)) return true;
        }
        point = default;
        return false;
    }

    private Vector2? StrikeCombo(ComboForm form, Vector2 a, Vector2 b, float radius, int damage, Guid token,
        bool burst = false, PierceSpin? spin = null, float spinAge = 0f, bool right = true) {
        var hero = HeroController.SilentInstance;
        var delta = b - a;
        var length = delta.magnitude;
        if (hero == null || IsSceneHost?.Invoke() != true || !float.IsFinite(length) ||
            !float.IsFinite(radius) || radius <= 0f || token == Guid.Empty) return null;
        FindComboShapes(a, b, radius);
        _comboTargets.Clear();
        foreach (var shape in _comboShapes) {
            if (!ComboEnemy(shape, out var part, out var enemy)) continue;
            var origin = a;
            if (form is (ComboForm.Web or ComboForm.Pierce) && length > 0f) {
                var along = Vector2.Dot((Vector2) shape.bounds.center - a, delta) / delta.sqrMagnitude;
                origin += delta * Mathf.Clamp01(along);
            }
            Vector2 point;
            if (spin != null) {
                if (spin.Damage(enemy.GetInstanceID(), spinAge) == 0 ||
                    !TouchesSpin(shape, a, spinAge, right, out point)) continue;
            } else {
                point = shape.ClosestPoint(origin);
                if (form == ComboForm.Pierce && !PierceReachable(a, delta, point)) continue;
            }
            if (!_comboTargets.TryGetValue(enemy, out var previous) ||
                (point - a).sqrMagnitude < (previous.Point - a).sqrMagnitude) {
                _comboTargets[enemy] = (part, point);
            }
        }
        _comboShapes.Clear();
        WebContacts? web = null;
        if (form == ComboForm.Web && !_webContacts.TryGetValue(token, out web)) {
            _webContacts[token] = web = new WebContacts();
        }
        var snare = length > 0f && form is (ComboForm.Web or ComboForm.Sever) && ActionSettings().CoopCrossSilk;
        var move = form is ComboForm.Sever or ComboForm.Cocoon ||
            !burst && form is ComboForm.Storm or ComboForm.Corridor;
        Vector2? nearest = null;
        foreach (var (enemy, hit) in _comboTargets) {
            if (enemy == null || hit.Part == null || !enemy.isActiveAndEnabled || enemy.isDead || enemy.hp <= 0 ||
                web != null && !web.Enter(enemy.GetInstanceID(), Time.time)) continue;
            var before = enemy.hp;
            var id = spin == null ? 0 : enemy.GetInstanceID();
            var amount = spin?.Damage(id, spinAge) ?? damage;
            if (form != ComboForm.Cocoon && (amount <= 0 || !SilkStrike(hero, hit.Part, amount, a.x) ||
                    enemy != null && !enemy.isDead && enemy.hp >= before)) continue;
            spin?.Confirm(id, spinAge);
            if (web != null && _webHits.Count < 4) _webHits.Add(hit.Point);
            if (!nearest.HasValue || (hit.Point - a).sqrMagnitude < (nearest.Value - a).sqrMagnitude) {
                nearest = hit.Point;
            }
            if (enemy == null || enemy.isDead || enemy.hp <= 0 || !enemy.isActiveAndEnabled) continue;
            if (snare) TrySilkCapture(enemy, token, a, b, web != null);
            if (move) MoveComboTarget(enemy, form, a, delta);
        }
        _comboTargets.Clear();
        return nearest;
    }

    private bool PierceReachable(Vector2 origin, Vector2 path, Vector2 point) {
        var along = Vector2.Dot(point - origin, path);
        if (along < 0f) return false;
        var start = path.sqrMagnitude > 0f ? origin + path * Mathf.Clamp01(along / path.sqrMagnitude) : origin;
        if ((point - start).sqrMagnitude < .0001f) return true;
        Physics2D.Linecast(start, point, new ContactFilter2D().NoFilter(), _silkHits);
        foreach (var hit in _silkHits) {
            if (hit.collider != null && BlocksSilk(hit.collider)) return false;
        }
        return true;
    }

    private readonly record struct LanceContact(HealthManager Enemy, HealthManager Part, Vector2 Point,
        float Distance, Collider2D Shape);

    private readonly record struct LanceShape(Collider2D Shape, HealthManager Enemy, Vector2 Offset, Vector2 Extent,
        float Angle);

    private readonly record struct LanceScore(HealthManager? Main, bool Boss, int Count, float Error, float Angle) {
        internal bool Beats(LanceScore other) {
            if (Boss != other.Boss) return Boss;
            if (Count != other.Count) return Count > other.Count;
            if (Mathf.Abs(Error - other.Error) > .00001f) return Error < other.Error;
            return Mathf.Abs(Angle) < Mathf.Abs(other.Angle);
        }
    }

    private readonly List<Collider2D> _lanceInside = [];
    private readonly List<LanceShape> _lanceShapes = [];
    private readonly Dictionary<HealthManager, bool> _lanceBosses = [];
    private readonly Dictionary<HealthManager, (float Error, float Along)> _lanceScores = [];
    private readonly Dictionary<HealthManager, LanceContact> _lanceNearest = [];

    private static bool StopsLance(Collider2D shape) =>
        shape != null && !shape.CompareTag("Piercable Terrain") && BlocksSilk(shape);

    private float LanceClear(Vector2 origin, Vector2 axis, float range) {
        if (range <= 0f) return 0f;
        var filter = new ContactFilter2D().NoFilter();
        filter.SetLayerMask(~((1 << (int) PhysLayers.ENEMIES) | (1 << (int) PhysLayers.PLAYER) |
            (1 << (int) PhysLayers.HERO_BOX)));
        Physics2D.OverlapPoint(origin, filter, _lanceInside);
        foreach (var shape in _lanceInside) {
            if (StopsLance(shape)) return 0f;
        }
        Physics2D.Linecast(origin, origin + axis * range, filter, _silkHits);
        foreach (var hit in _silkHits) {
            if (StopsLance(hit.collider)) range = Mathf.Min(range, hit.distance);
        }
        return range;
    }

    private bool LanceTouch(Collider2D shape, Vector2 origin, Vector2 axis, float from, float to,
        float limit, out Vector2 point) {
        point = default;
        const float radius = SpiralLance.Radius;
        for (var x = from; x <= to;) {
            var centre = origin + axis * x;
            var closest = shape.ClosestPoint(centre);
            var gap = (closest - centre).magnitude - radius;
            if (gap <= 0f) {
                var path = closest - origin;
                var distance = Vector2.Dot(path, axis);
                if (distance >= 0f && distance <= limit + .001f &&
                    LanceClear(origin, path.normalized, path.magnitude) + .001f >= path.magnitude) {
                    point = closest;
                    return true;
                }
            }
            if (x >= to) break;
            x = Mathf.Min(to, x + Mathf.Max(.08f, gap));
        }
        return false;
    }

    private LanceScore ScoreLance(Vector2 origin, Vector2 axis, float angle, float range, bool exact) {
        _lanceScores.Clear();
        var x = Mathf.Abs(axis.x);
        var y = Mathf.Abs(axis.y);
        foreach (var candidate in _lanceShapes) {
            var delta = candidate.Offset;
            var ext = candidate.Extent;
            var along = Vector2.Dot(delta, axis);
            var reach = x * ext.x + y * ext.y + SpiralLance.Radius;
            var lateral = Mathf.Abs(delta.x * axis.y - delta.y * axis.x);
            var width = y * ext.x + x * ext.y;
            if (along <= 0 || along - reach > range || lateral > width + SpiralLance.Radius) continue;
            if (exact && !LanceTouch(candidate.Shape, origin, axis, Mathf.Max(0, along - reach),
                Mathf.Min(range, along + reach), range, out _)) continue;
            var miss = lateral / Mathf.Max(.45f, width);
            if (!_lanceScores.TryGetValue(candidate.Enemy, out var best) || miss < best.Error)
                _lanceScores[candidate.Enemy] = (miss, along);
        }
        HealthManager? main = null;
        var boss = false;
        var farthest = 0f;
        var error = .000015f * angle * angle;
        foreach (var (enemy, hit) in _lanceScores) {
            var priority = _lanceBosses[enemy];
            error += (priority ? 8f : 1f) * hit.Error * hit.Error;
            if (boss && !priority || boss == priority && hit.Along <= farthest) continue;
            main = enemy;
            boss = priority;
            farthest = hit.Along;
        }
        return new(main, boss, _lanceScores.Count, error, angle);
    }

    private (Vector2 Axis, float Range, HealthManager? Main) AimLance(Vector2 origin, float side, float range) {
        var direction = Vector2.right * side;
        var limit = LanceClear(origin, direction, range);
        var best = default(LanceScore);
        FindComboShapes(origin, origin, range + SpiralLance.Radius);
        _lanceShapes.Clear();
        _lanceBosses.Clear();
        foreach (var shape in _comboShapes) {
            if (shape == null) continue;
            var bounds = shape.bounds;
            var offset = (Vector2) bounds.center - origin;
            var angle = Mathf.Atan2(offset.y, side * offset.x) * Mathf.Rad2Deg;
            if (side * offset.x <= 0f || Mathf.Abs(angle) > SpiralLance.AngleLimit ||
                !ComboEnemy(shape, out _, out var enemy) || !enemy.isActiveAndEnabled || enemy.isDead || enemy.hp <= 0)
                continue;
            if (!_lanceBosses.ContainsKey(enemy)) _lanceBosses[enemy] = EnemyHealthBars.IsBoss(enemy);
            _lanceShapes.Add(new(shape, enemy, offset, bounds.extents, angle));
        }
        _comboShapes.Clear();
        foreach (var shape in _lanceShapes) Consider(shape.Angle);
        if (_lanceShapes.Count != 0) {
            for (var angle = -SpiralLance.AngleLimit; angle <= SpiralLance.AngleLimit; angle += .25f)
                Consider(angle);
        }
        _lanceShapes.Clear();
        _lanceBosses.Clear();
        _lanceScores.Clear();
        return (direction, limit, best.Main);

        void Consider(float angle) {
            var rad = angle * Mathf.Deg2Rad;
            var axis = new Vector2(side * Mathf.Cos(rad), Mathf.Sin(rad));
            if (!ScoreLance(origin, axis, angle, range, false).Beats(best)) return;
            var stop = LanceClear(origin, axis, range);
            if (stop < .01f) return;
            var score = ScoreLance(origin, axis, angle, stop, true);
            if (!score.Beats(best)) return;
            direction = axis;
            limit = stop;
            best = score;
        }
    }

    private void CollectLanceHits(Vector2 origin, Vector2 axis, float from, float to, float limit,
        List<LanceContact> output) {
        output.Clear();
        limit = LanceClear(origin, axis, limit);
        to = Mathf.Min(to, limit);
        if (from >= to) return;
        FindComboShapes(origin + axis * from, origin + axis * to, SpiralLance.Radius);
        _lanceNearest.Clear();
        foreach (var shape in _comboShapes) {
            if (!ComboEnemy(shape, out var part, out var enemy) ||
                Vector2.Dot((Vector2) shape.bounds.center - origin, axis) <= 0f ||
                !LanceTouch(shape, origin, axis, from, to, limit, out var point)) continue;
            var distance = Vector2.Dot(point - origin, axis);
            if (!_lanceNearest.TryGetValue(enemy, out var prior) || distance < prior.Distance)
                _lanceNearest[enemy] = new(enemy, part, point, distance, shape);
        }
        _comboShapes.Clear();
        foreach (var hit in _lanceNearest.Values) output.Add(hit);
        _lanceNearest.Clear();
        output.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
    }

    private void MoveComboTarget(HealthManager enemy, ComboForm form, Vector2 start, Vector2 delta) {
        if (_silkTraps.ContainsKey(enemy) || form == ComboForm.Cocoon && enemy.IsInvincible ||
            !enemy.TryGetComponent<Rigidbody2D>(out var body) || !body.simulated ||
            body.bodyType != RigidbodyType2D.Dynamic || EnemyHealthBars.IsBoss(enemy)) return;
        var speed = body.linearVelocity;
        if (form == ComboForm.Sever) {
            if (body.gravityScale > 0f) body.linearVelocity = new Vector2(speed.x, Mathf.Max(10f, speed.y));
        } else if (form == ComboForm.Cocoon) {
            var side = body.position.x < start.x + delta.x * .5f ? -1f : 1f;
            body.linearVelocity = new Vector2(side * 10f, Mathf.Max(3f, speed.y));
        } else {
            var t = delta.sqrMagnitude > 0f
                ? Mathf.Clamp01(Vector2.Dot(body.position - start, delta) / delta.sqrMagnitude) : 0f;
            var toward = start + delta * t - body.position;
            body.linearVelocity = Vector2.MoveTowards(speed, Vector2.ClampMagnitude(toward * 4f, 6f), 3f);
        }
    }
}
