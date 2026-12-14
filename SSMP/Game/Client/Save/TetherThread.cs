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
    private LineRenderer _reach = null!, _reachHalo = null!, _glint = null!, _glintHalo = null!;
    private float _last = -1f, _lastRelease = -1f;
    private float _nextMote;

    internal void Draw(HeroController hero, GameObject upper, GameObject? lower, float frame, float releaseFrame,
        Action<Vector3> burst) {
        if (frame < 46f || releaseFrame >= 12f || upper == null || hero == null) {
            Clear();
            return;
        }
        if (_root == null && (releaseFrame >= 0f || !Prepare(hero))) return;

        var top = upper.transform.position;
        var below = lower != null ? lower.transform.position : top;
        var dx = below.x - top.x;
        var side = Mathf.Abs(dx) > .1f ? Mathf.Sign(dx) : -Mathf.Sign(upper.transform.lossyScale.x);
        var depth = hero.transform.position.z + .034f;
        var start = top + (frame switch {
            < 109f => new Vector3(side * .34f, -.98f),
            < 135f => new Vector3(side * .45f, -.50f),
            _ => new Vector3(side * .28f, -.78f)
        });
        var hand = below + (frame switch {
            < 90f => new Vector3(-side * .48f, -.61f),
            < 101f => new Vector3(-side * .57f, -.93f),
            < 117f => new Vector3(-side * .29f, -.42f - .56f * Mathf.SmoothStep(0f, 1f, (frame - 101f) / 14f)),
            < 128f => new Vector3(-side * .16f, .14f),
            _ => new Vector3(-side * .18f, -.79f)
        });
        var open = Mathf.Clamp01((frame - 46f) / 19f);
        var reach = lower == null ? 1f : Mathf.Clamp01(Mathf.Abs(dx) / 8f);
        var drop = lower == null ? 1f : Mathf.Clamp01((top.y - below.y) / 2f);
        var tip = start + new Vector3(side * reach * (4.08f - .13f * Mathf.Sin(frame * .12f)),
            -1.12f * drop + .11f * Mathf.Sin(frame * .15f));
        var joined = lower != null && frame > 101f;
        var end = joined ? hand : Vector3.Lerp(start, tip, open * (2f - open)) + Vector3.up * (Mathf.Sin(open * Mathf.PI) * 1.1f);
        var reaching = lower != null && frame is >= 90f and <= 101f && releaseFrame < 0f;
        _reach.enabled = _reachHalo.enabled = reaching;
        if (reaching) {
            var t = (frame - 90f) / 11f;
            for (var i = 0; i <= 16; i++) {
                var f = t * i / 16f;
                var p = Vector3.Lerp(hand, tip, f) + Vector3.up * (.45f * Mathf.Sin(Mathf.PI * f) * (1f - t));
                p.z = depth;
                _reach.SetPosition(i, p);
                _reachHalo.SetPosition(i, p);
                if (i == 16 && (int) frame != (int) _last) Spark(p, 1, .75f);
            }
        }

        var tight = Mathf.SmoothStep(0f, 1f, (frame - 100f) / 10f);
        var bow = (frame < 108f ? .045f : .155f) * open * (1f - tight) + .058f;
        if (releaseFrame >= 0f) {
            end = Vector3.Lerp(end, start, releaseFrame / 12f);
            bow += .23f * Mathf.Sin(releaseFrame / 12f * Mathf.PI);
        }
        var amount = Mathf.Clamp01(Vector2.Distance(start, end) / 2f);
        var slack = (1f - .83f * tight) * amount;
        Vector3 Point(float t, float offset = 0f) {
            var p = Vector3.Lerp(start, end, t);
            if (start.y > end.y)
                p.y = Mathf.Lerp(start.y, end.y, Mathf.Pow(t, frame < 102f ? 5.2f : 3.9f));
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
        var returning = frame is > 101f and < 115f && !releasing;
        var progress = returning ? .57f * (1f - (frame - 101f) / 14f) : 1f;
        _glint.enabled = _glintHalo.enabled = frame < 115f || releasing;
        if (_glint.enabled) {
            var radius = returning ? .047f : .013f;
            for (var i = 0; i <= 8; i++) {
                var p = Point(Mathf.Clamp01(progress + radius * (i / 4f - 1f)));
                _glint.SetPosition(i, p);
                _glintHalo.SetPosition(i, p);
            }
        }
        var catchFlash = !releasing && lower != null && _last < 101f && frame is >= 101f and < 115f;
        var pullFlash = !releasing && _last < 115f && frame is >= 115f and < 120f;
        if (catchFlash || pullFlash || releasing && _lastRelease < 1f && releaseFrame >= 1f) {
            var bright = catchFlash ? tip : pullFlash ? start : end;
            bright.z = depth;
            Spark(bright, 17, 2.6f);
            burst(bright);
        } else if (_last < 46f && frame < 65f || _last < 65f && frame is >= 65f and < 90f) {
            Spark(Point(1f), 9, 1.8f);
        } else if (Time.time >= _nextMote) {
            Spark(Point(progress), 1, .52f);
            _nextMote = Time.time + .05f;
        }
        _last = frame;
        _lastRelease = releaseFrame;
    }

    internal void DrawCross(HeroController hero, Vector3 a, Vector3 b) {
        if (_root == null && !Prepare(hero)) return;
        _reach.enabled = _reachHalo.enabled = _glint.enabled = _glintHalo.enabled = false;
        a.z = b.z = hero.transform.position.z - .03f;
        var normal = Vector3.Cross(b - a, Vector3.forward).normalized;
        for (var i = 0; i <= Segments; i++) {
            var t = (float) i / Segments;
            var p = Vector3.Lerp(a, b, t);
            _core.SetPosition(i, p);
            _halo.SetPosition(i, p);
            _tail.SetPosition(i, p + normal * (.09f * Mathf.Sin(t * Mathf.PI) * Mathf.Sin(19f * t - 8f * Time.time)));
        }
        if (Time.time < _nextMote) return;
        var phase = Mathf.Repeat(Time.time * .9f, 1f);
        Spark(Vector3.Lerp(a, b, phase), 1, .45f);
        Spark(Vector3.Lerp(b, a, phase), 1, .45f);
        _nextMote = Time.time + .06f;
    }

    internal void CrossFlash(Vector2 point) => Spark(point, 12, 2f);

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
        _reach = Strand("Catch", .037f, new Color(1f, .99f, .92f, .98f), 17);
        _reachHalo = Strand("Catch halo", .105f, new Color(1f, .87f, .58f, .19f), 17);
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
        _ownedMaterial = null;
        _sparks = null;
        _last = _lastRelease = -1f;
        _nextMote = 0f;
    }
}
