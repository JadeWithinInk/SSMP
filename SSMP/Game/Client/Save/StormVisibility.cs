using System.Collections.Generic;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal sealed class StormVisibility {
    private const string BallPath = "Special Attacks/Sphere Ball/Ball";
    private readonly List<(tk2dBaseSprite Sprite, Color Color)> _balls = new(2);
    private readonly List<(SpriteRenderer Sprite, Color Color)> _rings = new(4);
    private Transform? _first;
    private Transform? _second;
    private float _opacity;
    private Camera? _camera;
    private bool _registered;
    private bool _failed;

    internal void Apply(GameObject first, GameObject second, float opacity) {
        if (_failed) return;
        _opacity = Mathf.Clamp01(opacity);
        if (_opacity >= 1f) {
            Clear();
            return;
        }
        Restore();
        _first = first.transform.Find(BallPath);
        _second = second.transform.Find(BallPath);
        if (_registered) return;
        Camera.onPreCull += Prepare;
        Camera.onPostRender += Finish;
        _registered = true;
    }

    private void Prepare(Camera camera) {
        if (_camera != null) return;
        _camera = camera;
        try {
            Tint(_first, camera.cullingMask);
            Tint(_second, camera.cullingMask);
        } catch (System.Exception error) {
            _failed = true;
            Clear();
            Logger.Warn($"Twin storm fade unavailable: {error.Message}");
        }
    }

    private void Tint(Transform? ball, int mask) {
        if (ball == null || !ball.gameObject.activeInHierarchy) return;
        if ((mask & (1 << ball.gameObject.layer)) != 0 && ball.TryGetComponent<tk2dBaseSprite>(out var sprite) &&
            sprite.color.a > 0f) {
            var color = sprite.color;
            _balls.Add((sprite, color));
            color.a *= _opacity;
            sprite.color = color;
        }
        TintRing(ball.Find("thread_sphere_effect_basic"), mask);
        TintRing(ball.Find("thread_sphere_effect_zap"), mask);
    }

    private void TintRing(Transform? ring, int mask) {
        if (ring == null || !ring.gameObject.activeInHierarchy || (mask & (1 << ring.gameObject.layer)) == 0 ||
            !ring.TryGetComponent<SpriteRenderer>(out var sprite) || !sprite.enabled) return;
        var color = sprite.color;
        _rings.Add((sprite, color));
        color.a *= _opacity;
        sprite.color = color;
    }

    private void Finish(Camera camera) {
        if (camera == _camera) Restore();
    }

    private void Restore() {
        foreach (var (sprite, color) in _rings) {
            if (sprite != null) sprite.color = color;
        }
        foreach (var (sprite, color) in _balls) {
            if (sprite != null) sprite.color = color;
        }
        _rings.Clear();
        _balls.Clear();
        _camera = null;
    }

    internal void Clear() {
        if (_registered) {
            Camera.onPreCull -= Prepare;
            Camera.onPostRender -= Finish;
            _registered = false;
        }
        _first = _second = null;
        Restore();
    }
}
