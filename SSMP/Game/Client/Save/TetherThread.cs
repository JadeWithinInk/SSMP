using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SSMP.Game.Client.Save;

internal sealed class TetherThread {
    private const int Segments = 32;
    private GameObject? _root;
    private Material? _ownedMaterial;
    private ParticleSystem? _sparks;
    private LineRenderer _core = null!, _halo = null!, _tail = null!;
    private LineRenderer _glint = null!, _glintHalo = null!;
    private Transform? _needle;
    private Bounds _needleBounds;
    private LineRenderer? _point;
    private float _last = -1f, _lastRelease = -1f;
    private float _nextMote;

    internal void Draw(HeroController hero, GameObject upper, GameObject lower, float frame, float releaseFrame,
        Action<Vector3> burst) {
        if (frame < TetherMotion.Throw || releaseFrame >= TetherMotion.Retract || hero == null) {
            Clear();
            return;
        }
        if (_root == null && (releaseFrame >= 0f || !Prepare(hero))) return;

        var top = upper.transform.position;
        var below = lower.transform.position;
        var dx = below.x - top.x;
        var side = Mathf.Abs(dx) > .1f ? Mathf.Sign(dx) : -Mathf.Sign(upper.transform.lossyScale.x);
        var depth = hero.transform.position.z + .034f;
        var start = top + new Vector3(side * .34f, -.98f);
        var target = below + new Vector3(-side * .18f, -.58f);
        start.z = target.z = depth;
        var tip = Vector3.Lerp(start, target, TetherMotion.Flight(frame));
        var tight = Mathf.SmoothStep(0f, 1f, (frame - TetherMotion.Hit) / (TetherMotion.Launch - TetherMotion.Hit));
        var bow = .12f * (1f - tight) + .036f;
        if (releaseFrame >= 0f) {
            tip = Vector3.Lerp(tip, start, releaseFrame / TetherMotion.Retract);
            bow += .23f * Mathf.Sin(releaseFrame / TetherMotion.Retract * Mathf.PI);
        }
        var end = DrawNeedle(start, tip);
        var amount = Mathf.Clamp01(Vector2.Distance(start, end) / 2f);
        var slack = (1f - .83f * tight) * amount;
        Vector3 Point(float t, float offset = 0f) {
            var p = Vector3.Lerp(start, end, t);
            p.y += Mathf.Sin(t * Mathf.PI) * (bow * amount * (.074f * Mathf.Sin(t * 7f - frame * .146f) - 1f) +
                offset * (.19f + .08f * Mathf.Cos(10f * t - frame * .18f)) + .022f * Mathf.Sin(t * 16f - frame * .33f));
            p.z = depth - offset * .005f;
            return p;
        }
        for (var i = 0; i <= Segments; i++) {
            var t = (float) i / Segments;
            var p = Point(t);
            _core.SetPosition(i, p);
            _halo.SetPosition(i, p);
            _tail.SetPosition(i, Point(t, slack));
        }

        var releasing = releaseFrame >= 0f;
        var returning = frame >= TetherMotion.Hit && frame < TetherMotion.Launch;
        var progress = returning ? 1f - tight : 1f;
        _glint.enabled = _glintHalo.enabled = frame < TetherMotion.Launch || releasing;
        if (_glint.enabled) {
            var radius = returning ? .047f : .013f;
            for (var i = 0; i <= 8; i++) {
                var p = Point(Mathf.Clamp01(progress + radius * (i / 4f - 1f)));
                _glint.SetPosition(i, p);
                _glintHalo.SetPosition(i, p);
            }
        }
        if (!releasing && _last < TetherMotion.Hit && frame >= TetherMotion.Hit) {
            Spark(tip, 17, 2.6f);
            burst(tip);
        } else if (releasing && _lastRelease < 0f) {
            Spark(tip, 9, 1.8f);
        } else if (_last < TetherMotion.Throw) {
            Spark(start, 7, 1.6f);
        } else if (Time.time >= _nextMote) {
            Spark(Point(progress), 1, .52f);
            _nextMote = Time.time + .05f;
        }
        _last = frame;
        _lastRelease = releaseFrame;
    }

