using System;
using System.Linq.Expressions;
using System.Reflection;
using UnityEngine;
using Random = UnityEngine.Random;

namespace SSMP.Game.Client.Save;

internal static partial class ThrownThings {
    private const int BulletSizeRoller = 0x53495a45;
    private static bool _sizeWarning;

    private static class ScaleSetting {
        internal static readonly Func<EnemyBullet, bool> Disabled = ReadFlag();

        private static Func<EnemyBullet, bool> ReadFlag() {
            var field = typeof(EnemyBullet).GetField(
                "dontAffectScale", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );
            if (field == null) return _ => false;
            if (field.FieldType != typeof(bool)) return _ => true;
            try {
                var bullet = Expression.Parameter(typeof(EnemyBullet));
                return Expression.Lambda<Func<EnemyBullet, bool>>(Expression.Field(bullet, field), bullet).Compile();
            } catch (Exception) {
                return bullet => field.GetValue(bullet) is true;
            }
        }
    }

    internal static void Activate(Action<GameObject, bool> orig, GameObject instance, bool alreadyActive, ThrownMark? mark) {
        var key = mark != null ? mark.Key : null;
        var prefab = _pending?.Prefab;
        orig(instance, alreadyActive);
        if (key == null || mark == null || mark.Key != key || instance == null ||
            mark.gameObject != instance || prefab == null) return;

        try {
            SetBulletSize(instance, prefab, key);
        } catch (Exception e) {
            if (_sizeWarning) return;
            _sizeWarning = true;
            Logging.Logger.Warn($"Could not sync the size of projectile '{key}': {e.Message}");
        }
    }

    private static void SetBulletSize(GameObject instance, GameObject prefab, string key) {
        if (!instance.TryGetComponent<EnemyBullet>(out var bullet) || !bullet.isActiveAndEnabled ||
            !bullet.active || bullet.heroBullet || !(bullet.scaleMin < bullet.scaleMax) || ScaleSetting.Disabled(bullet)) {
            return;
        }

        float scale;
        var saved = Random.state;
        try {
            Random.InitState(Seed(key, BulletSizeRoller, 0));
            scale = Random.Range(bullet.scaleMin, bullet.scaleMax);
        } finally {
            Random.state = saved;
        }

        var shape = prefab.transform.localScale;
        var root = instance.transform;
        var current = root.localScale;
        if (current.x != shape.x || current.y != shape.y) {
            root.localScale = new Vector3(shape.x, shape.y, current.z);
        }
        bullet.scale = scale;
    }
}
