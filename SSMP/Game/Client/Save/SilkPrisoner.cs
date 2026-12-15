using System;
using System.Collections.Generic;
using GlobalEnums;
using SSMP.Game.Client.Entity;
using SSMP.Ui;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopHits {
    internal static Action? HoldForSilk(GameObject creature) =>
        Still.HasTween(creature) ? null : new Still(creature).LetGo;
}

internal sealed class SilkPrisoner {
    private const float Clearance = .08f;
    private readonly HealthManager _enemy;
    private readonly Rigidbody2D _body;
    private readonly Collider2D _shape;
    private readonly Vector2 _start, _landing, _offset, _size;
    private readonly float _rotation;
    private readonly DamageHero[] _attacks;
    private readonly List<Collider2D> _overlaps = [];
    private readonly Lifetime _lifetime;
    internal Vector2 Foot => _landing + _offset - Vector2.up * (_size.y * .5f);
    private Action? _resume;

    private sealed class Lifetime : MonoBehaviour {
        internal SilkPrisoner? Current;
        private void OnDisable() => Current?.Release();
    }

    private static bool Flyer(HealthManager enemy, out Collider2D shape) {
        shape = null!;
        if (enemy == null || enemy.isDead || enemy.hp <= 0 || !enemy.isActiveAndEnabled || enemy.IsInvincible ||
            enemy.gameObject.layer != (int) PhysLayers.ENEMIES ||
            !enemy.TryGetComponent(out shape) || !shape.isActiveAndEnabled ||
            shape.attachedRigidbody is not { simulated: true } body || body.gameObject != enemy.gameObject ||
            body.bodyType == RigidbodyType2D.Static || body.constraints == RigidbodyConstraints2D.FreezeAll ||
            !EntityRegistry.TryGetEntry(enemy.gameObject, out var entry) || EnemyHealthBars.IsBoss(enemy)) return false;
        return entry.Type is EntityType.Aknid or EntityType.Mossmir or EntityType.Skullwing or
            EntityType.Beastfly or EntityType.WingedPilgrim or EntityType.WingedPilgrimBellbearer or
            EntityType.Skarrwing or EntityType.Fluttermite or EntityType.FlappingFertid or EntityType.WingedFurm or
            EntityType.SwampSquit or EntityType.SpitSquit or EntityType.ShellwoodGnat or EntityType.WoodWasp or
            EntityType.Drapefly or EntityType.Pendra or EntityType.Pendragor or EntityType.Kakri or EntityType.Yago;
    }

    private static bool InFlightArea(HealthManager enemy, Vector2 point) {
        if (!enemy.TryGetComponent<ConstrainPosition>(out var limit) || !limit.isActiveAndEnabled) return true;
        if (limit.localSpace && enemy.transform.parent != null) {
            point = enemy.transform.parent.InverseTransformPoint(new Vector3(point.x, point.y, enemy.transform.position.z));
        }
        return (!limit.constrainX || point.x >= limit.xMin && point.x <= limit.xMax) &&
               (!limit.constrainY || point.y >= limit.yMin && point.y <= limit.yMax);
    }

    internal static bool TryLand(HealthManager enemy, out Vector2 landing) {
        landing = default;
        if (!Flyer(enemy, out var shape)) return false;
        var start = (Vector2) enemy.transform.position;
        var size = (Vector2) shape.bounds.size;
        var center = (Vector2) shape.bounds.center;
        if (!(size.x > 0 && size.y > 0)) return false;
        var hit = Physics2D.BoxCast(center, size, 0f, Vector2.down, SilkSnareRules.MaxDepth, 1 << (int) PhysLayers.TERRAIN);
        if (!Floor(hit) || hit.distance < .3f) return false;
        var end = center + Vector2.down * (hit.distance - Clearance);
        if (!Supported(end, size) || !Clear(enemy, center, end, size, [])) return false;
        landing = new Vector2(start.x, start.y - hit.distance + Clearance);
        return InFlightArea(enemy, start) && InFlightArea(enemy, landing);
    }

    private static bool Floor(RaycastHit2D hit) =>
        hit.collider != null && !hit.collider.isTrigger && hit.normal.y >= .8f &&
        hit.rigidbody is null or { bodyType: RigidbodyType2D.Static } && !Unsafe(hit.collider);

    private static bool Supported(Vector2 center, Vector2 size) {
        var foot = center - Vector2.up * (size.y * .5f - .12f);
        var hit = Physics2D.Raycast(foot, Vector2.down, .35f, 1 << (int) PhysLayers.TERRAIN);
        return Floor(hit) && hit.distance >= .12f;
    }

