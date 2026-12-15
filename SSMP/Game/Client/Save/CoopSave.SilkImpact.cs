using System;
using System.Collections.Generic;
using GlobalEnums;
using SSMP.Ui;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal partial class CoopSave {
    private readonly List<SilkImpactView> _silkImpacts = [];
    private readonly HashSet<HealthManager> _waveTargets = [];
    private float _nextImpactShake;

    private void LandSilk(SilkTrap trap) {
        var foot = trap.Foot;
        var depth = trap.Fall.Depth;
        var plunge = trap.Fall.Plunging;
        var damage = SilkSnareRules.Damage(depth, plunge);
        var span = ShowSilkImpact(foot, depth, plunge);
        SendSnare(SilkSnareRules.Impact, trap.Token, trap.Path, [foot.x, foot.y, depth, plunge ? 1f : 0f]);
        var hero = HeroController.SilentInstance;
        if (hero == null) return;
        SilkStrike(hero, trap.Victim, damage, foot.x);
        if (span.x + span.y <= 0f) return;

        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(1 << (int) PhysLayers.ENEMIES);
        var centre = foot + new Vector2((span.y - span.x) * .5f, .7f);
        Physics2D.OverlapBox(centre, new Vector2(span.x + span.y, 1.5f), 0f, filter, _silkEnemies);
        _waveTargets.Clear();
        foreach (var shape in _silkEnemies) {
            if (shape == null || !shape.TryGetComponent<HealthManager>(out var enemy) ||
                enemy == trap.Victim || !enemy.isActiveAndEnabled || enemy.isDead || enemy.hp <= 0 ||
                enemy.IsInvincible || enemy.sendDamageTo != null || _silkTraps.ContainsKey(enemy) ||
                enemy.gameObject.scene.name != _visitRoom ||
                EnemyHealthBars.IsBoss(enemy)) continue;
            _waveTargets.Add(enemy);
        }
        _silkEnemies.Clear();
        foreach (var target in _waveTargets) {
            if (target != null && target.isActiveAndEnabled) SilkStrike(hero, target, damage / 2, foot.x);
        }
        _waveTargets.Clear();
    }

    private float WaveReach(Vector2 foot, Vector2 direction, float radius) {
        if (radius <= 0f) return 0f;
        var start = foot + Vector2.up * .35f;
        Physics2D.Linecast(start, start + direction * radius, new ContactFilter2D().NoFilter(), _silkHits);
        foreach (var hit in _silkHits) {
            var c = hit.collider;
            if ((PhysLayers) c.gameObject.layer is PhysLayers.ENEMIES or PhysLayers.PLAYER or PhysLayers.HERO_BOX)
                continue;
            if (BlocksSilk(c)) radius = Mathf.Min(radius, hit.distance);
        }
        return radius;
    }

    private Vector2 ShowSilkImpact(Vector2 foot, float depth, bool plunge) {
        var radius = SilkSnareRules.Radius(depth, plunge);
        var span = new Vector2(WaveReach(foot, Vector2.left, radius), WaveReach(foot, Vector2.right, radius));
        _silkImpacts.Add(new SilkImpactView(foot, span, plunge));
        if (radius >= 3f && Time.time >= _nextImpactShake) {
            _nextImpactShake = Time.time + .15f;
            try {
                var shake = GameCameras.SilentInstance?.cameraShakeFSM;
                if (shake != null && shake.ActiveStateName == RestingStateName) shake.SendEvent("AverageShake");
            } catch (Exception error) {
                Logger.Warn($"Silk impact shake unavailable: {error.Message}");
            }
        }
        return span;
    }

    private void TickSilkImpacts(bool enabled) {
        for (var i = _silkImpacts.Count - 1; i >= 0; i--) {
            var impact = _silkImpacts[i];
            try {
                if (enabled && impact.Draw()) continue;
            } catch (Exception error) {
                Logger.Warn($"Silk impact display unavailable: {error.Message}");
            }
            impact.Clear();
            _silkImpacts.RemoveAt(i);
        }
    }

    private void ClearSilkImpacts() {
        TickSilkImpacts(false);
        _nextImpactShake = 0f;
        _waveTargets.Clear();
    }
}
