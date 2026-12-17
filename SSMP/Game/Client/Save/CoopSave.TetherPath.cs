using System.Collections.Generic;
using GlobalEnums;
using UnityEngine;
using Point = System.Numerics.Vector2;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly List<Collider2D> _tetherOverlaps = [];
    private readonly List<RaycastHit2D> _tetherHits = [];
    private readonly List<Point> _tetherRoute = [];

    private bool NeedlePath(HeroController hero, Vector2 target) {
        var anchor = hero.rb2d.position;
        TetherClearance Sweep(Point a, Point b) => SweepTether(hero, new Vector2(a.X, a.Y),
            new Vector2(b.X, b.Y), Vector2.one * .1f);
        return TetherRoute.TryPlan(new Point(target.x, target.y), new Point(anchor.x, anchor.y), Sweep, _tetherRoute);
    }

    private bool TryTetherPath(HeroController hero, Vector2 anchor, List<Vector2> points) {
        points.Clear();
        if (!TryTetherBody(hero, out var origin, out var offset, out var size)) return false;
        var start = new Point(origin.x, origin.y);
        var end = new Point(anchor.x, anchor.y);
        if (!TetherRoute.InReach(start, end) || GetGroundRightBelow(hero, anchor) is not { } ground ||
            IsTheRoomsHarm(ground)) return false;

        bool Safe(Point point) => SafeTetherLanding(hero, new Vector2(point.X, point.Y));
        TetherClearance Sweep(Point a, Point b) => SweepTether(hero, new Vector2(a.X, a.Y) + offset,
            new Vector2(b.X, b.Y) + offset, size);
        if (!TetherRoute.TryPull(start, end, Sweep, Safe, _tetherRoute, ActionSettings().CoopHandhold)) return false;
        foreach (var point in _tetherRoute) points.Add(new Vector2(point.X, point.Y));
        return true;
    }

    private bool SafeTetherLanding(HeroController hero, Vector2 landing) {
        if (hero == null || hero.rb2d == null || !hero.TryGetComponent<Collider2D>(out var body) ||
            !body.isActiveAndEnabled || body.isTrigger) return false;
        var bounds = body.bounds;
        var feet = hero.rb2d.position.y - bounds.min.y;
        var edge = Vector2.right * (bounds.extents.x * .8f);
        landing.x += bounds.center.x - hero.rb2d.position.x;
        return Supported(landing) && Supported(landing - edge) && Supported(landing + edge);

        bool Supported(Vector2 point) {
            Physics2D.Raycast(point, Vector2.down, new ContactFilter2D().NoFilter(), _tetherHits,
                feet + PutBackGroundSlack);
            foreach (var hit in _tetherHits) {
                var obstacle = TetherObstacle(hero, hit.collider);
                if (obstacle == TetherClearance.Clear) continue;
                return obstacle == TetherClearance.Terrain && hit.normal.y >= .65f &&
                    (PutBackGroundLayerMask & (1 << hit.collider.gameObject.layer)) != 0 &&
                    !IsTheRoomsHarm(hit.collider) && !PersonalPlaces.Contains(hit.collider.gameObject);
            }
            return false;
        }
    }

    private bool ClearTetherStep(HeroController hero, Vector2 destination) =>
        TryTetherBody(hero, out var origin, out var offset, out var size) &&
        (destination - origin).sqrMagnitude <= TetherSession.Reach * TetherSession.Reach &&
        SweepTether(hero, origin + offset, destination + offset, size) == TetherClearance.Clear;

    private static bool TryTetherBody(HeroController hero, out Vector2 origin, out Vector2 offset, out Vector2 size) {
        origin = offset = size = default;
        if (hero == null || hero.rb2d == null || !hero.TryGetComponent<Collider2D>(out var body) || !body.isActiveAndEnabled ||
            body.isTrigger || hero.cState.transitioning || global::GameManager.SilentInstance is not { IsInSceneTransition: false })
            return false;

        Physics2D.SyncTransforms();
        origin = hero.rb2d.position;
        var bounds = body.bounds;
        const float footSkin = .035f;
        offset = (Vector2) bounds.center - origin + Vector2.up * (footSkin * .5f);
        size = (Vector2) bounds.size - Vector2.up * footSkin;
        return size.x > 0f && size.y > 0f;
    }

    private TetherClearance SweepTether(HeroController hero, Vector2 from, Vector2 to, Vector2 size) {
        var filter = new ContactFilter2D().NoFilter();
        var delta = to - from;
        var result = TetherClearance.Clear;
        if (BlockedAt(from) || BlockedAt(to)) return TetherClearance.Forbidden;
        if (delta.sqrMagnitude == 0f) return result;
        Physics2D.BoxCast(from, size, 0f, delta.normalized, filter, _tetherHits, delta.magnitude);
        foreach (var hit in _tetherHits) {
            var obstacle = TetherObstacle(hero, hit.collider);
            if (obstacle == TetherClearance.Forbidden) return obstacle;
            if (obstacle == TetherClearance.Terrain) result = obstacle;
        }
        return result;

        bool BlockedAt(Vector2 center) {
            Physics2D.OverlapBox(center, size, 0f, filter, _tetherOverlaps);
            foreach (var other in _tetherOverlaps) {
                if (TetherObstacle(hero, other) != TetherClearance.Clear) return true;
            }
            return false;
        }
    }

    private static TetherClearance TetherObstacle(HeroController hero, Collider2D other) {
        if (other == null || other.transform.IsChildOf(hero.transform)) return TetherClearance.Clear;
        if (other.GetComponentInParent<TransitionPoint>() != null ||
            other.GetComponentInParent<SceneTransitionZoneBase>() != null ||
            other.GetComponentInParent<BattleScene>() != null ||
            other.GetComponentInParent<Gate>() != null || other.GetComponentInParent<TempGate>() != null ||
            other.GetComponentInParent<TimelineGate>() != null ||
            other.TryGetComponent<DamageHero>(out var damage) && damage.isActiveAndEnabled ||
            other.TryGetComponent<LavaBox>(out _) || other.TryGetComponent<RespawnTrigger>(out _) ||
            other.TryGetComponent<SurfaceWaterRegion>(out _) || other.TryGetComponent<AbyssWater>(out _) ||
            other.TryGetComponent<MaggotRegion>(out _)) return TetherClearance.Forbidden;

        if (!other.isTrigger) return IsGroundForThePlayer(other) ? TetherClearance.Terrain : TetherClearance.Clear;
        var layer = (PhysLayers) other.gameObject.layer;
        if (layer == PhysLayers.ACTIVE_REGION && other.TryGetComponent<ActiveRegion>(out _) &&
            other.GetComponentInParent<CameraController>() != null) return TetherClearance.Clear;
        if (layer is PhysLayers.TERRAIN or PhysLayers.HERO_ONLY or PhysLayers.WATER ||
            other.GetComponentInParent<PlayMakerFSM>() is { isActiveAndEnabled: true } &&
            layer is PhysLayers.HERO_DETECTOR or PhysLayers.DEFAULT or PhysLayers.ACTIVE_REGION) {
            return TetherClearance.Forbidden;
        }
        return TetherClearance.Clear;
    }
}
