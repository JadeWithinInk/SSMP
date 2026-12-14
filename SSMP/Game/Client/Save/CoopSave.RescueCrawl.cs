using System;
using System.Collections.Generic;
using SSMP.Networking.Packet.Data;
using SSMP.Util;
using UnityEngine;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly List<Collider2D> _crawlObstacles = [];
    private readonly List<RaycastHit2D> _crawlGround = [];

    private bool CrawlEnabled() => ActionSettings() is { CoopActions: true, CoopCrawl: true, IsPvpEnabled: false };

    private void TickCocoonCrawl(PendingRescue rescue, Camera camera) {
        if (InputHandler.Instance == null || Time.deltaTime <= 0f) return;
        var keys = InputHandler.Instance.inputActions;
        if (keys.Jump.IsPressed) return;
        var crawl = rescue.Crawl;
        var now = Time.time;
        var offset = crawl.Offset;
        ushort motion;
        if (keys.Attack.WasPressed && crawl.CanGesture(now)) {
            motion = CocoonCrawl.Shake;
        } else if (keys.Up.WasPressed && crawl.CanGesture(now)) {
            motion = CocoonCrawl.Hop;
        } else {
            var direction = (keys.Right.IsPressed ? 1 : 0) - (keys.Left.IsPressed ? 1 : 0);
            offset = crawl.Next(direction, now);
            if (offset == crawl.Offset || rescue.ByGrinder) return;
            var viewport = camera.WorldToViewportPoint(_rescueOwnCocoon!.transform.position +
                Vector3.right * (offset - crawl.Offset));
            if (viewport.z <= 0f || viewport.x is < .04f or > .96f || viewport.y is < .04f or > .96f ||
                !TryCrawlLanding(HeroController.instance, rescue, offset, out _)) return;
            motion = CocoonCrawl.Step;
        }
        if (!crawl.Accept(crawl.Sequence + 1, offset, motion, now)) return;
        SendToMembers(crawl.Snapshot(rescue.Key, rescue.Scene));
    }

    private void ReceiveCocoonCrawl(ClientPlayerData player, CoopSaveUpdate update) {
        if (!_checkedMembers.Contains(player.Id) || !_waitingMembers.TryGetValue(player.Id, out var waiting) ||
            waiting.KnockedOut || !CrawlEnabled()) return;
        waiting.Crawl.Receive(update, waiting.Key, waiting.Scene, Time.time);
    }

    private static void DrawCocoonCrawl(GameObject cocoon, CocoonCrawl crawl, bool enabled) {
        if (!crawl.Pose(Time.time, enabled, out var angle, out var height)) return;
        var body = cocoon.transform;
        var current = body.position;
        crawl.Anchor(current.x, current.y, body.eulerAngles.z);
        var pose = crawl.At(angle, height);
        body.SetPositionAndRotation(new Vector3(pose.X, pose.Y, current.z), Quaternion.Euler(0f, 0f, pose.Angle));
    }

    private bool TryStandAtCocoon(HeroController hero, PendingRescue rescue, out Vector2 landing) {
        landing = default;
        if (rescue.Crawl.Offset == 0f || rescue.Scene != SceneUtil.GetCurrentSceneName()) return false;
        try {
            if (!TryCrawlLanding(hero, rescue, rescue.Crawl.Offset, out landing) ||
                IsInOrOverTheRoomsHarm(landing)) return false;
            Physics2D.Linecast(WhereToStandUp(hero).Place, landing, new ContactFilter2D().NoFilter(), _crawlGround);
            foreach (var hit in _crawlGround) {
                if (BlocksCrawl(hero, hit.collider)) return false;
            }
            return true;
        } catch (Exception error) {
            ReportRescueViewError(error);
            return false;
        }
    }

    private bool BlocksCrawl(HeroController hero, Collider2D obstacle) {
        if (_rescueOwnCocoon != null && obstacle.transform.IsChildOf(_rescueOwnCocoon.transform) ||
            obstacle.GetComponentInParent<RescueCocoonHits>() != null) return false;
        if (obstacle.isTrigger && obstacle.TryGetComponent<BattleScene>(out _) &&
            !obstacle.TryGetComponent<DamageHero>(out _)) return false;
        return TetherObstacle(hero, obstacle) != TetherClearance.Clear;
    }

    private bool TryCrawlLanding(HeroController hero, PendingRescue rescue, float offset, out Vector2 landing) {
        landing = default;
        if (!TryTetherBody(hero, out _, out var center, out var size)) return false;
        var origin = rescue.Position;
        var start = origin.x + rescue.Crawl.Offset;
        var end = origin.x + offset;
        var groundFilter = new ContactFilter2D { useTriggers = false };
        groundFilter.SetLayerMask(PutBackGroundLayerMask);
        if (!Floor(start, out var floor)) return false;
        var level = rescue.CrawlFloor ?? floor;
        var width = Mathf.Max(size.x, 1f);
        if (Mathf.Abs(floor - level) > .04f || !Supported(end) ||
            !Supported(end - width * .5f) || !Supported(end + width * .5f)) return false;

        var height = size.y + .2f;
        var midpoint = new Vector2((start + end) * .5f, level + height * .5f + .05f);
        Physics2D.OverlapBox(midpoint, new Vector2(width + Mathf.Abs(end - start), height), 0f,
            new ContactFilter2D().NoFilter(), _crawlObstacles);
        foreach (var obstacle in _crawlObstacles) {
            if (BlocksCrawl(hero, obstacle)) return false;
        }

        rescue.CrawlFloor = level;
        landing = new Vector2(end - center.x, level + size.y * .5f - center.y + .05f);
        return true;

        bool Supported(float x) => Floor(x, out var y) && Mathf.Abs(y - level) <= .04f;

        bool Floor(float x, out float y) {
            y = default;
            Physics2D.Raycast(new Vector2(x, origin.y + .3f), Vector2.down, groundFilter, _crawlGround, 2.25f);
            if (_crawlGround.Count == 0) return false;
            var hit = _crawlGround[0];
            y = hit.point.y;
            return hit.distance > .05f && hit.normal.y > .95f && hit.rigidbody is null or { bodyType: RigidbodyType2D.Static } &&
                IsGroundForThePlayer(hit.collider) && !IsTheRoomsHarm(hit.collider) &&
                !PersonalPlaces.Contains(hit.collider.gameObject);
        }
    }
}