    private Vector3 DrawNeedle(Vector3 start, Vector3 tip) {
        var delta = tip - start;
        var axis = delta.normalized;
        var length = Mathf.Min(2.15f, delta.magnitude * .8f);
        if (_needle != null) {
            var scale = length / _needleBounds.size.x;
            var rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(-axis.y, -axis.x) * Mathf.Rad2Deg);
            var point = new Vector3(_needleBounds.min.x, _needleBounds.center.y);
            _needle.localScale = Vector3.one * scale;
            _needle.SetPositionAndRotation(tip - rotation * (point * scale), rotation);
        } else if (_point != null) {
            _point.SetPosition(0, tip - axis * length);
            _point.SetPosition(1, tip);
        }
        return tip - axis * (length * .93f);
    }

    private bool Prepare(HeroController hero) {
        Clear();
        var shader = Shader.Find("Sprites/Default");
        Material? material;
        if (shader != null) {
            material = _ownedMaterial = new Material(shader);
        } else {
            var thread = hero.transform.Find("Tool Effects/Linecaster Thread Loose");
            material = thread != null && thread.TryGetComponent<MeshRenderer>(out var mesh) ? mesh.sharedMaterial : null;
        }
        if (material == null) return false;

        _root = new GameObject("Tether silk") { layer = hero.gameObject.layer };
        _root.SetActive(false);
        LineRenderer Strand(string name, float width, Color color, int count) {
            var obj = new GameObject(name) { layer = _root.layer };
            obj.transform.SetParent(_root.transform, false);
            var line = obj.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.useWorldSpace = true;
            line.positionCount = count;
            line.numCapVertices = 5;
            line.widthMultiplier = width;
            line.startColor = line.endColor = color;
            return line;
        }
        _halo = Strand("Halo", .117f, new Color(1f, .89f, .64f, .17f), Segments + 1);
        _core = Strand("Thread", .04f, new Color(1f, .98f, .89f, .97f), Segments + 1);
        _tail = Strand("Filament", .02f, new Color(1f, .94f, .78f, .68f), Segments + 1);
        _glint = Strand("Glint", .082f, new Color(1f, .98f, .86f, .96f), 9);
        _glintHalo = Strand("Glint halo", .168f, new Color(1f, .90f, .63f, .27f), 9);
        var clip = hero.GetComponent<tk2dSpriteAnimator>()?.GetClipByName("Harpoon Needle");
        if (CoopPose.Usable(clip)) {
            var frame = clip!.frames[^1];
            var needle = new GameObject("Tether needle") { layer = _root.layer };
            needle.transform.SetParent(_root.transform, false);
            var sprite = tk2dBaseSprite.AddComponent<tk2dSprite>(needle, frame.spriteCollection, frame.spriteId);
            _needleBounds = sprite.GetBounds();
            if (_needleBounds.size.x > 0f) _needle = needle.transform;
            else needle.SetActive(false);
        }
        if (_needle == null) {
            _point = Strand("Needle", .16f, Color.white, 2);
            _point.endWidth = .01f;
        }
        var glow = hero.transform.Find("Bind Effects/Pt Heal");
        if (glow != null && glow.TryGetComponent<ParticleSystemRenderer>(out var source) && source.sharedMaterial != null) {
            _sparks = _root.AddComponent<ParticleSystem>();
            _root.GetComponent<ParticleSystemRenderer>().sharedMaterial = source.sharedMaterial;
            var main = _sparks.main;
            main.playOnAwake = false;
            main.maxParticles = 80;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = _sparks.emission;
            emission.enabled = false;
            var size = _sparks.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));
        }
        _root.SetActive(true);
        if (_sparks != null) _sparks.Play(false);
        return true;
    }

    private void Spark(Vector3 point, int count, float spread) {
        if (_sparks == null) return;
        for (var i = 0; i < count; i++) {
            var angle = i * 2.39996f + .35f;
            var direction = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            _sparks.Emit(new ParticleSystem.EmitParams {
                position = point + direction * .036f,
                velocity = direction * ((.42f + .58f * (i * 7 % 11 / 10f)) * spread) + Vector3.up * .27f,
                startSize = .071f + .024f * (i % 4),
                startLifetime = .24f + .046f * (i % 5),
                startColor = Color.white
            }, 1);
        }
    }

    internal void Clear() {
        if (_root != null) {
            _root.SetActive(false);
            Object.Destroy(_root);
        }
        if (_ownedMaterial != null) Object.Destroy(_ownedMaterial);
        _root = null;
        _needle = null;
        _point = null;
        _ownedMaterial = null;
        _sparks = null;
        _last = _lastRelease = -1f;
        _nextMote = 0f;
    }
}
