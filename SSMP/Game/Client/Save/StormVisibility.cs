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
    private Transform? _needle;
    private List<Renderer>? _needleParts;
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

    internal void Apply(GameObject first, GameObject second, float opacity, bool corridor = false, bool echo = false) {
        if (_failed) return;
        _opacity = corridor ? Mathf.Lerp(.135f, 1f, Mathf.Clamp01(opacity)) : Mathf.Clamp01(opacity);
        if (_opacity >= 1f) {
            Clear();
            return;
        }
        Restore();
        _first = first.transform.Find(BallPath);
        _second = echo ? null : second.transform.Find(BallPath);
        Register();
    }

    internal void ApplyGuard(GameObject caster, in StormGuardPose pose) {
        if (_failed || _closing) return;
        var delay = pose.ClashAge < 0f ? 0f : 7f / 60f;
        var fade = Mathf.SmoothStep(0f, 1f, pose.Age / .15f) *
            (1f - Mathf.SmoothStep(0f, 1f, (pose.CloseAge - delay) / .25f));
        if (fade <= 0f || caster.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name != "AirSphere Attack") {
            var ended = _registered;
            Clear();
            _closing = ended;
            return;
        }
        Restore();
        _first = caster.transform.Find(BallPath);
        _opacity = 1f - .80f * fade;
        Register();
    }

    internal void ApplyRuneSurge(GameObject caster, in RunePose pose) {
        if (_failed || _closing) return;
        if (!pose.WindActive) {
            Clear();
            _closing = true;
            return;
        }
        var fade = .54f * Mathf.SmoothStep(0f, 1f, (pose.Frame - 24f) / 38f);
        if (pose.Age >= 0f) fade += .43f * Mathf.SmoothStep(0f, 1f, (pose.Age + 3f) / 22f);
        if (fade <= 0f || caster == null ||
            caster.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name != "AirSphere Attack") {
            Clear();
            return;
        }
        Restore();
        _first = caster.transform.Find(BallPath);
        _opacity = 1f - fade;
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

    internal void ApplyLance(GameObject spear, GameObject caster, float age, float pause) {
        if (_failed || _closing) return;
        Restore();
        var windAge = age - pause;
        var storm = windAge < .70f &&
            caster.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name == "AirSphere Attack";
        _first = storm ? caster.transform.Find(BallPath) : null;
        _caster = storm ? caster.GetComponent<Renderer>() : null;
        _opacity = 1f - .83f * Mathf.SmoothStep(0f, 1f, age / .097f) *
            (1f - Mathf.SmoothStep(0f, 1f, (windAge - .38f) / .32f));
        _needle = age < .52f ? spear.transform.Find("Special Attacks/Needle Throw") : null;
        if (_first == null && _needle == null) {
            Clear();
            _closing = true;
            return;
        }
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
            if (_needle != null && _needle.gameObject.activeInHierarchy) {
                _needleParts ??= new(12);
                _needle.GetComponentsInChildren(false, _needleParts);
                foreach (var part in _needleParts) {
                    if (part == null || part.forceRenderingOff ||
                        (camera.cullingMask & (1 << part.gameObject.layer)) == 0) continue;
                    _hidden.Add(part);
                    part.forceRenderingOff = true;
                }
                _needleParts.Clear();
            }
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
        _first = _second = _dart = _needle = null;
        _needleParts?.Clear();
        _caster = null;
        _closing = false;
    }
}