    private static bool Unsafe(Collider2D c) =>
        c.TryGetComponent<DamageHero>(out var damage) && damage.isActiveAndEnabled &&
        damage.hazardType is not (HazardType.NON_HAZARD or HazardType.ENEMY or HazardType.EXPLOSION) ||
        c.GetComponentInParent<TransitionPoint>() != null || c.GetComponentInParent<SceneTransitionZoneBase>() != null ||
        c.GetComponentInParent<Gate>() != null || c.GetComponentInParent<TempGate>() != null ||
        c.GetComponentInParent<TimelineGate>() != null || c.TryGetComponent<RespawnTrigger>(out _) ||
        c.TryGetComponent<LavaBox>(out _) || c.TryGetComponent<SurfaceWaterRegion>(out _) ||
        c.TryGetComponent<AbyssWater>(out _) || c.TryGetComponent<MaggotRegion>(out _);

    private static bool Clear(HealthManager enemy, Vector2 a, Vector2 b, Vector2 size, List<Collider2D> hits) {
        var sweep = size + new Vector2(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
        Physics2D.OverlapBox((a + b) * .5f, sweep, 0f, new ContactFilter2D().NoFilter(), hits);
        foreach (var c in hits) {
            if (c.transform.IsChildOf(enemy.transform)) continue;
            if ((PhysLayers) c.gameObject.layer is PhysLayers.TERRAIN or PhysLayers.HERO_ONLY or PhysLayers.WATER ||
                Unsafe(c)) return false;
        }
        return true;
    }

    private SilkPrisoner(HealthManager enemy, Collider2D shape, Vector2 start, Vector2 landing, Lifetime lifetime) {
        _enemy = enemy;
        _shape = shape;
        _body = shape.attachedRigidbody;
        _start = start;
        _landing = landing;
        _offset = shape.bounds.center - enemy.transform.position;
        _size = shape.bounds.size;
        _rotation = _body.rotation;
        _attacks = enemy.GetComponentsInChildren<DamageHero>(true);
        _lifetime = lifetime;
    }

    internal static SilkPrisoner? Catch(HealthManager enemy, Vector2 start, Vector2 landing) {
        if (!(start.x == landing.x && start.y - landing.y is > 0f and <= SilkSnareRules.MaxDepth) ||
            !Flyer(enemy, out var shape) || !InFlightArea(enemy, start) || !InFlightArea(enemy, landing)) return null;
        var now = (Vector2) enemy.transform.position;
        if (!((start - now).sqrMagnitude <= 25f)) return null;
        if (!enemy.TryGetComponent<Lifetime>(out var lifetime)) lifetime = enemy.gameObject.AddComponent<Lifetime>();
        if (lifetime.Current != null) return null;
        var hold = new SilkPrisoner(enemy, shape, start, landing, lifetime);
        if (!Supported(landing + hold._offset, hold._size) ||
            !Clear(enemy, now + hold._offset, start + hold._offset, hold._size, hold._overlaps) ||
            !Clear(enemy, start + hold._offset, landing + hold._offset, hold._size, hold._overlaps)) return null;
        hold._resume = CoopHits.HoldForSilk(enemy.gameObject);
        if (hold._resume == null) return null;
        try {
            lifetime.Current = hold;
            enemy.OnDeath += hold.Release;
            if (hold.Move(start, 0f)) return hold;
        } catch {
            hold.Release();
            throw;
        }
        hold.Release();
        return null;
    }

    internal bool Move(Vector2 position, float tilt) {
        if (_resume == null || _enemy == null || _enemy.isDead || _enemy.hp <= 0 || !_enemy.isActiveAndEnabled ||
            _body == null || !_body.simulated || _shape == null || !_shape.isActiveAndEnabled ||
            !(Mathf.Abs(position.x - _start.x) <= .3f && position.y >= _landing.y - .03f &&
              position.y <= _start.y + .3f && Mathf.Abs(tilt) <= 60f) ||
            !InFlightArea(_enemy, position) || !Supported(_landing + _offset, _size) ||
            !Clear(_enemy, position + _offset, _landing + _offset, _size, _overlaps)) return false;
        foreach (var attack in _attacks) {
            if (attack != null && attack.isActiveAndEnabled && attack.transform.IsChildOf(_enemy.transform))
                attack.SetCooldown(.1f);
        }
        _body.linearVelocity = Vector2.zero;
        _body.angularVelocity = 0f;
        _body.position = position;
        _body.rotation = _rotation + tilt;
        return true;
    }

    internal void Release() {
        if (_resume == null) return;
        var resume = _resume;
        _resume = null;
        if (_lifetime != null && _lifetime.Current == this) _lifetime.Current = null;
        if (_enemy != null) _enemy.OnDeath -= Release;
        try {
            if (_body != null) _body.rotation = _rotation;
        } finally {
            resume();
        }
    }
}
