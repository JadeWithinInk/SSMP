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

    private Vector2? StrikeCombo(ComboForm form, Vector2 a, Vector2 b, float radius, int damage, Guid token,
        bool burst = false) {
        var hero = HeroController.SilentInstance;
        var delta = b - a;
        var length = delta.magnitude;
        if (hero == null || IsSceneHost?.Invoke() != true || !float.IsFinite(length) ||
            !float.IsFinite(radius) || radius <= 0f || token == Guid.Empty) return null;
        var centre = (a + b) * .5f;
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(1 << (int) PhysLayers.ENEMIES);
        if (length > 0f) {
            Physics2D.OverlapCapsule(centre, new Vector2(length + 2f * radius, 2f * radius),
                CapsuleDirection2D.Horizontal, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, filter, _comboShapes);
        } else {
            Physics2D.OverlapCircle(a, radius, filter, _comboShapes);
        }
        _comboTargets.Clear();
        foreach (var shape in _comboShapes) {
            if (shape == null) continue;
            var part = shape.GetComponentInParent<HealthManager>();
            if (part == null || !part.isActiveAndEnabled || part.isDead || part.IsInvincible) continue;
            var owner = OwnCreatures.OwningHealth(part);
            var enemy = owner != null && owner.TryGetComponent<HealthManager>(out var main)
                ? main : part.sendDamageTo != null ? part.sendDamageTo : part;
            var obj = enemy.gameObject;
            if (obj.scene.name != _visitRoom && OwnCreatures.PathOf(obj)?.Scene != _visitRoom ||
                PersonalPlaces.Contains(obj) || OwnCreatures.FightsCreatures(obj)) continue;
            var origin = a;
            if (form == ComboForm.Web && length > 0f) {
                var along = Vector2.Dot((Vector2) shape.bounds.center - a, delta) / delta.sqrMagnitude;
                origin += delta * Mathf.Clamp01(along);
            }
            var point = shape.ClosestPoint(origin);
            if (form == ComboForm.Pierce && !PierceReachable(a, delta, point)) continue;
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
            if (form != ComboForm.Cocoon && (damage <= 0 || !SilkStrike(hero, hit.Part, damage, a.x) ||
                    enemy != null && !enemy.isDead && enemy.hp >= before)) continue;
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
