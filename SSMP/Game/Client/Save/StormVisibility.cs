using System.Collections.Generic;
using UnityEngine;
using Logger = SSMP.Logging.Logger;

namespace SSMP.Game.Client.Save;

internal sealed class StormVisibility {
    private const string BallPath = "Special Attacks/Sphere Ball/Ball";
    private readonly List<(tk2dBaseSprite Sprite, Color Color)> _balls = new(2);
    private readonly List<(SpriteRenderer Sprite, Color Color)> _rings = new(4);
    private readonly List<Renderer> _hidden = new(4);
    private Transform? _dart;
    private Renderer? _caster;
    private int _casterOrder;
    private bool _raised;
    private bool _closing;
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
        Register();
    }

    internal void ApplyRift(GameObject dart, GameObject caster, float age) {
        if (_failed || _closing) return;
        Restore();
        if (caster.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name != "AirSphere Attack") {
            Clear();
            _closing = true;
            return;
        }
        _first = caster.transform.Find(BallPath);
        _caster = caster.GetComponent<Renderer>();
        _dart = age < .20f &&
            dart.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name is ("Silk Charge" or "Silk Charge Zap")
            ? dart.transform : null;
        _opacity = 1f - .96f * Mathf.SmoothStep(0f, 1f, age / .04f) *
            (1f - Mathf.SmoothStep(0f, 1f, (age - .51f) / .16f));
        Register();
    }

    private void Register() {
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
            if (_caster != null && _caster.sortingOrder <= 10) {
                _casterOrder = _caster.sortingOrder;
                _caster.sortingOrder = 11;
                _raised = true;
            }
            if (_dart != null && (camera.cullingMask & (1 << _dart.gameObject.layer)) != 0) {
                TintSprite(_dart, .43f);
                HideDash("Effects/Silk Charge Particles");
                HideDash("Effects/Silk Charge Particles Zap");
                HideDash("Special Attacks/Silk Charge DashBurst/ball_effects");
                HideDash("Special Attacks/Silk Charge DashBurst/sprint_fall_dash_effect0002");
            }
        } catch (System.Exception error) {
            _failed = true;
            Clear();
            Logger.Warn($"Twin storm fade unavailable: {error.Message}");
        }
    }

    private void Tint(Transform? ball, int mask) {
        if (ball == null || !ball.gameObject.activeInHierarchy) return;
        if ((mask & (1 << ball.gameObject.layer)) != 0) TintSprite(ball, _opacity);
        TintRing(ball.Find("thread_sphere_effect_basic"), mask);
        TintRing(ball.Find("thread_sphere_effect_zap"), mask);
    }

    private void TintSprite(Transform source, float opacity) {
        if (!source.TryGetComponent<tk2dBaseSprite>(out var sprite) || sprite.color.a <= 0f) return;
        var color = sprite.color;
        _balls.Add((sprite, color));
        color.a *= opacity;
        sprite.color = color;
    }

    private void HideDash(string path) {
        var part = _dart!.Find(path);
        if (part == null || !part.TryGetComponent<Renderer>(out var renderer) || renderer.forceRenderingOff) return;
        _hidden.Add(renderer);
        renderer.forceRenderingOff = true;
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
        if (_raised && _caster != null) _caster.sortingOrder = _casterOrder;
        _raised = false;
        foreach (var renderer in _hidden) {
            if (renderer != null) renderer.forceRenderingOff = false;
        }
        _hidden.Clear();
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
        Restore();
        _first = _second = _dart = null;
        _caster = null;
        _closing = false;
    }
}
